using Scp4Windows.Core;
using Scp4Windows.Hid;

namespace Scp4Windows.Controllers;

public enum ControllerKind
{
    DualShock3,
    DualShock4,
    DualSense,
    DualSenseEdge,
}

public enum ConnectionType
{
    Usb,
    Bluetooth,
}

/// <summary>A physical PlayStation controller: knows how to decode its input reports and build its output reports.</summary>
public abstract class GamepadDevice : IDisposable
{
    /// <summary>Bluetooth classic HID service UUID; appears in the device path/instance ID of BT HID devices.</summary>
    private const string BluetoothHidGuid = "00001124-0000-1000-8000-00805f9b34fb";

    private int _crcFailures;
    private bool _crcDisabled;

    public HidDevice Hid { get; }
    public abstract ControllerKind Kind { get; }
    public abstract string DisplayName { get; }
    public ConnectionType Connection { get; }
    public ulong? BluetoothAddress { get; }
    public BatteryStatus Battery { get; protected set; } = BatteryStatus.Unknown;

    /// <summary>
    /// Whether a controller is really there. Only false for a wireless adapter with no controller connected to
    /// it: it then gets no virtual Xbox 360 pad, so games don't see a controller that isn't there.
    /// </summary>
    public virtual bool HasController => true;

    protected GamepadDevice(HidDevice hid, ConnectionType connection)
    {
        Hid = hid;
        Connection = connection;
        if (connection == ConnectionType.Bluetooth)
            BluetoothAddress = BluetoothHelper.ParseAddress(hid.GetSerialNumber());
    }

    /// <summary>Default connection guess for DS4/DualSense: USB reports are 64 bytes, Bluetooth descriptors are larger.</summary>
    protected static ConnectionType DetectConnection(HidDevice hid)
    {
        if (hid.Info.Path.Contains(BluetoothHidGuid, StringComparison.OrdinalIgnoreCase) ||
            hid.Info.InstanceId.Contains(BluetoothHidGuid, StringComparison.OrdinalIgnoreCase))
            return ConnectionType.Bluetooth;
        return hid.InputReportLength > 64 ? ConnectionType.Bluetooth : ConnectionType.Usb;
    }

    /// <summary>Runs once on the reader thread before the first read (e.g. to switch BT pads to full reports).</summary>
    public virtual void Initialize()
    {
    }

    /// <summary>Decodes an input report into <paramref name="state"/>. Returns false if the report carries no pad state.</summary>
    public abstract bool TryParseInput(ReadOnlySpan<byte> report, ref PadState state);

    /// <summary>Applies rumble and lights. Returns false if the write failed.</summary>
    public abstract bool SendOutput(in OutputState output);

    /// <summary>
    /// Validates a Bluetooth input report CRC. If validation fails continuously (e.g. an unusual driver strips
    /// or alters the CRC) it is turned off rather than dropping every report.
    /// </summary>
    protected bool PassesBluetoothCrc(ReadOnlySpan<byte> report, int crcOffset)
    {
        if (_crcDisabled) return true;
        if (Crc32.CheckInputReport(report, crcOffset))
        {
            _crcFailures = 0;
            return true;
        }
        if (++_crcFailures >= 200)
        {
            _crcDisabled = true;
            Log.Warn($"{DisplayName}: Bluetooth CRC check keeps failing; accepting reports without it.");
            return true;
        }
        return false;
    }

    protected bool SendBluetooth(ReadOnlySpan<byte> report) => Hid.SetOutputReport(report) || Hid.WriteOutputReport(report);

    protected bool SendUsb(ReadOnlySpan<byte> report) => Hid.WriteOutputReport(report) || Hid.SetOutputReport(report);

    public override string ToString() => $"{DisplayName} ({(Connection == ConnectionType.Bluetooth ? "Bluetooth" : "USB")})";

    public void Dispose()
    {
        Hid.Dispose();
        GC.SuppressFinalize(this);
    }
}
