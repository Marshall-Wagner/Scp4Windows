using Scp4Windows.Core;

namespace Scp4Windows.Tests;

public class PresetTests
{
    private static AppSettings Customized() => new()
    {
        Theme = ThemePreference.Dark,
        Background = BackgroundStyle.Waves,
        BackgroundTint = BackgroundTint.Custom,
        BackgroundColor = "#123456",
        BackgroundMotion = BackgroundMotion.Off,
        LeftStickDeadzone = 12,
        RightStickDeadzone = 5,
        TriggerDeadzone = 3,
        RumbleStrength = 70,
        LightbarBrightness = 20,
        TouchpadClick = TouchpadClickAction.Guide,
        PlayerColors = ["#111111", "#222222", "#333333", "#444444"],
    };

    [Fact]
    public void CaptureThenApplyRestoresEverything()
    {
        var preset = CustomizationPreset.Capture("Night", Customized());
        var target = new AppSettings();
        Assert.False(preset.Matches(target));

        preset.ApplyTo(target);

        Assert.True(preset.Matches(target));
        Assert.Equal(ThemePreference.Dark, target.Theme);
        Assert.Equal(BackgroundStyle.Waves, target.Background);
        Assert.Equal("#123456", target.BackgroundColor);
        Assert.Equal(12, target.LeftStickDeadzone);
        Assert.Equal(TouchpadClickAction.Guide, target.TouchpadClick);
        Assert.Equal("#333333", target.PlayerColors[2]);
    }

    [Fact]
    public void PresetLeavesWindowsSettingsAlone()
    {
        var target = new AppSettings { HideControllers = false, StartMinimized = true, WindowStyle = UiStyle.Classic };
        CustomizationPreset.Capture("Night", Customized()).ApplyTo(target);

        Assert.False(target.HideControllers);
        Assert.True(target.StartMinimized);
        Assert.Equal(UiStyle.Classic, target.WindowStyle);
    }

    [Fact]
    public void PresetKeepsItsOwnCopyOfThePlayerColors()
    {
        var source = Customized();
        var preset = CustomizationPreset.Capture("Night", source);
        source.PlayerColors[0] = "#FFFFFF";

        var target = new AppSettings();
        preset.ApplyTo(target);
        target.PlayerColors[1] = "#FFFFFF";

        Assert.Equal("#111111", preset.PlayerColors[0]);
        Assert.Equal("#222222", preset.PlayerColors[1]);
    }

    [Fact]
    public void AnyChangeMeansNotInUse()
    {
        var settings = Customized();
        var preset = CustomizationPreset.Capture("Night", settings);
        settings.RumbleStrength = 71;
        Assert.False(preset.Matches(settings));

        settings.RumbleStrength = 70;
        settings.PlayerColors[3] = "#444445";
        Assert.False(preset.Matches(settings));
    }

    [Fact]
    public void BackgroundColorDoesNotMatterWithoutABackground()
    {
        var settings = new AppSettings { Background = BackgroundStyle.None };
        var preset = CustomizationPreset.Capture("Plain", settings);
        settings.BackgroundTint = BackgroundTint.Custom;
        settings.BackgroundColor = "#ABCDEF";
        settings.BackgroundMotion = BackgroundMotion.Off;
        Assert.True(preset.Matches(settings));
    }

    [Theory]
    [InlineData("#00ff00", "#00FF00")]
    [InlineData("00FF00", "#00FF00")]
    [InlineData("  #2e86de ", "#2E86DE")]
    [InlineData("# 1234A", "")]  // a space is not a hex digit, even though a number parser would skip it
    [InlineData("#00FF0", "")]   // too short
    [InlineData("#00FF00F", "")] // too long
    [InlineData("#GG0000", "")]
    [InlineData("", "")]
    public void ColorsMustBeSixHexDigits(string typed, string expected)
    {
        Assert.Equal(expected, AppSettings.NormalizeHex(typed, fallback: ""));
    }

    [Theory]
    [InlineData("  Night   gaming ", "Night gaming")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    [InlineData("A name that is much longer than forty characters in total", "A name that is much longer than forty ch")]
    public void NamesAreCleanedUp(string? typed, string expected)
    {
        Assert.Equal(expected, CustomizationPreset.CleanName(typed));
    }

    [Fact]
    public void SettingsWithPresetsSurviveSavingAndLoading()
    {
        var settings = Customized();
        settings.Presets.Add(CustomizationPreset.Capture("Night", settings));
        settings.Presets.Add(CustomizationPreset.Capture("Day", new AppSettings()));

        var loaded = AppSettings.FromJson(settings.ToJson());

        Assert.Equal(BackgroundStyle.Waves, loaded.Background);
        Assert.Equal(BackgroundTint.Custom, loaded.BackgroundTint);
        Assert.Equal(BackgroundMotion.Off, loaded.BackgroundMotion);
        Assert.Equal(["Night", "Day"], loaded.Presets.Select(p => p.Name));
        Assert.True(loaded.Presets[0].Matches(loaded));
        Assert.Equal(TouchpadClickAction.Guide, loaded.Presets[0].TouchpadClick);
    }

    [Fact]
    public void OlderSettingsFilesGetTheNewDefaults()
    {
        var loaded = AppSettings.FromJson("""{ "LeftStickDeadzone": 10, "Theme": "Dark" }""");

        Assert.Equal(10, loaded.LeftStickDeadzone);
        Assert.Equal(BackgroundStyle.None, loaded.Background);
        Assert.Equal(BackgroundTint.Month, loaded.BackgroundTint);
        Assert.Null(loaded.BackgroundMotion); // not chosen: follows Windows
        Assert.Empty(loaded.Presets);
    }

    [Theory]
    [InlineData(null, true, BackgroundMotion.Always)]
    [InlineData(null, false, BackgroundMotion.Off)]
    [InlineData(BackgroundMotion.WhileActive, false, BackgroundMotion.WhileActive)]
    [InlineData(BackgroundMotion.Always, false, BackgroundMotion.Always)]
    public void MotionFollowsWindowsUntilChosen(BackgroundMotion? chosen, bool windowsAnimations, BackgroundMotion expected)
    {
        var settings = new AppSettings { BackgroundMotion = chosen };
        Assert.Equal(expected, settings.EffectiveMotion(windowsAnimations));
    }

    [Theory]
    [InlineData("""{ "AnimateBackground": false, "AnimateWhenInactive": true }""", BackgroundMotion.Off)]
    [InlineData("""{ "AnimateBackground": true, "AnimateWhenInactive": false }""", BackgroundMotion.WhileActive)]
    [InlineData("""{ "AnimateBackground": true, "AnimateWhenInactive": true }""", null)]
    [InlineData("""{ "BackgroundMotion": "WhileActive" }""", BackgroundMotion.WhileActive)]
    public void OldMotionSwitchesAreConverted(string json, BackgroundMotion? expected)
    {
        var loaded = AppSettings.FromJson(json);

        Assert.Equal(expected, loaded.BackgroundMotion);
        string saved = loaded.ToJson();
        Assert.DoesNotContain("AnimateBackground", saved); // the old switches aren't written back
        Assert.DoesNotContain("AnimateWhenInactive", saved);
    }

    [Fact]
    public void OldPresetMotionSwitchIsConverted()
    {
        var loaded = AppSettings.FromJson("""
            { "Presets": [ { "Name": "Still", "AnimateBackground": false }, { "Name": "Moving", "AnimateBackground": true } ] }
            """);

        Assert.Equal(BackgroundMotion.Off, loaded.Presets[0].BackgroundMotion);
        Assert.Null(loaded.Presets[1].BackgroundMotion);
        Assert.DoesNotContain("AnimateBackground", loaded.ToJson());
    }

    [Fact]
    public void DamagedPresetsAreRepairedOrDropped()
    {
        var loaded = AppSettings.FromJson("""
            {
              "BackgroundColor": "blue",
              "Presets": [
                { "Name": "  Broken  ", "LeftStickDeadzone": 400, "RumbleStrength": -5,
                  "BackgroundColor": "nope", "PlayerColors": ["#010203"] },
                { "Name": "   " },
                null
              ]
            }
            """);

        Assert.Equal(AppSettings.DefaultBackgroundColor, loaded.BackgroundColor);
        var p = Assert.Single(loaded.Presets);
        Assert.Equal("Broken", p.Name);
        Assert.Equal(50, p.LeftStickDeadzone);
        Assert.Equal(0, p.RumbleStrength);
        Assert.Equal(AppSettings.DefaultBackgroundColor, p.BackgroundColor);
        Assert.Equal(AppSettings.DefaultPlayerColors, p.PlayerColors);
    }

    [Fact]
    public void SummaryDescribesThePreset()
    {
        string summary = CustomizationPreset.Capture("Night", Customized()).Summary();
        Assert.Equal("Dark, Line waves (#123456, still), deadzones 12/5/3%, rumble 70%, lightbar 20%", summary);
    }

    [Fact]
    public void EveryBackgroundHasItsOwnName()
    {
        var names = Enum.GetValues<BackgroundStyle>().Select(s => s.DisplayName()).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal("PS3 waves", BackgroundStyle.Ps3Waves.DisplayName());
        Assert.Equal("PSP waves", BackgroundStyle.PspWaves.DisplayName());
    }

    [Theory]
    [InlineData(BackgroundStyle.Ps3Waves)]
    [InlineData(BackgroundStyle.PspWaves)]
    public void ConsoleWavesAreSavedByName(BackgroundStyle style)
    {
        var settings = new AppSettings { Background = style };
        settings.Presets.Add(CustomizationPreset.Capture("Console", settings));

        string json = settings.ToJson();
        var loaded = AppSettings.FromJson(json);

        Assert.Contains($"\"{style}\"", json); // by name, so adding styles later never changes what a file means
        Assert.Equal(style, loaded.Background);
        Assert.Equal(style, loaded.Presets[0].Background);
    }

    [Fact]
    public void EveryMonthHasItsOwnColor()
    {
        var colors = Enumerable.Range(1, 12).Select(BackgroundPalette.ForMonth).ToList();
        Assert.Equal(12, colors.Distinct().Count());
        Assert.Equal(BackgroundPalette.ForMonth(1), BackgroundPalette.ForMonth(13));

        var settings = new AppSettings { BackgroundTint = BackgroundTint.Month };
        Assert.Equal(BackgroundPalette.ForMonth(11), BackgroundPalette.Resolve(settings, new DateTime(2026, 11, 27), "#0078D4"));
        settings.BackgroundTint = BackgroundTint.Accent;
        Assert.Equal("#0078D4", BackgroundPalette.Resolve(settings, DateTime.Now, "#0078D4"));
        settings.BackgroundTint = BackgroundTint.PlayerOne;
        Assert.Equal(settings.PlayerColors[0], BackgroundPalette.Resolve(settings, DateTime.Now, "#0078D4"));
    }
}
