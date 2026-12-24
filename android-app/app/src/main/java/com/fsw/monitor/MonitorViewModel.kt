package com.fsw.monitor

import android.app.Application
import android.content.Context
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import com.fsw.monitor.core.CalibrationStore
import com.fsw.monitor.core.FileSessionRepo
import com.fsw.monitor.core.KeyValueStore
import com.fsw.monitor.core.Level
import com.fsw.monitor.core.MonitorCore
import com.fsw.monitor.core.SettingsStore
import com.fsw.monitor.core.Transport
import com.fsw.monitor.core.WifiServer
import com.fsw.monitor.link.BleClient
import com.fsw.monitor.link.FoundDevice
import java.io.File

/** Connects the Android pieces (Bluetooth, WiFi server, storage) to MonitorCore. Everything runs on the main thread. */
class MonitorViewModel(app: Application) : AndroidViewModel(app) {
    private val main = Handler(Looper.getMainLooper())
    private val prefs = app.getSharedPreferences("fsw", Context.MODE_PRIVATE)
    private val kv = object : KeyValueStore {
        override fun get(key: String): String? = prefs.getString(key, null)
        override fun put(key: String, value: String) { prefs.edit().putString(key, value).apply() }
    }
    private val settingsStore = SettingsStore(kv)

    val settings = settingsStore.load()
    val calibration = CalibrationStore(kv)
    val repo = FileSessionRepo(File(app.getExternalFilesDir(null) ?: app.filesDir, "sessions"))
    val ble = BleClient(app)
    val wifi = WifiServer()

    /** Changes on every update. Screens read it so they redraw when the data changes. */
    var tick by mutableIntStateOf(0); private set
    var sessionsVersion by mutableIntStateOf(0); private set
    var scanning by mutableStateOf(false); private set
    var message by mutableStateOf<String?>(null)
    val devices = mutableStateListOf<FoundDevice>()

    val core = MonitorCore(
        settings, { settingsStore.save(settings) }, calibration, repo,
        sendBle = { ble.send(it) }, sendWifi = { wifi.send(it) },
        schedule = { ms, r -> main.postDelayed(Runnable { r() }, ms) },
    )

    init {
        core.onChange = { tick++ }
        core.onAlarm = { message = it }
        core.onSessionSaved = { sessionsVersion++ }
        calibration.onChanged = { tick++ }
        calibration.onCloud = { core.cloud.onCalibrationChanged(it) }

        ble.onTelemetry = { core.onTelemetry(it, Transport.Bluetooth) }
        ble.onStatus = { core.onStatus(it, Transport.Bluetooth) }
        ble.onConnection = { st, msg -> core.bleName = ble.deviceName; core.bleMtu = ble.mtu; core.onBleConnection(st, msg) }
        ble.onScanning = { scanning = it }
        ble.onDeviceFound = { f ->
            val i = devices.indexOfFirst { it.address == f.address }
            if (i >= 0) devices[i] = f else devices.add(f)
        }

        // the WiFi server calls back on its own threads, so move to the main thread first
        wifi.onTelemetry = { r -> main.post { core.onTelemetry(r, Transport.Wifi) } }
        wifi.onStatus = { s -> main.post { core.onStatus(s, Transport.Wifi) } }
        wifi.onConnection = { st, msg -> main.post { core.wifiRemote = wifi.remoteAddress; core.onWifiConnection(st, msg) } }
        if (settings.wifiEnabled) startWifi()
    }

    // ------------------------------------------------------------------ actions
    fun toggleRun() = core.toggleRun()

    fun startScan() { devices.clear(); ble.startScan() }
    fun stopScan() = ble.stopScan()
    fun connectBle(d: FoundDevice) = ble.connect(d.address, d.name)

    fun disconnect() {
        if (core.active == Transport.Wifi) stopWifi() else ble.disconnect()
    }

    fun startWifi(): Boolean {
        settings.wifiEnabled = true; core.saveSettingsNow()
        val ok = wifi.start(settings.wifiPort)
        if (ok) {
            val ips = WifiServer.localAddresses()
            core.log("WiFi receiver ready on port ${wifi.port}" + if (ips.isNotEmpty()) " (this phone: ${ips.joinToString(", ")})." else ".", Level.BLUE)
        } else core.log(wifi.lastError, Level.RED)
        tick++
        return ok
    }

    fun stopWifi() {
        settings.wifiEnabled = false; core.saveSettingsNow()
        wifi.stop()
        core.log("WiFi receiver stopped.", Level.GRAY)
        tick++
    }

    fun deleteSession(path: String) { repo.delete(path); sessionsVersion++ }

    override fun onCleared() {
        wifi.stop()
        ble.disconnect()
    }
}
