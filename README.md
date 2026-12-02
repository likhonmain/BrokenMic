<div align="center">

# 🎙️ BrokenMic

### Turn Any Android Phone Into a Zero-Touch, On-Demand Wireless Microphone for Windows

*Built because a broken laptop microphone shouldn't force you to click connect 10 times a day, break your phone's Messenger/calls, or hijack your laptop's Wi-Fi.*

<p>
  <a href="https://github.com/likhonmain/BrokenMic/releases/latest">
    <img src="https://img.shields.io/github/v/release/likhonmain/BrokenMic?style=for-the-badge&color=22C55E&label=Latest%20Release" alt="Latest Release" />
  </a>
  <a href="https://github.com/likhonmain/BrokenMic/actions/workflows/build-and-release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/likhonmain/BrokenMic/build-and-release.yml?style=for-the-badge&label=CI%20Build" alt="Build Status" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-38BDF8?style=for-the-badge" alt="MIT License" />
  </a>
</p>

<p>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(.NET%208)-0078D6?style=flat-square&logo=windows" alt="Windows" />
  <img src="https://img.shields.io/badge/Android-10%20%E2%80%93%2016%20(Kotlin)-3DDC84?style=flat-square&logo=android&logoColor=black" alt="Android" />
  <img src="https://img.shields.io/badge/Audio-Opus%2048kHz%20%2B%20FEC-F59E0B?style=flat-square" alt="Opus 48kHz" />
  <img src="https://img.shields.io/badge/Root%20%2F%20LSPosed-Pre--Emptive%20Yield-EF4444?style=flat-square" alt="KernelSU + LSPosed" />
</p>

<p>
  <a href="https://github.com/likhonmain/BrokenMic/releases/latest"><b>⬇️ Download Windows .exe &amp; Android .apk</b></a>
  &nbsp;&bull;&nbsp;
  <a href="#-2-minute-quick-start"><b>🚀 Quick Start</b></a>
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

**BrokenMic solves all four in one unified open-source system:**

| Feature | **BrokenMic** | AudioRelay | WO Mic | MicYou / AndroidMic |
| :--- | :---: | :---: | :---: | :---: |
| **Windows On-Demand Mic Trigger** *(phone mic stays OFF when idle)* | **✅ Yes (WASAPI)** | ❌ Always open | ❌ Always open | ❌ Always open |
| **Pre-Emptive Android Mic Yield** *(Messenger / Calls never fail)* | **✅ 3-Tier + LSPosed** | ❌ Often blocks apps | ❌ Often blocks apps | ❌ No |
| **Android 14–16 Screen-Off Background Mic Capture** | **✅ Embedded Hook** | ⚠️ Blocked by OS | ⚠️ Blocked by OS | ⚠️ Blocked by OS |
| **Zero-Conflict Offline Fallback** *(keeps laptop Wi-Fi untouched)* | **✅ BT RFCOMM Opus** | ❌ No | ⚠️ Low-quality / flaky | ⚠️ Partial |
| **2nd Wi-Fi / Mobile Data / Outside Support** | **✅ Tailscale UDP** | ❌ Same LAN only | ❌ Same LAN only | ❌ Same LAN only |
| **Broadcast-Proof Zero-Touch LAN Auto-Discovery** | **✅ Broadcast + `/24`** | ❌ Manual click | ❌ Manual IP | ⚠️ Basic |
| **Auto-Appearing Floating Live Voice HUD + Error Alerts** | **✅ PC &amp; Mobile** | ❌ No | ❌ No | ❌ No |
| **1-Click Master ON/OFF + Multi-Phone Arbitration** | **✅ First-Wins + Swap** | ❌ No | ❌ No | ❌ No |
| **100% Open Source &amp; Free** | **✅ MIT** | ❌ Closed / Paid | ❌ Closed / Paid | ✅ GPL |

---

## 🧠 How It Works (Architecture)

```mermaid
flowchart LR
    subgraph Phone["📱 Android 10–16 (Single APK + Embedded LSPosed Module)"]
        MIC["AudioRecord 48kHz<br/>(Closed when PC Idle!)"]
        ENC["Opus 48kHz + FEC<br/>(or PCM16)"]
        HOOK["LSPosed system_server Hook<br/>Pre-Emptive Yield &lt;15ms +<br/>A16 Screen-Off FGS"]
        TM["4-Tier Transport Manager<br/>1. USB ADB  2. LAN Wi-Fi<br/>3. Tailscale  4. BT RFCOMM"]
        QS["1-Tap Quick Settings Tiles<br/>+ Floating Live Pill + Haptics"]
        MIC --> ENC --> TM
        HOOK -.->|YIELD / RESUME| MIC
    end

    subgraph PC["💻 Windows 10 / 11 (.NET 8 Tray + Dashboard + HUD)"]
        RX["Multi-Transport Server<br/>UDP / TCP / WinRT RFCOMM + BLE"]
        JB["Adaptive Jitter Buffer<br/>Opus FEC / PLC Decoder"]
        DSP["Clean Voice Pipeline<br/>Raw Transparent Default<br/>+ Optional 80Hz HPF / Gate / Limiter"]
        VBC["Broken Mic Virtual Input<br/>(VB-CABLE Backend)"]
        MON["WASAPI + Mic Privacy Monitor<br/>On-Demand Capture Detector"]
        HUD["Auto-Appearing Floating HUD<br/>10-Bar Meter + Error Toasts"]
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
| **2** | **📶 LAN Wi-Fi (UDP + Opus)** | Same room Wi-Fi (auto-discovered via broadcast + `/24` sweep) | ✅ Yes |
| **3** | **🌐 Tailscale Mesh (UDP + Opus)** | 2nd room Wi-Fi, mobile data, or outside *(via Remote Mic tile)* | ✅ Yes |
| **4** | **🔵 Bluetooth Classic RFCOMM (Opus)** | Phone has **zero Wi-Fi &amp; zero mobile data** in your room *(no HFP audio degradation!)* | ✅ Yes |

---

## 🎯 Key Features

### ⚡ True On-Demand Microphone (Zero Idle Capture)
* Windows watches your virtual microphone via **`IAudioSessionManager2`**.
* While you're just browsing or watching videos, BrokenMic stays in **Standby** — your phone's `AudioRecord` is **100% closed** (no green mic dot, no battery burn, zero contention with phone apps).
* The millisecond Discord, Google Meet, Zoom, OBS, or Sound Recorder opens the mic, Windows wakes your phone mic in **~250 ms** and closes it cleanly when you finish.

### 🛡️ 3-Tier Pre-Emptive Android Mic Yielding
Even if you're **mid-call on your PC** and a phone call arrives or you record a voice message in Messenger / WhatsApp / Voice Recorder:
1. **LSPosed / Vector Hook (`system_server`):** Intercepts `AppOpsService` (`OP_RECORD_AUDIO` &amp; `OP_PHONE_CALL_MICROPHONE`) *before* the other app touches the audio HAL, synchronously releasing `AudioRecord` over `127.0.0.1:48799` (`0` leaked frames), pausing the PC with `"Paused — Messenger using phone mic"`, and auto-resuming when the app finishes.
2. **Android 14–16 Screen-Off Capture:** Hooks `ActiveServices` strictly for `com.likhon.brokenmic` so Windows On-Demand capture works seamlessly even while your phone sits locked on your desk.
3. **Zero-Root Fallback:** Still works on non-rooted phones using `AudioRecordingCallback`, `TelephonyCallback`, and `AudioManager.OnModeChangedListener`.

### 📊 Live Visual Feedback &amp; Native Windows 11 Glass UX
* **Warm Obsidian Glass Control Deck:** Frameless rounded tray-first desktop popover (single-click tray icon to toggle, dark-themed tray menu, custom `BrokenMic.ico`, 1-click **Pin to Windows Start Menu**, 28-bar 60 fps acoustic visualizer, and 3 clean tabs with zero clutter).
* **PC Auto-Appearing Floating Live Pill:** Focus-safe (`WS_EX_NOACTIVATE`), draggable warm obsidian glass HUD that pops up **only** when a Windows app is recording or when you toggle hotkeys — showing 12 smooth acoustic bars, active transport, live RTT, app name, and 1-click mute.
* **Color-Coded System Tray Icon:** `Stone Gray` = OFF · `Terracotta` = Standby (mic free) · `Sage Green` = LIVE · `Amber` = Yielded/Muted · `Crimson` = Alert/Error.
* **Mobile Indicators:** Rich ongoing notification with **Mute** &amp; **Turn Off** buttons, toggleable floating live pill when PC is capturing, optional gentle haptic buzz on start/stop, and **2 Quick Settings tiles** (`BrokenMic` Master ON/OFF &amp; `Remote Mic`).

### 🎛️ Multi-Phone Friendly &amp; Clean Raw Voice Default
* **1-Click Master ON/OFF** on both PC and phone so multiple phones never fight — and if two phones *are* both ON, **First-Connected Wins + Preferred Primary + 1-Click Switch** in the PC Dashboard handles it cleanly.
* **Bit-Transparent Raw Voice by Default:** Zero crackly software filtering out of the box — your phone's clean microphone goes straight to Windows. Optional **Input Gain (`0.2x–4.0x`)**, **80 Hz Low-Cut Rumble Filter**, **Smooth Noise Gate**, and drop-in native `rnnoise.dll` are available when you want them.
* **Zero Output Clutter + 1-Click `"Broken Mic"` Rename:** BrokenMic manages its virtual audio backend completely automatically (no output dropdowns or cable settings to mess with) and lets you rename the Windows input microphone cleanly to **`Broken Mic`** in one click.

---

## 📊 Real Measured Benchmarks

Every figure below was **measured directly on real hardware** (**Windows 11 25H2** laptop + **OnePlus 15 `CPH2745` running Android 16 / OxygenOS 16** with KernelSU + Vector) — never estimated:

| Measurement | Verified Result |
| :--- | :--- |
| **Automated Test Suite (`BrokenMic.Tests`, Release)** | **22 / 22 Passed** (`0` warnings, `0` errors) |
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
1. Download **`BrokenMic-Windows-x64-Standalone.exe`** *(no .NET install needed!)* from the [**Latest Release**](https://github.com/likhonmain/BrokenMic/releases/latest) and run it.
2. When Windows Defender Firewall asks, allow **Private &amp; Public** networks.
3. If prompted, click **Install Virtual Mic Driver** (installs the free Microsoft-signed VB-CABLE backend once), then click **Rename Input to "Broken Mic"**.
4. In Windows **Settings → System → Sound → Input**, choose **`Broken Mic`** as your default microphone *(leave your **Output** on your normal laptop speakers / earbuds!)*.
5. *(Optional)* Check **Start BrokenMic with Windows**, pair your phone once in Windows Bluetooth Settings (for offline RFCOMM fallback), and sign in to **Tailscale** (for mobile data / 2nd Wi-Fi).

### Step 2 — Android Phone
1. Download and install **`BrokenMic-Android-v*.apk`** from the [**Latest Release**](https://github.com/likhonmain/BrokenMic/releases/latest).
2. *(Root / LSPosed users — recommended)*
   * Tap **Apply 1-Tap KernelSU Root Optimizations** inside the app (exempts Doze &amp; OEM background freezers, grants permissions &amp; overlay).
   * Enable **BrokenMic** in **LSPosed / Vector Manager** with scope **`System Framework` (`android`)** and reboot once.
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

# Build and install APK directly to a connected ADB device
.\build-all.ps1 -InstallToDevice
```

### Automated Releases (GitHub Actions)
Pushing any version tag (e.g., `git tag v1.1.0 && git push origin v1.1.0`) — or triggering **Build &amp; Release BrokenMic** manually from the **Actions** tab — automatically:
1. Builds &amp; tests `BrokenMic.sln` on `windows-latest`
2. Publishes standalone single-file `BrokenMic-Windows-x64-Standalone.exe` + slim `BrokenMic-Windows-x64-Portable.zip`
3. Builds installable `BrokenMic-Android-v*.apk` on `ubuntu-latest`
4. Generates `SHA256SUMS.txt` and publishes everything to the **GitHub Releases** page.

---

<div align="center">

**Created by Tanvir Ahamed Likhon** • Licensed under the [MIT License](LICENSE)

</div>
