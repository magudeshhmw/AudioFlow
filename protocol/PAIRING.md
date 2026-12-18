# AudioFlow pairing and session handshake (v1)

How a phone and a PC agree to trust each other, and how they prove it on every later connection.
The messages in `PROTOCOL.md` (hello, inventory, command…) only flow **after** this handshake succeeds.

## Transport

- The PC listens on a TCP port on the local network (default 47820) with **TLS 1.2+**. Its certificate is
  self-signed and its key (ECDSA P-256) **is** the PC's long-term identity.
- The connection is a WebSocket over that TLS stream (`wss://<pc>:47820/audioflow`). Every handshake message
  and every protocol message is one UTF-8 text frame.
- `spki(x)` means the DER-encoded SubjectPublicKeyInfo of an ECDSA P-256 public key.
  `pc_spki` is the key in the certificate the phone actually received in this TLS session.
- Local network only: the PC refuses connections from non-private addresses (anything but loopback,
  10/8, 172.16/12, 192.168/16, 169.254/16, fc00::/7, fe80::/10).

## Encodings

- `hex` = lowercase hex. `b64` = standard base64 with padding.
- `LP(x)` = 2-byte big-endian length of `x` followed by `x`. Strings are UTF-8.
- Nonces are 32 random bytes.

## Handshake messages

Each is a JSON object with `"af_pair": 1` and a `"step"`. Unknown fields are ignored. Any unexpected step,
malformed field or timeout (30 s per step; 120 s for the user to compare codes) ends the connection.

### 1. Phone → PC: `hello`
`{"af_pair":1,"step":"hello","mode":"pair"|"auth","node_id":"ph-…","name":"Pixel 8"}`

### 2a. Pairing (`mode = "pair"`)

The PC accepts pairing only while the user has opened pairing on the PC ("Pair a phone", 2-minute window).
Otherwise it answers `{"step":"rejected","reason":"pairing_closed"}`.

| # | From | Message | Notes |
|---|---|---|---|
| 1 | phone | `{"step":"commit","commit":hex(C)}` | `C = SHA-256(LP(phone_spki) ‖ LP(nP))`: the phone is bound to its key and nonce before it sees the PC's nonce |
| 2 | PC | `{"step":"pc_nonce","node_id":"pc-…","name":"…","nonce":hex(nC)}` | |
| 3 | phone | `{"step":"reveal","public_key":b64(phone_spki),"nonce":hex(nP)}` | PC checks it matches `C`, else `rejected/commit_mismatch` |
| 4 | both | show the 6-digit code `SAS` and ask "Do both screens show the same code?" | |
| 5 | PC | `{"step":"pc_confirmed"}` or `{"step":"rejected","reason":"user_rejected"}` | sent when the PC user answers |
| 6 | phone | `{"step":"phone_confirmed"}` or `{"step":"rejected","reason":"user_rejected"}` | |
| 7 | PC | `{"step":"paired"}` | after **both** confirmations. The PC stores `(node_id, name, phone_spki)`; the phone stores `(pc node_id, name, SHA-256(pc_spki))` |

```
SAS = ( uint32_be( SHA-256( "audioflow-sas-v1" ‖ LP(pc_spki) ‖ LP(phone_spki) ‖ LP(nC) ‖ LP(nP) )[0..4] ) mod 1 000 000 )
      written as 6 digits with leading zeros
```

Why this is safe: a man in the middle must give each side a different `pc_spki` (it cannot present the PC's
certificate without the PC's key), and because of the commitment it cannot pick its values after seeing the
other side's. The two codes then match only by chance: 1 in 1 000 000 per attempt. The PC allows one pairing
attempt at a time and closes the window after 3 failures.

### 2b. Reconnect (`mode = "auth"`)

| # | From | Message |
|---|---|---|
| 1 | PC | `{"step":"challenge","nonce":hex(n)}` |
| 2 | phone | `{"step":"auth","signature":b64(sig)}` |
| 3 | PC | `{"step":"authenticated"}` or `{"step":"rejected","reason":"unknown_device"\|"bad_signature"}` |

```
sig = ECDSA-P256-SHA256 over  "audioflow-auth-v1" ‖ LP(pc_spki) ‖ LP(n) ‖ LP(node_id)
      in IEEE P1363 form (r ‖ s, 64 bytes)
```

Before sending `hello`, the phone checks `SHA-256(pc_spki)` against the pinned value and disconnects on a
mismatch (`certificate changed`): it never falls back to pairing on its own.

**Revocation:** removing a phone on the PC deletes its key, so its next `auth` gets `unknown_device`.

## After the handshake

Both sides send a protocol v1 `hello` (PROTOCOL.md) and continue with protocol messages. `from` must equal the
node id established by the handshake; anything else is answered with `error/unauthorized` and the
connection is closed.

## Test vectors

`protocol/fixtures/pairing_vectors.json`: fixed keys, nonces, expected commit, SAS, auth message and a
signature to verify. The C# (`tests/AudioFlow.Sync.Tests`) and Kotlin (`mobile/sync`) tests both check them.
