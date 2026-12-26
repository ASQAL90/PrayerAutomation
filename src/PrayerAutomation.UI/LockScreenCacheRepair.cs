using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Creates a correctly encoded image for one derived cache target.</summary>
internal interface ILockScreenCacheImageEncoder
{
    /// <summary>Writes a new image without overwriting an existing file.</summary>
    void Encode(string sourcePath, string destinationPath, int width, int height);
}

/// <summary>Repairs access to the current user's derived cache after explicit UAC consent.</summary>
internal interface ILockScreenCachePermission
{
    void RefreshAccess() => EnsureAccess();
    /// <summary>Requests the narrowly scoped permission repair.</summary>
    void EnsureAccess();
}

/// <summary>Application-owned derived-cache apply, recovery, and cleanup boundary.</summary>
internal interface ILockScreenCacheRepair
{
    /// <summary>Replaces derived cache files and journals every original before each write.</summary>
    void Apply(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        CancellationToken cancellationToken);
    /// <summary>Restores only cache generations still owned by this snapshot.</summary>
    void Restore(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken);
    void RefreshMosqueVariants(LockScreenRestoreSnapshot snapshot, LockScreenMosqueImage mosque,
        Func<bool> stillSelected, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? writtenSlots = null) { }
    /// <summary>
    /// Rewrites stale resolution variants in every slot whose master is the image that
    /// was just restored. The master stays the source of truth, so no user picture is
    /// deleted and no slot without that master is touched.
    /// </summary>
    void ReconcileVariantsForMaster(LockScreenRestoreSnapshot snapshot, string masterSha256,
        Func<bool> stillCurrent, CancellationToken cancellationToken) { }
    /// <summary>Deletes application-managed original backups after the journal is closed.</summary>
    void Cleanup(LockScreenRestoreSnapshot snapshot);
    /// <summary>
    /// Copies the image Windows kept in a derived cache slot into a managed bridge file.
    /// The read is read-only and never requests elevation. Slots are tried in the order
    /// the binary uses them (Spotlight: O, Z, A-G; Slideshow: Z, A-G).
    /// </summary>
    /// <param name="mode">Dynamic mode that was active before the temporary image.</param>
    /// <param name="isAcceptableHash">Callback that rejects application artwork and the
    /// stock Windows image; the caller owns that classification.</param>
    /// <param name="cancellationToken">Token to cancel the copy.</param>
    /// <returns>The managed copy path, or null when no acceptable image was found.</returns>
    string? TryCopyPreferredSlotImage(LockScreenBackgroundMode mode, Func<string, bool> isAcceptableHash,
        CancellationToken cancellationToken) => null;
}

/// <summary>
/// Optional SystemData cache repair. This is deliberately separate from the public WinRT
/// personalization path and is never invoked unless the user enables the advanced option.
/// </summary>
internal sealed class WindowsLockScreenCacheRepair : ILockScreenCacheRepair
{
    private const string MainImageName = "LockScreen.jpg";
    private const string VariantSuffix = "_notdimmed.jpg";
    private readonly string _managedDirectory;
    private readonly string _cacheRoot;
    private readonly ILockScreenCachePermission _permission;
    private readonly ILockScreenCacheImageEncoder _encoder;
    private readonly Action<string, string>? _trace;
    private readonly Action<string> _deleteVariant;

    /// <summary>Initializes the cache repair with injectable boundaries for isolated tests.</summary>
    internal WindowsLockScreenCacheRepair(
        string managedDirectory,
        string? cacheRoot = null,
        ILockScreenCachePermission? permission = null,
        ILockScreenCacheImageEncoder? encoder = null,
        Action<string, string>? trace = null,
        Action<string>? deleteVariant = null)
    {
        _managedDirectory = Path.GetFullPath(managedDirectory);
        _cacheRoot = LockScreenCacheAccess.NormalizeCacheRoot(
            cacheRoot ?? LockScreenCacheAccess.CurrentUserCacheRoot());
        _permission = permission ?? new WindowsLockScreenCachePermission();
        _encoder = encoder ?? new WpfLockScreenCacheImageEncoder();
        _trace = trace;
        _deleteVariant = deleteVariant ?? DeleteKnownFile;
    }

    /// <inheritdoc/>
    public void Apply(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(persist);
        if (snapshot.PreviousMode != LockScreenBackgroundMode.Picture && snapshot.CacheBackups.Count == 0)
            return;
        Directory.CreateDirectory(_managedDirectory);
        string[] targets = snapshot.PreviousMode == LockScreenBackgroundMode.Picture
            ? EnumerateTargetsWithRetry(snapshot, cancellationToken)
            : snapshot.CacheBackups.Select(backup => backup.TargetPath)
                .Where(path => !IsFallbackSlot(Path.GetDirectoryName(path))).ToArray();

        Trace("apply-start", $"targets={targets.Length} existingBackups={snapshot.CacheBackups.Count} visual=unverified");
        foreach (string target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WithAccess(() =>
            {
                ApplyOne(snapshot, target, persist, cancellationToken);
                return true;
            });
        }
        Trace("apply-result", $"targets={targets.Length} backups={snapshot.CacheBackups.Count} verification=file-only visual=unverified");
    }

    /// <inheritdoc/>
    public void Restore(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.CacheBackups.Count == 0) return;
        Trace("restore-start", $"backups={snapshot.CacheBackups.Count} visual=unverified");
        // Restore masters first. Windows regenerates derived variants from the master,
        // so restoring a variant while the prayer master is still active recreates the
        // stale variant that this release exists to prevent.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int index = snapshot.CacheBackups.Count - 1; index >= 0; index--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LockScreenCacheBackup backup = snapshot.CacheBackups[index];
                bool isMaster = IsMasterTarget(backup.TargetPath);
                if ((pass == 0) != isMaster) continue;
                WithAccess(() =>
                {
                    RestoreOne(snapshot, backup, cancellationToken);
                    return true;
                });
            }
        }
        Trace("restore-result", $"backups={snapshot.CacheBackups.Count} verification=file-only visual=unverified");
    }

    public void RefreshMosqueVariants(LockScreenRestoreSnapshot snapshot, LockScreenMosqueImage mosque,
        Func<bool> stillSelected, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? writtenSlots = null)
    {
        if (mosque.RenderedSha256 is null || !stillSelected() ||
            ComputeSha256(snapshot.TemporaryImagePath) != snapshot.TemporaryImageSha256) return;

        HashSet<string>? journaled = writtenSlots is { Count: > 0 }
            ? writtenSlots.Select(NormalizeSlotName).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        // Only the per-user tree is written. The machine tree is counted for diagnostics
        // elsewhere in the app; this repair never asks for permission to change it.
        RefreshMosqueVariantsInRoot(_cacheRoot, snapshot, mosque, stillSelected, cancellationToken, journaled);
    }

    private void RefreshMosqueVariantsInRoot(string root, LockScreenRestoreSnapshot snapshot,
        LockScreenMosqueImage mosque, Func<bool> stillSelected,
        CancellationToken cancellationToken, HashSet<string>? journaled)
    {
        if (!Directory.Exists(root)) return;
        foreach (string directory in Directory.EnumerateDirectories(root, "LockScreen_*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsFallbackSlot(directory)) continue;
            string slotName = Path.GetFileName(directory);
            string master = Path.Combine(directory, MainImageName);
            LockScreenCacheAccess.ValidateCacheTarget(root, master);
            if (!File.Exists(master)) continue;
            DateTime masterWrite = File.GetLastWriteTimeUtc(master);
            // Positive content proof is mandatory. The lease journal may narrow the
            // candidate slots, but a newer timestamp or journal entry by itself never
            // authorizes application artwork to overwrite a user-image derivative.
            bool contentMatches = LockScreenCacheProofPolicy.IsMosqueContent(
                ComputeSha256(master), mosque.Sha256, mosque.RenderedSha256,
                WindowsLockScreenImageBackend.MatchesReencodedImage(mosque.Path, master, cancellationToken));
            bool journalContainsSlot = journaled?.Contains(slotName) == true;
            if (!LockScreenCacheProofPolicy.CanRefreshVariant(
                    contentMatches, journaled is not null, journalContainsSlot)) continue;

            foreach (string target in LockScreenCacheAccess.EnumerateSupportedImages(root, directory))
            {
                (int width, int height) = CacheDimensions(target);
                if (width == 0 || (long)width * height > 16_000_000 || File.GetLastWriteTimeUtc(target) >= masterWrite) continue;
                WithSlotAccess(() =>
                {
                    RefreshVariant(root, target, master, masterWrite, width, height, mosque);
                    return true;
                }, mayElevate: true);
            }
        }

        void RefreshVariant(string slotRoot, string target, string master, DateTime masterWrite, int width, int height,
            LockScreenMosqueImage mosque)
        {
            string existing = ComputeSha256(target);
            LockScreenCacheBackup? backup = snapshot.CacheBackups.FirstOrDefault(item =>
                string.Equals(item.TargetPath, target, StringComparison.OrdinalIgnoreCase));
            string staged = Path.Combine(Path.GetDirectoryName(target)!, "." + Guid.NewGuid().ToString("N") + ".ayojamaah.tmp");
            try
            {
                // The slot already holds this mosque as its master. Any older derivative in
                // the same slot is leftover from the previous occupant (the user's picture or
                // an earlier prayer image) and would be the picture Windows renders at that
                // resolution. Re-encode it from the mosque; the user's source file is untouched.
                _encoder.Encode(mosque.Path, staged, width, height);
                LockScreenCacheAccess.ValidateCacheTarget(slotRoot, target);
                bool masterStillMatches = LockScreenCacheProofPolicy.IsMosqueContent(
                    ComputeSha256(master), mosque.Sha256, mosque.RenderedSha256,
                    WindowsLockScreenImageBackend.MatchesReencodedImage(mosque.Path, master, cancellationToken));
                bool masterTimestampUnchanged = File.GetLastWriteTimeUtc(master) == masterWrite;
                bool targetUnchanged = File.GetLastWriteTimeUtc(target) < masterWrite &&
                    ComputeSha256(target) == existing;
                if (!stillSelected() || !LockScreenCacheProofPolicy.CanCommitVariantReplacement(
                        masterStillMatches, masterTimestampUnchanged, targetUnchanged)) return;

                string replacementHash = ComputeSha256(staged);
                ReplaceVerified(staged, target, File.GetAttributes(target), backup?.OwnerToken ?? Guid.NewGuid().ToString("N"),
                    replacementHash, existing, cancellationToken, () =>
                    {
                        if (!stillSelected()) return false;
                        bool masterContentStillMatches = LockScreenCacheProofPolicy.IsMosqueContent(
                            ComputeSha256(master), mosque.Sha256, mosque.RenderedSha256,
                            WindowsLockScreenImageBackend.MatchesReencodedImage(mosque.Path, master, cancellationToken));
                        bool masterWriteStillUnchanged = File.GetLastWriteTimeUtc(master) == masterWrite;
                        bool targetHasReplacement = string.Equals(
                            ComputeSha256(target), replacementHash, StringComparison.OrdinalIgnoreCase);
                        return LockScreenCacheProofPolicy.CanCommitVariantReplacement(
                            masterContentStillMatches, masterWriteStillUnchanged, targetHasReplacement);
                    });
                Trace("mosque-variant-refreshed", $"slot={Path.GetFileName(Path.GetDirectoryName(target))} visual=unverified");
            }
            finally
            {
                TryDelete(staged);
            }
        }
    }

    /// <inheritdoc/>
    public void ReconcileVariantsForMaster(LockScreenRestoreSnapshot snapshot, string masterSha256,
        Func<bool> stillCurrent, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(masterSha256) || !stillCurrent()) return;
        // Only the per-user tree is written; the machine tree is never modified here.
        ReconcileRoot(_cacheRoot, snapshot, masterSha256, stillCurrent, cancellationToken);
    }

    private void ReconcileRoot(string root, LockScreenRestoreSnapshot snapshot, string masterSha256,
        Func<bool> stillCurrent, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root)) return;
        foreach (string directory in Directory.EnumerateDirectories(root, "LockScreen_*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsFallbackSlot(directory)) continue;
            string master = Path.Combine(directory, MainImageName);
            LockScreenCacheAccess.ValidateCacheTarget(root, master);
            if (!File.Exists(master) ||
                !string.Equals(ComputeSha256(master), masterSha256, StringComparison.OrdinalIgnoreCase)) continue;
            DateTime masterWrite = File.GetLastWriteTimeUtc(master);
            foreach (string target in LockScreenCacheAccess.EnumerateSupportedImages(root, directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.Equals(target, master, StringComparison.OrdinalIgnoreCase) ||
                    File.GetLastWriteTimeUtc(target) >= masterWrite) continue;
                (int width, int height) = CacheDimensions(target);
                if (width == 0 || (long)width * height > 16_000_000) continue;
                WithSlotAccess(() =>
                {
                    ReconcileVariant(root, master, masterWrite, target, width, height, masterSha256, snapshot,
                        stillCurrent, cancellationToken);
                    return true;
                }, mayElevate: true);
            }
        }
    }

    private void ReconcileVariant(string root, string master, DateTime masterWrite, string target, int width, int height,
        string masterSha256, LockScreenRestoreSnapshot snapshot, Func<bool> stillCurrent, CancellationToken cancellationToken)
    {
        string existing = ComputeSha256(target);
        string staged = Path.Combine(Path.GetDirectoryName(target)!, "." + Guid.NewGuid().ToString("N") + ".ayojamaah.tmp");
        try
        {
            // Encode from the slot master, not from a managed copy that cleanup may delete.
            // The master is the image Windows restored and remains the source of truth.
            _encoder.Encode(master, staged, width, height);
            LockScreenCacheAccess.ValidateCacheTarget(root, target);
            if (!stillCurrent() || File.GetLastWriteTimeUtc(master) != masterWrite ||
                !string.Equals(ComputeSha256(master), masterSha256, StringComparison.OrdinalIgnoreCase) ||
                File.GetLastWriteTimeUtc(target) >= masterWrite || ComputeSha256(target) != existing) return;
            LockScreenCacheBackup? backup = snapshot.CacheBackups.FirstOrDefault(item =>
                string.Equals(item.TargetPath, target, StringComparison.OrdinalIgnoreCase));
            string replacementHash = ComputeSha256(staged);
            ReplaceVerified(staged, target, File.GetAttributes(target), backup?.OwnerToken ?? Guid.NewGuid().ToString("N"),
                replacementHash, existing, cancellationToken, () =>
                {
                    if (!stillCurrent()) return false;
                    bool masterStillMatches = string.Equals(
                        ComputeSha256(master), masterSha256, StringComparison.OrdinalIgnoreCase);
                    bool masterTimestampUnchanged = File.GetLastWriteTimeUtc(master) == masterWrite;
                    bool targetHasReplacement = string.Equals(
                        ComputeSha256(target), replacementHash, StringComparison.OrdinalIgnoreCase);
                    return LockScreenCacheProofPolicy.CanCommitVariantReplacement(
                        masterStillMatches, masterTimestampUnchanged, targetHasReplacement);
                });
            Trace("restore-variant-reconciled",
                $"slot={Path.GetFileName(Path.GetDirectoryName(target))} visual=unverified");
        }
        finally
        {
            TryDelete(staged);
        }
    }

    private static string NormalizeSlotName(string name) =>
        name.StartsWith("LockScreen_", StringComparison.OrdinalIgnoreCase) ? name : "LockScreen_" + name;

    /// <inheritdoc/>
    public void Cleanup(LockScreenRestoreSnapshot snapshot)
    {
        foreach (LockScreenCacheBackup backup in snapshot.CacheBackups)
        {
            if (!LockScreenStatePaths.IsManagedFile(backup.BackupPath, LockScreenStatePaths.CacheBackupPrefix, _managedDirectory)) continue;
            try
            {
                if (File.Exists(backup.BackupPath)) File.Delete(backup.BackupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace("cleanup-error", $"category={ex.GetType().Name}");
            }
        }
    }

    /// <inheritdoc/>
    public string? TryCopyPreferredSlotImage(LockScreenBackgroundMode mode, Func<string, bool> isAcceptableHash,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isAcceptableHash);
        string[] slots = LockScreenBridgeCapturePolicy.PreferredSlots(mode);
        if (slots.Length == 0) return null;
        try { Directory.CreateDirectory(_managedDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        var roots = new List<string> { _cacheRoot };
        try
        {
            string machine = LockScreenCacheAccess.MachineCacheRoot();
            if (!string.Equals(machine, _cacheRoot, StringComparison.OrdinalIgnoreCase)) roots.Add(machine);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or
            System.Security.SecurityException) { }

        foreach (string slotName in slots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (string root in roots)
            {
                string slotDirectory = Path.Combine(root, slotName);
                IReadOnlyList<string> candidates;
                try
                {
                    if (!Directory.Exists(slotDirectory)) continue;
                    candidates = LockScreenCacheAccess.EnumerateSupportedImages(root, slotDirectory);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
                    UnauthorizedAccessException or System.Security.SecurityException)
                {
                    continue;
                }

                foreach (string candidate in candidates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string? copy = TryCopySlotCandidate(candidate, slotName, isAcceptableHash);
                    if (copy is not null) return copy;
                }
            }
        }

        Trace("bridge-slot-miss", $"mode={mode} visual=unverified");
        return null;
    }

    /// <summary>Copies one candidate and returns the managed path only when its bytes are acceptable.</summary>
    private string? TryCopySlotCandidate(string candidate, string slotName, Func<string, bool> isAcceptableHash)
    {
        string destination = Path.Combine(_managedDirectory,
            LockScreenStatePaths.NewBridgeImageName(".jpg"));
        try
        {
            using (FileStream source = new(candidate, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            using (FileStream target = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(target);
            string hash;
            using (FileStream file = File.OpenRead(destination))
                hash = Convert.ToHexString(SHA256.HashData(file));
            if (!isAcceptableHash(hash))
            {
                TryDeleteBridgeFile(destination);
                return null;
            }
            Trace("bridge-slot-copy",
                $"slot={slotName} source={Path.GetFileName(candidate)} visual=unverified");
            return destination;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.Security.SecurityException)
        {
            TryDeleteBridgeFile(destination);
            return null;
        }
    }

    private static void TryDeleteBridgeFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Deletes one cache image after clearing a read-only attribute.</summary>
    private static void DeleteKnownFile(string path)
    {
        if (!File.Exists(path)) return;
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }

    /// <summary>Allows a short bounded settling period for derivatives created by the first WinRT apply.</summary>
    private string[] EnumerateTargetsWithRetry(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string[] targets = WithAccess(() => EnumerateTargets(snapshot));
                if (targets.Length > 0) return targets;
                // The cache exists but every slot belongs to this application (or has no
                // derivatives). There is no user slot to repair; do not fail the apply.
                if (Directory.Exists(_cacheRoot)) return targets;
            }
            catch (DirectoryNotFoundException) when (attempt < 9)
            {
                // The first setter may not have created the user's cache root yet.
            }
            if (attempt == 9) break;
            Trace("cache-settling", $"attempt={attempt + 1} delayMs=500");
            Thread.Sleep(500);
        }
        throw new FileNotFoundException("No existing derived lock-screen cache images were found.");
    }

    /// <summary>Enumerates only user-owned cache derivatives; application slots are left for cleanup.</summary>
    private string[] EnumerateTargets(LockScreenRestoreSnapshot snapshot)
    {
        if (!Directory.Exists(_cacheRoot))
            throw new DirectoryNotFoundException("The current user's derived lock-screen cache is unavailable.");
        var targets = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string directory in Directory.EnumerateDirectories(_cacheRoot, "LockScreen_*", SearchOption.TopDirectoryOnly))
        {
            if (IsFallbackSlot(directory)) continue;
            string main = Path.Combine(directory, MainImageName);
            // Validate the slot before following it for any content enumeration.
            LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, main);
            if (File.Exists(main) &&
                string.Equals(ComputeSha256(main), snapshot.TemporaryImageSha256, StringComparison.OrdinalIgnoreCase))
            {
                // This slot contains the transaction image from this or an earlier apply.
                // Backing it up would make the prayer image look like a user original and
                // preserve it across every later restore.
                Trace("skip-application-slot", $"slot={Path.GetFileName(directory)} visual=unverified");
                continue;
            }
            if (File.Exists(main)) targets.Add(main);
            foreach (string variant in Directory.EnumerateFiles(directory, "*" + VariantSuffix, SearchOption.TopDirectoryOnly))
            {
                // An unexpected name stays outside the transaction instead of aborting it:
                // the backup scope is the master plus supported `_notdimmed` derivatives.
                if (!LockScreenCacheAccess.IsSupportedImageName(Path.GetFileName(variant))) continue;
                LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, variant);
                targets.Add(variant);
            }
        }
        return targets.ToArray();
    }

    private static bool IsFallbackSlot(string? directory) => string.Equals(Path.GetFileName(directory),
        LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Backs up and replaces one target, preserving its original generation across retries.</summary>
    private void ApplyOne(LockScreenRestoreSnapshot snapshot, string target,
        Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
    {
        LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, target);
        LockScreenCacheBackup? backup = snapshot.CacheBackups.FirstOrDefault(item =>
            string.Equals(item.TargetPath, target, StringComparison.OrdinalIgnoreCase));
        if (backup is null)
        {
            string backupPath = Path.Combine(_managedDirectory, LockScreenStatePaths.CacheBackupPrefix + Guid.NewGuid().ToString("N") + ".jpg");
            File.Copy(target, backupPath, overwrite: false);
            string originalHash = ComputeSha256(backupPath);
            if (!string.Equals(ComputeSha256(target), originalHash, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(backupPath);
                throw new IOException("The derived cache changed while its original was being backed up.");
            }
            backup = new LockScreenCacheBackup(target, backupPath, originalHash, "",
                (int)File.GetAttributes(target), PendingSha256: "",
                OwnerToken: Guid.NewGuid().ToString("N"));
            snapshot.CacheBackups.Add(backup);
            persist(snapshot);
        }
        else
        {
            ValidateBackup(backup);
        }

        void Save(LockScreenCacheBackup updated)
        {
            int index = snapshot.CacheBackups.IndexOf(backup);
            if (index < 0) throw new InvalidOperationException("The cache recovery record disappeared during apply.");
            backup = updated;
            snapshot.CacheBackups[index] = updated;
            persist(snapshot);
        }

        (int width, int height) = CacheDimensions(target);
        string staged = Path.Combine(Path.GetDirectoryName(target)!,
            "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".ayojamaah.tmp");
        try
        {
            _encoder.Encode(snapshot.TemporaryImagePath, staged, width, height);
            string desiredHash = ComputeSha256(staged);
            string currentHash = ComputeSha256(target);

            // A pending hash from an interrupted earlier attempt is committed only after
            // the same bytes are observed on disk. The previous committed hash remains valid.
            if (backup.PendingSha256.Length != 0 &&
                string.Equals(currentHash, backup.PendingSha256, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(currentHash, backup.AppliedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Save(backup with { AppliedSha256 = backup.PendingSha256, PendingSha256 = "" });
                currentHash = ComputeSha256(target);
            }

            if (string.Equals(currentHash, desiredHash, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(backup.AppliedSha256, desiredHash, StringComparison.OrdinalIgnoreCase) ||
                    backup.PendingSha256.Length != 0)
                    Save(backup with { AppliedSha256 = desiredHash, PendingSha256 = "" });
                return;
            }
            if (!MatchesGeneration(currentHash, backup.OriginalSha256, backup.AppliedSha256, backup.PendingSha256))
                throw new IOException("The derived cache changed after its original backup; the write was refused.");

            string expectedReplacedHash = currentHash;
            Save(backup with { PendingSha256 = desiredHash });
            // Persistence is also a race boundary: never replace a generation different
            // from the one that was checked before the pending journal write.
            if (!string.Equals(ComputeSha256(target), expectedReplacedHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The derived cache changed while the pending write was journaled.");
            ReplaceVerified(staged, target, backup, desiredHash, expectedReplacedHash, cancellationToken);
            Save(backup with { AppliedSha256 = desiredHash, PendingSha256 = "" });
        }
        finally
        {
            TryDelete(staged);
        }
    }

    /// <summary>Returns true when the target is a slot's master image.</summary>
    /// <param name="path">Cache target path.</param>
    /// <returns>True for <c>LockScreen.jpg</c>.</returns>
    private static bool IsMasterTarget(string path) =>
        string.Equals(Path.GetFileName(path), MainImageName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Restores one original only when the target is absent, original, or still application-owned.</summary>
    private void RestoreOne(LockScreenRestoreSnapshot snapshot, LockScreenCacheBackup backup,
        CancellationToken cancellationToken)
    {
        ValidateBackup(backup);
        if (!string.Equals(ComputeSha256(backup.BackupPath), backup.OriginalSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A derived-cache original backup failed its hash validation.");
        string directory = Path.GetDirectoryName(backup.TargetPath)!;
        if (!Directory.Exists(directory))
        {
            // Windows recycles LockScreen_* cache slots between apply and restore. A slot
            // it already removed has no derived file to restore and must not abort the
            // remaining backups or keep the lock screen on the temporary transaction.
            Trace("restore-skip-missing-slot", $"slot={Path.GetFileName(directory)} visual=unverified");
            return;
        }
        try
        {
            if (TryRestoreDisplacedGeneration(backup, cancellationToken)) return;
            if (!IsMasterTarget(backup.TargetPath) && !IsFallbackSlot(directory) &&
                TryHandleStaleVariant(snapshot, backup)) return;
        }
        catch (DirectoryNotFoundException)
        {
            Trace("restore-skip-missing-slot", $"slot={Path.GetFileName(directory)} visual=unverified");
            return;
        }

        string expectedReplacedHash = "";
        if (File.Exists(backup.TargetPath))
        {
            string currentHash = ComputeSha256(backup.TargetPath);
            if (string.Equals(currentHash, backup.OriginalSha256, StringComparison.OrdinalIgnoreCase)) return;
            if (!MatchesGeneration(currentHash, backup.AppliedSha256, backup.PendingSha256))
            {
                // Windows or the user produced a newer generation; do not overwrite it.
                Trace("restore-external-preserved", "target=changed-by-external-writer visual=unverified");
                return;
            }
            expectedReplacedHash = currentHash;
        }

        string staged = Path.Combine(directory,
            "." + Path.GetFileName(backup.TargetPath) + "." + Guid.NewGuid().ToString("N") + ".ayojamaah-restore.tmp");
        try
        {
            File.Copy(backup.BackupPath, staged, overwrite: false);
            // File.Copy preserves the old backup timestamp. Publish a successful
            // Picture restore as a new master generation so the existing stale-variant
            // guards can request regeneration instead of restoring an obsolete variant.
            if (IsMasterTarget(backup.TargetPath) && snapshot.PreviousMode == LockScreenBackgroundMode.Picture &&
                snapshot.IsApplied && snapshot.RestoreRequested)
                File.SetLastWriteTimeUtc(staged, DateTime.UtcNow);
            if (File.Exists(backup.TargetPath))
            {
                if (!string.Equals(ComputeSha256(backup.TargetPath), expectedReplacedHash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The derived cache changed before its original could be restored.");
                ReplaceVerified(staged, backup.TargetPath, backup, backup.OriginalSha256,
                    expectedReplacedHash, cancellationToken);
            }
            else
            {
                File.Move(staged, backup.TargetPath);
                File.SetAttributes(backup.TargetPath, (FileAttributes)backup.OriginalAttributes);
            }
        }
        catch (DirectoryNotFoundException)
        {
            Trace("restore-skip-missing-slot", $"slot={Path.GetFileName(directory)} visual=unverified");
            return;
        }
        finally
        {
            TryDelete(staged);
        }
    }

    /// <summary>Deletes a derived variant only when this transaction still owns it and its master is original.</summary>
    /// <param name="snapshot">The transaction snapshot.</param>
    /// <param name="backup">The variant backup record.</param>
    /// <returns>True when the variant no longer needs restoring.</returns>
    private bool TryHandleStaleVariant(LockScreenRestoreSnapshot snapshot, LockScreenCacheBackup backup)
    {
        string variant = backup.TargetPath;
        string? directory = Path.GetDirectoryName(variant);
        if (directory is null) return false;

        LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, variant);
        string master = Path.Combine(directory, MainImageName);
        LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, master);

        LockScreenCacheBackup? masterBackup = snapshot.CacheBackups.FirstOrDefault(item =>
            string.Equals(item.TargetPath, master, StringComparison.OrdinalIgnoreCase));
        if (masterBackup is null || !File.Exists(master)) return false;
        if (!string.Equals(ComputeSha256(master), masterBackup.OriginalSha256, StringComparison.OrdinalIgnoreCase))
            return false;
        // A retry after regeneration must not recreate the old variant from its backup.
        // Nothing is deleted here; an absent variant waits for its confirmed fresh master.
        if (!File.Exists(variant))
            return snapshot.PreviousMode == LockScreenBackgroundMode.Picture && snapshot.IsApplied &&
                snapshot.RestoreRequested && File.GetLastWriteTimeUtc(master) > File.GetLastWriteTimeUtc(backup.BackupPath);

        string variantHash = ComputeSha256(variant);
        if (string.Equals(variantHash, backup.OriginalSha256, StringComparison.OrdinalIgnoreCase) ||
            !MatchesGeneration(variantHash, backup.AppliedSha256, backup.PendingSha256))
            return false;
        if (File.GetLastWriteTimeUtc(master) <= File.GetLastWriteTimeUtc(variant)) return false;

        bool deleteAttempted = false;
        try
        {
            // Recheck every ownership and timestamp guard inside the access boundary.
            if (!File.Exists(master) || !File.Exists(variant) ||
                !string.Equals(ComputeSha256(master), masterBackup.OriginalSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(ComputeSha256(variant), variantHash, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(variantHash, backup.OriginalSha256, StringComparison.OrdinalIgnoreCase) ||
                !MatchesGeneration(variantHash, backup.AppliedSha256, backup.PendingSha256) ||
                File.GetLastWriteTimeUtc(master) <= File.GetLastWriteTimeUtc(variant))
                return false;

            deleteAttempted = true;
            _deleteVariant(variant);
            Trace("stale-variant-deleted", $"slot={Path.GetFileName(directory)} visual=unverified");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace("stale-variant-unresolved",
                $"slot={Path.GetFileName(directory)} category={ex.GetType().Name} visual=unverified");
            return deleteAttempted && !File.Exists(variant);
        }
    }

    /// <summary>Recovers a newer displaced generation left by an interrupted replace rollback.</summary>
    private bool TryRestoreDisplacedGeneration(LockScreenCacheBackup backup, CancellationToken cancellationToken)
    {
        string directory = Path.GetDirectoryName(backup.TargetPath)!;
        string owner = backup.OwnerToken.Length == 0 ? "unowned" : backup.OwnerToken;
        string pattern = "." + Path.GetFileName(backup.TargetPath) + "." + owner + ".*.ayojamaah-replaced.tmp";
        string[] artifacts = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly)
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path)).ToArray()
            : [];
        if (artifacts.Length == 0) return false;
        foreach (string artifact in artifacts) LockScreenCacheAccess.ValidateReplacedArtifact(_cacheRoot, artifact);
        string[] externalArtifacts = artifacts.Where(artifact =>
            !MatchesGeneration(ComputeSha256(artifact), backup.OriginalSha256,
                backup.AppliedSha256, backup.PendingSha256)).ToArray();
        if (externalArtifacts.Length == 0)
        {
            // Application/original artifacts are redundant with the verified backup.
            // Never use them to replace an absent or already-original target.
            foreach (string artifact in artifacts) TryDelete(artifact);
            return false;
        }
        foreach (string artifact in artifacts.Except(externalArtifacts)) TryDelete(artifact);
        artifacts = externalArtifacts;
        string newest = artifacts[0];
        string newestHash = ComputeSha256(newest);

        if (File.Exists(backup.TargetPath))
        {
            string currentHash = ComputeSha256(backup.TargetPath);
            if (string.Equals(currentHash, newestHash, StringComparison.OrdinalIgnoreCase))
            {
                foreach (string artifact in artifacts) TryDelete(artifact);
                return true;
            }
            if (!MatchesGeneration(currentHash, backup.OriginalSha256, backup.AppliedSha256, backup.PendingSha256))
            {
                // A still newer external target wins. Keep the displaced artifact on disk
                // rather than deleting the only remaining copy of the earlier generation.
                return true;
            }
            string staged = Path.Combine(directory,
                "." + Path.GetFileName(newest) + "." + Guid.NewGuid().ToString("N") + ".ayojamaah-displaced.tmp");
            try
            {
                File.Copy(newest, staged, overwrite: false);
                if (!string.Equals(ComputeSha256(backup.TargetPath), currentHash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The target changed before a displaced generation could be restored.");
                ReplaceVerified(staged, backup.TargetPath, backup, newestHash, currentHash, cancellationToken);
                if (string.Equals(ComputeSha256(backup.TargetPath), newestHash, StringComparison.OrdinalIgnoreCase))
                    foreach (string artifact in artifacts) TryDelete(artifact);
                return true;
            }
            finally
            {
                TryDelete(staged);
            }
        }

        string restored = Path.Combine(directory,
            "." + Path.GetFileName(newest) + "." + Guid.NewGuid().ToString("N") + ".ayojamaah-displaced.tmp");
        try
        {
            File.Copy(newest, restored, overwrite: false);
            File.Move(restored, backup.TargetPath);
            File.SetAttributes(backup.TargetPath, (FileAttributes)backup.OriginalAttributes);
            foreach (string artifact in artifacts) TryDelete(artifact);
            return true;
        }
        finally
        {
            TryDelete(restored);
        }
    }

    /// <summary>Atomically replaces a target, reconciles the actual replaced generation, and verifies the result.</summary>
    private static void ReplaceVerified(string staged, string target, LockScreenCacheBackup backup,
        string expectedHash, string expectedReplacedHash, CancellationToken cancellationToken) =>
        ReplaceVerified(staged, target, (FileAttributes)backup.OriginalAttributes, backup.OwnerToken,
            expectedHash, expectedReplacedHash, cancellationToken);

    private static void ReplaceVerified(string staged, string target, FileAttributes originalAttributes, string ownerToken,
        string expectedHash, string expectedReplacedHash, CancellationToken cancellationToken,
        Func<bool>? commitGuard = null) =>
        LockScreenCacheAtomicReplacement.ReplaceVerified(staged, target, originalAttributes, ownerToken,
            expectedHash, expectedReplacedHash, cancellationToken, commitGuard);

    /// <summary>Returns true when a hash belongs to one of the non-empty known generations.</summary>
    private static bool MatchesGeneration(string currentHash, params string[] expectedHashes) =>
        expectedHashes.Any(expected => expected.Length != 0 &&
            string.Equals(currentHash, expected, StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks managed backup identity and the current-user cache target.</summary>
    private void ValidateBackup(LockScreenCacheBackup backup)
    {
        LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, backup.TargetPath);
        if (!LockScreenStatePaths.IsManagedFile(backup.BackupPath, LockScreenStatePaths.CacheBackupPrefix, _managedDirectory) ||
            backup.OriginalSha256.Length != 64 || !File.Exists(backup.BackupPath))
            throw new InvalidDataException("A derived-cache recovery record is invalid.");
    }

    /// <summary>Retries an operation only after the explicit permission helper succeeds.</summary>
    private T WithAccess<T>(Func<T> action, bool refreshOnly = false)
    {
        try { return action(); }
        catch (Exception ex) when (LockScreenCacheAccess.IsAccessDenied(ex))
        {
            Trace("permission-request", "scope=current-user-cache");
            if (refreshOnly) _permission.RefreshAccess();
            else _permission.EnsureAccess();
            return action();
        }
    }

    /// <summary>
    /// Runs a write for a root the helper manages, or without any elevation for a root
    /// it does not own (the machine tree). Access denied then reaches the caller, which
    /// skips that root instead of prompting for a wider permission scope.
    /// </summary>
    private T WithSlotAccess<T>(Func<T> action, bool mayElevate) =>
        mayElevate ? WithAccess(action, refreshOnly: true) : action();

    /// <summary>Reads dimensions encoded in a derivative name; zero means the source dimensions.</summary>
    private static (int Width, int Height) CacheDimensions(string path)
    {
        string name = Path.GetFileName(path);
        const string prefix = "LockScreen___";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !name.EndsWith(VariantSuffix, StringComparison.OrdinalIgnoreCase)) return (0, 0);
        string dimensions = name.Substring(prefix.Length, name.Length - prefix.Length - VariantSuffix.Length);
        string[] parts = dimensions.Split('_');
        return parts.Length == 2 &&
               int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width) && width > 0 &&
               int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height) && height > 0
            ? (width, height)
            : (0, 0);
    }

    /// <summary>Computes a SHA-256 while denying concurrent writes to that file generation.</summary>
    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Best-effort removal of a staging file.</summary>
    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Emits path-free diagnostic details.</summary>
    private void Trace(string action, string detail)
    {
        try { _trace?.Invoke("lock-screen.cache." + action, $"utc={DateTimeOffset.UtcNow:O} {detail}"); }
        catch (Exception) { }
    }
}
