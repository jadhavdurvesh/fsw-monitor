package com.fsw.monitor.core

import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

enum class Level { GRAY, GREEN, ORANGE, RED, BLUE }
class EventItem(val time: String, val message: String, val level: Level)

/**
 * All the app logic, with no Android classes so it can be unit tested.
 * Everything must be called from ONE thread (the Android main thread).
 * Bluetooth and WiFi both feed the same functions, and only the active one is used,
 * so a reading is never counted twice.
 */
class MonitorCore(
    val settings: Settings,
    private val saveSettings: () -> Unit,
    val calibration: CalibrationStore,
    private val sessions: SessionRepo,
    private val sendBle: (Byte) -> Boolean,
    private val sendWifi: (Byte) -> Boolean,
    private val schedule: (Long, () -> Unit) -> Unit,
    private val clock: () -> Long = { System.currentTimeMillis() },
) {
    val samples = ArrayList<Sample>()
    var reviewSamples: List<Sample> = emptyList(); private set
    var reviewMode = false; private set
    var reviewName = ""; private set
    val viewSamples: List<Sample> get() = if (reviewMode) reviewSamples else samples

    var running = false; private set
    var starting = false; private set
    var status = DeviceStatus(); private set
    var hasStatus = false; private set
    var lostPackets = 0; private set
    var sessionStartMs = 0L; private set
    var maxT1 = 0.0; private set
    var maxT2 = 0.0; private set
    var maxDt1 = 0.0; private set
    var maxDt2 = 0.0; private set
    var maxForce = 0.0; private set
    var maxVib = 0.0; private set

    val events = ArrayList<EventItem>()       // newest first

    // connection details filled in by the Android layer
    var bleState = ConnState.Disconnected
    var bleName = ""
    var bleMtu = 0
    var wifiState = ConnState.Disconnected
    var wifiRemote = ""
    var active = Transport.None; private set

    var cloud: CloudSync = NoCloudSync
    var onChange: (() -> Unit)? = null
    var onAlarm: ((String) -> Unit)? = null
    var onSessionSaved: (() -> Unit)? = null

    private var sessionActive = false
    private var haveSeq = false
    private var lastSeq = 0
    private val alarmsOn = HashSet<String>()

    val isConnected get() = active != Transport.None
    val linkState: ConnState get() = when (active) {
        Transport.Wifi -> ConnState.Connected
        Transport.Bluetooth -> bleState
        Transport.None -> if (bleState == ConnState.Connecting || bleState == ConnState.Reconnecting) bleState else ConnState.Disconnected
    }
    val transportLabel get() = when (active) { Transport.Wifi -> "WiFi"; Transport.Bluetooth -> "Bluetooth"; else -> "" }
    val linkName get() = when (active) { Transport.Wifi -> "ESP32 (WiFi)"; Transport.Bluetooth -> bleName; else -> "" }

    private fun changed() { onChange?.invoke() }

    fun log(message: String, level: Level = Level.GRAY) {
        val t = SimpleDateFormat("HH:mm:ss", Locale.ROOT).format(Date(clock()))
        events.add(0, EventItem(t, message, level))
        while (events.size > 200) events.removeAt(events.size - 1)
        changed()
    }

    fun saveSettingsNow() = saveSettings()

    // ------------------------------------------------------------ commands
    private fun send(c: Byte) = when (active) {
        Transport.Bluetooth -> sendBle(c)
        Transport.Wifi -> sendWifi(c)
        Transport.None -> false
    }

    fun toggleRun() {
        if (!isConnected) return
        if (running) { send(Fsw.CMD_STOP); return }
        if (starting) return
        starting = true
        log("Starting. Capturing baselines, keep sensors still and unloaded.")
        changed()
        if (!send(Fsw.CMD_READY)) {
            starting = false
            log("Could not send the start command.", Level.RED)
            changed()
            return
        }
        schedule(25_000) {
            if (starting) {
                starting = false
                log("Start timed out, no data received from the device.", Level.ORANGE)
                changed()
            }
        }
    }

    // ------------------------------------------------------------- incoming
    /** Data from the connection that is not active is ignored. If none is active yet, the sender becomes active. */
    private fun accept(src: Transport): Boolean {
        if (active == Transport.None) active = src
        return src == active
    }

    fun onStatus(s: DeviceStatus, src: Transport) {
        if (!accept(src)) return
        status = s; hasStatus = true
        if (starting && s.lastCmd == Fsw.CMD_READY.toInt() && s.lastResult == 3 && s.running == 0) {
            starting = false
            log("Start failed: one or more sensors are not ready. Check wiring and restart the ESP32.", Level.RED)
        }
        if (s.running == 1 && !sessionActive) beginSession()
        else if (s.running == 0 && sessionActive) endSession("Experiment stopped")
        changed()
    }

    fun onBleConnection(st: ConnState, msg: String) {
        bleState = st
        if (msg.isNotEmpty()) log(msg, when (st) { ConnState.Connected -> Level.GREEN; ConnState.Disconnected -> Level.GRAY; else -> Level.ORANGE })
        if (st == ConnState.Connected) active = Transport.Bluetooth          // the user picked Bluetooth
        else if (st == ConnState.Disconnected && active == Transport.Bluetooth) {
            active = if (wifiState == ConnState.Connected) Transport.Wifi else Transport.None
            hasStatus = false; starting = false
            if (sessionActive && active == Transport.None) endSession("Connection lost, session saved")
        }
        changed()
    }

    fun onWifiConnection(st: ConnState, msg: String) {
        wifiState = st
        log(msg, if (st == ConnState.Connected) Level.GREEN else Level.GRAY)
        if (st == ConnState.Connected && active == Transport.None) active = Transport.Wifi
        else if (st == ConnState.Disconnected && active == Transport.Wifi) {
            active = Transport.None
            hasStatus = false; starting = false
            if (sessionActive) endSession("WiFi connection lost, session saved")
        }
        changed()
    }

    fun onTelemetry(r: RawTelemetry, src: Transport) {
        if (!accept(src)) return
        if (r.running == 1 && !sessionActive) beginSession()
        if (!sessionActive) return

        if (haveSeq) {
            val gap = (r.seq - lastSeq - 1) and 0xFFFF
            if (gap in 1..999) lostPackets += gap
        }
        lastSeq = r.seq; haveSeq = true

        val s = Sample()
        s.timeMs = clock()
        s.t = r.elapsedMs / 1000.0
        s.rawT1 = r.t1.toDouble(); s.rawT2 = r.t2.toDouble(); s.rawForce = r.force.toDouble()
        s.t1 = calibration.t1.apply(s.rawT1); s.t2 = calibration.t2.apply(s.rawT2)
        s.dt1 = r.dt1 * calibration.t1.gain; s.dt2 = r.dt2 * calibration.t2.gain   // firmware delta has no offset
        s.force = calibration.force.apply(s.rawForce)
        s.x = r.x.toDouble(); s.y = r.y.toDouble(); s.z = r.z.toDouble(); s.vib = r.vib.toDouble()
        samples.add(s)
        Analysis.derive(samples, samples.size - 1)

        maxT1 = higher(maxT1, s.t1); maxT2 = higher(maxT2, s.t2)
        maxDt1 = higher(maxDt1, s.dt1); maxDt2 = higher(maxDt2, s.dt2)
        maxForce = higher(maxForce, s.force); maxVib = higher(maxVib, s.vib)
        checkAlarms(s)
        changed()
    }

    private fun higher(a: Double, b: Double) = if (b.isFinite() && b > a) b else a

    // ------------------------------------------------------------- sessions
    private fun beginSession() {
        sessionActive = true; running = true; starting = false
        samples.clear(); haveSeq = false; lostPackets = 0
        maxT1 = 0.0; maxT2 = 0.0; maxDt1 = 0.0; maxDt2 = 0.0; maxForce = 0.0; maxVib = 0.0
        alarmsOn.clear()
        sessionStartMs = clock()
        if (reviewMode) { reviewMode = false }
        log("Experiment started.", Level.GREEN)
    }

    private fun endSession(reason: String) {
        sessionActive = false; running = false
        if (settings.autoSave && samples.size >= 10) {
            try {
                val path = sessions.save(samples, sessionStartMs)
                log("$reason. Saved ${File(path).name} (${samples.size} samples).", Level.BLUE)
                cloud.onSessionSaved(File(path), summary(File(path).name))
                onSessionSaved?.invoke()
            } catch (e: Exception) {
                log("$reason. Could not save: ${e.message}", Level.RED)
            }
        } else log("$reason.", Level.GRAY)
        changed()
    }

    private fun summary(name: String): SessionSummary {
        val dur = if (samples.isEmpty()) 0.0 else samples.last().t - samples.first().t
        return SessionSummary(name, sessionStartMs, samples.size, dur, maxT1, maxT2, maxForce, maxVib)
    }

    fun loadReview(path: String) {
        reviewSamples = sessions.load(path)
        reviewName = File(path).name
        reviewMode = true
        changed()
    }

    fun exitReview() { reviewMode = false; changed() }

    // --------------------------------------------------------------- alarms
    private fun checkAlarms(s: Sample) {
        if (!settings.alarmsEnabled) return
        check("T1", s.t1, settings.maxT1, "°C")
        check("T2", s.t2, settings.maxT2, "°C")
        check("Force", s.force, settings.maxForce, "N")
        check("Vibration", s.vib, settings.maxVib, "m/s²")
    }

    private fun check(name: String, v: Double, limit: Double, unit: String) {
        if (limit <= 0 || !v.isFinite()) return
        if (v > limit) {
            if (alarmsOn.add(name)) {
                val msg = "ALARM: $name ${fmt(v)} $unit exceeded limit ${fmt(limit)} $unit"
                log(msg, Level.RED)
                onAlarm?.invoke(msg)
            }
        } else if (v < limit * 0.95) alarmsOn.remove(name)
    }

    private fun fmt(v: Double) = String.format(Locale.ROOT, "%.1f", v)
}
