package com.audioflow.app.model

import com.audioflow.app.model.AudioTypes as T
import com.audioflow.protocol.Capability
import com.audioflow.protocol.CompatibilityStatus
import com.audioflow.protocol.ConnectionStatus
import com.audioflow.protocol.ConnectionType
import com.audioflow.protocol.DeviceCategory
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.Envelope
import com.audioflow.protocol.Inventory
import com.audioflow.protocol.MediaState
import com.audioflow.protocol.ProtocolCodec
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DeviceMappingTest {
    private val owner = "ph-0123456789ab"
    private val now = 1_766_050_000_000L
    private val noise = "AA:BB:CC:DD:EE:01"

    private fun sendable(devices: List<DeviceRecord>) {
        val text = ProtocolCodec.serialize(Envelope(1, "m-1", now, owner, Inventory(1, true, devices, emptyList())))
        assertTrue(ProtocolCodec.parse(text).ok, text)
    }

    @Test
    fun routedBluetoothHeadphones_getVolumeOthersDoNot() {
        val outs = listOf(LocalOutput(T.BUILTIN_SPEAKER, "Pixel"), LocalOutput(T.BLUETOOTH_A2DP, "Noise TWO", noise))
        val bonded = listOf(BondedDevice(noise, "Noise TWO", BtClass.HEADPHONES))
        val inv = DeviceMapping.buildInventory(owner, outs, bonded, MediaVolume(47, false, T.BLUETOOTH_A2DP, noise), now)

        assertEquals(2, inv.size)
        val bt = inv.single { it.connectionType == ConnectionType.BLUETOOTH }
        assertEquals("$owner/bt-aabbccddee01", bt.deviceId)
        assertEquals(DeviceCategory.OVER_EAR_HEADPHONES, bt.category)
        assertEquals(47, bt.volume); assertEquals(false, bt.muted)
        assertEquals(listOf(Capability.VOLUME_CONTROL, Capability.MUTE_CONTROL, Capability.AUDIO_OUTPUT), bt.capabilities)

        val speaker = inv.single { it.category == DeviceCategory.BUILT_IN_SPEAKER }
        assertEquals("$owner/builtin-speaker", speaker.deviceId)
        assertNull(speaker.volume, "media volume belongs to the routed output only")
        assertFalse(speaker.has(Capability.VOLUME_CONTROL))
        sendable(inv)
    }

    @Test
    fun unknownRoute_noDeviceClaimsVolume() {
        val inv = DeviceMapping.buildInventory(owner, listOf(LocalOutput(T.BUILTIN_SPEAKER, "Pixel")), emptyList(), MediaVolume(80, false, null, null), now)
        assertNull(inv.single().volume)
        assertFalse(inv.single().has(Capability.VOLUME_CONTROL))
        sendable(inv)
    }

    @Test
    fun neverClaimsBatteryConnectionOrSync() {
        val outs = listOf(LocalOutput(T.BLUETOOTH_A2DP, "JBL Flip 6", noise))
        val inv = DeviceMapping.buildInventory(owner, outs, listOf(BondedDevice(noise, "JBL Flip 6", BtClass.LOUDSPEAKER)), null, now)
        val d = inv.single()
        assertEquals(DeviceCategory.BLUETOOTH_SPEAKER, d.category)
        for (c in listOf(Capability.BATTERY_STATUS, Capability.CONNECTION_CONTROL, Capability.CROSS_DEVICE_ROUTING, Capability.SYNCHRONIZED_RENDERING))
            assertFalse(d.has(c), "$c is not available on Android yet")
        assertNull(d.batteryLevel); assertNull(d.manufacturer); assertNull(d.model)
        sendable(inv)
    }

    @Test
    fun scoDuplicateIsHidden_butLoneScoIsLimited() {
        val both = DeviceMapping.buildInventory(owner,
            listOf(LocalOutput(T.BLUETOOTH_A2DP, "Buds", noise), LocalOutput(T.BLUETOOTH_SCO, "Buds", noise)), emptyList(), null, now)
        assertEquals(1, both.size)
        assertEquals(DeviceCategory.TWS_EARBUDS, both.single().category)

        val lone = DeviceMapping.buildInventory(owner, listOf(LocalOutput(T.BLUETOOTH_SCO, "Car kit", noise)), emptyList(), null, now)
        assertEquals(CompatibilityStatus.LIMITED, lone.single().compatibility)
        sendable(both + lone.map { it.copy(deviceId = it.deviceId + "-sco") })
    }

    @Test
    fun bondedButOff_isDisconnected_andNonAudioIgnored() {
        val bonded = listOf(
            BondedDevice("11:22:33:44:55:66", "Stone 193 Pro", BtClass.PORTABLE_AUDIO),
            BondedDevice("11:22:33:44:55:77", "My Watch", 0x0704), // wearable, not audio
        )
        val inv = DeviceMapping.buildInventory(owner, listOf(LocalOutput(T.BUILTIN_SPEAKER, "Pixel")), bonded, null, now)
        val off = inv.single { it.connectionStatus == ConnectionStatus.DISCONNECTED }
        assertEquals("Stone 193 Pro", off.displayName)
        assertEquals(DeviceCategory.BLUETOOTH_SPEAKER, off.category, "Bluetooth class says portable audio, so it isn't called headphones")
        assertEquals(listOf(Capability.AUDIO_OUTPUT), off.capabilities)
        assertEquals(2, inv.size)
        sendable(inv)
    }

    @Test
    fun internalRoutesHidden_andOddNamesGiveValidIds() {
        val outs = listOf(
            LocalOutput(T.BUILTIN_EARPIECE, "earpiece"), LocalOutput(T.TELEPHONY, "tel"), LocalOutput(T.REMOTE_SUBMIX, "submix"),
            LocalOutput(T.USB_HEADSET, "USB-C → 3.5 mm (Ünïcode) #1"), LocalOutput(T.HDMI, ""),
        )
        val inv = DeviceMapping.buildInventory(owner, outs, emptyList(), null, now)
        assertEquals(2, inv.size)
        assertTrue(inv.all { ProtocolCodec.isValidId(it.deviceId) }, inv.joinToString { it.deviceId })
        assertEquals("Audio output", inv.single { it.connectionType == ConnectionType.HDMI }.displayName)
        sendable(inv)
    }

    @Test
    fun mediaSession_buttonsOnlyForSupportedActions() {
        val s = MediaMapping.toSession(LocalSession("com.spotify.music", "Spotify", "Song", "Artist", null,
            MediaMapping.STATE_PLAYING, 1000, 180_000, MediaMapping.ACTION_PAUSE or MediaMapping.ACTION_SKIP_TO_NEXT))
        assertEquals(MediaState.PLAYING, s.state)
        assertTrue(s.canPause); assertTrue(s.canNext)
        assertFalse(s.canPlay); assertFalse(s.canPrevious); assertFalse(s.canSeek)
        assertEquals("ms-com.spotify.music", s.sessionId)

        val unknown = MediaMapping.toSession(LocalSession("x.y", "", null, null, null, null, null, 0, 0))
        assertEquals(MediaState.UNKNOWN, unknown.state)
        assertNull(unknown.durationMs)
        assertEquals("x.y", unknown.appName)
    }
}
