using System.Globalization;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace FswMonitor.Core;

/// <summary>Apple system palette + formatting helpers.</summary>
public static class Ui
{
    public static readonly Color Blue = Color.FromArgb(255, 10, 132, 255);
    public static readonly Color Green = Color.FromArgb(255, 48, 209, 88);
    public static readonly Color Orange = Color.FromArgb(255, 255, 159, 10);
    public static readonly Color Red = Color.FromArgb(255, 255, 69, 58);
    public static readonly Color Purple = Color.FromArgb(255, 191, 90, 242);
    public static readonly Color Teal = Color.FromArgb(255, 100, 210, 255);
    public static readonly Color Pink = Color.FromArgb(255, 255, 55, 95);
    public static readonly Color Yellow = Color.FromArgb(255, 255, 214, 10);
    public static readonly Color Gray = Color.FromArgb(255, 142, 142, 147);

    public static SolidColorBrush Brush(Color c) => new(c);

    public static string F(double v, int d = 1) =>
        double.IsFinite(v) ? v.ToString("F" + d, CultureInfo.InvariantCulture) : "—";

    public static string Signed(double v, int d = 1) =>
        double.IsFinite(v) ? v.ToString((v >= 0 ? "+" : "") + "0." + new string('0', d), CultureInfo.InvariantCulture) : "—";

    public static string Time(double seconds)
    {
        if (!double.IsFinite(seconds)) return "—";
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}

public sealed class EventItem
{
    public string Time { get; init; } = "";
    public string Message { get; init; } = "";
    public Brush Dot { get; init; } = new SolidColorBrush(Ui.Gray);
}
