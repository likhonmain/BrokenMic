package com.likhon.brokenmic.ui

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothClass
import android.bluetooth.BluetoothManager
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.likhon.brokenmic.BuildConfig
import com.likhon.brokenmic.data.PrefsManager
import com.likhon.brokenmic.root.RootHelper
import com.likhon.brokenmic.service.BrokenMicService
import com.likhon.brokenmic.service.PhoneUiState
import com.likhon.brokenmic.transport.TransportKind
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class MainActivity : ComponentActivity() {

    private lateinit var prefs: PrefsManager
    private var resumeTick by mutableIntStateOf(0)

    private val permLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) {
        resumeTick++
        if (prefs.masterEnabled && !prefs.rootDetectedCached && hasRecordAudioPermission() && !BrokenMicService.state.value.micFgsArmed) {
            armBackgroundMicFromUi()
        }
    }

    override fun onResume() {
        super.onResume()
        resumeTick++
        // On non-rooted devices, silently arm the background microphone pass whenever the user opens BrokenMic
        // (for example after a phone reboot or if Android cleared the background mic capability).
        // Rooted devices (prefs.rootDetectedCached == true) skip this completely and keep their original path!
        if (prefs.masterEnabled && !prefs.rootDetectedCached && hasRecordAudioPermission() && !BrokenMicService.state.value.micFgsArmed) {
            armBackgroundMicFromUi()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        prefs = PrefsManager(this)
        requestNeededPermissions()

        setContent {
            var themeId by remember { mutableStateOf(prefs.themeId) }
            var fontId by remember { mutableStateOf(prefs.fontId) }
            var accentHex by remember { mutableStateOf(prefs.accentHex) }

            BrokenMicTheme(
                themeId = themeId,
                fontId = fontId,
                accentHex = accentHex
            ) {
                val p = LocalBmPalette.current
                val isLight = p.isLight
                SideEffect {
                    enableEdgeToEdge(
                        statusBarStyle = if (isLight) {
                            SystemBarStyle.light(android.graphics.Color.TRANSPARENT, android.graphics.Color.TRANSPARENT)
                        } else {
                            SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
                        },
                        navigationBarStyle = if (isLight) {
                            SystemBarStyle.light(android.graphics.Color.TRANSPARENT, android.graphics.Color.TRANSPARENT)
                        } else {
                            SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
                        }
                    )
                }

                BrokenMicStudioScreen(
                    themeId = themeId,
                    fontId = fontId,
                    accentHex = accentHex,
                    onThemeChange = { next ->
                        themeId = next
                        prefs.themeId = next
                    },
                    onFontChange = { next ->
                        fontId = next
                        prefs.fontId = next
                    },
                    onAccentChange = { next ->
                        accentHex = next
                        prefs.accentHex = next
                    }
                )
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

    private fun hasRecordAudioPermission(): Boolean =
        ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED

    private fun isBatteryUnrestricted(): Boolean {
        return try {
            val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
            pm.isIgnoringBatteryOptimizations(packageName)
        } catch (_: Throwable) {
            false
        }
    }

    @SuppressLint("BatteryLife")
    private fun requestIgnoreBatteryOptimizations() {
        try {
            startActivity(
                Intent(
                    Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                    Uri.parse("package:$packageName")
                )
            )
        } catch (_: Throwable) {
            openAppInfoSettings()
        }
    }

    private fun openAppInfoSettings() {
        try {
            startActivity(
                Intent(
                    Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    Uri.parse("package:$packageName")
                )
            )
        } catch (_: Throwable) {
            Toast.makeText(this, "Open Android Settings > Apps > BrokenMic", Toast.LENGTH_LONG).show()
        }
    }

    private fun armBackgroundMicFromUi() {
        if (!prefs.masterEnabled || !hasRecordAudioPermission()) return
        val intent = Intent(this, BrokenMicService::class.java).apply {
            action = BrokenMicService.ACTION_ARM_MIC_FROM_UI
            putExtra(BrokenMicService.EXTRA_FROM_USER_ACTION, true)
        }
        try {
            startForegroundService(intent)
        } catch (_: Throwable) {}
    }

    private fun setMasterPower(on: Boolean) {
        prefs.masterEnabled = on
        val intent = Intent(this, BrokenMicService::class.java).apply {
            action = if (on) BrokenMicService.ACTION_START_MASTER else BrokenMicService.ACTION_STOP_MASTER
            if (on) putExtra(BrokenMicService.EXTRA_FROM_USER_ACTION, true)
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
            if (!adapter.isEnabled) return false to "Bluetooth is OFF — enable BT for offline fallback"
            val bonded = adapter.bondedDevices ?: emptySet()
            val cleanedMac = targetMac.trim().uppercase()
            val exact = bonded.firstOrNull { cleanedMac.isNotBlank() && it.address.equals(cleanedMac, ignoreCase = true) }
            if (exact != null) return true to "Bluetooth paired with ${exact.name ?: exact.address} (ready)"
            val pc = bonded.firstOrNull { it.bluetoothClass?.majorDeviceClass == BluetoothClass.Device.Major.COMPUTER }
            if (pc != null) return true to "Bluetooth paired with PC '${pc.name ?: pc.address}' (ready)"
            false to "Not paired with this PC — pair once in Windows BT Settings"
        } catch (_: Throwable) {
            false to "Grant Nearby Devices permission to verify BT pairing"
        }
    }

    private fun openExternalUrl(url: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        } catch (_: Throwable) {
            Toast.makeText(this, url, Toast.LENGTH_SHORT).show()
        }
    }

    @Composable
    private fun BrokenMicStudioScreen(
        themeId: String,
        fontId: String,
        accentHex: String,
        onThemeChange: (String) -> Unit,
        onFontChange: (String) -> Unit,
        onAccentChange: (String) -> Unit
    ) {
        val p = LocalBmPalette.current
        val state by BrokenMicService.state.collectAsState()
        val scope = rememberCoroutineScope()

        var selectedTab by remember { mutableIntStateOf(0) }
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
        var hasMicPerm by remember { mutableStateOf(hasRecordAudioPermission()) }
        var batteryUnrestricted by remember { mutableStateOf(isBatteryUnrestricted()) }
        var overlayGranted by remember { mutableStateOf(Settings.canDrawOverlays(this@MainActivity)) }

        LaunchedEffect(state.masterOn) {
            masterChecked = state.masterOn || prefs.masterEnabled
        }
        LaunchedEffect(resumeTick) {
            hasMicPerm = hasRecordAudioPermission()
            batteryUnrestricted = isBatteryUnrestricted()
            overlayGranted = Settings.canDrawOverlays(this@MainActivity)
            btStatus = getBluetoothPairingStatus(btMac)
            if (rootAvailable == false) {
                dozeExempt = batteryUnrestricted
            }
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
                prefs.rootDetectedCached = hasRoot
                val exempt = if (hasRoot) RootHelper.isDozeWhitelisted(packageName) else isBatteryUnrestricted()
                rootAvailable = hasRoot
                dozeExempt = exempt
            }
        }

        val pageTitle = when (selectedTab) {
            0 -> "BrokenMic"
            1 -> "Connect"
            else -> "Settings"
        }
        val pageSubtitle = when (selectedTab) {
            0 -> prefs.deviceName
            1 -> state.pcName.ifBlank { prefs.pcName.ifBlank { "Workstation endpoints" } }
            else -> "Audio, Shield & Studio Appearance"
        }

        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(p.bg)
        ) {
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .statusBarsPadding()
            ) {
                // Apple-HIG Large Title Header + Semantic Status Pill
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(start = 20.dp, end = 18.dp, top = 14.dp, bottom = 10.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 10.dp)) {
                        Text(
                            text = pageTitle,
                            fontSize = 30.sp,
                            fontWeight = FontWeight.Bold,
                            letterSpacing = (-0.7).sp,
                            color = p.textPrimary,
                            maxLines = 1
                        )
                        Text(
                            text = pageSubtitle,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.Medium,
                            color = p.textSecondary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(top = 1.dp)
                        )
                    }
                    StatusPillForState(state, masterChecked)
                }

                // Directional Spring Animated Tab Content
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxWidth()
                ) {
                    AnimatedContent(
                        targetState = selectedTab,
                        transitionSpec = {
                            val dir = if (targetState > initialState) 1 else -1
                            val springSlide = spring<IntOffset>(dampingRatio = 0.86f, stiffness = 430f)
                            (slideInHorizontally(springSlide) { w -> (w * 0.16f * dir).toInt() } + fadeIn(tween(210)))
                                .togetherWith(
                                    slideOutHorizontally(springSlide) { w -> (-w * 0.12f * dir).toInt() } + fadeOut(tween(150))
                                )
                        },
                        label = "TabDirectionalSpring"
                    ) { tab ->
                        Column(
                            modifier = Modifier
                                .fillMaxSize()
                                .verticalScroll(rememberScrollState())
                                .padding(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 122.dp),
                            verticalArrangement = Arrangement.spacedBy(12.dp)
                        ) {
                            when (tab) {
                                0 -> LiveControlTab(
                                    state = state,
                                    masterChecked = masterChecked,
                                    remoteChecked = remoteChecked,
                                    tsIpConfigured = tsIp.isNotBlank(),
                                    btPaired = btStatus.first,
                                    rootAvailable = rootAvailable,
                                    dozeExempt = dozeExempt,
                                    batteryUnrestricted = batteryUnrestricted,
                                    hasMicPerm = hasMicPerm,
                                    onTogglePower = {
                                        val next = !masterChecked
                                        masterChecked = next
                                        setMasterPower(next)
                                    },
                                    onToggleMute = {
                                        if (masterChecked) {
                                            startService(
                                                Intent(this@MainActivity, BrokenMicService::class.java)
                                                    .setAction(BrokenMicService.ACTION_TOGGLE_MUTE)
                                            )
                                        }
                                    },
                                    onToggleTailscale = {
                                        remoteChecked = !remoteChecked
                                        prefs.remoteTailscaleMode = remoteChecked
                                        notifyServiceRefresh()
                                    },
                                    onArmBackgroundMic = {
                                        if (!hasRecordAudioPermission()) {
                                            requestNeededPermissions()
                                        } else {
                                            armBackgroundMicFromUi()
                                            Toast.makeText(this@MainActivity, "Background mic armed!", Toast.LENGTH_SHORT).show()
                                        }
                                    },
                                    onOpenShieldTab = { selectedTab = 2 }
                                )

                                1 -> ConnectTab(
                                    pcName = state.pcName.ifBlank { prefs.pcName.ifBlank { "Auto-Discover PC" } },
                                    masterOn = masterChecked,
                                    lanIp = lanIp,
                                    tsIp = tsIp,
                                    btMac = btMac,
                                    btStatus = btStatus,
                                    onLanChange = { lanIp = it },
                                    onTsChange = { tsIp = it },
                                    onBtChange = { btMac = it },
                                    onSaveAndConnect = {
                                        prefs.pcLanIp = lanIp
                                        prefs.pcTailscaleIp = tsIp
                                        prefs.pcBtMac = btMac
                                        btStatus = getBluetoothPairingStatus(btMac)
                                        notifyServiceRefresh()
                                        Toast.makeText(this@MainActivity, "Saved & reconnecting...", Toast.LENGTH_SHORT).show()
                                    },
                                    onPasteJson = {
                                        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                                        val txt = cm.primaryClip?.getItemAt(0)?.text?.toString() ?: ""
                                        if (prefs.applyPairingJson(txt)) {
                                            lanIp = prefs.pcLanIp
                                            tsIp = prefs.pcTailscaleIp
                                            btMac = prefs.pcBtMac
                                            btStatus = getBluetoothPairingStatus(btMac)
                                            notifyServiceRefresh()
                                            Toast.makeText(this@MainActivity, "Paired with ${prefs.pcName.ifBlank { "PC" }}!", Toast.LENGTH_SHORT).show()
                                        } else {
                                            Toast.makeText(this@MainActivity, "Copy Pairing Info from Windows app first", Toast.LENGTH_SHORT).show()
                                        }
                                    }
                                )

                                2 -> SettingsTab(
                                    state = state,
                                    themeId = themeId,
                                    fontId = fontId,
                                    accentHex = accentHex,
                                    onThemeChange = onThemeChange,
                                    onFontChange = onFontChange,
                                    onAccentChange = onAccentChange,
                                    codecOpus = codecOpus,
                                    hwNs = hwNs,
                                    overlayPill = overlayPill,
                                    haptics = haptics,
                                    rootAvailable = rootAvailable,
                                    dozeExempt = dozeExempt,
                                    rootMsg = rootMsg,
                                    hasMicPerm = hasMicPerm,
                                    batteryUnrestricted = batteryUnrestricted,
                                    overlayGranted = overlayGranted,
                                    onCodecChange = {
                                        codecOpus = it
                                        prefs.codec = if (it) "OPUS" else "PCM16"
                                        notifyServiceRefresh()
                                    },
                                    onHwNsChange = {
                                        hwNs = it
                                        prefs.hardwareNoiseSuppressor = it
                                        notifyServiceRefresh()
                                    },
                                    onOverlayChange = {
                                        overlayPill = it
                                        prefs.showOverlayPill = it
                                        if (it && !Settings.canDrawOverlays(this@MainActivity)) {
                                            startActivity(
                                                Intent(
                                                    Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                                                    Uri.parse("package:$packageName")
                                                )
                                            )
                                        }
                                        notifyServiceRefresh()
                                    },
                                    onHapticsChange = {
                                        haptics = it
                                        prefs.hapticFeedback = it
                                    },
                                    onApplyRoot = {
                                        scope.launch {
                                            val res = withContext(Dispatchers.IO) { RootHelper.applyRootOptimizations(packageName) }
                                            val hasRootNow = withContext(Dispatchers.IO) { RootHelper.isRootAvailable() }
                                            prefs.rootDetectedCached = hasRootNow
                                            dozeExempt = withContext(Dispatchers.IO) { RootHelper.isDozeWhitelisted(packageName) }
                                            rootAvailable = hasRootNow
                                            rootMsg = if (res.ok) "Root shield, OxygenOS whitelists & permissions applied!" else "Root setup: ${res.output}"
                                        }
                                    },
                                    onRequestMicPermission = { requestNeededPermissions() },
                                    onRequestBatteryUnrestricted = { requestIgnoreBatteryOptimizations() },
                                    onOpenAppSettings = { openAppInfoSettings() },
                                    onOpenGitHub = { openExternalUrl(BrokenMicThemes.GITHUB_REPO_URL) }
                                )
                            }
                        }
                    }
                }
            }

            // Floating Frosted Liquid Glass Bottom Dock
            Box(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth()
                    .background(
                        Brush.verticalGradient(
                            colors = listOf(Color.Transparent, p.scrollFadeColor.copy(alpha = 0.86f))
                        )
                    )
                    .navigationBarsPadding()
                    .imePadding()
                    .padding(horizontal = 24.dp, vertical = 12.dp)
            ) {
                FloatingGlassDock(
                    selectedTab = selectedTab,
                    onSelectTab = { selectedTab = it }
                )
            }
        }
    }

    @Composable
    private fun StatusPillForState(state: PhoneUiState, masterChecked: Boolean) {
        val p = LocalBmPalette.current
        when {
            !masterChecked -> AppleStatusPill("Off", p.fillSubtle, p.textSecondary, showDot = true)
            state.isYielded -> AppleStatusPill("Yielded", p.amberSoft, p.amberText, showDot = true)
            state.isMuted -> AppleStatusPill("Muted", p.amberSoft, p.amberText, showDot = true)
            state.isLiveStreaming -> AppleStatusPill("Live", p.greenSoft, p.greenText, showDot = true, pulseDot = true)
            state.connected -> AppleStatusPill("Standby", p.tealSoft, p.tealText, showDot = true)
            else -> AppleStatusPill("Armed", p.accentSoft, p.accentText, showDot = true)
        }
    }

    // ========================================================================
    //  TAB 0: LIVE MICROPHONE STUDIO
    // ========================================================================
    @Composable
    private fun LiveControlTab(
        state: PhoneUiState,
        masterChecked: Boolean,
        remoteChecked: Boolean,
        tsIpConfigured: Boolean,
        btPaired: Boolean,
        rootAvailable: Boolean?,
        dozeExempt: Boolean,
        batteryUnrestricted: Boolean,
        hasMicPerm: Boolean,
        onTogglePower: () -> Unit,
        onToggleMute: () -> Unit,
        onToggleTailscale: () -> Unit,
        onArmBackgroundMic: () -> Unit,
        onOpenShieldTab: () -> Unit
    ) {
        val p = LocalBmPalette.current

        if (state.bgMicBlockedHint) {
            InsetCard(
                padding = PaddingValues(15.dp),
                onClick = onArmBackgroundMic
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    AmberSquircle(sizeDp = 36.dp, cornerDp = 10.dp) { c -> BoltVectorIcon(c, 18) }
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = if (!hasMicPerm) "Microphone Permission Required" else "Background Mic Needs 1 Tap",
                            fontSize = 14.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = p.amberText
                        )
                        Text(
                            text = if (!hasMicPerm)
                                "Grant microphone access so your PC can capture audio."
                            else
                                "Android paused background mic after reboot. Tap once to arm Auto On-Demand.",
                            fontSize = 12.sp,
                            color = p.textSecondary,
                            modifier = Modifier.padding(top = 2.dp)
                        )
                    }
                    AppleStatusPill(
                        text = if (!hasMicPerm) "Grant" else "Arm",
                        bgColor = p.amberSoft,
                        fgColor = p.amberText
                    )
                }
            }
        }

        val heroTitle = when {
            !masterChecked -> "BrokenMic Off"
            state.isYielded -> "Paused · ${state.yieldedBy.ifBlank { "Phone Busy" }}"
            state.isMuted -> "Microphone Muted"
            state.isLiveStreaming -> "Streaming Live"
            state.connected -> "Standby · Mic Free"
            else -> "Armed · Waiting for PC"
        }

        // Hero Acoustic Stage Card
        InsetCard(padding = PaddingValues(16.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                    Text(
                        text = heroTitle,
                        fontSize = 20.sp,
                        fontWeight = FontWeight.Bold,
                        letterSpacing = (-0.4).sp,
                        color = p.textPrimary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                    Text(
                        text = state.statusDetail,
                        fontSize = 13.sp,
                        color = p.textSecondary,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.padding(top = 2.dp)
                    )
                }

                ApplePowerCircleButton(
                    isOn = masterChecked,
                    isLive = state.isLiveStreaming,
                    isWarn = state.isMuted || state.isYielded,
                    onClick = onTogglePower
                )
            }

            Spacer(Modifier.height(14.dp))

            StudioAcousticVisualizer(
                rmsLevel = state.rmsLevel,
                isLive = state.isLiveStreaming && !state.isMuted && !state.isYielded,
                isStandby = masterChecked && state.connected && !state.isLiveStreaming && !state.isMuted && !state.isYielded,
                isMuted = state.isMuted,
                isYielded = state.isYielded,
                isMasterOn = masterChecked
            )

            Spacer(Modifier.height(14.dp))

            HairlineTelemetryStrip(
                items = listOf(
                    Triple("Link", if (state.connected) state.transport.label else "Offline", if (state.connected) p.textPrimary else p.textMuted),
                    Triple("RTT", if (state.rttMs > 0) "${"%.1f".format(state.rttMs)} ms" else "—", null),
                    Triple("Encode", if (state.encodeUs > 0) "${"%.1f".format(state.encodeUs / 1000.0)} ms" else "—", null),
                    Triple(
                        "Role",
                        if (state.connected) state.role else "—",
                        when {
                            !state.connected -> p.textMuted
                            state.isLiveStreaming -> p.greenText
                            state.isMuted || state.isYielded -> p.amberText
                            else -> p.tealText
                        }
                    )
                )
            )

            Spacer(Modifier.height(14.dp))

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                AppleTintedButton(
                    text = if (state.isMuted) "Unmute Mic" else "Mute Mic",
                    onClick = onToggleMute,
                    enabled = masterChecked,
                    bgColor = if (state.isMuted) p.amberSoft else p.fillSubtle,
                    fgColor = if (state.isMuted) p.amberText else p.textPrimary,
                    leadingIcon = { c -> MuteVectorIcon(c, state.isMuted, 16) },
                    modifier = Modifier.weight(1f)
                )
                AppleTintedButton(
                    text = if (remoteChecked) "Tailscale On" else "Tailscale Off",
                    onClick = onToggleTailscale,
                    bgColor = if (remoteChecked) p.tealSoft else p.fillSubtle,
                    fgColor = if (remoteChecked) p.tealText else p.textSecondary,
                    leadingIcon = { c -> GlobeVectorIcon(c, 16) },
                    modifier = Modifier.weight(1f)
                )
            }
        }

        // 4-Tier Zero-Conflict Transport Mesh
        InsetSectionHeader(title = "Transport Mesh", trailing = "Auto-Switch", trailingColor = p.accentText, topPadding = 6.dp)
        InsetCard(padding = PaddingValues(12.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                TransportMeshTile(
                    title = "USB",
                    subtitle = if (state.transport == TransportKind.USB) "Active" else "Plug-in",
                    active = state.transport == TransportKind.USB,
                    ready = false,
                    icon = { c -> UsbVectorIcon(c, 16) },
                    modifier = Modifier.weight(1f)
                )
                TransportMeshTile(
                    title = "Wi-Fi",
                    subtitle = if (state.transport == TransportKind.LAN) "Active" else "LAN",
                    active = state.transport == TransportKind.LAN,
                    ready = true,
                    icon = { c -> WifiVectorIcon(c, 16) },
                    modifier = Modifier.weight(1f)
                )
                TransportMeshTile(
                    title = "Tailscale",
                    subtitle = when {
                        state.transport == TransportKind.TAILSCALE -> "Active"
                        remoteChecked && tsIpConfigured -> "Ready"
                        else -> "Off"
                    },
                    active = state.transport == TransportKind.TAILSCALE,
                    ready = remoteChecked && tsIpConfigured,
                    icon = { c -> GlobeVectorIcon(c, 16) },
                    modifier = Modifier.weight(1f)
                )
                TransportMeshTile(
                    title = "BT",
                    subtitle = when {
                        state.transport == TransportKind.BLUETOOTH -> "Active"
                        btPaired -> "Paired"
                        else -> "Unpaired"
                    },
                    active = state.transport == TransportKind.BLUETOOTH,
                    ready = btPaired,
                    icon = { c -> BluetoothVectorIcon(c, 16) },
                    modifier = Modifier.weight(1f)
                )
            }
        }

        // Background Shield Summary Card (Root/LSPosed OR Non-Root Background Shield)
        val isNonRootUi = (rootAvailable == false && !state.hookConfirmedAlive)
        InsetSectionHeader(title = "Background Shield", topPadding = 6.dp)
        InsetCard {
            if (!isNonRootUi) {
                val shieldActive = state.hookConfirmedAlive || dozeExempt
                val detail = buildString {
                    append(if (state.hookConfirmedAlive) "LSPosed verified" else "Enable in Vector/LSPosed")
                    if (state.lastYieldReleaseUs > 0) {
                        append(" · ${"%.1f".format(state.lastYieldReleaseUs / 1000.0)} ms release")
                    } else if (dozeExempt) {
                        append(" · Doze whitelisted")
                    }
                }
                AppleNavRow(
                    title = "Pre-Emptive Yield & Doze Shield",
                    subtitle = detail,
                    leading = {
                        if (shieldActive) GreenSquircle { c -> ShieldVectorIcon(c, 17) }
                        else SlateSquircle { c -> ShieldVectorIcon(c, 17) }
                    },
                    trailing = {
                        val dotCol = if (state.hookConfirmedAlive) p.green else if (dozeExempt) p.teal else p.textMuted
                        Box(Modifier.size(8.dp).clip(CircleShape).background(dotCol))
                    },
                    onClick = onOpenShieldTab
                )
            } else {
                val allReady = batteryUnrestricted && hasMicPerm
                val detail = when {
                    !hasMicPerm -> "Tap to grant Microphone permission"
                    !batteryUnrestricted -> "Tap to allow Unrestricted Battery for screen-off wake"
                    state.micFgsArmed -> "Unrestricted battery · BG mic pass armed"
                    else -> "Unrestricted battery · Ready for Auto On-Demand"
                }
                AppleNavRow(
                    title = "Non-Root Background Shield",
                    subtitle = detail,
                    subtitleColor = if (allReady) p.textSecondary else p.amberText,
                    leading = {
                        if (allReady) GreenSquircle { c -> ShieldVectorIcon(c, 17) }
                        else AmberSquircle { c -> ShieldVectorIcon(c, 17) }
                    },
                    trailing = {
                        val dotCol = when {
                            !hasMicPerm || !batteryUnrestricted -> p.amber
                            state.micFgsArmed -> p.green
                            else -> p.teal
                        }
                        Box(Modifier.size(8.dp).clip(CircleShape).background(dotCol))
                    },
                    onClick = onOpenShieldTab
                )
            }
        }
    }

    @Composable
    private fun TransportMeshTile(
        title: String,
        subtitle: String,
        active: Boolean,
        ready: Boolean,
        icon: @Composable (Color) -> Unit,
        modifier: Modifier = Modifier
    ) {
        val p = LocalBmPalette.current
        val bg by animateColorAsState(
            targetValue = when {
                active -> p.accentSoft
                else -> p.well
            },
            animationSpec = tween(220),
            label = "MeshTileBg"
        )
        val iconCol by animateColorAsState(
            targetValue = when {
                active -> p.accentText
                ready -> p.tealText
                else -> p.textMuted
            },
            animationSpec = tween(220),
            label = "MeshTileIcon"
        )
        val subCol = when {
            active -> p.accentText
            ready -> p.textSecondary
            else -> p.textMuted
        }

        Column(
            modifier = modifier
                .clip(RoundedCornerShape(14.dp))
                .background(bg)
                .border(
                    width = if (active) 1.dp else 0.5.dp,
                    color = if (active) p.accentBorder else p.border,
                    shape = RoundedCornerShape(14.dp)
                )
                .padding(vertical = 10.dp, horizontal = 6.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
            icon(iconCol)
            Text(
                text = title,
                fontSize = 12.5.sp,
                fontWeight = FontWeight.SemiBold,
                color = if (active) p.accentText else p.textPrimary,
                maxLines = 1
            )
            Text(
                text = subtitle,
                fontSize = 10.5.sp,
                fontWeight = FontWeight.Medium,
                color = subCol,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
    }

    // ========================================================================
    //  TAB 1: CONNECT & PAIRING
    // ========================================================================
    @Composable
    private fun ConnectTab(
        pcName: String,
        masterOn: Boolean,
        lanIp: String,
        tsIp: String,
        btMac: String,
        btStatus: Pair<Boolean, String>,
        onLanChange: (String) -> Unit,
        onTsChange: (String) -> Unit,
        onBtChange: (String) -> Unit,
        onSaveAndConnect: () -> Unit,
        onPasteJson: () -> Unit
    ) {
        val p = LocalBmPalette.current

        InsetSectionHeader(title = "Paired Workstation", topPadding = 4.dp)
        InsetCard {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 13.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(
                    modifier = Modifier.weight(1f).padding(end = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    BlueSquircle(sizeDp = 38.dp, cornerDp = 11.dp) { c -> LaptopVectorIcon(c, 20) }
                    Column {
                        Text(
                            text = pcName,
                            fontSize = 16.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = p.textPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            text = "Paste JSON from Windows BrokenMic",
                            fontSize = 12.sp,
                            color = p.textSecondary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }
                AppleTintedButton(
                    text = "Paste JSON",
                    onClick = onPasteJson,
                    leadingIcon = { c -> CopyVectorIcon(c, 14) }
                )
            }

            InsetHairline(startIndent = 14.dp)
            AppleInsetTextField(
                label = "PC LAN IP (Room Wi-Fi)",
                value = lanIp,
                placeholder = "192.168.10.30",
                onValueChange = onLanChange
            )
            InsetHairline(startIndent = 14.dp)
            AppleInsetTextField(
                label = "PC Tailscale IP (Mobile Data / Remote)",
                value = tsIp,
                placeholder = "100.x.x.x",
                onValueChange = onTsChange
            )
            InsetHairline(startIndent = 14.dp)
            AppleInsetTextField(
                label = "PC Bluetooth MAC (Offline RFCOMM)",
                value = btMac,
                placeholder = "AA:BB:CC:DD:EE:FF",
                onValueChange = onBtChange
            )

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                // Bluetooth Pairing Status Banner
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(13.dp))
                        .background(if (btStatus.first) p.greenSoft else p.amberSoft)
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Box(
                        modifier = Modifier
                            .size(7.dp)
                            .clip(CircleShape)
                            .background(if (btStatus.first) p.green else p.amber)
                    )
                    Text(
                        text = btStatus.second,
                        fontSize = 12.5.sp,
                        fontWeight = FontWeight.Medium,
                        color = if (btStatus.first) p.greenText else p.amberText
                    )
                }

                AppleProminentButton(
                    text = "Save & Reconnect",
                    onClick = onSaveAndConnect,
                    modifier = Modifier.fillMaxWidth()
                )
            }
        }

        InsetSectionHeader(title = "Zero-Touch Wake", topPadding = 6.dp)
        InsetCard {
            AppleNavRow(
                title = "Hardware Wake-on-Packet",
                subtitle = "Screen-off listener on TCP/UDP :48722",
                subtitleMono = true,
                leading = {
                    if (masterOn) GreenSquircle { c -> BoltVectorIcon(c, 17) }
                    else SlateSquircle { c -> BoltVectorIcon(c, 17) }
                },
                trailing = {
                    AppleStatusPill(
                        text = if (masterOn) "Armed" else "Idle",
                        bgColor = if (masterOn) p.greenSoft else p.fillSubtle,
                        fgColor = if (masterOn) p.greenText else p.textSecondary
                    )
                },
                showChevron = false
            )
        }
    }

    // ========================================================================
    //  TAB 2: SETTINGS, APPEARANCE STUDIO & SHIELD
    // ========================================================================
    @Composable
    private fun SettingsTab(
        state: PhoneUiState,
        themeId: String,
        fontId: String,
        accentHex: String,
        onThemeChange: (String) -> Unit,
        onFontChange: (String) -> Unit,
        onAccentChange: (String) -> Unit,
        codecOpus: Boolean,
        hwNs: Boolean,
        overlayPill: Boolean,
        haptics: Boolean,
        rootAvailable: Boolean?,
        dozeExempt: Boolean,
        rootMsg: String,
        hasMicPerm: Boolean,
        batteryUnrestricted: Boolean,
        overlayGranted: Boolean,
        onCodecChange: (Boolean) -> Unit,
        onHwNsChange: (Boolean) -> Unit,
        onOverlayChange: (Boolean) -> Unit,
        onHapticsChange: (Boolean) -> Unit,
        onApplyRoot: () -> Unit,
        onRequestMicPermission: () -> Unit,
        onRequestBatteryUnrestricted: () -> Unit,
        onOpenAppSettings: () -> Unit,
        onOpenGitHub: () -> Unit
    ) {
        val p = LocalBmPalette.current

        // 1. Appearance Studio Card
        InsetSectionHeader(title = "Appearance", topPadding = 4.dp)
        InsetCard(padding = PaddingValues(14.dp)) {
            Text(
                text = "Theme",
                fontSize = 13.5.sp,
                fontWeight = FontWeight.SemiBold,
                color = p.textPrimary
            )
            Spacer(Modifier.height(10.dp))

            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(9.dp)
            ) {
                BrokenMicThemes.presets.forEach { preset ->
                    val selected = themeId == preset.id
                    Column(
                        modifier = Modifier
                            .width(74.dp)
                            .applePressClickable(pressedScale = 0.94f) { onThemeChange(preset.id) },
                        horizontalAlignment = Alignment.CenterHorizontally
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(48.dp)
                                .clip(RoundedCornerShape(13.dp))
                                .background(preset.bgPreview)
                                .border(
                                    width = if (selected) 2.2.dp else 1.dp,
                                    color = if (selected) p.accent else p.border,
                                    shape = RoundedCornerShape(13.dp)
                                )
                        ) {
                            if (preset.isAdaptiveSplit) {
                                Row(Modifier.fillMaxSize()) {
                                    Box(Modifier.weight(1f).fillMaxHeight().background(preset.bgPreview))
                                    Box(Modifier.weight(1f).fillMaxHeight().background(preset.secondaryPreview))
                                }
                            } else {
                                Box(
                                    modifier = Modifier
                                        .align(Alignment.BottomCenter)
                                        .fillMaxWidth()
                                        .padding(6.dp)
                                        .height(18.dp)
                                        .clip(RoundedCornerShape(6.dp))
                                        .background(preset.secondaryPreview)
                                )
                            }
                            if (selected) {
                                Box(
                                    modifier = Modifier
                                        .align(Alignment.TopEnd)
                                        .padding(4.dp)
                                        .size(18.dp)
                                        .clip(CircleShape)
                                        .background(p.accent),
                                    contentAlignment = Alignment.Center
                                ) {
                                    CheckVectorIcon(Color.White, 10)
                                }
                            }
                        }
                        Spacer(Modifier.height(5.dp))
                        Text(
                            text = preset.shortName,
                            fontSize = 11.5.sp,
                            fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium,
                            color = if (selected) p.accentText else p.textSecondary,
                            maxLines = 1
                        )
                    }
                }
            }

            Spacer(Modifier.height(15.dp))
            Text(
                text = "Typography",
                fontSize = 13.5.sp,
                fontWeight = FontWeight.SemiBold,
                color = p.textPrimary
            )
            Spacer(Modifier.height(8.dp))
            AppleSegmentedControl(
                options = BrokenMicThemes.fonts.map { it.id to it.name },
                selected = fontId,
                onSelect = onFontChange
            )

            Spacer(Modifier.height(15.dp))
            Text(
                text = "Accent Color",
                fontSize = 13.5.sp,
                fontWeight = FontWeight.SemiBold,
                color = p.textPrimary
            )
            Spacer(Modifier.height(10.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                BrokenMicThemes.accentSwatches.forEach { (_, hex) ->
                    val selected = accentHex.equals(hex, ignoreCase = true)
                    val swatchColor = when (hex) {
                        "" -> Color(0xFF007AFF)
                        "#22A847" -> Color(0xFF22A847)
                        "#5856D6" -> Color(0xFF5856D6)
                        "#008E9B" -> Color(0xFF008E9B)
                        "#F9572A" -> Color(0xFFF9572A)
                        "#D97706" -> Color(0xFFD97706)
                        else -> Color(0xFF636366)
                    }
                    Box(
                        modifier = Modifier
                            .size(34.dp)
                            .clip(CircleShape)
                            .background(swatchColor)
                            .border(
                                width = if (selected) 2.5.dp else 1.dp,
                                color = if (selected) p.textPrimary else Color.White.copy(alpha = 0.25f),
                                shape = CircleShape
                            )
                            .applePressClickable(pressedScale = 0.90f) { onAccentChange(hex) },
                        contentAlignment = Alignment.Center
                    ) {
                        if (selected) CheckVectorIcon(Color.White, 14)
                    }
                }
            }
        }

        // 2. Audio & Indicators Card (with Gliding Codec Segmented Control)
        InsetSectionHeader(title = "Audio & Indicators", topPadding = 6.dp)
        InsetCard {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        text = "Audio Codec",
                        fontSize = 15.sp,
                        fontWeight = FontWeight.Medium,
                        color = p.textPrimary
                    )
                    Text(
                        text = if (codecOpus) "Ultra-low latency VoIP" else "Uncompressed 16-bit",
                        fontSize = 12.sp,
                        color = p.textSecondary
                    )
                }
                AppleSegmentedControl(
                    options = listOf(true to "Opus 48 kHz", false to "Raw PCM16"),
                    selected = codecOpus,
                    onSelect = onCodecChange
                )
            }
            InsetHairline(startIndent = 58.dp)
            AppleToggleRow(
                title = "Hardware Noise Suppressor",
                subtitle = "Android AudioFX · OFF = clean raw voice",
                checked = hwNs,
                onCheckedChange = onHwNsChange,
                leading = { IndigoSquircle { c -> WaveVectorIcon(c, 16) } }
            )
            InsetHairline(startIndent = 58.dp)
            AppleToggleRow(
                title = "Floating Live Pill",
                subtitle = "Compact draggable frosted pill while PC records",
                checked = overlayPill,
                onCheckedChange = onOverlayChange,
                leading = { BlueSquircle { c -> LayersVectorIcon(c, 16) } }
            )
            InsetHairline(startIndent = 58.dp)
            AppleToggleRow(
                title = "Subtle Haptic Pulse",
                subtitle = "Gentle feedback on mic capture start & stop",
                checked = haptics,
                onCheckedChange = onHapticsChange,
                leading = { CoralSquircle { c -> BoltVectorIcon(c, 16) } }
            )
        }

        // 3. Root / KernelSU / LSPosed OR Non-Root Background Shield Card
        val isNonRootUi = (rootAvailable == false && !state.hookConfirmedAlive)
        if (!isNonRootUi) {
            InsetSectionHeader(title = "KernelSU Root & Vector / LSPosed", topPadding = 6.dp)
            InsetCard(padding = PaddingValues(14.dp)) {
                HairlineTelemetryStrip(
                    items = listOf(
                        Triple(
                            "Root",
                            when (rootAvailable) {
                                true -> "Granted"
                                false -> "No Root"
                                null -> "Checking"
                            },
                            if (rootAvailable == true) p.greenText else p.textSecondary
                        ),
                        Triple(
                            "Doze",
                            if (dozeExempt) "Exempt" else "Standard",
                            if (dozeExempt) p.greenText else p.amberText
                        )
                    )
                )
                Spacer(Modifier.height(8.dp))
                HairlineTelemetryStrip(
                    items = listOf(
                        Triple(
                            "LSPosed",
                            if (state.hookConfirmedAlive) "Verified" else "Pending",
                            if (state.hookConfirmedAlive) p.tealText else p.textSecondary
                        ),
                        Triple(
                            "Yield Speed",
                            if (state.lastYieldReleaseUs > 0) "${"%.2f".format(state.lastYieldReleaseUs / 1000.0)} ms" else "Ready",
                            p.textPrimary
                        )
                    )
                )

                if (rootMsg.isNotBlank()) {
                    Spacer(Modifier.height(10.dp))
                    Text(
                        text = rootMsg,
                        fontFamily = BrokenMicThemes.MonoFamily,
                        fontSize = 11.5.sp,
                        color = p.tealText
                    )
                }

                Spacer(Modifier.height(12.dp))
                AppleProminentButton(
                    text = "Apply 1-Tap KernelSU Optimizations",
                    onClick = onApplyRoot,
                    modifier = Modifier.fillMaxWidth()
                )
            }
        } else {
            InsetSectionHeader(title = "Non-Root Background Shield", topPadding = 6.dp)
            InsetCard(padding = PaddingValues(14.dp)) {
                Text(
                    text = "No root required. Set Battery Mode to Unrestricted so Auto On-Demand wakes smoothly even when your screen is off.",
                    fontSize = 12.5.sp,
                    color = p.textSecondary
                )
                Spacer(Modifier.height(12.dp))

                HairlineTelemetryStrip(
                    items = listOf(
                        Triple(
                            "Mic Perm",
                            if (hasMicPerm) "Granted" else "Missing",
                            if (hasMicPerm) p.greenText else p.amberText
                        ),
                        Triple(
                            "Battery",
                            if (batteryUnrestricted) "Unrestricted" else "Optimized",
                            if (batteryUnrestricted) p.greenText else p.amberText
                        )
                    )
                )
                Spacer(Modifier.height(8.dp))
                HairlineTelemetryStrip(
                    items = listOf(
                        Triple(
                            "BG Mic Pass",
                            when {
                                state.micFgsArmed -> "Armed"
                                !state.masterOn -> "On Power"
                                else -> "Open Once"
                            },
                            when {
                                state.micFgsArmed -> p.greenText
                                !state.masterOn -> p.textSecondary
                                else -> p.amberText
                            }
                        ),
                        Triple(
                            "Overlay Pill",
                            if (overlayGranted) "Allowed" else "Optional",
                            if (overlayGranted) p.tealText else p.textSecondary
                        )
                    )
                )

                Spacer(Modifier.height(12.dp))
                if (!hasMicPerm) {
                    AppleProminentButton(
                        text = "Grant Microphone Permission",
                        onClick = onRequestMicPermission,
                        modifier = Modifier.fillMaxWidth()
                    )
                } else if (!batteryUnrestricted) {
                    AppleProminentButton(
                        text = "Allow Unrestricted Battery (1-Tap)",
                        onClick = onRequestBatteryUnrestricted,
                        modifier = Modifier.fillMaxWidth()
                    )
                } else {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(13.dp))
                            .background(p.greenSoft)
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        Box(Modifier.size(7.dp).clip(CircleShape).background(p.green))
                        Text(
                            text = "Battery Optimization is Unrestricted — ready for screen-off Auto On-Demand!",
                            fontSize = 12.5.sp,
                            fontWeight = FontWeight.Medium,
                            color = p.greenText
                        )
                    }
                }

                Spacer(Modifier.height(10.dp))
                AppleNeutralButton(
                    text = "Open Phone App Battery & Auto-Launch Settings",
                    onClick = onOpenAppSettings,
                    modifier = Modifier.fillMaxWidth()
                )

                Spacer(Modifier.height(10.dp))
                Text(
                    text = "Tip (Samsung / Xiaomi / OnePlus / Realme): In App Settings → Battery choose 'Unrestricted', enable Auto-Launch if shown, and lock BrokenMic in Recent Apps.",
                    fontSize = 11.5.sp,
                    color = p.textMuted
                )
            }
        }

        // 4. About BrokenMic Card
        InsetSectionHeader(title = "About", topPadding = 6.dp)
        InsetCard {
            AppleNavRow(
                title = "BrokenMic",
                subtitle = "v${BuildConfig.VERSION_NAME} · Zero-Touch Wireless Studio Mic",
                leading = { BlueSquircle { c -> MicVectorIcon(c, 16) } },
                showChevron = false
            )
            InsetHairline(startIndent = 58.dp)
            AppleNavRow(
                title = "GitHub Repository",
                subtitle = "likhonmain/BrokenMic",
                subtitleMono = true,
                leading = { SlateSquircle { c -> CodeRepoVectorIcon(c, 16) } },
                onClick = onOpenGitHub
            )
        }
    }
}
