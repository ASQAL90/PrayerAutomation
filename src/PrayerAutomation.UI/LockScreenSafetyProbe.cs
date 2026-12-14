using System.IO;
using System.Security;
using Microsoft.Win32;
using Windows.System.UserProfile;

namespace PrayerAutomation.UI;

/// <summary>Safety probe result for the lock-screen image feature.</summary>
internal sealed record LockScreenSafetyInfo(
    bool ProfileApiSupported,
    LockScreenBackgroundMode BackgroundMode,
    bool HasLocalImageFile,
    bool IsAppTemporaryImage,
    bool CanChangeTemporarily,
    string Message,
    bool ManagedByPolicy = false,
    string? PolicySource = null,
    string ModeHeadline = "",
    string ModeDetail = "",
    bool PolicyStatusReadable = true);

/// <summary>Probes Windows lock-screen state to decide whether the temporary-image feature is safe to enable.</summary>
internal static class LockScreenSafetyProbe
{
    private const string SlideshowRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Lock Screen";
    private const string SpotlightRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string TemporaryImagePrefix = "PrayerAutomation-LockScreen-";

    /// <summary>Inspects profile-API support, registry mode flags and the current image, and reports whether a temporary change is safe.</summary>
    /// <returns>The safety probe result with a user-facing message.</returns>
    public static LockScreenSafetyInfo Inspect()
    {
        bool profileApiSupported;
        try { profileApiSupported = UserProfilePersonalizationSettings.IsSupported(); }
        catch (Exception) { profileApiSupported = false; }

        int? slideshowEnabled = ReadInteger(SlideshowRegistryPath, "SlideshowEnabled");
        int? spotlightEnabled = ReadInteger(SpotlightRegistryPath, "RotatingLockScreenEnabled");
        LockScreenBackgroundMode mode = LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled);
        LockScreenPolicyInfo policy = LockScreenPolicyInspector.Inspect();

        Uri? originalImage = null;
        try { originalImage = LockScreen.OriginalImageFile; }
        catch (Exception) { }

        bool hasLocalImage = false;
        bool isAppTemporaryImage = false;
        if (originalImage is { IsAbsoluteUri: true, IsFile: true })
        {
            try
            {
                string path = originalImage.LocalPath;
                hasLocalImage = File.Exists(path);
                // The profile API keeps reporting the last Picture file after Windows is
                // back on Spotlight or Slideshow. That leftover only means "gambar sholat
                // aktif" while an applied journal still owns that exact file; otherwise
                // the label claims a lock screen the user is not seeing.
                isAppTemporaryImage = mode == LockScreenBackgroundMode.Picture && hasLocalImage &&
                    Path.GetFileName(path).StartsWith(TemporaryImagePrefix, StringComparison.OrdinalIgnoreCase) &&
                    MatchesAppliedTransaction(path);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or SecurityException)
            {
                hasLocalImage = false;
                isAppTemporaryImage = false;
            }
        }

        LockScreenPolicySafety policySafety = LockScreenPolicySafetyMapper.Map(
            policy, profileApiSupported, mode, isAppTemporaryImage);

        string headline = mode == LockScreenBackgroundMode.Unknown
            ? "Mode Windows saat ini: belum bisa dipastikan"
            : "Mode Windows saat ini: " + LockScreenModeNames.Describe(mode);
        return new LockScreenSafetyInfo(profileApiSupported, mode, hasLocalImage, isAppTemporaryImage,
            policySafety.CanChangeTemporarily, policySafety.Message, policySafety.ManagedByPolicy,
            policy.PolicySource, headline, policySafety.Detail, policySafety.StatusReadable);
    }

    /// <summary>Returns true when the journal still owns the reported temporary image.</summary>
    private static bool MatchesAppliedTransaction(string path)
    {
        try
        {
            LockScreenRestoreSnapshot? snapshot = new FileLockScreenRestoreStore().Load();
            return LockScreenAppliedImagePolicy.MatchesAppliedTransaction(path, snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or
            InvalidDataException)
        {
            // A journal that cannot be read is not evidence of an active test.
            return false;
        }
    }

    /// <summary>Reads a DWord flag; missing keys/values mean disabled (0), malformed or unreadable values yield null.</summary>
    /// <param name="keyPath">Registry key path under HKCU.</param>
    /// <param name="valueName">Value name to read.</param>
    /// <returns>0, 1, or null when the value cannot be trusted.</returns>
    private static int? ReadInteger(string keyPath, string valueName)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            // A missing key or value means the feature was never configured (disabled), not an error.
            if (key is null)
                return 0;
            if (!key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
                return 0;
            // A present but malformed value is ambiguous; fail closed.
            if (key.GetValueKind(valueName) != RegistryValueKind.DWord)
                return null;
            return key.GetValue(valueName) is int value && value is (0 or 1) ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }
}
