using System;

namespace PrayerAutomation.UI;

/// <summary>No-op logger so the production permission client compiles in the isolated smoke host.</summary>
internal static class AppLogger
{
    /// <summary>Records nothing; the smoke host asserts through its own synthetic seams.</summary>
    /// <param name="context">Context label for the error.</param>
    /// <param name="exception">Exception to ignore.</param>
    public static void Write(string context, Exception exception) { }

    /// <summary>Ignores informational messages from the production helper.</summary>
    /// <param name="context">Context label for the message.</param>
    /// <param name="message">Message to ignore.</param>
    public static void WriteInfo(string context, string message) { }
}
