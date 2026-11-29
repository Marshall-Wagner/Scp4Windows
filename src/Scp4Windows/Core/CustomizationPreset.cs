using System.Text.Json.Serialization;

namespace Scp4Windows.Core;

/// <summary>
/// A named snapshot of everything you can customise: the look (colour mode and background) and how the controller
/// feels (deadzones, rumble, lights, touchpad). Windows integration (start with Windows, HidHide, ...) and the window
/// style are left out on purpose: switching a preset shouldn't change system settings or restart Scp4Windows.
/// </summary>
public sealed class CustomizationPreset
{
    public const int MaxNameLength = 40;

    public string Name { get; set; } = "";

    // Look
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public BackgroundStyle Background { get; set; } = BackgroundStyle.None;
    public BackgroundTint BackgroundTint { get; set; } = BackgroundTint.Month;
    public string BackgroundColor { get; set; } = AppSettings.DefaultBackgroundColor;
    public BackgroundMotion? BackgroundMotion { get; set; } // null: follow Windows' animation setting

    /// <summary>The on/off switch older versions saved instead of <see cref="BackgroundMotion"/>; read, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AnimateBackground { get; set; }

    // Controller
    public int LeftStickDeadzone { get; set; } = 8;
    public int RightStickDeadzone { get; set; } = 8;
    public int TriggerDeadzone { get; set; }
    public int RumbleStrength { get; set; } = 100;
    public int LightbarBrightness { get; set; } = 50;
    public TouchpadClickAction TouchpadClick { get; set; } = TouchpadClickAction.Back;
    public string[] PlayerColors { get; set; } = (string[])AppSettings.DefaultPlayerColors.Clone();

    /// <summary>Trims and shortens a name typed by the user; empty if nothing usable is left.</summary>
    public static string CleanName(string? name)
    {
        string text = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > MaxNameLength ? text[..MaxNameLength].TrimEnd() : text;
    }

    public static CustomizationPreset Capture(string name, AppSettings s) => new()
    {
        Name = CleanName(name),
        Theme = s.Theme,
        Background = s.Background,
        BackgroundTint = s.BackgroundTint,
        BackgroundColor = s.BackgroundColor,
        BackgroundMotion = s.BackgroundMotion,
        LeftStickDeadzone = s.LeftStickDeadzone,
        RightStickDeadzone = s.RightStickDeadzone,
        TriggerDeadzone = s.TriggerDeadzone,
        RumbleStrength = s.RumbleStrength,
        LightbarBrightness = s.LightbarBrightness,
        TouchpadClick = s.TouchpadClick,
        PlayerColors = (string[])s.PlayerColors.Clone(),
    };

    public void ApplyTo(AppSettings s)
    {
        s.Theme = Theme;
        s.Background = Background;
        s.BackgroundTint = BackgroundTint;
        s.BackgroundColor = BackgroundColor;
        s.BackgroundMotion = BackgroundMotion;
        s.LeftStickDeadzone = LeftStickDeadzone;
        s.RightStickDeadzone = RightStickDeadzone;
        s.TriggerDeadzone = TriggerDeadzone;
        s.RumbleStrength = RumbleStrength;
        s.LightbarBrightness = LightbarBrightness;
        s.TouchpadClick = TouchpadClick;
        s.PlayerColors = (string[])PlayerColors.Clone(); // a new array: the output threads read the old one
    }

    /// <summary>True when the current settings are exactly this preset (shown as "In use").</summary>
    public bool Matches(AppSettings s) =>
        s.Theme == Theme &&
        s.Background == Background &&
        // Colour choices only matter when there's a background to colour.
        (Background == BackgroundStyle.None || (s.BackgroundTint == BackgroundTint && s.BackgroundMotion == BackgroundMotion &&
                                                (BackgroundTint != BackgroundTint.Custom ||
                                                 string.Equals(s.BackgroundColor, BackgroundColor, StringComparison.OrdinalIgnoreCase)))) &&
        s.LeftStickDeadzone == LeftStickDeadzone &&
        s.RightStickDeadzone == RightStickDeadzone &&
        s.TriggerDeadzone == TriggerDeadzone &&
        s.RumbleStrength == RumbleStrength &&
        s.LightbarBrightness == LightbarBrightness &&
        s.TouchpadClick == TouchpadClick &&
        s.PlayerColors.SequenceEqual(PlayerColors, StringComparer.OrdinalIgnoreCase);

    /// <summary>One line describing the preset, e.g. "Dark, PS3 waves (colour of the month), deadzones 8/8/0%, ...".</summary>
    public string Summary()
    {
        string theme = Theme switch
        {
            ThemePreference.Light => "Light",
            ThemePreference.Dark => "Dark",
            _ => "Windows colour mode",
        };
        string background = Background == BackgroundStyle.None
            ? "no background"
            : $"{Background.DisplayName()} (" + BackgroundTint switch
            {
                BackgroundTint.PlayerOne => "player 1 colour",
                BackgroundTint.Accent => "accent colour",
                BackgroundTint.Custom => BackgroundColor,
                _ => "colour of the month",
            } + BackgroundMotion switch
            {
                Core.BackgroundMotion.Off => ", still",
                Core.BackgroundMotion.WhileActive => ", moves only in front",
                _ => "",
            } + ")";
        return $"{theme}, {background}, deadzones {LeftStickDeadzone}/{RightStickDeadzone}/{TriggerDeadzone}%, " +
               $"rumble {RumbleStrength}%, lightbar {LightbarBrightness}%";
    }

    internal void Normalize()
    {
        Name = CleanName(Name);
        if (!Enum.IsDefined(Theme)) Theme = ThemePreference.System;
        if (!Enum.IsDefined(Background)) Background = BackgroundStyle.None;
        if (!Enum.IsDefined(BackgroundTint)) BackgroundTint = BackgroundTint.Month;
        if (!Enum.IsDefined(TouchpadClick)) TouchpadClick = TouchpadClickAction.Back;
        BackgroundColor = AppSettings.NormalizeHex(BackgroundColor, AppSettings.DefaultBackgroundColor);
        BackgroundMotion = AppSettings.NormalizeMotion(BackgroundMotion, AnimateBackground, null);
        AnimateBackground = null;
        LeftStickDeadzone = Math.Clamp(LeftStickDeadzone, 0, 50);
        RightStickDeadzone = Math.Clamp(RightStickDeadzone, 0, 50);
        TriggerDeadzone = Math.Clamp(TriggerDeadzone, 0, 50);
        RumbleStrength = Math.Clamp(RumbleStrength, 0, 100);
        LightbarBrightness = Math.Clamp(LightbarBrightness, 0, 100);
        PlayerColors = AppSettings.NormalizePlayerColors(PlayerColors);
    }
}
