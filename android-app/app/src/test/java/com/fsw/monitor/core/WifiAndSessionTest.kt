package com.fsw.monitor.core

import java.io.File
import java.net.Socket
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

private fun near(a: Double, b: Double, tol: Double = 1e-6) = Math.abs(a - b) <= tol

/** Acts like the ESP32's HTTPClient: one request per connection, server closes after replying. */
private fun http(port: Int, method: String, path: String, body: String = "", split: Boolean = false): Pair<Int, String> {
    Socket("127.0.0.1", port).use { s ->
        val payload = body.toByteArray()
        val head = "$method $path HTTP/1.1\r\nHost: pc\r\nContent-Type: application/json\r\nContent-Length: ${payload.size}\r\n\r\n"
        val out = s.getOutputStream()
        out.write(head.toByteArray()); out.flush()
        if (split) Thread.sleep(80)                       // header and body in separate packets
        if (payload.isNotEmpty()) { out.write(payload); out.flush() }
        val text = s.getInputStream().readBytes().toString(Charsets.UTF_8)
        val code = text.split(' ')[1].toInt()
        val i = text.indexOf("\r\n\r\n")
        return code to (if (i >= 0) text.substring(i + 4) else "")
    }
}

private const val SAMPLE = "{\"elapsed_ms\":1500,\"temperature1_C\":412.25,\"temp1_change_C\":18.5,\"temperature2_C\":null,\"temp2_change_C\":null," +
    "\"force_N\":1234.5,\"x_ms2\":0.25,\"y_ms2\":0.5,\"z_ms2\":0.75,\"vibration_resultant_ms2\":1.0}"

class WifiServerTest {
    @Test fun behavesLikeTheOldFlaskServer() {
        val w = WifiServer()
        val got = ArrayList<RawTelemetry>(); val stat = ArrayList<DeviceStatus>(); val conn = ArrayList<ConnState>()
        w.onTelemetry = { got.add(it) }; w.onStatus = { stat.add(it) }; w.onConnection = { s, _ -> conn.add(s) }
        assertTrue(w.start(5068) && w.listening)
        val second = WifiServer()
        assertFalse(second.start(5068)); assertTrue(second.lastError.contains("5068"))

        assertEquals(200, http(5068, "GET", "/").first)
        assertEquals(404, http(5068, "GET", "/nope").first)
        assertEquals(ConnState.Disconnected, w.state)
        assertEquals("NONE", http(5068, "GET", "/api/command").second)
        assertEquals(ConnState.Connected, w.state)
        assertTrue(w.send(Fsw.CMD_READY))
        assertEquals("READY", http(5068, "GET", "/api/command").second)
        assertEquals("NONE", http(5068, "GET", "/api/command").second)          // delivered once
        w.send(Fsw.CMD_STOP); assertEquals("STOP", http(5068, "GET", "/api/command").second)
        assertFalse(w.send(Fsw.CMD_STATUS))

        assertEquals(200, http(5068, "POST", "/api/event", "{\"event\":\"started\"}").first); assertEquals(1, stat.last().running)
        assertEquals(400, http(5068, "POST", "/api/event", "{\"event\":\"banana\"}").first)
        assertEquals(200, http(5068, "POST", "/api/data", SAMPLE).first)
        val t = got.last()
        assertTrue(t.elapsedMs == 1500L && near(t.t1.toDouble(), 412.25) && near(t.dt1.toDouble(), 18.5) && near(t.force.toDouble(), 1234.5))
        assertTrue(t.t2.isNaN() && t.dt2.isNaN())
        assertEquals(Fsw.BIT_ACCEL or Fsw.BIT_LOAD or Fsw.BIT_T1, stat.last().sensorMask)
        http(5068, "POST", "/api/data", SAMPLE); assertEquals(got[got.size - 2].seq + 1, got.last().seq)
        assertEquals(200, http(5068, "POST", "/api/data", SAMPLE, split = true).first)
        assertEquals(400, http(5068, "POST", "/api/data", "{not json").first)
        http(5068, "POST", "/api/event", "{\"event\":\"stopped\"}"); assertEquals(0, stat.last().running)

        Thread.sleep(7500)
        assertEquals(ConnState.Disconnected, w.state)
        w.stop(); assertFalse(w.listening)
    }
}

class MonitorCoreTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        override fun get(key: String) = m[key]
        override fun put(key: String, value: String) { m[key] = value }
    }

    private val dir = File(System.getProperty("java.io.tmpdir"), "fsw_core_test_" + System.nanoTime()).apply { mkdirs() }
    private val sentBle = ArrayList<Byte>(); private val sentWifi = ArrayList<Byte>()
    private val timers = ArrayList<() -> Unit>()
    private val cal = CalibrationStore(MemStore())
    private val settings = Settings().apply { autoSave = true; alarmsEnabled = true; maxT1 = 100.0 }
    private var saved = 0; private var alarms = 0
    private val core = MonitorCore(settings, {}, cal, FileSessionRepo(dir), { sentBle.add(it); true }, { sentWifi.add(it); true }, { _, r -> timers.add(r) })
        .also { it.onSessionSaved = { saved++ }; it.onAlarm = { alarms++ } }

    private fun tel(i: Int, seq: Int, t1: Float = (20 + i * 5).toFloat()) =
        RawTelemetry(1, 1, seq, i * 500L, t1, i * 5f, (20 + i).toFloat(), i.toFloat(), (100 + i).toFloat(), .1f, .2f, .3f, .4f)

    @Test fun bluetoothSessionFlow() {
        cal.commit(CalChannel.T1, "2-point", 2.0, 1.0, "t"); cal.commit(CalChannel.FORCE, "2-point", 0.5, 0.0, "t")
        core.onBleConnection(ConnState.Connected, "connected")
        assertEquals(Transport.Bluetooth, core.active)
        core.toggleRun()
        assertEquals(listOf(Fsw.CMD_READY), sentBle); assertTrue(core.starting)
        core.onStatus(DeviceStatus(running = 1, sensorMask = 0x0F, lastCmd = 1), Transport.Bluetooth)
        assertTrue(core.running && !core.starting)
        var seq = 0
        for (i in 0 until 30) { if (i == 10) seq += 3; core.onTelemetry(tel(i, seq++), Transport.Bluetooth) }
        val l = core.samples
        assertEquals(30, l.size)
        assertTrue(near(l[4].t1, 2 * 40 + 1.0)); assertTrue(near(l[4].rawT1, 40.0)); assertTrue(near(l[4].dt1, 40.0))
        assertTrue(near(l[4].force, 52.0)); assertTrue(near(l[4].t2, 24.0))
        assertEquals(3, core.lostPackets)
        assertTrue(near(core.maxT1, 2 * (20 + 29 * 5) + 1.0))
        assertTrue(near(l[10].gradient, l[10].t1 - l[10].t2)); assertTrue(l[10].rate1.isFinite())
        assertEquals(1, alarms)                                              // T1 crossed 100 once
        core.toggleRun(); assertEquals(Fsw.CMD_STOP, sentBle.last())
        core.onStatus(DeviceStatus(running = 0, sensorMask = 0x0F, lastCmd = 2), Transport.Bluetooth)
        assertTrue(!core.running && saved == 1)
        val file = FileSessionRepo(dir).list().first()
        val back = SessionCsv.load(File(file.path)); assertEquals(30, back.size); assertTrue(near(back[4].t1, l[4].t1))
        core.loadReview(file.path); assertTrue(core.reviewMode && core.viewSamples.size == 30)
        core.exitReview(); assertTrue(!core.reviewMode && core.viewSamples === core.samples)
        File(file.path).delete()
    }

    @Test fun failedStartAndTimeout() {
        core.onBleConnection(ConnState.Connected, "c")
        core.toggleRun(); assertTrue(core.starting)
        core.onStatus(DeviceStatus(running = 0, sensorMask = 0x07, lastCmd = 1, lastResult = 3), Transport.Bluetooth)
        assertTrue(!core.starting && !core.running)
        core.toggleRun(); assertTrue(core.starting)
        val fire = timers[timers.size - 1]; fire()                          // 25 s pass with no data
        assertTrue(!core.starting)
    }

    @Test fun connectionLostSavesSession() {
        core.onBleConnection(ConnState.Connected, "c"); core.toggleRun()
        core.onStatus(DeviceStatus(running = 1, sensorMask = 0x0F), Transport.Bluetooth)
        for (i in 0 until 15) core.onTelemetry(tel(i, i, 30f), Transport.Bluetooth)
        core.onBleConnection(ConnState.Disconnected, "lost")
        assertTrue(!core.running && saved == 1 && core.active == Transport.None)
        FileSessionRepo(dir).list().forEach { File(it.path).delete() }
    }

    @Test fun sameFlowOverWifiWithoutDoubleCounting() {
        core.onWifiConnection(ConnState.Connected, "esp32")
        assertTrue(core.active == Transport.Wifi && core.linkState == ConnState.Connected && core.transportLabel == "WiFi")
        core.toggleRun(); assertEquals(listOf(Fsw.CMD_READY), sentWifi); assertTrue(sentBle.isEmpty())
        core.onStatus(DeviceStatus(running = 1, wifi = 1), Transport.Wifi)
        for (i in 0 until 12) core.onTelemetry(tel(i, i), Transport.Wifi)
        assertEquals(12, core.samples.size)
        core.onTelemetry(tel(99, 99, 999f), Transport.Bluetooth)             // other link is ignored
        assertEquals(12, core.samples.size)
        core.toggleRun(); assertEquals(Fsw.CMD_STOP, sentWifi.last())
        core.onStatus(DeviceStatus(running = 0), Transport.Wifi)
        assertEquals(1, saved)
        core.onBleConnection(ConnState.Connected, "c"); assertEquals(Transport.Bluetooth, core.active)   // BLE takes over
        core.onWifiConnection(ConnState.Disconnected, "gone"); assertEquals(Transport.Bluetooth, core.active)
        core.onBleConnection(ConnState.Disconnected, "bye"); assertEquals(Transport.None, core.active)
        FileSessionRepo(dir).list().forEach { File(it.path).delete() }
    }
}
