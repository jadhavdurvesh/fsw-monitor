using System;
using System.IO;
using System.Text;

namespace FswMonitor.Core;

public static class StartupLog
{
    private static readonly object Gate = new();
    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FswMonitor", "startup.log");

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var directory = Path.GetDirectoryName(LogPath)!;
            Directory.CreateDirectory(directory);
            var entry = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("O"))
                .Append(" [").Append(Environment.ProcessId).Append("] ")
                .AppendLine(message);
            if (exception != null) entry.AppendLine(exception.ToString());
            lock (Gate) File.AppendAllText(LogPath, entry.ToString());
        }
        catch
        {
            // Diagnostics must never prevent the app from starting.
        }
    }

    public static void StartNewRun()
    {
        Write("\n========== FSW MONITOR START ==========");
        Write($"OS: {Environment.OSVersion}");
        Write($"64-bit process: {Environment.Is64BitProcess}");
        Write($"Runtime: {Environment.Version}");
        Write($"Base directory: {AppContext.BaseDirectory}");
        Write($"Log file: {LogPath}");
    }
}
