// Storage housekeeping and sanitized diagnostics export for the settings page.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Reports and cleans the per-user log, update, and lock-screen folders.</summary>
internal static partial class StorageMaintenance
{
    private static readonly TimeSpan OldInstallerAge = TimeSpan.FromHours(1);

    internal static string DataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PrayerAutomation");

    internal static string UpdateFolder => Path.Combine(DataRoot, "Update");

    internal static string UpdateJobsFolder => Path.Combine(UpdateFolder, "jobs");

    internal static string LockScreenFolder => LockScreenStatePaths.DefaultDirectory;

    internal static string LogPath => Path.Combine(DataRoot, "prayer_automation.log");

    /// <summary>Returns the combined size of the active log and its rotated copies.</summary>
    internal static long GetLogBytes()
    {
        long total = 0;
        for (int index = 0; index < 3; index++)
        {
            string path = index == 0 ? LogPath : LogPath + "." + index;
            try
            {
                var file = new FileInfo(path);
                if (file.Exists) total += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return total;
    }

    /// <summary>Returns the size of a folder tree without following reparse points.</summary>
    internal static long GetFolderBytes(string path)
    {
        long total = 0;
        try
        {
            var root = new DirectoryInfo(path);
            if (!root.Exists) return 0;
            foreach (FileInfo file in root.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
            {
                try { total += file.Length; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            foreach (DirectoryInfo folder in root.EnumerateDirectories())
            {
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                total += GetFolderBytes(folder.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
        return total;
    }

    /// <summary>Formats a byte count for the settings page.</summary>
    internal static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024d * 1024d)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>Deletes installers left by a finished update and partial downloads; returns the number removed.</summary>
    internal static int DeleteOldInstallers()
    {
        int removed = 0;
        try
        {
            var folder = new DirectoryInfo(UpdateFolder);
            if (!folder.Exists) return 0;
            DateTime cutoff = DateTime.UtcNow - OldInstallerAge;
            foreach (FileInfo file in folder.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    bool partial = file.Extension.Equals(".part", StringComparison.OrdinalIgnoreCase);
                    if (!partial && !file.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!partial && file.LastWriteTimeUtc >= cutoff) continue;
                    file.Delete();
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
        return removed;
    }

    /// <summary>Removes finished update job folders, but never an in-progress one.</summary>
    /// <returns>Number of job folders removed.</returns>
    internal static int DeleteFinishedUpdateJobs()
    {
        int removed = 0;
        try
        {
            var root = new DirectoryInfo(UpdateJobsFolder);
            if (!root.Exists) return 0;
            DateTime cutoff = DateTime.UtcNow - OldInstallerAge;
            foreach (DirectoryInfo folder in root.EnumerateDirectories())
            {
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                try
                {
                    string journal = Path.Combine(folder.FullName, "journal.json");
                    if (!File.Exists(journal) || folder.LastWriteTimeUtc >= cutoff) continue;
                    string status = File.ReadAllText(journal);
                    if (!status.Contains("\"applied\"", StringComparison.Ordinal) &&
                        !status.Contains("\"failed\"", StringComparison.Ordinal)) continue;
                    foreach (FileInfo file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        if ((file.Attributes & FileAttributes.ReparsePoint) == 0) file.Delete();
                    }
                    folder.Delete(recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
        return removed;
    }

    /// <summary>Deletes the active log and its rotated copies; returns bytes freed.</summary>
    internal static long ClearLogs()
    {
        long freed = GetLogBytes();
        for (int index = 0; index < 3; index++)
        {
            string path = index == 0 ? LogPath : LogPath + "." + index;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// <summary>Removes downloaded update files; returns how many bytes were freed.</summary>
    internal static long ClearUpdateDownloads()
    {
        long freed = GetFolderBytes(UpdateFolder);
        try
        {
            var folder = new DirectoryInfo(UpdateFolder);
            if (!folder.Exists) return 0;
            foreach (FileInfo file in folder.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    file.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
        return freed;
    }

    /// <summary>
    /// Removes app-owned image copies on request, preserving the selected source and recovery files.
    /// </summary>
    internal static (long Freed, bool ManagedImagesKept) ClearLockScreenImages()
        => WindowsLockScreenHistoryCleanup.ClearImageCopies(LockScreenFolder, HasPendingLockScreenRecovery,
            new WindowsLockScreenNativePlatform().GetCurrentLocalImagePath);

    /// <summary>True when a lock-screen restore journal still needs attention.</summary>
    internal static bool HasPendingLockScreenRecovery
    {
        get
        {
            try
            {
                if (File.Exists(Path.Combine(LockScreenFolder, LockScreenStatePaths.JournalFileName)) ||
                    File.Exists(Path.Combine(LockScreenFolder, LockScreenStatePaths.UpdateRecoveryFileName))) return true;
                return Directory.Exists(LockScreenFolder) && Directory.EnumerateFiles(LockScreenFolder,
                    LockScreenStatePaths.JournalFileName + ".invalid-*", SearchOption.TopDirectoryOnly).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Cleanup must fail closed when the journal directory cannot be inspected.
                return true;
            }
        }
    }

    /// <summary>Builds a sanitized plain-text report suitable for sharing with support.</summary>
    internal static string BuildDiagnostics(AppSettings settings)
    {
        static string Tr(string value) => LocalizationService.T(value);
        static string OnOff(bool value) => Tr(value ? "aktif" : "nonaktif");
        static string YesNo(bool value) => Tr(value ? "ya" : "tidak");

        var builder = new StringBuilder();
        builder.AppendLine(Tr("Ayo Jama'ah! — laporan diagnostik"));
        builder.AppendLine(Tr("Dibuat: ") + DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
        builder.AppendLine(Tr("Versi: ") + AppBranding.Version);
        builder.AppendLine(Tr("Sistem: ") + Environment.OSVersion.VersionString + " (" + RuntimeInformation.OSArchitecture + ")");
        builder.AppendLine("Runtime: " + RuntimeInformation.FrameworkDescription);
        builder.AppendLine();
        builder.AppendLine(Tr("Pengaturan (ringkas):"));
        builder.AppendLine(Tr("- Metode: ") + Tr(settings.CalculationStandard));
        builder.AppendLine(Tr("- Zona waktu: ") + settings.TimeZoneId);
        builder.AppendLine(Tr("- Sumber kalender: ") + (settings.UsesKhgtCalendar ? "KHGT" : Tr("sipil")));
        builder.AppendLine(Tr("- Lokasi tersimpan: ") + (string.IsNullOrWhiteSpace(settings.LocationName) ? Tr("tidak bernama") : Tr("ya")));
        builder.AppendLine(Tr("- Pengingat: ") + OnOff(settings.RemindersEnabled));
        builder.AppendLine(Tr("- Menit pengingat sholat: ") + settings.ReminderMinutes.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine(Tr("- Pengingat tambahan: libur nasional/Id=") + OnOff(settings.PublicHolidayReminderEnabled) +
            Tr(", hari Islam=") + OnOff(settings.IslamicHolidayReminderEnabled) +
            Tr(", puasa sunnah=") + OnOff(settings.SunnahFastingReminderEnabled) +
            Tr(", larangan puasa=") + OnOff(settings.NoFastReminderEnabled));
        builder.AppendLine(Tr("- Pengingat dzikir: pagi=") + OnOff(settings.MorningDzikirReminderEnabled) +
            Tr(", petang=") + OnOff(settings.EveningDzikirReminderEnabled));
        builder.AppendLine(Tr("- Kunci otomatis: ") + OnOff(settings.AutoLockEnabled));
        builder.AppendLine(Tr("- Gambar lock screen: ") + OnOff(settings.LockScreenEnabled && settings.LockScreenOptIn));
        builder.AppendLine(Tr("- Pemulihan lock screen tertunda: ") + YesNo(HasPendingLockScreenRecovery));
        try
        {
            LockScreenSafetyInfo safety = LockScreenSafetyProbe.Inspect();
            builder.AppendLine(Tr("- Kebijakan lock screen: ") + Tr(LockScreenPolicyDescriptions.DiagnosticState(
                safety.ManagedByPolicy, safety.PolicyStatusReadable)));
            builder.AppendLine(Tr("- Sumber kebijakan lock screen: ") + Tr(LockScreenPolicyDescriptions.DiagnosticSource(
                safety.PolicySource, safety.PolicyStatusReadable)));
            builder.AppendLine(Tr("- Mode lock screen: ") + safety.BackgroundMode);
            builder.AppendLine(Tr("- Dukungan API profil: ") + YesNo(safety.ProfileApiSupported));
            try
            {
                var repair = new LockScreenModeRepair(trace: null);
                LockScreenRepairStatus status = repair.Inspect(CancellationToken.None);
                builder.AppendLine(Tr("- Slot cache pengguna: ") + status.UserCacheSlots);
                builder.AppendLine(Tr("- Slot cache mesin: ") + status.MachineCacheSlots + Tr(" (pohon kedua hanya dipakai bila sudah ada)"));
                builder.AppendLine(Tr("- State Spotlight: ") + (status.SpotlightSettingsPresent ? Tr("settings.dat ada") : Tr("settings.dat tidak ada")) +
                    ", Assets " + status.SpotlightAssetCount + ", StagedAssets " + status.SpotlightStagedCount);
                builder.AppendLine(Tr("- LockApp: ") + Tr(status.LockApp.Detail));
                builder.AppendLine(Tr("- Gambar aktif terbaca: ") + YesNo(status.CurrentImagePath is not null));
                builder.AppendLine(Tr("- Path gambar aktif: ") +
                    (status.CurrentImagePath is null ? Tr("tidak terbaca") : Sanitize(status.CurrentImagePath)));
                builder.AppendLine(Tr("- Hash gambar aktif: ") + (status.CurrentImageSha256 ?? Tr("tidak terbaca")));
                builder.AppendLine(Tr("- Hash stream gambar: ") + (status.CurrentImageStreamSha256 ?? Tr("tidak dibaca")));
                builder.AppendLine(Tr("- Slot O: ") + status.SpotlightSlotImageCount + " " + Tr("berkas"));
                builder.AppendLine(Tr("- Bukti Spotlight: ") +
                    Tr(status.SpotlightEvidence ?? "tidak diperiksa"));
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or
                System.Security.SecurityException or IOException or COMException)
            {
                builder.AppendLine(Tr("- Alat perbaikan mode: status tidak dapat dibaca"));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            builder.AppendLine(Tr("- Kebijakan lock screen: tidak dapat dibaca"));
        }
        builder.AppendLine();
        builder.AppendLine(Tr("Penyimpanan:"));
        builder.AppendLine(Tr("- Log: ") + FormatBytes(GetLogBytes()));
        builder.AppendLine(Tr("- Unduhan pembaruan: ") + FormatBytes(GetFolderBytes(UpdateFolder)));
        builder.AppendLine(Tr("- Gambar lock screen: ") + FormatBytes(GetFolderBytes(LockScreenFolder)));
        builder.AppendLine();
        builder.AppendLine(Tr("Cuplikan transaksi layar kunci (disanitasi):"));
        string logTail = ReadLogTail(int.MaxValue);
        builder.AppendLine(Sanitize(LockScreenDiagnosticFilter.Filter(logTail, 80)));
        builder.AppendLine();
        builder.AppendLine(Tr("Cuplikan log terakhir (disanitasi):"));
        builder.AppendLine(Sanitize(logTail));
        return builder.ToString();
    }

    /// <summary>Reads at most the last 64 KB of the active log and returns its final lines.</summary>
    private static string ReadLogTail(int maxLines)
    {
        try
        {
            var file = new FileInfo(LogPath);
            if (!file.Exists) return LocalizationService.T("(belum ada log)");
            const int maxBytes = 64 * 1024;
            using FileStream stream = file.OpenRead();
            long start = Math.Max(0, stream.Length - maxBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string text = reader.ReadToEnd();
            if (start > 0)
            {
                int newline = text.IndexOf('\n');
                if (newline >= 0) text = text[(newline + 1)..];
            }
            string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return string.Join(Environment.NewLine, lines.TakeLast(maxLines));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LocalizationService.T("(log tidak bisa dibaca)");
        }
    }

    /// <summary>Removes user names, profile paths, and coordinate-like numbers from text.</summary>
    private static string Sanitize(string text)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
            text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        string userName = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            text = text.Replace(userName, LocalizationService.T("<pengguna>"), StringComparison.OrdinalIgnoreCase);
        return CoordinatePattern().Replace(text, LocalizationService.T("<koordinat>"));
    }

    [GeneratedRegex(@"-?\d{1,3}\.\d{4,}")]
    private static partial Regex CoordinatePattern();
}
