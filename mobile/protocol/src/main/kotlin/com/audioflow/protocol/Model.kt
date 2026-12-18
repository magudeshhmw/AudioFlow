package com.audioflow.protocol

// Kotlin mirror of src/AudioFlow.Protocol/Model.cs. Enum declaration order is the canonical order of
// protocol/PROTOCOL.md §4 — do not reorder entries. `wire` is the exact JSON value.

/** Enums that have a JSON wire name. */
interface WireEnum {
    val wire: String
}

enum class Platform(override val wire: String) : WireEnum { WINDOWS("windows"), ANDROID("android"), OTHER("other") }

enum class DeviceCategory(override val wire: String) : WireEnum {
    OVER_EAR_HEADPHONES("over_ear_headphones"), ON_EAR_HEADPHONES("on_ear_headphones"), TWS_EARBUDS("tws_earbuds"),
    BLUETOOTH_SPEAKER("bluetooth_speaker"), SMART_SPEAKER("smart_speaker"), SOUNDBAR("soundbar"),
    WIRED_HEADPHONES("wired_headphones"), USB_HEADSET("usb_headset"), USB_SPEAKER("usb_speaker"),
    HDMI_AUDIO("hdmi_audio"), BUILT_IN_SPEAKER("built_in_speaker"), OTHER("other"),
}

enum class ConnectionType(override val wire: String) : WireEnum {
    BLUETOOTH("bluetooth"), USB("usb"), WIRED("wired"), HDMI("hdmi"), BUILT_IN("built_in"), NETWORK("network"), OTHER("other"),
}

enum class ConnectionStatus(override val wire: String) : WireEnum {
    CONNECTED("connected"), CONNECTING("connecting"), DISCONNECTED("disconnected"), UNAVAILABLE("unavailable"), UNKNOWN("unknown"),
}

enum class CompatibilityStatus(override val wire: String) : WireEnum {
    SUPPORTED("supported"), LIMITED("limited"), UNSUPPORTED("unsupported"), UNKNOWN("unknown"),
}

enum class Capability(override val wire: String) : WireEnum {
    VOLUME_CONTROL("volume_control"), MUTE_CONTROL("mute_control"), BATTERY_STATUS("battery_status"),
    CONNECTION_CONTROL("connection_control"), MEDIA_CONTROL("media_control"), AUDIO_CAPTURE("audio_capture"),
    AUDIO_OUTPUT("audio_output"), CROSS_DEVICE_ROUTING("cross_device_routing"), SYNCHRONIZED_RENDERING("synchronized_rendering"),
}

enum class Feature(override val wire: String) : WireEnum {
    MEDIA_CONTROL("media_control"), REMOTE_VOLUME("remote_volume"), NETWORK_AUDIO_SEND("network_audio_send"),
    NETWORK_AUDIO_RECEIVE("network_audio_receive"), SYNCHRONIZED_RENDERING("synchronized_rendering"),
}

enum class CommandAction(override val wire: String) : WireEnum {
    SET_VOLUME("set_volume"), SET_MUTE("set_mute"), CONNECT("connect"), DISCONNECT("disconnect"), PLAY_TEST_TONE("play_test_tone"),
    MEDIA_PLAY("media_play"), MEDIA_PAUSE("media_pause"), MEDIA_TOGGLE("media_toggle"), MEDIA_NEXT("media_next"),
    MEDIA_PREVIOUS("media_previous"), MEDIA_SEEK("media_seek"), REFRESH_INVENTORY("refresh_inventory"),
    // AudioFlow group controls (added 2026-12-18; older peers answer unsupported_action)
    SET_ENABLED("set_enabled"), SET_MASTER_VOLUME("set_master_volume"), SET_MASTER_MUTE("set_master_mute"),
    PLAYBACK_START("playback_start"), PLAYBACK_STOP("playback_stop"), APP_SHUTDOWN("app_shutdown"),
}

enum class AckStatus(override val wire: String) : WireEnum { ACCEPTED("accepted"), COMPLETED("completed"), REJECTED("rejected"), FAILED("failed") }

enum class ReasonCode(override val wire: String) : WireEnum {
    UNSUPPORTED_ACTION("unsupported_action"), UNKNOWN_TARGET("unknown_target"), NOT_SUPPORTED_BY_DEVICE("not_supported_by_device"),
    DEVICE_UNAVAILABLE("device_unavailable"), PERMISSION_DENIED("permission_denied"), INVALID_ARGS("invalid_args"),
    BUSY("busy"), TIMEOUT("timeout"), INTERNAL("internal"), OTHER("other"),
}

enum class EventKind(override val wire: String) : WireEnum {
    DEVICE_CHANGED("device_changed"), DEVICE_REMOVED("device_removed"), MEDIA_SESSION_CHANGED("media_session_changed"),
    MEDIA_SESSION_REMOVED("media_session_removed"), STREAM_STATE("stream_state"), APP_STATE("app_state"), UNKNOWN("unknown"),
}

enum class MediaState(override val wire: String) : WireEnum {
    PLAYING("playing"), PAUSED("paused"), STOPPED("stopped"), CHANGING("changing"), UNKNOWN("unknown"),
}

enum class StreamState(override val wire: String) : WireEnum {
    STARTING("starting"), STREAMING("streaming"), STALLED("stalled"), STOPPED("stopped"), FAILED("failed"), UNKNOWN("unknown"),
}

enum class Audible(override val wire: String) : WireEnum {
    UNVERIFIED("unverified"), CONFIRMED_BY_USER("confirmed_by_user"), REPORTED_SILENT("reported_silent"),
}

enum class ErrorCode(override val wire: String) : WireEnum {
    UNSUPPORTED_VERSION("unsupported_version"), UNKNOWN_TYPE("unknown_type"), INVALID_MESSAGE("invalid_message"),
    TOO_LARGE("too_large"), UNSUPPORTED_ACTION("unsupported_action"), UNAUTHORIZED("unauthorized"), INTERNAL("internal"), OTHER("other"),
}

enum class MessageType(override val wire: String) : WireEnum {
    HELLO("hello"), INVENTORY("inventory"), COMMAND("command"), ACK("ack"), EVENT("event"), HEARTBEAT("heartbeat"), ERROR("error"),
}

/** An audio output or input owned by one node. Null means "not available", never "zero". */
data class DeviceRecord(
    val deviceId: String,
    val ownerId: String,
    val platform: Platform,
    val displayName: String,
    val manufacturer: String?,
    val model: String?,
    val category: DeviceCategory,
    val connectionType: ConnectionType,
    val connectionStatus: ConnectionStatus,
    val batteryLevel: Int?,
    val volume: Int?,
    val muted: Boolean?,
    val capabilities: List<Capability>,
    val lastUpdated: Long,
    val compatibility: CompatibilityStatus,
    val compatibilityNote: String?,
) {
    fun has(c: Capability) = c in capabilities
}

data class MediaSession(
    val sessionId: String,
    val appName: String,
    val title: String,
    val artist: String,
    val album: String,
    val state: MediaState,
    val positionMs: Long?,
    val durationMs: Long?,
    val canPlay: Boolean,
    val canPause: Boolean,
    val canNext: Boolean,
    val canPrevious: Boolean,
    val canSeek: Boolean,
)

data class StreamInfo(
    val streamId: String,
    val deviceId: String,
    val state: StreamState,
    val deliveredFrames: Long,
    val underruns: Long,
    val latencyMs: Long?,
    val audible: Audible,
)

sealed interface MessageBody {
    val type: MessageType
}

data class Hello(
    val nodeName: String,
    val platform: Platform,
    val appVersion: String,
    val protocolVersions: List<Int>,
    val features: List<Feature>,
) : MessageBody {
    override val type get() = MessageType.HELLO
}

data class Inventory(
    val revision: Long,
    val complete: Boolean,
    val devices: List<DeviceRecord>,
    val removed: List<String>,
) : MessageBody {
    override val type get() = MessageType.INVENTORY
}

/** Exactly one of [deviceId] / [sessionId], or neither, as the action requires. */
data class CommandTarget(val deviceId: String? = null, val sessionId: String? = null) {
    companion object {
        val NONE = CommandTarget()
        fun device(id: String) = CommandTarget(deviceId = id)
        fun session(id: String) = CommandTarget(sessionId = id)
    }
}

/** Arguments are flattened: [level] for set_volume, [muted] for set_mute, [positionMs] for media_seek. */
data class Command(
    val commandId: String,
    val action: CommandAction,
    val target: CommandTarget,
    val level: Int? = null,
    val muted: Boolean? = null,
    val positionMs: Long? = null,
    val enabled: Boolean? = null,
    val disconnectBluetooth: Boolean? = null,
) : MessageBody {
    override val type get() = MessageType.COMMAND
}

data class Ack(
    val commandId: String,
    val status: AckStatus,
    val reasonCode: ReasonCode?,
    val message: String?,
    val device: DeviceRecord? = null,
    val session: MediaSession? = null,
) : MessageBody {
    override val type get() = MessageType.ACK
}

data class Event(
    val kind: EventKind,
    val device: DeviceRecord? = null,
    val deviceId: String? = null,
    val session: MediaSession? = null,
    val sessionId: String? = null,
    val stream: StreamInfo? = null,
    val app: AppGroupState? = null,
) : MessageBody {
    override val type get() = MessageType.EVENT
}

/** AudioFlow's playback group on a node: what the phone's remote control shows. */
data class AppGroupState(val playing: Boolean, val masterVolume: Int, val masterMuted: Boolean, val outputs: List<GroupOutput>)

/** One device in the group. [isMain] = Windows plays to it directly (its volume is the master). */
data class GroupOutput(
    val deviceId: String, val name: String, val enabled: Boolean, val playing: Boolean,
    val isMain: Boolean, val volume: Int?, val muted: Boolean,
)

data class Heartbeat(val seq: Long, val uptimeMs: Long) : MessageBody {
    override val type get() = MessageType.HEARTBEAT
}

data class ErrorBody(val code: ErrorCode, val message: String?, val refId: String?) : MessageBody {
    override val type get() = MessageType.ERROR
}

/** One protocol message. [type] follows from [body]. */
data class Envelope(val version: Int, val id: String, val ts: Long, val from: String, val body: MessageBody) {
    val type: MessageType get() = body.type
}
