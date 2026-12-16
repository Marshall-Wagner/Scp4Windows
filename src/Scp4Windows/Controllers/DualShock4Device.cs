using Scp4Windows.Core;
using Scp4Windows.Hid;

namespace Scp4Windows.Controllers;

/// <summary>
/// DualShock 4 (CUH-ZCT1 "v1", CUH-ZCT2 "v2") and the Sony USB wireless adapter.
/// USB input: report 0x01, data at byte 1. Bluetooth input: report 0x11, data at byte 3, CRC at 74.
/// Over Bluetooth the pad starts in a reduced report 0x01 until a calibration feature report is read.
/// </summary>
public sealed class DualShock4Device : GamepadDevice
{
    public const ushort PidV1 = 0x05C4;
    public const ushort PidV2 = 0x09CC;
    public const ushort PidWirelessAdapter = 0x0BA0;

    private const int BtOutputLength = 78;
    private const int UsbOutputLength = 32;
    private const byte BtPollIntervalMs = 4; // 250 Hz over Bluetooth, the common default

    private int _reducedReports;
    private volatile bool _adapterLinked; // the wireless adapter has a controller connected to it

    public override ControllerKind Kind => ControllerKind.DualShock4;

    /// <summary>
    /// The Sony USB wireless adapter is plugged in even when no DS4 is paired or switched on, and it keeps sending
    /// input reports anyway. It only counts as a controller while one is connected to it; until the first report
    /// says so it doesn't, so games never see a pad appear and vanish at startup.
    /// </summary>
    public override bool HasController => Hid.Info.ProductId != PidWirelessAdapter || _adapterLinked;

    public override string DisplayName => Hid.Info.ProductId switch
    {
        PidV1 => "DualShock 4 (v1)",
        PidV2 => "DualShock 4 (v2)",
        PidWirelessAdapter => "DualShock 4 (USB adapter)",
        _ => "DualShock 4",
    };

    public DualShock4Device(HidDevice hid) : base(hid, DetectConnection(hid))
    {
    }

    public override void Initialize()
    {
        if (Connection == ConnectionType.Bluetooth) RequestFullReports();
    }

    private void RequestFullReports()
    {
        // Reading calibration data switches a Bluetooth DS4 from report 0x01 to the full 0x11 report.
        if (Hid.GetFeature(0x05) is null && Hid.GetFeature(0x02) is null)
            Log.Warn($"{DisplayName}: could not read calibration report; Bluetooth may stay in reduced mode.");
    }

    public override bool TryParseInput(ReadOnlySpan<byte> report, ref PadState state)
    {
        if (Hid.Info.ProductId == PidWirelessAdapter && report.Length >= 64 && report[0] == 0x01)
        {
            bool linked = AdapterHasController(report);
            if (linked != _adapterLinked)
            {
                _adapterLinked = linked;
                Log.Info(linked ? $"{DisplayName}: a controller connected to the adapter."
                                : $"{DisplayName}: no controller connected to the adapter.");
            }
            if (!linked)
            {
                // Nothing pressed while no controller is there, so nothing can stick.
                state = PadState.Neutral;
                Battery = BatteryStatus.Unknown;
                return true;
            }
        }

        if (report.Length >= 78 && report[0] == 0x11 && !PassesBluetoothCrc(report, 74)) return false;
        if (!ParseReport(report, Connection, ref state, out var battery, out bool reduced)) return false;

        if (battery is { } b) Battery = b;
        // Still in the reduced Bluetooth mode after a while: nudge the pad again.
        if (reduced && ++_reducedReports % 1000 == 0) RequestFullReports();
        return true;
    }

    /// <summary>
    /// For the wireless adapter's USB report 0x01: bit 2 of byte 31 is set while no controller is connected to
    /// it (Linux's hid-sony driver checks the same bit). A DS4 plugged in directly always has it clear.
    /// </summary>
    internal static bool AdapterHasController(ReadOnlySpan<byte> report) => (report[31] & 0x04) == 0;

    /// <summary>Pure report decoder (no CRC check) so it can be tested without hardware.</summary>
    internal static bool ParseReport(ReadOnlySpan<byte> report, ConnectionType connection, ref PadState state,
        out BatteryStatus? battery, out bool reduced)
    {
        battery = null;
        reduced = false;
        if (report.Length < 10) return false;

        switch (report[0])
        {
            case 0x01 when connection == ConnectionType.Usb && report.Length >= 64:
                ParseCommon(report[1..], ref state);
                battery = ParseBattery(report[1 + 29]);
                return true;

            case 0x01:
                // Reduced Bluetooth report: sticks, buttons and triggers only.
                ParseCommon(report[1..], ref state);
                reduced = true;
                return true;

            case 0x11 when report.Length >= 78:
                ParseCommon(report[3..], ref state);
                battery = ParseBattery(report[3 + 29]);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Shared DS4 input layout: LX, LY, RX, RY, 3 button bytes, L2, R2.</summary>
    internal static void ParseCommon(ReadOnlySpan<byte> d, ref PadState s)
    {
        s.LX = d[0];
        s.LY = d[1];
        s.RX = d[2];
        s.RY = d[3];

        byte b0 = d[4], b1 = d[5], b2 = d[6];
        var buttons = PadState.DecodeHat(b0 & 0x0F);
        if ((b0 & 0x10) != 0) buttons |= PadButtons.Square;
        if ((b0 & 0x20) != 0) buttons |= PadButtons.Cross;
        if ((b0 & 0x40) != 0) buttons |= PadButtons.Circle;
        if ((b0 & 0x80) != 0) buttons |= PadButtons.Triangle;
        if ((b1 & 0x01) != 0) buttons |= PadButtons.L1;
        if ((b1 & 0x02) != 0) buttons |= PadButtons.R1;
        if ((b1 & 0x10) != 0) buttons |= PadButtons.Share;
        if ((b1 & 0x20) != 0) buttons |= PadButtons.Options;
        if ((b1 & 0x40) != 0) buttons |= PadButtons.L3;
        if ((b1 & 0x80) != 0) buttons |= PadButtons.R3;
        if ((b2 & 0x01) != 0) buttons |= PadButtons.PS;
        if ((b2 & 0x02) != 0) buttons |= PadButtons.TouchClick;
        s.Buttons = buttons;

        s.L2 = d[7];
        s.R2 = d[8];
    }

    /// <summary>Status byte: low nibble = level (0..10, 11 = full when cabled), bit 4 = cable connected.</summary>
    internal static BatteryStatus ParseBattery(byte status)
    {
        int level = status & 0x0F;
        bool cable = (status & 0x10) != 0;
        if (!cable) return new BatteryStatus(Math.Min(level * 10 + 5, 100), false, false);
        return level switch
        {
            < 10 => new BatteryStatus(level * 10 + 5, true, false),
            10 => new BatteryStatus(100, true, false),
            11 => new BatteryStatus(100, false, true),
            _ => BatteryStatus.Unknown,
        };
    }

    public override bool SendOutput(in OutputState o)
    {
        byte[] report = BuildOutputReport(Connection, o);
        return Connection == ConnectionType.Bluetooth ? SendBluetooth(report) : SendUsb(report);
    }

    internal static byte[] BuildOutputReport(ConnectionType connection, in OutputState o)
    {
        if (connection == ConnectionType.Bluetooth)
        {
            var r = new byte[BtOutputLength];
            r[0] = 0x11;
            r[1] = 0xC0 | BtPollIntervalMs; // HID + CRC enabled, poll interval
            r[2] = 0x00;
            WriteCommon(r.AsSpan(3), o);
            Crc32.SignOutputReport(r, BtOutputLength - 4);
            return r;
        }
        else
        {
            var r = new byte[UsbOutputLength];
            r[0] = 0x05;
            WriteCommon(r.AsSpan(1), o);
            return r;
        }
    }

    internal static void WriteCommon(Span<byte> c, in OutputState o)
    {
        c[0] = 0x07;           // valid flags: motors | lightbar | lightbar blink
        c[3] = o.SmallMotor;   // right, high-frequency motor
        c[4] = o.LargeMotor;   // left, low-frequency motor
        c[5] = o.Red;
        c[6] = o.Green;
        c[7] = o.Blue;
        c[8] = 0;              // blink on  (0 = solid)
        c[9] = 0;              // blink off
    }
}
