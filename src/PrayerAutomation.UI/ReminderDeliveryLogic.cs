namespace PrayerAutomation.UI;

/// <summary>Action to take for a prayer reminder that is being evaluated.</summary>
internal enum ReminderDeliveryAction
{
    Skip,
    Show,
    Defer
}

/// <summary>Decides prayer-reminder delivery and expands the shared reminder message template.</summary>
internal static class ReminderDeliveryLogic
{
    /// <summary>Returns whether a reminder is due now, must wait for unlock, or is outside its window.</summary>
    /// <param name="secondsUntilPrayer">Seconds between the current time and the prayer time.</param>
    /// <param name="reminderMinutes">Configured lead time in minutes.</param>
    /// <param name="sessionLocked">True for a locked session, false for an interactive one, or null when unknown.</param>
    /// <returns>The delivery action for this tick.</returns>
    public static ReminderDeliveryAction Decide(double secondsUntilPrayer, int reminderMinutes, bool? sessionLocked)
    {
        if (reminderMinutes <= 0 || secondsUntilPrayer <= 0 || secondsUntilPrayer > reminderMinutes * 60d)
            return ReminderDeliveryAction.Skip;
        return sessionLocked == true ? ReminderDeliveryAction.Defer : ReminderDeliveryAction.Show;
    }

    /// <summary>Expands a reminder template, replacing {prayer}, {prayer_key}, {time}, {minutes_before} and {location}.</summary>
    /// <param name="template">Message template; falls back to the default when blank.</param>
    /// <param name="prayerKey">Stable prayer identifier.</param>
    /// <param name="prayerLabel">Prayer display name.</param>
    /// <param name="prayerTime">Scheduled prayer time.</param>
    /// <param name="minutesBefore">Configured lead time in minutes.</param>
    /// <param name="location">Location display name.</param>
    /// <returns>The expanded message.</returns>
    public static string FormatMessage(string template, string prayerKey, string prayerLabel, TimeSpan prayerTime,
        int minutesBefore, string location)
    {
        string text = string.IsNullOrWhiteSpace(template) ? AppSettings.DefaultReminderMessage : template;
        return text.Replace("{prayer}", prayerLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{prayer_key}", prayerKey, StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", prayerTime.ToString(@"hh\:mm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{minutes_before}", minutesBefore.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{location}", location, StringComparison.OrdinalIgnoreCase);
    }
}
