package com.audioflow.app.sync

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import com.audioflow.sync.IdentityKey
import com.audioflow.sync.PairingCrypto
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.Signature
import java.security.spec.ECGenParameterSpec

/** The phone's pairing key: P-256 in the AndroidKeyStore. The private half never leaves secure storage. */
class AndroidIdentityKey private constructor(private val private: PrivateKey, override val spki: ByteArray) : IdentityKey {
    override fun sign(message: ByteArray): ByteArray =
        PairingCrypto.derToP1363(Signature.getInstance("SHA256withECDSA").run { initSign(private); update(message); sign() })

    companion object {
        private const val ALIAS = "audioflow-pairing-v1"

        fun loadOrCreate(): AndroidIdentityKey {
            val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
            if (!ks.containsAlias(ALIAS)) {
                KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
                    initialize(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
                        .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                        .setDigests(KeyProperties.DIGEST_SHA256)
                        .build())
                }.generateKeyPair()
            }
            val entry = ks.getEntry(ALIAS, null) as KeyStore.PrivateKeyEntry
            return AndroidIdentityKey(entry.privateKey, entry.certificate.publicKey.encoded)
        }

        /** Forget: a new key means every PC must pair again. */
        fun delete() { KeyStore.getInstance("AndroidKeyStore").apply { load(null) }.deleteEntry(ALIAS) }
    }
}
