namespace PrayerAutomation.UI;

/// <summary>User-facing text shown after the lock-screen state has been restored.</summary>
internal static class LockScreenRestoreStatus
{
    internal const string PreviousImageUnverified =
        "Gambar sebelumnya berubah atau tidak bisa diperiksa. Aplikasi tidak memasang gambar baru. Jadwal dan pengingat tetap berjalan.";

    /// <summary>Journal code recorded when no user-owned lock-screen image can be proven.</summary>
    internal const string BlockedNoVerifiedSource = "no-verified-source";

    internal const string RestoreBlocked =
        "Gambar semula belum bisa diverifikasi, jadi aplikasi tidak memasang gambar pengganti. " +
        "Gambar layar kunci tetap seperti saat ini dan catatan pemulihan disimpan. " +
        "Buka Perbaiki mode layar kunci untuk memilih gambar Picture yang benar.";

    internal const string PictureFallback =
        "Windows kembali ke mode Picture dengan gambar cadangan. Gambar awal tidak dapat dipulihkan.";

    /// <summary>Returns the status for the mode that was restored.</summary>
    /// <param name="mode">Mode recorded before the temporary image was applied.</param>
    /// <returns>A short Indonesian message for the settings window.</returns>
    internal static string ForMode(LockScreenBackgroundMode mode) => mode switch
    {
        LockScreenBackgroundMode.Picture => "Windows mengonfirmasi gambar sebelumnya. Periksa tampilannya pada layar kunci dan layar masuk.",
        LockScreenBackgroundMode.Spotlight =>
            "Pengaturan Spotlight sudah dipulihkan. Kunci layar sekali lagi untuk memeriksa gambar pada layar kunci dan layar masuk.",
        LockScreenBackgroundMode.Slideshow =>
            "Pengaturan Slideshow sudah dipulihkan. Kunci layar sekali lagi untuk memeriksa gambar pada layar kunci dan layar masuk.",
        _ => "Pengaturan layar kunci sebelumnya sudah dipulihkan."
    };
}
