namespace PrayerAutomation.UI;

/// <summary>User-facing text shown after the lock-screen state has been restored.</summary>
internal static class LockScreenRestoreStatus
{
    internal const string PreviousImageUnverified =
        "Gambar lock screen tidak diubah karena gambar sebelumnya belum dapat diverifikasi. Jadwal dan pengingat tetap berjalan.";

    /// <summary>Returns the status for the mode that was restored.</summary>
    /// <param name="mode">Mode recorded before the temporary image was applied.</param>
    /// <returns>A short Indonesian message for the settings window.</returns>
    internal static string ForMode(LockScreenBackgroundMode mode) => mode switch
    {
        LockScreenBackgroundMode.Picture => "Gambar lock screen sebelumnya sudah kembali.",
        LockScreenBackgroundMode.Spotlight =>
            "Mode Spotlight sudah dikembalikan. Kunci layar sekali lagi untuk memeriksa gambar pada layar kunci dan layar masuk.",
        LockScreenBackgroundMode.Slideshow =>
            "Mode Slideshow sudah dikembalikan. Kunci layar sekali lagi untuk memeriksa gambar pada layar kunci dan layar masuk.",
        _ => "Mode lock screen sebelumnya sudah dikembalikan."
    };
}
