package com.fsw.monitor.ui

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fsw.monitor.MonitorViewModel
import com.fsw.monitor.core.Analysis
import com.fsw.monitor.core.Sample
import kotlin.math.abs

private val aGrad = ChartSeries("T1 − T2", Apple.Teal, true) { it.gradient }
private val aR1 = ChartSeries("T1", Apple.Orange) { it.rate1 }
private val aR2 = ChartSeries("T2", Apple.Pink) { it.rate2 }

@Composable
fun AnalysisScreen(vm: MonitorViewModel) {
    val core = vm.core
    val tick = vm.tick
    val l = core.viewSamples
    val dur = if (l.isNotEmpty()) l[l.size - 1].t - l[0].t else 0.0

    val rows = ArrayList<Pair<String, List<String>>>()
    fun add(name: String, unit: String, d: Int, sel: (Sample) -> Double) {
        val st = Analysis.compute(l, 0, sel)
        val cells = if (st.n == 0) List(6) { "—" }
        else listOf(fmt(st.min, d), fmt(st.max, d), fmt(st.mean, d), fmt(st.rms, d), fmt(st.std, d), timeText(st.peakAt))
        rows.add(Pair("$name ($unit)", cells))
    }
    add("Temp 1", "°C", 1) { it.t1 }; add("Temp 2", "°C", 1) { it.t2 }
    add("ΔT1", "°C", 1) { it.dt1 }; add("ΔT2", "°C", 1) { it.dt2 }
    add("Force", "N", 1) { it.force }; add("Vibration", "m/s²", 2) { it.vib }
    add("Accel X", "m/s²", 2) { it.x }; add("Accel Y", "m/s²", 2) { it.y }; add("Accel Z", "m/s²", 2) { it.z }

    val insights = ArrayList<Pair<String, String>>()
    if (l.isNotEmpty()) {
        val last = l[l.size - 1]
        val r1 = Analysis.compute(l, 0) { it.rate1 }
        val r2 = Analysis.compute(l, 0) { it.rate2 }
        val g = Analysis.compute(l, 0) { it.gradient }
        val from = Analysis.lowerBound(l, last.t - 30)
        val f30 = Analysis.compute(l, from) { it.force }
        val v30 = Analysis.compute(l, from) { it.vib }
        insights.add("T1 heating rate now" to "${signed(last.rate1, 2)} °C/s")
        insights.add("T1 peak heating rate" to "${fmt(r1.max, 2)} °C/s")
        insights.add("T2 heating rate now" to "${signed(last.rate2, 2)} °C/s")
        insights.add("T2 peak heating rate" to "${fmt(r2.max, 2)} °C/s")
        insights.add("Gradient T1 − T2 now" to "${signed(last.gradient)} °C")
        insights.add("Largest gradient (abs)" to "${fmt(if (g.n > 0) maxOf(abs(g.max), abs(g.min)) else Double.NaN)} °C")
        val cv = if (f30.n > 2 && abs(f30.mean) > 0.5) f30.std / abs(f30.mean) * 100 else Double.NaN
        insights.add("Force variation, last 30 s (CV)" to if (cv.isFinite()) "${fmt(cv)} %" else "—")
        insights.add("Vibration RMS, last 30 s" to "${fmt(v30.rms, 2)} m/s²")
        insights.add("Mean force over session" to "${fmt(Analysis.compute(l, 0) { it.force }.mean)} N")
    }

    LazyColumn(
        Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp, 8.dp, 16.dp, 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item { ScreenHeader("Analysis", if (core.reviewMode) "Saved session · ${core.reviewName}" else "Live session") }
        if (core.reviewMode) item { Button({ core.exitReview() }) { Text("Back to live") } }

        item {
            Column(verticalArrangement = Arrangement.spacedBy(14.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                    Tile("Duration", if (l.isEmpty()) "—" else timeText(dur), Modifier.weight(1f))
                    Tile("Samples", l.size.toString(), Modifier.weight(1f))
                }
                Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                    Tile("Sample rate", if (dur > 1) "${fmt((l.size - 1) / dur)} Hz" else "—", Modifier.weight(1f))
                    Tile("Packets lost", if (core.reviewMode) "—" else core.lostPackets.toString(), Modifier.weight(1f))
                }
            }
        }

        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Channel statistics")
                Column(Modifier.horizontalScroll(rememberScrollState()).padding(top = 8.dp)) {
                    val heads = listOf("Min", "Max", "Mean", "RMS", "σ", "Peak at")
                    Row {
                        Text("Channel", Modifier.width(120.dp), fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        for (h in heads) Text(h, Modifier.width(66.dp), fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    for ((name, cells) in rows)
                        Row(Modifier.padding(vertical = 6.dp)) {
                            Text(name, Modifier.width(120.dp), fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                            for (c in cells) Text(c, Modifier.width(66.dp), fontSize = 13.sp)
                        }
                }
            }
        }

        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Insights")
                Column(Modifier.padding(top = 6.dp)) {
                    if (insights.isEmpty()) Text("Run an experiment to see insights.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    for ((k, v) in insights)
                        Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(k, Modifier.weight(1f), fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            Text(v, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                        }
                }
            }
        }

        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Thermal gradient T1 − T2 (°C)")
                LineChart(l, listOf(aGrad), tick, Modifier.fillMaxWidth().height(230.dp), windowSeconds = 0.0, unit = "°C")
            }
        }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Heating rate (°C / s)")
                LineChart(l, listOf(aR1, aR2), tick, Modifier.fillMaxWidth().height(230.dp), windowSeconds = 0.0, unit = "°C/s", decimals = 2)
            }
        }

        item { AlarmCard(vm) }
    }
}

@Composable
private fun Tile(title: String, value: String, modifier: Modifier) {
    AppCard(modifier) {
        CardTitle(title)
        Text(value, fontSize = 26.sp, fontWeight = FontWeight.Light, modifier = Modifier.padding(top = 2.dp))
    }
}

@Composable
private fun AlarmCard(vm: MonitorViewModel) {
    val s = vm.core.settings
    var on by remember { mutableStateOf(s.alarmsEnabled) }
    AppCard(Modifier.fillMaxWidth()) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
            CardTitle("Alarm limits")
            Switch(checked = on, onCheckedChange = { on = it; s.alarmsEnabled = it; vm.core.saveSettingsNow() })
        }
        Text("An alert is logged when a channel goes over its limit. 0 = off.", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Column(Modifier.padding(top = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                LimitField("Max T1 (°C)", s.maxT1, Modifier.weight(1f)) { s.maxT1 = it; vm.core.saveSettingsNow() }
                LimitField("Max T2 (°C)", s.maxT2, Modifier.weight(1f)) { s.maxT2 = it; vm.core.saveSettingsNow() }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                LimitField("Max force (N)", s.maxForce, Modifier.weight(1f)) { s.maxForce = it; vm.core.saveSettingsNow() }
                LimitField("Max vib (m/s²)", s.maxVib, Modifier.weight(1f)) { s.maxVib = it; vm.core.saveSettingsNow() }
            }
        }
    }
}

@Composable
private fun LimitField(label: String, value: Double, modifier: Modifier, onValue: (Double) -> Unit) {
    var text by remember { mutableStateOf(if (value == 0.0) "0" else value.toString()) }
    OutlinedTextField(
        value = text, onValueChange = { text = it; onValue(it.toDoubleOrNull()?.coerceAtLeast(0.0) ?: 0.0) },
        label = { Text(label) }, singleLine = true, modifier = modifier,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
    )
}
