using System;
using System.Collections.Generic;
using System.ComponentModel;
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
    internal const string QuarantinePrefix = "HistoryQuarantine-";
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
            LockScreenStatePaths.DefaultDirectory,
            QuarantinePrefix + Guid.NewGuid().ToString("N")));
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
                _trace?.Invoke("history-cleanup-slot",
                    $"slot={slotName} files={files.Count} hash={Short(files[0].Sha256)}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _trace?.Invoke("history-cleanup-skip", $"slot={slotName} category={ex.GetType().Name}");
            }
        }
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
            try
            {
                CheckGeneration(slot, readActive, isNeededForRecovery, cancellationToken);
                QuarantineSlot(slot);
                LockScreenActiveImages? active = CheckGeneration(slot, readActive, isNeededForRecovery, cancellationToken);
                // Leave the master until last so a retry can still validate the generation.
                foreach (LockScreenHistoryFile file in slot.Files.Reverse())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try { DeleteUnchangedFile(file, active); }
                    catch (Exception ex) when (!requestAccess && !refreshedAccess && LockScreenCacheAccess.IsAccessDenied(ex))
                    {
                        // Windows may recreate cache files with a fresh ACL after the first grant.
                        refreshedAccess = true;
                        _permission.RefreshAccess();
                        DeleteUnchangedFile(file, active);
                    }
                }
                removed++;
                _trace?.Invoke("history-cleanup-remove",
                    $"slot={slot.SlotName} files={slot.Files.Count} hash={Short(slot.Hash)} visual=unverified");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                string reason = ex is SlotKeptException ? ex.Message : LockScreenCacheAccess.IsAccessDenied(ex)
                    ? "akses Windows ditolak" : "slot tidak dapat dicadangkan atau dibersihkan";
                skipped.Add($"{slot.SlotName}: {reason}");
                _trace?.Invoke("history-cleanup-skip", $"slot={slot.SlotName} category={ex.GetType().Name} message={ex.Message}");
            }
        }
        return new LockScreenHistoryCleanupResult(removed, Math.Max(0, total - removed - skipped.Count), skipped);

        void DeleteUnchangedFile(LockScreenHistoryFile file, LockScreenActiveImages? active)
        {
            LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, file.Path);
            if (ReadGeneration(file.Path) != file || (readActive is not null && readActive() != active))
                throw new SlotKeptException("gambar berubah saat diperiksa");
            DeleteKnownFile(file.Path);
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

    /// <summary>Copies every supported image of a slot before deletion for later inspection.</summary>
    private void QuarantineSlot(LockScreenHistorySlot slot)
    {
        string target = Path.Combine(_quarantineRoot, slot.SlotName);
        Directory.CreateDirectory(target);
        foreach (LockScreenHistoryFile file in slot.Files)
        {
            string copy = CopyKnownFile(_cacheRoot, file.Path, target);
            if (ComputeSha256(copy) != file.Sha256)
                throw new IOException("The quarantined image does not match the inspected cache image.");
        }
    }

    /// <summary>Copies one validated cache file without following links.</summary>
    private static string CopyKnownFile(string cacheRoot, string source, string targetDirectory)
    {
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, source);
        string copy = Path.Combine(targetDirectory, Path.GetFileName(source));
        File.Copy(source, copy, overwrite: false);
        return copy;
    }

    /// <summary>Deletes one cache file after clearing a read-only attribute.</summary>
    private static void DeleteKnownFile(string path)
    {
        if (!File.Exists(path)) return;
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }

    /// <summary>Computes the SHA-256 hex digest of a file.</summary>
    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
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

    /// <summary>Deletes quarantine folders; an optional age applies to automatic maintenance.</summary>
    /// <param name="lockScreenDirectory">Folder that owns the quarantine folders.</param>
    /// <param name="minAge">Minimum age, or null for explicit cleanup.</param>
    /// <param name="utcNow">Reference time for the age comparison.</param>
    /// <returns>Bytes freed, or zero when nothing was pruned.</returns>
    internal static long PruneQuarantine(string lockScreenDirectory, TimeSpan? minAge, DateTime utcNow)
    {
        long freed = 0;
        var handles = new List<SafeFileHandle>();
        try
        {
            var folder = new DirectoryInfo(lockScreenDirectory);
            if (!folder.Exists) return 0;
            LockScreenCachePermissionHelper.OpenPinned(folder.FullName, isDirectory: true, handles);
            DateTime? cutoff = utcNow - minAge;
            foreach (DirectoryInfo quarantine in folder.EnumerateDirectories(
                         QuarantinePrefix + "*", SearchOption.TopDirectoryOnly))
            {
                if ((quarantine.Attributes & FileAttributes.ReparsePoint) != 0) continue;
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return freed;
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
        return freed;
    }

    /// <summary>Preflights one flat/slot-nested backup and pins directories before non-recursive deletion.</summary>
    private static long PruneOneQuarantine(DirectoryInfo quarantine, DateTime? cutoff)
    {
        var handles = new List<SafeFileHandle>();
        try
        {
            SafeFileHandle quarantineHandle = LockScreenCachePermissionHelper.OpenPinned(
                quarantine.FullName, isDirectory: true, handles);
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
