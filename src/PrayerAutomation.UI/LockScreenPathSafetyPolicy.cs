using System.IO;

namespace PrayerAutomation.UI;

/// <summary>Shared path checks for operations that must not follow a link or junction.</summary>
internal static class LockScreenPathSafetyPolicy
{
    /// <summary>True when the supplied attributes do not identify a reparse point.</summary>
    internal static bool IsReparseFree(FileAttributes attributes) =>
        (attributes & FileAttributes.ReparsePoint) == 0;
}
