<div align="center">

# AudioFlow

**Your sound. Every device. One control.**

Play your PC's sound on several speakers and headphones at once (Bluetooth, USB, wired, HDMI), each with its own volume, delay and channel, and control everything from your Android phone.

[![Release](https://img.shields.io/github/v/release/magudeshhmw/AudioFlow?label=release&color=2f5bff)](https://github.com/magudeshhmw/AudioFlow/releases/latest)
[![Windows](https://img.shields.io/badge/Windows-10%201809%2B%20%7C%2011-0078D4?logo=windows&logoColor=white)](#compatibility)
[![Android](https://img.shields.io/badge/Android-8.0%2B-3DDC84?logo=android&logoColor=white)](#compatibility)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](#tech-stack)
[![Kotlin](https://img.shields.io/badge/Kotlin-Jetpack%20Compose-7F52FF?logo=kotlin&logoColor=white)](#tech-stack)

[**Download**](#downloads) · [Features](#features) · [Install](#installation) · [Local setup](#local-setup-from-source) · [Architecture](#architecture) · [Roadmap](#roadmap)

<br>
<img src="docs/images/windows-tour.gif" alt="AudioFlow Windows app tour" width="780">
<br><sub>Windows app: home · devices · routing · media · equalizer · phone sync · shutdown</sub>
<br><br>
<img src="docs/images/phone-tour.gif" alt="AudioFlow Android app tour" width="290">
<br><sub>Android app: home · devices · PC remote · sync</sub>

</div>

---

## Table of contents
- [Features](#features)
- [Screenshots](#screenshots)
- [Installation](#installation): [one command](#-install-in-one-command) · [by hand](#install-by-hand)
- [Quick start](#quick-start)
- [Local setup from source](#local-setup-from-source): [one command](#one-command-build-from-source) · [Windows](#windows) · [macOS](#macos) · [Linux](#linux)
- [Architecture](#architecture)
- [Tech stack](#tech-stack)
- [Project structure](#project-structure)
- [Testing](#testing)
- [Compatibility](#compatibility)
- [Known limitations](#known-limitations)
- [Security and privacy](#security-and-privacy)
- [Troubleshooting](#troubleshooting)
- [Roadmap](#roadmap)
- [Downloads](#downloads)
- [Author](#author)

---

## Features

### Windows app
| | |
|---|---|
| 🔊 **Multi-device playback** | System audio on 2, 3 or more outputs at the same time, captured with WASAPI loopback (no virtual driver, no Voicemeeter) |
| 🎚️ **Per-device control** | Own volume (the device's real Windows volume), mute, on/off switch; **Master** follows the keyboard volume keys both ways |
| ↔️ **Channel roles** | Left / Right / Center / Stereo per device, e.g. soundbar = left, speaker = right |
| ⏱️ **Echo-free alignment** | Per-device delay in 1 ms steps, or **mic-measured alignment**: chirps are played and timed by FFT cross-correlation |
| 🔁 **Clock drift correction** | Each output has its own resampler and drift controller so devices don't slowly fall out of sync |
| 🎵 **Media & sound** | Media sessions (play/pause/next), 10-band EQ, bass boost, scenes, mini player, tray icon |
| 🔵 **Bluetooth care** | Reconnects saved devices; at shutdown asks: *disconnect Bluetooth devices* or *keep connected* |
| ⭐ **Main device** | Make any output the Windows default from inside the app |

### Android app
| | |
|---|---|
| 🖥️ **PC remote** | Play/pause/next, master volume and mute, each PC device's switch/volume/mute, start/stop, shut down the PC app |
| 📡 **Phone sound on PC** | Captures the phone's media audio (Android 10+) and streams it to the PC, which plays it on every device |
| 📱 **Phone speaker + Bluetooth** | Plays a copy on the phone's own speaker while Android plays on the Bluetooth device, with delay matching |
| 🔐 **Secure pairing** | 6-digit code shown on both screens, pinned keys, TLS. Everything stays on your local Wi-Fi |
| 🔎 **Find my PC** | Automatic discovery on the Wi-Fi; manual address as fallback. Pull down to refresh on every screen |

---

## Screenshots

| | |
|:---:|:---:|
| <img src="docs/images/windows-home.png" width="420"> | <img src="docs/images/windows-devices.png" width="420"> |
| Home | Devices: volume, switch, channel role, main device |
| <img src="docs/images/windows-routing.png" width="420"> | <img src="docs/images/windows-sync.png" width="420"> |
| Routing: source → outputs, health, latency | Sync Center: pairing phones |

| | | | |
|:---:|:---:|:---:|:---:|
| <img src="docs/images/phone-home.png" width="190"> | <img src="docs/images/phone-devices.png" width="190"> | <img src="docs/images/phone-pc-remote.png" width="190"> | <img src="docs/images/phone-pc-devices.png" width="190"> |
| Home | Devices | PC remote | PC devices & shutdown |

---

## Installation

### ⚡ Install in one command
Paste one line. It downloads the ready-made app (nothing to build), installs it and opens it.

**Windows**: open **PowerShell** and paste:
```powershell
irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.ps1 | iex
```
It picks the right build for your PC (x64, x86 or ARM64), installs it for your account (no admin rights, no drivers, Windows sound settings untouched) and **opens AudioFlow**.

**Windows + Android phone**: also installs and opens the app on a phone connected by USB:
```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.ps1))) -Android
```
(Use `-AndroidOnly` for just the phone.)

**macOS / Linux** (Android app): open **Terminal** and paste:
```bash
curl -fsSL https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/install.sh | bash
```
It saves the APK to `~/Downloads` and **installs and opens it on a USB-connected phone**. (The desktop app is Windows-only; there's no Mac version yet.)

**Android, no computer**: open this link on the phone and install it:
**https://github.com/magudeshhmw/AudioFlow/releases/latest/download/AudioFlow-0.7.0.apk**

> **Phone over USB:** turn on *Settings → About phone → tap Build number 7 times*, then *Developer options → USB debugging*, connect the cable and tap **Allow** on the phone. No phone connected? The script prints the download link instead. The script also fetches Google's small `adb` tool for this if your computer doesn't have it.

> Want the files right away? Jump to **[Downloads](#downloads)**.

### Install by hand

#### Windows
1. Download **`AudioFlow-Setup-1.0.0.exe`** (or the x86 / ARM64 variant for those PCs).
2. Run it. If Windows shows *"Windows protected your PC"*, choose **More info → Run anyway** (the installer is not code-signed yet).
3. It installs per user: no admin rights, no drivers. AudioFlow opens when it's done.
4. The first time a phone connects, Windows Firewall asks about network access: click **Allow**.

Uninstall: **Settings → Apps → Installed apps → AudioFlow → Uninstall**.

#### Android
1. Download **`AudioFlow-0.7.0.apk`** on the phone (or copy it over).
2. Open it, allow installing from that source, then **Install**. If Play Protect asks, choose **Install anyway**.
3. Permissions are asked only when you use a feature that needs them.

#### macOS
No native macOS app yet (see [Roadmap](#roadmap)). Meanwhile macOS can play to several outputs with its built-in **Multi-Output Device**: *Audio MIDI Setup → + → Create Multi-Output Device*. On a Mac you can build and install the **Android app** from source; see [macOS local setup](#macos).

---

## Quick start

**PC: three steps**
1. **Add device** → tick your speakers and headphones.
2. Set each device's volume (and Left / Right if you like).
3. **Start**: the sound now plays on all of them.

Hear an echo between speakers in the same room? Turn on **Speakers in the same room** and press **Measure**.

**Connect your phone**
1. PC: **Sync Center → Pair a phone**.
2. Phone (same Wi-Fi): **Sync → Find my PC** → tap your PC.
3. Both screens show the same 6 digits → confirm on both.
4. Phone **PC** tab = remote control · **Sync → Play phone sound on PC** = phone audio on every PC speaker.

---

## Local setup from source

### One command: build from source
For developers: installs the tools, clones the code (or updates it), builds and opens it. Run it again any time to update.

**Windows** (PowerShell):
```powershell
irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.ps1 | iex
```
Git → code in `%USERPROFILE%\AudioFlow` → .NET 10 SDK (user folder, no admin) → build → **AudioFlow opens**. Add `-Android` to also build the APK and install + open it on a USB phone.

**macOS / Linux** (Terminal):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.sh)"
```
Homebrew + Git (macOS) → code in `~/AudioFlow` → Java 17 → Android SDK (licences accepted for you) → build the APK → **installs and opens it on a USB phone**.

| Option | Windows (PowerShell) | macOS / Linux (environment variable) |
|---|---|---|
| Another branch | `-Branch dev` | `AUDIOFLOW_BRANCH=dev` |
| Another folder | `-Dir D:\code\AudioFlow` | `AUDIOFLOW_DIR=~/code/AudioFlow` |
| Run the tests too | `-Test` | `AUDIOFLOW_TEST=1` |
| Android app too / only | `-Android` / `-AndroidOnly` | (always Android) |
| Build but don't open | `-NoRun` | — |

With options:
```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.ps1))) -Branch main -Android -Test
```
```bash
AUDIOFLOW_BRANCH=main AUDIOFLOW_TEST=1 /bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/magudeshhmw/AudioFlow/main/scripts/dev-setup.sh)"
```

### Step by step (if you prefer)

```bash
git clone https://github.com/magudeshhmw/AudioFlow.git
cd AudioFlow
```

### Windows
Runs the Windows app and builds the Android app. Requirements: Windows 10 1809+ / 11 and [Git](https://git-scm.com/download/win) (`winget install Git.Git`).

**Windows app: one command**
```powershell
# installs the .NET 10 SDK into your user folder if missing (no admin), builds, starts AudioFlow
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1

# options
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -Test        # run all tests first
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -Installer   # build artifacts\AudioFlow-Setup-*.exe
```

<details>
<summary>Manual commands (without the script)</summary>

```powershell
winget install Microsoft.DotNet.SDK.10
dotnet build AudioFlow.slnx -c Release
dotnet test tests\AudioFlow.Tests
dotnet test tests\AudioFlow.Sync.Tests
dotnet run --project src\AudioFlow.App -c Release
# installer for other CPUs
powershell -File build\build-installer.ps1 -Runtime win-x64     # or win-x86 / win-arm64
```
</details>

**Android app on Windows**
```powershell
winget install Google.AndroidStudio        # once: brings Java 17 + Android SDK (open it once to finish setup)
powershell -ExecutionPolicy Bypass -File .\scripts\setup-android.ps1             # build the APK
powershell -ExecutionPolicy Bypass -File .\scripts\setup-android.ps1 -Install    # build + install on a USB phone
```

### macOS
Builds and installs the **Android app** (the Windows app needs Windows; on Apple-silicon Macs a Windows 11 ARM VM can run the ARM64 installer). Requirements: [Homebrew](https://brew.sh).

```bash
# once: Android Studio (includes Java 17); open it once so it downloads the Android SDK
brew install --cask android-studio

# build the APK
chmod +x scripts/setup-android.sh
./scripts/setup-android.sh

# build + install on a phone connected by USB (Developer options → USB debugging on)
./scripts/setup-android.sh --install
```

<details>
<summary>Without Android Studio (command-line only)</summary>

```bash
brew install --cask temurin@17 android-commandlinetools
export ANDROID_HOME="$(brew --prefix)/share/android-commandlinetools"
sdkmanager "platform-tools" "platforms;android-36" "build-tools;36.0.0"
yes | sdkmanager --licenses
./scripts/setup-android.sh --install
```
</details>

### Linux
```bash
sudo apt install openjdk-17-jdk          # or install Android Studio
export ANDROID_HOME="$HOME/Android/Sdk"   # where Android Studio puts the SDK
./scripts/setup-android.sh --install
```

> **Note:** release APKs are signed with the owner's key, which isn't in this repository. Your local builds are debug builds and can't update an installed release copy: uninstall it first.

---

## Architecture

```mermaid
flowchart LR
    subgraph PC["Windows PC"]
        APP["Apps (YouTube, Spotify…)"] --> DEF["Default output<br/>(main device)"]
        DEF -. "WASAPI loopback" .-> CAP["Capture<br/>ring buffer"]
        CAP --> O1["Output stream<br/>resample · drift · delay · role · gain"]
        CAP --> O2["Output stream"]
        CAP --> O3["Output stream"]
        O1 --> D1["🎧 Bluetooth"]
        O2 --> D2["🔊 USB / wired"]
        O3 --> D3["📺 HDMI"]
        SRV["Sync server<br/>TLS WebSocket :47820<br/>discovery UDP :47821"]
    end
    subgraph PHONE["Android phone"]
        UI["Compose UI<br/>PC remote · devices"] <--> CL["Sync client"]
        MP["Playback capture<br/>(MediaProjection)"] --> CL
        MP --> SPK["Phone speaker copy"]
    end
    CL <-- "commands · state · audio packets" --> SRV
    SRV --> PLAY["Phone audio player"] --> DEF
```

- **Engine:** one loopback capture of the default device feeds a ring buffer; every extra output reads it through its own Hermite resampler with a drift controller, delay line, channel-role matrix and gain ramp. The main device plays directly from Windows.
- **Sync:** a versioned JSON protocol (hello, inventory, command → ack, events) over TLS with pinned certificates after 6-digit pairing; binary audio packets on the same session. C# and Kotlin implementations are checked against the same test vectors.
- Details: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [protocol/PROTOCOL.md](protocol/PROTOCOL.md) · [protocol/PAIRING.md](protocol/PAIRING.md) · [protocol/AUDIO.md](protocol/AUDIO.md)

## Tech stack
| Area | Technology |
|---|---|
| Windows app | C# · .NET 10 · WPF · WASAPI / Core Audio COM interop · Windows media session API |
| Audio DSP | Hermite resampling, drift control, FFT cross-correlation, biquad EQ (all in-house) |
| Android app | Kotlin · Jetpack Compose · Material 3 · AudioPlaybackCapture · AudioTrack routing |
| Link | TLS WebSocket · ECDSA P-256 keys · 6-digit pairing · UDP discovery |
| Packaging | Self-contained single-folder installer (x64 / x86 / ARM64) · signed APK (v2) |

## Project structure
```
AudioFlow/
├── src/
│   ├── AudioFlow.Core/       # audio engine, DSP, calibration, device discovery
│   ├── AudioFlow.App/        # Windows app (WPF)
│   ├── AudioFlow.Protocol/   # message model + strict codec
│   ├── AudioFlow.Sync/       # pairing, TLS server/client, discovery
│   └── AudioFlow.Poc/        # afpoc: command-line hardware test tool
├── mobile/                   # Android app (app, protocol, sync modules)
├── protocol/                 # specs + shared test vectors (C# and Kotlin)
├── tests/                    # C# tests
├── scripts/                  # install.* (one-command app install), dev-setup.* (build from source)
├── build/                    # installer build
└── docs/                     # architecture, plan, compatibility, test strategy
```

## Testing
```powershell
dotnet test tests\AudioFlow.Tests          # engine, DSP, calibration, protocol vectors
dotnet test tests\AudioFlow.Sync.Tests     # pairing, TLS session, audio link, discovery
```
```bash
cd mobile && ./gradlew test                # Kotlin protocol vectors, pairing, phone commands
```
Current status: **89 C# tests** and **26 Android tests** pass (1 more Android test runs only against a live PC host). Hardware checks use `afpoc` (`dotnet run --project src/AudioFlow.Poc -- volumes`). See [docs/TEST_STRATEGY.md](docs/TEST_STRATEGY.md).

## Compatibility
| Platform | Supported | Notes |
|---|---|---|
| Windows 11 | ✅ | All versions |
| Windows 10 | ✅ 1809+ | x64, x86, ARM64 installers; no .NET install needed |
| Windows 8.1 / 7 | ❌ | Not supported by .NET 10 |
| Android 10–16 | ✅ | All features |
| Android 8–9 | ⚠️ | Everything except phone-sound features |
| macOS | ⏳ | Planned; use the built-in Multi-Output Device meanwhile |

Full matrix: [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

## Known limitations
- **One Android phone plays media to only one Bluetooth device.** This is an Android rule, not an app limit. Workarounds: the phone's *Dual audio* setting (some brands), AudioFlow's phone-speaker copy, or *Play phone sound on PC* (any number of devices).
- Bluetooth adds 100–300 ms of delay; use **Measure** or per-device delay to line devices up. Phone audio on the PC arrives about 0.25 s after the phone.
- Laptop Bluetooth radios usually handle 2–3 audio devices at once.
- Some apps forbid audio capture; their sound isn't sent.
- Several videos in one browser appear to Windows as a single media session.

## Security and privacy
- No cloud, no accounts, no telemetry: the phone and PC talk only on your local network.
- Pairing requires confirming the same 6-digit code on both screens; keys are pinned afterwards, and the link is TLS-encrypted.
- The PC's key is protected with Windows DPAPI for your user account. Unpair a phone any time in Sync Center.
- AudioFlow never changes your Windows default device on its own; only when you press **Make main device**.

## Troubleshooting
| Problem | Fix |
|---|---|
| Phone can't find the PC | Same Wi-Fi? Allow AudioFlow in Windows Firewall. Some routers isolate devices: type the PC address shown in Sync Center |
| Echo between speakers | Turn on *Speakers in the same room* → **Measure**, or adjust delay per device |
| A device says *Not connected* | Switch it on, bring it closer, press **Connect** / **Reconnect all** |
| SmartScreen warning | **More info → Run anyway** (installer not code-signed yet) |
| APK won't install over an older copy | Uninstall the old AudioFlow first (different signing key) |

PC diagnostics: **Settings → Diagnostics → Copy report** · logs in `%LOCALAPPDATA%\AudioFlow\logs`.

## Roadmap
- [x] Multi-device playback, per-device volume / delay / channel role, mic-measured alignment
- [x] Android app: PC remote, phone sound on PC, phone speaker + Bluetooth
- [x] Secure pairing and encrypted link
- [ ] PC sound to the phone (phone as a speaker)
- [ ] Native macOS app
- [ ] Code-signed Windows installer and Google Play release
- [ ] Measured sync between phone and PC speakers

Status per phase: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).

---

## Downloads

**Latest release: [v1.0.0](https://github.com/magudeshhmw/AudioFlow/releases/tag/v1.0.0)**

| File | Platform | Size | Direct link |
|---|---|---|---|
| 📦 **All files in one zip** | Windows + Android | 214 MB | [AudioFlow-downloads.zip](https://github.com/magudeshhmw/AudioFlow/releases/download/v1.0.0/AudioFlow-downloads.zip) |
| 🪟 Windows installer (64-bit, most PCs) | Windows 10 1809+ / 11 | 71 MB | [AudioFlow-Setup-1.0.0.exe](https://github.com/magudeshhmw/AudioFlow/releases/download/v1.0.0/AudioFlow-Setup-1.0.0.exe) |
| 🪟 Windows installer (32-bit) | Windows 10 x86 | 66 MB | [AudioFlow-Setup-1.0.0-x86.exe](https://github.com/magudeshhmw/AudioFlow/releases/download/v1.0.0/AudioFlow-Setup-1.0.0-x86.exe) |
| 🪟 Windows installer (ARM) | Windows on ARM | 66 MB | [AudioFlow-Setup-1.0.0-arm64.exe](https://github.com/magudeshhmw/AudioFlow/releases/download/v1.0.0/AudioFlow-Setup-1.0.0-arm64.exe) |
| 🤖 Android app | Android 8.0+ | 11 MB | [AudioFlow-0.7.0.apk](https://github.com/magudeshhmw/AudioFlow/releases/download/v1.0.0/AudioFlow-0.7.0.apk) |
| 🍎 macOS | — | — | Not available yet |

All releases: [github.com/magudeshhmw/AudioFlow/releases](https://github.com/magudeshhmw/AudioFlow/releases)

---

## Author

Designed and developed by **[Magudesh](https://github.com/magudeshhmw)**.

Issues and ideas are welcome: [open an issue](https://github.com/magudeshhmw/AudioFlow/issues).
