using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PrayerAutomation.UI;

/// <summary>Resolves lock-screen background mode from Windows registry flags.</summary>
internal static class LockScreenModeLogic
{
    /// <summary>Resolves the mode from raw SlideshowEnabled/RotatingLockScreenEnabled flags; conflicting or missing flags yield Unknown.</summary>
    /// <param name="slideshowEnabled">Raw slideshow flag (0/1), or null when unread.</param>
    /// <param name="spotlightEnabled">Raw spotlight flag (0/1), or null when unread.</param>
    /// <returns>The resolved mode.</returns>
    internal static LockScreenBackgroundMode Resolve(int? slideshowEnabled, int? spotlightEnabled)
    {
        if (slideshowEnabled is not (0 or 1) || spotlightEnabled is not (0 or 1))
            return LockScreenBackgroundMode.Unknown;
        if (slideshowEnabled == 1 && spotlightEnabled == 1)
            return LockScreenBackgroundMode.Unknown;
        if (slideshowEnabled == 1)
            return LockScreenBackgroundMode.Slideshow;
        if (spotlightEnabled == 1)
            return LockScreenBackgroundMode.Spotlight;
        return LockScreenBackgroundMode.Picture;
    }
}

/// <summary>Source of the bridge image captured before a dynamic lock-screen mode is replaced.</summary>
internal enum LockScreenBridgeSource
{
    None,
    NativeStream,
    EmbeddedBundle,
    WindowsFallback,
    WindowsHistory,
    /// <summary>A managed copy of the image Windows kept in a derived cache slot.</summary>
    CacheSlot
}

/// <summary>Ownership classification of the current lock-screen image.</summary>
internal enum LockScreenImageOwnership
{
    TemporaryImage,
    TemporaryImageModeDrift,
    RestorationImage,
    BridgeImage,
    DifferentImage,
    Unknown
}

/// <summary>Outcome of a lock-screen image transaction.</summary>
internal enum LockScreenTransactionResult
{
    Applied,
    Extended,
    Active,
    Restored,
    ExternalChangePreserved,
    NoActiveTransaction,
    PendingVerification,
    ManagedByPolicy,
    ForcedRestored,
    PreviousImageUnverified
}

/// <summary>No restorable source could be verified before making any Windows changes.</summary>
internal sealed class LockScreenPreviousImageUnverifiedException(Exception? inner = null)
    : InvalidOperationException("The previous lock-screen image could not be verified.", inner);

/// <summary>The copied bytes did not match the already verified source image.</summary>
internal sealed class LockScreenImageIntegrityException(string message) : IOException(message);

/// <summary>Classifies temporary capture failures that must be retried without changing Windows.</summary>
internal static class LockScreenTransientCaptureFailure
{
    /// <summary>Returns true for temporary I/O, access, and timeout failures.</summary>
    /// <param name="exception">The exception raised while capturing the previous state.</param>
    /// <returns>True when the capture can be retried safely.</returns>
    internal static bool IsTransient(Exception exception) =>
        exception is UnauthorizedAccessException or System.Security.SecurityException or TimeoutException ||
        exception is IOException io && io is not FileNotFoundException && io is not DirectoryNotFoundException;
}

/// <summary>One derived Windows cache file and its application-managed original backup.</summary>
internal sealed record LockScreenCacheBackup(
    string TargetPath,
    string BackupPath,
    string OriginalSha256,
    string AppliedSha256,
    int OriginalAttributes,
    string PendingSha256 = "",
    string OwnerToken = "");

internal sealed record LockScreenMosqueImage(string Path, string Sha256, string? Resource, string? RenderedSha256 = null);

/// <summary>Journaled snapshot of the lock-screen state before a temporary image is applied.</summary>
internal sealed record LockScreenRestoreSnapshot(
    int Version,
    LockScreenBackgroundMode PreviousMode,
    int PreviousSlideshowEnabled,
    int PreviousSpotlightEnabled,
    string? PreviousImagePath,
    string? PreviousImageSha256,
    string TemporaryImagePath,
    string TemporaryImageSha256,
    DateTimeOffset RestoreAtUtc,
    bool IsApplied,
    bool RestoreRequested = false,
    bool PreviousImageUnavailable = false,
    string? BridgeImagePath = null,
    string? BridgeImageSha256 = null,
    LockScreenBridgeSource BridgeImageSource = LockScreenBridgeSource.None,
    string? ActiveBridgeImagePath = null,
    string? CapturedImagePath = null,
    string? CapturedImageSha256 = null,
    string? ReplacementImagePath = null,
    string? ReplacementImageSha256 = null,
    bool DynamicModeRestoreStarted = false,
    string? FallbackMosqueResource = null,
    LockScreenMosqueImage? MosqueImage = null,
    LockScreenMosqueImage? PendingMosqueImage = null,
    DateTimeOffset? NextMosqueAtUtc = null,
    string[]? RemainingMosqueResources = null,
    string[]? MosqueCacheSlots = null)
{
    internal const int CurrentVersion = 3;

    /// <summary>Derived Windows cache files replaced by the optional advanced repair.</summary>
    public List<LockScreenCacheBackup> CacheBackups { get; init; } = [];

    /// <summary>
    /// Machine-readable reason a restore was refused because no user-owned image could be proven.
    /// A blocked journal is never closed silently: the repair window has to resolve it.
    /// </summary>
    public string? RestoreBlockedReason { get; init; }
}

/// <summary>Backend abstraction for capturing, applying, and restoring the lock-screen image.</summary>
internal interface ILockScreenImageBackend
{
    /// <summary>Captures a snapshot of the current lock-screen state.</summary>
    /// <param name="imagePath">Path of the temporary image to apply.</param>
    /// <param name="restoreAtUtc">UTC time at which the image should be restored.</param>
    /// <returns>The captured snapshot.</returns>
    LockScreenRestoreSnapshot CaptureSnapshot(string imagePath, DateTimeOffset restoreAtUtc);
    /// <summary>Captures a snapshot asynchronously, including the dynamic-mode bridge image.</summary>
    /// <param name="imagePath">Path of the temporary image to apply.</param>
    /// <param name="restoreAtUtc">UTC time at which the image should be restored.</param>
    /// <param name="cancellationToken">Token to cancel the capture.</param>
    /// <returns>The captured snapshot.</returns>
    Task<LockScreenRestoreSnapshot> CaptureSnapshotAsync(string imagePath, DateTimeOffset restoreAtUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(CaptureSnapshot(imagePath, restoreAtUtc));
    }
    /// <summary>Applies the temporary image from a snapshot.</summary>
    /// <param name="snapshot">The snapshot to apply.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous apply.</returns>
    Task ApplyTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken);
    string? PickFallbackMosque(string? previous = null) => null;
    /// <summary>Repairs a confirmed mode drift on the active application-owned image.</summary>
    /// <param name="snapshot">The snapshot to maintain.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous repair.</returns>
    Task MaintainTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken);
    /// <summary>Refreshes application-owned derived state after sleep/resume without extending the lease.</summary>
    /// <param name="snapshot">The active application-owned snapshot.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    Task RefreshTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken) =>
        Task.CompletedTask;
    /// <summary>Classifies ownership of the current lock-screen image against a snapshot.</summary>
    /// <param name="snapshot">The snapshot to check against.</param>
    /// <returns>The ownership classification; Unknown when verification fails.</returns>
    LockScreenImageOwnership CheckTemporaryImage(LockScreenRestoreSnapshot snapshot);
    /// <summary>Restores the previous lock-screen state from a snapshot.</summary>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous restore.</returns>
    Task RestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken);
    /// <summary>
    /// Restores only the previous dynamic mode when no image could be verified before apply.
    /// Spotlight and Slideshow images belong to Windows, so the mode flags are the restorable state.
    /// </summary>
    /// <param name="snapshot">The blocked snapshot whose previous mode is dynamic.</param>
    /// <param name="persist">Persists the restore request before any mode write.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>True when Windows confirmed the previous dynamic mode.</returns>
    Task<bool> TryRestoreDynamicModeAsync(LockScreenRestoreSnapshot snapshot,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken) => Task.FromResult(false);
    Task RestoreJournaledAsync(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        CancellationToken cancellationToken) => RestoreAsync(snapshot, cancellationToken);
    /// <summary>Returns true while a locked session is waiting with an app-managed mosque image.</summary>
    Task<bool> ShowExpiryMosqueAsync(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        DateTimeOffset? expiryTickUtc, CancellationToken cancellationToken) => Task.FromResult(false);
    /// <summary>Checks whether the previous mode and image are verified restored; a hidden dynamic URI counts only after restore was requested.</summary>
    /// <param name="snapshot">The snapshot to verify against.</param>
    /// <returns>True when the previous mode and image are verified restored.</returns>
    bool IsRestored(LockScreenRestoreSnapshot snapshot);
    /// <summary>Completes application-owned cache recovery before the journal can be deleted.</summary>
    /// <param name="snapshot">The snapshot whose derived cache files may need restoration.</param>
    void CompleteRecovery(LockScreenRestoreSnapshot snapshot) { }
    Task RetryInactiveHistoryAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    /// <summary>Deletes managed files associated with a snapshot.</summary>
    /// <param name="snapshot">The snapshot whose files are removed.</param>
    void Cleanup(LockScreenRestoreSnapshot snapshot);
    /// <summary>Best-effort restore used by the update preflight; verification failures are tolerated.</summary>
    /// <param name="snapshot">The snapshot to restore.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous force restore.</returns>
    Task ForceRestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken) =>
        RestoreAsync(snapshot, cancellationToken);
}

/// <summary>Persistence abstraction for the restore journal.</summary>
internal interface ILockScreenRestoreStore
{
    /// <summary>Loads the pending snapshot, or null when none exists.</summary>
    /// <returns>The pending snapshot.</returns>
    LockScreenRestoreSnapshot? Load();
    /// <summary>Persists a snapshot to the journal.</summary>
    /// <param name="snapshot">The snapshot to save.</param>
    void Save(LockScreenRestoreSnapshot snapshot);
    /// <summary>Deletes the journaled snapshot.</summary>
    void Delete();
    /// <summary>
    /// Deletes the journal only when the current on-disk generation is still blocked.
    /// Implementations must compare and delete as one guarded operation so a newer
    /// active transaction can never be removed by blocked-journal resolution.
    /// </summary>
    /// <returns><c>true</c> when the blocked journal was deleted.</returns>
    bool TryDeleteBlocked() => false;
    /// <summary>Moves an unfinished recovery aside for an update; the next app startup restores it.</summary>
    void QuarantineForUpdate() { }
    /// <summary>Deletes the journal and every quarantined variant; used for explicit user cancellation.</summary>
    void ClearAll();
}

/// <summary>Serializes all lock-screen mutations performed by this application process.</summary>
internal static class LockScreenOperationGate
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Waits for exclusive access to lock-screen state and the restore journal.</summary>
    /// <returns>A task that completes when the gate is held.</returns>
    internal static Task WaitAsync() => Gate.WaitAsync();

    /// <summary>Waits for exclusive access to lock-screen state and the restore journal.</summary>
    /// <param name="cancellationToken">Token to cancel the wait.</param>
    /// <returns>A task that completes when the gate is held.</returns>
    internal static Task WaitAsync(CancellationToken cancellationToken) => Gate.WaitAsync(cancellationToken);

    /// <summary>Releases exclusive access to lock-screen state and the restore journal.</summary>
    internal static void Release() => Gate.Release();
}

/// <summary>Coordinates capture, apply, extend, recovery and restore of the temporary lock-screen image under a gate.</summary>
internal sealed class LockScreenImageTransaction
{
    /// <summary>Default temporary-image duration (60 minutes).</summary>
    internal static readonly TimeSpan TemporaryDuration = TimeSpan.FromMinutes(60);

    private readonly ILockScreenImageBackend _backend;
    private readonly ILockScreenRestoreStore _store;
    private readonly Func<(bool ManagedByPolicy, bool StatusReadable)>? _policyProbe;

    /// <summary>Initializes the transaction coordinator.</summary>
    /// <param name="backend">The lock-screen image backend.</param>
    /// <param name="store">The restore journal store.</param>
    /// <param name="policyProbe">Optional policy probe consulted before a new snapshot.</param>
    internal LockScreenImageTransaction(
        ILockScreenImageBackend backend,
        ILockScreenRestoreStore store,
        Func<(bool ManagedByPolicy, bool StatusReadable)>? policyProbe = null)
    {
        _backend = backend;
        _store = store;
        _policyProbe = policyProbe;
    }

    /// <summary>The restore deadline of the pending transaction, if any.</summary>
    internal DateTimeOffset? RestoreAtUtc => _store.Load()?.RestoreAtUtc;

    /// <summary>The mode restored by the most recent recovery, or Unknown when none ran.</summary>
    internal LockScreenBackgroundMode LastRestoredMode { get; private set; } = LockScreenBackgroundMode.Unknown;
    internal bool LastRestoreUsedPictureFallback { get; private set; }

    /// <summary>Runs cache maintenance without overlapping an apply or recovery.</summary>
    internal Task<T> InspectCacheAsync<T>(Func<LockScreenRestoreSnapshot?, T> inspect) =>
        RunCacheMaintenanceAsync(() => inspect(_store.Load()));

    internal async Task<T> RunCacheMaintenanceAsync<T>(Func<T> maintain)
    {
        await LockScreenOperationGate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(maintain).ConfigureAwait(false); }
        finally { LockScreenOperationGate.Release(); }
    }

    /// <summary>True while an applied, not-yet-restored image is recorded in the journal.</summary>
    internal bool HasActiveImage
    {
        get
        {
            try
            {
                LockScreenRestoreSnapshot? pending = _store.Load();
                return pending is not null && pending.IsApplied && !pending.RestoreRequested &&
                    DateTimeOffset.UtcNow < pending.RestoreAtUtc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A session event must never fail because the journal is unreadable or quarantined.
                return false;
            }
        }
    }

    /// <summary>Applies the temporary image, or extends an existing application-owned transaction.</summary>
    /// <param name="imagePath">Path of the image to apply.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <param name="temporaryDuration">Optional duration override (1-120 minutes).</param>
    /// <returns>The transaction outcome.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="temporaryDuration"/> is outside 1-120 minutes.</exception>
    internal async Task<LockScreenTransactionResult> BeginOrExtendAsync(
        string imagePath,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken,
        TimeSpan? temporaryDuration = null)
    {
        TimeSpan duration = temporaryDuration ?? TemporaryDuration;
        if (duration < TimeSpan.FromMinutes(1) || duration > TimeSpan.FromMinutes(120))
            throw new ArgumentOutOfRangeException(nameof(temporaryDuration), "The lock-screen image duration must be between 1 and 120 minutes.");
        await LockScreenOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LockScreenRestoreSnapshot? pending = _store.Load();
            // A blocked recovery is inert. A later prayer trigger must not extend its
            // deadline, replace it, or let the ownership branch delete its journal.
            if (pending?.RestoreBlockedReason is { Length: > 0 })
                return LockScreenTransactionResult.PreviousImageUnverified;
            if (pending is not null)
            {
                if (pending.RestoreRequested || !pending.IsApplied)
                {
                    LockScreenTransactionResult recovery = await RestoreUnderGateAsync(cancellationToken).ConfigureAwait(false);
                    if (recovery is LockScreenTransactionResult.PendingVerification or
                        LockScreenTransactionResult.PreviousImageUnverified) return recovery;
                    pending = _store.Load();
                }
            }
            if (pending is not null)
            {
                LockScreenImageOwnership ownership = _backend.CheckTemporaryImage(pending);
                if (ownership == LockScreenImageOwnership.TemporaryImageModeDrift)
                {
                    await _backend.MaintainTemporaryImageAsync(pending, cancellationToken).ConfigureAwait(false);
                    ownership = _backend.CheckTemporaryImage(pending);
                }
                if (ownership == LockScreenImageOwnership.TemporaryImage)
                {
                    DateTimeOffset requestedDeadline = nowUtc.Add(duration);
                    string? mosque = pending.Version == LockScreenRestoreSnapshot.CurrentVersion
                        ? _backend.PickFallbackMosque(pending.FallbackMosqueResource) : null;
                    if (requestedDeadline > pending.RestoreAtUtc || mosque is not null)
                    {
                        pending = pending with
                        {
                            RestoreAtUtc = requestedDeadline > pending.RestoreAtUtc ? requestedDeadline : pending.RestoreAtUtc,
                            IsApplied = true,
                            FallbackMosqueResource = mosque ?? pending.FallbackMosqueResource
                        };
                        _store.Save(pending);
                    }
                    return LockScreenTransactionResult.Extended;
                }

                if (ownership == LockScreenImageOwnership.Unknown)
                    return LockScreenTransactionResult.PendingVerification;

                ClearPending(pending);
            }

            // A policy check happens before any snapshot or registry write so a managed
            // device is refused cleanly and an unreadable policy is retried without a
            // false claim that an organisation controls the device.
            if (_policyProbe is not null)
            {
                (bool managed, bool readable) = _policyProbe();
                if (!readable) return LockScreenTransactionResult.PendingVerification;
                if (managed) return LockScreenTransactionResult.ManagedByPolicy;
            }

            LockScreenRestoreSnapshot snapshot;
            try
            {
                snapshot = (await _backend.CaptureSnapshotAsync(imagePath, nowUtc.Add(duration), cancellationToken)
                    .ConfigureAwait(false)) with { IsApplied = false };
            }
            catch (LockScreenPreviousImageUnverifiedException)
            {
                return LockScreenTransactionResult.PreviousImageUnverified;
            }
            catch (Exception ex) when (LockScreenTransientCaptureFailure.IsTransient(ex))
            {
                // A file lock, ACL transition, or timeout does not prove that the
                // previous source is absent. Retry the capture without changing Windows.
                return LockScreenTransactionResult.PendingVerification;
            }
            // Fail closed: Windows did not expose a previous image that can be proven to
            // belong to the user, so nothing is installed. Applying anyway is what left the
            // prayer image on the lock screen with no way back, because a later restore
            // has no verified source to install.
            if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion &&
                snapshot.PreviousImageUnavailable)
            {
                _backend.Cleanup(snapshot);
                return LockScreenTransactionResult.PreviousImageUnverified;
            }
            try
            {
                if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
                    snapshot = snapshot with { FallbackMosqueResource = _backend.PickFallbackMosque() };
                _store.Save(snapshot);
            }
            catch
            {
                _backend.Cleanup(snapshot);
                throw;
            }

            try
            {
                await _backend.ApplyTemporaryImageAsync(snapshot, cancellationToken).ConfigureAwait(false);
                if (_backend.CheckTemporaryImage(snapshot) != LockScreenImageOwnership.TemporaryImage)
                    throw new InvalidOperationException("Windows did not confirm the temporary lock-screen image.");

                snapshot = snapshot with { IsApplied = true };
                _store.Save(snapshot);
                return LockScreenTransactionResult.Applied;
            }
            catch (LockScreenPreviousImageUnverifiedException)
            {
                ClearPending(snapshot);
                return LockScreenTransactionResult.PreviousImageUnverified;
            }
            catch
            {
                await RollBackFailedApplyAsync(snapshot, cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            LockScreenOperationGate.Release();
        }
    }

    /// <summary>True when a restore journal exists, including an unreadable or quarantined one.</summary>
    internal bool HasPending
    {
        get
        {
            try { return _store.Load() is not null; }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }

    internal bool HasConfirmedExpiryMosque
    {
        get
        {
            try { return _store.Load()?.MosqueImage is not null; }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Clears the pending journal without restoring; only for explicit user cancellation.</summary>
    /// <param name="cancellationToken">Token to cancel the gate wait.</param>
    /// <returns>A task that completes after the journal is cleared.</returns>
    internal async Task ClearPendingAsync(CancellationToken cancellationToken)
    {
        await LockScreenOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LockScreenRestoreSnapshot? pending = null;
            try { pending = _store.Load(); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
            // Explicit cancellation deliberately leaves both the selected image and any
            // derived Windows cache state as-is. Normal recovery uses ClearPending below.
            if (pending is not null) _backend.Cleanup(pending);
            _store.ClearAll();
        }
        finally
        {
            LockScreenOperationGate.Release();
        }
    }

    /// <summary>Restores the previous lock-screen state, verifying the result.</summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The transaction outcome.</returns>
    internal async Task<LockScreenTransactionResult> RestoreAsync(CancellationToken cancellationToken)
    {
        await LockScreenOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RestoreUnderGateAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            LockScreenOperationGate.Release();
        }
    }

    /// <summary>Forces the journal to a closed state so an update can proceed without a 60-second hold.</summary>
    /// <param name="cancellationToken">Token to cancel the gate wait.</param>
    /// <returns><see cref="LockScreenTransactionResult.ForcedRestored"/> after best-effort cleanup.</returns>
    internal async Task<LockScreenTransactionResult> ForceRestoreForUpdateAsync(CancellationToken cancellationToken)
    {
        await LockScreenOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LockScreenRestoreSnapshot? pending;
            bool preserveForNextStartup = false;
            try { pending = _store.Load(); }
            catch (Exception)
            {
                // An unreadable journal is still recovery evidence. Never turn a read
                // failure into permission to delete it.
                pending = null;
                preserveForNextStartup = true;
            }
            if (pending is not null)
            {
                try
                {
                    preserveForNextStartup = await RestoreUnderGateAsync(cancellationToken).ConfigureAwait(false) is
                        LockScreenTransactionResult.PendingVerification or
                        LockScreenTransactionResult.PreviousImageUnverified;
                }
                catch (Exception) { preserveForNextStartup = true; }
            }
            if (preserveForNextStartup)
            {
                // UpdateApplier only blocks the live journal. Moving it aside preserves
                // enough state for the next application startup to finish cache recovery.
                try { _store.QuarantineForUpdate(); }
                catch (Exception) { }
            }
            else
            {
                try { _store.ClearAll(); }
                catch (Exception) { }
            }
            return LockScreenTransactionResult.ForcedRestored;
        }
        finally
        {
            LockScreenOperationGate.Release();
        }
    }

    /// <summary>Recovers from a crash or shutdown: restores an expired/disabled transaction, reports otherwise.</summary>
    /// <param name="isEnabled">Whether the feature is currently enabled.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <param name="refreshActiveAfterResume">Refresh application-owned derived state without changing the deadline.</param>
    /// <returns>The recovery outcome.</returns>
    internal async Task<LockScreenTransactionResult> RecoverAsync(
        bool isEnabled,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken,
        bool refreshActiveAfterResume = false)
    {
        await LockScreenOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LockScreenRestoreSnapshot? pending = _store.Load();
            if (pending is null)
            {
                await _backend.RetryInactiveHistoryAsync(cancellationToken).ConfigureAwait(false);
                return LockScreenTransactionResult.NoActiveTransaction;
            }

            if (!isEnabled || nowUtc >= pending.RestoreAtUtc || pending.RestoreRequested || !pending.IsApplied)
                return await RestoreUnderGateAsync(cancellationToken,
                    isEnabled && pending.IsApplied && nowUtc >= pending.RestoreAtUtc ? nowUtc : null).ConfigureAwait(false);

            LockScreenImageOwnership ownership = _backend.CheckTemporaryImage(pending);
            if (ownership == LockScreenImageOwnership.TemporaryImageModeDrift)
            {
                await _backend.MaintainTemporaryImageAsync(pending, cancellationToken).ConfigureAwait(false);
                ownership = _backend.CheckTemporaryImage(pending);
            }
            if (ownership == LockScreenImageOwnership.TemporaryImage)
            {
                if (refreshActiveAfterResume)
                    await _backend.RefreshTemporaryImageAsync(pending, cancellationToken).ConfigureAwait(false);
                return LockScreenTransactionResult.Active;
            }
            if (ownership == LockScreenImageOwnership.Unknown)
                return LockScreenTransactionResult.PendingVerification;

            if (_backend.IsRestored(pending))
            {
                LastRestoredMode = pending.PreviousMode;
                ClearPending(pending);
                return LockScreenTransactionResult.Restored;
            }

            ClearPending(pending);
            return LockScreenTransactionResult.ExternalChangePreserved;
        }
        finally
        {
            LockScreenOperationGate.Release();
        }
    }

    /// <summary>Restore implementation assuming the gate is held; never runs concurrently.</summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>The transaction outcome.</returns>
    private async Task<LockScreenTransactionResult> RestoreUnderGateAsync(CancellationToken cancellationToken,
        DateTimeOffset? expiryTickUtc = null)
    {
        LockScreenRestoreSnapshot? pending = _store.Load();
        if (pending is null)
            return LockScreenTransactionResult.NoActiveTransaction;
        LastRestoredMode = pending.PreviousMode;
        LastRestoreUsedPictureFallback = false;

        // A blocked journal means the last restore could not prove a user-owned image.
        // A Picture journal stays inert until the guided Picture repair resolves it. This
        // guard must precede IsRestored: a coincidental native-state match is not permission
        // to delete the unresolved provenance record.
        if (pending.RestoreBlockedReason is { Length: > 0 })
        {
            if (pending.PreviousMode == LockScreenBackgroundMode.Picture)
                return LockScreenTransactionResult.PreviousImageUnverified;

            // Spotlight and Slideshow show Windows' own images. Handing the mode flags back
            // undoes exactly what apply changed and installs no application image, so no
            // user-owned source is needed. This is the only exit for a journal that was
            // blocked before the apply guard existed, and it never runs on a managed device.
            if (_policyProbe is not null)
            {
                (bool blockedManaged, bool blockedReadable) = _policyProbe();
                if (!blockedReadable) return LockScreenTransactionResult.PendingVerification;
                if (blockedManaged) return LockScreenTransactionResult.PreviousImageUnverified;
            }
            if (!await _backend.TryRestoreDynamicModeAsync(pending, _store.Save, cancellationToken)
                    .ConfigureAwait(false))
                return LockScreenTransactionResult.PendingVerification;
            LockScreenRestoreSnapshot released = _store.Load() ?? pending;
            RecordRestoreOutcome(released);
            ClearPending(released);
            return LockScreenTransactionResult.Restored;
        }

        // A dynamic mode may already be restored after a crash. IsRestored only accepts
        // a hidden dynamic URI once restore has been requested, so this shortcut cannot
        // close a journal while the prayer image may still hold the Picture slot.
        if (_backend.IsRestored(pending))
        {
            RecordRestoreOutcome(pending);
            ClearPending(pending);
            return LockScreenTransactionResult.Restored;
        }

        LockScreenImageOwnership ownership = _backend.CheckTemporaryImage(pending);
        if (ownership == LockScreenImageOwnership.Unknown)
            return LockScreenTransactionResult.PendingVerification;

        if (ownership == LockScreenImageOwnership.DifferentImage)
        {
            bool alreadyRestored = _backend.IsRestored(pending);
            ClearPending(pending);
            return alreadyRestored
                ? LockScreenTransactionResult.Restored
                : LockScreenTransactionResult.ExternalChangePreserved;
        }

        if (ownership == LockScreenImageOwnership.RestorationImage && !pending.RestoreRequested)
            return LockScreenTransactionResult.PendingVerification;
        // A manual restore already in progress must not start a slideshow on a later tick.
        if (pending.RestoreRequested && pending.MosqueImage is null && pending.PendingMosqueImage is null)
            expiryTickUtc = null;
        pending = pending with { RestoreRequested = true };
        if (await _backend.ShowExpiryMosqueAsync(pending, _store.Save, expiryTickUtc, cancellationToken).ConfigureAwait(false))
            return LockScreenTransactionResult.PendingVerification;
        try
        {
            _store.Save(pending);
            // Restore derived cache bytes before the final native image/mode operation.
            // This gives Windows a chance to reread the original generation instead of
            // leaving LockApp on the temporary cached image. The journal stays in place
            // until native verification completes, so a failure is retryable.
            await Task.Run(() => _backend.CompleteRecovery(pending), cancellationToken).ConfigureAwait(false);
            await _backend.RestoreJournaledAsync(pending, _store.Save, cancellationToken).ConfigureAwait(false);
        }
        catch (LockScreenPreviousImageUnverifiedException)
        {
            // No user-owned image can be proven. Keep the journal instead of closing it,
            // and record a machine-readable reason for the settings window and repair flow.
            LockScreenRestoreSnapshot blocked = _store.Load() ?? pending;
            _store.Save(blocked with { RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource });
            LastRestoredMode = blocked.PreviousMode;
            return LockScreenTransactionResult.PreviousImageUnverified;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file lock, antivirus scan, ACL transition, or temporary disk error does
            // not invalidate provenance. Keep the journal retryable and do not mark it
            // no-verified-source.
            return LockScreenTransactionResult.PendingVerification;
        }
        // Restore may repaint a fresh bridge/restore copy and persist its new identity.
        // Always verify and clear against the journal that is actually on disk.
        LockScreenRestoreSnapshot restored = _store.Load() ??
            throw new InvalidOperationException("The lock-screen restore journal disappeared during restoration.");
        if (!_backend.IsRestored(restored))
        {
            if (restored.Version == LockScreenRestoreSnapshot.CurrentVersion)
                return LockScreenTransactionResult.PendingVerification;
            throw new InvalidOperationException("Windows did not confirm restoration of the previous lock-screen state.");
        }

        RecordRestoreOutcome(restored);
        ClearPending(restored, cacheAlreadyRestored: true);
        return LockScreenTransactionResult.Restored;
    }

    private void RecordRestoreOutcome(LockScreenRestoreSnapshot snapshot)
    {
        LastRestoredMode = snapshot.PreviousMode;
        LastRestoreUsedPictureFallback = snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion &&
            snapshot.PreviousMode == LockScreenBackgroundMode.Picture &&
            snapshot.ReplacementImageSha256 is not null &&
            !string.Equals(snapshot.ReplacementImageSha256, snapshot.PreviousImageSha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rolls back a failed apply, deleting the journal when restoration is confirmed.</summary>
    /// <param name="snapshot">The snapshot to roll back.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>A task representing the rollback.</returns>
    private async Task RollBackFailedApplyAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        LockScreenImageOwnership ownership = _backend.CheckTemporaryImage(snapshot);
        if (ownership == LockScreenImageOwnership.Unknown)
            return;

        if (ownership == LockScreenImageOwnership.DifferentImage)
        {
            // The user (or Windows) selected a different source. Preserve it and release
            // only the obsolete journal; never write the prayer image back over it.
            ClearPending(snapshot);
            return;
        }

        snapshot = snapshot with { RestoreRequested = true };
        _store.Save(snapshot);
        if (ownership == LockScreenImageOwnership.TemporaryImage)
            await Task.Run(() => _backend.CompleteRecovery(snapshot), CancellationToken.None).ConfigureAwait(false);
        await _backend.RestoreJournaledAsync(snapshot, _store.Save, CancellationToken.None).ConfigureAwait(false);
        snapshot = _store.Load() ?? snapshot;
        if (!_backend.IsRestored(snapshot))
            return;

        ClearPending(snapshot, cacheAlreadyRestored: ownership == LockScreenImageOwnership.TemporaryImage);
    }

    /// <summary>Restores application-owned cache entries, deletes the journal, then cleans up managed files.</summary>
    /// <param name="snapshot">The snapshot to clear.</param>
    /// <param name="cacheAlreadyRestored">True when this restore sequence already recovered the cache.</param>
    private void ClearPending(LockScreenRestoreSnapshot snapshot, bool cacheAlreadyRestored = false)
    {
        // The journal must survive a failed cache restore so a later tick can retry.
        if (!cacheAlreadyRestored) _backend.CompleteRecovery(snapshot);
        _store.Delete();
        _backend.Cleanup(snapshot);
    }
}
