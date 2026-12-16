namespace PrayerAutomation.UI;

/// <summary>Fail-closed rules for authorizing a lock-screen cache write.</summary>
internal static class LockScreenCacheProofPolicy
{
    /// <summary>True only when the current master positively matches the selected mosque image.</summary>
    /// <param name="masterSha256">SHA-256 of the current cache master.</param>
    /// <param name="sourceSha256">SHA-256 of the selected mosque source.</param>
    /// <param name="renderedSha256">SHA-256 of the Windows-rendered mosque image, when known.</param>
    /// <param name="reencodedMatch">True when the master is a verified re-encoding of the source.</param>
    internal static bool IsMosqueContent(string? masterSha256, string? sourceSha256, string? renderedSha256,
        bool reencodedMatch)
    {
        if (string.IsNullOrWhiteSpace(masterSha256)) return false;
        if (!string.IsNullOrWhiteSpace(sourceSha256) &&
            string.Equals(masterSha256, sourceSha256, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(renderedSha256) &&
            string.Equals(masterSha256, renderedSha256, StringComparison.OrdinalIgnoreCase)) return true;
        return reencodedMatch;
    }

    /// <summary>
    /// Positive content proof is always required. A slot journal may narrow the candidates,
    /// but it can never authorize a write by itself.
    /// </summary>
    internal static bool CanRefreshVariant(bool contentMatches, bool journalAvailable, bool journalContainsSlot) =>
        contentMatches && (!journalAvailable || journalContainsSlot);

    /// <summary>
    /// Requires positive content proof and unchanged master/target state at the exact
    /// replacement boundary. Timestamp checks narrow the race window but never replace
    /// the content proof.
    /// </summary>
    internal static bool CanCommitVariantReplacement(bool contentStillMatches,
        bool masterTimestampUnchanged, bool targetUnchanged) =>
        contentStillMatches && masterTimestampUnchanged && targetUnchanged;
}
