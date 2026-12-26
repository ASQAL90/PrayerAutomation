using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System.UserProfile;
using FileAttributes = System.IO.FileAttributes;

namespace PrayerAutomation.UI;

/// <summary>Windows implementation of <see cref="ILockScreenNativePlatform"/> using the WinRT LockScreen API and current-user registry.</summary>
internal sealed class WindowsLockScreenNativePlatform : ILockScreenNativePlatform
{
    /// <summary>Registry path of the slideshow mode setting.</summary>
    internal const string SlideshowRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Lock Screen";
    /// <summary>Registry path of the spotlight (rotating) lock-screen setting.</summary>
    internal const string SpotlightRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    /// <summary>Reads lock state for the session running this process, including after restart.</summary>
    internal static bool? ReadSessionLocked()
    {
        const int CurrentSession = -1;
        const int SessionInfoEx = 25;
        if (!WTSQuerySessionInformationW(IntPtr.Zero, CurrentSession, SessionInfoEx, out IntPtr buffer, out int bytes))
            return null;
        try
        {
            // WTSINFOEXW starts with Level followed by the 8-byte-aligned union.
            // In level 1, SessionFlags follows SessionId and SessionState.
            const int SessionFlagsOffset = 16;
            if (bytes < SessionFlagsOffset + sizeof(int) || Marshal.ReadInt32(buffer) != 1) return null;
            return Marshal.ReadInt32(buffer, SessionFlagsOffset) switch { 0 => true, 1 => false, _ => null };
        }
        finally { WTSFreeMemory(buffer); }
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int infoClass,
        out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(IntPtr buffer);

    /// <inheritdoc/>
    public bool MatchesSpotlightCreative(string sha256)
    {
        string assets = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages", "Microsoft.Windows.ContentDeliveryManager_cw5n1h2txyewy", "LocalState", "Assets");
        using RegistryKey? creative = Registry.CurrentUser.OpenSubKey(SlideshowRegistryPath + @"\Creative");
        if (creative is not null &&
            (MatchesSpotlightAsset(assets, creative.GetValue("LandscapeAssetPath") as string, sha256) ||
             MatchesSpotlightAsset(assets, creative.GetValue("PortraitAssetPath") as string, sha256)))
            return true;

        // Build 22631 leaves LandscapeAssetPath/PortraitAssetPath empty, so the stream is
        // matched against the Spotlight asset folder itself instead. A file with the same
        // bytes proves the stream is Windows' own Spotlight image, not app artwork.
        return MatchesSpotlightAssetFolder(assets, sha256);
    }

    /// <summary>Finds the hash among the files in the Spotlight asset folder.</summary>
    /// <param name="assets">Full path of the Content Delivery Manager asset folder.</param>
    /// <param name="sha256">Upper- or lower-case hex SHA-256 of the captured stream.</param>
    /// <returns>True when one file in the folder has exactly those bytes.</returns>
    internal static bool MatchesSpotlightAssetFolder(string assets, string sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256) || !Directory.Exists(assets)) return false;
        try
        {
            if ((new DirectoryInfo(assets).Attributes & FileAttributes.ReparsePoint) != 0) return false;
            foreach (string file in Directory.EnumerateFiles(assets))
            {
                var info = new FileInfo(file);
                if (info.Length is < 4096 or > 16 * 1024 * 1024) continue;
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (!string.Equals(ReadAssetHash(info), sha256, StringComparison.OrdinalIgnoreCase)) continue;
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException)
        {
            return false;
        }
        return false;
    }

    // The repair window asks for the active hash every three seconds. Rehashing every
    // Spotlight asset each time made the window slow, so hashes are reused while the
    // file's size and last-write stamp stay the same.
    private static readonly object AssetHashCacheLock = new();
    private static readonly Dictionary<string, (long Length, long Stamp, string Hash)> AssetHashCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static string ReadAssetHash(FileInfo info)
    {
        long stamp = info.LastWriteTimeUtc.Ticks;
        lock (AssetHashCacheLock)
        {
            if (AssetHashCache.TryGetValue(info.FullName, out var cached) &&
                cached.Length == info.Length && cached.Stamp == stamp)
                return cached.Hash;
        }
        using FileStream stream = File.OpenRead(info.FullName);
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        lock (AssetHashCacheLock)
        {
            if (AssetHashCache.Count > 4096) AssetHashCache.Clear();
            AssetHashCache[info.FullName] = (info.Length, stamp, hash);
        }
        return hash;
    }

    internal static bool MatchesSpotlightAsset(string assets, string? path, string sha256)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetDirectoryName(path), assets, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            return false;

        for (DirectoryInfo? folder = new(assets); folder is not null; folder = folder.Parent)
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) return false;

        using FileStream stream = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public bool IsSupported() => UserProfilePersonalizationSettings.IsSupported();

    /// <inheritdoc/>
    public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags()
    {
        int slideshowEnabled = ReadRequiredDword(SlideshowRegistryPath, "SlideshowEnabled");
        int spotlightEnabled = ReadRequiredDword(SpotlightRegistryPath, "RotatingLockScreenEnabled");
        if (LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) == LockScreenBackgroundMode.Unknown)
            throw new InvalidOperationException("The current lock-screen mode flags are missing, malformed, or conflicting.");
        return (slideshowEnabled, spotlightEnabled);
    }

    /// <inheritdoc/>
    public string GetCurrentLocalImagePath()
    {
        Uri? image = LockScreen.OriginalImageFile;
        if (image is not { IsAbsoluteUri: true, IsFile: true })
            throw new InvalidOperationException("Windows did not expose a local lock-screen image file.");
        string path = image.LocalPath;
        if (!File.Exists(path))
            throw new FileNotFoundException("The current lock-screen image file is not accessible.", path);
        return Path.GetFullPath(path);
    }

    /// <inheritdoc/>
    public Task<string> CaptureImageStreamAsync(string destinationPath, CancellationToken cancellationToken) =>
        ReadImageStreamAsync(destinationPath, cancellationToken);

    public Task<string> ReadImageStreamHashAsync(CancellationToken cancellationToken) =>
        ReadImageStreamAsync(null, cancellationToken);

    internal LockScreenActiveImages? ReadActiveImages(CancellationToken cancellationToken)
    {
        try
        {
            var mode = ReadModeFlags();
            string rendered = ReadImageStreamHashAsync(cancellationToken).GetAwaiter().GetResult();
            string? source = null;
            try
            {
                using FileStream file = File.OpenRead(GetCurrentLocalImagePath());
                source = Convert.ToHexString(SHA256.HashData(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException) { }
            return ReadModeFlags() == mode ? new LockScreenActiveImages(mode, rendered, source) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException or TimeoutException)
        {
            return null;
        }
    }

    private static async Task<string> ReadImageStreamAsync(string? destinationPath, CancellationToken cancellationToken)
    {
        const ulong MaxBytes = 256UL * 1024 * 1024;
        const int ChunkSize = 256 * 1024;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            IRandomAccessStream? stream = LockScreen.GetImageStream();
            if (stream is null)
                throw new InvalidOperationException("Windows did not expose a lock-screen image stream.");
            using (stream)
            {
                ulong size = stream.Size;
                if (!stream.CanRead || size == 0 || size > MaxBytes)
                    throw new InvalidDataException("The lock-screen image stream is empty, unreadable, or too large.");

                using IInputStream input = stream.GetInputStreamAt(0);
                using var reader = new DataReader(input) { InputStreamOptions = InputStreamOptions.Partial };
                await using var output = destinationPath is null ? null : new FileStream(destinationPath,
                    FileMode.CreateNew, FileAccess.Write, FileShare.None, ChunkSize, FileOptions.Asynchronous);
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                ulong total = 0;
                while (total < size)
                {
                    uint request = (uint)Math.Min((ulong)ChunkSize, size - total);
                    uint count = await reader.LoadAsync(request).AsTask(timeout.Token).ConfigureAwait(false);
                    if (count == 0)
                        throw new EndOfStreamException("The lock-screen image stream ended before its declared size.");
                    byte[] bytes = new byte[count];
                    reader.ReadBytes(bytes);
                    if (output is not null) await output.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
                    hash.AppendData(bytes);
                    total += count;
                }

                if (stream.Size != size)
                    throw new InvalidDataException("The lock-screen image stream changed while it was read.");

                if (output is not null)
                {
                    await output.FlushAsync(timeout.Token).ConfigureAwait(false);
                    output.Flush(flushToDisk: true);
                }
                return Convert.ToHexString(hash.GetHashAndReset());
            }
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            if (destinationPath is not null) TryDeletePartialCapture(destinationPath);
            throw new TimeoutException("Reading the lock-screen image stream exceeded 30 seconds.", ex);
        }
        catch
        {
            if (destinationPath is not null) TryDeletePartialCapture(destinationPath);
            throw;
        }
    }

    /// <summary>Deletes a partially written stream capture without masking the original failure.</summary>
    /// <param name="path">Capture destination path.</param>
    private static void TryDeletePartialCapture(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <inheritdoc/>
    public async Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken)
    {
        StorageFile image = await StorageFile.GetFileFromPathAsync(imagePath).AsTask(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!canWrite())
            throw new InvalidOperationException("The lock-screen source changed while Windows prepared the image; the write was refused.");
        // SetImageFileAsync returns an IAsyncAction (no success flag). Await completion
        // here; the backend verifies the exposed image path and SHA256 before it commits.
        await LockScreen.SetImageFileAsync(image).AsTask().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task SetImageForRestoreAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken)
    {
        StorageFile image = await StorageFile.GetFileFromPathAsync(imagePath).AsTask(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!canWrite())
            throw new InvalidOperationException("The lock-screen source changed before the restore write; it was refused.");
        // TrySetLockScreenImageAsync requires a different file name on replacement.
        // The backend prepares a fresh managed copy and records it in the journal.
        bool accepted = await UserProfilePersonalizationSettings.Current
            .TrySetLockScreenImageAsync(image).AsTask(cancellationToken).ConfigureAwait(false);
        if (!accepted)
            throw new InvalidOperationException("Windows did not accept the restored lock-screen image.");
    }

    /// <inheritdoc/>
    public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null)
    {
        if (LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) == LockScreenBackgroundMode.Unknown)
            throw new ArgumentOutOfRangeException(nameof(slideshowEnabled), "Refusing to write an invalid lock-screen mode.");
        using RegistryKey slideshowKey = Registry.CurrentUser.OpenSubKey(SlideshowRegistryPath, writable: true) ??
            throw new UnauthorizedAccessException("The current-user slideshow mode setting is not writable.");
        using RegistryKey spotlightKey = Registry.CurrentUser.OpenSubKey(SpotlightRegistryPath, writable: true) ??
            throw new UnauthorizedAccessException("The current-user Spotlight mode setting is not writable.");
        WriteModeFlagValues(slideshowEnabled, spotlightEnabled,
            value => slideshowKey.SetValue("SlideshowEnabled", value, RegistryValueKind.DWord),
            value => spotlightKey.SetValue("RotatingLockScreenEnabled", value, RegistryValueKind.DWord),
            () => ReadRequiredDword(SlideshowRegistryPath, "SlideshowEnabled"),
            () => ReadRequiredDword(SpotlightRegistryPath, "RotatingLockScreenEnabled"), canWrite);
        slideshowKey.Flush();
        spotlightKey.Flush();
        (int actualSlideshow, int actualSpotlight) = ReadModeFlags();
        if (actualSlideshow != slideshowEnabled || actualSpotlight != spotlightEnabled)
            throw new IOException("Windows did not retain the requested current-user lock-screen mode flags.");
    }

    /// <summary>Writes mode flags with ownership checks; disables the incompatible feature before enabling the requested one.</summary>
    /// <param name="slideshowEnabled">Slideshow flag to write (0/1).</param>
    /// <param name="spotlightEnabled">Spotlight flag to write (0/1).</param>
    /// <param name="writeSlideshow">Writes the slideshow flag.</param>
    /// <param name="writeSpotlight">Writes the spotlight flag.</param>
    /// <param name="readSlideshow">Reads the slideshow flag back.</param>
    /// <param name="readSpotlight">Reads the spotlight flag back.</param>
    /// <param name="canWrite">Optional ownership callback consulted before, during and after the write.</param>
    /// <exception cref="ArgumentOutOfRangeException">A flag is not 0/1 or the combination is conflicting.</exception>
    /// <exception cref="InvalidOperationException">The write was refused or a disabled-state check failed.</exception>
    internal static void WriteModeFlagValues(int slideshowEnabled, int spotlightEnabled,
        Action<int> writeSlideshow, Action<int> writeSpotlight,
        Func<int> readSlideshow, Func<int> readSpotlight, Func<bool>? canWrite = null)
    {
        if (LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) == LockScreenBackgroundMode.Unknown)
            throw new ArgumentOutOfRangeException(nameof(slideshowEnabled), "Refusing to write an invalid lock-screen mode.");
        if (canWrite is not null && !canWrite())
            throw new InvalidOperationException("The lock-screen source changed before the mode write; the write was refused.");
        // Disable the incompatible feature before enabling the requested mode.
        if (slideshowEnabled == 1) writeSpotlight(spotlightEnabled);
        else writeSlideshow(slideshowEnabled);
        if (canWrite is not null && !canWrite())
            throw new InvalidOperationException("The lock-screen source changed during the mode write; further writes were refused.");
        // Read after the ownership callback: another process can re-enable the incompatible feature.
        if ((slideshowEnabled == 1 && readSpotlight() != 0) || (spotlightEnabled == 1 && readSlideshow() != 0))
            throw new InvalidOperationException("The incompatible lock-screen feature is not disabled; activation was refused.");
        if (slideshowEnabled == 1) writeSlideshow(slideshowEnabled);
        else writeSpotlight(spotlightEnabled);
    }

    /// <summary>Reads a required DWord flag; missing keys/values mean disabled, malformed values fail closed.</summary>
    /// <param name="keyPath">Registry key path under HKCU.</param>
    /// <param name="valueName">Value name to read.</param>
    /// <returns>0 or 1.</returns>
    /// <exception cref="InvalidOperationException">The value exists but is not a valid 0/1 DWord.</exception>
    private static int ReadRequiredDword(string keyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        // A missing key or value means the feature was never configured (disabled), not an error.
        if (key is null)
            return 0;
        if (!key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
            return 0;
        // A present but malformed value is ambiguous; fail closed.
        if (key.GetValueKind(valueName) != RegistryValueKind.DWord || key.GetValue(valueName) is not int value || value is not (0 or 1))
            throw new InvalidOperationException($"Current-user lock-screen setting is not a valid DWORD: {valueName}.");
        return value;
    }
}
