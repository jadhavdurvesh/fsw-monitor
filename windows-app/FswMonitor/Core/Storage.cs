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
    public double MaxT3 { get; set; }
    public double MaxT4 { get; set; }
    public double MaxT5 { get; set; }
    public double MaxT6 { get; set; }
    // Ignore temperature movements smaller than this threshold in the processed/display stream. 0 disables filtering.
    public double TemperatureDeadbandC { get; set; } = 0.5;
    public double MaxForce { get; set; }
    public double ForceZeroOffsetN { get; set; }
    public double MaxVib { get; set; }
}

/// <summary>Sessions are plain CSV: same columns as the old Flask export, plus raw (uncalibrated) columns.</summary>
public sealed class SessionMetadata
{
    public int FormatVersion { get; set; } = 2;
    public string Application { get; set; } = "FSW Monitor";
    public DateTime StartedLocal { get; set; }
    public DateTime EndedLocal { get; set; }
    public double DurationSeconds { get; set; }
    public int SampleCount { get; set; }
    public int LostPackets { get; set; }
    public string Transport { get; set; } = "";
    public Dictionary<string, string> Properties { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>CSV is the portable tabular format. Columns are the union of all registered channels in a session.</summary>
public static class SessionStorage
{
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] BaseCols = { "timestamp", "elapsed_s", "temperature1_C", "temp1_change_C", "temperature2_C", "temp2_change_C",
        "temperature3_C", "temp3_change_C", "temperature4_C", "temp4_change_C", "temperature5_C", "temp5_change_C", "temperature6_C", "temp6_change_C",
        "force_N", "x_ms2", "y_ms2", "z_ms2", "vibration_resultant_ms2", "raw_temperature1_C", "raw_temperature2_C", "raw_temperature3_C", "raw_temperature4_C", "raw_temperature5_C", "raw_temperature6_C", "calibrated_unfiltered_temperature1_C", "calibrated_unfiltered_temperature2_C", "calibrated_unfiltered_temperature3_C", "calibrated_unfiltered_temperature4_C", "calibrated_unfiltered_temperature5_C", "calibrated_unfiltered_temperature6_C", "raw_force_N" };
    static readonly HashSet<string> BaseSet = new(BaseCols, StringComparer.OrdinalIgnoreCase);
    static string F(double v) => double.IsFinite(v) ? v.ToString("R", Inv) : "";
    static double D(string[] c, int i) => i >= 0 && i < c.Length && double.TryParse(c[i], NumberStyles.Float, Inv, out var v) ? v : double.NaN;

    public static string Save(IReadOnlyList<Sample> list, DateTime start, int lostPackets = 0, string transport = "")
    {
        var path = Path.Combine(Storage.SessionsDir, $"FSW_{start:yyyyMMdd_HHmmss}.csv");
        var extra = list.SelectMany(s => s.Channels.Keys).Where(k => !BaseSet.Contains(k)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        var cols = BaseCols.Concat(extra).ToArray();
        using (var w = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            w.WriteLine(string.Join(",", cols));
            foreach (var s in list)
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["timestamp"] = s.Time.ToString("o", Inv), ["elapsed_s"] = F(s.T),
                    ["temperature1_C"] = F(s.T1), ["temp1_change_C"] = F(s.DT1), ["temperature2_C"] = F(s.T2), ["temp2_change_C"] = F(s.DT2),
                    ["temperature3_C"] = F(s.T3), ["temp3_change_C"] = F(s.DT3), ["temperature4_C"] = F(s.T4), ["temp4_change_C"] = F(s.DT4),
                    ["temperature5_C"] = F(s.T5), ["temp5_change_C"] = F(s.DT5), ["temperature6_C"] = F(s.T6), ["temp6_change_C"] = F(s.DT6), ["force_N"] = F(s.Force),
                    ["x_ms2"] = F(s.X), ["y_ms2"] = F(s.Y), ["z_ms2"] = F(s.Z), ["vibration_resultant_ms2"] = F(s.Vib),
                    ["raw_temperature1_C"] = F(s.RawT1), ["raw_temperature2_C"] = F(s.RawT2), ["raw_temperature3_C"] = F(s.RawT3), ["raw_temperature4_C"] = F(s.RawT4), ["raw_temperature5_C"] = F(s.RawT5), ["raw_temperature6_C"] = F(s.RawT6), ["calibrated_unfiltered_temperature1_C"] = F(s.CalibratedT1), ["calibrated_unfiltered_temperature2_C"] = F(s.CalibratedT2), ["calibrated_unfiltered_temperature3_C"] = F(s.CalibratedT3), ["calibrated_unfiltered_temperature4_C"] = F(s.CalibratedT4), ["calibrated_unfiltered_temperature5_C"] = F(s.CalibratedT5), ["calibrated_unfiltered_temperature6_C"] = F(s.CalibratedT6), ["raw_force_N"] = F(s.RawForce)
                };
                foreach (var kv in s.Channels) values[kv.Key] = F(kv.Value);
                w.WriteLine(string.Join(",", cols.Select(k => values.TryGetValue(k, out var v) ? v : "")));
            }
        }
        var meta = new SessionMetadata
        {
            StartedLocal = start, EndedLocal = list.Count > 0 ? list[^1].Time : start,
            DurationSeconds = list.Count > 0 ? Math.Max(0, list[^1].T - list[0].T) : 0,
            SampleCount = list.Count, LostPackets = lostPackets, Transport = transport,
            Properties = new Dictionary<string, string> { ["data_file"] = Path.GetFileName(path), ["channel_columns"] = string.Join(";", cols) }
        };
        File.WriteAllText(Path.ChangeExtension(path, ".json"), JsonSerializer.Serialize(meta, Opt), new UTF8Encoding(true));
        SessionExport.WriteArtifacts(path, list, meta);
        ThermalExport.WriteArtifacts(path, list);
        return path;
    }

    public static SessionMetadata LoadMetadata(string csvPath)
    {
        var p = Path.ChangeExtension(csvPath, ".json");
        try { if (File.Exists(p)) return JsonSerializer.Deserialize<SessionMetadata>(File.ReadAllText(p), Opt) ?? new SessionMetadata(); } catch { }
        return new SessionMetadata();
    }

    public static List<Sample> Load(string path)
    {
        var res = new List<Sample>();
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return res;
        var head = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        int Idx(string n) => Array.FindIndex(head, h => h.Equals(n, StringComparison.OrdinalIgnoreCase));
        int iTs = Idx("timestamp"), iT = Idx("elapsed_s"), iT1 = Idx("temperature1_C"), iD1 = Idx("temp1_change_C"),
            iT2 = Idx("temperature2_C"), iD2 = Idx("temp2_change_C"), iT3 = Idx("temperature3_C"), iD3 = Idx("temp3_change_C"),
            iT4 = Idx("temperature4_C"), iD4 = Idx("temp4_change_C"), iT5 = Idx("temperature5_C"), iD5 = Idx("temp5_change_C"), iT6 = Idx("temperature6_C"), iD6 = Idx("temp6_change_C"),
            iF = Idx("force_N"), iX = Idx("x_ms2"), iY = Idx("y_ms2"), iZ = Idx("z_ms2"), iV = Idx("vibration_resultant_ms2"),
            iR1 = Idx("raw_temperature1_C"), iR2 = Idx("raw_temperature2_C"), iR3 = Idx("raw_temperature3_C"), iR4 = Idx("raw_temperature4_C"), iR5 = Idx("raw_temperature5_C"), iR6 = Idx("raw_temperature6_C"), iC1 = Idx("calibrated_unfiltered_temperature1_C"), iC2 = Idx("calibrated_unfiltered_temperature2_C"), iC3 = Idx("calibrated_unfiltered_temperature3_C"), iC4 = Idx("calibrated_unfiltered_temperature4_C"), iC5 = Idx("calibrated_unfiltered_temperature5_C"), iC6 = Idx("calibrated_unfiltered_temperature6_C"), iRF = Idx("raw_force_N");
        for (int n = 1; n < lines.Length; n++)
        {
            var c = lines[n].Split(',');
            if (c.Length < 2) continue;
            var s = new Sample
            {
                T = D(c, iT), T1 = D(c, iT1), DT1 = D(c, iD1), T2 = D(c, iT2), DT2 = D(c, iD2),
                T3 = D(c, iT3), DT3 = D(c, iD3), T4 = D(c, iT4), DT4 = D(c, iD4), T5 = D(c, iT5), DT5 = D(c, iD5), T6 = D(c, iT6), DT6 = D(c, iD6),
                Force = D(c, iF), X = D(c, iX), Y = D(c, iY), Z = D(c, iZ), Vib = D(c, iV),
                RawT1 = D(c, iR1), RawT2 = D(c, iR2), RawT3 = D(c, iR3), RawT4 = D(c, iR4), RawT5 = D(c, iR5), RawT6 = D(c, iR6), CalibratedT1 = D(c, iC1), CalibratedT2 = D(c, iC2), CalibratedT3 = D(c, iC3), CalibratedT4 = D(c, iC4), CalibratedT5 = D(c, iC5), CalibratedT6 = D(c, iC6), RawForce = D(c, iRF)
            };
            if (!double.IsFinite(s.T)) s.T = (n - 1) * 0.5;
            s.Time = iTs >= 0 && iTs < c.Length && DateTime.TryParse(c[iTs], Inv, DateTimeStyles.RoundtripKind, out var dt) ? dt : DateTime.MinValue;
            for (int k = 0; k < head.Length && k < c.Length; k++)
                if (!BaseSet.Contains(head[k]) && double.TryParse(c[k], NumberStyles.Float, Inv, out var v)) s.Channels[head[k]] = v;
            res.Add(s);
        }
        for (int i = 0; i < res.Count; i++) Analysis.Derive(res, i);
        return res;
    }

    public static IEnumerable<FileInfo> List() =>
        new DirectoryInfo(Storage.SessionsDir).GetFiles("*.csv").OrderByDescending(f => f.LastWriteTime);
}
