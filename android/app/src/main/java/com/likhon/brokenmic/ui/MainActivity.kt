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
import androidx.core.content.ContextCompat
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.*
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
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
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.likhon.brokenmic.R
import com.likhon.brokenmic.data.PrefsManager
import com.likhon.brokenmic.root.RootHelper
import com.likhon.brokenmic.service.BrokenMicService
import com.likhon.brokenmic.service.PhoneUiState
import com.likhon.brokenmic.transport.TransportKind
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.log10
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

// ============================================================================
//  LIQUID OBSIDIAN + NEON BIO-LIME DESIGN SYSTEM (SYNCED WITH WINDOWS v1.4)
// ============================================================================
private val ObsidianBg = Color(0xFF050A0E)
private val GlassCardTop = Color(0xA6111F25)
private val GlassCardBottom = Color(0x96081117)
private val GlassHeroTop = Color(0xB3122621)
private val GlassHeroBottom = Color(0xA3081217)
private val GlassSubTileBg = Color(0x0EE8FFF6)
private val GlassSubTileBorder = Color(0x18E8FFF6)
private val GlassDockTop = Color(0xD80D1A21)
private val GlassDockBottom = Color(0xEC060D12)
private val GlassInputBg = Color(0x99040A0E)

private val BioLime = Color(0xFFA3FF3C)
private val BioLimeSoft = Color(0x24A3FF3C)
private val BioLimeBorder = Color(0x5CA3FF3C)
private val OnBioLime = Color(0xFF091403)

private val BioTeal = Color(0xFF2DD4BF)
private val BioTealSoft = Color(0x242DD4BF)
private val BioTealBorder = Color(0x582DD4BF)

private val AmberWarn = Color(0xFFFBBF24)
private val AmberSoft = Color(0x26F59E0B)
private val AmberBorder = Color(0x66FBBF24)

private val TextPrimary = Color(0xFFF2FBF7)
private val TextSecondary = Color(0xFF93ACA6)
private val TextMuted = Color(0xFF617873)

private val PlusJakartaSans = FontFamily(
    Font(R.font.plus_jakarta_sans_regular, FontWeight.Normal),
    Font(R.font.plus_jakarta_sans_medium, FontWeight.Medium),
    Font(R.font.plus_jakarta_sans_semibold, FontWeight.SemiBold),
    Font(R.font.plus_jakarta_sans_bold, FontWeight.Bold)
)

private val JetBrainsMono = FontFamily(
    Font(R.font.jetbrains_mono_regular, FontWeight.Normal),
    Font(R.font.jetbrains_mono_medium, FontWeight.Medium),
    Font(R.font.jetbrains_mono_semibold, FontWeight.SemiBold),
    Font(R.font.jetbrains_mono_bold, FontWeight.Bold)
)

private val BrokenMicTypography = Typography(
    displayLarge = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.SemiBold),
    headlineMedium = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.SemiBold),
    titleLarge = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.SemiBold),
    titleMedium = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.SemiBold),
    bodyLarge = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.Normal),
    bodyMedium = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.Normal),
    labelLarge = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.SemiBold),
    labelMedium = TextStyle(fontFamily = PlusJakartaSans, fontWeight = FontWeight.Medium),
    labelSmall = TextStyle(fontFamily = JetBrainsMono, fontWeight = FontWeight.Medium)
)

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
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
        )
        super.onCreate(savedInstanceState)
        prefs = PrefsManager(this)
        requestNeededPermissions()

        setContent {
            MaterialTheme(
                colorScheme = darkColorScheme(
                    background = ObsidianBg,
                    surface = Color(0xFF0D171E),
                    primary = BioLime,
                    onPrimary = OnBioLime,
                    secondary = BioTeal,
                    onSecondary = OnBioLime,
                    onBackground = TextPrimary,
                    onSurface = TextPrimary
                ),
                typography = BrokenMicTypography
            ) {
                BrokenMicLiquidGlassScreen()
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

    @Composable
    private fun BrokenMicLiquidGlassScreen() {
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

        val isWarn = state.isMuted || state.isYielded

        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(ObsidianBg)
        ) {
            // 1. Edge-to-edge drifting Neon Bio-Lime + Bio-Teal Liquid Aurora Backdrop
            LiquidAuroraBackground(
                isMasterOn = masterChecked,
                isLive = state.isLiveStreaming,
                isWarn = isWarn
            )

            // 2. Main Foreground Layout (Strictly padded below Android Status Bar!)
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .statusBarsPadding()
            ) {
                // Top Brand Header (guaranteed zero overlap with status bar / punch-hole camera)
                TopBrandHeader(
                    deviceName = prefs.deviceName,
                    state = state
                )

                // Tab Content Area
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxWidth()
                ) {
                    AnimatedContent(
                        targetState = selectedTab,
                        transitionSpec = { fadeIn(tween(180)) togetherWith fadeOut(tween(140)) },
                        label = "TabTransition"
                    ) { tab ->
                        Column(
                            modifier = Modifier
                                .fillMaxSize()
                                .verticalScroll(rememberScrollState())
                                .padding(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 116.dp),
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

                                2 -> SystemTab(
                                    state = state,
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
                                    onOpenAppSettings = { openAppInfoSettings() }
                                )
                            }
                        }
                    }
                }
            }

            // 3. Floating Bottom Liquid Glass Dock (Strictly above Android Navigation / Gesture Bar!)
            Box(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth()
                    .background(
                        Brush.verticalGradient(
                            colors = listOf(Color.Transparent, ObsidianBg.copy(alpha = 0.88f))
                        )
                    )
                    .navigationBarsPadding()
                    .imePadding()
                    .padding(horizontal = 18.dp, vertical = 12.dp)
            ) {
                FloatingGlassDock(
                    selectedTab = selectedTab,
                    onSelectTab = { selectedTab = it }
                )
            }
        }
    }

    // ========================================================================
    //  TOP HEADER & STATUS CAPSULE
    // ========================================================================
    @Composable
    private fun TopBrandHeader(deviceName: String, state: PhoneUiState) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(start = 18.dp, end = 18.dp, top = 10.dp, bottom = 12.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(11.dp),
                modifier = Modifier.weight(1f)
            ) {
                // Frosted Glass App Icon Badge
                Box(
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(
                            Brush.linearGradient(
                                listOf(BioLimeSoft, Color(0x12FFFFFF))
                            )
                        )
                        .border(1.dp, BioLimeBorder, RoundedCornerShape(14.dp)),
                    contentAlignment = Alignment.Center
                ) {
                    MicVectorIcon(color = BioLime, sizeDp = 19)
                }

                Column(modifier = Modifier.weight(1f)) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(7.dp)
                    ) {
                        Text(
                            text = "BrokenMic",
                            fontFamily = PlusJakartaSans,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 21.sp,
                            letterSpacing = (-0.5).sp,
                            color = TextPrimary
                        )
                        Box(
                            modifier = Modifier
                                .clip(RoundedCornerShape(6.dp))
                                .background(Color(0x14E8FFF6))
                                .border(0.8.dp, Color(0x20E8FFF6), RoundedCornerShape(6.dp))
                                .padding(horizontal = 6.dp, vertical = 2.dp)
                        ) {
                            Text(
                                text = "v1.4.1",
                                fontFamily = JetBrainsMono,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Medium,
                                color = TextSecondary
                            )
                        }
                    }
                    Text(
                        text = deviceName,
                        fontFamily = PlusJakartaSans,
                        fontSize = 12.sp,
                        color = TextSecondary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
            }

            Spacer(Modifier.width(8.dp))
            StatusGlassCapsule(state)
        }
    }

    @Composable
    private fun StatusGlassCapsule(state: PhoneUiState) {
        val (bg, borderCol, fg, label) = when {
            !state.masterOn -> Quad(Color(0x1C94A3B8), Color(0x3694A3B8), TextSecondary, "OFF")
            state.isYielded -> Quad(AmberSoft, AmberBorder, AmberWarn, "YIELDED")
            state.isMuted -> Quad(AmberSoft, AmberBorder, AmberWarn, "MUTED")
            state.isLiveStreaming -> Quad(BioLimeSoft, BioLimeBorder, BioLime, "LIVE")
            state.connected -> Quad(BioTealSoft, BioTealBorder, BioTeal, "STANDBY")
            else -> Quad(Color(0x1E94A3B8), Color(0x3C94A3B8), TextPrimary, "ARMED")
        }

        Row(
            modifier = Modifier
                .clip(CircleShape)
                .background(bg)
                .border(1.dp, borderCol, CircleShape)
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            Box(
                modifier = Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(fg)
            )
            Text(
                text = label,
                fontFamily = JetBrainsMono,
                fontSize = 10.5.sp,
                fontWeight = FontWeight.Bold,
                letterSpacing = 0.6.sp,
                color = fg
            )
        }
    }

    // ========================================================================
    //  TAB 0: LIVE CONTROL DECK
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
        if (state.bgMicBlockedHint) {
            LiquidGlassCard(
                accentBorder = AmberBorder,
                onClick = onArmBackgroundMic
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 10.dp)) {
                        Text(
                            text = if (!hasMicPerm) "Microphone Permission Required" else "Background Mic Needs 1 Tap",
                            fontFamily = PlusJakartaSans,
                            fontSize = 13.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = AmberWarn
                        )
                        Spacer(Modifier.height(2.dp))
                        Text(
                            text = if (!hasMicPerm)
                                "Grant microphone access so your PC can capture audio."
                            else
                                "Android paused background mic (e.g. after reboot). Tap once to arm Auto On-Demand.",
                            fontFamily = PlusJakartaSans,
                            fontSize = 11.5.sp,
                            color = TextSecondary
                        )
                    }
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(12.dp))
                            .background(AmberSoft)
                            .border(1.dp, AmberBorder, RoundedCornerShape(12.dp))
                            .padding(horizontal = 11.dp, vertical = 7.dp)
                    ) {
                        Text(
                            text = if (!hasMicPerm) "GRANT" else "ARM NOW",
                            fontFamily = JetBrainsMono,
                            fontSize = 10.5.sp,
                            fontWeight = FontWeight.Bold,
                            color = AmberWarn
                        )
                    }
                }
            }
        }

        val heroTitle = when {
            !masterChecked -> "BrokenMic OFF"
            state.isYielded -> "Paused · ${state.yieldedBy.ifBlank { "Phone Busy" }}"
            state.isMuted -> "Microphone Muted"
            state.isLiveStreaming -> "Streaming Live"
            state.connected -> "Standby · Mic Free"
            else -> "Armed · Waiting for PC"
        }

        val heroAccentBorder = when {
            !masterChecked -> Color(0x1EE8FFF6)
            state.isYielded || state.isMuted -> AmberBorder
            state.isLiveStreaming -> BioLimeBorder
            state.connected -> BioTealBorder
            else -> Color(0x30E8FFF6)
        }

        // Hero Acoustic Glass Core Card
        LiquidGlassCard(isHero = true, accentBorder = heroAccentBorder) {
            Column(verticalArrangement = Arrangement.spacedBy(14.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                        Text(
                            text = heroTitle,
                            fontFamily = PlusJakartaSans,
                            fontSize = 19.sp,
                            fontWeight = FontWeight.SemiBold,
                            letterSpacing = (-0.4).sp,
                            color = TextPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Spacer(Modifier.height(2.dp))
                        Text(
                            text = state.statusDetail,
                            fontFamily = PlusJakartaSans,
                            fontSize = 12.5.sp,
                            color = TextSecondary,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis
                        )
                    }

                    PowerRingOrb(
                        isOn = masterChecked,
                        isLive = state.isLiveStreaming,
                        isWarn = state.isMuted || state.isYielded,
                        onClick = onTogglePower
                    )
                }

                // 32-Bar Fluid Acoustic Spectrum Visualizer
                LiquidAcousticVisualizer(
                    rmsLevel = state.rmsLevel,
                    isLive = state.isLiveStreaming && !state.isMuted && !state.isYielded,
                    isStandby = masterChecked && state.connected && !state.isLiveStreaming && !state.isMuted && !state.isYielded,
                    isMuted = state.isMuted,
                    isYielded = state.isYielded,
                    isMasterOn = masterChecked
                )

                // 4 Frosted Micro-Telemetry Tiles
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(7.dp)
                ) {
                    TelemetryTile(
                        label = "LINK",
                        value = if (state.connected) state.transport.label else "Offline",
                        valueColor = if (state.connected) TextPrimary else TextMuted,
                        modifier = Modifier.weight(1f)
                    )
                    TelemetryTile(
                        label = "RTT",
                        value = if (state.rttMs > 0) "${"%.1f".format(state.rttMs)}ms" else "—",
                        modifier = Modifier.weight(1f)
                    )
                    TelemetryTile(
                        label = "ENC",
                        value = if (state.encodeUs > 0) "${"%.1f".format(state.encodeUs / 1000.0)}ms" else "—",
                        modifier = Modifier.weight(1f)
                    )
                    TelemetryTile(
                        label = "ROLE",
                        value = if (state.connected) state.role else "—",
                        valueColor = when {
                            !state.connected -> TextMuted
                            state.isLiveStreaming -> BioLime
                            state.isMuted || state.isYielded -> AmberWarn
                            else -> BioTeal
                        },
                        modifier = Modifier.weight(1f)
                    )
                }

                // Quick Glass Action Pills (Mute + Tailscale)
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    val muteBg = if (state.isMuted) AmberSoft else Color(0x10E8FFF6)
                    val muteBorder = if (state.isMuted) AmberBorder else Color(0x20E8FFF6)
                    val muteText = if (state.isMuted) AmberWarn else if (masterChecked) TextPrimary else TextMuted

                    Row(
                        modifier = Modifier
                            .weight(1f)
                            .clip(RoundedCornerShape(16.dp))
                            .background(muteBg)
                            .border(1.dp, muteBorder, RoundedCornerShape(16.dp))
                            .clickable(enabled = masterChecked, onClick = onToggleMute)
                            .padding(vertical = 12.dp, horizontal = 12.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        MuteVectorIcon(color = muteText, muted = state.isMuted, sizeDp = 15)
                        Spacer(Modifier.width(7.dp))
                        Text(
                            text = if (state.isMuted) "Unmute Mic" else "Mute Mic",
                            fontFamily = PlusJakartaSans,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                            color = muteText
                        )
                    }

                    val tsBg = if (remoteChecked) BioTealSoft else Color(0x10E8FFF6)
                    val tsBorder = if (remoteChecked) BioTealBorder else Color(0x20E8FFF6)
                    val tsText = if (remoteChecked) BioTeal else TextSecondary

                    Row(
                        modifier = Modifier
                            .weight(1f)
                            .clip(RoundedCornerShape(16.dp))
                            .background(tsBg)
                            .border(1.dp, tsBorder, RoundedCornerShape(16.dp))
                            .clickable(onClick = onToggleTailscale)
                            .padding(vertical = 12.dp, horizontal = 12.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        GlobeVectorIcon(color = tsText, sizeDp = 15)
                        Spacer(Modifier.width(7.dp))
                        Text(
                            text = if (remoteChecked) "Tailscale ON" else "Tailscale OFF",
                            fontFamily = PlusJakartaSans,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                            color = tsText
                        )
                    }
                }
            }
        }

        // 4-Tier Zero-Conflict Transport Mesh Card
        LiquidGlassCard {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        text = "ZERO-CONFLICT TRANSPORT MESH",
                        fontFamily = JetBrainsMono,
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.SemiBold,
                        letterSpacing = 0.6.sp,
                        color = TextSecondary
                    )
                    Text(
                        text = "Auto-Switch",
                        fontFamily = JetBrainsMono,
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.Medium,
                        color = BioLime
                    )
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(7.dp)
                ) {
                    TransportMeshTile(
                        title = "USB",
                        subtitle = if (state.transport == TransportKind.USB) "Active" else "Plug-in",
                        active = state.transport == TransportKind.USB,
                        ready = false,
                        modifier = Modifier.weight(1f)
                    )
                    TransportMeshTile(
                        title = "Wi-Fi",
                        subtitle = if (state.transport == TransportKind.LAN) "Active" else "LAN",
                        active = state.transport == TransportKind.LAN,
                        ready = true,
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
                        modifier = Modifier.weight(1f)
                    )
                }
            }
        }

        // Shield Summary Card (Exact original Root/LSPosed card on rooted phones; Non-Root Shield on standard phones)
        val isNonRootUi = (rootAvailable == false && !state.hookConfirmedAlive)
        LiquidGlassCard(onClick = onOpenShieldTab) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    if (!isNonRootUi) {
                        val shieldActive = state.hookConfirmedAlive || dozeExempt
                        Box(
                            modifier = Modifier
                                .size(36.dp)
                                .clip(RoundedCornerShape(12.dp))
                                .background(if (shieldActive) BioLimeSoft else Color(0x14E8FFF6))
                                .border(1.dp, if (shieldActive) BioLimeBorder else GlassSubTileBorder, RoundedCornerShape(12.dp)),
                            contentAlignment = Alignment.Center
                        ) {
                            ShieldVectorIcon(color = if (shieldActive) BioLime else TextSecondary, sizeDp = 17)
                        }
                        Column {
                            Text(
                                text = "Pre-Emptive Yield & Doze Shield",
                                fontFamily = PlusJakartaSans,
                                fontSize = 13.5.sp,
                                fontWeight = FontWeight.SemiBold,
                                color = TextPrimary
                            )
                            val detail = buildString {
                                append(if (state.hookConfirmedAlive) "LSPosed verified" else "Enable in Vector/LSPosed")
                                if (state.lastYieldReleaseUs > 0) {
                                    append(" · ${"%.1f".format(state.lastYieldReleaseUs / 1000.0)} ms release")
                                } else if (dozeExempt) {
                                    append(" · Doze whitelisted")
                                }
                            }
                            Text(
                                text = detail,
                                fontFamily = PlusJakartaSans,
                                fontSize = 11.5.sp,
                                color = TextSecondary
                            )
                        }
                    } else {
                        val allReady = batteryUnrestricted && hasMicPerm
                        Box(
                            modifier = Modifier
                                .size(36.dp)
                                .clip(RoundedCornerShape(12.dp))
                                .background(if (allReady) BioLimeSoft else AmberSoft)
                                .border(1.dp, if (allReady) BioLimeBorder else AmberBorder, RoundedCornerShape(12.dp)),
                            contentAlignment = Alignment.Center
                        ) {
                            ShieldVectorIcon(color = if (allReady) BioLime else AmberWarn, sizeDp = 17)
                        }
                        Column {
                            Text(
                                text = "Non-Root Background Shield",
                                fontFamily = PlusJakartaSans,
                                fontSize = 13.5.sp,
                                fontWeight = FontWeight.SemiBold,
                                color = TextPrimary
                            )
                            val detail = when {
                                !hasMicPerm -> "Tap to grant Microphone permission"
                                !batteryUnrestricted -> "Tap to set Unrestricted Battery for screen-off wake"
                                state.micFgsArmed -> "Unrestricted battery · BG mic pass armed"
                                else -> "Unrestricted battery · Ready for Auto On-Demand"
                            }
                            Text(
                                text = detail,
                                fontFamily = PlusJakartaSans,
                                fontSize = 11.5.sp,
                                color = if (allReady) TextSecondary else AmberWarn
                            )
                        }
                    }
                }
                val dotColor = if (!isNonRootUi) {
                    if (state.hookConfirmedAlive) BioLime else if (dozeExempt) BioTeal else TextMuted
                } else {
                    when {
                        !hasMicPerm || !batteryUnrestricted -> AmberWarn
                        state.micFgsArmed -> BioLime
                        else -> BioTeal
                    }
                }
                Box(
                    modifier = Modifier
                        .size(9.dp)
                        .clip(CircleShape)
                        .background(dotColor)
                )
            }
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
        LiquidGlassCard {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = "PAIRED WORKSTATION",
                            fontFamily = JetBrainsMono,
                            fontSize = 10.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            letterSpacing = 0.6.sp,
                            color = TextSecondary
                        )
                        Text(
                            text = pcName,
                            fontFamily = PlusJakartaSans,
                            fontSize = 17.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = TextPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(13.dp))
                            .background(Color(0x14E8FFF6))
                            .border(1.dp, Color(0x28E8FFF6), RoundedCornerShape(13.dp))
                            .clickable(onClick = onPasteJson)
                            .padding(horizontal = 13.dp, vertical = 8.dp)
                    ) {
                        Text(
                            text = "Paste JSON",
                            fontFamily = PlusJakartaSans,
                            fontSize = 12.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = TextPrimary
                        )
                    }
                }

                GlassTextField(
                    label = "PC LAN IP (Room Wi-Fi)",
                    value = lanIp,
                    placeholder = "192.168.10.30",
                    onValueChange = onLanChange
                )
                GlassTextField(
                    label = "PC Tailscale IP (Mobile Data / Remote)",
                    value = tsIp,
                    placeholder = "100.x.x.x",
                    onValueChange = onTsChange
                )
                GlassTextField(
                    label = "PC Bluetooth MAC (Offline RFCOMM)",
                    value = btMac,
                    placeholder = "AA:BB:CC:DD:EE:FF",
                    onValueChange = onBtChange
                )

                // Bluetooth Pairing Status Pill
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(13.dp))
                        .background(if (btStatus.first) BioLimeSoft else AmberSoft)
                        .border(1.dp, if (btStatus.first) BioLimeBorder else AmberBorder, RoundedCornerShape(13.dp))
                        .padding(horizontal = 12.dp, vertical = 9.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Box(
                        modifier = Modifier
                            .size(7.dp)
                            .clip(CircleShape)
                            .background(if (btStatus.first) BioLime else AmberWarn)
                    )
                    Text(
                        text = btStatus.second,
                        fontFamily = PlusJakartaSans,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.Medium,
                        color = if (btStatus.first) BioLime else AmberWarn
                    )
                }

                NeonLimePrimaryButton(
                    text = "Save & Reconnect",
                    onClick = onSaveAndConnect
                )
            }
        }

        // Hardware Wake-on-Packet Status Card
        LiquidGlassCard {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "Hardware Wake-on-Packet",
                        fontFamily = PlusJakartaSans,
                        fontSize = 13.5.sp,
                        fontWeight = FontWeight.SemiBold,
                        color = TextPrimary
                    )
                    Text(
                        text = "Screen-off listener on TCP/UDP :48722",
                        fontFamily = JetBrainsMono,
                        fontSize = 11.sp,
                        color = TextSecondary,
                        modifier = Modifier.padding(top = 2.dp)
                    )
                }
                Box(
                    modifier = Modifier
                        .clip(CircleShape)
                        .background(if (masterOn) BioLimeSoft else Color(0x1894A3B8))
                        .border(1.dp, if (masterOn) BioLimeBorder else Color(0x3094A3B8), CircleShape)
                        .padding(horizontal = 11.dp, vertical = 5.dp)
                ) {
                    Text(
                        text = if (masterOn) "ARMED" else "IDLE",
                        fontFamily = JetBrainsMono,
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.Bold,
                        color = if (masterOn) BioLime else TextSecondary
                    )
                }
            }
        }
    }

    // ========================================================================
    //  TAB 2: SYSTEM, AUDIO & ROOT SHIELD
    // ========================================================================
    @Composable
    private fun SystemTab(
        state: PhoneUiState,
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
        onOpenAppSettings: () -> Unit
    ) {
        LiquidGlassCard {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(
                    text = "AUDIO & INDICATORS",
                    fontFamily = JetBrainsMono,
                    fontSize = 10.5.sp,
                    fontWeight = FontWeight.SemiBold,
                    letterSpacing = 0.6.sp,
                    color = TextSecondary
                )

                LiquidToggleRow(
                    title = "Opus 48 kHz Codec",
                    subtitle = "Ultra-low latency VoIP · OFF = raw PCM16",
                    checked = codecOpus,
                    onCheckedChange = onCodecChange
                )
                GlassHairlineDivider()
                LiquidToggleRow(
                    title = "Hardware Noise Suppressor",
                    subtitle = "Android AudioFX · OFF = clean raw voice",
                    checked = hwNs,
                    onCheckedChange = onHwNsChange
                )
                GlassHairlineDivider()
                LiquidToggleRow(
                    title = "Floating Live Glass Pill",
                    subtitle = "Compact draggable overlay when PC records",
                    checked = overlayPill,
                    onCheckedChange = onOverlayChange
                )
                GlassHairlineDivider()
                LiquidToggleRow(
                    title = "Subtle Haptic Pulse",
                    subtitle = "Gentle buzz on mic capture start & stop",
                    checked = haptics,
                    onCheckedChange = onHapticsChange
                )
            }
        }

        val isNonRootUi = (rootAvailable == false && !state.hookConfirmedAlive)
        if (!isNonRootUi) {
            LiquidGlassCard {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text(
                        text = "KERNELSU ROOT & VECTOR / LSPOSED",
                        fontFamily = JetBrainsMono,
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.SemiBold,
                        letterSpacing = 0.6.sp,
                        color = TextSecondary
                    )

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        TelemetryTile(
                            label = "KERNELSU ROOT",
                            value = when (rootAvailable) {
                                true -> "GRANTED"
                                false -> "NO ROOT"
                                null -> "CHECKING"
                            },
                            valueColor = if (rootAvailable == true) BioLime else TextSecondary,
                            modifier = Modifier.weight(1f)
                        )
                        TelemetryTile(
                            label = "OXYGENOS DOZE",
                            value = if (dozeExempt) "WHITELISTED" else "STANDARD",
                            valueColor = if (dozeExempt) BioLime else AmberWarn,
                            modifier = Modifier.weight(1f)
                        )
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        TelemetryTile(
                            label = "LSPOSED HOOK",
                            value = if (state.hookConfirmedAlive) "VERIFIED" else "PENDING",
                            valueColor = if (state.hookConfirmedAlive) BioTeal else TextSecondary,
                            modifier = Modifier.weight(1f)
                        )
                        TelemetryTile(
                            label = "YIELD SPEED",
                            value = if (state.lastYieldReleaseUs > 0)
                                "${"%.2f".format(state.lastYieldReleaseUs / 1000.0)} ms"
                            else "Ready",
                            valueColor = TextPrimary,
                            modifier = Modifier.weight(1f)
                        )
                    }

                    if (rootMsg.isNotBlank()) {
                        Text(
                            text = rootMsg,
                            fontFamily = JetBrainsMono,
                            fontSize = 11.sp,
                            color = BioTeal
                        )
                    }

                    NeonLimePrimaryButton(
                        text = "Apply 1-Tap KernelSU Optimizations",
                        onClick = onApplyRoot
                    )
                }
            }
        } else {
            LiquidGlassCard(
                accentBorder = if (batteryUnrestricted && hasMicPerm) BioLimeBorder else AmberBorder
            ) {
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text(
                        text = "NON-ROOT BACKGROUND SHIELD",
                        fontFamily = JetBrainsMono,
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.SemiBold,
                        letterSpacing = 0.6.sp,
                        color = TextSecondary
                    )

                    Text(
                        text = "No root required. Set Battery Mode to Unrestricted so Auto On-Demand wakes smoothly even when your screen is off.",
                        fontFamily = PlusJakartaSans,
                        fontSize = 12.sp,
                        color = TextSecondary
                    )

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        TelemetryTile(
                            label = "MIC PERMISSION",
                            value = if (hasMicPerm) "GRANTED" else "MISSING",
                            valueColor = if (hasMicPerm) BioLime else AmberWarn,
                            modifier = Modifier.weight(1f)
                        )
                        TelemetryTile(
                            label = "BATTERY MODE",
                            value = if (batteryUnrestricted) "UNRESTRICTED" else "OPTIMIZED",
                            valueColor = if (batteryUnrestricted) BioLime else AmberWarn,
                            modifier = Modifier.weight(1f)
                        )
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        TelemetryTile(
                            label = "BG MIC PASS",
                            value = when {
                                state.micFgsArmed -> "ARMED"
                                !state.masterOn -> "ON POWER"
                                else -> "OPEN ONCE"
                            },
                            valueColor = when {
                                state.micFgsArmed -> BioLime
                                !state.masterOn -> TextSecondary
                                else -> AmberWarn
                            },
                            modifier = Modifier.weight(1f)
                        )
                        TelemetryTile(
                            label = "OVERLAY PILL",
                            value = if (overlayGranted) "ALLOWED" else "OPTIONAL",
                            valueColor = if (overlayGranted) BioTeal else TextSecondary,
                            modifier = Modifier.weight(1f)
                        )
                    }

                    if (!hasMicPerm) {
                        NeonLimePrimaryButton(
                            text = "Grant Microphone Permission",
                            onClick = onRequestMicPermission
                        )
                    } else if (!batteryUnrestricted) {
                        NeonLimePrimaryButton(
                            text = "Allow Unrestricted Battery (1-Tap)",
                            onClick = onRequestBatteryUnrestricted
                        )
                    } else {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(13.dp))
                                .background(BioLimeSoft)
                                .border(1.dp, BioLimeBorder, RoundedCornerShape(13.dp))
                                .padding(horizontal = 12.dp, vertical = 9.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp)
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(7.dp)
                                    .clip(CircleShape)
                                    .background(BioLime)
                            )
                            Text(
                                text = "Android Battery Optimization is Unrestricted — ready for screen-off Auto On-Demand!",
                                fontFamily = PlusJakartaSans,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Medium,
                                color = BioLime
                            )
                        }
                    }

                    GlassSecondaryButton(
                        text = "Open Phone App Battery & Auto-Launch Settings",
                        onClick = onOpenAppSettings
                    )

                    Text(
                        text = "Tip (Samsung / Xiaomi / OnePlus / Realme): In App Settings → Battery choose 'Unrestricted', enable Auto-Launch if shown, and lock BrokenMic in Recent Apps.",
                        fontFamily = PlusJakartaSans,
                        fontSize = 11.sp,
                        color = TextMuted
                    )
                }
            }
        }
    }

    // ========================================================================
    //  LIQUID GLASS PRIMITIVES & ANIMATED VISUALS
    // ========================================================================
    @Composable
    private fun LiquidAuroraBackground(isMasterOn: Boolean, isLive: Boolean, isWarn: Boolean) {
        val infinite = rememberInfiniteTransition(label = "Aurora")
        val phase by infinite.animateFloat(
            initialValue = 0f,
            targetValue = 6.2831855f,
            animationSpec = infiniteRepeatable(
                animation = tween(durationMillis = 16000, easing = LinearEasing),
                repeatMode = RepeatMode.Restart
            ),
            label = "AuroraPhase"
        )

        val alphaScale by animateFloatAsState(
            targetValue = when {
                !isMasterOn -> 0.30f
                isLive -> 1.15f
                else -> 0.85f
            },
            animationSpec = tween(500),
            label = "AuroraAlpha"
        )

        val topOrbColor by animateColorAsState(
            targetValue = if (isWarn) Color(0xFFF59E0B) else BioLime,
            animationSpec = tween(450),
            label = "TopOrbColor"
        )

        Canvas(modifier = Modifier.fillMaxSize()) {
            val w = size.width
            val h = size.height

            // Orb 1 (Top-Right Neon Bio-Lime)
            val c1 = Offset(
                x = w * (0.86f + 0.08f * cos(phase)),
                y = h * (0.09f + 0.04f * sin(phase))
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(topOrbColor.copy(alpha = 0.24f * alphaScale), Color.Transparent),
                    center = c1,
                    radius = w * 0.78f
                ),
                radius = w * 0.78f,
                center = c1
            )

            // Orb 2 (Mid-Left Bio-Teal)
            val c2 = Offset(
                x = w * (0.08f + 0.07f * sin(phase * 0.8f)),
                y = h * (0.44f + 0.05f * cos(phase * 0.7f))
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(BioTeal.copy(alpha = 0.18f * alphaScale), Color.Transparent),
                    center = c2,
                    radius = w * 0.72f
                ),
                radius = w * 0.72f,
                center = c2
            )

            // Orb 3 (Bottom-Right Emerald/Lime Mist)
            val c3 = Offset(
                x = w * (0.82f - 0.06f * sin(phase)),
                y = h * (0.88f + 0.03f * cos(phase))
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Color(0xFF84CC16).copy(alpha = 0.15f * alphaScale), Color.Transparent),
                    center = c3,
                    radius = w * 0.65f
                ),
                radius = w * 0.65f,
                center = c3
            )
        }
    }

    @Composable
    private fun LiquidGlassCard(
        modifier: Modifier = Modifier,
        isHero: Boolean = false,
        accentBorder: Color? = null,
        onClick: (() -> Unit)? = null,
        content: @Composable BoxScope.() -> Unit
    ) {
        val shape = RoundedCornerShape(24.dp)
        val bgBrush = Brush.linearGradient(
            colors = if (isHero) listOf(GlassHeroTop, GlassHeroBottom) else listOf(GlassCardTop, GlassCardBottom),
            start = Offset(0f, 0f),
            end = Offset(600f, 900f)
        )
        val rimBrush = if (accentBorder != null) {
            Brush.linearGradient(
                colors = listOf(Color.White.copy(alpha = 0.24f), accentBorder, Color.White.copy(alpha = 0.05f))
            )
        } else {
            Brush.linearGradient(
                colors = listOf(Color.White.copy(alpha = 0.20f), Color(0x16A3FF3C), Color.White.copy(alpha = 0.04f))
            )
        }

        Box(
            modifier = modifier
                .fillMaxWidth()
                .clip(shape)
                .background(bgBrush)
                .border(1.dp, rimBrush, shape)
                .let { if (onClick != null) it.clickable(onClick = onClick) else it }
                .padding(16.dp),
            content = content
        )
    }

    @Composable
    private fun PowerRingOrb(isOn: Boolean, isLive: Boolean, isWarn: Boolean, onClick: () -> Unit) {
        val infinite = rememberInfiniteTransition(label = "PowerPulse")
        val pulse by infinite.animateFloat(
            initialValue = 0f,
            targetValue = 1f,
            animationSpec = infiniteRepeatable(
                animation = tween(1750, easing = FastOutSlowInEasing),
                repeatMode = RepeatMode.Restart
            ),
            label = "PulseProgress"
        )

        val ringColor by animateColorAsState(
            targetValue = when {
                !isOn -> Color(0x45E8FFF6)
                isWarn -> AmberWarn
                isLive -> BioLime
                else -> BioTeal
            },
            animationSpec = tween(260),
            label = "PowerColor"
        )

        Box(
            modifier = Modifier
                .size(62.dp)
                .clickable(
                    interactionSource = remember { MutableInteractionSource() },
                    indication = null,
                    onClick = onClick
                ),
            contentAlignment = Alignment.Center
        ) {
            Canvas(modifier = Modifier.fillMaxSize()) {
                val center = Offset(size.width / 2f, size.height / 2f)
                val baseR = size.minDimension * 0.42f

                // Expanding sonar ring when LIVE
                if (isLive) {
                    val pr = baseR + (size.minDimension * 0.16f) * pulse
                    drawCircle(
                        color = ringColor.copy(alpha = (1f - pulse) * 0.55f),
                        radius = pr,
                        center = center,
                        style = Stroke(width = 2.dp.toPx())
                    )
                }

                // Soft glow halo when ON
                if (isOn) {
                    drawCircle(
                        brush = Brush.radialGradient(
                            colors = listOf(ringColor.copy(alpha = 0.30f), Color.Transparent),
                            center = center,
                            radius = baseR * 1.38f
                        ),
                        radius = baseR * 1.38f,
                        center = center
                    )
                }

                // Liquid glass orb body
                drawCircle(
                    brush = Brush.radialGradient(
                        colors = if (isOn)
                            listOf(Color.White.copy(alpha = 0.18f), ringColor.copy(alpha = 0.22f), Color(0xBB061015))
                        else
                            listOf(Color(0x22FFFFFF), Color(0xAA081117)),
                        center = Offset(center.x - baseR * 0.25f, center.y - baseR * 0.25f),
                        radius = baseR * 1.4f
                    ),
                    radius = baseR,
                    center = center
                )

                // Specular rim
                drawCircle(
                    color = ringColor,
                    radius = baseR,
                    center = center,
                    style = Stroke(width = 1.6.dp.toPx())
                )

                // Crisp power glyph
                val glyphR = baseR * 0.42f
                val sw = 2.4.dp.toPx()
                drawArc(
                    color = if (isOn) ringColor else TextSecondary,
                    startAngle = -52f,
                    sweepAngle = 284f,
                    useCenter = false,
                    topLeft = Offset(center.x - glyphR, center.y - glyphR),
                    size = Size(glyphR * 2f, glyphR * 2f),
                    style = Stroke(width = sw, cap = StrokeCap.Round)
                )
                drawLine(
                    color = if (isOn) ringColor else TextSecondary,
                    start = Offset(center.x, center.y - glyphR * 1.18f),
                    end = Offset(center.x, center.y - glyphR * 0.12f),
                    strokeWidth = sw,
                    cap = StrokeCap.Round
                )
            }
        }
    }

    @Composable
    private fun LiquidAcousticVisualizer(
        rmsLevel: Float,
        isLive: Boolean,
        isStandby: Boolean,
        isMuted: Boolean,
        isYielded: Boolean,
        isMasterOn: Boolean
    ) {
        val barCount = 32
        val bars = remember { FloatArray(barCount) { 0.08f } }
        var tick by remember { mutableLongStateOf(0L) }
        val latestRms by rememberUpdatedState(rmsLevel)
        val latestLive by rememberUpdatedState(isLive)
        val latestStandby by rememberUpdatedState(isStandby)

        LaunchedEffect(isLive, isStandby) {
            var phase = 0f
            while (true) {
                withFrameNanos {
                    phase += 0.085f
                    val amp = (latestRms * 4.2f).coerceIn(0f, 1f)
                    for (i in 0 until barCount) {
                        val centerWeight = 1f - abs(i - (barCount - 1) / 2f) / ((barCount - 1) / 2f)
                        val target = when {
                            latestLive -> {
                                val mod = 0.52f +
                                    0.24f * sin(phase * 2.0f + i * 0.48f) +
                                    0.18f * cos(phase * 3.1f - i * 0.31f)
                                val energy = max(0.11f, amp * 1.15f + 0.08f)
                                (energy * mod * (0.45f + 0.65f * centerWeight)).coerceIn(0.08f, 0.98f)
                            }
                            latestStandby -> (0.09f + 0.03f * sin(phase * 0.8f + i * 0.28f)).coerceIn(0.06f, 0.16f)
                            else -> 0.06f
                        }
                        val cur = bars[i]
                        val alpha = if (target > cur) 0.34f else 0.15f
                        bars[i] = cur + (target - cur) * alpha
                    }
                    tick++
                }
            }
        }

        val dbText = when {
            !isMasterOn -> "OFF"
            isYielded -> "YIELDED"
            isMuted -> "MUTED"
            isLive -> {
                val db = if (rmsLevel > 0.0001f) (20.0 * log10(rmsLevel.toDouble())).coerceIn(-60.0, 0.0) else -60.0
                "${"%.1f".format(db)} dBFS"
            }
            else -> "-∞ dBFS"
        }

        val dbColor = when {
            !isMasterOn -> TextMuted
            isYielded || isMuted -> AmberWarn
            isLive -> BioLime
            else -> BioTeal
        }

        Column(
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(16.dp))
                .background(Color(0x9403080C))
                .border(1.dp, Color(0x16E8FFF6), RoundedCornerShape(16.dp))
                .padding(horizontal = 12.dp, vertical = 10.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "ACOUSTIC INPUT",
                    fontFamily = JetBrainsMono,
                    fontSize = 10.sp,
                    fontWeight = FontWeight.Medium,
                    letterSpacing = 0.8.sp,
                    color = TextSecondary
                )
                Text(
                    text = dbText,
                    fontFamily = JetBrainsMono,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.SemiBold,
                    color = dbColor
                )
            }
            Spacer(Modifier.height(8.dp))
            Canvas(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(48.dp)
            ) {
                // Observe tick to trigger 60fps redraw
                @Suppress("UNUSED_VARIABLE")
                val frame = tick
                val gap = 3.5.dp.toPx()
                val barW = ((size.width - gap * (barCount - 1)) / barCount).coerceAtLeast(2f)
                val brush = when {
                    isMuted || isYielded -> Brush.verticalGradient(listOf(AmberWarn.copy(0.65f), Color(0x40D97706)))
                    !isMasterOn -> Brush.verticalGradient(listOf(Color(0x3894A3B8), Color(0x1E475569)))
                    isStandby -> Brush.verticalGradient(listOf(BioTeal.copy(0.60f), BioTeal.copy(0.22f)))
                    else -> Brush.verticalGradient(listOf(BioLime, BioTeal))
                }
                for (i in 0 until barCount) {
                    val hFrac = bars[i]
                    val bh = max(4.dp.toPx(), hFrac * (size.height - 4.dp.toPx()))
                    val x = i * (barW + gap)
                    val y = (size.height - bh) / 2f
                    drawRoundRect(
                        brush = brush,
                        topLeft = Offset(x, y),
                        size = Size(barW, bh),
                        cornerRadius = CornerRadius(barW / 2f, barW / 2f)
                    )
                }
            }
        }
    }

    @Composable
    private fun TelemetryTile(
        label: String,
        value: String,
        modifier: Modifier = Modifier,
        valueColor: Color = TextPrimary
    ) {
        Column(
            modifier = modifier
                .clip(RoundedCornerShape(14.dp))
                .background(GlassSubTileBg)
                .border(1.dp, GlassSubTileBorder, RoundedCornerShape(14.dp))
                .padding(horizontal = 10.dp, vertical = 8.dp)
        ) {
            Text(
                text = label,
                fontFamily = JetBrainsMono,
                fontSize = 9.5.sp,
                fontWeight = FontWeight.Medium,
                letterSpacing = 0.4.sp,
                color = TextSecondary,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            Spacer(Modifier.height(2.dp))
            Text(
                text = value,
                fontFamily = JetBrainsMono,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
                color = valueColor,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
    }

    @Composable
    private fun TransportMeshTile(
        title: String,
        subtitle: String,
        active: Boolean,
        ready: Boolean,
        modifier: Modifier = Modifier
    ) {
        val bg = if (active) BioLimeSoft else GlassSubTileBg
        val borderCol = if (active) BioLimeBorder else GlassSubTileBorder
        val titleCol = if (active) BioLime else if (ready) TextPrimary else TextSecondary
        val subCol = when {
            active -> TextPrimary
            ready -> BioTeal
            else -> TextMuted
        }

        Column(
            modifier = modifier
                .clip(RoundedCornerShape(14.dp))
                .background(bg)
                .border(1.dp, borderCol, RoundedCornerShape(14.dp))
                .padding(vertical = 9.dp, horizontal = 6.dp),
            horizontalAlignment = Alignment.CenterHorizontally
        ) {
            Text(
                text = title,
                fontFamily = PlusJakartaSans,
                fontSize = 11.5.sp,
                fontWeight = if (active) FontWeight.Bold else FontWeight.SemiBold,
                color = titleCol,
                maxLines = 1
            )
            Spacer(Modifier.height(2.dp))
            Text(
                text = subtitle,
                fontFamily = JetBrainsMono,
                fontSize = 9.5.sp,
                color = subCol,
                maxLines = 1
            )
        }
    }

    @Composable
    private fun GlassTextField(
        label: String,
        value: String,
        placeholder: String,
        onValueChange: (String) -> Unit
    ) {
        Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
            Text(
                text = label,
                fontFamily = PlusJakartaSans,
                fontSize = 11.5.sp,
                fontWeight = FontWeight.Medium,
                color = TextSecondary
            )
            OutlinedTextField(
                value = value,
                onValueChange = onValueChange,
                singleLine = true,
                placeholder = {
                    Text(placeholder, fontFamily = JetBrainsMono, fontSize = 13.sp, color = TextMuted)
                },
                textStyle = TextStyle(
                    fontFamily = JetBrainsMono,
                    fontSize = 13.5.sp,
                    color = TextPrimary
                ),
                shape = RoundedCornerShape(14.dp),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedContainerColor = GlassInputBg,
                    unfocusedContainerColor = GlassInputBg,
                    focusedBorderColor = BioLime,
                    unfocusedBorderColor = Color(0x20E8FFF6),
                    cursorColor = BioLime
                ),
                modifier = Modifier.fillMaxWidth()
            )
        }
    }

    @Composable
    private fun NeonLimePrimaryButton(text: String, onClick: () -> Unit) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(16.dp))
                .background(Brush.horizontalGradient(listOf(BioLime, BioTeal)))
                .border(1.dp, Color(0x66FFFFFF), RoundedCornerShape(16.dp))
                .clickable(onClick = onClick)
                .padding(vertical = 13.dp),
            contentAlignment = Alignment.Center
        ) {
            Text(
                text = text,
                fontFamily = PlusJakartaSans,
                fontWeight = FontWeight.Bold,
                fontSize = 13.5.sp,
                color = OnBioLime
            )
        }
    }

    @Composable
    private fun GlassSecondaryButton(text: String, onClick: () -> Unit) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(16.dp))
                .background(Color(0x12E8FFF6))
                .border(1.dp, Color(0x28E8FFF6), RoundedCornerShape(16.dp))
                .clickable(onClick = onClick)
                .padding(vertical = 12.dp, horizontal = 12.dp),
            contentAlignment = Alignment.Center
        ) {
            Text(
                text = text,
                fontFamily = PlusJakartaSans,
                fontWeight = FontWeight.SemiBold,
                fontSize = 12.5.sp,
                color = TextPrimary
            )
        }
    }

    @Composable
    private fun LiquidToggleRow(
        title: String,
        subtitle: String,
        checked: Boolean,
        onCheckedChange: (Boolean) -> Unit
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .clickable(
                    interactionSource = remember { MutableInteractionSource() },
                    indication = null
                ) { onCheckedChange(!checked) }
                .padding(vertical = 2.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                Text(
                    text = title,
                    fontFamily = PlusJakartaSans,
                    fontSize = 13.5.sp,
                    fontWeight = FontWeight.SemiBold,
                    color = TextPrimary
                )
                Text(
                    text = subtitle,
                    fontFamily = PlusJakartaSans,
                    fontSize = 11.5.sp,
                    color = TextSecondary,
                    modifier = Modifier.padding(top = 1.dp)
                )
            }
            LiquidGlassSwitch(checked = checked, onCheckedChange = onCheckedChange)
        }
    }

    @Composable
    private fun LiquidGlassSwitch(checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
        val trackBg by animateColorAsState(
            targetValue = if (checked) BioLimeSoft else Color(0x1AE8FFF6),
            animationSpec = tween(220),
            label = "SwitchTrack"
        )
        val trackBorder by animateColorAsState(
            targetValue = if (checked) BioLime else Color(0x28E8FFF6),
            animationSpec = tween(220),
            label = "SwitchBorder"
        )
        val thumbColor by animateColorAsState(
            targetValue = if (checked) BioLime else Color(0xFFCBD5E1),
            animationSpec = tween(220),
            label = "SwitchThumb"
        )
        val thumbOffset by animateDpAsState(
            targetValue = if (checked) 20.dp else 0.dp,
            animationSpec = spring(dampingRatio = 0.65f, stiffness = 500f),
            label = "SwitchOffset"
        )

        Box(
            modifier = Modifier
                .width(48.dp)
                .height(28.dp)
                .clip(CircleShape)
                .background(trackBg)
                .border(1.dp, trackBorder, CircleShape)
                .clickable(
                    interactionSource = remember { MutableInteractionSource() },
                    indication = null
                ) { onCheckedChange(!checked) }
                .padding(4.dp),
            contentAlignment = Alignment.CenterStart
        ) {
            Box(
                modifier = Modifier
                    .offset(x = thumbOffset)
                    .size(20.dp)
                    .clip(CircleShape)
                    .background(thumbColor)
            )
        }
    }

    @Composable
    private fun GlassHairlineDivider() {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(1.dp)
                .background(Color(0x14E8FFF6))
        )
    }

    @Composable
    private fun FloatingGlassDock(selectedTab: Int, onSelectTab: (Int) -> Unit) {
        val dockShape = RoundedCornerShape(26.dp)
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .clip(dockShape)
                .background(Brush.verticalGradient(listOf(GlassDockTop, GlassDockBottom)))
                .border(
                    1.dp,
                    Brush.verticalGradient(listOf(Color.White.copy(0.22f), Color.White.copy(0.06f))),
                    dockShape
                )
                .padding(5.dp),
            horizontalArrangement = Arrangement.spacedBy(4.dp)
        ) {
            DockTabButton(
                label = "Live",
                selected = selectedTab == 0,
                onClick = { onSelectTab(0) },
                modifier = Modifier.weight(1f)
            ) { color -> MicVectorIcon(color = color, sizeDp = 18) }

            DockTabButton(
                label = "Connect",
                selected = selectedTab == 1,
                onClick = { onSelectTab(1) },
                modifier = Modifier.weight(1f)
            ) { color -> WifiVectorIcon(color = color, sizeDp = 18) }

            DockTabButton(
                label = "System",
                selected = selectedTab == 2,
                onClick = { onSelectTab(2) },
                modifier = Modifier.weight(1f)
            ) { color -> SlidersVectorIcon(color = color, sizeDp = 18) }
        }
    }

    @Composable
    private fun DockTabButton(
        label: String,
        selected: Boolean,
        onClick: () -> Unit,
        modifier: Modifier = Modifier,
        icon: @Composable (Color) -> Unit
    ) {
        val itemShape = RoundedCornerShape(20.dp)
        val fg by animateColorAsState(if (selected) BioLime else TextSecondary, tween(200), label = "DockFg")
        val bg by animateColorAsState(if (selected) BioLimeSoft else Color.Transparent, tween(200), label = "DockBg")
        val border by animateColorAsState(if (selected) BioLimeBorder else Color.Transparent, tween(200), label = "DockBorder")

        Column(
            modifier = modifier
                .clip(itemShape)
                .background(bg)
                .border(1.dp, border, itemShape)
                .clickable(onClick = onClick)
                .padding(vertical = 8.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(3.dp)
        ) {
            icon(fg)
            Text(
                text = label,
                fontFamily = PlusJakartaSans,
                fontSize = 11.sp,
                fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium,
                color = fg
            )
        }
    }

    // ========================================================================
    //  CRISP VECTOR CANVAS ICONS (Zero external icon-pack bloat)
    // ========================================================================
    @Composable
    private fun MicVectorIcon(color: Color, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 2.dp.toPx()
            val w = size.width
            val h = size.height
            drawRoundRect(
                color = color,
                topLeft = Offset(w * 0.34f, h * 0.08f),
                size = Size(w * 0.32f, h * 0.48f),
                cornerRadius = CornerRadius(w * 0.16f, w * 0.16f),
                style = Stroke(width = sw)
            )
            drawArc(
                color = color,
                startAngle = 0f,
                sweepAngle = 180f,
                useCenter = false,
                topLeft = Offset(w * 0.20f, h * 0.22f),
                size = Size(w * 0.60f, h * 0.52f),
                style = Stroke(width = sw, cap = StrokeCap.Round)
            )
            drawLine(color, Offset(w * 0.5f, h * 0.74f), Offset(w * 0.5f, h * 0.92f), sw, StrokeCap.Round)
            drawLine(color, Offset(w * 0.34f, h * 0.92f), Offset(w * 0.66f, h * 0.92f), sw, StrokeCap.Round)
        }
    }

    @Composable
    private fun MuteVectorIcon(color: Color, muted: Boolean, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 1.9.dp.toPx()
            val w = size.width
            val h = size.height
            drawRoundRect(
                color = color,
                topLeft = Offset(w * 0.35f, h * 0.10f),
                size = Size(w * 0.30f, h * 0.44f),
                cornerRadius = CornerRadius(w * 0.15f, w * 0.15f),
                style = Stroke(width = sw)
            )
            drawArc(
                color = color,
                startAngle = 0f,
                sweepAngle = 180f,
                useCenter = false,
                topLeft = Offset(w * 0.20f, h * 0.24f),
                size = Size(w * 0.60f, h * 0.48f),
                style = Stroke(width = sw, cap = StrokeCap.Round)
            )
            drawLine(color, Offset(w * 0.5f, h * 0.72f), Offset(w * 0.5f, h * 0.90f), sw, StrokeCap.Round)
            if (muted) {
                drawLine(color, Offset(w * 0.12f, h * 0.12f), Offset(w * 0.88f, h * 0.88f), sw, StrokeCap.Round)
            }
        }
    }

    @Composable
    private fun GlobeVectorIcon(color: Color, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 1.8.dp.toPx()
            val r = size.minDimension * 0.42f
            val c = Offset(size.width / 2f, size.height / 2f)
            drawCircle(color, r, c, style = Stroke(sw))
            drawLine(color, Offset(c.x - r, c.y), Offset(c.x + r, c.y), sw)
            drawOval(
                color = color,
                topLeft = Offset(c.x - r * 0.45f, c.y - r),
                size = Size(r * 0.90f, r * 2f),
                style = Stroke(sw)
            )
        }
    }

    @Composable
    private fun WifiVectorIcon(color: Color, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 2.dp.toPx()
            val w = size.width
            val h = size.height
            drawArc(color, -135f, 90f, false, Offset(w * 0.08f, h * 0.20f), Size(w * 0.84f, h * 0.84f), style = Stroke(sw, cap = StrokeCap.Round))
            drawArc(color, -135f, 90f, false, Offset(w * 0.24f, h * 0.38f), Size(w * 0.52f, h * 0.52f), style = Stroke(sw, cap = StrokeCap.Round))
            drawCircle(color, 1.8.dp.toPx(), Offset(w * 0.5f, h * 0.82f))
        }
    }

    @Composable
    private fun SlidersVectorIcon(color: Color, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 1.9.dp.toPx()
            val w = size.width
            val h = size.height
            val ys = listOf(h * 0.24f, h * 0.50f, h * 0.76f)
            val xs = listOf(w * 0.34f, w * 0.68f, w * 0.44f)
            for (i in 0..2) {
                drawLine(color, Offset(w * 0.12f, ys[i]), Offset(w * 0.88f, ys[i]), sw, StrokeCap.Round)
                drawCircle(ObsidianBg, 3.2.dp.toPx(), Offset(xs[i], ys[i]))
                drawCircle(color, 3.2.dp.toPx(), Offset(xs[i], ys[i]), style = Stroke(sw))
            }
        }
    }

    @Composable
    private fun ShieldVectorIcon(color: Color, sizeDp: Int) {
        Canvas(modifier = Modifier.size(sizeDp.dp)) {
            val sw = 1.9.dp.toPx()
            val w = size.width
            val h = size.height
            val p = Path().apply {
                moveTo(w * 0.50f, h * 0.08f)
                lineTo(w * 0.86f, h * 0.22f)
                lineTo(w * 0.86f, h * 0.52f)
                cubicTo(w * 0.86f, h * 0.74f, w * 0.68f, h * 0.86f, w * 0.50f, h * 0.94f)
                cubicTo(w * 0.32f, h * 0.86f, w * 0.14f, h * 0.74f, w * 0.14f, h * 0.52f)
                lineTo(w * 0.14f, h * 0.22f)
                close()
            }
            drawPath(p, color, style = Stroke(sw, join = StrokeJoin.Round))
            val ck = Path().apply {
                moveTo(w * 0.34f, h * 0.52f)
                lineTo(w * 0.46f, h * 0.64f)
                lineTo(w * 0.68f, h * 0.40f)
            }
            drawPath(ck, color, style = Stroke(sw, cap = StrokeCap.Round, join = StrokeJoin.Round))
        }
    }

    private data class Quad<A, B, C, D>(val first: A, val second: B, val third: C, val fourth: D)
}
