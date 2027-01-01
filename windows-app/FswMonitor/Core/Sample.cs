using Color = Windows.UI.Color;

namespace FswMonitor.Core;

/// <summary>One calibrated measurement. NaN = sensor invalid.</summary>
public sealed class Sample
{
    public DateTime Time;
    public double T;                                   // elapsed seconds since START
    public double T1 = double.NaN, DT1 = double.NaN, T2 = double.NaN, DT2 = double.NaN;
    public double T3 = double.NaN, DT3 = double.NaN, T4 = double.NaN, DT4 = double.NaN, T5 = double.NaN, DT5 = double.NaN, T6 = double.NaN, DT6 = double.NaN;
    public double Force = double.NaN, X = double.NaN, Y = double.NaN, Z = double.NaN, Vib = double.NaN;
    public double RawT1 = double.NaN, RawT2 = double.NaN, RawT3 = double.NaN, RawT4 = double.NaN, RawT5 = double.NaN, RawT6 = double.NaN, RawForce = double.NaN;   // sensor values before calibration
    public double CalibratedT1 = double.NaN, CalibratedT2 = double.NaN, CalibratedT3 = double.NaN, CalibratedT4 = double.NaN, CalibratedT5 = double.NaN, CalibratedT6 = double.NaN; // calibrated but unfiltered
    public double Gradient = double.NaN;               // T1 - T2
    public double Rate1 = double.NaN, Rate2 = double.NaN, Rate3 = double.NaN, Rate4 = double.NaN, Rate5 = double.NaN, Rate6 = double.NaN;  // degC / s
    // Extensible channel registry for future firmware fields.
    public Dictionary<string, double> Channels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ChartSeries
{
    public string Name = "";
    public Color Color;
    public Func<Sample, double> Selector = _ => double.NaN;
    public bool Fill;
}

public sealed class ChannelStats
{
    public int N;
    public double Min = double.NaN, Max = double.NaN, Mean = double.NaN, Rms = double.NaN, Std = double.NaN, PeakAt = double.NaN;
}

public sealed class StatRow
{
    public string Name { get; set; } = "";
    public string Min { get; set; } = "—";
    public string Max { get; set; } = "—";
    public string Mean { get; set; } = "—";
    public string Rms { get; set; } = "—";
    public string Std { get; set; } = "—";
    public string PeakAt { get; set; } = "—";
}

public sealed class KeyValue
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
