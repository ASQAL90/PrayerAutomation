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

    internal static void VerifyDynamicCleanupAndDeferredOwnership(string root)
    {
        foreach (var mode in new[] { (1, 0), (0, 1) })
        {
            string directory = Path.Combine(root, "dynamic-history-" + mode);
            var fixture = CreateFixture(directory);
            string fallback = Path.Combine(fixture.CacheRoot, "LockScreen_Z", "LockScreen.jpg");
            Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
            File.WriteAllText(fallback, "windows-fallback");
            var cleanup = new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, fixture.Quarantine, fixture.Permission);
            string activeHash = Hash(fixture.CurrentMain);
            string prayerHash = Hash(fixture.PrayerMain);
            string managedPrayer = Path.Combine(directory, "managed-prayer.jpg");
            File.Copy(fixture.PrayerMain, managedPrayer);
            File.SetCreationTimeUtc(managedPrayer, DateTime.UtcNow.AddMinutes(-1));
            var active = new LockScreenActiveImages(mode, activeHash, null);
            var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Slideshow, 1, 0,
                null, null, managedPrayer, prayerHash, DateTimeOffset.UtcNow, true);
            var owned = new LockScreenOwnedHistoryCleanup(directory,
                () => new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, Path.Combine(directory, "auto-" + Guid.NewGuid()), fixture.Permission),
                _ => active);
            var slots = cleanup.EnumerateSlots(CancellationToken.None);
            var result = cleanup.DeleteSlots(slots, () => active, slot => slot.IsNeededForRecovery(snapshot), CancellationToken.None);
            Require(result.RemovedSlots == 1 && result.SkipReasons.Count == 3 &&
                    result.SkipReasons.Any(reason => reason.Contains("pemulihan")) &&
                    !File.Exists(fixture.OlderMain) && File.Exists(fixture.CurrentMain) && File.Exists(fallback),
                "Dynamic cleanup may remove an old personal slot while preserving the active, recovery, and fallback slots.");

            string queue = Path.Combine(directory, "owned-cache-cleanup.json");
            File.SetLastWriteTimeUtc(fixture.PrayerMain, DateTime.UtcNow.AddMinutes(-2));
            owned.Remember(managedPrayer, prayerHash, snapshot, CancellationToken.None);
            Require(!File.Exists(queue), "An older slot with the same hash is not owned by this transaction.");
            File.SetLastWriteTimeUtc(fixture.PrayerMain, DateTime.UtcNow);
            owned.Remember(managedPrayer, prayerHash, snapshot, CancellationToken.None);
            Require(File.Exists(queue), "The current generation must be queued before deferred removal.");
            active = active with { RenderedHash = prayerHash };
            owned.Retry(null, CancellationToken.None);
            Require(File.Exists(fixture.PrayerMain), "An automatically queued slot must be retained while it is rendered.");
            active = active with { RenderedHash = activeHash };
            owned.Retry(null, CancellationToken.None);
            Require(!File.Exists(fixture.PrayerMain) && !File.Exists(queue) &&
                    File.Exists(fixture.CurrentMain) && File.Exists(fallback),
                "A journal-proven generation is quarantined and removed after it becomes inactive.");
        }
        Console.WriteLine("PASS: dynamic history works per slot and queued removal waits for an inactive generation.");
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
            "The Windows fallback must be kept by guarded automatic cleanup.");

        result = cleanup.DeleteSelectedSlots(slots, CancellationToken.None);
        Require(result.RemovedSlots == 1 && !File.Exists(main) && !File.Exists(variant) &&
                File.Exists(Path.Combine(quarantine, "LockScreen_Z", "LockScreen.jpg")),
            "The user may explicitly remove all images in LockScreen_Z, even when it was active.");
        Console.WriteLine("PASS: automatic cleanup protects LockScreen_Z; manual cleanup honors the user's selection.");
    }

    internal static void VerifyManualCleanupHonorsSelection(string root)
    {
        var fixture = CreateFixture(Path.Combine(root, "manual-unrestricted"));
        string source = Path.Combine(root, "user-source.jpg");
        File.Copy(fixture.CurrentMain, source);
        var cleanup = new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, fixture.Quarantine, fixture.Permission);
        var slots = cleanup.EnumerateSlots(CancellationToken.None);
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, "managed-prayer", Hash(fixture.PrayerMain), DateTimeOffset.UtcNow, true);
        var selected = slots.Where(slot => slot.MainPath == fixture.CurrentMain || slot.IsNeededForRecovery(snapshot)).ToArray();

        LockScreenHistoryCleanupResult result = cleanup.DeleteSelectedSlots(selected, CancellationToken.None);
        Require(result.RemovedSlots == 2 && result.SkippedSlots == 0 && !File.Exists(fixture.CurrentMain) &&
                !File.Exists(fixture.PrayerMain) && File.Exists(fixture.OlderMain) && File.Exists(source),
            "Manual cleanup must honor the selected active and recovery slots while leaving other slots and source photos alone.");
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

    internal static void VerifyManualImageCopiesIgnoreAge(string root)
    {
        string directory = Path.Combine(root, "manual-image-copies");
        string quarantine = Path.Combine(directory, "HistoryQuarantine-new", "LockScreen_A");
        Directory.CreateDirectory(quarantine);
        File.WriteAllText(Path.Combine(quarantine, "LockScreen.jpg"), "saved-slot");
        string active = Path.Combine(directory, LockScreenStatePaths.NewRestoreImageName(".jpg"));
        string inactive = Path.Combine(directory, LockScreenStatePaths.NewTemporaryImageName(".png"));
        string journal = Path.Combine(directory, LockScreenStatePaths.JournalFileName);
        File.WriteAllText(active, "active");
        File.WriteAllText(inactive, "inactive");
        File.WriteAllText(journal, "journal");
        var pending = WindowsLockScreenHistoryCleanup.ClearImageCopies(directory, pendingRecovery: true, () => active);
        Require(pending == ("saved-slot".Length, true) && !Directory.Exists(quarantine) && File.Exists(inactive) && File.Exists(journal),
            "Manual cleanup removes fresh quarantine copies and retains files while recovery is pending.");
        var unknown = WindowsLockScreenHistoryCleanup.ClearImageCopies(directory, pendingRecovery: false,
            () => throw new FileNotFoundException());
        Require(unknown == (0, true) && File.Exists(inactive), "An unreadable active image must preserve managed files.");
        File.Delete(journal);
        var cleared = WindowsLockScreenHistoryCleanup.ClearImageCopies(directory, pendingRecovery: false, () => active);
        Require(cleared == ("inactive".Length, false) && !File.Exists(inactive) && File.Exists(active),
            "Manual cleanup removes a fresh inactive managed image and leaves the active source intact.");
        Console.WriteLine("PASS: manual image cleanup ignores age while protecting active sources and pending recovery.");
    }

    internal static void VerifyQuarantineMoveKeepsOneCopy(string root)
    {
        var fixture = CreateFixture(Path.Combine(root, "move"));
        var cleanup = new WindowsLockScreenHistoryCleanup(fixture.CacheRoot, fixture.Quarantine, fixture.Permission);
        var slots = cleanup.EnumerateSlots(CancellationToken.None);
        long before = Directory.GetFiles(fixture.CacheRoot, "*", SearchOption.AllDirectories)
            .Sum(path => new FileInfo(path).Length);

        LockScreenHistoryCleanupResult result = cleanup.DeleteSlots(
            slots.Where(slot => slot.SlotName == "LockScreen_B").ToArray(),
            () => Hash(fixture.CurrentMain), CancellationToken.None);

        long after = Directory.GetFiles(fixture.CacheRoot, "*", SearchOption.AllDirectories)
            .Sum(path => new FileInfo(path).Length);
        long quarantined = Directory.Exists(fixture.Quarantine)
            ? Directory.GetFiles(fixture.Quarantine, "*", SearchOption.AllDirectories)
                .Sum(path => new FileInfo(path).Length)
            : 0;
        Require(result.RemovedSlots == 1 && quarantined > 0 && before - after == quarantined,
            "Quarantine must move the cache files, so the cache shrinks by exactly the quarantined bytes.");
        string movedHash = Hash(Path.Combine(fixture.Quarantine, "LockScreen_B", "LockScreen.jpg"));
        Require(!Directory.GetFiles(fixture.CacheRoot, "*", SearchOption.AllDirectories)
                .Any(path => Hash(path) == movedHash),
            "A moved image must not also remain inside the Windows cache tree.");
        Console.WriteLine("PASS: quarantine moves bytes instead of copying them.");
    }

    internal static void VerifyFixedQuarantinePrune(string root)
    {
        string lockScreen = Path.Combine(root, "fixed-prune");
        string fixedRoot = Path.Combine(lockScreen, WindowsLockScreenHistoryCleanup.QuarantineFolderName);
        string oldSlot = Path.Combine(fixedRoot, "LockScreen_A");
        string newSlot = Path.Combine(fixedRoot, "LockScreen_B");
        Directory.CreateDirectory(oldSlot);
        Directory.CreateDirectory(newSlot);
        File.WriteAllText(Path.Combine(oldSlot, "LockScreen.jpg"), new string('a', 600));
        File.WriteAllText(Path.Combine(newSlot, "LockScreen.jpg"), new string('b', 600));
        DateTime now = new(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(oldSlot, now.AddHours(-72));
        Directory.SetLastWriteTimeUtc(newSlot, now.AddHours(-1));

        long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(
            lockScreen, WindowsLockScreenHistoryCleanup.QuarantineMaxAge, now);

        Require(freed == 600 && !Directory.Exists(oldSlot) && File.Exists(Path.Combine(newSlot, "LockScreen.jpg")),
            "The fixed quarantine must drop an entry older than 48 hours and keep the recent one.");

        string capScreen = Path.Combine(root, "fixed-cap");
        string capRoot = Path.Combine(capScreen, WindowsLockScreenHistoryCleanup.QuarantineFolderName);
        for (int index = 0; index < 3; index++)
        {
            string slot = Path.Combine(capRoot, "LockScreen_" + (char)('C' + index));
            Directory.CreateDirectory(slot);
            File.WriteAllText(Path.Combine(slot, "LockScreen.jpg"), new string((char)('c' + index), 600));
            Directory.SetLastWriteTimeUtc(slot, now.AddHours(-3 + index));
        }

        long capped = WindowsLockScreenHistoryCleanup.PruneQuarantine(capScreen,
            WindowsLockScreenHistoryCleanup.QuarantineMaxAge, now, maxBytes: 1200);

        Require(capped == 600 && Directory.Exists(Path.Combine(capRoot, "LockScreen_E")) &&
                !Directory.Exists(Path.Combine(capRoot, "LockScreen_C")),
            "The size cap must drop the oldest entry first and stop at the byte limit.");
        Console.WriteLine("PASS: fixed quarantine prunes by 48-hour age and 200 MB-style size cap.");
    }

    internal static void VerifyQuarantineRootJunctionRejected(string root)
    {
        string directory = Path.Combine(root, "quarantine-root-junction");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, "LockScreen_B");
        string quarantine = Path.Combine(directory, "HistoryQuarantine");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(slot);
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(outside);
        string image = Path.Combine(slot, "LockScreen.jpg");
        string sentinel = Path.Combine(outside, "keep.txt");
        File.WriteAllText(image, "user-cache-image");
        File.WriteAllText(sentinel, "must-survive");
        NativeJunctionFixture.Create(quarantine, outside);
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, new SyntheticCachePermission());

        IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
        LockScreenHistoryCleanupResult result = cleanup.DeleteSelectedSlots(slots, CancellationToken.None);

        Require(result.RemovedSlots == 0 && result.SkippedSlots == 1 && File.Exists(image) &&
                File.ReadAllText(sentinel) == "must-survive" &&
                !Directory.Exists(Path.Combine(outside, "LockScreen_B")),
            "A junction named HistoryQuarantine must not redirect cache MOVE outside the managed quarantine.");
        Console.WriteLine("PASS: a quarantine-root junction is rejected before any cache file is moved.");
    }

    internal static void VerifyQuarantineAncestorJunctionRejected(string root)
    {
        string directory = Path.Combine(root, "quarantine-ancestor-junction");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, "LockScreen_B");
        string managedParent = Path.Combine(directory, "managed-parent");
        string quarantine = Path.Combine(managedParent, "HistoryQuarantine");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(slot);
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(outside);
        string image = Path.Combine(slot, "LockScreen.jpg");
        string sentinel = Path.Combine(outside, "keep.txt");
        File.WriteAllText(image, "user-cache-image");
        File.WriteAllText(sentinel, "must-survive");
        NativeJunctionFixture.Create(managedParent, outside);
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot, quarantine, new SyntheticCachePermission());

        IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
        LockScreenHistoryCleanupResult result = cleanup.DeleteSelectedSlots(slots, CancellationToken.None);

        Require(result.RemovedSlots == 0 && result.SkippedSlots == 1 && File.Exists(image) &&
                File.ReadAllText(sentinel) == "must-survive" &&
                !Directory.Exists(Path.Combine(outside, "HistoryQuarantine", "LockScreen_B")) &&
                (File.GetAttributes(managedParent) & FileAttributes.ReparsePoint) != 0,
            "A reparse ancestor must not redirect the quarantine MOVE outside the managed directory.");
        Console.WriteLine("PASS: a quarantine ancestor junction is rejected before any cache file is moved.");
    }

    internal static void VerifyPolicySlotIsRejected(string root)
    {
        string directory = Path.Combine(root, "policy-slot");
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, WindowsLockScreenHistoryCleanup.PolicySlotName);
        Directory.CreateDirectory(slot);
        string image = Path.Combine(slot, "LockScreen.jpg");
        File.WriteAllText(image, "organization-policy-image");
        var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot,
            Path.Combine(directory, "quarantine"), new SyntheticCachePermission());

        var slots = cleanup.EnumerateSlots(CancellationToken.None);
        LockScreenHistoryCleanupResult result = cleanup.DeleteSelectedSlots(slots, CancellationToken.None);

        Require(result.RemovedSlots == 0 && result.SkippedSlots == 1 &&
                result.SkipReasons[0].Contains("kebijakan", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(image),
            "The policy slot must never be deleted, even when a user selects it directly.");
        Console.WriteLine("PASS: policy image slot is protected from deletion.");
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
