package com.example.opensharenfc

import android.content.ClipboardManager
import android.content.Intent
import android.nfc.NfcAdapter
import android.nfc.Tag
import android.os.Build
import android.os.Bundle
import android.util.Base64
import android.util.Log
import androidx.appcompat.app.AppCompatActivity
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.OutputStreamWriter
import java.net.URL
import java.nio.charset.StandardCharsets
import java.security.SecureRandom
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec
import javax.net.ssl.HttpsURLConnection

class MainActivity : AppCompatActivity() {

    private val serverUrl = "https://192.168.1.50:5000/api/nfc/sync"
    private val authToken = "YOUR_DEVICE_TOKEN"

    // Пример 32-байтного (256-бит) ключа в Base64 для демонстрации.
    // В продакшене используйте ключ из защищённого хранилища после спаривания устройств.
    private val aesKeyBase64 = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="
    private val hmacKeyBase64 = "ZmVkY2JhOTg3NjU0MzIxMGZlZGNiYTk4NzY1NDMyMTA="

    companion object {
        private const val GCM_IV_LENGTH = 12
        private const val GCM_TAG_LENGTH_BITS = 128
        private const val AES_TRANSFORMATION = "AES/GCM/NoPadding"
        private const val HMAC_ALGORITHM = "HmacSHA256"
    }

    private data class EncryptedEnvelope(
        val timestamp: Long,
        val ivBase64: String,
        val ciphertextBase64: String,
        val hmacBase64: String
    )

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        handleIntent(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIntent(intent)
    }

    private fun handleIntent(intent: Intent?) {
        val action = intent?.action ?: return
        if (action == NfcAdapter.ACTION_NDEF_DISCOVERED || action == NfcAdapter.ACTION_TECH_DISCOVERED) {
            val tag: Tag? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                intent.getParcelableExtra(NfcAdapter.EXTRA_TAG, Tag::class.java)
            } else {
                @Suppress("DEPRECATION")
                intent.getParcelableExtra(NfcAdapter.EXTRA_TAG)
            }

            val tagUid = tag?.id?.joinToString(":") { "%02X".format(it) } ?: "UNKNOWN"
            val clipboardText = readClipboardText()

            sendPayloadToPc(tagUid, clipboardText)
            finish()
        }
    }

    private fun readClipboardText(): String {
        val clipboard = getSystemService(CLIPBOARD_SERVICE) as ClipboardManager
        if (!clipboard.hasPrimaryClip()) return ""
        val item = clipboard.primaryClip?.getItemAt(0)
        return item?.coerceToText(this)?.toString() ?: ""
    }

    private fun sendPayloadToPc(tagUid: String, clipboardText: String) {
        val timestamp = System.currentTimeMillis()
        val rawJson = JSONObject().apply {
            put("tagUid", tagUid)
            put("clipboard", clipboardText)
            put("timestamp", timestamp)
        }.toString()

        lifecycleScope.launch(Dispatchers.IO) {
            try {
                val aesKeyBytes = Base64.decode(aesKeyBase64, Base64.NO_WRAP)
                val hmacKeyBytes = Base64.decode(hmacKeyBase64, Base64.NO_WRAP)

                val envelope = buildEncryptedEnvelope(
                    plaintextJson = rawJson,
                    timestamp = timestamp,
                    aesKeyBytes = aesKeyBytes,
                    hmacKeyBytes = hmacKeyBytes
                )

                val bodyToSend = JSONObject().apply {
                    put("timestamp", envelope.timestamp)
                    put("iv", envelope.ivBase64)
                    put("ciphertext", envelope.ciphertextBase64)
                }.toString()

                val statusCode = postSignedJson(
                    targetUrl = serverUrl,
                    token = authToken,
                    signatureBase64 = envelope.hmacBase64,
                    jsonBody = bodyToSend
                )

                withContext(Dispatchers.Main) {
                    Log.d("OpenShareNFC", "Sent encrypted payload OK, HTTP status: $statusCode")
                }
            } catch (e: Exception) {
                withContext(Dispatchers.Main) {
                    Log.e("OpenShareNFC", "Failed to encrypt or send payload", e)
                }
            }
        }
    }

    private fun buildEncryptedEnvelope(
        plaintextJson: String,
        timestamp: Long,
        aesKeyBytes: ByteArray,
        hmacKeyBytes: ByteArray
    ): EncryptedEnvelope {
        require(aesKeyBytes.size == 32) { "AES-256 key must be exactly 32 bytes" }

        val iv = ByteArray(GCM_IV_LENGTH).also { SecureRandom().nextBytes(it) }
        val secretKey = SecretKeySpec(aesKeyBytes, "AES")
        val gcmSpec = GCMParameterSpec(GCM_TAG_LENGTH_BITS, iv)

        val cipher = Cipher.getInstance(AES_TRANSFORMATION).apply {
            init(Cipher.ENCRYPT_MODE, secretKey, gcmSpec)
        }

        // Ciphertext уже содержит 16-байтный GCM tag в конце
        val encryptedBytes = cipher.doFinal(plaintextJson.toByteArray(StandardCharsets.UTF_8))

        val ivBase64 = Base64.encodeToString(iv, Base64.NO_WRAP)
        val ciphertextBase64 = Base64.encodeToString(encryptedBytes, Base64.NO_WRAP)

        // Подписываем timestamp, IV и шифротекст, чтобы исключить подмену или replay
        val signingInput = "$timestamp.$ivBase64.$ciphertextBase64"
        val hmacBase64 = computeHmacSha256(signingInput, hmacKeyBytes)

        return EncryptedEnvelope(
            timestamp = timestamp,
            ivBase64 = ivBase64,
            ciphertextBase64 = ciphertextBase64,
            hmacBase64 = hmacBase64
        )
    }

    private fun computeHmacSha256(data: String, keyBytes: ByteArray): String {
        val mac = Mac.getInstance(HMAC_ALGORITHM).apply {
            init(SecretKeySpec(keyBytes, HMAC_ALGORITHM))
        }
        val rawHmac = mac.doFinal(data.toByteArray(StandardCharsets.UTF_8))
        return Base64.encodeToString(rawHmac, Base64.NO_WRAP)
    }

    private fun postSignedJson(
        targetUrl: String,
        token: String,
        signatureBase64: String,
        jsonBody: String
    ): Int {
        val url = URL(targetUrl)
        val connection = (url.openConnection() as HttpsURLConnection).apply {
            requestMethod = "POST"
            connectTimeout = 4000
            readTimeout = 4000
            doOutput = true
            setRequestProperty("Content-Type", "application/json; charset=utf-8")
            setRequestProperty("Authorization", "Bearer $token")
            setRequestProperty("X-Signature-Hmac-Sha256", signatureBase64)
        }

        OutputStreamWriter(connection.outputStream, StandardCharsets.UTF_8).use { writer ->
            writer.write(jsonBody)
            writer.flush()
        }

        return connection.responseCode.also {
            connection.disconnect()
        }
    }
}