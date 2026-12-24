package com.fsw.monitor.core

import java.io.File
import java.time.Instant
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** Same CSV columns as the Windows app, so files can be opened on either. */
object SessionCsv {
    val COLS = listOf(
        "timestamp", "elapsed_s", "temperature1_C", "temp1_change_C", "temperature2_C", "temp2_change_C",
        "force_N", "x_ms2", "y_ms2", "z_ms2", "vibration_resultant_ms2",
        "raw_temperature1_C", "raw_temperature2_C", "raw_force_N",
    )

    private fun f(v: Double) = if (v.isFinite()) v.toString() else ""

    fun save(file: File, list: List<Sample>) {
        file.bufferedWriter().use { w ->
            w.write(COLS.joinToString(",")); w.write("\n")
            for (s in list) {
                w.write(listOf(
                    Instant.ofEpochMilli(s.timeMs).toString(), f(s.t), f(s.t1), f(s.dt1), f(s.t2), f(s.dt2),
                    f(s.force), f(s.x), f(s.y), f(s.z), f(s.vib), f(s.rawT1), f(s.rawT2), f(s.rawForce),
                ).joinToString(","))
                w.write("\n")
            }
        }
    }

    private fun parseTime(text: String): Long {
        try { return Instant.parse(text).toEpochMilli() } catch (_: Exception) {}
        try { return LocalDateTime.parse(text).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli() } catch (_: Exception) {}
        return 0L
    }

    fun load(file: File): List<Sample> {
        val lines = file.readLines()
        val res = ArrayList<Sample>()
        if (lines.size < 2) return res
        val head = lines[0].split(',').map { it.trim().lowercase(Locale.ROOT) }
        fun idx(n: String) = head.indexOf(n.lowercase(Locale.ROOT))
        val iTs = idx("timestamp"); val iT = idx("elapsed_s")
        val iT1 = idx("temperature1_C"); val iD1 = idx("temp1_change_C")
        val iT2 = idx("temperature2_C"); val iD2 = idx("temp2_change_C")
        val iF = idx("force_N"); val iX = idx("x_ms2"); val iY = idx("y_ms2"); val iZ = idx("z_ms2")
        val iV = idx("vibration_resultant_ms2")
        val iR1 = idx("raw_temperature1_C"); val iR2 = idx("raw_temperature2_C"); val iRF = idx("raw_force_N")

        for (n in 1 until lines.size) {
            val c = lines[n].split(',')
            if (c.size < 3) continue
            fun p(i: Int) = if (i in c.indices) c[i].toDoubleOrNull() ?: Double.NaN else Double.NaN
            val s = Sample()
            s.t = p(iT).let { if (it.isFinite()) it else (n - 1) * 0.5 }
            s.t1 = p(iT1); s.dt1 = p(iD1); s.t2 = p(iT2); s.dt2 = p(iD2); s.force = p(iF)
            s.x = p(iX); s.y = p(iY); s.z = p(iZ); s.vib = p(iV)
            s.rawT1 = p(iR1); s.rawT2 = p(iR2); s.rawForce = p(iRF)
            s.timeMs = if (iTs in c.indices) parseTime(c[iTs]) else 0L
            res.add(s)
        }
        for (i in res.indices) Analysis.derive(res, i)
        return res
    }
}

class SessionFile(val path: String, val name: String, val title: String, val sizeBytes: Long, val modifiedMs: Long)

interface SessionRepo {
    fun save(samples: List<Sample>, startMs: Long): String
    fun list(): List<SessionFile>
    fun load(path: String): List<Sample>
    fun delete(path: String): Boolean
}

class FileSessionRepo(private val dir: File) : SessionRepo {
    init { dir.mkdirs() }

    override fun save(samples: List<Sample>, startMs: Long): String {
        val stamp = DateTimeFormatter.ofPattern("yyyyMMdd_HHmmss", Locale.ROOT)
            .format(Instant.ofEpochMilli(startMs).atZone(ZoneId.systemDefault()))
        val file = File(dir, "FSW_$stamp.csv")
        SessionCsv.save(file, samples)
        return file.absolutePath
    }

    override fun list(): List<SessionFile> {
        val nice = DateTimeFormatter.ofPattern("dd MMM yyyy · HH:mm:ss", Locale.ENGLISH)
        val raw = DateTimeFormatter.ofPattern("yyyyMMdd_HHmmss", Locale.ROOT)
        return (dir.listFiles { f -> f.extension.equals("csv", true) } ?: emptyArray())
            .sortedByDescending { it.lastModified() }
            .map { f ->
                val base = f.nameWithoutExtension
                val title = try { LocalDateTime.parse(base.removePrefix("FSW_"), raw).format(nice) } catch (_: Exception) { base }
                SessionFile(f.absolutePath, f.name, title, f.length(), f.lastModified())
            }
    }

    override fun load(path: String) = SessionCsv.load(File(path))
    override fun delete(path: String) = File(path).delete()
}
