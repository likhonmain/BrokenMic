<div align="center">

# 🎙️ BrokenMic

### Turn Any Android Phone Into a Zero-Touch, On-Demand Wireless Microphone for Windows

*Built because a broken laptop microphone shouldn't force you to click connect 10 times a day, break your phone's Messenger/calls, or hijack your laptop's Wi-Fi.*

<p>
  <a href="https://github.com/likhonmain/BrokenMic/releases/latest">
    <img src="https://img.shields.io/github/v/release/likhonmain/BrokenMic?style=for-the-badge&color=A3FF3C&label=Latest%20Release" alt="Latest Release" />
  </a>
  <a href="https://github.com/likhonmain/BrokenMic/actions/workflows/build-and-release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/likhonmain/BrokenMic/build-and-release.yml?style=for-the-badge&label=CI%20Build" alt="Build Status" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-2DD4BF?style=for-the-badge" alt="MIT License" />
  </a>
</p>

<p>
  <img src="https://img.shields.io/badge/Version-v1.5.0-A3FF3C?style=flat-square&logoColor=black" alt="Version v1.5.0" />
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(.NET%208)-0078D6?style=flat-square&logo=windows" alt="Windows" />
  <img src="https://img.shields.io/badge/Android-10%20%E2%80%93%2016%20(Root%20%2B%20Non--Root)-3DDC84?style=flat-square&logo=android&logoColor=black" alt="Android" />
  <img src="https://img.shields.io/badge/Audio-Opus%2048kHz%20%2B%20FEC-F59E0B?style=flat-square" alt="Opus 48kHz" />
</p>

<p>
  <a href="https://github.com/likhonmain/BrokenMic/releases/latest"><b>⬇️ Download Windows Installer &amp; Android APK (v1.5.0)</b></a>
  &nbsp;&bull;&nbsp;
  <a href="#-2-minute-quick-start"><b>🚀 Quick Start</b></a>
  &nbsp;&bull;&nbsp;
  <a href="#-whats-new-in-v150"><b>✨ What's New</b></a>
  &nbsp;&bull;&nbsp;
  <a href="#-real-measured-benchmarks"><b>📊 Benchmarks</b></a>
  &nbsp;&bull;&nbsp;
  <a href="protocol/PROTOCOL.md"><b>📡 Wire Protocol</b></a>
</p>

</div>

---

## ✨ Why BrokenMic?

Existing phone-as-mic apps (AudioRelay, WO Mic, AndroidMic, etc.) all suffer from the same daily frustrations:
1. You have to **manually start and click connect** on both phone and PC every time you come back to your room.
2. Leaving them connected keeps Android's microphone **locked 24/7**, breaking Messenger, WhatsApp, voice notes, and phone calls.
3. The moment your phone switches to **mobile data**, a **second Wi-Fi network**, or goes **offline**, streaming dies — unless you turn on a hotspot that kills your laptop's Wi-Fi.
4. When recording on Windows, you have **no clear indicator** telling you whether audio is actually arriving from your phone or silently dead.

**BrokenMic solves all four in one unified open-source system — on both rooted and non-rooted Android phones:**

| Feature | **BrokenMic v1.5.0** | AudioRelay | WO Mic | MicYou / AndroidMic |
| :--- | :---: | :---: | :---: | :---: |
| **Windows On-Demand Mic Trigger** *(phone mic stays OFF when idle)* | **✅ Yes (WASAPI)** | ❌ Always open | ❌ Always open | ❌ Always open |
| **Android Mic Yield** *(Messenger / WhatsApp / Calls never fail)* | **✅ Non-Root + LSPosed** | ❌ Often blocks apps | ❌ Often blocks apps | ❌ No |
| **Android 14–16 Screen-Off Background Mic Capture** | **✅ Root + Non-Root** | ⚠️ Blocked by OS | ⚠️ Blocked by OS | ⚠️ Blocked by OS |
| **Zero-Conflict Offline Fallback** *(keeps laptop Wi-Fi untouched)* | **✅ BT RFCOMM Opus** | ❌ No | ⚠️ Low-quality / flaky | ⚠️ Partial |
| **2nd Wi-Fi / Mobile Data / Outside Support** | **✅ Tailscale UDP** | ❌ Same LAN only | ❌ Same LAN only | ❌ Same LAN only |
| **Broadcast-Proof Zero-Touch LAN Auto-Discovery** | **✅ Broadcast + `/24` + Wake** | ❌ Manual click | ❌ Manual IP | ⚠️ Basic |
| **Auto-Appearing Floating Live Voice HUD + Error Alerts** | **✅ PC &amp; Mobile** | ❌ No | ❌ No | ❌ No |
| **1-Click Master ON/OFF + Instant Multi-Phone Switching** | **✅ First-Wins + Primary + Swap** | ❌ No | ❌ No | ❌ No |
| **Native Windows Installer + Desktop &amp; Start Menu Shortcuts** | **✅ Setup EXE + MSI + Portable** | ✅ Yes | ✅ Yes | ❌ No |
| **100% Open Source &amp; Free** | **✅ MIT** | ❌ Closed / Paid | ❌ Closed / Paid | ✅ GPL |

---

## 🆕 What's New in v1.5.0

* **Full Non-Root Android 10–16 Support + Setup Assistant:** Auto On-Demand background mic arming, intelligent mic-sharing backoff for non-rooted phones, and a built-in **Non-Root Setup Assistant** (battery optimization, permissions, and Bluetooth pairing checks), while keeping the `<15 ms` LSPosed/KernelSU hook path intact for rooted phones.
* **Synced Liquid Obsidian + Neon Bio-Lime Design (Windows &amp; Android):** Frameless deep obsidian glass (`#070D11`), Neon Bio-Lime (`#A3FF3C`) &amp; Bio-Teal (`#2DD4BF`) accents, embedded `Plus Jakarta Sans` + `JetBrains Mono` typography, 28-bar 60 fps visualizer on Windows, edge-to-edge aurora Compose UI on Android, and a matching Neon Bio-Lime adaptive Android app icon.
* **Native Windows Installers (Inno Setup `.exe`, WiX `.msi`) &amp; Self-Contained Portable Edition:** Standard Windows Setup Wizard supporting both All-Users (`Program Files`) and Per-User installs, native `.msi` package with Repair/Modify/Remove, true self-contained Portable `.zip` (zero signing/install required), and full Windows 11 taskbar + resizable `WindowChrome` desktop integration.
* **Screen-Off Standby Reliability:** TCP + UDP Wake-on-Packet (port `48722`), self-healing 1 s heartbeat flags, and zombie-session `REHELLO_REQUIRED` recovery eliminate Android screen-off / OxygenOS cgroup sleep stalls.
* **Windows v1.5.0 Control Deck Fixes:**
  * Smooth click-to-point **Microphone Gain slider (`0.2x–4.0x`)** with live thread-safe DSP updates and atomic config persistence.
  * Instant, single-click **Multi-Phone Switching &amp; Primary Selection** (in-place phone cards prevent button drops during telemetry updates, manual `Use Now` choices are never hijacked by background `HELLO` reconnects, and stall timers reset cleanly on switch).
  * Resilient **Connect &amp; System** tab with non-blocking network endpoint refresh, `QRCoder` startup preloading, and safe fallback isolation.

---

## 🧠 How It Works (Architecture)

```mermaid
flowchart LR
    subgraph Phone["📱 Android 10–16 (Single APK · Non-Root + Embedded LSPosed)"]
        MIC["AudioRecord 48kHz<br/>(Closed when PC Idle!)"]
        ENC["Opus 48kHz + FEC<br/>(or PCM16)"]
        YIELD["Mic Yield Coordinator<br/>Non-Root Backoff + Optional<br/>LSPosed system_server Hook"]
        TM["4-Tier Transport Manager<br/>1. USB ADB  2. LAN Wi-Fi<br/>3. Tailscale  4. BT RFCOMM"]
        QS["Quick Settings Tiles<br/>+ Floating Pill + Non-Root Assistant"]
        MIC --> ENC --> TM
        YIELD -.->|YIELD / RESUME| MIC
    end

    subgraph PC["💻 Windows 10 / 11 (.NET 8 Installer + Tray + Glass Deck + HUD)"]
        RX["Multi-Transport Server<br/>UDP / TCP / WinRT RFCOMM + BLE<br/>+ Wake-on-Packet (48722)"]
        JB["Adaptive Jitter Buffer<br/>Opus FEC / PLC Decoder"]
        DSP["Clean Voice Pipeline<br/>Raw Transparent Default<br/>+ Gain (0.2x–4.0x) / 80Hz HPF / Gate / Limiter"]
        VBC["Broken Mic Virtual Input<br/>(VB-CABLE Backend)"]
        MON["WASAPI + Mic Privacy Monitor<br/>On-Demand Capture Detector"]
        HUD["Auto-Appearing Floating HUD<br/>12-Bar Meter + Global Hotkeys"]
        RX --> JB --> DSP --> VBC
        VBC -.->|Active App Detected| MON
        MON -.->|CMD_CAPTURE ON/OFF| RX
        DSP -.-> HUD
    end

    TM <==>|"BMIC v1 Framed Binary<br/>(Never hijacks laptop Wi-Fi!)"| RX
```

### 4-Tier Zero-Conflict Transport Waterfall
BrokenMic **never** uses a phone hotspot and **never** disconnects your laptop from its room Wi-Fi:

| Priority | Transport | When It Kicks In Automatically | Laptop Wi-Fi Untouched? |
| :---: | :--- | :--- | :---: |
| **1** | **🔌 USB (`adb reverse`)** | Phone plugged into laptop (auto-detected &amp; charges phone) | ✅ Yes |
| **2** | **📶 LAN Wi-Fi (UDP + Opus)** | Same room Wi-Fi (auto-discovered via broadcast, `/24` sweep &amp; BLE) | ✅ Yes |
| **3** | **🌐 Tailscale Mesh (UDP + Opus)** | 2nd room Wi-Fi, mobile data, or outside *(via Remote Mic tile)* | ✅ Yes |
| **4** | **🔵 Bluetooth Classic RFCOMM (Opus)** | Phone has **zero Wi-Fi &amp; zero mobile data** in your room *(no HFP audio degradation!)* | ✅ Yes |

---

## 🎯 Key Features

### ⚡ True On-Demand Microphone (Zero Idle Capture)
* Windows monitors your virtual microphone via **`IAudioSessionManager2`** plus the Windows Microphone Privacy ConsentStore fallback (catching Win32, UWP, and browser apps alike).
* While you're just browsing or watching videos, BrokenMic stays in **Standby** — your phone's `AudioRecord` is **100% closed** (no green mic dot, no battery burn, zero contention with phone apps).
* The millisecond Discord, Google Meet, Zoom, OBS, Antigravity, or Sound Recorder opens the mic, Windows wakes your phone mic in **~250 ms** (including screen-off TCP/UDP Wake-on-Packet) and closes it cleanly when you finish.

### 🛡️ Works Everywhere: Non-Root &amp; Root / LSPosed Mic Yielding
Even if you're **mid-call on your PC** and a phone call arrives or you record a voice message in Messenger / WhatsApp / Voice Recorder:
1. **Non-Root Android 10–16 (Out of the Box):** Built-in **Non-Root Setup Assistant**, background microphone foreground-service arming for Android 14–16 Auto On-Demand, and `AudioRecordingCallback` / `TelephonyCallback` / `AudioManager.OnModeChangedListener` mic-sharing backoff automatically pause and resume BrokenMic cleanly.
2. **Root / LSPosed / Vector Hook (`system_server`, Optional Power Mode):** Intercepts `AppOpsService` (`OP_RECORD_AUDIO` &amp; `OP_PHONE_CALL_MICROPHONE`) *before* the other app touches the audio HAL, synchronously releasing `AudioRecord` over `127.0.0.1:48799` (`0` leaked frames), plus hooks `ActiveServices` strictly for `com.likhon.brokenmic` so Android 14–16 screen-off capture works with zero extra setup.

### 📊 Liquid Obsidian + Neon Bio-Lime Glass UX
* **Windows Control Deck:** Frameless rounded obsidian glass tray-first popover (single-click tray icon to toggle, dark tray menu, custom `BrokenMic.ico`, 28-bar 60 fps acoustic visualizer, and 3 focused tabs: **Overview**, **Audio &amp; Input**, and **Connect &amp; System**).
* **PC Auto-Appearing Floating Live Pill:** Focus-safe (`WS_EX_NOACTIVATE`), draggable glass HUD that appears **only** while recording or confirming hotkeys — showing 12 live acoustic bars, active transport, RTT, recording app name, and 1-click mute.
* **Color-Coded System Tray Icon:** `Cool Slate` = OFF / Disconnected · `Bio-Teal` = Standby (mic free) · `Neon Bio-Lime` = LIVE · `Amber` = Yielded / Muted · `Crimson` = Alert / Error.
* **Mobile Indicators:** Rich ongoing notification with **Mute** &amp; **Turn Off** actions, toggleable floating live pill when PC is capturing, optional gentle haptic buzz on start/stop, and **2 Quick Settings tiles** (`BrokenMic` Master ON/OFF &amp; `Remote Mic`).

### 🎛️ Multi-Phone Friendly &amp; Clean Raw Voice Default
* **1-Click Master ON/OFF &amp; Instant Switching:** Multiple phones never fight — **First-Connected Wins + Preferred Primary (`☆ Primary` / `★ Primary`) + Instant `Use Now` Switch** in the Overview tab lets you hop between phones with a single click and zero dropped audio or hijack races.
* **Bit-Transparent Raw Voice by Default:** Zero crackly software filtering out of the box — your phone's clean 48 kHz microphone goes straight to Windows. Live **Microphone Gain (`0.2x–4.0x`)** with soft-knee anti-clipping limiter, optional **80 Hz Low-Cut Rumble Filter**, optional **Smooth Noise Gate (`-48 dB`)**, and drop-in native `rnnoise.dll` are available in **Audio &amp; Input**.
* **Zero Output Clutter + 1-Click `"Broken Mic"` Rename:** BrokenMic manages its virtual audio feeder automatically (never hijacking your laptop speakers/earbuds) and renames Windows' virtual input cleanly to **`Broken Mic`** in one click via CoreAudio COM `IPropertyStore` (instant, zero UAC).

---

## 📊 Real Measured Benchmarks

Measured directly on real hardware (**Windows 11 25H2** laptop + **OnePlus 15 `CPH2745` running Android 16 / OxygenOS 16** with KernelSU + Vector) alongside the automated Windows test suite:

| Measurement | Verified Result |
| :--- | :--- |
| **Automated Test Suite (`BrokenMic.Tests`, Release)** | **27 / 27 Passed** (`0` warnings, `0` errors) |
| **Live Room Wi-Fi RTT (Opus 48 kHz, 20 ms frames)** | **14.76 – 23.23 ms** (avg **20.50 ms**, **0.00% loss**) |
| **Live Tailscale Mesh RTT (`100.x → 100.x`, Opus 48 kHz)** | **17.96 ms** avg (**3.26 ms** jitter, **0.18 ms** PC decode) |
| **Live Room Wi-Fi Jitter (RFC 3550)** | **2.51 – 4.18 ms** avg |
| **Zero-Touch Cold LAN Auto-Discovery (blank prefs)** | **621 ms** (reconnects in **&lt;50 ms** once cached) |
| **Phone Opus 48 kHz Encode (`complexity = 3`)** | **3.22 – 7.52 ms** |
| **PC Opus Decode + Raw Voice Pipeline (`Release`)** | **0.18 – 0.38 ms** per 20 ms frame |
| **80 Hz High-Pass Rumble Attenuation (30 Hz vs 1 kHz)** | **17.1 dB** attenuation |
| **WASAPI On-Demand Capture Detection (`Broken Mic`)** | **125.3 – 139.5 ms** |
| **On-Demand Trigger → First Live Opus Frame** | **244.6 – 355.3 ms** |
| **Pre-Emptive Yield IPC → PC Paused** | **229.4 – 263.4 ms** (**0** leaked frames; auto-resumes in **927 ms**) |
| **Vector / LSPosed Hook in `system_server` (Android 16)** | **Verified Active** (`AppOpsService` + `ActiveServices`) |

---

## 🚀 2-Minute Quick Start

### Step 1 — Windows PC
1. Download **`BrokenMic-Windows-x64-Setup.exe`** *(recommended — self-contained, no .NET install needed!)* from the [**Latest Release**](https://github.com/likhonmain/BrokenMic/releases/latest) and run it.
   * Standard Windows Setup Wizard supporting All-Users (`C:\Program Files\BrokenMic`) or Per-User install, Desktop &amp; Start Menu shortcuts with Taskbar pinning support, silent tray auto-start, and a clean uninstaller in Windows Installed Apps.
   * Also available on the Releases page: **`BrokenMic-Windows-x64.msi`** *(standard Windows Installer MSI with Repair/Modify)* and **`BrokenMic-Windows-x64-Portable.zip`** *(self-contained portable edition — no install, no .NET runtime, and no signing required; keeps settings in `./Data`)*.
2. When Windows Defender Firewall prompts, allow **Private &amp; Public** networks.
3. If prompted, click **Install** in the Virtual Microphone banner (installs the free Microsoft-signed VB-CABLE backend once), then click **Rename** to label it **`Broken Mic`**.
4. In Windows **Settings → System → Sound → Input**, choose **`Broken Mic`** as your default microphone *(leave your **Output** on your normal laptop speakers / earbuds!)*.
5. *(Optional)* Pair your phone once in Windows Bluetooth Settings (for offline RFCOMM fallback) and sign in to **Tailscale** (for mobile data / 2nd Wi-Fi).

### Step 2 — Android Phone
1. Download and install **`BrokenMic-Android-v1.5.0.apk`** from the [**Latest Release**](https://github.com/likhonmain/BrokenMic/releases/latest).
2. Choose your setup path inside the app:
   * **Non-Root Phones:** Follow the built-in **Non-Root Setup Assistant** (grant Microphone / Notifications / Bluetooth permissions and set Battery usage to **Unrestricted** so Auto On-Demand works reliably in the background).
   * **Root / LSPosed Phones (Optional Enhanced Mode):** Tap **Apply 1-Tap KernelSU Root Optimizations**, enable **BrokenMic** in **LSPosed / Vector Manager** with scope **`System Framework` (`android`)**, and reboot once.
3. Add the **BrokenMic** and **Remote Mic** Quick Settings tiles to your notification shade.
4. Flip **BrokenMic ON** — it auto-discovers your PC and enters **Standby**!

### Daily Shortcuts
* **`Ctrl + Alt + P`** — Global **Power ON / OFF** hotkey anywhere on Windows *(shows a 1.8 s glass HUD confirmation pill)*.
* **`Ctrl + Alt + M`** — Global **Mute / Unmute** hotkey anywhere on Windows.
* **`Ctrl + Alt + B`** — **Summon / Hide** the BrokenMic glass window from anywhere.
* **Single-Click Tray Icon** — Toggle the tray-docked glass control deck.
* **Quick Settings `BrokenMic` Tile** — 1-tap Master ON/OFF on any phone.
* **Quick Settings `Remote Mic` Tile** — Toggle Tailscale streaming when away from your room.

---

## 🛠️ Building from Source

### Prerequisites
* **Windows:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
* **Android:** JDK 17 + Android SDK (API 36) + Gradle 8.13

### One-Command Build
```powershell
# Build Windows Release + run automated tests + build Android APK
.\build-all.ps1 -Release

# Build Windows Release + run tests + publish Setup EXE, MSI, and Portable ZIP to release/
.\build-all.ps1 -Release -PublishWindows -SkipAndroid

# Build and install Android APK directly to a connected ADB device
.\build-all.ps1 -SkipWindows -InstallToDevice
```

### Automated Releases (GitHub Actions)
Pushing any version tag (e.g., `git tag v1.5.0 && git push origin v1.5.0`) — or triggering **Build &amp; Release BrokenMic** manually from the **Actions** tab — automatically:
1. Builds &amp; tests `windows/BrokenMic.sln` on `windows-latest` (`27` automated tests)
2. Publishes **`BrokenMic-Windows-x64-Setup.exe`** (Inno Setup installer), **`BrokenMic-Windows-x64.msi`** (WiX Windows Installer), and **`BrokenMic-Windows-x64-Portable.zip`** (self-contained portable archive)
3. Builds installable **`BrokenMic-Android-v*.apk`** on `ubuntu-latest`
4. Generates `SHA256SUMS.txt` and publishes everything to the **GitHub Releases** page.

---

<div align="center">

**Created by Tanvir Ahamed Likhon** • Licensed under the [MIT License](LICENSE)

</div>
