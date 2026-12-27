namespace PrayerAutomation.UI;

/// <summary>Pure calculations for the Windows Acrylic glass effect used behind widgets.</summary>
internal static class WidgetGlassLogic
{
    /// <summary>Highest tint opacity so some blurred backdrop stays visible at slider 100%.</summary>
    internal const double MaximumTintOpacity = 0.82;
    /// <summary>Smallest Windows 10 build that supports the Acrylic accent state.</summary>
    internal const int MinimumAcrylicBuild = 17134;
    /// <summary>Smallest Windows 11 build that exposes DWM window-corner rounding.</summary>
    internal const int MinimumDwmRoundedBuild = 22000;
    /// <summary>Regular DWM rounded-corner radius in device-independent pixels.</summary>
    internal const double DwmRoundCornerDip = 8;
    /// <summary>Small DWM rounded-corner radius in device-independent pixels.</summary>
    internal const double DwmRoundSmallCornerDip = 4;
    /// <summary>DWM_WINDOW_CORNER_PREFERENCE value for square corners.</summary>
    internal const int DwmCornerDoNotRound = 1;
    /// <summary>DWM_WINDOW_CORNER_PREFERENCE value for regular rounded corners.</summary>
    internal const int DwmCornerRound = 2;
    /// <summary>DWM_WINDOW_CORNER_PREFERENCE value for small rounded corners.</summary>
    internal const int DwmCornerRoundSmall = 3;

    /// <summary>Checks whether the Windows version can use the Acrylic accent state.</summary>
    /// <param name="major">Major OS version.</param>
    /// <param name="minor">Minor OS version.</param>
    /// <param name="build">OS build number.</param>
    /// <returns>True for Windows 10 build 17134 and newer, including Windows 11.</returns>
    internal static bool SupportsAcrylic(int major, int minor, int build) =>
        major > 10 || (major == 10 && minor == 0 && build >= MinimumAcrylicBuild);

    /// <summary>Checks whether the OS can clip the Acrylic backdrop to rounded window corners.
    /// The legacy accent blur ignores window regions, so only Windows 11 DWM rounding clips it.</summary>
    /// <param name="major">Major OS version.</param>
    /// <param name="minor">Minor OS version.</param>
    /// <param name="build">OS build number.</param>
    /// <returns>True for Windows 11 build 22000 and newer.</returns>
    internal static bool SupportsDwmRoundedGlass(int major, int minor, int build) =>
        major > 10 || (major == 10 && minor == 0 && build >= MinimumDwmRoundedBuild);

    /// <summary>Converts the clamped slider percentage into an Acrylic tint opacity.</summary>
    /// <param name="opacityPercent">Configured widget opacity percentage (30..100).</param>
    /// <returns>Tint opacity between 0.246 and 0.82.</returns>
    internal static double TintOpacityFromPercent(int opacityPercent) =>
        WidgetSettingsLogic.OpacityFromPercent(opacityPercent) * MaximumTintOpacity;

    /// <summary>Builds the little-endian ABGR color expected by the accent policy gradient field.</summary>
    /// <param name="red">Red channel.</param>
    /// <param name="green">Green channel.</param>
    /// <param name="blue">Blue channel.</param>
    /// <param name="tintOpacity">Tint alpha from 0 to 1.</param>
    /// <returns>Packed ABGR color.</returns>
    internal static int BuildGradientColor(byte red, byte green, byte blue, double tintOpacity)
    {
        int alpha = (int)Math.Round(Math.Clamp(tintOpacity, 0d, 1d) * 255d);
        return (alpha << 24) | (blue << 16) | (green << 8) | red;
    }

    /// <summary>Chooses the DWM corner preference matching the theme's corner radius. Zero or
    /// negative radii keep square corners; DWM only offers a small (4 DIP) and regular (8 DIP)
    /// rounded corner, so non-zero frames are matched to that clip.</summary>
    /// <param name="cornerRadiusDip">Theme corner radius in device-independent pixels.</param>
    /// <returns>DWM corner preference value (do not round, small, or regular rounded).</returns>
    internal static int DwmCornerPreferenceFor(double cornerRadiusDip)
    {
        if (!double.IsFinite(cornerRadiusDip) || cornerRadiusDip <= 0) return DwmCornerDoNotRound;
        return cornerRadiusDip <= DwmRoundSmallCornerDip ? DwmCornerRoundSmall : DwmCornerRound;
    }

    /// <summary>Returns the WPF frame corner radius that matches the DWM-rounded Acrylic clip.
    /// When DWM-rounded glass is not active the theme radius is kept unchanged.</summary>
    /// <param name="themeCornerRadiusDip">Theme corner radius in device-independent pixels.</param>
    /// <param name="dwmRoundedGlass">True when the Acrylic backdrop is clipped by DWM rounding.</param>
    /// <returns>Corner radius in device-independent pixels for the visible frame.</returns>
    internal static double EffectiveCornerRadiusDip(double themeCornerRadiusDip, bool dwmRoundedGlass)
    {
        double theme = double.IsFinite(themeCornerRadiusDip) ? Math.Max(0d, themeCornerRadiusDip) : 0d;
        if (!dwmRoundedGlass) return theme;
        if (theme <= 0) return 0;
        return DwmCornerPreferenceFor(theme) == DwmCornerRoundSmall ? DwmRoundSmallCornerDip : DwmRoundCornerDip;
    }
}
