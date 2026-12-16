package com.example.nfc_transmitter.network

import android.annotation.SuppressLint
import com.example.nfc_transmitter.crypto.EncryptedEnvelope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.OutputStreamWriter
import java.net.Inet4Address
import java.net.NetworkInterface
import java.net.URL
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.HostnameVerifier
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

data class PairingQrPayload(
    val ip: String,
    val port: Int,
    val pairingToken: String,
    val aesKeyBase64: String,
    val hmacKeyBase64: String
)

object OpenShareApiClient {

    suspend fun completePairing(
        qr: PairingQrPayload,
        deviceName: String
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val url = URL("https://${qr.ip}:${qr.port}/api/pairing/complete")
            val body = JSONObject().apply {
                put("pairingToken", qr.pairingToken)
                put("deviceName", deviceName)
            }.toString()

            val conn = openLocalHttps(url, "POST")
            OutputStreamWriter(conn.outputStream, Charsets.UTF_8).use { it.write(body) }

            val code = conn.responseCode
            val responseText = (if (code in 200..299) conn.inputStream else conn.errorStream)
                ?.bufferedReader()?.use { it.readText() } ?: ""
            if (code !in 200..299) {
                error("HTTP $code: $responseText")
            }
            val json = JSONObject(responseText)
            json.getString("deviceId")
        }
    }

    suspend fun sendNfcSync(
        ip: String,
        port: Int,
        deviceId: String,
        envelope: EncryptedEnvelope
    ): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val url = URL("https://$ip:$port/api/nfc/sync")
            val body = JSONObject().apply {
                put("timestamp", envelope.timestamp)
                put("iv", envelope.ivBase64)
                put("ciphertext", envelope.ciphertextBase64)
            }.toString()

            val conn = openLocalHttps(url, "POST").apply {
                setRequestProperty("X-Device-Id", deviceId)
                setRequestProperty("X-Signature-Hmac-Sha256", envelope.hmacBase64)
            }
            OutputStreamWriter(conn.outputStream, Charsets.UTF_8).use { it.write(body) }

            val code = conn.responseCode
            if (code !in 200..299) {
                val err = conn.errorStream?.bufferedReader()?.use { it.readText() } ?: ""
                error("HTTP $code: $err")
            }
        }
    }

    suspend fun fetchPcClipboard(
        ip: String,
        port: Int,
        deviceId: String
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val url = URL("https://$ip:$port/api/clipboard")
            val conn = (url.openConnection() as HttpsURLConnection).apply {
                requestMethod = "GET"
                connectTimeout = 5000
                readTimeout = 5000
                setRequestProperty("X-Device-Id", deviceId)
                sslSocketFactory = localTrustSslContext.socketFactory
                hostnameVerifier = HostnameVerifier { _, _ -> true }
            }
            val code = conn.responseCode
            val responseText = (if (code in 200..299) conn.inputStream else conn.errorStream)
                ?.bufferedReader()?.use { it.readText() } ?: ""
            if (code !in 200..299) {
                error("HTTP $code: $responseText")
            }
            JSONObject(responseText).optString("text", "")
        }
    }

    suspend fun checkHealth(ip: String, port: Int, timeoutMs: Int = 800): Boolean =
        withContext(Dispatchers.IO) {
            runCatching {
                val url = URL("https://$ip:$port/api/health")
                val conn = (url.openConnection() as HttpsURLConnection).apply {
                    requestMethod = "GET"
                    connectTimeout = timeoutMs
                    readTimeout = timeoutMs
                    sslSocketFactory = localTrustSslContext.socketFactory
                    hostnameVerifier = HostnameVerifier { _, _ -> true }
                }
                conn.responseCode in 200..299
            }.getOrDefault(false)
        }

    suspend fun discoverServerIp(port: Int): String? = withContext(Dispatchers.IO) {
        val prefixes = getLocalSubnetPrefixes()
        for (prefix in prefixes) {
            val found = scanPrefix(prefix, port)
            if (found != null) return@withContext found
        }
        null
    }

    private suspend fun scanPrefix(prefix: String, port: Int): String? = coroutineScope {
        val candidates = (1..254).map { "$prefix$it" }
        for (chunk in candidates.chunked(32)) {
            val results = chunk.map { ip ->
                async { if (checkHealth(ip, port, timeoutMs = 450)) ip else null }
            }.awaitAll()
            val match = results.firstOrNull { it != null }
            if (match != null) return@coroutineScope match
        }
        null
    }

    private fun getLocalSubnetPrefixes(): List<String> {
        val prefixes = linkedSetOf<String>()
        runCatching {
            val interfaces = NetworkInterface.getNetworkInterfaces() ?: return@runCatching
            while (interfaces.hasMoreElements()) {
                val ni = interfaces.nextElement()
                if (!ni.isUp || ni.isLoopback) continue
                val addrs = ni.inetAddresses
                while (addrs.hasMoreElements()) {
                    val addr = addrs.nextElement()
                    if (addr is Inet4Address && !addr.isLoopbackAddress) {
                        val parts = addr.hostAddress?.split(".") ?: continue
                        if (parts.size == 4) {
                            prefixes.add("${parts[0]}.${parts[1]}.${parts[2]}.")
                        }
                    }
                }
            }
        }
        // Частые подсети точки доступа Android на случай, если интерфейс ещё поднимается
        prefixes.add("192.168.43.")
        prefixes.add("192.168.137.")
        return prefixes.toList()
    }

    private fun openLocalHttps(url: URL, method: String): HttpsURLConnection {
        val conn = (url.openConnection() as HttpsURLConnection).apply {
            requestMethod = method
            connectTimeout = 5000
            readTimeout = 5000
            doOutput = true
            setRequestProperty("Content-Type", "application/json")
            sslSocketFactory = localTrustSslContext.socketFactory
            hostnameVerifier = HostnameVerifier { _, _ -> true }
        }
        return conn
    }

    private val localTrustSslContext: SSLContext by lazy {
        val trustAll = arrayOf<TrustManager>(object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = Unit
            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) = Unit
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        })
        SSLContext.getInstance("TLS").apply {
            init(null, trustAll, SecureRandom())
        }
    }
}
