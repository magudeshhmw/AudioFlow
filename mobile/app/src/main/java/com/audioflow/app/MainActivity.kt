package com.audioflow.app

import android.Manifest
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import com.audioflow.app.ui.Actions
import com.audioflow.app.ui.AppState
import com.audioflow.app.ui.AudioFlowApp
import com.audioflow.app.ui.AudioFlowTheme

class MainActivity : ComponentActivity() {
    private lateinit var state: AppState

    private val askBluetooth = registerForActivityResult(ActivityResultContracts.RequestPermission()) { state.refresh() }

    // "Play phone sound on PC": microphone-style permission (needed for capture), then Android's own capture prompt.
    private val askCapturePermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) askCapture() else {
            if (Build.VERSION.SDK_INT >= 29) { com.audioflow.app.audio.PhoneAudioService.toPc = false; com.audioflow.app.audio.PhoneAudioService.toSpeaker = false }
            val m = "Allow “Microphone/Record audio” for AudioFlow — Android needs it to copy the phone's sound."
            state.phoneAudioMessage(m); state.speakerMessage(m)
        }
    }
    private val captureConsent = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        if (r.resultCode == RESULT_OK && r.data != null && Build.VERSION.SDK_INT >= 29) {
            val i = Intent(this, com.audioflow.app.audio.PhoneAudioService::class.java)
                .putExtra(com.audioflow.app.audio.PhoneAudioService.EXTRA_RESULT, r.resultCode)
                .putExtra(com.audioflow.app.audio.PhoneAudioService.EXTRA_DATA, r.data)
            startForegroundService(i)
        } else {
            if (Build.VERSION.SDK_INT >= 29 && !com.audioflow.app.audio.PhoneAudioService.running) {
                com.audioflow.app.audio.PhoneAudioService.toPc = false; com.audioflow.app.audio.PhoneAudioService.toSpeaker = false
            }
            state.phoneAudioMessage("Cancelled — nothing is being sent."); state.speakerMessage("Cancelled.")
        }
    }
    /** Turns on one use of the captured sound; asks Android only if the capture isn't already running. */
    private fun beginCapture(toPc: Boolean) {
        if (Build.VERSION.SDK_INT < 29) {
            val m = "This needs Android 10 or newer."
            if (toPc) state.phoneAudioMessage(m) else state.speakerMessage(m); return
        }
        val s = com.audioflow.app.audio.PhoneAudioService
        if (toPc) s.toPc = true else s.toSpeaker = true
        s.speakerDelayMs = state.speakerDelay; s.speakerLevel = state.speakerLevel
        when {
            s.running -> s.onChange?.invoke()
            checkSelfPermission(Manifest.permission.RECORD_AUDIO) == android.content.pm.PackageManager.PERMISSION_GRANTED -> askCapture()
            else -> askCapturePermission.launch(Manifest.permission.RECORD_AUDIO)
        }
    }

    private fun askCapture() {
        val mpm = getSystemService(android.media.projection.MediaProjectionManager::class.java)
        // Android 14+: ask for the whole screen directly. "Share one app" would capture only that app's sound.
        captureConsent.launch(
            if (Build.VERSION.SDK_INT >= 34) mpm.createScreenCaptureIntent(android.media.projection.MediaProjectionConfig.createConfigForDefaultDisplay())
            else mpm.createScreenCaptureIntent())
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        state = AppState(applicationContext)
        val actions = Actions(
            askBluetooth = { if (Build.VERSION.SDK_INT >= 31) askBluetooth.launch(Manifest.permission.BLUETOOTH_CONNECT) else state.refresh() },
            openMediaAccess = { startActivity(state.media.accessSettingsIntent()) },
            openBluetoothSettings = {
                runCatching { startActivity(android.content.Intent(android.provider.Settings.ACTION_BLUETOOTH_SETTINGS)) }
                    .onFailure { startActivity(android.content.Intent(android.provider.Settings.ACTION_SETTINGS)) }
            },
            startPhoneAudio = { beginCapture(toPc = true) },
            stopPhoneAudio = { if (Build.VERSION.SDK_INT >= 29) { com.audioflow.app.audio.PhoneAudioService.toPc = false; com.audioflow.app.audio.PhoneAudioService.stopIfUnused(this) } },
            startSpeakerCopy = { beginCapture(toPc = false) },
            stopSpeakerCopy = { if (Build.VERSION.SDK_INT >= 29) { com.audioflow.app.audio.PhoneAudioService.toSpeaker = false; com.audioflow.app.audio.PhoneAudioService.stopIfUnused(this) } },
            openAppSettings = {
                startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            },
        )
        setContent { AudioFlowTheme { AudioFlowApp(state, actions) } }
    }

    // Permissions and Notification access can change in Settings while we're away: re-read everything on return.
    override fun onStart() { super.onStart(); state.start() }
    override fun onStop() { state.stop(); super.onStop() }
}
