namespace FswMonitor.Core;

public static class Analysis
{
    /// <summary>First index with T >= t (list is sorted by T).</summary>
    public static int LowerBound(IReadOnlyList<Sample> l, double t)
    {
        int lo = 0, hi = l.Count;
        while (lo < hi) { int m = (lo + hi) / 2; if (l[m].T < t) lo = m + 1; else hi = m; }
        return lo;
    }

    /// <summary>Fills gradient and heating-rate for sample i (rate = change over ~3 s).</summary>
    public static void Derive(IReadOnlyList<Sample> l, int i)
    {
        var s = l[i];
        s.Gradient = double.IsFinite(s.T1) && double.IsFinite(s.T2) ? s.T1 - s.T2 : double.NaN;
        s.Rate1 = s.Rate2 = s.Rate3 = s.Rate4 = s.Rate5 = s.Rate6 = double.NaN;
        const int lookback = 6;
        if (i >= lookback)
        {
            var p = l[i - lookback];
            double dt = s.T - p.T;
            if (dt > 0.5)
            {
                if (double.IsFinite(s.T1) && double.IsFinite(p.T1)) s.Rate1 = (s.T1 - p.T1) / dt;
                if (double.IsFinite(s.T2) && double.IsFinite(p.T2)) s.Rate2 = (s.T2 - p.T2) / dt;
                if (double.IsFinite(s.T3) && double.IsFinite(p.T3)) s.Rate3 = (s.T3 - p.T3) / dt;
                if (double.IsFinite(s.T4) && double.IsFinite(p.T4)) s.Rate4 = (s.T4 - p.T4) / dt;
                if (double.IsFinite(s.T5) && double.IsFinite(p.T5)) s.Rate5 = (s.T5 - p.T5) / dt;
                if (double.IsFinite(s.T6) && double.IsFinite(p.T6)) s.Rate6 = (s.T6 - p.T6) / dt;
            }
        }
    }

    public static ChannelStats Compute(IReadOnlyList<Sample> l, int from, Func<Sample, double> sel)
    {
        var r = new ChannelStats();
        double sum = 0, sumSq = 0, min = double.MaxValue, max = double.MinValue;
        for (int i = Math.Max(0, from); i < l.Count; i++)
        {
            double v = sel(l[i]);
            if (!double.IsFinite(v)) continue;
            r.N++; sum += v; sumSq += v * v;
            if (v < min) min = v;
            if (v > max) { max = v; r.PeakAt = l[i].T; }
        }
        if (r.N == 0) return r;
        r.Min = min; r.Max = max; r.Mean = sum / r.N;
        r.Rms = Math.Sqrt(sumSq / r.N);
        r.Std = Math.Sqrt(Math.Max(0, sumSq / r.N - r.Mean * r.Mean));
        return r;
    }
}
