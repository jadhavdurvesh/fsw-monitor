using FswMonitor.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FswMonitor;

public sealed partial class MainWindow : Window
{
    public static MainWindow Instance { get; private set; } = null!;
    readonly AppState S = AppState.I;

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;

        // XAML no longer selects a navigation item during InitializeComponent.
        // Show the default page only after every page control has been created.
        Show("Live");

        Title = "FSW Monitor";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1440, 920));
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        S.Init(DispatcherQueue);
        S.StateChanged += RefreshSidebar;
        RefreshSidebar();
    }

    void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav?.SelectedItem is ListViewItem item && item.Tag is string tag)
            Show(tag);
    }

    void Show(string tag)
    {
        // Ignore unknown tags and guard against navigation events raised while
        // XAML is still constructing the page controls.
        if (LiveV is null || GraphsV is null || AnalysisV is null ||
            CalibrationV is null || SessionsV is null)
            return;

        if (tag is not ("Live" or "Graphs" or "Analysis" or "Calibration" or "Sessions"))
            return;

        LiveV.Visibility = tag == "Live" ? Visibility.Visible : Visibility.Collapsed;
        GraphsV.Visibility = tag == "Graphs" ? Visibility.Visible : Visibility.Collapsed;
        AnalysisV.Visibility = tag == "Analysis" ? Visibility.Visible : Visibility.Collapsed;
        CalibrationV.Visibility = tag == "Calibration" ? Visibility.Visible : Visibility.Collapsed;
        SessionsV.Visibility = tag == "Sessions" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "Graphs") GraphsV.RefreshNow();
        if (tag == "Analysis") AnalysisV.RefreshNow();
        if (tag == "Sessions") SessionsV.Reload();
    }

    public void NavigateTo(string tag)
    {
        foreach (var o in Nav.Items)
            if (o is ListViewItem li && (li.Tag as string) == tag) { Nav.SelectedItem = li; return; }
    }

    void RefreshSidebar()
    {
        switch (S.LinkState)
        {
            case ConnState.Connected:
                SideDot.Fill = Ui.Brush(S.Running ? Ui.Green : Ui.Blue);
                SideTitle.Text = S.Running ? "Recording" : "Connected";
                SideSub.Text = $"{S.TransportLabel} · {S.LinkName}";
                break;
            case ConnState.Connecting:
            case ConnState.Reconnecting:
                SideDot.Fill = Ui.Brush(Ui.Orange);
                SideTitle.Text = S.LinkState == ConnState.Connecting ? "Connecting…" : "Reconnecting…";
                SideSub.Text = "Bluetooth LE";
                break;
            default:
                SideDot.Fill = Ui.Brush(Ui.Gray);
                SideTitle.Text = "Disconnected";
                SideSub.Text = S.Wifi.Listening ? $"WiFi listening on port {S.Wifi.Port}" : "No device";
                break;
        }
    }
}
