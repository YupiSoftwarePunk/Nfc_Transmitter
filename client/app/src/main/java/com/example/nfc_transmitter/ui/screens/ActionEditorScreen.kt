package com.example.nfc_transmitter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.example.nfc_transmitter.data.ActionStep
import com.example.nfc_transmitter.data.ActionStepType
import com.example.nfc_transmitter.data.NfcScenario

@Composable
fun ActionEditorScreen(
    scenarios: List<NfcScenario>,
    onScenariosChange: (List<NfcScenario>) -> Unit,
    onExportJson: () -> Unit,
    onImportJson: (String) -> Unit,
    modifier: Modifier = Modifier
) {
    var importText by remember { mutableStateOf("") }
    var showImport by remember { mutableStateOf(false) }

    Column(
        modifier = modifier
            .fillMaxSize()
            .imePadding()
            .padding(horizontal = 16.dp, vertical = 20.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = "Сценарии NFC",
                style = MaterialTheme.typography.headlineMedium,
                fontWeight = FontWeight.Bold
            )
            Button(
                onClick = {
                    val created = NfcScenario(
                        name = "Сценарий ${scenarios.size + 1}",
                        tagUid = "",
                        steps = listOf(ActionStep(type = ActionStepType.SYNC_CLIPBOARD))
                    )
                    onScenariosChange(scenarios + created)
                },
                shape = RoundedCornerShape(12.dp)
            ) {
                Icon(Icons.Default.Add, contentDescription = null)
                Spacer(modifier = Modifier.width(4.dp))
                Text("Добавить")
            }
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            OutlinedButton(
                onClick = onExportJson,
                modifier = Modifier.weight(1f),
                shape = RoundedCornerShape(10.dp)
            ) {
                Text("Экспорт JSON", maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            OutlinedButton(
                onClick = { showImport = !showImport },
                modifier = Modifier.weight(1f),
                shape = RoundedCornerShape(10.dp)
            ) {
                Text("Импорт JSON", maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }

        if (showImport) {
            OutlinedTextField(
                value = importText,
                onValueChange = { importText = it },
                label = { Text("Вставьте JSON сценариев") },
                modifier = Modifier.fillMaxWidth(),
                maxLines = 4
            )
            Button(
                onClick = {
                    if (importText.isNotBlank()) {
                        onImportJson(importText)
                        importText = ""
                        showImport = false
                    }
                },
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(10.dp)
            ) {
                Text("Применить импорт")
            }
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            items(scenarios, key = { it.id }) { scenario ->
                ScenarioCard(
                    scenario = scenario,
                    onUpdate = { updated ->
                        onScenariosChange(scenarios.map { if (it.id == updated.id) updated else it })
                    },
                    onDelete = {
                        onScenariosChange(scenarios.filterNot { it.id == scenario.id })
                    }
                )
            }
        }
    }
}

@Composable
private fun ScenarioCard(
    scenario: NfcScenario,
    onUpdate: (NfcScenario) -> Unit,
    onDelete: () -> Unit
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp)
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = if (scenario.enabled) "Активен" else "Отключён",
                    style = MaterialTheme.typography.labelLarge,
                    color = if (scenario.enabled) {
                        MaterialTheme.colorScheme.primary
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    }
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Switch(
                        checked = scenario.enabled,
                        onCheckedChange = { onUpdate(scenario.copy(enabled = it)) }
                    )
                    IconButton(onClick = onDelete) {
                        Icon(Icons.Default.Delete, contentDescription = "Удалить сценарий")
                    }
                }
            }

            OutlinedTextField(
                value = scenario.name,
                onValueChange = { onUpdate(scenario.copy(name = it)) },
                label = { Text("Название сценария") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
            )

            OutlinedTextField(
                value = scenario.tagUid,
                onValueChange = { onUpdate(scenario.copy(tagUid = it.trim())) },
                label = { Text("UID метки (пусто = любая)") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
            )

            HorizontalDivider()

            Text(
                text = "Шаги (${scenario.steps.size}):",
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.SemiBold
            )

            scenario.steps.forEachIndexed { index, step ->
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = "${index + 1}. ${step.type.title}",
                            style = MaterialTheme.typography.bodyMedium,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f)
                        )
                        IconButton(
                            onClick = {
                                if (index > 0) {
                                    val mutable = scenario.steps.toMutableList()
                                    val item = mutable.removeAt(index)
                                    mutable.add(index - 1, item)
                                    onUpdate(scenario.copy(steps = mutable))
                                }
                            },
                            enabled = index > 0
                        ) {
                            Icon(Icons.Default.KeyboardArrowUp, contentDescription = "Вверх")
                        }
                        IconButton(
                            onClick = {
                                if (index < scenario.steps.lastIndex) {
                                    val mutable = scenario.steps.toMutableList()
                                    val item = mutable.removeAt(index)
                                    mutable.add(index + 1, item)
                                    onUpdate(scenario.copy(steps = mutable))
                                }
                            },
                            enabled = index < scenario.steps.lastIndex
                        ) {
                            Icon(Icons.Default.KeyboardArrowDown, contentDescription = "Вниз")
                        }
                        IconButton(
                            onClick = {
                                onUpdate(scenario.copy(steps = scenario.steps.filterNot { it.id == step.id }))
                            }
                        ) {
                            Icon(Icons.Default.Delete, contentDescription = "Удалить шаг")
                        }
                    }

                    if (step.type.requiresParam) {
                        OutlinedTextField(
                            value = step.param,
                            onValueChange = { newParam ->
                                onUpdate(
                                    scenario.copy(
                                        steps = scenario.steps.map {
                                            if (it.id == step.id) it.copy(param = newParam) else it
                                        }
                                    )
                                )
                            },
                            label = { Text(step.type.paramHint) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                }
            }

            Spacer(modifier = Modifier.height(2.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                ActionStepType.entries.forEach { type ->
                    OutlinedButton(
                        onClick = {
                            onUpdate(scenario.copy(steps = scenario.steps + ActionStep(type = type)))
                        },
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(10.dp)
                    ) {
                        Text(
                            text = "+ ${type.title.substringBefore(" ")}",
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }
            }
        }
    }
}
