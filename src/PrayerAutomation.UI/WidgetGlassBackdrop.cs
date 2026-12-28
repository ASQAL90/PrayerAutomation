using System.Runtime.InteropServices;
using System.Windows.Media;
using Microsoft.Win32;

namespace PrayerAutomation.UI;

/// <summary>Applies the Windows Acrylic glass backdrop to widget window handles with safe fallback.</summary>
internal static class WidgetGlassBackdrop
{
    private const int AccentDisabled = 0;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int WcaAccentPolicy = 19;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowBorderColor = 34;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string TransparencyValue = "EnableTransparency";

    /// <summary>Returns the active theme's widget background color for the Acrylic tint.</summary>
    /// <returns>Theme background color.</returns>
    internal static Color ThemeBackgroundColor() => ThemeManager.ToBrush(ThemeManager.Current.WidgetBackground)
        is SolidColorBrush solid ? solid.Color : Colors.Transparent;

    /// <summary>Checks whether Windows version and transparency effects allow Acrylic.</summary>
    /// <returns>True when Acrylic can be requested.</returns>
    internal static bool IsAvailable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        Version version = Environment.OSVersion.Version;
        return WidgetGlassLogic.SupportsAcrylic(version.Major, version.Minor, version.Build) &&
            IsTransparencyEnabled();
    }

    /// <summary>Reads the Windows transparency-effects preference; missing values keep effects on.</summary>
    /// <returns>True when transparency effects are enabled.</returns>
    internal static bool IsTransparencyEnabled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(TransparencyValue) is not int value || value != 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Requests Acrylic blur behind a window; returns false when unsupported or rejected.</summary>
    /// <param name="window">Target window handle.</param>
    /// <param name="tintColor">Theme tint color.</param>
    /// <param name="opacityPercent">Configured opacity percentage (30..100).</param>
    /// <returns>True when Windows accepted the accent policy.</returns>
    internal static bool TryApply(IntPtr window, Color tintColor, int opacityPercent)
    {
        if (window == IntPtr.Zero || !IsAvailable()) return false;
        double tintOpacity = WidgetGlassLogic.TintOpacityFromPercent(
            WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent));
        return TrySetPolicy(window, AccentEnableAcrylicBlurBehind,
            WidgetGlassLogic.BuildGradientColor(tintColor.R, tintColor.G, tintColor.B, tintOpacity));
    }

    /// <summary>Removes the accent blur from a window that previously used Acrylic.</summary>
    /// <param name="window">Target window handle.</param>
    internal static void Clear(IntPtr window)
    {
        if (window == IntPtr.Zero || !OperatingSystem.IsWindows()) return;
        TrySetPolicy(window, AccentDisabled, 0);
    }

    /// <summary>Asks DWM to round the window corners. On Windows 11 the rounded window clip
    /// also clips the Acrylic accent backdrop, unlike a GDI window region which leaves the
    /// square Acrylic rectangle visible behind the rounded frame.</summary>
    /// <param name="window">Target window handle.</param>
    /// <param name="preference">DWM_WINDOW_CORNER_PREFERENCE value (regular or small round).</param>
    /// <returns>True when DWM accepted the corner preference.</returns>
    internal static bool TrySetDwmCornerPreference(IntPtr window, int preference)
    {
        if (window == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        int value = preference;
        try
        {
            return DwmSetWindowAttribute(window, DwmWindowCornerPreference, ref value, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes the DWM-drawn window border on Windows 11 so the WPF frame is the only
    /// visible border around rounded Acrylic taskbar panels and does not thicken at the corners.</summary>
    /// <param name="window">Target top-level window handle.</param>
    /// <returns>True when DWM accepted the border color.</returns>
    internal static bool TryClearDwmBorder(IntPtr window)
    {
        if (window == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        int value = DwmColorNone;
        try
        {
            return DwmSetWindowAttribute(window, DwmWindowBorderColor, ref value, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TrySetPolicy(IntPtr window, int accentState, int gradientColor)
    {
        var policy = new AccentPolicy
        {
            AccentState = accentState,
            AccentFlags = 0,
            GradientColor = gradientColor,
            AnimationId = 0
        };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr pointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, pointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = pointer,
                SizeOfData = size
            };
            return SetWindowCompositionAttribute(window, ref data) != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    /// <summary>Flushes DWM composition so accent/brush changes are presented immediately.</summary>
    internal static void FlushComposition()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            DwmFlush();
        }
        catch
        {
            // DWM is unavailable or shutting down; the next paint still applies the state.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr window, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
