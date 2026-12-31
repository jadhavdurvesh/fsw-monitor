using System;
using System.IO;
using System.Reflection;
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

            if (exception != null)
            {
                entry.AppendLine("----- EXCEPTION DETAILS -----");
                for (Exception? current = exception; current != null; current = current.InnerException)
                {
                    entry.AppendLine($"Type: {current.GetType().FullName}");
                    entry.AppendLine($"Message: {current.Message}");
                    entry.AppendLine($"HResult: 0x{current.HResult:X8} ({current.HResult})");
                    entry.AppendLine($"Source: {current.Source ?? "(none)"}");
                    entry.AppendLine($"TargetSite: {current.TargetSite?.ToString() ?? "(none)"}");
                    if (current.Data.Count > 0)
                    {
                        entry.AppendLine("Data:");
                        foreach (System.Collections.DictionaryEntry item in current.Data)
                            entry.AppendLine($"  {item.Key} = {item.Value}");
                    }

                    // WinUI/XAML exceptions can expose useful parser coordinates or error
                    // properties even when Message is only the generic "XAML parsing failed".
                    foreach (var propertyName in new[] { "LineNumber", "LinePosition", "ColumnNumber", "ErrorCode", "Description" })
                    {
                        try
                        {
                            var property = current.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
                            var value = property?.GetValue(current);
                            if (value != null) entry.AppendLine($"{propertyName}: {value}");
                        }
                        catch { /* Ignore diagnostic-only reflection failures. */ }
                    }
                    entry.AppendLine("Stack:");
                    entry.AppendLine(current.StackTrace ?? "(no stack trace)");
                    if (current.InnerException != null) entry.AppendLine("----- INNER EXCEPTION -----");
                }
                entry.AppendLine("----- END EXCEPTION DETAILS -----");
            }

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
        Write($"Process architecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        Write($"OS architecture: {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
        Write($"Framework: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        Write($"Windows App SDK assembly: {typeof(Microsoft.UI.Xaml.Application).Assembly.FullName}");
        Write($"Base directory: {AppContext.BaseDirectory}");
        Write($"Current directory: {Environment.CurrentDirectory}");
        Write($"Log file: {LogPath}");
    }
}