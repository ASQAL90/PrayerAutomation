using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Resolved primary, secondary, and accent text colors for one widget.</summary>
internal readonly record struct WidgetTextColors(Color Primary, Color Secondary, Color Accent);

/// <summary>Pure color rules for widget text modes, contrast selection, and backdrop composition.</summary>
internal static class WidgetTextColorLogic
{
    public const string ModeAuto = WidgetColorSettingsLogic.ModeAuto;
    public const string ModeTheme = WidgetColorSettingsLogic.ModeTheme;
    public const string ModeCustom = WidgetColorSettingsLogic.ModeCustom;
    public const string BackgroundModeTheme = WidgetColorSettingsLogic.BackgroundModeTheme;
    public const string BackgroundModeCustom = WidgetColorSettingsLogic.BackgroundModeCustom;
    public const string BackgroundEffectAuto = WidgetColorSettingsLogic.BackgroundEffectAuto;
    public const string BackgroundEffectAcrylic = WidgetColorSettingsLogic.BackgroundEffectAcrylic;
    public const string BackgroundEffectPlain = WidgetColorSettingsLogic.BackgroundEffectPlain;
    public const string DefaultCustomColor = WidgetColorSettingsLogic.DefaultCustomColor;

    /// <summary>Near-black text used when the effective background is light.</summary>
    public static readonly Color AutoDark = Color.FromRgb(0x11, 0x18, 0x27);
    /// <summary>Near-white text used when the effective background is dark.</summary>
    public static readonly Color AutoLight = Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary>Normalizes the text mode; unknown values fall back to auto contrast.</summary>
    public static string NormalizeMode(string? mode) => WidgetColorSettingsLogic.NormalizeMode(mode);

    /// <summary>Normalizes the background mode to follow theme or use a custom color.</summary>
    public static string NormalizeBackgroundMode(string? mode) => WidgetColorSettingsLogic.NormalizeBackgroundMode(mode);

    /// <summary>Normalizes the widget background effect.</summary>
    public static string NormalizeBackgroundEffect(string? effect) => WidgetColorSettingsLogic.NormalizeBackgroundEffect(effect);

    /// <summary>True when the selected effect asks for Acrylic blur.</summary>
    public static bool WantsAcrylic(string? effect) => WidgetColorSettingsLogic.WantsAcrylic(effect);

    /// <summary>True when Acrylic is requested and supported in this session.</summary>
    public static bool IsAcrylicActive(string? effect, bool acrylicSupported) =>
        WidgetColorSettingsLogic.IsAcrylicActive(effect, acrylicSupported);

    /// <summary>Resolves the widget background tint from the mode, custom color, and theme color.</summary>
    public static Color ResolveBackgroundColor(string? mode, string? customColor, string? themeColor)
    {
        if (NormalizeBackgroundMode(mode) == BackgroundModeCustom && TryParseColor(customColor, out Color custom))
            return custom;
        return FromHex(themeColor);
    }

    /// <summary>Normalizes RGB/RRGGBB hex input to uppercase #RRGGBB, or empty when invalid.</summary>
    public static string NormalizeHexColor(string? value) => WidgetColorSettingsLogic.NormalizeHexColor(value);

    /// <summary>Parses RGB/RRGGBB hex input into an opaque color.</summary>
    public static bool TryParseColor(string? input, out Color color)
    {
        string normalized = NormalizeHexColor(input);
        if (normalized.Length != 7)
        {
            color = default;
            return false;
        }
        color = Color.FromRgb(
            byte.Parse(normalized.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber),
            byte.Parse(normalized.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber),
            byte.Parse(normalized.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber));
        return true;
    }

    /// <summary>Parses a known-valid theme hex color; invalid values become the auto dark text color.</summary>
    public static Color FromHex(string? hex) => TryParseColor(hex, out Color color) ? color : AutoDark;

    /// <summary>Formats an opaque color as uppercase #RRGGBB.</summary>
    public static string ToHexColor(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Scales a color toward black by the given brightness factor (0..1).</summary>
    public static Color ScaleBrightness(Color color, double factor)
    {
        double scale = double.IsFinite(factor) ? Math.Clamp(factor, 0d, 1d) : 1d;
        static byte Channel(byte value, double scale) =>
            (byte)Math.Clamp((int)Math.Round(value * scale), 0, 255);
        return Color.FromRgb(Channel(color.R, scale), Channel(color.G, scale), Channel(color.B, scale));
    }

    /// <summary>WCAG relative luminance of an opaque sRGB color.</summary>
    public static double RelativeLuminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    /// <summary>WCAG contrast ratio between two opaque colors.</summary>
    public static double ContrastRatio(Color first, Color second)
    {
        double a = RelativeLuminance(first);
        double b = RelativeLuminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Composites foreground over background using the given opacity.</summary>
    public static Color Blend(Color foreground, Color background, double opacity)
    {
        double alpha = double.IsFinite(opacity) ? Math.Clamp(opacity, 0d, 1d) : 0d;
        static byte Mix(byte front, byte back, double a) =>
            (byte)Math.Clamp((int)Math.Round(front * a + back * (1 - a)), 0, 255);
        return Color.FromRgb(Mix(foreground.R, background.R, alpha),
            Mix(foreground.G, background.G, alpha), Mix(foreground.B, background.B, alpha));
    }

    /// <summary>Computes the effective widget background by blending its tint over the sampled backdrop.</summary>
    public static Color EffectiveBackground(Color tint, Color backdrop, int opacityPercent, bool acrylicActive)
    {
        double alpha = acrylicActive
            ? WidgetGlassLogic.TintOpacityFromPercent(opacityPercent)
            : WidgetSettingsLogic.OpacityFromPercent(opacityPercent);
        return Blend(tint, backdrop, alpha);
    }

    /// <summary>Picks near-white or near-black text, whichever has the higher contrast against the background.</summary>
    public static Color AutoTextColor(Color effectiveBackground) =>
        ContrastRatio(AutoLight, effectiveBackground) >= ContrastRatio(AutoDark, effectiveBackground)
            ? AutoLight
            : AutoDark;

    /// <summary>Resolves all widget text roles for the selected mode and effective background.</summary>
    public static WidgetTextColors Resolve(string? mode, string? customColor, Color effectiveBackground, ThemePalette palette)
    {
        string normalizedMode = NormalizeMode(mode);
        if (normalizedMode == ModeTheme)
        {
            return new WidgetTextColors(FromHex(palette.WidgetText), FromHex(palette.WidgetMuted),
                FromHex(palette.WidgetAccent));
        }
        if (normalizedMode == ModeCustom && TryParseColor(customColor, out Color custom))
            return new WidgetTextColors(custom, custom, custom);
        Color auto = AutoTextColor(effectiveBackground);
        return new WidgetTextColors(auto, auto, auto);
    }

    /// <summary>Heuristic backdrop used when screen sampling is unavailable.</summary>
    public static Color FallbackBackdropColor(bool taskbar, bool systemDark) => systemDark
        ? (taskbar ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0x1F, 0x1F, 0x1F))
        : (taskbar ? Color.FromRgb(0xEE, 0xEE, 0xEE) : Color.FromRgb(0xF3, 0xF3, 0xF3));
}
