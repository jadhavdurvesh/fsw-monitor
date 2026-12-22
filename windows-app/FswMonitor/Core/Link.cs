namespace FswMonitor.Core;

public enum ConnState { Disconnected, Connecting, Connected, Reconnecting }

/// <summary>How the ESP32 is connected to the app right now.</summary>
public enum Transport { None, Bluetooth, Wifi }
