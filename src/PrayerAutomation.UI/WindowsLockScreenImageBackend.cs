using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;


namespace PrayerAutomation.UI;

/// <summary>Windows implementation of the lock-screen image backend: snapshot, apply, verify, restore, cleanup.</summary>
internal sealed class WindowsLockScreenImageBackend : ILockScreenImageBackend
{
    private readonly ILockScreenNativePlatform _native;
    private readonly string _directory;
    private readonly Action<string, Exception>? _log;
    private readonly Action<string, string>? _trace;
    private readonly ILockScreenCacheRepair? _cacheRepair;
    private readonly Func<bool> _cacheRepairEnabled;
    private readonly Action<LockScreenRestoreSnapshot>? _persistSnapshot;
    private readonly Func<bool?> _readSessionLocked;
    private readonly Func<string> _readCacheRoot;
    private readonly LockScreenOwnedHistoryCleanup? _ownedHistory;

    /// <summary>Initializes the backend.</summary>
    /// <param name="log">Optional error log sink.</param>
    /// <param name="directory">Override for the managed files directory.</param>
    /// <param name="native">Optional native interop override (for testing).</param>
    /// <param name="trace">Optional trace sink for timeline events.</param>
    internal WindowsLockScreenImageBackend(Action<string, Exception>? log = null, string? directory = null,
        ILockScreenNativePlatform? native = null, Action<string, string>? trace = null,
        ILockScreenCacheRepair? cacheRepair = null, Func<bool>? cacheRepairEnabled = null,
        Action<LockScreenRestoreSnapshot>? persistSnapshot = null, Func<bool?>? readSessionLocked = null,
        Func<string>? readCacheRoot = null, LockScreenOwnedHistoryCleanup? ownedHistory = null)
    {
        _native = native ?? new WindowsLockScreenNativePlatform();
        _log = log;
        _trace = trace;
        _cacheRepair = cacheRepair;
        _cacheRepairEnabled = cacheRepairEnabled ?? (() => false);
        _persistSnapshot = persistSnapshot;
        _readSessionLocked = readSessionLocked ?? (native is null ? WindowsLockScreenNativePlatform.ReadSessionLocked : () => false);
        _readCacheRoot = readCacheRoot ?? (native is null ? LockScreenCacheAccess.CurrentUserCacheRoot :
            () => throw new DirectoryNotFoundException("An isolated cache root was not provided."));
        _ownedHistory = ownedHistory;
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
    }

    private string? _lastFallbackMosque;

    public string? PickFallbackMosque(string? previous = null)
    {
        string path = Path.Combine(_directory, "last-fallback-mosque.txt");
        try
        {
            previous ??= _lastFallbackMosque ?? (File.Exists(path) ? File.ReadAllText(path).Trim() : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        string? selected = LockScreenBundledAssets.PickFallbackMosque(previous);
        if (selected is not null) RememberFallbackMosque(selected);
        return selected;
    }

    private void RememberFallbackMosque(string selected)
    {
        _lastFallbackMosque = selected;
        try { File.WriteAllText(Path.Combine(_directory, "last-fallback-mosque.txt"), selected); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <inheritdoc/>
    public LockScreenRestoreSnapshot CaptureSnapshot(string imagePath, DateTimeOffset restoreAtUtc) =>
        CaptureSnapshotAsync(imagePath, restoreAtUtc, CancellationToken.None).GetAwaiter().GetResult();

    /// <inheritdoc/>
    public async Task<LockScreenRestoreSnapshot> CaptureSnapshotAsync(string imagePath, DateTimeOffset restoreAtUtc,
        CancellationToken cancellationToken)
    {
        if (!_native.IsSupported())
            throw new InvalidOperationException("The Windows user-profile lock-screen API is not supported.");
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            throw new FileNotFoundException("The bundled prayer lock-screen image is missing.", imagePath);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_directory);
        string? temporaryImagePath = null;
        string? previousImagePath = null;
        string? bridgeImagePath = null;
        try
        {
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            LockScreenBackgroundMode mode = LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled);
            if (mode == LockScreenBackgroundMode.Unknown)
                throw new InvalidOperationException("The previous lock-screen mode cannot be identified safely.");

            string prayerHash = ComputeSha256(imagePath);
            string? bridgeImageHash = null;
            LockScreenBridgeSource bridgeSource = LockScreenBridgeSource.None;
            (string? currentLocalImagePath, string? capturedImageHash) = ReadSourceIdentity();
            string? previousImageHash = null;
            if (mode == LockScreenBackgroundMode.Picture)
            {
                // A repair copy is still the user's own photo when the provenance record
                // matches both its path and its current hash. Refusing every repair copy
                // made the next one-minute test fail right after the repair flow ran.
                bool verifiedRepairCopy = IsVerifiedUserRepairCopy(currentLocalImagePath, capturedImageHash);
                if (currentLocalImagePath is not null && capturedImageHash is not null &&
                    !Path.GetFileName(currentLocalImagePath).StartsWith(LockScreenStatePaths.TemporaryImagePrefix,
                        StringComparison.OrdinalIgnoreCase) &&
                    !LockScreenStatePaths.IsManagedFile(currentLocalImagePath, LockScreenStatePaths.BridgeImagePrefix, _directory) &&
                    (!LockScreenStatePaths.IsManagedFile(currentLocalImagePath, LockScreenStatePaths.RepairImagePrefix, _directory) ||
                        verifiedRepairCopy) &&
                    (!LockScreenStatePaths.IsManagedFile(currentLocalImagePath, LockScreenStatePaths.RestoreImagePrefix, _directory) ||
                        !IsKnownApplicationArtwork(capturedImageHash, prayerHash)))
                {
                    try
                    {
                        string extension = RequireSupportedImageExtension(currentLocalImagePath);
                        previousImagePath = Path.Combine(_directory, LockScreenStatePaths.NewRestoreImageName(extension));
                        previousImageHash = PrepareManagedImage(currentLocalImagePath, previousImagePath, currentLocalImagePath,
                            "previous lock-screen image");
                    }
                    catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex))
                    {
                        throw;
                    }
                    catch (Exception ex) when (IsBridgeCaptureFailure(ex))
                    {
                        DeleteCaptureFile(previousImagePath, LockScreenStatePaths.RestoreImagePrefix);
                        previousImagePath = null;
                    }
                }
            }
            else
            {
                try
                {
                    (bridgeImagePath, bridgeImageHash, bridgeSource) = await CaptureDynamicBridgeAsync(
                        mode, prayerHash, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex))
                {
                    throw;
                }
                catch (Exception ex) when (ex is LockScreenPreviousImageUnverifiedException || IsBridgeCaptureFailure(ex))
                {
                    Trace("bridge-unavailable", $"category={ex.GetType().Name} visual=unverified");
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (_native.ReadModeFlags() != (slideshowEnabled, spotlightEnabled))
                throw PreviousImageUnverified("mode-changed-during-capture");

            string imageExtension = RequireSupportedImageExtension(imagePath);
            temporaryImagePath = Path.Combine(_directory,
                LockScreenStatePaths.NewTemporaryImageName(imageExtension));
            string temporaryImageHash = PrepareManagedImage(imagePath, temporaryImagePath, currentLocalImagePath,
                "temporary lock-screen image");

            var snapshot = new LockScreenRestoreSnapshot(
                Version: LockScreenRestoreSnapshot.CurrentVersion,
                PreviousMode: mode,
                PreviousSlideshowEnabled: slideshowEnabled,
                PreviousSpotlightEnabled: spotlightEnabled,
                PreviousImagePath: previousImagePath,
                PreviousImageSha256: previousImageHash,
                TemporaryImagePath: temporaryImagePath,
                TemporaryImageSha256: temporaryImageHash,
                RestoreAtUtc: restoreAtUtc,
                IsApplied: false,
                PreviousImageUnavailable: mode == LockScreenBackgroundMode.Picture
                    ? previousImagePath is null : bridgeImagePath is null,
                BridgeImagePath: bridgeImagePath,
                BridgeImageSha256: bridgeImageHash,
                BridgeImageSource: bridgeSource,
                CapturedImagePath: currentLocalImagePath,
                CapturedImageSha256: capturedImageHash);
            CleanupOrphanedManagedFiles(currentLocalImagePath, temporaryImagePath, previousImagePath, bridgeImagePath);
            Trace("snapshot", $"previousMode={mode} slideshowFlag={slideshowEnabled} spotlightFlag={spotlightEnabled} bridgeSource={bridgeSource} visual=unverified");
            return snapshot;
        }
        catch
        {
            DeleteCaptureFile(temporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix);
            DeleteCaptureFile(previousImagePath, LockScreenStatePaths.RestoreImagePrefix);
            DeleteCaptureFile(bridgeImagePath, LockScreenStatePaths.BridgeImagePrefix);
            throw;
        }
    }

    private (string? Path, string? Sha256) ReadSourceIdentity()
    {
        string? path = null;
        try
        {
            path = GetCurrentLocalImagePath();
            return (path, ComputeSha256(path));
        }
        catch (FileNotFoundException ex) { return (path ?? ex.FileName, null); }
        catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex)) { throw; }
        catch (Exception ex) when (IsVerificationFailure(ex)) { return (path, null); }
    }

    private bool IsKnownApplicationArtwork(string hash, string prayerHash)
    {
        if (hash == prayerHash || LockScreenBundledAssets.ReadKnownArtworkHashes().Contains(hash) ||
            _ownedHistory?.IsKnownApplicationImage(hash) == true || IsLegacyTemporaryHash(hash) ||
            Directory.EnumerateFiles(_directory, LockScreenStatePaths.TemporaryImagePrefix + "*")
                .Any(file => FileMatches(file, hash)))
            return true;
        string[] matchingRepairCopies = Directory.EnumerateFiles(_directory, LockScreenStatePaths.RepairImagePrefix + "*")
            .Where(file => FileMatches(file, hash)).ToArray();
        if (matchingRepairCopies.Length == 0) return false;
        // A repair copy named by valid user provenance is the user's own photo, not
        // application artwork. Refusing it blocked restoring a previous Picture image
        // that happened to share its bytes with an earlier user-selected repair copy.
        LockScreenRepairImageProvenance? provenance = null;
        try { provenance = new LockScreenRepairProvenanceStore(_directory).Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException) { }
        return matchingRepairCopies.Any(file =>
            !LockScreenRepairCopyPolicy.IsVerifiedUserCopy(file, hash, provenance));
    }

    private bool IsLegacyTemporaryHash(string hash)
    {
        string path = Path.Combine(_directory, "history-cleanup-hashes.json");
        if (!File.Exists(path)) return false;
        try
        {
            using FileStream file = File.OpenRead(path);
            return System.Text.Json.JsonSerializer.Deserialize<string[]>(file)?.Contains(hash, StringComparer.OrdinalIgnoreCase) == true;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>
    /// Captures a dynamic-mode image. The Windows stream is tried first, but the stock
    /// lock-screen fallback (<c>%WINDIR%\Web\Screen\img100.jpg</c>) is not the user's
    /// image: restoring it painted the lock screen blue until the next creative arrived.
    /// When the stream is unavailable or is that fallback, a read-only copy from the
    /// derived cache slots is used instead.
    /// </summary>
    /// <param name="mode">The dynamic mode active before capture.</param>
    /// <param name="prayerSha256">SHA-256 of the prayer image that is about to be applied.</param>
    /// <param name="cancellationToken">Token to cancel the stream read.</param>
    /// <returns>The managed bridge path, its hash, and the capture source.</returns>
    private async Task<(string Path, string Sha256, LockScreenBridgeSource Source)> CaptureDynamicBridgeAsync(
        LockScreenBackgroundMode mode, string prayerSha256, CancellationToken cancellationToken)
    {
        Exception? streamFailure = null;
        string capturePath = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(".capture"));
        try
        {
            try
            {
                string capturedHash;
                try
                {
                    capturedHash = await _native.CaptureImageStreamAsync(capturePath, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex))
                {
                    throw;
                }
                catch (Exception ex) when (ex is OperationCanceledException || IsBridgeCaptureFailure(ex))
                {
                    throw PreviousImageUnverified("stream-unavailable", ex);
                }

                if (string.IsNullOrWhiteSpace(capturedHash) || capturedHash.Length != 64 ||
                    !string.Equals(ComputeSha256(capturePath), capturedHash, StringComparison.OrdinalIgnoreCase))
                    throw PreviousImageUnverified("stream-hash-mismatch");
                if (string.Equals(capturedHash, prayerSha256, StringComparison.OrdinalIgnoreCase))
                    throw PreviousImageUnverified("prayer-hash");
                if (LockScreenWindowsDefaultImages.MatchesHash(capturedHash) ||
                    LockScreenWindowsDefaultImages.IsDefaultImagePath(ReadReportedImagePath()))
                    throw PreviousImageUnverified("stream-is-windows-default");
                if (!MatchesDynamicSource(mode, capturedHash))
                {
                    // Windows 11 23H2 leaves Creative\LandscapeAssetPath/PortraitAssetPath
                    // empty, so a Spotlight stream can never be corroborated against a
                    // registry path. The stream still comes from the Windows lock-screen
                    // API; only reject content this application produces itself.
                    if (IsKnownApplicationArtwork(capturedHash, prayerSha256))
                        throw PreviousImageUnverified("stream-is-application-artwork");
                    Trace("bridge-uncorroborated",
                        $"source=windows-stream mode={mode} visual=unverified");
                }

                string? extension = TryDetectImageExtension(capturePath);
                if (extension is null)
                    throw PreviousImageUnverified("stream-format-unsupported");
                string bridgePath = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(extension));
                File.Move(capturePath, bridgePath);
                Trace("bridge-capture", $"source=native-stream extension={extension} visual=unverified");
                return (bridgePath, capturedHash, LockScreenBridgeSource.NativeStream);
            }
            catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex)) { throw; }
            catch (Exception ex) when (ex is OperationCanceledException || IsBridgeCaptureFailure(ex))
            {
                streamFailure = ex;
                Trace("bridge-stream-skip", $"reason={ex.Message} mode={mode} visual=unverified");
            }
        }
        finally
        {
            TryDeleteFile(capturePath);
        }

        // The derived slots hold the image Windows was really showing. This path is
        // read-only: it never requests the cache write permission and never changes a slot.
        string? slotCopy = _cacheRepair?.TryCopyPreferredSlotImage(mode,
            hash => !LockScreenWindowsDefaultImages.MatchesHash(hash) &&
                !IsKnownApplicationArtwork(hash, prayerSha256),
            cancellationToken);
        if (slotCopy is not null)
        {
            string slotHash = ComputeSha256(slotCopy);
            string? slotExtension = TryDetectImageExtension(slotCopy);
            if (slotExtension is not null)
            {
                // The cache copy is written with a .jpg name before its format is known.
                // Rename it so the managed bridge keeps a truthful extension.
                if (!string.Equals(Path.GetExtension(slotCopy), slotExtension, StringComparison.OrdinalIgnoreCase))
                {
                    string renamed = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(slotExtension));
                    try
                    {
                        File.Move(slotCopy, renamed);
                        slotCopy = renamed;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        TryDeleteFile(slotCopy);
                        throw PreviousImageUnverified("slot-copy-rename", ex);
                    }
                }
                Trace("bridge-capture", $"source=cache-slot extension={slotExtension} visual=unverified");
                return (slotCopy, slotHash, LockScreenBridgeSource.CacheSlot);
            }
            TryDeleteFile(slotCopy);
        }

        throw PreviousImageUnverified("no-dynamic-source", streamFailure);
    }

    /// <summary>Reads the path Windows reports for the active image without throwing.</summary>
    /// <returns>Reported path, or null when it is unavailable.</returns>
    private string? ReadReportedImagePath()
    {
        try { return _native.GetCurrentLocalImagePath(); }
        catch (Exception ex) when (IsBridgeCaptureFailure(ex)) { return null; }
    }

    private LockScreenPreviousImageUnverifiedException PreviousImageUnverified(string reason, Exception? cause = null)
    {
        Trace("source-unverified", $"reason={reason} category={cause?.GetType().Name ?? "none"} visual=unverified");
        return new LockScreenPreviousImageUnverifiedException(cause);
    }

    private bool MatchesDynamicSource(LockScreenBackgroundMode mode, string hash)
    {
        try
        {
            if (mode == LockScreenBackgroundMode.Spotlight)
                return _native.MatchesSpotlightCreative(hash);

            string? path = GetCurrentLocalImagePath();
            return path is not null && !IsManagedCaptureSource(path) &&
                   string.Equals(ComputeSha256(path), hash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex))
        {
            throw;
        }
        catch (Exception ex) when (IsBridgeCaptureFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Returns true when a repair copy is proven to be the user's own photo.</summary>
    /// <param name="path">Current image path reported by Windows.</param>
    /// <param name="capturedHash">SHA-256 of that file, or null when unreadable.</param>
    private bool IsVerifiedUserRepairCopy(string? path, string? capturedHash)
    {
        if (path is null || capturedHash is null ||
            !LockScreenStatePaths.IsManagedFile(path, LockScreenStatePaths.RepairImagePrefix, _directory))
            return false;
        try
        {
            LockScreenRepairImageProvenance? provenance = new LockScreenRepairProvenanceStore(_directory).Load();
            return LockScreenRepairCopyPolicy.IsVerifiedUserCopy(path, capturedHash, provenance);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException)
        {
            // An unreadable record proves nothing; the repair copy stays unverified.
            return false;
        }
    }

    /// <summary>Returns true when the native image URI points at an application-managed file.</summary>
    /// <param name="currentImagePath">Current native image path, or null.</param>
    /// <returns>True for temporary, restore, or bridge files.</returns>
    private bool IsManagedCaptureSource(string? currentImagePath)
    {
        if (string.IsNullOrWhiteSpace(currentImagePath)) return false;
        return LockScreenStatePaths.IsManagedFile(currentImagePath,
                   LockScreenStatePaths.TemporaryImagePrefix, _directory) ||
               LockScreenStatePaths.IsManagedFile(currentImagePath,
                   LockScreenStatePaths.RestoreImagePrefix, _directory) ||
               LockScreenStatePaths.IsManagedFile(currentImagePath,
                   LockScreenStatePaths.BridgeImagePrefix, _directory) ||
               LockScreenStatePaths.IsManagedFile(currentImagePath,
                   LockScreenStatePaths.RepairImagePrefix, _directory);
    }

    /// <summary>Detects a supported image extension from the file header.</summary>
    /// <param name="path">Image file to inspect.</param>
    /// <returns>The extension, or null when the format is unsupported.</returns>
    private static string? TryDetectImageExtension(string path)
    {
        Span<byte> header = stackalloc byte[8];
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        int read = stream.Read(header);
        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return ".jpg";
        if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E &&
            header[3] == 0x47 && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A &&
            header[7] == 0x0A) return ".png";
        if (read >= 2 && header[0] == 0x42 && header[1] == 0x4D) return ".bmp";
        return null;
    }

    /// <summary>Identifies failures that make a capture or source unverifiable.</summary>
    /// <param name="exception">The capture exception.</param>
    /// <returns>True for native and IO failures; false for programming errors.</returns>
    private static bool IsBridgeCaptureFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException or InvalidDataException or
            InvalidOperationException or NotSupportedException or TimeoutException or
            System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException;

    /// <summary>Deletes a file created during the current capture attempt without checking the active URI.</summary>
    /// <param name="path">Managed file path, or null.</param>
    /// <param name="prefix">Required managed prefix.</param>
    private void DeleteCaptureFile(string? path, string prefix)
    {
        if (path is null || !LockScreenStatePaths.IsManagedFile(path, prefix, _directory)) return;
        if (TryDeleteFile(path)) return;
        _log?.Invoke("lock-screen.capture-cleanup", new IOException("A partial lock-screen capture file could not be deleted."));
    }

    /// <summary>Best-effort deletion of one file.</summary>
    /// <param name="path">File path, or null.</param>
    /// <returns>True when the file no longer exists.</returns>
    private static bool TryDeleteFile(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public async Task ApplyTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_native.IsSupported())
            throw new InvalidOperationException("The Windows user-profile lock-screen API is not supported.");
        if (!IsApplySourceUnchanged(snapshot))
            throw PreviousImageUnverified("source-changed-before-apply");
        if (!string.Equals(ComputeSha256(snapshot.TemporaryImagePath), snapshot.TemporaryImageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The temporary lock-screen image does not match its saved hash.");

        bool sourceChanged = false;
        bool SourceUnchanged()
        {
            sourceChanged = !IsApplySourceUnchanged(snapshot);
            return !sourceChanged;
        }
        try
        {
            await _native.SetImageAsync(snapshot.TemporaryImagePath, SourceUnchanged, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (sourceChanged)
        {
            throw PreviousImageUnverified("source-changed-at-apply", ex);
        }
        if (CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImage)
            throw new InvalidOperationException("Windows did not expose the newly selected lock-screen image for verification.");

        _native.WriteModeFlags(slideshowEnabled: 0, spotlightEnabled: 0,
            canWrite: () => CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage);
        (int actualSlideshow, int actualSpotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(actualSlideshow, actualSpotlight) != LockScreenBackgroundMode.Picture)
            throw new InvalidOperationException("Windows did not accept the temporary Picture mode for the lock screen.");
        if (CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImage)
            throw new InvalidOperationException("The temporary lock-screen image changed before verification completed.");
        // ACL repair can prompt for elevation and wait on the helper pipe. Keep it off
        // the dispatcher so the test/restore buttons and exit remain responsive.
        await Task.Run(() => RepairDerivedCache(snapshot, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public LockScreenImageOwnership CheckTemporaryImage(LockScreenRestoreSnapshot snapshot)
    {
        try
        {
            ValidateSnapshotPaths(snapshot);
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            return ClassifyImageOwnership(snapshot, TryGetCurrentLocalImagePath(),
                LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled));
        }
        catch (Exception ex) when (IsVerificationFailure(ex))
        {
            return LockScreenImageOwnership.Unknown;
        }
    }

    /// <summary>Classifies how the current image relates to a snapshot without touching global state.</summary>
    /// <param name="snapshot">The snapshot to classify against.</param>
    /// <param name="currentImagePath">Path of the currently exposed image, or null when unavailable.</param>
    /// <param name="currentMode">The currently resolved background mode.</param>
    /// <returns>The ownership classification.</returns>
    internal static LockScreenImageOwnership ClassifyImageOwnership(LockScreenRestoreSnapshot snapshot,
        string? currentImagePath, LockScreenBackgroundMode currentMode)
    {
        try
        {
            if (currentMode == LockScreenBackgroundMode.Unknown || string.IsNullOrWhiteSpace(currentImagePath) ||
                !File.Exists(currentImagePath))
                return LockScreenImageOwnership.Unknown;
            string currentHash = ComputeSha256(currentImagePath);

            if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion && snapshot.RestoreRequested &&
                (MatchesMosque(snapshot.MosqueImage) || MatchesMosque(snapshot.PendingMosqueImage)))
                return currentMode == LockScreenBackgroundMode.Picture
                    ? LockScreenImageOwnership.RestorationImage : LockScreenImageOwnership.DifferentImage;

            if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion && snapshot.RestoreRequested &&
                snapshot.ReplacementImagePath is not null && PathsEqual(currentImagePath, snapshot.ReplacementImagePath) &&
                string.Equals(currentHash, snapshot.ReplacementImageSha256, StringComparison.OrdinalIgnoreCase))
                return LockScreenImageOwnership.RestorationImage;

            // A bridge is classified before the temporary-file check: the prayer image may
            // already be gone, but the bridge still proves the dynamic mode was restored.
            if (snapshot.RestoreRequested && snapshot.PreviousMode is
                    (LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow) &&
                snapshot.Version >= 2 && !string.IsNullOrWhiteSpace(snapshot.BridgeImagePath) &&
                !string.IsNullOrWhiteSpace(snapshot.BridgeImageSha256) &&
                string.Equals(currentHash, snapshot.BridgeImageSha256, StringComparison.OrdinalIgnoreCase) &&
                (PathsEqual(currentImagePath, snapshot.BridgeImagePath) ||
                 (snapshot.ActiveBridgeImagePath is not null &&
                  PathsEqual(currentImagePath, snapshot.ActiveBridgeImagePath))))
                return LockScreenImageOwnership.BridgeImage;

            if (!File.Exists(snapshot.TemporaryImagePath) ||
                !string.Equals(ComputeSha256(snapshot.TemporaryImagePath), snapshot.TemporaryImageSha256, StringComparison.OrdinalIgnoreCase))
                return LockScreenImageOwnership.Unknown;
            if (snapshot.RestoreRequested && snapshot.PreviousImagePath is not null &&
                PathsEqual(currentImagePath, snapshot.PreviousImagePath) &&
                string.Equals(currentHash, snapshot.PreviousImageSha256, StringComparison.OrdinalIgnoreCase))
                return LockScreenImageOwnership.RestorationImage;
            if (PathsEqual(currentImagePath, snapshot.TemporaryImagePath) &&
                string.Equals(currentHash, snapshot.TemporaryImageSha256, StringComparison.OrdinalIgnoreCase))
            {
                return snapshot.IsApplied && !snapshot.RestoreRequested && currentMode != LockScreenBackgroundMode.Picture
                    ? LockScreenImageOwnership.TemporaryImageModeDrift
                    : LockScreenImageOwnership.TemporaryImage;
            }
            return LockScreenImageOwnership.DifferentImage;

            bool MatchesMosque(LockScreenMosqueImage? mosque) => mosque is not null &&
                PathsEqual(currentImagePath, mosque.Path) && currentHash == mosque.Sha256;
        }
        catch (Exception ex) when (IsVerificationFailure(ex))
        {
            return LockScreenImageOwnership.Unknown;
        }
    }

    /// <inheritdoc/>
    public async Task MaintainTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        if (!snapshot.IsApplied || snapshot.RestoreRequested ||
            CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImageModeDrift)
            throw new InvalidOperationException("Only confirmed mode drift on the active application-owned image may be repaired.");

        bool StillOwned() => CheckTemporaryImage(snapshot) is
            LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.TemporaryImageModeDrift;
        // Reapply only after verified mode drift, never on healthy ticks or a different source.
        await _native.SetImageAsync(snapshot.TemporaryImagePath, StillOwned, cancellationToken).ConfigureAwait(false);
        _native.WriteModeFlags(slideshowEnabled: 0, spotlightEnabled: 0, canWrite: StillOwned);
        if (CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImage)
            throw new InvalidOperationException("Windows did not confirm the maintained temporary Picture image.");
        await Task.Run(() => RepairDerivedCache(snapshot, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task RefreshTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        if (CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImage)
            throw new InvalidOperationException("Only a confirmed active application-owned image may be refreshed.");
        return Task.Run(() => RepairDerivedCache(snapshot, cancellationToken), cancellationToken);
    }

    /// <inheritdoc/>
    public Task RestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken) =>
        RestoreJournaledAsync(snapshot, _persistSnapshot ?? (_ => { }), cancellationToken);

    public async Task RestoreJournaledAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        TraceNativeState("restore-before", snapshot);

        if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
        {
            await RestoreCurrentAsync(snapshot, persist, cancellationToken).ConfigureAwait(false);
            return;
        }

        bool previousVerified = FileMatchesForRestore(snapshot.PreviousImagePath, snapshot.PreviousImageSha256);
        bool previousIsApplicationArtwork = previousVerified && snapshot.PreviousImageSha256 is { } previousHash &&
            IsKnownApplicationArtwork(previousHash, snapshot.TemporaryImageSha256);
        bool bridgeVerified = FileMatchesForRestore(snapshot.BridgeImagePath, snapshot.BridgeImageSha256);
        bool bridgeIsApplicationArtwork = bridgeVerified && snapshot.BridgeImageSha256 is { } bridgeHash &&
            IsKnownApplicationArtwork(bridgeHash, snapshot.TemporaryImageSha256);
        LockScreenLegacyRestoreDecision legacyDecision = LockScreenRestoreSourcePolicy.DecideLegacyRestore(
            snapshot.Version, snapshot.PreviousMode,
            previousVerified, previousIsApplicationArtwork,
            bridgeVerified, bridgeIsApplicationArtwork,
            snapshot.BridgeImageSource);
        LockScreenRestoreSnapshot finalSnapshot = legacyDecision switch
        {
            LockScreenLegacyRestoreDecision.RestorePicture =>
                await RestorePictureAsync(snapshot, persist, cancellationToken).ConfigureAwait(false),
            LockScreenLegacyRestoreDecision.RestoreNativeBridge =>
                await RestoreDynamicBridgeAsync(snapshot, persist, cancellationToken).ConfigureAwait(false),
            LockScreenLegacyRestoreDecision.RestoreModeOnly =>
                RestoreLegacyDynamicMode(snapshot),
            _ => throw new LockScreenPreviousImageUnverifiedException()
        };

        if (!IsRestored(finalSnapshot))
            throw new InvalidOperationException("The previous lock-screen mode or image could not be verified after restoration.");
        TraceNativeState("restore-after", finalSnapshot);
    }

    public async Task<bool> ShowExpiryMosqueAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, DateTimeOffset? expiryTickUtc, CancellationToken cancellationToken)
    {
        if (snapshot.Version != LockScreenRestoreSnapshot.CurrentVersion || snapshot.DynamicModeRestoreStarted ||
            snapshot.ReplacementImagePath is not null) return false;
        ValidateSnapshotPaths(snapshot);

        LockScreenMosqueImage? current = snapshot.MosqueImage;
        LockScreenMosqueImage? candidate = snapshot.PendingMosqueImage;
        bool? locked = _readSessionLocked();
        if (locked != true || !expiryTickUtc.HasValue)
            return locked != false && (current is not null || candidate is not null);

        DateTimeOffset nowUtc = expiryTickUtc.Value;
        if (current is not null)
        {
            snapshot = await CleanupAfterMosqueSelectedAsync(snapshot, persist, cancellationToken).ConfigureAwait(false);
            if (snapshot.NextMosqueAtUtc is not { } next || nowUtc < next) return true;
        }

        // Retain both identities until the new URI and stream agree. A crash after the
        // setter can resume verification without mistaking the new photo for a user edit.
        string prefix = snapshot.PreviousMode == LockScreenBackgroundMode.Picture
            ? LockScreenStatePaths.RestoreImagePrefix : LockScreenStatePaths.BridgeImagePrefix;
        if (candidate is null)
        {
            string? resource;
            string[] remaining;
            if (current is null)
            {
                resource = LockScreenBundledAssets.IsMosqueResource(snapshot.FallbackMosqueResource)
                    ? snapshot.FallbackMosqueResource : PickFallbackMosque();
                remaining = LockScreenBundledAssets.ShuffleMosques(resource, includePrevious: false);
            }
            else
            {
                string[] round = snapshot.RemainingMosqueResources is { } saved
                    ? saved.Where(name => name != current.Resource && LockScreenBundledAssets.IsMosqueResource(name)).Distinct().ToArray()
                    : LockScreenBundledAssets.ShuffleMosques(current.Resource, includePrevious: false);
                if (round.Length == 0) round = LockScreenBundledAssets.ShuffleMosques(current.Resource, includePrevious: true);
                resource = round.FirstOrDefault();
                remaining = round.Skip(1).ToArray();
            }
            string path = Path.Combine(_directory, snapshot.PreviousMode == LockScreenBackgroundMode.Picture
                ? LockScreenStatePaths.NewRestoreImageName(".jpg") : LockScreenStatePaths.NewBridgeImageName(".jpg"));
            try
            {
                WriteMosque(path, resource);
                candidate = new LockScreenMosqueImage(path, ComputeSha256(path), resource);
                snapshot = snapshot with { PendingMosqueImage = candidate, RemainingMosqueResources = remaining };
                persist(snapshot);
            }
            catch
            {
                TryDeleteFile(path);
                throw;
            }
        }

        bool Selected() => _native.ReadModeFlags() == (0, 0) && IsCurrentImage(candidate.Path, candidate.Sha256);
        if (current is null && _ownedHistory is not null &&
            (CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage || Selected()))
            await Task.Run(() => _ownedHistory.Remember(snapshot.TemporaryImagePath, snapshot.TemporaryImageSha256,
                snapshot, cancellationToken), cancellationToken).ConfigureAwait(false);

        bool CanSelect() => _readSessionLocked() == true && _native.ReadModeFlags() == (0, 0) &&
            FileMatches(candidate.Path, candidate.Sha256) && (current is null
                ? CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage
                : IsCurrentImage(current.Path, current.Sha256));
        string? renderedHash = null;
        // The lease journals the cache slot Windows repaints for this photo. Without
        // that identity the app cannot tell a refreshed mosque variant from a leftover
        // picture in the same slot, which is what made earlier rotations show user images.
        Dictionary<string, DateTime>? cacheBefore = null;
        try
        {
            if (!Selected() && CanSelect())
            {
                cacheBefore = ReadCacheMasterTimes(cancellationToken);
                await SetReplacementAsync(candidate.Path, CanSelect, Selected, cancellationToken).ConfigureAwait(false);
            }
            if (Selected())
            {
                renderedHash = await VerifyMosqueStreamAsync(candidate, cancellationToken).ConfigureAwait(false);
                if (renderedHash is null && current is not null)
                {
                    // Give a newly selected URI a moment to reach the Windows image stream.
                    await Task.Delay(750, cancellationToken).ConfigureAwait(false);
                    if (Selected() && _readSessionLocked() == true)
                        renderedHash = await VerifyMosqueStreamAsync(candidate, cancellationToken).ConfigureAwait(false);
                }
                if (!Selected()) renderedHash = null;
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            (IsVerificationFailure(ex) || ex is InvalidDataException or TimeoutException))
        {
            _log?.Invoke("lock-screen.mosque-selection", ex);
        }

        if (renderedHash is not null)
        {
            candidate = candidate with { RenderedSha256 = renderedHash };
            string[]? cacheSlots = DetectMosqueCacheSlots(cacheBefore, candidate, cancellationToken);
            // null means the cache could not be inspected (isolated tests or a locked
            // tree). An empty list means it was inspected and no slot was repainted:
            // the stream confirms the URI but the screen may still render a stale slot,
            // so the lease stops rotating and holds this mosque.
            bool cacheProven = cacheSlots is { Length: > 0 };
            snapshot = snapshot with
            {
                MosqueImage = candidate,
                PendingMosqueImage = null,
                NextMosqueAtUtc = cacheProven ? nowUtc.AddSeconds(30) : null,
                MosqueCacheSlots = cacheSlots is { Length: > 0 } ? cacheSlots : null
            };
            persist(snapshot);
            if (candidate.Resource is { } resource) RememberFallbackMosque(resource);
            DeleteManagedFile(current?.Path, prefix);
            await CleanupAfterMosqueSelectedAsync(snapshot, persist, cancellationToken).ConfigureAwait(false);
            Trace("mosque-selected", $"image={candidate.Resource} remaining={snapshot.RemainingMosqueResources?.Length} " +
                $"slots={string.Join(",", cacheSlots ?? [])} verification=uri-and-stream visual=unverified");
            if (!cacheProven)
                Trace("mosque-rotation-stopped", "reason=cache-unproven visual=unverified");
        }
        else if (current is not null)
        {
            persist(snapshot with { NextMosqueAtUtc = null });
            Trace("mosque-rotation-stopped", "reason=unconfirmed visual=unverified");
        }
        return true;
    }

    public Task RetryInactiveHistoryAsync(CancellationToken cancellationToken) =>
        _ownedHistory is not null && _readSessionLocked() == false
            ? Task.Run(() => _ownedHistory.Retry(null, cancellationToken), cancellationToken)
            : Task.CompletedTask;

    /// <summary>Records the master write time of every cache slot, or null when the cache is unreadable.</summary>
    /// <param name="cancellationToken">Token to cancel the enumeration.</param>
    private Dictionary<string, DateTime>? ReadCacheMasterTimes(CancellationToken cancellationToken)
    {
        try
        {
            string root = _readCacheRoot();
            if (!Directory.Exists(root)) return null;
            var masters = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (string directory in Directory.EnumerateDirectories(root, "LockScreen_*",
                         SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string master = Path.Combine(directory, LockScreenCacheAccess.MainImageFileName);
                try
                {
                    if (File.Exists(master)) masters[Path.GetFileName(directory)] = File.GetLastWriteTimeUtc(master);
                }
                catch (Exception ex) when (IsVerificationFailure(ex)) { }
            }
            return masters;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log?.Invoke("lock-screen.mosque-cache-read", ex);
            return null;
        }
    }

    /// <summary>
    /// Finds the cache slots Windows repainted for this mosque. Returns null when the
    /// cache cannot be inspected and an empty array when it was inspected but no slot
    /// carries the mosque.
    /// </summary>
    private string[]? DetectMosqueCacheSlots(IReadOnlyDictionary<string, DateTime>? before,
        LockScreenMosqueImage mosque, CancellationToken cancellationToken)
    {
        try
        {
            string root = _readCacheRoot();
            if (!Directory.Exists(root)) return null;
            DateTime created = File.GetCreationTimeUtc(mosque.Path);
            var slots = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            bool anySlot = false;
            foreach (string directory in Directory.EnumerateDirectories(root, "LockScreen_*",
                         SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = Path.GetFileName(directory);
                if (name.Equals(LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase)) continue;
                anySlot = true;
                string master = Path.Combine(directory, LockScreenCacheAccess.MainImageFileName);
                try
                {
                    if (!File.Exists(master)) continue;
                    DateTime write = File.GetLastWriteTimeUtc(master);
                    bool changed = write > created &&
                        (before is null || !before.TryGetValue(name, out DateTime previous) || write > previous);
                    string masterHash = ComputeSha256(master);
                    bool content = LockScreenCacheProofPolicy.IsMosqueContent(
                        masterHash, mosque.Sha256, mosque.RenderedSha256,
                        MatchesReencodedImage(mosque.Path, master, cancellationToken));
                    // When a before-snapshot is available, the timestamp change narrows
                    // the candidate to the slot Windows repainted. It never replaces the
                    // mandatory positive content proof.
                    if (content && (before is null || changed)) slots.Add(name);
                }
                catch (Exception ex) when (IsVerificationFailure(ex) || ex is InvalidDataException or FormatException) { }
            }
            // An empty cache tree means Windows has not written any slot yet, so the
            // absence of a match proves nothing. Report "not inspectable" instead.
            return anySlot ? slots.ToArray() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log?.Invoke("lock-screen.mosque-cache-proof", ex);
            return null;
        }
    }

    private async Task<string?> VerifyMosqueStreamAsync(LockScreenMosqueImage mosque, CancellationToken cancellationToken)
    {
        string hash = await _native.ReadImageStreamHashAsync(cancellationToken).ConfigureAwait(false);
        if (hash == mosque.Sha256) return hash;

        // Windows can encode a new JPEG for the stream while OriginalImageFile still
        // points at the unmodified source. Require the same dimensions and close pixels.
        string capture = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(".jpg"));
        try
        {
            string capturedHash = await _native.CaptureImageStreamAsync(capture, cancellationToken).ConfigureAwait(false);
            return capturedHash == hash && MatchesReencodedImage(mosque.Path, capture, cancellationToken) ? hash : null;
        }
        finally { TryDeleteFile(capture); }
    }

    internal static bool MatchesReencodedImage(string sourcePath, string renderedPath, CancellationToken cancellationToken)
    {
        using FileStream sourceStream = File.OpenRead(sourcePath);
        using FileStream renderedStream = File.OpenRead(renderedPath);
        BitmapSource source = Decode(sourceStream);
        BitmapSource rendered = Decode(renderedStream);
        int width = source.PixelWidth, height = source.PixelHeight;
        if (rendered.PixelWidth != width || rendered.PixelHeight != height || (long)width * height > 16_000_000)
            return false;

        const int RowsPerRead = 16;
        int stride = width * 3;
        var sourcePixels = new byte[stride * RowsPerRead];
        var renderedPixels = new byte[sourcePixels.Length];
        long channels = (long)stride * height;
        long totalDifference = 0, largeDifferences = 0;
        for (int top = 0; top < height; top += RowsPerRead)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rows = Math.Min(RowsPerRead, height - top);
            var region = new Int32Rect(0, top, width, rows);
            source.CopyPixels(region, sourcePixels, stride, 0);
            rendered.CopyPixels(region, renderedPixels, stride, 0);
            for (int i = 0; i < stride * rows; i++)
            {
                int difference = Math.Abs(sourcePixels[i] - renderedPixels[i]);
                totalDifference += difference;
                if (difference > 20) largeDifferences++;
            }
            if (totalDifference > channels * 3 || largeDifferences > channels / 100) return false;
        }
        return true;

        static BitmapSource Decode(Stream stream)
        {
            BitmapFrame frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnDemand).Frames[0];
            return frame.Format == PixelFormats.Rgb24 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Rgb24, null, 0);
        }
    }

    private Task<LockScreenRestoreSnapshot> CleanupAfterMosqueSelectedAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            if (snapshot.MosqueImage is not { } mosque) return snapshot;
            bool StillSelected() => _native.ReadModeFlags() == (0, 0) && IsCurrentImage(mosque.Path, mosque.Sha256);
            if (mosque.RenderedSha256 is not null && _cacheRepair is not null)
            {
                try
                {
                    _cacheRepair.RefreshMosqueVariants(snapshot, mosque, StillSelected, cancellationToken,
                        snapshot.MosqueCacheSlots);
                }
                catch (Exception ex) when (IsVerificationFailure(ex) || ex is InvalidDataException or FormatException)
                {
                    _log?.Invoke("lock-screen.mosque-variants", ex);
                }
            }
            if (snapshot.CacheBackups.Count != 0 && StillSelected())
            {
                CompleteRecovery(snapshot);
                // Recovery is complete. Retire the entries before deleting any reused app slot,
                // otherwise a later restore tick could recreate the backed-up files in that slot.
                LockScreenRestoreSnapshot recovered = snapshot with { CacheBackups = [] };
                persist(recovered);
                _cacheRepair?.Cleanup(snapshot);
                snapshot = recovered;
            }
            _ownedHistory?.Remember(mosque.Path, mosque.RenderedSha256 ?? mosque.Sha256, snapshot, cancellationToken,
                confirmedMosque: mosque.RenderedSha256 is not null);
            _ownedHistory?.Retry(snapshot, cancellationToken, protectTemporary: false);
            return snapshot;
        }, cancellationToken);

    private async Task RestoreCurrentAsync(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        CancellationToken cancellationToken)
    {
        bool picture = snapshot.PreviousMode == LockScreenBackgroundMode.Picture;
        bool mosquePhase = snapshot.MosqueImage is not null || snapshot.PendingMosqueImage is not null;
        bool CanFinalize() => !mosquePhase || _readSessionLocked() == false;
        if (!CanFinalize()) return;
        bool StillOwned() => CheckTemporaryImage(snapshot) is
            LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage;

        if (_ownedHistory is not null && CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage)
            await Task.Run(() => _ownedHistory.Remember(snapshot.TemporaryImagePath, snapshot.TemporaryImageSha256,
                snapshot, cancellationToken), cancellationToken).ConfigureAwait(false);

        // If expiry already entered the mosque phase, hand the verified dynamic
        // original back to Windows. Unlocked expiry still restores the mode directly.
        // Every restore selects a proven user-owned image before any mode flag is
        // written; otherwise the prayer image stays in the Windows Picture source and
        // surfaces again the next time the user opens Picture or Slideshow.
        if (snapshot.ReplacementImagePath is null ||
            !FileMatchesForRestore(snapshot.ReplacementImagePath, snapshot.ReplacementImageSha256))
        {
            bool previousVerified = FileMatchesForRestore(snapshot.PreviousImagePath, snapshot.PreviousImageSha256);
            bool previousIsArtwork = previousVerified && snapshot.PreviousImageSha256 is { } previousHash &&
                IsKnownApplicationArtwork(previousHash, snapshot.TemporaryImageSha256);
            bool bridgeVerified = FileMatchesForRestore(snapshot.BridgeImagePath, snapshot.BridgeImageSha256);
            bool bridgeIsArtwork = bridgeVerified && snapshot.BridgeImageSha256 is { } bridgeHash &&
                IsKnownApplicationArtwork(bridgeHash, snapshot.TemporaryImageSha256);
            LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
                snapshot.PreviousImagePath, snapshot.PreviousImageSha256, previousVerified, previousIsArtwork,
                snapshot.BridgeImagePath, snapshot.BridgeImageSha256, bridgeVerified, bridgeIsArtwork,
                snapshot.BridgeImageSource);
            string? source = decision.Path;
            string role = decision.Role switch
            {
                LockScreenRestoreSourceRole.Original => "original",
                LockScreenRestoreSourceRole.WindowsFallback => "windows-fallback",
                LockScreenRestoreSourceRole.Bridge => "bridge",
                _ => "none"
            };
            string? expected = decision.Sha256;

            // Application artwork (prayer render, bundled mosque, repair copy) is never a
            // restore target. When nothing user-owned remains, keep the current image and
            // block the journal instead of painting app artwork over the lock screen.
            if (!decision.HasVerifiedSource || source is null || expected is null)
            {
                Trace("restore-picture-source", $"owned=no mode={snapshot.PreviousMode} " +
                    $"path={(snapshot.PreviousImagePath is null ? "none" : Path.GetFileName(snapshot.PreviousImagePath))} " +
                    "visual=unverified");
                Trace("restore-skip", $"reason={LockScreenRestoreStatus.BlockedNoVerifiedSource} " +
                    $"mode={snapshot.PreviousMode} visual=unverified");
                throw new LockScreenPreviousImageUnverifiedException();
            }

            string extension = Path.GetExtension(source);
            if (string.IsNullOrWhiteSpace(extension)) extension = ".jpg";
            string name = picture ? LockScreenStatePaths.NewRestoreImageName(extension)
                : LockScreenStatePaths.NewBridgeImageName(extension);
            string path = Path.Combine(_directory, name);
            try
            {
                CopyAndVerify(source, path);
                string hash = ComputeSha256(path);
                if (!string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The selected lock-screen backup changed before restoration.");
                LockScreenRestoreSnapshot updated = snapshot with { ReplacementImagePath = path, ReplacementImageSha256 = hash };
                persist(updated);
                snapshot = updated;
            }
            catch (LockScreenImageIntegrityException ex)
            {
                TryDeleteFile(path);
                Trace("restore-skip", $"reason=copy-integrity owned=yes visual=unverified");
                throw new LockScreenPreviousImageUnverifiedException(ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDeleteFile(path);
                Trace("restore-retry", $"reason=copy-{ex.GetType().Name} owned=yes visual=unverified");
                throw;
            }
            catch (Exception ex) when (IsBridgeCaptureFailure(ex))
            {
                TryDeleteFile(path);
                Trace("restore-skip", $"reason=copy-{ex.GetType().Name} owned=yes visual=unverified");
                throw new LockScreenPreviousImageUnverifiedException(ex);
            }
            catch
            {
                TryDeleteFile(path);
                throw;
            }
            Trace("restore-picture-source", $"owned=yes role={role} " +
                $"path={Path.GetFileName(path)} visual=unverified");
        }

        if (!IsReplacementActive(snapshot))
        {
            // Keep the proven Picture repaint sequence for saved originals.
            if (FileMatchesForRestore(snapshot.PreviousImagePath, snapshot.PreviousImageSha256) &&
                snapshot.PreviousImageSha256 == snapshot.ReplacementImageSha256 &&
                CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage)
            {
                await _native.SetImageAsync(snapshot.PreviousImagePath!, () => CanFinalize() && StillOwned(), cancellationToken).ConfigureAwait(false);
                _native.WriteModeFlags(0, 0, canWrite: () => CanFinalize() && StillOwned());
            }
            // Once the replacement is selected the temporary prayer image is no longer the
            // active source, so the write guard follows the replacement instead.
            await SetReplacementAsync(snapshot.ReplacementImagePath!,
                () => CanFinalize() && (IsReplacementActive(snapshot) || StillOwned()),
                () => IsReplacementActive(snapshot), cancellationToken).ConfigureAwait(false);
            if (!IsReplacementActive(snapshot))
                throw new InvalidOperationException("Windows did not confirm the replacement lock-screen image.");
        }

        if (_ownedHistory is not null)
        {
            // The replacement is always the user's own image, so only the derived cache
            // needs retrying; the replacement itself is never remembered as app artwork.
            await Task.Run(() => _ownedHistory.Retry(snapshot with { MosqueImage = null, PendingMosqueImage = null },
                cancellationToken, protectTemporary: false), cancellationToken).ConfigureAwait(false);
        }

        if (!picture && _readSessionLocked() != false)
        {
            if (_native.ReadModeFlags() != (0, 0))
                _native.WriteModeFlags(0, 0, canWrite: () => IsReplacementActive(snapshot));
            TraceNativeState("restore-waiting-for-unlock", snapshot);
            return;
        }

        if (!picture)
        {
            if (!IsReplacementActive(snapshot) && !StillOwned())
                throw new InvalidOperationException("Windows selected a different lock-screen source.");
            if (_readSessionLocked() != false) return;
            snapshot = snapshot with { DynamicModeRestoreStarted = true };
            persist(snapshot);
        }
        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
            canWrite: () => CanFinalize() && (picture || _readSessionLocked() == false) &&
                (IsReplacementActive(snapshot) || StillOwned()));
        if (!IsRestored(snapshot))
            throw new InvalidOperationException("Windows did not confirm restoration of the original lock-screen mode.");
        // Slots Windows repainted for the restored image can still carry older mosque
        // derivatives at other resolutions. Re-encode them from their own master; no
        // slot without that master is touched and nothing is deleted.
        ReconcileRestoredVariants(snapshot);
        if (!picture && _ownedHistory is not null)
            await Task.Run(() => _ownedHistory.Retry(snapshot, cancellationToken, protectTemporary: false),
                cancellationToken).ConfigureAwait(false);
        TraceNativeState("restore-after", snapshot);
    }

    private void ReconcileRestoredVariants(LockScreenRestoreSnapshot snapshot)
    {
        if (_cacheRepair is null || !_cacheRepairEnabled() || snapshot.ReplacementImageSha256 is not { Length: 64 } restored)
            return;
        try
        {
            _cacheRepair.ReconcileVariantsForMaster(snapshot, restored, () => IsRestored(snapshot), CancellationToken.None);
        }
        catch (Exception ex) when (IsVerificationFailure(ex) || ex is InvalidDataException or FormatException)
        {
            _log?.Invoke("lock-screen.restore-variants", ex);
        }
    }

    private async Task SetReplacementAsync(string path, Func<bool> canWrite, Func<bool> selected, CancellationToken cancellationToken)
    {
        try { await _native.SetImageForRestoreAsync(path, canWrite, cancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException) when (canWrite() && !selected())
        {
            await _native.SetImageAsync(path, canWrite, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void WriteMosque(string path, string? resource)
    {
        using Stream mosque = LockScreenBundledAssets.OpenFallbackMosque(resource);
        using FileStream copy = new(path, FileMode.CreateNew, FileAccess.Write);
        mosque.CopyTo(copy);
    }

    private bool IsReplacementActive(LockScreenRestoreSnapshot snapshot) =>
        IsCurrentImage(snapshot.ReplacementImagePath, snapshot.ReplacementImageSha256);

    private bool IsCurrentImage(string? path, string? sha256)
    {
        string? current = TryGetCurrentLocalImagePath();
        return current is not null && path is not null && PathsEqual(current, path) && FileMatches(current, sha256);
    }

    private static bool FileMatches(string? path, string? sha256)
    {
        try { return path is not null && sha256 is not null && ComputeSha256(path) == sha256; }
        catch (Exception ex) when (IsVerificationFailure(ex)) { return false; }
    }

    private static bool FileMatchesForRestore(string? path, string? sha256) =>
        LockScreenRestoreFileVerifier.MatchesForRestore(path, sha256, ComputeSha256);

    /// <summary>Restores a Picture-mode backup through a fresh managed copy.</summary>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The snapshot with the active restore path recorded.</returns>
    private async Task<LockScreenRestoreSnapshot> RestorePictureAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
    {
        string previousImagePath = snapshot.PreviousImagePath ??
            throw new InvalidDataException("The previous Picture-mode image backup is missing.");
        if (!File.Exists(previousImagePath) ||
            !string.Equals(ComputeSha256(previousImagePath), snapshot.PreviousImageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The previous Picture-mode image backup failed validation.");

        await _native.SetImageAsync(previousImagePath,
            () => CheckTemporaryImage(snapshot) is LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage,
            cancellationToken).ConfigureAwait(false);
        if (!CurrentImageMatches(snapshot.PreviousImageSha256))
            throw new InvalidOperationException("Windows did not confirm restoration of the previous Picture-mode image.");

        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
            canWrite: () => CheckTemporaryImage(snapshot) is
                LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage);

        // TrySetLockScreenImageAsync requires a different file name on replacement.
        // Prepare a fresh managed copy and persist it before the setter so a failed
        // attempt remains classifiable and retryable by the normal ownership rules.
        if (CheckTemporaryImage(snapshot) is not
            (LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage))
            throw new InvalidOperationException("The lock-screen source changed before the fresh restore copy was prepared.");
        LockScreenRestoreSnapshot finalSnapshot = PrepareRepaintCopy(snapshot, persist);
        try
        {
            await _native.SetImageForRestoreAsync(finalSnapshot.PreviousImagePath!,
                () => CheckTemporaryImage(snapshot) is
                    LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Some Windows sessions reject the replacement setter even though the file
            // is valid. The file setter is the supported fallback for the same fresh copy.
            await _native.SetImageAsync(finalSnapshot.PreviousImagePath!,
                () => CheckTemporaryImage(snapshot) is
                    LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage,
                cancellationToken).ConfigureAwait(false);
        }
        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
            canWrite: () => CheckTemporaryImage(finalSnapshot) is
                LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage);
        return finalSnapshot;
    }

    /// <summary>Restores a version 1 dynamic journal by mode only.</summary>
    /// <param name="snapshot">The legacy snapshot to restore.</param>
    /// <returns>The unchanged snapshot.</returns>
    private LockScreenRestoreSnapshot RestoreLegacyDynamicMode(LockScreenRestoreSnapshot snapshot)
    {
        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
            canWrite: () => CheckTemporaryImage(snapshot) is
                LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.RestorationImage);
        return snapshot;
    }

    /// <inheritdoc/>
    public Task<bool> TryRestoreDynamicModeAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        if (snapshot.PreviousMode is not (LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow))
            return Task.FromResult(false);

        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if ((slideshow, spotlight) != (snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled))
        {
            // Record the intent before the flags change so a crash mid-write is retried
            // instead of being mistaken for a user edit.
            LockScreenRestoreSnapshot requested = snapshot with { RestoreRequested = true, DynamicModeRestoreStarted = true };
            persist(requested);
            Trace("restore-mode-only", $"mode={snapshot.PreviousMode} phase=write visual=unverified");
            _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
                canWrite: () => CheckTemporaryImage(snapshot) is
                    LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.TemporaryImageModeDrift);
            (slideshow, spotlight) = _native.ReadModeFlags();
        }

        bool confirmed = (slideshow, spotlight) ==
                             (snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled) &&
                         LockScreenModeLogic.Resolve(slideshow, spotlight) == snapshot.PreviousMode;
        Trace("restore-mode-only",
            $"mode={snapshot.PreviousMode} slideshowFlag={slideshow} spotlightFlag={spotlight} " +
            $"confirmed={confirmed} visual=unverified");
        return Task.FromResult(confirmed);
    }

    /// <summary>Sets the captured bridge image, then restores the original dynamic mode flags.</summary>
    /// <param name="snapshot">The version 2 snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The snapshot with the active bridge path recorded.</returns>
    private async Task<LockScreenRestoreSnapshot> RestoreDynamicBridgeAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
    {
        string bridgePath = snapshot.BridgeImagePath!;
        if (!File.Exists(bridgePath) ||
            !string.Equals(ComputeSha256(bridgePath), snapshot.BridgeImageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The captured lock-screen bridge image failed validation.");

        LockScreenRestoreSnapshot working = snapshot;
        LockScreenImageOwnership ownership = CheckTemporaryImage(working);
        if (ownership == LockScreenImageOwnership.BridgeImage)
        {
            // The bridge was already selected before a crash. Keep it and finish the flags.
        }
        else if (ownership == LockScreenImageOwnership.TemporaryImage)
        {
            working = PrepareBridgeRepaintCopy(working, persist);
            try
            {
                await _native.SetImageForRestoreAsync(working.ActiveBridgeImagePath!,
                    () => CheckTemporaryImage(working) is
                        LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.BridgeImage,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                await _native.SetImageAsync(working.ActiveBridgeImagePath!,
                    () => CheckTemporaryImage(working) is
                        LockScreenImageOwnership.TemporaryImage or LockScreenImageOwnership.BridgeImage,
                    cancellationToken).ConfigureAwait(false);
            }
            if (CheckTemporaryImage(working) != LockScreenImageOwnership.BridgeImage)
                throw new InvalidOperationException("Windows did not expose the selected bridge image for verification.");
        }
        else
        {
            throw new InvalidOperationException(
                "The lock-screen source changed before the bridge image could be restored.");
        }

        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,
            canWrite: () => CheckTemporaryImage(working) == LockScreenImageOwnership.BridgeImage);
        return working;
    }

    /// <inheritdoc/>
    public async Task ForceRestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        await RestoreJournaledAsync(snapshot, _persistSnapshot ?? (_ => { }), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public bool IsRestored(LockScreenRestoreSnapshot snapshot)
    {
        try
        {
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            if (slideshowEnabled != snapshot.PreviousSlideshowEnabled || spotlightEnabled != snapshot.PreviousSpotlightEnabled ||
                LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) != snapshot.PreviousMode)
                return false;

            if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture)
                return snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion
                    ? snapshot.RestoreRequested && IsReplacementActive(snapshot)
                    : CurrentImageMatches(snapshot.PreviousImageSha256);

            if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
                // The bridge must have been selected before the dynamic flags were written.
                // A null replacement means no user-owned source was ever proven, so matching
                // flags alone can still hide the prayer image in the Picture source.
                return snapshot.RestoreRequested && snapshot.DynamicModeRestoreStarted &&
                       snapshot.ReplacementImagePath is not null;

            // Version 1 journals remain mode-only for compatibility. A version 2
            // dynamic journal must also prove the bridge or an external source is
            // active: matching flags alone can still leave the prayer image visible.
            if (snapshot.Version < 2 || snapshot.BridgeImagePath is null)
                return true;

            string? currentImagePath = TryGetCurrentLocalImagePath();
            if (currentImagePath is null)
            {
                // Windows can stop exposing the Picture URI once the dynamic flags are
                // back. That only proves restoration after this journal's restore has
                // set and verified the bridge (RestoreRequested); before that, matching
                // flags can still hide the prayer image in the Picture slot.
                return snapshot.RestoreRequested;
            }
            LockScreenImageOwnership ownership =
                ClassifyImageOwnership(snapshot, currentImagePath, snapshot.PreviousMode);
            return ownership is LockScreenImageOwnership.BridgeImage or LockScreenImageOwnership.DifferentImage;
        }
        catch (Exception ex) when (IsVerificationFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Confirms the lock-screen source still matches the captured state before a first apply.</summary>
    /// <param name="snapshot">Snapshot captured immediately before apply.</param>
    /// <returns>True when the captured Picture source or dynamic mode is still current.</returns>
    private bool IsApplySourceUnchanged(LockScreenRestoreSnapshot snapshot)
    {
        if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
        {
            if (_native.ReadModeFlags() != (snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled))
                return false;
            if (snapshot.BridgeImageSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.CacheSlot)
                return IsDynamicApplySourceUnchanged(snapshot);

            (string? path, string? hash) = ReadSourceIdentity();
            return (path is null ? snapshot.CapturedImagePath is null :
                   snapshot.CapturedImagePath is not null && PathsEqual(path, snapshot.CapturedImagePath)) &&
                   string.Equals(hash, snapshot.CapturedImageSha256, StringComparison.OrdinalIgnoreCase) &&
                   (snapshot.PreviousImageSha256 is null || snapshot.PreviousImageSha256 == hash);
        }
        return snapshot.PreviousMode == LockScreenBackgroundMode.Picture
            ? !snapshot.PreviousImageUnavailable && IsRestored(snapshot)
            : IsDynamicApplySourceUnchanged(snapshot);
    }

    /// <summary>Confirms that the captured dynamic mode and its verified source are still current.</summary>
    /// <param name="snapshot">Snapshot captured immediately before apply.</param>
    /// <returns>True when the dynamic mode and source still match the capture.</returns>
    private bool IsDynamicApplySourceUnchanged(LockScreenRestoreSnapshot snapshot)
    {
        if (snapshot.RestoreRequested ||
            snapshot.PreviousMode is not (LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow))
            return false;
        try
        {
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            if (slideshowEnabled != snapshot.PreviousSlideshowEnabled ||
                spotlightEnabled != snapshot.PreviousSpotlightEnabled ||
                LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) != snapshot.PreviousMode ||
                snapshot.BridgeImageSha256 is not { } hash)
                return false;
            // A native-stream or cache-slot bridge keeps its own captured copy. The
            // Windows source it came from may stay unreadable (Spotlight on 23H2 exposes
            // no asset path), so the stored copy is what has to remain intact before the
            // image is replaced.
            if (snapshot.BridgeImageSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.CacheSlot)
                return FileMatchesForRestore(snapshot.BridgeImagePath, hash) ||
                       FileMatchesForRestore(snapshot.ActiveBridgeImagePath, hash);
            return MatchesDynamicSource(snapshot.PreviousMode, hash);
        }
        catch (Exception ex) when (IsVerificationFailure(ex))
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public void CompleteRecovery(LockScreenRestoreSnapshot snapshot)
    {
        ValidateSnapshotPaths(snapshot);
        _cacheRepair?.Restore(snapshot, CancellationToken.None);
    }

    /// <inheritdoc/>
    public void Cleanup(LockScreenRestoreSnapshot snapshot)
    {
        string prefix = snapshot.PreviousMode == LockScreenBackgroundMode.Picture
            ? LockScreenStatePaths.RestoreImagePrefix : LockScreenStatePaths.BridgeImagePrefix;
        if (snapshot.MosqueImage is not null || snapshot.PendingMosqueImage is not null)
        {
            if (snapshot.PendingMosqueImage is { } candidate)
                _ownedHistory?.Remember(candidate.Path, candidate.Sha256, snapshot, CancellationToken.None);
            _ownedHistory?.Retry(snapshot with { MosqueImage = null, PendingMosqueImage = null }, CancellationToken.None,
                protectTemporary: false);
            DeleteManagedFile(snapshot.MosqueImage?.Path, prefix);
            DeleteManagedFile(snapshot.PendingMosqueImage?.Path, prefix);
        }
        _cacheRepair?.Cleanup(snapshot);
        DeleteManagedFile(snapshot.TemporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix);
        DeleteManagedFile(snapshot.PreviousImagePath, LockScreenStatePaths.RestoreImagePrefix);
        DeleteManagedFile(snapshot.BridgeImagePath, LockScreenStatePaths.BridgeImagePrefix);
        DeleteManagedFile(snapshot.ActiveBridgeImagePath, LockScreenStatePaths.BridgeImagePrefix);
        DeleteManagedFile(snapshot.ReplacementImagePath, prefix);
    }

    /// <summary>Copies the Picture backup to a fresh managed name and journals that identity.</summary>
    /// <param name="snapshot">The restore snapshot being invalidated.</param>
    /// <returns>A snapshot whose active restore image has a new file name.</returns>
    private LockScreenRestoreSnapshot PrepareRepaintCopy(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist)
    {
        string source = snapshot.PreviousImagePath ??
            throw new InvalidDataException("The previous Picture-mode image backup is missing.");
        string expectedHash = snapshot.PreviousImageSha256 ??
            throw new InvalidDataException("The previous Picture-mode image hash is missing.");
        // TrySetLockScreenImageAsync requires a different file name on replacement.
        string fresh = Path.Combine(_directory,
            LockScreenStatePaths.NewRestoreImageName(Path.GetExtension(source)));
        File.Copy(source, fresh, overwrite: false);
        if (!string.Equals(ComputeSha256(fresh), expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            DeleteCaptureFile(fresh, LockScreenStatePaths.RestoreImagePrefix);
            throw new InvalidDataException("The fresh restore image does not match the transaction hash.");
        }
        LockScreenRestoreSnapshot updated = snapshot with { PreviousImagePath = fresh };
        persist(updated);
        return updated;
    }

    /// <summary>Copies the captured bridge to a fresh managed name and journals that identity.</summary>
    /// <param name="snapshot">The snapshot being restored.</param>
    /// <returns>A snapshot whose active bridge path is the fresh copy.</returns>
    private LockScreenRestoreSnapshot PrepareBridgeRepaintCopy(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist)
    {
        string source = snapshot.BridgeImagePath ??
            throw new InvalidDataException("The captured lock-screen bridge image is missing.");
        string expectedHash = snapshot.BridgeImageSha256 ??
            throw new InvalidDataException("The captured lock-screen bridge image hash is missing.");
        string fresh = Path.Combine(_directory,
            LockScreenStatePaths.NewBridgeImageName(Path.GetExtension(source)));
        File.Copy(source, fresh, overwrite: false);
        if (!string.Equals(ComputeSha256(fresh), expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            DeleteCaptureFile(fresh, LockScreenStatePaths.BridgeImagePrefix);
            throw new InvalidDataException("The fresh bridge image does not match the captured hash.");
        }
        LockScreenRestoreSnapshot updated = snapshot with { ActiveBridgeImagePath = fresh };
        persist(updated);
        return updated;
    }

    /// <summary>Runs the opt-in derived-cache repair after the public API transaction is confirmed.</summary>
    private void RepairDerivedCache(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (_cacheRepair is null || !_cacheRepairEnabled()) return;
        if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion && snapshot.PreviousImageUnavailable) return;
        _cacheRepair.Apply(snapshot,
            current => _persistSnapshot?.Invoke(current), cancellationToken);
    }

    /// <summary>Returns the current local image path via the native platform.</summary>
    /// <returns>The local file path.</returns>
    private string GetCurrentLocalImagePath() => _native.GetCurrentLocalImagePath();

    /// <summary>Checks whether the current image matches an expected SHA-256 hash.</summary>
    /// <param name="expectedSha256">Expected hash, or null/empty.</param>
    /// <returns>True when the current image hash matches.</returns>
    private bool CurrentImageMatches(string? expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256)) return false;
        return string.Equals(ComputeSha256(GetCurrentLocalImagePath()), expectedSha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates the image extension (jpg/jpeg/png/bmp) and returns it.</summary>
    /// <param name="path">Image path to check.</param>
    /// <returns>The extension as found.</returns>
    /// <exception cref="InvalidDataException">The extension is not supported.</exception>
    private static string RequireSupportedImageExtension(string path)
    {
        string extension = Path.GetExtension(path);
        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
            return extension;
        throw new InvalidDataException("Only JPG, PNG, or BMP lock-screen image files can be snapshotted safely.");
    }

    /// <summary>Copies a file and verifies SHA-256 hashes match; deletes the copy on mismatch.</summary>
    /// <param name="sourcePath">Source file.</param>
    /// <param name="destinationPath">Destination file (must not exist).</param>
    /// <exception cref="IOException">Hash mismatch after copy.</exception>
    private static void CopyAndVerify(string sourcePath, string destinationPath)
    {
        File.Copy(sourcePath, destinationPath, overwrite: false);
        string sourceHash = ComputeSha256(sourcePath);
        string destinationHash = ComputeSha256(destinationPath);
        if (!string.Equals(sourceHash, destinationHash, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(destinationPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw new LockScreenImageIntegrityException("A lock-screen image snapshot did not match its source file.");
        }
    }

    /// <summary>Places a source image at a stable managed path without overwriting the active lock screen.</summary>
    /// <param name="sourcePath">Image to copy.</param>
    /// <param name="targetPath">Stable managed destination.</param>
    /// <param name="currentImagePath">Currently exposed lock-screen image, or null when unavailable.</param>
    /// <param name="role">Human-readable role used in failure messages.</param>
    /// <returns>SHA-256 of the source image.</returns>
    private static string PrepareManagedImage(string sourcePath, string targetPath, string? currentImagePath, string role)
    {
        string sourceHash = ComputeSha256(sourcePath);
        if (File.Exists(targetPath))
        {
            if (currentImagePath is not null && PathsEqual(currentImagePath, targetPath))
            {
                if (string.Equals(ComputeSha256(targetPath), sourceHash, StringComparison.OrdinalIgnoreCase))
                    return sourceHash;
                throw new InvalidOperationException(
                    $"The {role} path is still displayed by Windows with different content; refusing to overwrite it.");
            }
            try { File.Delete(targetPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"The stale {role} file could not be replaced.", ex);
            }
        }
        CopyAndVerify(sourcePath, targetPath);
        return sourceHash;
    }

    /// <summary>Computes the SHA-256 hex hash of a file.</summary>
    /// <param name="path">File to hash.</param>
    /// <returns>Uppercase hex hash string.</returns>
    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Deletes an application-managed file unless it is the current lock-screen image; logs failures.</summary>
    /// <param name="path">Candidate path, or null.</param>
    /// <param name="prefix">Required managed-file prefix.</param>
    private void DeleteManagedFile(string? path, string prefix)
    {
        if (path is null || !LockScreenStatePaths.IsManagedFile(path, prefix, _directory)) return;
        try
        {
            string? currentImagePath = TryGetCurrentLocalImagePath();
            // Fail closed: when the active URI cannot be read, a managed file may still
            // be displayed. Leave it for a later orphan pass instead of deleting it.
            if (currentImagePath is null) return;
            if (PathsEqual(currentImagePath, path)) return;
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _log?.Invoke("lock-screen.cleanup", ex);
        }
    }

    /// <summary>Deletes managed files not in <paramref name="preservePaths"/>; logs failures.</summary>
    /// <param name="preservePaths">Paths to keep.</param>
    private void CleanupOrphanedManagedFiles(params string?[] preservePaths)
    {
        try
        {
            foreach (string prefix in new[] { LockScreenStatePaths.TemporaryImagePrefix,
                         LockScreenStatePaths.RestoreImagePrefix, LockScreenStatePaths.BridgeImagePrefix,
                         LockScreenStatePaths.CacheBackupPrefix })
            {
                foreach (string file in Directory.EnumerateFiles(_directory, prefix + "*", SearchOption.TopDirectoryOnly))
                {
                    if (preservePaths.Any(path => path is not null && PathsEqual(path, file))) continue;
                    DeleteManagedFile(file, prefix);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _log?.Invoke("lock-screen.orphan-cleanup", ex);
        }
    }

    /// <summary>Returns the current local image path, or null when verification fails.</summary>
    /// <returns>The path, or null.</returns>
    private string? TryGetCurrentLocalImagePath()
    {
        try { return GetCurrentLocalImagePath(); }
        catch (Exception ex) when (IsVerificationFailure(ex)) { return null; }
    }

    /// <summary>Compares two paths by full path, case-insensitively.</summary>
    /// <param name="first">First path.</param>
    /// <param name="second">Second path.</param>
    /// <returns>True when the full paths are equal; false on any error.</returns>
    private static bool PathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or SecurityException)
        {
            return false;
        }
    }

    /// <summary>Validates snapshot version, managed paths and hashes; throws on anything else.</summary>
    /// <param name="snapshot">The snapshot to validate.</param>
    /// <exception cref="InvalidDataException">The snapshot is not a valid application-owned transaction.</exception>
    private void ValidateSnapshotPaths(LockScreenRestoreSnapshot snapshot)
    {
        if (snapshot.Version is not (1 or 2 or LockScreenRestoreSnapshot.CurrentVersion) ||
            !LockScreenStatePaths.IsManagedFile(snapshot.TemporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix, _directory) ||
            string.IsNullOrWhiteSpace(snapshot.TemporaryImageSha256) || snapshot.TemporaryImageSha256.Length != 64)
            throw new InvalidDataException("The lock-screen snapshot is not a valid application-owned transaction.");
        bool hasBridge = snapshot.BridgeImagePath is not null || snapshot.BridgeImageSha256 is not null ||
                         snapshot.BridgeImageSource != LockScreenBridgeSource.None ||
                         snapshot.ActiveBridgeImagePath is not null;
        if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
            FileLockScreenRestoreStore.ValidateCurrentImages(snapshot, _directory);
        else if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture)
        {
            if (!LockScreenStatePaths.IsManagedFile(snapshot.PreviousImagePath ?? "", LockScreenStatePaths.RestoreImagePrefix, _directory) ||
                string.IsNullOrWhiteSpace(snapshot.PreviousImageSha256) || snapshot.PreviousImageSha256.Length != 64)
                throw new InvalidDataException("The previous Picture-mode image backup is invalid.");
            if (hasBridge)
                throw new InvalidDataException("A Picture-mode journal must not contain a dynamic bridge image.");
        }
        else if (snapshot.PreviousMode is not (LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow) ||
                 snapshot.PreviousImagePath is not null || snapshot.PreviousImageSha256 is not null)
        {
            throw new InvalidDataException("The saved previous lock-screen mode or image backup is invalid.");
        }
        else if (snapshot.Version == 1)
        {
            if (hasBridge)
                throw new InvalidDataException("A version 1 dynamic journal must not contain a bridge image.");
        }
        else
        {
            if (!LockScreenStatePaths.IsManagedFile(snapshot.BridgeImagePath ?? "",
                    LockScreenStatePaths.BridgeImagePrefix, _directory) ||
                string.IsNullOrWhiteSpace(snapshot.BridgeImageSha256) || snapshot.BridgeImageSha256.Length != 64 ||
                snapshot.BridgeImageSource is not (LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.EmbeddedBundle))
                throw new InvalidDataException("The dynamic lock-screen bridge image is invalid.");
            if (snapshot.ActiveBridgeImagePath is not null &&
                !LockScreenStatePaths.IsManagedFile(snapshot.ActiveBridgeImagePath,
                    LockScreenStatePaths.BridgeImagePrefix, _directory))
                throw new InvalidDataException("The active bridge image path is invalid.");
        }
        if (snapshot.CacheBackups is null)
            throw new InvalidDataException("The derived-cache recovery list is missing.");
        foreach (LockScreenCacheBackup backup in snapshot.CacheBackups)
        {
            if (backup is null || !LockScreenStatePaths.IsManagedFile(backup.BackupPath, LockScreenStatePaths.CacheBackupPrefix, _directory) ||
                string.IsNullOrWhiteSpace(backup.TargetPath) || backup.OriginalSha256 is null || backup.OriginalSha256.Length != 64 ||
                backup.AppliedSha256 is null || backup.PendingSha256 is null ||
                (backup.AppliedSha256.Length != 0 && backup.AppliedSha256.Length != 64) ||
                (backup.PendingSha256.Length != 0 && backup.PendingSha256.Length != 64) ||
                backup.OwnerToken is null ||
                (backup.OwnerToken.Length != 0 && (backup.OwnerToken.Length != 32 || !backup.OwnerToken.All(Uri.IsHexDigit))))
                throw new InvalidDataException("A derived-cache recovery record is invalid.");
        }
    }

    /// <summary>Returns true for exceptions that indicate a verification/IO failure rather than a bug.</summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>True when the exception is a verification failure.</returns>
    private static bool IsVerificationFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or
            InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException or
            System.Runtime.InteropServices.ExternalException or System.Threading.Tasks.TaskCanceledException;

    /// <summary>Traces mode flags and image role; failures are swallowed.</summary>
    /// <param name="action">Trace action name.</param>
    /// <param name="snapshot">The snapshot to describe.</param>
    private void TraceNativeState(string action, LockScreenRestoreSnapshot snapshot)
    {
        if (_trace is null) return;
        try
        {
            (int slideshow, int spotlight) = _native.ReadModeFlags();
            string role = "unknown";
            try
            {
                string current = _native.GetCurrentLocalImagePath();
                role = PathsEqual(current, snapshot.TemporaryImagePath) ? "temporary"
                    : snapshot.PreviousImagePath is not null && PathsEqual(current, snapshot.PreviousImagePath) ? "restoration"
                    : snapshot.BridgeImagePath is not null && PathsEqual(current, snapshot.BridgeImagePath) ? "bridge"
                     : snapshot.ActiveBridgeImagePath is not null && PathsEqual(current, snapshot.ActiveBridgeImagePath) ? "bridge-fresh"
                     : snapshot.ReplacementImagePath is not null && PathsEqual(current, snapshot.ReplacementImagePath) ? "replacement"
                    : "other";
            }
            catch (Exception) { }
            Trace(action, $"mode={LockScreenModeLogic.Resolve(slideshow, spotlight)} slideshowFlag={slideshow} spotlightFlag={spotlight} apiUriRole={role} verification=config-only visual=unverified");
        }
        catch (Exception) { Trace(action, "category=unavailable visual=unverified"); }
    }

    /// <summary>Emits a privacy-safe backend trace entry; failures are swallowed.</summary>
    /// <param name="action">Trace action name.</param>
    /// <param name="detail">Trace detail payload.</param>
    private void Trace(string action, string detail)
    {
        try { _trace?.Invoke("lock-screen.backend." + action, $"utc={DateTimeOffset.UtcNow:O} {detail}"); }
        catch (Exception) { }
    }
}
