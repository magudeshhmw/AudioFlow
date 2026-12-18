# AudioFlow — Architecture Audit (before the cross-platform work)

Audited 2026-12-18. Repository: the project folder (not a git repository yet). Size: about 7,300 lines in 66 source and doc files.

## 1. Solution layout

| Project | Kind | Purpose |
|---|---|---|
| `src/AudioFlow.Core` | Class library, `net10.0-windows` | Audio engine. Owns the COM interop, device discovery, DSP, routing engine, Bluetooth connect, settings and diagnostics. It has **no UI dependency**. |
| `src/AudioFlow.App` | WPF app (`AudioFlow.exe`), `net10.0-windows` | Desktop UI. Uses MVVM with hand-written `ObservableObject`, `RelayCommand` and `AsyncCommand`. Also handles the tray, startup and the uninstaller. |
| `src/AudioFlow.Poc` | Console (`afpoc.exe`) | Tool for testing on real hardware. Commands: list, props, watch, tone, selftest, route, bt-connect, bt-disconnect, mutetest, report. |
| `tests/AudioFlow.Tests` | MSTest 4.0.2 | 28 unit tests covering DSP, the drift loop, stall recovery, the classifier and settings. |
| `build/` | Scripts | `make-icon.ps1`. `build-installer.ps1` publishes a self-contained build and compiles `Setup.cs` with the in-box C# compiler. |

**Dependencies:** the .NET 10 SDK and MSTest (tests only). The shipped app uses **no third-party packages**.

**Build and test commands:**
- `dotnet build AudioFlow.slnx`
- `dotnet test tests/AudioFlow.Tests`
- `powershell -File build/build-installer.ps1`

## 2. UI framework
- **WPF on .NET 10**, using the Fluent `ThemeMode` (Light or Dark) plus AudioFlow's own palette dictionaries (`Themes/Light.xaml`, `Themes/Dark.xaml`) and `Themes/Styles.xaml`.
- **Pages:**
  - Dashboard: hero, stat tiles, routing diagram and device cards.
  - Audio routing: source picker, health table and advanced delays.
  - Settings.
  - An Add-device drawer.
- **Navigation** is a RadioButton rail. Pages are switched by visibility in `MainWindow`.
- `MainViewModel` (about 650 lines) is the hub. It holds the settings proxies, a 15 Hz telemetry tick and playback orchestration.
- **Decision:** keep WPF. The new screens are added to it, not ported.

## 3. Audio engine (Windows)
- **APIs:** WASAPI via hand-written COM interop.
  - `IMMDeviceEnumerator`, `IMMNotificationClient` and `IPropertyStore`.
  - `IAudioClient`, `IAudioRenderClient` and `IAudioCaptureClient`, plus `IAudioEndpointVolume`.
  - `IDeviceTopology` and `IKsControl`, used for Bluetooth connect/disconnect.
  - avrt (MMCSS).
- **Pipeline:** shared-mode **loopback capture** of one source endpoint feeds `SourceRingBuffer` (single writer, many readers). Each output then has its own `ResamplingReader`:
  1. Hermite resampler.
  2. Channel matrix.
  3. Gain ramp.
  4. PI drift controller.
  5. Delay offset.

  Each output finishes in an event-driven `OutputStream` (WASAPI render).
- **Supervisor:** `RoutingEngine` runs on a dedicated MTA `ComThread`.
  - Reconciles every 500 ms and on device events.
  - Retries with back-off of 1, 2, 5 and 10 s.
  - Follows the Windows default device without changing it.
  - Excludes the source endpoint from the outputs, which prevents a feedback loop.
- **Measured on real hardware:** 80 ms output latency, drift ±1.4 ppm after settling, 0 underruns in 60 s, 0.2–0.4 % CPU, 15–18 MB for the engine process. Full table in `TECHNICAL_FEASIBILITY.md` §5.

## 4. Device discovery and routing
- `DeviceDiscovery` enumerates Active, Unplugged and Disabled render endpoints. Notifications are debounced by 250 ms.
- `DeviceClassifier` derives Bluetooth, USB, built-in, wired, HDMI or other from the topology path. Device names are never hard-coded.
- `BluetoothConnectionManager` connects or disconnects a paired A2DP endpoint using the KS property `KSPROPSETID_BtAudio`. It then confirms the result by polling the endpoint state.

## 5. Media controls
**None exist.** There is no media-session integration (GSMTC) yet. Play/Pause/Next and track info are new work.

## 6. What works / what is incomplete

The feature-by-feature list is in `EXISTING_FEATURES.md`. In short:
- **Production-ready on Windows:**
  - local multi-output routing, per-device volume, mute and enable
  - Bluetooth connect/reconnect
  - auto-recovery and reconnect on launch
  - tray, start with Windows, installer and uninstaller
- **Incomplete:**
  - L5 audibility testing with several people listening
  - 3–5 Bluetooth headsets at once (limited by the radio)
  - process-loopback source
  - UI memory (about 220 MB private)
- **Missing for the new brief:**
  - media sessions, equalizer, scenes
  - device imagery and categories beyond the bus type
  - battery level
  - anything networked, and Android

## 7. Constraints carried forward
- The Windows default device and Windows sound settings are never changed silently.
- The source endpoint can never also be an output, which prevents feedback.
- No kernel drivers. Per-user install without admin.
- The UI thread never blocks on audio work, which stays on `ComThread` and the audio threads.
