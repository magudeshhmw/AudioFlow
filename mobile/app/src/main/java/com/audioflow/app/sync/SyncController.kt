package com.audioflow.app.sync

import android.os.Handler
import android.os.Looper
import com.audioflow.protocol.Ack
import com.audioflow.protocol.AppGroupState
import com.audioflow.protocol.Command
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.CommandTarget
import com.audioflow.protocol.Event
import com.audioflow.protocol.EventKind
import com.audioflow.protocol.MediaSession
import com.audioflow.protocol.ErrorBody
import com.audioflow.protocol.Feature
import com.audioflow.protocol.Heartbeat
import com.audioflow.protocol.Hello
import com.audioflow.protocol.Inventory
import com.audioflow.protocol.Platform
import com.audioflow.protocol.ProtocolCodec
import com.audioflow.sync.IdentityKey
import com.audioflow.sync.PairingFailedException
import com.audioflow.sync.SyncClient
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Connection state shown on the Sync screen. Every state is what actually happened, never assumed. */
sealed interface SyncState {
    data object NotPaired : SyncState
    data class Pairing(val step: String) : SyncState
    /** Both screens must show [code]; the user answers with [answer]. */
    data class ConfirmCode(val code: String, val answer: (Boolean) -> Unit) : SyncState
    data class Connecting(val pcName: String) : SyncState
    data class Connected(val pcName: String, val pcInventory: Inventory?) : SyncState
    data class Offline(val pcName: String, val reason: String) : SyncState
    data class Failed(val reason: String) : SyncState
}

/** What the PC's AudioFlow is doing, as the PC last reported it (null app = the PC hasn't said yet / older PC). */
data class PcRemote(val app: AppGroupState? = null, val sessions: List<MediaSession> = emptyList())

class SyncController(
    private val key: () -> IdentityKey,
    private val nodeId: String,
    private val phoneName: () -> String,
    private val appVersion: String,
    private val store: PairingStore,
    private val controls: PhoneControls,
    private val onState: (SyncState) -> Unit,
    private val onRemote: (PcRemote) -> Unit = {},
) {
    private var remote = PcRemote()
    private val mediaById = LinkedHashMap<String, MediaSession>()
    private val pending = java.util.concurrent.ConcurrentHashMap<String, (Ack?) -> Unit>()
    private val nextId = java.util.concurrent.atomic.AtomicLong(System.currentTimeMillis() % 1_000_000)

    /**
     * Sends a remote-control command to the PC. [done] runs on the main thread with the PC's answer
     * (completed / accepted / rejected / failed), or null when there was no answer within 8 s or no connection.
     */
    fun command(action: CommandAction, target: CommandTarget = CommandTarget.NONE, level: Int? = null, muted: Boolean? = null,
                enabled: Boolean? = null, positionMs: Long? = null, disconnectBluetooth: Boolean? = null, done: (Ack?) -> Unit = {}) {
        val c = client
        if (!isConnected || c == null) { done(null); return }
        val id = "ph-" + nextId.incrementAndGet()
        pending[id] = done
        sender.execute {
            val ok = runCatching {
                synchronized(this) { c.send(Command(id, action, target, level, muted, positionMs, enabled, disconnectBluetooth)) }
            }.isSuccess
            if (!ok) pending.remove(id)?.let { cb -> main.post { cb(null) } }
        }
        main.postDelayed({ pending.remove(id)?.invoke(null) }, 8_000)
    }

    private fun publishRemote(r: PcRemote) { remote = r; main.post { onRemote(r) } }

    private val io = Executors.newSingleThreadExecutor { Thread(it, "audioflow-sync").apply { isDaemon = true } }
    private val sender = Executors.newSingleThreadExecutor { Thread(it, "audioflow-sync-send").apply { isDaemon = true } }
    private val main = Handler(Looper.getMainLooper())
    private val commands = PhoneCommands(controls)
    @Volatile private var client: SyncClient? = null
    @Volatile private var running = false
    private var revision = 0L

    private fun post(s: SyncState) = main.post { onState(s) }

    init { current = this }
    companion object {
        /** The app's controller, for the phone-audio service (one per process). */
        @Volatile var current: SyncController? = null; private set
    }

    @Volatile private var authenticated = false
    val isConnected get() = authenticated && client != null

    /** Sends one audio packet if connected (any thread). False = not connected or Wi-Fi backed up (dropped). */
    fun sendAudio(packet: ByteArray): Boolean = if (isConnected) client?.sendAudio(packet) == true else false

    /** Finds AudioFlow PCs on this Wi-Fi, then reports them on the main thread. */
    fun findPcs(done: (List<FoundPc>) -> Unit) {
        Thread({
            val r = runCatching { PcFinder.find() }.getOrDefault(emptyList())
            main.post { done(r) }
        }, "audioflow-find").start()
    }

    fun initialState(): SyncState = store.load()?.let { SyncState.Offline(it.pc.name, "Not connected") } ?: SyncState.NotPaired

    fun pair(host: String, port: Int) { stopInternal(); io.execute { pairNow(host, port) } }

    private fun pairNow(host: String, port: Int) {
        post(SyncState.Pairing("Connecting to $host…"))
        val c = SyncClient(key(), nodeId, phoneName())
        try {
            val pin = c.pair(host, port, { code ->
                val f = CompletableFuture<Boolean>()
                post(SyncState.ConfirmCode(code) { f.complete(it) })
                f.get(120, TimeUnit.SECONDS)
            })
            c.close()
            store.save(PairingStore.Saved(pin, host, port))
            runSession()
        } catch (e: PairingFailedException) {
            c.close(); post(SyncState.Failed(reasonText(e.reason)))
        } catch (e: Exception) {
            c.close(); post(SyncState.Failed("Couldn't reach the PC at $host:$port. Check that AudioFlow is open on the PC and both are on the same Wi-Fi."))
        }
    }

    fun connect() { stopInternal(); io.execute { runSession() } }

    /** Runs on [io] until the connection ends. */
    private fun runSession() {
        val saved = store.load() ?: run { post(SyncState.NotPaired); return }
        post(SyncState.Connecting(saved.pc.name))
        val c = SyncClient(key(), nodeId, phoneName())
        client = c; running = true
        try {
            c.authenticate(saved.host, saved.port, saved.pc)
            authenticated = true
            c.send(Hello(phoneName(), Platform.ANDROID, appVersion, ProtocolCodec.SUPPORTED_VERSIONS,
                listOf(Feature.MEDIA_CONTROL, Feature.REMOTE_VOLUME)))
            sendInventory()
            post(SyncState.Connected(saved.pc.name, null))
            var lastBeat = System.currentTimeMillis()
            var seq = 0L
            val started = System.currentTimeMillis()
            while (running) {
                if (System.currentTimeMillis() - lastBeat > 10_000) { synchronized(this) { c.send(Heartbeat(++seq, System.currentTimeMillis() - started)) }; lastBeat = System.currentTimeMillis() }
                val e = try { c.receive(5_000) } catch (_: java.io.IOException) { continue } // nothing for 5 s
                    ?: break // the PC closed the connection
                when (val b = e.body) {
                    is Inventory -> post(SyncState.Connected(saved.pc.name, b))
                    is Ack -> pending.remove(b.commandId)?.let { cb -> main.post { cb(b) } }
                    is Event -> when (b.kind) {
                        EventKind.APP_STATE -> b.app?.let { publishRemote(remote.copy(app = it)) }
                        EventKind.MEDIA_SESSION_CHANGED -> b.session?.let { mediaById[it.sessionId] = it; publishRemote(remote.copy(sessions = mediaById.values.toList())) }
                        EventKind.MEDIA_SESSION_REMOVED -> b.sessionId?.let { mediaById.remove(it); publishRemote(remote.copy(sessions = mediaById.values.toList())) }
                        else -> Unit
                    }
                    is Command -> {
                        synchronized(this) { c.send(commands.handle(b)) }
                        if (b.action == CommandAction.REFRESH_INVENTORY || b.action == CommandAction.SET_VOLUME || b.action == CommandAction.SET_MUTE) sendInventory()
                    }
                    is ErrorBody -> post(SyncState.Offline(saved.pc.name, "The PC refused a message: ${b.message ?: b.code.wire}"))
                    else -> Unit
                }
            }
            post(SyncState.Offline(saved.pc.name, "Disconnected"))
        } catch (e: PairingFailedException) {
            post(if (e.reason == "unknown_device") SyncState.Failed("The PC no longer trusts this phone. Pair again.").also { store.clear() }
                 else SyncState.Offline(saved.pc.name, reasonText(e.reason)))
        } catch (e: Exception) {
            val msg = e.message ?: ""
            post(SyncState.Offline(saved.pc.name,
                if (msg.contains("certificate changed")) "This doesn't look like your paired PC (its security key changed). Not connected."
                else "Couldn't reach ${saved.pc.name}. Is AudioFlow open on the PC?"))
        } finally {
            authenticated = false; c.close(); client = null
            mediaById.clear(); publishRemote(PcRemote())
            pending.keys.toList().forEach { id -> pending.remove(id)?.let { cb -> main.post { cb(null) } } }
        }
    }

    /** Call when local devices change; sends a fresh inventory if connected. */
    fun devicesChanged() = sender.execute { if (client != null) runCatching { sendInventory() } }

    @Synchronized private fun sendInventory() { client?.send(Inventory(++revision, true, controls.devices(), emptyList())) }

    private fun stopInternal() { running = false; client?.close(); client = null }

    fun disconnect() { running = false; client?.close() }

    fun forget() { stopInternal(); io.execute { store.clear(); post(SyncState.NotPaired) } }

    private fun reasonText(r: String) = when (r) {
        "pairing_closed" -> "The PC isn't ready to pair. On the PC, open Sync Center and press “Pair a phone”, then try again."
        "user_rejected" -> "Pairing was cancelled."
        "busy" -> "Another phone is pairing with the PC right now."
        "commit_mismatch", "bad_message" -> "Pairing failed: the messages didn't check out. Try again."
        "connection_closed" -> "The PC closed the connection."
        else -> "Pairing failed ($r)."
    }
}

