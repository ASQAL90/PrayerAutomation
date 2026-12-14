using System;
using System.IO;
using System.Security;

namespace PrayerAutomation.UI;

/// <summary>
/// Decides whether the app's temporary prayer image is really the image Windows is
/// showing. The profile API keeps reporting the last Picture file after a restore, so
/// the restore journal is the evidence that a test is still running.
/// </summary>
internal static class LockScreenAppliedImagePolicy
{
    /// <summary>Returns true when the reported file matches an applied, unexpired transaction.</summary>
    /// <param name="reportedPath">Image path reported by the Windows profile API.</param>
    /// <param name="snapshot">Restore journal, or null when none exists.</param>
    internal static bool MatchesAppliedTransaction(string? reportedPath, LockScreenRestoreSnapshot? snapshot)
    {
        if (string.IsNullOrWhiteSpace(reportedPath) || snapshot is null) return false;
        // RestoreRequested means the deadline passed and the scheduler asked for the
        // previous image again; the app no longer guarantees the prayer image on screen.
        if (!snapshot.IsApplied || snapshot.RestoreRequested) return false;
        if (string.IsNullOrWhiteSpace(snapshot.TemporaryImagePath)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(reportedPath),
                Path.GetFullPath(snapshot.TemporaryImagePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or SecurityException)
        {
            return false;
        }
    }
}
