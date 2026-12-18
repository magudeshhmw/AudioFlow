package com.audioflow.app.sync

import com.audioflow.protocol.Ack
import com.audioflow.protocol.AckStatus
import com.audioflow.protocol.Capability
import com.audioflow.protocol.Command
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.MediaState
import com.audioflow.protocol.ReasonCode

/** What the phone can actually do. Implemented by Android code; faked only in JVM tests. */
interface PhoneControls {
    fun devices(): List<DeviceRecord>
    /** Applies media volume and returns the value Android reports afterwards. */
    fun setMediaVolume(percent: Int): Int
    fun setMediaMuted(muted: Boolean): Boolean
    fun sessions(): List<MediaSession>
    fun media(sessionId: String, action: CommandAction): Boolean
}

/**
 * Turns a command from the PC into an honest ack (PROTOCOL.md): "completed" only when the phone read back the new
 * state; media buttons are "accepted" (the app decides; its new state arrives later as an event).
 */
class PhoneCommands(private val c: PhoneControls) {
    fun handle(cmd: Command): Ack {
        fun reject(r: ReasonCode, m: String) = Ack(cmd.commandId, AckStatus.REJECTED, r, m)
        return when (cmd.action) {
            CommandAction.SET_VOLUME, CommandAction.SET_MUTE -> {
                val id = cmd.target.deviceId ?: return reject(ReasonCode.INVALID_ARGS, "No device given.")
                val d = c.devices().firstOrNull { it.deviceId == id } ?: return reject(ReasonCode.UNKNOWN_TARGET, "This phone has no such device.")
                val cap = if (cmd.action == CommandAction.SET_VOLUME) Capability.VOLUME_CONTROL else Capability.MUTE_CONTROL
                if (!d.has(cap)) return reject(ReasonCode.NOT_SUPPORTED_BY_DEVICE,
                    "Android controls media volume only on the output that is playing (${d.displayName} isn't).")
                if (cmd.action == CommandAction.SET_VOLUME) {
                    val want = cmd.level ?: return reject(ReasonCode.INVALID_ARGS, "No level given.")
                    val got = c.setMediaVolume(want)
                    // Android volume has steps (often 15–25): accept the nearest step.
                    val after = c.devices().firstOrNull { it.deviceId == id }
                    if (kotlin.math.abs(got - want) <= 7) Ack(cmd.commandId, AckStatus.COMPLETED, null, null, device = after)
                    else Ack(cmd.commandId, AckStatus.FAILED, ReasonCode.OTHER, "Android set the volume to $got%.", device = after)
                } else {
                    val want = cmd.muted ?: return reject(ReasonCode.INVALID_ARGS, "No mute state given.")
                    val got = c.setMediaMuted(want)
                    val after = c.devices().firstOrNull { it.deviceId == id }
                    if (got == want) Ack(cmd.commandId, AckStatus.COMPLETED, null, null, device = after)
                    else Ack(cmd.commandId, AckStatus.FAILED, ReasonCode.OTHER, "Android did not change mute.", device = after)
                }
            }
            CommandAction.MEDIA_PLAY, CommandAction.MEDIA_PAUSE, CommandAction.MEDIA_TOGGLE,
            CommandAction.MEDIA_NEXT, CommandAction.MEDIA_PREVIOUS -> {
                val id = cmd.target.sessionId ?: return reject(ReasonCode.INVALID_ARGS, "No session given.")
                val s = c.sessions().firstOrNull { it.sessionId == id } ?: return reject(ReasonCode.UNKNOWN_TARGET, "That app isn't playing on this phone.")
                val action = if (cmd.action == CommandAction.MEDIA_TOGGLE) (if (s.state == MediaState.PLAYING) CommandAction.MEDIA_PAUSE else CommandAction.MEDIA_PLAY) else cmd.action
                val supported = when (action) {
                    CommandAction.MEDIA_PLAY -> s.canPlay; CommandAction.MEDIA_PAUSE -> s.canPause
                    CommandAction.MEDIA_NEXT -> s.canNext; else -> s.canPrevious
                }
                if (!supported) return reject(ReasonCode.NOT_SUPPORTED_BY_DEVICE, "${s.appName} doesn't offer that button.")
                if (c.media(id, action)) Ack(cmd.commandId, AckStatus.ACCEPTED, null, "Sent to ${s.appName}.", session = s)
                else Ack(cmd.commandId, AckStatus.FAILED, ReasonCode.DEVICE_UNAVAILABLE, "${s.appName} stopped before the command arrived.")
            }
            CommandAction.REFRESH_INVENTORY -> Ack(cmd.commandId, AckStatus.COMPLETED, null, null)
            CommandAction.CONNECT, CommandAction.DISCONNECT ->
                reject(ReasonCode.NOT_SUPPORTED_BY_DEVICE, "Android apps can't connect or disconnect Bluetooth devices.")
            CommandAction.PLAY_TEST_TONE, CommandAction.MEDIA_SEEK ->
                reject(ReasonCode.UNSUPPORTED_ACTION, "Not available on the phone yet.")
            // PC-group controls: the phone has no AudioFlow playback group to control
            CommandAction.SET_ENABLED, CommandAction.SET_MASTER_VOLUME, CommandAction.SET_MASTER_MUTE,
            CommandAction.PLAYBACK_START, CommandAction.PLAYBACK_STOP, CommandAction.APP_SHUTDOWN ->
                reject(ReasonCode.UNSUPPORTED_ACTION, "The phone app has no playback group to control.")
        }
    }
}
