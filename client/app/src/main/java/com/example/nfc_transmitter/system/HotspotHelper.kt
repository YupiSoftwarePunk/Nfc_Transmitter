package com.example.nfc_transmitter.system

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.provider.Settings

object HotspotHelper {

    /**
     * Opens Android Tethering / Hotspot settings so the user can toggle Hotspot
     * without requiring privileged system permissions.
     */
    fun openHotspotSettings(context: Context): Boolean {
        val tetherIntent = Intent(Intent.ACTION_MAIN).apply {
            component = ComponentName(
                "com.android.settings",
                "com.android.settings.TetherSettings"
            )
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        return runCatching {
            context.startActivity(tetherIntent)
            true
        }.getOrElse {
            runCatching {
                context.startActivity(
                    Intent(Settings.ACTION_WIRELESS_SETTINGS).apply {
                        addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                    }
                )
                true
            }.getOrDefault(false)
        }
    }
}
