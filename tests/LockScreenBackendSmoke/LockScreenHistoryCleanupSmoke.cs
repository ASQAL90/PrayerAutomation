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

        var slots = cleanup.EnumerateSlots(CancellationToken.None);
        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(
            slots.Where(s => s.SlotName == "LockScreen_B").ToArray(), () => Hash(currentMain), CancellationToken.None);

        Require(result.RemovedSlots == 1 && result.KeptSlots == 2 && result.SkippedSlots == 0,
            "Only the selected slot may be removed; the other two slots must remain.");
        Require(File.Exists(currentMain) && File.Exists(currentVariant) && File.Exists(olderMain),
            "The current picture and unrelated user history must remain untouched.");
        Require(!File.Exists(prayerMain), "The selected prayer slot must lose its main image.");
        Require(File.Exists(Path.Combine(quarantine, "LockScreen_B", "LockScreen.jpg")) &&
                !File.Exists(Path.Combine(quarantine, "LockScreen_A", "LockScreen.jpg")),
            "Only the deleted slot may be copied to quarantine.");
        Require(permission.Calls > 0, "The cleanup must use the existing cache permission boundary.");
        Console.WriteLine("PASS: selective history cleanup removes only the chosen slot and quarantines it.");
    }

    internal static void VerifyActiveAndReusedSlotsArePreserved(string root)
    {
        var fixture = CreateFixture(Path.Combine(root, "active-reused"));
        var cleanup = new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, fixture.Quarantine, fixture.Permission);
        var slots = cleanup.EnumerateSlots(CancellationToken.None);
        File.WriteAllText(fixture.PrayerMain, "replacement-personal-photo");
        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(
            slots.Take(2).ToArray(), () => Hash(fixture.CurrentMain), CancellationToken.None);
        Require(result.RemovedSlots == 0 && result.SkippedSlots == 2 && !Directory.Exists(fixture.Quarantine),
            "Active and reused slots must be rejected before quarantine.");
        Require(File.Exists(fixture.CurrentMain) && File.ReadAllText(fixture.PrayerMain) == "replacement-personal-photo",
            "Neither the active file nor the replacement personal photo may be removed.");
        result = cleanup.DeleteSlots([slots[2]], () => null, CancellationToken.None);
        Require(result.SkippedSlots == 1 && File.Exists(fixture.OlderMain),
            "An unknown active picture must retain the selected slot.");
        File.SetLastWriteTimeUtc(fixture.OlderMain, slots[2].Files[0].LastWriteUtc.AddMinutes(1));
        result = cleanup.DeleteSlots([slots[2]], () => Hash(fixture.CurrentMain), CancellationToken.None);
        Require(result.SkippedSlots == 1 && File.Exists(fixture.OlderMain) && !Directory.Exists(fixture.Quarantine),
            "A refreshed slot with identical bytes still needs to be inspected again.");
        Console.WriteLine("PASS: active, reused and unverifiable history remains untouched.");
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
        string hash = Hash(variant);
        Require(slots.Count == 1 && slots[0].SlotName == "LockScreen_D" &&
                slots[0].MainPath == variant && slots[0].Hash == hash && slots[0].Files.Count == 1,
            "A slot holding only a numbered variant must be enumerated with that variant as its representative.");

        string activeSlot = Path.Combine(cacheRoot, "LockScreen_A");
        Directory.CreateDirectory(activeSlot);
        string active = Path.Combine(activeSlot, "LockScreen.jpg");
        File.WriteAllText(active, "other-active-image");
        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(slots, () => Hash(active), CancellationToken.None);
        Require(result.RemovedSlots == 1 &&
                Hash(Path.Combine(directory, "quarantine", "LockScreen_D", Path.GetFileName(variant))) == hash,
            "The numbered variant must be quarantined with its original bytes.");
        Require(!File.Exists(variant) && File.Exists(Path.Combine(slot, "notes.txt")) &&
                File.Exists(Path.Combine(slot, "LockScreen___abc_def.jpg")),
            "Only supported images in the slot may be deleted.");
        Console.WriteLine("PASS: an inspected inactive slot with only a numbered variant can be removed.");
    }

    internal static void VerifyFallbackSlotProtected(string root)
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

        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(slots, () => Hash(main), CancellationToken.None);
        Require(result.SkippedSlots == 1 && File.Exists(main) && File.Exists(variant) && !Directory.Exists(quarantine),
            "The Windows fallback must be kept even if explicitly selected.");
        Console.WriteLine("PASS: LockScreen_Z is preserved by manual cleanup.");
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
        NativeJunctionFixture.Create(junction, outside);
        Require((File.GetAttributes(junction) & FileAttributes.ReparsePoint) != 0,
            "The quarantine junction fixture must be created.");
        Directory.SetLastWriteTimeUtc(linked, now.AddDays(-8));

        WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);

        Require(!Directory.Exists(linked) && File.Exists(sentinel),
            "Pruning must remove a junction without deleting files in its target.");
        Console.WriteLine("PASS: lock-screen quarantine folders are pruned by age only.");
    }

    internal static void VerifyNestedQuarantinePrune(string root)
    {
        var fixture = CreateFixture(Path.Combine(root, "nested-writer-fixture"));
        string lockScreen = Path.Combine(root, "nested-prune");
        string old = Path.Combine(lockScreen, "HistoryQuarantine-writer");
        var cleanup = new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, old, fixture.Permission);
        var selected = cleanup.EnumerateSlots(CancellationToken.None).Where(s => s.SlotName == "LockScreen_B").ToArray();
        Require(cleanup.DeleteSlots(selected, () => Hash(fixture.CurrentMain), CancellationToken.None).RemovedSlots == 1,
            "The regression must create a quarantine through the actual production writer.");
        string slot = Path.Combine(old, "LockScreen_B");
        Require(Directory.Exists(slot), "Production quarantine must retain its nested slot format.");
        long expected = Directory.GetFiles(slot).Sum(file => new FileInfo(file).Length);
        DateTime now = new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(old, now.AddDays(-8));
        string boundary = Path.Combine(lockScreen, "HistoryQuarantine-boundary", "LockScreen_A");
        Directory.CreateDirectory(boundary);
        File.WriteAllText(Path.Combine(boundary, "LockScreen.jpg"), "keep-boundary");
        Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(boundary)!, now.AddDays(-7));
        long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);
        Require(freed == expected && !Directory.Exists(old),
            $"The actual nested quarantine must prune after eight days: freed={freed}, expected={expected}, remains={Directory.Exists(old)}.");
        Require(File.Exists(Path.Combine(boundary, "LockScreen.jpg")), "A quarantine at exactly seven days must remain.");
        Console.WriteLine("PASS: production-written nested quarantine prunes after eight days with exact byte count; seven-day boundary remains.");
    }

    internal static void VerifyNestedQuarantineSafety(string root)
    {
        string lockScreen = Path.Combine(root, "nested-prune-safety");
        DateTime now = new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
        string outside = Path.Combine(root, "nested-prune-outside");
        Directory.CreateDirectory(outside);
        string sentinel = Path.Combine(outside, "keep.txt");
        File.WriteAllText(sentinel, "must-survive");
        string linked = Path.Combine(lockScreen, "HistoryQuarantine-linked");
        string slot = Path.Combine(linked, "LockScreen_A");
        Directory.CreateDirectory(slot);
        File.WriteAllText(Path.Combine(slot, "LockScreen.jpg"), "backup");
        NativeJunctionFixture.Create(Path.Combine(slot, "junction"), outside);
        Directory.SetLastWriteTimeUtc(linked, now.AddDays(-8));
        string unknown = Path.Combine(lockScreen, "HistoryQuarantine-unknown");
        string unknownSlot = Path.Combine(unknown, "LockScreen_A");
        Directory.CreateDirectory(Path.Combine(unknownSlot, "unexpected"));
        string untouched = Path.Combine(unknownSlot, "LockScreen.jpg");
        File.WriteAllText(untouched, "keep-entire-quarantine");
        File.WriteAllText(Path.Combine(unknown, "LockScreen.jpg"), "keep-before-preflight");
        Directory.SetLastWriteTimeUtc(unknown, now.AddDays(-8));
        string rootLink = Path.Combine(lockScreen, "HistoryQuarantine-root-link");
        NativeJunctionFixture.Create(rootLink, outside);
        long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);
        Require(freed == "backup".Length && !Directory.Exists(linked) && File.ReadAllText(sentinel) == "must-survive",
            "A nested junction must be unlinked without traversing or counting its target.");
        Require(File.Exists(untouched) && File.Exists(Path.Combine(unknown, "LockScreen.jpg")) &&
                Directory.Exists(Path.Combine(unknownSlot, "unexpected")),
            "Unknown nested shapes must preserve the whole quarantine, without partial deletion.");
        Require((File.GetAttributes(rootLink) & FileAttributes.ReparsePoint) != 0,
            "A quarantine root junction must be left intact.");
        Directory.Delete(rootLink, recursive: false);
        Console.WriteLine("PASS: nested/root junction targets survive; unknown nested shapes are preserved without partial deletion.");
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

    private static string Hash(string path) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
