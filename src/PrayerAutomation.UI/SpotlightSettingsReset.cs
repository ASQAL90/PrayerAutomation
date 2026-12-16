using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace PrayerAutomation.UI;

/// <summary>
/// Hash-verified, rollback-capable reset of the Content Delivery Manager settings
/// generation. Kept separate from process and registry work so the file rules can be
/// smoke-tested without Windows.
/// </summary>
internal static class SpotlightSettingsReset
{
    internal static readonly string[] AllowedFiles =
        ["settings.dat", "settings.dat.LOG1", "settings.dat.LOG2", "roaming.lock"];

    /// <summary>Moves the known settings generation to a new backup folder and returns its path.</summary>
    /// <param name="settingsDirectory">Content Delivery Manager <c>Settings</c> folder.</param>
    /// <param name="backupRoot">Folder that receives one timestamped backup folder.</param>
    /// <param name="guard">Re-checked before each move; must return true to continue.</param>
    /// <param name="trace">Optional trace sink.</param>
    /// <exception cref="InvalidOperationException">The folder is unknown, linked, or changed mid-way.</exception>
    internal static string Reset(string settingsDirectory, string backupRoot, Func<bool> guard,
        Action<string, string>? trace = null)
    {
        string source = Path.GetFullPath(settingsDirectory);
        string root = Path.GetFullPath(backupRoot);
        RejectReparseChain(source);
        if (!Directory.Exists(source))
            throw new InvalidOperationException("Folder pengaturan lokal Spotlight tidak ditemukan.");
        RejectReparseChain(root);
        Directory.CreateDirectory(root);
        RejectReparseChain(root);

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in Directory.EnumerateFileSystemEntries(source, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(entry);
            if (!AllowedFiles.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Isi folder pengaturan Spotlight berbeda dari yang dikenal. Tidak ada berkas dipindahkan.");
            if (!File.Exists(entry) || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "Ditemukan link atau berkas tidak biasa. Tidak ada berkas dipindahkan.");
            entries[name] = entry;
        }
        if (!entries.ContainsKey("settings.dat"))
            throw new InvalidOperationException("settings.dat tidak ditemukan; reset dibatalkan.");

        string destination = Path.Combine(root,
            "Spotlight-local-reset-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(destination);
        RejectReparseChain(destination);
        string? sourceRoot = Path.GetPathRoot(source);
        string? destinationRoot = Path.GetPathRoot(destination);
        if (!string.Equals(sourceRoot, destinationRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Folder cadangan tidak berada di volume yang sama; reset dibatalkan.");

        var hashes = entries.ToDictionary(pair => pair.Key, pair => ComputeSha256(pair.Value),
            StringComparer.OrdinalIgnoreCase);
        File.WriteAllText(Path.Combine(destination, "manifest.json"),
            JsonSerializer.Serialize(new { source, sha256 = hashes }, new JsonSerializerOptions { WriteIndented = true }));

        var moved = new List<string>();
        try
        {
            foreach (string name in AllowedFiles.Reverse())
            {
                if (!entries.TryGetValue(name, out string? entry)) continue;
                if (!guard()) throw new InvalidOperationException("Mode berubah selama reset; berkas dikembalikan.");
                if (!File.Exists(entry) || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0 ||
                    ComputeSha256(entry) != hashes[name])
                    throw new InvalidOperationException("Berkas berubah selama proses: " + name);
                File.Move(entry, Path.Combine(destination, name));
                moved.Add(name);
            }
            if (!guard()) throw new InvalidOperationException("Mode berubah selama reset; berkas dikembalikan.");
            foreach (string name in moved)
            {
                if (ComputeSha256(Path.Combine(destination, name)) != hashes[name] || File.Exists(entries[name]))
                    throw new InvalidOperationException("Verifikasi cadangan/reset tidak cocok.");
            }
            trace?.Invoke("spotlight-settings-reset", "result=ok files=" + moved.Count + " visual=unverified");
            return destination;
        }
        catch
        {
            var pending = new List<string>();
            foreach (string name in moved.AsEnumerable().Reverse())
            {
                try
                {
                    // Never overwrite a file that Windows recreated while the reset ran.
                    if (!File.Exists(entries[name]))
                        File.Move(Path.Combine(destination, name), entries[name]);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    pending.Add(name);
                }
            }
            if (pending.Count > 0)
            {
                trace?.Invoke("spotlight-settings-reset", "rollback=partial pending=" + string.Join(",", pending));
                throw new InvalidOperationException(
                    "Sebagian berkas belum bisa dikembalikan; berkas asli tetap ada di cadangan: " +
                    string.Join(", ", pending));
            }
            trace?.Invoke("spotlight-settings-reset", "rollback=complete");
            throw;
        }
    }

    private static void RejectReparseChain(string path)
    {
        string full = Path.GetFullPath(path);
        for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            if (!Directory.Exists(current) && !File.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Folder atau berkas pengaturan berupa link; reset dibatalkan.");
        }
    }

    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
