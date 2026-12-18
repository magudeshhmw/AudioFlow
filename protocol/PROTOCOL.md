# AudioFlow protocol v1

The control protocol spoken between AudioFlow nodes (Windows PC, Android phone). It carries device
inventory, commands, acknowledgements, events and heartbeats. It does **not** carry audio: audio uses a
separate transport (Phase 7). Transport security (TLS, pairing) is Phase 5; this document defines only
the messages.

Implementations:
- C#: `src/AudioFlow.Protocol`
- Kotlin: `mobile/protocol`

Both are tested against the same files in `protocol/fixtures`. The JSON Schema in
`protocol/schema/audioflow-v1.schema.json` describes the same rules for other tools.

## 1. Encoding

- Each message is a single JSON object, encoded as UTF-8, sent as one WebSocket text frame.
- A message larger than **262 144 bytes** is rejected with `too_large` before parsing.
- Field names are `snake_case`.
- Integers are JSON integers. `1.0`, `1e2` and quoted numbers are invalid.
- Timestamps are Unix epoch milliseconds (UTC).
- **Forward compatibility:**
  - Receivers ignore object fields they don't know.
  - Enum values they don't know map to a stated fallback (see §4), or are dropped from lists.
  - New fields may be added within v1; fields are never removed or retyped within v1.
- A *nullable* field may be `null`. A nullable field that is absent is read as `null`, so older
  senders stay valid when fields are added. Every other field is required.
- String lengths count UTF-16 code units (the same in .NET and on the JVM).
- Strings must be valid Unicode. An unpaired surrogate escape such as `\ud800` gives `invalid_message`
  (or `invalid_envelope`) at that field; it must never crash the receiver.
- JSON is parsed strictly (RFC 8259): leading zeros (`055`), trailing commas, comments and text after the
  object give `not_json`.
- Cross-field rules are checked after all of an object's own fields have been read, except the `ack`
  reason rule, which is checked right after `reason_code` is read.

### Canonical form
Both implementations write the canonical form: compact (no whitespace), fields in the order listed in
this document, and nullable fields written as `null`. Lists of flags (`capabilities`, `features`) are
sorted by the order of §4 with duplicates removed. Strings escape only:
- `"` and `\`;
- `\b \f \n \r \t`;
- other characters below U+0020, as `\u00xx` in lowercase hex.

All other characters are written as-is in UTF-8. The fixtures check that C# and Kotlin produce
byte-identical canonical output.

## 2. Envelope

| Field | Type | Rule |
|---|---|---|
| `protocol` | string | must be `"audioflow"` |
| `v` | integer | protocol version of this message; this spec is `1` |
| `type` | string | `hello`, `inventory`, `command`, `ack`, `event`, `heartbeat`, `error` |
| `id` | id string | unique per sender, used for de-duplication and `error.ref_id` |
| `ts` | integer ≥ 0 | sender wall-clock time |
| `from` | id string | sender node id |
| `body` | object | depends on `type` |

**id string:** 1–160 characters from `A–Z a–z 0–9 . _ : { } / -`.

The checks run in this order; the first failure is reported:
1. size;
2. JSON syntax;
3. `protocol`;
4. `v` (a version above every version the receiver supports → `unsupported_version`);
5. `type` (unknown → `unknown_type`);
6. `id`, `ts`, `from`;
7. then `body`, field by field in the documented order.

## 3. Messages

### hello
Sent first by both sides after the connection opens.

| Field | Type | Rule |
|---|---|---|
| `node_name` | string 1–128 | user-visible name of the PC or phone |
| `platform` | platform | |
| `app_version` | string 1–32 | |
| `protocol_versions` | integer[] | non-empty, each ≥ 1 |
| `features` | feature[] | what this node can do; unknown values dropped |

**Version negotiation:** both sides use the highest version in both lists. If there is none, a side
sends `error` with `unsupported_version` and closes the connection.

### inventory
The audio devices a node owns.

| Field | Type | Rule |
|---|---|---|
| `revision` | integer ≥ 0 | increases with every change on the sender |
| `complete` | boolean | `true`: full snapshot, so drop every device of this owner not listed |
| `devices` | device[] | at most 256 |
| `removed` | id string[] | device ids gone since the last revision; must be empty when `complete` is true |

### command
| Field | Type | Rule |
|---|---|---|
| `command_id` | id string | echoed in the `ack` |
| `action` | action | unknown → parse error `unsupported_action`; the receiver replies with a `rejected` ack |
| `target` | object | `{"device_id": id}`, `{"session_id": id}` or `{}`, exactly as the action requires |
| `args` | object | per action |

| action | target | args |
|---|---|---|
| `set_volume` | device | `level`: integer 0–100 |
| `set_mute` | device | `muted`: boolean |
| `connect`, `disconnect`, `play_test_tone` | device | `{}` |
| `media_play`, `media_pause`, `media_toggle`, `media_next`, `media_previous` | session | `{}` |
| `media_seek` | session | `position_ms`: integer ≥ 0 |
| `refresh_inventory` | none (`{}`) | `{}` |

### ack
| Field | Type | Rule |
|---|---|---|
| `command_id` | id string | |
| `status` | `accepted` / `completed` / `rejected` / `failed` | strict |
| `reason_code` | reason, nullable | required for `rejected`/`failed`, must be `null` otherwise |
| `message` | string ≤ 512, nullable | human-readable detail |
| `device` | device, nullable | the device state after the command, when it concerns a device |
| `session` | media_session, nullable | the session state after the command, when it concerns a session |

**Honesty rules:**
- `accepted` means the owner passed the command to the OS.
- `completed` means the OS confirmed the new state (for example, the volume read back), and it may be
  sent only then.
- A node must never send `completed` for an action it only attempted.

### event
| Field | Type | Rule |
|---|---|---|
| `kind` | event kind | unknown → the event is parsed as `unknown` and must be ignored |
| *payload* | see below | exactly the field for the kind |

| kind | payload field |
|---|---|
| `device_changed` | `device`: device |
| `device_removed` | `device_id`: id string |
| `media_session_changed` | `session`: media_session |
| `media_session_removed` | `session_id`: id string |
| `stream_state` | `stream`: stream |

### heartbeat
| Field | Type | Rule |
|---|---|---|
| `seq` | integer ≥ 0 | increases by one per heartbeat |
| `uptime_ms` | integer ≥ 0 | sender monotonic uptime |

Sent every 5 s. A peer is considered gone after 3 missed heartbeats (15 s).

### error
| Field | Type | Rule |
|---|---|---|
| `code` | error code | unknown values map to `other` |
| `message` | string ≤ 512, nullable | |
| `ref_id` | id string, nullable | `id` of the message that caused it, when known |

## 4. Shared types

### device
| Field | Type | Rule |
|---|---|---|
| `device_id` | id string | stable; `<owner_id>/<local id>` |
| `owner_id` | id string | node id of the PC or phone the device is attached to |
| `platform` | platform | |
| `display_name` | string 1–128 | |
| `manufacturer` | string ≤ 128, nullable | only when the OS reports it; never guessed |
| `model` | string ≤ 128, nullable | only when the OS reports it; never guessed |
| `device_category` | category | |
| `connection_type` | connection type | |
| `connection_status` | connection status | |
| `battery_level` | integer 0–100, nullable | requires capability `battery_status` when not null |
| `volume` | integer 0–100, nullable | requires `volume_control` when not null |
| `muted` | boolean, nullable | requires `mute_control` when not null |
| `capabilities` | capability[] | unknown values dropped |
| `last_updated` | integer ≥ 0 | when the owner last read this state |
| `compatibility_status` | compatibility | |
| `compatibility_note` | string ≤ 512, nullable | plain-language reason when `limited` or `unsupported` |

Brief field → wire field:

| Brief | Wire |
|---|---|
| `battery_level_when_available` | `battery_level` |
| `volume_when_supported` | `volume` |
| `mute_when_supported` | `muted` |
| `supported_capabilities` | `capabilities` |

A value is `null` when it isn't available. A device can't report a value whose capability it doesn't have.

### media_session
| Field | Type |
|---|---|
| `session_id` | id string |
| `app_name` | string 1–128 |
| `title`, `artist`, `album` | string ≤ 512 (may be empty) |
| `state` | media state |
| `position_ms`, `duration_ms` | integer ≥ 0, nullable |
| `can_play`, `can_pause`, `can_next`, `can_previous`, `can_seek` | boolean |

Artwork is not sent in v1.

### stream
| Field | Type | Rule |
|---|---|---|
| `stream_id` | id string | |
| `device_id` | id string | output device |
| `state` | stream state | |
| `delivered_frames` | integer ≥ 0 | audio frames actually written to the device |
| `underruns` | integer ≥ 0 | |
| `latency_ms` | integer ≥ 0, nullable | measured, never estimated from settings |
| `audible` | `unverified` / `confirmed_by_user` / `reported_silent` | only a person can confirm that sound is heard |

### Enumerations (wire values, in canonical order)
| Type | Values | Unknown value becomes |
|---|---|---|
| platform | `windows`, `android`, `other` | `other` |
| category | `over_ear_headphones`, `on_ear_headphones`, `tws_earbuds`, `bluetooth_speaker`, `smart_speaker`, `soundbar`, `wired_headphones`, `usb_headset`, `usb_speaker`, `hdmi_audio`, `built_in_speaker`, `other` | `other` |
| connection type | `bluetooth`, `usb`, `wired`, `hdmi`, `built_in`, `network`, `other` | `other` |
| connection status | `connected`, `connecting`, `disconnected`, `unavailable`, `unknown` | `unknown` |
| compatibility | `supported`, `limited`, `unsupported`, `unknown` | `unknown` |
| capability | `volume_control`, `mute_control`, `battery_status`, `connection_control`, `media_control`, `audio_capture`, `audio_output`, `cross_device_routing`, `synchronized_rendering` | dropped |
| feature | `media_control`, `remote_volume`, `network_audio_send`, `network_audio_receive`, `synchronized_rendering` | dropped |
| action | `set_volume`, `set_mute`, `connect`, `disconnect`, `play_test_tone`, `media_play`, `media_pause`, `media_toggle`, `media_next`, `media_previous`, `media_seek`, `refresh_inventory` | parse error `unsupported_action` |
| ack status | `accepted`, `completed`, `rejected`, `failed` | invalid |
| reason | `unsupported_action`, `unknown_target`, `not_supported_by_device`, `device_unavailable`, `permission_denied`, `invalid_args`, `busy`, `timeout`, `internal`, `other` | `other` |
| event kind | `device_changed`, `device_removed`, `media_session_changed`, `media_session_removed`, `stream_state` | `unknown` (ignored) |
| media state | `playing`, `paused`, `stopped`, `changing`, `unknown` | `unknown` |
| stream state | `starting`, `streaming`, `stalled`, `stopped`, `failed`, `unknown` | `unknown` |
| audible | `unverified`, `confirmed_by_user`, `reported_silent` | `unverified` |
| error code | `unsupported_version`, `unknown_type`, `invalid_message`, `too_large`, `unsupported_action`, `unauthorized`, `internal`, `other` | `other` |

## 5. Parse errors (receiver side)

| code | when | path |
|---|---|---|
| `too_large` | over 262 144 bytes | `""` |
| `not_json` | not valid JSON, or not an object | `""` |
| `invalid_envelope` | a bad `protocol`, `v`, `id`, `ts`, `from` or `body` | the field, e.g. `id` |
| `unsupported_version` | `v` above every supported version | `v` |
| `unknown_type` | `type` not in §3 | `type` |
| `invalid_message` | a body rule broken | e.g. `body.devices[1].volume` |
| `unsupported_action` | unknown `command.action` | `body.action`; the parser still returns `command_id` so the receiver can reply with a `rejected` ack |

A path is the dotted field path with `[i]` for list items. Both implementations report the same code and
path for the same input; the fixtures check this.

## Addendum (2026-12-18): AudioFlow group remote control
New command actions (older peers answer `rejected` / `unsupported_action`):

| action | target | args |
|---|---|---|
| `set_enabled` | `device_id` | `enabled` (bool) — the device's on/off switch in the group |
| `set_master_volume` | none | `level` 0–100 |
| `set_master_mute` | none | `muted` (bool) |
| `playback_start`, `playback_stop` | none | none |
| `app_shutdown` | none | `disconnect_bluetooth` (bool); answered `accepted`, then the app closes |

`set_volume` / `set_mute` on a device that is in the group change it the way its card does (the main device's volume is the master).

New event kind `app_state` with body `app`: `{playing, master_volume, master_muted, outputs:[{device_id, name, enabled, playing, is_main, volume|null, muted}]}` (≤ 64 outputs). The PC sends it on connect and whenever it changes (checked about once a second), along with `media_session_changed` / `media_session_removed` for what's playing on the PC. Windows media session ids are sent as `ms-<16 hex>` (a hash), because they can contain characters ids don't allow.
Test vectors: fixtures `command_set_enabled`, `command_set_master_volume`, `command_playback_start`, `command_app_shutdown`, `event_app_state`, invalid `command_target_for_master_volume`.
