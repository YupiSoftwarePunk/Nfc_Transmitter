package com.example.nfc_transmitter

import android.app.PendingIntent
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.nfc.NfcAdapter
import android.nfc.Tag
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.List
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
import androidx.lifecycle.lifecycleScope
import com.example.nfc_transmitter.crypto.NfcCryptoHelper
import com.example.nfc_transmitter.data.ActionStepType
import com.example.nfc_transmitter.data.NfcScenario
import com.example.nfc_transmitter.data.PairingConfig
import com.example.nfc_transmitter.data.ScenarioRepository
import com.example.nfc_transmitter.data.SecureConfigStore
import com.example.nfc_transmitter.network.OpenShareApiClient
import com.example.nfc_transmitter.network.PairingQrPayload
import com.example.nfc_transmitter.system.HotspotHelper
import com.example.nfc_transmitter.ui.screens.ActionEditorScreen
import com.example.nfc_transmitter.ui.screens.HomeScreen
import com.example.nfc_transmitter.ui.screens.QrScannerScreen
import com.example.nfc_transmitter.ui.screens.SettingsScreen
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.json.JSONObject

private enum class AppTab(val label: String, val icon: ImageVector) {
    Home("Главная", Icons.Default.Home),
    Actions("Действия", Icons.Default.List),
    QrScanner("QR-код", Icons.Default.Search),
    Settings("Настройки", Icons.Default.Settings)
}

class MainActivity : ComponentActivity() {

    private lateinit var configStore: SecureConfigStore
    private lateinit var scenarioRepo: ScenarioRepository
    private var nfcAdapter: NfcAdapter? = null

    private var pairingState = mutableStateOf<PairingConfig?>(null)
    private var scenariosState = mutableStateOf<List<NfcScenario>>(emptyList())
    private var lastNfcStatusState = mutableStateOf("Ожидание касания NFC-метки...")
    private var qrStatusState = mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        configStore = SecureConfigStore(applicationContext)
        scenarioRepo = ScenarioRepository(applicationContext)
        pairingState.value = configStore.getPairing()
        scenariosState.value = scenarioRepo.loadAll()
        nfcAdapter = NfcAdapter.getDefaultAdapter(this)

        handleNfcIntent(intent)

        setContent {
            MaterialTheme {
                var currentTab by remember { mutableStateOf(AppTab.Home) }
                var tagUidFilter by remember { mutableStateOf(configStore.getTagUidFilter()) }
                var autoHotspotEnabled by remember { mutableStateOf(configStore.isAutoHotspotEnabled()) }

                val pairing = pairingState.value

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
                            isPaired = pairing != null,
                            serverAddress = pairing?.let { "${it.serverIp}:${it.serverPort}" },
                            lastNfcStatus = lastNfcStatusState.value,
                            onOpenQrScanner = { currentTab = AppTab.QrScanner },
                            onTestSync = {
                                sendCurrentClipboard(tagUid = "MANUAL_TEST")
                            },
                            onFetchFromPc = {
                                fetchClipboardFromPc()
                            },
                            modifier = Modifier.padding(innerPadding)
                        )

                        AppTab.Actions -> ActionEditorScreen(
                            scenarios = scenariosState.value,
                            onScenariosChange = { updated ->
                                scenariosState.value = updated
                                scenarioRepo.saveAll(updated)
                            },
                            onExportJson = {
                                val json = scenarioRepo.exportToJson(scenariosState.value)
                                val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                                clipboard.setPrimaryClip(ClipData.newPlainText("OpenShare Scenarios", json))
                                lastNfcStatusState.value = "Сценарии скопированы в буфер обмена (JSON)"
                            },
                            onImportJson = { rawJson ->
                                scenarioRepo.importFromJson(rawJson)
                                    .onSuccess { imported ->
                                        scenariosState.value = imported
                                        scenarioRepo.saveAll(imported)
                                        lastNfcStatusState.value = "Импортировано сценариев: ${imported.size}"
                                    }
                                    .onFailure { err ->
                                        lastNfcStatusState.value = "Ошибка импорта JSON: ${err.message}"
                                    }
                            },
                            modifier = Modifier.padding(innerPadding)
                        )

                        AppTab.QrScanner -> QrScannerScreen(
                            onQrScanned = { rawJson ->
                                handleQrPairing(rawJson) {
                                    currentTab = AppTab.Home
                                }
                            },
                            statusMessage = qrStatusState.value,
                            modifier = Modifier.padding(innerPadding)
                        )

                        AppTab.Settings -> SettingsScreen(
                            tagUidFilter = tagUidFilter,
                            onTagUidFilterChange = {
                                tagUidFilter = it
                                configStore.setTagUidFilter(it)
                            },
                            autoHotspotEnabled = autoHotspotEnabled,
                            onAutoHotspotChange = {
                                autoHotspotEnabled = it
                                configStore.setAutoHotspotEnabled(it)
                            },
                            modifier = Modifier.padding(innerPadding)
                        )
                    }
                }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        val adapter = nfcAdapter ?: return
        val intent = Intent(this, javaClass).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
        val flags = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            PendingIntent.FLAG_MUTABLE
        } else {
            0
        }
        val pendingIntent = PendingIntent.getActivity(this, 0, intent, flags)
        adapter.enableForegroundDispatch(this, pendingIntent, null, null)
    }

    override fun onPause() {
        super.onPause()
        nfcAdapter?.disableForegroundDispatch(this)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleNfcIntent(intent)
    }

    private fun handleQrPairing(rawJson: String, onSuccess: () -> Unit) {
        qrStatusState.value = "Выполняется сопряжение с ПК..."
        lifecycleScope.launch {
            val parsed = runCatching {
                val json = JSONObject(rawJson)
                PairingQrPayload(
                    ip = json.getString("ip"),
                    port = json.getInt("port"),
                    pairingToken = json.getString("pairingToken"),
                    aesKeyBase64 = json.getString("aesKeyBase64"),
                    hmacKeyBase64 = json.getString("hmacKeyBase64")
                )
            }

            val qr = parsed.getOrElse {
                qrStatusState.value = "Неверный формат QR-кода: ${it.message}"
                return@launch
            }

            val deviceName = "${Build.MANUFACTURER} ${Build.MODEL}".trim()
            val result = OpenShareApiClient.completePairing(qr, deviceName)
            result.onSuccess { deviceId ->
                val saved = PairingConfig(
                    serverIp = qr.ip,
                    serverPort = qr.port,
                    deviceId = deviceId,
                    aesKeyBase64 = qr.aesKeyBase64,
                    hmacKeyBase64 = qr.hmacKeyBase64
                )
                configStore.savePairing(saved)
                pairingState.value = saved
                qrStatusState.value = "Успешно подключено!"
                onSuccess()
            }.onFailure { err ->
                qrStatusState.value = "Ошибка сопряжения: ${err.message}"
            }
        }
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
            val uidHex = tag?.id?.joinToString(":") { "%02X".format(it) } ?: return
            val filter = configStore.getTagUidFilter()
            if (filter.isNotBlank() && !uidHex.equals(filter, ignoreCase = true)) {
                lastNfcStatusState.value = "Метка $uidHex проигнорирована (фильтр: $filter)"
                return
            }

            val matchingScenario = scenariosState.value.firstOrNull { scenario ->
                scenario.enabled && (scenario.tagUid.isBlank() || scenario.tagUid.equals(uidHex, ignoreCase = true))
            }

            if (matchingScenario != null) {
                executeScenario(matchingScenario, uidHex)
            } else {
                if (configStore.isAutoHotspotEnabled()) {
                    HotspotHelper.openHotspotSettings(this)
                }
                sendCurrentClipboard(uidHex)
            }
        }
    }

    private fun executeScenario(scenario: NfcScenario, tagUid: String) {
        lastNfcStatusState.value = "Выполняется сценарий «${scenario.name}»..."
        scenario.steps.forEach { step ->
            when (step.type) {
                ActionStepType.SYNC_CLIPBOARD -> sendCurrentClipboard(tagUid)
                ActionStepType.OPEN_HOTSPOT_SETTINGS -> HotspotHelper.openHotspotSettings(this)
                ActionStepType.OPEN_WIFI_SETTINGS -> runCatching {
                    startActivity(Intent(Settings.ACTION_WIFI_SETTINGS))
                }
                ActionStepType.OPEN_BLUETOOTH_SETTINGS -> runCatching {
                    startActivity(Intent(Settings.ACTION_BLUETOOTH_SETTINGS))
                }
                ActionStepType.OPEN_URL -> {
                    val url = step.param.trim()
                    if (url.startsWith("http://") || url.startsWith("https://")) {
                        runCatching {
                            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                        }
                    }
                }
                ActionStepType.LAUNCH_APP -> {
                    val pkg = step.param.trim()
                    if (pkg.isNotBlank()) {
                        packageManager.getLaunchIntentForPackage(pkg)?.let { launchIntent ->
                            startActivity(launchIntent)
                        }
                    }
                }
                ActionStepType.SHOW_TOAST -> {
                    val msg = step.param.trim()
                    if (msg.isNotBlank()) {
                        Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()
                    }
                }
            }
        }
    }

    private fun sendCurrentClipboard(tagUid: String) {
        val pairing = pairingState.value
        if (pairing == null) {
            lastNfcStatusState.value = "Метка $tagUid: сначала привяжите ПК по QR-коду"
            return
        }

        val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        val text = clipboard.primaryClip
            ?.takeIf { it.itemCount > 0 }
            ?.getItemAt(0)
            ?.coerceToText(this)
            ?.toString()
            ?: ""

        if (text.isBlank()) {
            lastNfcStatusState.value = "Метка $tagUid: буфер обмена пуст"
            return
        }

        lastNfcStatusState.value = "Отправка буфера на ${pairing.serverIp}..."
        lifecycleScope.launch {
            val envelope = NfcCryptoHelper.encryptAndSign(
                tagUid = tagUid,
                clipboardText = text,
                aesKeyBase64 = pairing.aesKeyBase64,
                hmacKeyBase64 = pairing.hmacKeyBase64
            )
            val directRes = OpenShareApiClient.sendNfcSync(
                ip = pairing.serverIp,
                port = pairing.serverPort,
                deviceId = pairing.deviceId,
                envelope = envelope
            )
            if (directRes.isSuccess) {
                lastNfcStatusState.value = "Буфер отправлен (метка $tagUid)"
                return@launch
            }

            // Если сохранённый IP недоступен (например, ПК подключился к точке доступа телефона),
            // ищем сервер в текущей подсети с несколькими попытками.
            var discoveredIp: String? = null
            for (attempt in 1..4) {
                lastNfcStatusState.value = "Поиск ПК в сети / точке доступа (попытка $attempt/4)..."
                discoveredIp = OpenShareApiClient.discoverServerIp(pairing.serverPort)
                if (discoveredIp != null) break
                if (attempt < 4) delay(2500)
            }

            if (discoveredIp == null) {
                val errMsg = directRes.exceptionOrNull()?.message ?: "ПК не найден в сети"
                lastNfcStatusState.value = "Ошибка отправки: $errMsg"
                return@launch
            }

            val updatedPairing = pairing.copy(serverIp = discoveredIp)
            configStore.savePairing(updatedPairing)
            pairingState.value = updatedPairing

            val freshEnvelope = NfcCryptoHelper.encryptAndSign(
                tagUid = tagUid,
                clipboardText = text,
                aesKeyBase64 = updatedPairing.aesKeyBase64,
                hmacKeyBase64 = updatedPairing.hmacKeyBase64
            )
            val retryRes = OpenShareApiClient.sendNfcSync(
                ip = updatedPairing.serverIp,
                port = updatedPairing.serverPort,
                deviceId = updatedPairing.deviceId,
                envelope = freshEnvelope
            )
            retryRes.onSuccess {
                lastNfcStatusState.value = "Буфер отправлен на $discoveredIp (метка $tagUid)"
            }.onFailure { err ->
                lastNfcStatusState.value = "Ошибка отправки: ${err.message}"
            }
        }
    }

    private fun fetchClipboardFromPc() {
        val pairing = pairingState.value ?: return
        lastNfcStatusState.value = "Получение буфера с ПК..."
        lifecycleScope.launch {
            val res = OpenShareApiClient.fetchPcClipboard(
                ip = pairing.serverIp,
                port = pairing.serverPort,
                deviceId = pairing.deviceId
            )
            res.onSuccess { text ->
                if (text.isBlank()) {
                    lastNfcStatusState.value = "Буфер обмена на ПК пуст"
                } else {
                    val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                    clipboard.setPrimaryClip(ClipData.newPlainText("OpenShare PC", text))
                    lastNfcStatusState.value = "Буфер получен с ПК (${text.length} симв.)"
                }
            }.onFailure { err ->
                lastNfcStatusState.value = "Ошибка получения буфера: ${err.message}"
            }
        }
    }
}
