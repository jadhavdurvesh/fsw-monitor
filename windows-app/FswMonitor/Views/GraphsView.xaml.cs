using FswMonitor.Controls;
using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FswMonitor.Views;

public sealed partial class GraphsView : UserControl
{
    readonly AppState S = AppState.I;
    LineChart[] _charts = Array.Empty<LineChart>();

    public GraphsView()
    {
        InitializeComponent();
        _charts = new[] { ChartTemp, ChartDelta, ChartForce, ChartVib };

        ChartTemp.Unit = "°C"; ChartDelta.Unit = "°C"; ChartForce.Unit = "N"; ChartVib.Unit = "m/s²";
        ChartVib.Decimals = 2;

        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 1", Color = Ui.Orange, Fill = true, Selector = s => s.T1 });
        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 2", Color = Ui.Pink, Selector = s => s.T2 });
        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 3", Color = Ui.Teal, Selector = s => s.T3 });
        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 4", Color = Ui.Green, Selector = s => s.T4 });
        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 5", Color = Ui.Yellow, Selector = s => s.T5 });
        ChartTemp.Series.Add(new ChartSeries { Name = "Temperature 6", Color = Ui.Purple, Selector = s => s.T6 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT1", Color = Ui.Orange, Selector = s => s.DT1 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT2", Color = Ui.Pink, Selector = s => s.DT2 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT3", Color = Ui.Teal, Selector = s => s.DT3 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT4", Color = Ui.Green, Selector = s => s.DT4 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT5", Color = Ui.Yellow, Selector = s => s.DT5 });
        ChartDelta.Series.Add(new ChartSeries { Name = "ΔT6", Color = Ui.Purple, Selector = s => s.DT6 });
        ChartForce.Series.Add(new ChartSeries { Name = "Force", Color = Ui.Blue, Fill = true, Selector = s => s.Force });
        ChartVib.Series.Add(new ChartSeries { Name = "Resultant", Color = Ui.Purple, Selector = s => s.Vib });
        ChartVib.Series.Add(new ChartSeries { Name = "X", Color = Ui.Teal, Selector = s => s.X });
        ChartVib.Series.Add(new ChartSeries { Name = "Y", Color = Ui.Green, Selector = s => s.Y });
        ChartVib.Series.Add(new ChartSeries { Name = "Z", Color = Ui.Yellow, Selector = s => s.Z });

        WindowBar.SelectedItem = WindowBar.Items[1];
        Bind();

        S.SampleAdded += () => { if (Visibility == Visibility.Visible && !S.ReviewMode) Refresh(); };
        S.SessionReset += () => { PauseToggle.IsChecked = false; Refresh(); };
        S.ViewChanged += () =>
        {
            Bind();
            if (S.ReviewMode) WindowBar.SelectedItem = WindowBar.Items[3];   // whole session
            Refresh();
        };
    }

    void Bind()
    {
        foreach (var c in _charts) c.Source = S.ViewSamples;
        ReviewBar.IsOpen = S.ReviewMode;
        ReviewBar.Message = S.ReviewMode ? S.ReviewName : "";
    }

    public void RefreshNow() => Refresh();

    void Refresh() { foreach (var c in _charts) c.Refresh(); }

    void OnWindowChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tag && double.TryParse(tag, out var secs))
        {
            foreach (var c in _charts) c.WindowSeconds = secs;
            Refresh();
        }
    }

    void OnPauseChanged(object sender, RoutedEventArgs e)
    {
        bool on = PauseToggle.IsChecked == true;
        PauseToggle.Content = on ? "Resume" : "Pause";
        foreach (var c in _charts) c.Freeze(on);
    }

    void OnBackToLive(object sender, RoutedEventArgs e) => S.ExitReview();
}
