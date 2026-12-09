using System.IO;
using PrayerAutomation.UI;

/// <summary>Exercises the scoped lock-screen history cleanup against synthetic cache slots.</summary>
internal static class LockScreenHistoryCleanupSmoke
{
    internal static void VerifyClearExceptCurrent(string root)
    {
        string directory = Path.Combine(root, "history-cleanup");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string currentSlot = Path.Combine(cacheRoot, "LockScreen_A");
        string prayerSlot = Path.Combine(cacheRoot, "LockScreen_B");
        string olderSlot = Path.Combine(cacheRoot, "LockScreen_C");
        Directory.CreateDirectory(currentSlot);
        Directory.CreateDirectory(prayerSlot);
        Directory.CreateDirectory(olderSlot);
        string currentMain = Path.Combine(currentSlot, "LockScreen.jpg");
        string currentVariant = Path.Combine(currentSlot, "LockScreen___640_480_notdimmed.jpg");
        File.WriteAllText(currentMain, "current-picture");
        File.WriteAllText(currentVariant, "current-variant");
        File.WriteAllText(Path.Combine(prayerSlot, "LockScreen.jpg"), "prayer-picture");
        File.WriteAllText(Path.Combine(prayerSlot, "LockScreen___640_480_notdimmed.jpg"), "prayer-variant");
        File.WriteAllText(Path.Combine(olderSlot, "LockScreen.jpg"), "older-user-picture");
        string currentSource = Path.Combine(directory, "current-source.png");
        File.WriteAllText(currentSource, "current-picture");
        string quarantine = Path.Combine(directory, "quarantine");
        var permission = new SyntheticCachePermission();
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, permission);

        LockScreenHistoryCleanupResult result = cleanup.ClearExceptCurrent(currentSource, CancellationToken.None);

        Require(result.RemovedSlots == 2 && result.KeptSlots == 1 && result.SkippedSlots == 0,
            "Cleanup must remove two non-current slots and keep the matching current slot.");
        Require(File.Exists(currentMain) && File.Exists(currentVariant),
            "The slot matching the current picture must remain untouched.");
        Require(!File.Exists(Path.Combine(prayerSlot, "LockScreen.jpg")) &&
                !File.Exists(Path.Combine(olderSlot, "LockScreen.jpg")),
            "Other lock-screen history slots must lose their main image.");
        Require(File.Exists(Path.Combine(quarantine, "LockScreen_B", "LockScreen.jpg")) &&
                File.Exists(Path.Combine(quarantine, "LockScreen_C", "LockScreen.jpg")),
            "Removed slot files must be copied to quarantine first.");
        Require(permission.Calls == 1, "The cleanup must use the existing elevated cache permission once.");
        Console.WriteLine("PASS: lock-screen history cleanup keeps the current picture and quarantines the rest.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
