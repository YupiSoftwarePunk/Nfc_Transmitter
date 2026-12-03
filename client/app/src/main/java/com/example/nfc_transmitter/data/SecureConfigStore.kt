package com.example.nfc_transmitter.data

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey

data class PairingConfig(
    val serverIp: String,
    val serverPort: Int,
    val deviceId: String,
    val aesKeyBase64: String,
    val hmacKeyBase64: String
)

class SecureConfigStore(context: Context) {

    private val prefs: SharedPreferences by lazy {
        val masterKey = MasterKey.Builder(context)
            .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
            .build()

        EncryptedSharedPreferences.create(
            context,
            "openshare_secure_prefs",
            masterKey,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM
        )
    }

    fun savePairing(config: PairingConfig) {
        prefs.edit()
            .putString(KEY_SERVER_IP, config.serverIp)
            .putInt(KEY_SERVER_PORT, config.serverPort)
            .putString(KEY_DEVICE_ID, config.deviceId)
            .putString(KEY_AES_KEY, config.aesKeyBase64)
            .putString(KEY_HMAC_KEY, config.hmacKeyBase64)
            .apply()
    }

    fun getPairing(): PairingConfig? {
        val ip = prefs.getString(KEY_SERVER_IP, null) ?: return null
        val port = prefs.getInt(KEY_SERVER_PORT, 0)
        val deviceId = prefs.getString(KEY_DEVICE_ID, null) ?: return null
        val aesKey = prefs.getString(KEY_AES_KEY, null) ?: return null
        val hmacKey = prefs.getString(KEY_HMAC_KEY, null) ?: return null
        if (port <= 0) return null
        return PairingConfig(ip, port, deviceId, aesKey, hmacKey)
    }

    fun clearPairing() {
        prefs.edit()
            .remove(KEY_SERVER_IP)
            .remove(KEY_SERVER_PORT)
            .remove(KEY_DEVICE_ID)
            .remove(KEY_AES_KEY)
            .remove(KEY_HMAC_KEY)
            .apply()
    }

    fun getTagUidFilter(): String = prefs.getString(KEY_TAG_UID_FILTER, "") ?: ""

    fun setTagUidFilter(uid: String) {
        prefs.edit().putString(KEY_TAG_UID_FILTER, uid.trim()).apply()
    }

    fun isAutoHotspotEnabled(): Boolean = prefs.getBoolean(KEY_AUTO_HOTSPOT, false)

    fun setAutoHotspotEnabled(enabled: Boolean) {
        prefs.edit().putBoolean(KEY_AUTO_HOTSPOT, enabled).apply()
    }

    private companion object {
        const val KEY_SERVER_IP = "server_ip"
        const val KEY_SERVER_PORT = "server_port"
        const val KEY_DEVICE_ID = "device_id"
        const val KEY_AES_KEY = "aes_key_base64"
        const val KEY_HMAC_KEY = "hmac_key_base64"
        const val KEY_TAG_UID_FILTER = "tag_uid_filter"
        const val KEY_AUTO_HOTSPOT = "auto_hotspot"
    }
}
