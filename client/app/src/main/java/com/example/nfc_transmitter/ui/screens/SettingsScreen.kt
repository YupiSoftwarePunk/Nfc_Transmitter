package com.example.nfc_transmitter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

@Composable
fun SettingsScreen(
    tagUidFilter: String,
    onTagUidFilterChange: (String) -> Unit,
    autoHotspotEnabled: Boolean,
    onAutoHotspotChange: (Boolean) -> Unit,
    modifier: Modifier = Modifier
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp)
    ) {
        Text(
            text = "Настройки",
            style = MaterialTheme.typography.headlineMedium
        )

        OutlinedTextField(
            value = tagUidFilter,
            onValueChange = onTagUidFilterChange,
            label = { Text("UID NFC-метки (опционально)") },
            placeholder = { Text("Например: 04:A3:BC:11") },
            singleLine = true,
            modifier = Modifier.fillMaxWidth()
        )

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = "Точка доступа Wi-Fi",
                    style = MaterialTheme.typography.titleMedium
                )
                Text(
                    text = "Автоматически включать при касании метки",
                    style = MaterialTheme.typography.bodySmall
                )
            }
            Switch(
                checked = autoHotspotEnabled,
                onCheckedChange = onAutoHotspotChange
            )
        }
    }
}
