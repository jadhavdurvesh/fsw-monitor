using FswMonitor.Core;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace FswMonitor.Views;

public sealed partial class ThermalMapView : UserControl
{
    readonly AppState S = AppState.I;
    ThermalMapping.Layout _layout = ThermalMapping.LoadLayout();
    readonly DispatcherQueueTimer _timer;
    List<ThermalMapping.Frame> _frames = new();
    int _index;
    bool _rendering;
    double _min, _max;

    public ThermalMapView()
    {
        InitializeComponent();
        LoadLayoutControls();
        _timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => { if (_frames.Count == 0) return; _index = (_index + 1) % _frames.Count; Render(); };
        S.SampleAdded += Capture;
        S.SessionReset += () => { _frames.Clear(); _index = 0; RefreshFromSamples(); };
        S.ViewChanged += RefreshFromSamples;
        RefreshFromSamples();
    }

    void LoadLayoutControls()
    {
        PlateLengthBox.Value = _layout.PlateLengthMm;
        PlateWidthBox.Value = _layout.PlateWidthMm;
        SetSensorBoxes("T1", T1X, T1Y);
        SetSensorBoxes("T2", T2X, T2Y);
        SetSensorBoxes("T3", T3X, T3Y);
        SetSensorBoxes("T4", T4X, T4Y);
        SetSensorBoxes("T5", T5X, T5Y);
        SetSensorBoxes("T6", T6X, T6Y);
    }

    void SetSensorBoxes(string id, NumberBox xBox, NumberBox yBox)
    {
        var sensor = _layout.Sensors.FirstOrDefault(p => p.Id == id);
        if (sensor == null) return;
        xBox.Value = sensor.Xmm;
        yBox.Value = sensor.Ymm;
    }

    void OnApplyLayout(object sender, RoutedEventArgs e)
    {
        double length = PlateLengthBox.Value;
        double width = PlateWidthBox.Value;
        if (!double.IsFinite(length) || !double.IsFinite(width) || length <= 0 || width <= 0)
        {
            ShowLayoutMessage("Invalid plate dimensions", "Enter positive, finite plate dimensions in millimetres.", InfoBarSeverity.Warning);
            return;
        }

        var positions = new (string Id, double X, double Y)[]
        {
            ("T1", T1X.Value, T1Y.Value),
            ("T2", T2X.Value, T2Y.Value),
            ("T3", T3X.Value, T3Y.Value),
            ("T4", T4X.Value, T4Y.Value),
            ("T5", T5X.Value, T5Y.Value),
            ("T6", T6X.Value, T6Y.Value)
        };

        foreach (var p in positions)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.X < 0 || p.X > length || p.Y < 0 || p.Y > width)
            {
                ShowLayoutMessage("Sensor position out of range", $"{p.Id} must be within the plate: X 0–{length:F1} mm and Y 0–{width:F1} mm.", InfoBarSeverity.Warning);
                return;
            }
        }

        _layout.PlateLengthMm = length;
        _layout.PlateWidthMm = width;
        foreach (var p in positions)
        {
            var sensor = _layout.Sensors.FirstOrDefault(s => s.Id == p.Id);
            if (sensor != null) { sensor.Xmm = p.X; sensor.Ymm = p.Y; }
        }

        ThermalMapping.SaveLayout(_layout);
        RefreshFromSamples();
        ShowLayoutMessage("Layout applied", "Sensor positions saved. All available thermal frames have been recalculated.", InfoBarSeverity.Success);
    }

    void OnResetLayout(object sender, RoutedEventArgs e)
    {
        _layout = ThermalMapping.DefaultLayout();
        ThermalMapping.SaveLayout(_layout);
        LoadLayoutControls();
        RefreshFromSamples();
        ShowLayoutMessage("Example layout restored", "The default example sensor layout has been restored and saved on this PC.", InfoBarSeverity.Informational);
    }

    void ShowLayoutMessage(string title, string message, InfoBarSeverity severity)
    {
        LayoutMessage.Title = title;
        LayoutMessage.Message = message;
        LayoutMessage.Severity = severity;
        LayoutMessage.IsOpen = true;
    }

    void Capture()
    {
        if (S.Samples.Count == 0) return;
        _frames.Add(ThermalMapping.BuildFrame(S.Samples[^1], _layout));
        if (_frames.Count == 1 || _frames.Count % 4 == 0) RefreshFromSamples();
    }

    void RefreshFromSamples()
    {
        var samples = S.ViewSamples;
        _frames = samples.Select(s => ThermalMapping.BuildFrame(s, _layout)).ToList();
        _index = Math.Clamp(_index, 0, Math.Max(0, _frames.Count - 1));
        Timeline.Maximum = Math.Max(0, _frames.Count - 1);
        var values = _frames.SelectMany(f => f.SensorValuesC).Where(v => v.HasValue && double.IsFinite(v.Value)).Select(v => v!.Value).ToArray();
        _min = values.Length == 0 ? 0 : values.Min();
        _max = values.Length == 0 ? 1 : values.Max();
        RangeText.Text = values.Length == 0 ? "No temperature samples" : $"{_min:F1}–{_max:F1} °C · fixed scale";
        Subtitle.Text = S.ReviewMode ? $"Saved session · {S.ReviewName} · {_frames.Count} frames" : $"Live session · {_frames.Count} thermal frames";
        Render();
    }

    void Render()
    {
        if (_rendering) return;
        _rendering = true;
        if (_frames.Count == 0) { MapGrid.Children.Clear(); FrameText.Text = "Waiting for samples"; _rendering = false; return; }
        var f = _frames[_index];
        MapGrid.Children.Clear();
        MapGrid.RowDefinitions.Clear(); MapGrid.ColumnDefinitions.Clear();
        for (int y = 0; y < f.Rows; y++) MapGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int x = 0; x < f.Columns; x++) MapGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int y = 0; y < f.Rows; y++)
        for (int x = 0; x < f.Columns; x++)
        {
            var v = f.GridC[y * f.Columns + x];
            var rect = new Rectangle { Fill = new SolidColorBrush(v.HasValue ? ColorFor(v.Value) : Color.FromArgb(255, 45, 52, 61)) };
            Grid.SetRow(rect, y); Grid.SetColumn(rect, x); MapGrid.Children.Add(rect);
        }
        foreach (var p in _layout.Sensors)
        {
            var marker = new Border { Background = new SolidColorBrush(Colors.Black), BorderBrush = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Width = 28, Height = 28, Child = new TextBlock { Text = p.Id, Foreground = new SolidColorBrush(Colors.White), FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            marker.HorizontalAlignment = HorizontalAlignment.Center; marker.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(marker, Math.Clamp((int)Math.Round((1 - p.Ymm / _layout.PlateWidthMm) * (f.Rows - 1)), 0, f.Rows - 1));
            Grid.SetColumn(marker, Math.Clamp((int)Math.Round(p.Xmm / _layout.PlateLengthMm * (f.Columns - 1)), 0, f.Columns - 1));
            MapGrid.Children.Add(marker);
        }
        Timeline.Value = _index;
        FrameText.Text = $"Frame {_index + 1}/{_frames.Count} · {f.ElapsedSeconds:F2} s · {f.Timestamp:HH:mm:ss}";
        _rendering = false;
    }

    Color ColorFor(double value)
    {
        double t = _max <= _min ? .5 : Math.Clamp((value - _min) / (_max - _min), 0, 1);
        (byte r, byte g, byte b)[] stops = { (24,60,186), (8,169,196), (40,180,90), (242,213,60), (237,101,43), (199,25,38) };
        double z = t * (stops.Length - 1); int i = Math.Min(stops.Length - 2, (int)z); double a = z - i;
        byte L(byte p, byte q) => (byte)Math.Clamp((int)Math.Round(p + (q - p) * a), 0, 255);
        return Color.FromArgb(255, L(stops[i].r, stops[i+1].r), L(stops[i].g, stops[i+1].g), L(stops[i].b, stops[i+1].b));
    }

    void OnTimelineChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_rendering || _frames.Count == 0) return;
        _index = Math.Clamp((int)Math.Round(e.NewValue), 0, _frames.Count - 1);
        if (Math.Abs(Timeline.Value - _index) > .01) Timeline.Value = _index;
        if (IsLoaded) RenderFrameOnly();
    }
    void RenderFrameOnly() { if (_frames.Count > 0) { int i = _index; _index = -1; _index = i; Render(); } }
    void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_timer.IsRunning) { _timer.Stop(); PlayButton.Content = "▶ Play"; }
        else if (_frames.Count > 0) { SetSpeed(); _timer.Start(); PlayButton.Content = "Ⅱ Pause"; }
    }
    void OnStep(object sender, RoutedEventArgs e) { _timer.Stop(); PlayButton.Content = "▶ Play"; if (_frames.Count > 0) { _index = (_index + 1) % _frames.Count; Render(); } }
    void OnSpeedChanged(object sender, SelectionChangedEventArgs e) { if (_timer != null && _timer.IsRunning) SetSpeed(); }
    void SetSpeed()
    {
        if (SpeedBox.SelectedItem is ComboBoxItem item && double.TryParse(item.Tag?.ToString(), out var speed))
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, 500 / speed));
    }
}