package com.audioflow.app.model

import com.audioflow.protocol.Capability
import com.audioflow.protocol.CompatibilityStatus
import com.audioflow.protocol.ConnectionStatus
import com.audioflow.protocol.ConnectionType
import com.audioflow.protocol.DeviceCategory
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.Platform
import java.security.MessageDigest

/**
 * Raw facts collected from Android (AudioManager / BluetoothAdapter). Plain data, no Android types, so the
 * mapping below is tested on the JVM. Type codes are android.media.AudioDeviceInfo.TYPE_* values.
 */
data class LocalOutput(
    val type: Int,
    val productName: String,
    /** Bluetooth MAC for A2DP/SCO/LE outputs (API 28+), otherwise empty. */
    val address: String = "",
)

/** A Bluetooth device bonded (paired) with the phone. [deviceClass] is BluetoothClass.getDeviceClass(). */
data class BondedDevice(val address: String, val name: String, val deviceClass: Int)

/**
 * What the phone knows about media volume. Android has one media volume for the *currently routed* output,
 * so it is attached to that output only, and only when the route is known (API 33+).
 */
data class MediaVolume(val percent: Int, val muted: Boolean, val routedType: Int?, val routedAddress: String?)

object AudioTypes {
    const val BUILTIN_EARPIECE = 1; const val BUILTIN_SPEAKER = 2; const val WIRED_HEADSET = 3; const val WIRED_HEADPHONES = 4
    const val LINE_ANALOG = 5; const val LINE_DIGITAL = 6; const val BLUETOOTH_SCO = 7; const val BLUETOOTH_A2DP = 8
    const val HDMI = 9; const val HDMI_ARC = 10; const val USB_DEVICE = 11; const val USB_ACCESSORY = 12; const val DOCK = 13
    const val FM = 14; const val TELEPHONY = 18; const val AUX_LINE = 19; const val IP = 20; const val BUS = 21
    const val USB_HEADSET = 22; const val HEARING_AID = 23; const val BUILTIN_SPEAKER_SAFE = 24; const val REMOTE_SUBMIX = 25
    const val BLE_HEADSET = 26; const val BLE_SPEAKER = 27; const val ECHO_REFERENCE = 28; const val HDMI_EARC = 29
    const val BLE_BROADCAST = 30; const val DOCK_ANALOG = 31

    /** Outputs a person would pick for music. Earpiece, telephony, loopback/echo and internal routes are hidden. */
    fun isUserFacing(type: Int) = type !in setOf(BUILTIN_EARPIECE, TELEPHONY, REMOTE_SUBMIX, ECHO_REFERENCE, BUILTIN_SPEAKER_SAFE, FM, BUS)
    fun isBluetooth(type: Int) = type in setOf(BLUETOOTH_A2DP, BLUETOOTH_SCO, BLE_HEADSET, BLE_SPEAKER, BLE_BROADCAST, HEARING_AID)
}

object BtClass {
    // android.bluetooth.BluetoothClass.Device constants
    const val MAJOR_AUDIO_VIDEO = 0x0400
    const val WEARABLE_HEADSET = 0x0404; const val HANDSFREE = 0x0408; const val MICROPHONE = 0x0410
    const val LOUDSPEAKER = 0x0414; const val HEADPHONES = 0x0418; const val PORTABLE_AUDIO = 0x041C
    const val CAR_AUDIO = 0x0420; const val SET_TOP_BOX = 0x0424; const val HIFI_AUDIO = 0x0428
    fun isAudio(deviceClass: Int) = (deviceClass and 0x1F00) == MAJOR_AUDIO_VIDEO
}

object DeviceMapping {
    private val budsWords = Regex("""\b(buds?|pods?|tws|earbuds?|earphones?|in-?ear)\b""", RegexOption.IGNORE_CASE)
    private val speakerWords = Regex("""\b(speaker|boom|soundcore|sound ?bar|flip|charge|go ?\d)\b""", RegexOption.IGNORE_CASE)
    private val soundbarWords = Regex("""sound ?bar""", RegexOption.IGNORE_CASE)
    private val idChars = Regex("[^A-Za-z0-9._:-]")

    /** Category from the Bluetooth class first, then the name; unknown stays OTHER (never guessed to look nicer). */
    fun categoryFor(type: Int, name: String, deviceClass: Int?): DeviceCategory {
        if (soundbarWords.containsMatchIn(name)) return DeviceCategory.SOUNDBAR
        return when (type) {
            AudioTypes.BUILTIN_SPEAKER -> DeviceCategory.BUILT_IN_SPEAKER
            AudioTypes.WIRED_HEADSET, AudioTypes.WIRED_HEADPHONES -> DeviceCategory.WIRED_HEADPHONES
            AudioTypes.USB_HEADSET -> DeviceCategory.USB_HEADSET
            AudioTypes.USB_DEVICE, AudioTypes.USB_ACCESSORY -> DeviceCategory.USB_SPEAKER
            AudioTypes.HDMI, AudioTypes.HDMI_ARC, AudioTypes.HDMI_EARC -> DeviceCategory.HDMI_AUDIO
            AudioTypes.BLE_SPEAKER -> DeviceCategory.BLUETOOTH_SPEAKER
            else -> when {
                AudioTypes.isBluetooth(type) || deviceClass != null -> btCategory(name, deviceClass)
                else -> DeviceCategory.OTHER
            }
        }
    }

    private fun btCategory(name: String, deviceClass: Int?): DeviceCategory = when {
        budsWords.containsMatchIn(name) -> DeviceCategory.TWS_EARBUDS
        deviceClass == BtClass.LOUDSPEAKER || deviceClass == BtClass.PORTABLE_AUDIO || deviceClass == BtClass.HIFI_AUDIO ||
            speakerWords.containsMatchIn(name) -> DeviceCategory.BLUETOOTH_SPEAKER
        deviceClass == BtClass.HEADPHONES || deviceClass == BtClass.WEARABLE_HEADSET -> DeviceCategory.OVER_EAR_HEADPHONES
        else -> DeviceCategory.OTHER
    }

    fun connectionTypeFor(type: Int): ConnectionType = when {
        AudioTypes.isBluetooth(type) -> ConnectionType.BLUETOOTH
        type in setOf(AudioTypes.USB_DEVICE, AudioTypes.USB_ACCESSORY, AudioTypes.USB_HEADSET) -> ConnectionType.USB
        type in setOf(AudioTypes.WIRED_HEADSET, AudioTypes.WIRED_HEADPHONES, AudioTypes.LINE_ANALOG, AudioTypes.AUX_LINE,
            AudioTypes.DOCK, AudioTypes.DOCK_ANALOG, AudioTypes.LINE_DIGITAL) -> ConnectionType.WIRED
        type in setOf(AudioTypes.HDMI, AudioTypes.HDMI_ARC, AudioTypes.HDMI_EARC) -> ConnectionType.HDMI
        type == AudioTypes.BUILTIN_SPEAKER -> ConnectionType.BUILT_IN
        type == AudioTypes.IP -> ConnectionType.NETWORK
        else -> ConnectionType.OTHER
    }

    /** Stable id: Bluetooth by MAC, everything else by kind (Android's numeric device ids change between connections). */
    fun deviceIdFor(ownerId: String, type: Int, name: String, address: String): String {
        val key = when {
            address.isNotBlank() && AudioTypes.isBluetooth(type) -> "bt-" + address.lowercase().replace(":", "")
            address.isNotBlank() && type == -1 -> "bt-" + address.lowercase().replace(":", "")
            type == AudioTypes.BUILTIN_SPEAKER -> "builtin-speaker"
            else -> "t$type-" + idChars.replace(name.trim().lowercase(), "_").take(48).ifEmpty { "device" }
        }
        val id = "$ownerId/$key"
        return if (id.length <= 160) id else "$ownerId/h-" + sha256(key).take(32)
    }

    private fun sha256(s: String) = MessageDigest.getInstance("SHA-256").digest(s.toByteArray()).joinToString("") { "%02x".format(java.util.Locale.ROOT, it) }

    /**
     * Builds the phone's inventory: every user-facing output Android reports (connected), plus bonded Bluetooth audio
     * devices that are not currently an output (disconnected). Capabilities are claimed only for what this app can
     * actually read or do today:
     * - volume_control / mute_control: only on the output media is routed to, and only when that route is known;
     * - battery_status: never — Android has no public API for Bluetooth headset battery;
     * - connection_control: never — apps cannot connect A2DP devices through a public API;
     * - cross_device_routing / synchronized_rendering: not until network audio (Phase 7/8) exists on the phone.
     */
    fun buildInventory(
        ownerId: String,
        outputs: List<LocalOutput>,
        bonded: List<BondedDevice>,
        volume: MediaVolume?,
        now: Long,
    ): List<DeviceRecord> {
        val visible = outputs.filter { AudioTypes.isUserFacing(it.type) }
        // A headset shows up twice (A2DP for music, SCO for calls). Keep the music route; show SCO only if alone.
        val a2dpAddresses = visible.filter { it.type != AudioTypes.BLUETOOTH_SCO && it.address.isNotBlank() }.map { it.address.lowercase() }.toSet()
        val deduped = visible.filter { !(it.type == AudioTypes.BLUETOOTH_SCO && it.address.lowercase() in a2dpAddresses) }
            .distinctBy { deviceIdFor(ownerId, it.type, it.productName, it.address) }

        val bondedByAddress = bonded.associateBy { it.address.lowercase() }
        val records = deduped.map { o ->
            val bond = bondedByAddress[o.address.lowercase()]
            val name = o.productName.ifBlank { bond?.name ?: "" }.ifBlank { "Audio output" }.take(128)
            val routed = volume != null && volume.routedType != null && volume.routedType == o.type &&
                (volume.routedAddress.isNullOrBlank() || volume.routedAddress.equals(o.address, ignoreCase = true))
            val caps = buildList {
                if (routed) { add(Capability.VOLUME_CONTROL); add(Capability.MUTE_CONTROL) }
                add(Capability.AUDIO_OUTPUT)
            }
            val sco = o.type == AudioTypes.BLUETOOTH_SCO
            DeviceRecord(
                deviceId = deviceIdFor(ownerId, o.type, name, o.address),
                ownerId = ownerId,
                platform = Platform.ANDROID,
                displayName = name,
                manufacturer = null,
                model = null,
                category = categoryFor(o.type, name, bond?.deviceClass),
                connectionType = connectionTypeFor(o.type),
                connectionStatus = ConnectionStatus.CONNECTED,
                batteryLevel = null,
                volume = if (routed) volume!!.percent.coerceIn(0, 100) else null,
                muted = if (routed) volume!!.muted else null,
                capabilities = caps,
                lastUpdated = now,
                compatibility = if (sco) CompatibilityStatus.LIMITED else CompatibilityStatus.SUPPORTED,
                compatibilityNote = if (sco) "Call mode: low audio quality." else null,
            )
        }
        val connectedAddresses = deduped.map { it.address.lowercase() }.filter { it.isNotBlank() }.toSet()
        val offline = bonded.filter { BtClass.isAudio(it.deviceClass) && it.address.lowercase() !in connectedAddresses }.map { b ->
            val name = b.name.ifBlank { "Bluetooth audio device" }.take(128)
            DeviceRecord(
                deviceId = deviceIdFor(ownerId, -1, name, b.address),
                ownerId = ownerId,
                platform = Platform.ANDROID,
                displayName = name,
                manufacturer = null,
                model = null,
                category = categoryFor(-1, name, b.deviceClass),
                connectionType = ConnectionType.BLUETOOTH,
                connectionStatus = ConnectionStatus.DISCONNECTED,
                batteryLevel = null,
                volume = null,
                muted = null,
                capabilities = listOf(Capability.AUDIO_OUTPUT),
                lastUpdated = now,
                compatibility = CompatibilityStatus.SUPPORTED,
                compatibilityNote = null,
            )
        }
        return (records + offline).distinctBy { it.deviceId }
    }
}
