package com.audioflow.app.sync

import com.audioflow.app.model.AudioTypes
import com.audioflow.app.model.DeviceMapping
import com.audioflow.app.model.LocalOutput
import com.audioflow.app.model.MediaVolume
import com.audioflow.protocol.AckStatus
import com.audioflow.protocol.Command
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.CommandTarget
import com.audioflow.protocol.Envelope
import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.MediaState
import com.audioflow.protocol.ProtocolCodec
import com.audioflow.protocol.ReasonCode
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** A phone whose media volume moves in 15 steps, like most Android phones. Test-only. */
private class FakePhone(var stepped: Boolean = true, var obeys: Boolean = true) : PhoneControls {
    var volume = 40; var muted = false; val sent = mutableListOf<CommandAction>()
    private val owner = "ph-0123456789ab"
    override fun devices() = DeviceMapping.buildInventory(owner,
        listOf(LocalOutput(AudioTypes.BUILTIN_SPEAKER, "Phone"), LocalOutput(AudioTypes.BLUETOOTH_A2DP, "Buds", "AA:BB:CC:DD:EE:FF")),
        emptyList(), MediaVolume(volume, muted, AudioTypes.BLUETOOTH_A2DP, "AA:BB:CC:DD:EE:FF"), 1L)
    override fun setMediaVolume(percent: Int): Int {
        if (obeys) volume = if (stepped) Math.round(Math.round(percent * 15 / 100f) * 100 / 15f) else percent
        return volume
    }
    override fun setMediaMuted(muted: Boolean): Boolean { if (obeys) this.muted = muted; return this.muted }
    override fun sessions() = listOf(MediaSession("ms-app", "Music", "Song", "", "", MediaState.PLAYING, null, null,
        canPlay = true, canPause = true, canNext = true, canPrevious = false, canSeek = false))
    override fun media(sessionId: String, action: CommandAction): Boolean { sent += action; return true }
}

class PhoneCommandsTest {
    private val buds = "ph-0123456789ab/bt-aabbccddeeff"
    private val speaker = "ph-0123456789ab/builtin-speaker"

    private fun sendable(ack: com.audioflow.protocol.Ack) =
        assertTrue(ProtocolCodec.parse(ProtocolCodec.serialize(Envelope(1, "m-1", 1, "ph-0123456789ab", ack))).ok)

    @Test
    fun volumeOnRoutedDevice_completesWithReadBackValue() {
        val p = FakePhone()
        val ack = PhoneCommands(p).handle(Command("c1", CommandAction.SET_VOLUME, CommandTarget.device(buds), level = 50))
        assertEquals(AckStatus.COMPLETED, ack.status)
        assertEquals(53, ack.device!!.volume, "the ack carries what Android applied (nearest of 15 steps), not what was asked")
        sendable(ack)
    }

    @Test
    fun volumeOnOtherOutput_isRejectedNotFaked() {
        val p = FakePhone()
        val ack = PhoneCommands(p).handle(Command("c2", CommandAction.SET_VOLUME, CommandTarget.device(speaker), level = 10))
        assertEquals(AckStatus.REJECTED, ack.status)
        assertEquals(ReasonCode.NOT_SUPPORTED_BY_DEVICE, ack.reasonCode)
        assertEquals(40, p.volume, "nothing changed")
        sendable(ack)
    }

    @Test
    fun phoneIgnoringTheChange_isReportedAsFailed() {
        val p = FakePhone(obeys = false)
        val v = PhoneCommands(p).handle(Command("c3", CommandAction.SET_VOLUME, CommandTarget.device(buds), level = 90))
        assertEquals(AckStatus.FAILED, v.status)
        val m = PhoneCommands(p).handle(Command("c4", CommandAction.SET_MUTE, CommandTarget.device(buds), muted = true))
        assertEquals(AckStatus.FAILED, m.status)
        sendable(v); sendable(m)
    }

    @Test
    fun mediaButtons_areAcceptedOnlyWhenTheAppOffersThem() {
        val p = FakePhone()
        val h = PhoneCommands(p)
        assertEquals(AckStatus.ACCEPTED, h.handle(Command("c5", CommandAction.MEDIA_TOGGLE, CommandTarget.session("ms-app"))).status)
        assertEquals(listOf(CommandAction.MEDIA_PAUSE), p.sent, "toggle on a playing session pauses")
        val prev = h.handle(Command("c6", CommandAction.MEDIA_PREVIOUS, CommandTarget.session("ms-app")))
        assertEquals(AckStatus.REJECTED, prev.status)
        assertEquals(AckStatus.REJECTED, h.handle(Command("c7", CommandAction.MEDIA_PLAY, CommandTarget.session("ms-gone"))).status)
        sendable(prev)
    }

    @Test
    fun bluetoothConnect_isHonestlyUnsupported() {
        val ack = PhoneCommands(FakePhone()).handle(Command("c8", CommandAction.CONNECT, CommandTarget.device(buds)))
        assertEquals(AckStatus.REJECTED, ack.status)
        assertEquals(ReasonCode.NOT_SUPPORTED_BY_DEVICE, ack.reasonCode)
        sendable(ack)
    }
}
