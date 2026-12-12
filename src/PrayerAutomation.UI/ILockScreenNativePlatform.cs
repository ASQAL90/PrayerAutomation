namespace PrayerAutomation.UI;

/// <summary>Native interop abstraction for reading and writing lock-screen state.</summary>
internal interface ILockScreenNativePlatform
{
    /// <summary>Checks whether the exact image bytes belong to a current Spotlight creative.</summary>
    bool MatchesSpotlightCreative(string sha256);

    /// <summary>Returns true when the Windows user-profile personalization API is supported.</summary>
    /// <returns>True when supported.</returns>
    bool IsSupported();
    /// <summary>Reads the raw SlideshowEnabled and RotatingLockScreenEnabled registry flags.</summary>
    /// <returns>The raw flag pair.</returns>
    (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags();
    /// <summary>Returns the path of the current local lock-screen image file.</summary>
    /// <returns>The local file path.</returns>
    string GetCurrentLocalImagePath();
    /// <summary>Copies the Windows lock-screen image stream to a file and returns its SHA-256.</summary>
    /// <param name="destinationPath">Destination file that must not exist.</param>
    /// <param name="cancellationToken">Token to cancel the read.</param>
    /// <returns>Uppercase SHA-256 of the bytes written.</returns>
    Task<string> CaptureImageStreamAsync(string destinationPath, CancellationToken cancellationToken) =>
        Task.FromException<string>(new NotSupportedException("The native lock-screen image stream is not available."));
    Task<string> ReadImageStreamHashAsync(CancellationToken cancellationToken) =>
        Task.FromException<string>(new NotSupportedException("The native lock-screen image stream is not available."));
    /// <summary>Sets the lock-screen image, refusing the write if <paramref name="canWrite"/> turns false.</summary>
    /// <param name="imagePath">Path of the image file to set.</param>
    /// <param name="canWrite">Ownership callback consulted before and during the write.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken);
    /// <summary>Uses the restore-specific setter; the default keeps the normal SetImageFileAsync path.</summary>
    /// <param name="imagePath">Fresh managed image path prepared for restoration.</param>
    /// <param name="canWrite">Ownership callback consulted before the write.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SetImageForRestoreAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken) =>
        SetImageAsync(imagePath, canWrite, cancellationToken);
    /// <summary>Writes the slideshow/spotlight mode flags, disabling the incompatible feature first.</summary>
    /// <param name="slideshowEnabled">Slideshow flag to write (0/1).</param>
    /// <param name="spotlightEnabled">Spotlight flag to write (0/1).</param>
    /// <param name="canWrite">Optional ownership callback consulted before and during the write.</param>
    void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null);
}
