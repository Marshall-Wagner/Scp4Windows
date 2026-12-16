using Scp4Windows.Core;
using Scp4Windows.Hid;

namespace Scp4Windows.Controllers;

/// <summary>
/// DualSense and DualSense Edge.
/// USB input: report 0x01 (64 bytes), data at byte 1. Bluetooth input: report 0x31 (78 bytes), data at byte 2, CRC at 74.
/// Over Bluetooth the pad sends a DS4-like "simple" report 0x01 until the calibration feature report is read.
/// </summary>
public sealed class DualSenseDevice : GamepadDevice
{
    public const ushort PidDualSense = 0x0CE6;
    public const ushort PidDualSenseEdge = 0x0DF2;

    private const int BtOutputLength = 78;
    private const int UsbOutputLength = 63;

    // Output "common" block offsets (relative to the start of the block).
    private const int OValidFlag0 = 0, OValidFlag1 = 1, OMotorRight = 2, OMotorLeft = 3;
    private const int OValidFlag2 = 38, OLightbarSetup = 41, OPlayerLeds = 43, ORed = 44, OGreen = 45, OBlue = 46;

    private const byte Flag0CompatibleVibration = 0x01;
    private const byte Flag0HapticsSelect = 0x02;
    private const byte Flag1LightbarEnable = 0x04;
    private const byte Flag1PlayerLedsEnable = 0x10;
    private const byte Flag2LightbarSetupEnable = 0x02;
    private const byte Flag2CompatibleVibration2 = 0x04;
    private const byte LightbarSetupLightOut = 0x02;

    // Same player-LED patterns the PS5 uses: 1 = center, 2 = inner pair, 3 = center + outer, 4 = four.
    private static readonly byte[] PlayerLedPatterns = [0x04, 0x0A, 0x15, 0x1B, 0x1F];

    private bool _useVibrationV2;
    private bool _ledsReset;
    private byte _btSequence;
    private int _simpleReports;

    public override ControllerKind Kind =>
        Hid.Info.ProductId == PidDualSenseEdge ? ControllerKind.DualSenseEdge : ControllerKind.DualSense;

    public override string DisplayName => Kind == ControllerKind.DualSenseEdge ? "DualSense Edge" : "DualSense";

    public DualSenseDevice(HidDevice hid) : base(hid, DetectConnection(hid))
    {
    }

    public override void Initialize()
    {
        // Calibration read also switches Bluetooth to full 0x31 reports.
        if (Hid.GetFeature(0x05, 41) is null)
            Log.Warn($"{DisplayName}: could not read calibration report.");

        // Newer firmware has a rumble mode that feels like classic rumble; the Edge always supports it.
        if (Kind == ControllerKind.DualSenseEdge)
        {
            _useVibrationV2 = true;
        }
        else if (Hid.GetFeature(0x20, 64) is { Length: >= 46 } fw)
        {
            int updateVersion = fw[44] | (fw[45] << 8);
            _useVibrationV2 = updateVersion >= 0x0215;
            Log.Info($"{DisplayName}: firmware update version {updateVersion >> 8}.{updateVersion & 0xFF:D2}, " +
                     $"{(_useVibrationV2 ? "modern" : "legacy")} rumble mode.");
        }
    }

    public override bool TryParseInput(ReadOnlySpan<byte> report, ref PadState state)
    {
        if (report.Length >= 78 && report[0] == 0x31 && !PassesBluetoothCrc(report, 74)) return false;
        if (!ParseReport(report, Connection, ref state, out var battery, out bool simple)) return false;

        if (battery is { } b) Battery = b;
        // Still in the simple Bluetooth mode after a while: ask for calibration again.
        if (simple && ++_simpleReports % 1000 == 0) Hid.GetFeature(0x05, 41);
        return true;
    }

    /// <summary>Pure report decoder (no CRC check) so it can be tested without hardware.</summary>
    internal static bool ParseReport(ReadOnlySpan<byte> report, ConnectionType connection, ref PadState state,
        out BatteryStatus? battery, out bool simple)
    {
        battery = null;
        simple = false;
        if (report.Length < 10) return false;

        switch (report[0])
        {
            case 0x01 when connection == ConnectionType.Usb && report.Length >= 64:
                ParseFull(report[1..], ref state);
                battery = ParseBattery(report[1 + 52]);
                return true;

            case 0x01:
                // Simple Bluetooth report uses the DualShock 4 layout.
                DualShock4Device.ParseCommon(report[1..], ref state);
                simple = true;
                return true;

            case 0x31 when report.Length >= 78:
                ParseFull(report[2..], ref state);
                battery = ParseBattery(report[2 + 52]);
                return true;

            default:
                return false;
        }
    }

    internal static void ParseFull(ReadOnlySpan<byte> d, ref PadState s)
    {
        s.LX = d[0];
        s.LY = d[1];
        s.RX = d[2];
        s.RY = d[3];
        s.L2 = d[4];
        s.R2 = d[5];
        // d[6] is a sequence counter.
        byte b0 = d[7], b1 = d[8], b2 = d[9];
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
        if ((b2 & 0x04) != 0) buttons |= PadButtons.Mute;
        s.Buttons = buttons;
    }

    /// <summary>Status byte: low nibble = level 0..10, high nibble = 0 discharging, 1 charging, 2 full.</summary>
    internal static BatteryStatus ParseBattery(byte status)
    {
        int level = status & 0x0F;
        int charging = status >> 4;
        return charging switch
        {
            0x0 => new BatteryStatus(Math.Min(level * 10 + 5, 100), false, false),
            0x1 => new BatteryStatus(Math.Min(level * 10 + 5, 100), true, false),
            0x2 => new BatteryStatus(100, false, true),
            _ => BatteryStatus.Unknown,
        };
    }

    public override bool SendOutput(in OutputState o)
    {
        if (!_ledsReset)
        {
            // Fade out the power-on light animation first, otherwise the pad ignores our lightbar color. Only
            // count it as done once it went through: if it failed, report failure so the caller tries again.
            bool reset = Send(c =>
            {
                c[OValidFlag2] = Flag2LightbarSetupEnable;
                c[OLightbarSetup] = LightbarSetupLightOut;
            });
            if (!reset) return false;
            _ledsReset = true;
        }

        var output = o;
        bool v2 = _useVibrationV2;
        return Send(c => BuildCommon(c, output, v2));
    }

    internal static void BuildCommon(Span<byte> c, in OutputState o, bool vibrationV2)
    {
        c[OValidFlag0] = Flag0HapticsSelect;
        if (vibrationV2) c[OValidFlag2] |= Flag2CompatibleVibration2;
        else c[OValidFlag0] |= Flag0CompatibleVibration;
        c[OMotorRight] = o.SmallMotor;
        c[OMotorLeft] = o.LargeMotor;

        c[OValidFlag1] = Flag1LightbarEnable | Flag1PlayerLedsEnable;
        c[OPlayerLeds] = o.PlayerIndex is >= 0 and < 5 ? PlayerLedPatterns[o.PlayerIndex] : (byte)0;
        c[ORed] = o.Red;
        c[OGreen] = o.Green;
        c[OBlue] = o.Blue;
    }

    private delegate void CommonWriter(Span<byte> common);

    private bool Send(CommonWriter write)
    {
        Span<byte> common = stackalloc byte[CommonLength];
        common.Clear();
        write(common);
        byte[] report = Frame(Connection, _btSequence, common);
        _btSequence = (byte)((_btSequence + 1) & 0x0F);
        return Connection == ConnectionType.Bluetooth ? SendBluetooth(report) : SendUsb(report);
    }

    internal const int CommonLength = 47;

    /// <summary>Wraps the common block in a USB (0x02) or Bluetooth (0x31, sequenced, CRC-signed) report.</summary>
    internal static byte[] Frame(ConnectionType connection, byte sequence, ReadOnlySpan<byte> common)
    {
        if (connection == ConnectionType.Bluetooth)
        {
            var r = new byte[BtOutputLength];
            r[0] = 0x31;
            r[1] = (byte)((sequence & 0x0F) << 4);
            r[2] = 0x10; // output tag
            common.CopyTo(r.AsSpan(3));
            Crc32.SignOutputReport(r, BtOutputLength - 4);
            return r;
        }
        else
        {
            var r = new byte[UsbOutputLength];
            r[0] = 0x02;
            common.CopyTo(r.AsSpan(1));
            return r;
        }
    }
}
