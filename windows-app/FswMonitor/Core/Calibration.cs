using System.Text.Json.Serialization;

namespace FswMonitor.Core;

public enum CalChannel { T1, T2, T3, T4, T5, T6, Force }

public sealed class ChannelCal
{
    public double Gain { get; set; } = 1;
    public double Offset { get; set; } = 0;
    public DateTime? UpdatedUtc { get; set; }
    public string Method { get; set; } = "Factory default";
    [JsonIgnore] public bool IsCalibrated => UpdatedUtc.HasValue;
    public double Apply(double raw) => raw * Gain + Offset;
}

public sealed class CalHistoryEntry
{
    public DateTime WhenUtc { get; set; }
    public string Channel { get; set; } = "";
    public string Method { get; set; } = "";
    public double Gain { get; set; }
    public double Offset { get; set; }
    public string Detail { get; set; } = "";

    [JsonIgnore]
    public string Display =>
        $"{WhenUtc.ToLocalTime():dd MMM yyyy HH:mm}   {Channel}   {Method}   y = {Gain:0.####}·x {(Offset < 0 ? "−" : "+")} {Math.Abs(Offset):0.###}";
}

public sealed class CalibrationData
{
    public ChannelCal T1 { get; set; } = new();
    public ChannelCal T2 { get; set; } = new();
    public ChannelCal T3 { get; set; } = new();
    public ChannelCal T4 { get; set; } = new();
    public ChannelCal T5 { get; set; } = new();
    public ChannelCal T6 { get; set; } = new();
    public ChannelCal Force { get; set; } = new();
    public List<CalHistoryEntry> History { get; set; } = new();
}

public static class Calibration
{
    public static CalibrationData Data { get; } = Storage.LoadJson<CalibrationData>("calibration.json");
    public static event Action? Changed;
    public static event Action<CalHistoryEntry>? EntryAdded;   // for the shared database later

    public static ChannelCal Get(CalChannel c) => c switch { CalChannel.T1 => Data.T1, CalChannel.T2 => Data.T2, CalChannel.T3 => Data.T3, CalChannel.T4 => Data.T4, CalChannel.T5 => Data.T5, CalChannel.T6 => Data.T6, _ => Data.Force };
    public static string Name(CalChannel c) => c switch { CalChannel.T1 => "Temperature 1", CalChannel.T2 => "Temperature 2", CalChannel.T3 => "Temperature 3", CalChannel.T4 => "Temperature 4", CalChannel.T5 => "Temperature 5", CalChannel.T6 => "Temperature 6", _ => "Force" };

    public static bool TwoPoint(double rawA, double refA, double rawB, double refB, out double gain, out double offset, out string error)
    {
        gain = 1; offset = 0; error = "";
        if (!double.IsFinite(rawA + refA + rawB + refB)) { error = "Capture both points and enter both reference values."; return false; }
        if (Math.Abs(rawB - rawA) < 1e-6 || Math.Abs(refB - refA) < 1e-6)
        { error = "The two points must be different (both raw readings and references)."; return false; }
        gain = (refB - refA) / (rawB - rawA);
        offset = refA - gain * rawA;
        if (gain <= 0) { error = "Computed gain is not positive — check that Point A / B are not swapped."; return false; }
        return true;
    }

    public static void Commit(CalChannel c, string method, double gain, double offset, string detail)
    {
        var cal = Get(c);
        cal.Gain = gain; cal.Offset = offset; cal.Method = method; cal.UpdatedUtc = DateTime.UtcNow;
        var entry = new CalHistoryEntry { WhenUtc = DateTime.UtcNow, Channel = Name(c), Method = method, Gain = gain, Offset = offset, Detail = detail };
        Data.History.Insert(0, entry);
        Storage.SaveJson("calibration.json", Data);
        Changed?.Invoke();
        EntryAdded?.Invoke(entry);
    }

    public static void Reset(CalChannel c)
    {
        var cal = Get(c);
        cal.Gain = 1; cal.Offset = 0; cal.UpdatedUtc = null; cal.Method = "Factory default";
        var entry = new CalHistoryEntry { WhenUtc = DateTime.UtcNow, Channel = Name(c), Method = "Reset", Gain = 1, Offset = 0 };
        Data.History.Insert(0, entry);
        Storage.SaveJson("calibration.json", Data);
        Changed?.Invoke();
        EntryAdded?.Invoke(entry);
    }
}
