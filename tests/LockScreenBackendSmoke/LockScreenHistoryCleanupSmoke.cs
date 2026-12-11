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

    internal static void VerifyNumberedVariantOnlySlot(string root)
    {
        string directory = Path.Combine(root, "numbered-only");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, "LockScreen_D");
        Directory.CreateDirectory(slot);
        string variant = Path.Combine(slot, "LockScreen___1920_1080.jpg");
        File.WriteAllText(variant, "mosque-derived");
        File.WriteAllText(Path.Combine(slot, "notes.txt"), "keep-me");
        File.WriteAllText(Path.Combine(slot, "LockScreen___abc_def.jpg"), "keep-me-too");
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot,
            Path.Combine(directory, "quarantine"), new SyntheticCachePermission());

        IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(variant)));
        Require(slots.Count == 1 && slots[0].SlotName == "LockScreen_D" &&
                slots[0].MainPath == variant && slots[0].Hash == hash && slots[0].Files.Count == 1,
            "A slot holding only a numbered variant must be enumerated with that variant as its representative.");

        LockScreenHistoryCleanupResult result = cleanup.DeleteHashes([hash], null, false, CancellationToken.None);
        Require(result.RemovedSlots == 1 && result.RemovedHashes.Count == 1 && result.RemovedHashes[0] == hash,
            "The queued numbered-variant hash must be reported as removed.");
        Require(!File.Exists(variant) && File.Exists(Path.Combine(slot, "notes.txt")) &&
                File.Exists(Path.Combine(slot, "LockScreen___abc_def.jpg")),
            "Only supported images in the slot may be deleted.");
        Console.WriteLine("PASS: numbered-variant-only slots are visible and removable by hash.");
    }

    internal static void VerifyZSlotIsCleanedByHashAndSelection(string root)
    {
        string directory = Path.Combine(root, "z-slot");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, "LockScreen_Z");
        Directory.CreateDirectory(slot);
        string main = Path.Combine(slot, "LockScreen.jpg");
        string variant = Path.Combine(slot, "LockScreen___1920_1080.jpg");
        File.WriteAllText(main, "z-master");
        File.WriteAllText(variant, "z-variant");
        string quarantine = Path.Combine(directory, "quarantine");
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, new SyntheticCachePermission());

        IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
        Require(slots.Count == 1 && slots[0].SlotName == "LockScreen_Z" && slots[0].Files.Count == 2,
            "LockScreen_Z must appear in the history dialog with all of its supported images.");

        string variantHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(variant)));
        LockScreenHistoryCleanupResult byHash = cleanup.DeleteHashes([variantHash], null, false, CancellationToken.None);
        Require(byHash.RemovedSlots == 1 && !File.Exists(main) && !File.Exists(variant),
            "A matching numbered-variant hash must delete every supported image in LockScreen_Z.");
        Require(File.Exists(Path.Combine(quarantine, "LockScreen_Z", "LockScreen.jpg")) &&
                File.Exists(Path.Combine(quarantine, "LockScreen_Z", "LockScreen___1920_1080.jpg")),
            "LockScreen_Z must be quarantined before deletion.");

        File.WriteAllText(main, "z-master-2");
        // A fresh quarantine keeps the second operation independent from the first copy.
        var selectionCleanup = new WindowsLockScreenHistoryCleanup(cacheRoot,
            Path.Combine(directory, "quarantine-selection"), new SyntheticCachePermission());
        LockScreenHistoryCleanupResult bySelection =
            selectionCleanup.DeleteSlots(["LockScreen_Z"], CancellationToken.None);
        Require(bySelection.RemovedSlots == 1 && !File.Exists(main),
            "Selecting LockScreen_Z in the dialog must delete its supported images.");
        Console.WriteLine("PASS: LockScreen_Z is cleaned by hash and by explicit selection.");
    }

    internal static void VerifyQuarantinePrune(string root)
    {
        string lockScreen = Path.Combine(root, "prune");
        string old = Path.Combine(lockScreen, "HistoryQuarantine-old");
        string recent = Path.Combine(lockScreen, "HistoryQuarantine-recent");
        string unrelated = Path.Combine(lockScreen, "KeepMe-old");
        foreach (string directory in new[] { old, recent, unrelated })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "LockScreen.jpg"), "cached-image");
        }
        DateTime now = new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(old, now.AddDays(-8));
        Directory.SetLastWriteTimeUtc(unrelated, now.AddDays(-8));
        Directory.SetLastWriteTimeUtc(recent, now.AddDays(-1));

        long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);

        Require(freed > 0 && !Directory.Exists(old), "A quarantine older than seven days must be pruned.");
        Require(Directory.Exists(recent) && File.Exists(Path.Combine(recent, "LockScreen.jpg")),
            "A recent quarantine must be kept.");
        Require(Directory.Exists(unrelated), "Folders that are not HistoryQuarantine-* must never be pruned.");

        // A junction inside a quarantine must be removed without touching its target.
        string outside = Path.Combine(root, "prune-outside");
        Directory.CreateDirectory(outside);
        string sentinel = Path.Combine(outside, "keep.txt");
        File.WriteAllText(sentinel, "must-survive");
        string linked = Path.Combine(lockScreen, "HistoryQuarantine-linked");
        Directory.CreateDirectory(linked);
        string junction = Path.Combine(linked, "junction");
        var startInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{junction}\" \"{outside}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo)!)
        {
            process.WaitForExit();
            Require(process.ExitCode == 0, "The quarantine junction fixture must be created.");
        }
        Directory.SetLastWriteTimeUtc(linked, now.AddDays(-8));

        WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);

        Require(!Directory.Exists(linked) && File.Exists(sentinel),
            "Pruning must remove a junction without deleting files in its target.");
        Console.WriteLine("PASS: lock-screen quarantine folders are pruned by age only.");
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
