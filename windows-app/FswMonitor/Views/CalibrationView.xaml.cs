using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FswMonitor.Views;

public sealed partial class CalibrationView : UserControl
{
    readonly AppState S = AppState.I;

    public CalibrationView()
    {
        InitializeComponent();
        CardT1.Configure(CalChannel.T1, "Temperature 1", "°C", Ui.Orange, s => s.RawT1, s => s.T1);
        CardT2.Configure(CalChannel.T2, "Temperature 2", "°C", Ui.Pink, s => s.RawT2, s => s.T2);
        CardT3.Configure(CalChannel.T3, "Temperature 3", "°C", Ui.Teal, s => s.RawT3, s => s.T3);
        CardT4.Configure(CalChannel.T4, "Temperature 4", "°C", Ui.Green, s => s.RawT4, s => s.T4);
        CardT5.Configure(CalChannel.T5, "Temperature 5", "°C", Ui.Yellow, s => s.RawT5, s => s.T5);
        CardT6.Configure(CalChannel.T6, "Temperature 6", "°C", Ui.Purple, s => s.RawT6, s => s.T6);
        CardForce.Configure(CalChannel.Force, "Force", "N", Ui.Blue, s => s.RawForce, s => s.Force);

        S.SampleAdded += () => { if (Visibility == Visibility.Visible) RefreshAll(); };
        S.StateChanged += RefreshAll;
        Calibration.Changed += RefreshAll;
        RefreshAll();
    }

    void RefreshAll()
    {
        CardT1.Refresh(); CardT2.Refresh(); CardT3.Refresh(); CardT4.Refresh(); CardT5.Refresh(); CardT6.Refresh(); CardForce.Refresh();

        var items = Calibration.Data.History.Take(60).Select(h => h.Display).ToList();
        HistoryList.ItemsSource = items;
        NoHistory.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ForceZeroText.Text = S.Settings.ForceZeroOffsetN == 0 ? "No software zero" : $"Zero offset: {S.Settings.ForceZeroOffsetN:F3} N";

        bool connected = S.IsConnected;
        RunButton.IsEnabled = connected && !S.Starting;
        RunButton.Content = S.Running ? "Stop" : S.Starting ? "Starting…" : "Start";
        Hint.Text = !connected ? "Connect to the device on the Live page first."
                  : S.Running ? "Streaming — you can capture calibration points now."
                  : "Press Start to stream live readings, then capture your reference points.";
    }

    void OnZeroLoadCell(object sender, RoutedEventArgs e)
    {
        if (S.ZeroLoadCell()) RefreshAll();
    }

    void OnClearLoadCellZero(object sender, RoutedEventArgs e)
    {
        S.ClearLoadCellZero();
        RefreshAll();
    }

    async void OnRun(object sender, RoutedEventArgs e) => await S.ToggleRunAsync();
}
