using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FswMonitor.Core;

/// <summary>
/// Small HTTP server built into the app. It replaces esp32_web_server.py: the ESP32 firmware
/// already talks to these three URLs, so the firmware does not change.
///   POST /api/data     sensor reading (JSON)
///   POST /api/event    {"event":"started"} / {"event":"stopped"}
///   GET  /api/command  replies READY, STOP or NONE (plain text)
/// Uses a plain TcpListener, so no administrator rights or URL reservation are needed.
/// </summary>
public sealed class WifiService
{
    public event Action<RawTelemetry>? Telemetry;
    public event Action<DeviceStatus>? StatusUpdated;
    public event Action<ConnState, string>? ConnectionChanged;

    public int Port { get; private set; } = 5000;
    public bool Listening { get; private set; }
    public string LastError { get; private set; } = "";
    public string RemoteAddress { get; private set; } = "";
    public ConnState State { get; private set; } = ConnState.Disconnected;

    TcpListener? _listener;
    CancellationTokenSource? _cts;
    Timer? _watchdog;
    readonly object _lock = new();
    string? _pending;
    DateTime _lastSeen = DateTime.MinValue;
    ushort _seq;
    bool _running;
    byte _mask;

    // ------------------------------------------------------------ start / stop
    public bool Start(int port = 5000)
    {
        Stop();
        try
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
        }
        catch (Exception ex)
        {
            _listener = null;
            Listening = false;
            LastError = $"Port {port} is not available ({ex.Message}). Is the old Python server still running?";
            return false;
        }
        Port = port;
        Listening = true;
        LastError = "";
        _cts = new CancellationTokenSource();
        _ = AcceptLoop(_listener, _cts.Token);
        _watchdog = new Timer(_ => CheckAlive(), null, 1000, 1000);
        return true;
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _watchdog?.Dispose();
        _watchdog = null;
        _listener = null;
        Listening = false;
        lock (_lock) { _pending = null; }
        if (State == ConnState.Connected) SetState(ConnState.Disconnected, "WiFi receiver stopped.");
        _running = false;
    }

    /// <summary>Queue a command; the ESP32 picks it up on its next /api/command poll (every 500 ms).</summary>
    public Task<bool> SendAsync(byte command)
    {
        string? text = command switch { Fsw.CmdReady => "READY", Fsw.CmdStop => "STOP", _ => null };
        if (text == null || State != ConnState.Connected) return Task.FromResult(false);
        lock (_lock) { _pending = text; }
        return Task.FromResult(true);
    }

    public static List<string> LocalAddresses()
    {
        var list = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork) list.Add(u.Address.ToString());
            }
        }
        catch { }
        return list;
    }

    // ---------------------------------------------------------------- server
    async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(client, ct));
        }
    }

    sealed record Req(string Method, string Path, string Body);

    async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                if (client.Client.RemoteEndPoint is IPEndPoint ep) RemoteAddress = ep.Address.MapToIPv4().ToString();
                var stream = client.GetStream();
                var req = await ReadRequestAsync(stream, ct);
                if (req == null) return;
                var (code, type, body) = Route(req);
                var bytes = Encoding.UTF8.GetBytes(body);
                var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : code == 400 ? "Bad Request" : "Not Found")}\r\n" +
                           $"Content-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
                await stream.WriteAsync(bytes, ct);
                await stream.FlushAsync(ct);
            }
            catch { }
        }
    }

    static async Task<Req?> ReadRequestAsync(NetworkStream s, CancellationToken ct)
    {
        using var tcts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tcts.CancelAfter(3000);
        var ms = new MemoryStream();
        var buf = new byte[4096];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await s.ReadAsync(buf, tcts.Token);
            if (n <= 0) return null;
            ms.Write(buf, 0, n);
            headerEnd = FindHeaderEnd(ms.GetBuffer(), (int)ms.Length);
            if (ms.Length > 65536) return null;
        }
        var all = ms.ToArray();
        var lines = Encoding.ASCII.GetString(all, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;

        int len = 0;
        foreach (var h in lines.Skip(1))
            if (h.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(h.Substring(15).Trim(), out len);
        len = Math.Clamp(len, 0, 65536);

        int bodyStart = headerEnd + 4;
        var body = new byte[len];
        int have = Math.Min(len, all.Length - bodyStart);
        if (have > 0) Array.Copy(all, bodyStart, body, 0, have);
        while (have < len)
        {
            int n = await s.ReadAsync(body.AsMemory(have, len - have), tcts.Token);
            if (n <= 0) break;
            have += n;
        }
        string path = first[1];
        int q = path.IndexOf('?');
        if (q >= 0) path = path.Substring(0, q);
        return new Req(first[0].ToUpperInvariant(), path.TrimEnd('/'), Encoding.UTF8.GetString(body, 0, have));
    }

    static int FindHeaderEnd(byte[] b, int len)
    {
        for (int i = 0; i + 3 < len; i++)
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
        return -1;
    }

    (int code, string type, string body) Route(Req r)
    {
        const string json = "application/json", text = "text/plain";
        if (r.Method == "POST" && r.Path == "/api/data")
        {
            MarkSeen();
            return HandleData(r.Body) ? (200, json, "{\"success\":true}") : (400, json, "{\"success\":false}");
        }
        if (r.Method == "POST" && r.Path == "/api/event")
        {
            MarkSeen();
            return HandleEvent(r.Body) ? (200, json, "{\"success\":true}") : (400, json, "{\"success\":false,\"error\":\"Unknown event\"}");
        }
        if (r.Method == "GET" && r.Path == "/api/command")
        {
            MarkSeen();                                   // every poll counts as a heartbeat
            string cmd;
            lock (_lock) { cmd = _pending ?? "NONE"; _pending = null; }
            return (200, text, cmd);
        }
        if (r.Method == "GET" && (r.Path == "" || r.Path == "/api/health"))
            return (200, text, "FSW Monitor app is running and waiting for the ESP32.");
        return (404, text, "not found");
    }

    // ------------------------------------------------------------- handlers
    bool HandleData(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            double N(string name) =>
                root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : double.NaN;

            var t = new RawTelemetry
            {
                Version = 1,
                Running = 1,
                Seq = _seq++,
                ElapsedMs = (uint)Math.Max(0, double.IsFinite(N("elapsed_ms")) ? N("elapsed_ms") : 0),
                T1 = (float)N("temperature1_C"), DT1 = (float)N("temp1_change_C"),
                T2 = (float)N("temperature2_C"), DT2 = (float)N("temp2_change_C"),
                T3 = (float)N("temperature3_C"), DT3 = (float)N("temp3_change_C"),
                T4 = (float)N("temperature4_C"), DT4 = (float)N("temp4_change_C"),
                T5 = (float)N("temperature5_C"), DT5 = (float)N("temp5_change_C"),
                T6 = (float)N("temperature6_C"), DT6 = (float)N("temp6_change_C"),
                Force = (float)N("force_N"),
                X = (float)N("x_ms2"), Y = (float)N("y_ms2"), Z = (float)N("z_ms2"),
                Vib = (float)N("vibration_resultant_ms2")
            };

            // no sensor-status message over WiFi, so work out which sensors are alive from the values
            byte mask = 0;
            if (float.IsFinite(t.X) && float.IsFinite(t.Y) && float.IsFinite(t.Z)) mask |= Fsw.BitAccel;
            if (float.IsFinite(t.Force)) mask |= Fsw.BitLoad;
            if (float.IsFinite(t.T1)) mask |= Fsw.BitT1;
            if (float.IsFinite(t.T2)) mask |= Fsw.BitT2;
            if (float.IsFinite(t.T3)) mask |= Fsw.BitT3;
            if (float.IsFinite(t.T4)) mask |= Fsw.BitT4;
            if (float.IsFinite(t.T5)) mask |= Fsw.BitT5;
            if (float.IsFinite(t.T6)) mask |= Fsw.BitT6;

            if (!_running || mask != _mask)
            {
                _running = true; _mask = mask;
                RaiseStatus();
            }
            Telemetry?.Invoke(t);
            return true;
        }
        catch { return false; }
    }

    bool HandleEvent(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var ev = doc.RootElement.TryGetProperty("event", out var p) ? (p.GetString() ?? "").Trim().ToLowerInvariant() : "";
            if (ev is "started" or "start") { _running = true; _seq = 0; RaiseStatus(); return true; }
            if (ev is "stopped" or "stop") { _running = false; RaiseStatus(); return true; }
            return false;
        }
        catch { return false; }
    }

    void RaiseStatus() =>
        StatusUpdated?.Invoke(new DeviceStatus { Version = 1, Running = (byte)(_running ? 1 : 0), SensorMask = _mask, Wifi = 1 });

    // ------------------------------------------------------- connection state
    void MarkSeen()
    {
        _lastSeen = DateTime.UtcNow;
        if (State != ConnState.Connected) SetState(ConnState.Connected, $"ESP32 connected over WiFi ({RemoteAddress}).");
    }

    void CheckAlive()
    {
        if (State == ConnState.Connected && (DateTime.UtcNow - _lastSeen).TotalSeconds > 6)
        {
            _running = false;
            SetState(ConnState.Disconnected, "ESP32 stopped answering over WiFi.");
        }
    }

    void SetState(ConnState s, string msg)
    {
        State = s;
        ConnectionChanged?.Invoke(s, msg);
    }
}
