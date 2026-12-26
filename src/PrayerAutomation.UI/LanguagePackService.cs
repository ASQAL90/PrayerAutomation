using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrayerAutomation.UI;

internal sealed record LanguagePackCatalogEntry(
    string Code,
    string NativeName,
    string EnglishName,
    string Culture,
    string Version,
    string? MinAppVersion,
    string Translator,
    string File,
    long Size,
    string Sha256);

internal sealed record LanguagePackCatalog(bool Ok, IReadOnlyList<LanguagePackCatalogEntry> Packs, string? Error);

internal sealed record LanguagePackInstallResult(bool Ok, string Message);

internal sealed record LanguagePackInfo(
    string Code,
    string NativeName,
    string EnglishName,
    string Culture,
    string Version,
    string Translator,
    string DirectoryPath);

/// <summary>
/// Downloads, verifies, validates, installs, and removes data-only language packs.
/// A pack is a zip containing pack.json, strings.json, flag.png, and optional
/// dzikir-doa.json plus installer.json metadata; executable files and
/// unexpected archive entries are rejected.
/// </summary>
internal static class LanguagePackService
{
    internal const string DefaultCatalogUrl = "https://asqal90.github.io/PrayerAutomation/language-packs/index.json";
    internal const long MaxDownloadBytes = 4 * 1024 * 1024;
    internal const long MaxJsonBytes = 2 * 1024 * 1024;
    internal const long MaxFlagBytes = 512 * 1024;
    private static readonly string[] AllowedFiles = ["pack.json", "strings.json", "dzikir-doa.json", "installer.json", "flag.png"];
    private static readonly Regex CodePattern = new("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SafeFilePattern = new("^[A-Za-z0-9][A-Za-z0-9._-]*\\.zip$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Pattern = new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static bool IsValidCode(string? code) => !string.IsNullOrWhiteSpace(code) && CodePattern.IsMatch(code.Trim());

    /// <summary>Fetches and parses the online language pack catalog.</summary>
    internal static async Task<LanguagePackCatalog> LoadCatalogAsync(HttpClient http, Uri indexUri, CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(indexUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new LanguagePackCatalog(false, [], $"Katalog paket bahasa tidak dapat diunduh (HTTP {(int)response.StatusCode}).");
            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            byte[] bytes = await ReadLimitedAsync(stream, MaxJsonBytes, cancellationToken);
            using JsonDocument doc = JsonDocument.Parse(bytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schema", out JsonElement schema) || schema.GetInt32() != 1)
                return new LanguagePackCatalog(false, [], "Format katalog paket bahasa tidak dikenali.");
            if (!root.TryGetProperty("packs", out JsonElement packsElement) || packsElement.ValueKind != JsonValueKind.Array)
                return new LanguagePackCatalog(false, [], "Katalog paket bahasa tidak memiliki daftar paket.");
            var packs = new List<LanguagePackCatalogEntry>();
            foreach (JsonElement item in packsElement.EnumerateArray())
            {
                LanguagePackCatalogEntry? entry = ParseCatalogEntry(item);
                if (entry is not null) packs.Add(entry);
            }
            return new LanguagePackCatalog(true, packs, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException)
        {
            return new LanguagePackCatalog(false, [], "Katalog paket bahasa tidak dapat diunduh: " + ex.Message);
        }
    }

    private static LanguagePackCatalogEntry? ParseCatalogEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        string? code = ReadString(item, "code");
        string? native = ReadString(item, "native_name");
        string? english = ReadString(item, "english_name");
        string? culture = ReadString(item, "culture");
        string? version = ReadString(item, "version");
        string? translator = ReadString(item, "translator");
        string? file = ReadString(item, "file");
        string? sha = ReadString(item, "sha256");
        string? minApp = ReadString(item, "min_app_version");
        long size = item.TryGetProperty("size", out JsonElement sizeElement) && sizeElement.TryGetInt64(out long parsedSize) ? parsedSize : 0;
        if (!IsValidCode(code) || string.IsNullOrWhiteSpace(native) || string.IsNullOrWhiteSpace(version) ||
            string.IsNullOrWhiteSpace(file) || !SafeFilePattern.IsMatch(file) || string.IsNullOrWhiteSpace(sha) ||
            !Sha256Pattern.IsMatch(sha) || size < 0 || size > MaxDownloadBytes)
            return null;
        return new LanguagePackCatalogEntry(code!.Trim(), native!, string.IsNullOrWhiteSpace(english) ? native! : english!,
            string.IsNullOrWhiteSpace(culture) ? "en-US" : culture!, version!, string.IsNullOrWhiteSpace(minApp) ? null : minApp,
            string.IsNullOrWhiteSpace(translator) ? "Unknown" : translator!, file, size, sha.ToLowerInvariant());
    }

    /// <summary>Downloads, verifies, validates, and installs one catalog pack.</summary>
    internal static async Task<LanguagePackInstallResult> InstallAsync(HttpClient http, Uri baseUri,
        LanguagePackCatalogEntry entry, string languagesDirectory, string appVersion, CancellationToken cancellationToken = default)
    {
        string? tempDirectory = null;
        try
        {
            if (!IsValidCode(entry.Code)) return new LanguagePackInstallResult(false, "Kode bahasa pada katalog tidak valid.");
            if (!string.IsNullOrWhiteSpace(entry.MinAppVersion) && CompareVersions(appVersion, entry.MinAppVersion!) < 0)
                return new LanguagePackInstallResult(false, $"Paket ini membutuhkan Ayo Jama'ah {entry.MinAppVersion} atau lebih baru.");
            if (!SafeFilePattern.IsMatch(entry.File) || !Sha256Pattern.IsMatch(entry.Sha256))
                return new LanguagePackInstallResult(false, "Entri katalog paket bahasa tidak valid.");
            Uri downloadUri = new(baseUri, entry.File);
            if (!string.Equals(downloadUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !(downloadUri.Scheme == Uri.UriSchemeHttp && downloadUri.IsLoopback))
                return new LanguagePackInstallResult(false, "Alamat unduhan paket bahasa harus memakai HTTPS.");
            using HttpResponseMessage response = await http.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new LanguagePackInstallResult(false, $"Paket bahasa gagal diunduh (HTTP {(int)response.StatusCode}).");
            await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            byte[] zipBytes = await ReadLimitedAsync(stream, MaxDownloadBytes, cancellationToken);
            if (entry.Size > 0 && zipBytes.LongLength != entry.Size)
                return new LanguagePackInstallResult(false, "Ukuran paket bahasa tidak sesuai dengan katalog.");
            string actualSha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            if (!string.Equals(actualSha, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                return new LanguagePackInstallResult(false, "Checksum SHA-256 paket bahasa tidak cocok.");

            Directory.CreateDirectory(languagesDirectory);
            tempDirectory = Path.Combine(languagesDirectory, ".tmp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);
            ExtractSafe(zipBytes, tempDirectory);
            IReadOnlyList<string> errors = ValidatePackDirectory(tempDirectory, entry.Code);
            if (errors.Count > 0)
                return new LanguagePackInstallResult(false, "Paket bahasa tidak valid: " + string.Join("; ", errors.Take(3)));

            string finalDirectory = Path.Combine(languagesDirectory, entry.Code);
            string? backupDirectory = null;
            if (Directory.Exists(finalDirectory))
            {
                backupDirectory = Path.Combine(languagesDirectory, ".bak-" + Guid.NewGuid().ToString("N"));
                Directory.Move(finalDirectory, backupDirectory);
            }
            try
            {
                Directory.Move(tempDirectory, finalDirectory);
                tempDirectory = null;
                if (backupDirectory is not null) TryDeleteDirectory(backupDirectory);
            }
            catch
            {
                if (backupDirectory is not null && Directory.Exists(backupDirectory) && !Directory.Exists(finalDirectory))
                    Directory.Move(backupDirectory, finalDirectory);
                throw;
            }
            return new LanguagePackInstallResult(true, $"Paket bahasa {entry.NativeName} berhasil dipasang.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            return new LanguagePackInstallResult(false, "Paket bahasa gagal dipasang: " + ex.Message);
        }
        finally
        {
            if (tempDirectory is not null) TryDeleteDirectory(tempDirectory);
        }
    }

    private static void ExtractSafe(byte[] zipBytes, string targetDirectory)
    {
        using var memory = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read, leaveOpen: false);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string rootPath = Path.GetFullPath(targetDirectory);
        foreach (ZipArchiveEntry archiveEntry in archive.Entries)
        {
            string name = archiveEntry.FullName.Replace('\\', '/');
            if (name.Length == 0 || name.Contains("..", StringComparison.Ordinal) || name.StartsWith('/') ||
                Path.IsPathRooted(name) || !string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal))
                throw new InvalidDataException("Arsip berisi nama berkas yang tidak aman: " + name);
            if (!AllowedFiles.Contains(name, StringComparer.Ordinal))
                throw new InvalidDataException("Arsip berisi berkas yang tidak diizinkan: " + name);
            if (!seen.Add(name)) throw new InvalidDataException("Arsip berisi berkas ganda: " + name);
            long limit = name switch
            {
                "flag.png" => MaxFlagBytes,
                _ => MaxJsonBytes
            };
            if (archiveEntry.Length < 0 || archiveEntry.Length > limit || archiveEntry.CompressedLength > limit * 2)
                throw new InvalidDataException("Ukuran berkas di arsip melebihi batas: " + name);
            string destination = Path.GetFullPath(Path.Combine(rootPath, name));
            if (!destination.StartsWith(rootPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("Arsip berisi jalur di luar folder paket bahasa: " + name);
            using Stream input = archiveEntry.Open();
            using FileStream output = File.Create(destination);
            CopyLimited(input, output, limit);
        }
        foreach (string required in new[] { "pack.json", "strings.json", "flag.png" })
            if (!seen.Contains(required)) throw new InvalidDataException("Paket tidak memiliki berkas wajib: " + required);
    }

    /// <summary>Validates an unpacked pack directory and returns human-readable problems (empty means valid).</summary>
    internal static IReadOnlyList<string> ValidatePackDirectory(string directory, string? expectedCode = null)
    {
        var errors = new List<string>();
        if (!Directory.Exists(directory))
        {
            errors.Add("Folder paket tidak ditemukan.");
            return errors;
        }
        string[] files = Directory.GetFiles(directory).Select(Path.GetFileName).OfType<string>().ToArray();
        foreach (string file in files)
            if (!string.Equals(file, "README.md", StringComparison.OrdinalIgnoreCase) &&
                !AllowedFiles.Contains(file, StringComparer.Ordinal)) errors.Add("Berkas tidak diizinkan: " + file);
        foreach (string required in new[] { "pack.json", "strings.json", "flag.png" })
            if (!File.Exists(Path.Combine(directory, required))) errors.Add("Berkas wajib tidak ada: " + required);
        if (errors.Count > 0) return errors;

        try
        {
            if (new FileInfo(Path.Combine(directory, "pack.json")).Length > MaxJsonBytes) errors.Add("pack.json terlalu besar.");
            if (new FileInfo(Path.Combine(directory, "strings.json")).Length > MaxJsonBytes) errors.Add("strings.json terlalu besar.");
            string installerPath = Path.Combine(directory, "installer.json");
            if (File.Exists(installerPath) && new FileInfo(installerPath).Length > MaxJsonBytes) errors.Add("installer.json terlalu besar.");
            if (new FileInfo(Path.Combine(directory, "flag.png")).Length > MaxFlagBytes) errors.Add("flag.png terlalu besar.");
        }
        catch (IOException) { errors.Add("Berkas paket tidak dapat dibaca."); return errors; }

        try
        {
            using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "pack.json")));
            JsonElement root = meta.RootElement;
            if (root.ValueKind != JsonValueKind.Object) errors.Add("pack.json tidak valid.");
            else
            {
                if (!root.TryGetProperty("schema", out JsonElement schema) || !schema.TryGetInt32(out int schemaValue) || schemaValue != 1)
                    errors.Add("Schema pack.json harus 1.");
                string? code = ReadString(root, "code");
                if (!IsValidCode(code)) errors.Add("Kode bahasa pada pack.json tidak valid.");
                else if (expectedCode is not null && !string.Equals(code!.Trim(), expectedCode, StringComparison.OrdinalIgnoreCase))
                    errors.Add("Kode bahasa pack.json tidak cocok dengan katalog.");
                if (string.IsNullOrWhiteSpace(ReadString(root, "native_name"))) errors.Add("pack.json tidak memiliki native_name.");
                if (string.IsNullOrWhiteSpace(ReadString(root, "version"))) errors.Add("pack.json tidak memiliki version.");
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            errors.Add("pack.json tidak dapat dibaca: " + ex.Message);
        }

        try
        {
            using JsonDocument stringsDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "strings.json")));
            JsonElement root = stringsDoc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("strings", out JsonElement wrapped) && wrapped.ValueKind == JsonValueKind.Object)
                root = wrapped;
            if (root.ValueKind != JsonValueKind.Object) errors.Add("strings.json harus berupa objek pasangan teks.");
            else
            {
                int count = 0;
                foreach (JsonProperty property in root.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.Value.GetString()))
                        errors.Add("Terjemahan kosong atau bukan teks untuk: " + property.Name);
                    count++;
                }
                if (count == 0) errors.Add("strings.json tidak berisi terjemahan.");
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            errors.Add("strings.json tidak dapat dibaca: " + ex.Message);
        }

        string dzikirPath = Path.Combine(directory, "dzikir-doa.json");
        if (File.Exists(dzikirPath))
        {
            try
            {
                if (new FileInfo(dzikirPath).Length > MaxJsonBytes) errors.Add("dzikir-doa.json terlalu besar.");
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(dzikirPath));
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("entries", out JsonElement entries) || entries.ValueKind != JsonValueKind.Object)
                    errors.Add("dzikir-doa.json harus memiliki objek entries.");
                else
                {
                    foreach (JsonProperty property in entries.EnumerateObject())
                    {
                        if (property.Value.ValueKind != JsonValueKind.Object ||
                            property.Value.TryGetProperty("meaning", out JsonElement meaning) &&
                            (meaning.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(meaning.GetString())))
                            errors.Add("Arti doa/dzikir tidak valid untuk: " + property.Name);
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                errors.Add("dzikir-doa.json tidak dapat dibaca: " + ex.Message);
            }
        }

        try
        {
            byte[] flag = File.ReadAllBytes(Path.Combine(directory, "flag.png"));
            byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            if (flag.Length < 24 || !flag.AsSpan(0, 8).SequenceEqual(signature)) errors.Add("flag.png bukan berkas PNG yang valid.");
            else
            {
                int width = (flag[16] << 24) | (flag[17] << 16) | (flag[18] << 8) | flag[19];
                int height = (flag[20] << 24) | (flag[21] << 16) | (flag[22] << 8) | flag[23];
                if (width <= 0 || height <= 0 || width > 512 || height > 512) errors.Add("Ukuran flag.png harus antara 1 dan 512 piksel.");
                if (width != height) errors.Add("flag.png harus berbentuk persegi.");
            }
        }
        catch (IOException) { errors.Add("flag.png tidak dapat dibaca."); }
        return errors;
    }

    /// <summary>Reads installed packs from the languages directory, skipping invalid folders.</summary>
    internal static IReadOnlyList<LanguagePackInfo> ReadInstalledPacks(string languagesDirectory)
    {
        var result = new List<LanguagePackInfo>();
        if (!Directory.Exists(languagesDirectory)) return result;
        foreach (string directory in Directory.GetDirectories(languagesDirectory))
        {
            string name = Path.GetFileName(directory);
            if (name.StartsWith('.')) continue;
            if (!IsValidCode(name)) continue;
            if (ValidatePackDirectory(directory, name).Count > 0) continue;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "pack.json")));
                JsonElement root = doc.RootElement;
                string code = ReadString(root, "code") ?? name;
                string native = ReadString(root, "native_name") ?? code;
                string english = ReadString(root, "english_name") ?? native;
                string culture = ReadString(root, "culture") ?? "en-US";
                string version = ReadString(root, "version") ?? "1.0.0";
                string translator = ReadString(root, "translator") ?? "Unknown";
                result.Add(new LanguagePackInfo(code, native, english, culture, version, translator, directory));
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return result;
    }

    /// <summary>Deletes one installed pack folder; codes are validated so paths cannot escape.</summary>
    internal static bool RemoveInstalledPack(string languagesDirectory, string code)
    {
        if (!IsValidCode(code)) return false;
        string root = Path.GetFullPath(languagesDirectory);
        string target = Path.GetFullPath(Path.Combine(root, code.Trim()));
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        if (!Directory.Exists(target)) return false;
        try { Directory.Delete(target, recursive: true); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static int CompareVersions(string left, string right)
    {
        int[] a = ParseVersion(left);
        int[] b = ParseVersion(right);
        for (int i = 0; i < 3; i++)
            if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return 0;
    }

    private static int[] ParseVersion(string version)
    {
        string[] parts = version.Split('-', '+')[0].Split('.');
        var result = new int[3];
        for (int i = 0; i < 3 && i < parts.Length; i++)
            int.TryParse(parts[i], out result[i]);
        return result;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, long limit, CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        byte[] buffer = new byte[64 * 1024];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            if (memory.Length + read > limit) throw new InvalidDataException("Ukuran data melebihi batas.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private static void CopyLimited(Stream input, Stream output, long limit)
    {
        byte[] buffer = new byte[32 * 1024];
        long total = 0;
        while (true)
        {
            int read = input.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            total += read;
            if (total > limit) throw new InvalidDataException("Ukuran berkas melebihi batas.");
            output.Write(buffer, 0, read);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
