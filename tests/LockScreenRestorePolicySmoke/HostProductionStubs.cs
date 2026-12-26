using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PrayerAutomation.UI
{
    /// <summary>Host-only substitutes for Windows boundaries that are outside the behavior under test.</summary>
    internal static class LockScreenCachePermissionClient
    {
        internal static void GrantAccess(bool allowElevation = true) { }
    }

    /// <summary>Host-only substitute for the Windows backend's re-encoded-image comparison.</summary>
    internal static class WindowsLockScreenImageBackend
    {
        internal static bool MatchesReencodedImage(string sourcePath, string candidatePath,
            CancellationToken cancellationToken) => false;
    }

    /// <summary>Host-only image encoder that copies bytes while preserving the cache-repair behavior under test.</summary>
    internal sealed class WpfLockScreenCacheImageEncoder : ILockScreenCacheImageEncoder
    {
        public void Encode(string sourcePath, string destinationPath, int width, int height) =>
            File.Copy(sourcePath, destinationPath, overwrite: false);
    }

    /// <summary>Host-only safety probe result matching the production record shape.</summary>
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

    /// <summary>Host-only safety probe.</summary>
    internal static class LockScreenSafetyProbe
    {
        internal static LockScreenSafetyInfo Inspect() => new(
            true, LockScreenBackgroundMode.Picture, true, false, true, "Host smoke safety probe.");
    }

    /// <summary>Host-only artwork catalog. The smoke source is not bundled application artwork.</summary>
    internal static class LockScreenBundledAssets
    {
        internal static IEnumerable<string> ReadKnownArtworkHashes() => [];
    }

    /// <summary>Host-only native platform used when the repair service is not given a fake.</summary>
    internal sealed class WindowsLockScreenNativePlatform : ILockScreenNativePlatform
    {
        public bool MatchesSpotlightCreative(string sha256) => false;
        public bool IsSupported() => true;
        public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags() => (0, 0);
        public string GetCurrentLocalImagePath() => throw new FileNotFoundException("Host smoke has no current image.");
        public Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null) { }
        internal static bool ReadSessionLocked() => false;
    }

}

namespace System.Windows.Media.Imaging
{
    internal enum BitmapCreateOptions
    {
        None = 0,
        IgnoreColorProfile = 1
    }

    internal enum BitmapCacheOption
    {
        None = 0,
        OnLoad = 1
    }

    internal sealed class FileFormatException : Exception
    {
        internal FileFormatException(string message) : base(message) { }
    }

    internal sealed class BitmapDecoder
    {
        internal sealed class Frame { }

        internal IReadOnlyList<Frame> Frames { get; } = [new Frame()];

        internal static BitmapDecoder Create(Stream stream, BitmapCreateOptions options, BitmapCacheOption cacheOption) =>
            new();
    }
}
