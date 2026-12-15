// File-backed journal store for restoring the original lock-screen state after a temporary change.
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace PrayerAutomation.UI;

/// <summary>Shared paths and managed-file checks for lock-screen temporary and restore images and the journal.</summary>
internal static class LockScreenStatePaths
{
    internal const string TemporaryImagePrefix = "PrayerAutomation-LockScreen-Temporary-";
    internal const string RestoreImagePrefix = "PrayerAutomation-Restore-Original-";
    internal const string BridgeImagePrefix = "PrayerAutomation-LockScreen-Bridge-";
    internal const string CacheBackupPrefix = "PrayerAutomation-Cache-Original-";
    /// <summary>Prefix of the fresh copy the guided mode-repair flow hands to Windows.</summary>
    internal const string RepairImagePrefix = "PrayerAutomation-Repair-Picture-";
    // Windows keys its derived lock-screen image cache by the source path. A reused
    // path can keep a stale (or empty) cache slot and render black or an old picture,
    // so each transaction gets a fresh managed name. The prefix still keeps
    // ownership checks and orphan cleanup intact.
    internal static string NewTemporaryImageName(string extension) =>
        TemporaryImagePrefix + Guid.NewGuid().ToString("N") + extension;
    internal static string NewRestoreImageName(string extension) =>
        RestoreImagePrefix + Guid.NewGuid().ToString("N") + extension;
    internal static string NewBridgeImageName(string extension) =>
        BridgeImagePrefix + Guid.NewGuid().ToString("N") + extension;
    internal const string JournalFileName = "lock-screen-restore.json";
    internal const string UpdateRecoveryFileName = "pending-update-cache-recovery.json";

    /// <summary>Default per-user directory used to store lock-screen restore state.</summary>
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PrayerAutomation",
        "LockScreen");

    /// <summary>Returns true when the path lives in the managed directory and starts with the expected prefix.</summary>
    /// <param name="path">Candidate file path.</param>
    /// <param name="expectedPrefix">Required file-name prefix.</param>
    /// <param name="directory">Managed directory that must contain the file.</param>
    /// <returns><c>true</c> if the path is a managed file.</returns>
    internal static bool IsManagedFile(string path, string expectedPrefix, string directory)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            string fullDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string directoryPrefix = fullDirectory + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase) &&
                   Path.GetFileName(fullPath).StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

/// <summary>JSON-file implementation of <see cref="ILockScreenRestoreStore"/> with atomic writes and quarantine handling.</summary>
internal sealed class FileLockScreenRestoreStore : ILockScreenRestoreStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, object> DirectoryLocks =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly string _directory;
    private readonly string _journalPath;
    private readonly string _updateRecoveryPath;
    private readonly object _sync;

    /// <summary>Initializes the store rooted at the given directory, or the default per-user directory.</summary>
    /// <param name="directory">Override directory; defaults to <see cref="LockScreenStatePaths.DefaultDirectory"/>.</param>
    internal FileLockScreenRestoreStore(string? directory = null)
    {
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
        _journalPath = Path.Combine(_directory, LockScreenStatePaths.JournalFileName);
        _updateRecoveryPath = Path.Combine(_directory, LockScreenStatePaths.UpdateRecoveryFileName);
        // The scheduler and guided-repair service create separate store instances for
        // the same directory. A process-wide per-directory lock makes compare-and-delete
        // atomic across those instances, so resolving a blocked journal cannot remove a
        // newer active transaction saved by the scheduler.
        _sync = DirectoryLocks.GetOrAdd(_directory, static _ => new object());
    }

    /// <summary>Loads and validates the restore snapshot, or null when no journal exists.</summary>
    /// <returns>The validated snapshot.</returns>
    /// <exception cref="InvalidDataException">Thrown when the journal is invalid or a quarantine is pending review.</exception>
    public LockScreenRestoreSnapshot? Load()
    {
        lock (_sync)
        {
            ThrowIfRecoveryBlocked();
            if (!File.Exists(_journalPath) && File.Exists(_updateRecoveryPath))
                File.Move(_updateRecoveryPath, _journalPath);
            if (!File.Exists(_journalPath)) return null;
            try
            {
                using FileStream stream = new(_journalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                LockScreenRestoreSnapshot? snapshot = JsonSerializer.Deserialize<LockScreenRestoreSnapshot>(stream, SerializerOptions);
                if (snapshot is null)
                    throw new InvalidDataException("Lock-screen restoration journal is empty.");
                Validate(snapshot);
                return snapshot;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                QuarantineInvalidJournal();
                throw new InvalidDataException("Lock-screen restoration journal is invalid; the current lock-screen state was left unchanged.", ex);
            }
        }
    }

    /// <summary>Validates and atomically writes the restore snapshot to the journal.</summary>
    /// <param name="snapshot">Snapshot to persist.</param>
    /// <exception cref="InvalidDataException">Thrown when the snapshot fails validation or a quarantine is pending review.</exception>
    public void Save(LockScreenRestoreSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Validate(snapshot);
        lock (_sync)
        {
            ThrowIfRecoveryBlocked();
            Directory.CreateDirectory(_directory);
            string temporaryPath = _journalPath + ".writing-" + Guid.NewGuid().ToString("N");
            try
            {
                using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, snapshot, SerializerOptions);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporaryPath, _journalPath, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Deletes the restore journal if it exists.</summary>
    public void Delete()
    {
        lock (_sync)
        {
            if (File.Exists(_journalPath)) File.Delete(_journalPath);
        }
    }

    /// <inheritdoc/>
    public bool TryDeleteBlocked()
    {
        lock (_sync)
        {
            LockScreenRestoreSnapshot? snapshot = Load();
            if (snapshot?.RestoreBlockedReason is not { Length: > 0 }) return false;
            File.Delete(_journalPath);
            return !File.Exists(_journalPath);
        }
    }

    /// <inheritdoc/>
    public void QuarantineForUpdate()
    {
        lock (_sync)
        {
            if (!File.Exists(_journalPath)) return;
            if (File.Exists(_updateRecoveryPath))
                throw new IOException("A previous update recovery journal is still pending.");
            File.Move(_journalPath, _updateRecoveryPath);
        }
    }

    /// <summary>Deletes the restore journal and every quarantined variant; used for explicit user cancellation.</summary>
    public void ClearAll()
    {
        lock (_sync)
        {
            try { if (File.Exists(_journalPath)) File.Delete(_journalPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { if (File.Exists(_updateRecoveryPath)) File.Delete(_updateRecoveryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (!Directory.Exists(_directory)) return;
            foreach (string path in Directory.EnumerateFiles(_directory,
                         LockScreenStatePaths.JournalFileName + ".invalid-*", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Blocks new operations when a quarantined journal is awaiting explicit review.</summary>
    private void ThrowIfRecoveryBlocked()
    {
        if (Directory.Exists(_directory) && Directory.EnumerateFiles(_directory,
                LockScreenStatePaths.JournalFileName + ".invalid-*", SearchOption.TopDirectoryOnly).Any())
            throw new InvalidDataException("A quarantined lock-screen journal requires explicit review; new image changes are blocked.");
    }

    /// <summary>Renames an unreadable journal aside so it can be reviewed manually.</summary>
    private void QuarantineInvalidJournal()
    {
        try
        {
            if (!File.Exists(_journalPath)) return;
            string invalidPath = _journalPath + ".invalid-" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.Move(_journalPath, invalidPath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Validates version, mode consistency, and managed image paths/hashes of a snapshot.</summary>
    /// <param name="snapshot">Snapshot to validate.</param>
    /// <exception cref="InvalidDataException">Thrown when the snapshot is inconsistent or unsafe.</exception>
    private void Validate(LockScreenRestoreSnapshot snapshot)
    {
        if (snapshot.Version is not (1 or 2 or LockScreenRestoreSnapshot.CurrentVersion) || snapshot.RestoreAtUtc == default)
            throw new InvalidDataException("Unsupported or incomplete lock-screen journal version.");
        if (snapshot.PreviousMode is not (LockScreenBackgroundMode.Picture or LockScreenBackgroundMode.Slideshow or LockScreenBackgroundMode.Spotlight))
            throw new InvalidDataException("Unknown previous lock-screen mode.");
        if (LockScreenModeLogic.Resolve(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled) != snapshot.PreviousMode)
            throw new InvalidDataException("Lock-screen mode flags do not match the saved mode.");
        if (!LockScreenStatePaths.IsManagedFile(snapshot.TemporaryImagePath, LockScreenStatePaths.TemporaryImagePrefix, _directory) ||
            !IsSha256(snapshot.TemporaryImageSha256))
            throw new InvalidDataException("Temporary lock-screen image path or hash is invalid.");

        bool hasBridge = snapshot.BridgeImagePath is not null || snapshot.BridgeImageSha256 is not null ||
                         snapshot.BridgeImageSource != LockScreenBridgeSource.None ||
                         snapshot.ActiveBridgeImagePath is not null;
        if (snapshot.Version == LockScreenRestoreSnapshot.CurrentVersion)
            ValidateCurrentImages(snapshot, _directory);
        else if (snapshot.PreviousMode == LockScreenBackgroundMode.Picture)
        {
            if (!LockScreenStatePaths.IsManagedFile(snapshot.PreviousImagePath ?? "", LockScreenStatePaths.RestoreImagePrefix, _directory) ||
                !IsSha256(snapshot.PreviousImageSha256))
                throw new InvalidDataException("Previous Picture-mode image backup is invalid.");
            if (hasBridge)
                throw new InvalidDataException("A Picture-mode journal must not contain a dynamic bridge image.");
        }
        else if (snapshot.PreviousImagePath is not null || snapshot.PreviousImageSha256 is not null)
        {
            throw new InvalidDataException("A Spotlight/slideshow journal must not contain a Picture-mode image backup.");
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
                !IsSha256(snapshot.BridgeImageSha256) ||
                snapshot.BridgeImageSource is not (LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.EmbeddedBundle))
                throw new InvalidDataException("The dynamic lock-screen bridge image is invalid.");
            if (snapshot.ActiveBridgeImagePath is not null &&
                !LockScreenStatePaths.IsManagedFile(snapshot.ActiveBridgeImagePath,
                    LockScreenStatePaths.BridgeImagePrefix, _directory))
                throw new InvalidDataException("The active bridge image path is invalid.");
        }
        if (snapshot.Version < LockScreenRestoreSnapshot.CurrentVersion && snapshot.PreviousImageUnavailable &&
            (snapshot.PreviousMode != LockScreenBackgroundMode.Spotlight ||
             snapshot.PreviousSlideshowEnabled != 0 || snapshot.PreviousSpotlightEnabled != 1))
            throw new InvalidDataException("An unavailable Picture source must journal Spotlight as the safe restore target.");
        if (snapshot.RestoreBlockedReason is { Length: > 0 } blockedReason &&
            blockedReason.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            throw new InvalidDataException("The blocked restore reason is not recognised.");
        if (snapshot.CacheBackups is null)
            throw new InvalidDataException("The derived-cache recovery list is missing.");
        foreach (LockScreenCacheBackup backup in snapshot.CacheBackups)
        {
            if (backup is null || !LockScreenStatePaths.IsManagedFile(backup.BackupPath, LockScreenStatePaths.CacheBackupPrefix, _directory) ||
                string.IsNullOrWhiteSpace(backup.TargetPath) || !IsSha256(backup.OriginalSha256) ||
                backup.AppliedSha256 is null || backup.PendingSha256 is null ||
                (backup.AppliedSha256.Length != 0 && !IsSha256(backup.AppliedSha256)) ||
                (backup.PendingSha256.Length != 0 && !IsSha256(backup.PendingSha256)) ||
                !IsOwnerToken(backup.OwnerToken))
                throw new InvalidDataException("A derived-cache recovery record is invalid.");
        }
    }

    internal static void ValidateCurrentImages(LockScreenRestoreSnapshot snapshot, string directory)
    {
        bool HasValidPair(string? path, string? hash, string prefix) => path is null
            ? hash is null
            : IsSha256(hash) && LockScreenStatePaths.IsManagedFile(path, prefix, directory);

        bool picture = snapshot.PreviousMode == LockScreenBackgroundMode.Picture;
        if (LockScreenModeLogic.Resolve(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled) != snapshot.PreviousMode ||
            snapshot.PreviousMode == LockScreenBackgroundMode.Unknown ||
            !HasValidPair(snapshot.PreviousImagePath, snapshot.PreviousImageSha256, LockScreenStatePaths.RestoreImagePrefix) ||
            (!picture && snapshot.PreviousImagePath is not null) ||
            snapshot.PreviousImageUnavailable != (picture ? snapshot.PreviousImagePath is null : snapshot.BridgeImagePath is null) ||
            (snapshot.CapturedImageSha256 is not null &&
                (snapshot.CapturedImagePath is null || !IsSha256(snapshot.CapturedImageSha256))))
            throw new InvalidDataException("The captured lock-screen mode or original image is invalid.");

        if (!HasValidPair(snapshot.BridgeImagePath, snapshot.BridgeImageSha256, LockScreenStatePaths.BridgeImagePrefix) ||
            snapshot.ActiveBridgeImagePath is not null ||
            (snapshot.BridgeImagePath is null
                ? snapshot.BridgeImageSource != LockScreenBridgeSource.None
                : picture || snapshot.BridgeImageSource is not (LockScreenBridgeSource.NativeStream or
                    LockScreenBridgeSource.CacheSlot)))
            throw new InvalidDataException("The saved lock-screen bridge is invalid.");

        if (!HasValidPair(snapshot.ReplacementImagePath, snapshot.ReplacementImageSha256,
                picture ? LockScreenStatePaths.RestoreImagePrefix : LockScreenStatePaths.BridgeImagePrefix) ||
            (!snapshot.RestoreRequested && (snapshot.ReplacementImagePath is not null || snapshot.DynamicModeRestoreStarted)) ||
            (picture && snapshot.DynamicModeRestoreStarted))
            throw new InvalidDataException("The replacement lock-screen image or restore phase is invalid.");

        string prefix = picture ? LockScreenStatePaths.RestoreImagePrefix : LockScreenStatePaths.BridgeImagePrefix;
        bool ValidMosque(LockScreenMosqueImage? image) => image is null ||
            (image.Path is not null && HasValidPair(image.Path, image.Sha256, prefix) &&
                (image.RenderedSha256 is null || IsSha256(image.RenderedSha256)));
        if (!ValidMosque(snapshot.MosqueImage) || !ValidMosque(snapshot.PendingMosqueImage) ||
            (!snapshot.RestoreRequested && (snapshot.MosqueImage is not null || snapshot.PendingMosqueImage is not null)) ||
            (snapshot.NextMosqueAtUtc.HasValue && snapshot.MosqueImage is null))
            throw new InvalidDataException("The mosque slideshow journal is invalid.");
    }

    /// <summary>Validates the optional transaction identity used by displaced cache artifacts.</summary>
    private static bool IsOwnerToken(string? value) => value is not null &&
        (value.Length == 0 || value.Length == 32 && value.All(Uri.IsHexDigit));

    /// <summary>Returns true when the value is a 64-character hex string, i.e. a SHA-256 hash.</summary>
    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64) return false;
        foreach (char c in value)
            if (!Uri.IsHexDigit(c)) return false;
        return true;
    }
}
