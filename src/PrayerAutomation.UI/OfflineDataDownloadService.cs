// Optional, consent-gated download of the complete offline location dataset.
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrayerAutomation.UI;

/// <summary>One file in the optional offline data pack manifest.</summary>
internal sealed class OfflineDataFile
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = string.Empty;
}

/// <summary>Manifest describing the complete optional offline data pack.</summary>
internal sealed class OfflineDataManifest
{
    [JsonPropertyName("schema")] public int Schema { get; set; }
    [JsonPropertyName("dataset_version")] public int DatasetVersion { get; set; }
    [JsonPropertyName("snapshot")] public string Snapshot { get; set; } = string.Empty;
    [JsonPropertyName("files")] public List<OfflineDataFile> Files { get; set; } = [];
}

/// <summary>Metadata written with a verified offline data pack so status survives a restart.</summary>
internal sealed class OfflineDataInstallMetadata
{
    [JsonPropertyName("schema")] public int Schema { get; set; }
    [JsonPropertyName("dataset_version")] public int DatasetVersion { get; set; }
    [JsonPropertyName("snapshot")] public string Snapshot { get; set; } = string.Empty;
}

/// <summary>Progress event for an offline data download.</summary>
/// <param name="FileName">File currently being processed.</param>
/// <param name="BytesDownloaded">Bytes downloaded so far.</param>
/// <param name="TotalBytes">Total bytes in the pack, or 0 while reading the manifest.</param>
/// <param name="Phase">Human-readable phase in Indonesian.</param>
internal sealed record OfflineDownloadProgress(
    string FileName,
    long BytesDownloaded,
    long TotalBytes,
    string Phase);

/// <summary>Result of installing the optional offline data pack.</summary>
/// <param name="Installed">True when a verified pack is available.</param>
/// <param name="Directory">Cache directory containing the verified files.</param>
/// <param name="Message">Short Indonesian status message.</param>
internal sealed record OfflineDataInstallResult(bool Installed, string Directory, string Message);

/// <summary>Downloads and verifies the optional complete offline dataset.</summary>
internal sealed class OfflineDataDownloadService
{
    private const int ExpectedSchema = 1;
    private const string InstalledMetadataFileName = "installed.json";
    private readonly HttpClient _httpClient;

    internal OfflineDataDownloadService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>Public raw URL of the data-pack manifest in this repository.</summary>
    internal const string ManifestUrl =
        "https://github.com/ASQAL90/PrayerAutomation/releases/download/data-v3/offline-data-manifest-v3.json";

    /// <summary>Permanent cache directory for the verified data pack.</summary>
    internal static string CacheDirectory => GeoTimeZoneDataService.DataDirectory;

    /// <summary>Version-neutral directory that receives a new download.</summary>
    private static string InstallDirectory => GeoTimeZoneDataService.InstallDirectory;

    /// <summary>Loads an already verified cache without network access.</summary>
    /// <returns>True when the cache exists and is usable.</returns>
    internal bool TryLoadCached() => TryLoadCached(out _, out _);

    /// <summary>Loads an already verified cache and reports its installed snapshot.</summary>
    /// <param name="snapshot">Snapshot date from the installed metadata, or an empty string for a legacy cache.</param>
    /// <returns>True when the cache exists and is usable.</returns>
    internal bool TryLoadCached(out string snapshot) => TryLoadCached(out snapshot, out _);

    /// <summary>Loads a cache and reports whether its polygon archive is active.</summary>
    /// <param name="snapshot">Installed snapshot date, or empty for a legacy cache.</param>
    /// <param name="hasPolygon">True when the optional polygon archive is initialized.</param>
    /// <returns>True when the location cache exists and is usable.</returns>
    internal bool TryLoadCached(out string snapshot, out bool hasPolygon)
    {
        snapshot = string.Empty;
        hasPolygon = false;
        MigrateLegacyV3Cache();
        if (!IsCacheComplete(CacheDirectory)) return false;
        try
        {
            OfflineReverseGeocoder.UseDownloaded(OfflineReverseGeocoder.LoadFromDirectory(CacheDirectory));
            int datasetVersion = ReadInstalledDatasetVersion(CacheDirectory);
            string polygonPath = Path.Combine(CacheDirectory, GeoTimeZoneDataService.DataFileName);
            if (datasetVersion == 3 && !File.Exists(polygonPath))
            {
                OfflineReverseGeocoder.ClearDownloaded();
                snapshot = string.Empty;
                return false;
            }
            if (File.Exists(polygonPath) && !GeoTimeZoneDataService.TryInitializeFromDirectory(CacheDirectory) &&
                datasetVersion == 3)
            {
                OfflineReverseGeocoder.ClearDownloaded();
                snapshot = string.Empty;
                return false;
            }
            hasPolygon = File.Exists(polygonPath) && GeoTimeZoneDataService.IsInitialized;
            snapshot = ReadInstalledSnapshot(CacheDirectory);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or JsonException)
        {
            OfflineReverseGeocoder.ClearDownloaded();
            snapshot = string.Empty;
            return false;
        }
    }

    /// <summary>Returns a user-facing status for a complete pack, including the snapshot date.</summary>
    /// <param name="snapshot">Installed snapshot date in yyyy-MM-dd form.</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string InstalledStatus(string snapshot) => string.IsNullOrWhiteSpace(snapshot)
        ? "Paket akurasi lengkap terpasang: lokasi, batas wilayah, dan zona waktu. Siap dipakai tanpa internet."
        : $"Paket akurasi lengkap ({AppDateTimeFormat.Date(snapshot)}) terpasang: lokasi, batas wilayah, dan zona waktu. Siap dipakai tanpa internet.";

    /// <summary>Returns a status for a location-only cache without the polygon archive.</summary>
    /// <param name="snapshot">Installed snapshot date in yyyy-MM-dd form.</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string InstalledLocationOnlyStatus(string snapshot) => string.IsNullOrWhiteSpace(snapshot)
        ? "Data lokasi global terpasang. Poligon opsional belum terpasang; kota tetap memakai data bawaan."
        : $"Data lokasi global ({AppDateTimeFormat.Date(snapshot)}) terpasang. Poligon opsional belum terpasang; kota tetap memakai data bawaan.";

    /// <summary>Reads the snapshot date from verified-cache metadata.</summary>
    private static string ReadInstalledSnapshot(string directory)
    {
        string path = Path.Combine(directory, InstalledMetadataFileName);
        if (!File.Exists(path)) return string.Empty;
        OfflineDataInstallMetadata? metadata;
        try
        {
            metadata = JsonSerializer.Deserialize<OfflineDataInstallMetadata>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return string.Empty;
        }
        return metadata is not null && metadata.Schema == ExpectedSchema &&
               metadata.DatasetVersion is 2 or 3 &&
               !string.IsNullOrWhiteSpace(metadata.Snapshot)
            ? metadata.Snapshot
            : string.Empty;
    }

    /// <summary>Returns the installed dataset version, or zero for a legacy/unknown cache.</summary>
    internal int GetInstalledDatasetVersion() => ReadInstalledDatasetVersion(CacheDirectory);

    /// <summary>Checks whether the GitHub manifest offers a newer pack than the installed one.</summary>
    /// <param name="installedSnapshot">Installed snapshot date, or empty for no cache.</param>
    /// <param name="installedVersion">Installed dataset version, or zero for no cache.</param>
    /// <param name="hasPolygon">Whether the installed pack already includes polygon data.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when a download should be offered.</returns>
    internal async Task<bool> IsUpdateAvailableAsync(
        string installedSnapshot, int installedVersion, bool hasPolygon, CancellationToken cancellationToken)
    {
        if (installedVersion == 0 || !hasPolygon) return true;
        byte[] manifestBytes = await _httpClient.GetByteArrayAsync(ManifestUrl, cancellationToken).ConfigureAwait(false);
        OfflineDataManifest? manifest = ParseManifest(manifestBytes);
        if (manifest is null) return false;
        if (manifest.DatasetVersion > installedVersion) return true;
        return string.Compare(manifest.Snapshot, installedSnapshot, StringComparison.Ordinal) > 0;
    }

    /// <summary>Reads the installed dataset version, or zero for a legacy/unknown cache.</summary>
    private static int ReadInstalledDatasetVersion(string directory)
    {
        string path = Path.Combine(directory, InstalledMetadataFileName);
        if (!File.Exists(path)) return 0;
        try
        {
            OfflineDataInstallMetadata? metadata = JsonSerializer.Deserialize<OfflineDataInstallMetadata>(File.ReadAllText(path));
            return metadata is not null && metadata.Schema == ExpectedSchema && metadata.DatasetVersion is 2 or 3
                ? metadata.DatasetVersion
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>Moves a v3 pack written by an earlier 2.9 build out of the legacy v2 folder.</summary>
    private static void MigrateLegacyV3Cache()
    {
        if (GeoTimeZoneDataService.IsUsingTestDirectory) return;
        if (Directory.Exists(InstallDirectory)) return;
        string legacy = GeoTimeZoneDataService.DataDirectory;
        if (string.Equals(legacy, InstallDirectory, StringComparison.OrdinalIgnoreCase)) return;
        if (!Directory.Exists(legacy) || ReadInstalledDatasetVersion(legacy) != 3) return;
        try
        {
            Directory.Move(legacy, InstallDirectory);
        }
        catch (IOException)
        {
            // Keep using the legacy folder; the version check still reads its metadata.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep using the legacy folder; the version check still reads its metadata.
        }
    }

    /// <summary>Writes verified-cache metadata into the staging directory before activation.</summary>
    private static void WriteInstalledMetadata(string directory, OfflineDataManifest manifest)
    {
        var metadata = new OfflineDataInstallMetadata
        {
            Schema = ExpectedSchema,
            DatasetVersion = manifest.DatasetVersion,
            Snapshot = manifest.Snapshot
        };
        string path = Path.Combine(directory, InstalledMetadataFileName);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Downloads, verifies, and activates the optional data pack.</summary>
    /// <param name="progress">Progress reporter for the UI.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The install result.</returns>
    internal async Task<OfflineDataInstallResult> DownloadAsync(
        IProgress<OfflineDownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        progress.Report(new OfflineDownloadProgress(string.Empty, 0, 0, "Membaca manifest data…"));
        string staging = InstallDirectory + ".stage";
        string partial = InstallDirectory + ".partial";
        try
        {
            byte[] manifestBytes = await _httpClient.GetByteArrayAsync(ManifestUrl, cancellationToken).ConfigureAwait(false);
            OfflineDataManifest? manifest = ParseManifest(manifestBytes);
            if (manifest is null)
                return new OfflineDataInstallResult(false, string.Empty, "Manifest data tidak dapat dibaca atau tidak valid.");

            long totalBytes = manifest.Files.Sum(file => Math.Max(0, file.Size));
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(partial);

            long downloaded = 0;
            foreach (OfflineDataFile file in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? destination = SafeCombine(staging, file.Name);
                if (destination is null)
                {
                    CleanupDirectory(staging);
                    CleanupDirectory(partial);
                    return new OfflineDataInstallResult(false, string.Empty, "Manifest memuat nama berkas yang tidak aman.");
                }

                progress.Report(new OfflineDownloadProgress(file.Name, downloaded, totalBytes,
                    $"Mengunduh {file.Name}…"));
                string temporary = Path.Combine(partial, Path.GetFileName(file.Name));
                string hash = await DownloadFileAsync(file, temporary, progress, downloaded, totalBytes,
                        manifest.DatasetVersion, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    CleanupDirectory(staging);
                    CleanupDirectory(partial);
                    return new OfflineDataInstallResult(false, string.Empty,
                        $"Integritas {file.Name} gagal diverifikasi. Data lama tetap dipakai.");
                }

                File.Move(temporary, destination, overwrite: true);
                downloaded += Math.Max(0, file.Size);
            }

            if (manifest.DatasetVersion == 3 && !GeoTimeZoneDataService.TryInitializeFromDirectory(staging))
            {
                CleanupDirectory(staging);
                CleanupDirectory(partial);
                return new OfflineDataInstallResult(false, string.Empty,
                    "Arsip poligon GeoTimeZone tidak dapat divalidasi. Data lama tetap dipakai.");
            }

            WriteInstalledMetadata(staging, manifest);
            ActivateStaging(staging);
            CleanupDirectory(partial);
            OfflineReverseGeocoder.UseDownloaded(OfflineReverseGeocoder.LoadFromDirectory(InstallDirectory));
            return new OfflineDataInstallResult(true, InstallDirectory, InstalledStatus(manifest.Snapshot));
        }
        catch (OperationCanceledException)
        {
            CleanupDirectory(staging);
            CleanupDirectory(partial);
            if (cancellationToken.IsCancellationRequested) throw;
            return new OfflineDataInstallResult(false, string.Empty,
                "Unduhan melebihi batas waktu. Aplikasi tetap memakai data bawaan.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
            or InvalidDataException or NotSupportedException or JsonException)
        {
            CleanupDirectory(staging);
            CleanupDirectory(partial);
            return new OfflineDataInstallResult(false, string.Empty,
                $"Unduhan gagal: {ex.Message}. Aplikasi tetap memakai data bawaan.");
        }
        catch (Exception ex)
        {
            CleanupDirectory(staging);
            CleanupDirectory(partial);
            return new OfflineDataInstallResult(false, string.Empty,
                $"Unduhan gagal: {ex.Message}. Aplikasi tetap memakai data bawaan.");
        }
    }

    /// <summary>Parses and validates a downloaded manifest.</summary>
    private static OfflineDataManifest? ParseManifest(byte[] bytes)
    {
        try
        {
            OfflineDataManifest? manifest = JsonSerializer.Deserialize<OfflineDataManifest>(bytes);
            if (manifest is null || manifest.Schema != ExpectedSchema ||
                manifest.DatasetVersion is not (2 or 3) || manifest.Files.Count == 0)
                return null;
            if (manifest.Files.Any(file => SafeRelativeName(file.Name) is null ||
                    file.Size <= 0 || !UpdateManifest.IsSha256(file.Sha256)))
                return null;
            if (manifest.DatasetVersion == 3 && !manifest.Files.Any(file =>
                    file.Name == GeoTimeZoneDataService.DataFileName))
                return null;
            return manifest;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Streams one file to disk while computing its SHA-256.</summary>
    private async Task<string> DownloadFileAsync(
        OfflineDataFile file,
        string temporary,
        IProgress<OfflineDownloadProgress> progress,
        long completedBytes,
        long totalBytes,
        int datasetVersion,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _httpClient.GetAsync(
            OfflineDataUrl(file.Name, datasetVersion), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long fileBytes = 0;
        using var sha = SHA256.Create();
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            sha.TransformBlock(buffer, 0, read, null, 0);
            fileBytes += read;
            progress.Report(new OfflineDownloadProgress(file.Name, completedBytes + fileBytes, totalBytes,
                $"Mengunduh {file.Name}…"));
        }
        sha.TransformFinalBlock([], 0, 0);
        if (sha.Hash is null || fileBytes != file.Size)
            throw new InvalidDataException($"Ukuran {file.Name} tidak sesuai manifest.");
        return Convert.ToHexString(sha.Hash).ToLowerInvariant();
    }

    /// <summary>Builds the release URL for one data file.</summary>
    private static string OfflineDataUrl(string name, int datasetVersion) =>
        $"https://github.com/ASQAL90/PrayerAutomation/releases/download/data-v{datasetVersion}/{name}";

    /// <summary>Replaces the installed cache atomically when possible.</summary>
    private static void ActivateStaging(string staging)
    {
        string target = InstallDirectory;
        string backup = target + ".old";
        CleanupDirectory(backup);
        if (Directory.Exists(target))
        {
            try
            {
                Directory.Move(target, backup);
            }
            catch (IOException)
            {
                // The previous cache may be locked by another process; overwrite in place.
                CleanupDirectory(target);
            }
        }
        Directory.Move(staging, target);
        CleanupDirectory(backup);
        CleanupLegacyCache(target);
    }

    /// <summary>Removes a pre-2.9 cache once the neutral install directory is active.</summary>
    private static void CleanupLegacyCache(string activeDirectory)
    {
        if (GeoTimeZoneDataService.IsUsingTestDirectory) return;
        try
        {
            string root = Path.GetDirectoryName(activeDirectory) ?? string.Empty;
            string legacy = Path.Combine(root, "v2");
            if (!string.Equals(legacy, activeDirectory, StringComparison.OrdinalIgnoreCase))
                CleanupDirectory(legacy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Leaving the old directory is harmless; the neutral directory is preferred.
        }
    }

    private static bool IsCacheComplete(string directory)
    {
        // Location layers are required for every supported pack. The polygon archive
        // is checked separately because v2 packs do not contain it.
        return File.Exists(Path.Combine(directory, "global.tsv.gz")) &&
               File.Exists(Path.Combine(directory, "indonesia.tsv.gz")) &&
               File.Exists(Path.Combine(directory, "indonesia.boundary.bin"));
    }

    private static string? SafeRelativeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) ||
            name.Contains('\\') || name.Contains(':') || name.Contains("..", StringComparison.Ordinal))
            return null;
        return Path.GetFileName(name) == name ? name : null;
    }

    private static string? SafeCombine(string root, string name)
    {
        string? safe = SafeRelativeName(name);
        return safe is null ? null : Path.Combine(root, safe);
    }

    private static void CleanupDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
