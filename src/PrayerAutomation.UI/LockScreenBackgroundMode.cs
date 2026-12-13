namespace PrayerAutomation.UI;

/// <summary>Lock-screen background modes known to the app.</summary>
internal enum LockScreenBackgroundMode
{
    Unknown,
    Picture,
    Slideshow,
    Spotlight
}

/// <summary>Single source of the Indonesian mode names used by settings, probe, and repair UI.</summary>
internal static class LockScreenModeNames
{
    /// <summary>Returns the user-facing name of a background mode.</summary>
    /// <param name="mode">Resolved background mode.</param>
    /// <returns>The Indonesian label, or "tidak dapat dipastikan" when unknown.</returns>
    internal static string Describe(LockScreenBackgroundMode mode) => mode switch
    {
        LockScreenBackgroundMode.Picture => "Picture (gambar)",
        LockScreenBackgroundMode.Slideshow => "Slideshow (tayangan slide)",
        LockScreenBackgroundMode.Spotlight => "Spotlight",
        _ => "tidak dapat dipastikan"
    };
}
