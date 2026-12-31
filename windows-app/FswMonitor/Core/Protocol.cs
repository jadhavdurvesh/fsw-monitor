using System.Buffers.Binary;

namespace FswMonitor.Core;

/// <summary>Mirrors firmware/FINAL_FSW_BLE/fsw_ble_protocol.h. Little-endian.</summary>
public static class Fsw
{
    public static readonly Guid Service = new("f5a10001-8e1b-4c3a-9b7e-5f5e0d1a0001");
    public static readonly Guid Telemetry = new("f5a10002-8e1b-4c3a-9b7e-5f5e0d1a0001");
    public static readonly Guid Control = new("f5a10003-8e1b-4c3a-9b7e-5f5e0d1a0001");
    public static readonly Guid Status = new("f5a10004-8e1b-4c3a-9b7e-5f5e0d1a0001");

    public const byte CmdReady = 0x01, CmdStop = 0x02, CmdStatus = 0x03;
    public const int TelemetrySize = 76, StatusSize = 12, MinMtu = 79;

    public const byte BitAccel = 0x01, BitLoad = 0x02, BitT1 = 0x04, BitT2 = 0x08, BitT3 = 0x10, BitT4 = 0x20, BitT5 = 0x40, BitT6 = 0x80;

    public static bool TryParseTelemetry(ReadOnlySpan<byte> b, out RawTelemetry t)
    {
        t = default;
        if (b.Length < TelemetrySize) return false;
        t.Version = b[0];
        t.Running = b[1];
        t.Seq = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(2));
        t.ElapsedMs = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(4));
        t.T1 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(8));
        t.DT1 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(12));
        t.T2 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(16));
        t.DT2 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(20));
        t.Force = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(24));
        t.X = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(28));
        t.Y = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(32));
        t.Z = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(36));
        t.Vib = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(40));
        t.T3 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(44));
        t.DT3 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(48));
        t.T4 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(52));
        t.DT4 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(56));
        t.T5 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(60));
        t.DT5 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(64));
        t.T6 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(68));
        t.DT6 = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(72));
        return t.Version == 1;
    }

    public static bool TryParseStatus(ReadOnlySpan<byte> b, out DeviceStatus s)
    {
        s = default;
        if (b.Length < StatusSize) return false;
        s.Version = b[0];
        s.Running = b[1];
        s.SensorMask = b[2];
        s.Wifi = b[3];
        s.UptimeS = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(4));
        s.Mtu = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(8));
        s.LastCmd = b[10];
        s.LastResult = b[11];
        return s.Version == 1;
    }
}

public struct RawTelemetry
{
    public byte Version, Running;
    public ushort Seq;
    public uint ElapsedMs;
    public float T1, DT1, T2, DT2, T3, DT3, T4, DT4, T5, DT5, T6, DT6, Force, X, Y, Z, Vib;
}

public struct DeviceStatus
{
    public byte Version, Running, SensorMask, Wifi, LastCmd, LastResult;
    public uint UptimeS;
    public ushort Mtu;
}
