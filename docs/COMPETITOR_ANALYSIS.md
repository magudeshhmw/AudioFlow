# AudioFlow — Competitor Analysis

_Last updated: 2026-12-18. Based on publicly documented features and behaviour only. No proprietary code was inspected, decompiled or reused._

## 1. What existing products solve

| Product / approach | What it does | How it does it | Strengths | Weaknesses / limitations |
|---|---|---|---|---|
| **Voicemeeter (Standard / Banana / Potato)** — VB-Audio, donationware | Virtual mixing console: up to 3 / 5 / 8 hardware outputs (A1…A5) fed from virtual and physical inputs | Installs **virtual audio drivers** (VAIO inputs). Windows default output is set to "Voicemeeter Input"; the mixer then sends the bus to physical devices via WDM / KS / MME / ASIO | Very flexible routing, low latency on wired gear, per-bus gain, EQ, recording, macro buttons | Mixing-console UI is intimidating for regular users. Driver install and reboot needed. You must set Voicemeeter as the default device yourself. Bluetooth outputs drift, crackle and lose sync unless you tune buffers by hand. The number of outputs is fixed by edition. Outputs don't recover cleanly after a BT disconnect. |
| **VB-Audio Virtual Cable / Hi-Fi Cable** | One virtual playback device whose output appears as a recording device | Virtual driver | Simple building block | Not a multi-output solution by itself; needs a second app to fan out. |
| **Windows "Listen to this device"** (Sound control panel → Recording → Stereo Mix → Listen) | Plays a capture device's signal on **one** other output | Built into Windows audio engine | No install | Needs a "Stereo Mix" driver (many laptops don't have one). Only **one** extra output. No per-output volume besides Windows volume. No drift correction, so sync drifts. Hidden UI. |
| **Windows Settings → App volume and device preferences** | Assigns **each app** to one output device | Built-in per-app routing | Native, reliable | One app goes to one device. You can't duplicate the same audio to several devices. |
| **Windows 11 Shared Audio (LE Audio)** | Sends the same audio to **two** LE Audio accessories | Bluetooth LE Audio **broadcast** (Auracast-style) | Native, synchronised by the BT broadcast spec, low power | Only works with LE Audio hardware (PC radio + driver + both accessories). Rolled out first to select Copilot+ PCs. Two devices maximum. Classic A2DP devices, which are most headphones in use today, are not supported. |
| **CheVolume / Audio Router (open source) / EarTrumpet** | Per-application routing or volume | Session-level control | Good for "this app → that device" | Still one destination per stream. No fan-out. EarTrumpet is volume only. |
| **Synchronous Audio Router (SAR, open source)** | Virtual ASIO/WDM routing | Kernel driver | Pro-audio routing | Kernel driver with test-signing issues. Designed for ASIO workflows, not consumers. |
| **Phone features (Samsung Dual Audio, Apple Audio Sharing)** | Two BT headsets from one phone | Vendor BT stack | One tap, synced | Not available on Windows PCs. Two devices. |

## 2. Problems that remain unsolved for normal users

1. **Duplicating to N arbitrary outputs** (BT + USB + HDMI + wired) **without a virtual driver** and without changing the Windows default device.
2. **Bluetooth clock drift.** Every BT sink has its own clock, and over minutes the streams drift apart (by 100s of ms per hour). Most tools don't correct for this, so you get crackles, or a buffer that grows until audio lags badly.
3. **Latency mismatch.** A BT speaker is roughly 150–300 ms behind a wired speaker. Users need simple per-device delay alignment.
4. **Recovery.** When a BT device drops out and comes back, existing tools need a manual restart.
5. **Honest diagnostics.** No tool tells the user *why* the 4th Bluetooth speaker stutters: adapter bandwidth, Wi-Fi coexistence, the hands-free profile or codec.
6. **Simplicity.** Users want "select devices → set volumes → Play", not a mixing desk.

## 3. Features users need (prioritised)

| Priority | Feature |
|---|---|
| P0 | Pick any number of outputs; one shared source; per-device volume and mute; Start/Stop |
| P0 | Automatic drift correction so long sessions stay glitch-free |
| P0 | Survives device disconnect and reconnect without a restart |
| P0 | Never creates feedback loops; never changes Windows defaults silently |
| P1 | Per-device delay (lip-sync / room alignment), automatic latency estimate |
| P1 | Connect / disconnect paired BT audio devices from inside the app |
| P1 | Remember the device group, auto-reconnect, start with Windows, tray |
| P1 | Compatibility diagnostics ("your adapter is streaming 3 A2DP links, expect…") |
| P2 | Profiles, per-device EQ, app-specific routing, LE Audio broadcast |

## 4. How AudioFlow is different

* **No driver required** for the core feature. It uses documented WASAPI **loopback capture** of the current output device and renders the same audio into any number of extra endpoints in shared mode.
* **Consumer-first UI**: a dashboard with device cards, not a console.
* **Built-in adaptive resampling per output** (a PI-controlled fractional resampler). It keeps each device's buffer at its target and absorbs clock drift continuously, so you get no periodic glitch "resyncs".
* **Per-device delay compensation** to line up wired and Bluetooth devices.
* **Self-healing outputs**: device-lost detection, then automatic re-open when the endpoint comes back.
* **Honest Bluetooth handling**: it shows paired-but-disconnected devices, connects them through the documented `KSPROPSETID_BtAudio` one-shot reconnect, hides hands-free (call) endpoints by default, and reports adapter limits instead of pretending.
* **Free, independent, no dependency on Voicemeeter or any paid component.**

## 5. Capabilities possible with standard Windows APIs

| Capability | API | Notes |
|---|---|---|
| Enumerate outputs, states, names, form factor, format | MMDevice API (`IMMDeviceEnumerator`, `IPropertyStore`) | Includes unplugged/paired BT endpoints |
| Hot-plug and default-change notifications | `IMMNotificationClient` | |
| Capture "what you hear" from an endpoint | WASAPI loopback (`AUDCLNT_STREAMFLAGS_LOOPBACK`) | Captures the mix sent to that endpoint |
| Capture all apps **except AudioFlow** | `ActivateAudioInterfaceAsync` + `PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE` | Win10 build 20348+ (docs disagree: 20348 vs 20438). Planned as an advanced source mode |
| Render to many endpoints simultaneously | WASAPI shared mode, one `IAudioClient` per endpoint | No limit imposed by the API |
| Per-output software gain and mute | Our own DSP | Independent of Windows volume |
| Read / set hardware (Windows) volume | `IAudioEndpointVolume` | Only on explicit user action |
| Level meters | Our DSP (post-gain), `IAudioMeterInformation` | |
| Connect / disconnect a paired BT audio device | `IKsControl` + `KSPROPSETID_BtAudio` (`KSPROPERTY_ONESHOT_RECONNECT/DISCONNECT`) | Documented driver property; success means "attempted", so we confirm through the endpoint state |
| Open BT pairing UI | `ms-settings:bluetooth` URI | Pairing itself remains in Windows |
| Start with Windows | `HKCU\...\Run` | |

## 6. Capabilities that require additional drivers or hardware

| Capability | Requirement |
|---|---|
| Become the **default device** so apps play only into AudioFlow, with no device of yours playing the original | A **virtual audio endpoint driver** (signed, WHQL / attestation). Optional future add-on; AudioFlow will never ship an unsigned driver. Workaround without a driver: use the process-loopback source and pick a silent or unused device as the Windows default. |
| Sample-accurate sync between BT devices | Not achievable with classic A2DP. Each sink buffers independently and reports no exact latency. We offer drift correction and manual or estimated delay alignment. True sync needs **LE Audio broadcast** (Auracast). |
| LE Audio broadcast to many devices | LE-Audio-capable radio, driver and accessories, plus the Windows Shared Audio stack (currently 2 devices, select PCs) |
| More simultaneous A2DP streams than the adapter can sustain | Additional USB Bluetooth adapters (each is a separate radio), or wired/USB/HDMI outputs |
