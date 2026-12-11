using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>One application-supported image inside a lock-screen history slot.</summary>
internal sealed record LockScreenHistoryFile(string Path, string Sha256);

/// <summary>One lock-screen history slot exposed for inspection and selective cleanup.</summary>
internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash,
    DateTimeOffset CreatedUtc, IReadOnlyList<LockScreenHistoryFile> Files);

/// <summary>Result of a scoped history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupResult(int RemovedSlots, int KeptSlots, int SkippedSlots,
    IReadOnlyList<string> RemovedHashes);

/// <summary>User-facing outcome of the diagnostic history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupOutcome(bool Success, string Message);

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
        if (!Directory.Exists(_cacheRoot)) return [];
        _permission.EnsureAccess();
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
                    files.Add(new LockScreenHistoryFile(path, ComputeSha256(path)));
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

    /// <summary>Deletes only explicitly selected slots, keeping all other history.</summary>
    internal LockScreenHistoryCleanupResult DeleteSlots(IEnumerable<string> slotNames,
        CancellationToken cancellationToken)
    {
        var selected = new HashSet<string>(slotNames ?? [], StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0)
            return new LockScreenHistoryCleanupResult(0, 0, 0, []);
        IReadOnlyList<LockScreenHistorySlot> slots = EnumerateSlots(cancellationToken);
        int removed = 0;
        int skipped = 0;
        var removedHashes = new List<string>();
        foreach (LockScreenHistorySlot slot in slots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!selected.Contains(slot.SlotName)) continue;
            try
            {
                QuarantineSlot(slot);
                DeleteSlotFiles(Path.GetDirectoryName(slot.MainPath)!);
                removed++;
                removedHashes.AddRange(slot.Files.Select(file => file.Sha256));
                _trace?.Invoke("history-cleanup-remove",
                    $"slot={slot.SlotName} files={slot.Files.Count} hash={Short(slot.Hash)} visual=unverified");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                skipped++;
                _trace?.Invoke("history-cleanup-skip", $"slot={slot.SlotName} category={ex.GetType().Name} message={ex.Message}");
            }
        }
        return new LockScreenHistoryCleanupResult(removed, slots.Count - removed - skipped, skipped,
            removedHashes);
    }

    /// <summary>Deletes slots holding any supplied image hash, optionally keeping the active slot.</summary>
    internal LockScreenHistoryCleanupResult DeleteHashes(IEnumerable<string> hashes, string? currentImagePath,
        bool preserveCurrent, CancellationToken cancellationToken)
    {
        var wanted = new HashSet<string>(hashes ?? [], StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0)
            return new LockScreenHistoryCleanupResult(0, 0, 0, []);
        string? currentHash = null;
        if (preserveCurrent && !string.IsNullOrWhiteSpace(currentImagePath) && File.Exists(currentImagePath))
            currentHash = ComputeSha256(currentImagePath);
        IReadOnlyList<LockScreenHistorySlot> slots = EnumerateSlots(cancellationToken);
        int removed = 0;
        int skipped = 0;
        var removedHashes = new List<string>();
        foreach (LockScreenHistorySlot slot in slots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A slot may hold a master and several derived resolutions. Any of them can be
            // byte-identical to the queued application image, so match on the whole set.
            string[] matched = slot.Files.Select(file => file.Sha256)
                .Where(wanted.Contains).ToArray();
            if (matched.Length == 0) continue;
            if (currentHash is not null &&
                slot.Files.Any(file => string.Equals(file.Sha256, currentHash, StringComparison.OrdinalIgnoreCase)))
            {
                // The current image is still using this slot. Leave it queued for a later unlock.
                continue;
            }
            try
            {
                QuarantineSlot(slot);
                DeleteSlotFiles(Path.GetDirectoryName(slot.MainPath)!);
                removed++;
                removedHashes.AddRange(matched);
                _trace?.Invoke("history-cleanup-remove",
                    $"slot={slot.SlotName} files={slot.Files.Count} hash={Short(matched[0])} visual=unverified");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                skipped++;
                _trace?.Invoke("history-cleanup-skip", $"slot={slot.SlotName} category={ex.GetType().Name} message={ex.Message}");
            }
        }
        return new LockScreenHistoryCleanupResult(removed, slots.Count - removed - skipped, skipped,
            removedHashes);
    }

    /// <summary>Copies every supported image of a slot before deletion for later inspection.</summary>
    private void QuarantineSlot(LockScreenHistorySlot slot)
    {
        string target = Path.Combine(_quarantineRoot, slot.SlotName);
        Directory.CreateDirectory(target);
        foreach (LockScreenHistoryFile file in slot.Files)
            CopyKnownFile(_cacheRoot, file.Path, target);
    }

    /// <summary>Copies one validated cache file without following links.</summary>
    private static void CopyKnownFile(string cacheRoot, string source, string targetDirectory)
    {
        if (!File.Exists(source)) return;
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, source);
        File.Copy(source, Path.Combine(targetDirectory, Path.GetFileName(source)), overwrite: false);
    }

    /// <summary>Deletes every supported image in a slot; unknown files are left for Windows.</summary>
    private void DeleteSlotFiles(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string path in LockScreenCacheAccess.EnumerateSupportedImages(_cacheRoot, directory))
            DeleteKnownFile(path);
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

    /// <summary>Deletes quarantine folders older than the supplied age; returns the bytes freed.</summary>
    /// <param name="lockScreenDirectory">Folder that owns the quarantine folders.</param>
    /// <param name="maxAge">Maximum age a quarantine copy is kept.</param>
    /// <param name="utcNow">Reference time for the age comparison.</param>
    /// <returns>Bytes freed, or zero when nothing was pruned.</returns>
    internal static long PruneQuarantine(string lockScreenDirectory, TimeSpan maxAge, DateTime utcNow)
    {
        long freed = 0;
        try
        {
            var folder = new DirectoryInfo(lockScreenDirectory);
            if (!folder.Exists) return 0;
            DateTime cutoff = utcNow - maxAge;
            foreach (DirectoryInfo quarantine in folder.EnumerateDirectories(
                         QuarantinePrefix + "*", SearchOption.TopDirectoryOnly))
            {
                if ((quarantine.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (quarantine.LastWriteTimeUtc >= cutoff) continue;
                try
                {
                    long bytes = FolderBytes(quarantine);
                    bool removable = true;
                    foreach (DirectoryInfo child in quarantine.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
                    {
                        // Only a link may be removed here; deleting it never touches its target.
                        // A real subdirectory is unexpected, so the whole folder waits instead.
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0) { removable = false; break; }
                        child.Delete();
                    }
                    if (!removable) continue;
                    // Quarantine copies are flat by construction; never walk subdirectories.
                    foreach (FileInfo file in quarantine.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                        file.Delete();
                    quarantine.Delete();
                    freed += bytes;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
                {
                    // A stale quarantine that cannot be removed is retried on the next pass.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return freed;
        }
        return freed;
    }

    /// <summary>Returns a folder's byte count without following reparse points.</summary>
    private static long FolderBytes(DirectoryInfo folder)
    {
        long total = 0;
        foreach (FileInfo file in folder.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
        {
            try { total += file.Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (DirectoryInfo child in folder.EnumerateDirectories())
        {
            if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            total += FolderBytes(child);
        }
        return total;
    }
}
