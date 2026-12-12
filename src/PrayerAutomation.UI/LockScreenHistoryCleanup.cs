using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PrayerAutomation.UI;

/// <summary>One application-supported image inside a lock-screen history slot.</summary>
internal sealed record LockScreenHistoryFile(string Path, string Sha256, DateTime LastWriteUtc);

/// <summary>One lock-screen history slot exposed for inspection and selective cleanup.</summary>
internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash,
    DateTimeOffset CreatedUtc, IReadOnlyList<LockScreenHistoryFile> Files);

/// <summary>Result of a scoped history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupResult(int RemovedSlots, int KeptSlots, int SkippedSlots);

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
        return ReadSlots(cancellationToken);
    }

    private IReadOnlyList<LockScreenHistorySlot> ReadSlots(CancellationToken cancellationToken)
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

    /// <summary>Quarantines and removes only inspected slot generations proven inactive in Picture mode.</summary>
    internal LockScreenHistoryCleanupResult DeleteSlots(IReadOnlyList<LockScreenHistorySlot> selected,
        Func<string?> readActivePictureHash, CancellationToken cancellationToken)
    {
        int total = EnumerateSlots(cancellationToken).Count;
        int removed = 0;
        int skipped = 0;
        foreach (LockScreenHistorySlot slot in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                CheckInactiveGeneration(slot, readActivePictureHash, cancellationToken);
                QuarantineSlot(slot);
                string activeHash = CheckInactiveGeneration(slot, readActivePictureHash, cancellationToken);
                foreach (LockScreenHistoryFile file in slot.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, file.Path);
                    if (ReadGeneration(file.Path) != file ||
                        !string.Equals(readActivePictureHash(), activeHash, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The cache image or active picture changed before removal.");
                    DeleteKnownFile(file.Path);
                }
                removed++;
                _trace?.Invoke("history-cleanup-remove",
                    $"slot={slot.SlotName} files={slot.Files.Count} hash={Short(slot.Hash)} visual=unverified");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                skipped++;
                _trace?.Invoke("history-cleanup-skip", $"slot={slot.SlotName} category={ex.GetType().Name} message={ex.Message}");
            }
        }
        return new LockScreenHistoryCleanupResult(removed, Math.Max(0, total - removed - skipped), skipped);
    }

    private string CheckInactiveGeneration(LockScreenHistorySlot selected, Func<string?> readActivePictureHash,
        CancellationToken cancellationToken)
    {
        string? active = readActivePictureHash();
        if (string.IsNullOrWhiteSpace(active) ||
            string.Equals(selected.SlotName, LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The active picture is unknown or the selected slot is Windows fallback.");

        IReadOnlyList<LockScreenHistorySlot> slots = ReadSlots(cancellationToken);
        LockScreenHistorySlot? current = slots.FirstOrDefault(slot =>
            string.Equals(slot.SlotName, selected.SlotName, StringComparison.OrdinalIgnoreCase));
        if (current is null || current.CreatedUtc != selected.CreatedUtc || !current.Files.SequenceEqual(selected.Files))
            throw new IOException("The selected cache slot changed after inspection.");
        if (ContainsHash(current, active) || !slots.Any(slot => ContainsHash(slot, active)) ||
            !string.Equals(readActivePictureHash(), active, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected slot is active or the active picture cannot be verified.");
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

    /// <summary>Deletes quarantine folders older than the supplied age; returns the bytes freed.</summary>
    /// <param name="lockScreenDirectory">Folder that owns the quarantine folders.</param>
    /// <param name="maxAge">Maximum age a quarantine copy is kept.</param>
    /// <param name="utcNow">Reference time for the age comparison.</param>
    /// <returns>Bytes freed, or zero when nothing was pruned.</returns>
    internal static long PruneQuarantine(string lockScreenDirectory, TimeSpan maxAge, DateTime utcNow)
    {
        long freed = 0;
        var handles = new List<SafeFileHandle>();
        try
        {
            var folder = new DirectoryInfo(lockScreenDirectory);
            if (!folder.Exists) return 0;
            LockScreenCachePermissionHelper.OpenPinned(folder.FullName, isDirectory: true, handles);
            DateTime cutoff = utcNow - maxAge;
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
    private static long PruneOneQuarantine(DirectoryInfo quarantine, DateTime cutoff)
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
