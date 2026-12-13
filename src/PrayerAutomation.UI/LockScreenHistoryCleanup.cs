using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PrayerAutomation.UI;

/// <summary>One application-supported image inside a lock-screen history slot.</summary>
internal sealed record LockScreenHistoryFile(string Path, string Sha256, DateTime LastWriteUtc);

/// <summary>One lock-screen history slot exposed for inspection and selective cleanup.</summary>
internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash,
    DateTimeOffset CreatedUtc, IReadOnlyList<LockScreenHistoryFile> Files)
{
    internal bool IsNeededForRecovery(LockScreenRestoreSnapshot? snapshot, bool protectTemporary = true)
    {
        if (snapshot is null) return false;
        return Files.Any(file => file.Sha256 == snapshot.PreviousImageSha256 ||
            file.Sha256 == snapshot.BridgeImageSha256 || file.Sha256 == snapshot.ReplacementImageSha256 ||
            file.Sha256 == snapshot.MosqueImage?.Sha256 || file.Sha256 == snapshot.PendingMosqueImage?.Sha256 ||
            file.Sha256 == snapshot.MosqueImage?.RenderedSha256 ||
            file.Sha256 == snapshot.CapturedImageSha256 ||
            (protectTemporary && file.Sha256 == snapshot.TemporaryImageSha256) ||
            snapshot.CacheBackups.Any(backup => string.Equals(Path.GetDirectoryName(backup.TargetPath),
                Path.GetDirectoryName(file.Path), StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>Result of a scoped history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupResult(int RemovedSlots, int KeptSlots, IReadOnlyList<string> SkipReasons)
{
    internal int SkippedSlots => SkipReasons.Count;
}

/// <summary>Both the rendered stream and original URI can identify cache slots that must be kept.</summary>
internal sealed record LockScreenActiveImages((int Slideshow, int Spotlight) Mode, string RenderedHash, string? SourceHash)
{
    internal bool Matches(string hash) => string.Equals(hash, RenderedHash, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(hash, SourceHash, StringComparison.OrdinalIgnoreCase);
}

/// <summary>User-facing outcome of the diagnostic history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupOutcome(bool Success, string Message);

/// <summary>Remembers exact cache generations selected by a journaled transaction until Windows leaves them inactive.</summary>
internal sealed class LockScreenOwnedHistoryCleanup(string directory, Func<WindowsLockScreenHistoryCleanup> createCleanup,
    Func<CancellationToken, LockScreenActiveImages?> readActive, Action<string, Exception>? log = null)
{
    private readonly string _path = Path.Combine(directory, "owned-cache-cleanup.json");

    internal bool IsKnownApplicationImage(string hash)
    {
        try { return Read().Values.Any(slot => slot?.Hash == hash); }
        catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
    }

    internal bool IsKnownApplicationDerivative(string path, string hash)
    {
        try
        {
            string? slot = Path.GetFileName(Path.GetDirectoryName(path));
            return slot is not null && Read().TryGetValue(slot, out LockScreenHistorySlot? generation) &&
                generation?.Files is { Count: > 0 } &&
                generation.Files.Skip(1).Any(file => file.LastWriteUtc >= generation.Files[0].LastWriteUtc &&
                    file.Sha256 == hash && string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
    }

    internal void Remember(string path, string hash, LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken,
        bool confirmedMosque = false)
    {
        try
        {
            if (!File.Exists(path)) return;
            DateTime sourceCreated = File.GetCreationTimeUtc(path);
            // An older matching cache entry can be a copy the user deliberately selected before the lease.
            LockScreenHistorySlot[] matches = createCleanup().ReadSlots(cancellationToken).Where(slot =>
                slot.Hash == hash && !slot.SlotName.Equals(LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase) &&
                slot.Files[0].LastWriteUtc > sourceCreated &&
                !snapshot.CacheBackups.Any(backup => string.Equals(Path.GetDirectoryName(backup.TargetPath),
                    Path.GetDirectoryName(slot.MainPath), StringComparison.OrdinalIgnoreCase) &&
                    (!confirmedMosque || backup.OriginalSha256 == hash || backup.AppliedSha256 == hash || backup.PendingSha256 == hash))).ToArray();
            if (matches.Length != 1 || hash == snapshot.CapturedImageSha256) return;
            var entries = Read();
            LockScreenHistorySlot selected = matches[0];
            if (entries.TryGetValue(selected.SlotName, out LockScreenHistorySlot? existing) && SameGeneration(existing, selected)) return;
            entries[selected.SlotName] = selected;
            Save(entries);
        }
        catch (Exception ex) when (IsCacheFailure(ex)) { log?.Invoke("lock-screen.owned-history-record", ex); }
    }

    internal void Retry(LockScreenRestoreSnapshot? snapshot, CancellationToken cancellationToken, bool protectTemporary = true)
    {
        try
        {
            var entries = Read();
            if (entries.Count == 0) return;
            var cleanup = createCleanup();
            var current = cleanup.ReadSlots(cancellationToken);
            if (current.Count == 0) return;
            bool changed = false;
            foreach ((string name, LockScreenHistorySlot selected) in entries.ToArray())
            {
                LockScreenHistorySlot? slot = current.FirstOrDefault(item => item.SlotName == name);
                if (slot is not null && (SameGeneration(selected, slot) || HasSameMaster(selected, slot)))
                {
                 var result = cleanup.DeleteSlots([slot], () => readActive(cancellationToken),
                        item => item.IsNeededForRecovery(snapshot, protectTemporary), cancellationToken,
                        requestAccess: false);
                    if (result.RemovedSlots == 0) continue;
                }
                entries.Remove(name);
                changed = true;
            }
            if (changed) Save(entries);
        }
        catch (Exception ex) when (IsCacheFailure(ex)) { log?.Invoke("lock-screen.owned-history-retry", ex); }
    }

    private Dictionary<string, LockScreenHistorySlot> Read()
    {
        if (!File.Exists(_path)) return new(StringComparer.OrdinalIgnoreCase);
        using FileStream stream = File.OpenRead(_path);
        return JsonSerializer.Deserialize<Dictionary<string, LockScreenHistorySlot>>(stream) ?? new();
    }

    private void Save(Dictionary<string, LockScreenHistorySlot> entries)
    {
        if (entries.Count == 0) { File.Delete(_path); return; }
        string pending = _path + ".writing";
        try
        {
            using (FileStream stream = File.Create(pending))
            {
                JsonSerializer.Serialize(stream, entries);
                stream.Flush(flushToDisk: true);
            }
            File.Move(pending, _path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    private static bool SameGeneration(LockScreenHistorySlot? first, LockScreenHistorySlot second) =>
        first?.Files is not null && first.CreatedUtc == second.CreatedUtc && first.Files.SequenceEqual(second.Files);

    // Windows can add display-size derivatives after the slot is first recorded. Allow
    // new derivatives of the same master, but never a rewritten master or derivative.
    private static bool HasSameMaster(LockScreenHistorySlot? first, LockScreenHistorySlot second) =>
        first?.Files is { Count: > 0 } && first.CreatedUtc == second.CreatedUtc &&
        Path.GetFileName(first.MainPath).Equals("LockScreen.jpg", StringComparison.OrdinalIgnoreCase) &&
        first.Files[0] == second.Files[0] && second.Files.Skip(1).All(file =>
            first.Files.FirstOrDefault(old => string.Equals(old.Path, file.Path, StringComparison.OrdinalIgnoreCase)) is { } oldFile
                ? oldFile == file : file.LastWriteUtc >= first.Files[0].LastWriteUtc);

    private static bool IsCacheFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or InvalidOperationException or JsonException;
}

/// <summary>
/// Reads and selectively clears lock-screen picture slots. This is a scoped diagnostic
/// repair, not a supported Windows personalization API.
/// </summary>
internal sealed class WindowsLockScreenHistoryCleanup
{
    /// <summary>Prefix of legacy per-run quarantine folders.</summary>
    internal const string QuarantinePrefix = "HistoryQuarantine-";

    /// <summary>Single quarantine folder used by new cleanup runs.</summary>
    internal const string QuarantineFolderName = "HistoryQuarantine";

    /// <summary>Slot Windows fills from a Group Policy or MDM image in the Local System tree.</summary>
    internal const string PolicySlotName = "LockScreen_P";

    /// <summary>How long a moved cache copy is kept for inspection.</summary>
    internal static readonly TimeSpan QuarantineMaxAge = TimeSpan.FromHours(48);

    /// <summary>Upper bound for the whole quarantine folder; oldest entries are dropped first.</summary>
    internal const long QuarantineMaxBytes = 200L * 1024 * 1024;

    private readonly string _cacheRoot;
    private readonly string _quarantineRoot;
    private readonly ILockScreenCachePermission _permission;
    private readonly Action<string, string>? _trace;

    /// <summary>Initializes the cleanup with optional test roots and permission boundary.</summary>
    internal WindowsLockScreenHistoryCleanup(string? cacheRoot = null, string? quarantineRoot = null,
        ILockScreenCachePermission? permission = null, Action<string, string>? trace = null)
    {
        _cacheRoot = LockScreenCacheAccess.NormalizeCacheRoot(
            cacheRoot ?? LockScreenCacheAccess.CurrentUserCacheRoot());
        _quarantineRoot = Path.GetFullPath(quarantineRoot ?? Path.Combine(
            LockScreenStatePaths.DefaultDirectory, QuarantineFolderName));
        _permission = permission ?? new WindowsLockScreenCachePermission();
        _trace = trace;
    }

    /// <summary>Enumerates current-user history slots without deleting anything.</summary>
    internal IReadOnlyList<LockScreenHistorySlot> EnumerateSlots(CancellationToken cancellationToken)
    {
        _permission.EnsureAccess();
        return ReadSlots(cancellationToken);
    }

    internal IReadOnlyList<LockScreenHistorySlot> ReadSlots(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_cacheRoot)) return [];
        var slots = new List<LockScreenHistorySlot>();
        // One summary line per enumeration instead of one line per slot: the owned-history
        // retry enumerates every few seconds and per-slot lines buried restore evidence.
        var skips = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string directory in Directory.EnumerateDirectories(_cacheRoot, "LockScreen_*",
                     SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string slotName = Path.GetFileName(directory);
            try
            {
                IReadOnlyList<string> paths = LockScreenCacheAccess.EnumerateSupportedImages(_cacheRoot, directory);
                if (paths.Count == 0) continue;
                var files = new List<LockScreenHistoryFile>(paths.Count);
                foreach (string path in paths)
                    files.Add(ReadGeneration(path));
                // The first entry is the master when present, otherwise the largest numbered
                // derivative; both the preview and the dialog identity use it.
                slots.Add(new LockScreenHistorySlot(slotName, files[0].Path, files[0].Sha256,
                    Directory.GetCreationTimeUtc(directory), files));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                string category = ex.GetType().Name;
                skips[category] = skips.TryGetValue(category, out int count) ? count + 1 : 1;
            }
        }
        string names = string.Join(",", slots.OrderBy(slot => slot.SlotName, StringComparer.OrdinalIgnoreCase)
            .Select(slot => slot.SlotName.Replace("LockScreen_", "", StringComparison.Ordinal)));
        _trace?.Invoke("history-cleanup-enumerate", $"slots={slots.Count} names={names} skip={skips.Sum(item => item.Value)}");
        foreach ((string category, int count) in skips)
            _trace?.Invoke("history-cleanup-skip", $"count={count} category={category}");
        return slots.OrderBy(slot => slot.SlotName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Quarantines and removes only inspected slot generations proven inactive.</summary>
    internal LockScreenHistoryCleanupResult DeleteSlots(IReadOnlyList<LockScreenHistorySlot> selected,
        Func<string?> readActiveHash, CancellationToken cancellationToken) => DeleteSlots(selected,
            () => readActiveHash() is { } hash ? new LockScreenActiveImages((0, 0), hash, hash) : null,
            _ => false, cancellationToken);

    internal LockScreenHistoryCleanupResult DeleteSelectedSlots(IReadOnlyList<LockScreenHistorySlot> selected,
        CancellationToken cancellationToken) => DeleteSlots(selected, null, null, cancellationToken);

    internal LockScreenHistoryCleanupResult DeleteSlots(IReadOnlyList<LockScreenHistorySlot> selected,
        Func<LockScreenActiveImages?>? readActive, Func<LockScreenHistorySlot, bool>? isNeededForRecovery,
        CancellationToken cancellationToken, bool requestAccess = true)
    {
        int total = (requestAccess ? EnumerateSlots(cancellationToken) : ReadSlots(cancellationToken)).Count;
        int removed = 0;
        bool refreshedAccess = false;
        var skipped = new List<string>();
        foreach (LockScreenHistorySlot slot in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(slot.SlotName, PolicySlotName, StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add($"{slot.SlotName}: gambar kebijakan organisasi tidak dibersihkan dari sini");
                continue;
            }
            try
            {
                LockScreenActiveImages? active = CheckGeneration(slot, readActive, isNeededForRecovery, cancellationToken);
                using QuarantineTargetLease quarantine = CreateQuarantineTarget(slot.SlotName);
                string target = quarantine.Target;
                var moved = new List<(string Source, string Target)>(slot.Files.Count);
                try
                {
                    // Move the master last so a retry can still recognise the generation.
                    foreach (LockScreenHistoryFile file in slot.Files.Reverse())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, file.Path);
                        if (ReadGeneration(file.Path) != file ||
                            (readActive is not null && readActive() != active))
                            throw new SlotKeptException("gambar berubah saat diperiksa");
                        string destination = Path.Combine(target, Path.GetFileName(file.Path));
                        try
                        {
                            MoveKnownFile(file.Path, destination);
                        }
                        catch (Exception ex) when (!requestAccess && !refreshedAccess &&
                            LockScreenCacheAccess.IsAccessDenied(ex))
                        {
                            // Windows may recreate cache files with a fresh ACL after the first grant.
                            refreshedAccess = true;
                            _permission.RefreshAccess();
                            MoveKnownFile(file.Path, destination);
                        }
                        moved.Add((file.Path, destination));
                    }
                    removed++;
                    _trace?.Invoke("history-cleanup-move",
                        $"slot={slot.SlotName} files={slot.Files.Count} hash={Short(slot.Hash)} visual=unverified");
                }
                catch
                {
                    RollbackMoves(moved);
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                string reason = ex is SlotKeptException ? ex.Message : LockScreenCacheAccess.IsAccessDenied(ex)
                    ? "akses Windows ditolak" : "slot tidak dapat dipindahkan ke karantina";
                skipped.Add($"{slot.SlotName}: {reason}");
                _trace?.Invoke("history-cleanup-skip", $"slot={slot.SlotName} category={ex.GetType().Name} message={ex.Message}");
            }
        }
        // Keep the quarantine bounded after every cleanup run, not only at startup.
        try
        {
            string? parent = Path.GetDirectoryName(_quarantineRoot);
            if (parent is not null)
                PruneQuarantine(parent, QuarantineMaxAge, DateTime.UtcNow, QuarantineMaxBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            _trace?.Invoke("history-cleanup-prune-skip", $"message={ex.Message}");
        }
        return new LockScreenHistoryCleanupResult(removed, Math.Max(0, total - removed - skipped.Count), skipped);
    }

    /// <summary>Builds a unique quarantine folder for one slot, keeping the slot name readable.</summary>
    private QuarantineTargetLease CreateQuarantineTarget(string slotName)
    {
        var handles = new List<SafeFileHandle>();
        try
        {
            LockScreenPathSafetyPolicy.RejectReparseChain(_quarantineRoot);
            Directory.CreateDirectory(_quarantineRoot);
            LockScreenPathSafetyPolicy.RejectReparseChain(_quarantineRoot);
            // Pin the fixed root before creating any child. OpenPinned rejects a junction
            // or symlink and prevents the validated directory from being replaced while
            // files are moved into it.
            LockScreenCachePermissionHelper.OpenPinned(_quarantineRoot, isDirectory: true, handles);

            string target = Path.Combine(_quarantineRoot, slotName);
            if (Directory.Exists(target))
            {
                if (!LockScreenPathSafetyPolicy.IsReparseFree(File.GetAttributes(target)))
                    throw new UnauthorizedAccessException("A quarantine slot target is a reparse point.");
                // Readers expect the computer's own clock, not UTC, in the folder name.
                string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
                for (int attempt = 1; attempt < 1000; attempt++)
                {
                    target = Path.Combine(_quarantineRoot, slotName + "-" + stamp +
                        (attempt == 1 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture)));
                    if (Directory.Exists(target)) continue;
                    break;
                }
            }
            LockScreenPathSafetyPolicy.RejectReparseChain(target);
            Directory.CreateDirectory(target);
            LockScreenPathSafetyPolicy.RejectReparseChain(target);
            if (!LockScreenPathSafetyPolicy.IsReparseFree(File.GetAttributes(target)))
                throw new UnauthorizedAccessException("A quarantine slot target changed into a reparse point.");
            LockScreenCachePermissionHelper.OpenPinned(target, isDirectory: true, handles);
            return new QuarantineTargetLease(target, handles);
        }
        catch (Win32Exception ex)
        {
            throw new UnauthorizedAccessException("A quarantine path could not be pinned safely.", ex);
        }
        catch
        {
            foreach (SafeFileHandle handle in handles) handle.Dispose();
            throw;
        }
    }

    /// <summary>Keeps the validated quarantine root and slot target pinned for the whole MOVE transaction.</summary>
    private sealed class QuarantineTargetLease(string target, List<SafeFileHandle> handles) : IDisposable
    {
        internal string Target { get; } = target;

        public void Dispose()
        {
            foreach (SafeFileHandle handle in handles) handle.Dispose();
            handles.Clear();
        }
    }

    /// <summary>Restores files moved during a failed deletion attempt.</summary>
    private void RollbackMoves(IReadOnlyList<(string Source, string Target)> moved)
    {
        for (int index = moved.Count - 1; index >= 0; index--)
        {
            (string source, string target) = moved[index];
            try
            {
                if (File.Exists(target) && !File.Exists(source)) File.Move(target, source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _trace?.Invoke("history-cleanup-rollback-failed", $"target={Path.GetFileName(target)} message={ex.Message}");
            }
        }
    }

    private sealed class SlotKeptException(string message) : InvalidOperationException(message);

    private LockScreenActiveImages? CheckGeneration(LockScreenHistorySlot selected,
        Func<LockScreenActiveImages?>? readActive, Func<LockScreenHistorySlot, bool>? isNeededForRecovery,
        CancellationToken cancellationToken)
    {
        if (readActive is not null &&
            string.Equals(selected.SlotName, LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase))
            throw new SlotKeptException("cadangan Windows");

        IReadOnlyList<LockScreenHistorySlot> slots = ReadSlots(cancellationToken);
        LockScreenHistorySlot? current = slots.FirstOrDefault(slot =>
            string.Equals(slot.SlotName, selected.SlotName, StringComparison.OrdinalIgnoreCase));
        if (current is null || current.CreatedUtc != selected.CreatedUtc || !current.Files.SequenceEqual(selected.Files))
            throw new SlotKeptException("slot berubah sejak diperiksa");
        if (readActive is null) return null;
        if (isNeededForRecovery?.Invoke(current) == true) throw new SlotKeptException("dibutuhkan untuk pemulihan");

        LockScreenActiveImages? active = readActive();
        if (active is null) throw new SlotKeptException("gambar aktif tidak dapat dibaca");
        if (current.Files.Any(file => active.Matches(file.Sha256)))
            throw new SlotKeptException("masih dipakai Windows");
        if (!slots.Any(slot => ContainsHash(slot, active.RenderedHash)) || readActive() != active)
            throw new SlotKeptException("slot aktif belum dapat dipastikan");
        return active;
    }

    private static bool ContainsHash(LockScreenHistorySlot slot, string hash) =>
        slot.Files.Any(file => string.Equals(file.Sha256, hash, StringComparison.OrdinalIgnoreCase));

    private static LockScreenHistoryFile ReadGeneration(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return new LockScreenHistoryFile(path, Convert.ToHexString(SHA256.HashData(stream)),
            File.GetLastWriteTimeUtc(stream.SafeFileHandle));
    }

    /// <summary>
    /// Reads the policy image cache from the Local System tree without elevating.
    /// Returns null when Windows has no policy image; the reason explains unreadable cases.
    /// </summary>
    internal static LockScreenHistorySlot? TryReadPolicySlot(out string? unavailableReason)
    {
        unavailableReason = null;
        try
        {
            string root = LockScreenCacheAccess.SystemCacheRoot();
            string directory = Path.Combine(root, PolicySlotName);
            if (!Directory.Exists(directory)) return null;
            IReadOnlyList<string> paths = LockScreenCacheAccess.EnumerateSupportedImages(root, directory);
            if (paths.Count == 0) return null;
            var files = new List<LockScreenHistoryFile>(paths.Count);
            foreach (string path in paths) files.Add(ReadGeneration(path));
            return new LockScreenHistorySlot(PolicySlotName, files[0].Path, files[0].Sha256,
                Directory.GetCreationTimeUtc(directory), files);
        }
        catch (UnauthorizedAccessException) { unavailableReason = "butuh izin administrator"; return null; }
        catch (IOException) { unavailableReason = "tidak dapat dibaca"; return null; }
        catch (InvalidDataException) { unavailableReason = "isinya tidak dikenali"; return null; }
    }

    /// <summary>Moves one validated cache file into quarantine without copying its bytes.</summary>
    private static void MoveKnownFile(string source, string destination)
    {
        FileAttributes attributes = File.GetAttributes(source);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(source, attributes & ~FileAttributes.ReadOnly);
        File.Move(source, destination, overwrite: false);
    }

    /// <summary>Returns the first eight hash characters used by diagnostic traces.</summary>
    private static string Short(string hash) => hash.Length <= 8 ? hash : hash[..8];

    /// <summary>Removes app-owned images on request, without touching Windows slots or recovery sources.</summary>
    internal static (long Freed, bool ManagedImagesKept) ClearImageCopies(string directory, bool pendingRecovery,
        Func<string> readSelectedPath)
    {
        long freed = PruneQuarantine(directory, null, DateTime.UtcNow);
        if (pendingRecovery) return (freed, true);
        try
        {
            var folder = new DirectoryInfo(directory);
            if (!folder.Exists) return (freed, false);
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) return (freed, true);
            string selected = readSelectedPath();
            foreach (FileInfo file in folder.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
            {
                if (!LockScreenStatePaths.IsManagedFile(file.FullName, LockScreenStatePaths.TemporaryImagePrefix, directory) &&
                    !LockScreenStatePaths.IsManagedFile(file.FullName, LockScreenStatePaths.RestoreImagePrefix, directory) &&
                    !LockScreenStatePaths.IsManagedFile(file.FullName, LockScreenStatePaths.BridgeImagePrefix, directory) &&
                    !LockScreenStatePaths.IsManagedFile(file.FullName, LockScreenStatePaths.CacheBackupPrefix, directory))
                    continue;
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    string.Equals(file.FullName, selected, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(readSelectedPath(), selected, StringComparison.OrdinalIgnoreCase)) return (freed, true);
                try
                {
                    long length = file.Length;
                    file.Delete();
                    freed += length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return (freed, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            return (freed, true);
        }
    }

    /// <summary>Deletes expired quarantine entries and enforces the size cap on the fixed folder.</summary>
    /// <param name="lockScreenDirectory">Folder that owns the quarantine folders.</param>
    /// <param name="minAge">Minimum age, or null for explicit cleanup of everything.</param>
    /// <param name="utcNow">Reference time for the age comparison.</param>
    /// <param name="maxBytes">Byte cap for the fixed quarantine folder; zero disables the cap.</param>
    /// <returns>Bytes freed, or zero when nothing was pruned.</returns>
    internal static long PruneQuarantine(string lockScreenDirectory, TimeSpan? minAge, DateTime utcNow,
        long maxBytes = 0)
    {
        long freed = 0;
        var handles = new List<SafeFileHandle>();
        try
        {
            var folder = new DirectoryInfo(lockScreenDirectory);
            if (!folder.Exists) return 0;
            LockScreenPathSafetyPolicy.RejectReparseChain(folder.FullName);
            LockScreenCachePermissionHelper.OpenPinned(folder.FullName, isDirectory: true, handles);
            LockScreenPathSafetyPolicy.RejectReparseChain(folder.FullName);
            DateTime? cutoff = utcNow - minAge;
            var fixedRoots = new List<DirectoryInfo>();
            foreach (DirectoryInfo quarantine in folder.EnumerateDirectories(
                         QuarantineFolderName + "*", SearchOption.TopDirectoryOnly))
            {
                if ((quarantine.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (quarantine.Name.Equals(QuarantineFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    fixedRoots.Add(quarantine);
                    continue;
                }
                // Legacy per-run folders are pruned as a whole by their own timestamp.
                if (quarantine.LastWriteTimeUtc >= cutoff) continue;
                try
                {
                    freed += PruneOneQuarantine(quarantine, cutoff);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    // A stale quarantine that cannot be removed is retried on the next pass.
                }
            }
            foreach (DirectoryInfo fixedRoot in fixedRoots)
            {
                try
                {
                    freed += PruneFixedQuarantine(fixedRoot, cutoff, maxBytes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    // An entry that cannot be removed yet is retried on the next pass.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return freed;
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
        return freed;
    }

    /// <summary>Prunes individual slot entries inside the fixed quarantine folder by age and size.</summary>
    private static long PruneFixedQuarantine(DirectoryInfo root, DateTime? cutoff, long maxBytes)
    {
        var handles = new List<SafeFileHandle>();
        try
        {
            LockScreenPathSafetyPolicy.RejectReparseChain(root.FullName);
            SafeFileHandle rootHandle = LockScreenCachePermissionHelper.OpenPinned(
                root.FullName, isDirectory: true, handles);
            LockScreenPathSafetyPolicy.RejectReparseChain(root.FullName);
            // Only slot folders created by this writer are pruned. Anything else is left
            // alone but does not block pruning of the rest of the folder.
            var entries = new List<(DirectoryInfo Directory, long Bytes, DateTime Write)>();
            foreach (DirectoryInfo child in root.EnumerateDirectories())
            {
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (!child.Name.StartsWith("LockScreen_", StringComparison.OrdinalIgnoreCase)) continue;
                long bytes = 0;
                bool supported = true;
                foreach (DirectoryInfo nested in child.EnumerateDirectories())
                {
                    if ((nested.Attributes & FileAttributes.ReparsePoint) == 0) { supported = false; break; }
                }
                if (supported)
                {
                    foreach (FileInfo file in child.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        if (!LockScreenCacheAccess.IsSupportedImageName(file.Name)) { supported = false; break; }
                        if ((file.Attributes & FileAttributes.ReparsePoint) == 0) bytes += file.Length;
                    }
                }
                if (!supported) continue;
                child.Refresh();
                entries.Add((child, bytes, child.LastWriteTimeUtc));
            }

            long freed = 0;
            foreach ((DirectoryInfo directory, long bytes, DateTime write) in entries.ToArray())
            {
                if (cutoff is not null && write >= cutoff) continue;
                freed += DeleteSlotDirectory(directory);
                entries.Remove((directory, bytes, write));
            }

            if (maxBytes > 0 && entries.Count > 0)
            {
                long total = entries.Sum(entry => entry.Bytes);
                foreach ((DirectoryInfo directory, long bytes, DateTime write) in
                         entries.OrderBy(entry => entry.Write).ToArray())
                {
                    if (total <= maxBytes) break;
                    freed += DeleteSlotDirectory(directory);
                    total -= bytes;
                }
            }
            return freed;
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
    }

    /// <summary>Deletes one supported slot entry after pinning it, returning its byte size.</summary>
    private static long DeleteSlotDirectory(DirectoryInfo directory)
    {
        var handles = new List<SafeFileHandle>();
        try
        {
            SafeFileHandle handle = LockScreenCachePermissionHelper.OpenPinned(
                directory.FullName, isDirectory: true, handles);
            var files = directory.EnumerateFiles("*", SearchOption.TopDirectoryOnly).ToList();
            foreach (FileInfo file in files)
            {
                if (!LockScreenCacheAccess.IsSupportedImageName(file.Name) ||
                    (file.Attributes & FileAttributes.ReparsePoint) != 0) return 0;
            }
            long bytes = files.Sum(file => file.Length);
            foreach (FileInfo file in files) file.Delete();
            handle.Dispose();
            directory.Delete(recursive: false);
            return bytes;
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
    }

    /// <summary>Preflights one flat/slot-nested backup and pins directories before non-recursive deletion.</summary>
    private static long PruneOneQuarantine(DirectoryInfo quarantine, DateTime? cutoff)
    {
        var handles = new List<SafeFileHandle>();
        try
        {
            LockScreenPathSafetyPolicy.RejectReparseChain(quarantine.FullName);
            SafeFileHandle quarantineHandle = LockScreenCachePermissionHelper.OpenPinned(
                quarantine.FullName, isDirectory: true, handles);
            LockScreenPathSafetyPolicy.RejectReparseChain(quarantine.FullName);
            quarantine.Refresh();
            if (quarantine.LastWriteTimeUtc >= cutoff) return 0;
            var files = quarantine.EnumerateFiles("*", SearchOption.TopDirectoryOnly).ToList();
            var links = new List<DirectoryInfo>();
            var slots = new List<(DirectoryInfo Directory, SafeFileHandle Handle)>();
            foreach (DirectoryInfo child in quarantine.EnumerateDirectories())
            {
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0) { links.Add(child); continue; }
                if (!child.Name.StartsWith("LockScreen_", StringComparison.OrdinalIgnoreCase)) return 0;
                SafeFileHandle slotHandle = LockScreenCachePermissionHelper.OpenPinned(child.FullName, isDirectory: true, handles);
                slots.Add((child, slotHandle));
                foreach (DirectoryInfo nested in child.EnumerateDirectories())
                {
                    if ((nested.Attributes & FileAttributes.ReparsePoint) == 0) return 0;
                    links.Add(nested);
                }
                foreach (FileInfo file in child.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    if (!LockScreenCacheAccess.IsSupportedImageName(file.Name)) return 0;
                    files.Add(file);
                }
            }
            long bytes = files.Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0).Sum(file => file.Length);
            foreach (FileInfo file in files) file.Delete();
            foreach (DirectoryInfo link in links) link.Delete(recursive: false);
            foreach ((DirectoryInfo directory, SafeFileHandle handle) in slots)
            {
                handle.Dispose();
                directory.Delete(recursive: false);
            }
            quarantineHandle.Dispose();
            quarantine.Delete(recursive: false);
            return bytes;
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
    }
}
