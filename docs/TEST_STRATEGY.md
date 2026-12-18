# AudioFlow — Test Strategy

## 1. Verification levels (recorded for every hardware test)

| Level | Meaning | How it is verified |
|---|---|---|
| **L1 Detected** | Endpoint enumerated with the correct name and kind | `poc list` / Add-device panel |
| **L2 Connected** | Endpoint state `ACTIVE` | MMDevice state |
| **L3 Stream initialised** | `IAudioClient::Initialize` + `Start` succeeded | Engine output state `Playing` |
| **L4 Data delivered** | Frames written with non-zero peak, no sustained underruns, device padding stable | Engine stats (frames written, post-gain peak, underruns) |
| **L5 Audible** | A **human** confirms sound from that physical device at the expected relative volume | Manual checklist below |

A meter showing activity is **L4 at most**. No test may be marked passed above the level that was actually verified.

## 2. Automated tests (`tests/AudioFlow.Tests`, run with `dotnet test`)
| Area | Tests |
|---|---|
| Ring buffer | write/read wrap, overwrite detection, multiple independent readers |
| Resampler | ratio 1.0 bit-exactness at integer positions, 44.1→48 k sine frequency preserved (zero-crossing count), no NaN/denormals |
| Channel matrix | mono↔stereo, stereo→5.1/7.1 placement, 5.1→stereo downmix coefficients, unknown masks |
| Gain model | taper, master × device independence, mute, ramp has no step > expected |
| Drift loop | synthetic producer 48 000 Hz vs consumer 48 000·(1±300 ppm): queue converges to target ±5 ms within 30 s simulated, no resyncs after lock |
| Sample writers | float32, PCM16, PCM24, PCM32 clipping and scaling |
| Classification | interface-path → Kind mapping (bthenum, bthhfenum, bthledevice, usb, hdaudio+HDMI form factor) |
| Settings | round-trip, missing-file defaults, corrupt-file recovery |

## 3. Hardware-in-the-loop (automated where possible)
* `poc selftest`: renders a 997 Hz tone into the source endpoint, captures it through loopback, and verifies frequency ±2 Hz and level. This validates capture and keep-alive on real hardware up to L4.
* `poc route --out <i> … --seconds N`: prints per-output state, queue ms, latency ms, drift ppm, underruns and resyncs every second.
* `poc soak --minutes 60`: route plus periodic private-bytes / CPU sampling. Flags growth above 5 MB/hour.

## 4. Manual hardware matrix

Record for each row: L1–L5 result, number of underruns/resyncs in 10 min, drift ppm, audible artefacts (y/n), notes.

| # | Scenario | Setup | Pass criteria |
|---|---|---|---|
| 1 | 1× BT | Source = built-in speaker, Out = BT1 | L5, 0 resyncs / 10 min |
| 2 | 2× BT | Out = BT1, BT2 | L5 on both; independent volumes audible |
| 3 | 3× BT | Out = BT1–3 | L5 or documented stutter with the adapter-limit warning |
| 4 | 5× BT | Out = BT1–5 | **Target only.** Record the maximum stable count. |
| 5 | BT + USB | | L5 both |
| 6 | BT + wired 3.5 mm | Source = HDMI or USB, Out = BT + built-in | L5 both |
| 7 | BT + HDMI | | L5 both |
| 8 | Disconnect during playback | Power off BT2 | Card → "Disconnected"; others continue without a glitch |
| 9 | Reconnect during playback | Power BT2 back on | Auto-resumes ≤ 5 s after the endpoint is ACTIVE |
| 10 | Individual volume | Move BT1 slider 100→30 % | Immediate, click-free |
| 11 | Individual mute | | Only that device silent |
| 12 | All muted | Mute all | All silent; unmute restores the previous levels |
| 13 | App restart | | Group, volumes and delays restored |
| 14 | Windows restart | Start with Windows on | App starts in tray and reconnects (if auto-start playback is on) |
| 15 | Default output change | Change the Windows default to an output device | Source follows, the new default is excluded from outputs, no feedback |
| 16 | Different sample rates | Set one device to 44.1 kHz in Sound control panel | Plays at the correct pitch; drift locks |
| 17 | Adapter limit | Keep adding BT devices | Diagnostics shows the link count and warning; no crash |
| 18 | Long run | 2 h | No memory growth > 5 MB/h, CPU < 3 % on a modern laptop |
| 19 | Latency / drift | Use "Align" + clap test | Perceived offset < 40 ms after alignment |
| 20 | Unsupported config | Select a disabled / HFP / unplugged device | Clear message; never fakes "connected" |

## 5. Hardware checklist for the validator
- [ ] Note the BT adapter model and driver version (Device Manager → Bluetooth).
- [ ] Wi-Fi on 5 GHz (or off) for the Bluetooth stress rows.
- [ ] Power on and connect each BT device from Windows Settings or AudioFlow's *Connect*.
- [ ] Confirm each device appears in AudioFlow as **Connected** (L2).
- [ ] Play a continuous music track with clear transients (or AudioFlow's *Test tone*).
- [ ] For each device, listen physically (L5) and note the relative volume.
- [ ] Run each matrix row; export diagnostics (Settings → Diagnostics → Export) after each failing row.

## 6. Recorded results
See `TECHNICAL_FEASIBILITY.md` §6.
