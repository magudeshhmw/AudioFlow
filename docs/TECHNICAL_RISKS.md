# AudioFlow — Technical Risks for the Cross-Platform Ecosystem

Each risk lists its **impact** and **mitigation**, and whether it is a **hard platform limit** (it cannot be engineered away, only reported clearly in the UI).

## Android platform limits

| # | Risk | Hard limit? | Mitigation and honest UI |
|---|---|---|---|
| A1 | **Capturing another app's audio** needs `AudioPlaybackCapture` (Android 10+), a MediaProjection consent prompt every session, and a source app that allows capture. Many apps opt out: DRM video, some music apps, and anything that is not USAGE_MEDIA/GAME/UNKNOWN. | Yes | Show "This app doesn't allow its audio to be shared" when the captured signal is silent and the app is playing. Never try to bypass it. Offer AudioFlow's own local player as a source that always works. |
| A2 | **Several phone outputs at once.** Android routes media to one output. Most phones keep only one A2DP sink active, and there is no public API for "dual audio". `AudioTrack.setPreferredDevice` can target speaker vs. Bluetooth, but support varies by phone. | Mostly yes | Probe at runtime and mark each phone output's `synchronized_rendering` capability. Report "Your phone can play to one Bluetooth device at a time". |
| A3 | **Controlling other apps' media** needs `MediaSessionManager.getActiveSessions` and therefore Notification Access, which the user grants manually in Settings. | Yes (needs consent) | Onboarding step with a deep link. Without it, only AudioFlow's own player is controllable. |
| A4 | **Volume of a Bluetooth device** maps to Android's media stream volume (absolute volume). There is no per-device volume for devices that are not playing. | Yes | The volume capability is true only for the active output. Mixing gain is applied in AudioFlow's own renderer. |
| A5 | **Battery level** is reported through `BluetoothDevice` broadcasts, which are not public for every device. | Partly | Show it only when the broadcast provides it; never estimate. |
| A6 | **Background limits.** Streaming needs a foreground service with notification and type `mediaPlayback` or `mediaProjection` (Android 14 rules). | No | A foreground service with a visible "Streaming" notification, which is also the active-stream indicator. |

## Windows platform limits

| # | Risk | Mitigation |
|---|---|---|
| W1 | **GSMTC** (`Windows.Media.Control`) needs a Windows 10 19041+ target framework (`net10.0-windows10.0.19041.0`). Apps decide which commands they expose. | Move the TFM. Enable each button from the session's `PlaybackControls` flags. Report the actual state after each command. |
| W2 | **Firewall.** The first inbound listener triggers a Windows Firewall prompt. A per-user install cannot add rules without admin rights. | Explain it during pairing. Pairing works from the phone side if the PC can make outbound connections. Detect when inbound connections are blocked and say so. |
| W3 | **Feedback loop.** Loopback captures everything mixed on the source endpoint. If audio received from the phone is rendered on that same endpoint, it would be captured and sent back to the phone. | Rule: while Windows is sending, received network audio must not be rendered on the captured source endpoint. Bridge endpoints are tagged, and streams carry an origin ID. A node never re-sends a stream whose origin is itself. |
| W4 | The **equalizer** can only affect outputs AudioFlow renders, not the source device that plays directly. | The EQ is per AudioFlow output, and the UI says so. |
| W5 | **UI memory** is about 220 MB private for WPF. | Track it; reduce later. |

## Network audio and sync

| # | Risk | Mitigation |
|---|---|---|
| N1 | **Wi-Fi jitter** of 5–50 ms with occasional spikes, plus Bluetooth output latency of 100–250 ms. Real cross-device sync is tens of milliseconds, not sample-accurate. | Shared session timeline; NTP-style clock offset estimate over the control channel; adaptive jitter buffer, 60–150 ms by default; per-output delay compensation; **measured** sync error reported. Never claim zero latency. |
| N2 | **Codec.** Opus is ideal, but Windows has no built-in Opus encoder and adding libopus is a native dependency. | Phase 7 uses 16-bit PCM at 48 kHz stereo (1.5 Mbit/s; fine on LAN Wi-Fi, with no codec delay). The packet format is versioned, so Opus can be added later if needed. |
| N3 | **Packet loss** on UDP. | Sequence numbers, jitter buffer, short fade-in/out concealment for gaps, loss counters in diagnostics. |
| N4 | **Encryption.** TLS on a LAN without a public CA. | Each device has a self-signed key. Pairing exchanges certificate fingerprints, verified by a 6-digit code shown on both screens, then pinned. The audio channel uses AES-GCM with a key derived for each session over the pinned TLS control channel. |
| N5 | **Discovery** on a network with client isolation (public or guest Wi-Fi). | DNS-SD/mDNS first, UDP beacon as a fallback, then manual IP or QR code. Report "Devices on this network can't see each other". |

## Project risks

| # | Risk | Mitigation |
|---|---|---|
| P1 | The scope is several months of work. This environment has **no Android phone attached** yet, and only one Windows PC. | Work in phases, each built and tested. A phase is marked done only after its real-device check. |
| P2 | Product imagery: the concept art shows real branded products. | Use category illustrations drawn for AudioFlow. A real product image only with a known model match and a licence. Never show an unrelated product image as the connected hardware. |
| P3 | The cost of a full rewrite. | Keep WPF and the engine. New features are added as modules (`AudioFlow.Media`, `AudioFlow.Sync`, `AudioFlow.Net`). |
