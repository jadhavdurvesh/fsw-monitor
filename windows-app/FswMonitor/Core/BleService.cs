using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace FswMonitor.Core;

public enum ConnState { Disconnected, Connecting, Connected, Reconnecting }

public sealed class DiscoveredDevice
{
    public ulong Address;
    public string Name = "";
    public short Rssi;
    public DateTime LastRaised;
    public string Display => string.IsNullOrEmpty(Name) ? "FSW Monitor" : Name;
    public string Detail => $"{Rssi} dBm";
}

/// <summary>Windows BLE (WinRT) client for the FSW ESP32. All events fire on background threads.</summary>
public sealed class BleService
{
    public event Action<DiscoveredDevice>? DeviceFound;
    public event Action<bool>? ScanningChanged;
    public event Action<RawTelemetry>? Telemetry;
    public event Action<DeviceStatus>? StatusUpdated;
    public event Action<ConnState, string>? ConnectionChanged;

    public ConnState State { get; private set; } = ConnState.Disconnected;
    public string DeviceName { get; private set; } = "";
    public int Mtu { get; private set; }

    BluetoothLEAdvertisementWatcher? _watcher;
    readonly Dictionary<ulong, DiscoveredDevice> _found = new();
    readonly HashSet<ulong> _fswAddresses = new();

    BluetoothLEDevice? _dev;
    GattSession? _session;
    GattDeviceService? _svc;
    GattCharacteristic? _telem, _ctrl, _status;
    CancellationTokenSource? _reconnectCts;
    ulong _addr;
    string _name = "";
    bool _userDisconnect;

    // ---------------------------------------------------------------- scanning
    public void StartScan()
    {
        StopScan();
        _found.Clear();
        _fswAddresses.Clear();
        // No service-UUID filter: the device name may be in the scan response, which carries no UUID.
        _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        _watcher.Received += OnAdvertisement;
        _watcher.Stopped += (_, _) => ScanningChanged?.Invoke(false);
        _watcher.Start();
        ScanningChanged?.Invoke(true);
    }

    public void StopScan()
    {
        if (_watcher == null) return;
        try { _watcher.Received -= OnAdvertisement; _watcher.Stop(); } catch { }
        _watcher = null;
        ScanningChanged?.Invoke(false);
    }

    void OnAdvertisement(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementReceivedEventArgs a)
    {
        try
        {
            var adv = a.Advertisement;
            string name = adv.LocalName ?? "";
            bool isFsw = adv.ServiceUuids.Contains(Fsw.Service) || name.StartsWith("FSW-Monitor", StringComparison.Ordinal);
            if (isFsw) _fswAddresses.Add(a.BluetoothAddress);
            if (!_fswAddresses.Contains(a.BluetoothAddress)) return;

            bool isNew = !_found.TryGetValue(a.BluetoothAddress, out var d);
            if (isNew) { d = new DiscoveredDevice { Address = a.BluetoothAddress }; _found[a.BluetoothAddress] = d; }
            bool nameChanged = name.Length > 0 && d!.Name != name;
            if (name.Length > 0) d!.Name = name;
            d!.Rssi = a.RawSignalStrengthInDBm;

            if (isNew || nameChanged || (DateTime.UtcNow - d.LastRaised).TotalSeconds > 1.5)
            {
                d.LastRaised = DateTime.UtcNow;
                DeviceFound?.Invoke(d);
            }
        }
        catch { }
    }

    // -------------------------------------------------------------- connecting
    public async Task ConnectAsync(ulong address, string name)
    {
        _userDisconnect = false;
        _reconnectCts?.Cancel();
        _addr = address;
        _name = string.IsNullOrEmpty(name) ? "FSW Monitor" : name;
        await ConnectCoreAsync(false);
    }

    async Task<bool> ConnectCoreAsync(bool isReconnect)
    {
        await TeardownAsync();
        StopScan();
        SetState(isReconnect ? ConnState.Reconnecting : ConnState.Connecting, $"Connecting to {_name}…");
        try
        {
            _dev = await BluetoothLEDevice.FromBluetoothAddressAsync(_addr);
            if (_dev == null) throw new Exception("device not found (is it powered and in range?)");

            _session = await GattSession.FromDeviceIdAsync(_dev.BluetoothDeviceId);
            _session.MaintainConnection = true;
            _session.MaxPduSizeChanged += (s, _) => Mtu = s.MaxPduSize;

            var sr = await _dev.GetGattServicesForUuidAsync(Fsw.Service, BluetoothCacheMode.Uncached);
            if (sr.Status != GattCommunicationStatus.Success || sr.Services.Count == 0)
                throw new Exception("FSW service not found on this device");
            _svc = sr.Services[0];

            var cr = await _svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
            if (cr.Status != GattCommunicationStatus.Success) throw new Exception("could not read characteristics");
            foreach (var c in cr.Characteristics)
            {
                if (c.Uuid == Fsw.Telemetry) _telem = c;
                else if (c.Uuid == Fsw.Control) _ctrl = c;
                else if (c.Uuid == Fsw.Status) _status = c;
            }
            if (_telem == null || _ctrl == null || _status == null) throw new Exception("firmware is missing characteristics");

            _telem.ValueChanged += OnTelemetry;
            _status.ValueChanged += OnStatus;
            if (!await SubscribeAsync(_status)) throw new Exception("could not subscribe to status");
            if (!await SubscribeAsync(_telem)) throw new Exception("could not subscribe to telemetry");

            var rd = await _status.ReadValueAsync(BluetoothCacheMode.Uncached);
            if (rd.Status == GattCommunicationStatus.Success && Fsw.TryParseStatus(rd.Value.ToArray(), out var st))
                StatusUpdated?.Invoke(st);

            Mtu = _session.MaxPduSize;
            DeviceName = _name;
            _dev.ConnectionStatusChanged += OnConnectionStatus;
            SetState(ConnState.Connected, $"Connected to {_name}");
            await SendAsync(Fsw.CmdStatus);
            return true;
        }
        catch (Exception ex)
        {
            await TeardownAsync();
            if (!isReconnect) SetState(ConnState.Disconnected, $"Could not connect: {ex.Message}");
            return false;
        }
    }

    static async Task<bool> SubscribeAsync(GattCharacteristic c)
    {
        var r = await c.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
        return r == GattCommunicationStatus.Success;
    }

    public async Task DisconnectAsync()
    {
        _userDisconnect = true;
        _reconnectCts?.Cancel();
        await TeardownAsync();
        SetState(ConnState.Disconnected, "Disconnected");
    }

    async Task TeardownAsync()
    {
        try
        {
            if (_dev != null) _dev.ConnectionStatusChanged -= OnConnectionStatus;
            if (_telem != null)
            {
                _telem.ValueChanged -= OnTelemetry;
                await WithTimeout(_telem.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(), 1500);
            }
            if (_status != null) _status.ValueChanged -= OnStatus;
        }
        catch { }
        try { _svc?.Dispose(); } catch { }
        try { _session?.Dispose(); } catch { }
        try { _dev?.Dispose(); } catch { }
        _telem = _ctrl = _status = null;
        _svc = null; _session = null; _dev = null;
        Mtu = 0;
    }

    static async Task WithTimeout(Task t, int ms) => await Task.WhenAny(t, Task.Delay(ms));

    void OnConnectionStatus(BluetoothLEDevice d, object _)
    {
        if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected && State == ConnState.Connected && !_userDisconnect)
            _ = ReconnectLoopAsync();
    }

    async Task ReconnectLoopAsync()
    {
        _reconnectCts?.Cancel();
        var cts = _reconnectCts = new CancellationTokenSource();
        await TeardownAsync();
        SetState(ConnState.Reconnecting, "Connection lost — reconnecting…");
        try
        {
            for (int i = 0; i < 15 && !cts.IsCancellationRequested; i++)
            {
                await Task.Delay(2000, cts.Token);
                if (await ConnectCoreAsync(true)) return;
            }
        }
        catch (OperationCanceledException) { return; }
        if (!cts.IsCancellationRequested) SetState(ConnState.Disconnected, "Could not reconnect. Click Connect to try again.");
    }

    // ---------------------------------------------------------------- commands
    public async Task<bool> SendAsync(byte command)
    {
        var c = _ctrl;
        if (c == null) return false;
        try
        {
            var r = await c.WriteValueAsync(new[] { command }.AsBuffer(), GattWriteOption.WriteWithResponse);
            return r == GattCommunicationStatus.Success;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ notifications
    void OnTelemetry(GattCharacteristic s, GattValueChangedEventArgs e)
    {
        try { if (Fsw.TryParseTelemetry(e.CharacteristicValue.ToArray(), out var t)) Telemetry?.Invoke(t); }
        catch { }
    }

    void OnStatus(GattCharacteristic s, GattValueChangedEventArgs e)
    {
        try { if (Fsw.TryParseStatus(e.CharacteristicValue.ToArray(), out var st)) StatusUpdated?.Invoke(st); }
        catch { }
    }

    void SetState(ConnState s, string msg)
    {
        State = s;
        ConnectionChanged?.Invoke(s, msg);
    }
}
