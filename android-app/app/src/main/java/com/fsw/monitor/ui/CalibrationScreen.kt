package com.fsw.monitor.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fsw.monitor.MonitorViewModel
import com.fsw.monitor.core.CalChannel
import com.fsw.monitor.core.ConnState
import com.fsw.monitor.core.Sample
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private class Capture(val mean: Double, val sd: Double, val n: Int)

@Composable
fun CalibrationScreen(vm: MonitorViewModel) {
    val core = vm.core
    vm.tick
    val connected = core.isConnected
    LazyColumn(
        Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp, 8.dp, 16.dp, 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                ScreenHeader("Calibration")
                Button(
                    { vm.toggleRun() }, enabled = connected && !core.starting,
                    colors = if (core.running) ButtonDefaults.buttonColors(containerColor = Apple.Red) else ButtonDefaults.buttonColors(),
                ) { Text(if (core.running) "Stop" else if (core.starting) "Starting…" else "Start") }
            }
            Text(
                if (!connected) "Connect to the device on the Live screen first."
                else if (core.running) "Streaming: you can capture calibration points now."
                else "Press Start to stream live readings, then capture your reference points.",
                fontSize = 14.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                Text(
                    "Hold the sensor at a known condition, type the true reference value, press Capture (averages about 4 s of raw readings). " +
                        "Repeat at a second condition, then Apply 2-point. Temperature: ice bath (0 °C) and boiling water or a reference thermometer. " +
                        "Force: no load (0 N) and a known weight (mass × 9.81). The calibration is applied in this app to every new sample and kept with a history. " +
                        "The ESP32 firmware is not changed. The firmware re-zeroes force at every Start, so capture the no-load point after Start.",
                    fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
        item { CalCard(vm, CalChannel.T1, "°C", Apple.Orange, { it.rawT1 }, { it.t1 }) }
        item { CalCard(vm, CalChannel.T2, "°C", Apple.Pink, { it.rawT2 }, { it.t2 }) }
        item { CalCard(vm, CalChannel.FORCE, "N", Apple.Blue, { it.rawForce }, { it.force }) }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Calibration history")
                val fmtDate = remember { SimpleDateFormat("dd MMM yyyy HH:mm", Locale.ENGLISH) }
                Column(Modifier.padding(top = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (vm.calibration.history.isEmpty()) Text("No calibrations yet.", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    for (h in vm.calibration.history.take(40))
                        Text(
                            "${fmtDate.format(Date(h.whenMs))}  ${h.channel}  ${h.method}\ny = ${fmt(h.gain, 4)}·x ${if (h.offset < 0) "−" else "+"} ${fmt(kotlin.math.abs(h.offset), 3)}",
                            fontFamily = FontFamily.Monospace, fontSize = 11.sp,
                        )
                }
            }
        }
    }
}

@Composable
private fun CalCard(vm: MonitorViewModel, ch: CalChannel, unit: String, accent: Color, raw: (Sample) -> Double, cal: (Sample) -> Double) {
    val core = vm.core
    val c = vm.calibration.get(ch)
    var refA by remember { mutableStateOf("") }
    var refB by remember { mutableStateOf("") }
    var capA by remember { mutableStateOf<Capture?>(null) }
    var capB by remember { mutableStateOf<Capture?>(null) }
    var msg by remember { mutableStateOf("") }
    val fmtDate = remember { SimpleDateFormat("dd MMM yyyy HH:mm", Locale.ENGLISH) }

    fun window(): Capture? {
        var sum = 0.0; var sq = 0.0; var n = 0
        var i = core.samples.size - 1
        while (i >= 0 && n < 8) {
            val v = raw(core.samples[i]); i--
            if (!v.isFinite()) continue
            sum += v; sq += v * v; n++
        }
        if (n == 0) return null
        val mean = sum / n
        return Capture(mean, Math.sqrt(maxOf(0.0, sq / n - mean * mean)), n)
    }

    fun capture(): Capture? {
        if (!core.running) { msg = "Start streaming first: captures use the live raw readings."; return null }
        val w = window()
        if (w == null || w.n < 4) { msg = "Not enough data yet. Wait a few seconds and capture again."; return null }
        msg = ""
        return w
    }

    AppCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Dot(accent, 9.dp); CardTitle(ch.label)
        }
        Text(
            if (c.isCalibrated) "Calibrated ${fmtDate.format(Date(c.updatedMs ?: 0L))} · ${c.method}" else "Factory default (not calibrated)",
            fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text("y = ${fmt(c.gain, 4)}·x ${if (c.offset < 0) "−" else "+"} ${fmt(kotlin.math.abs(c.offset), 3)}", fontFamily = FontFamily.Monospace, fontSize = 13.sp)

        val last = core.samples.lastOrNull()
        Row(Modifier.fillMaxWidth().padding(vertical = 12.dp), horizontalArrangement = Arrangement.SpaceBetween) {
            Readout("Raw", if (core.running && last != null) "${fmt(raw(last), 2)} $unit" else "—")
            Readout("Calibrated", if (core.running && last != null) "${fmt(cal(last), 2)} $unit" else "—")
            val w = if (core.running) window() else null
            Readout("Noise σ (4 s)", if (w != null && w.n >= 3) fmt(w.sd, 2) else "—")
        }

        PointRow("Point A", unit, refA, { refA = it }, capA) { capture()?.let { capA = it } }
        Column(Modifier.padding(top = 10.dp)) { PointRow("Point B", unit, refB, { refB = it }, capB) { capture()?.let { capB = it } } }

        Row(Modifier.fillMaxWidth().padding(top = 14.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button({
                val a = capA; val b = capB
                val ra = refA.toDoubleOrNull(); val rb = refB.toDoubleOrNull()
                if (a == null || b == null) { msg = "Capture both points before applying." }
                else if (ra == null || rb == null) { msg = "Enter both reference values." }
                else {
                    val r = vm.calibration.twoPoint(a.mean, ra, b.mean, rb)
                    if (!r.ok) msg = r.error
                    else {
                        vm.calibration.commit(ch, "2-point", r.gain, r.offset, "A: raw ${fmt(a.mean, 3)} = ref ${fmt(ra, 3)}; B: raw ${fmt(b.mean, 3)} = ref ${fmt(rb, 3)}")
                        msg = "Applied: y = ${fmt(r.gain, 4)}·x ${if (r.offset < 0) "−" else "+"} ${fmt(kotlin.math.abs(r.offset), 3)}"
                    }
                }
            }) { Text("Apply 2-point") }
            FilledTonalButton({
                val a = capA; val ra = refA.toDoubleOrNull()
                if (a == null) msg = "Capture Point A first."
                else if (ra == null) msg = "Enter the reference value for Point A."
                else {
                    val off = ra - c.gain * a.mean
                    vm.calibration.commit(ch, "Zero (offset only)", c.gain, off, "A: raw ${fmt(a.mean, 3)} = ref ${fmt(ra, 3)}")
                    msg = "Offset set to ${fmt(off, 3)} $unit."
                }
            }) { Text("Zero only") }
            OutlinedButton({ vm.calibration.reset(ch); capA = null; capB = null; msg = "Reset to factory default (gain 1, offset 0)." }) { Text("Reset") }
        }
        if (msg.isNotEmpty()) Text(msg, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp), color = MaterialTheme.colorScheme.primary)
    }
}

@Composable
private fun Readout(title: String, value: String) {
    Column {
        Text(title, fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, fontSize = 18.sp, fontWeight = FontWeight.Light)
    }
}

@Composable
private fun PointRow(title: String, unit: String, ref: String, onRef: (String) -> Unit, cap: Capture?, onCapture: () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        CardTitle(title)
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            OutlinedTextField(
                value = ref, onValueChange = onRef, label = { Text("Reference ($unit)") }, singleLine = true,
                modifier = Modifier.weight(1f), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
            )
            FilledTonalButton(onCapture) { Text("Capture") }
        }
        Text(
            if (cap == null) "Not captured" else "Raw ${fmt(cap.mean, 2)} ± ${fmt(cap.sd, 2)} $unit (${cap.n} samples)",
            fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}
