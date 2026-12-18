package com.audioflow.app.data

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.MediaMetadata
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import androidx.core.app.NotificationManagerCompat
import com.audioflow.app.model.LocalSession
import com.audioflow.app.model.MediaMapping
import com.audioflow.protocol.MediaSession

/**
 * Media sessions of other apps. Android only allows this after the user turns on Notification access for AudioFlow;
 * until then [hasAccess] is false and no sessions are shown (nothing is guessed).
 */
class MediaRepository(private val context: Context) {
    private val manager = context.getSystemService(MediaSessionManager::class.java)
    private val listener = ComponentName(context, MediaListenerService::class.java)
    private val main = Handler(Looper.getMainLooper())

    fun hasAccess(): Boolean = NotificationManagerCompat.getEnabledListenerPackages(context).contains(context.packageName)

    fun accessSettingsIntent(): Intent = Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

    private fun controllers(): List<MediaController> =
        if (!hasAccess()) emptyList() else try { manager.getActiveSessions(listener) } catch (_: SecurityException) { emptyList() }

    fun sessions(): List<MediaSession> = controllers().map { MediaMapping.toSession(read(it)) }.distinctBy { it.sessionId }

    private fun read(c: MediaController): LocalSession {
        val md = c.metadata
        val st = c.playbackState
        return LocalSession(
            packageName = c.packageName,
            appLabel = label(c.packageName),
            title = md?.getString(MediaMetadata.METADATA_KEY_TITLE),
            artist = md?.getString(MediaMetadata.METADATA_KEY_ARTIST),
            album = md?.getString(MediaMetadata.METADATA_KEY_ALBUM),
            state = st?.state,
            positionMs = st?.position,
            durationMs = md?.getLong(MediaMetadata.METADATA_KEY_DURATION),
            actions = st?.actions ?: 0L,
        )
    }

    private fun label(pkg: String): String = try {
        val pm = context.packageManager
        pm.getApplicationLabel(pm.getApplicationInfo(pkg, 0)).toString()
    } catch (_: PackageManager.NameNotFoundException) { pkg }

    enum class Action { PLAY, PAUSE, NEXT, PREVIOUS }

    /** Sends the request; the UI shows the app's reported state afterwards, never an assumed one. */
    fun send(sessionId: String, action: Action): Boolean {
        val c = controllers().firstOrNull { MediaMapping.sessionIdFor(it.packageName) == sessionId } ?: return false
        val t = c.transportControls
        when (action) {
            Action.PLAY -> t.play(); Action.PAUSE -> t.pause(); Action.NEXT -> t.skipToNext(); Action.PREVIOUS -> t.skipToPrevious()
        }
        return true
    }

    private val callbacks = mutableMapOf<MediaController, MediaController.Callback>()
    private var sessionsListener: MediaSessionManager.OnActiveSessionsChangedListener? = null

    fun watch(onChange: () -> Unit) {
        unwatch()
        if (!hasAccess()) return
        fun attach(list: List<MediaController>?) {
            callbacks.forEach { (c, cb) -> c.unregisterCallback(cb) }; callbacks.clear()
            list.orEmpty().forEach { c ->
                val cb = object : MediaController.Callback() {
                    override fun onPlaybackStateChanged(state: android.media.session.PlaybackState?) = onChange()
                    override fun onMetadataChanged(metadata: MediaMetadata?) = onChange()
                    override fun onSessionDestroyed() = onChange()
                }
                c.registerCallback(cb, main); callbacks[c] = cb
            }
            onChange()
        }
        try {
            val l = MediaSessionManager.OnActiveSessionsChangedListener { attach(it) }
            manager.addOnActiveSessionsChangedListener(l, listener, main)
            sessionsListener = l
            attach(manager.getActiveSessions(listener))
        } catch (_: SecurityException) { /* access was revoked */ }
    }

    fun unwatch() {
        sessionsListener?.let { manager.removeOnActiveSessionsChangedListener(it) }; sessionsListener = null
        callbacks.forEach { (c, cb) -> c.unregisterCallback(cb) }; callbacks.clear()
    }
}
