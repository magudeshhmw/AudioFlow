package com.audioflow.protocol

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction

enum class ParseErrorCode(override val wire: String) : WireEnum {
    TOO_LARGE("too_large"), NOT_JSON("not_json"), INVALID_ENVELOPE("invalid_envelope"),
    UNSUPPORTED_VERSION("unsupported_version"), UNKNOWN_TYPE("unknown_type"),
    INVALID_MESSAGE("invalid_message"), UNSUPPORTED_ACTION("unsupported_action"),
}

/** Why a message was refused. For UNSUPPORTED_ACTION, [commandId] lets the receiver send a rejected ack. */
data class ParseError(
    val code: ParseErrorCode,
    val path: String,
    val detail: String,
    val messageId: String? = null,
    val commandId: String? = null,
) {
    override fun toString() = "${code.wire} at '$path': $detail"
}

data class ParseResult(val message: Envelope?, val error: ParseError?) {
    val ok get() = message != null
}

class ProtocolException(message: String) : RuntimeException(message)

/** Parses and writes AudioFlow protocol v1 messages (protocol/PROTOCOL.md). Mirrors ProtocolCodec.cs. */
object ProtocolCodec {
    const val PROTOCOL_NAME = "audioflow"
    const val CURRENT_VERSION = 1
    const val MAX_MESSAGE_BYTES = 262_144
    const val MAX_DEVICES = 256
    val SUPPORTED_VERSIONS: List<Int> = listOf(1)

    private val idPattern = Regex("^[A-Za-z0-9._:{}/-]{1,160}$")
    fun isValidId(s: String?) = s != null && idPattern.matches(s)

    /** Highest version both sides support, or null (then send error unsupported_version and close). */
    fun negotiate(theirs: Collection<Int>): Int? = theirs.intersect(SUPPORTED_VERSIONS.toSet()).maxOrNull()

    internal inline fun <reified T> wireLookup(): Map<String, T> where T : Enum<T>, T : WireEnum =
        enumValues<T>().associateBy { it.wire }

    internal inline fun <reified T> canonical(values: Collection<T>): List<T> where T : Enum<T>, T : WireEnum {
        val set = values.toSet()
        return enumValues<T>().filter { it in set }
    }

    // ───────────────────────────── writing ─────────────────────────────

    /** Writes the canonical form. Throws [ProtocolException] if the message breaks a rule. */
    fun serialize(e: Envelope): String {
        val w = CanonicalWriter()
        w.beginObject()
        w.name("protocol").string(PROTOCOL_NAME)
        w.name("v").number(e.version.toLong())
        w.name("type").string(e.type.wire)
        w.name("id").string(e.id)
        w.name("ts").number(e.ts)
        w.name("from").string(e.from)
        w.name("body")
        writeBody(w, e.body)
        w.endObject()
        val json = w.toString()

        // Never send what we would refuse to receive.
        val check = parse(json)
        if (!check.ok) throw ProtocolException("Refusing to send an invalid message: ${check.error}")
        return json
    }

    private fun writeBody(w: CanonicalWriter, body: MessageBody) {
        w.beginObject()
        when (body) {
            is Hello -> {
                w.name("node_name").string(body.nodeName)
                w.name("platform").string(body.platform.wire)
                w.name("app_version").string(body.appVersion)
                w.name("protocol_versions"); w.beginArray(); body.protocolVersions.forEach { w.number(it.toLong()) }; w.endArray()
                w.name("features"); w.beginArray(); canonical(body.features).forEach { w.string(it.wire) }; w.endArray()
            }
            is Inventory -> {
                w.name("revision").number(body.revision)
                w.name("complete").bool(body.complete)
                w.name("devices"); w.beginArray(); body.devices.forEach { writeDevice(w, it) }; w.endArray()
                w.name("removed"); w.beginArray(); body.removed.forEach { w.string(it) }; w.endArray()
            }
            is Command -> {
                w.name("command_id").string(body.commandId)
                w.name("action").string(body.action.wire)
                w.name("target"); w.beginObject()
                body.target.deviceId?.let { w.name("device_id").string(it) }
                body.target.sessionId?.let { w.name("session_id").string(it) }
                w.endObject()
                w.name("args"); w.beginObject()
                body.level?.let { w.name("level").number(it.toLong()) }
                body.muted?.let { w.name("muted").bool(it) }
                body.positionMs?.let { w.name("position_ms").number(it) }
                body.enabled?.let { w.name("enabled").bool(it) }
                body.disconnectBluetooth?.let { w.name("disconnect_bluetooth").bool(it) }
                w.endObject()
            }
            is Ack -> {
                w.name("command_id").string(body.commandId)
                w.name("status").string(body.status.wire)
                w.name("reason_code").stringOrNull(body.reasonCode?.wire)
                w.name("message").stringOrNull(body.message)
                w.name("device"); body.device?.let { writeDevice(w, it) } ?: w.nul()
                w.name("session"); body.session?.let { writeSession(w, it) } ?: w.nul()
            }
            is Event -> {
                if (body.kind == EventKind.UNKNOWN) throw ProtocolException("An event of kind 'unknown' can't be sent.")
                w.name("kind").string(body.kind.wire)
                when (body.kind) {
                    EventKind.DEVICE_CHANGED -> { w.name("device"); body.device?.let { writeDevice(w, it) } ?: w.nul() }
                    EventKind.DEVICE_REMOVED -> w.name("device_id").stringOrNull(body.deviceId)
                    EventKind.MEDIA_SESSION_CHANGED -> { w.name("session"); body.session?.let { writeSession(w, it) } ?: w.nul() }
                    EventKind.MEDIA_SESSION_REMOVED -> w.name("session_id").stringOrNull(body.sessionId)
                    EventKind.STREAM_STATE -> { w.name("stream"); body.stream?.let { writeStream(w, it) } ?: w.nul() }
                    EventKind.APP_STATE -> { w.name("app"); body.app?.let { writeApp(w, it) } ?: w.nul() }
                    EventKind.UNKNOWN -> Unit
                }
            }
            is Heartbeat -> {
                w.name("seq").number(body.seq)
                w.name("uptime_ms").number(body.uptimeMs)
            }
            is ErrorBody -> {
                w.name("code").string(body.code.wire)
                w.name("message").stringOrNull(body.message)
                w.name("ref_id").stringOrNull(body.refId)
            }
        }
        w.endObject()
    }

    private fun writeApp(w: CanonicalWriter, a: AppGroupState) {
        w.beginObject()
        w.name("playing").bool(a.playing)
        w.name("master_volume").number(a.masterVolume.toLong())
        w.name("master_muted").bool(a.masterMuted)
        w.name("outputs"); w.beginArray()
        for (o in a.outputs) {
            w.beginObject()
            w.name("device_id").string(o.deviceId)
            w.name("name").string(o.name)
            w.name("enabled").bool(o.enabled)
            w.name("playing").bool(o.playing)
            w.name("is_main").bool(o.isMain)
            w.name("volume").numberOrNull(o.volume?.toLong())
            w.name("muted").bool(o.muted)
            w.endObject()
        }
        w.endArray()
        w.endObject()
    }

    private fun writeDevice(w: CanonicalWriter, d: DeviceRecord) {
        w.beginObject()
        w.name("device_id").string(d.deviceId)
        w.name("owner_id").string(d.ownerId)
        w.name("platform").string(d.platform.wire)
        w.name("display_name").string(d.displayName)
        w.name("manufacturer").stringOrNull(d.manufacturer)
        w.name("model").stringOrNull(d.model)
        w.name("device_category").string(d.category.wire)
        w.name("connection_type").string(d.connectionType.wire)
        w.name("connection_status").string(d.connectionStatus.wire)
        w.name("battery_level").numberOrNull(d.batteryLevel?.toLong())
        w.name("volume").numberOrNull(d.volume?.toLong())
        w.name("muted").boolOrNull(d.muted)
        w.name("capabilities"); w.beginArray(); canonical(d.capabilities).forEach { w.string(it.wire) }; w.endArray()
        w.name("last_updated").number(d.lastUpdated)
        w.name("compatibility_status").string(d.compatibility.wire)
        w.name("compatibility_note").stringOrNull(d.compatibilityNote)
        w.endObject()
    }

    private fun writeSession(w: CanonicalWriter, s: MediaSession) {
        w.beginObject()
        w.name("session_id").string(s.sessionId)
        w.name("app_name").string(s.appName)
        w.name("title").string(s.title)
        w.name("artist").string(s.artist)
        w.name("album").string(s.album)
        w.name("state").string(s.state.wire)
        w.name("position_ms").numberOrNull(s.positionMs)
        w.name("duration_ms").numberOrNull(s.durationMs)
        w.name("can_play").bool(s.canPlay)
        w.name("can_pause").bool(s.canPause)
        w.name("can_next").bool(s.canNext)
        w.name("can_previous").bool(s.canPrevious)
        w.name("can_seek").bool(s.canSeek)
        w.endObject()
    }

    private fun writeStream(w: CanonicalWriter, s: StreamInfo) {
        w.beginObject()
        w.name("stream_id").string(s.streamId)
        w.name("device_id").string(s.deviceId)
        w.name("state").string(s.state.wire)
        w.name("delivered_frames").number(s.deliveredFrames)
        w.name("underruns").number(s.underruns)
        w.name("latency_ms").numberOrNull(s.latencyMs)
        w.name("audible").string(s.audible.wire)
        w.endObject()
    }

    // ───────────────────────────── reading ─────────────────────────────

    private val json = Json // strict defaults: no comments, no trailing commas, no unquoted strings

    fun parse(text: String): ParseResult = parse(text.toByteArray(Charsets.UTF_8))

    fun parse(utf8: ByteArray): ParseResult {
        if (utf8.size > MAX_MESSAGE_BYTES)
            return fail(ParseErrorCode.TOO_LARGE, "", "${utf8.size} bytes; the limit is $MAX_MESSAGE_BYTES.")

        val text = try {
            Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
                .decode(ByteBuffer.wrap(utf8)).toString()
        } catch (e: CharacterCodingException) {
            return fail(ParseErrorCode.NOT_JSON, "", "Invalid UTF-8.")
        }
        val root = try {
            json.parseToJsonElement(text)
        } catch (e: Exception) {
            return fail(ParseErrorCode.NOT_JSON, "", e.message ?: "Invalid JSON.")
        }
        if (root !is JsonObject) return fail(ParseErrorCode.NOT_JSON, "", "The message is not a JSON object.")
        strictLiteralError(root)?.let { return fail(ParseErrorCode.NOT_JSON, "", it) }
        val r = Reader()
        return try {
            ParseResult(r.readEnvelope(root), null)
        } catch (f: ParseFailure) {
            ParseResult(null, f.error.copy(messageId = r.messageId, commandId = f.error.commandId ?: r.commandId))
        }
    }

    private fun fail(code: ParseErrorCode, path: String, detail: String) = ParseResult(null, ParseError(code, path, detail))

    private val jsonNumber = Regex("^-?(0|[1-9][0-9]*)(\\.[0-9]+)?([eE][+-]?[0-9]+)?$")

    /**
     * kotlinx.serialization accepts some literals that RFC 8259 forbids (for example `055`). The C# reader
     * rejects them as not JSON, so every non-string literal is re-checked against the JSON grammar here.
     */
    private fun strictLiteralError(e: JsonElement): String? = when (e) {
        is JsonObject -> e.values.firstNotNullOfOrNull { strictLiteralError(it) }
        is JsonArray -> e.firstNotNullOfOrNull { strictLiteralError(it) }
        is JsonNull -> null
        is JsonPrimitive -> when {
            e.isString -> null
            e.content == "true" || e.content == "false" -> null
            jsonNumber.matches(e.content) -> null
            else -> "'${e.content}' is not a valid JSON literal."
        }
    }

    private class ParseFailure(val error: ParseError) : Exception(error.toString())

    /** Walks the document in the order PROTOCOL.md defines, failing at the first broken rule. */
    private class Reader {
        var messageId: String? = null
            private set
        var commandId: String? = null
            private set
        private var bodyCode = ParseErrorCode.INVALID_ENVELOPE

        private fun bad(path: String, detail: String, code: ParseErrorCode? = null) =
            ParseFailure(ParseError(code ?: bodyCode, path, detail))

        fun readEnvelope(root: JsonObject): Envelope {
            val p = root["protocol"]
            if (p == null || textOrNull(p, "protocol") != PROTOCOL_NAME) throw bad("protocol", "must be \"$PROTOCOL_NAME\"")

            val vEl = root["v"]
            val v = (vEl as? JsonPrimitive)?.takeIf { !it.isString && it !is JsonNull }?.content?.toLongOrNull()
            if (v == null || v < 1) throw bad("v", "must be an integer ≥ 1")
            if (v > Int.MAX_VALUE || v.toInt() !in SUPPORTED_VERSIONS)
                throw bad("v", "version $v is not supported (supported: ${SUPPORTED_VERSIONS.joinToString(", ")})", ParseErrorCode.UNSUPPORTED_VERSION)

            val tn = root["type"]?.let { textOrNull(it, "type") } ?: throw bad("type", "must be a string")
            val type = TYPES[tn] ?: throw bad("type", "unknown type \"$tn\"", ParseErrorCode.UNKNOWN_TYPE)

            val id = id(root, "id", "id")
            messageId = id
            val ts = long(root, "ts", "ts", 0, Long.MAX_VALUE)
            val from = id(root, "from", "from")
            val body = obj(root, "body", "body")

            bodyCode = ParseErrorCode.INVALID_MESSAGE
            val b: MessageBody = when (type) {
                MessageType.HELLO -> readHello(body)
                MessageType.INVENTORY -> readInventory(body)
                MessageType.COMMAND -> readCommand(body)
                MessageType.ACK -> readAck(body)
                MessageType.EVENT -> readEvent(body)
                MessageType.HEARTBEAT -> Heartbeat(long(body, "seq", "body.seq", 0, Long.MAX_VALUE), long(body, "uptime_ms", "body.uptime_ms", 0, Long.MAX_VALUE))
                MessageType.ERROR -> readError(body)
            }
            return Envelope(v.toInt(), id, ts, from, b)
        }

        private fun readHello(b: JsonObject): Hello {
            val name = str(b, "node_name", "body.node_name", 1, 128)
            val platform = enumOr(b, "platform", "body.platform", PLATFORMS, Platform.OTHER)
            val ver = str(b, "app_version", "body.app_version", 1, 32)
            val arr = arr(b, "protocol_versions", "body.protocol_versions")
            val versions = arr.mapIndexed { i, e ->
                val n = integerOrNull(e)
                if (n == null || n < 1 || n > Int.MAX_VALUE) throw bad("body.protocol_versions[$i]", "must be an integer ≥ 1")
                n.toInt()
            }
            if (versions.isEmpty()) throw bad("body.protocol_versions", "must not be empty")
            val features = flagList(b, "features", "body.features", FEATURES)
            return Hello(name, platform, ver, versions, features)
        }

        private fun readInventory(b: JsonObject): Inventory {
            val rev = long(b, "revision", "body.revision", 0, Long.MAX_VALUE)
            val complete = bool(b, "complete", "body.complete")
            val arr = arr(b, "devices", "body.devices")
            if (arr.size > MAX_DEVICES) throw bad("body.devices", "at most $MAX_DEVICES devices")
            val devices = arr.mapIndexed { i, e -> readDevice(e, "body.devices[$i]") }
            val removed = arr(b, "removed", "body.removed").mapIndexed { i, e ->
                val s = textOrNull(e, "body.removed[$i]")
                if (s == null || !isValidId(s)) throw bad("body.removed[$i]", "must be an id string")
                s
            }
            if (complete && removed.isNotEmpty()) throw bad("body.removed", "must be empty when complete is true")
            return Inventory(rev, complete, devices, removed)
        }

        private fun readCommand(b: JsonObject): Command {
            val cid = id(b, "command_id", "body.command_id")
            commandId = cid
            val an = str(b, "action", "body.action", 1, 64)
            val action = ACTIONS[an]
                ?: throw ParseFailure(ParseError(ParseErrorCode.UNSUPPORTED_ACTION, "body.action", "unknown action \"$an\"", commandId = cid))

            val t = obj(b, "target", "body.target")
            val hasDev = "device_id" in t
            val hasSes = "session_id" in t
            val target = when (targetKind(action)) {
                'd' -> {
                    if (hasSes) throw bad("body.target.session_id", "not allowed for this action")
                    CommandTarget.device(id(t, "device_id", "body.target.device_id"))
                }
                's' -> {
                    if (hasDev) throw bad("body.target.device_id", "not allowed for this action")
                    CommandTarget.session(id(t, "session_id", "body.target.session_id"))
                }
                else -> {
                    if (hasDev) throw bad("body.target.device_id", "not allowed for this action")
                    if (hasSes) throw bad("body.target.session_id", "not allowed for this action")
                    CommandTarget.NONE
                }
            }

            val a = obj(b, "args", "body.args")
            return when (action) {
                CommandAction.SET_VOLUME -> Command(cid, action, target, level = long(a, "level", "body.args.level", 0, 100).toInt())
                CommandAction.SET_MUTE -> Command(cid, action, target, muted = bool(a, "muted", "body.args.muted"))
                CommandAction.MEDIA_SEEK -> Command(cid, action, target, positionMs = long(a, "position_ms", "body.args.position_ms", 0, Long.MAX_VALUE))
                CommandAction.SET_ENABLED -> Command(cid, action, target, enabled = bool(a, "enabled", "body.args.enabled"))
                CommandAction.SET_MASTER_VOLUME -> Command(cid, action, target, level = long(a, "level", "body.args.level", 0, 100).toInt())
                CommandAction.SET_MASTER_MUTE -> Command(cid, action, target, muted = bool(a, "muted", "body.args.muted"))
                CommandAction.APP_SHUTDOWN -> Command(cid, action, target, disconnectBluetooth = bool(a, "disconnect_bluetooth", "body.args.disconnect_bluetooth"))
                else -> Command(cid, action, target)
            }
        }

        private fun targetKind(a: CommandAction) = when (a) {
            CommandAction.SET_VOLUME, CommandAction.SET_MUTE, CommandAction.CONNECT, CommandAction.DISCONNECT, CommandAction.PLAY_TEST_TONE,
            CommandAction.SET_ENABLED -> 'd'
            CommandAction.REFRESH_INVENTORY, CommandAction.SET_MASTER_VOLUME, CommandAction.SET_MASTER_MUTE,
            CommandAction.PLAYBACK_START, CommandAction.PLAYBACK_STOP, CommandAction.APP_SHUTDOWN -> 'n'
            else -> 's'
        }

        private fun readAck(b: JsonObject): Ack {
            val cid = id(b, "command_id", "body.command_id")
            val status = enumStrict(b, "status", "body.status", ACK_STATUSES)
            val reason = if (isNullOrAbsent(b, "reason_code")) null else enumOr(b, "reason_code", "body.reason_code", REASONS, ReasonCode.OTHER)
            val negative = status == AckStatus.REJECTED || status == AckStatus.FAILED
            if (negative && reason == null) throw bad("body.reason_code", "required when status is rejected or failed")
            if (!negative && reason != null) throw bad("body.reason_code", "must be null when status is accepted or completed")
            val msg = nullableStr(b, "message", "body.message", 0, 512)
            val dev = if (isNullOrAbsent(b, "device")) null else readDevice(obj(b, "device", "body.device"), "body.device")
            val ses = if (isNullOrAbsent(b, "session")) null else readSession(obj(b, "session", "body.session"), "body.session")
            return Ack(cid, status, reason, msg, dev, ses)
        }

        private fun readApp(a: JsonObject): AppGroupState {
            val arr = arr(a, "outputs", "body.app.outputs")
            if (arr.size > 64) throw bad("body.app.outputs", "at most 64 outputs")
            val outs = arr.mapIndexed { i, e ->
                val at = "body.app.outputs[$i]"
                val o = e as? JsonObject ?: throw bad(at, "must be an object")
                GroupOutput(
                    id(o, "device_id", "$at.device_id"), str(o, "name", "$at.name", 1, 128),
                    bool(o, "enabled", "$at.enabled"), bool(o, "playing", "$at.playing"), bool(o, "is_main", "$at.is_main"),
                    if (isNullOrAbsent(o, "volume")) null else long(o, "volume", "$at.volume", 0, 100).toInt(),
                    bool(o, "muted", "$at.muted"),
                )
            }
            return AppGroupState(bool(a, "playing", "body.app.playing"), long(a, "master_volume", "body.app.master_volume", 0, 100).toInt(),
                bool(a, "master_muted", "body.app.master_muted"), outs)
        }

        private fun readEvent(b: JsonObject): Event {
            val kn = str(b, "kind", "body.kind", 1, 64)
            val kind = EVENT_KINDS[kn]
            if (kind == null || kind == EventKind.UNKNOWN) return Event(EventKind.UNKNOWN)
            return when (kind) {
                EventKind.DEVICE_CHANGED -> Event(kind, device = readDevice(obj(b, "device", "body.device"), "body.device"))
                EventKind.DEVICE_REMOVED -> Event(kind, deviceId = id(b, "device_id", "body.device_id"))
                EventKind.MEDIA_SESSION_CHANGED -> Event(kind, session = readSession(obj(b, "session", "body.session"), "body.session"))
                EventKind.MEDIA_SESSION_REMOVED -> Event(kind, sessionId = id(b, "session_id", "body.session_id"))
                EventKind.APP_STATE -> Event(kind, app = readApp(obj(b, "app", "body.app")))
                else -> Event(kind, stream = readStream(obj(b, "stream", "body.stream"), "body.stream"))
            }
        }

        private fun readError(b: JsonObject) = ErrorBody(
            enumOr(b, "code", "body.code", ERROR_CODES, ErrorCode.OTHER),
            nullableStr(b, "message", "body.message", 0, 512),
            if (isNullOrAbsent(b, "ref_id")) null else id(b, "ref_id", "body.ref_id"),
        )

        private fun readDevice(e: JsonElement, at: String): DeviceRecord {
            if (e !is JsonObject) throw bad(at, "must be an object")
            val rec = DeviceRecord(
                deviceId = id(e, "device_id", "$at.device_id"),
                ownerId = id(e, "owner_id", "$at.owner_id"),
                platform = enumOr(e, "platform", "$at.platform", PLATFORMS, Platform.OTHER),
                displayName = str(e, "display_name", "$at.display_name", 1, 128),
                manufacturer = nullableStr(e, "manufacturer", "$at.manufacturer", 0, 128),
                model = nullableStr(e, "model", "$at.model", 0, 128),
                category = enumOr(e, "device_category", "$at.device_category", CATEGORIES, DeviceCategory.OTHER),
                connectionType = enumOr(e, "connection_type", "$at.connection_type", CONNECTION_TYPES, ConnectionType.OTHER),
                connectionStatus = enumOr(e, "connection_status", "$at.connection_status", CONNECTION_STATUSES, ConnectionStatus.UNKNOWN),
                batteryLevel = if (isNullOrAbsent(e, "battery_level")) null else long(e, "battery_level", "$at.battery_level", 0, 100).toInt(),
                volume = if (isNullOrAbsent(e, "volume")) null else long(e, "volume", "$at.volume", 0, 100).toInt(),
                muted = if (isNullOrAbsent(e, "muted")) null else bool(e, "muted", "$at.muted"),
                capabilities = flagList(e, "capabilities", "$at.capabilities", CAPABILITIES),
                lastUpdated = long(e, "last_updated", "$at.last_updated", 0, Long.MAX_VALUE),
                compatibility = enumOr(e, "compatibility_status", "$at.compatibility_status", COMPATIBILITIES, CompatibilityStatus.UNKNOWN),
                compatibilityNote = nullableStr(e, "compatibility_note", "$at.compatibility_note", 0, 512),
            )
            if (rec.batteryLevel != null && !rec.has(Capability.BATTERY_STATUS)) throw bad("$at.battery_level", "requires capability battery_status")
            if (rec.volume != null && !rec.has(Capability.VOLUME_CONTROL)) throw bad("$at.volume", "requires capability volume_control")
            if (rec.muted != null && !rec.has(Capability.MUTE_CONTROL)) throw bad("$at.muted", "requires capability mute_control")
            return rec
        }

        private fun readSession(s: JsonObject, at: String) = MediaSession(
            sessionId = id(s, "session_id", "$at.session_id"),
            appName = str(s, "app_name", "$at.app_name", 1, 128),
            title = str(s, "title", "$at.title", 0, 512),
            artist = str(s, "artist", "$at.artist", 0, 512),
            album = str(s, "album", "$at.album", 0, 512),
            state = enumOr(s, "state", "$at.state", MEDIA_STATES, MediaState.UNKNOWN),
            positionMs = nullableLong(s, "position_ms", "$at.position_ms"),
            durationMs = nullableLong(s, "duration_ms", "$at.duration_ms"),
            canPlay = bool(s, "can_play", "$at.can_play"),
            canPause = bool(s, "can_pause", "$at.can_pause"),
            canNext = bool(s, "can_next", "$at.can_next"),
            canPrevious = bool(s, "can_previous", "$at.can_previous"),
            canSeek = bool(s, "can_seek", "$at.can_seek"),
        )

        private fun readStream(s: JsonObject, at: String) = StreamInfo(
            streamId = id(s, "stream_id", "$at.stream_id"),
            deviceId = id(s, "device_id", "$at.device_id"),
            state = enumOr(s, "state", "$at.state", STREAM_STATES, StreamState.UNKNOWN),
            deliveredFrames = long(s, "delivered_frames", "$at.delivered_frames", 0, Long.MAX_VALUE),
            underruns = long(s, "underruns", "$at.underruns", 0, Long.MAX_VALUE),
            latencyMs = nullableLong(s, "latency_ms", "$at.latency_ms"),
            audible = enumOr(s, "audible", "$at.audible", AUDIBLES, Audible.UNVERIFIED),
        )

        // ── field helpers ──

        private fun isNullOrAbsent(o: JsonObject, name: String) = o[name].let { it == null || it is JsonNull }

        private fun get(o: JsonObject, name: String, path: String): JsonElement = o[name] ?: throw bad(path, "is missing")

        private fun obj(o: JsonObject, name: String, path: String): JsonObject =
            get(o, name, path) as? JsonObject ?: throw bad(path, "must be an object")

        private fun arr(o: JsonObject, name: String, path: String): JsonArray =
            get(o, name, path) as? JsonArray ?: throw bad(path, "must be an array")

        /**
         * A JSON string's value, or null when the element is not a string. Text that is not valid Unicode
         * (an unpaired surrogate escape) is refused, matching the C# reader.
         */
        private fun textOrNull(e: JsonElement, path: String): String? {
            val s = (e as? JsonPrimitive)?.takeIf { it.isString }?.content ?: return null
            var i = 0
            while (i < s.length) {
                val c = s[i]
                if (Character.isHighSurrogate(c)) {
                    if (i + 1 >= s.length || !Character.isLowSurrogate(s[i + 1])) throw bad(path, "is not valid Unicode text")
                    i += 2
                    continue
                }
                if (Character.isLowSurrogate(c)) throw bad(path, "is not valid Unicode text")
                i++
            }
            return s
        }

        /** A JSON integer literal's value, or null (strings, booleans, null, 1.0 and 1e2 are not integers). */
        private fun integerOrNull(e: JsonElement): Long? =
            (e as? JsonPrimitive)?.takeIf { !it.isString && it !is JsonNull }?.content?.toLongOrNull()

        private fun str(o: JsonObject, name: String, path: String, min: Int, max: Int): String {
            val s = textOrNull(get(o, name, path), path) ?: throw bad(path, "must be a string")
            if (s.length < min || s.length > max) throw bad(path, "length must be $min–$max")
            return s
        }

        private fun nullableStr(o: JsonObject, name: String, path: String, min: Int, max: Int): String? =
            if (isNullOrAbsent(o, name)) null else str(o, name, path, min, max)

        private fun id(o: JsonObject, name: String, path: String): String {
            val s = textOrNull(get(o, name, path), path)
            if (s == null || !isValidId(s)) throw bad(path, "must be an id string (1–160 of A–Z a–z 0–9 . _ : { } / -)")
            return s
        }

        private fun long(o: JsonObject, name: String, path: String, min: Long, max: Long): Long {
            val n = integerOrNull(get(o, name, path)) ?: throw bad(path, "must be an integer")
            if (n < min || n > max) throw bad(path, if (max == Long.MAX_VALUE) "must be ≥ $min" else "must be $min–$max")
            return n
        }

        private fun nullableLong(o: JsonObject, name: String, path: String): Long? =
            if (isNullOrAbsent(o, name)) null else long(o, name, path, 0, Long.MAX_VALUE)

        private fun bool(o: JsonObject, name: String, path: String): Boolean {
            val p = get(o, name, path) as? JsonPrimitive
            return when {
                p == null || p.isString || p is JsonNull -> throw bad(path, "must be true or false")
                p.content == "true" -> true
                p.content == "false" -> false
                else -> throw bad(path, "must be true or false")
            }
        }

        private fun <T> enumOr(o: JsonObject, name: String, path: String, lookup: Map<String, T>, fallback: T): T =
            lookup[str(o, name, path, 1, 64)] ?: fallback

        private fun <T> enumStrict(o: JsonObject, name: String, path: String, lookup: Map<String, T>): T {
            val s = str(o, name, path, 1, 64)
            return lookup[s] ?: throw bad(path, "unknown value \"$s\"")
        }

        private fun <T : Enum<T>> flagList(o: JsonObject, name: String, path: String, lookup: Map<String, T>): List<T> {
            val out = LinkedHashSet<T>()
            arr(o, name, path).forEachIndexed { i, e ->
                val s = textOrNull(e, "$path[$i]") ?: throw bad("$path[$i]", "must be a string")
                lookup[s]?.let { out += it }
            }
            return out.sortedBy { it.ordinal }
        }
    }

    private val TYPES = wireLookup<MessageType>()
    private val PLATFORMS = wireLookup<Platform>()
    private val CATEGORIES = wireLookup<DeviceCategory>()
    private val CONNECTION_TYPES = wireLookup<ConnectionType>()
    private val CONNECTION_STATUSES = wireLookup<ConnectionStatus>()
    private val COMPATIBILITIES = wireLookup<CompatibilityStatus>()
    private val CAPABILITIES = wireLookup<Capability>()
    private val FEATURES = wireLookup<Feature>()
    private val ACTIONS = wireLookup<CommandAction>()
    private val ACK_STATUSES = wireLookup<AckStatus>()
    private val REASONS = wireLookup<ReasonCode>()
    private val EVENT_KINDS = wireLookup<EventKind>()
    private val MEDIA_STATES = wireLookup<MediaState>()
    private val STREAM_STATES = wireLookup<StreamState>()
    private val AUDIBLES = wireLookup<Audible>()
    private val ERROR_CODES = wireLookup<ErrorCode>()
}
