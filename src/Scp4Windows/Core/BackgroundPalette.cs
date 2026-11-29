namespace Scp4Windows.Core;

/// <summary>Colours for the modern window's background.</summary>
public static class BackgroundPalette
{
    /// <summary>One colour per month, January first: cool in winter, fresh in spring, bright in summer, warm in autumn.</summary>
    private static readonly string[] Months =
    [
        "#6F86A8", // January: frost
        "#C9A227", // February: gold
        "#7DAF3B", // March: new leaves
        "#D46A9A", // April: blossom
        "#2FA866", // May: green
        "#9B59B6", // June: lilac
        "#1FA2A6", // July: lagoon
        "#2E86DE", // August: summer sky
        "#7B4FC9", // September: violet
        "#D2691E", // October: amber
        "#A0522D", // November: chestnut
        "#C0392B", // December: red
    ];

    public static string ForMonth(int month) => Months[(((month - 1) % 12) + 12) % 12];

    /// <summary>The "#RRGGBB" colour <paramref name="settings"/> asks for, except the Windows accent (the UI knows that one).</summary>
    public static string Resolve(AppSettings settings, DateTime now, string accent) => settings.BackgroundTint switch
    {
        BackgroundTint.PlayerOne => settings.PlayerColors[0],
        BackgroundTint.Accent => accent,
        BackgroundTint.Custom => settings.BackgroundColor,
        _ => ForMonth(now.Month),
    };
}
