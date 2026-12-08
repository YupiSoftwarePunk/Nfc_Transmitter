package com.example.nfc_transmitter.data

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.UUID

enum class ActionStepType(
    val title: String,
    val description: String,
    val requiresParam: Boolean,
    val paramHint: String
) {
    SYNC_CLIPBOARD(
        title = "Отправить буфер на ПК",
        description = "Шифрует и передаёт текст из буфера обмена на компьютер",
        requiresParam = false,
        paramHint = ""
    ),
    OPEN_HOTSPOT_SETTINGS(
        title = "Точка доступа Wi-Fi",
        description = "Открывает экран включения мобильной точки доступа",
        requiresParam = false,
        paramHint = ""
    ),
    OPEN_WIFI_SETTINGS(
        title = "Настройки Wi-Fi",
        description = "Быстрый переход к выбору сети Wi-Fi",
        requiresParam = false,
        paramHint = ""
    ),
    OPEN_BLUETOOTH_SETTINGS(
        title = "Настройки Bluetooth",
        description = "Быстрый переход к подключению Bluetooth-устройств",
        requiresParam = false,
        paramHint = ""
    ),
    OPEN_URL(
        title = "Открыть ссылку",
        description = "Открывает указанный URL в браузере на телефоне",
        requiresParam = true,
        paramHint = "https://example.com"
    ),
    LAUNCH_APP(
        title = "Запустить приложение",
        description = "Открывает приложение по имени пакета (package name)",
        requiresParam = true,
        paramHint = "org.telegram.messenger"
    ),
    SHOW_TOAST(
        title = "Показать уведомление",
        description = "Выводит всплывающую подсказку при касании метки",
        requiresParam = true,
        paramHint = "Текст уведомления"
    )
}

data class ActionStep(
    val id: String = UUID.randomUUID().toString(),
    val type: ActionStepType,
    val param: String = ""
)

data class NfcScenario(
    val id: String = UUID.randomUUID().toString(),
    val name: String,
    val tagUid: String, // пустая строка = любая метка
    val enabled: Boolean = true,
    val steps: List<ActionStep> = emptyList()
)

object ScenarioTemplates {
    fun quickSync(): NfcScenario = NfcScenario(
        name = "Быстрый обмен с ПК",
        tagUid = "",
        steps = listOf(
            ActionStep(type = ActionStepType.SYNC_CLIPBOARD),
            ActionStep(type = ActionStepType.SHOW_TOAST, param = "Буфер отправлен на ПК")
        )
    )

    fun hotspotAndSync(): NfcScenario = NfcScenario(
        name = "Точка доступа + ПК",
        tagUid = "",
        steps = listOf(
            ActionStep(type = ActionStepType.OPEN_HOTSPOT_SETTINGS),
            ActionStep(type = ActionStepType.SYNC_CLIPBOARD)
        )
    )
}

class ScenarioRepository(context: Context) {

    private val file = File(context.filesDir, "nfc_scenarios.json")

    fun loadAll(): List<NfcScenario> {
        if (!file.exists()) return emptyList()
        return runCatching {
            parseJson(file.readText(Charsets.UTF_8))
        }.getOrDefault(emptyList())
    }

    fun saveAll(scenarios: List<NfcScenario>) {
        file.writeText(toJson(scenarios), Charsets.UTF_8)
    }

    fun exportToJson(scenarios: List<NfcScenario>): String = toJson(scenarios)

    fun importFromJson(rawJson: String): Result<List<NfcScenario>> = runCatching {
        parseJson(rawJson)
    }

    private fun toJson(scenarios: List<NfcScenario>): String {
        val arr = JSONArray()
        scenarios.forEach { s ->
            val stepsArr = JSONArray()
            s.steps.forEach { step ->
                stepsArr.put(
                    JSONObject().apply {
                        put("id", step.id)
                        put("type", step.type.name)
                        put("param", step.param)
                    }
                )
            }
            arr.put(
                JSONObject().apply {
                    put("id", s.id)
                    put("name", s.name)
                    put("tagUid", s.tagUid)
                    put("enabled", s.enabled)
                    put("steps", stepsArr)
                }
            )
        }
        return arr.toString(2)
    }

    private fun parseJson(raw: String): List<NfcScenario> {
        val arr = JSONArray(raw)
        val result = mutableListOf<NfcScenario>()
        for (i in 0 until arr.length()) {
            val obj = arr.getJSONObject(i)
            val stepsArr = obj.optJSONArray("steps") ?: JSONArray()
            val steps = mutableListOf<ActionStep>()
            for (j in 0 until stepsArr.length()) {
                val st = stepsArr.getJSONObject(j)
                val type = runCatching {
                    ActionStepType.valueOf(st.getString("type"))
                }.getOrNull() ?: continue
                steps.add(
                    ActionStep(
                        id = st.optString("id", UUID.randomUUID().toString()),
                        type = type,
                        param = st.optString("param", "")
                    )
                )
            }
            result.add(
                NfcScenario(
                    id = obj.optString("id", UUID.randomUUID().toString()),
                    name = obj.getString("name"),
                    tagUid = obj.optString("tagUid", ""),
                    enabled = obj.optBoolean("enabled", true),
                    steps = steps
                )
            )
        }
        return result
    }
}
