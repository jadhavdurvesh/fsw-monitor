package com.fsw.monitor.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.fsw.monitor.MonitorViewModel
import com.fsw.monitor.core.ConnState
import com.fsw.monitor.core.Fsw
import com.fsw.monitor.core.Transport
import com.fsw.monitor.core.WifiServer

private val sT1 = ChartSeries("T1", Apple.Orange, true) { it.t1 }
private val sT2 = ChartSeries("T2", Apple.Pink, true) { it.t2 }
private val sForce = ChartSeries("Force", Apple.Blue, true) { it.force }
private val sVib = ChartSeries("Resultant", Apple.Purple, true) { it.vib }
private val sOverT1 = ChartSeries("Temperature 1", Apple.Orange, true) { it.t1 }
private val sOverT2 = ChartSeries("Temperature 2", Apple.Pink, false) { it.t2 }

@Composable
fun LiveScreen(vm: MonitorViewModel) {
    val core = vm.core
    val tick = vm.tick
    var showConnect by remember { mutableStateOf(false) }
    val last = core.samples.lastOrNull()
    val state = core.linkState
    val connected = state == ConnState.Connected

    val subtitle = when {
        core.running && last != null ->
            "Recording · ${timeText(last.t)} · ${core.samples.size} samples" + if (core.lostPackets > 0) " · ${core.lostPackets} lost" else ""
        connected && core.starting -> "Capturing baselines, keep sensors still…"
        connected -> "Connected over ${core.transportLabel} to ${core.linkName} · ready"
        state == ConnState.Connecting -> "Connecting…"
        state == ConnState.Reconnecting -> "Connection lost, reconnecting…"
        vm.wifi.listening -> "Connect over Bluetooth, or switch the ESP32 on (WiFi receiver is listening)"
        else -> "Connect to the FSW device to start"
    }
    val mask = if (core.hasStatus) core.status.sensorMask else 0
    val missing = ArrayList<String>()
    if (core.hasStatus) {
        if (mask and Fsw.BIT_ACCEL == 0) missing.add("accelerometer")
        if (mask and Fsw.BIT_LOAD == 0) missing.add("load cell")
        if (mask and Fsw.BIT_T1 == 0) missing.add("thermocouple 1")
        if (mask and Fsw.BIT_T2 == 0) missing.add("thermocouple 2")
    }

    LazyColumn(
        Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp, 8.dp, 16.dp, 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item { ScreenHeader("Live", subtitle) }

        item {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for ((label, bit) in listOf("ACC" to Fsw.BIT_ACCEL, "LOAD" to Fsw.BIT_LOAD, "T1" to Fsw.BIT_T1, "T2" to Fsw.BIT_T2))
                        Pill(label, if (!core.hasStatus) Apple.Gray else if (mask and bit != 0) Apple.Green else Apple.Red)
                }
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    if (connected || state == ConnState.Reconnecting)
                        OutlinedButton({ vm.disconnect() }, Modifier.weight(1f)) { Text("Disconnect") }
                    else
                        FilledTonalButton({ showConnect = true }, Modifier.weight(1f), enabled = state == ConnState.Disconnected) { Text("Connect") }
                    Button(
                        { vm.toggleRun() }, Modifier.weight(1f), enabled = connected && !core.starting,
                        colors = if (core.running) ButtonDefaults.buttonColors(containerColor = Apple.Red) else ButtonDefaults.buttonColors(),
                    ) { Text(if (core.running) "Stop" else if (core.starting) "Starting…" else "Start") }
                }
            }
        }

        if (connected && core.hasStatus && missing.isNotEmpty())
            item { Banner("Sensor not ready", missing.joinToString(", ") + ". The firmware needs all four sensors to start.", Apple.Orange) }
        else if (connected && core.active == Transport.Bluetooth && vm.ble.mtu in 1 until Fsw.MIN_MTU)
            item { Banner("Bluetooth packet size too small", "Negotiated MTU is ${vm.ble.mtu}; ${Fsw.MIN_MTU} is needed. Reconnect the device.", Apple.Red) }

        item {
            Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                MetricCard(Modifier.weight(1f), "Temp 1", "°C", Apple.Orange, fmt(last?.t1 ?: Double.NaN),
                    "Δ ${signed(last?.dt1 ?: Double.NaN)} · max ${fmt(core.maxT1)}", core.samples, listOf(sT1), tick)
                MetricCard(Modifier.weight(1f), "Temp 2", "°C", Apple.Pink, fmt(last?.t2 ?: Double.NaN),
                    "Δ ${signed(last?.dt2 ?: Double.NaN)} · max ${fmt(core.maxT2)}", core.samples, listOf(sT2), tick)
            }
        }
        item {
            Row(horizontalArrangement = Arrangement.spacedBy(14.dp)) {
                MetricCard(Modifier.weight(1f), "Force", "N", Apple.Blue, fmt(last?.force ?: Double.NaN),
                    "max ${fmt(core.maxForce)} N", core.samples, listOf(sForce), tick)
                MetricCard(Modifier.weight(1f), "Vibration", "m/s²", Apple.Purple, fmt(last?.vib ?: Double.NaN, 2),
                    "X ${fmt(last?.x ?: Double.NaN, 2)} Y ${fmt(last?.y ?: Double.NaN, 2)} Z ${fmt(last?.z ?: Double.NaN, 2)}",
                    core.samples, listOf(sVib), tick)
            }
        }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Temperature · last 2 minutes")
                LineChart(core.samples, listOf(sOverT1, sOverT2), tick, Modifier.fillMaxWidth().height(230.dp), windowSeconds = 120.0, unit = "°C")
            }
        }
        item {
            AppCard(Modifier.fillMaxWidth()) {
                CardTitle("Activity")
                Column(Modifier.padding(top = 8.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    if (core.events.isEmpty()) Text("Nothing yet.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    for (e in core.events.take(8))
                        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Dot(e.level.color(), 8.dp)
                            Column {
                                Text(e.message, fontSize = 13.sp)
                                Text(e.time, fontSize = 11.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                }
            }
        }
    }

    if (showConnect) ConnectSheet(vm) { showConnect = false }
}

private fun blePermissions(): Array<String> =
    if (Build.VERSION.SDK_INT >= 31) arrayOf(Manifest.permission.BLUETOOTH_SCAN, Manifest.permission.BLUETOOTH_CONNECT)
    else arrayOf(Manifest.permission.ACCESS_FINE_LOCATION)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ConnectSheet(vm: MonitorViewModel, onDismiss: () -> Unit) {
    var tab by remember { mutableIntStateOf(0) }
    ModalBottomSheet(onDismissRequest = { vm.stopScan(); onDismiss() }) {
        Column(Modifier.navigationBarsPadding().padding(bottom = 24.dp)) {
            TabRow(selectedTabIndex = tab) {
                Tab(selected = tab == 0, onClick = { tab = 0 }, text = { Text("Bluetooth") })
                Tab(selected = tab == 1, onClick = { tab = 1 }, text = { Text("WiFi") })
            }
            if (tab == 0) BluetoothTab(vm, onDismiss) else WifiTab(vm)
        }
    }
}

@Composable
private fun BluetoothTab(vm: MonitorViewModel, onDone: () -> Unit) {
    val ctx = LocalContext.current
    val perms = remember { blePermissions() }
    fun granted() = perms.all { ContextCompat.checkSelfPermission(ctx, it) == PackageManager.PERMISSION_GRANTED }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { res ->
        if (res.values.all { it }) vm.startScan() else vm.message = "Bluetooth permission is needed to find the device."
    }
    LaunchedEffect(Unit) { if (granted()) vm.startScan() else launcher.launch(perms) }
    DisposableEffect(Unit) { onDispose { vm.stopScan() } }

    Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
            Text("Nearby devices", fontWeight = FontWeight.SemiBold)
            if (vm.scanning) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
        }
        if (!vm.ble.isEnabled) Text("Bluetooth is off. Turn it on, then reopen this screen.", color = Apple.Orange, fontSize = 13.sp)
        for (d in vm.devices)
            Row(
                Modifier.fillMaxWidth().clickable { vm.connectBle(d); onDone() }.padding(vertical = 12.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(d.name.ifEmpty { "FSW Monitor" })
                Text("${d.rssi} dBm", color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 13.sp)
            }
        if (vm.devices.isEmpty())
            Text("Looking for FSW-Monitor… make sure the ESP32 is powered.", fontSize = 13.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun WifiTab(vm: MonitorViewModel) {
    vm.tick   // redraw when the WiFi state changes
    val ips = WifiServer.localAddresses()
    val wifi = vm.wifi
    Column(Modifier.padding(20.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text(
            when {
                !wifi.listening -> if (wifi.lastError.isEmpty()) "WiFi receiver is off." else wifi.lastError
                wifi.state == ConnState.Connected -> "ESP32 connected (${wifi.remoteAddress})."
                else -> "Listening on port ${wifi.port}. Waiting for the ESP32 to send data…"
            },
        )
        Text("Put this phone's address in the firmware (SERVER_IP):", fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(
            if (ips.isEmpty()) "No network found" else ips.joinToString("   ") + "   (port ${wifi.port})",
            fontFamily = FontFamily.Monospace,
        )
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
            Text("Receive over WiFi")
            Switch(checked = wifi.listening, onCheckedChange = { if (it) vm.startWifi() else vm.stopWifi() })
        }
        Text(
            "The ESP32 and this phone must be on the same WiFi. If the ESP32 joins this phone's hotspot, use the hotspot address shown above. " +
                "No separate server is needed. Keep the app open while recording.",
            fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}
