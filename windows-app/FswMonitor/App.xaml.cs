using FswMonitor.Core;
using Microsoft.UI.Xaml;

namespace FswMonitor;

public partial class App : Application
{
    Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try { File.AppendAllText(Path.Combine(Storage.AppData, "crash.log"), $"{DateTime.Now:o}\n{e.Exception}\n\n"); } catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
