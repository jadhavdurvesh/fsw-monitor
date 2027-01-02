package com.fsw.monitor.core

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

private fun hex(s: String) = ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
private fun near(a: Double, b: Double, tol: Double = 1e-6) = Math.abs(a - b) <= tol

class ProtocolTest {
    // bytes written by the REAL firmware structs (fsw_ble_protocol.h)
    private val telem = hex("0101010240e201000020ce43000094410000c07f0000c07f00509a440000803e0000003f0000403f0000803f0000c07f0000c07f0000c07f0000c07f0000c07f0000c07f002019440000c840")
    private val status = hex("01010b01100e0000f7000103")

    @Test fun telemetryFromRealFirmwareStruct() {
        assertEquals(76, telem.size)
        val t = Fsw.parseTelemetry(telem)!!
        assertEquals(1, t.running); assertEquals(513, t.seq); assertEquals(123456L, t.elapsedMs)
        assertEquals(412.25f, t.t1); assertEquals(18.5f, t.dt1)
        assertTrue(t.t2.isNaN() && t.dt2.isNaN())
        assertEquals(612.5f, t.t6); assertEquals(6.25f, t.dt6)
        assertEquals(1234.5f, t.force); assertEquals(0.25f, t.x); assertEquals(0.5f, t.y); assertEquals(0.75f, t.z); assertEquals(1.0f, t.vib)
    }

    @Test fun statusFromRealFirmwareStruct() {
        assertEquals(12, status.size)
        val s = Fsw.parseStatus(status)!!
        assertEquals(1, s.running); assertEquals(0x0B, s.sensorMask); assertEquals(1, s.wifi)
        assertEquals(3600L, s.uptimeS); assertEquals(247, s.mtu); assertEquals(1, s.lastCmd); assertEquals(3, s.lastResult)
    }

    @Test fun badPacketsRejected() {
        assertNull(Fsw.parseTelemetry(ByteArray(20)))
        val bad = telem.copyOf(); bad[0] = 9
        assertNull(Fsw.parseTelemetry(bad))
        assertNull(Fsw.parseStatus(ByteArray(5)))
    }
}

class CalibrationAnalysisTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        override fun get(key: String) = m[key]
        override fun put(key: String, value: String) { m[key] = value }
    }

    @Test fun twoPointMath() {
        val kv = MemStore(); val c = CalibrationStore(kv)
        var r = c.twoPoint(100.0, 0.0, 200.0, 100.0); assertTrue(r.ok && near(r.gain, 1.0) && near(r.offset, -100.0))
        r = c.twoPoint(2.0, 0.0, 12.0, 100.0); assertTrue(r.ok && near(r.gain, 10.0) && near(r.offset, -20.0))
        assertFalse(c.twoPoint(5.0, 0.0, 5.0, 100.0).ok)
        assertFalse(c.twoPoint(5.0, 7.0, 9.0, 7.0).ok)
        assertFalse(c.twoPoint(200.0, 0.0, 100.0, 100.0).ok)      // swapped, negative gain
        assertFalse(c.twoPoint(Double.NaN, 0.0, 1.0, 1.0).ok)
    }

    @Test fun calibrationSurvivesRestart() {
        val kv = MemStore()
        val a = CalibrationStore(kv)
        a.commit(CalChannel.T1, "2-point", 2.0, 1.0, "test", 1000L)
        a.commit(CalChannel.FORCE, "Zero | offset", 0.5, -3.0, "multi\nline", 2000L)
        val b = CalibrationStore(kv)                               // new object, same storage
        assertTrue(near(b.t1.gain, 2.0) && near(b.t1.offset, 1.0) && b.t1.isCalibrated)
        assertTrue(near(b.force.gain, 0.5) && near(b.force.offset, -3.0))
        assertFalse(b.t2.isCalibrated)
        assertEquals(2, b.history.size); assertEquals("Force", b.history[0].channel)
        b.reset(CalChannel.T1, 3000L)
        assertTrue(near(b.t1.gain, 1.0) && !b.t1.isCalibrated)
    }

    @Test fun analysisFunctions() {
        val list = ArrayList<Sample>()
        for (i in 0 until 40) {
            val s = Sample(); s.t = i * 0.5; s.t1 = 20.0 + i * 2; s.t2 = 20.0 + i; s.force = if (i % 2 == 0) 10.0 else 20.0
            list.add(s); Analysis.derive(list, i)
        }
        assertTrue(near(list[10].gradient, 10.0))
        assertTrue(near(list[10].rate1, 4.0) && near(list[10].rate2, 2.0))
        assertTrue(list[2].rate1.isNaN())
        assertEquals(10, Analysis.lowerBound(list, 5.0)); assertEquals(11, Analysis.lowerBound(list, 5.1)); assertEquals(40, Analysis.lowerBound(list, 999.0))
        val cs = Analysis.compute(list, 0) { it.force }
        assertTrue(near(cs.mean, 15.0) && near(cs.min, 10.0) && near(cs.max, 20.0) && cs.n == 40)
        assertTrue(near(cs.std, 5.0) && near(cs.rms, Math.sqrt(250.0)))
        list[5].force = Double.NaN
        assertEquals(39, Analysis.compute(list, 0) { it.force }.n)
    }

    @Test fun miniJson() {
        val m = MiniJson.parseFlat("""{"a":1.5,"b":null,"c":"te\"xt","d":-2e3,"e":{"x":[1,2]},"f":true}""")!!
        assertEquals(1.5, m["a"]); assertNull(m["b"]); assertEquals("te\"xt", m["c"]); assertEquals(-2000.0, m["d"]); assertEquals(true, m["f"])
        assertTrue(m.containsKey("b"))
        assertNull(MiniJson.parseFlat("{not json")); assertNull(MiniJson.parseFlat("{\"a\":1} extra")); assertNull(MiniJson.parseFlat(""))
    }

    @Test fun csvRoundTripAndWindowsFile() {
        val dir = File(System.getProperty("java.io.tmpdir"), "fsw_csv_test"); dir.mkdirs()
        val rs = ArrayList<Sample>()
        for (i in 0 until 12) {
            val s = Sample(); s.timeMs = 1_766_000_000_000L + i * 500; s.t = i * 0.5; s.t1 = 25.5 + i; s.dt1 = i.toDouble()
            s.force = 100.25 + i; s.x = .1; s.y = .2; s.z = .3; s.vib = .4; s.rawT1 = 25.0 + i; s.rawForce = 100.0 + i; rs.add(s)
        }
        val repo = FileSessionRepo(dir)
        val path = repo.save(rs, 1_766_000_000_000L)
        val back = repo.load(path)
        assertEquals(12, back.size)
        assertTrue(near(back[3].t1, 28.5) && near(back[3].force, 103.25) && near(back[3].rawT1, 28.0))
        assertTrue(back[3].t2.isNaN()); assertEquals(rs[3].timeMs, back[3].timeMs)
        assertEquals(1, repo.list().size)
        // a file written by the Windows app (local time, 7 fraction digits, same columns)
        val w = File(dir, "win.csv")
        w.writeText(SessionCsv.COLS.joinToString(",") + "\n2026-12-21T10:00:01.5000000,0.5,25.5,1.5,,,100.5,0.1,0.2,0.3,0.4,25,,100\n")
        val wl = SessionCsv.load(w)
        assertEquals(1, wl.size); assertTrue(near(wl[0].t1, 25.5) && wl[0].t2.isNaN() && wl[0].timeMs > 0)
        assertTrue(repo.delete(path)); w.delete()
    }
}
