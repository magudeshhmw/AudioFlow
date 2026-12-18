package com.audioflow.sync

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.io.File
import java.security.KeyFactory
import java.security.Signature
import java.security.spec.PKCS8EncodedKeySpec
import java.util.Base64
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Same vectors as tests/AudioFlow.Sync.Tests (C#). */
class PairingVectorTest {
    private val v = Json.parseToJsonElement(File(System.getProperty("audioflow.fixtures"), "pairing_vectors.json").readText()).jsonObject
    private fun s(k: String) = v[k]!!.jsonPrimitive.content
    private fun b64(k: String) = Base64.getDecoder().decode(s(k))
    private fun hex(k: String) = PairingCrypto.fromHex(s(k), s(k).length / 2)!!

    @Test
    fun vectorsMatchCSharp() {
        val pc = b64("pc_spki_b64"); val phone = b64("phone_spki_b64")
        val nC = hex("pc_nonce_hex"); val nP = hex("phone_nonce_hex")
        assertEquals(s("commit_hex"), PairingCrypto.hex(PairingCrypto.commit(phone, nP)))
        assertEquals(s("sas"), PairingCrypto.sas(pc, phone, nC, nP))
        val auth = PairingCrypto.authMessage(pc, hex("challenge_hex"), s("node_id"))
        assertEquals(s("auth_message_hex"), PairingCrypto.hex(auth))
        assertTrue(PairingCrypto.verify(phone, auth, b64("auth_signature_b64")), "C#-made signature verifies in Kotlin")
        assertEquals(s("pc_spki_sha256_hex"), PairingCrypto.hex(PairingCrypto.sha256(pc)))
        for (e in v["lp_examples"]!!.jsonArray) {
            val o = e.jsonObject
            val input = o["in_hex"]!!.jsonPrimitive.content
            assertEquals(o["out_hex"]!!.jsonPrimitive.content, PairingCrypto.hex(PairingCrypto.lp(PairingCrypto.fromHex(input, input.length / 2)!!)))
        }
    }

    @Test
    fun kotlinSignaturesVerify_andJavaEncodesSpkiLikeDotNet() {
        val priv = KeyFactory.getInstance("EC").generatePrivate(PKCS8EncodedKeySpec(b64("phone_pkcs8_b64")))
        val phone = b64("phone_spki_b64")
        val pub = PairingCrypto.publicKey(phone)!!
        assertTrue(pub.encoded.contentEquals(phone), "Java's SubjectPublicKeyInfo bytes equal .NET's")
        val msg = PairingCrypto.authMessage(b64("pc_spki_b64"), hex("challenge_hex"), s("node_id"))
        repeat(50) { // r or s with a high bit / short length exercises the DER ⇄ P1363 conversion
            val der = Signature.getInstance("SHA256withECDSA").run { initSign(priv); update(msg); sign() }
            val p1363 = PairingCrypto.derToP1363(der)
            assertEquals(64, p1363.size)
            assertTrue(PairingCrypto.verify(phone, msg, p1363))
        }
    }

    @Test
    fun tamperingIsRejected() {
        val phone = b64("phone_spki_b64"); val pc = b64("pc_spki_b64")
        val msg = hex("auth_message_hex"); val sig = b64("auth_signature_b64")
        assertFalse(PairingCrypto.verify(phone, msg, sig.copyOf().also { it[5] = (it[5].toInt() xor 1).toByte() }))
        assertFalse(PairingCrypto.verify(pc, msg, sig))
        assertFalse(PairingCrypto.verify(phone, msg, sig.copyOf(63)))
        assertFalse(PairingCrypto.isP256Spki(byteArrayOf(1, 2, 3)))
        assertNull(PairingCrypto.fromHex("ABCD", 2))
    }
}
