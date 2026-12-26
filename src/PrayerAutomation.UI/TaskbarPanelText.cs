namespace PrayerAutomation.UI;

/// <summary>Pure text rules shared by the taskbar panel layouts and their fixtures.</summary>
internal static class TaskbarPanelText
{
    /// <summary>Compact vertical panels are too narrow for the prayer label; every other layout shows it.</summary>
    internal static bool IsPrayerVisible(bool vertical, bool compact) => !(vertical && compact);

    /// <summary>Vertical full panels put the prayer name and its clock on separate lines.</summary>
    internal static string FormatPrayer(bool vertical, string label, string time) =>
        vertical ? $"{label}\n{time}" : $"{label} · {time}";

    /// <summary>Only compact vertical panels split the seconds line; full vertical panels keep HH:MM:SS together.</summary>
    internal static string FormatCountdown(bool vertical, bool compact, string remaining)
    {
        if (!vertical || !compact) return remaining;
        int separator = remaining.LastIndexOf(':');
        return separator > 0
            ? remaining[..separator] + "\n" + remaining[(separator + 1)..] + "s" : remaining;
    }
}
