# AudioFlow — Existing Features (Windows, v1.0.0)

Verification levels: **L1** detected · **L2** connected · **L3** stream initialised · **L4** data delivered (measured) · **L5** audible (confirmed by a person).

| Area | Feature | Where | Status |
|---|---|---|---|
| Discovery | Enumerate all render endpoints, including paired-but-off Bluetooth devices | `Core/Devices/DeviceDiscovery.cs` | ✅ L1, 14 endpoints |
| Discovery | Live add, remove and state changes | `IMMNotificationClient` | ✅ verified with BT on/off |
| Discovery | Bus classification (BT/USB/built-in/wired/HDMI) | `DeviceClassifier.cs` | ✅ unit-tested with real paths |
| Routing | Loopback capture of the source, with silence keep-alive | `Engine/LoopbackSource.cs` | ✅ L4 |
| Routing | Render to N outputs at once, each with resampling and drift correction | `Engine/OutputStream.cs`, `Dsp/*` | ✅ L4 (2 outputs); L5 pending |
| Routing | Follow the Windows default source without changing it | `RoutingEngine` | ✅ L4 |
| Routing | Feedback guard: the source is excluded as an output | `RoutingEngine` | ✅ L4 |
| Routing | Per-output delay offset and auto-alignment estimate | `OutputControl`, `MainViewModel.AutoAlign` | ✅ (by ear) |
| Control | Per-device volume, mute, enable; master volume and mute; mute all | `GainModel`, UI | ✅ |
| Control | Source device's Windows volume and mute, on explicit user action only | `EndpointVolume.cs` | ✅ |
| Bluetooth | Connect / disconnect a paired A2DP device | `BluetoothConnectionManager.cs` | ✅ L2 (endpoint state confirmed) |
| Bluetooth | Reconnect saved devices on launch; "Reconnect all" banner | `MainViewModel.ReconnectSavedDevicesAsync` | ✅ built; hardware run pending |
| Recovery | Device lost, back-off retry, auto-resume | `RoutingEngine` | ✅ |
| Persistence | Device group, volumes, delays, settings (atomic JSON, corrupt backup) | `Settings/AppSettings.cs` | ✅ unit-tested |
| UI | Dashboard, Add-device drawer, Routing, Settings, light and dark themes | `AudioFlow.App/Views` | ✅ |
| UI | Plain-language statuses, Test sound per device | `OutputViewModel` | ✅ |
| Shell | Tray icon, single instance, start with Windows, start minimised | `Services/*` | ✅ |
| Diagnostics | Log files, compatibility warnings, copyable technical report | `Diagnostics/*` | ✅ |
| Packaging | Per-user installer (no admin) and uninstaller | `build/*`, `UninstallService` | ✅ install → run → uninstall verified |

## Added in v2 phase 2
| Area | What | Where | Verified |
|---|---|---|---|
| UI | New shell: sidebar with 10 pages, PC/phone status chips, light/dark switch | `MainWindow.xaml` | ✅ screenshots |
| UI | Home, All Devices, Device Details, Media Center, Equalizer, Scenes, Sync Center, Diagnostics, About | `Views/*` | ✅ screenshots |
| Devices | Category inference (generic words, no brands) + manual override; vector category art | `Core/Devices/DeviceCategory.cs`, `Themes/DeviceArt.xaml` | ✅ unit-tested, real devices |
| Devices | Bluetooth battery level (shown only when connected) | `Core/Devices/BatteryReader.cs` | ✅ real devices (`afpoc categories`) |
| Media | Windows media sessions: title, artist, artwork, position, Play/Pause/Next/Previous/Seek | `Services/MediaSessionService.cs` | 🔶 reading verified; commands not yet confirmed on a player |
| DSP | 10-band EQ, bass boost, loudness, stereo widening, auto headroom, on AudioFlow outputs | `Core/Dsp/Equalizer.cs` | ✅ unit-tested; 🔶 not yet listened to |
| Scenes | Music, Movie, Gaming, Meeting, Desk, Party, Custom; save/restore setups | `ViewModels/ScenesViewModel.cs` | ✅ built; 🔶 not exercised end-to-end |
| Persistence | Settings are no longer written before the saved group loads (fixes a case that could empty the saved device list) | `MainViewModel.SaveNow` | ✅ |

## Added in v2 phase 3: shared device schema and protocol v1
| Area | What | Where | Verified |
|---|---|---|---|
| Spec | Messages hello, inventory, command, ack, event, heartbeat, error; device record with all brief fields and capability flags; forward-compatibility rules; canonical form | `protocol/PROTOCOL.md`, `protocol/schema/audioflow-v1.schema.json` | ✅ schema checked against fixtures (`protocol/schema/check_fixtures.py`) |
| C# | Model, strict parser with exact error paths, canonical writer that refuses invalid messages, version negotiation | `src/AudioFlow.Protocol` (net10.0, no Windows APIs) | ✅ `ProtocolTests` (8) |
| Kotlin | The same, for the Android app | `mobile/protocol` (Gradle, Kotlin 2.2.10, JDK 17) | ✅ `ProtocolFixtureTest` (8) |
| Fixtures | 21 valid + 41 invalid messages, including forward-compatibility, Unicode, number and size edge cases | `protocol/fixtures` | ✅ identical results in C# and Kotlin |
| Windows | Endpoint → device record (values and capabilities only when actually readable; stale battery dropped; nothing guessed) | `Core/Devices/DeviceRecordFactory.cs` | ✅ `DeviceRecordFactoryTests` (6); 14 real endpoints via `afpoc inventory` |
| Identity | Random protocol node id per PC, saved in settings after the device group loads | `AppSettings.NodeId` | ✅ created on launch, devices kept |

Two cross-language bugs found and fixed by the shared fixtures:
- an unpaired-surrogate string crashed the C# reader (`InvalidOperationException`);
- the Kotlin JSON library accepted `055`.

## Device list: keep, remove, pair (2026-12-18)
| What | Where | Verified |
|---|---|---|
| ★ Keep: starred devices stay listed and saved when off; unstarred leave the list after 15 s disconnected (devices saved before stars load as starred) | `MainViewModel.Keep.cs`, `OutputSetting.Starred` | ✅ `StarredSettingsTests`; seen on screen |
| Removed from Windows Bluetooth → leaves AudioFlow (after a 30 s startup grace, 10 s missing, and a check of Windows' paired list so turning Bluetooth off never removes anything) | `MainViewModel.Keep.cs`, `DeviceDiscovery.DescribeAnyStateAsync` | ✅ real device: forgotten "Noise TWO" left the list |
| Pair a new Bluetooth device inside AudioFlow (Windows pairing API; PIN devices sent to Settings) and add it | `Services/BluetoothPairingService.cs` | ✅ scan finds nearby devices; ⏳ pressing Pair not tested by me |
| Visible feedback: buttons press in; spinner where Connect was pressed; ✓/✕ result on the card and in the Reconnect strip | `Styles.xaml`, `Controls/Spinner.cs`, Dashboard/Home views | ✅ search spinner seen; connect results shown from Windows' real answer |
| Add-device list grouped "On now" / "Switched off" (folded) | `AddDevicePanel.xaml` | ✅ seen on screen |

## Not present yet (needed by the cross-platform brief)
- Pairing, network transport and remote control (the message format exists; nothing is sent over the network yet).
- An Android app.

## Image assets (added 2026-12-18)
- `src/AudioFlow.App/Assets/Devices/<Category>.png`: generic product renders from the AudioFlow UI asset pack the owner supplied. Brand marks were removed (a JBL-style badge, maker text on a speaker and on headset cups, a headset logo, soundbar LED text), and slivers of neighbouring products were trimmed. The white earbuds are not used because they closely resemble one brand's design. Each picture shows the *kind* of device, never the user's exact model; the Device Details page says so.
- Categories without a photo (built-in speakers, HDMI, other) keep the vector art in `Themes/DeviceArt.xaml`.
- `Assets/Backgrounds/window.jpg` (light window backdrop) and `welcome.jpg` (Home banner, built from the hero art with a music note removed). The dark theme keeps its own drawn gradients.
- The pack's README asks for licensed manufacturer images only when the exact model is known. AudioFlow never identifies exact models, so none are used.
- The processing scripts (cut-outs, inpainting, banner) were one-off tools and are not part of the build.

## Same-room alignment, volume fixes, switches (2026-12-18)
- **Speakers in the same room** (All Devices): a switch. Off = normal timing; the delays you had before come back. On = uses the delays measured with the microphone (kept in settings as `sameRoomDelays`).
- **Measure and line up**: plays a 120 ms chirp (600 Hz to 7 kHz) on each playing device in turn, two rounds, mixed into the shared source stream at exact positions (`ProbePlan` in `ResamplingReader`). Music on those devices is silenced for those seconds. The default microphone is recorded in memory only (`MicRecorder`), the chirps are found by FFT matched filter (`LatencyAnalysis`), and delays are set so every device sounds with the latest one. A device the mic can't hear is reported and left unchanged. The device that plays directly from Windows can't be delayed and isn't measured.
  - Tested with synthetic recordings (noise, echo, inaudible device, silent room), to within 0.2 ms. **Not yet tested with real speakers and a real microphone.**
- **Delay**: 1 ms slider steps (Device details, Audio routing) plus −1 ms / +1 ms buttons.
- **Volume fix**: the "Plays directly" (source) device's slider and mute now set its Windows volume (card level × Master). Before, the engine skipped that device, so its slider and Master did nothing. Other devices were already correct.
- **Mute all**: one switch replaces the Mute all / Unmute all buttons.

## Main device, keyboard volume, left/right (2026-12-18)
- **Master = Windows volume** of the device Windows plays to (the "Plays directly" / audio source device), both ways, checked 4× a second. The keyboard volume keys move Master and with it every AudioFlow device; moving Master moves the Windows volume. Windows mute = Master mute.
- **One control for the main device:** its card's slider is Master. The separate "audio source" strip shows only when that device isn't one of the cards.
- **Main device switched off or muted on its card** → AudioFlow mutes it in Windows, because Windows keeps playing to it directly. The mute is given back when another device becomes the source, and on exit.
- **Plays: Left / Center / Right / Stereo** per device (card on All Devices; saved as `role`). Left/Right = that whole device plays one side of the music on all of its own speakers. Center = L+R mixed. The subwoofer channel gets nothing in a one-side role. Not available on the main device, since Windows plays to it directly. Tested with unit tests (stereo and 5.1 devices); **not yet listened to on real speakers.**

## Real device volume, main device, shutdown choice, mini player (2026-12-18)
- **Each card's slider = the device's own Windows volume** (for Bluetooth, that's the headphone's or speaker's own volume). It is read twice a second, and AudioFlow plays to the device at full level on top of it. Before, a device whose Windows volume sat low (e.g. 26%) played quietly and the app didn't show why. A device muted in Windows shows "Muted in Windows" with an Unmute button.
- **Make main device** (card button + ⋯ menu): makes Windows play to that device, the same as picking it in the taskbar sound menu. Only on the user's press. It uses the system's IPolicyConfig interface, which is undocumented; if Windows rejects it, the card says so.
- **Shut down** asks: "Shut down + disconnect N Bluetooth devices" (only Bluetooth devices in my list), "Shut down, keep connected", or Cancel.
- **Mini player** (header "Mini" button, tray menu): an always-on-top card at the bottom-right with play/stop, Master, Mute all, and each device's switch and volume. It can be dragged; ⤢ opens the full window, ✕ hides it.

## Phone link (2026-12-18)
- PC: Sync Center has **Pair a phone** (3-minute window, 6-digit code shown on both screens), the paired phones list with Unpair, a phone-sound status panel, and a live "Phone · …" header chip. The PC key is stored encrypted for the Windows user (DPAPI). TLS on 47820, discovery on UDP 47821.
- Phone: **Find my PC** (no IP typing; typing is still available), and **Play phone sound on PC** (Android 10+), which the PC passes to all its devices. Phones can change PC device volume/mute; "completed" only after Windows reads the value back.
- See protocol/AUDIO.md and docs/COMPATIBILITY.md.

## Phone remote control (2026-12-18)
- New phone tab **PC**: what's playing on the PC (previous / play-pause / next), Play everywhere / Stop, master volume + mute, every device's on/off switch, volume and mute, and **Shut down AudioFlow on the PC** (with "disconnect N Bluetooth devices" or "keep connected"). Each control waits for the PC's answer and shows a refusal as the PC worded it.
- Checked end to end against the running PC app with a test client: master −1 % and back (phone saw 99 then 100), mute, every device switch, start, and refusals for an unknown app/device. Shutdown and media buttons were not pressed in the test (they would have stopped the user's music / app).
- Phone **Devices** tab: **Add a device** (opens Android Bluetooth settings) and, when several Bluetooth devices are connected, a notice naming the one Android plays on; the others are labelled "silent". Android plays media to one Bluetooth device at a time; no app API changes that.

## Phone speaker + Bluetooth together, pull to refresh (2026-12-18)
- Devices tab → **Also play on this phone's speaker**: captures what apps play (the same Android 10+ capture as "Play phone sound on PC") and plays a copy on the built-in speaker while Android keeps the original on the Bluetooth/wired device. Delay slider (default 150 ms) lines the speaker up with Bluetooth; loudness slider. The copy is marked not-capturable (no feedback). It waits by itself while media is already on the speaker. Android 14+ is asked for whole-screen capture directly.
- Two Bluetooth devices from one phone remain impossible for apps (Android has one active A2DP device).
- Tested on the Android 16 emulator: permission + capture prompts, service in foreground, "waiting" when only the speaker exists; with a debug-only override (`setprop debug.audioflow.forcecopy 1`, ignored in release) Android reported the copy track started on the speaker with FLAG_NO_MEDIA_PROJECTION/NO_SYSTEM_CAPTURE, LOW_LATENCY, 0 underruns, while a system player played a test tone. Not yet tested with a real Bluetooth device.
- Pull down on any phone screen to refresh (re-reads the phone, asks the PC to resend its state).
