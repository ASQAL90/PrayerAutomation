using System.Text.RegularExpressions;

namespace PrayerAutomation.UI;

/// <summary>Pure color setting normalization shared by AppSettings and the WPF color logic.</summary>
internal static class WidgetColorSettingsLogic
{
    public const string ModeAuto = "auto";
    public const string ModeTheme = "theme";
    public const string ModeCustom = "custom";
    public const string BackgroundModeTheme = "theme";
    public const string BackgroundModeCustom = "custom";
    public const string BackgroundEffectAuto = "auto";
    public const string BackgroundEffectAcrylic = "acrylic";
    public const string BackgroundEffectPlain = "plain";
    public const string DefaultCustomColor = "#FFFFFF";

    private static readonly Regex HexPattern = new("^#?([0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Normalizes the text mode; unknown values fall back to auto contrast.</summary>
    public static string NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        ModeTheme => ModeTheme,
        ModeCustom => ModeCustom,
        _ => ModeAuto
    };

    /// <summary>Normalizes the background mode to follow theme or use a custom color.</summary>
    public static string NormalizeBackgroundMode(string? mode) =>
        string.Equals(mode?.Trim(), BackgroundModeCustom, StringComparison.OrdinalIgnoreCase)
            ? BackgroundModeCustom
            : BackgroundModeTheme;

    /// <summary>Normalizes the background effect; unknown values fall back to automatic Acrylic.</summary>
    public static string NormalizeBackgroundEffect(string? effect) => effect?.Trim().ToLowerInvariant() switch
    {
        BackgroundEffectAcrylic => BackgroundEffectAcrylic,
        BackgroundEffectPlain => BackgroundEffectPlain,
        _ => BackgroundEffectAuto
    };

    /// <summary>True when the effect asks for Acrylic blur rather than the plain translucent fallback.</summary>
    public static bool WantsAcrylic(string? effect) =>
        NormalizeBackgroundEffect(effect) != BackgroundEffectPlain;

    /// <summary>True when Acrylic is both requested and supported by the current Windows session.</summary>
    public static bool IsAcrylicActive(string? effect, bool acrylicSupported) =>
        WantsAcrylic(effect) && acrylicSupported;

    /// <summary>Normalizes RGB/RRGGBB hex input to uppercase #RRGGBB, or empty when invalid.</summary>
    public static string NormalizeHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        Match match = HexPattern.Match(value.Trim());
        if (!match.Success) return string.Empty;
        string hex = match.Groups[1].Value;
        if (hex.Length == 3)
            hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
        return "#" + hex.ToUpperInvariant();
    }
}
