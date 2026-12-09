using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Result of clearing Windows lock-screen picture history.</summary>
internal sealed record LockScreenHistoryCleanupResult(int RemovedSlots, int KeptSlots, int SkippedSlots);

/// <summary>User-facing outcome of the diagnostic history cleanup.</summary>
internal sealed record LockScreenHistoryCleanupOutcome(bool Success, string Message);

/// <summary>
/// Clears cached lock-screen picture slots while preserving the slot that matches the
/// picture currently selected by the user. This is a scoped diagnostic repair, not a
/// supported Windows personalization API.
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
    /// <param name="cacheRoot">Current user's ReadOnly cache root; defaults to the live profile.</param>
    /// <param name="quarantineRoot">Folder for copied slot files; defaults under the app data directory.</param>
    /// <param name="permission">Elevated permission boundary; defaults to the session helper.</param>
    /// <param name="trace">Optional trace sink.</param>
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

    /// <summary>Removes every cache slot except the one matching the current Picture image.</summary>
    /// <param name="currentImagePath">Path of the picture currently selected in Picture mode.</param>
    /// <param name="cancellationToken">Token to stop before deleting further slots.</param>
    /// <returns>Counts of removed, kept, and skipped slots.</returns>
    /// <exception cref="FileNotFoundException">The current picture is unreadable.</exception>
    internal LockScreenHistoryCleanupResult ClearExceptCurrent(string currentImagePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentImagePath) || !File.Exists(currentImagePath))
            throw new FileNotFoundException("Gambar lock screen yang sedang dipakai tidak dapat dibaca.", currentImagePath);
        string currentHash = ComputeSha256(currentImagePath);
        if (!Directory.Exists(_cacheRoot))
            return new LockScreenHistoryCleanupResult(0, 0, 0);

        _permission.EnsureAccess();
        int removed = 0;
        int kept = 0;
        int skipped = 0;
        foreach (string directory in Directory.EnumerateDirectories(_cacheRoot, "LockScreen_*",
                     SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string slotName = Path.GetFileName(directory);
            if (string.Equals(slotName, "LockScreen_Z", StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                continue;
            }
            string main = Path.Combine(directory, MainImageName);
            try
            {
                LockScreenCacheAccess.ValidateCacheTarget(_cacheRoot, main);
                if (!File.Exists(main))
                {
                    skipped++;
                    continue;
                }
                if (string.Equals(ComputeSha256(main), currentHash, StringComparison.OrdinalIgnoreCase))
                {
                    kept++;
                    continue;
                }
                QuarantineSlot(directory);
                DeleteKnownFiles(directory);
                removed++;
                _trace?.Invoke("history-cleanup-remove", $"slot={slotName} visual=unverified");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                skipped++;
                _trace?.Invoke("history-cleanup-skip", $"slot={slotName} category={ex.GetType().Name}");
            }
        }
        _trace?.Invoke("history-cleanup-result", $"removed={removed} kept={kept} skipped={skipped} visual=unverified");
        return new LockScreenHistoryCleanupResult(removed, kept, skipped);
    }

    /// <summary>Copies known slot files before deletion so an operator can inspect the history.</summary>
    private void QuarantineSlot(string directory)
    {
        string target = Path.Combine(_quarantineRoot, Path.GetFileName(directory));
        Directory.CreateDirectory(target);
        CopyKnownFile(_cacheRoot, Path.Combine(directory, MainImageName), target);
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
