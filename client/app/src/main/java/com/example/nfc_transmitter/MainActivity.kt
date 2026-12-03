package com.example.nfc_transmitter

import android.content.Intent
import android.nfc.NfcAdapter
import android.nfc.Tag
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import com.example.nfc_transmitter.ui.screens.HomeScreen
import com.example.nfc_transmitter.ui.screens.QrScannerScreen
import com.example.nfc_transmitter.ui.screens.SettingsScreen

private enum class AppTab(val label: String, val icon: ImageVector) {
    Home("Главная", Icons.Default.Home),
    QrScanner("QR-код", Icons.Default.Search),
    Settings("Настройки", Icons.Default.Settings)
}

class MainActivity : ComponentActivity() {

    private var lastNfcStatusState = mutableStateOf("Ожидание касания NFC-метки...")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        handleNfcIntent(intent)

        setContent {
            MaterialTheme {
                var currentTab by remember { mutableStateOf(AppTab.Home) }
                var tagUidFilter by remember { mutableStateOf("") }
                var autoHotspotEnabled by remember { mutableStateOf(false) }

                Scaffold(
                    bottomBar = {
                        NavigationBar {
                            AppTab.entries.forEach { tab ->
                                NavigationBarItem(
                                    selected = currentTab == tab,
                                    onClick = { currentTab = tab },
                                    icon = { Icon(tab.icon, contentDescription = tab.label) },
                                    label = { Text(tab.label) }
                                )
                            }
                        }
                    }
                ) { innerPadding ->
                    when (currentTab) {
                        AppTab.Home -> HomeScreen(
                            isPaired = false,
                            serverAddress = null,
                            lastNfcStatus = lastNfcStatusState.value,
                            onOpenQrScanner = { currentTab = AppTab.QrScanner },
                            onTestSync = {
                                lastNfcStatusState.value = "Тестовая отправка будет подключена на этапе 3.4"
                            },
                            modifier = Modifier.padding(innerPadding)
                        )

                        AppTab.QrScanner -> QrScannerScreen(
                            modifier = Modifier.padding(innerPadding)
                        )

                        AppTab.Settings -> SettingsScreen(
                            tagUidFilter = tagUidFilter,
                            onTagUidFilterChange = { tagUidFilter = it },
                            autoHotspotEnabled = autoHotspotEnabled,
                            onAutoHotspotChange = { autoHotspotEnabled = it },
                            modifier = Modifier.padding(innerPadding)
                        )
                    }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleNfcIntent(intent)
    }

    private fun handleNfcIntent(intent: Intent?) {
        if (intent == null) return
        val action = intent.action
        if (action == NfcAdapter.ACTION_NDEF_DISCOVERED ||
            action == NfcAdapter.ACTION_TECH_DISCOVERED ||
            action == NfcAdapter.ACTION_TAG_DISCOVERED
        ) {
            val tag: Tag? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                intent.getParcelableExtra(NfcAdapter.EXTRA_TAG, Tag::class.java)
            } else {
                @Suppress("DEPRECATION")
                intent.getParcelableExtra(NfcAdapter.EXTRA_TAG)
            }
            val uidHex = tag?.id?.joinToString(":") { "%02X".format(it) } ?: "неизвестный UID"
            lastNfcStatusState.value = "Обнаружена метка: $uidHex"
        }
    }
}
