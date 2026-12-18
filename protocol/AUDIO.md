# Phone audio over the session (v1)

The phone sends what its apps play to the paired PC as **binary WebSocket messages** on the already
authenticated TLS session (see PAIRING.md). A binary message before authentication closes the connection.
Max 64 KiB per message.

## Packet
| Bytes | Field | Notes |
|---|---|---|
| 0–3 | `"AFA1"` | magic + version |
| 4–7 | sequence | u32 LE, +1 per packet; gaps = lost packets (PC plays silence of the same length) |
| 8–11 | sample rate | u32 LE, 8000–192000 (the app sends 48000) |
| 12 | channels | 1 or 2 |
| 13 | format | 1 = signed 16-bit little-endian PCM |
| 14–15 | reserved | 0 |
| 16… | PCM | interleaved, whole frames |

The app sends 10 ms packets (480 frames × 2 ch = 1920 bytes + 16 = ~154 kB/s). If the Wi-Fi send queue
is over ~0.5 s of audio, the phone drops packets instead of letting delay grow.

## PC side
`PhoneAudioPlayer` puts packets in a ring buffer and plays them on the Windows default output through the
same resampler/drift controller as the engine's outputs, with a 160 ms jitter buffer. AudioFlow's normal
routing copies that output to every device in the group. It stops by itself 2 s after the last packet.

## Find my PC (UDP 47821)
Phone broadcasts `AUDIOFLOW-DISCOVER 1`; each AudioFlow PC on the local network answers the sender
`AUDIOFLOW-PC 1 <port> <node id> <name>`. Only private-network senders are answered. Trust comes from
pairing, not from this answer.

Tests: C# `PhoneAudioPacketTests`, `PhoneAudioLinkTests`; Kotlin `PcFinderTest` (same bytes both sides).
End-to-end check on 2026-12-18: a test client paired through the real Sync Center screen, sent 3 s of
tone, the running app logged "Phone audio playing on Speaker (Realtek(R) Audio)", then the test phone was unpaired.
