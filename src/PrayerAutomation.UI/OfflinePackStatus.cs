// User-facing status text for the optional offline accuracy pack.
namespace PrayerAutomation.UI;

/// <summary>Indonesian status messages for a verified, partial, or damaged offline pack cache.</summary>
internal static class OfflinePackStatus
{
    /// <summary>Shown when a partially written or damaged cache exists but cannot be used.</summary>
    internal const string IncompleteCache =
        "Cache paket akurasi tidak lengkap atau rusak; aplikasi memakai data bawaan. " +
        "Unduh ulang paket untuk memakai data offline.";

    /// <summary>Returns the status for a complete pack, naming the dataset version only.</summary>
    /// <param name="datasetVersion">Installed dataset version (2 or 3).</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string Installed(int datasetVersion) => datasetVersion > 0
        ? $"Paket akurasi lengkap v{datasetVersion} terpasang: lokasi, batas wilayah, dan zona waktu. Siap dipakai tanpa internet."
        : "Paket akurasi lengkap terpasang: lokasi, batas wilayah, dan zona waktu. Siap dipakai tanpa internet.";

    /// <summary>Returns the status for a location-only cache without the polygon archive.</summary>
    /// <param name="datasetVersion">Installed dataset version (2 or 3).</param>
    /// <returns>Short Indonesian status text.</returns>
    internal static string LocationOnly(int datasetVersion) => datasetVersion > 0
        ? $"Data lokasi global v{datasetVersion} terpasang. Poligon opsional belum terpasang; kota tetap memakai data bawaan."
        : "Data lokasi global terpasang. Poligon opsional belum terpasang; kota tetap memakai data bawaan.";
}
