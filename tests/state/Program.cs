using FswMonitor.Core;
using Microsoft.UI.Dispatching;
int fail=0; void Check(string n,bool ok,string d=""){Console.WriteLine($"{(ok?"PASS":"FAIL")}  {n} {d}"); if(!ok)fail++;}
bool Near(double a,double b,double t=1e-6)=>Math.Abs(a-b)<=t;
var S=AppState.I; S.Settings.WifiEnabled=true; S.Settings.WifiPort=5057; S.Init(new DispatcherQueue());
int added=0, resets=0, saved=0, alarms=0; S.SampleAdded+=()=>added++; S.SessionReset+=()=>resets++; S.SessionSaved+=()=>saved++; S.AlarmRaised+=_=>alarms++;
S.Settings.AutoSave=true; S.Settings.AlarmsEnabled=true; S.Settings.MaxT1=100;

// calibrate T1: gain 2, offset 1 ; force gain 0.5
Calibration.Commit(CalChannel.T1,"2-point",2,1,"test"); Calibration.Commit(CalChannel.Force,"2-point",0.5,0,"test");

// Bluetooth connects, user presses Start
S.Ble.RaiseConn(ConnState.Connected,"connected");
Check("Bluetooth becomes active", S.Active==Transport.Bluetooth && S.IsConnected);
await S.ToggleRunAsync();
Check("READY sent", S.Ble.Sent.Count==1 && S.Ble.Sent[0]==Fsw.CmdReady); Check("Starting flag", S.Starting);
// device confirms running
S.Ble.RaiseStatus(new DeviceStatus{Version=1,Running=1,SensorMask=0x0F,LastCmd=1,LastResult=0});
Check("session begun", S.Running && !S.Starting && resets==1);

ushort seq=0;
for(int i=0;i<30;i++){
  if(i==10) seq+=3; // simulate 3 lost packets
  S.Ble.RaiseTelemetry(new RawTelemetry{Version=1,Running=1,Seq=seq++,ElapsedMs=(uint)(i*500),T1=20+i*5,DT1=i*5,T2=20+i,DT2=i,Force=100+i,X=.1f,Y=.2f,Z=.3f,Vib=.4f});
}
var l=S.Samples;
Check("30 samples", l.Count==30 && added==30);
Check("T1 calibrated (2x+1)", Near(l[4].T1,2*(20+20)+1), $"got {l[4].T1}");
Check("raw T1 kept", Near(l[4].RawT1,40));
Check("dT1 gain only", Near(l[4].DT1,20*2));
Check("force calibrated (0.5x)", Near(l[4].Force,52));
Check("T2 uncalibrated", Near(l[4].T2,24));
Check("lost packets = 3", S.LostPackets==3, $"got {S.LostPackets}");
Check("max tracking", Near(S.MaxT1,2*(20+29*5)+1) && Near(S.MaxForce,0.5*129));
Check("gradient derived", Near(l[10].Gradient,l[10].T1-l[10].T2));
Check("heating rate derived", double.IsFinite(l[10].Rate1) && l[10].Rate1>0);
Check("alarm fired once (T1>100)", alarms==1, $"got {alarms}");
// STOP -> device reports running=0 -> auto-save
await S.ToggleRunAsync();
Check("STOP sent", S.Ble.Sent[^1]==Fsw.CmdStop);
S.Ble.RaiseStatus(new DeviceStatus{Version=1,Running=0,SensorMask=0x0F,LastCmd=2});
Check("session ended + saved", !S.Running && saved==1);
var file=SessionStorage.List().First();
var back=SessionStorage.Load(file.FullName);
Check("saved CSV reloads", back.Count==30 && Near(back[4].T1,l[4].T1) && Near(back[4].RawT1,40));
S.LoadReview(file.FullName); Check("review mode", S.ReviewMode && S.ViewSamples.Count==30);
S.ExitReview(); Check("exit review", !S.ReviewMode && S.ViewSamples==S.Samples);
File.Delete(file.FullName);

// sensor-not-ready path
await S.ToggleRunAsync(); Check("Starting again", S.Starting);
S.Ble.RaiseStatus(new DeviceStatus{Version=1,Running=0,SensorMask=0x07,LastCmd=Fsw.CmdReady,LastResult=3});
Check("start failure clears Starting", !S.Starting && !S.Running);
// connection lost mid-run
await S.ToggleRunAsync(); S.Ble.RaiseStatus(new DeviceStatus{Version=1,Running=1,SensorMask=0x0F});
for(int i=0;i<15;i++) S.Ble.RaiseTelemetry(new RawTelemetry{Version=1,Running=1,Seq=(ushort)i,ElapsedMs=(uint)(i*500),T1=30,T2=30,Force=1,Vib=.1f});
S.Ble.RaiseConn(ConnState.Disconnected,"lost");
Check("disconnect ends+saves session", !S.Running && saved==2);
foreach(var f in SessionStorage.List()) File.Delete(f.FullName);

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

// ================= same flow over WiFi =================
Check("WiFi receiver listening", S.Wifi.Listening && S.Wifi.Port==5057);
Check("nothing active after BLE left", S.Active==Transport.None);
await Http(5057,"GET","/api/command");                       // ESP32 polls -> link up
Check("WiFi becomes active", S.Active==Transport.Wifi && S.LinkState==ConnState.Connected && S.TransportLabel=="WiFi");

await S.ToggleRunAsync();
Check("Start over WiFi queued READY", S.Starting);
Check("ESP32 gets READY on next poll", (await Http(5057,"GET","/api/command")).body=="READY");
await Http(5057,"POST","/api/event","{\"event\":\"started\"}");
Check("session begins from WiFi event", S.Running && !S.Starting);
int n0=S.Samples.Count;
for(int i=0;i<12;i++){
  var json=$"{{\"elapsed_ms\":{i*500},\"temperature1_C\":{20+i},\"temp1_change_C\":{i},\"temperature2_C\":{20+i},\"temp2_change_C\":{i},\"force_N\":{100+i},\"x_ms2\":0.1,\"y_ms2\":0.2,\"z_ms2\":0.3,\"vibration_resultant_ms2\":0.4}}";
  await Http(5057,"POST","/api/data",json);
}
Check("12 WiFi samples recorded", S.Samples.Count==12 && n0==0, $"got {S.Samples.Count}");
Check("calibration applied to WiFi data too", Near(S.Samples[3].T1, 2*(20+3)+1), $"got {S.Samples[3].T1}");
S.Ble.RaiseTelemetry(new RawTelemetry{Version=1,Running=1,T1=999,T2=1,Force=1,Vib=1});
Check("Bluetooth data ignored while WiFi is active (no double counting)", S.Samples.Count==12);

await S.ToggleRunAsync();
Check("ESP32 gets STOP", (await Http(5057,"GET","/api/command")).body=="STOP");
int savedBefore=saved;
await Http(5057,"POST","/api/event","{\"event\":\"stopped\"}");
Check("WiFi stop ends + saves session", !S.Running && saved==savedBefore+1);
var wfile=SessionStorage.List().First(); Check("WiFi session CSV reloads", SessionStorage.Load(wfile.FullName).Count==12); File.Delete(wfile.FullName);

// user then connects Bluetooth: it takes over from WiFi
S.Ble.RaiseConn(ConnState.Connected,"connected");
Check("Bluetooth takes over from WiFi", S.Active==Transport.Bluetooth);
S.Wifi.Stop();
Check("stopping WiFi does not drop Bluetooth", S.Active==Transport.Bluetooth);
S.Ble.RaiseConn(ConnState.Disconnected,"bye");
Check("nothing active at the end", S.Active==Transport.None && !S.IsConnected);
foreach(var f in SessionStorage.List()) File.Delete(f.FullName);
Console.WriteLine(fail==0?"\nALL STATE TESTS PASSED":$"\n{fail} FAILED"); return fail;
