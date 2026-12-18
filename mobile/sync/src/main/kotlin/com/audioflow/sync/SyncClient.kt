package com.audioflow.sync

import com.audioflow.protocol.Envelope
import com.audioflow.protocol.MessageBody
import com.audioflow.protocol.ProtocolCodec
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.put
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/** What the phone remembers about a paired PC. The pin is SHA-256 of the PC's SubjectPublicKeyInfo. */
data class PinnedPc(val nodeId: String, val name: String, val spkiSha256: ByteArray) {
    override fun equals(other: Any?) = other is PinnedPc && other.nodeId == nodeId && other.spkiSha256.contentEquals(spkiSha256)
    override fun hashCode() = nodeId.hashCode()
}

class PairingFailedException(val reason: String) : Exception("Pairing failed: $reason")

/**
 * The phone end of protocol/PAIRING.md. Blocking calls: use from a background thread.
 * The TLS certificate is accepted without a pin only while pairing, where the 6-digit code authenticates it.
 */
class SyncClient(private val key: IdentityKey, private val nodeId: String, private val name: String) : AutoCloseable {
    private var ws: WebSocket? = null
    private val inbox = LinkedBlockingQueue<Any>() // String messages, or Closed
    private object Closed
    @Volatile var serverSpki: ByteArray? = null; private set

    private fun connect(host: String, port: Int, pin: ByteArray?, timeoutMs: Long) {
        val trust = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw CertificateException("server only")
            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                val spki = chain?.firstOrNull()?.publicKey?.encoded ?: throw CertificateException("no certificate")
                if (!PairingCrypto.isP256Spki(spki)) throw CertificateException("not a P-256 key")
                if (pin != null && !java.security.MessageDigest.isEqual(PairingCrypto.sha256(spki), pin))
                    throw CertificateException("certificate changed: this is not the paired PC")
                serverSpki = spki
            }
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        }
        val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), SecureRandom()) }
        val client = OkHttpClient.Builder()
            .sslSocketFactory(ssl.socketFactory, trust)
            .hostnameVerifier { _, _ -> true } // identity is the pinned key, not a host name
            .connectTimeout(timeoutMs, TimeUnit.MILLISECONDS)
            .pingInterval(15, TimeUnit.SECONDS)
            .build()
        val opened = LinkedBlockingQueue<Result<Unit>>()
        ws = client.newWebSocket(Request.Builder().url("https://${hostLiteral(host)}:$port/audioflow").build(), object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { opened.put(Result.success(Unit)) }
            override fun onMessage(webSocket: WebSocket, text: String) { inbox.put(text) }
            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(1000, null); inbox.put(Closed) }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { inbox.put(Closed) }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { opened.put(Result.failure(t)); inbox.put(Closed) }
        })
        opened.poll(timeoutMs, TimeUnit.MILLISECONDS)?.getOrThrow() ?: throw java.io.IOException("connection timed out")
    }

    private fun hostLiteral(h: String) = if (h.contains(':') && !h.startsWith("[")) "[$h]" else h

    private fun send(text: String) { check(ws?.send(text) == true) { "not connected" } }

    /**
     * Sends one binary audio packet (protocol/AUDIO.md) on the authenticated session. Returns false when
     * not connected, or when the send queue is backed up (over [maxQueuedBytes]): the packet is dropped
     * rather than letting delay pile up on a slow Wi-Fi link.
     */
    fun sendAudio(packet: ByteArray, maxQueuedBytes: Long = 96_000): Boolean {
        val w = ws ?: return false
        if (w.queueSize() > maxQueuedBytes) return false
        return w.send(okio.ByteString.of(*packet))
    }

    private fun msg(step: String, vararg fields: Pair<String, String>) =
        buildJsonObject { put("af_pair", 1); put("step", step); fields.forEach { (k, v) -> put(k, v) } }.toString()

    private fun receiveText(timeoutMs: Long): String? = when (val m = inbox.poll(timeoutMs, TimeUnit.MILLISECONDS)) {
        null -> throw java.io.IOException("timed out")
        Closed -> { inbox.put(Closed); null }
        else -> m as String
    }

    private fun expect(step: String, timeoutMs: Long = 30_000): JsonObject {
        val o = receiveText(timeoutMs)?.let { runCatching { ProtocolJson.parse(it) }.getOrNull() }
            ?.takeIf { (it["af_pair"] as? JsonPrimitive)?.intOrNull == 1 }
            ?: throw PairingFailedException("connection_closed")
        val got = (o["step"] as? JsonPrimitive)?.contentOrNull
        if (got == "rejected") throw PairingFailedException((o["reason"] as? JsonPrimitive)?.contentOrNull ?: "rejected")
        if (got != step) throw PairingFailedException("unexpected_$got")
        return o
    }

    private fun JsonObject.str(k: String) = (this[k] as? JsonPrimitive)?.takeIf { it.isString }?.content

    /**
     * Pairs with the PC. [confirm] shows the 6-digit code and returns the user's answer (it may block until they decide).
     * Returns what to store for reconnecting.
     */
    fun pair(host: String, port: Int, confirm: (String) -> Boolean, timeoutMs: Long = 15_000): PinnedPc {
        connect(host, port, null, timeoutMs)
        send(msg("hello", "mode" to "pair", "node_id" to nodeId, "name" to name))
        val nP = PairingCrypto.newNonce()
        send(msg("commit", "commit" to PairingCrypto.hex(PairingCrypto.commit(key.spki, nP))))
        val pc = expect("pc_nonce")
        val nC = PairingCrypto.fromHex(pc.str("nonce"), 32) ?: throw PairingFailedException("bad_message")
        val pcNode = pc.str("node_id")?.takeIf { ProtocolCodec.isValidId(it) } ?: throw PairingFailedException("bad_message")
        val pcName = pc.str("name")?.take(128) ?: "PC"
        send(msg("reveal", "public_key" to Base64.getEncoder().encodeToString(key.spki), "nonce" to PairingCrypto.hex(nP)))

        val code = PairingCrypto.sas(serverSpki!!, key.spki, nC, nP)
        val yes = confirm(code)
        send(if (yes) msg("phone_confirmed") else msg("rejected", "reason" to "user_rejected"))
        if (!yes) throw PairingFailedException("user_rejected")
        expect("pc_confirmed", 120_000)
        expect("paired")
        return PinnedPc(pcNode, pcName, PairingCrypto.sha256(serverSpki!!))
    }

    /** Reconnects to a paired PC. Fails before sending anything if the PC's key isn't the pinned one. */
    fun authenticate(host: String, port: Int, pc: PinnedPc, timeoutMs: Long = 15_000) {
        connect(host, port, pc.spkiSha256, timeoutMs)
        send(msg("hello", "mode" to "auth", "node_id" to nodeId, "name" to name))
        val ch = expect("challenge")
        val n = PairingCrypto.fromHex(ch.str("nonce"), 32) ?: throw PairingFailedException("bad_message")
        val sig = key.sign(PairingCrypto.authMessage(serverSpki!!, n, nodeId))
        send(msg("auth", "signature" to Base64.getEncoder().encodeToString(sig)))
        expect("authenticated")
    }

    private val counter = java.util.concurrent.atomic.AtomicLong()
    /** Thread-safe. */
    fun send(body: MessageBody) = send(ProtocolCodec.serialize(
        Envelope(ProtocolCodec.CURRENT_VERSION, "m-$nodeId-${counter.incrementAndGet()}".take(160), System.currentTimeMillis(), nodeId, body)))

    fun sendRaw(text: String) = send(text)

    /** Next protocol message, or null once the connection is closed. Invalid messages throw. */
    fun receive(timeoutMs: Long = 30_000): Envelope? {
        val t = receiveText(timeoutMs) ?: return null
        val r = ProtocolCodec.parse(t)
        return r.message ?: throw IllegalStateException("invalid message from PC: ${r.error}")
    }

    override fun close() { ws?.close(1000, "bye"); ws = null }
}

internal object ProtocolJson {
    fun parse(s: String): JsonObject = kotlinx.serialization.json.Json.parseToJsonElement(s).jsonObject
}
