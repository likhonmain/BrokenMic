package com.likhon.brokenmic.transport

import android.annotation.SuppressLint
import android.bluetooth.BluetoothClass
import android.bluetooth.BluetoothManager
import android.bluetooth.BluetoothSocket
import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.SystemClock
import android.util.Log
import com.likhon.brokenmic.data.PrefsManager
import com.likhon.brokenmic.protocol.BmicPacket
import com.likhon.brokenmic.protocol.ProtocolConstants
import org.json.JSONObject
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger

enum class TransportKind(val wireName: String, val label: String, val priority: Int) {
    NONE("NONE", "Offline", 0),
    BLUETOOTH("BT", "Bluetooth", 1),
    TAILSCALE("TAILSCALE", "Tailscale", 2),
    LAN("LAN", "Wi-Fi", 3),
    USB("USB", "USB", 4)
}

interface ActiveLink {
    val kind: TransportKind
    fun send(packet: BmicPacket): Boolean
    fun close()
}

/**
 * 4-Tier Zero-Conflict Multi-Transport Manager:
 * Priority: 1. USB (ADB reverse TCP) -> 2. LAN Wi-Fi UDP -> 3. Tailscale UDP -> 4. Bluetooth Classic RFCOMM.
 *
 * - Never touches Wi-Fi/hotspot settings.
 * - Works cleanly over Tailscale even with mobile data / 2nd Wi-Fi (with 3-try WireGuard warmup!).
 * - Works cleanly over LAN Wi-Fi even when Tailscale VPN is simultaneously enabled.
 * - Works completely offline over Bluetooth Classic RFCOMM (secure + insecure socket fallback).
 * - Forwards PC heartbeat capture/role flags on every 1s PING so the phone never gets stuck in Standby.
 */
class TransportManager(
    private val context: Context,
    private val prefs: PrefsManager,
    private val onPacketFromPc: (BmicPacket) -> Unit,
    private val onHeartbeatFlags: (roleActive: Boolean, pcWantCapture: Boolean) -> Unit,
    private val onConnectionChanged: (connected: Boolean, transport: TransportKind, pcName: String, rttMs: Double) -> Unit
) {
    private val running = AtomicBoolean(false)
    private val sendLock = Any()
    private val txSeq = AtomicInteger(0)

    @Volatile private var activeLink: ActiveLink? = null
    @Volatile private var readerThread: Thread? = null
    @Volatile private var managerThread: Thread? = null
    @Volatile private var lastRxMs: Long = 0L
    @Volatile private var lastBleSeenMs: Long = 0L
    @Volatile private var measuredRttMs: Double = 0.0
    @Volatile private var connectedPcName: String = ""
    @Volatile private var networkChangedFlag = AtomicBoolean(false)

    private var netCallback: ConnectivityManager.NetworkCallback? = null

    val isConnected: Boolean get() = activeLink != null && (SystemClock.elapsedRealtime() - lastRxMs) < 9500L
    val currentTransport: TransportKind get() = if (isConnected) (activeLink?.kind ?: TransportKind.NONE) else TransportKind.NONE
    val rttMs: Double get() = measuredRttMs
    val pcName: String get() = connectedPcName

    fun notifyBleBeaconSeen(lanIp: String, udpPort: Int) {
        lastBleSeenMs = SystemClock.elapsedRealtime()
        if (lanIp.isNotBlank()) {
            prefs.pcLanIp = lanIp
            prefs.udpPort = udpPort
        }
        networkChangedFlag.set(true)
    }

    @SuppressLint("MissingPermission")
    fun isPcBluetoothPaired(): Boolean {
        return try {
            val bm = context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager ?: return false
            val bonded = bm.adapter?.bondedDevices ?: return false
            val savedMac = prefs.pcBtMac.uppercase()
            bonded.any { dev ->
                (savedMac.isNotBlank() && dev.address.equals(savedMac, ignoreCase = true))
                    || dev.bluetoothClass?.majorDeviceClass == BluetoothClass.Device.Major.COMPUTER
            }
        } catch (_: Throwable) {
            false
        }
    }

    fun start() {
        if (!running.compareAndSet(false, true)) return
        registerNetworkCallback()
        managerThread = Thread({ supervisorLoop() }, "BrokenMic-TransportSup").apply {
            isDaemon = true
            start()
        }
    }

    fun stop(reason: String = "USER_OFF") {
        if (!running.compareAndSet(true, false)) return
        unregisterNetworkCallback()
        sendPacket(
            BmicPacket.createJson(
                ProtocolConstants.TYPE_GOODBYE,
                JSONObject().put("reason", reason),
                nextSeq()
            )
        )
        closeActiveLink()
        managerThread?.interrupt()
        managerThread = null
        onConnectionChanged(false, TransportKind.NONE, "", 0.0)
    }

    fun triggerImmediateReconnect() {
        networkChangedFlag.set(true)
    }

    fun sendPacket(packet: BmicPacket): Boolean {
        val link = activeLink ?: return false
        synchronized(sendLock) {
            return link.send(packet)
        }
    }

    private fun supervisorLoop() {
        var loopCount = 0
        while (running.get()) {
            try {
                val now = SystemClock.elapsedRealtime()
                val link = activeLink

                // Generous 9.5s timeout prevents mobile data / Wi-Fi jitter from causing false disconnects
                if (link != null && (now - lastRxMs) > 9500L) {
                    Log.w("BrokenMic", "Heartbeat timeout on ${link.kind}; reconnecting...")
                    closeActiveLink()
                    onConnectionChanged(false, TransportKind.NONE, "", 0.0)
                }

                val connected = activeLink != null
                val shouldProbeHigher = !connected || networkChangedFlag.getAndSet(false) || (loopCount % 8 == 0)

                if (shouldProbeHigher) {
                    attemptConnectOrUpgrade()
                }

                if (activeLink != null) {
                    val nowUs = SystemClock.elapsedRealtimeNanos() / 1000L
                    sendPacket(BmicPacket.createPing(nowUs, nextSeq()))
                }

                loopCount++
                Thread.sleep(if (activeLink != null) 1000L else 1200L)
            } catch (_: InterruptedException) {
                break
            } catch (_: Throwable) {
                try { Thread.sleep(1000L) } catch (_: InterruptedException) { break }
            }
        }
    }

    private fun attemptConnectOrUpgrade() {
        val currentPrio = activeLink?.kind?.priority ?: 0

        // 1. USB ADB reverse (127.0.0.1:tcpPort)
        if (currentPrio < TransportKind.USB.priority) {
            if (tryConnectTcp("127.0.0.1", prefs.tcpPort, TransportKind.USB)) return
        }

        // 2. Same LAN Wi-Fi UDP (checks allNetworks so LAN works even when Tailscale VPN is ON!)
        if (currentPrio < TransportKind.LAN.priority && hasWifiInterface()) {
            val savedLan = prefs.pcLanIp
            if (savedLan.isNotBlank() && tryConnectUdp(savedLan, prefs.udpPort, TransportKind.LAN, maxAttempts = 1)) return
            if (probeLanDiscoveryQuick()) {
                val discoveredLan = prefs.pcLanIp
                if (discoveredLan.isNotBlank() && tryConnectUdp(discoveredLan, prefs.udpPort, TransportKind.LAN, maxAttempts = 1)) return
            }
        }

        // 3. Tailscale UDP (works on mobile data, 2nd Wi-Fi, or outside whenever Tailscale IP is set & enabled)
        val tsIp = prefs.pcTailscaleIp
        if (currentPrio < TransportKind.TAILSCALE.priority && tsIp.isNotBlank() && prefs.remoteTailscaleMode) {
            // 3 attempts x 800ms lets Tailscale's WireGuard / DERP tunnel wake cleanly on mobile data
            if (tryConnectUdp(tsIp, prefs.udpPort, TransportKind.TAILSCALE, maxAttempts = 3)) return
        }

        // 4. Bluetooth Classic RFCOMM (offline fallback — requires pairing phone with PC once in BT Settings)
        if (currentPrio < TransportKind.BLUETOOTH.priority) {
            if (tryConnectBluetoothRfcomm()) return
        }
    }

    private fun probeLanDiscoveryQuick(): Boolean {
        return try {
            DatagramSocket().use { sock ->
                sock.broadcast = true
                sock.soTimeout = 450
                val req = ProtocolConstants.DISCOVERY_MAGIC.toByteArray(Charsets.UTF_8)

                val targets = linkedSetOf<InetAddress>()
                try {
                    val ifaces = NetworkInterface.getNetworkInterfaces()
                    while (ifaces != null && ifaces.hasMoreElements()) {
                        val ni = ifaces.nextElement()
                        if (!ni.isUp || ni.isLoopback) continue
                        for (ia in ni.interfaceAddresses) {
                            ia.broadcast?.let { targets.add(it) }
                        }
                    }
                } catch (_: Throwable) {}
                targets.add(InetAddress.getByName("255.255.255.255"))

                for (target in targets) {
                    try { sock.send(DatagramPacket(req, req.size, target, ProtocolConstants.DEFAULT_DISCOVERY_PORT)) }
                    catch (_: Throwable) {}
                }

                val buf = ByteArray(2048)
                val resp = DatagramPacket(buf, buf.size)
                try {
                    sock.receive(resp)
                    return parseDiscoveryReply(resp)
                } catch (_: java.net.SocketTimeoutException) {
                    val prefix = getLocalWifiSubnetPrefix() ?: return false
                    sock.soTimeout = 350
                    for (host in 1..254) {
                        try {
                            val ip = InetAddress.getByName("$prefix.$host")
                            sock.send(DatagramPacket(req, req.size, ip, ProtocolConstants.DEFAULT_DISCOVERY_PORT))
                        } catch (_: Throwable) {}
                    }
                    sock.receive(resp)
                    return parseDiscoveryReply(resp)
                }
            }
        } catch (_: Throwable) {
            false
        }
    }

    private fun parseDiscoveryReply(resp: DatagramPacket): Boolean {
        return try {
            val json = JSONObject(String(resp.data, 0, resp.length, Charsets.UTF_8))
            val lan = json.optString("lanIp", resp.address.hostAddress ?: "")
            val ts = json.optString("tailscaleIp", "")
            val bt = json.optString("btMac", "")
            val pcName = json.optString("pcName", "")
            val udpPort = json.optInt("udpPort", ProtocolConstants.DEFAULT_UDP_PORT)
            val tcpPort = json.optInt("tcpPort", ProtocolConstants.DEFAULT_TCP_PORT)
            if (!json.optBoolean("masterEnabled", true)) return false
            if (lan.isNotBlank()) prefs.pcLanIp = lan
            if (ts.isNotBlank()) prefs.pcTailscaleIp = ts
            if (bt.isNotBlank()) prefs.pcBtMac = bt
            if (pcName.isNotBlank()) prefs.pcName = pcName
            prefs.udpPort = udpPort
            prefs.tcpPort = tcpPort
            Log.i("BrokenMic", "Discovered PC '$pcName' LAN=$lan TS=$ts BT=$bt")
            true
        } catch (_: Throwable) {
            false
        }
    }

    private fun getLocalWifiSubnetPrefix(): String? {
        return try {
            val ifaces = NetworkInterface.getNetworkInterfaces()
            while (ifaces != null && ifaces.hasMoreElements()) {
                val ni = ifaces.nextElement()
                if (!ni.isUp || ni.isLoopback) continue
                if (!ni.name.startsWith("wlan", ignoreCase = true)) continue
                for (ia in ni.interfaceAddresses) {
                    val addr = ia.address
                    if (addr is java.net.Inet4Address && !addr.isLoopbackAddress) {
                        val b = addr.address
                        return "${b[0].toInt() and 0xFF}.${b[1].toInt() and 0xFF}.${b[2].toInt() and 0xFF}"
                    }
                }
            }
            null
        } catch (_: Throwable) {
            null
        }
    }

    private fun buildHello(kind: TransportKind): BmicPacket {
        val json = JSONObject()
            .put("deviceId", prefs.deviceId)
            .put("deviceName", prefs.deviceName)
            .put("transport", kind.wireName)
            .put("codec", prefs.codec)
            .put("sampleRate", ProtocolConstants.SAMPLE_RATE)
            .put("channels", ProtocolConstants.CHANNELS)
            .put("frameMs", ProtocolConstants.FRAME_MS)
            .put("appVersion", "1.1.0")
            .put("remoteMode", prefs.remoteTailscaleMode)
        val flags = if (prefs.remoteTailscaleMode) ProtocolConstants.FLAG_REMOTE else ProtocolConstants.FLAG_NONE
        return BmicPacket.createJson(ProtocolConstants.TYPE_HELLO, json, nextSeq(), flags)
    }

    private fun tryConnectUdp(host: String, port: Int, kind: TransportKind, maxAttempts: Int): Boolean {
        val sock = try { DatagramSocket() } catch (_: Throwable) { return false }
        try {
            val addr = InetAddress.getByName(host)
            sock.soTimeout = if (kind == TransportKind.LAN) 450 else 800
            val rxBuf = ByteArray(4096)
            val rxPkt = DatagramPacket(rxBuf, rxBuf.size)

            var ack: BmicPacket? = null
            for (attempt in 1..maxAttempts) {
                if (!running.get()) break
                val helloBytes = buildHello(kind).serialize()
                sock.send(DatagramPacket(helloBytes, helloBytes.size, addr, port))
                try {
                    sock.receive(rxPkt)
                    val parsed = BmicPacket.parse(rxPkt.data, rxPkt.length)
                    if (parsed != null && parsed.type == ProtocolConstants.TYPE_HELLO_ACK) {
                        ack = parsed
                        break
                    }
                } catch (_: java.net.SocketTimeoutException) {
                    continue
                }
            }

            if (ack == null) {
                sock.close()
                return false
            }

            sock.soTimeout = 1500
            val link = UdpLink(kind, sock, addr, port)
            promoteLink(link, ack) { startUdpReader(link, sock) }
            return true
        } catch (t: Throwable) {
            Log.d("BrokenMic", "UDP $kind ($host:$port) failed: ${t.message}")
            try { sock.close() } catch (_: Throwable) {}
            return false
        }
    }

    private fun tryConnectTcp(host: String, port: Int, kind: TransportKind): Boolean {
        val sock = Socket()
        return try {
            sock.tcpNoDelay = true
            sock.connect(InetSocketAddress(host, port), 250)
            sock.soTimeout = 600
            val out = sock.getOutputStream()
            val inp = sock.getInputStream()
            out.write(buildHello(kind).serialize())
            out.flush()

            val ack = BmicPacket.readFromStream(inp)
            if (ack == null || ack.type != ProtocolConstants.TYPE_HELLO_ACK) {
                sock.close()
                return false
            }

            sock.soTimeout = 0
            val link = StreamLink(kind, out) { try { sock.close() } catch (_: Throwable) {} }
            promoteLink(link, ack) { startStreamReader(link, inp) }
            true
        } catch (_: Throwable) {
            try { sock.close() } catch (_: Throwable) {}
            false
        }
    }

    @SuppressLint("MissingPermission")
    private fun tryConnectBluetoothRfcomm(): Boolean {
        return try {
            val bm = context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager ?: return false
            val adapter = bm.adapter ?: return false
            if (!adapter.isEnabled) return false

            val savedMac = prefs.pcBtMac.uppercase()
            val bonded = adapter.bondedDevices ?: return false
            val candidates = bonded.filter { dev ->
                if (savedMac.isNotBlank() && dev.address.equals(savedMac, ignoreCase = true)) true
                else dev.bluetoothClass?.majorDeviceClass == BluetoothClass.Device.Major.COMPUTER
            }.sortedByDescending { it.address.equals(savedMac, ignoreCase = true) }

            for (dev in candidates) {
                // Try secure RFCOMM first, then insecure RFCOMM fallback
                val socketFactories: List<() -> BluetoothSocket> = listOf(
                    { dev.createRfcommSocketToServiceRecord(ProtocolConstants.RFCOMM_SERVICE_UUID) },
                    { dev.createInsecureRfcommSocketToServiceRecord(ProtocolConstants.RFCOMM_SERVICE_UUID) }
                )

                for (makeSocket in socketFactories) {
                    val btSocket: BluetoothSocket = try { makeSocket() } catch (_: Throwable) { continue }
                    try {
                        btSocket.connect()
                        val out = btSocket.outputStream
                        val inp = btSocket.inputStream
                        out.write(buildHello(TransportKind.BLUETOOTH).serialize())
                        out.flush()

                        val ack = BmicPacket.readFromStream(inp)
                        if (ack != null && ack.type == ProtocolConstants.TYPE_HELLO_ACK) {
                            prefs.pcBtMac = dev.address
                            val link = StreamLink(TransportKind.BLUETOOTH, out) { try { btSocket.close() } catch (_: Throwable) {} }
                            promoteLink(link, ack) { startStreamReader(link, inp) }
                            return true
                        } else {
                            btSocket.close()
                        }
                    } catch (t: Throwable) {
                        Log.d("BrokenMic", "BT RFCOMM connect to ${dev.name} (${dev.address}) failed: ${t.message}")
                        try { btSocket.close() } catch (_: Throwable) {}
                    }
                }
            }
            false
        } catch (_: Throwable) {
            false
        }
    }

    private fun promoteLink(newLink: ActiveLink, ack: BmicPacket, startReader: () -> Unit) {
        val old = activeLink
        activeLink = newLink
        lastRxMs = SystemClock.elapsedRealtime()
        measuredRttMs = 0.0
        if (old != null && old !== newLink) {
            try { old.close() } catch (_: Throwable) {}
        }

        ack.payloadAsJson()?.let { j ->
            connectedPcName = j.optString("pcName", prefs.pcName.ifBlank { "Windows PC" })
            val lan = j.optString("lanIp", "")
            val ts = j.optString("tailscaleIp", "")
            val bt = j.optString("btMac", "")
            if (lan.isNotBlank()) prefs.pcLanIp = lan
            if (ts.isNotBlank()) prefs.pcTailscaleIp = ts
            if (bt.isNotBlank()) prefs.pcBtMac = bt
            if (connectedPcName.isNotBlank()) prefs.pcName = connectedPcName
        }

        Log.i("BrokenMic", "Connected via ${newLink.kind} to $connectedPcName")
        startReader()
        onConnectionChanged(true, newLink.kind, connectedPcName, measuredRttMs)
        onPacketFromPc(ack)
    }

    private fun startUdpReader(link: ActiveLink, sock: DatagramSocket) {
        readerThread = Thread({
            val buf = ByteArray(8192)
            while (running.get() && activeLink === link) {
                try {
                    val dp = DatagramPacket(buf, buf.size)
                    sock.receive(dp)
                    val pkt = BmicPacket.parse(dp.data, dp.length) ?: continue
                    handleIncoming(pkt)
                } catch (_: java.net.SocketTimeoutException) {
                    continue
                } catch (_: Throwable) {
                    break
                }
            }
        }, "BrokenMic-UdpRx").apply {
            isDaemon = true
            start()
        }
    }

    private fun startStreamReader(link: ActiveLink, input: InputStream) {
        readerThread = Thread({
            while (running.get() && activeLink === link) {
                val pkt = try { BmicPacket.readFromStream(input) } catch (_: Throwable) { null }
                if (pkt == null) break
                handleIncoming(pkt)
            }
            if (activeLink === link) {
                closeActiveLink()
                onConnectionChanged(false, TransportKind.NONE, "", 0.0)
            }
        }, "BrokenMic-StreamRx").apply {
            isDaemon = true
            start()
        }
    }

    private fun handleIncoming(pkt: BmicPacket) {
        lastRxMs = SystemClock.elapsedRealtime()
        when (pkt.type) {
            ProtocolConstants.TYPE_PING -> {
                sendPacket(BmicPacket.createPong(pkt.payload, nextSeq()))
                // Self-healing: extract desired role/capture state embedded in PC's 1s heartbeat!
                val roleActive = (pkt.flags and ProtocolConstants.FLAG_ROLE_ACTIVE) != 0
                val wantCapture = (pkt.flags and ProtocolConstants.FLAG_PC_WANT_CAPTURE) != 0
                if ((pkt.flags and (ProtocolConstants.FLAG_ROLE_ACTIVE or ProtocolConstants.FLAG_PC_WANT_CAPTURE)) != 0 || pkt.flags == 0) {
                    onHeartbeatFlags(roleActive, wantCapture)
                }
            }
            ProtocolConstants.TYPE_PONG -> {
                if (pkt.payload.size >= 8) {
                    val sentUs = ByteBuffer.wrap(pkt.payload).order(ByteOrder.LITTLE_ENDIAN).long
                    val nowUs = SystemClock.elapsedRealtimeNanos() / 1000L
                    val rtt = (nowUs - sentUs) / 1000.0
                    if (rtt in 0.0..5000.0) {
                        measuredRttMs = if (measuredRttMs == 0.0) rtt else measuredRttMs * 0.7 + rtt * 0.3
                        onConnectionChanged(true, currentTransport, connectedPcName, measuredRttMs)
                    }
                }
            }
            ProtocolConstants.TYPE_GOODBYE -> {
                closeActiveLink()
                onConnectionChanged(false, TransportKind.NONE, "", 0.0)
            }
            else -> onPacketFromPc(pkt)
        }
    }

    private fun closeActiveLink() {
        val link = activeLink
        activeLink = null
        try { link?.close() } catch (_: Throwable) {}
    }

    /** Checks wlan0 / allNetworks so LAN Wi-Fi is detected even when Tailscale VPN is active! */
    @Suppress("DEPRECATION")
    private fun hasWifiInterface(): Boolean {
        if (getLocalWifiSubnetPrefix() != null) return true
        return try {
            val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            cm.allNetworks.any { net ->
                cm.getNetworkCapabilities(net)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
            }
        } catch (_: Throwable) {
            false
        }
    }

    private fun registerNetworkCallback() {
        try {
            val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            val cb = object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) {
                    networkChangedFlag.set(true)
                }
                override fun onLost(network: Network) {
                    networkChangedFlag.set(true)
                }
            }
            netCallback = cb
            cm.registerNetworkCallback(NetworkRequest.Builder().build(), cb)
        } catch (_: Throwable) {}
    }

    private fun unregisterNetworkCallback() {
        try {
            val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            netCallback?.let { cm.unregisterNetworkCallback(it) }
        } catch (_: Throwable) {}
        netCallback = null
    }

    private fun nextSeq(): Int = txSeq.getAndIncrement() and 0xFFFF

    private class UdpLink(
        override val kind: TransportKind,
        private val sock: DatagramSocket,
        private val addr: InetAddress,
        private val port: Int
    ) : ActiveLink {
        override fun send(packet: BmicPacket): Boolean = try {
            val data = packet.serialize()
            sock.send(DatagramPacket(data, data.size, addr, port))
            true
        } catch (_: Throwable) {
            false
        }

        override fun close() {
            try { sock.close() } catch (_: Throwable) {}
        }
    }

    private class StreamLink(
        override val kind: TransportKind,
        private val out: OutputStream,
        private val closer: () -> Unit
    ) : ActiveLink {
        override fun send(packet: BmicPacket): Boolean = try {
            out.write(packet.serialize())
            out.flush()
            true
        } catch (_: Throwable) {
            false
        }

        override fun close() = closer()
    }
}
