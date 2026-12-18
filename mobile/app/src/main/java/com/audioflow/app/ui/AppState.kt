package com.audioflow.app.ui

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.audioflow.app.data.AudioRepository
import com.audioflow.app.data.MediaRepository
import com.audioflow.app.data.NodeIdentity
import com.audioflow.app.model.MediaVolume
import com.audioflow.app.sync.AndroidIdentityKey
import com.audioflow.app.sync.PairingStore
import com.audioflow.app.sync.PhoneControls
import com.audioflow.app.sync.SyncController
import com.audioflow.app.sync.SyncState
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.MediaSession

/** Screen state. Every value comes from Android at the time of the last refresh; nothing is assumed. */
class AppState(context: Context) {
    val identity = NodeIdentity(context)
    val audio = AudioRepository(context, identity.nodeId)
    val media = MediaRepository(context)

    var devices by mutableStateOf(emptyList<DeviceRecord>()); private set
    var volume by mutableStateOf<MediaVolume?>(null); private set
    var sessions by mutableStateOf(emptyList<MediaSession>()); private set
    var hasMediaAccess by mutableStateOf(false); private set
    var hasBluetoothPermission by mutableStateOf(false); private set
    var bluetoothOn by mutableStateOf(false); private set
    var lastRefresh by mutableStateOf(0L); private set
    var phoneName by mutableStateOf(identity.displayName); private set

    private val controls = object : PhoneControls {
        override fun devices() = audio.inventory()
        override fun setMediaVolume(percent: Int) = audio.setMediaVolume(percent)
        override fun setMediaMuted(muted: Boolean) = audio.setMediaMuted(muted)
        override fun sessions() = media.sessions()
        override fun media(sessionId: String, action: CommandAction) = media.send(sessionId, when (action) {
            CommandAction.MEDIA_PLAY -> MediaRepository.Action.PLAY
            CommandAction.MEDIA_PAUSE -> MediaRepository.Action.PAUSE
            CommandAction.MEDIA_NEXT -> MediaRepository.Action.NEXT
            else -> MediaRepository.Action.PREVIOUS
        })
    }

    var sync by mutableStateOf<SyncState>(SyncState.NotPaired); private set
    val syncController = SyncController(
        key = { AndroidIdentityKey.loadOrCreate() }, nodeId = identity.nodeId, phoneName = { identity.displayName },
        appVersion = com.audioflow.app.BuildConfigInfo.VERSION, store = PairingStore(context), controls = controls,
        onState = { sync = it },
        onRemote = { pcRemote = it; if (it.app != null) pcClosing = false },
    ).also { sync = it.initialState() }

    // ───── PC remote (the PC tab) ─────
    var pcRemote by mutableStateOf(com.audioflow.app.sync.PcRemote()); private set
    /** The last answer from the PC that needs the user's attention (refused / failed / no answer). */
    var pcMessage by mutableStateOf<String?>(null); private set
    /** Commands waiting for the PC's answer, by what they change (so that control shows a spinner). */
    var pcPending by mutableStateOf(emptySet<String>()); private set
    var pcClosing by mutableStateOf(false); private set

    fun pcCommand(
        what: String, action: CommandAction, deviceId: String? = null, sessionId: String? = null,
        level: Int? = null, muted: Boolean? = null, enabled: Boolean? = null, disconnectBluetooth: Boolean? = null,
    ) {
        pcPending = pcPending + what
        pcMessage = null
        val target = when {
            deviceId != null -> com.audioflow.protocol.CommandTarget.device(deviceId)
            sessionId != null -> com.audioflow.protocol.CommandTarget.session(sessionId)
            else -> com.audioflow.protocol.CommandTarget.NONE
        }
        syncController.command(action, target, level, muted, enabled, null, disconnectBluetooth) { ack ->
            pcPending = pcPending - what
            when {
                ack == null -> pcMessage = "The PC didn't answer. Check that AudioFlow is still open on the PC."
                ack.status == com.audioflow.protocol.AckStatus.REJECTED || ack.status == com.audioflow.protocol.AckStatus.FAILED ->
                    pcMessage = ack.message ?: if (ack.reasonCode == com.audioflow.protocol.ReasonCode.UNSUPPORTED_ACTION)
                        "The PC's AudioFlow is older and can't do that. Update AudioFlow on the PC." else "The PC couldn't do that."
                action == CommandAction.APP_SHUTDOWN -> { pcClosing = true; pcMessage = ack.message ?: "AudioFlow is closing on the PC." }
            }
        }
    }
    fun clearPcMessage() { pcMessage = null }

    // ───── pull down to refresh ─────
    var refreshing by mutableStateOf(false); private set
    /** Re-reads everything on the phone and asks the PC to send its state again. Ends when the PC answers (max 3 s). */
    fun refreshAll() {
        refreshing = true
        refresh()
        if (syncController.isConnected) {
            syncController.command(CommandAction.REFRESH_INVENTORY) { refreshing = false }
            mainHandler.postDelayed({ refreshing = false }, 3_000)
        } else mainHandler.postDelayed({ refreshing = false }, 400)
    }

    // ───── Find my PC ─────
    var foundPcs by mutableStateOf<List<com.audioflow.app.sync.FoundPc>?>(null); private set
    var finding by mutableStateOf(false); private set
    fun findPcs() { finding = true; foundPcs = null; syncController.findPcs { foundPcs = it; finding = false } }

    // ───── Play phone sound on PC ─────
    var phoneAudioOn by mutableStateOf(false); private set
    var phoneAudioStatus by mutableStateOf(""); private set
    fun phoneAudioMessage(text: String) { phoneAudioStatus = text }

    // ───── Also play on the phone's speaker ─────
    var speakerOn by mutableStateOf(false); private set
    var speakerState by mutableStateOf<String?>(null); private set   // null = off
    var speakerGood by mutableStateOf(false); private set
    var speakerMessage by mutableStateOf(""); private set
    var speakerDelay by mutableStateOf(150); private set
    var speakerLevel by mutableStateOf(100); private set
    fun speakerMessage(text: String) { speakerMessage = text }
    fun changeSpeakerDelay(ms: Int) { speakerDelay = ms.coerceIn(0, 500); if (android.os.Build.VERSION.SDK_INT >= 29) com.audioflow.app.audio.PhoneAudioService.speakerDelayMs = speakerDelay }
    fun changeSpeakerLevel(v: Int) { speakerLevel = v.coerceIn(0, 100); if (android.os.Build.VERSION.SDK_INT >= 29) com.audioflow.app.audio.PhoneAudioService.speakerLevel = speakerLevel }
    private val mainHandler = android.os.Handler(android.os.Looper.getMainLooper())
    init {
        if (android.os.Build.VERSION.SDK_INT >= 29) com.audioflow.app.audio.PhoneAudioService.onChange = {
            mainHandler.post {
                val s = com.audioflow.app.audio.PhoneAudioService
                phoneAudioOn = s.running && s.toPc
                speakerOn = s.running && s.toSpeaker
                val st = if (speakerOn) s.speakerState else null
                speakerGood = st == com.audioflow.app.audio.SpeakerCopy.State.Playing
                speakerState = when (st) {
                    null -> null
                    com.audioflow.app.audio.SpeakerCopy.State.Playing -> "Playing on the phone speaker and on ${s.mediaGoesTo}"
                    com.audioflow.app.audio.SpeakerCopy.State.NotNeeded -> "Waiting: media is on the phone speaker now. Connect a Bluetooth device and the copy starts by itself."
                    com.audioflow.app.audio.SpeakerCopy.State.NoSpeaker -> "This phone reports no loudspeaker."
                    com.audioflow.app.audio.SpeakerCopy.State.Refused -> "Android didn't allow the phone speaker while ${s.mediaGoesTo} is connected (this phone's rule)."
                }
                if (s.running || s.status == "Stopped") phoneAudioStatus = s.status + if (s.running && s.packetsDropped > 0) " · ${s.packetsDropped} packets dropped (weak Wi-Fi)" else ""
            }
        }
    }

    fun refresh() {
        hasBluetoothPermission = audio.hasBluetoothPermission()
        bluetoothOn = audio.bluetoothOn
        volume = audio.mediaVolume()
        devices = audio.inventory()
        hasMediaAccess = media.hasAccess()
        sessions = media.sessions()
        lastRefresh = System.currentTimeMillis()
    }

    fun start() {
        refresh()
        audio.watch { refresh(); syncController.devicesChanged() }
        media.watch { sessions = media.sessions() }
    }

    fun stop() { audio.unwatch(); media.unwatch() }

    fun setVolume(percent: Int) { audio.setMediaVolume(percent); refresh() }
    fun setMuted(muted: Boolean) { audio.setMediaMuted(muted); refresh() }
    fun mediaAction(id: String, a: MediaRepository.Action) { media.send(id, a) }
    fun rename(name: String) { if (name.isNotBlank()) { identity.displayName = name; phoneName = identity.displayName } }

    val connectedCount get() = devices.count { it.connectionStatus == com.audioflow.protocol.ConnectionStatus.CONNECTED }
}
