package com.audioflow.app.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioDeviceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioTrack
import android.os.Build
import androidx.annotation.RequiresApi

/**
 * Plays a copy of the captured phone sound on the phone's own loudspeaker while Android keeps playing the
 * original on the Bluetooth (or wired) device, so both are heard. Android allows one Bluetooth media device,
 * but an app may route its own track to the built-in speaker; this uses that. The copy is delayed
 * ([delayMs]) because Bluetooth reaches the ear later than the speaker. Its own sound is marked
 * "don't capture", so it never feeds back into the capture.
 *
 * [state] is what Android actually did (read back from the track's route), never assumed.
 */
@RequiresApi(Build.VERSION_CODES.Q)
class SpeakerCopy(context: Context, private val rate: Int, private val channels: Int) {
    enum class State { Playing, NotNeeded, NoSpeaker, Refused }

    private val am = context.getSystemService(AudioManager::class.java)
    /** Debug builds only, for emulator tests: `adb shell setprop debug.audioflow.forcecopy 1`. Never true in release. */
    private val debugForce = (context.applicationInfo.flags and android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE) != 0 &&
        runCatching { Class.forName("android.os.SystemProperties").getMethod("get", String::class.java).invoke(null, "debug.audioflow.forcecopy") == "1" }.getOrDefault(false)
    private var track: AudioTrack? = null
    private val queue = ArrayDeque<ShortArray>()
    var state = State.NotNeeded; private set
    var mediaGoesTo: String = ""; private set

    private fun speaker(): AudioDeviceInfo? =
        am.getDevices(AudioManager.GET_DEVICES_OUTPUTS).firstOrNull { it.type == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER }

    /** Where Android sends media now. Null = the phone's speaker (a copy there would only echo). */
    fun externalOutput(): AudioDeviceInfo? {
        if (debugForce) return speaker() // test builds only: act as if media were on another device
        if (Build.VERSION.SDK_INT >= 33) {
            val attrs = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).build()
            val d = am.getAudioDevicesForAttributes(attrs).firstOrNull() ?: return null
            return if (d.type == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER || d.type == AudioDeviceInfo.TYPE_BUILTIN_EARPIECE) null else d
        }
        // Android 10–12: no public "current route"; media follows the newest headset/Bluetooth output.
        return am.getDevices(AudioManager.GET_DEVICES_OUTPUTS).firstOrNull {
            it.type in setOf(AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
                AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_USB_DEVICE, 26 /* BLE_HEADSET */, 27 /* BLE_SPEAKER */)
        }
    }

    /** Checks the route (about once a second) and opens or closes the speaker track to match. */
    fun update() {
        val ext = externalOutput()
        mediaGoesTo = ext?.productName?.toString()?.ifBlank { null } ?: if (ext == null) "" else "the connected device"
        if (ext == null) { close(); state = State.NotNeeded; return }
        val spk = speaker() ?: run { close(); state = State.NoSpeaker; return }
        val t = track ?: open(spk) ?: run { state = State.Refused; return }
        // Android decides the route; report what it did.
        val routed = t.routedDevice
        state = if (routed == null || routed.type == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER) State.Playing else State.Refused
    }

    private fun open(spk: AudioDeviceInfo): AudioTrack? = runCatching {
        val mask = if (channels == 2) AudioFormat.CHANNEL_OUT_STEREO else AudioFormat.CHANNEL_OUT_MONO
        val min = AudioTrack.getMinBufferSize(rate, mask, AudioFormat.ENCODING_PCM_16BIT)
        AudioTrack.Builder()
            .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                .setAllowedCapturePolicy(AudioAttributes.ALLOW_CAPTURE_BY_NONE).build())
            .setAudioFormat(AudioFormat.Builder().setSampleRate(rate).setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(mask).build())
            .setBufferSizeInBytes(maxOf(min, rate * channels * 2 / 25)) // ~40 ms: enough for 10 ms chunks
            .setTransferMode(AudioTrack.MODE_STREAM)
            .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY) // otherwise Android adds ~180 ms (deep buffer)
            .build().also {
                it.setPreferredDevice(spk)
                it.play()
                track = it
            }
    }.getOrNull()

    /** One captured chunk ([n] samples). [delayMs] lines the speaker up with the Bluetooth device; [level] 0–100. */
    fun push(pcm: ShortArray, n: Int, delayMs: Int, level: Int) {
        val t = track ?: return
        if (state != State.Playing) return
        val chunk = ShortArray(n)
        val g = (level.coerceIn(0, 100) / 100f).let { it * it } // same feel as the PC sliders
        for (i in 0 until n) chunk[i] = (pcm[i] * g).toInt().coerceIn(-32768, 32767).toShort()
        queue.addLast(chunk)
        val chunkMs = (n / channels) * 1000 / rate
        val keep = if (chunkMs > 0) delayMs / chunkMs else 0
        while (queue.size > keep + 1) queue.removeFirst() // delay made shorter: drop the excess
        if (queue.size > keep) {
            val out = queue.removeFirst()
            t.write(out, 0, out.size, AudioTrack.WRITE_NON_BLOCKING) // never stall the capture
        }
    }

    fun close() {
        queue.clear()
        track?.let { runCatching { it.pause(); it.flush() }; it.release() }
        track = null
    }
}
