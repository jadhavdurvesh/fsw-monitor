package com.fsw.monitor.core

import kotlin.math.abs

enum class CalChannel(val label: String) { T1("Temperature 1"), T2("Temperature 2"), FORCE("Force") }

class ChannelCal {
    var gain = 1.0
    var offset = 0.0
    var updatedMs: Long? = null
    var method = "Factory default"
    val isCalibrated get() = updatedMs != null
    fun apply(raw: Double) = raw * gain + offset
}

class CalHistoryEntry(
    val whenMs: Long, val channel: String, val method: String,
    val gain: Double, val offset: Double, val detail: String,
)

class CalResult(val ok: Boolean, val gain: Double = 1.0, val offset: Double = 0.0, val error: String = "")

/** Where the calibration text is kept (SharedPreferences on Android, a map in tests). */
interface KeyValueStore {
    fun get(key: String): String?
    fun put(key: String, value: String)
}

class CalibrationStore(private val kv: KeyValueStore) {
    val t1 = ChannelCal()
    val t2 = ChannelCal()
    val force = ChannelCal()
    val history = ArrayList<CalHistoryEntry>()
    var onChanged: (() -> Unit)? = null
    var onCloud: ((CalHistoryEntry) -> Unit)? = null

    init { load() }

    fun get(c: CalChannel) = when (c) { CalChannel.T1 -> t1; CalChannel.T2 -> t2; CalChannel.FORCE -> force }

    fun twoPoint(rawA: Double, refA: Double, rawB: Double, refB: Double): CalResult {
        if (!(rawA + refA + rawB + refB).isFinite())
            return CalResult(false, error = "Capture both points and enter both reference values.")
        if (abs(rawB - rawA) < 1e-6 || abs(refB - refA) < 1e-6)
            return CalResult(false, error = "The two points must be different (both raw readings and references).")
        val gain = (refB - refA) / (rawB - rawA)
        val offset = refA - gain * rawA
        if (gain <= 0) return CalResult(false, error = "Computed gain is not positive. Check that Point A and B are not swapped.")
        return CalResult(true, gain, offset)
    }

    fun commit(c: CalChannel, method: String, gain: Double, offset: Double, detail: String, nowMs: Long = System.currentTimeMillis()) {
        val cal = get(c)
        cal.gain = gain; cal.offset = offset; cal.method = method; cal.updatedMs = nowMs
        addHistory(CalHistoryEntry(nowMs, c.label, method, gain, offset, detail))
    }

    fun reset(c: CalChannel, nowMs: Long = System.currentTimeMillis()) {
        val cal = get(c)
        cal.gain = 1.0; cal.offset = 0.0; cal.updatedMs = null; cal.method = "Factory default"
        addHistory(CalHistoryEntry(nowMs, c.label, "Reset", 1.0, 0.0, ""))
    }

    private fun addHistory(e: CalHistoryEntry) {
        history.add(0, e)
        save()
        onChanged?.invoke()
        onCloud?.invoke(e)
    }

    // ---- simple text format, one record per line
    private fun clean(s: String) = s.replace('|', '/').replace('\n', ' ').replace('\r', ' ')

    fun save() {
        val sb = StringBuilder()
        for ((tag, c) in listOf("T1" to t1, "T2" to t2, "FORCE" to force))
            sb.append("C|$tag|${c.gain}|${c.offset}|${c.updatedMs ?: ""}|${clean(c.method)}\n")
        for (h in history.take(200))
            sb.append("H|${h.whenMs}|${clean(h.channel)}|${clean(h.method)}|${h.gain}|${h.offset}|${clean(h.detail)}\n")
        kv.put("calibration", sb.toString())
    }

    private fun load() {
        val text = kv.get("calibration") ?: return
        for (line in text.lines()) {
            val p = line.split('|')
            try {
                if (p[0] == "C" && p.size >= 6) {
                    val c = when (p[1]) { "T1" -> t1; "T2" -> t2; "FORCE" -> force; else -> continue }
                    c.gain = p[2].toDouble(); c.offset = p[3].toDouble()
                    c.updatedMs = p[4].toLongOrNull(); c.method = p[5]
                } else if (p[0] == "H" && p.size >= 7) {
                    history.add(CalHistoryEntry(p[1].toLong(), p[2], p[3], p[4].toDouble(), p[5].toDouble(), p[6]))
                }
            } catch (_: Exception) { /* skip a damaged line */ }
        }
    }
}
