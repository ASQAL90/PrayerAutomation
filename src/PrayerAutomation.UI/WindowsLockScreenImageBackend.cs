using System;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;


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
    private readonly Func<string, string, string> _bridgeBundleProvider;

    /// <summary>Initializes the backend.</summary>
    /// <param name="log">Optional error log sink.</param>
    /// <param name="directory">Override for the managed files directory.</param>
    /// <param name="native">Optional native interop override (for testing).</param>
    /// <param name="trace">Optional trace sink for timeline events.</param>
    internal WindowsLockScreenImageBackend(Action<string, Exception>? log = null, string? directory = null,
        ILockScreenNativePlatform? native = null, Action<string, string>? trace = null,
        ILockScreenCacheRepair? cacheRepair = null, Func<bool>? cacheRepairEnabled = null,
        Action<LockScreenRestoreSnapshot>? persistSnapshot = null,
        Func<string, string, string>? bridgeBundleProvider = null)
    {
        _native = native ?? new WindowsLockScreenNativePlatform();
        _log = log;
        _trace = trace;
        _cacheRepair = cacheRepair;
        _cacheRepairEnabled = cacheRepairEnabled ?? (() => false);
        _persistSnapshot = persistSnapshot;
        _bridgeBundleProvider = bridgeBundleProvider ??
            ((destination, selectionKey) => LockScreenBundledAssets.ExtractBridgeImage(destination, selectionKey));
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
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
            string? currentLocalImagePath = null;
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            LockScreenBackgroundMode mode = LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled);
            if (mode == LockScreenBackgroundMode.Unknown)
                throw new InvalidOperationException("The previous lock-screen mode cannot be identified safely.");

            string prayerHash = ComputeSha256(imagePath);
            string? bridgeImageHash = null;
            LockScreenBridgeSource bridgeSource = LockScreenBridgeSource.None;
            string? originalImagePath = null;
            bool previousImageUnavailable = false;
            if (mode == LockScreenBackgroundMode.Picture)
            {
                try
                {
                    // Read the Picture source before preparing new managed files so a stale
                    // active transaction image is never overwritten while Windows exposes it.
                    string candidate = GetCurrentLocalImagePath();
                    if (Path.GetFileName(candidate).StartsWith(LockScreenStatePaths.TemporaryImagePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        // A managed temporary file belongs to an earlier transaction. Using it as
                        // the Picture backup would restore the prayer image instead of the user's
                        // original picture, so it is an unavailable source for restore purposes.
                        Trace("snapshot-fallback", "previous Picture source is a managed temporary image; restoring Spotlight");
                        previousImageUnavailable = true;
                    }
                    else
                    {
                        originalImagePath = candidate;
                        currentLocalImagePath = candidate;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    // Windows can leave Picture mode pointing at a file that no longer exists
                    // (for example a temporary image from an earlier session). A missing source
                    // must not block the prayer image; Spotlight is the safe restore target.
                    Trace("snapshot-fallback", $"previous Picture image unavailable: {ex.GetType().Name}; restoring Spotlight");
                    previousImageUnavailable = true;
                }
                if (previousImageUnavailable)
                {
                    mode = LockScreenBackgroundMode.Spotlight;
                    slideshowEnabled = 0;
                    spotlightEnabled = 1;
                    currentLocalImagePath = null;
                }
            }
            else
            {
                // Capture the dynamic-mode image before reading the current URI: the stream
                // belongs to the still-active mode, while the URI can change during the read.
                (bridgeImagePath, bridgeImageHash, bridgeSource) = await CaptureDynamicBridgeAsync(
                    prayerHash, cancellationToken).ConfigureAwait(false);
                currentLocalImagePath = TryGetCurrentLocalImagePath();
                (int verifiedSlideshow, int verifiedSpotlight) = _native.ReadModeFlags();
                if (verifiedSlideshow != slideshowEnabled || verifiedSpotlight != spotlightEnabled ||
                    LockScreenModeLogic.Resolve(verifiedSlideshow, verifiedSpotlight) != mode)
                    throw new InvalidOperationException(
                        "The lock-screen mode changed while its bridge image was captured; no image was applied.");
            }

            string imageExtension = RequireSupportedImageExtension(imagePath);
            temporaryImagePath = Path.Combine(_directory,
                LockScreenStatePaths.NewTemporaryImageName(imageExtension));
            string temporaryImageHash = PrepareManagedImage(imagePath, temporaryImagePath, currentLocalImagePath,
                "temporary lock-screen image");

            string? previousImageHash = null;
            if (originalImagePath is not null)
            {
                string originalExtension = RequireSupportedImageExtension(originalImagePath);
                previousImagePath = Path.Combine(_directory,
                    LockScreenStatePaths.NewRestoreImageName(originalExtension));
                previousImageHash = PrepareManagedImage(originalImagePath, previousImagePath, originalImagePath,
                    "previous lock-screen image");
            }

            var snapshot = new LockScreenRestoreSnapshot(
                Version: bridgeImagePath is null ? 1 : 2,
                PreviousMode: mode,
                PreviousSlideshowEnabled: slideshowEnabled,
                PreviousSpotlightEnabled: spotlightEnabled,
                PreviousImagePath: previousImagePath,
                PreviousImageSha256: previousImageHash,
                TemporaryImagePath: temporaryImagePath,
                TemporaryImageSha256: temporaryImageHash,
                RestoreAtUtc: restoreAtUtc,
                IsApplied: false,
                PreviousImageUnavailable: previousImageUnavailable,
                BridgeImagePath: bridgeImagePath,
                BridgeImageSha256: bridgeImageHash,
                BridgeImageSource: bridgeSource);
            CleanupOrphanedManagedFiles(currentLocalImagePath, temporaryImagePath, previousImagePath, bridgeImagePath);
            Trace("snapshot", $"previousMode={mode} slideshowFlag={slideshowEnabled} spotlightFlag={spotlightEnabled} previousImageUnavailable={previousImageUnavailable} bridgeSource={bridgeSource} visual=unverified");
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

    /// <summary>Captures the active dynamic-mode image, falling back to one embedded mosque image.</summary>
    /// <param name="prayerSha256">SHA-256 of the prayer image that is about to be applied.</param>
    /// <param name="cancellationToken">Token to cancel the stream read.</param>
    /// <returns>The managed bridge path, its hash, and the capture source.</returns>
    private async Task<(string Path, string Sha256, LockScreenBridgeSource Source)> CaptureDynamicBridgeAsync(
        string prayerSha256, CancellationToken cancellationToken)
    {
        string capturePath = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(".capture"));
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
            catch (OperationCanceledException ex)
            {
                Trace("bridge-capture-fallback", $"category={ex.GetType().Name} source=bundle");
                return ExtractBundleBridge(prayerSha256);
            }
            catch (Exception ex) when (IsBridgeCaptureFailure(ex))
            {
                Trace("bridge-capture-fallback", $"category={ex.GetType().Name} source=bundle");
                return ExtractBundleBridge(prayerSha256);
            }

            if (string.IsNullOrWhiteSpace(capturedHash) || capturedHash.Length != 64 ||
                !string.Equals(ComputeSha256(capturePath), capturedHash, StringComparison.OrdinalIgnoreCase))
            {
                Trace("bridge-capture-fallback", "source=bundle reason=hash-mismatch");
                return ExtractBundleBridge(prayerSha256);
            }
            if (string.Equals(capturedHash, prayerSha256, StringComparison.OrdinalIgnoreCase))
            {
                Trace("bridge-capture-fallback", "source=bundle reason=prayer-hash");
                return ExtractBundleBridge(prayerSha256);
            }
            if (IsManagedCaptureSource(TryGetCurrentLocalImagePath()))
            {
                Trace("bridge-capture-fallback", "source=bundle reason=managed-source");
                return ExtractBundleBridge(prayerSha256);
            }

            string? extension = TryDetectImageExtension(capturePath);
            if (extension is null)
            {
                Trace("bridge-capture-fallback", "source=bundle reason=unsupported-format");
                return ExtractBundleBridge(prayerSha256);
            }
            string bridgePath = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(extension));
            File.Move(capturePath, bridgePath);
            Trace("bridge-capture", $"source=native-stream extension={extension} visual=unverified");
            return (bridgePath, capturedHash, LockScreenBridgeSource.NativeStream);
        }
        finally
        {
            TryDeleteFile(capturePath);
        }
    }

    /// <summary>Extracts a deterministic embedded mosque image as the bridge fallback.</summary>
    /// <param name="selectionKey">Stable selection key.</param>
    /// <returns>The managed bridge path, its hash, and the bundle source.</returns>
    private (string Path, string Sha256, LockScreenBridgeSource Source) ExtractBundleBridge(string selectionKey)
    {
        string destination = Path.Combine(_directory, LockScreenStatePaths.NewBridgeImageName(".jpg"));
        try
        {
            string hash = _bridgeBundleProvider(destination, selectionKey);
            if (string.IsNullOrWhiteSpace(hash) || hash.Length != 64 ||
                !string.Equals(ComputeSha256(destination), hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The embedded lock-screen bridge image failed validation.");
            Trace("bridge-capture", "source=embedded-bundle visual=unverified");
            return (destination, hash, LockScreenBridgeSource.EmbeddedBundle);
        }
        catch
        {
            TryDeleteFile(destination);
            throw;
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
                   LockScreenStatePaths.BridgeImagePrefix, _directory);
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

    /// <summary>Returns true when a stream-capture failure is safe to satisfy with the bundle fallback.</summary>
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
            throw new InvalidOperationException("The lock-screen state changed after its recovery snapshot was captured.");
        if (!string.Equals(ComputeSha256(snapshot.TemporaryImagePath), snapshot.TemporaryImageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The temporary lock-screen image does not match its saved hash.");

        bool SourceUnchanged() => IsApplySourceUnchanged(snapshot);
        await _native.SetImageAsync(snapshot.TemporaryImagePath, SourceUnchanged, cancellationToken).ConfigureAwait(false);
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
                return snapshot.IsApplied && !snapshot.RestoreRequested && currentMode != LockScreenBackgroundMode.Picture
                    ? LockScreenImageOwnership.TemporaryImageModeDrift
                    : LockScreenImageOwnership.TemporaryImage;
            return LockScreenImageOwnership.DifferentImage;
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
    public async Task RestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        TraceNativeState("restore-before", snapshot);

        LockScreenRestoreSnapshot finalSnapshot = snapshot.PreviousMode switch
        {
            LockScreenBackgroundMode.Picture =>
                await RestorePictureAsync(snapshot, cancellationToken).ConfigureAwait(false),
            _ when snapshot.Version >= 2 && snapshot.BridgeImagePath is not null =>
                await RestoreDynamicBridgeAsync(snapshot, cancellationToken).ConfigureAwait(false),
            // Version 1 dynamic journals stay mode-only; they cannot invent a bridge.
            _ => RestoreLegacyDynamicMode(snapshot)
        };

        if (!IsRestored(finalSnapshot))
            throw new InvalidOperationException("The previous lock-screen mode or image could not be verified after restoration.");
        TraceNativeState("restore-after", finalSnapshot);
    }

    /// <summary>Restores a Picture-mode backup through a fresh managed copy.</summary>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The snapshot with the active restore path recorded.</returns>
    private async Task<LockScreenRestoreSnapshot> RestorePictureAsync(LockScreenRestoreSnapshot snapshot,
        CancellationToken cancellationToken)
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
        LockScreenRestoreSnapshot finalSnapshot = PrepareRepaintCopy(snapshot);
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

    /// <summary>Sets the captured bridge image, then restores the original dynamic mode flags.</summary>
    /// <param name="snapshot">The version 2 snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The snapshot with the active bridge path recorded.</returns>
    private async Task<LockScreenRestoreSnapshot> RestoreDynamicBridgeAsync(LockScreenRestoreSnapshot snapshot,
        CancellationToken cancellationToken)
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
            working = PrepareBridgeRepaintCopy(working);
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
        ValidateSnapshotPaths(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture &&
            snapshot.PreviousImagePath is not null && File.Exists(snapshot.PreviousImagePath) &&
            string.Equals(ComputeSha256(snapshot.PreviousImagePath), snapshot.PreviousImageSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            await _native.SetImageAsync(snapshot.PreviousImagePath, () => true, cancellationToken).ConfigureAwait(false);
        }
        _native.WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled);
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
                return CurrentImageMatches(snapshot.PreviousImageSha256);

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

    /// <summary>Confirms the unchanged Picture source state for a fallback journal before apply.</summary>
    /// <param name="snapshot">Snapshot captured with <see cref="LockScreenRestoreSnapshot.PreviousImageUnavailable"/>.</param>
    /// <returns>True when the current state is still the Picture mode observed at capture.</returns>
    private bool IsFallbackApplySource(LockScreenRestoreSnapshot snapshot)
    {
        if (!snapshot.PreviousImageUnavailable || snapshot.IsApplied) return false;
        try
        {
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            return LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) == LockScreenBackgroundMode.Picture;
        }
        catch (Exception ex) when (IsVerificationFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Confirms the lock-screen source still matches the captured state before a first apply.</summary>
    /// <param name="snapshot">Snapshot captured immediately before apply.</param>
    /// <returns>True when the captured Picture source or dynamic mode is still current.</returns>
    private bool IsApplySourceUnchanged(LockScreenRestoreSnapshot snapshot) =>
        IsRestored(snapshot) || IsFallbackApplySource(snapshot) || IsDynamicApplyModeUnchanged(snapshot);

    /// <summary>Confirms a captured dynamic mode is still current before the first apply.</summary>
    /// <param name="snapshot">Snapshot captured immediately before apply.</param>
    /// <returns>True when the dynamic mode flags still match the capture.</returns>
    private bool IsDynamicApplyModeUnchanged(LockScreenRestoreSnapshot snapshot)
    {
        // Spotlight and Slideshow can hide the Picture URI during capture, so only the
        // captured mode flags can be compared before the first image write. IsRestored
        // deliberately requires a requested restore before accepting a hidden URI.
        if (snapshot.RestoreRequested ||
            snapshot.PreviousMode is not (LockScreenBackgroundMode.Spotlight or LockScreenBackgroundMode.Slideshow))
            return false;
        try
        {
            (int slideshowEnabled, int spotlightEnabled) = _native.ReadModeFlags();
            return slideshowEnabled == snapshot.PreviousSlideshowEnabled &&
                   spotlightEnabled == snapshot.PreviousSpotlightEnabled &&
                   LockScreenModeLogic.Resolve(slideshowEnabled, spotlightEnabled) == snapshot.PreviousMode;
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
        _cacheRepair?.Cleanup(snapshot);
        if (snapshot.RestoreRequested && IsRestored(snapshot))
        {
            if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture)
                _cacheRepair?.CleanupTemporarySlot(snapshot);
            else
            {
                EnqueueHistoryCleanup(snapshot.TemporaryImageSha256, "prayer");
                // Windows re-derives the restored bridge into the cache slots, so the bridge
                // needs the same deferred cleanup as the prayer image. Both sources are
                // application images at this point: the bundle by construction, the stream
                // because it was captured into the managed directory.
                if (snapshot.BridgeImageSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.EmbeddedBundle)
                    EnqueueHistoryCleanup(snapshot.BridgeImageSha256, snapshot.BridgeImageSource.ToString());
            }
        }
        DeleteManagedFile(snapshot.TemporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix);
        DeleteManagedFile(snapshot.PreviousImagePath, LockScreenStatePaths.RestoreImagePrefix);
        DeleteManagedFile(snapshot.BridgeImagePath, LockScreenStatePaths.BridgeImagePrefix);
        DeleteManagedFile(snapshot.ActiveBridgeImagePath, LockScreenStatePaths.BridgeImagePrefix);
    }

    /// <summary>Queues one application-image hash for deferred lock-screen slot cleanup.</summary>
    /// <param name="hash">Uppercase SHA-256 hex digest, or null when the image has no hash.</param>
    /// <param name="source">Diagnostic label for the queued image.</param>
    private void EnqueueHistoryCleanup(string? hash, string source)
    {
        if (hash is null || hash.Length != 64) return;
        foreach (char character in hash)
            if (!char.IsAsciiHexDigit(character)) return;
        try
        {
            LockScreenHistoryCleanupQueue.Enqueue(hash, _directory);
            _trace?.Invoke("lock-screen.history-cleanup-queue", $"source={source} hash={hash[..8]}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log?.Invoke("lock-screen.history-cleanup-queue", ex);
        }
    }

    /// <summary>Copies the Picture backup to a fresh managed name and journals that identity.</summary>
    /// <param name="snapshot">The restore snapshot being invalidated.</param>
    /// <returns>A snapshot whose active restore image has a new file name.</returns>
    private LockScreenRestoreSnapshot PrepareRepaintCopy(LockScreenRestoreSnapshot snapshot)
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
        _persistSnapshot?.Invoke(updated);
        return updated;
    }

    /// <summary>Copies the captured bridge to a fresh managed name and journals that identity.</summary>
    /// <param name="snapshot">The snapshot being restored.</param>
    /// <returns>A snapshot whose active bridge path is the fresh copy.</returns>
    private LockScreenRestoreSnapshot PrepareBridgeRepaintCopy(LockScreenRestoreSnapshot snapshot)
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
        _persistSnapshot?.Invoke(updated);
        return updated;
    }

    /// <summary>Runs the opt-in derived-cache repair after the public API transaction is confirmed.</summary>
    private void RepairDerivedCache(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (_cacheRepair is null || !_cacheRepairEnabled()) return;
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
            throw new IOException("A lock-screen image snapshot did not match its source file.");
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
        if (snapshot.Version is not (1 or 2) ||
            !LockScreenStatePaths.IsManagedFile(snapshot.TemporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix, _directory) ||
            string.IsNullOrWhiteSpace(snapshot.TemporaryImageSha256) || snapshot.TemporaryImageSha256.Length != 64)
            throw new InvalidDataException("The lock-screen snapshot is not a valid application-owned transaction.");
        bool hasBridge = snapshot.BridgeImagePath is not null || snapshot.BridgeImageSha256 is not null ||
                         snapshot.BridgeImageSource != LockScreenBridgeSource.None ||
                         snapshot.ActiveBridgeImagePath is not null;
        if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture)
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
