using Scp4Windows.Hid;

namespace Scp4Windows.Controllers;

/// <summary>
/// DualShock 3 / SIXAXIS. Windows' built-in HID driver cannot start this controller, so it must be driven by
/// DsHidMini in "SXS" mode, which passes through the controller's native 49-byte report 0x01.
/// </summary>
public sealed class DualShock3Device : GamepadDevice
{
    public const ushort Pid = 0x0268;
    public const int NativeReportLength = 49;

    public override ControllerKind Kind => ControllerKind.DualShock3;
    public override string DisplayName => "DualShock 3";

    public DualShock3Device(HidDevice hid) : base(hid, DetectDs3Connection(hid))
    {
    }

    private static ConnectionType DetectDs3Connection(HidDevice hid)
    {
        // DS3 Bluetooth goes through the BthPS3 profile driver; its bus name shows up in the instance ID.
        string id = hid.Info.InstanceId;
        return id.Contains("BTHPS3", StringComparison.OrdinalIgnoreCase) ? ConnectionType.Bluetooth : ConnectionType.Usb;
    }

    public override bool TryParseInput(ReadOnlySpan<byte> report, ref PadState state)
    {
        if (report.Length < NativeReportLength || report[0] != 0x01) return false;
        Parse(report, ref state);
        Battery = ParseBattery(report[30]);
        return true;
    }

    internal static void Parse(ReadOnlySpan<byte> r, ref PadState s)
    {
        byte b2 = r[2], b3 = r[3], b4 = r[4];
        var buttons = PadButtons.None;
        if ((b2 & 0x01) != 0) buttons |= PadButtons.Share;   // Select
        if ((b2 & 0x02) != 0) buttons |= PadButtons.L3;
        if ((b2 & 0x04) != 0) buttons |= PadButtons.R3;
        if ((b2 & 0x08) != 0) buttons |= PadButtons.Options; // Start
        if ((b2 & 0x10) != 0) buttons |= PadButtons.DpadUp;
        if ((b2 & 0x20) != 0) buttons |= PadButtons.DpadRight;
        if ((b2 & 0x40) != 0) buttons |= PadButtons.DpadDown;
        if ((b2 & 0x80) != 0) buttons |= PadButtons.DpadLeft;
        // b3 bits 0/1 are the digital L2/R2; analog values below are used instead.
        if ((b3 & 0x04) != 0) buttons |= PadButtons.L1;
        if ((b3 & 0x08) != 0) buttons |= PadButtons.R1;
        if ((b3 & 0x10) != 0) buttons |= PadButtons.Triangle;
        if ((b3 & 0x20) != 0) buttons |= PadButtons.Circle;
        if ((b3 & 0x40) != 0) buttons |= PadButtons.Cross;
        if ((b3 & 0x80) != 0) buttons |= PadButtons.Square;
        if ((b4 & 0x01) != 0) buttons |= PadButtons.PS;
        s.Buttons = buttons;

        s.LX = r[6];
        s.LY = r[7];
        s.RX = r[8];
        s.RY = r[9];
        s.L2 = r[18];
        s.R2 = r[19];
    }

    /// <summary>0..5 = discharge level, 0xEE = charging, 0xEF = full.</summary>
    internal static BatteryStatus ParseBattery(byte value)
    {
        if (value >= 0xEE) return value == 0xEF ? new BatteryStatus(100, false, true) : new BatteryStatus(100, true, false);
        ReadOnlySpan<int> levels = [0, 1, 25, 50, 75, 100];
        return new BatteryStatus(levels[Math.Min((int)value, 5)], false, false);
    }

    public override bool SendOutput(in OutputState o)
    {
        Span<byte> r = stackalloc byte[NativeReportLength];
        r.Clear();
        r[0] = 0x01;
        // Rumble: [padding, right duration, right on/off, left duration, left force]
        r[1] = 0x00;
        r[2] = 0xFF;
        r[3] = o.SmallMotor > 0 ? (byte)1 : (byte)0; // the small motor is on/off only
        r[4] = 0xFF;
        r[5] = o.LargeMotor;
        // LED bitmap: bit 1 = LED 1 ... bit 4 = LED 4.
        r[10] = o.PlayerIndex is >= 0 and < 4 ? (byte)(0x02 << o.PlayerIndex) : (byte)0x02;
        for (int led = 0; led < 4; led++)
        {
            int offset = 11 + led * 5;
            r[offset + 0] = 0xFF; // time enabled
            r[offset + 1] = 0x27; // duty length
            r[offset + 2] = 0x10; // enabled
            r[offset + 3] = 0x00; // duty off
            r[offset + 4] = 0x32; // duty on
        }
        return SendUsb(r);
    }
}
