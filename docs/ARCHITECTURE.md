# AudioFlow — Architecture

## 1. Stack

| Layer | Choice | Why |
|---|---|---|
| Language / runtime | C# 13, **.NET 10** (`net10.0-windows`) | Current LTS. COM interop is built in. |
| UI | **WPF** with custom Fluent-style themes (light default, dark optional) | Ships in the .NET SDK, so there are **zero third-party packages**. Mature MVVM and data binding. WinUI 3 was rejected because it needs the Windows App SDK runtime and packaging; the gain didn't justify the extra deployment risk. |
| Audio | Hand-written COM interop for MMDevice, WASAPI, EndpointVolume, DeviceTopology, KS | No NAudio or other dependency. Full control of threading and disposal. |
| Settings | JSON (`System.Text.Json`) in `%APPDATA%\AudioFlow\settings.json` | Human-readable. No SQLite dependency needed. |
| Logs | Rolling text log in `%LOCALAPPDATA%\AudioFlow\logs` | Diagnostics export |
| Tray | `System.Windows.Forms.NotifyIcon` (in-box) | |
| Tests | MSTest (Microsoft) | Dev-only dependency |

## 2. Solution layout

```
AudioFlow.sln
src/
  AudioFlow.Core/            class library – no UI
    Interop/                 COM interfaces, PROPVARIANT, WAVEFORMATEX, avrt, KS
    Devices/                 DeviceDiscovery, AudioDeviceInfo, classification, notifications
    Bluetooth/               BluetoothConnectionManager (KS one-shot connect/disconnect)
    Dsp/                     RingBuffer, ChannelMatrix, HermiteResampler, GainRamp, SampleWriter
    Engine/                  RoutingEngine (supervisor), LoopbackSource, OutputStream, DriftController, stats
    Settings/                AppSettings, SettingsStore
    Diagnostics/             Log, CompatibilityReport
  AudioFlow.App/             WPF desktop app (MVVM)
    ViewModels/  Views/  Themes/  Services/ (Tray, Startup)
  AudioFlow.Poc/             console proof of concept / diagnostics CLI
  AudioFlow.Setup/           per-user installer / uninstaller (single exe, embeds payload)
tests/
  AudioFlow.Tests/           DSP, drift loop, classification, gain model, settings
docs/
```

## 3. Audio pipeline

```
                  ┌───────────────────────────── Source endpoint (e.g. Realtek speaker) ─┐
 Apps ──► Windows mixer ──► plays natively                                             │
                  │          ▲ silent keep-alive stream (keeps loopback clock running)  │
                  └──────────┴──────────────────────────────────────────────────────────┘
                             │ WASAPI loopback capture (MTA "Pro Audio" thread)
                             ▼
                   convert to float32 interleaved (source channels, source rate)
                             │  capture peak meter
                             ▼
             ┌────────── SourceRingBuffer (single writer, N readers, ~2.7 s) ──────────┐
             │                    │                     │                              │
       OutputStream 1       OutputStream 2        OutputStream 3        …        OutputStream N
       (own thread)         (own thread)          (own thread)
       fractional cursor    fractional cursor     …
       PI drift control     PI drift control
       Hermite resample → channel matrix → gain ramp (vol × master × !mute) → meter
       → write in device mix format (float32 / PCM16/24/32) → IAudioRenderClient
```

### 3.1 Clocking and sync model
* The **source endpoint clock** is the master. The capture thread advances `WritePos` (in source frames).
* Each output keeps `ReadPos` (double, in source frames). **Queue depth** is `WritePos – ReadPos`.
* **Target depth** = `BaseLatencyMs + DelayOffsetMs` (per output), converted to source frames.
* **Total latency estimate** for an output = queue depth + device padding + reported stream latency. The UI shows it, and the "Align" helper sets `DelayOffsetMs` so every output reaches the largest total.
* **DriftController** (PI) runs once per render callback:
  `err = depth – target` (frames, EMA-smoothed) → `ratio = clamp(1 + Kp·err/target + Ki·∫err, ±0.5 %)`.
  The resampler step is `(srcRate / dstRate) · ratio`. The integral term converges to the true clock ratio, and the UI reports it as **drift ppm**.
* **Hard resync** happens when `|err| > 60 ms`, after an underrun, or when the reader would fall out of the ring window. The cursor jumps to `WritePos – target`, the event is counted and logged, and a short fade-in is applied.

### 3.2 Gain model
```
effective = mute || !enabled ? 0 : taper(device) · taper(master)
taper(v)  = v²            (v ∈ [0,1], 100 % = unity, never boosts)
```
* `device` and `master` are stored independently, so master never overwrites individual settings.
* Changes are **ramped** linearly across one render block (~10 ms), so there are no clicks.
* *Windows volume* (`IAudioEndpointVolume`) is separate and shown as such.

### 3.3 Threads
| Thread | Apartment | Work |
|---|---|---|
| UI (WPF) | STA | Binding only. Polls `EngineSnapshot` at 15 Hz. |
| Engine supervisor | MTA | Serialised command queue: start/stop/add/remove/reconfigure, device events, reconnect policy |
| Capture | MTA, MMCSS "Pro Audio" | Loopback read → ring |
| Keep-alive | MTA | Silent render into source |
| Output × N | MTA, MMCSS "Pro Audio" | Event-driven render |
| OS notification callback | OS | Enqueue to supervisor only |

There are no locks on the audio path. Parameters (gain, mute, delay) are `volatile` fields read once per block. Stats are written by the audio thread and read by the UI as plain volatile scalars.

## 4. Device discovery and Bluetooth

```
DeviceDiscovery ── EnumAudioEndpoints(eRender, ALL) ─► AudioDeviceInfo[] (immutable snapshot)
      ▲  IMMNotificationClient → debounce 250 ms → re-enumerate → DevicesChanged event
      │
BluetoothConnectionManager
      Connect(id)    → IDeviceTopology→IConnector→KS filter→IKsControl ONESHOT_RECONNECT (GET)
      Disconnect(id) → ONESHOT_DISCONNECT
      then await endpoint state == ACTIVE / UNPLUGGED (timeout 10 s) – never assumes success
```
`AudioDeviceInfo` holds: `Id, Name, AdapterName, Kind {Bluetooth, BluetoothHandsFree, BluetoothLE, Usb, Hdmi, BuiltIn, Wired, Virtual, Other}, FormFactor, State {Active, Unplugged, Disabled, NotPresent}, IsDefault, ContainerId, MixFormat?`.

## 5. Engine API (Core → App)

```csharp
RoutingEngine
  Task StartAsync(SourceSelection source, IEnumerable<OutputConfig> outputs)
  Task StopAsync()
  Task AddOutputAsync(OutputConfig) / RemoveOutputAsync(id)
  void SetVolume(id, float) / SetMute(id, bool) / SetEnabled(id, bool) / SetDelay(id, ms)   // lock-free, immediate
  void SetMasterVolume(float) / SetMasterMute(bool)
  EngineSnapshot GetSnapshot()       // state, source info, per-output stats
  event OutputStateChanged
```
`OutputState`: `Idle → Starting → Playing ⇄ Recovering → DeviceLost → (auto) Starting`, plus `Faulted(message)` and `Excluded(reason)` (e.g. "is the current source").

## 6. Feedback-loop policy
1. An output whose endpoint ID equals the source endpoint is **never opened**. It shows as *Excluded — this device is the audio source and already plays the audio*.
2. With "Follow Windows default", when the default changes the engine restarts capture on the new default and re-evaluates exclusions. It **never** changes the default itself.
3. Future: the process-loopback source excludes AudioFlow's own PID, so even self-capture is structurally impossible.

## 7. Error handling and resource lifetime
* Every COM object is wrapped in a disposable owner and released explicitly (`Marshal.ReleaseComObject`) on the thread that owns the stream. Event handles are `SafeWaitHandle`s.
* Render loop wait timeout 2 s → treated as a stalled device → stream restart (counted).
* Restart back-off: 1 s, 2 s, 5 s, 10 s (max). Reset after 30 s of healthy playback.
* All failures are logged with the HRESULT and endpoint name.

## 8. Settings model
```json
{ "theme": "Light", "startWithWindows": false, "minimizeToTray": true, "rememberDevices": true,
  "autoReconnect": true, "defaultVolume": 0.8, "baseLatencyMs": 80, "masterVolume": 1.0,
  "source": { "mode": "FollowDefault", "deviceId": null },
  "showHandsFree": false,
  "outputs": [ { "id": "{0.0.0.00000000}.{…}", "name": "Rockerz 421", "volume": 0.5, "muted": false,
                 "enabled": true, "delayMs": 0 } ] }
```
