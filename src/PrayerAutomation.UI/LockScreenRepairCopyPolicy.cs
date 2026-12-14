using System;
using System.IO;

namespace PrayerAutomation.UI;

/// <summary>
/// Decides whether a managed repair copy may be treated as the user's own photo.
/// A repair copy is only a valid "previous image" when the stored provenance names
/// the same path, the same hash, and the user as its source.
/// </summary>
internal static class LockScreenRepairCopyPolicy
{
    /// <summary>Returns true when the provenance record proves the copy is user-owned.</summary>
    /// <param name="path">Image path currently reported by Windows.</param>
    /// <param name="capturedHash">SHA-256 of that file, or null when unreadable.</param>
    /// <param name="provenance">Stored provenance, or null when none exists.</param>
    internal static bool IsVerifiedUserCopy(string? path, string? capturedHash,
        LockScreenRepairImageProvenance? provenance)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(capturedHash) || provenance is null)
            return false;
        if (provenance.Source != LockScreenRepairSource.User) return false;
        if (!string.Equals(provenance.Sha256, capturedHash, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return string.Equals(provenance.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
