# AudioFlow — Technical Feasibility

## 1. Development machine inventory (inspected 2026-12-18)

| Item | Finding |
|---|---|
| OS | Windows 11, build **10.0.26300** (Insider / Dev-channel class build) |
| Toolchain | No .NET SDK was present. Installed **.NET SDK 10.0.405** user-locally (`%LOCALAPPDATA%\Microsoft\dotnet`) with Microsoft's official `dotnet-install.ps1`. No Visual Studio, no winget. Git and Python are available. |
| Repository | the project folder was **empty**, so there was no existing functionality to preserve. |
| Active render endpoints | **1** — *Speaker (Realtek(R) Audio)* |
| Other audio functions | NVIDIA High Definition Audio (HDMI/DP). No active endpoint, because no audio-capable display was connected. Intel Smart Sound Technology for Bluetooth Audio (offload path). |
| Bluetooth radio | **Intel(R) Wireless Bluetooth(R)**, USB `VID_8087&PID_0033` (AX211-family combo Wi-Fi/BT chip) |
| Paired BT audio devices | ~15 (Rockerz 421, Noise Buds VS102 Pro/Plus, Noise TWO, Stone 193 Pro ×2, GOBOULT Buds, OPPO Enco Buds2, M61, P47, TWS, FT_38088_170A, realme P1 5G (phone, A2DP **sink** role), Bubble Plus 5.0 (BLE)…). **None connected** at inspection time. |

**Consequence:** multi-output playback can be engineered and unit-validated here. *Audible* multi-device validation needs the user to power on at least two of the paired Bluetooth devices, or plug in USB/wired/HDMI outputs. See `TEST_STRATEGY.md` §4.

## 2. Windows API research

### 2.1 MMDevice API
* `IMMDeviceEnumerator::EnumAudioEndpoints(eRender, DEVICE_STATEMASK_ALL)` returns every render endpoint, including **unplugged** ones. For Bluetooth, an endpoint for a paired device stays in state `DEVICE_STATE_UNPLUGGED` while the device is disconnected. That is how AudioFlow shows "Paired — not connected".
* Stable identity is the **endpoint ID string** (`{0.0.0.00000000}.{GUID}`). It survives reboots and reconnects. Saved groups key on it.
* Properties: `PKEY_Device_FriendlyName`, `PKEY_DeviceInterface_FriendlyName` (adapter), `PKEY_AudioEndpoint_FormFactor` (Speakers, Headphones, Headset, DigitalAudioDisplayDevice = HDMI/DP, SPDIF…), `PKEY_Device_ContainerId` (groups the A2DP and Hands-Free endpoints of one physical device), `PKEY_AudioEngine_DeviceFormat`.
* **Bus classification** (Bluetooth / USB / HDMI / built-in). The endpoint's `IDeviceTopology` connector is connected to a KS filter whose device-interface path names the bus: `bthenum` / `bthhfenum` / `bthledevice` → Bluetooth (A2DP / Hands-Free / LE), `usb` → USB, `hdaudio` + form factor DigitalAudioDisplayDevice → HDMI, else built-in/wired. When the topology can't be read, the code falls back to property-string heuristics.
* `IMMNotificationClient` delivers added/removed/state/default/property events on an OS thread. AudioFlow only enqueues them and never blocks that thread.

### 2.2 WASAPI
* **Shared-mode rendering**: one `IAudioClient` per endpoint. Each is initialised with the endpoint's **own mix format** (from `GetMixFormat`), so Windows never converts behind our back. AudioFlow does channel mapping and resampling itself, because it must also correct drift.
* **Event-driven** rendering (`AUDCLNT_STREAMFLAGS_EVENTCALLBACK`) with a 40 ms buffer. The thread wakes every device period (~10 ms) and tops up `bufferSize – padding`.
* **Loopback capture** (`AUDCLNT_STREAMFLAGS_LOOPBACK`) on the *source* render endpoint returns the post-mix stream. Known behaviour: **no packets are delivered while nothing is playing**. To get a continuous timeline, AudioFlow plays a **silent keep-alive stream** into the source endpoint. That adds zero signal and keeps the loopback clock running.
* `AUDCLNT_E_DEVICE_INVALIDATED` (0x88890004) is the authoritative "device lost" signal. A render thread that sees it stops, reports `DeviceLost`, and the supervisor re-opens the stream when the endpoint returns to `ACTIVE`.
* MMCSS: render and capture threads register as `"Pro Audio"` with `AvSetMmThreadCharacteristics`.

### 2.3 Endpoint volume
* `IAudioEndpointVolume` is the Windows ("physical"/system) volume of a device. AudioFlow **does not change it** unless the user explicitly uses a control labelled *Windows volume*.
* AudioFlow volume is a **software gain** applied in the per-output DSP. It works even for devices without hardware volume.

### 2.4 Process loopback (advanced source, planned)
`ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, …)` with `PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE` and AudioFlow's own PID captures **everything except AudioFlow**. That removes the feedback risk structurally and makes the capture independent of a specific endpoint. Minimum build: 20348 (documentation also cites 20438). This machine qualifies (26300). It is scheduled after the endpoint-loopback engine is stable; see the implementation plan.

### 2.5 Bluetooth
* **Classic audio (A2DP / HFP)** is handled by Microsoft's in-box BT audio drivers. Each connected A2DP sink appears as its own render endpoint. HFP ("Hands-Free", mono 8/16 kHz) appears as a second endpoint. **Opening the HFP endpoint switches the headset out of A2DP quality**, so AudioFlow hides HFP endpoints by default and never auto-selects them.
* **Connect / disconnect**: `KSPROPSETID_BtAudio` `{7FA06C40-B8F6-4C7E-8556-E8C33A12E54D}` with `KSPROPERTY_ONESHOT_RECONNECT` (0) / `KSPROPERTY_ONESHOT_DISCONNECT` (1), sent as a GET through `IKsControl` on the endpoint's KS filter (reached via `IDeviceTopology → IConnector::GetDeviceIdConnectedTo → IMMDevice::Activate(IKsControl)`). This property is documented in Microsoft's driver docs. Success only means *"attempt started"*, so AudioFlow confirms the connection by watching the endpoint move to `DEVICE_STATE_ACTIVE` (10 s timeout).
* **Pairing** stays in Windows. AudioFlow opens `ms-settings:bluetooth`.
* **LE Audio**: Windows 11 supports LE Audio unicast on capable hardware, plus **Shared Audio**: an LE Audio broadcast to **two** accessories on select PCs. AudioFlow will detect LE endpoints (`bthledevice`) and treat them as normal outputs. Broadcast control isn't exposed as a public app API at time of writing.

## 3. Bluetooth limitations — what is physically realistic

| Factor | Effect |
|---|---|
| **Radio air-time.** One BR/EDR radio is time-shared across all links. SBC at the high-quality bitpool is ~328 kbit/s per link, plus retransmissions. | 2 A2DP streams are usually fine. **3–4 is adapter- and environment-dependent.** 5+ on one radio commonly stutters, even though Windows will happily show 5 endpoints. |
| **Wi-Fi coexistence** on combo chips such as the AX211 (2.4 GHz shared) | Heavy 2.4 GHz Wi-Fi traffic reduces BT throughput, and stutters get worse as you add more sinks. Using 5/6 GHz Wi-Fi helps. |
| **Piconet limit**: max 7 active slaves | Hard upper bound for one adapter. |
| **Per-sink latency** of 100–300 ms, codec- and device-dependent, and not reported accurately to Windows | Devices are not inherently in sync. AudioFlow provides per-device delay compensation. |
| **Per-sink clock drift**, typically ±50–300 ppm | Fixed by adaptive resampling per output. |
| **Codec**: SBC is universal. AAC on Windows 11. aptX/LDAC depend on vendor drivers. | Higher-bitrate codecs reduce how many links fit. |
| **HFP activation** | Drops a device to mono call quality. AudioFlow never opens HFP unless asked. |

**Mitigations AudioFlow recommends in-app:** spread devices across multiple USB BT adapters, mix BT with wired/USB/HDMI outputs, move Wi-Fi to 5 GHz, and keep sinks within range.

**Five-device claim policy:** AudioFlow imposes *no* device limit. A five-Bluetooth-device scenario counts as supported only after it passes hardware validation (`TEST_STRATEGY.md`). Until then the docs and UI say "depends on your Bluetooth adapter".

## 4. Engine feasibility decisions

| Problem | Decision |
|---|---|
| Different sample rates and channel counts per device | Per-output **4-point Hermite fractional resampler** plus **channel matrix** (built from channel masks: stereo↔mono, stereo→5.1/7.1, 5.1/7.1→stereo downmix) |
| Clock drift | Per-output **PI controller** on buffer fill: ratio adjusted within ±0.5 %, hard resync only above ±60 ms error |
| Device latency differences | Per-output target delay = base buffer + user delay offset ms (the automatic estimate is based on reported stream latency and padding) |
| One source, many readers | Single-writer / multi-reader **ring buffer** (float, ~2.7 s). Each output has an independent fractional read cursor. No per-output copy of the source. |
| Silence on source | Silent keep-alive render on the source endpoint |
| Feedback | The source endpoint can never be added as an output. It plays natively and is labelled "Source — plays normally". Process-loopback exclude mode is planned as the structural fix. |
| UI vs audio | All COM/audio work runs on dedicated MTA threads. The UI polls immutable snapshots at 15 Hz and never blocks. |

## 5. Proof-of-concept results

All results below come from real runs on this machine (Windows 11 build 26300, Realtek HD audio, Intel AX211-class Bluetooth) on 2026-12-18.
Levels: **L1** detected · **L2** connected · **L3** stream initialised · **L4** data delivered (measured) · **L5** audible (confirmed by a person).

| Test | Command | Result | Level |
|---|---|---|---|
| Enumerate every endpoint, classify bus | `afpoc list --paths` | 14 endpoints. 12 Bluetooth A2DP (bthenum), speaker = built-in, jack = wired. No hard-coded names. | L1 |
| Loopback capture during silence | `afpoc selftest` | Keep-alive stream keeps packets flowing; measured capture rate ratio 1.0047 over a short window | L4 |
| Loopback captures a known tone | `afpoc selftest` | 997 Hz test tone measured at 997.0 Hz, −31.4 dBFS | L4 |
| Feedback guard | `afpoc selftest` | Source endpoint is refused as an output (status Excluded) | L4 |
| Loopback vs. Windows volume/mute | `afpoc mutetest` | Loopback is taken **before** endpoint volume and mute: muting the source does not silence the copies. Mute restored afterwards. | L4 |
| Bluetooth source → built-in speaker | AudioFlow app | Source Noise Buds VS102 Pro → Speaker: Playing, latency 81 ms, drift −108 ppm, 0 re-syncs | L4 |
| Bluetooth source → speaker + 2nd Bluetooth headset | AudioFlow app (user session) | Noise Buds → Speaker + Noise TWO, both "Output started" in the log | L3–L4 |
| 60 s steady routing incl. a default-device change mid-run | `afpoc route … --seconds 60` | Source followed the new Windows default automatically; output latency 80 ms; drift settled to ±1.4 ppm; 0 underruns, 0 re-syncs; CPU 0.2–0.4 %, memory 15–18 MB | L4 |
| Drift and stall recovery (simulated clocks) | `dotnet test` | 28/28 pass; ±1000 ppm tracked within ~2 ppm, mean alignment error ~0.03 ms | — |
| Installer → run → uninstall | `AudioFlow-Setup-1.0.0.exe /S`, then `--uninstall` | Installs per-user without admin, runs without a .NET install, uninstall removes folder, shortcut and Apps entry | — |

**Not yet verified (needs a person and hardware):** L5 audibility on several devices at once; 3–5 simultaneous Bluetooth headsets (the Bluetooth radio's bandwidth is the limit, see §3); wired headphones plugged into the jack together with the speaker.

**Known:** the WPF UI process uses about 220 MB private memory (stable, not growing). The audio engine itself uses under 20 MB.
