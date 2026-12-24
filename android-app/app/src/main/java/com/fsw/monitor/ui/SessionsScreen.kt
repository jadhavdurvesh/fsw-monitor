package com.fsw.monitor.ui

import android.content.Intent
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.FileProvider
import com.fsw.monitor.MonitorViewModel
import com.fsw.monitor.core.Analysis
import com.fsw.monitor.core.SessionFile
import java.io.File

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SessionsScreen(vm: MonitorViewModel, onOpenAnalysis: () -> Unit) {
    val files = remember(vm.sessionsVersion) { vm.repo.list() }
    var selected by remember { mutableStateOf<SessionFile?>(null) }
    var autoSave by remember { mutableStateOf(vm.core.settings.autoSave) }

    LazyColumn(
        Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp, 8.dp, 16.dp, 24.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        item { ScreenHeader("Sessions", "Every run is saved automatically as a CSV file") }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                    Text("Auto-save runs")
                    Switch(checked = autoSave, onCheckedChange = { autoSave = it; vm.core.settings.autoSave = it; vm.core.saveSettingsNow() })
                }
            }
        }
        if (files.isEmpty()) item {
            Text("No saved sessions yet. Run an experiment and it will appear here.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        items(files.size) { i ->
            val f = files[i]
            AppCard(Modifier.fillMaxWidth().clickable { selected = f }) {
                Text(f.title, fontWeight = FontWeight.SemiBold)
                Text("${f.name} · ${f.sizeBytes / 1024} KB", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }

    selected?.let { f -> SessionSheet(vm, f, onClose = { selected = null }, onOpenAnalysis = onOpenAnalysis) }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SessionSheet(vm: MonitorViewModel, f: SessionFile, onClose: () -> Unit, onOpenAnalysis: () -> Unit) {
    val ctx = LocalContext.current
    var confirmDelete by remember { mutableStateOf(false) }
    val lines = remember(f.path) {
        try {
            val l = vm.repo.load(f.path)
            if (l.isEmpty()) listOf("Empty or unreadable file.")
            else {
                val out = ArrayList<String>()
                out.add("Duration ${timeText(l[l.size - 1].t - l[0].t)} · ${l.size} samples")
                fun peak(label: String, unit: String, d: Int, sel: (com.fsw.monitor.core.Sample) -> Double) {
                    val st = Analysis.compute(l, 0, sel)
                    if (st.n > 0) out.add("$label: max ${fmt(st.max, d)} $unit at ${timeText(st.peakAt)} · mean ${fmt(st.mean, d)} $unit")
                }
                peak("Temperature 1", "°C", 1) { it.t1 }; peak("Temperature 2", "°C", 1) { it.t2 }
                peak("Force", "N", 1) { it.force }; peak("Vibration", "m/s²", 2) { it.vib }
                out
            }
        } catch (e: Exception) { listOf("Could not read file: ${e.message}") }
    }

    ModalBottomSheet(onDismissRequest = onClose) {
        Column(Modifier.navigationBarsPadding().padding(20.dp, 0.dp, 20.dp, 24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(f.title, fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
            Text(f.name, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
            for (l in lines) Text(l, fontSize = 14.sp)
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button({ vm.core.loadReview(f.path); onClose(); onOpenAnalysis() }) { Text("Review") }
                OutlinedButton({
                    val uri = FileProvider.getUriForFile(ctx, "${ctx.packageName}.files", File(f.path))
                    val send = Intent(Intent.ACTION_SEND).apply {
                        type = "text/csv"; putExtra(Intent.EXTRA_STREAM, uri); addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    }
                    ctx.startActivity(Intent.createChooser(send, "Share session"))
                }) { Text("Share") }
                OutlinedButton({ confirmDelete = true }) { Text("Delete") }
            }
        }
    }

    if (confirmDelete) AlertDialog(
        onDismissRequest = { confirmDelete = false },
        title = { Text("Delete this session?") },
        text = { Text("${f.title}\nThis cannot be undone.") },
        confirmButton = { TextButton({ vm.deleteSession(f.path); confirmDelete = false; onClose() }) { Text("Delete") } },
        dismissButton = { TextButton({ confirmDelete = false }) { Text("Cancel") } },
    )
}
