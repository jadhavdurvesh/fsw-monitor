using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;

namespace FswMonitor.Core;

/// <summary>Single source of truth. Every member is touched on the UI thread only.</summary>
public sealed class AppState
{
    public static AppState I { get; } = new();

    public DispatcherQueue Dispatcher = null!;
    public BleService Ble { get; } = new();
    public WifiService Wifi { get; } = new();
    public ICloudSync Cloud { get; set; } = NoCloudSync.Instance;   // shared database hook, off for now

    // which connection the data is currently taken from (never both at once, so nothing is counted twice)
    public Transport Active { get; private set; } = Transport.None;
    public bool IsConnected => Active != Transport.None;
    public ConnState LinkState =>
        Active == Transport.Wifi ? ConnState.Connected
        : Active == Transport.Bluetooth ? Ble.State
        : (Ble.State is ConnState.Connecting or ConnState.Reconnecting ? Ble.State : ConnState.Disconnected);
    public string TransportLabel => Active == Transport.Wifi ? "WiFi" : Active == Transport.Bluetooth ? "Bluetooth" : "";
    public string LinkName => Active == Transport.Wifi ? "ESP32 (WiFi)" : Active == Transport.Bluetooth ? Ble.DeviceName : "";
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
    readonly double[] _lastFilteredTemperature = Enumerable.Repeat(double.NaN, 6).ToArray();

    static double ApplyDeadband(double value, double previous, double threshold)
    {
        if (!double.IsFinite(value)) return value;
        if (!double.IsFinite(previous) || threshold <= 0) return value;
        return Math.Abs(value - previous) >= threshold ? value : previous;
    }

    public void SetTemperatureDeadband(double value)
    {
        Settings.TemperatureDeadbandC = Math.Clamp(value, 0, 50);
        SaveSettings();
        Log(Settings.TemperatureDeadbandC <= 0 ? "Temperature deadband disabled; displaying every calibrated reading." : $"Temperature deadband set to {Settings.TemperatureDeadbandC:F2} °C. Smaller movements are suppressed in the processed stream; raw streams remain unchanged.", Ui.Blue);
    }

    public void Init(DispatcherQueue d)
    {
        Dispatcher = d;
        Ble.Telemetry += r => d.TryEnqueue(() => OnTelemetry(r, Transport.Bluetooth));
        Ble.StatusUpdated += s => d.TryEnqueue(() => OnStatus(s, Transport.Bluetooth));
        Ble.ConnectionChanged += (st, msg) => d.TryEnqueue(() => OnBleConnection(st, msg));
        Wifi.Telemetry += r => d.TryEnqueue(() => OnTelemetry(r, Transport.Wifi));
        Wifi.StatusUpdated += s => d.TryEnqueue(() => OnStatus(s, Transport.Wifi));
        Wifi.ConnectionChanged += (st, msg) => d.TryEnqueue(() => OnWifiConnection(st, msg));
        Calibration.Changed += () => StateChanged?.Invoke();
        Calibration.EntryAdded += e => Cloud.OnCalibrationChanged(e);
        if (Settings.WifiEnabled) StartWifi();
    }

    // ------------------------------------------------------------ wifi receiver
    public bool StartWifi()
    {
        Settings.WifiEnabled = true;
        SaveSettings();
        bool ok = Wifi.Start(Settings.WifiPort);
        if (ok)
        {
            var ips = WifiService.LocalAddresses();
            Log($"WiFi receiver ready on port {Wifi.Port}" + (ips.Count > 0 ? $" (this PC: {string.Join(", ", ips)})." : "."), Ui.Blue);
        }
        else Log(Wifi.LastError, Ui.Red);
        StateChanged?.Invoke();
        return ok;
    }

    public void StopWifi()
    {
        Settings.WifiEnabled = false;
        SaveSettings();
        Wifi.Stop();
        Log("WiFi receiver stopped.", Ui.Gray);
        StateChanged?.Invoke();
    }

    Task<bool> SendCommand(byte c) =>
        Active == Transport.Bluetooth ? Ble.SendAsync(c)
        : Active == Transport.Wifi ? Wifi.SendAsync(c)
        : Task.FromResult(false);

    // data from the connection that is not active is ignored; if nothing is active yet, the sender becomes active
    bool Accept(Transport src)
    {
        if (Active == Transport.None) Active = src;
        return src == Active;
    }

    public void SaveSettings() => Storage.SaveJson("settings.json", Settings);

    public bool ZeroLoadCell()
    {
        var sample = Samples.LastOrDefault();
        if (sample == null || !double.IsFinite(sample.RawForce))
        {
            Log("Cannot zero the load cell: wait for a valid live force reading first.", Ui.Orange);
            return false;
        }
        Settings.ForceZeroOffsetN = Calibration.Data.Force.Apply(sample.RawForce);
        SaveSettings();
        Log($"Load-cell zero captured at raw {sample.RawForce:F3} N. Corrected force is now referenced to this value.", Ui.Green);
        return true;
    }

    public void ClearLoadCellZero()
    {
        Settings.ForceZeroOffsetN = 0;
        SaveSettings();
        Log("Load-cell software zero cleared.", Ui.Gray);
    }

    // ------------------------------------------------------------ commands
    public async Task ToggleRunAsync()
    {
        if (!IsConnected) return;
        if (Running)
        {
            await SendCommand(Fsw.CmdStop);
        }
        else if (!Starting)
        {
            Starting = true;
            Log("Starting — capturing baselines. Keep sensors still and unloaded.");
            StateChanged?.Invoke();
            if (!await SendCommand(Fsw.CmdReady))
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
    void OnStatus(DeviceStatus s, Transport src)
    {
        if (!Accept(src)) return;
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

    void OnBleConnection(ConnState st, string msg)
    {
        Log(msg, st == ConnState.Connected ? Ui.Green : st == ConnState.Disconnected ? Ui.Gray : Ui.Orange);
        if (st == ConnState.Connected) Active = Transport.Bluetooth;          // the user picked Bluetooth
        else if (st == ConnState.Disconnected && Active == Transport.Bluetooth)
        {
            Active = Wifi.State == ConnState.Connected ? Transport.Wifi : Transport.None;
            HasStatus = false;
            Starting = false;
            if (_active && Active == Transport.None) EndSession("Connection lost — session saved");
        }
        StateChanged?.Invoke();
    }

    void OnWifiConnection(ConnState st, string msg)
    {
        Log(msg, st == ConnState.Connected ? Ui.Green : Ui.Gray);
        if (st == ConnState.Connected && Active == Transport.None) Active = Transport.Wifi;
        else if (st == ConnState.Disconnected && Active == Transport.Wifi)
        {
            Active = Transport.None;
            HasStatus = false;
            Starting = false;
            if (_active) EndSession("WiFi connection lost — session saved");
        }
        StateChanged?.Invoke();
    }

    void OnTelemetry(RawTelemetry r, Transport src)
    {
        if (!Accept(src)) return;
        if (r.Running == 1 && !_active) BeginSession();
        if (!_active) return;

        if (_haveSeq)
        {
            int gap = (ushort)(r.Seq - _lastSeq - 1);
            if (gap > 0 && gap < 1000) LostPackets += gap;
        }
        _lastSeq = r.Seq; _haveSeq = true;

        var cT1 = Calibration.Data.T1; var cT2 = Calibration.Data.T2; var cT3 = Calibration.Data.T3; var cT4 = Calibration.Data.T4; var cT5 = Calibration.Data.T5; var cT6 = Calibration.Data.T6; var cF = Calibration.Data.Force;
        var calibrated = new[] { cT1.Apply(r.T1), cT2.Apply(r.T2), cT3.Apply(r.T3), cT4.Apply(r.T4), cT5.Apply(r.T5), cT6.Apply(r.T6) };
        var filtered = new double[6];
        for (int i = 0; i < 6; i++)
        {
            filtered[i] = ApplyDeadband(calibrated[i], _lastFilteredTemperature[i], Settings.TemperatureDeadbandC);
            if (double.IsFinite(filtered[i])) _lastFilteredTemperature[i] = filtered[i];
        }
        var s = new Sample
        {
            Time = DateTime.Now,
            T = r.ElapsedMs / 1000.0,
            RawT1 = r.T1, RawT2 = r.T2, RawT3 = r.T3, RawT4 = r.T4, RawT5 = r.T5, RawT6 = r.T6, RawForce = r.Force,
            T1 = filtered[0], T2 = filtered[1], T3 = filtered[2], T4 = filtered[3], T5 = filtered[4], T6 = filtered[5],
            CalibratedT1 = calibrated[0], CalibratedT2 = calibrated[1], CalibratedT3 = calibrated[2], CalibratedT4 = calibrated[3], CalibratedT5 = calibrated[4], CalibratedT6 = calibrated[5],
            DT1 = r.DT1 * cT1.Gain, DT2 = r.DT2 * cT2.Gain, DT3 = r.DT3 * cT3.Gain, DT4 = r.DT4 * cT4.Gain, DT5 = r.DT5 * cT5.Gain, DT6 = r.DT6 * cT6.Gain,   // firmware delta is offset-free; only gain applies
            Force = cF.Apply(r.Force) - Settings.ForceZeroOffsetN,
            X = r.X, Y = r.Y, Z = r.Z, Vib = r.Vib,
            Channels = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            {
                ["temperature1_C"] = filtered[0], ["temperature2_C"] = filtered[1],
                ["temperature3_C"] = filtered[2], ["temperature4_C"] = filtered[3], ["temperature5_C"] = filtered[4], ["temperature6_C"] = filtered[5],
                ["calibrated_unfiltered_temperature1_C"] = calibrated[0], ["calibrated_unfiltered_temperature2_C"] = calibrated[1], ["calibrated_unfiltered_temperature3_C"] = calibrated[2], ["calibrated_unfiltered_temperature4_C"] = calibrated[3], ["calibrated_unfiltered_temperature5_C"] = calibrated[4], ["calibrated_unfiltered_temperature6_C"] = calibrated[5],
                ["temp1_change_C"] = r.DT1 * cT1.Gain, ["temp2_change_C"] = r.DT2 * cT2.Gain,
                ["temp3_change_C"] = r.DT3 * cT3.Gain, ["temp4_change_C"] = r.DT4 * cT4.Gain, ["temp5_change_C"] = r.DT5 * cT5.Gain, ["temp6_change_C"] = r.DT6 * cT6.Gain,
                ["force_N"] = cF.Apply(r.Force) - Settings.ForceZeroOffsetN, ["x_ms2"] = r.X, ["y_ms2"] = r.Y, ["z_ms2"] = r.Z,
                ["vibration_resultant_ms2"] = r.Vib, ["raw_temperature1_C"] = r.T1,
                ["raw_temperature2_C"] = r.T2, ["raw_temperature3_C"] = r.T3, ["raw_temperature4_C"] = r.T4, ["raw_temperature5_C"] = r.T5, ["raw_temperature6_C"] = r.T6, ["raw_force_N"] = r.Force
            }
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
        Array.Fill(_lastFilteredTemperature, double.NaN);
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
                var path = SessionStorage.Save(Samples, SessionStart, LostPackets, TransportLabel);
                Log($"{reason}. Saved {Path.GetFileName(path)} ({Samples.Count} samples).", Ui.Blue);
                Cloud.OnSessionSaved(path, new SessionSummary
                {
                    FileName = Path.GetFileName(path), Started = SessionStart, Samples = Samples.Count,
                    DurationS = Samples.Count > 0 ? Samples[Samples.Count - 1].T - Samples[0].T : 0,
                    MaxT1 = MaxT1, MaxT2 = MaxT2, MaxForce = MaxForce, MaxVib = MaxVib
                });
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
        Check("T3", s.T3, Settings.MaxT3, "°C");
        Check("T4", s.T4, Settings.MaxT4, "°C");
        Check("T5", s.T5, Settings.MaxT5, "°C");
        Check("T6", s.T6, Settings.MaxT6, "°C");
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
