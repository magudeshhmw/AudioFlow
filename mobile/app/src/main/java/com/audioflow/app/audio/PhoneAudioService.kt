package com.audioflow.app.audio

import android.annotation.SuppressLint
import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioRecord
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.IBinder
import androidx.annotation.RequiresApi
import com.audioflow.app.MainActivity
import com.audioflow.app.R
import com.audioflow.app.sync.SyncController

/**
 * "Play phone sound on PC": captures what apps play on the phone (Android 10+ playback capture, which the
 * user allows in the system prompt each time) and sends it to the paired PC over the encrypted session.
 * The PC plays it, and AudioFlow on the PC copies it to every speaker. Apps that forbid capture (some
 * streaming apps do) are not captured: Android gives silence for them.
 */
@RequiresApi(Build.VERSION_CODES.Q)
class PhoneAudioService : Service() {
    companion object {
        const val EXTRA_RESULT = "result"
        const val EXTRA_DATA = "data"
        private const val CHANNEL = "audioflow_phone_audio"
        const val RATE = 48_000
        const val CHANNELS = 2
        @Volatile var running = false; private set
        @Volatile var status = ""; private set
        @Volatile var packetsSent = 0L; private set
        @Volatile var packetsDropped = 0L; private set
        var onChange: (() -> Unit)? = null

        // What the captured sound is used for; either can be switched while running.
        @Volatile var toPc = false
        @Volatile var toSpeaker = false
        @Volatile var speakerDelayMs = 150
        @Volatile var speakerLevel = 100
        @Volatile var speakerState = SpeakerCopy.State.NotNeeded; private set
        @Volatile var mediaGoesTo = ""; private set

        fun stop(context: Context) { context.stopService(Intent(context, PhoneAudioService::class.java)) }
        /** Turn one use off; the capture stops when nothing uses it any more. */
        fun stopIfUnused(context: Context) { if (!toPc && !toSpeaker) stop(context) else onChange?.invoke() }
    }

    private var projection: MediaProjection? = null
    private var record: AudioRecord? = null
    private var thread: Thread? = null
    @Volatile private var stopping = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val result = intent?.getIntExtra(EXTRA_RESULT, Activity.RESULT_CANCELED) ?: Activity.RESULT_CANCELED
        @Suppress("DEPRECATION") val data: Intent? = intent?.getParcelableExtra(EXTRA_DATA)
        if (result != Activity.RESULT_OK || data == null) { stopSelf(); return START_NOT_STICKY }
        // Android 14+: the foreground service must be running before the projection is created.
        val n = notification()
        startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        val mpm = getSystemService(MediaProjectionManager::class.java)
        val p = mpm.getMediaProjection(result, data) ?: run { set(false, "Android didn't allow capturing."); stopSelf(); return START_NOT_STICKY }
        projection = p
        p.registerCallback(object : MediaProjection.Callback() { override fun onStop() { stopSelf() } }, null)
        start(p)
        return START_NOT_STICKY
    }

    @SuppressLint("MissingPermission") // RECORD_AUDIO is requested before this service starts
    private fun start(p: MediaProjection) {
        val config = AudioPlaybackCaptureConfiguration.Builder(p)
            .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
            .addMatchingUsage(AudioAttributes.USAGE_GAME)
            .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
            .build()
        val fmt = AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(RATE)
            .setChannelMask(AudioFormat.CHANNEL_IN_STEREO).build()
        val minBuf = AudioRecord.getMinBufferSize(RATE, AudioFormat.CHANNEL_IN_STEREO, AudioFormat.ENCODING_PCM_16BIT)
        val r = try {
            AudioRecord.Builder().setAudioFormat(fmt).setBufferSizeInBytes(maxOf(minBuf, RATE * CHANNELS * 2 / 5))
                .setAudioPlaybackCaptureConfig(config).build()
        } catch (e: Exception) { set(false, "Couldn't start capturing: ${e.message}"); stopSelf(); return }
        record = r
        r.startRecording()
        packetsSent = 0; packetsDropped = 0
        set(true, "Starting…")
        val copy = SpeakerCopy(this, RATE, CHANNELS)
        thread = Thread({
            val frames = RATE / 100 // 10 ms packets
            val pcm = ShortArray(frames * CHANNELS)
            var seq = 0
            var lastUi = 0L
            while (!stopping) {
                var got = 0
                while (got < pcm.size && !stopping) {
                    val n = r.read(pcm, got, pcm.size - got)
                    if (n <= 0) break
                    got += n
                }
                if (got <= 0) continue
                val c = SyncController.current
                if (toPc) {
                    val packet = AudioPacket.build(seq++, RATE, CHANNELS, pcm, got)
                    if (c != null && c.sendAudio(packet)) packetsSent++ else packetsDropped++
                }
                if (toSpeaker) copy.push(pcm, got, speakerDelayMs, speakerLevel)
                val now = System.currentTimeMillis()
                if (now - lastUi > 1000) {
                    lastUi = now
                    if (toSpeaker) copy.update() else copy.close()
                    speakerState = if (toSpeaker) copy.state else SpeakerCopy.State.NotNeeded
                    mediaGoesTo = copy.mediaGoesTo
                    status = when {
                        !toPc -> ""
                        c?.isConnected == true -> "Sending your phone's sound to the PC"
                        else -> "Not connected to the PC — connect on the Sync tab"
                    }
                    onChange?.invoke()
                }
            }
            copy.close()
        }, "audioflow-capture").apply { priority = Thread.MAX_PRIORITY; start() }
    }

    private fun set(on: Boolean, text: String) { running = on; status = text; onChange?.invoke() }

    private fun notification(): Notification {
        val nm = getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CHANNEL, "Playing on PC", NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        return Notification.Builder(this, CHANNEL).setContentTitle("AudioFlow").setContentText("Sharing your phone's sound (PC / phone speaker)")
            .setSmallIcon(R.drawable.ic_launcher_foreground).setContentIntent(open).setOngoing(true).build()
    }

    override fun onDestroy() {
        stopping = true
        runCatching { thread?.join(500) }
        runCatching { record?.stop() }; record?.release(); record = null
        runCatching { projection?.stop() }; projection = null
        toPc = false; toSpeaker = false; speakerState = SpeakerCopy.State.NotNeeded
        set(false, "Stopped")
        super.onDestroy()
    }
}
