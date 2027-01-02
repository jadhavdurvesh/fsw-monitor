package com.fsw.monitor.core

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledExecutorService
import java.util.concurrent.TimeUnit

/**
 * Small HTTP server inside the app. It replaces esp32_web_server.py: the ESP32 firmware already
 * talks to these URLs, so the firmware does not change.
 *   POST /api/data     sensor reading (JSON, null = bad sensor)
 *   POST /api/event    {"event":"started"} or {"event":"stopped"}
 *   GET  /api/command  replies READY, STOP or NONE (plain text)
 * Callbacks come from background threads. The caller moves them to the main thread.
 */
class WifiServer {
    var onTelemetry: ((RawTelemetry) -> Unit)? = null
    var onStatus: ((DeviceStatus) -> Unit)? = null
    var onConnection: ((ConnState, String) -> Unit)? = null

    @Volatile var port = 5000; private set
    @Volatile var listening = false; private set
    @Volatile var lastError = ""; private set
    @Volatile var remoteAddress = ""; private set
    @Volatile var state = ConnState.Disconnected; private set

    private var server: ServerSocket? = null
    private var pool = Executors.newCachedThreadPool { r -> Thread(r, "wifi-http").apply { isDaemon = true } }
    private var watchdog: ScheduledExecutorService? = null
    private val lock = Any()
    private var pending: String? = null
    @Volatile private var lastSeen = 0L
    private var seq = 0
    private var running = false
    private var mask = 0

    fun start(port: Int = 5000): Boolean {
        stop()
        try {
            val s = ServerSocket()
            s.reuseAddress = true
            s.bind(InetSocketAddress(port))
            server = s
        } catch (e: Exception) {
            server = null; listening = false
            lastError = "Port $port is not available (${e.message}). Is the old Python server still running?"
            return false
        }
        this.port = port; listening = true; lastError = ""
        pool = Executors.newCachedThreadPool { r -> Thread(r, "wifi-http").apply { isDaemon = true } }
        val s = server!!
        Thread({ acceptLoop(s) }, "wifi-accept").apply { isDaemon = true }.start()
        watchdog = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "wifi-watchdog").apply { isDaemon = true } }
            .also { it.scheduleAtFixedRate({ checkAlive() }, 1, 1, TimeUnit.SECONDS) }
        return true
    }

    fun stop() {
        try { server?.close() } catch (_: Exception) {}
        server = null
        watchdog?.shutdownNow(); watchdog = null
        listening = false
        synchronized(lock) { pending = null }
        running = false
        if (state == ConnState.Connected) setState(ConnState.Disconnected, "WiFi receiver stopped.")
    }

    /** Queue a command. The ESP32 picks it up on its next /api/command poll (every 500 ms). */
    fun send(cmd: Byte): Boolean {
        val text = when (cmd) { Fsw.CMD_READY -> "READY"; Fsw.CMD_STOP -> "STOP"; else -> return false }
        if (state != ConnState.Connected) return false
        synchronized(lock) { pending = text }
        return true
    }

    // ----------------------------------------------------------- server
    private fun acceptLoop(s: ServerSocket) {
        while (!s.isClosed) {
            val c = try { s.accept() } catch (_: Exception) { break }
            pool.execute { handle(c) }
        }
    }

    private class Req(val method: String, val path: String, val body: String)

    private fun handle(c: Socket) {
        c.use {
            try {
                c.soTimeout = 3000
                remoteAddress = (c.remoteSocketAddress as? InetSocketAddress)?.address?.hostAddress ?: ""
                val req = readRequest(c.getInputStream()) ?: return
                val (code, type, body) = route(req)
                val bytes = body.toByteArray(Charsets.UTF_8)
                val reason = when (code) { 200 -> "OK"; 400 -> "Bad Request"; else -> "Not Found" }
                val head = "HTTP/1.1 $code $reason\r\nContent-Type: $type\r\nContent-Length: ${bytes.size}\r\nConnection: close\r\n\r\n"
                val out = c.getOutputStream()
                out.write(head.toByteArray(Charsets.US_ASCII)); out.write(bytes); out.flush()
            } catch (_: Exception) {}
        }
    }

    private fun readRequest(input: InputStream): Req? {
        val buf = ByteArrayOutputStream()
        val tmp = ByteArray(4096)
        var headerEnd = -1
        while (headerEnd < 0) {
            val n = input.read(tmp)
            if (n <= 0) return null
            buf.write(tmp, 0, n)
            if (buf.size() > 65536) return null
            headerEnd = findHeaderEnd(buf.toByteArray())
        }
        val all = buf.toByteArray()
        val lines = String(all, 0, headerEnd, Charsets.US_ASCII).split("\r\n")
        val first = lines[0].split(' ')
        if (first.size < 2) return null
        var len = 0
        for (h in lines.drop(1)) if (h.startsWith("content-length:", ignoreCase = true)) len = h.substring(15).trim().toIntOrNull() ?: 0
        len = len.coerceIn(0, 65536)
        val bodyStart = headerEnd + 4
        val body = ByteArray(len)
        var have = minOf(len, all.size - bodyStart)
        if (have > 0) System.arraycopy(all, bodyStart, body, 0, have)
        while (have < len) {
            val n = input.read(body, have, len - have)
            if (n <= 0) break
            have += n
        }
        var path = first[1]
        val q = path.indexOf('?'); if (q >= 0) path = path.substring(0, q)
        return Req(first[0].uppercase(), path.trimEnd('/'), String(body, 0, have, Charsets.UTF_8))
    }

    private fun findHeaderEnd(b: ByteArray): Int {
        for (i in 0..b.size - 4)
            if (b[i] == '\r'.code.toByte() && b[i + 1] == '\n'.code.toByte() && b[i + 2] == '\r'.code.toByte() && b[i + 3] == '\n'.code.toByte()) return i
        return -1
    }

    private fun route(r: Req): Triple<Int, String, String> {
        val json = "application/json"
        val text = "text/plain"
        if (r.method == "POST" && r.path == "/api/data") {
            markSeen()
            return if (handleData(r.body)) Triple(200, json, "{\"success\":true}") else Triple(400, json, "{\"success\":false}")
        }
        if (r.method == "POST" && r.path == "/api/event") {
            markSeen()
            return if (handleEvent(r.body)) Triple(200, json, "{\"success\":true}") else Triple(400, json, "{\"success\":false,\"error\":\"Unknown event\"}")
        }
        if (r.method == "GET" && r.path == "/api/command") {
            markSeen()                                   // every poll counts as a heartbeat
            val cmd = synchronized(lock) { val c = pending ?: "NONE"; pending = null; c }
            return Triple(200, text, cmd)
        }
        if (r.method == "GET" && (r.path == "" || r.path == "/api/health"))
            return Triple(200, text, "FSW Monitor app is running and waiting for the ESP32.")
        return Triple(404, text, "not found")
    }

    private fun handleData(body: String): Boolean {
        val m = MiniJson.parseFlat(body) ?: return false
        fun n(k: String): Double = (m[k] as? Double) ?: Double.NaN
        val el = n("elapsed_ms")
        val t = RawTelemetry(
            version = 1, running = 1, seq = seq++ and 0xFFFF,
            elapsedMs = if (el.isFinite() && el > 0) el.toLong() else 0L,
            t1 = n("temperature1_C").toFloat(), dt1 = n("temp1_change_C").toFloat(),
            t3 = n("temperature3_C").toFloat(), dt3 = n("temp3_change_C").toFloat(),
            t4 = n("temperature4_C").toFloat(), dt4 = n("temp4_change_C").toFloat(),
            t5 = n("temperature5_C").toFloat(), dt5 = n("temp5_change_C").toFloat(),
            t6 = n("temperature6_C").toFloat(), dt6 = n("temp6_change_C").toFloat(),
            t2 = n("temperature2_C").toFloat(), dt2 = n("temp2_change_C").toFloat(),
            force = n("force_N").toFloat(),
            x = n("x_ms2").toFloat(), y = n("y_ms2").toFloat(), z = n("z_ms2").toFloat(),
            vib = n("vibration_resultant_ms2").toFloat(),
        )
        // no sensor-status message over WiFi, so work out which sensors are alive from the values
        var mk = 0
        if (t.x.isFinite() && t.y.isFinite() && t.z.isFinite()) mk = mk or Fsw.BIT_ACCEL
        if (t.force.isFinite()) mk = mk or Fsw.BIT_LOAD
        if (t.t1.isFinite()) mk = mk or Fsw.BIT_T1
        if (t.t2.isFinite()) mk = mk or Fsw.BIT_T2
        if (!running || mk != mask) { running = true; mask = mk; raiseStatus() }
        onTelemetry?.invoke(t)
        return true
    }

    private fun handleEvent(body: String): Boolean {
        val m = MiniJson.parseFlat(body) ?: return false
        return when ((m["event"] as? String)?.trim()?.lowercase()) {
            "started", "start" -> { running = true; seq = 0; raiseStatus(); true }
            "stopped", "stop" -> { running = false; raiseStatus(); true }
            else -> false
        }
    }

    private fun raiseStatus() =
        onStatus?.invoke(DeviceStatus(version = 1, running = if (running) 1 else 0, sensorMask = mask, wifi = 1))

    private fun markSeen() {
        lastSeen = System.currentTimeMillis()
        if (state != ConnState.Connected) setState(ConnState.Connected, "ESP32 connected over WiFi ($remoteAddress).")
    }

    private fun checkAlive() {
        if (state == ConnState.Connected && System.currentTimeMillis() - lastSeen > 6000) {
            running = false
            setState(ConnState.Disconnected, "ESP32 stopped answering over WiFi.")
        }
    }

    private fun setState(s: ConnState, msg: String) { state = s; onConnection?.invoke(s, msg) }

    companion object {
        fun localAddresses(): List<String> = try {
            NetworkInterface.getNetworkInterfaces().toList()
                .filter { it.isUp && !it.isLoopback }
                .flatMap { it.inetAddresses.toList() }
                .filter { it.address.size == 4 && !it.isLoopbackAddress }
                .map(InetAddress::getHostAddress)
        } catch (_: Exception) { emptyList() }
    }
}
