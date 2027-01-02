using System.Collections.ObjectModel;
using FswMonitor.Controls;
using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace FswMonitor.Views;

public sealed partial class LiveView : UserControl
{
    readonly AppState S = AppState.I;
    readonly ObservableCollection<DiscoveredDevice> _devices = new();
    readonly Dictionary<string, (Border chip, Ellipse dot)> _chips = new();
    bool _settingSensitivity;

    public LiveView()
    {
        InitializeComponent();
        _settingSensitivity = true;
        TemperatureDeadbandBox.Value = Math.Clamp(S.Settings.TemperatureDeadbandC, 0, 50);
        _settingSensitivity = false;

        CardT1.Configure("T1 · TEMPERATURE", "°C", Ui.Orange, S.Samples,
            new ChartSeries { Name = "T1", Color = Ui.Orange, Fill = true, Selector = s => s.T1 });
        CardT2.Configure("T2 · TEMPERATURE", "°C", Ui.Pink, S.Samples,
            new ChartSeries { Name = "T2", Color = Ui.Pink, Fill = true, Selector = s => s.T2 });
        CardT3.Configure("T3 · TEMPERATURE", "°C", Ui.Teal, S.Samples,
            new ChartSeries { Name = "T3", Color = Ui.Teal, Fill = true, Selector = s => s.T3 });
        CardT4.Configure("T4 · TEMPERATURE", "°C", Ui.Green, S.Samples,
            new ChartSeries { Name = "T4", Color = Ui.Green, Fill = true, Selector = s => s.T4 });
        CardT5.Configure("T5 · TEMPERATURE", "°C", Ui.Yellow, S.Samples,
            new ChartSeries { Name = "T5", Color = Ui.Yellow, Fill = true, Selector = s => s.T5 });
        CardT6.Configure("T6 · TEMPERATURE", "°C", Ui.Purple, S.Samples,
            new ChartSeries { Name = "T6", Color = Ui.Purple, Fill = true, Selector = s => s.T6 });
        CardForce.Configure("FORCE", "N", Ui.Blue, S.Samples,
            new ChartSeries { Name = "Force", Color = Ui.Blue, Fill = true, Selector = s => s.Force });
        CardVib.Configure("VIBRATION", "m/s²", Ui.Purple, S.Samples,
            new ChartSeries { Name = "Resultant", Color = Ui.Purple, Fill = true, Selector = s => s.Vib });

        Overview.Source = S.Samples;
        Overview.WindowSeconds = 120;
        Overview.Unit = "°C";
        Overview.Series.Add(new ChartSeries { Name = "Temperature 1", Color = Ui.Orange, Fill = true, Selector = s => s.T1 });
        Overview.Series.Add(new ChartSeries { Name = "Temperature 2", Color = Ui.Pink, Selector = s => s.T2 });
        Overview.Series.Add(new ChartSeries { Name = "Temperature 3", Color = Ui.Teal, Selector = s => s.T3 });
        Overview.Series.Add(new ChartSeries { Name = "Temperature 4", Color = Ui.Green, Selector = s => s.T4 });
        Overview.Series.Add(new ChartSeries { Name = "Temperature 5", Color = Ui.Yellow, Selector = s => s.T5 });
        Overview.Series.Add(new ChartSeries { Name = "Temperature 6", Color = Ui.Purple, Selector = s => s.T6 });

        foreach (var (key, label) in new[] { ("ACC", "ACC"), ("LOAD", "LOAD"), ("T1", "T1"), ("T2", "T2"), ("T3", "T3"), ("T4", "T4"), ("T5", "T5"), ("T6", "T6") })
        {
            var dot = new Ellipse { Width = 7, Height = 7, Fill = Ui.Brush(Ui.Gray), VerticalAlignment = VerticalAlignment.Center };
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4, 8, 4),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 5,
                    Children = { dot, new TextBlock { Text = label, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold } }
                }
            };
            _chips[key] = (chip, dot);
            SensorChips.Children.Add(chip);
        }

        DeviceList.ItemsSource = _devices;
        EventsList.ItemsSource = S.Events;

        S.SampleAdded += OnSample;
        S.SessionReset += OnReset;
        S.StateChanged += RefreshState;
        S.Ble.ScanningChanged += scanning => DispatcherQueue.TryEnqueue(() => ScanRing.IsActive = scanning);
        S.Ble.DeviceFound += d => DispatcherQueue.TryEnqueue(() =>
        {
            for (int i = 0; i < _devices.Count; i++)
                if (_devices[i].Address == d.Address) { _devices[i] = d; return; }
            _devices.Add(d);
            NoDevices.Visibility = Visibility.Collapsed;
        });
        RefreshState();
    }

    void OnTemperatureDeadbandChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_settingSensitivity || !double.IsFinite(args.NewValue)) return;
        S.SetTemperatureDeadband(args.NewValue);
    }

    void OnReset()
    {
        CardT1.SetValue("—", " ");
        CardT2.SetValue("—", " ");
        CardT3.SetValue("—", " ");
        CardT4.SetValue("—", " ");
        CardT5.SetValue("—", " ");
        CardT6.SetValue("—", " ");
        CardForce.SetValue("—", " ");
        CardVib.SetValue("—", " ");
        Overview.Refresh();
    }

    void OnSample()
    {
        var s = S.Samples[S.Samples.Count - 1];
        CardT1.SetValue(Ui.F(s.T1), $"Δ {Ui.Signed(s.DT1)} °C  ·  max {Ui.F(S.MaxT1)}");
        CardT2.SetValue(Ui.F(s.T2), $"Δ {Ui.Signed(s.DT2)} °C  ·  max {Ui.F(S.MaxT2)}");
        CardT3.SetValue(Ui.F(s.T3), $"Δ {Ui.Signed(s.DT3)} °C");
        CardT4.SetValue(Ui.F(s.T4), $"Δ {Ui.Signed(s.DT4)} °C");
        CardT5.SetValue(Ui.F(s.T5), $"Δ {Ui.Signed(s.DT5)} °C");
        CardT6.SetValue(Ui.F(s.T6), $"Δ {Ui.Signed(s.DT6)} °C");
        CardForce.SetValue(Ui.F(s.Force), $"max {Ui.F(S.MaxForce)} N");
        CardVib.SetValue(Ui.F(s.Vib, 2), $"X {Ui.F(s.X, 2)} · Y {Ui.F(s.Y, 2)} · Z {Ui.F(s.Z, 2)}");
        Overview.Refresh();
        Subtitle.Text = $"Recording · {Ui.Time(s.T)} · {S.Samples.Count} samples" + (S.LostPackets > 0 ? $" · {S.LostPackets} lost" : "");
    }

    void RefreshState()
    {
        var st = S.LinkState;
        bool connected = st == ConnState.Connected;
        ConnectButton.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        ConnectButton.IsEnabled = st == ConnState.Disconnected;
        DisconnectButton.Visibility = connected || st == ConnState.Reconnecting ? Visibility.Visible : Visibility.Collapsed;
        RefreshWifiPanel();

        PrimaryButton.IsEnabled = connected && !S.Starting;
        if (S.Running)
        {
            PrimaryButton.Content = "Stop";
            PrimaryButton.Style = null;
            PrimaryButton.Foreground = Ui.Brush(Ui.Red);
        }
        else
        {
            PrimaryButton.Content = S.Starting ? "Starting…" : "Start";
            PrimaryButton.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            PrimaryButton.ClearValue(Control.ForegroundProperty);
        }

        if (!S.Running)
            Subtitle.Text = st switch
            {
                ConnState.Connected => S.Starting ? "Capturing baselines — keep sensors still…" : $"Connected over {S.TransportLabel} to {S.LinkName} · ready",
                ConnState.Connecting => "Connecting…",
                ConnState.Reconnecting => "Connection lost — reconnecting…",
                _ => S.Wifi.Listening ? "Connect over Bluetooth, or switch the ESP32 on (WiFi receiver is listening)" : "Connect to the FSW device to start"
            };

        // sensor chips
        byte mask = S.HasStatus ? S.Status.SensorMask : (byte)0;
        void Chip(string key, byte bit)
        {
            bool ok = (mask & bit) != 0;
            _chips[key].dot.Fill = Ui.Brush(!S.HasStatus ? Ui.Gray : ok ? Ui.Green : Ui.Red);
        }

        // banner
        if (connected && S.HasStatus && (S.Status.SensorMask & (Fsw.BitAccel | Fsw.BitLoad)) != (Fsw.BitAccel | Fsw.BitLoad))
        {
            var missing = new List<string>();
            if ((mask & Fsw.BitAccel) == 0) missing.Add("accelerometer");
            if ((mask & Fsw.BitLoad) == 0) missing.Add("load cell");
            if ((mask & Fsw.BitT1) == 0) missing.Add("thermocouple 1");
            if ((mask & Fsw.BitT2) == 0) missing.Add("thermocouple 2");
            if ((mask & Fsw.BitT3) == 0) missing.Add("thermocouple 3");
            if ((mask & Fsw.BitT4) == 0) missing.Add("thermocouple 4");
            if ((mask & Fsw.BitT5) == 0) missing.Add("thermocouple 5");
            if ((mask & Fsw.BitT6) == 0) missing.Add("thermocouple 6");
            Banner.Severity = InfoBarSeverity.Warning;
            Banner.Title = "Sensor not ready";
            Banner.Message = string.Join(", ", missing) + ". Connect the accelerometer and load cell to start; thermocouples are optional.";
            Banner.IsOpen = true;
        }
        else if (connected && S.Active == Transport.Bluetooth && S.Ble.Mtu > 0 && S.Ble.Mtu < Fsw.MinMtu)
        {
            Banner.Severity = InfoBarSeverity.Error;
            Banner.Title = "Bluetooth packet size too small";
            Banner.Message = $"Negotiated MTU is {S.Ble.Mtu}; at least {Fsw.MinMtu} is required. Re-connect the device.";
            Banner.IsOpen = true;
        }
        else Banner.IsOpen = false;
    }

    // ------------------------------------------------------------- handlers
    bool WifiTabSelected => LinkBar.SelectedItem?.Tag as string == "wifi";

    void OnFlyoutOpening(object? sender, object e)
    {
        if (LinkBar.SelectedItem == null) LinkBar.SelectedItem = LinkBar.Items[0];
        ShowTab();
    }

    void OnFlyoutClosed(object? sender, object e) => S.Ble.StopScan();

    void OnLinkChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => ShowTab();

    void ShowTab()
    {
        bool wifi = WifiTabSelected;
        BlePanel.Visibility = wifi ? Visibility.Collapsed : Visibility.Visible;
        WifiPanel.Visibility = wifi ? Visibility.Visible : Visibility.Collapsed;
        if (wifi)
        {
            S.Ble.StopScan();
            RefreshWifiPanel();
        }
        else
        {
            _devices.Clear();
            NoDevices.Visibility = Visibility.Visible;
            S.Ble.StartScan();
        }
    }

    bool _updatingWifiSwitch;

    void RefreshWifiPanel()
    {
        _updatingWifiSwitch = true;
        WifiSwitch.IsOn = S.Wifi.Listening;
        _updatingWifiSwitch = false;

        var ips = WifiService.LocalAddresses();
        WifiIpText.Text = ips.Count > 0 ? string.Join("   ", ips) + $"   (port {S.Wifi.Port})" : "No network found";

        if (!S.Wifi.Listening)
            WifiStatusText.Text = string.IsNullOrEmpty(S.Wifi.LastError) ? "WiFi receiver is off." : S.Wifi.LastError;
        else if (S.Wifi.State == ConnState.Connected)
            WifiStatusText.Text = $"ESP32 connected ({S.Wifi.RemoteAddress}).";
        else
            WifiStatusText.Text = $"Listening on port {S.Wifi.Port}. Waiting for the ESP32 to send data…";
    }

    void OnWifiToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingWifiSwitch) return;
        if (WifiSwitch.IsOn) S.StartWifi(); else S.StopWifi();
        RefreshWifiPanel();
    }

    async void OnDeviceClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not DiscoveredDevice d) return;
        ConnectButton.Flyout.Hide();
        await S.Ble.ConnectAsync(d.Address, d.Display);
    }

    async void OnDisconnect(object sender, RoutedEventArgs e)
    {
        if (S.Active == Transport.Wifi) S.StopWifi();      // WiFi is passive, so "disconnect" turns the receiver off
        else await S.Ble.DisconnectAsync();
    }

    async void OnPrimary(object sender, RoutedEventArgs e) => await S.ToggleRunAsync();
}
