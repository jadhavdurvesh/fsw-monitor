using System.Numerics;
using FswMonitor.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Color = Windows.UI.Color;
using Colors = Microsoft.UI.Colors;

namespace FswMonitor.Controls;

/// <summary>
/// GPU-drawn time-series chart (Win2D). Reads samples straight from a shared list, so adding
/// data only needs Refresh(). Compact mode = axis-less sparkline.
/// </summary>
public sealed class LineChart : UserControl
{
    readonly CanvasControl _c = new();
    float _hoverX = -1;

    public IReadOnlyList<Sample>? Source { get; set; }
    public List<ChartSeries> Series { get; } = new();
    /// <summary>Visible time window in seconds; 0 = whole session.</summary>
    public double WindowSeconds { get; set; } = 60;
    public bool Compact { get; set; }
    public string Unit { get; set; } = "";
    public int Decimals { get; set; } = 1;
    public double? FrozenEnd { get; private set; }

    public LineChart()
    {
        Content = _c;
        _c.ClearColor = Colors.Transparent;
        _c.Draw += OnDraw;
        _c.PointerMoved += (_, e) =>
        {
            if (Compact) return;
            _hoverX = (float)e.GetCurrentPoint(_c).Position.X;
            _c.Invalidate();
        };
        _c.PointerExited += (_, _) => { _hoverX = -1; _c.Invalidate(); };
        ActualThemeChanged += (_, _) => _c.Invalidate();
    }

    public void Refresh() => _c.Invalidate();

    public void Freeze(bool on)
    {
        FrozenEnd = on && Source is { Count: > 0 } ? Source[Source.Count - 1].T : null;
        _c.Invalidate();
    }

    static double NiceStep(double range, int target)
    {
        if (range <= 0 || !double.IsFinite(range)) return 1;
        double raw = range / target;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / mag;
        double step = n < 1.5 ? 1 : n < 3 ? 2 : n < 7 ? 5 : 10;
        return step * mag;
    }

    string FmtV(double v, double step = 0)
    {
        int d = step > 0 ? (step >= 1 ? 0 : step >= 0.1 ? 1 : 2) : Decimals;
        return v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
    }

    void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        float W = (float)sender.ActualWidth, H = (float)sender.ActualHeight;
        if (W < 12 || H < 12) return;

        bool dark = ActualTheme == ElementTheme.Dark;
        var cText = dark ? Color.FromArgb(160, 255, 255, 255) : Color.FromArgb(150, 0, 0, 0);
        var cGrid = dark ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);
        var cCursor = dark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(80, 0, 0, 0);
        var cRing = dark ? Color.FromArgb(255, 40, 40, 42) : Colors.White;

        float L = Compact ? 2 : 52, R = Compact ? 8 : 14;
        float T = Compact ? 8 : (Series.Count > 0 ? 30 : 8), B = Compact ? 6 : 26;
        var plot = new Rect(L, T, Math.Max(10, W - L - R), Math.Max(10, H - T - B));

        using var fmt = new CanvasTextFormat { FontFamily = "Segoe UI Variable Text", FontSize = 11 };
        using var fmtR = new CanvasTextFormat { FontFamily = "Segoe UI Variable Text", FontSize = 11, HorizontalAlignment = CanvasHorizontalAlignment.Right, VerticalAlignment = CanvasVerticalAlignment.Center };
        using var fmtC = new CanvasTextFormat { FontFamily = "Segoe UI Variable Text", FontSize = 11, HorizontalAlignment = CanvasHorizontalAlignment.Center };

        var src = Source;
        if (src == null || src.Count == 0 || Series.Count == 0)
        {
            if (!Compact)
            {
                using var fmtMid = new CanvasTextFormat { FontFamily = "Segoe UI Variable Text", FontSize = 13, HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center };
                ds.DrawText("Waiting for data…", new Rect(0, 0, W, H), cText, fmtMid);
            }
            return;
        }

        // ---- x range
        double tEnd = FrozenEnd ?? src[src.Count - 1].T;
        double tStart = WindowSeconds > 0 ? tEnd - WindowSeconds : src[0].T;
        if (WindowSeconds <= 0 && tEnd - tStart < 10) tEnd = tStart + 10;
        double span = tEnd - tStart;
        int i0 = Analysis.LowerBound(src, tStart);
        int i1 = Math.Min(src.Count - 1, Analysis.LowerBound(src, tEnd + 1e-9) - 1);
        if (i0 > i1) return;

        // ---- y range
        double ymin = double.MaxValue, ymax = double.MinValue;
        foreach (var s in Series)
            for (int i = i0; i <= i1; i++)
            {
                double v = s.Selector(src[i]);
                if (!double.IsFinite(v)) continue;
                if (v < ymin) ymin = v;
                if (v > ymax) ymax = v;
            }
        if (ymin > ymax) return;
        if (ymax - ymin < 1e-9) { ymin -= 1; ymax += 1; }
        double pad = (ymax - ymin) * 0.12;
        double lo = ymin - pad, hi = ymax + pad;
        if (ymin >= 0 && ymin <= 0.4 * ymax) lo = 0;
        double step = NiceStep(hi - lo, Compact ? 3 : 5);
        if (!Compact) { lo = Math.Floor(lo / step) * step; hi = Math.Ceiling(hi / step) * step; }

        float X(double t) => (float)(plot.X + (t - tStart) / span * plot.Width);
        float Y(double v) => (float)(plot.Y + (1 - (v - lo) / (hi - lo)) * plot.Height);

        // ---- grid + y labels
        if (!Compact)
        {
            for (double v = lo; v <= hi + step * 0.01; v += step)
            {
                float y = Y(v);
                ds.DrawLine((float)plot.X, y, (float)(plot.X + plot.Width), y, cGrid, 1);
                ds.DrawText(FmtV(v, step), new Rect(0, y - 9, L - 8, 18), cText, fmtR);
            }
            double ts = NiceStep(span, 5);
            for (double t = Math.Ceiling(tStart / ts) * ts; t <= tEnd + 1e-9; t += ts)
            {
                float x = X(t);
                if (x < plot.X - 1 || x > plot.X + plot.Width + 1) continue;
                ds.DrawText(Ui.Time(t), new Rect(x - 30, H - B + 6, 60, 16), cText, fmtC);
            }
        }

        // ---- series
        int count = i1 - i0 + 1;
        int stride = Math.Max(1, count / Math.Max(1, (int)(plot.Width * 1.5)));
        var stroke = new CanvasStrokeStyle { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round };
        float baseY = (float)(plot.Y + plot.Height);

        foreach (var s in Series)
        {
            // line (breaks at NaN)
            using (var pb = new CanvasPathBuilder(ds))
            {
                bool open = false, any = false;
                for (int i = i0; i <= i1; i += stride)
                {
                    int idx = i;
                    double v = s.Selector(src[idx]);
                    if (!double.IsFinite(v)) { if (open) { pb.EndFigure(CanvasFigureLoop.Open); open = false; } continue; }
                    var p = new Vector2(X(src[idx].T), Y(v));
                    if (!open) { pb.BeginFigure(p); open = true; } else pb.AddLine(p);
                    any = true;
                }
                // append the true last point
                double vl = s.Selector(src[i1]);
                if (double.IsFinite(vl))
                {
                    var p = new Vector2(X(src[i1].T), Y(vl));
                    if (!open) { pb.BeginFigure(p); open = true; } else pb.AddLine(p);
                    any = true;
                }
                if (open) pb.EndFigure(CanvasFigureLoop.Open);
                if (any)
                {
                    using var geo = CanvasGeometry.CreatePath(pb);
                    ds.DrawGeometry(geo, s.Color, Compact ? 2f : 2.2f, stroke);
                }
            }

            // gradient area
            if (s.Fill)
            {
                using var pb = new CanvasPathBuilder(ds);
                bool started = false; float lastX = 0;
                for (int i = i0; i <= i1; i += stride)
                {
                    double v = s.Selector(src[i]);
                    if (!double.IsFinite(v)) continue;
                    float x = X(src[i].T);
                    if (!started) { pb.BeginFigure(new Vector2(x, baseY)); started = true; }
                    pb.AddLine(new Vector2(x, Y(v)));
                    lastX = x;
                }
                if (started)
                {
                    pb.AddLine(new Vector2(lastX, baseY));
                    pb.EndFigure(CanvasFigureLoop.Closed);
                    using var geo = CanvasGeometry.CreatePath(pb);
                    using var brush = new CanvasLinearGradientBrush(ds, Color.FromArgb(80, s.Color.R, s.Color.G, s.Color.B), Color.FromArgb(0, s.Color.R, s.Color.G, s.Color.B))
                    {
                        StartPoint = new Vector2(0, (float)plot.Y),
                        EndPoint = new Vector2(0, baseY)
                    };
                    ds.FillGeometry(geo, brush);
                }
            }

            // latest-value marker
            for (int i = i1; i >= i0; i--)
            {
                double v = s.Selector(src[i]);
                if (!double.IsFinite(v)) continue;
                var p = new Vector2(X(src[i].T), Y(v));
                ds.FillCircle(p, 5f, cRing);
                ds.FillCircle(p, 3.5f, s.Color);
                break;
            }
        }

        // ---- legend
        if (!Compact && Series.Count > 0)
        {
            float lx = (float)plot.X;
            foreach (var s in Series)
            {
                ds.FillCircle(lx + 4, 14, 4, s.Color);
                using var tl = new CanvasTextLayout(ds, s.Name, fmt, 300, 18);
                ds.DrawTextLayout(tl, lx + 13, 5, cText);
                lx += 13 + (float)tl.LayoutBounds.Width + 18;
            }
        }

        // ---- hover cursor + tooltip
        if (!Compact && _hoverX >= plot.X && _hoverX <= plot.X + plot.Width)
        {
            double tHover = tStart + (_hoverX - plot.X) / plot.Width * span;
            int k = Analysis.LowerBound(src, tHover);
            if (k >= src.Count) k = src.Count - 1;
            if (k > i0 && Math.Abs(src[k - 1].T - tHover) < Math.Abs(src[k].T - tHover)) k--;
            k = Math.Clamp(k, i0, i1);
            var smp = src[k];
            float cx = X(smp.T);
            ds.DrawLine(cx, (float)plot.Y, cx, baseY, cCursor, 1);

            var lines = new List<(string text, Color color)> { (Ui.Time(smp.T), cText) };
            foreach (var s in Series)
            {
                double v = s.Selector(smp);
                if (double.IsFinite(v))
                {
                    ds.FillCircle(cx, Y(v), 4.5f, cRing);
                    ds.FillCircle(cx, Y(v), 3.2f, s.Color);
                }
                lines.Add(($"{s.Name}  {(double.IsFinite(v) ? FmtV(v) : "—")} {Unit}".TrimEnd(), s.Color));
            }

            float tw = 0;
            foreach (var l in lines)
            {
                using var tl = new CanvasTextLayout(ds, l.text, fmt, 400, 18);
                tw = Math.Max(tw, (float)tl.LayoutBounds.Width);
            }
            float bw = tw + 22, bh = lines.Count * 17 + 14;
            float bx = cx + 14; if (bx + bw > W - 4) bx = cx - 14 - bw;
            float by = (float)plot.Y + 6;
            var rect = new Rect(bx, by, bw, bh);
            ds.FillRoundedRectangle(rect, 9, 9, dark ? Color.FromArgb(240, 44, 44, 46) : Color.FromArgb(245, 255, 255, 255));
            ds.DrawRoundedRectangle(rect, 9, 9, cGrid, 1);
            for (int n = 0; n < lines.Count; n++)
                ds.DrawText(lines[n].text, bx + 11, by + 7 + n * 17, n == 0 ? cText : (dark ? Colors.White : Colors.Black), fmt);
        }
    }
}
