using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Color = Windows.UI.Color;

namespace FswMonitor.Controls;

public sealed partial class CalibrationCard : UserControl
{
    readonly AppState S = AppState.I;
    CalChannel _ch;
    string _unit = "";
    Func<Sample, double> _raw = _ => double.NaN, _cal = _ => double.NaN;
    (double mean, double sd, int n)? _a, _b;
    const int CaptureSamples = 8;      // ~4 s at 2 Hz

    public CalibrationCard() => InitializeComponent();

    public void Configure(CalChannel ch, string title, string unit, Color accent, Func<Sample, double> raw, Func<Sample, double> cal)
    {
        _ch = ch; _unit = unit; _raw = raw; _cal = cal;
        TitleText.Text = title.ToUpperInvariant();
        Dot.Fill = Ui.Brush(accent);
        RefA.Header = $"Reference ({unit})";
        RefB.Header = $"Reference ({unit})";
        Refresh();
    }

    void OnSensitivityChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged can fire during InitializeComponent, before RefA/RefB exist.
        if (RefA is null || RefB is null || SensitivityBox?.SelectedItem is not ComboBoxItem item)
            return;

        if (double.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double step))
        {
            RefA.SmallChange = step;
            RefB.SmallChange = step;
            RefA.LargeChange = step * 10;
            RefB.LargeChange = step * 10;
        }
    }

    /// <summary>Refresh live readouts + stored calibration summary.</summary>
    public void Refresh()
    {
        var c = Calibration.Get(_ch);
        StatusText.Text = c.IsCalibrated ? $"Calibrated {c.UpdatedUtc!.Value.ToLocalTime():dd MMM yyyy HH:mm} · {c.Method}" : "Factory default (not calibrated)";
        FormulaText.Text = $"y = {c.Gain:0.####} · x {(c.Offset < 0 ? "−" : "+")} {Math.Abs(c.Offset):0.###}";

        var l = S.Samples;
        if (S.Running && l.Count > 0)
        {
            var s = l[l.Count - 1];
            RawText.Text = $"{Ui.F(_raw(s), 2)} {_unit}";
            CalText.Text = $"{Ui.F(_cal(s), 2)} {_unit}";
            var w = Window(CaptureSamples);
            NoiseText.Text = w.n >= 3 ? $"{w.sd:F2}" : "—";
        }
        else
        {
            RawText.Text = CalText.Text = NoiseText.Text = "—";
        }
    }

    (double mean, double sd, int n) Window(int count)
    {
        var l = S.Samples;
        double sum = 0, sumSq = 0; int n = 0;
        for (int i = l.Count - 1; i >= 0 && n < count; i--)
        {
            double v = _raw(l[i]);
            if (!double.IsFinite(v)) continue;
            sum += v; sumSq += v * v; n++;
        }
        if (n == 0) return (double.NaN, double.NaN, 0);
        double mean = sum / n;
        return (mean, Math.Sqrt(Math.Max(0, sumSq / n - mean * mean)), n);
    }

    bool TryCapture(out (double mean, double sd, int n) cap)
    {
        cap = default;
        if (!S.Running) { Show(InfoBarSeverity.Warning, "Start streaming first", "Press Start above — captures use the live raw readings."); return false; }
        cap = Window(CaptureSamples);
        if (cap.n < 4) { Show(InfoBarSeverity.Warning, "Not enough data yet", "Wait a few seconds for more samples, then capture again."); return false; }
        return true;
    }

    void OnCaptureA(object sender, RoutedEventArgs e)
    {
        if (!TryCapture(out var cap)) return;
        _a = cap;
        CapAText.Text = $"Raw {cap.mean:F2} ± {cap.sd:F2} {_unit}  ({cap.n} samples)";
        Msg.IsOpen = false;
    }

    void OnCaptureB(object sender, RoutedEventArgs e)
    {
        if (!TryCapture(out var cap)) return;
        _b = cap;
        CapBText.Text = $"Raw {cap.mean:F2} ± {cap.sd:F2} {_unit}  ({cap.n} samples)";
        Msg.IsOpen = false;
    }

    void OnApply2(object sender, RoutedEventArgs e)
    {
        if (_a is null || _b is null) { Show(InfoBarSeverity.Warning, "Capture both points", "Capture Point A and Point B before applying."); return; }
        double refA = RefA.Value, refB = RefB.Value;
        if (!Calibration.TwoPoint(_a.Value.mean, refA, _b.Value.mean, refB, out var gain, out var offset, out var err))
        { Show(InfoBarSeverity.Error, "Cannot calibrate", err); return; }
        Calibration.Commit(_ch, "2-point",gain, offset,
            $"A: raw {_a.Value.mean:F3} = ref {refA:F3}; B: raw {_b.Value.mean:F3} = ref {refB:F3}");
        Show(InfoBarSeverity.Success, "Calibration applied", $"y = {gain:0.####}·x {(offset < 0 ? "−" : "+")} {Math.Abs(offset):0.###}. New samples use it immediately.");
        Refresh();
    }

    void OnApply1(object sender, RoutedEventArgs e)
    {
        if (_a is null) { Show(InfoBarSeverity.Warning, "Capture Point A", "Capture Point A and enter its reference value."); return; }
        double refA = RefA.Value;
        if (!double.IsFinite(refA)) { Show(InfoBarSeverity.Warning, "Enter a reference", "Type the true value for Point A."); return; }
        var c = Calibration.Get(_ch);
        double offset = refA - c.Gain * _a.Value.mean;
        Calibration.Commit(_ch, "Zero (offset only)", c.Gain, offset, $"A: raw {_a.Value.mean:F3} = ref {refA:F3}");
        Show(InfoBarSeverity.Success, "Offset applied", $"Offset set to {offset:0.###} {_unit}.");
        Refresh();
    }

    void OnReset(object sender, RoutedEventArgs e)
    {
        Calibration.Reset(_ch);
        _a = _b = null;
        CapAText.Text = CapBText.Text = "Not captured";
        Show(InfoBarSeverity.Informational, "Reset", "Calibration returned to factory default (gain 1, offset 0).");
        Refresh();
    }

    void Show(InfoBarSeverity sev, string title, string msg)
    {
        Msg.Severity = sev; Msg.Title = title; Msg.Message = msg; Msg.IsOpen = true;
    }
}
