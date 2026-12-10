using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>One lock-screen history slot exposed for inspection and selective cleanup.</summary>
internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash, DateTimeOffset CreatedUtc);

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
    private const string MainImageName = "LockScreen.jpg";
    private const string VariantSuffix = "_notdimmed.jpg";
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
            "HistoryQuarantine-" + Guid.NewGuid().ToString("N")));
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
            if (string.Equals(slotName, "LockScreen_Z", StringComparison.OrdinalIgnoreCase)) continue;
            string main = Path.Combine(directory, MainImageName);
            try
            {
                LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, main);
                if (!File.Exists(main)) continue;
                slots.Add(new LockScreenHistorySlot(slotName, main, ComputeSha256(main),
                    Directory.GetCreationTimeUtc(directory)));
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
            if (!selected.Contains(slot.SlotName) ||
                string.Equals(slot.SlotName, "LockScreen_Z", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                QuarantineSlot(slot.MainPath);
                DeleteKnownFiles(Path.GetDirectoryName(slot.MainPath)!);
                removed++;
                removedHashes.Add(slot.Hash);
                _trace?.Invoke("history-cleanup-remove", $"slot={slot.SlotName} visual=unverified");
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

    /// <summary>Deletes slots whose main-image hash is in the supplied set, optionally keeping the active slot.</summary>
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
            if (!wanted.Contains(slot.Hash)) continue;
            if (currentHash is not null && string.Equals(slot.Hash, currentHash, StringComparison.OrdinalIgnoreCase))
            {
                // The current image is still using this slot. Leave it queued for a later unlock.
                continue;
            }
            try
            {
                QuarantineSlot(slot.MainPath);
                DeleteKnownFiles(Path.GetDirectoryName(slot.MainPath)!);
                removed++;
                removedHashes.Add(slot.Hash);
                _trace?.Invoke("history-cleanup-remove", $"slot={slot.SlotName} visual=unverified");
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

    /// <summary>Copies known slot files before deletion so an operator can inspect the history.</summary>
    private void QuarantineSlot(string mainPath)
    {
        string directory = Path.GetDirectoryName(mainPath)!;
        string target = Path.Combine(_quarantineRoot, Path.GetFileName(directory));
        Directory.CreateDirectory(target);
        CopyKnownFile(_cacheRoot, mainPath, target);
        foreach (string variant in Directory.EnumerateFiles(directory, "*" + VariantSuffix,
                     SearchOption.TopDirectoryOnly))
            CopyKnownFile(_cacheRoot, variant, target);
    }

    /// <summary>Copies one validated cache file without following links.</summary>
    private static void CopyKnownFile(string cacheRoot, string source, string targetDirectory)
    {
        if (!File.Exists(source)) return;
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, source);
        File.Copy(source, Path.Combine(targetDirectory, Path.GetFileName(source)), overwrite: false);
    }

    /// <summary>Deletes only the known image files; unknown files are left for Windows.</summary>
    private static void DeleteKnownFiles(string directory)
    {
        DeleteKnownFile(Path.Combine(directory, MainImageName));
        foreach (string variant in Directory.EnumerateFiles(directory, "*" + VariantSuffix,
                     SearchOption.TopDirectoryOnly))
            DeleteKnownFile(variant);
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
}
