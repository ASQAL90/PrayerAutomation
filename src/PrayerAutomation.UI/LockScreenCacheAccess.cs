using System;
using System.IO;
using System.Security.Principal;

namespace PrayerAutomation.UI;

/// <summary>Uses the session-scoped elevated cache helper owned by the current user.</summary>
internal sealed class WindowsLockScreenCachePermission : ILockScreenCachePermission
{
    /// <inheritdoc/>
    public void EnsureAccess() => LockScreenCachePermissionClient.GrantAccess();
}

/// <summary>Current-user SystemData scoping and elevated helper command-line handling.</summary>
internal static class LockScreenCacheAccess
{
    internal const string HelperArgument = "--lockscreen-cache-access";
    internal const string ServerArgument = "--lockscreen-cache-server";

    /// <summary>Returns the derived-cache root belonging to the current interactive user.</summary>
    internal static string CurrentUserCacheRoot()
    {
        using var identity = WindowsIdentity.GetCurrent();
        string sid = identity.User?.Value ??
            throw new InvalidOperationException("The current user's security identifier is unavailable.");
        return CacheRootForSid(sid);
    }

    /// <summary>Returns the derived-cache root for a validated target user SID.</summary>
    internal static string CacheRootForSid(string sid)
    {
        string validatedSid = new SecurityIdentifier(sid).Value;
        return NormalizeCacheRoot(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Microsoft", "Windows", "SystemData", validatedSid, "ReadOnly"));
    }

    /// <summary>Normalizes a cache root without accepting a path outside the caller's explicit root.</summary>
    internal static string NormalizeCacheRoot(string root) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>Validates the exact LockScreen_*/LockScreen.jpg or *_notdimmed.jpg shape and rejects links.</summary>
    internal static void ValidateCacheTarget(string root, string target)
    {
        string fullRoot = NormalizeCacheRoot(root);
        string fullTarget = Path.GetFullPath(target);
        string prefix = fullRoot + Path.DirectorySeparatorChar;
        if (!fullTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The cache target is outside the current user's cache root.");

        string relative = fullTarget[prefix.Length..];
        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        if (parts.Length != 2 || !parts[0].StartsWith("LockScreen_", StringComparison.OrdinalIgnoreCase) ||
            !(parts[1].Equals("LockScreen.jpg", StringComparison.OrdinalIgnoreCase) ||
              parts[1].StartsWith("LockScreen___", StringComparison.OrdinalIgnoreCase) &&
              parts[1].EndsWith("_notdimmed.jpg", StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException("The cache target does not have a supported derived-image path.");

        string current = fullRoot;
        RejectReparsePoint(current);
        current = Path.Combine(current, parts[0]);
        RejectReparsePoint(current);
        RejectReparsePoint(fullTarget);
    }

    /// <summary>Validates an actual-generation artifact retained by File.Replace.</summary>
    internal static void ValidateReplacedArtifact(string root, string artifact)
    {
        string fullRoot = NormalizeCacheRoot(root);
        string fullArtifact = Path.GetFullPath(artifact);
        string? directory = Path.GetDirectoryName(fullArtifact);
        string fileName = Path.GetFileName(fullArtifact);
        if (directory is null || !fileName.StartsWith(".LockScreen", StringComparison.OrdinalIgnoreCase) ||
            !fileName.EndsWith(".ayojamaah-replaced.tmp", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The replaced-cache artifact has an unexpected path.");
        string main = Path.Combine(directory, "LockScreen.jpg");
        // Reuse the slot and link checks on its parent; the artifact suffix itself is
        // intentionally different from a live Windows derivative name.
        ValidateCacheTarget(fullRoot, main);
        RejectReparsePoint(fullArtifact);
    }

    /// <summary>Recognizes access-denied failures across .NET file APIs.</summary>
    internal static bool IsAccessDenied(Exception exception) =>
        exception is UnauthorizedAccessException || exception.HResult == unchecked((int)0x80070005);

    /// <summary>Rejects an existing reparse point before any ACL or content operation.</summary>
    private static void RejectReparsePoint(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Reparse points are not accepted in the lock-screen cache path.");
    }
}
