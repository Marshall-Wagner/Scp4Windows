using Scp4Windows.Controllers;
using Scp4Windows.Core;

namespace Scp4Windows.Emulation;

/// <summary>XInput (Xbox 360) button bits, as in XINPUT_GAMEPAD.wButtons.</summary>
[Flags]
public enum XButtons : ushort
{
    None = 0,
    DpadUp = 0x0001,
    DpadDown = 0x0002,
    DpadLeft = 0x0004,
    DpadRight = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LeftThumb = 0x0040,
    RightThumb = 0x0080,
    LeftShoulder = 0x0100,
    RightShoulder = 0x0200,
    Guide = 0x0400,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000,
}

public readonly record struct XInputReport(XButtons Buttons, byte LeftTrigger, byte RightTrigger,
    short LeftX, short LeftY, short RightX, short RightY);

/// <summary>Translates PlayStation pad state into an Xbox 360 report: Cross=A, Circle=B, Square=X, Triangle=Y, etc.</summary>
public static class XInputMapper
{
    public static XInputReport Map(in PadState s, AppSettings settings)
    {
        var b = XButtons.None;
        if (s.Has(PadButtons.Cross)) b |= XButtons.A;
        if (s.Has(PadButtons.Circle)) b |= XButtons.B;
        if (s.Has(PadButtons.Square)) b |= XButtons.X;
        if (s.Has(PadButtons.Triangle)) b |= XButtons.Y;
        if (s.Has(PadButtons.L1)) b |= XButtons.LeftShoulder;
        if (s.Has(PadButtons.R1)) b |= XButtons.RightShoulder;
        if (s.Has(PadButtons.L3)) b |= XButtons.LeftThumb;
        if (s.Has(PadButtons.R3)) b |= XButtons.RightThumb;
        if (s.Has(PadButtons.Share)) b |= XButtons.Back;
        if (s.Has(PadButtons.Options)) b |= XButtons.Start;
        if (s.Has(PadButtons.PS)) b |= XButtons.Guide;
        if (s.Has(PadButtons.DpadUp)) b |= XButtons.DpadUp;
        if (s.Has(PadButtons.DpadDown)) b |= XButtons.DpadDown;
        if (s.Has(PadButtons.DpadLeft)) b |= XButtons.DpadLeft;
        if (s.Has(PadButtons.DpadRight)) b |= XButtons.DpadRight;
        if (s.Has(PadButtons.TouchClick))
        {
            b |= settings.TouchpadClick switch
            {
                TouchpadClickAction.Back => XButtons.Back,
                TouchpadClickAction.Guide => XButtons.Guide,
                _ => XButtons.None,
            };
        }

        var (lx, ly) = MapStick(s.LX, s.LY, settings.LeftStickDeadzone);
        var (rx, ry) = MapStick(s.RX, s.RY, settings.RightStickDeadzone);

        return new XInputReport(b,
            MapTrigger(s.L2, settings.TriggerDeadzone),
            MapTrigger(s.R2, settings.TriggerDeadzone),
            lx, ly, rx, ry);
    }

    /// <summary>
    /// Maps a 0..255 stick (Y down) to XInput's -32768..32767 (Y up), with a radial deadzone that rescales
    /// the remaining travel so small movements just outside the deadzone still start near zero.
    /// </summary>
    internal static (short X, short Y) MapStick(byte rawX, byte rawY, int deadzonePercent)
    {
        if (deadzonePercent <= 0)
            return (AxisFromByte(rawX), AxisFromByte((byte)(255 - rawY)));

        double x = (rawX - 127.5) / 127.5;
        double y = (127.5 - rawY) / 127.5;
        double magnitude = Math.Sqrt(x * x + y * y);
        double deadzone = deadzonePercent / 100.0;
        if (magnitude <= deadzone) return (0, 0);

        double scaled = Math.Min(1.0, (magnitude - deadzone) / (1.0 - deadzone));
        double nx = x / magnitude * scaled;
        double ny = y / magnitude * scaled;
        return (ToShort(nx), ToShort(ny));
    }

    /// <summary>0 maps to -32768, 128 to 128 and 255 to 32767 (an exact linear map, no rounding gaps).</summary>
    internal static short AxisFromByte(byte v) => (short)(v * 257 - 32768);

    private static short ToShort(double v) => (short)Math.Clamp(Math.Round(v * 32767.0), -32768, 32767);

    internal static byte MapTrigger(byte raw, int deadzonePercent)
    {
        if (deadzonePercent <= 0) return raw;
        int dz = deadzonePercent * 255 / 100;
        if (raw <= dz) return 0;
        return (byte)Math.Clamp((raw - dz) * 255 / (255 - dz), 0, 255);
    }
}
