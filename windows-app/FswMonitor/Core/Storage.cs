using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FswMonitor.Core;

public static class Storage
{
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static string AppData =>
        Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FswMonitor")).FullName;

    public static string SessionsDir =>
        Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FSW Monitor", "Sessions")).FullName;

    public static T LoadJson<T>(string file) where T : new()
    {
        try
        {
            var p = Path.Combine(AppData, file);
            if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Opt) ?? new T();
        }
        catch { }
        return new T();
    }

    public static void SaveJson<T>(string file, T obj)
    {
        try { File.WriteAllText(Path.Combine(AppData, file), JsonSerializer.Serialize(obj, Opt)); } catch { }
    }
}

public sealed class AppSettings
{
    public bool AutoSave { get; set; } = true;
    public bool AlarmsEnabled { get; set; } = true;
    public bool WifiEnabled { get; set; } = true;   // built-in WiFi receiver
    public int WifiPort { get; set; } = 5000;
    public double MaxT1 { get; set; }      // 0 = off
    public double MaxT2 { get; set; }
    public double MaxForce { get; set; }
    public double MaxVib { get; set; }
}

/// <summary>Sessions are plain CSV: same columns as the old Flask export, plus raw (uncalibrated) columns.</summary>
public static class SessionStorage
{
    static readonly string[] Cols =
    {
        "timestamp", "elapsed_s", "temperature1_C", "temp1_change_C", "temperature2_C", "temp2_change_C",
        "temperature3_C", "temp3_change_C", "temperature4_C", "temp4_change_C", "temperature5_C", "temp5_change_C", "temperature6_C", "temp6_change_C",
        "force_N", "x_ms2", "y_ms2", "z_ms2", "vibration_resultant_ms2",
        "raw_temperature1_C", "raw_temperature2_C", "raw_force_N"
    };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string F(double v) => double.IsFinite(v) ? v.ToString("R", Inv) : "";

    public static string Save(IReadOnlyList<Sample> list, DateTime start)
    {
        var path = Path.Combine(Storage.SessionsDir, $"FSW_{start:yyyyMMdd_HHmmss}.csv");
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        w.WriteLine(string.Join(",", Cols));
        foreach (var s in list)
        {
            w.WriteLine(string.Join(",", new[]
            {
                s.Time.ToString("o", Inv), F(s.T), F(s.T1), F(s.DT1), F(s.T2), F(s.DT2), F(s.T3), F(s.DT3), F(s.T4), F(s.DT4), F(s.T5), F(s.DT5), F(s.T6), F(s.DT6),
                F(s.Force), F(s.X), F(s.Y), F(s.Z), F(s.Vib), F(s.RawT1), F(s.RawT2), F(s.RawForce)
            }));
        }
        return path;
    }

    public static List<Sample> Load(string path)
    {
        var res = new List<Sample>();
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return res;
        var head = lines[0].Split(',').Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Idx(string n) => head.IndexOf(n);
        int iTs = Idx("timestamp"), iT = Idx("elapsed_s"), iT1 = Idx("temperature1_c"), iD1 = Idx("temp1_change_c"),
            iT2 = Idx("temperature2_c"), iD2 = Idx("temp2_change_c"), iT3 = Idx("temperature3_c"), iD3 = Idx("temp3_change_c"),
            iT4 = Idx("temperature4_c"), iD4 = Idx("temp4_change_c"), iT5 = Idx("temperature5_c"), iD5 = Idx("temp5_change_c"), iT6 = Idx("temperature6_c"), iD6 = Idx("temp6_change_c"), iF = Idx("force_n"), iX = Idx("x_ms2"),
            iY = Idx("y_ms2"), iZ = Idx("z_ms2"), iV = Idx("vibration_resultant_ms2"),
            iR1 = Idx("raw_temperature1_c"), iR2 = Idx("raw_temperature2_c"), iRF = Idx("raw_force_n");

        for (int n = 1; n < lines.Length; n++)
        {
            var c = lines[n].Split(',');
            if (c.Length < 3) continue;
            double P(int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, Inv, out var v) ? v : double.NaN;
            var s = new Sample
            {
                T = P(iT), T1 = P(iT1), DT1 = P(iD1), T2 = P(iT2), DT2 = P(iD2),
                T3 = P(iT3), DT3 = P(iD3), T4 = P(iT4), DT4 = P(iD4), T5 = P(iT5), DT5 = P(iD5), T6 = P(iT6), DT6 = P(iD6), Force = P(iF),
                X = P(iX), Y = P(iY), Z = P(iZ), Vib = P(iV), RawT1 = P(iR1), RawT2 = P(iR2), RawForce = P(iRF)
            };
            if (!double.IsFinite(s.T)) s.T = (n - 1) * 0.5;
            s.Time = iTs >= 0 && iTs < c.Length && DateTime.TryParse(c[iTs], Inv, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTime.MinValue;
            res.Add(s);
        }
        for (int i = 0; i < res.Count; i++) Analysis.Derive(res, i);
        return res;
    }

    public static IEnumerable<FileInfo> List() =>
        new DirectoryInfo(Storage.SessionsDir).GetFiles("*.csv").OrderByDescending(f => f.LastWriteTime);
}
