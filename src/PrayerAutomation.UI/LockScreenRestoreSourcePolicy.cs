using System.IO;

namespace PrayerAutomation.UI;

/// <summary>Which verified image a restore may install as the Windows Picture source.</summary>
internal enum LockScreenRestoreSourceRole
{
    /// <summary>No verified user-owned image is available; the restore must stay blocked.</summary>
    None,
    /// <summary>The user's original Picture image captured before the transaction.</summary>
    Original,
    /// <summary>The bridge image captured from the dynamic Windows source.</summary>
    Bridge,
    /// <summary>An image copied from a Windows history cache slot.</summary>
    WindowsFallback
}

/// <summary>Result of choosing the restore source.</summary>
/// <param name="HasVerifiedSource">True when a proven user-owned image was selected.</param>
/// <param name="Path">Full path of the selected image.</param>
/// <param name="Sha256">SHA-256 of the selected image.</param>
/// <param name="Role">Where the selected image came from.</param>
/// <param name="Blocked">True when no image may be installed and the journal must stay open.</param>
internal sealed record LockScreenRestoreSourceDecision(bool HasVerifiedSource, string? Path, string? Sha256,
    LockScreenRestoreSourceRole Role, bool Blocked);

internal enum LockScreenLegacyDynamicRestoreDecision
{
    ModeOnly,
    ProvenBridge,
    Blocked
}

/// <summary>How a version 1 or 2 restore journal may be restored.</summary>
internal enum LockScreenLegacyRestoreDecision
{
    RestorePicture,
    RestoreNativeBridge,
    RestoreModeOnly,
    Blocked
}

/// <summary>Verifies a restore candidate's current content against its journaled hash.</summary>
internal static class LockScreenRestoreFileVerifier
{
    internal static bool MatchesForRestore(string? path, string? sha256, System.Func<string, string> computeSha256)
    {
        if (path is null || sha256 is null) return false;
        try
        {
            return string.Equals(computeSha256(path), sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>
/// Single rule set for picking the image a lock-screen restore is allowed to install.
/// Application artwork (the prayer render, a bundled mosque, a repair copy) is never a
/// restore target: without a proven user-owned image the restore stays blocked instead
/// of painting app artwork back onto the lock screen.
/// </summary>
internal static class LockScreenRestoreSourcePolicy
{
    internal static LockScreenLegacyRestoreDecision DecideLegacyRestore(
        int version, LockScreenBackgroundMode mode,
        bool previousVerified, bool previousIsApplicationArtwork,
        bool bridgeVerified, bool bridgeIsApplicationArtwork,
        LockScreenBridgeSource bridgeSource)
    {
        if (mode == LockScreenBackgroundMode.Picture)
            return previousVerified && !previousIsApplicationArtwork
                ? LockScreenLegacyRestoreDecision.RestorePicture
                : LockScreenLegacyRestoreDecision.Blocked;

        if (version < 2)
            return LockScreenLegacyRestoreDecision.RestoreModeOnly;

        return bridgeVerified && !bridgeIsApplicationArtwork &&
               bridgeSource == LockScreenBridgeSource.NativeStream
            ? LockScreenLegacyRestoreDecision.RestoreNativeBridge
            : LockScreenLegacyRestoreDecision.Blocked;
    }

    internal static LockScreenLegacyDynamicRestoreDecision DecideLegacyDynamicRestore(
        int version, bool hasBridgePath, LockScreenBridgeSource bridgeSource) =>
        version >= 2 && hasBridgePath
            ? bridgeSource == LockScreenBridgeSource.NativeStream
                ? LockScreenLegacyDynamicRestoreDecision.ProvenBridge
                : LockScreenLegacyDynamicRestoreDecision.Blocked
            : LockScreenLegacyDynamicRestoreDecision.ModeOnly;

    /// <summary>Chooses the restore source from the journaled candidates.</summary>
    /// <param name="previousPath">Journaled original image path.</param>
    /// <param name="previousSha256">Journaled original image hash.</param>
    /// <param name="previousVerified">True when the original file still matches its hash.</param>
    /// <param name="previousIsApplicationArtwork">True when the original is known app artwork.</param>
    /// <param name="bridgePath">Journaled bridge image path.</param>
    /// <param name="bridgeSha256">Journaled bridge image hash.</param>
    /// <param name="bridgeVerified">True when the bridge file still matches its hash.</param>
    /// <param name="bridgeIsApplicationArtwork">True when the bridge is known app artwork.</param>
    /// <param name="bridgeSource">Where the bridge image came from.</param>
    /// <returns>The selected source, or a blocked decision.</returns>
    internal static LockScreenRestoreSourceDecision Choose(
        string? previousPath, string? previousSha256, bool previousVerified, bool previousIsApplicationArtwork,
        string? bridgePath, string? bridgeSha256, bool bridgeVerified, bool bridgeIsApplicationArtwork,
        LockScreenBridgeSource bridgeSource)
    {
        if (previousVerified && !previousIsApplicationArtwork &&
            !string.IsNullOrWhiteSpace(previousPath) && !string.IsNullOrWhiteSpace(previousSha256))
            return new(true, previousPath, previousSha256, LockScreenRestoreSourceRole.Original, false);

        // Only a native-stream or cache-slot bridge has independent provenance that ties
        // it to the Windows source captured before apply. Random history slots and
        // bundled application art have no such ownership proof.
        if (bridgeSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.CacheSlot &&
            bridgeVerified && !bridgeIsApplicationArtwork && !string.IsNullOrWhiteSpace(bridgePath) &&
            !string.IsNullOrWhiteSpace(bridgeSha256))
            return new(true, bridgePath, bridgeSha256, LockScreenRestoreSourceRole.Bridge, false);

        return new(false, null, null, LockScreenRestoreSourceRole.None, true);
    }
}
