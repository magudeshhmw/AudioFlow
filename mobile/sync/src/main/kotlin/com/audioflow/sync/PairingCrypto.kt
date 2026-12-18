package com.audioflow.sync

import java.math.BigInteger
import java.nio.ByteBuffer
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.PublicKey
import java.security.SecureRandom
import java.security.Signature
import java.security.interfaces.ECPublicKey
import java.security.spec.X509EncodedKeySpec

/** The byte-exact computations of protocol/PAIRING.md; checked against protocol/fixtures/pairing_vectors.json. */
object PairingCrypto {
    const val NONCE_BYTES = 32
    private val SAS_LABEL = "audioflow-sas-v1".toByteArray(Charsets.UTF_8)
    private val AUTH_LABEL = "audioflow-auth-v1".toByteArray(Charsets.UTF_8)
    private val random = SecureRandom()

    fun lp(x: ByteArray): ByteArray {
        require(x.size <= 0xFFFF) { "field too long" }
        return byteArrayOf((x.size ushr 8).toByte(), x.size.toByte()) + x
    }

    fun sha256(vararg parts: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").run { parts.forEach { update(it) }; digest() }

    fun newNonce() = ByteArray(NONCE_BYTES).also { random.nextBytes(it) }

    fun commit(phoneSpki: ByteArray, phoneNonce: ByteArray) = sha256(lp(phoneSpki), lp(phoneNonce))

    fun sas(pcSpki: ByteArray, phoneSpki: ByteArray, pcNonce: ByteArray, phoneNonce: ByteArray): String {
        val h = sha256(SAS_LABEL, lp(pcSpki), lp(phoneSpki), lp(pcNonce), lp(phoneNonce))
        val v = (ByteBuffer.wrap(h, 0, 4).int.toLong() and 0xFFFFFFFFL) % 1_000_000L
        return v.toString().padStart(6, '0')
    }

    fun authMessage(pcSpki: ByteArray, challenge: ByteArray, nodeId: String) =
        AUTH_LABEL + lp(pcSpki) + lp(challenge) + lp(nodeId.toByteArray(Charsets.UTF_8))

    /** Verifies an IEEE P1363 (r‖s) ECDSA-P256-SHA256 signature against a SubjectPublicKeyInfo. */
    fun verify(spki: ByteArray, message: ByteArray, p1363: ByteArray): Boolean {
        if (p1363.size != 64) return false
        return try {
            val key = publicKey(spki) ?: return false
            Signature.getInstance("SHA256withECDSA").run { initVerify(key); update(message); verify(p1363ToDer(p1363)) }
        } catch (_: Exception) { false }
    }

    fun publicKey(spki: ByteArray): PublicKey? = try {
        val k = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(spki)) as ECPublicKey
        if (k.params.curve.field.fieldSize == 256 && k.encoded.contentEquals(spki)) k else null
    } catch (_: Exception) { null }

    fun isP256Spki(spki: ByteArray) = publicKey(spki) != null

    // ── DER ⇄ P1363 (Android providers sign DER; the wire format is r‖s) ──

    fun derToP1363(der: ByteArray): ByteArray {
        require(der.size >= 8 && der[0] == 0x30.toByte()) { "not a DER signature" }
        var i = 2
        if (der[1].toInt() and 0x80 != 0) i = 2 + (der[1].toInt() and 0x7F)
        fun int(): ByteArray {
            require(der[i] == 0x02.toByte()); val len = der[i + 1].toInt(); val v = der.copyOfRange(i + 2, i + 2 + len); i += 2 + len
            return BigInteger(1, v).toByteArray().let { b -> if (b.size > 32) b.copyOfRange(b.size - 32, b.size) else ByteArray(32 - b.size) + b }
        }
        return int() + int()
    }

    fun p1363ToDer(sig: ByteArray): ByteArray {
        fun enc(x: ByteArray): ByteArray { val b = BigInteger(1, x).toByteArray(); return byteArrayOf(0x02, b.size.toByte()) + b }
        val body = enc(sig.copyOfRange(0, 32)) + enc(sig.copyOfRange(32, 64))
        return byteArrayOf(0x30, body.size.toByte()) + body
    }

    private val HEX = "0123456789abcdef"
    fun hex(b: ByteArray) = buildString(b.size * 2) { b.forEach { append(HEX[(it.toInt() ushr 4) and 15]); append(HEX[it.toInt() and 15]) } }

    /** Strict lowercase hex of exactly [bytes] bytes, else null. */
    fun fromHex(s: String?, bytes: Int): ByteArray? {
        if (s == null || s.length != bytes * 2 || s.any { it !in '0'..'9' && it !in 'a'..'f' }) return null
        return ByteArray(bytes) { ((HEX.indexOf(s[2 * it]) shl 4) or HEX.indexOf(s[2 * it + 1])).toByte() }
    }
}

/** The phone's long-term key. On Android it lives in the AndroidKeyStore and never leaves it. */
interface IdentityKey {
    val spki: ByteArray
    /** ECDSA-P256-SHA256, returned in P1363 (r‖s) form. */
    fun sign(message: ByteArray): ByteArray
}

/** A plain JVM key pair (tests, and any non-Android host). */
class SoftwareIdentityKey(private val pair: java.security.KeyPair) : IdentityKey {
    override val spki: ByteArray = pair.public.encoded
    override fun sign(message: ByteArray): ByteArray =
        PairingCrypto.derToP1363(Signature.getInstance("SHA256withECDSA").run { initSign(pair.private); update(message); sign() })

    companion object {
        fun generate(): SoftwareIdentityKey = SoftwareIdentityKey(
            java.security.KeyPairGenerator.getInstance("EC").apply { initialize(java.security.spec.ECGenParameterSpec("secp256r1")) }.generateKeyPair())
    }
}
