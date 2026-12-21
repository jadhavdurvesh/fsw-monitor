using FswMonitor.Core;
int fail = 0;
void Check(string name, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {detail}"); if (!ok) fail++; }
bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

// --- protocol vs the real C struct bytes
var tb = File.ReadAllBytes("telem.bin");
Check("telemetry size 44", tb.Length == 44, $"(got {tb.Length})");
Check("telemetry parses", Fsw.TryParseTelemetry(tb, out var t));
Check("version/running/seq", t.Version == 1 && t.Running == 1 && t.Seq == 513);
Check("elapsed_ms", t.ElapsedMs == 123456);
Check("T1 / dT1", Near(t.T1, 412.25) && Near(t.DT1, 18.5));
Check("T2 NaN preserved", float.IsNaN(t.T2) && float.IsNaN(t.DT2));
Check("force", Near(t.Force, 1234.5));
Check("xyz+vib", Near(t.X, .25) && Near(t.Y, .5) && Near(t.Z, .75) && Near(t.Vib, 1.0));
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

Console.WriteLine(fail == 0 ? "\nALL TESTS PASSED" : $"\n{fail} FAILED");
return fail;
