package com.likhon.brokenmic.service

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.BatteryManager
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.likhon.brokenmic.R
import com.likhon.brokenmic.audio.MicCaptureEngine
import com.likhon.brokenmic.audio.MicYieldCoordinator
import com.likhon.brokenmic.ble.BleBeaconScanner
import com.likhon.brokenmic.data.PrefsManager
import com.likhon.brokenmic.protocol.BmicPacket
import com.likhon.brokenmic.protocol.ProtocolConstants
import com.likhon.brokenmic.root.RootHelper
import com.likhon.brokenmic.transport.TransportKind
import com.likhon.brokenmic.transport.TransportManager
import com.likhon.brokenmic.ui.MainActivity
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject

data class PhoneUiState(
    val masterOn: Boolean = false,
    val connected: Boolean = false,
    val transport: TransportKind = TransportKind.NONE,
    val pcName: String = "",
    val role: String = "STANDBY",
    val pcRequestedCapture: Boolean = false,
    val isLiveStreaming: Boolean = false,
    val isMuted: Boolean = false,
    val isYielded: Boolean = false,
    val yieldedBy: String = "",
    val hookConfirmedAlive: Boolean = false,
    val lastYieldReleaseUs: Long = 0L,
    val rttMs: Double = 0.0,
    val encodeUs: Long = 0L,
    val rmsLevel: Float = 0f,
    val remoteMode: Boolean = false,
    val micFgsArmed: Boolean = false,
    val bgMicBlockedHint: Boolean = false,
    val statusDetail: String = "BrokenMic is OFF"
)

class BrokenMicService : Service() {

    companion object {
        const val ACTION_START_MASTER = "com.likhon.brokenmic.START_MASTER"
        const val ACTION_STOP_MASTER = "com.likhon.brokenmic.STOP_MASTER"
        const val ACTION_TOGGLE_MUTE = "com.likhon.brokenmic.TOGGLE_MUTE"
        const val ACTION_BLE_WAKE = "com.likhon.brokenmic.BLE_WAKE"
        const val ACTION_REFRESH_SETTINGS = "com.likhon.brokenmic.REFRESH_SETTINGS"
        const val ACTION_ARM_MIC_FROM_UI = "com.likhon.brokenmic.ARM_MIC_FROM_UI"
        const val EXTRA_FROM_USER_ACTION = "from_user_action"

        private const val CHANNEL_ID = "brokenmic_live_channel"
        private const val NOTIF_ID = 48701

        private val _state = MutableStateFlow(PhoneUiState())
        val state: StateFlow<PhoneUiState> = _state
    }

    private lateinit var prefs: PrefsManager
    private lateinit var captureEngine: MicCaptureEngine
    private lateinit var yieldCoordinator: MicYieldCoordinator
    private lateinit var transportManager: TransportManager
    private lateinit var overlayPill: LiveOverlayPill

    private var wakeLock: PowerManager.WakeLock? = null
    private var standbyWakeLock: PowerManager.WakeLock? = null
    private var wakeBurstLock: PowerManager.WakeLock? = null
    private var wifiLock: WifiManager.WifiLock? = null
    @Volatile private var rootOptAppliedThisRun = false

    private val captureLock = Any()
    @Volatile private var pcWantsCapture = false
    @Volatile private var assignedRole = "STANDBY"
    @Volatile private var pcCaptureReason = ""
    @Volatile private var phoneMuted = false
    @Volatile private var lastNotifUpdateMs = 0L
    @Volatile private var lastNotifSignature = ""
    @Volatile private var lastStatusPushMs = 0L
    @Volatile private var micFgsCurrentlyHeld = false
    @Volatile private var bgMicBlockedByOs = false

    override fun onCreate() {
        super.onCreate()
        prefs = PrefsManager(this)
        ensureNotificationChannel()

        overlayPill = LiveOverlayPill(this) {
            toggleMute()
        }

        captureEngine = MicCaptureEngine(
            onEncodedPacket = { pkt, rms, encUs ->
                transportManager.sendPacket(pkt)
                val cur = _state.value
                _state.value = cur.copy(rmsLevel = rms, encodeUs = encUs)
                if (prefs.showOverlayPill && cur.isLiveStreaming) {
                    val lbl = if (phoneMuted) "PC Mic MUTED" else "PC Mic LIVE • ${cur.transport.label}"
                    overlayPill.update(true, lbl, phoneMuted, rms)
                }
                val now = System.currentTimeMillis()
                if (now - lastStatusPushMs > 2500L) {
                    lastStatusPushMs = now
                    pushPhoneStatus(encUs)
                }
            },
            onCaptureError = { err ->
                sendErrorStatus(err)
                updateState { copy(isLiveStreaming = false, statusDetail = err) }
                refreshNotification(force = true)
            }
        )

        yieldCoordinator = MicYieldCoordinator(
            context = this,
            onImmediateRelease = {
                val us = captureEngine.stopAndReleaseSync()
                releaseStreamLocks()
                overlayPill.hide()
                us
            },
            onYieldStateChanged = { yielded, byApp ->
                updateState {
                    copy(
                        isYielded = yielded,
                        yieldedBy = byApp,
                        lastYieldReleaseUs = yieldCoordinator.lastYieldReleaseUs
                    )
                }
                applyEffectiveCaptureState()
                pushPhoneStatus(captureEngine.lastEncodeUs)
            },
            onHookConfirmedAlive = {
                updateState { copy(hookConfirmedAlive = true) }
            }
        )

        transportManager = TransportManager(
            context = this,
            prefs = prefs,
            onPacketFromPc = { pkt -> handlePcPacket(pkt) },
            onHeartbeatFlags = { roleActive, wantCapture ->
                // Self-healing sync on every 1s PC PING so dropped UDP CMD_CAPTURE never leaves phone stuck in Standby!
                val newRole = if (roleActive) "ACTIVE" else "STANDBY"
                val stateChanged = (assignedRole != newRole) || (pcWantsCapture != wantCapture)
                assignedRole = newRole
                pcWantsCapture = wantCapture
                if (wantCapture && yieldCoordinator.isYielded()) {
                    yieldCoordinator.refreshSystemCallState()
                }
                val shouldBeStreaming = prefs.masterEnabled && roleActive && wantCapture && !yieldCoordinator.isYielded()
                if (stateChanged || (shouldBeStreaming && !captureEngine.isCapturing && !bgMicBlockedByOs)) {
                    updateState { copy(role = assignedRole, pcRequestedCapture = pcWantsCapture) }
                    applyEffectiveCaptureState()
                    pushPhoneStatus(captureEngine.lastEncodeUs)
                }
            },
            onConnectionChanged = { connected, transport, pcName, rtt ->
                if (connected && prefs.masterEnabled) {
                    // Hold lightweight Standby PARTIAL_WAKE_LOCK strictly while linked to PC
                    // so Android never suspends UDP heartbeat/CMD_CAPTURE when the screen turns off.
                    // Released immediately whenever disconnected (away from room) -> 0% remote drain!
                    acquireStandbyWakeLock()
                } else {
                    releaseStandbyWakeLock()
                    pcWantsCapture = false
                    assignedRole = "STANDBY"
                    applyEffectiveCaptureState()
                }
                updateState {
                    copy(
                        connected = connected,
                        transport = transport,
                        pcName = pcName,
                        rttMs = rtt,
                        statusDetail = buildStatusSummary(connected, transport, pcName)
                    )
                }
                refreshNotification(force = false)
            },
            onWakeSignal = {
                acquireWakeBurst(12_000L)
            }
        )
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP_MASTER -> {
                turnMasterOff()
                return START_NOT_STICKY
            }
            ACTION_TOGGLE_MUTE -> {
                toggleMute()
                return START_STICKY
            }
            ACTION_BLE_WAKE -> {
                if (!prefs.masterEnabled) {
                    stopSelf()
                    return START_NOT_STICKY
                }
                acquireWakeBurst(12_000L)
                startStandbyForeground()
                val lanIp = intent.getStringExtra("lanIp") ?: ""
                val udpPort = intent.getIntExtra("udpPort", ProtocolConstants.DEFAULT_UDP_PORT)
                ensureMasterRunning()
                transportManager.notifyBleBeaconSeen(lanIp, udpPort)
                return START_STICKY
            }
            ACTION_ARM_MIC_FROM_UI -> {
                if (!prefs.masterEnabled) return START_NOT_STICKY
                startStandbyForeground(fromUserAction = true)
                ensureMasterRunning()
                applyEffectiveCaptureState()
                refreshNotification(force = true)
                return START_STICKY
            }
            ACTION_REFRESH_SETTINGS -> {
                captureEngine.codec = prefs.codec
                captureEngine.useHardwareNs = prefs.hardwareNoiseSuppressor
                updateState { copy(remoteMode = prefs.remoteTailscaleMode) }
                if (!prefs.showOverlayPill) overlayPill.hide()
                if (prefs.masterEnabled) transportManager.triggerImmediateReconnect()
                return START_STICKY
            }
            else -> {
                // ACTION_START_MASTER or system restart
                val fromUser = intent?.getBooleanExtra(EXTRA_FROM_USER_ACTION, false) == true
                prefs.masterEnabled = true
                startStandbyForeground(fromUserAction = fromUser)
                ensureMasterRunning()
                return START_STICKY
            }
        }
    }

    private fun ensureMasterRunning() {
        captureEngine.codec = prefs.codec
        captureEngine.useHardwareNs = prefs.hardwareNoiseSuppressor
        yieldCoordinator.start()
        BleBeaconScanner.startPassiveScan(this)
        transportManager.start()
        if (!rootOptAppliedThisRun) {
            rootOptAppliedThisRun = true
            Thread({
                try {
                    val hasRoot = RootHelper.isRootAvailable()
                    prefs.rootDetectedCached = hasRoot
                    if (hasRoot) {
                        RootHelper.applyRootOptimizations(packageName)
                        synchronized(captureLock) {
                            if (micFgsCurrentlyHeld && !captureEngine.isCapturing) {
                                demoteToStandbyForeground()
                            }
                        }
                    }
                } catch (_: Throwable) {}
            }, "BrokenMic-RootOpt").apply {
                isDaemon = true
                start()
            }
        }
        updateState {
            copy(
                masterOn = true,
                remoteMode = prefs.remoteTailscaleMode,
                statusDetail = if (connected) statusDetail else "Searching for PC (USB / Wi-Fi / Tailscale / BT)..."
            )
        }
        BrokenMicTileService.requestTileUpdate(this)
        refreshNotification(force = true)
    }

    private fun turnMasterOff() {
        prefs.masterEnabled = false
        pcWantsCapture = false
        assignedRole = "STANDBY"
        micFgsCurrentlyHeld = false
        bgMicBlockedByOs = false
        captureEngine.stopAndReleaseSync()
        releaseStreamLocks()
        releaseStandbyWakeLock()
        releaseWakeBurst()
        overlayPill.hide()
        BleBeaconScanner.stopPassiveScan(this)
        transportManager.stop("USER_OFF")
        yieldCoordinator.stop()
        _state.value = PhoneUiState(
            masterOn = false,
            remoteMode = prefs.remoteTailscaleMode,
            hookConfirmedAlive = yieldCoordinator.hookAlive,
            statusDetail = "BrokenMic is OFF"
        )
        BrokenMicTileService.requestTileUpdate(this)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun toggleMute() {
        phoneMuted = !phoneMuted
        captureEngine.setMuted(phoneMuted)
        updateState { copy(isMuted = phoneMuted) }
        pushPhoneStatus(captureEngine.lastEncodeUs)
        refreshNotification(force = true)
    }

    private fun handlePcPacket(pkt: BmicPacket) {
        when (pkt.type) {
            ProtocolConstants.TYPE_HELLO_ACK -> {
                val j = pkt.payloadAsJson() ?: return
                assignedRole = j.optString("role", "ACTIVE")
                pcWantsCapture = j.optBoolean("captureActive", false)
                pcCaptureReason = ""
                if (pcWantsCapture && yieldCoordinator.isYielded()) {
                    yieldCoordinator.refreshSystemCallState()
                }
                updateState { copy(role = assignedRole, pcRequestedCapture = pcWantsCapture) }
                applyEffectiveCaptureState()
                pushPhoneStatus(captureEngine.lastEncodeUs)
            }
            ProtocolConstants.TYPE_CMD_CAPTURE -> {
                val j = pkt.payloadAsJson() ?: return
                assignedRole = j.optString("role", assignedRole)
                pcWantsCapture = j.optBoolean("capture", false)
                pcCaptureReason = j.optString("reason", "")
                if (pcWantsCapture && yieldCoordinator.isYielded()) {
                    yieldCoordinator.refreshSystemCallState()
                }
                updateState { copy(role = assignedRole, pcRequestedCapture = pcWantsCapture) }
                applyEffectiveCaptureState()
                pushPhoneStatus(captureEngine.lastEncodeUs)
            }
        }
    }

    private fun applyEffectiveCaptureState() = synchronized(captureLock) {
        val shouldStream = prefs.masterEnabled
                && transportManager.isConnected
                && assignedRole.equals("ACTIVE", ignoreCase = true)
                && pcWantsCapture
                && !yieldCoordinator.isYielded()

        val wasStreaming = captureEngine.isCapturing
        if (shouldStream && !wasStreaming) {
            if (!promoteToMicrophoneForeground()) {
                return@synchronized
            }
            acquireStreamLocks()
            val ok = captureEngine.start()
            if (ok) {
                bgMicBlockedByOs = false
                vibrateSubtle(isStart = true)
                updateState {
                    copy(
                        isLiveStreaming = true,
                        bgMicBlockedHint = false,
                        statusDetail = buildStatusSummary(connected, transport, pcName)
                    )
                }
                if (prefs.showOverlayPill) {
                    overlayPill.update(true, "PC Mic LIVE • ${transportManager.currentTransport.label}", phoneMuted, 0f)
                }
            } else {
                releaseStreamLocks()
                demoteToStandbyForeground()
            }
            refreshNotification(force = true)
        } else if (!shouldStream && wasStreaming) {
            captureEngine.stopAndReleaseSync()
            releaseStreamLocks()
            overlayPill.hide()
            demoteToStandbyForeground()
            vibrateSubtle(isStart = false)
            updateState {
                copy(
                    isLiveStreaming = false,
                    rmsLevel = 0f,
                    statusDetail = buildStatusSummary(connected, transport, pcName)
                )
            }
            refreshNotification(force = true)
        } else if (!shouldStream) {
            overlayPill.hide()
            updateState {
                copy(
                    isLiveStreaming = false,
                    rmsLevel = 0f,
                    statusDetail = buildStatusSummary(connected, transport, pcName)
                )
            }
            refreshNotification(force = false)
        }
    }

    /**
     * Rooted / LSPosed phones use BrokenMicHook to promote/demote seamlessly on demand -> keep original path 100% untouched.
     * Non-rooted Android 14-16 phones MUST hold FOREGROUND_SERVICE_TYPE_MICROPHONE from when the user taps Power ON,
     * otherwise Android blocks background promotion when Windows Auto On-Demand requests the mic later.
     */
    private fun shouldKeepMicFgsInStandby(): Boolean =
        !prefs.rootDetectedCached && !yieldCoordinator.hookAlive

    private fun hasRecordAudioPermission(): Boolean =
        ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED

    private fun startStandbyForeground(fromUserAction: Boolean = false) {
        val notif = buildNotification()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R &&
            shouldKeepMicFgsInStandby() &&
            hasRecordAudioPermission() &&
            (fromUserAction || micFgsCurrentlyHeld)
        ) {
            try {
                startForeground(
                    NOTIF_ID,
                    notif,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE or ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE
                )
                micFgsCurrentlyHeld = true
                bgMicBlockedByOs = false
                updateState { copy(micFgsArmed = true, bgMicBlockedHint = false) }
                return
            } catch (t: Throwable) {
                android.util.Log.w("BrokenMic", "Non-root standby mic FGS arm deferred: ${t.message}")
            }
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            try {
                startForeground(NOTIF_ID, notif, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
            } catch (_: Throwable) {
                startForeground(NOTIF_ID, notif)
            }
        } else {
            startForeground(NOTIF_ID, notif)
        }
        if (!shouldKeepMicFgsInStandby()) {
            micFgsCurrentlyHeld = false
        }
    }

    private fun promoteToMicrophoneForeground(): Boolean {
        if (!hasRecordAudioPermission()) {
            bgMicBlockedByOs = true
            updateState {
                copy(
                    micFgsArmed = false,
                    bgMicBlockedHint = true,
                    isLiveStreaming = false,
                    statusDetail = "Grant Microphone permission inside BrokenMic"
                )
            }
            sendErrorStatus("Microphone permission not granted on phone")
            refreshNotification(force = true)
            return false
        }

        val notif = buildNotification()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            // On non-root where MICROPHONE FGS is already held from UI start, no risky background re-promotion needed!
            if (shouldKeepMicFgsInStandby() && micFgsCurrentlyHeld) {
                bgMicBlockedByOs = false
                return true
            }
            return try {
                startForeground(
                    NOTIF_ID,
                    notif,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE or ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE
                )
                micFgsCurrentlyHeld = true
                bgMicBlockedByOs = false
                updateState { copy(micFgsArmed = true, bgMicBlockedHint = false) }
                true
            } catch (t: Throwable) {
                android.util.Log.w("BrokenMic", "promoteToMicrophoneForeground blocked by OS: ${t.message}")
                if (shouldKeepMicFgsInStandby()) {
                    // Android 14-16 blocked background mic promotion on non-root!
                    // Avoid starting a silently-muted AudioRecord (which would trigger false "Another App" yield).
                    micFgsCurrentlyHeld = false
                    bgMicBlockedByOs = true
                    updateState {
                        copy(
                            micFgsArmed = false,
                            bgMicBlockedHint = true,
                            isLiveStreaming = false,
                            statusDetail = "Tap to open BrokenMic once to arm background mic"
                        )
                    }
                    sendErrorStatus("Open BrokenMic on phone once to arm background mic")
                    refreshNotification(force = true)
                    false
                } else {
                    try { startForeground(NOTIF_ID, notif) } catch (_: Throwable) {}
                    true
                }
            }
        }
        micFgsCurrentlyHeld = true
        return true
    }

    private fun demoteToStandbyForeground() {
        // CRITICAL FOR NON-ROOT AUTO ON-DEMAND:
        // On non-rooted Android 14-16, keep FOREGROUND_SERVICE_TYPE_MICROPHONE attached in Standby
        // (AudioRecord is stopped & released -> mic hardware 100% closed, no green dot, zero drain)
        // so subsequent Windows Auto On-Demand requests wake Standby -> LIVE reliably in the background.
        // On rooted / LSPosed phones, demote back to CONNECTED_DEVICE exactly as before.
        if (shouldKeepMicFgsInStandby() && micFgsCurrentlyHeld) {
            refreshNotification(force = true)
            return
        }
        micFgsCurrentlyHeld = false
        startStandbyForeground(fromUserAction = false)
    }

    private fun acquireStandbyWakeLock() {
        try {
            if (standbyWakeLock == null) {
                val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
                standbyWakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "BrokenMic::StandbyLinkLock").apply {
                    setReferenceCounted(false)
                }
            }
            standbyWakeLock?.acquire(12 * 60 * 60 * 1000L)
        } catch (_: Throwable) {}
    }

    private fun releaseStandbyWakeLock() {
        try { if (standbyWakeLock?.isHeld == true) standbyWakeLock?.release() } catch (_: Throwable) {}
    }

    private fun acquireWakeBurst(durationMs: Long) {
        try {
            if (wakeBurstLock == null) {
                val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
                wakeBurstLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "BrokenMic::WakeBurst").apply {
                    setReferenceCounted(false)
                }
            }
            wakeBurstLock?.acquire(durationMs)
        } catch (_: Throwable) {}
    }

    private fun releaseWakeBurst() {
        try { if (wakeBurstLock?.isHeld == true) wakeBurstLock?.release() } catch (_: Throwable) {}
    }

    private fun acquireStreamLocks() {
        try {
            if (wakeLock == null) {
                val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
                wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "BrokenMic::CaptureWakeLock")
            }
            if (wakeLock?.isHeld == false) wakeLock?.acquire(4 * 60 * 60 * 1000L)
        } catch (_: Throwable) {}

        try {
            if (wifiLock == null) {
                val wm = applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
                @Suppress("DEPRECATION")
                val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q)
                    WifiManager.WIFI_MODE_FULL_LOW_LATENCY else WifiManager.WIFI_MODE_FULL_HIGH_PERF
                wifiLock = wm.createWifiLock(mode, "BrokenMic::LowLatencyWifi")
            }
            if (wifiLock?.isHeld == false) wifiLock?.acquire()
        } catch (_: Throwable) {}
    }

    private fun releaseStreamLocks() {
        try { if (wakeLock?.isHeld == true) wakeLock?.release() } catch (_: Throwable) {}
        try { if (wifiLock?.isHeld == true) wifiLock?.release() } catch (_: Throwable) {}
    }

    private fun vibrateSubtle(isStart: Boolean) {
        if (!prefs.hapticFeedback) return
        try {
            val vib = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                (getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as VibratorManager).defaultVibrator
            } else {
                @Suppress("DEPRECATION")
                getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
            }
            if (isStart) {
                vib.vibrate(VibrationEffect.createOneShot(25, 110))
            } else {
                vib.vibrate(VibrationEffect.createWaveform(longArrayOf(0, 15, 45, 15), intArrayOf(0, 80, 0, 80), -1))
            }
        } catch (_: Throwable) {}
    }

    private fun pushPhoneStatus(encodeUs: Long) {
        val stateName = when {
            yieldCoordinator.isYielded() -> "YIELDED"
            phoneMuted -> "MUTED"
            captureEngine.isCapturing -> "STREAMING"
            else -> "IDLE"
        }
        val bat = try {
            val bm = getSystemService(Context.BATTERY_SERVICE) as BatteryManager
            bm.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY)
        } catch (_: Throwable) { -1 }

        val json = JSONObject()
            .put("state", stateName)
            .put("yieldedBy", yieldCoordinator.yieldReason())
            .put("batteryPct", bat)
            .put("encodeUs", encodeUs)
            .put("detail", "")
        transportManager.sendPacket(BmicPacket.createJson(ProtocolConstants.TYPE_STATUS, json))
    }

    private fun sendErrorStatus(detail: String) {
        val json = JSONObject()
            .put("state", "ERROR")
            .put("detail", detail)
        transportManager.sendPacket(BmicPacket.createJson(ProtocolConstants.TYPE_STATUS, json))
    }

    private fun buildStatusSummary(connected: Boolean, transport: TransportKind, pcName: String): String {
        val target = pcName.ifBlank { "PC" }
        return when {
            !prefs.masterEnabled -> "BrokenMic is OFF"
            !connected -> "Waiting for PC nearby..."
            bgMicBlockedByOs -> "Tap to open BrokenMic once to arm background mic"
            yieldCoordinator.isYielded() -> "Paused — ${yieldCoordinator.yieldReason()} using mic"
            phoneMuted -> "Muted • Connected to $target (${transport.label})"
            captureEngine.isCapturing -> {
                val appPart = if (pcCaptureReason.isNotBlank()) " → $pcCaptureReason" else ""
                "LIVE • Streaming to $target (${transport.label})$appPart"
            }
            !assignedRole.equals("ACTIVE", ignoreCase = true) -> "Standby — Another phone is active on $target"
            else -> "Standby • $target (${transport.label}) — Phone mic FREE"
        }
    }

    private fun ensureNotificationChannel() {
        val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        val ch = NotificationChannel(CHANNEL_ID, "BrokenMic Live Status", NotificationManager.IMPORTANCE_LOW).apply {
            description = "Shows whether BrokenMic is in Standby, LIVE streaming, or Paused"
            setShowBadge(false)
        }
        nm.createNotificationChannel(ch)
    }

    private fun buildNotification(): Notification {
        val st = _state.value
        val openIntent = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val muteIntent = PendingIntent.getService(
            this, 1, Intent(this, BrokenMicService::class.java).setAction(ACTION_TOGGLE_MUTE),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val offIntent = PendingIntent.getService(
            this, 2, Intent(this, BrokenMicService::class.java).setAction(ACTION_STOP_MASTER),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )

        val title = when {
            st.bgMicBlockedHint -> "BrokenMic — Tap Once to Arm Mic"
            st.isYielded -> "BrokenMic PAUSED (${st.yieldedBy})"
            st.isMuted -> "BrokenMic MUTED"
            st.isLiveStreaming -> "BrokenMic LIVE → ${st.pcName.ifBlank { "PC" }}"
            st.connected -> "BrokenMic Standby (Mic Free)"
            else -> "BrokenMic Armed (Waiting for PC)"
        }

        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_stat_brokenmic)
            .setContentTitle(title)
            .setContentText(st.statusDetail)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(openIntent)
            .addAction(0, if (phoneMuted) "Unmute" else "Mute", muteIntent)
            .addAction(0, "Turn Off", offIntent)
            .build()
    }

    private fun refreshNotification(force: Boolean) {
        val st = _state.value
        val sig = "${st.bgMicBlockedHint}|${st.isYielded}|${st.isMuted}|${st.isLiveStreaming}|${st.connected}|${st.statusDetail}|$phoneMuted"
        val now = System.currentTimeMillis()
        if (!force && sig == lastNotifSignature) return
        if (!force && now - lastNotifUpdateMs < 900L) return
        lastNotifSignature = sig
        lastNotifUpdateMs = now
        try {
            val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            nm.notify(NOTIF_ID, buildNotification())
        } catch (_: Throwable) {}
    }

    private fun updateState(transform: PhoneUiState.() -> PhoneUiState) {
        _state.value = _state.value.transform()
    }

    override fun onDestroy() {
        micFgsCurrentlyHeld = false
        bgMicBlockedByOs = false
        captureEngine.stopAndReleaseSync()
        releaseStreamLocks()
        releaseStandbyWakeLock()
        releaseWakeBurst()
        overlayPill.hide()
        transportManager.stop("SERVICE_DESTROY")
        yieldCoordinator.stop()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null
}
