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
        CardForce.Configure(CalChannel.Force, "Force", "N", Ui.Blue, s => s.RawForce, s => s.Force);

        S.SampleAdded += () => { if (Visibility == Visibility.Visible) RefreshAll(); };
        S.StateChanged += RefreshAll;
        Calibration.Changed += RefreshAll;
        RefreshAll();
    }

    void RefreshAll()
    {
        CardT1.Refresh(); CardT2.Refresh(); CardForce.Refresh();

        var items = Calibration.Data.History.Take(60).Select(h => h.Display).ToList();
        HistoryList.ItemsSource = items;
        NoHistory.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool connected = S.Ble.State == ConnState.Connected;
        RunButton.IsEnabled = connected && !S.Starting;
        RunButton.Content = S.Running ? "Stop" : S.Starting ? "Starting…" : "Start";
        Hint.Text = !connected ? "Connect to the device on the Live page first."
                  : S.Running ? "Streaming — you can capture calibration points now."
                  : "Press Start to stream live readings, then capture your reference points.";
    }

    async void OnRun(object sender, RoutedEventArgs e) => await S.ToggleRunAsync();
}
