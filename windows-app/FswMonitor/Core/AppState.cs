using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;

namespace FswMonitor.Core;

/// <summary>Single source of truth. Every member is touched on the UI thread only.</summary>
public sealed class AppState
{
    public static AppState I { get; } = new();

    public DispatcherQueue Dispatcher = null!;
    public BleService Ble { get; } = new();
    public AppSettings Settings { get; } = Storage.LoadJson<AppSettings>("settings.json");

    public List<Sample> Samples { get; } = new();            // live session
    public List<Sample> ReviewSamples { get; private set; } = new();
    public bool ReviewMode { get; private set; }
    public string ReviewName { get; private set; } = "";
    public IReadOnlyList<Sample> ViewSamples => ReviewMode ? ReviewSamples : Samples;

    public bool Running { get; private set; }
    public bool Starting { get; private set; }
    public DeviceStatus Status { get; private set; }
    public bool HasStatus { get; private set; }
    public int LostPackets { get; private set; }
    public DateTime SessionStart { get; private set; }
    public double MaxT1, MaxT2, MaxDT1, MaxDT2, MaxForce, MaxVib;

    public ObservableCollection<EventItem> Events { get; } = new();

    public event Action? SampleAdded, SessionReset, StateChanged, ViewChanged, SessionSaved;
    public event Action<string>? AlarmRaised;

    bool _active, _haveSeq;
    ushort _lastSeq;
    readonly HashSet<string> _alarmsOn = new();

    public void Init(DispatcherQueue d)
    {
        Dispatcher = d;
        Ble.Telemetry += r => d.TryEnqueue(() => OnTelemetry(r));
        Ble.StatusUpdated += s => d.TryEnqueue(() => OnStatus(s));
        Ble.ConnectionChanged += (st, msg) => d.TryEnqueue(() => OnConnection(st, msg));
        Calibration.Changed += () => StateChanged?.Invoke();
    }

    public void SaveSettings() => Storage.SaveJson("settings.json", Settings);

    // ------------------------------------------------------------ commands
    public async Task ToggleRunAsync()
    {
        if (Ble.State != ConnState.Connected) return;
        if (Running)
        {
            await Ble.SendAsync(Fsw.CmdStop);
        }
        else if (!Starting)
        {
            Starting = true;
            Log("Starting — capturing baselines. Keep sensors still and unloaded.");
            StateChanged?.Invoke();
            if (!await Ble.SendAsync(Fsw.CmdReady))
            {
                Starting = false;
                Log("Could not send the start command.", Ui.Red);
                StateChanged?.Invoke();
                return;
            }
            _ = Task.Delay(25000).ContinueWith(_ => Dispatcher.TryEnqueue(() =>
            {
                if (Starting)
                {
                    Starting = false;
                    Log("Start timed out — no data received from the device.", Ui.Orange);
                    StateChanged?.Invoke();
                }
            }));
        }
    }

    // ------------------------------------------------------------ incoming
    void OnStatus(DeviceStatus s)
    {
        Status = s; HasStatus = true;
        if (Starting && s.LastCmd == Fsw.CmdReady && s.LastResult == 3 && s.Running == 0)
        {
            Starting = false;
            Log("Start failed: one or more sensors are not ready. Check wiring and restart the ESP32.", Ui.Red);
        }
        if (s.Running == 1 && !_active) BeginSession();
        else if (s.Running == 0 && _active) EndSession("Experiment stopped");
        StateChanged?.Invoke();
    }

    void OnConnection(ConnState st, string msg)
    {
        Log(msg, st == ConnState.Connected ? Ui.Green : st == ConnState.Disconnected ? Ui.Gray : Ui.Orange);
        if (st == ConnState.Disconnected)
        {
            HasStatus = false;
            Starting = false;
            if (_active) EndSession("Connection lost — session saved");
        }
        StateChanged?.Invoke();
    }

    void OnTelemetry(RawTelemetry r)
    {
        if (r.Running == 1 && !_active) BeginSession();
        if (!_active) return;

        if (_haveSeq)
        {
            int gap = (ushort)(r.Seq - _lastSeq - 1);
            if (gap > 0 && gap < 1000) LostPackets += gap;
        }
        _lastSeq = r.Seq; _haveSeq = true;

        var cT1 = Calibration.Data.T1; var cT2 = Calibration.Data.T2; var cF = Calibration.Data.Force;
        var s = new Sample
        {
            Time = DateTime.Now,
            T = r.ElapsedMs / 1000.0,
            RawT1 = r.T1, RawT2 = r.T2, RawForce = r.Force,
            T1 = cT1.Apply(r.T1), T2 = cT2.Apply(r.T2),
            DT1 = r.DT1 * cT1.Gain, DT2 = r.DT2 * cT2.Gain,   // firmware delta is offset-free; only gain applies
            Force = cF.Apply(r.Force),
            X = r.X, Y = r.Y, Z = r.Z, Vib = r.Vib
        };
        Samples.Add(s);
        Analysis.Derive(Samples, Samples.Count - 1);

        MaxT1 = Max(MaxT1, s.T1); MaxT2 = Max(MaxT2, s.T2);
        MaxDT1 = Max(MaxDT1, s.DT1); MaxDT2 = Max(MaxDT2, s.DT2);
        MaxForce = Max(MaxForce, s.Force); MaxVib = Max(MaxVib, s.Vib);

        CheckAlarms(s);
        SampleAdded?.Invoke();
    }

    static double Max(double a, double b) => double.IsFinite(b) && b > a ? b : a;

    // ------------------------------------------------------------ sessions
    void BeginSession()
    {
        _active = true; Running = true; Starting = false;
        Samples.Clear(); _haveSeq = false; LostPackets = 0;
        MaxT1 = MaxT2 = MaxDT1 = MaxDT2 = MaxForce = MaxVib = 0;
        _alarmsOn.Clear();
        SessionStart = DateTime.Now;
        if (ReviewMode) { ReviewMode = false; ViewChanged?.Invoke(); }
        Log("Experiment started.", Ui.Green);
        SessionReset?.Invoke();
    }

    void EndSession(string reason)
    {
        _active = false; Running = false;
        if (Settings.AutoSave && Samples.Count >= 10)
        {
            try
            {
                var path = SessionStorage.Save(Samples, SessionStart);
                Log($"{reason}. Saved {Path.GetFileName(path)} ({Samples.Count} samples).", Ui.Blue);
                SessionSaved?.Invoke();
            }
            catch (Exception ex) { Log($"{reason}. Could not save: {ex.Message}", Ui.Red); }
        }
        else Log(reason + ".", Ui.Gray);
    }

    public void LoadReview(string path)
    {
        ReviewSamples = SessionStorage.Load(path);
        ReviewName = Path.GetFileName(path);
        ReviewMode = true;
        ViewChanged?.Invoke();
    }

    public void ExitReview()
    {
        ReviewMode = false;
        ViewChanged?.Invoke();
    }

    // -------------------------------------------------------------- alarms
    void CheckAlarms(Sample s)
    {
        if (!Settings.AlarmsEnabled) return;
        Check("T1", s.T1, Settings.MaxT1, "°C");
        Check("T2", s.T2, Settings.MaxT2, "°C");
        Check("Force", s.Force, Settings.MaxForce, "N");
        Check("Vibration", s.Vib, Settings.MaxVib, "m/s²");
    }

    void Check(string name, double v, double limit, string unit)
    {
        if (limit <= 0 || !double.IsFinite(v)) return;
        if (v > limit)
        {
            if (_alarmsOn.Add(name))
            {
                var msg = $"ALARM: {name} {Ui.F(v)} {unit} exceeded limit {Ui.F(limit)} {unit}";
                Log(msg, Ui.Red);
                AlarmRaised?.Invoke(msg);
            }
        }
        else if (v < limit * 0.95) _alarmsOn.Remove(name);
    }

    public void Log(string message, Windows.UI.Color? color = null)
    {
        Events.Insert(0, new EventItem
        {
            Time = DateTime.Now.ToString("HH:mm:ss"),
            Message = message,
            Dot = Ui.Brush(color ?? Ui.Gray)
        });
        while (Events.Count > 200) Events.RemoveAt(Events.Count - 1);
    }
}
