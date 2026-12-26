using System.Globalization;

namespace PrayerAutomation.UI;

/// <summary>Pure formatting and phase rules for the responsive mini taskbar widget used when
/// the native taskbar is too thin for the regular compact panel.</summary>
internal static class TaskbarSmallWidgetLogic
{
    /// <summary>Number of seconds each alternating view stays visible.</summary>
    internal const int PhaseSeconds = 5;
    /// <summary>Lying colon separator (two middle dots side by side) used between vertical rows.</summary>
    internal const string VerticalSeparator = "··";

    /// <summary>Returns true during the prayer-time phase and false during the countdown phase.
    /// The view alternates every <see cref="PhaseSeconds"/> seconds of local wall time.</summary>
    /// <param name="localNow">Current location-local time.</param>
    /// <returns>True when the next prayer clock should be shown.</returns>
    internal static bool ShowPrayerTime(DateTime localNow)
    {
        long totalSeconds = (long)Math.Floor(localNow.TimeOfDay.TotalSeconds);
        if (totalSeconds < 0) totalSeconds = 0;
        return totalSeconds / PhaseSeconds % 2 == 1;
    }

    /// <summary>Formats the horizontal one-line mini view: either HH:mm or HH:mm:ss.</summary>
    /// <param name="showPrayerTime">True for the prayer clock phase.</param>
    /// <param name="prayerTime">Next prayer time as HH:mm.</param>
    /// <param name="countdown">Countdown as HH:mm:ss.</param>
    /// <returns>The one-line text to display.</returns>
    internal static string FormatHorizontal(bool showPrayerTime, string prayerTime, string countdown) =>
        showPrayerTime ? prayerTime : countdown;

    /// <summary>Formats the vertical stacked mini view with a lying colon separator between
    /// rows: prayer time as HH / ·· / mm, or countdown as HH / ·· / MM / ·· / SS.</summary>
    /// <param name="showPrayerTime">True for the prayer clock phase.</param>
    /// <param name="prayerTime">Next prayer time as HH:mm.</param>
    /// <param name="countdown">Countdown as HH:mm:ss.</param>
    /// <returns>The multi-line text to display.</returns>
    internal static string FormatVertical(bool showPrayerTime, string prayerTime, string countdown)
    {
        string source = showPrayerTime ? prayerTime : countdown;
        string[] parts = source.Split(':');
        if (showPrayerTime && parts.Length >= 2)
            return parts[0] + "\n" + VerticalSeparator + "\n" + parts[1];
        if (!showPrayerTime && parts.Length >= 3)
            return parts[0] + "\n" + VerticalSeparator + "\n" + parts[1] + "\n" +
                VerticalSeparator + "\n" + parts[2];
        return source;
    }

    /// <summary>Formats the next prayer clock in 24-hour HH:mm form.</summary>
    /// <param name="localTime">Prayer local time.</param>
    /// <returns>Time text for the mini widget.</returns>
    internal static string FormatPrayerClock(DateTime localTime) =>
        localTime.ToString("HH:mm", CultureInfo.InvariantCulture);
}
