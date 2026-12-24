package com.fsw.monitor.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.fsw.monitor.MonitorViewModel

private val gT1 = ChartSeries("Temperature 1", Apple.Orange, true) { it.t1 }
private val gT2 = ChartSeries("Temperature 2", Apple.Pink) { it.t2 }
private val gD1 = ChartSeries("ΔT1", Apple.Orange) { it.dt1 }
private val gD2 = ChartSeries("ΔT2", Apple.Pink) { it.dt2 }
private val gF = ChartSeries("Force", Apple.Blue, true) { it.force }
private val gV = ChartSeries("Resultant", Apple.Purple) { it.vib }
private val gX = ChartSeries("X", Apple.Teal) { it.x }
private val gY = ChartSeries("Y", Apple.Green) { it.y }
private val gZ = ChartSeries("Z", Apple.Yellow) { it.z }

@Composable
fun GraphsScreen(vm: MonitorViewModel) {
    val core = vm.core
    val tick = vm.tick
    val windows = listOf("30 s" to 30.0, "2 min" to 120.0, "10 min" to 600.0, "All" to 0.0)
    var idx by rememberSaveable { mutableIntStateOf(1) }
    var frozen by remember { mutableStateOf<Double?>(null) }
    val data = core.viewSamples
    val win = windows[idx].second

    LazyColumn(
        Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp, 8.dp, 16.dp, 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item { ScreenHeader("Graphs", if (core.reviewMode) "Saved session · ${core.reviewName}" else "Touch and hold a chart to read values") }
        if (core.reviewMode) item {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                Button({ core.exitReview() }) { Text("Back to live") }
            }
        }
        item {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                windows.forEachIndexed { i, (label, _) ->
                    FilterChip(selected = idx == i, onClick = { idx = i }, label = { Text(label) })
                }
                FilterChip(
                    selected = frozen != null,
                    onClick = { frozen = if (frozen == null) data.lastOrNull()?.t else null },
                    label = { Text(if (frozen != null) "Resume" else "Pause") },
                )
            }
        }
        item { ChartCard("Temperature (°C)", data, listOf(gT1, gT2), tick, win, "°C", 1, frozen) }
        item { ChartCard("Change from baseline (°C)", data, listOf(gD1, gD2), tick, win, "°C", 1, frozen) }
        item { ChartCard("Force (N)", data, listOf(gF), tick, win, "N", 1, frozen) }
        item { ChartCard("Vibration (m/s²)", data, listOf(gV, gX, gY, gZ), tick, win, "m/s²", 2, frozen) }
    }
}

@Composable
fun ChartCard(
    title: String, data: List<com.fsw.monitor.core.Sample>, series: List<ChartSeries>, tick: Int,
    window: Double, unit: String, decimals: Int, frozen: Double?,
) {
    AppCard(Modifier.fillMaxWidth()) {
        CardTitle(title)
        LineChart(data, series, tick, Modifier.fillMaxWidth().height(250.dp), window, false, unit, decimals, frozen)
    }
}
