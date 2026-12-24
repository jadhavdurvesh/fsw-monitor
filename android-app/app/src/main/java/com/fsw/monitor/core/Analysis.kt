package com.fsw.monitor.core

import kotlin.math.max
import kotlin.math.sqrt

object Analysis {
    /** First index whose t >= the given time (list is sorted by t). */
    fun lowerBound(l: List<Sample>, t: Double): Int {
        var lo = 0
        var hi = l.size
        while (lo < hi) {
            val m = (lo + hi) / 2
            if (l[m].t < t) lo = m + 1 else hi = m
        }
        return lo
    }

    /** Fills gradient and heating rate (change over about 3 s) for sample i. */
    fun derive(l: List<Sample>, i: Int) {
        val s = l[i]
        s.gradient = if (s.t1.isFinite() && s.t2.isFinite()) s.t1 - s.t2 else Double.NaN
        s.rate1 = Double.NaN
        s.rate2 = Double.NaN
        val lookback = 6
        if (i >= lookback) {
            val p = l[i - lookback]
            val dt = s.t - p.t
            if (dt > 0.5) {
                if (s.t1.isFinite() && p.t1.isFinite()) s.rate1 = (s.t1 - p.t1) / dt
                if (s.t2.isFinite() && p.t2.isFinite()) s.rate2 = (s.t2 - p.t2) / dt
            }
        }
    }

    fun compute(l: List<Sample>, from: Int, sel: (Sample) -> Double): ChannelStats {
        val r = ChannelStats()
        var sum = 0.0
        var sumSq = 0.0
        var mn = Double.MAX_VALUE
        var mx = -Double.MAX_VALUE
        for (i in max(0, from) until l.size) {
            val v = sel(l[i])
            if (!v.isFinite()) continue
            r.n++; sum += v; sumSq += v * v
            if (v < mn) mn = v
            if (v > mx) { mx = v; r.peakAt = l[i].t }
        }
        if (r.n == 0) return r
        r.min = mn; r.max = mx; r.mean = sum / r.n
        r.rms = sqrt(sumSq / r.n)
        r.std = sqrt(max(0.0, sumSq / r.n - r.mean * r.mean))
        return r
    }
}
