namespace Windows.UI { public struct Color { public byte A,R,G,B; public static Color FromArgb(byte a,byte r,byte g,byte b)=>new(){A=a,R=r,G=g,B=b}; } }
namespace Microsoft.UI.Xaml.Media {
  public class Brush {} 
  public class SolidColorBrush : Brush { public Windows.UI.Color Color; public SolidColorBrush(Windows.UI.Color c){Color=c;} }
}
namespace Microsoft.UI.Dispatching { public class DispatcherQueue { public bool TryEnqueue(Action a){ a(); return true; } } }
namespace FswMonitor.Core {
  public enum ConnState { Disconnected, Connecting, Connected, Reconnecting }
  // same public surface as the real BleService, driven by the test
  public sealed class BleService {
    public event Action<RawTelemetry>? Telemetry; public event Action<DeviceStatus>? StatusUpdated; public event Action<ConnState,string>? ConnectionChanged;
    public ConnState State { get; set; } = ConnState.Connected; public string DeviceName = "FSW-Monitor-TEST"; public int Mtu = 247;
    public List<byte> Sent = new();
    public Task<bool> SendAsync(byte c){ Sent.Add(c); return Task.FromResult(true); }
    public void RaiseTelemetry(RawTelemetry r)=>Telemetry?.Invoke(r);
    public void RaiseStatus(DeviceStatus s)=>StatusUpdated?.Invoke(s);
    public void RaiseConn(ConnState s,string m){State=s;ConnectionChanged?.Invoke(s,m);}
  }
}
