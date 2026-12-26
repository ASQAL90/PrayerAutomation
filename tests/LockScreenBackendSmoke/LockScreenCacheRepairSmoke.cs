using System.IO;
using System.Security.Cryptography;
using PrayerAutomation.UI;

/// <summary>Exercises derived-cache backup, replace, resume refresh, and recovery against synthetic files.</summary>
internal static class LockScreenCacheRepairSmoke
{
    internal static async Task VerifyApplyResumeAndRestoreAsync(string root)
    {
        string directory = Path.Combine(root, "cache-recovery");
        (string cacheRoot, string source, LockScreenRestoreSnapshot snapshot, FileLockScreenRestoreStore store,
            WindowsLockScreenCacheRepair repair, SyntheticCacheEncoder encoder) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");

        repair.Apply(snapshot, store.Save, CancellationToken.None);
        Require(snapshot.CacheBackups.Count == 2 && store.Load()?.CacheBackups.Count == 2,
            "Every derived target must have a persistent original backup.");
        Require(File.ReadAllText(main) == "encoded:0x0" && File.ReadAllText(variant) == "encoded:640x480",
            "Apply must encode the main image and each existing resolution variant.");
        Require(snapshot.CacheBackups.All(item => File.Exists(item.BackupPath)),
            "Original backups must exist while the transaction is active.");

        // Model Windows recreating the stale original while the app was asleep.
        File.WriteAllText(main, "original-main");
        // This fixture checks exact byte recovery, not the separate stale-variant deletion path.
        File.SetLastWriteTimeUtc(variant, DateTime.UtcNow.AddMinutes(5));
        LockScreenRestoreSnapshot beforeResume = store.Load()!;
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = snapshot.TemporaryImagePath };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            cacheRepair: repair, cacheRepairEnabled: () => true, persistSnapshot: store.Save);
        var transaction = new LockScreenImageTransaction(backend, store);
        LockScreenTransactionResult resumed = await transaction.RecoverAsync(true,
            beforeResume.RestoreAtUtc.AddMinutes(-1), CancellationToken.None, refreshActiveAfterResume: true);
        Require(resumed == LockScreenTransactionResult.Active && File.ReadAllText(main) == "encoded:0x0" &&
                store.Load()?.RestoreAtUtc == beforeResume.RestoreAtUtc,
            "Resume must refresh owned derived state without extending the lease.");

        await transaction.RestoreAsync(CancellationToken.None);
        Require(File.ReadAllText(main) == "original-main" && File.ReadAllText(variant) == "original-variant",
            "Normal recovery must restore the exact original cache bytes.");
        Require(store.Load() is null && snapshot.CacheBackups.All(item => !File.Exists(item.BackupPath)),
            "Successful recovery must close the journal and remove only managed backups.");
        Require(encoder.EncodeCalls >= 3, "The resume fixture must exercise a real re-encode/reconcile path.");
        Console.WriteLine("PASS: derived-cache apply, persistent backup, resume refresh, and exact restore.");
    }

    internal static void VerifyDynamicCacheDoesNotClaimSlots(string root)
    {
        var fixture = CreateFixture(Path.Combine(root, "cache-dynamic-unowned"));
        LockScreenRestoreSnapshot snapshot = fixture.Snapshot with
        {
            PreviousMode = LockScreenBackgroundMode.Spotlight, PreviousSpotlightEnabled = 1,
            PreviousImagePath = null, PreviousImageSha256 = null
        };
        fixture.Repair.Apply(snapshot, fixture.Store.Save, CancellationToken.None);
        Require(snapshot.CacheBackups.Count == 0 && fixture.Encoder.EncodeCalls == 0 &&
                File.ReadAllText(Path.Combine(fixture.CacheRoot, "LockScreen_A", "LockScreen.jpg")) == "original-main",
            "A dynamic transaction without owned cache targets must leave Windows history alone.");
    }

    internal static void VerifyExternalCacheChangePreserved(string root)
    {
        string directory = Path.Combine(root, "cache-external-change");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        File.WriteAllText(main, "external-newer-image");
        repair.Restore(snapshot, CancellationToken.None);
        Require(File.ReadAllText(main) == "external-newer-image" && File.ReadAllText(variant) == "original-variant",
            "Restore must preserve a newer external generation while restoring files still owned by the app.");
        repair.Cleanup(snapshot);
        Console.WriteLine("PASS: external derived-cache changes are preserved during recovery.");
    }

    internal static async Task VerifyPictureRestoreAcceptsProvenUserRepairCopyAsync(string root)
    {
        string directory = Path.Combine(root, "cache-proven-repair-restore");
        Directory.CreateDirectory(directory);
        string original = Path.Combine(directory, "original-photo.jpg");
        File.WriteAllBytes(original, [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46]);
        string repair = Path.Combine(directory, LockScreenStatePaths.RepairImagePrefix + "user.jpg");
        File.Copy(original, repair);
        string repairHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(repair)));
        new LockScreenRepairProvenanceStore(directory).Save(
            new LockScreenRepairImageProvenance(repair, repairHash, LockScreenRepairSource.User));
        string prayer = Path.Combine(directory, LockScreenStatePaths.TemporaryImagePrefix + "prayer.png");
        File.WriteAllText(prayer, "synthetic-prayer-image");
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = repair };
        var store = new FileLockScreenRestoreStore(directory);
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native, readSessionLocked: () => false);
        var transaction = new LockScreenImageTransaction(backend, store);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Require(await transaction.BeginOrExtendAsync(prayer, now, CancellationToken.None, TimeSpan.FromMinutes(1)) ==
                LockScreenTransactionResult.Applied && store.Load() is { PreviousImagePath: not null } applied &&
                string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(applied.PreviousImagePath))),
                    repairHash, StringComparison.OrdinalIgnoreCase),
            "Fixture must journal the user photo as the previous Picture source.");
        LockScreenTransactionResult restored = await transaction.RecoverAsync(true, now.AddMinutes(1), CancellationToken.None);
        Require(restored == LockScreenTransactionResult.Restored && store.Load() is null &&
                native.CurrentImagePath is { } current && File.Exists(current) &&
                string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(current))),
                    repairHash, StringComparison.OrdinalIgnoreCase),
            "Restore must accept a proven user repair copy as the previous Picture image instead of blocking it as application artwork.");
        Console.WriteLine("PASS: Picture restore accepts a repair copy proven to belong to the user.");
    }

    internal static void VerifyRemovedSlotDoesNotAbortRestore(string root)
    {
        string directory = Path.Combine(root, "cache-missing-slot");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string removedSlot = Path.Combine(cacheRoot, "LockScreen_G");
        Directory.CreateDirectory(removedSlot);
        File.WriteAllText(Path.Combine(removedSlot, "LockScreen.jpg"), "removed-slot-original");
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        // Model Windows recycling a derived cache slot between apply and restore.
        Directory.Delete(removedSlot, recursive: true);
        LockScreenRestoreSnapshot pending = store.Load()!;
        Require(pending.CacheBackups.Count == 3, "Fixture must journal the removed slot plus owned targets.");
        repair.Restore(pending, CancellationToken.None);
        Require(!Directory.Exists(removedSlot) && File.ReadAllText(main) == "original-main" &&
                File.ReadAllText(variant) == "original-variant",
            "A cache slot removed by Windows must be skipped while remaining owned targets restore.");
        repair.Cleanup(pending);
        Console.WriteLine("PASS: restore skips a cache slot Windows removed and still restores the other owned targets.");
    }

    internal static async Task VerifySecondFileFailureRollsBackAsync(string root)
    {
        string directory = Path.Combine(root, "cache-second-file-failure");
        (string cacheRoot, string source, _, FileLockScreenRestoreStore store,
            WindowsLockScreenCacheRepair repair, SyntheticCacheEncoder encoder) = CreateFixture(directory);
        encoder.FailOnCall = 2;
        store.Delete(); // This case starts a new transaction, not recovery of the fixture journal.
        string original = Path.Combine(directory, "personal-original.jpg");
        File.WriteAllText(original, "personal-picture");
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = original };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            cacheRepair: repair, cacheRepairEnabled: () => true, persistSnapshot: store.Save);
        var transaction = new LockScreenImageTransaction(backend, store);
        bool failed = false;
        try
        {
            await transaction.BeginOrExtendAsync(source,
                new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero), CancellationToken.None);
        }
        catch (IOException) { failed = true; }
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
        Require(failed && store.Load() is null && native.ModeFlags == (0, 0) &&
                File.ReadAllText(main) == "original-main" && File.ReadAllText(variant) == "original-variant",
            "A failure on the second cache target must roll back the first target and close the transaction.");
        Console.WriteLine("PASS: partial derived-cache apply is rolled back after an injected second-file failure.");
    }

    internal static void VerifyPendingGenerationCanRestore(string root)
    {
        string directory = Path.Combine(root, "cache-pending-generation");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, SyntheticCacheEncoder encoder) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        encoder.Suffix = "-second-generation";
        bool interrupted = false;
        try
        {
            repair.Apply(snapshot, current =>
            {
                store.Save(current);
                if (current.CacheBackups.Any(item => item.PendingSha256.Length != 0))
                    throw new IOException("Injected interruption after pending journal write.");
            }, CancellationToken.None);
        }
        catch (IOException) { interrupted = true; }
        LockScreenRestoreSnapshot pending = store.Load()!;
        Require(interrupted && File.ReadAllText(main) == "encoded:0x0" &&
                pending.CacheBackups.Any(item => item.AppliedSha256.Length != 0 && item.PendingSha256.Length != 0),
            "The fixture must leave the previous application bytes beside a newer pending hash.");
        repair.Restore(pending, CancellationToken.None);
        Require(File.ReadAllText(main) == "original-main",
            "The previous committed application generation must remain restorable after interruption.");
        repair.Cleanup(pending);
        Console.WriteLine("PASS: pending and committed hash generations remain recoverable after interruption.");
    }

    internal static void VerifyExternalWriteDuringJournalIsPreserved(string root)
    {
        string directory = Path.Combine(root, "cache-journal-race");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        bool interrupted = false;
        try
        {
            repair.Apply(snapshot, current =>
            {
                store.Save(current);
                if (current.CacheBackups.Any(item => item.PendingSha256.Length != 0))
                {
                    File.WriteAllText(main, "external-during-journal");
                    throw new IOException("Injected stop after an external generation appeared.");
                }
            }, CancellationToken.None);
        }
        catch (IOException) { interrupted = true; }
        repair.Restore(store.Load()!, CancellationToken.None);
        Require(interrupted && File.ReadAllText(main) == "external-during-journal",
            "An external generation written at the journal boundary must not be overwritten by recovery.");
        repair.Cleanup(snapshot);
        Console.WriteLine("PASS: external generation at the pending-journal boundary is preserved.");
    }

    internal static async Task VerifyForcedUpdatePreservesRecoveryAsync(string root)
    {
        string directory = Path.Combine(root, "cache-forced-update-recovery");
        (string cacheRoot, string source, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        var failingRepair = new FailOnceRestoreCacheRepair(repair) { FailRestore = true };
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = snapshot.TemporaryImagePath };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            cacheRepair: failingRepair, cacheRepairEnabled: () => true, persistSnapshot: store.Save);
        var transaction = new LockScreenImageTransaction(backend, store);
        LockScreenTransactionResult forced = await transaction.ForceRestoreForUpdateAsync(CancellationToken.None);
        string liveJournal = Path.Combine(directory, LockScreenStatePaths.JournalFileName);
        string updateJournal = Path.Combine(directory, LockScreenStatePaths.UpdateRecoveryFileName);
        Require(forced == LockScreenTransactionResult.ForcedRestored && !File.Exists(liveJournal) &&
                File.Exists(updateJournal) && snapshot.CacheBackups.All(item => File.Exists(item.BackupPath)),
            "Forced update must quarantine unfinished cache recovery instead of deleting its only journal.");
        LockScreenRestoreSnapshot? recovered = store.Load();
        failingRepair.FailRestore = false;
        LockScreenTransactionResult result = await transaction.RecoverAsync(false,
            snapshot.RestoreAtUtc.AddMinutes(1), CancellationToken.None);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        Require(recovered is not null && result == LockScreenTransactionResult.Restored &&
                !File.Exists(updateJournal) && File.ReadAllText(main) == "original-main",
            "The next startup must rehydrate and finish the quarantined update recovery.");
        Console.WriteLine("PASS: forced-update cache recovery survives quarantine and completes on next startup.");
    }

    internal static void VerifyInterruptedRollbackArtifactRecovered(string root)
    {
        string directory = Path.Combine(root, "cache-interrupted-rollback-artifact");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        LockScreenRestoreSnapshot pending = store.Load()!;
        string owner = pending.CacheBackups.Single(item => item.TargetPath == main).OwnerToken;
        string artifact = Path.Combine(cacheRoot, "LockScreen_A",
            ".LockScreen.jpg." + owner + "." + Guid.NewGuid().ToString("N") + ".ayojamaah-replaced.tmp");
        File.WriteAllText(artifact, "external-displaced-during-rollback");
        repair.Restore(pending, CancellationToken.None);
        Require(File.ReadAllText(main) == "external-displaced-during-rollback" && !File.Exists(artifact),
            "Recovery must reconcile a retained actual-generation artifact instead of restoring over it.");
        repair.Cleanup(pending);
        Console.WriteLine("PASS: interrupted rollback artifact is restored before older original recovery.");
    }

    internal static void VerifyApplicationArtifactCannotReplaceOriginal(string root)
    {
        string directory = Path.Combine(root, "cache-application-artifact");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        LockScreenRestoreSnapshot pending = store.Load()!;
        string owner = pending.CacheBackups.Single(item => item.TargetPath == main).OwnerToken;
        string artifact = Path.Combine(cacheRoot, "LockScreen_A",
            ".LockScreen.jpg." + owner + "." + Guid.NewGuid().ToString("N") + ".ayojamaah-replaced.tmp");
        File.WriteAllText(artifact, "encoded:0x0");
        File.Delete(main);
        repair.Restore(pending, CancellationToken.None);
        Require(File.ReadAllText(main) == "original-main" && !File.Exists(artifact),
            "An application-owned artifact must not be restored over an absent/original target.");
        repair.Cleanup(pending);
        Console.WriteLine("PASS: application artifact cannot replace the verified original generation.");
    }

    internal static void VerifyOtherTransactionArtifactIgnored(string root)
    {
        string directory = Path.Combine(root, "cache-other-transaction-artifact");
        (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        LockScreenRestoreSnapshot pending = store.Load()!;
        string artifact = Path.Combine(cacheRoot, "LockScreen_A",
            ".LockScreen.jpg.00000000000000000000000000000000." + Guid.NewGuid().ToString("N") + ".ayojamaah-replaced.tmp");
        File.WriteAllText(artifact, "external-from-another-transaction");
        repair.Restore(pending, CancellationToken.None);
        Require(File.ReadAllText(main) == "original-main" && File.Exists(artifact),
            "A differently owned artifact must be ignored and left untouched, never restored into this transaction.");
        File.Delete(artifact);
        repair.Cleanup(pending);
        Console.WriteLine("PASS: displaced artifacts are scoped to their owning transaction.");
    }

    internal static void VerifySameContentTransactionsHaveDifferentOwnerTokens(string root)
    {
        (_, _, LockScreenRestoreSnapshot first, var firstStore, var firstRepair, _) =
            CreateFixture(Path.Combine(root, "cache-same-content-first"));
        (_, _, LockScreenRestoreSnapshot second, var secondStore, var secondRepair, _) =
            CreateFixture(Path.Combine(root, "cache-same-content-second"));
        firstRepair.Apply(first, firstStore.Save, CancellationToken.None);
        secondRepair.Apply(second, secondStore.Save, CancellationToken.None);
        Require(first.TemporaryImageSha256 == second.TemporaryImageSha256 &&
                first.CacheBackups[0].OwnerToken != second.CacheBackups[0].OwnerToken,
            "Identical prayer-image bytes must still receive transaction-unique artifact identities.");
        Console.WriteLine("PASS: identical image content does not share artifact ownership across transactions.");
    }

    internal static async Task VerifyPictureRestoreMasterGenerationAsync(string root)
    {
        foreach (bool missingMaster in new[] { false, true })
        {
            string directory = Path.Combine(root, "cache-picture-master-generation-" + missingMaster);
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            DateTime old = DateTime.UtcNow.AddDays(-10);
            File.SetLastWriteTimeUtc(main, old);
            File.SetLastWriteTimeUtc(variant, old);
            string previous = Path.Combine(directory, LockScreenStatePaths.RestoreImagePrefix + "selected.jpg");
            File.WriteAllText(previous, "selected-personal-picture");
            string previousHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(previous)));
            snapshot = snapshot with
            {
                PreviousMode = LockScreenBackgroundMode.Picture,
                PreviousSlideshowEnabled = 0, PreviousSpotlightEnabled = 0,
                PreviousImagePath = previous, PreviousImageSha256 = previousHash,
                RestoreRequested = true
            };
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            DateTime appliedVariantTime = File.GetLastWriteTimeUtc(variant);
            Require(snapshot.CacheBackups.All(item => File.GetLastWriteTimeUtc(item.BackupPath) < appliedVariantTime),
                "The actual writer must preserve old backup timestamps beside the newer applied variant.");
            if (missingMaster) File.Delete(main);
            repair.Restore(snapshot, CancellationToken.None);
            bool exists = File.Exists(variant);
            Require(!exists && File.ReadAllText(main) == "original-main" &&
                    File.GetLastWriteTimeUtc(main) > appliedVariantTime,
                $"Picture restore must publish the original master as a fresh generation before dropping its owned variant; missingMaster={missingMaster}, variantExists={exists}, masterUtc={File.GetLastWriteTimeUtc(main):O}, variantUtc={appliedVariantTime:O}.");
            Require(File.ReadAllText(snapshot.CacheBackups.Single(item => item.TargetPath == variant).BackupPath) == "original-variant" &&
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(previous))) == previousHash,
                "Regenerating a derived variant must retain its backup and must not modify the personal source.");
            repair.Restore(snapshot, CancellationToken.None);
            Require(!File.Exists(variant), "Retry must not resurrect a stale variant removed after this Picture master's fresh restore.");
            repair.Cleanup(snapshot);
        }
        {
            string directory = Path.Combine(root, "cache-picture-generation-transaction");
            (string cacheRoot, string source, _, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            File.SetLastWriteTimeUtc(main, DateTime.UtcNow.AddDays(-10));
            string previous = Path.Combine(directory, "selected-personal.jpg");
            File.WriteAllText(previous, "selected-personal-picture");
            store.Delete();
            var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = previous };
            var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
                cacheRepair: repair, cacheRepairEnabled: () => true, persistSnapshot: store.Save);
            var transaction = new LockScreenImageTransaction(backend, store);
            Require(await transaction.BeginOrExtendAsync(source, DateTimeOffset.UtcNow, CancellationToken.None) ==
                    LockScreenTransactionResult.Applied, "The integration case must use the real apply transaction.");
            Require(await transaction.RestoreAsync(CancellationToken.None) == LockScreenTransactionResult.Restored &&
                    store.Load() is null && !File.Exists(variant) && File.ReadAllText(main) == "original-main" &&
                    File.ReadAllText(previous) == "selected-personal-picture",
                "Real Picture transaction must request fresh cache recovery, preserve personal source, and close its journal.");
        }
        Console.WriteLine("PASS: real Picture restore publishes a fresh original-master generation, removes only its owned variant and does not resurrect it on retry.");
    }

    internal static void VerifyPictureRestoreGenerationGuards(string root)
    {
        foreach (string scenario in new[] { "rollback", "not-requested", "equal-time", "external-master", "external-variant" })
        {
            string directory = Path.Combine(root, "cache-picture-generation-guard-" + scenario);
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            DateTime old = DateTime.UtcNow.AddDays(-10);
            File.SetLastWriteTimeUtc(main, old);
            File.SetLastWriteTimeUtc(variant, old);
            string previous = Path.Combine(directory, LockScreenStatePaths.RestoreImagePrefix + "selected.jpg");
            File.WriteAllText(previous, "selected-personal-picture");
            snapshot = snapshot with { PreviousMode = LockScreenBackgroundMode.Picture,
                PreviousSlideshowEnabled = 0, PreviousSpotlightEnabled = 0,
                PreviousImagePath = previous, PreviousImageSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(previous))),
                IsApplied = scenario != "rollback", RestoreRequested = scenario != "not-requested" };
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            if (scenario == "equal-time")
            {
                File.WriteAllText(main, "original-main");
                File.SetLastWriteTimeUtc(main, old);
                File.SetLastWriteTimeUtc(variant, old);
            }
            if (scenario == "external-master") { File.WriteAllText(main, "external-master"); File.SetLastWriteTimeUtc(main, old); }
            if (scenario == "external-variant") File.WriteAllText(variant, "external-variant");
            repair.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(main) == (scenario == "external-master" ? "external-master" : "original-main"),
                "Picture generation handling must preserve master content: " + scenario);
            Require(File.Exists(variant) && File.ReadAllText(variant) ==
                    (scenario == "external-variant" ? "external-variant" : "original-variant"),
                "Rollback, unrequested/equal-time restore, and external hashes must retain their variants: " + scenario);
            if (scenario != "external-variant")
                Require(File.GetLastWriteTimeUtc(main) == old, "A non-restored or rollback master must keep its timestamp: " + scenario);
            repair.Cleanup(snapshot);
        }
        Console.WriteLine("PASS: Picture generation guards preserve rollback, unrequested/equal-time restore, external masters and external variants.");
    }

    internal static void VerifyStaleVariantRules(string root)
    {
        DateTime baseline = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        {
            string directory = Path.Combine(root, "cache-stale-variant-owned");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            File.WriteAllText(main, "original-main");
            File.SetLastWriteTimeUtc(variant, baseline);
            File.SetLastWriteTimeUtc(main, baseline.AddMinutes(5));
            repair.Restore(snapshot, CancellationToken.None);
            Require(!File.Exists(variant) && File.ReadAllText(main) == "original-main",
                "A transaction-owned stale variant older than its restored original master must be deleted.");
            repair.Cleanup(snapshot);
        }

        {
            string directory = Path.Combine(root, "cache-stale-variant-external");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            File.WriteAllText(main, "original-main");
            File.WriteAllText(variant, "external-variant");
            File.SetLastWriteTimeUtc(variant, baseline);
            File.SetLastWriteTimeUtc(main, baseline.AddMinutes(5));
            repair.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(variant) == "external-variant",
                "A variant with an external hash must never be deleted as a stale application generation.");
            repair.Cleanup(snapshot);
        }

        {
            string directory = Path.Combine(root, "cache-stale-variant-equal-time");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            File.WriteAllText(main, "original-main");
            File.SetLastWriteTimeUtc(main, baseline);
            File.SetLastWriteTimeUtc(variant, baseline);
            repair.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(variant) == "original-variant",
                "Equal timestamps are indeterminate and must restore original variant bytes, never delete.");
            repair.Cleanup(snapshot);
        }

        {
            string directory = Path.Combine(root, "cache-stale-variant-external-master");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            File.WriteAllText(main, "external-master");
            File.SetLastWriteTimeUtc(variant, baseline);
            File.SetLastWriteTimeUtc(main, baseline.AddMinutes(5));
            repair.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(variant) == "original-variant",
                "A variant must not be deleted while its master is not the restored original.");
            repair.Cleanup(snapshot);
        }

        {
            string directory = Path.Combine(root, "cache-stale-variant-z-slot");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
            string zSlot = Path.Combine(cacheRoot, "LockScreen_Z");
            Directory.CreateDirectory(zSlot);
            string zMain = Path.Combine(zSlot, "LockScreen.jpg");
            string zVariant = Path.Combine(zSlot, "LockScreen___640_480_notdimmed.jpg");
            File.WriteAllText(zMain, "z-original-main");
            File.WriteAllText(zVariant, "z-original-variant");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            repair.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(zVariant) == "z-original-variant" && File.ReadAllText(zMain) == "z-original-main" &&
                    snapshot.CacheBackups.All(backup => Path.GetDirectoryName(backup.TargetPath) != zSlot),
                "The Windows fallback must not be backed up or rewritten by a new transaction.");
            repair.Cleanup(snapshot);
        }

        {
            string directory = Path.Combine(root, "cache-stale-variant-delete-failure");
            (string cacheRoot, _, LockScreenRestoreSnapshot snapshot, var store,
                WindowsLockScreenCacheRepair repair, SyntheticCacheEncoder encoder) = CreateFixture(directory);
            string main = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
            string variant = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___640_480_notdimmed.jpg");
            repair.Apply(snapshot, store.Save, CancellationToken.None);
            File.WriteAllText(main, "original-main");
            File.SetLastWriteTimeUtc(variant, baseline);
            File.SetLastWriteTimeUtc(main, baseline.AddMinutes(5));
            var failing = new WindowsLockScreenCacheRepair(directory, cacheRoot,
                new SyntheticCachePermission(), encoder,
                deleteVariant: _ => throw new IOException("Injected stale-variant delete failure."));
            failing.Restore(snapshot, CancellationToken.None);
            Require(File.ReadAllText(variant) == "original-variant",
                "A failed stale-variant delete must fall back to restoring the verified original bytes.");
            repair.Cleanup(snapshot);
        }

        Console.WriteLine("PASS: stale variants are deleted only when transaction-owned, hash-proven, and older than the restored master.");
    }

    internal static void VerifyAppOwnedSlotIsNotBackedUp(string root)
    {
        string directory = Path.Combine(root, "cache-app-owned-slot");
        (string cacheRoot, string source, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string appSlot = Path.Combine(cacheRoot, "LockScreen_B");
        Directory.CreateDirectory(appSlot);
        string appMain = Path.Combine(appSlot, "LockScreen.jpg");
        string appVariant = Path.Combine(appSlot, "LockScreen___640_480_notdimmed.jpg");
        File.Copy(source, appMain);
        File.WriteAllText(appVariant, "prayer-variant");
        repair.Apply(snapshot, store.Save, CancellationToken.None);
        Require(File.ReadAllText(appMain) == "synthetic-source" &&
                File.ReadAllText(appVariant) == "prayer-variant" &&
                snapshot.CacheBackups.All(item =>
                    !item.TargetPath.StartsWith(appSlot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)),
            "An application-owned slot must not be backed up or overwritten as a user original.");
        Console.WriteLine("PASS: application-owned lock-screen slots are preserved instead of becoming user originals.");
    }

    internal static void VerifyIdenticalHistoryIsNotDeleted(string root)
    {
        string directory = Path.Combine(root, "cache-temporary-slot-cleanup");
        (string cacheRoot, string source, LockScreenRestoreSnapshot snapshot, var store,
            WindowsLockScreenCacheRepair repair, _) = CreateFixture(directory);
        string appSlot = Path.Combine(cacheRoot, "LockScreen_B");
        Directory.CreateDirectory(appSlot);
        string appMain = Path.Combine(appSlot, "LockScreen.jpg");
        string appVariant = Path.Combine(appSlot, "LockScreen___640_480_notdimmed.jpg");
        File.Copy(source, appMain);
        File.WriteAllText(appVariant, "prayer-variant");
        string appNumbered = Path.Combine(appSlot, "LockScreen___1920_1080.jpg");
        File.WriteAllText(appNumbered, "mosque-derivative");
        string zSlot = Path.Combine(cacheRoot, "LockScreen_Z");
        Directory.CreateDirectory(zSlot);
        string zMain = Path.Combine(zSlot, "LockScreen.jpg");
        string zNumbered = Path.Combine(zSlot, "LockScreen___1920_1080.jpg");
        File.Copy(source, zMain);
        File.WriteAllText(zNumbered, "mosque-derivative");
        string userMain = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = snapshot.PreviousImagePath };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native, cacheRepair: repair);
        backend.Cleanup(snapshot with { RestoreRequested = true });
        Require(File.Exists(appMain) && File.Exists(appVariant) && File.Exists(appNumbered) &&
                File.Exists(zMain) && File.Exists(zNumbered) && File.Exists(userMain),
            "A matching hash alone must not allow deletion in Picture mode either.");
        Console.WriteLine("PASS: Picture recovery does not remove history based only on an image hash.");
    }

    internal static void VerifyTargetScope(string root)
    {
        string directory = Path.Combine(root, "cache-target-scope");
        Directory.CreateDirectory(directory);
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string valid = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(valid)!);
        File.WriteAllText(valid, "synthetic");
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, valid);
        bool outsideRefused = false;
        try { LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, Path.Combine(directory, "outside.jpg")); }
        catch (UnauthorizedAccessException) { outsideRefused = true; }
        bool unexpectedNameRefused = false;
        try { LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, Path.Combine(cacheRoot, "LockScreen_A", "other.jpg")); }
        catch (UnauthorizedAccessException) { unexpectedNameRefused = true; }
        Require(outsideRefused && unexpectedNameRefused,
            "Cache writes must reject out-of-root paths and unknown image names.");
        string numbered = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___1920_1080.jpg");
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, numbered);
        LockScreenCacheAccess.ValidateCacheTarget(cacheRoot,
            Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___1920_1080_notdimmed.jpg"));
        foreach (string bad in new[] { "LockScreen___abc_def.jpg", "LockScreen___1920.jpg",
                     "LockScreen___1920_.jpg", "LockScreen___1920__notdimmed.jpg",
                     "LockScreen___1920_1080.png", "LockScreen___1920_1080_2160.jpg" })
        {
            bool refused = false;
            try { LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, Path.Combine(cacheRoot, "LockScreen_A", bad)); }
            catch (UnauthorizedAccessException) { refused = true; }
            Require(refused, "Unsupported derived-image names must be refused: " + bad);
        }
        Console.WriteLine("PASS: derived-cache path scope rejects outside and unexpected targets.");
    }

    /// <summary>Throws when a cache recovery invariant does not hold.</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static (string CacheRoot, string Source, LockScreenRestoreSnapshot Snapshot,
        FileLockScreenRestoreStore Store, WindowsLockScreenCacheRepair Repair, SyntheticCacheEncoder Encoder)
        CreateFixture(string directory)
    {
        string cacheRoot = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cacheRoot, "LockScreen_A");
        Directory.CreateDirectory(slot);
        File.WriteAllText(Path.Combine(slot, "LockScreen.jpg"), "original-main");
        File.WriteAllText(Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg"), "original-variant");
        string source = Path.Combine(directory, LockScreenStatePaths.TemporaryImagePrefix + "source.png");
        File.WriteAllText(source, "synthetic-source");
        string sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
        string previous = Path.Combine(directory, LockScreenStatePaths.RestoreImagePrefix + "original.jpg");
        File.WriteAllText(previous, "original-picture");
        string previousHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(previous)));
        var snapshot = new LockScreenRestoreSnapshot(1, LockScreenBackgroundMode.Picture, 0, 0,
            previous, previousHash, source, sourceHash, DateTimeOffset.UtcNow.AddMinutes(10), true);
        var store = new FileLockScreenRestoreStore(directory);
        store.Save(snapshot);
        var encoder = new SyntheticCacheEncoder();
        var repair = new WindowsLockScreenCacheRepair(directory, cacheRoot,
            new SyntheticCachePermission(), encoder);
        return (cacheRoot, source, snapshot, store, repair, encoder);
    }
}

/// <summary>Writes deterministic synthetic derivatives without decoding a real image.</summary>
internal sealed class SyntheticCacheEncoder : ILockScreenCacheImageEncoder
{
    internal int EncodeCalls { get; private set; }
    internal int FailOnCall { get; set; }
    internal string Suffix { get; set; } = "";
    public void Encode(string sourcePath, string destinationPath, int width, int height)
    {
        EncodeCalls++;
        if (EncodeCalls == FailOnCall) throw new IOException("Injected cache encoder failure.");
        File.WriteAllText(destinationPath, $"encoded:{width}x{height}{Suffix}");
    }
}

/// <summary>Cache wrapper that injects a recovery failure without affecting apply or cleanup.</summary>
internal sealed class FailOnceRestoreCacheRepair(ILockScreenCacheRepair inner) : ILockScreenCacheRepair
{
    internal bool FailRestore { get; set; }
    public void Apply(LockScreenRestoreSnapshot snapshot, Action<LockScreenRestoreSnapshot> persist,
        CancellationToken cancellationToken) => inner.Apply(snapshot, persist, cancellationToken);
    public void Restore(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (FailRestore) throw new IOException("Injected cache restore failure.");
        inner.Restore(snapshot, cancellationToken);
    }
    public void Cleanup(LockScreenRestoreSnapshot snapshot) => inner.Cleanup(snapshot);
}

/// <summary>Permission fake that never invokes UAC or a real ACL operation.</summary>
internal sealed class SyntheticCachePermission : ILockScreenCachePermission
{
    internal int Calls { get; private set; }
    public void EnsureAccess() => Calls++;
}
