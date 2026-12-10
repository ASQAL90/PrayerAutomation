using System.IO;
using PrayerAutomation.UI;

/// <summary>Exercises selective lock-screen history cleanup against synthetic cache slots.</summary>
internal static class LockScreenHistoryCleanupSmoke
{
    internal static void VerifyDeleteSelectedSlots(string root)
    {
        (string cacheRoot, string currentMain, string currentVariant, string prayerMain, string olderMain,
            string quarantine, SyntheticCachePermission permission) = CreateFixture(Path.Combine(root, "selected"));
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, permission);

        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(["LockScreen_B"], CancellationToken.None);

        Require(result.RemovedSlots == 1 && result.KeptSlots == 2 && result.SkippedSlots == 0,
            "Only the selected slot may be removed; the other two slots must remain.");
        Require(File.Exists(currentMain) && File.Exists(currentVariant) && File.Exists(olderMain),
            "The current picture and unrelated user history must remain untouched.");
        Require(!File.Exists(prayerMain), "The selected prayer slot must lose its main image.");
        Require(File.Exists(Path.Combine(quarantine, "LockScreen_B", "LockScreen.jpg")) &&
                !File.Exists(Path.Combine(quarantine, "LockScreen_A", "LockScreen.jpg")),
            "Only the deleted slot may be copied to quarantine.");
        Require(permission.Calls == 1, "The cleanup must use the existing elevated cache permission once.");
        Console.WriteLine("PASS: selective history cleanup removes only the chosen slot and quarantines it.");
    }

    internal static void VerifyDeleteHashesSkipsCurrent(string root)
    {
        (string cacheRoot, string currentMain, string currentVariant, string prayerMain, string olderMain,
            string quarantine, SyntheticCachePermission permission) = CreateFixture(Path.Combine(root, "hashes"));
        string currentSource = Path.Combine(Path.GetDirectoryName(cacheRoot)!, "current-source.png");
        File.WriteAllText(currentSource, "current-picture");
        string prayerHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(prayerMain)));
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, permission,
            (stage, detail) => Console.WriteLine($"trace {stage}: {detail}"));

        LockScreenHistoryCleanupResult result = cleanup.DeleteHashes([prayerHash], currentSource, preserveCurrent: true, CancellationToken.None);
        Console.WriteLine($"hash-cleanup counts: removed={result.RemovedSlots} kept={result.KeptSlots} skipped={result.SkippedSlots} hashes={result.RemovedHashes.Count}");

        Require(result.RemovedSlots == 1 && result.KeptSlots == 2 && result.SkippedSlots == 0,
            "Hash cleanup must remove the prayer slot and skip the active picture slot.");
        Require(File.Exists(currentMain) && File.Exists(currentVariant),
            "The current picture slot must not be deleted by hash cleanup.");
        Require(!File.Exists(prayerMain) && File.Exists(olderMain),
            "The queued prayer hash is removed while unrelated history remains.");
        Require(result.RemovedHashes.Count == 1 && result.RemovedHashes[0] == prayerHash,
            "The result reports which queued hash was actually removed.");
        Console.WriteLine("PASS: hash cleanup deletes the queued prayer slot and skips the active slot.");
    }

    internal static void VerifyDeleteHashesDoesNotPreserveDynamicSlot(string root)
    {
        (string cacheRoot, string currentMain, string currentVariant, string prayerMain, string olderMain,
            string quarantine, SyntheticCachePermission permission) = CreateFixture(Path.Combine(root, "dynamic"));
        string currentSource = Path.Combine(Path.GetDirectoryName(cacheRoot)!, "current-source.png");
        File.WriteAllText(currentSource, "prayer-picture");
        string prayerHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(prayerMain)));
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, permission);

        LockScreenHistoryCleanupResult result = cleanup.DeleteHashes([prayerHash], currentSource,
            preserveCurrent: false, CancellationToken.None);

        Require(result.RemovedSlots == 1 && result.KeptSlots == 2 && result.SkippedSlots == 0,
            "Deferred dynamic cleanup must remove the queued slot even when its hash matches the last Picture source.");
        Require(File.Exists(currentMain) && File.Exists(currentVariant) && File.Exists(olderMain),
            "Unrelated slots remain when a dynamic slot is cleaned.");
        Require(!File.Exists(prayerMain), "The queued dynamic slot must be deleted.");
        Console.WriteLine("PASS: deferred dynamic cleanup removes the queued slot regardless of the last Picture source.");
    }

    private static (string CacheRoot, string CurrentMain, string CurrentVariant, string PrayerMain,
        string OlderMain, string Quarantine, SyntheticCachePermission Permission) CreateFixture(string root)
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
        string prayerMain = Path.Combine(prayerSlot, "LockScreen.jpg");
        string olderMain = Path.Combine(olderSlot, "LockScreen.jpg");
        File.WriteAllText(currentMain, "current-picture");
        File.WriteAllText(currentVariant, "current-variant");
        File.WriteAllText(prayerMain, "prayer-picture");
        File.WriteAllText(Path.Combine(prayerSlot, "LockScreen___640_480_notdimmed.jpg"), "prayer-variant");
        File.WriteAllText(olderMain, "older-user-picture");
        return (cacheRoot, currentMain, currentVariant, prayerMain, olderMain,
            Path.Combine(directory, "quarantine"), new SyntheticCachePermission());
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
