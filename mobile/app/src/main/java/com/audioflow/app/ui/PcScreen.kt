package com.audioflow.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.PowerSettingsNew
import androidx.compose.material.icons.outlined.Speaker
import androidx.compose.material.icons.automirrored.outlined.VolumeOff
import androidx.compose.material.icons.automirrored.outlined.VolumeUp
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.audioflow.app.sync.SyncState
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.GroupOutput
import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.MediaState

/**
 * The PC remote: the same controls as AudioFlow's window on the PC. Everything shown is what the PC
 * last reported; a control shows a spinner until the PC answers, and a refusal is shown as the PC worded it.
 */
@Composable
fun PcScreen(state: AppState, goSync: () -> Unit) {
    val st = state.sync
    val pcName = (st as? SyncState.Connected)?.pcName ?: "your PC"
    var askShutdown by remember { mutableStateOf(false) }
    Page("PC", "Control AudioFlow on $pcName from here") {
        if (st !is SyncState.Connected) {
            item {
                AfCard(Modifier.fillMaxWidth()) {
                    Column {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            IconTile(Icons.Outlined.Computer)
                            Spacer(Modifier.width(14.dp))
                            Column(Modifier.weight(1f)) {
                                Text(if (state.pcClosing) "AudioFlow was closed on the PC" else "Not connected to a PC", style = MaterialTheme.typography.titleMedium)
                                Text("Connect on the Sync tab. The PC and this phone must be on the same Wi-Fi, with AudioFlow open on the PC.",
                                    style = MaterialTheme.typography.bodySmall)
                            }
                        }
                        Button(onClick = goSync, modifier = Modifier.padding(top = 10.dp)) { Text("Open Sync") }
                    }
                }
            }
            return@Page
        }
        state.pcMessage?.let { msg ->
            item {
                AfCard(Modifier.fillMaxWidth()) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(msg, style = MaterialTheme.typography.bodyMedium, color = AfColors.Bad, modifier = Modifier.weight(1f))
                        TextButton(onClick = { state.clearPcMessage() }) { Text("OK") }
                    }
                }
            }
        }
        val app = state.pcRemote.app
        if (app == null) {
            item {
                Text("Waiting for $pcName… If this stays, update AudioFlow on the PC (older versions can't be controlled from the phone).",
                    style = MaterialTheme.typography.bodySmall)
            }
            return@Page
        }

        // ── what's playing on the PC ──
        val sessions = state.pcRemote.sessions.sortedByDescending { it.state == MediaState.PLAYING }
        item { Text("Playing on $pcName", style = MaterialTheme.typography.titleMedium) }
        if (sessions.isEmpty()) item { Text("No app is playing on the PC right now.", style = MaterialTheme.typography.bodySmall) }
        items(sessions.take(4), key = { "pcm-" + it.sessionId }) { PcSessionCard(it, state) }

        // ── AudioFlow group ──
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    val playingCount = app.outputs.count { it.playing || (it.isMain && it.enabled && app.playing) }
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text(if (app.playing) "Playing on $playingCount of ${app.outputs.size} devices" else "Stopped",
                                style = MaterialTheme.typography.titleMedium)
                            Text(if (app.playing) "Sound plays on every device that's switched on, at the same time."
                                 else "Start to play the PC's sound on every device that's switched on.", style = MaterialTheme.typography.bodySmall)
                        }
                        Busy(state, "playback")
                    }
                    Button(
                        onClick = { state.pcCommand("playback", if (app.playing) CommandAction.PLAYBACK_STOP else CommandAction.PLAYBACK_START) },
                        enabled = "playback" !in state.pcPending,
                        modifier = Modifier.fillMaxWidth().padding(top = 10.dp),
                    ) {
                        Icon(if (app.playing) Icons.Filled.Pause else Icons.Filled.PlayArrow, contentDescription = null)
                        Spacer(Modifier.width(6.dp))
                        Text(if (app.playing) "Stop playing everywhere" else "Play everywhere")
                    }
                    Spacer(Modifier.height(14.dp))
                    Text("Master volume", style = MaterialTheme.typography.labelLarge)
                    VolumeRow(app.masterVolume, app.masterMuted, "master", state,
                        mute = { state.pcCommand("master", CommandAction.SET_MASTER_MUTE, muted = !app.masterMuted) },
                        set = { state.pcCommand("master", CommandAction.SET_MASTER_VOLUME, level = it) })
                    Text("Same as the PC's keyboard volume keys. Mute = everything goes quiet.", style = MaterialTheme.typography.bodySmall)
                }
            }
        }

        item { Text("Devices", style = MaterialTheme.typography.titleMedium, modifier = Modifier.padding(top = 4.dp)) }
        if (app.outputs.isEmpty()) item { Text("No devices are added in AudioFlow on the PC yet. Add them on the PC.", style = MaterialTheme.typography.bodySmall) }
        items(app.outputs, key = { "pco-" + it.deviceId }) { PcOutputCard(it, app.playing, state) }

        // ── shut down ──
        item {
            OutlinedButton(onClick = { askShutdown = true }, modifier = Modifier.fillMaxWidth().padding(top = 6.dp),
                colors = ButtonDefaults.outlinedButtonColors(contentColor = AfColors.Bad)) {
                Icon(Icons.Outlined.PowerSettingsNew, contentDescription = null)
                Spacer(Modifier.width(6.dp))
                Text("Shut down AudioFlow on the PC")
            }
        }
    }
    if (askShutdown) {
        val bt = (state.sync as? SyncState.Connected)?.pcInventory?.devices?.count {
            it.connectionType == com.audioflow.protocol.ConnectionType.BLUETOOTH &&
                it.connectionStatus == com.audioflow.protocol.ConnectionStatus.CONNECTED
        } ?: 0
        AlertDialog(
            onDismissRequest = { askShutdown = false },
            title = { Text("Shut down AudioFlow on $pcName?") },
            text = { Text("Sound stops on all devices. You can open AudioFlow on the PC again any time.") },
            confirmButton = {
                Column(horizontalAlignment = Alignment.End) {
                    if (bt > 0) TextButton(onClick = { askShutdown = false; state.pcCommand("shutdown", CommandAction.APP_SHUTDOWN, disconnectBluetooth = true) }) {
                        Text("Shut down + disconnect $bt Bluetooth device" + if (bt == 1) "" else "s")
                    }
                    TextButton(onClick = { askShutdown = false; state.pcCommand("shutdown", CommandAction.APP_SHUTDOWN, disconnectBluetooth = false) }) {
                        Text("Shut down, keep connected")
                    }
                    TextButton(onClick = { askShutdown = false }) { Text("Cancel") }
                }
            },
        )
    }
}

@Composable
private fun Busy(state: AppState, what: String) {
    if (what in state.pcPending) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
}

@Composable
private fun VolumeRow(level: Int, muted: Boolean, what: String, state: AppState, mute: () -> Unit, set: (Int) -> Unit) {
    var v by remember(level) { mutableFloatStateOf(level.toFloat()) }
    Row(verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = mute, enabled = what !in state.pcPending) {
            Icon(if (muted) Icons.AutoMirrored.Outlined.VolumeOff else Icons.AutoMirrored.Outlined.VolumeUp,
                contentDescription = if (muted) "Unmute" else "Mute", tint = if (muted) AfColors.Bad else AfColors.Accent)
        }
        Slider(value = v, onValueChange = { v = it }, onValueChangeFinished = { set(v.toInt()) },
            valueRange = 0f..100f, modifier = Modifier.weight(1f))
        Text(if (muted) "Muted" else "${v.toInt()}%", style = MaterialTheme.typography.bodySmall,
            modifier = Modifier.width(52.dp).padding(start = 8.dp))
    }
}

@Composable
private fun PcOutputCard(o: GroupOutput, groupPlaying: Boolean, state: AppState) {
    val key = "out-" + o.deviceId
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconTile(Icons.Outlined.Speaker)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(o.name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f, fill = false))
                        if (o.isMain) {
                            Spacer(Modifier.width(6.dp))
                            Text("Main", style = MaterialTheme.typography.labelSmall, color = AfColors.Accent, fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.clip(RoundedCornerShape(6.dp)).background(AfColors.AccentSoft).padding(horizontal = 6.dp, vertical = 2.dp))
                        }
                    }
                    val (dot, text) = when {
                        !o.enabled -> AfColors.Idle to "Off"
                        o.muted -> AfColors.Warn to "On · muted"
                        o.playing -> AfColors.Good to "Playing"
                        o.isMain && groupPlaying -> AfColors.Good to "Playing (Windows plays here directly)"
                        groupPlaying -> AfColors.Warn to "On · not playing yet"
                        else -> AfColors.Idle to "On · press Play everywhere"
                    }
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 2.dp)) {
                        Dot(dot); Spacer(Modifier.width(6.dp)); Text(text, style = MaterialTheme.typography.bodySmall)
                    }
                }
                Busy(state, key)
                Switch(checked = o.enabled, enabled = key !in state.pcPending,
                    onCheckedChange = { state.pcCommand(key, CommandAction.SET_ENABLED, deviceId = o.deviceId, enabled = it) })
            }
            if (o.volume != null) VolumeRow(o.volume!!, o.muted, key, state,
                mute = { state.pcCommand(key, CommandAction.SET_MUTE, deviceId = o.deviceId, muted = !o.muted) },
                set = { state.pcCommand(key, CommandAction.SET_VOLUME, deviceId = o.deviceId, level = it) })
            if (o.isMain) Text("Its volume is the master volume.", style = MaterialTheme.typography.bodySmall)
        }
    }
}

@Composable
private fun PcSessionCard(s: MediaSession, state: AppState) {
    val key = "media-" + s.sessionId
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Text("${s.appName} · ${stateLabel(s.state)}", style = MaterialTheme.typography.bodySmall)
            Text(s.title.ifBlank { "Unknown title" }, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            if (s.artist.isNotBlank()) Text(s.artist, style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
                val busy = key in state.pcPending
                IconButton(onClick = { state.pcCommand(key, CommandAction.MEDIA_PREVIOUS, sessionId = s.sessionId) }, enabled = s.canPrevious && !busy) {
                    Icon(Icons.Filled.SkipPrevious, contentDescription = "Previous")
                }
                val playing = s.state == MediaState.PLAYING
                FilledIconButton(
                    onClick = { state.pcCommand(key, if (playing) CommandAction.MEDIA_PAUSE else CommandAction.MEDIA_PLAY, sessionId = s.sessionId) },
                    enabled = (if (playing) s.canPause else s.canPlay) && !busy, modifier = Modifier.size(56.dp),
                ) {
                    if (busy) CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp, color = AfColors.Card)
                    else Icon(if (playing) Icons.Filled.Pause else Icons.Filled.PlayArrow, contentDescription = if (playing) "Pause" else "Play")
                }
                IconButton(onClick = { state.pcCommand(key, CommandAction.MEDIA_NEXT, sessionId = s.sessionId) }, enabled = s.canNext && !busy) {
                    Icon(Icons.Filled.SkipNext, contentDescription = "Next")
                }
            }
        }
    }
}
