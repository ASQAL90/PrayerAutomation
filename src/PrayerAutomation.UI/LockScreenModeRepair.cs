using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace PrayerAutomation.UI;

/// <summary>Result of one guided lock-screen repair step.</summary>
internal sealed record LockScreenRepairOutcome(bool Ok, string Message);

/// <summary>Verified LockApp process for the interactive console session.</summary>
internal sealed record LockAppProcessStatus(int? ProcessId, int ProcessCount, string Detail);

/// <summary>Who owns the image Windows currently has selected.</summary>
internal enum LockScreenRepairSource
{
    Unknown,
    /// <summary>The image lives in the app data folder and is a transaction derivative.</summary>
    Application,
    /// <summary>The image is the user's own file (including a verified repair copy).</summary>
    User
}

/// <summary>Read-only snapshot used by the guided repair window.</summary>
internal sealed record LockScreenRepairStatus(
    LockScreenBackgroundMode Mode,
    bool FlagsReadable,
    bool ManagedByPolicy,
    string? PolicySource,
    string? CurrentImagePath,
    string? CurrentImageSha256,
    string? CurrentImageError,
    int UserCacheSlots,
    int MachineCacheSlots,
    bool SpotlightSettingsPresent,
    int SpotlightAssetCount,
    int SpotlightStagedCount,
    LockAppProcessStatus LockApp,
    string Summary,
    LockScreenRepairSource PreviousSource = LockScreenRepairSource.Unknown,
    bool RestoreBlocked = false);

/// <summary>
/// Guided repair for the three Windows lock-screen modes. Every step is mapped to the
/// flow the app already relies on: the WinRT image source, the two mode flags, the
/// per-user derived cache slots, the Content Delivery Manager settings folder, and the
/// LockApp consumer. No step deletes a whole cache tree or changes a mode silently.
/// </summary>
internal sealed class LockScreenModeRepair
{
    internal const string RepairImagePrefix = LockScreenStatePaths.RepairImagePrefix;
    private const string ContentDeliveryManagerPackage = "Microsoft.Windows.ContentDeliveryManager_cw5n1h2txyewy";

    private readonly ILockScreenNativePlatform _native;
    private readonly string _directory;
    private readonly Action<string, string>? _trace;

    // Auto-refresh runs every few seconds; hashing a multi-megabyte photo each time is
    // wasted I/O, so the last (path, size, mtime) result is reused.
    private readonly object _hashLock = new();
    private string? _hashPath;
    private long _hashLength;
    private DateTime _hashWriteUtc;
    private string? _hashValue;

    /// <summary>Initializes the repair service with the real Windows platform by default.</summary>
    internal LockScreenModeRepair(string? directory = null, ILockScreenNativePlatform? native = null,
        Action<string, string>? trace = null)
    {
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
        _native = native ?? new WindowsLockScreenNativePlatform();
        _trace = trace;
    }

    /// <summary>Reads mode, policy, current image, cache-slot counts, and consumer state without changing anything.</summary>
    internal LockScreenRepairStatus Inspect(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool flagsReadable = true;
        LockScreenBackgroundMode mode = LockScreenBackgroundMode.Unknown;
        try { mode = LockScreenModeLogic.Resolve(_native.ReadModeFlags().SlideshowEnabled, _native.ReadModeFlags().SpotlightEnabled); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or COMException)
        {
            flagsReadable = false;
        }

        LockScreenSafetyInfo safety;
        try { safety = LockScreenSafetyProbe.Inspect(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            safety = new LockScreenSafetyInfo(false, mode, false, false, false, "Status Windows tidak dapat dibaca.");
        }

        string? currentPath = null, currentHash = null, currentError = null;
        try
        {
            currentPath = _native.GetCurrentLocalImagePath();
            currentHash = ReadCurrentImageHash(currentPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            currentError = ex is FileNotFoundException
                ? "Berkas gambar yang dilaporkan Windows tidak ditemukan."
                : "Windows tidak memberi path gambar yang sedang dipakai.";
        }

        bool restoreBlocked = false;
        try { restoreBlocked = new FileLockScreenRestoreStore(_directory).Load()?.RestoreBlockedReason is not null; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        LockScreenRepairSource source = ClassifySource(currentPath);

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string settings = Path.Combine(local, "Packages", ContentDeliveryManagerPackage, "Settings");
        bool settingsPresent = File.Exists(Path.Combine(settings, "settings.dat"));
        (int assets, int staged) = CountSpotlightAssets(local);
        int userSlots = CountSlotDirectories(LockScreenCacheAccess.CurrentUserCacheRoot());
        int machineSlots = CountSlotDirectories(LockScreenCacheAccess.MachineCacheRoot());

        LockAppProcessStatus lockApp = LockAppProcessGuard.Inspect();
        string modeText = LockScreenModeNames.Describe(mode);
        string summary =
            "Mode Windows: " + modeText + (flagsReadable ? "." : " (flag mode tidak terbaca).") + "\n" +
            "Kebijakan organisasi: " + (safety.ManagedByPolicy
                ? "ya, " + (string.IsNullOrWhiteSpace(safety.PolicySource) ? "sumber tidak bernama" : safety.PolicySource)
                : "tidak terdeteksi") + "\n" +
            "Gambar yang dipakai Windows: " + (currentPath is null ? "tidak terbaca" : currentPath) +
            " (" + (restoreBlocked ? "gambar aplikasi, pemulihan terblokir" : DescribeSource(source)) + ")" +
            (currentHash is null ? "" : "\nSHA-256: " + currentHash) +
            (currentError is null ? "" : "\n" + currentError) + "\n" +
            "Slot cache pengguna: " + userSlots + "; slot cache mesin: " + machineSlots + ".\n" +
            "State Spotlight: " + (settingsPresent ? "settings.dat ada" : "settings.dat tidak ada") +
            ", Assets " + assets + " berkas, StagedAssets " + staged + " berkas.\n" +
            "LockApp: " + lockApp.Detail + ".";

        return new LockScreenRepairStatus(mode, flagsReadable, safety.ManagedByPolicy, safety.PolicySource,
            currentPath, currentHash, currentError, userSlots, machineSlots, settingsPresent, assets, staged,
            lockApp, summary, source, restoreBlocked);
    }

    /// <summary>
    /// Returns the Indonesian label for who owns the selected lock-screen image.
    /// </summary>
    /// <param name="source">Ownership classification.</param>
    /// <returns>A short label for the repair window.</returns>
    internal static string DescribeSource(LockScreenRepairSource source) => source switch
    {
        LockScreenRepairSource.Application => "milik aplikasi",
        LockScreenRepairSource.User => "milik pengguna",
        _ => "belum dapat dipastikan"
    };

    private LockScreenRepairSource ClassifySource(string? currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath) || !File.Exists(currentPath))
            return LockScreenRepairSource.Unknown;
        // A repair copy is created only from a user-chosen file whose hash was verified,
        // so it counts as the user's own image. Transaction derivatives do not.
        return LockScreenStatePaths.IsManagedFile(currentPath, LockScreenStatePaths.TemporaryImagePrefix, _directory) ||
               LockScreenStatePaths.IsManagedFile(currentPath, LockScreenStatePaths.RestoreImagePrefix, _directory) ||
               LockScreenStatePaths.IsManagedFile(currentPath, LockScreenStatePaths.BridgeImagePrefix, _directory)
            ? LockScreenRepairSource.Application
            : LockScreenRepairSource.User;
    }

    private string ReadCurrentImageHash(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The reported lock-screen image does not exist.", path);
        long length = info.Length;
        DateTime writeUtc = info.LastWriteTimeUtc;
        lock (_hashLock)
        {
            if (_hashValue is not null && _hashPath is not null &&
                string.Equals(_hashPath, info.FullName, StringComparison.OrdinalIgnoreCase) &&
                _hashLength == length && _hashWriteUtc == writeUtc)
                return _hashValue;
        }

        string hash;
        using (FileStream stream = new(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            hash = Convert.ToHexString(SHA256.HashData(stream));

        lock (_hashLock)
        {
            _hashPath = info.FullName;
            _hashLength = length;
            _hashWriteUtc = writeUtc;
            _hashValue = hash;
        }
        return hash;
    }

    /// <summary>
    /// Switches the Windows lock-screen mode through the same two registry flags the
    /// image transaction uses, then re-reads them before reporting success. Nothing is
    /// claimed unless Windows reports the requested mode.
    /// </summary>
    /// <param name="target">Mode to select.</param>
    /// <returns>The verified outcome.</returns>
    internal LockScreenRepairOutcome SwitchMode(LockScreenBackgroundMode target)
    {
        if (target is not (LockScreenBackgroundMode.Picture or LockScreenBackgroundMode.Slideshow or
            LockScreenBackgroundMode.Spotlight))
            return new(false, "Mode tujuan tidak dikenal.");

        LockScreenSafetyInfo safety = LockScreenSafetyProbe.Inspect();
        if (safety.ManagedByPolicy)
            return new(false, "Mode layar kunci dikelola organisasi, jadi aplikasi tidak menggantinya. " +
                "Gunakan Pengaturan layar kunci Windows bila tetap perlu diubah.");

        bool journalPresent;
        bool journalBlocked = false;
        try
        {
            LockScreenRestoreSnapshot? snapshot = new FileLockScreenRestoreStore(_directory).Load();
            journalPresent = snapshot is not null;
            journalBlocked = snapshot?.RestoreBlockedReason is { Length: > 0 };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            journalPresent = true;
        }
        if (journalPresent && !journalBlocked)
            return new(false, "Ada transaksi gambar yang belum selesai. Selesaikan atau batalkan dulu, " +
                "baru mode bisa dipindahkan.");

        (int slideshow, int spotlight) = _native.ReadModeFlags();
        LockScreenBackgroundMode current = LockScreenModeLogic.Resolve(slideshow, spotlight);
        if (current == target)
            return new(true, "Windows sudah memakai mode " + LockScreenModeNames.Describe(target) + ".");

        (int targetSlideshow, int targetSpotlight) = target switch
        {
            LockScreenBackgroundMode.Slideshow => (1, 0),
            LockScreenBackgroundMode.Spotlight => (0, 1),
            _ => (0, 0)
        };
        try
        {
            _native.WriteModeFlags(targetSlideshow, targetSpotlight, canWrite: () => true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or COMException)
        {
            _trace?.Invoke("mode-repair-switch", $"target={target} result=write-failed visual=unverified");
            return new(false, "Windows menolak perubahan mode: " + ex.Message +
                " Buka Pengaturan layar kunci Windows sebagai jalan cadangan.");
        }

        (int verifySlideshow, int verifySpotlight) = _native.ReadModeFlags();
        LockScreenBackgroundMode after = LockScreenModeLogic.Resolve(verifySlideshow, verifySpotlight);
        if (after != target)
        {
            _trace?.Invoke("mode-repair-switch",
                $"target={target} result=unconfirmed actual={after} visual=unverified");
            return new(false, "Windows belum memakai mode " + LockScreenModeNames.Describe(target) + " (masih " +
                LockScreenModeNames.Describe(after) + "). Bila ada kebijakan organisasi atau aplikasi lain, " +
                "buka Pengaturan layar kunci Windows sebagai jalan cadangan.");
        }

        _trace?.Invoke("mode-repair-switch", $"target={target} result=ok visual=unverified");
        return new(true, "Windows sudah memakai mode " + LockScreenModeNames.Describe(target) +
            ". Gambar, album, dan aset yang ada tidak dihapus.");
    }

    /// <summary>
    /// Re-applies a user-chosen Picture file through the same WinRT setter the normal
    /// transaction uses. A fresh, hash-verified copy is used because Windows keys its
    /// derived cache by source path.
    /// </summary>
    internal async Task<LockScreenRepairOutcome> ReapplyPictureAsync(string sourcePath,
        CancellationToken cancellationToken)
    {
        LockScreenSafetyInfo safety = LockScreenSafetyProbe.Inspect();
        if (safety.ManagedByPolicy)
            return new(false, "Gambar layar kunci dikelola organisasi. Perbaikan ini tidak mengubah kebijakan.");
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Picture)
            return new(false, "Pilih mode Picture di Pengaturan Windows lebih dulu, lalu periksa lagi.");

        string source = ValidatePictureSource(sourcePath);
        string sourceHash = ComputeSha256(source);
        Directory.CreateDirectory(_directory);
        RejectReparsePoint(_directory);
        string target = Path.Combine(_directory,
            RepairImagePrefix + Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant());
        CopyVerify(source, target, sourceHash);
        try
        {
            await _native.SetImageAsync(target, () => true, cancellationToken).ConfigureAwait(false);
            if (_native.ReadModeFlags() != (0, 0))
                throw new InvalidOperationException("Mode berubah menjadi bukan Picture saat gambar dipasang.");
            string current = Path.GetFullPath(_native.GetCurrentLocalImagePath());
            if (!string.Equals(current, target, StringComparison.OrdinalIgnoreCase) ||
                ComputeSha256(current) != sourceHash)
                throw new InvalidOperationException("Windows tidak memakai salinan gambar yang baru diverifikasi.");
            DeleteOtherRepairCopies(target);
            bool journalResolved = ResolveBlockedJournal();
            _trace?.Invoke("mode-repair-picture", "result=ok source=fresh-copy visual=unverified");
            return new(true, "Gambar Picture dipasang ulang dari salinan baru yang hash-nya cocok. " +
                (journalResolved
                    ? "Catatan pemulihan yang sebelumnya terblokir ditutup karena gambar Anda sudah terpasang. "
                    : "") +
                "Kunci layar sekali untuk memeriksa hasilnya.");
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>
    /// Moves the Content Delivery Manager settings generation to a hash-verified backup.
    /// Windows holds the file while Spotlight is active, so the caller must switch to
    /// Picture first; the guard is re-checked before every move.
    /// </summary>
    internal LockScreenRepairOutcome ResetSpotlightSettings()
    {
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Picture)
            return new(false, "Pilih Picture di Pengaturan Windows lebih dulu. Windows mengunci state Spotlight " +
                "selama mode itu aktif, jadi berkasnya belum bisa dicadangkan.");
        if (LockScreenSafetyProbe.Inspect().ManagedByPolicy)
            return new(false, "Pengaturan layar kunci dikelola organisasi; reset lokal tidak dijalankan.");

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string settings = Path.Combine(local, "Packages", ContentDeliveryManagerPackage, "Settings");
        string backupRoot = Path.Combine(_directory, "ModeRepair");
        Directory.CreateDirectory(backupRoot);
        string backup = SpotlightSettingsReset.Reset(settings, backupRoot, () =>
        {
            (int currentSlideshow, int currentSpotlight) = _native.ReadModeFlags();
            return LockScreenModeLogic.Resolve(currentSlideshow, currentSpotlight) == LockScreenBackgroundMode.Picture;
        }, _trace);
        _trace?.Invoke("mode-repair-spotlight-reset", "result=ok visual=unverified");
        return new(true, "State lokal Spotlight dicadangkan ke:\n" + backup +
            "\nSekarang pilih Windows spotlight lagi di Pengaturan Windows, lalu tekan Selesaikan reset.");
    }

    /// <summary>Verifies that Windows reports Spotlight again and reports the local asset counts.</summary>
    internal LockScreenRepairOutcome VerifySpotlightRestored()
    {
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Spotlight)
            return new(false, "Windows belum melaporkan mode Spotlight. Pilih Windows spotlight di Pengaturan, lalu periksa lagi.");
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        (int assets, int staged) = CountSpotlightAssets(local);
        _trace?.Invoke("mode-repair-spotlight-verify", "result=ok visual=unverified");
        return new(true, "Spotlight aktif kembali. Assets " + assets + " berkas, StagedAssets " + staged +
            " berkas. Kunci layar sekali untuk memeriksa gambarnya.");
    }

    /// <summary>
    /// Restarts only the LockApp instance that belongs to this interactive console
    /// session, after its path, session, and single-instance identity are verified.
    /// </summary>
    internal LockScreenRepairOutcome ReloadLockApp()
    {
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Slideshow)
            return new(false, "Muat ulang LockApp hanya untuk mode Slideshow. Pilih mode itu lebih dulu.");
        LockScreenRepairOutcome outcome = LockAppProcessGuard.ReloadVerified(_trace);
        if (outcome.Ok) _trace?.Invoke("mode-repair-lockapp", "result=ok visual=unverified");
        return outcome;
    }

    private static (int Assets, int Staged) CountSpotlightAssets(string local)
    {
        string localState = Path.Combine(local, "Packages", ContentDeliveryManagerPackage, "LocalState");
        return (CountFiles(Path.Combine(localState, "Assets")), CountFiles(Path.Combine(localState, "StagedAssets")));
    }

    private static int CountFiles(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                    .Count(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static int CountSlotDirectories(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return 0;
            return Directory.EnumerateDirectories(root, "LockScreen_*", SearchOption.TopDirectoryOnly)
                .Count(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return 0;
        }
    }

    private static string ValidatePictureSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Pilih berkas gambar dengan path lengkap.");
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("Berkas gambar tidak ditemukan.", full);
        RejectReparsePoint(full);
        string extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
            throw new InvalidDataException("Gunakan berkas JPG, PNG, atau BMP.");
        try
        {
            using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) throw new InvalidDataException("Berkas gambar tidak memiliki frame.");
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FileFormatException)
        {
            throw new InvalidDataException("Berkas gambar tidak bisa dibaca sebagai JPG, PNG, atau BMP.", ex);
        }
        return full;
    }

    private static void CopyVerify(string source, string target, string expectedSha256)
    {
        File.Copy(source, target, overwrite: false);
        if (ComputeSha256(target) != expectedSha256 ||
            ComputeSha256(source) != expectedSha256)
        {
            TryDelete(target);
            throw new InvalidDataException("Salinan gambar berubah saat disiapkan; perbaikan dibatalkan.");
        }
    }

    /// <summary>
    /// Closes a blocked restore journal after the user explicitly installed their own
    /// Picture image. The journal is only removed when it is blocked, so an unfinished
    /// transaction is never dropped silently.
    /// </summary>
    /// <returns><c>true</c> when a blocked journal was closed.</returns>
    private bool ResolveBlockedJournal()
    {
        try
        {
            var store = new FileLockScreenRestoreStore(_directory);
            LockScreenRestoreSnapshot? snapshot = store.Load();
            if (snapshot?.RestoreBlockedReason is not { Length: > 0 }) return false;
            store.ClearAll();
            _trace?.Invoke("mode-repair-journal-resolved", "reason=user-picture-installed visual=unverified");
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DeleteOtherRepairCopies(string keep)
    {
        try
        {
            foreach (string path in Directory.EnumerateFiles(_directory, RepairImagePrefix + "*",
                         SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(Path.GetFullPath(path), keep, StringComparison.OrdinalIgnoreCase)) continue;
                TryDelete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Path perbaikan tidak boleh berupa link atau reparse point.");
    }
}

/// <summary>
/// Process-identity guard for the LockApp consumer. Restarting it is never the way to
/// edit the cache; it only makes the running consumer re-read Windows state.
/// </summary>
internal static class LockAppProcessGuard
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessTerminate = 0x0001;
    private const uint Synchronize = 0x00100000;
    private const uint WaitTimeout = 258;
    private const uint WaitObject0 = 0;
    private const int UoiName = 2;

    internal static LockAppProcessStatus Inspect()
    {
        try
        {
            uint currentSession = CurrentSession();
            Process[] processes = Process.GetProcessesByName("LockApp");
            try
            {
                var matches = new List<(int Pid, int Session, string? Path)>();
                foreach (Process process in processes)
                {
                    int session;
                    try { session = process.SessionId; }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { continue; }
                    if (session != currentSession) continue;
                    matches.Add((process.Id, session, TryReadPath(process.Id)));
                }
                if (matches.Count == 0)
                    return new LockAppProcessStatus(null, 0,
                        "tidak berjalan di sesi ini; Windows membukanya saat Win+L");
                if (matches.Count > 1)
                    return new LockAppProcessStatus(null, matches.Count,
                        "lebih dari satu proses di sesi ini; tidak dihentikan");
                var only = matches[0];
                string expected = ExpectedLockAppPath();
                if (!string.Equals(only.Path, expected, StringComparison.OrdinalIgnoreCase))
                    return new LockAppProcessStatus(only.Pid, 1,
                        "PID " + only.Pid + " tidak cocok dengan LockApp.exe yang dikenal; tidak dihentikan");
                return new LockAppProcessStatus(only.Pid, 1, "PID " + only.Pid + " terverifikasi di sesi ini");
            }
            finally
            {
                foreach (Process process in processes) process.Dispose();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return new LockAppProcessStatus(null, 0, "tidak bisa diperiksa: " + ex.Message);
        }
    }

    internal static LockScreenRepairOutcome ReloadVerified(Action<string, string>? trace)
    {
        uint session = CurrentSession();
        if (session == 0 || session != NativeMethods.WTSGetActiveConsoleSessionId())
            return new(false, "Perbaikan ini harus dijalankan dari desktop konsol lokal.");
        if (!DesktopIsDefault())
            return new(false, "Layar sedang terkunci atau desktop bukan desktop Default. Masuk kembali dulu, lalu ulangi.");

        LockAppProcessStatus status = Inspect();
        if (status.ProcessId is null)
            return new(status.ProcessCount <= 1, status.ProcessCount == 0
                ? "LockApp belum berjalan di sesi ini. Windows akan membukanya saat Win+L; tidak ada proses yang dihentikan."
                : "LockApp tidak dihentikan: " + status.Detail + ".");

        int pid = status.ProcessId.Value;
        IntPtr handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation | ProcessTerminate | Synchronize,
            false, (uint)pid);
        if (handle == IntPtr.Zero)
            return new(false, "Proses LockApp tidak bisa dibuka untuk dihentikan (izin ditolak).");
        try
        {
            if (!string.Equals(TryReadPath(handle), ExpectedLockAppPath(), StringComparison.OrdinalIgnoreCase) ||
                NativeMethods.WaitForSingleObject(handle, 0) != WaitTimeout ||
                ProcessSession(pid) != session)
                return new(false, "Identitas proses berubah sebelum dihentikan; tidak ada tindakan.");
            if (!NativeMethods.TerminateProcess(handle, 0))
                return new(false, "Windows menolak menghentikan LockApp (kode " + Marshal.GetLastWin32Error() + ").");
            if (NativeMethods.WaitForSingleObject(handle, 5000) != WaitObject0)
                return new(false, "LockApp belum berhenti dalam 5 detik. Jangan ulangi secara buta.");
            trace?.Invoke("lockapp-reload", "result=ok pid=" + pid + " visual=unverified");
            return new(true, "LockApp PID " + pid + " sudah berhenti. Windows memuatnya lagi saat Win+L.");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static uint CurrentSession()
    {
        return NativeMethods.ProcessIdToSessionId((uint)Environment.ProcessId, out uint session) ? session : 0;
    }

    private static uint ProcessSession(int pid) =>
        NativeMethods.ProcessIdToSessionId((uint)pid, out uint session) ? session : 0;

    private static string ExpectedLockAppPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps",
        "Microsoft.LockApp_cw5n1h2txyewy", "LockApp.exe");

    private static string? TryReadPath(int pid)
    {
        IntPtr handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return null;
        try { return TryReadPath(handle); }
        finally { NativeMethods.CloseHandle(handle); }
    }

    private static string? TryReadPath(IntPtr handle)
    {
        var buffer = new char[32768];
        uint size = (uint)buffer.Length;
        return NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size)
            ? new string(buffer, 0, (int)size)
            : null;
    }

    private static bool DesktopIsDefault()
    {
        IntPtr desktop = NativeMethods.OpenInputDesktop(0, false, 0x0001);
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var buffer = new char[256];
            if (!NativeMethods.GetUserObjectInformationW(desktop, UoiName, buffer,
                    (uint)(buffer.Length * sizeof(char)), out uint needed)) return false;
            string? name = new string(buffer, 0, (int)(needed / sizeof(char))).TrimEnd('\0');
            return string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { NativeMethods.CloseDesktop(desktop); }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

        [DllImport("kernel32.dll")]
        internal static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll")]
        internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags,
            [Out] char[] buffer, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit,
            uint access);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetUserObjectInformationW(IntPtr obj, int index,
            [Out] char[] info, uint length, out uint needed);
    }
}
