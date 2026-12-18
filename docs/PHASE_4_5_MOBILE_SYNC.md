# Phases 4–5: Android app, pairing and the PC ↔ phone session

Status: **built and tested without a phone**. Nothing here has run on a physical Android device yet.

## Phase 4: Android app (`mobile/app`)

Kotlin + Jetpack Compose, minSdk 26, targetSdk/compileSdk 36. Screens: Home, Devices, Media, Sync, Settings, About.

| Area | Source of truth | Honesty rules |
|---|---|---|
| Devices | `AudioManager.getDevices(GET_DEVICES_OUTPUTS)` + `AudioDeviceCallback`; paired Bluetooth from `BluetoothAdapter.bondedDevices` (needs Nearby devices permission on Android 12+) | Volume/mute only on the output media is routed to, and only when Android 13+ tells us which one that is. Never battery (no public API). Never connect/disconnect (no public API). No routing/sync claims until Phases 7–8. |
| Media | `MediaSessionManager.getActiveSessions` (needs Notification access) | Shows "Notification access is off" until granted. Buttons only for actions the app reports. |
| Identity | Random `ph-` + 12 hex node id; pairing key in the AndroidKeyStore | Excluded from backup and device transfer. |

Mapping logic is pure Kotlin (`app/src/main/java/com/audioflow/app/model`) and tested on the JVM.

## Phase 5: pairing and session (`protocol/PAIRING.md`)

- Transport: TLS 1.2/1.3 WebSocket, `wss://<pc>:47820/audioflow`, local-network addresses only.
- Pairing: commit → nonce → reveal → both screens show a 6-digit code → both users confirm. PC key pinned by the phone.
  The phone's P-256 key is stored by the PC. Reconnects are authenticated by an ECDSA signature over a fresh challenge.
- Revocation: `SyncServer.Unpair(nodeId)`.
- C#: `src/AudioFlow.Sync` (net10.0, no packages). Kotlin: `mobile/sync` (JVM, OkHttp 4.12).
- Commands (Phase 6 groundwork): the PC passes phone commands to `SyncServer.CommandHandler`; the phone answers PC
  commands with `PhoneCommands` — "completed" only after reading the new value back.

## Checks

| Check | Command | Result |
|---|---|---|
| Pairing vectors, C# | `dotnet test tests/AudioFlow.Sync.Tests` | 11/11 (3 vector + 8 real-TLS loopback session tests) |
| Pairing vectors, Kotlin | `gradlew :sync:test` | 3/3 (+1 live test skipped without the host) |
| **Kotlin client ↔ C# server, real TLS** | `build/run-sync-interop.ps1` | Passed: both computed the same code, hello/inventory/command crossed, ack was the host's honest `rejected`, forged pin refused |
| Android mapping + command rules | `gradlew :app:testDebugUnitTest` | 12/12 |
| APK | `gradlew :app:assembleDebug` | `mobile/app/build/outputs/apk/debug/app-debug.apk` |
| Lint | `gradlew :app:lintDebug` | 0 errors |

## Not done yet

- **On a phone**: install, permissions, real outputs, Keystore signing, pairing over Wi-Fi. Needs the phone.
- Windows UI for pairing (Sync Center: "Pair a phone", code dialog, paired list, Unpair) and the PC command handler.
- Discovery (mDNS `_audioflow._tcp`): the phone asks for the PC's address for now.
- Phases 7–8 (network audio, synchronized rendering): not started.
- Release signing for the APK (Phase 10).
