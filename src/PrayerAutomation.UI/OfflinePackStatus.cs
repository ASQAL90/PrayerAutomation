// User-facing status text for the optional offline accuracy pack.
namespace PrayerAutomation.UI;

/// <summary>Indonesian status messages for a verified, partial, or damaged offline pack cache.</summary>
internal static class OfflinePackStatus
{
    /// <summary>Shown when a partially written or damaged cache exists but cannot be used.</summary>
    internal const string IncompleteCache =
        "Data tambahan tidak lengkap atau rusak. Aplikasi memakai data bawaan. " +
        "Unduh ulang data tambahan untuk menggunakannya tanpa internet.";

    /// <summary>Returns the status for a complete pack, naming the dataset version only.</summary>
    /// <param name="datasetVersion">Installed dataset version (2 or 3).</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string Installed(int datasetVersion) => datasetVersion > 0
        ? $"Data tambahan v{datasetVersion} terpasang. Data lokasi, batas wilayah, dan zona waktu bisa dipakai tanpa internet."
        : "Data tambahan terpasang. Data lokasi, batas wilayah, dan zona waktu bisa dipakai tanpa internet.";

    /// <summary>Returns the status for a location-only cache without the polygon archive.</summary>
    /// <param name="datasetVersion">Installed dataset version (2 or 3).</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string LocationOnly(int datasetVersion) => datasetVersion > 0
        ? $"Paket lokasi global v{datasetVersion} belum memuat batas wilayah. Pencarian kota masih memakai data bawaan."
        : "Paket lokasi global belum memuat batas wilayah. Pencarian kota masih memakai data bawaan.";
}
