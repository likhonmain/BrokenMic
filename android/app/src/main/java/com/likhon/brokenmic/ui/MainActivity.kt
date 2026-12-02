package com.likhon.brokenmic.ui

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothClass
import android.bluetooth.BluetoothManager
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.likhon.brokenmic.data.PrefsManager
import com.likhon.brokenmic.root.RootHelper
import com.likhon.brokenmic.service.BrokenMicService
import com.likhon.brokenmic.service.PhoneUiState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class MainActivity : ComponentActivity() {

    private lateinit var prefs: PrefsManager

    private val permLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = PrefsManager(this)
        requestNeededPermissions()

        setContent {
            MaterialTheme(
                colorScheme = darkColorScheme(
                    background = Color(0xFF0E1117),
                    surface = Color(0xFF161B24),
                    primary = Color(0xFF22C55E),
                    secondary = Color(0xFF38BDF8),
                    onBackground = Color(0xFFF1F5F9),
                    onSurface = Color(0xFFE2E8F0)
                )
            ) {
                BrokenMicScreen()
            }
        }
    }

    private fun requestNeededPermissions() {
        val perms = mutableListOf(Manifest.permission.RECORD_AUDIO, Manifest.permission.READ_PHONE_STATE)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            perms += Manifest.permission.BLUETOOTH_CONNECT
            perms += Manifest.permission.BLUETOOTH_SCAN
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            perms += Manifest.permission.POST_NOTIFICATIONS
        }
        permLauncher.launch(perms.toTypedArray())
    }

    private fun setMasterPower(on: Boolean) {
        prefs.masterEnabled = on
        val intent = Intent(this, BrokenMicService::class.java).apply {
            action = if (on) BrokenMicService.ACTION_START_MASTER else BrokenMicService.ACTION_STOP_MASTER
        }
        try {
            if (on) startForegroundService(intent) else startService(intent)
        } catch (t: Throwable) {
            Toast.makeText(this, "Service error: ${t.message}", Toast.LENGTH_SHORT).show()
        }
    }

    private fun notifyServiceRefresh() {
        if (prefs.masterEnabled) {
            try {
                startService(Intent(this, BrokenMicService::class.java).setAction(BrokenMicService.ACTION_REFRESH_SETTINGS))
            } catch (_: Throwable) {}
        }
    }

    @SuppressLint("MissingPermission")
    private fun getBluetoothPairingStatus(targetMac: String): Pair<Boolean, String> {
        return try {
            val bm = getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager
            val adapter = bm?.adapter ?: return false to "Bluetooth adapter unavailable"
            if (!adapter.isEnabled) return false to "Bluetooth is OFF — turn on BT for offline fallback"
            val bonded = adapter.bondedDevices ?: emptySet()
            val cleanedMac = targetMac.trim().uppercase()
            val exact = bonded.firstOrNull { cleanedMac.isNotBlank() && it.address.equals(cleanedMac, ignoreCase = true) }
            if (exact != null) return true to "Bluetooth: Paired with ${exact.name ?: exact.address} (ready)"
            val pc = bonded.firstOrNull { it.bluetoothClass?.majorDeviceClass == BluetoothClass.Device.Major.COMPUTER }
            if (pc != null) return true to "Bluetooth: Paired with PC '${pc.name ?: pc.address}' (ready)"
            false to "Bluetooth: Not paired with this PC — pair once in Windows BT Settings for offline fallback"
        } catch (_: Throwable) {
            false to "Bluetooth: Grant Nearby Devices permission to check pairing"
        }
    }

    @Composable
    private fun BrokenMicScreen() {
        val state by BrokenMicService.state.collectAsState()
        val scope = rememberCoroutineScope()

        var masterChecked by remember { mutableStateOf(prefs.masterEnabled) }
        var remoteChecked by remember { mutableStateOf(prefs.remoteTailscaleMode) }
        var codecOpus by remember { mutableStateOf(prefs.codec != "PCM16") }
        var hwNs by remember { mutableStateOf(prefs.hardwareNoiseSuppressor) }
        var overlayPill by remember { mutableStateOf(prefs.showOverlayPill) }
        var haptics by remember { mutableStateOf(prefs.hapticFeedback) }

        var lanIp by remember { mutableStateOf(prefs.pcLanIp) }
        var tsIp by remember { mutableStateOf(prefs.pcTailscaleIp) }
        var btMac by remember { mutableStateOf(prefs.pcBtMac) }

        var rootAvailable by remember { mutableStateOf<Boolean?>(null) }
        var dozeExempt by remember { mutableStateOf(false) }
        var rootMsg by remember { mutableStateOf("") }
        var btStatus by remember { mutableStateOf(getBluetoothPairingStatus(prefs.pcBtMac)) }

        LaunchedEffect(state.masterOn) {
            masterChecked = state.masterOn || prefs.masterEnabled
        }
        LaunchedEffect(state.connected, btMac) {
            if (state.connected) {
                lanIp = prefs.pcLanIp
                tsIp = prefs.pcTailscaleIp
                btMac = prefs.pcBtMac
            }
            btStatus = getBluetoothPairingStatus(btMac)
        }
        LaunchedEffect(Unit) {
            withContext(Dispatchers.IO) {
                val hasRoot = RootHelper.isRootAvailable()
                val exempt = if (hasRoot) RootHelper.isDozeWhitelisted(packageName) else false
                rootAvailable = hasRoot
                dozeExempt = exempt
            }
        }

        Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 20.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                // Header
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column {
                        Text("BrokenMic", fontSize = 26.sp, fontWeight = FontWeight.Bold, color = Color(0xFFF8FAFC))
                        Text(prefs.deviceName, fontSize = 12.sp, color = Color(0xFF94A3B8))
                    }
                    StatusChip(state)
                }

                // Giant 1-Click Master Power Card
                Card(
                    colors = CardDefaults.cardColors(
                        containerColor = if (masterChecked) Color(0xFF13261E) else Color(0xFF161B24)
                    ),
                    shape = RoundedCornerShape(16.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .border(
                            1.dp,
                            if (masterChecked) Color(0xFF22C55E) else Color(0xFF273142),
                            RoundedCornerShape(16.dp)
                        )
                ) {
                    Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    if (masterChecked) "BrokenMic ON" else "BrokenMic OFF",
                                    fontSize = 20.sp,
                                    fontWeight = FontWeight.Bold,
                                    color = Color(0xFFF8FAFC)
                                )
                                Text(
                                    state.statusDetail,
                                    fontSize = 12.sp,
                                    color = Color(0xFFCBD5E1)
                                )
                            }
                            Switch(
                                checked = masterChecked,
                                onCheckedChange = {
                                    masterChecked = it
                                    setMasterPower(it)
                                }
                            )
                        }

                        // Live mic level meter
                        val levelFrac = (state.rmsLevel * 3.5f).coerceIn(0f, 1f)
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(10.dp)
                                .clip(RoundedCornerShape(5.dp))
                                .background(Color(0xFF0B0E14))
                        ) {
                            Box(
                                modifier = Modifier
                                    .fillMaxHeight()
                                    .fillMaxWidth(if (state.isLiveStreaming) levelFrac else 0f)
                                    .background(if (state.isMuted) Color(0xFFF59E0B) else Color(0xFF22C55E))
                            )
                        }

                        // Measured real-time metrics row
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            MetricLabel("LINK", state.transport.label)
                            MetricLabel("RTT", if (state.rttMs > 0) "${"%.1f".format(state.rttMs)} ms" else "—")
                            MetricLabel("ENCODE", if (state.encodeUs > 0) "${"%.2f".format(state.encodeUs / 1000.0)} ms" else "—")
                            MetricLabel("ROLE", if (state.connected) state.role else "—")
                        }

                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Button(
                                onClick = {
                                    startService(Intent(this@MainActivity, BrokenMicService::class.java).setAction(BrokenMicService.ACTION_TOGGLE_MUTE))
                                },
                                enabled = masterChecked,
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = if (state.isMuted) Color(0xFFD97706) else Color(0xFF1F2937)
                                ),
                                modifier = Modifier.weight(1f)
                            ) {
                                Text(if (state.isMuted) "Unmute Mic" else "Mute Mic", color = Color.White)
                            }
                            Button(
                                onClick = {
                                    remoteChecked = !remoteChecked
                                    prefs.remoteTailscaleMode = remoteChecked
                                    notifyServiceRefresh()
                                },
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = if (remoteChecked) Color(0xFF0284C7) else Color(0xFF1F2937)
                                ),
                                modifier = Modifier.weight(1f)
                            ) {
                                Text(if (remoteChecked) "Tailscale: ON" else "Tailscale: OFF", color = Color.White)
                            }
                        }
                    }
                }

                // PC Pairing & Addresses Card
                SectionCard("PC CONNECTION (Auto-Discovered via BLE / Wi-Fi / Paste JSON)") {
                    OutlinedTextField(
                        value = lanIp,
                        onValueChange = { lanIp = it },
                        label = { Text("PC LAN IP (Room Wi-Fi)") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth()
                    )
                    Spacer(Modifier.height(6.dp))
                    OutlinedTextField(
                        value = tsIp,
                        onValueChange = { tsIp = it },
                        label = { Text("PC Tailscale IP (2nd Wi-Fi / Mobile Data / Outside)") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth()
                    )
                    Spacer(Modifier.height(6.dp))
                    OutlinedTextField(
                        value = btMac,
                        onValueChange = { btMac = it },
                        label = { Text("PC Bluetooth MAC (Offline RFCOMM Fallback)") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth()
                    )
                    Spacer(Modifier.height(4.dp))
                    Text(
                        btStatus.second,
                        fontSize = 11.sp,
                        color = if (btStatus.first) Color(0xFF4ADE80) else Color(0xFFFBBF24)
                    )
                    Spacer(Modifier.height(10.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(
                            onClick = {
                                prefs.pcLanIp = lanIp
                                prefs.pcTailscaleIp = tsIp
                                prefs.pcBtMac = btMac
                                notifyServiceRefresh()
                                Toast.makeText(this@MainActivity, "Saved & reconnecting...", Toast.LENGTH_SHORT).show()
                            },
                            modifier = Modifier.weight(1f)
                        ) { Text("Save & Connect", color = Color.Black) }

                        OutlinedButton(
                            onClick = {
                                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                                val txt = cm.primaryClip?.getItemAt(0)?.text?.toString() ?: ""
                                if (prefs.applyPairingJson(txt)) {
                                    lanIp = prefs.pcLanIp
                                    tsIp = prefs.pcTailscaleIp
                                    btMac = prefs.pcBtMac
                                    notifyServiceRefresh()
                                    Toast.makeText(this@MainActivity, "Paired with ${prefs.pcName}!", Toast.LENGTH_SHORT).show()
                                } else {
                                    Toast.makeText(this@MainActivity, "Copy Pairing JSON from PC app first", Toast.LENGTH_SHORT).show()
                                }
                            },
                            modifier = Modifier.weight(1f)
                        ) { Text("Paste PC JSON") }
                    }
                }

                // Preferences Card
                SectionCard("AUDIO & INDICATORS") {
                    ToggleRow("Opus 48 kHz Codec (OFF = raw PCM16)", codecOpus) {
                        codecOpus = it
                        prefs.codec = if (it) "OPUS" else "PCM16"
                        notifyServiceRefresh()
                    }
                    ToggleRow("Android Hardware Noise Suppressor", hwNs) {
                        hwNs = it
                        prefs.hardwareNoiseSuppressor = it
                        notifyServiceRefresh()
                    }
                    ToggleRow("Floating Live Pill when PC records", overlayPill) {
                        overlayPill = it
                        prefs.showOverlayPill = it
                        if (it && !Settings.canDrawOverlays(this@MainActivity)) {
                            startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
                        }
                        notifyServiceRefresh()
                    }
                    ToggleRow("Subtle Haptic Buzz on Mic Start/Stop", haptics) {
                        haptics = it
                        prefs.hapticFeedback = it
                    }
                }

                // KernelSU Root & Vector/LSPosed Card
                SectionCard("KERNELSU ROOT & LSPOSED / VECTOR HOOK") {
                    Text(
                        "Root (KernelSU): ${when (rootAvailable) { true -> "GRANTED"; false -> "Not detected"; null -> "Checking..." }}\n" +
                        "OxygenOS / Doze Whitelist: ${if (dozeExempt) "Active" else "Not applied"}\n" +
                        "LSPosed Pre-Emptive Yield Hook: ${if (state.hookConfirmedAlive) "ACTIVE (Verified)" else "Enable in Vector/LSPosed for System Framework"}\n" +
                        (if (state.lastYieldReleaseUs > 0) "Last Yield Release Time: ${"%.2f".format(state.lastYieldReleaseUs / 1000.0)} ms\n" else "") +
                        rootMsg,
                        fontFamily = FontFamily.Monospace,
                        fontSize = 11.5.sp,
                        color = Color(0xFFCBD5E1)
                    )
                    Spacer(Modifier.height(8.dp))
                    Button(
                        onClick = {
                            scope.launch {
                                val res = withContext(Dispatchers.IO) { RootHelper.applyRootOptimizations(packageName) }
                                dozeExempt = withContext(Dispatchers.IO) { RootHelper.isDozeWhitelisted(packageName) }
                                rootMsg = if (res.ok) "Root optimizations & permissions applied!" else "Root setup: ${res.output}"
                            }
                        },
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Text("Apply 1-Tap KernelSU Root Optimizations", color = Color.Black)
                    }
                }
            }
        }
    }

    @Composable
    private fun StatusChip(state: PhoneUiState) {
        val (bg, txt) = when {
            !state.masterOn -> Color(0xFF334155) to "OFF"
            state.isYielded -> Color(0xFFB45309) to "YIELDED"
            state.isMuted -> Color(0xFFB45309) to "MUTED"
            state.isLiveStreaming -> Color(0xFF15803D) to "LIVE"
            state.connected -> Color(0xFF0369A1) to "STANDBY"
            else -> Color(0xFF475569) to "ARMED"
        }
        Box(
            modifier = Modifier
                .clip(CircleShape)
                .background(bg)
                .padding(horizontal = 12.dp, vertical = 5.dp)
        ) {
            Text(txt, color = Color.White, fontSize = 11.sp, fontWeight = FontWeight.Bold)
        }
    }

    @Composable
    private fun MetricLabel(label: String, value: String) {
        Column {
            Text(label, fontSize = 10.sp, color = Color(0xFF64748B))
            Text(value, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, color = Color(0xFFF1F5F9), fontFamily = FontFamily.Monospace)
        }
    }

    @Composable
    private fun SectionCard(title: String, content: @Composable ColumnScope.() -> Unit) {
        Card(
            colors = CardDefaults.cardColors(containerColor = Color(0xFF161B24)),
            shape = RoundedCornerShape(14.dp),
            modifier = Modifier
                .fillMaxWidth()
                .border(1.dp, Color(0xFF242C3D), RoundedCornerShape(14.dp))
        ) {
            Column(modifier = Modifier.padding(14.dp)) {
                Text(title, fontSize = 11.sp, fontWeight = FontWeight.Bold, color = Color(0xFF94A3B8))
                Spacer(Modifier.height(8.dp))
                content()
            }
        }
    }

    @Composable
    private fun ToggleRow(label: String, checked: Boolean, onChanged: (Boolean) -> Unit) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(vertical = 3.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(label, fontSize = 13.sp, color = Color(0xFFE2E8F0), modifier = Modifier.weight(1f))
            Switch(checked = checked, onCheckedChange = onChanged)
        }
    }
}
