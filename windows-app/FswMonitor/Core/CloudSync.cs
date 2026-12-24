namespace FswMonitor.Core;

public sealed class SessionSummary
{
    public string FileName { get; init; } = "";
    public DateTime Started { get; init; }
    public int Samples { get; init; }
    public double DurationS { get; init; }
    public double MaxT1 { get; init; }
    public double MaxT2 { get; init; }
    public double MaxForce { get; init; }
    public double MaxVib { get; init; }
}

/// <summary>
/// Hook for the shared database (see /supabase and docs/DATABASE.md).
/// Nothing is uploaded yet: the app uses NoCloudSync. Later, write a class that implements this
/// (for example SupabaseSync) and set AppState.I.Cloud. No other code has to change.
/// </summary>
public interface ICloudSync
{
    void OnSessionSaved(string csvPath, SessionSummary summary);
    void OnCalibrationChanged(CalHistoryEntry entry);
}

public sealed class NoCloudSync : ICloudSync
{
    public static readonly NoCloudSync Instance = new();
    public void OnSessionSaved(string csvPath, SessionSummary summary) { }
    public void OnCalibrationChanged(CalHistoryEntry entry) { }
}
