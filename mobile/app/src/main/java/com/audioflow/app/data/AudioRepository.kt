package com.audioflow.app.data

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothManager
import android.content.Context
import android.content.pm.PackageManager
import android.media.AudioAttributes
import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import androidx.core.content.ContextCompat
import com.audioflow.app.model.BondedDevice
import com.audioflow.app.model.DeviceMapping
import com.audioflow.app.model.LocalOutput
import com.audioflow.app.model.MediaVolume
import com.audioflow.protocol.DeviceRecord

/** Reads the phone's real audio outputs. Nothing here is simulated: an empty list means Android reported none. */
class AudioRepository(private val context: Context, private val ownerId: String) {
    private val audio = context.getSystemService(AudioManager::class.java)
    private val bt = context.getSystemService(BluetoothManager::class.java)?.adapter

    fun hasBluetoothPermission(): Boolean =
        Build.VERSION.SDK_INT < 31 ||
            ContextCompat.checkSelfPermission(context, Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED

    val bluetoothAvailable: Boolean get() = bt != null
    val bluetoothOn: Boolean get() = try { bt?.isEnabled == true } catch (_: SecurityException) { false }

    fun outputs(): List<LocalOutput> = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).map { d ->
        LocalOutput(
            type = d.type,
            productName = d.productName?.toString().orEmpty(),
            address = if (Build.VERSION.SDK_INT >= 28) d.address.orEmpty() else "",
        )
    }

    @SuppressLint("MissingPermission") // checked by hasBluetoothPermission()
    fun bonded(): List<BondedDevice> {
        if (!hasBluetoothPermission()) return emptyList()
        return try {
            bt?.bondedDevices.orEmpty().map { BondedDevice(it.address, it.name.orEmpty(), it.bluetoothClass?.deviceClass ?: 0) }
        } catch (_: SecurityException) { emptyList() }
    }

    /** Media volume and, on Android 13+, which output it belongs to. Below 13 the route is unknown, so no device claims it. */
    fun mediaVolume(): MediaVolume {
        val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC).coerceAtLeast(1)
        val pct = Math.round(audio.getStreamVolume(AudioManager.STREAM_MUSIC) * 100f / max)
        var type: Int? = null
        var address: String? = null
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                val attrs = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).build()
                audio.getAudioDevicesForAttributes(attrs).firstOrNull()?.let { type = it.type; address = it.address }
            } catch (_: Exception) { /* route stays unknown */ }
        }
        return MediaVolume(pct, audio.isStreamMute(AudioManager.STREAM_MUSIC), type, address)
    }

    fun inventory(now: Long = System.currentTimeMillis()): List<DeviceRecord> =
        DeviceMapping.buildInventory(ownerId, outputs(), bonded(), mediaVolume(), now)

    /** Sets media volume, then reads it back: the returned value is what Android actually applied. */
    fun setMediaVolume(percent: Int): Int {
        val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, Math.round(percent.coerceIn(0, 100) * max / 100f), 0)
        return mediaVolume().percent
    }

    fun setMediaMuted(muted: Boolean): Boolean {
        audio.adjustStreamVolume(AudioManager.STREAM_MUSIC, if (muted) AudioManager.ADJUST_MUTE else AudioManager.ADJUST_UNMUTE, 0)
        return mediaVolume().muted
    }

    private var callback: AudioDeviceCallback? = null

    fun watch(onChange: () -> Unit) {
        unwatch()
        callback = object : AudioDeviceCallback() {
            override fun onAudioDevicesAdded(added: Array<out AudioDeviceInfo>?) = onChange()
            override fun onAudioDevicesRemoved(removed: Array<out AudioDeviceInfo>?) = onChange()
        }.also { audio.registerAudioDeviceCallback(it, Handler(Looper.getMainLooper())) }
    }

    fun unwatch() { callback?.let { audio.unregisterAudioDeviceCallback(it) }; callback = null }
}
