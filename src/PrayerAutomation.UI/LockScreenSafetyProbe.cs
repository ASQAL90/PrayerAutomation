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
    string ModeDetail = "");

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
                isAppTemporaryImage = hasLocalImage && Path.GetFileName(path)
                    .StartsWith(TemporaryImagePrefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or SecurityException)
            {
                hasLocalImage = false;
                isAppTemporaryImage = false;
            }
        }

        bool canChangeTemporarily = !policy.ManagedByPolicy && profileApiSupported && (mode switch
        {
            LockScreenBackgroundMode.Picture or LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow => true,
            _ => false
        });

        string message = policy.ManagedByPolicy
            ? "Pengaturan layar kunci dikelola organisasi (" + (policy.PolicySource ?? "kebijakan perangkat") +
              "). Aplikasi tidak dapat mengganti gambar."
            : !profileApiSupported
                ? "Windows tidak menyediakan akses untuk mengganti gambar layar kunci."
                : mode switch
                {
                    LockScreenBackgroundMode.Spotlight => "Mode Windows saat ini: Spotlight.",
                    LockScreenBackgroundMode.Slideshow => "Mode Windows saat ini: Slideshow (tayangan slide).",
                    LockScreenBackgroundMode.Picture when isAppTemporaryImage => "Mode Windows saat ini: Picture (gambar). Windows melaporkan gambar sementara aplikasi.",
                    LockScreenBackgroundMode.Picture => "Mode Windows saat ini: Picture (gambar).",
                    _ => "Mode layar kunci Windows belum bisa dipastikan."
                };

        string headline = mode == LockScreenBackgroundMode.Unknown
            ? "Mode Windows saat ini: belum bisa dipastikan"
            : "Mode Windows saat ini: " + LockScreenModeNames.Describe(mode);
        string detail = policy.ManagedByPolicy
            ? "Gambar layar kunci dikelola organisasi; aplikasi tidak mengganti gambar atau mode."
            : !profileApiSupported
                ? "Windows tidak menyediakan akses untuk mengganti gambar layar kunci."
                : mode switch
                {
                    LockScreenBackgroundMode.Spotlight => "Windows memutar gambar Spotlight.",
                    LockScreenBackgroundMode.Slideshow => "Windows memakai album tayangan slide Anda.",
                    LockScreenBackgroundMode.Picture when isAppTemporaryImage =>
                        "Windows melaporkan gambar sementara aplikasi.",
                    LockScreenBackgroundMode.Picture => "Windows memakai gambar Picture pilihan Anda.",
                    _ => "Periksa lagi setelah layar kunci dibuka."
                };

        return new LockScreenSafetyInfo(profileApiSupported, mode, hasLocalImage, isAppTemporaryImage,
            canChangeTemporarily, message, policy.ManagedByPolicy, policy.PolicySource, headline, detail);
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
