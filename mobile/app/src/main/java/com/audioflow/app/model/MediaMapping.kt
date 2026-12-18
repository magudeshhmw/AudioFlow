package com.audioflow.app.model

import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.MediaState

/** Raw facts from one android.media.session.MediaController. No Android types (JVM-testable). */
data class LocalSession(
    val packageName: String,
    val appLabel: String,
    val title: String?,
    val artist: String?,
    val album: String?,
    /** android.media.session.PlaybackState.STATE_*, or null when the app reports no state. */
    val state: Int?,
    val positionMs: Long?,
    val durationMs: Long?,
    /** PlaybackState.getActions() bit mask. */
    val actions: Long,
)

object MediaMapping {
    // android.media.session.PlaybackState constants
    const val STATE_STOPPED = 1; const val STATE_PAUSED = 2; const val STATE_PLAYING = 3
    const val STATE_FAST_FORWARDING = 4; const val STATE_REWINDING = 5; const val STATE_BUFFERING = 6
    const val STATE_CONNECTING = 8; const val STATE_SKIPPING_TO_PREVIOUS = 9; const val STATE_SKIPPING_TO_NEXT = 10
    const val ACTION_STOP = 1L; const val ACTION_PAUSE = 2L; const val ACTION_PLAY = 4L
    const val ACTION_SKIP_TO_PREVIOUS = 16L; const val ACTION_SKIP_TO_NEXT = 32L; const val ACTION_SEEK_TO = 256L
    const val ACTION_PLAY_PAUSE = 512L

    private val idChars = Regex("[^A-Za-z0-9._:-]")

    fun sessionIdFor(packageName: String) = "ms-" + idChars.replace(packageName, "_").take(150)

    fun stateFor(state: Int?): MediaState = when (state) {
        STATE_PLAYING, STATE_FAST_FORWARDING, STATE_REWINDING -> MediaState.PLAYING
        STATE_PAUSED -> MediaState.PAUSED
        STATE_STOPPED -> MediaState.STOPPED
        STATE_BUFFERING, STATE_CONNECTING, STATE_SKIPPING_TO_NEXT, STATE_SKIPPING_TO_PREVIOUS -> MediaState.CHANGING
        else -> MediaState.UNKNOWN
    }

    /** Buttons are offered only for what the app says it supports. */
    fun toSession(s: LocalSession): MediaSession {
        fun has(a: Long) = s.actions and a != 0L
        val duration = s.durationMs?.takeIf { it > 0 }
        return MediaSession(
            sessionId = sessionIdFor(s.packageName),
            appName = s.appLabel.ifBlank { s.packageName }.take(128).ifEmpty { "App" },
            title = (s.title ?: "").take(512),
            artist = (s.artist ?: "").take(512),
            album = (s.album ?: "").take(512),
            state = stateFor(s.state),
            positionMs = s.positionMs?.takeIf { it >= 0 },
            durationMs = duration,
            canPlay = has(ACTION_PLAY) || has(ACTION_PLAY_PAUSE),
            canPause = has(ACTION_PAUSE) || has(ACTION_PLAY_PAUSE),
            canNext = has(ACTION_SKIP_TO_NEXT),
            canPrevious = has(ACTION_SKIP_TO_PREVIOUS),
            canSeek = has(ACTION_SEEK_TO) && duration != null,
        )
    }
}
