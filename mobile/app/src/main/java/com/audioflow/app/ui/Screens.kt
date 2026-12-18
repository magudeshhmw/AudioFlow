package com.audioflow.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Bluetooth
import androidx.compose.material.icons.outlined.Computer
import androidx.compose.material.icons.outlined.Headphones
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.MusicNote
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.SettingsInputHdmi
import androidx.compose.material.icons.outlined.Smartphone
import androidx.compose.material.icons.outlined.Speaker
import androidx.compose.material.icons.outlined.Sync
import androidx.compose.material.icons.outlined.Usb
import androidx.compose.material.icons.outlined.VolumeOff
import androidx.compose.material.icons.outlined.VolumeUp
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.audioflow.app.data.MediaRepository
import com.audioflow.app.sync.SyncState
import com.audioflow.protocol.Capability
import com.audioflow.protocol.ConnectionStatus
import com.audioflow.protocol.ConnectionType
import com.audioflow.protocol.DeviceCategory
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.MediaState

enum class Tab(val label: String, val icon: ImageVector) {
    Home("Home", Icons.Outlined.Home), Devices("Devices", Icons.Outlined.Headphones), Pc("PC", Icons.Outlined.Computer), Media("Media", Icons.Outlined.MusicNote),
    Sync("Sync", Icons.Outlined.Sync), Settings("Settings", Icons.Outlined.Settings),
}

class Actions(
    val askBluetooth: () -> Unit,
    val openMediaAccess: () -> Unit,
    val openAppSettings: () -> Unit,
    val openBluetoothSettings: () -> Unit = {},
    val startPhoneAudio: () -> Unit = {},
    val stopPhoneAudio: () -> Unit = {},
    val startSpeakerCopy: () -> Unit = {},
    val stopSpeakerCopy: () -> Unit = {},
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AudioFlowApp(state: AppState, actions: Actions) {
    var tab by remember { mutableStateOf(Tab.Home) }
    var showAbout by remember { mutableStateOf(false) }
    Scaffold(
        containerColor = AfColors.Page,
        bottomBar = {
            NavigationBar(containerColor = AfColors.Card) {
                Tab.entries.forEach { t ->
                    NavigationBarItem(
                        selected = tab == t, onClick = { tab = t; showAbout = false },
                        icon = { Icon(t.icon, contentDescription = null) }, label = { Text(t.label) },
                        colors = NavigationBarItemDefaults.colors(selectedIconColor = AfColors.Accent, selectedTextColor = AfColors.Accent,
                            indicatorColor = AfColors.AccentSoft),
                    )
                }
            }
        },
    ) { pad ->
        androidx.compose.material3.pulltorefresh.PullToRefreshBox(
            isRefreshing = state.refreshing, onRefresh = { state.refreshAll() },
            modifier = Modifier.padding(pad).fillMaxSize(),
        ) {
            when {
                showAbout -> AboutScreen { showAbout = false }
                tab == Tab.Home -> HomeScreen(state, actions) { tab = it }
                tab == Tab.Devices -> DevicesScreen(state, actions) { tab = Tab.Sync }
                tab == Tab.Pc -> PcScreen(state) { tab = Tab.Sync }
                tab == Tab.Media -> MediaScreen(state, actions)
                tab == Tab.Sync -> SyncScreen(state, actions)
                tab == Tab.Settings -> SettingsScreen(state, actions) { showAbout = true }
            }
        }
    }
}

@Composable
internal fun Page(title: String, subtitle: String, content: androidx.compose.foundation.lazy.LazyListScope.() -> Unit) {
    LazyColumn(contentPadding = PaddingValues(20.dp), verticalArrangement = Arrangement.spacedBy(14.dp), modifier = Modifier.fillMaxSize()) {
        item {
            Column(Modifier.padding(bottom = 4.dp)) {
                Text(title, style = MaterialTheme.typography.headlineMedium)
                Text(subtitle, style = MaterialTheme.typography.bodySmall)
            }
        }
        content()
    }
}

@Composable
internal fun IconTile(icon: ImageVector, tint: Color = AfColors.Accent, bg: Color = AfColors.AccentSoft, size: Int = 44) {
    Box(Modifier.size(size.dp).clip(RoundedCornerShape(14.dp)).background(bg), contentAlignment = Alignment.Center) {
        Icon(icon, contentDescription = null, tint = tint)
    }
}

@Composable
internal fun Dot(color: Color) = Box(Modifier.size(8.dp).clip(CircleShape).background(color))

// ───────────── Home ─────────────

@Composable
fun HomeScreen(state: AppState, actions: Actions, go: (Tab) -> Unit) {
    Page("AudioFlow", "Your sound. Every device. One control.") {
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("This phone", style = MaterialTheme.typography.titleMedium)
                    Spacer(Modifier.height(6.dp))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Dot(if (state.connectedCount > 0) AfColors.Good else AfColors.Idle)
                        Spacer(Modifier.width(8.dp))
                        Text("${state.connectedCount} audio output${if (state.connectedCount == 1) "" else "s"} available now", style = MaterialTheme.typography.bodyMedium)
                    }
                    Spacer(Modifier.height(12.dp))
                    Button(onClick = { go(Tab.Devices) }) { Text("See devices") }
                }
            }
        }
        item {
            val s = state.sessions.firstOrNull { it.state == MediaState.PLAYING } ?: state.sessions.firstOrNull()
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("Now playing", style = MaterialTheme.typography.titleMedium)
                    Spacer(Modifier.height(6.dp))
                    when {
                        !state.hasMediaAccess -> {
                            Text("To show and control music from other apps, allow Notification access.", style = MaterialTheme.typography.bodySmall)
                            TextButton(onClick = actions.openMediaAccess) { Text("Allow access") }
                        }
                        s == null -> Text("Nothing is playing in a media app.", style = MaterialTheme.typography.bodySmall)
                        else -> {
                            Text(s.title.ifBlank { "Unknown title" }, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text("${s.appName} · ${stateLabel(s.state)}", style = MaterialTheme.typography.bodySmall)
                            TextButton(onClick = { go(Tab.Media) }) { Text("Open Media") }
                        }
                    }
                }
            }
        }
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconTile(Icons.Outlined.Sync)
                    Spacer(Modifier.width(14.dp))
                    Column(Modifier.weight(1f)) {
                        Text(syncTitle(state.sync), style = MaterialTheme.typography.titleMedium)
                        Text(syncDetail(state.sync), style = MaterialTheme.typography.bodySmall)
                    }
                    TextButton(onClick = { go(Tab.Sync) }) { Text("Open") }
                }
            }
        }
    }
}

// ───────────── Devices ─────────────

fun iconFor(d: DeviceRecord): ImageVector = when {
    d.category == DeviceCategory.BUILT_IN_SPEAKER -> Icons.Outlined.Smartphone
    d.category in setOf(DeviceCategory.BLUETOOTH_SPEAKER, DeviceCategory.SMART_SPEAKER, DeviceCategory.SOUNDBAR, DeviceCategory.USB_SPEAKER) -> Icons.Outlined.Speaker
    d.connectionType == ConnectionType.HDMI -> Icons.Outlined.SettingsInputHdmi
    d.connectionType == ConnectionType.USB -> Icons.Outlined.Usb
    d.category == DeviceCategory.OTHER && d.connectionType == ConnectionType.BLUETOOTH -> Icons.Outlined.Bluetooth
    else -> Icons.Outlined.Headphones
}

fun categoryLabel(c: DeviceCategory) = when (c) {
    DeviceCategory.OVER_EAR_HEADPHONES -> "Headphones"; DeviceCategory.ON_EAR_HEADPHONES -> "On-ear headphones"
    DeviceCategory.TWS_EARBUDS -> "Earbuds"; DeviceCategory.BLUETOOTH_SPEAKER -> "Bluetooth speaker"
    DeviceCategory.SMART_SPEAKER -> "Smart speaker"; DeviceCategory.SOUNDBAR -> "Soundbar"
    DeviceCategory.WIRED_HEADPHONES -> "Wired headphones"; DeviceCategory.USB_HEADSET -> "USB headset"
    DeviceCategory.USB_SPEAKER -> "USB audio"; DeviceCategory.HDMI_AUDIO -> "HDMI audio"
    DeviceCategory.BUILT_IN_SPEAKER -> "Phone speaker"; DeviceCategory.OTHER -> "Audio device"
}

@Composable
fun DevicesScreen(state: AppState, actions: Actions, goSync: () -> Unit) {
    Page("Devices", "Speakers and headphones this phone can play to") {
        item {
            Button(onClick = actions.openBluetoothSettings, modifier = Modifier.fillMaxWidth()) {
                Icon(Icons.Outlined.Add, contentDescription = null)
                Spacer(Modifier.width(6.dp))
                Text("Add a device")
            }
            Text("Opens Android's Bluetooth settings: pair the new speaker or headphones there, then come back. It appears here by itself.",
                style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 4.dp))
        }
        if (!state.hasBluetoothPermission) item {
            AfCard(Modifier.fillMaxWidth()) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconTile(Icons.Outlined.Bluetooth)
                    Spacer(Modifier.width(14.dp))
                    Column(Modifier.weight(1f)) {
                        Text("See your paired Bluetooth devices", style = MaterialTheme.typography.titleMedium)
                        Text("Allow Nearby devices so AudioFlow can list headphones and speakers that are paired but switched off.", style = MaterialTheme.typography.bodySmall)
                        TextButton(onClick = actions.askBluetooth) { Text("Allow") }
                    }
                }
            }
        }
        val (on, off) = state.devices.partition { it.connectionStatus == ConnectionStatus.CONNECTED }
        item { SpeakerCopyCard(state, actions) }
        val playingHere = on.firstOrNull { it.has(Capability.VOLUME_CONTROL) }
        val silentBt = on.filter { it.connectionType == ConnectionType.BLUETOOTH && it != playingHere }
        if (playingHere != null && silentBt.isNotEmpty()) item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("Sound plays only on ${playingHere.displayName}", style = MaterialTheme.typography.titleMedium, color = AfColors.Warn)
                    Text("${silentBt.size} more Bluetooth device" + (if (silentBt.size == 1) " is" else "s are") +
                        " connected but silent. Android sends media sound to one device at a time; apps can't change that.",
                        style = MaterialTheme.typography.bodySmall)
                    Text("To hear all of them together, connect them to your PC and use Sync → “Play phone sound on PC”.",
                        style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 4.dp))
                    TextButton(onClick = goSync) { Text("Open Sync") }
                }
            }
        }
        if (state.devices.isEmpty()) item { Text("Android reported no audio outputs.", style = MaterialTheme.typography.bodySmall) }
        if (on.isNotEmpty()) item { Text("On now", style = MaterialTheme.typography.titleMedium) }
        items(on, key = { it.deviceId }) { DeviceCard(it, state) }
        if (off.isNotEmpty()) item { Text("Paired · not connected", style = MaterialTheme.typography.titleMedium, modifier = Modifier.padding(top = 8.dp)) }
        items(off, key = { it.deviceId }) { DeviceCard(it, state) }
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("Playing on several devices at once", style = MaterialTheme.typography.titleMedium)
                    Text("Android sends media sound to one Bluetooth device at a time; the newest one wins. No app can change that " +
                        "(some Samsung phones have “Dual audio” in Bluetooth settings for two devices).",
                        style = MaterialTheme.typography.bodySmall)
                    Text("To play your phone on all your speakers together: connect them to the PC, then on Sync press “Play phone sound on PC”. " +
                        "The PC plays it on every device at the same time.", style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 6.dp))
                    TextButton(onClick = goSync) { Text("Open Sync") }
                }
            }
        }
        item {
            Text("Android doesn't let apps read headphone battery or connect Bluetooth devices, so those controls are not shown. Connect a device in Android's Bluetooth settings.",
                style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 6.dp))
        }
    }
}

@Composable
private fun DeviceCard(d: DeviceRecord, state: AppState) {
    val connected = d.connectionStatus == ConnectionStatus.CONNECTED
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconTile(iconFor(d))
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text(d.displayName, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(categoryLabel(d.category) + " · " + typeLabel(d.connectionType), style = MaterialTheme.typography.bodySmall)
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
                        Dot(if (connected) AfColors.Good else AfColors.Warn)
                        Spacer(Modifier.width(6.dp))
                        Text(
                            when {
                                connected && d.has(Capability.VOLUME_CONTROL) -> "Connected · media sound plays here"
                                connected && d.connectionType == ConnectionType.BLUETOOTH -> "Connected · silent (Android plays media on one device only)"
                                connected -> "Connected"
                                else -> "Not connected"
                            }, style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    d.compatibilityNote?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = AfColors.Warn) }
                }
            }
            if (d.has(Capability.VOLUME_CONTROL) && d.volume != null) {
                var v by remember(d.volume) { mutableFloatStateOf(d.volume!!.toFloat()) }
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 10.dp)) {
                    IconButton(onClick = { state.setMuted(d.muted != true) }) {
                        Icon(if (d.muted == true) Icons.Outlined.VolumeOff else Icons.Outlined.VolumeUp,
                            contentDescription = if (d.muted == true) "Unmute" else "Mute", tint = AfColors.Accent)
                    }
                    Slider(value = v, onValueChange = { v = it }, onValueChangeFinished = { state.setVolume(v.toInt()) },
                        valueRange = 0f..100f, modifier = Modifier.weight(1f))
                    Text("${d.volume}%", style = MaterialTheme.typography.bodySmall, modifier = Modifier.width(44.dp).padding(start = 8.dp))
                }
            }
        }
    }
}

fun typeLabel(t: ConnectionType) = when (t) {
    ConnectionType.BLUETOOTH -> "Bluetooth"; ConnectionType.USB -> "USB"; ConnectionType.WIRED -> "Wired"; ConnectionType.HDMI -> "HDMI"
    ConnectionType.BUILT_IN -> "Built in"; ConnectionType.NETWORK -> "Network"; ConnectionType.OTHER -> "Other"
}

// ───────────── Media ─────────────

fun stateLabel(s: MediaState) = when (s) {
    MediaState.PLAYING -> "Playing"; MediaState.PAUSED -> "Paused"; MediaState.STOPPED -> "Stopped"
    MediaState.CHANGING -> "Loading"; MediaState.UNKNOWN -> "Unknown"
}

@Composable
fun MediaScreen(state: AppState, actions: Actions) {
    Page("Media", "Control what's playing on this phone") {
        if (!state.hasMediaAccess) {
            item {
                AfCard(Modifier.fillMaxWidth()) {
                    Column {
                        Text("Notification access is off", style = MaterialTheme.typography.titleMedium)
                        Text("Android only lets an app see and control other apps' music after you turn on Notification access for it. AudioFlow uses it for music controls only.",
                            style = MaterialTheme.typography.bodySmall)
                        Spacer(Modifier.height(10.dp))
                        Button(onClick = actions.openMediaAccess) { Text("Open Notification access") }
                    }
                }
            }
            return@Page
        }
        if (state.sessions.isEmpty()) item { Text("No media app is playing or paused right now.", style = MaterialTheme.typography.bodySmall) }
        items(state.sessions, key = { it.sessionId }) { SessionCard(it, state) }
        item { Text("Buttons appear only for what the app supports. The state shown is what the app reports back.", style = MaterialTheme.typography.bodySmall) }
    }
}

@Composable
private fun SessionCard(s: MediaSession, state: AppState) {
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Text("${s.appName} · ${stateLabel(s.state)}", style = MaterialTheme.typography.bodySmall)
            Text(s.title.ifBlank { "Unknown title" }, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            if (s.artist.isNotBlank()) Text(s.artist, style = MaterialTheme.typography.bodySmall)
            Row(Modifier.fillMaxWidth().padding(top = 10.dp), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = { state.mediaAction(s.sessionId, MediaRepository.Action.PREVIOUS) }, enabled = s.canPrevious) {
                    Icon(Icons.Filled.SkipPrevious, contentDescription = "Previous")
                }
                val playing = s.state == MediaState.PLAYING
                FilledIconButton(
                    onClick = { state.mediaAction(s.sessionId, if (playing) MediaRepository.Action.PAUSE else MediaRepository.Action.PLAY) },
                    enabled = if (playing) s.canPause else s.canPlay, modifier = Modifier.size(56.dp),
                ) { Icon(if (playing) Icons.Filled.Pause else Icons.Filled.PlayArrow, contentDescription = if (playing) "Pause" else "Play") }
                IconButton(onClick = { state.mediaAction(s.sessionId, MediaRepository.Action.NEXT) }, enabled = s.canNext) {
                    Icon(Icons.Filled.SkipNext, contentDescription = "Next")
                }
            }
        }
    }
}

// ───────────── Sync ─────────────

@Composable
fun SyncScreen(state: AppState, actions: Actions) {
    val st = state.sync
    Page("Sync", "Your phone and your PC, together") {
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        IconTile(Icons.Outlined.Sync)
                        Spacer(Modifier.width(14.dp))
                        Column(Modifier.weight(1f)) {
                            Text(syncTitle(st), style = MaterialTheme.typography.titleMedium)
                            Text(syncDetail(st), style = MaterialTheme.typography.bodySmall)
                        }
                        if (st is SyncState.Pairing || st is SyncState.Connecting)
                            androidx.compose.material3.CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.5.dp)
                    }
                    when (st) {
                        is SyncState.NotPaired, is SyncState.Failed -> FindPc(state)
                        is SyncState.ConfirmCode -> CodeConfirm(st)
                        is SyncState.Offline -> Row(Modifier.padding(top = 10.dp)) {
                            Button(onClick = { state.syncController.connect() }) { Text("Connect") }
                            Spacer(Modifier.width(8.dp))
                            TextButton(onClick = { state.syncController.forget() }) { Text("Forget this PC") }
                        }
                        is SyncState.Connected -> Row(Modifier.padding(top = 10.dp)) {
                            OutlinedButton(onClick = { state.syncController.disconnect() }) { Text("Disconnect") }
                            Spacer(Modifier.width(8.dp))
                            TextButton(onClick = { state.syncController.forget() }) { Text("Forget this PC") }
                        }
                        else -> Unit
                    }
                }
            }
        }
        if (st is SyncState.Connected) item { PhoneAudioCard(state, actions) }
        if (st is SyncState.Connected) {
            val inv = st.pcInventory
            item { Text("Devices on ${st.pcName}", style = MaterialTheme.typography.titleMedium) }
            if (inv == null) item { Text("Waiting for the PC's device list…", style = MaterialTheme.typography.bodySmall) }
            else if (inv.devices.isEmpty()) item { Text("The PC reported no devices.", style = MaterialTheme.typography.bodySmall) }
            else items(inv.devices, key = { "pc-" + it.deviceId }) { d ->
                AfCard(Modifier.fillMaxWidth()) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        IconTile(iconFor(d))
                        Spacer(Modifier.width(14.dp))
                        Column(Modifier.weight(1f)) {
                            Text(d.displayName, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(categoryLabel(d.category) + " · " + typeLabel(d.connectionType), style = MaterialTheme.typography.bodySmall)
                        }
                        Dot(if (d.connectionStatus == ConnectionStatus.CONNECTED) AfColors.Good else AfColors.Warn)
                    }
                }
            }
        }
        item {
            Text("Everything stays on your own Wi-Fi and is encrypted. Pairing needs you to compare a 6-digit code on both screens.",
                style = MaterialTheme.typography.bodySmall)
        }
    }
}

private fun syncTitle(s: SyncState) = when (s) {
    SyncState.NotPaired -> "Not paired with a PC"
    is SyncState.Pairing -> "Pairing…"
    is SyncState.ConfirmCode -> "Check the code"
    is SyncState.Connecting -> "Connecting to ${s.pcName}…"
    is SyncState.Connected -> "Connected to ${s.pcName}"
    is SyncState.Offline -> "${s.pcName} · not connected"
    is SyncState.Failed -> "Not paired"
}

private fun syncDetail(s: SyncState) = when (s) {
    SyncState.NotPaired -> "On the PC: AudioFlow › Sync Center › Pair a phone. Then tap Find my PC here."
    is SyncState.Pairing -> s.step
    is SyncState.ConfirmCode -> "Does your PC show the same 6 digits?"
    is SyncState.Connecting -> "Checking it's really your PC…"
    is SyncState.Connected -> "Your devices are shared with the PC."
    is SyncState.Offline -> s.reason
    is SyncState.Failed -> s.reason
}

@Composable
private fun FindPc(state: AppState) {
    var typing by remember { mutableStateOf(false) }
    Column(Modifier.padding(top = 10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Button(onClick = { state.findPcs() }, enabled = !state.finding) { Text(if (state.finding) "Looking…" else "Find my PC") }
            if (state.finding) {
                Spacer(Modifier.width(10.dp))
                androidx.compose.material3.CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
            }
        }
        val found = state.foundPcs
        if (found != null && found.isEmpty())
            Text("No PC found. Check that AudioFlow is open on the PC, “Pair a phone” is pressed, and both are on the same Wi-Fi. " +
                "If Windows asked about network access, it must be allowed.", style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 8.dp))
        found?.forEach { pc ->
            OutlinedButton(onClick = { state.syncController.pair(pc.host, pc.port) }, modifier = Modifier.fillMaxWidth().padding(top = 8.dp)) {
                Text("Pair with ${pc.name}  (${pc.host})")
            }
        }
        TextButton(onClick = { typing = !typing }, modifier = Modifier.padding(top = 4.dp)) { Text(if (typing) "Hide" else "Type the PC's address instead") }
        if (typing) PairForm(state)
    }
}

@Composable
private fun PhoneAudioCard(state: AppState, actions: Actions) {
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconTile(Icons.Outlined.Speaker)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text("Play phone sound on PC", style = MaterialTheme.typography.titleMedium)
                    Text("Your phone's music plays on every speaker connected to the PC, all at once. It sounds about a quarter-second later than on the phone.",
                        style = MaterialTheme.typography.bodySmall)
                }
            }
            if (state.phoneAudioStatus.isNotEmpty())
                Text(state.phoneAudioStatus, style = MaterialTheme.typography.bodySmall, color = if (state.phoneAudioOn) AfColors.Good else AfColors.Warn,
                    modifier = Modifier.padding(top = 8.dp))
            Row(Modifier.padding(top = 10.dp)) {
                if (state.phoneAudioOn) OutlinedButton(onClick = actions.stopPhoneAudio) { Text("Stop") }
                else Button(onClick = actions.startPhoneAudio) { Text("Start") }
            }
            Text("Android asks for permission each time you start. Some apps (for example some video apps) don't allow their sound to be sent; you'll hear silence for those.",
                style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 8.dp))
        }
    }
}

@Composable
private fun SpeakerCopyCard(state: AppState, actions: Actions) {
    AfCard(Modifier.fillMaxWidth()) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                IconTile(Icons.Outlined.Smartphone)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text("Also play on this phone's speaker", style = MaterialTheme.typography.titleMedium)
                    Text("Bluetooth device + phone speaker together (YouTube, music…). Android allows only one Bluetooth device; the phone speaker can be the second.",
                        style = MaterialTheme.typography.bodySmall)
                }
                androidx.compose.material3.Switch(checked = state.speakerOn,
                    onCheckedChange = { if (it) actions.startSpeakerCopy() else actions.stopSpeakerCopy() })
            }
            val msg = state.speakerState ?: state.speakerMessage
            if (msg.isNotEmpty()) Text(msg, style = MaterialTheme.typography.bodySmall,
                color = if (state.speakerGood) AfColors.Good else AfColors.Warn, modifier = Modifier.padding(top = 8.dp))
            if (state.speakerOn) {
                var d by remember(state.speakerDelay) { mutableFloatStateOf(state.speakerDelay.toFloat()) }
                Text("Speaker delay: ${d.toInt()} ms — raise it if the phone speaker is ahead of the Bluetooth device",
                    style = MaterialTheme.typography.labelMedium, modifier = Modifier.padding(top = 10.dp))
                Slider(value = d, onValueChange = { d = it; state.changeSpeakerDelay(it.toInt()) }, valueRange = 0f..500f, steps = 49)
                var l by remember(state.speakerLevel) { mutableFloatStateOf(state.speakerLevel.toFloat()) }
                Text("Speaker loudness: ${l.toInt()}%", style = MaterialTheme.typography.labelMedium)
                Slider(value = l, onValueChange = { l = it; state.changeSpeakerLevel(it.toInt()) }, valueRange = 0f..100f)
            }
            Text("Android asks permission each time you switch it on. Apps that block capture (some video apps) stay only on the Bluetooth device.",
                style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 6.dp))
        }
    }
}

@Composable
private fun PairForm(state: AppState) {
    var host by remember { mutableStateOf("") }
    var port by remember { mutableStateOf("47820") }
    Column(Modifier.padding(top = 10.dp)) {
        OutlinedTextField(value = host, onValueChange = { host = it.trim().take(64) }, singleLine = true, label = { Text("PC address (e.g. 192.168.1.20)") },
            modifier = Modifier.fillMaxWidth())
        OutlinedTextField(value = port, onValueChange = { port = it.filter(Char::isDigit).take(5) }, singleLine = true, label = { Text("Port") },
            modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
        Button(onClick = { state.syncController.pair(host, port.toIntOrNull() ?: 47820) }, enabled = host.isNotBlank(),
            modifier = Modifier.padding(top = 10.dp)) { Text("Pair with PC") }
    }
}

@Composable
private fun CodeConfirm(s: SyncState.ConfirmCode) {
    var answered by remember(s.code) { mutableStateOf(false) }
    Column(Modifier.padding(top = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Text(s.code.chunked(3).joinToString(" "), style = MaterialTheme.typography.headlineMedium, color = AfColors.Accent,
            modifier = Modifier.fillMaxWidth(), textAlign = androidx.compose.ui.text.style.TextAlign.Center)
        if (answered) Text("Waiting for the PC…", style = MaterialTheme.typography.bodySmall)
        else Row(Modifier.padding(top = 10.dp)) {
            Button(onClick = { answered = true; s.answer(true) }) { Text("Yes, they match") }
            Spacer(Modifier.width(8.dp))
            OutlinedButton(onClick = { answered = true; s.answer(false) }) { Text("No") }
        }
    }
}

// ───────────── Settings / About ─────────────

@Composable
fun SettingsScreen(state: AppState, actions: Actions, openAbout: () -> Unit) {
    var name by remember { mutableStateOf(state.phoneName) }
    Page("Settings", "Permissions and how this phone appears to your PC") {
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("Phone name", style = MaterialTheme.typography.titleMedium)
                    Text("Shown on your PC after pairing.", style = MaterialTheme.typography.bodySmall)
                    OutlinedTextField(value = name, onValueChange = { name = it.take(128) }, singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
                    TextButton(onClick = { state.rename(name) }, enabled = name.isNotBlank() && name != state.phoneName) { Text("Save") }
                }
            }
        }
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Text("Permissions", style = MaterialTheme.typography.titleMedium)
                    PermissionRow("Nearby devices (Bluetooth)", "Lists paired headphones and speakers.", state.hasBluetoothPermission, actions.askBluetooth)
                    PermissionRow("Notification access", "Shows and controls music from other apps.", state.hasMediaAccess, actions.openMediaAccess)
                    TextButton(onClick = actions.openAppSettings) { Text("Open Android app settings") }
                }
            }
        }
        item {
            OutlinedButton(onClick = openAbout, modifier = Modifier.fillMaxWidth()) {
                Icon(Icons.Outlined.Info, contentDescription = null); Spacer(Modifier.width(8.dp)); Text("About AudioFlow")
            }
        }
    }
}

@Composable
private fun PermissionRow(title: String, detail: String, granted: Boolean, ask: () -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Dot(if (granted) AfColors.Good else AfColors.Warn)
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold)
            Text(if (granted) "Allowed · $detail" else "Not allowed · $detail", style = MaterialTheme.typography.bodySmall)
        }
        if (!granted) TextButton(onClick = ask) { Text("Allow") }
    }
}

@Composable
fun AboutScreen(back: () -> Unit) {
    Page("About", "Version, privacy and help") {
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column {
                    Text("AudioFlow for Android", style = MaterialTheme.typography.titleMedium)
                    Text("Version ${com.audioflow.app.BuildConfigInfo.VERSION} · protocol v${com.audioflow.protocol.ProtocolCodec.CURRENT_VERSION}", style = MaterialTheme.typography.bodySmall)
                    Text("Your sound. Every device. One control.", color = AfColors.Accent, modifier = Modifier.padding(top = 6.dp))
                }
            }
        }
        item {
            AfCard(Modifier.fillMaxWidth()) {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text("Privacy", style = MaterialTheme.typography.titleMedium)
                    Text("• No account, no cloud. Nothing leaves this phone today.", style = MaterialTheme.typography.bodySmall)
                    Text("• No microphone recording.", style = MaterialTheme.typography.bodySmall)
                    Text("• Notification access is used for music controls only.", style = MaterialTheme.typography.bodySmall)
                }
            }
        }
        item { TextButton(onClick = back) { Text("Back to Settings") } }
    }
}
