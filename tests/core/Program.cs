using FswMonitor.Core;
int fail = 0;
void Check(string name, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {detail}"); if (!ok) fail++; }
bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

// --- protocol vs the real C struct bytes
var tb = File.ReadAllBytes("telem.bin");
Check("telemetry size 76", tb.Length == 76, $"(got {tb.Length})");
Check("telemetry parses", Fsw.TryParseTelemetry(tb, out var t));
Check("version/running/seq", t.Version == 1 && t.Running == 1 && t.Seq == 513);
Check("elapsed_ms", t.ElapsedMs == 123456);
Check("T1 / dT1", Near(t.T1, 412.25) && Near(t.DT1, 18.5));
Check("T2 NaN preserved", float.IsNaN(t.T2) && float.IsNaN(t.DT2));
Check("force", Near(t.Force, 1234.5));
Check("xyz+vib", Near(t.X, .25) && Near(t.Y, .5) && Near(t.Z, .75) && Near(t.Vib, 1.0));
// The C fixture zero-initializes the packed struct; appended fields must decode as zero.
Check("T3-T5 appended channels", Near(t.T3, 0) && Near(t.DT3, 0) &&
    Near(t.T4, 0) && Near(t.DT4, 0) &&
    Near(t.T5, 0) && Near(t.DT5, 0));
Check("T6 appended channel", Near(t.T6, 612.5) && Near(t.DT6, 6.25));
Check("short packet rejected", !Fsw.TryParseTelemetry(new byte[20], out _));
var bad = (byte[])tb.Clone(); bad[0] = 9;
Check("wrong version rejected", !Fsw.TryParseTelemetry(bad, out _));

var sb = File.ReadAllBytes("status.bin");
Check("status size 12", sb.Length == 12);
Check("status parses", Fsw.TryParseStatus(sb, out var st));
Check("status fields", st.Running == 1 && st.SensorMask == 0x0B && st.Wifi == 1 && st.UptimeS == 3600 && st.Mtu == 247 && st.LastCmd == 1 && st.LastResult == 3);

// --- calibration math
Check("2-point ok", Calibration.TwoPoint(100, 0, 200, 100, out var g, out var o, out var e) && Near(g, 1) && Near(o, -100), e);
Check("2-point scaled", Calibration.TwoPoint(2, 0, 12, 100, out g, out o, out e) && Near(g, 10) && Near(o, -20));
Check("same raw rejected", !Calibration.TwoPoint(5, 0, 5, 100, out _, out _, out _));
Check("same ref rejected", !Calibration.TwoPoint(5, 7, 9, 7, out _, out _, out _));
Check("swapped points rejected (negative gain)", !Calibration.TwoPoint(200, 0, 100, 100, out _, out _, out _));
Check("NaN rejected", !Calibration.TwoPoint(double.NaN, 0, 1, 1, out _, out _, out _));
Check("Apply", Near(new ChannelCal { Gain = 2, Offset = 1 }.Apply(3), 7));

// --- analysis
var list = new List<Sample>();
for (int i = 0; i < 40; i++)
{
    var s = new Sample { T = i * 0.5, T1 = 20 + i * 2.0, T2 = 20 + i * 1.0, Force = i % 2 == 0 ? 10 : 20 };
    list.Add(s); Analysis.Derive(list, i);
}
Check("gradient", Near(list[10].Gradient, 10));
Check("rate (4 degC/s)", Near(list[10].Rate1, 4.0) && Near(list[10].Rate2, 2.0), $"({list[10].Rate1})");
Check("rate NaN early", double.IsNaN(list[2].Rate1));
Check("LowerBound", Analysis.LowerBound(list, 5.0) == 10 && Analysis.LowerBound(list, 5.1) == 11 && Analysis.LowerBound(list, 999) == 40);
var cs = Analysis.Compute(list, 0, s => s.Force);
Check("stats mean/min/max", Near(cs.Mean, 15) && Near(cs.Min, 10) && Near(cs.Max, 20) && cs.N == 40);
Check("stats std/rms", Near(cs.Std, 5) && Near(cs.Rms, Math.Sqrt(250)));
list[5].Force = double.NaN;
Check("NaN skipped in stats", Analysis.Compute(list, 0, s => s.Force).N == 39);

// --- CSV round trip
var rs = new List<Sample>();
for (int i = 0; i < 12; i++) rs.Add(new Sample { Time = new DateTime(2026, 12, 21, 10, 0, i), T = i * .5, T1 = 25.5 + i, DT1 = i, T2 = double.NaN, DT2 = double.NaN, Force = 100.25 + i, X = .1, Y = .2, Z = .3, Vib = .4, RawT1 = 25 + i, RawT2 = double.NaN, RawForce = 100 + i });
var path = SessionStorage.Save(rs, new DateTime(2026, 12, 21, 10, 0, 0));
var back = SessionStorage.Load(path);
Check("CSV count", back.Count == 12);
Check("CSV values", Near(back[3].T1, 28.5) && Near(back[3].Force, 103.25) && Near(back[3].RawT1, 28));
Check("CSV NaN round-trips", double.IsNaN(back[3].T2));
Check("CSV derived recomputed", Near(back[8].Gradient, double.NaN) || double.IsNaN(back[8].Gradient));
File.Delete(path);


// ---- tiny HTTP client that behaves like the ESP32's HTTPClient
async Task<(int code, string body)> Http(int port, string method, string path, string? body = null, bool split = false)
{
    using var c = new System.Net.Sockets.TcpClient();
    await c.ConnectAsync("127.0.0.1", port);
    var s = c.GetStream();
    var payload = System.Text.Encoding.UTF8.GetBytes(body ?? "");
    var head = System.Text.Encoding.ASCII.GetBytes($"{method} {path} HTTP/1.1\r\nHost: pc\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\n\r\n");
    await s.WriteAsync(head);
    if (split) await Task.Delay(80);          // header and body arrive in separate packets
    if (payload.Length > 0) await s.WriteAsync(payload);
    var ms = new MemoryStream();
    await s.CopyToAsync(ms);                  // server closes the connection after replying
    var text = System.Text.Encoding.UTF8.GetString(ms.ToArray());
    int code = int.Parse(text.Split(' ')[1]);
    int i = text.IndexOf("\r\n\r\n");
    return (code, i >= 0 ? text.Substring(i + 4) : "");
}

// ================= WiFi receiver (replaces the Flask server) =================
var wifi = new WifiService();
var got = new List<RawTelemetry>(); var stat = new List<DeviceStatus>(); var conn = new List<ConnState>();
wifi.Telemetry += r => got.Add(r); wifi.StatusUpdated += s => stat.Add(s); wifi.ConnectionChanged += (s, m) => conn.Add(s);
Check("wifi starts", wifi.Start(5058) && wifi.Listening);
var second = new WifiService();
Check("port in use is reported", !second.Start(5058) && second.LastError.Contains("5058"));

var (c0, b0) = await Http(5058, "GET", "/");
Check("GET / answers", c0 == 200 && b0.Contains("FSW Monitor"));
Check("unknown path 404", (await Http(5058, "GET", "/nope")).code == 404);
Check("not connected before ESP32 talks", wifi.State == ConnState.Disconnected);

var (c1, b1) = await Http(5058, "GET", "/api/command");
Check("command NONE when nothing queued", c1 == 200 && b1 == "NONE");
Check("first poll marks ESP32 connected", wifi.State == ConnState.Connected && conn.Contains(ConnState.Connected));
Check("SendAsync(READY) accepted", await wifi.SendAsync(Fsw.CmdReady));
Check("ESP32 receives READY", (await Http(5058, "GET", "/api/command")).body == "READY");
Check("command is delivered once", (await Http(5058, "GET", "/api/command")).body == "NONE");
await wifi.SendAsync(Fsw.CmdStop);
Check("ESP32 receives STOP", (await Http(5058, "GET", "/api/command")).body == "STOP");
Check("unsupported command rejected", !await wifi.SendAsync(Fsw.CmdStatus));

Check("event started", (await Http(5058, "POST", "/api/event", "{\"event\":\"started\"}")).code == 200 && stat.Last().Running == 1);
Check("bad event 400", (await Http(5058, "POST", "/api/event", "{\"event\":\"banana\"}")).code == 400);

// the exact kind of JSON the firmware builds (NaN channels are sent as null)
const string sample = "{\"elapsed_ms\":1500,\"temperature1_C\":412.25,\"temp1_change_C\":18.5,\"temperature2_C\":null,\"temp2_change_C\":null," +
    "\"force_N\":1234.5,\"x_ms2\":0.25,\"y_ms2\":0.5,\"z_ms2\":0.75,\"vibration_resultant_ms2\":1.0}";
int before = got.Count;
Check("data accepted", (await Http(5058, "POST", "/api/data", sample)).code == 200 && got.Count == before + 1);
var w = got.Last();
Check("data values", w.ElapsedMs == 1500 && Near(w.T1, 412.25) && Near(w.DT1, 18.5) && Near(w.Force, 1234.5) && Near(w.Vib, 1.0));
Check("null -> NaN", float.IsNaN(w.T2) && float.IsNaN(w.DT2));
Check("sensor mask inferred (acc+load+T1, no T2)", stat.Last().SensorMask == (Fsw.BitAccel | Fsw.BitLoad | Fsw.BitT1), $"got 0x{stat.Last().SensorMask:X}");
Check("sequence increments", (await Http(5058, "POST", "/api/data", sample)).code == 200 && got.Last().Seq == got[got.Count - 2].Seq + 1);
Check("header/body in separate packets", (await Http(5058, "POST", "/api/data", sample, split: true)).code == 200);
Check("bad JSON rejected", (await Http(5058, "POST", "/api/data", "{not json")).code == 400);
Check("event stopped", (await Http(5058, "POST", "/api/event", "{\"event\":\"stopped\"}")).code == 200 && stat.Last().Running == 0);

await Task.Delay(7500);
Check("link drops after 6 s of silence", wifi.State == ConnState.Disconnected && conn.Last() == ConnState.Disconnected);
wifi.Stop();
Check("stop closes receiver", !wifi.Listening);

Console.WriteLine(fail == 0 ? "\nALL TESTS PASSED" : $"\n{fail} FAILED");
return fail;
