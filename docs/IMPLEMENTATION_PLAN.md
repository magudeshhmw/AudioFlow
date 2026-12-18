# AudioFlow — Implementation Plan (v2: cross-platform ecosystem)

Tagline: **"Your sound. Every device. One control."** Status: ✅ done · 🔶 in progress · ⏳ planned · ⛔ needs hardware.
A phase is marked done only after it builds, its tests pass and its real-device check has run.

## Module boundaries
| Module | Project | Platform |
|---|---|---|
| A. Desktop Audio Engine | `AudioFlow.Core` (existing) | Windows |
| B. Mobile Audio Agent | `mobile/` Android app, `app` module | Android |
| C. Device Registry (shared schema) | `AudioFlow.Protocol` (C#) + `protocol/` JSON schema + Kotlin model | both |
| D. Sync and Pairing Service | `AudioFlow.Sync` | both |
| E. Remote Command Service | `AudioFlow.Sync` (commands over WSS) | both |
| F. Media Session Controller | `AudioFlow.Media` (GSMTC) / Android `MediaSessionManager` | both |
| G. Network Audio Transport | `AudioFlow.Net` (UDP and AES-GCM, PCM16 to start) | both |
| H. Audio Synchronisation Engine | existing DSP + shared timeline, clock offset | both |
| I. Diagnostics and Telemetry | `AudioFlow.Core/Diagnostics` (existing) + per-stream stats | both |

## Phases
| Phase | Scope | Exit check | Status |
|---|---|---|---|
| 1 | Audit: ARCHITECTURE_AUDIT, EXISTING_FEATURES, TECHNICAL_RISKS, this plan | Docs reviewed against the code | ✅ |
| 2 | Windows light-theme UI from the concept: Home, All Devices, Device Details, Audio Routing, Media Center, Equalizer, Scenes, Sync Center, Settings, Diagnostics, About. Device category and illustration system. Real GSMTC media control. Per-output EQ in the engine. Scenes. | Build, unit tests, screenshots, media commands verified on a real player | 🔶 Built, 47/47 tests, all 11 pages screenshotted in light and dark, live session (Chrome) and artwork read. Not yet checked: Play/Pause/Next sent to a real player and confirmed (not done, to avoid playing sound unasked); EQ heard on real outputs. |
| 3 | Shared device schema (all required fields + capability flags) and protocol v1 (versioned JSON messages: hello, inventory, command, ack, event, heartbeat) | Schema tests in C# and Kotlin with identical fixtures | ✅ Spec `protocol/PROTOCOL.md`. C# `AudioFlow.Protocol` and Kotlin `mobile/protocol` both pass the same 62 fixtures (21 valid with byte-identical canonical output, 41 invalid with identical error code and path); JSON Schema agrees (21 accepted, 31 rejected, 10 parser-only). Real-device check: this PC's 14 endpoints convert into a valid inventory (`afpoc inventory`) that Kotlin re-serializes byte for byte. Transport, pairing and encryption are Phase 5. |
| 4 | Android standalone app (Kotlin, Compose): device discovery (AudioDeviceCallback), media sessions (Notification Access), local player, settings | Installed on a physical phone | ✅ Installed and used on the user's phone (2026-12-18). Also: Add a device, phone speaker + one Bluetooth device together, pull to refresh. |
| 5 | Pairing (6-digit code, pinned certificates, TLS WebSocket), discovery, two-way inventory sync, revocation | PC ↔ phone on the same Wi-Fi | ✅ User paired a real phone with the PC over Wi-Fi (2026-12-18). Find my PC (UDP 47821), unpair on the PC. |
| 6 | Two-way remote media and volume control, with real acknowledgements | Phone controls PC player and back | ✅ Phone → PC confirmed by the user: play/pause/next, master, per-device switch/volume/mute, start/stop, shutdown (PC tab). 🔶 PC → phone control: protocol and phone handler exist, no PC screen for it yet. |
| 7 | Network audio: PC loopback → phone, phone playback capture → PC; jitter buffer; loss handling | Audio heard on both sides; loss and latency counters | 🔶 Phone → PC confirmed by the user (plays on every PC device). ⏳ PC → phone not built. |
| 8 | Shared timeline, clock offset, drift, per-output delay; measured sync error | Sync error measured with a recording | ⛔ phone |
| 9 | Hardware validation matrix (TEST_STRATEGY scenarios 1–20) | Results table | ⛔ phone |
| 10 | Production builds: Windows installer, signed Android APK/AAB, release notes, troubleshooting | Clean install on both platforms | 🔶 Installers x64/x86/arm64 and signed APK built; user installed both. ⏳ Code-signing certificate (SmartScreen), Play Store AAB, macOS app. |

## Decisions (v2)
| Date | Decision | Reason |
|---|---|---|
| 2026-12-18 | Keep WPF and the existing engine | Brief: do not replace a working framework |
| 2026-12-18 | Android: Kotlin + Jetpack Compose | Brief, plus the in-box SDK 36 and JDK 17 on this PC |
| 2026-12-18 | PCM16 48 kHz first, Opus later | No native codec dependency on Windows; LAN bandwidth is sufficient |
| 2026-12-18 | Control: TLS WebSocket; audio: separate UDP channel with AES-GCM | Brief requires transport independent from the control socket |
| 2026-12-18 | Category illustrations, no brand product photos | Licensing; never show unrelated hardware |
| 2026-12-18 | Moderate gradients (primary buttons and the logo only) | Brief: "no excessive gradients" |
| 2026-12-18 | Hand-written validation on both sides (no codegen) + shared fixtures with exact error paths | The two parsers must agree on every edge case; generated code would hide differences |
| 2026-12-18 | Canonical JSON writer on both sides | Byte-identical output lets fixtures prove the C# and Kotlin sides agree |
| 2026-12-18 | Random node id per PC (`pc-` + 12 hex), not from hardware or names | Privacy; stable across launches |
| 2026-12-18 | `synchronized_rendering` not claimed by any device yet | Only after network sync is measured (Phase 8) |

---

# v1 plan — Windows multi-output app (history)

Status legend: ✅ done · 🔶 in progress / partially validated · ⏳ planned · ⛔ blocked by hardware

## Phase 1 — Research and feasibility ✅
* Competitor analysis, API research, architecture, limitations (these docs).

## Phase 2 — Audio engine (proof of concept → production core)
| # | Item | Validation |
|---|---|---|
| 2.1 | COM interop: MMDevice, IPropertyStore/PROPVARIANT, IAudioClient/Render/Capture/Clock, EndpointVolume, Meter, DeviceTopology, IKsControl, avrt | `poc list` on real hardware |
| 2.2 | Device discovery + classification + notifications | `poc list`, `poc watch` |
| 2.3 | Loopback capture + silent keep-alive | `poc selftest`: inject a known tone into the source, then measure frequency and level from loopback |
| 2.4 | Ring buffer, Hermite resampler, channel matrix, gain ramp, sample writers | Unit tests |
| 2.5 | OutputStream (event-driven render, drift PI, resync, meters) | Unit test with drifting synthetic clocks, then `poc route` on hardware |
| 2.6 | RoutingEngine supervisor, recovery, back-off, exclusion | `poc route` + device unplug |
| 2.7 | Bluetooth connect/disconnect | `poc bt-connect <id>` with a powered-on paired device |
| 2.8 | Latency/drift reporting | `poc route` stats over 10+ minutes |

## Phase 3 — Desktop UI (WPF)
Dashboard (overview, distribution visualisation, Start/Stop), Add-device panel (search, filter, checkbox, add), device cards (volume, mute, enable, reconnect/disconnect, remove, meter, latency, reset), master volume / mute all / unmute all, Routing page (source picker, health, latency, delay offsets in "Advanced"), Settings page, theme switching, tray.

## Phase 4 — Integration
Bind UI to the engine through a `MainViewModel`. Live device updates, error states, saved group restore, auto-reconnect.

## Phase 5 — Quality engineering
Test matrix from `TEST_STRATEGY.md`. Long-run soak (memory and CPU sampling with `poc soak`).

## Phase 6 — Packaging
Self-contained single-folder publish (win-x64). `AudioFlow.Setup.exe` per-user installer: installs to `%LOCALAPPDATA%\Programs\AudioFlow`, adds Start-menu shortcut and an Apps & Features uninstall entry, and supports `/uninstall`. No admin rights, no drivers.

## Deferred (architecture ready)
Process-loopback source ("all apps except AudioFlow"), per-device EQ (biquad stage slot exists in OutputStream), profiles / saved groups, app-specific routing, LE Audio broadcast, optional signed virtual driver.

## Decision log
| Date | Decision | Reason |
|---|---|---|
| 2026-12-18 | WPF instead of WinUI 3 | No extra runtime; in-box SDK; lower packaging risk |
| 2026-12-18 | Own COM interop, no NAudio | "No unnecessary third-party dependencies"; precise lifetime control |
| 2026-12-18 | Own resampler instead of `AUTOCONVERTPCM` | Drift correction needs a variable ratio we control |
| 2026-12-18 | Silent keep-alive on source | Loopback delivers no packets during silence; keeps the timeline continuous |
| 2026-12-18 | Hide HFP endpoints by default | Opening HFP degrades the headset to call quality |
| 2026-12-18 | JSON settings, not SQLite | Small config; no dependency |
| 2026-12-18 | Per-user installer exe, no MSI/MSIX | No signing certificate available. MSIX requires signing; WiX/Inno would add third-party tooling. |
