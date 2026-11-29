using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Scp4Windows.Core;

public enum TouchpadClickAction
{
    Nothing,
    Back,
    Guide,
}

public enum UiStyle
{
    Modern,
    Classic,
}

/// <summary>Light or dark for the modern window.</summary>
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>Animated picture behind the modern window's pages. Saved by name, so the order doesn't matter.</summary>
public enum BackgroundStyle
{
    None,
    Waves,     // "Line waves": ribbons of fine lines with sparkles
    Silk,      // one wide glossy wave
    Aurora,    // glowing curtains
    Particles, // drifting lights
    Ps3Waves,  // see-through sheets that fold over and catch the light, with sparkles, like the PS3 menu
    PspWaves,  // one soft wave with a bright top edge, rising and falling, like the PSP menu
}

public static class BackgroundStyles
{
    /// <summary>The name shown in the settings and in preset summaries.</summary>
    public static string DisplayName(this BackgroundStyle style) => style switch
    {
        BackgroundStyle.None => "No background",
        BackgroundStyle.Waves => "Line waves",
        BackgroundStyle.Ps3Waves => "PS3 waves",
        BackgroundStyle.PspWaves => "PSP waves",
        _ => style.ToString(),
    };
}

/// <summary>Where the background's colour comes from.</summary>
public enum BackgroundTint
{
    Month,     // a different colour each month
    PlayerOne, // player 1's lightbar colour
    Accent,    // the Windows accent colour
    Custom,    // BackgroundColor
}

/// <summary>When the background moves.</summary>
public enum BackgroundMotion
{
    Always,      // also while you use other apps (it still stops whenever it's out of sight)
    WhileActive, // only while Scp4Windows is the active window
    Off,         // a still picture
}

/// <summary>User settings, stored as JSON in %AppData%\Scp4Windows\settings.json.</summary>
public sealed class AppSettings
{
    public static readonly string[] DefaultPlayerColors = ["#0050FF", "#FF1E1E", "#00D23C", "#FF2ABE"];
    public const string DefaultBackgroundColor = "#2E86DE";

    public int LeftStickDeadzone { get; set; } = 8;   // percent of stick travel
    public int RightStickDeadzone { get; set; } = 8;
    public int TriggerDeadzone { get; set; } = 0;     // percent of trigger travel
    public int RumbleStrength { get; set; } = 100;    // percent
    public int LightbarBrightness { get; set; } = 50; // percent
    public TouchpadClickAction TouchpadClick { get; set; } = TouchpadClickAction.Back;
    public bool HideControllers { get; set; } = true;
    public bool BluetoothDisconnectHotkey { get; set; } = true;
    public bool StartMinimized { get; set; }
    public UiStyle WindowStyle { get; set; } = UiStyle.Modern;
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public BackgroundStyle Background { get; set; } = BackgroundStyle.None;
    public BackgroundTint BackgroundTint { get; set; } = BackgroundTint.Month;
    public string BackgroundColor { get; set; } = DefaultBackgroundColor;
    /// <summary>
    /// How the background moves. Null until you choose: then it follows Windows' "Animation effects" setting
    /// (Settings > Accessibility > Visual effects), moving if that's on and holding still if it's off.
    /// </summary>
    public BackgroundMotion? BackgroundMotion { get; set; }

    // The two switches BackgroundMotion replaced. Only read from older settings files, never written.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AnimateBackground { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AnimateWhenInactive { get; set; }

    public string[] PlayerColors { get; set; } = (string[])DefaultPlayerColors.Clone();

    /// <summary>Saved combinations of the look and the controller settings.</summary>
    public List<CustomizationPreset> Presets { get; set; } = [];

    [JsonIgnore] public static string Directory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Scp4Windows");
    [JsonIgnore] private static string FilePath => Path.Combine(Directory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return FromJson(File.ReadAllText(FilePath));
        }
        catch (Exception ex)
        {
            Log.Error("Could not read settings, using defaults", ex);
        }
        return new AppSettings();
    }

    internal static AppSettings FromJson(string json)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        s.Normalize();
        return s;
    }

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Writes the settings file. Returns false (and logs why) if it couldn't, e.g. when the disk is full.</summary>
    public bool Save()
    {
        string tmp = FilePath + ".tmp";
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings", ex);
            try
            {
                File.Delete(tmp); // don't leave a half-written file behind
            }
            catch
            {
                // Nothing more to do.
            }
            return false;
        }
    }

    private void Normalize()
    {
        LeftStickDeadzone = Math.Clamp(LeftStickDeadzone, 0, 50);
        RightStickDeadzone = Math.Clamp(RightStickDeadzone, 0, 50);
        TriggerDeadzone = Math.Clamp(TriggerDeadzone, 0, 50);
        RumbleStrength = Math.Clamp(RumbleStrength, 0, 100);
        LightbarBrightness = Math.Clamp(LightbarBrightness, 0, 100);
        if (!Enum.IsDefined(TouchpadClick)) TouchpadClick = TouchpadClickAction.Back;
        if (!Enum.IsDefined(Theme)) Theme = ThemePreference.System;
        if (!Enum.IsDefined(Background)) Background = BackgroundStyle.None;
        if (!Enum.IsDefined(BackgroundTint)) BackgroundTint = BackgroundTint.Month;
        BackgroundColor = NormalizeHex(BackgroundColor, DefaultBackgroundColor);
        BackgroundMotion = NormalizeMotion(BackgroundMotion, AnimateBackground, AnimateWhenInactive);
        AnimateBackground = AnimateWhenInactive = null;
        PlayerColors = NormalizePlayerColors(PlayerColors);

        Presets ??= [];
        Presets.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Name));
        foreach (var p in Presets) p.Normalize();
    }

    /// <summary>"#RRGGBB" in capitals, or <paramref name="fallback"/> if <paramref name="hex"/> isn't a colour.</summary>
    public static string NormalizeHex(string? hex, string fallback)
    {
        string text = (hex ?? "").Trim().TrimStart('#');
        return text.Length == 6 && text.All(Uri.IsHexDigit) ? "#" + text.ToUpperInvariant() : fallback;
    }

    /// <summary>What the background actually does: your choice, or Windows' animation setting if you haven't made one.</summary>
    public BackgroundMotion EffectiveMotion(bool windowsAnimations) =>
        BackgroundMotion ?? (windowsAnimations ? Core.BackgroundMotion.Always : Core.BackgroundMotion.Off);

    /// <summary>
    /// Keeps a valid motion choice, or works one out from the switches older versions saved. Those were written
    /// even when left alone, so their defaults (both on) count as "not chosen".
    /// </summary>
    internal static BackgroundMotion? NormalizeMotion(BackgroundMotion? motion, bool? legacyAnimate, bool? legacyWhenInactive)
    {
        if (motion is { } m) return Enum.IsDefined(m) ? m : null;
        if (legacyAnimate == false) return Core.BackgroundMotion.Off;
        if (legacyWhenInactive == false) return Core.BackgroundMotion.WhileActive;
        return null;
    }

    internal static string[] NormalizePlayerColors(string[]? colors)
    {
        if (colors is not { Length: 4 }) return (string[])DefaultPlayerColors.Clone();
        return colors.Select((c, i) => NormalizeHex(c, DefaultPlayerColors[i])).ToArray();
    }

    public Color GetPlayerColor(int playerIndex)
    {
        string hex = PlayerColors[((playerIndex % 4) + 4) % 4];
        try
        {
            return ColorTranslator.FromHtml(hex);
        }
        catch
        {
            return Color.Blue;
        }
    }
}
