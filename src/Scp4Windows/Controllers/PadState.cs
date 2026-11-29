namespace Scp4Windows.Controllers;

[Flags]
public enum PadButtons : uint
{
    None = 0,
    Cross = 1 << 0,
    Circle = 1 << 1,
    Square = 1 << 2,
    Triangle = 1 << 3,
    L1 = 1 << 4,
    R1 = 1 << 5,
    L3 = 1 << 6,
    R3 = 1 << 7,
    Share = 1 << 8,      // "Create" on DualSense, "Select" on DualShock 3
    Options = 1 << 9,    // "Start" on DualShock 3
    PS = 1 << 10,
    TouchClick = 1 << 11,
    Mute = 1 << 12,
    DpadUp = 1 << 13,
    DpadDown = 1 << 14,
    DpadLeft = 1 << 15,
    DpadRight = 1 << 16,
}

/// <summary>
/// Controller-independent snapshot of the physical pad.
/// Sticks are 0..255 with 128 at rest; Y follows the PlayStation convention (0 = up).
/// </summary>
public struct PadState
{
    public PadButtons Buttons;
    public byte LX, LY, RX, RY;
    public byte L2, R2;

    public static PadState Neutral => new() { LX = 128, LY = 128, RX = 128, RY = 128 };

    public readonly bool Has(PadButtons b) => (Buttons & b) == b;

    /// <summary>Decodes the 4-bit hat switch used by DS4/DualSense (0 = up, clockwise, 8+ = released).</summary>
    public static PadButtons DecodeHat(int hat) => hat switch
    {
        0 => PadButtons.DpadUp,
        1 => PadButtons.DpadUp | PadButtons.DpadRight,
        2 => PadButtons.DpadRight,
        3 => PadButtons.DpadDown | PadButtons.DpadRight,
        4 => PadButtons.DpadDown,
        5 => PadButtons.DpadDown | PadButtons.DpadLeft,
        6 => PadButtons.DpadLeft,
        7 => PadButtons.DpadUp | PadButtons.DpadLeft,
        _ => PadButtons.None,
    };
}

/// <summary>Battery as reported by the controller. Percent is null when unknown.</summary>
public readonly record struct BatteryStatus(int? Percent, bool Charging, bool Full)
{
    public static readonly BatteryStatus Unknown = new(null, false, false);

    public override string ToString() => Percent is null
        ? "unknown"
        : Full ? "Full" : Charging ? $"{Percent}% (charging)" : $"{Percent}%";
}

/// <summary>What we want the controller's motors and lights to do.</summary>
public readonly record struct OutputState(byte LargeMotor, byte SmallMotor, byte Red, byte Green, byte Blue, int PlayerIndex);
