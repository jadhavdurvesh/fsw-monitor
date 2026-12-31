using FswMonitor.Core;
using Microsoft.UI.Xaml;

namespace FswMonitor;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        StartupLog.StartNewRun();
        StartupLog.Write("App constructor entered.");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            StartupLog.Write($"AppDomain unhandled exception. IsTerminating={e.IsTerminating}", e.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            StartupLog.Write("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };

        try
        {
            InitializeComponent();
            StartupLog.Write("InitializeComponent completed.");

            UnhandledException += (_, e) =>
            {
                StartupLog.Write($"WinUI unhandled exception. Handled={e.Handled}", e.Exception);
                // Keep the exception unhandled so Windows can report a real startup failure.
            };
        }
        catch (Exception ex)
        {
            StartupLog.Write("App constructor failed.", ex);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        StartupLog.Write("OnLaunched entered.");
        try
        {
            _window = new MainWindow();
            StartupLog.Write("MainWindow constructed; activating window.");
            _window.Activate();
            StartupLog.Write("MainWindow.Activate completed.");
        }
        catch (Exception ex)
        {
            StartupLog.Write("Window launch failed.", ex);
            throw;
        }
    }
}
