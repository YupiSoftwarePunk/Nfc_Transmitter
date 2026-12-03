package com.example.nfc_transmitter.crypto

import android.util.Base64
import org.json.JSONObject
import java.nio.charset.StandardCharsets
import java.security.SecureRandom
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

data class EncryptedEnvelope(
    val timestamp: Long,
    val ivBase64: String,
    val ciphertextBase64: String,
    val hmacBase64: String
)

object NfcCryptoHelper {

    private const val GCM_IV_LENGTH = 12
    private const val GCM_TAG_LENGTH_BITS = 128
    private const val AES_TRANSFORMATION = "AES/GCM/NoPadding"
    private const val HMAC_ALGORITHM = "HmacSHA256"

    fun encryptAndSign(
        tagUid: String,
        clipboardText: String,
        aesKeyBase64: String,
        hmacKeyBase64: String
    ): EncryptedEnvelope {
        val timestamp = System.currentTimeMillis()
        val payloadJson = JSONObject().apply {
            put("tagUid", tagUid)
            put("clipboard", clipboardText)
            put("timestamp", timestamp)
        }.toString()

        val iv = ByteArray(GCM_IV_LENGTH).also { SecureRandom().nextBytes(it) }
        val aesKeyBytes = Base64.decode(aesKeyBase64, Base64.NO_WRAP)
        val cipher = Cipher.getInstance(AES_TRANSFORMATION).apply {
            init(
                Cipher.ENCRYPT_MODE,
                SecretKeySpec(aesKeyBytes, "AES"),
                GCMParameterSpec(GCM_TAG_LENGTH_BITS, iv)
            )
        }
        val ciphertext = cipher.doFinal(payloadJson.toByteArray(StandardCharsets.UTF_8))

        val ivBase64 = Base64.encodeToString(iv, Base64.NO_WRAP)
        val ciphertextBase64 = Base64.encodeToString(ciphertext, Base64.NO_WRAP)

        val hmacKeyBytes = Base64.decode(hmacKeyBase64, Base64.NO_WRAP)
        val mac = Mac.getInstance(HMAC_ALGORITHM).apply {
            init(SecretKeySpec(hmacKeyBytes, HMAC_ALGORITHM))
        }
        val signedMessage = "$timestamp.$ivBase64.$ciphertextBase64"
        val hmacBytes = mac.doFinal(signedMessage.toByteArray(StandardCharsets.UTF_8))
        val hmacBase64 = Base64.encodeToString(hmacBytes, Base64.NO_WRAP)

        return EncryptedEnvelope(
            timestamp = timestamp,
            ivBase64 = ivBase64,
            ciphertextBase64 = ciphertextBase64,
            hmacBase64 = hmacBase64
        )
    }
}
