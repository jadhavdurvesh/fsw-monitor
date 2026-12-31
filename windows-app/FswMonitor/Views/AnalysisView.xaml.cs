using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FswMonitor.Views;

public sealed partial class AnalysisView : UserControl
{
    readonly AppState S = AppState.I;
    bool _loading;
    DateTime _lastUpdate = DateTime.MinValue;

    public AnalysisView()
    {
        InitializeComponent();

        ChartGradient.Unit = "°C"; ChartGradient.Decimals = 1; ChartGradient.WindowSeconds = 0;
        ChartGradient.Series.Add(new ChartSeries { Name = "T1 − T2", Color = Ui.Teal, Fill = true, Selector = s => s.Gradient });
        ChartRate.Unit = "°C/s"; ChartRate.Decimals = 2; ChartRate.WindowSeconds = 0;
        ChartRate.Series.Add(new ChartSeries { Name = "T1", Color = Ui.Orange, Selector = s => s.Rate1 });
        ChartRate.Series.Add(new ChartSeries { Name = "T2", Color = Ui.Pink, Selector = s => s.Rate2 });
        ChartRate.Series.Add(new ChartSeries { Name = "T3", Color = Ui.Teal, Selector = s => s.Rate3 });
        ChartRate.Series.Add(new ChartSeries { Name = "T4", Color = Ui.Green, Selector = s => s.Rate4 });
        ChartRate.Series.Add(new ChartSeries { Name = "T5", Color = Ui.Yellow, Selector = s => s.Rate5 });
        ChartRate.Series.Add(new ChartSeries { Name = "T6", Color = Ui.Purple, Selector = s => s.Rate6 });

        _loading = true;
        AlarmSwitch.IsOn = S.Settings.AlarmsEnabled;
        LimT1.Value = S.Settings.MaxT1; LimT2.Value = S.Settings.MaxT2;
        LimT3.Value = S.Settings.MaxT3; LimT4.Value = S.Settings.MaxT4; LimT5.Value = S.Settings.MaxT5; LimT6.Value = S.Settings.MaxT6;
        LimForce.Value = S.Settings.MaxForce; LimVib.Value = S.Settings.MaxVib;
        _loading = false;

        Bind();
        S.SampleAdded += () =>
        {
            // throttle: statistics are O(n)
            if (Visibility == Visibility.Visible && !S.ReviewMode && (DateTime.Now - _lastUpdate).TotalMilliseconds > 900) Update();
        };
        S.SessionReset += Update;
        S.ViewChanged += () => { Bind(); Update(); };
        S.StateChanged += () => { if (Visibility == Visibility.Visible) UpdateTiles(); };
    }

    void Bind()
    {
        ChartGradient.Source = S.ViewSamples;
        ChartRate.Source = S.ViewSamples;
        ReviewBar.IsOpen = S.ReviewMode;
        ReviewBar.Message = S.ReviewMode ? S.ReviewName : "";
        SourceText.Text = S.ReviewMode ? $"Saved session · {S.ReviewName}" : "Live session";
    }

    public void RefreshNow() => Update();

    void UpdateTiles()
    {
        var l = S.ViewSamples;
        double dur = l.Count > 0 ? l[l.Count - 1].T - l[0].T : 0;
        TileDuration.Text = l.Count > 0 ? Ui.Time(dur) : "—";
        TileSamples.Text = l.Count.ToString();
        TileRate.Text = dur > 1 ? $"{(l.Count - 1) / dur:F1} Hz" : "—";
        TileLost.Text = S.ReviewMode ? "—" : S.LostPackets.ToString();
    }

    void Update()
    {
        _lastUpdate = DateTime.Now;
        var l = S.ViewSamples;
        UpdateTiles();
        ChartGradient.Refresh(); ChartRate.Refresh();

        var rows = new List<StatRow>();
        void Add(string name, string unit, Func<Sample, double> sel, int d)
        {
            var st = Analysis.Compute(l, 0, sel);
            rows.Add(st.N == 0 ? new StatRow { Name = $"{name} ({unit})" } : new StatRow
            {
                Name = $"{name} ({unit})",
                Min = Ui.F(st.Min, d), Max = Ui.F(st.Max, d), Mean = Ui.F(st.Mean, d),
                Rms = Ui.F(st.Rms, d), Std = Ui.F(st.Std, d), PeakAt = Ui.Time(st.PeakAt)
            });
        }
        Add("Temperature 1", "°C", s => s.T1, 1);
        Add("Temperature 2", "°C", s => s.T2, 1);
        Add("Temperature 3", "°C", s => s.T3, 1);
        Add("Temperature 4", "°C", s => s.T4, 1);
        Add("Temperature 5", "°C", s => s.T5, 1);
        Add("Temperature 6", "°C", s => s.T6, 1);
        Add("ΔT1", "°C", s => s.DT1, 1);
        Add("ΔT2", "°C", s => s.DT2, 1);
        Add("ΔT3", "°C", s => s.DT3, 1);
        Add("ΔT4", "°C", s => s.DT4, 1);
        Add("ΔT5", "°C", s => s.DT5, 1);
        Add("ΔT6", "°C", s => s.DT6, 1);
        Add("Force", "N", s => s.Force, 1);
        Add("Vibration", "m/s²", s => s.Vib, 2);
        Add("Accel X", "m/s²", s => s.X, 2);
        Add("Accel Y", "m/s²", s => s.Y, 2);
        Add("Accel Z", "m/s²", s => s.Z, 2);
        StatsList.ItemsSource = rows;

        // insights
        var ins = new List<KeyValue>();
        if (l.Count > 0)
        {
            var last = l[l.Count - 1];
            var r1 = Analysis.Compute(l, 0, s => s.Rate1);
            var r2 = Analysis.Compute(l, 0, s => s.Rate2);
            var r3 = Analysis.Compute(l, 0, s => s.Rate3);
            var r4 = Analysis.Compute(l, 0, s => s.Rate4);
            var r5 = Analysis.Compute(l, 0, s => s.Rate5);
            var r6 = Analysis.Compute(l, 0, s => s.Rate6);
            var g = Analysis.Compute(l, 0, s => s.Gradient);
            int from = Analysis.LowerBound(l, last.T - 30);
            var f30 = Analysis.Compute(l, from, s => s.Force);
            var v30 = Analysis.Compute(l, from, s => s.Vib);

            ins.Add(new KeyValue { Key = "T1 heating rate now", Value = $"{Ui.Signed(last.Rate1, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T1 peak heating rate", Value = $"{Ui.F(r1.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T2 heating rate now", Value = $"{Ui.Signed(last.Rate2, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T2 peak heating rate", Value = $"{Ui.F(r2.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T3 heating rate now", Value = $"{Ui.Signed(last.Rate3, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T3 peak heating rate", Value = $"{Ui.F(r3.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T4 heating rate now", Value = $"{Ui.Signed(last.Rate4, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T4 peak heating rate", Value = $"{Ui.F(r4.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T5 heating rate now", Value = $"{Ui.Signed(last.Rate5, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T5 peak heating rate", Value = $"{Ui.F(r5.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T6 heating rate now", Value = $"{Ui.Signed(last.Rate6, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "T6 peak heating rate", Value = $"{Ui.F(r6.Max, 2)} °C/s" });
            ins.Add(new KeyValue { Key = "Gradient T1 − T2 now", Value = $"{Ui.Signed(last.Gradient)} °C" });
            ins.Add(new KeyValue { Key = "Largest gradient (|max|)", Value = $"{Ui.F(Math.Max(Math.Abs(g.Max), Math.Abs(g.Min)))} °C" });
            double cv = f30.N > 2 && Math.Abs(f30.Mean) > 0.5 ? f30.Std / Math.Abs(f30.Mean) * 100 : double.NaN;
            ins.Add(new KeyValue { Key = "Force variation, last 30 s (CV)", Value = double.IsFinite(cv) ? $"{cv:F1} %" : "—" });
            ins.Add(new KeyValue { Key = "Vibration RMS, last 30 s", Value = $"{Ui.F(v30.Rms, 2)} m/s²" });
            ins.Add(new KeyValue { Key = "Mean force over session", Value = $"{Ui.F(Analysis.Compute(l, 0, s => s.Force).Mean)} N" });
        }
        InsightsList.ItemsSource = ins;
    }

    void OnBackToLive(object sender, RoutedEventArgs e) => S.ExitReview();

    void OnAlarmToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Settings.AlarmsEnabled = AlarmSwitch.IsOn;
        S.SaveSettings();
    }

    void OnLimitChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        double V(NumberBox b) => double.IsFinite(b.Value) ? b.Value : 0;
        S.Settings.MaxT1 = V(LimT1); S.Settings.MaxT2 = V(LimT2);
        S.Settings.MaxT3 = V(LimT3); S.Settings.MaxT4 = V(LimT4); S.Settings.MaxT5 = V(LimT5); S.Settings.MaxT6 = V(LimT6);
        S.Settings.MaxForce = V(LimForce); S.Settings.MaxVib = V(LimVib);
        S.SaveSettings();
    }
}
