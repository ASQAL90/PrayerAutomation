using System.IO;
using System.Security.Cryptography;
using GeoTimeZone;

namespace PrayerAutomation.UI;

/// <summary>Raised when border-accurate polygon data is not installed yet.</summary>
internal sealed class GeoTimeZoneDataUnavailableException : TimeZoneNotFoundException
{
    /// <summary>Creates the local, retryable unavailable-data error.</summary>
    public GeoTimeZoneDataUnavailableException()
        : base("Data poligon zona waktu belum tersedia. Zona dari dataset kota tetap dapat dipakai.")
    {
    }
}

/// <summary>Initializes the code-only GeoTimeZone library from the optional accuracy pack.</summary>
/// <remarks>
/// No code path may touch <see cref="TimeZoneLookup"/> before the verified archive is present:
/// the code-only assembly has no embedded fallback and a failed first lookup would start its
/// process-wide initialization. The lock and the initialized flag keep that from happening.
/// </remarks>
internal static class GeoTimeZoneDataService
{
    /// <summary>File name inside the optional accuracy pack.</summary>
    internal const string DataFileName = "GeoTimeZoneData.zip";
    private const long ExpectedDataSize = 26348089;
    private const string ExpectedDataSha256 = "ff2d8a18ecc872656ce853c1499e3cdcdeb671c02ca4f0b5997f3778bf77d88b";
    private static readonly object Sync = new();
    private static bool _initialized;
    private static string? _dataDirectoryOverride;

    /// <summary>Version-neutral directory used for new pack installs.</summary>
    internal static string InstallDirectory => _dataDirectoryOverride ?? Path.Combine(DataRootDirectory, "pack");

    /// <summary>Directory containing the active optional accuracy pack.</summary>
    /// <remarks>
    /// The neutral <c>pack</c> directory wins so a v3 download no longer appears to live in
    /// <c>v2</c>. Legacy installs keep working from their old directory until replaced.
    /// </remarks>
    internal static string DataDirectory => _dataDirectoryOverride ?? ResolveActiveDirectory();

    private static string DataRootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AyoJamaah", "offline-data");

    private static string ResolveActiveDirectory()
    {
        string current = Path.Combine(DataRootDirectory, "pack");
        if (Directory.Exists(current)) return current;
        string legacy = Path.Combine(DataRootDirectory, "v2");
        return Directory.Exists(legacy) ? legacy : current;
    }

    /// <summary>True after the verified polygon archive has been accepted by GeoTimeZone.</summary>
    internal static bool IsInitialized => _initialized;

    /// <summary>Checks the archive file size without hashing or loading the polygon data.</summary>
    /// <param name="directory">Directory that may contain the optional accuracy pack.</param>
    /// <returns>True when the expected archive file is present with the official size.</returns>
    internal static bool HasArchive(string directory)
    {
        try
        {
            var info = new FileInfo(Path.Combine(directory, DataFileName));
            return info.Exists && info.Length == ExpectedDataSize;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True when a smoke fixture redirected the data directory.</summary>
    internal static bool IsUsingTestDirectory => _dataDirectoryOverride is not null;

    /// <summary>Redirects the data directory for an isolated smoke fixture.</summary>
    /// <param name="directory">Fixture directory, or null to restore the production default.</param>
    internal static void SetDataDirectoryForTests(string? directory) => _dataDirectoryOverride = directory;

    /// <summary>Resolves coordinates through the verified optional polygon pack.</summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <returns>The border-accurate lookup result.</returns>
    /// <exception cref="GeoTimeZoneDataUnavailableException">The pack is not installed.</exception>
    internal static TimeZoneResult GetTimeZone(double latitude, double longitude)
    {
        EnsureInitialized();
        return TimeZoneLookup.GetTimeZone(latitude, longitude);
    }

    /// <summary>Initializes the pack after download or cache restore; invalid data fails closed.</summary>
    /// <param name="directory">Directory containing <see cref="DataFileName"/>.</param>
    /// <returns>True when the pack is initialized or was already active.</returns>
    internal static bool TryInitializeFromDirectory(string directory)
    {
        try
        {
            InitializeFromDirectory(directory);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            TimeZoneNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Initializes from the default pack directory before the first lookup.</summary>
    private static void EnsureInitialized()
    {
        if (_initialized) return;
        string path = Path.Combine(DataDirectory, DataFileName);
        if (!File.Exists(path)) throw new GeoTimeZoneDataUnavailableException();
        InitializeFromDirectory(DataDirectory);
    }

    /// <summary>Validates the exact official archive and initializes GeoTimeZone once.</summary>
    private static void InitializeFromDirectory(string directory)
    {
        if (_initialized) return;
        lock (Sync)
        {
            if (_initialized) return;
            string path = Path.Combine(directory, DataFileName);
            if (!File.Exists(path)) throw new GeoTimeZoneDataUnavailableException();
            var info = new FileInfo(path);
            if (info.Length != ExpectedDataSize)
                throw new GeoTimeZoneDataUnavailableException();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                if (!string.Equals(hash, ExpectedDataSha256, StringComparison.Ordinal))
                    throw new GeoTimeZoneDataUnavailableException();
            }
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    TimeZoneLookup.Initialize(stream);
                }
                catch (InvalidOperationException)
                {
                    // The same verified archive is already active process-wide. This is
                    // safe for test hosts that compile a second copy of this service.
                }
                catch (InvalidDataException)
                {
                    throw new GeoTimeZoneDataUnavailableException();
                }
            }
            _initialized = true;
        }
    }
}
