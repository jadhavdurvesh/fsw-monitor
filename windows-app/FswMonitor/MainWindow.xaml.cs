using FswMonitor.Core;
using FswMonitor.Views;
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
    readonly Dictionary<string, UserControl> _pages = new();

    public MainWindow()
    {
        StartupLog.Write("MainWindow constructor entered.");
        InitializeComponent();
        StartupLog.Write("MainWindow shell XAML initialized (no page XAML loaded yet).");
        Instance = this;

        Title = "FSW Monitor";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1440, 920));
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        StartupLog.Write("Window chrome configured.");

        S.Init(DispatcherQueue);
        S.StateChanged += RefreshSidebar;
        RefreshSidebar();

        Show("Live");
        StartupLog.Write("MainWindow constructor completed.");
    }

    void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav?.SelectedItem is ListViewItem item && item.Tag is string tag)
            Show(tag);
    }

    UserControl CreatePage(string tag) => tag switch
    {
        "Live" => new LiveView(),
        "Graphs" => new GraphsView(),
        "Analysis" => new AnalysisView(),
        "ThermalMap" => new ThermalMapView(),
        "Calibration" => new CalibrationView(),
        "Sessions" => new SessionsView(),
        _ => throw new ArgumentOutOfRangeException(nameof(tag), tag, "Unknown page.")
    };

    void Show(string tag)
    {
        if (tag is not ("Live" or "Graphs" or "Analysis" or "ThermalMap" or "Calibration" or "Sessions"))
            return;

        try
        {
            if (!_pages.TryGetValue(tag, out var page))
            {
                StartupLog.Write($"PAGE LOAD BEGIN: {tag}");
                page = CreatePage(tag);
                _pages.Add(tag, page);
                StartupLog.Write($"PAGE LOAD SUCCESS: {tag} ({page.GetType().FullName})");
            }

            PageHost.Content = page;
            if (tag == "Graphs") ((GraphsView)page).RefreshNow();
            if (tag == "Analysis") ((AnalysisView)page).RefreshNow();
            if (tag == "Sessions") ((SessionsView)page).Reload();
            StartupLog.Write($"PAGE DISPLAYED: {tag}");
        }
        catch (Exception ex)
        {
            StartupLog.Write($"PAGE LOAD FAILED: {tag}", ex);
            PageHost.Content = new TextBlock
            {
                Text = $"The {tag} page could not be loaded.\n\nOpen the startup log in %LOCALAPPDATA%\\FswMonitor\\startup.log and share it with support.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(32),
                VerticalAlignment = VerticalAlignment.Center
            };
        }
    }

    public void NavigateTo(string tag)
    {
        foreach (var o in Nav.Items)
            if (o is ListViewItem li && (li.Tag as string) == tag)
            {
                Nav.SelectedItem = li;
                return;
            }
        Show(tag);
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