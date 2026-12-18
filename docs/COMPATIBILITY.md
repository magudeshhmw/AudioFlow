# Compatibility (checked 2026-12-18)

## Windows
| | Supported | How it was checked |
|---|---|---|
| Windows 11 (all versions) | Yes | Developed and run on Windows 11 (build 26300) |
| Windows 10, version 1809 (Oct 2018) or newer | Yes | Builds clean with minimum 10.0.17763; the one newer-only call (store app names in Media Center, 2004+) is skipped on older versions |
| Windows 10 before 1809, Windows 8.1 / 7 | No | .NET 10 and the Windows Bluetooth/media APIs the app uses aren't available |
| 64-bit Intel/AMD | `AudioFlow-Setup-1.0.0.exe` | Run daily |
| 32-bit Windows 10 | `AudioFlow-Setup-1.0.0-x86.exe` | Started on this PC: captured audio and played to a Bluetooth headset, phone link listening |
| Windows on ARM (Snapdragon etc.) | `AudioFlow-Setup-1.0.0-arm64.exe` | Built only — **not run on ARM hardware** |
| Old/slow PCs | Yes | Self-contained (no .NET install needed); audio work is a few % of one core per device |

Notes: the installer isn't code-signed, so SmartScreen shows "More info → Run anyway". The first time phone
sync starts, Windows Firewall asks to allow AudioFlow; it must be allowed or phones can't connect.

## Android
| Android | What works |
|---|---|
| 8.0–9 (API 26–28) | Devices, volume, media controls, pairing with the PC. **Not** "Play phone sound on PC" (Android adds playback capture in 10) — the button says so |
| 10–11 (API 29–30) | Everything. Bluetooth names don't need a runtime permission |
| 12–13 (API 31–33) | Everything; "Nearby devices" asked only when you tap Allow on the Devices tab |
| 14–16 (API 34–36) | Everything; the capture prompt appears each time you start sending (Android rule) |
| Below 8.0 | Not supported |

Lint (Android's compatibility checker): 0 errors. Release APK signed (APK Signature Scheme v2, valid on all supported versions).
Installs without Bluetooth hardware too.

Limits that no app can change: most phones play to only **one** Bluetooth audio device at a time
(Samsung "Dual audio" and LE Audio broadcast are exceptions). AudioFlow's way to reach many speakers is
phone → Wi-Fi → PC → all PC devices. Some apps forbid having their sound captured; Android gives silence for those.
