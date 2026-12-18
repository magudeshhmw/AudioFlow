# AudioFlow

**Your sound. Every device. One control.**

AudioFlow plays your computer's sound on **several speakers and headphones at the same time**: Bluetooth, USB, wired or HDMI, each with its own volume. The Android app is a remote control for the PC and can send your phone's sound to all of the PC's speakers.

<p align="center">
  <img src="docs/images/windows-tour.gif" alt="Tour of the AudioFlow Windows app" width="760"><br>
  <em>Windows app: home, devices, routing, media, equalizer, phone sync, shutdown choices</em>
</p>
<p align="center">
  <img src="docs/images/phone-tour.gif" alt="Tour of the AudioFlow Android app" width="300"><br>
  <em>Android app: home, devices, PC remote control, sync</em>
</p>

---

## What it does

| On the PC (Windows) | On the phone (Android) |
|---|---|
| Plays your sound on 2, 3 or more devices at once | **PC remote**: play / pause / next, master volume, each PC device on/off, volume and mute, start/stop, shut down |
| Own volume, mute and on/off switch per device; master volume follows the keyboard volume keys | **Play phone sound on PC**: your phone's music plays on every speaker connected to the PC |
| Left / right / center / stereo per device (for example soundbar = left, speaker = right) | **Also play on this phone's speaker**: one Bluetooth device and the phone's speaker together |
| Fixes echo between speakers: per-device delay in 1 ms steps, or measure it with the microphone | Lists the phone's speakers and headphones; **Add a device** |
| Media controls, equalizer, scenes, mini player, tray icon | Pull down on any screen to refresh |
| Reconnects your Bluetooth devices by itself; at shutdown asks whether to disconnect them | Pairs with the PC using a 6-digit code; everything stays on your Wi-Fi, encrypted |

---

## Download and install (no programming needed)

Go to **[Releases](../../releases/latest)** and download **`AudioFlow-downloads.zip`** (everything in one file), or just the file you need:

| File | For |
|---|---|
| `AudioFlow-Setup-1.0.0.exe` | Windows 10/11, normal 64-bit PCs (most PCs) |
| `AudioFlow-Setup-1.0.0-x86.exe` | Older 32-bit Windows 10 |
| `AudioFlow-Setup-1.0.0-arm64.exe` | Windows on ARM (Snapdragon laptops) |
| `AudioFlow-0.7.0.apk` | Android 8 or newer (sound features need Android 10+) |
| macOS | Not available yet (see [Roadmap](#roadmap)) |

### Windows
1. Run the `AudioFlow-Setup-…exe` file.
2. If Windows says **"Windows protected your PC"**, click **More info → Run anyway** (the installer isn't code-signed yet).
3. It installs for your account only (no admin rights, no drivers) and opens.
4. The first time you connect a phone, Windows asks whether AudioFlow may use the network: click **Allow**.

To remove: **Settings → Apps → Installed apps → AudioFlow → Uninstall**.

### Android
1. Copy the `.apk` to the phone (or download it on the phone) and open it.
2. Android asks to allow installing from this source: allow it, then **Install**. If Play Protect asks, choose **Install anyway** (the app isn't on the Play Store yet).
3. Open AudioFlow. It asks for permissions only when you use a feature that needs them.

---

## Quick start

**PC only (3 steps)**
1. Press **Add device** and tick the speakers and headphones you want.
2. Set each device's volume.
3. Press **Start**. Your sound now plays on all of them.

**Connect the phone**
1. PC: **Sync Center → Pair a phone**.
2. Phone (same Wi-Fi): **Sync → Find my PC** → tap your PC. (Or type the address the PC shows.)
3. Both screens show a 6-digit number. If they match, press **Same number / Yes** on both.
4. Phone: open the **PC** tab to control the PC, or **Sync → Play phone sound on PC**.

| | |
|---|---|
| <img src="docs/images/windows-devices.png" width="430"> | <img src="docs/images/windows-routing.png" width="430"> |
| Devices: own volume, switch, left/right, main device | Routing: source → outputs, health, delay |
| <img src="docs/images/phone-pc-remote.png" width="200"> <img src="docs/images/phone-devices.png" width="200"> | <img src="docs/images/windows-sync.png" width="430"> |
| Phone: PC remote · devices | PC: pairing a phone |

---

## Good to know (honest limits)

- **One phone can't play to several Bluetooth devices.** Android sends media sound to one Bluetooth device at a time; no app can change that. Options: the phone's own *Dual audio* setting (some Samsung, Xiaomi, OnePlus, realme, OPPO, vivo phones), AudioFlow's *Also play on this phone's speaker*, or *Play phone sound on PC* (any number of devices).
- **Delay:** Bluetooth plays about 0.1–0.3 s later than wired. If you hear an echo, turn on **Speakers in the same room** and press **Measure**, or set the delay per device. Phone sound on the PC arrives about a quarter second after the phone.
- **Bluetooth radio limit:** most laptops manage 2–3 Bluetooth headphones at once; more may stutter.
- **Some apps block sound capture** (some video apps). Their sound then isn't sent to the PC or the phone speaker.
- **Several videos in one browser** appear to Windows as one player, so they can't be paused one by one from AudioFlow.
- **Your settings:** AudioFlow never changes your Windows default device by itself (only when you press *Make main device*).

| Windows | Android |
|---|---|
| Windows 11, Windows 10 version 1809 or newer · x64, x86, ARM64 · no .NET install needed | Android 8–16. Phone sound features: Android 10+ |

Details: [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

**Problems?** PC: **Settings → Diagnostics → Copy report**; logs in `%LOCALAPPDATA%\AudioFlow\logs`. Phone: pull down to refresh; on Sync press **Disconnect** then **Connect**.

---

## Run from the source code (developers)

Clone the code:
```bash
git clone https://github.com/magudeshhmw/AudioFlow.git
cd AudioFlow
```

### Windows app: one script
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1          # installs .NET 10 SDK if missing, builds, starts AudioFlow
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -Test    # ...and runs the tests first
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -Installer  # builds artifacts\AudioFlow-Setup-*.exe
```
The script installs the official .NET 10 SDK into your user folder (no admin), so you don't need to install anything first.
Manual way: install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then `dotnet build AudioFlow.slnx`, `dotnet test tests/AudioFlow.Tests`, `dotnet run --project src/AudioFlow.App`.

### Android app: one script (Windows, macOS or Linux)
Install [Android Studio](https://developer.android.com/studio) once (it brings Java 17 and the Android SDK). Then:
```bash
./scripts/setup-android.sh             # macOS / Linux: builds mobile/app/build/outputs/apk/debug/app-debug.apk
./scripts/setup-android.sh --install   # ...and installs it on a USB-connected phone (USB debugging on)
```
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup-android.ps1 -Install   # Windows
```
Or open the `mobile` folder in Android Studio and press ▶ Run. Tests: `cd mobile && ./gradlew test`.

Release builds are signed with the owner's key, which isn't in the repository; your own builds are debug builds and can't update an installed release copy (uninstall it first).

### Project layout
| Folder | What's inside |
|---|---|
| `src/AudioFlow.Core` | Audio engine: Windows audio (WASAPI) capture and playback, resampling, drift correction, delay, calibration |
| `src/AudioFlow.App` | Windows app (WPF) |
| `src/AudioFlow.Protocol`, `src/AudioFlow.Sync` | Phone ↔ PC messages, pairing and encrypted link |
| `src/AudioFlow.Poc` | `afpoc` command-line hardware test tool |
| `mobile/` | Android app (Kotlin, Jetpack Compose) with its own protocol and sync modules |
| `protocol/` | Protocol specs and shared test vectors (the C# and Kotlin tests read the same files) |
| `tests/` | C# tests |
| `scripts/`, `build/` | Setup scripts, installer build |
| `docs/` | Architecture, features, plan, compatibility, test strategy |

---

## Roadmap
- macOS app (needs a Mac to build and test; macOS has a built-in *Multi-Output Device* in Audio MIDI Setup that does the basic job meanwhile).
- PC → phone sound (phone as a speaker); phone controlling PC is done.
- Code-signed Windows installer (no SmartScreen warning) and a Play Store release.
- Measured sync between phone and PC speakers.

Full plan and status: [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).
