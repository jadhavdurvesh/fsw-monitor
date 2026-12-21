using FswMonitor.Core;
using Microsoft.UI.Dispatching;
int fail=0; void Check(string n,bool ok,string d=""){Console.WriteLine($"{(ok?"PASS":"FAIL")}  {n} {d}"); if(!ok)fail++;}
bool Near(double a,double b,double t=1e-6)=>Math.Abs(a-b)<=t;
var S=AppState.I; S.Init(new DispatcherQueue());
int added=0, resets=0, saved=0, alarms=0; S.SampleAdded+=()=>added++; S.SessionReset+=()=>resets++; S.SessionSaved+=()=>saved++; S.AlarmRaised+=_=>alarms++;
S.Settings.AutoSave=true; S.Settings.AlarmsEnabled=true; S.Settings.MaxT1=100;

// calibrate T1: gain 2, offset 1 ; force gain 0.5
Calibration.Commit(CalChannel.T1,"2-point",2,1,"test"); Calibration.Commit(CalChannel.Force,"2-point",0.5,0,"test");

// user presses Start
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
Console.WriteLine(fail==0?"\nALL STATE TESTS PASSED":$"\n{fail} FAILED"); return fail;
