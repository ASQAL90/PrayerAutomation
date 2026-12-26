using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace PrayerAutomation.UI;

/// <summary>
/// Decides when the guided repair window may follow the Windows mode on its own.
/// The category is adopted once, from the first readable mode, and never again after
/// the user picked one. Without this, pressing "Jadikan Picture sekarang" inside the
/// Spotlight flow moved the guide to the Picture category on the next refresh.
/// </summary>
internal static class LockScreenRepairCategoryPolicy
{
    /// <summary>Returns true when the automatic refresh may replace the shown category.</summary>
    /// <param name="categoryInitialized">True once a Windows mode or a user pick fixed the category.</param>
    /// <param name="userSelected">True when the user clicked a sidebar category.</param>
    /// <param name="windowsModeKnown">True when Windows reported a concrete lock-screen mode.</param>
    /// <returns>True when the category should follow the Windows mode.</returns>
    internal static bool ShouldAdoptWindowsMode(bool categoryInitialized, bool userSelected, bool windowsModeKnown) =>
        windowsModeKnown && !userSelected && !categoryInitialized;
}

/// <summary>Enablement rules for the lock-screen controls in Settings.</summary>
internal static class LockScreenSettingsGate
{
    /// <summary>
    /// The live test needs consent that is already saved. Ticking the box and pressing the
    /// button used to run the test with an unsaved permission, so the scheduler refused
    /// the write while the UI still claimed the test had started.
    /// </summary>
    /// <param name="savedConsent">True when the stored settings allow the temporary image.</param>
    /// <param name="managedByPolicy">True when the device is managed by policy.</param>
    /// <param name="canChangeTemporarily">True when Windows still permits a temporary image.</param>
    /// <param name="inProgress">True while a live test is running.</param>
    /// <returns>True when the live test may run.</returns>
    internal static bool CanRunLiveTest(bool savedConsent, bool managedByPolicy, bool canChangeTemporarily,
        bool inProgress) => savedConsent && !managedByPolicy && canChangeTemporarily && !inProgress;

    /// <summary>
    /// History cleanup is a diagnostic action. It must not depend on the consent
    /// checkbox or on saved settings: resetting the settings used to leave the button
    /// disabled until the application was reinstalled.
    /// </summary>
    /// <param name="inProgress">True while the cleanup dialog or its work is running.</param>
    /// <returns>True when the history cleanup may start.</returns>
    internal static bool CanClearHistory(bool inProgress) => !inProgress;
}

/// <summary>
/// Order in which the derived cache slots are tried when the application captures the
/// image Windows is displaying in a dynamic mode. Windows reads Spotlight from slot O
/// and keeps the previous Picture image in slot Z, so those two come first.
/// </summary>
internal static class LockScreenBridgeCapturePolicy
{
    /// <summary>Returns the slot names to try, in order, for the given dynamic mode.</summary>
    /// <param name="mode">Dynamic mode that is active before the temporary image is applied.</param>
    /// <returns>Slot names; empty for Picture and unknown modes.</returns>
    internal static string[] PreferredSlots(LockScreenBackgroundMode mode) => mode switch
    {
        LockScreenBackgroundMode.Spotlight =>
        [
            LockScreenCacheAccess.SpotlightSlotName,
            LockScreenCacheAccess.FallbackSlotName,
            .. LockScreenCacheAccess.RingSlotNames
        ],
        LockScreenBackgroundMode.Slideshow =>
        [
            LockScreenCacheAccess.FallbackSlotName,
            .. LockScreenCacheAccess.RingSlotNames
        ],
        _ => []
    };
}

/// <summary>
/// Recognises the stock Windows lock-screen images (<c>%WINDIR%\Web\Screen\img*.jpg</c>).
/// Windows shows one of them while Spotlight has no active creative, so its bytes are a
/// fallback and never the user's original image.
/// </summary>
internal static class LockScreenWindowsDefaultImages
{
    private static readonly object Sync = new();
    private static string[]? _hashes;

    /// <summary>True when the reported path points at the stock Windows image folder.</summary>
    /// <param name="path">Path reported by the Windows lock-screen API.</param>
    /// <returns>True when the file is a stock Windows lock-screen image.</returns>
    internal static bool IsDefaultImagePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrWhiteSpace(windows)) return false;
            return IsUnderScreenFolder(path, Path.Combine(windows, "Web", "Screen"));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
            System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>True when the path lives inside the given stock-image directory.</summary>
    /// <param name="path">Candidate image path.</param>
    /// <param name="screenDirectory">Directory that holds the stock images.</param>
    /// <returns>True when the path is inside the directory.</returns>
    internal static bool IsUnderScreenFolder(string? path, string screenDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(screenDirectory)) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(screenDirectory));
            return fullPath.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
            System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>True when the hash belongs to one of the stock Windows lock-screen images.</summary>
    /// <param name="sha256">Hash of the image Windows is displaying.</param>
    /// <returns>True when the bytes are a stock fallback image.</returns>
    internal static bool MatchesHash(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return false;
        foreach (string known in ReadHashes())
            if (string.Equals(known, sha256, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Returns the hashes of the stock Windows lock-screen images.</summary>
    /// <returns>Uppercase SHA-256 values; empty when the folder is unavailable.</returns>
    internal static IReadOnlyCollection<string> ReadHashes()
    {
        lock (Sync)
        {
            if (_hashes is not null) return _hashes;
            var hashes = new List<string>();
            try
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string folder = string.IsNullOrWhiteSpace(windows)
                    ? ""
                    : Path.Combine(windows, "Web", "Screen");
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                {
                    foreach (string file in Directory.EnumerateFiles(folder, "img*.jpg",
                        SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            using FileStream stream = File.OpenRead(file);
                            hashes.Add(Convert.ToHexString(SHA256.HashData(stream)));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                            System.Security.SecurityException) { }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                NotSupportedException or System.Security.SecurityException) { }
            _hashes = [.. hashes];
            return _hashes;
        }
    }
}
