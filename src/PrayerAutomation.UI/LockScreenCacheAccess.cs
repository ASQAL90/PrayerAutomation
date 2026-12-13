using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;

namespace PrayerAutomation.UI;

/// <summary>Uses the session-scoped elevated cache helper owned by the current user.</summary>
internal sealed class WindowsLockScreenCachePermission : ILockScreenCachePermission
{
    /// <inheritdoc/>
    public void EnsureAccess() => LockScreenCachePermissionClient.GrantAccess();

    public void RefreshAccess() => LockScreenCachePermissionClient.GrantAccess(allowElevation: false);
}

/// <summary>Current-user SystemData scoping and elevated helper command-line handling.</summary>
internal static class LockScreenCacheAccess
{
    internal const string HelperArgument = "--lockscreen-cache-access";
    internal const string ServerArgument = "--lockscreen-cache-server";
    internal const string MainImageFileName = "LockScreen.jpg";
    internal const string FallbackSlotName = "LockScreen_Z";
    internal const string NotDimmedSuffix = "_notdimmed.jpg";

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

    /// <summary>
    /// Returns the policy cache root owned by Local System. Windows stores the image
    /// installed by Group Policy or MDM in <c>LockScreen_P</c> under this SID.
    /// </summary>
    internal static string SystemCacheRoot() => CacheRootForSid("S-1-5-18");

    /// <summary>
    /// Returns the machine-wide slot root the binary may write
    /// (<c>%ProgramData%\Microsoft\Windows\LockScreen_&lt;L&gt;</c>). Probe v5 found no
    /// slots there, so callers must treat a missing or empty tree as a no-op and must
    /// never create it.
    /// </summary>
    internal static string MachineCacheRoot() => NormalizeCacheRoot(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Microsoft", "Windows"));

    /// <summary>Normalizes a cache root without accepting a path outside the caller's explicit root.</summary>
    internal static string NormalizeCacheRoot(string root) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>Validates the exact LockScreen_*/LockScreen.jpg or derived-variant shape and rejects links.</summary>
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
            !IsSupportedImageName(parts[1]))
            throw new UnauthorizedAccessException("The cache target does not have a supported derived-image path.");

        string current = fullRoot;
        RejectReparsePoint(current);
        current = Path.Combine(current, parts[0]);
        RejectReparsePoint(current);
        RejectReparsePoint(fullTarget);
    }

    /// <summary>True for the slot master or a numbered resolution derivative, with or without the notdimmed suffix.</summary>
    /// <param name="fileName">File name only, without a directory.</param>
    /// <returns><c>true</c> when Windows may derive this image from a lock-screen slot.</returns>
    internal static bool IsSupportedImageName(string fileName)
    {
        if (fileName.Equals(MainImageFileName, StringComparison.OrdinalIgnoreCase)) return true;
        const string prefix = "LockScreen___";
        const string suffix = ".jpg";
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
        string stem = fileName[prefix.Length..^suffix.Length];
        if (stem.EndsWith("_notdimmed", StringComparison.OrdinalIgnoreCase))
            stem = stem[..^"_notdimmed".Length];
        int separator = stem.IndexOf('_');
        // Both dimension segments must be non-empty, so `LockScreen___1920_.jpg` and
        // `..._1920__notdimmed.jpg` stay outside the supported grammar.
        return separator > 0 && separator < stem.Length - 1 &&
            separator == stem.LastIndexOf('_') &&
            stem[..separator].All(char.IsAsciiDigit) && stem[(separator + 1)..].All(char.IsAsciiDigit);
    }

    /// <summary>Lists a slot's supported images: master first, then numbered derivatives from largest name.</summary>
    /// <param name="root">Cache root used for path validation.</param>
    /// <param name="directory">One <c>LockScreen_*</c> slot directory.</param>
    /// <returns>Validated full paths; empty when the slot has no supported image.</returns>
    internal static IReadOnlyList<string> EnumerateSupportedImages(string root, string directory)
    {
        // Reuse the target validator so the slot path itself (prefix and reparse points)
        // is checked even when the slot has no master image.
        ValidateCacheTarget(root, Path.Combine(directory, MainImageFileName));
        var images = new List<string>();
        string main = Path.Combine(directory, MainImageFileName);
        if (File.Exists(main))
        {
            ValidateCacheTarget(root, main);
            images.Add(main);
        }
        var variants = new List<string>();
        foreach (string file in Directory.EnumerateFiles(directory, "LockScreen*", SearchOption.TopDirectoryOnly))
        {
            if (!IsSupportedImageName(Path.GetFileName(file)) ||
                string.Equals(file, main, StringComparison.OrdinalIgnoreCase)) continue;
            ValidateCacheTarget(root, file);
            variants.Add(file);
        }
        // Descending name order keeps the largest resolution first; the master always wins above.
        variants.Sort((left, right) => string.CompareOrdinal(
            Path.GetFileName(right), Path.GetFileName(left)));
        images.AddRange(variants);
        return images;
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
