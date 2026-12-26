using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;
using PrayerAutomation.UI;

/// <summary>Verifies bridge-image capture, journaling, restore ordering, and fail-closed cleanup.</summary>
internal static class LockScreenBridgeSmoke
{
    private static readonly byte[] SyntheticJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    /// <summary>Runs the bridge-image boundary checks against synthetic managed files and a fake native seam.</summary>
    /// <param name="root">Scratch directory supplied by the smoke runner.</param>
    internal static async Task RunAsync(string root)
    {
        VerifySpotlightAssetProof(root);
        VerifySpotlightSettingsReset(root);
        VerifyRestoreVariantReconciliation(root);
        VerifyRestoreVariantCommitBoundaryRollsBackChangedMaster(root);
        await VerifyRotationStopsWithoutCacheProofAsync(root);
        await VerifyUnverifiedOriginalUsesMosqueWhileLockedAsync(root);
        VerifyStaleMosqueVariant(root);
        VerifyMtimeAndJournalDoNotAuthorizeUserVariant(root);
        VerifyCacheCommitBoundaryRejectsChangedMaster(root);
        VerifyCacheCommitBoundaryRollsBackMasterChangedDuringReplacement(root);
        await VerifyTransientCaptureFailureRemainsRetryableAsync(root);
        foreach (var mode in new[] { (0, 0), (1, 0), (0, 1) })
            await VerifyMosqueCleanupOrderingAsync(root, mode);
        await VerifyStreamCaptureAndJournalAsync(root);
        await VerifyMissingBridgeBlocksDynamicRestoreAsync(root);
        await VerifyDynamicManualRestoreInstallsBridgeFirstAsync(root);
        await VerifyPictureRestoreRefusesApplicationArtworkAsync(root);
        await VerifyRepairImageIsNotAPictureOriginalAsync(root);
        await VerifyCreativeChangeAtApplySkipsAsync(root);
        await VerifyVersionOneRestoresModeOnlyAsync(root);
        await VerifyBridgeRestoreSelectsBeforeFlagsAsync(root);
        await VerifyEmbeddedBundleBridgeBlocksRestoreAsync(root);
        await VerifyLegacyPictureRestoreRefusesApplicationArtworkAsync(root);
        await VerifyLegacyMissingBridgeBlocksRestoreAsync(root);
        await VerifyLegacyTransientBridgeFailureRemainsRetryableAsync(root);
        await VerifyForcedUpdateQuarantinesBlockedLegacyRestoreAsync(root);
        VerifyRestoredVerificationRules(root);
        VerifyCleanupFailsClosed(root);
        await VerifyOrphanCleanupIncludesBridgeAsync(root);
        VerifyLegacyCleanupQueuePreserved(root);
        VerifyNativeStreamBridgeIsNotQueued(root);
        VerifyCleanupPreservesActiveOrUnreadableBridge(root);
        VerifyPictureCleanupQueuesNothing(root);
        VerifyJournalVersionRules(root);
        Console.WriteLine("PASS: bridge capture, v2 journaling, restore ordering, and fail-closed cleanup.");
    }

    private static void VerifySpotlightAssetProof(string root)
    {
        string directory = NewDirectory(root, "spotlight-asset-proof");
        string assets = Path.Combine(directory, "Assets");
        Directory.CreateDirectory(assets);
        string providerPhoto = Path.Combine(assets, "provider-image");
        string fallback = Path.Combine(directory, "fallback.jpg");
        File.WriteAllBytes(providerPhoto, SyntheticJpeg);
        File.Copy(providerPhoto, fallback);
        string hash = Hash(providerPhoto);
        Require(WindowsLockScreenNativePlatform.MatchesSpotlightAsset(assets, providerPhoto, hash) &&
                !WindowsLockScreenNativePlatform.MatchesSpotlightAsset(assets, fallback, hash) &&
                !WindowsLockScreenNativePlatform.MatchesSpotlightAsset(assets, providerPhoto, new string('0', 64)),
            "Spotlight verification requires the exact bytes in a file belonging to the provider's asset directory.");
    }

    private static void VerifySpotlightSettingsReset(string root)
    {
        string scenario = NewDirectory(root, "spotlight-reset");
        string settings = Path.Combine(scenario, "Settings");
        string assets = Path.Combine(scenario, "LocalState", "Assets");
        Directory.CreateDirectory(settings);
        Directory.CreateDirectory(assets);
        foreach (string name in SpotlightSettingsReset.AllowedFiles)
            File.WriteAllText(Path.Combine(settings, name), "state-" + name);
        File.WriteAllText(Path.Combine(assets, "keep"), "image-cache");
        var original = Directory.EnumerateFiles(settings)
            .ToDictionary(path => Path.GetFileName(path) ?? path, Hash);

        string backup = SpotlightSettingsReset.Reset(settings, Path.Combine(scenario, "Backup"), () => true);
        Require(Directory.GetFiles(settings).Length == 0 &&
                Directory.GetFiles(backup).Length == SpotlightSettingsReset.AllowedFiles.Length + 1 &&
                !Directory.GetFiles(backup).Any(path => Path.GetFileName(path) == "manifest.json" &&
                    !File.ReadAllText(path).Contains("\"sha256\"", StringComparison.Ordinal)) &&
                File.ReadAllText(Path.Combine(assets, "keep")) == "image-cache",
            "Spotlight reset moves only the known settings generation and leaves Spotlight assets untouched.");
        foreach ((string name, string hash) in original)
            Require(Hash(Path.Combine(backup, name)) == hash, "Every moved Spotlight settings file must keep its hash.");
        Require(Path.GetFileName(backup).StartsWith("Spotlight-local-reset-", StringComparison.Ordinal),
            "The Spotlight backup uses a local timestamped folder.");

        string rollbackScenario = NewDirectory(root, "spotlight-reset-rollback");
        string rollbackSettings = Path.Combine(rollbackScenario, "Settings");
        Directory.CreateDirectory(rollbackSettings);
        foreach (string name in SpotlightSettingsReset.AllowedFiles)
            File.WriteAllText(Path.Combine(rollbackSettings, name), "state-" + name);
        int calls = 0;
        bool threw = false;
        try
        {
            SpotlightSettingsReset.Reset(rollbackSettings, Path.Combine(rollbackScenario, "Backup"), () => ++calls < 3);
        }
        catch (InvalidOperationException) { threw = true; }
        Require(threw && Directory.GetFiles(rollbackSettings).Length == SpotlightSettingsReset.AllowedFiles.Length &&
                SpotlightSettingsReset.AllowedFiles.All(name => Hash(Path.Combine(rollbackSettings, name)) ==
                    original[name]),
            "A guard change midway must restore every moved Spotlight settings file.");

        string unknownScenario = NewDirectory(root, "spotlight-reset-unknown");
        string unknownSettings = Path.Combine(unknownScenario, "Settings");
        Directory.CreateDirectory(unknownSettings);
        foreach (string name in SpotlightSettingsReset.AllowedFiles)
            File.WriteAllText(Path.Combine(unknownSettings, name), "state-" + name);
        File.WriteAllText(Path.Combine(unknownSettings, "foreign.dat"), "unknown");
        threw = false;
        try { SpotlightSettingsReset.Reset(unknownSettings, Path.Combine(unknownScenario, "Backup"), () => true); }
        catch (InvalidOperationException) { threw = true; }
        Require(threw && File.Exists(Path.Combine(unknownSettings, "settings.dat")) &&
                File.ReadAllText(Path.Combine(unknownSettings, "foreign.dat")) == "unknown",
            "An unknown settings file stops Spotlight reset before any file is moved.");
        Console.WriteLine("PASS: Spotlight settings reset is hash-verified, rollback-capable, and scoped.");
    }

    private static void VerifyRestoreVariantReconciliation(string root)
    {
        string directory = NewDirectory(root, "restore-reconcile");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        string other = Path.Combine(cache, "LockScreen_B");
        Directory.CreateDirectory(slot);
        Directory.CreateDirectory(other);
        string prayer = Path.Combine(directory, "prayer.png");
        string mosque = Path.Combine(directory, "mosque.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer)) art.CopyTo(output);
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(mosque)) art.CopyTo(output);

        var encoder = new WpfLockScreenCacheImageEncoder();
        string master = Path.Combine(slot, "LockScreen.jpg");
        string stale = Path.Combine(slot, "LockScreen___400_300_notdimmed.jpg");
        encoder.Encode(prayer, master, 800, 600);
        encoder.Encode(mosque, stale, 400, 300);
        string otherMaster = Path.Combine(other, "LockScreen.jpg");
        string otherVariant = Path.Combine(other, "LockScreen___400_300_notdimmed.jpg");
        encoder.Encode(mosque, otherMaster, 800, 600);
        encoder.Encode(prayer, otherVariant, 400, 300);
        DateTime now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(master, now);
        File.SetLastWriteTimeUtc(stale, now.AddMinutes(-2));
        File.SetLastWriteTimeUtc(otherMaster, now);
        File.SetLastWriteTimeUtc(otherVariant, now.AddMinutes(-2));
        string masterHash = Hash(master), otherVariantHash = Hash(otherVariant);
        var repair = new WindowsLockScreenCacheRepair(directory, cache, new SyntheticCachePermission(),
            encoder, deleteVariant: path => File.Delete(path));
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0,
            prayer, Hash(prayer), prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        repair.ReconcileVariantsForMaster(snapshot, masterHash, () => true, CancellationToken.None);
        string expected = Path.Combine(directory, "expected-restore.jpg");
        encoder.Encode(master, expected, 400, 300);
        Require(Hash(stale) == Hash(expected) && Hash(otherVariant) == otherVariantHash,
            "Only slots whose master is the restored image get reconciled derivatives.");
        Console.WriteLine("PASS: restored slots reconcile stale resolution variants from their own master.");
    }

    private static void VerifyRestoreVariantCommitBoundaryRollsBackChangedMaster(string root)
    {
        string directory = NewDirectory(root, "restore-reconcile-commit-race");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        string prayer = Path.Combine(directory, "prayer.png");
        string mosque = Path.Combine(directory, "mosque.jpg");
        string externalMaster = Path.Combine(directory, "external-master.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer)) art.CopyTo(output);
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(mosque)) art.CopyTo(output);
        File.WriteAllBytes(externalMaster, SyntheticJpeg);

        var encoder = new WpfLockScreenCacheImageEncoder();
        string master = Path.Combine(slot, "LockScreen.jpg");
        string variant = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
        encoder.Encode(prayer, master, 800, 600);
        encoder.Encode(mosque, variant, 640, 480);
        DateTime masterWrite = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(variant, masterWrite.AddMinutes(-2));
        File.SetLastWriteTimeUtc(master, masterWrite);
        string masterHash = Hash(master);
        string variantHash = Hash(variant);
        string externalHash = Hash(externalMaster);
        bool replacementObserved = false;
        bool StillCurrent()
        {
            if (!replacementObserved && !string.Equals(Hash(variant), variantHash, StringComparison.OrdinalIgnoreCase))
            {
                replacementObserved = true;
                File.WriteAllBytes(master, File.ReadAllBytes(externalMaster));
                File.SetLastWriteTimeUtc(master, masterWrite);
            }
            return true;
        }

        var repair = new WindowsLockScreenCacheRepair(directory, cache, new SyntheticCachePermission(), encoder);
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        bool rejected = false;
        try
        {
            repair.ReconcileVariantsForMaster(snapshot, masterHash, StillCurrent, CancellationToken.None);
        }
        catch (IOException)
        {
            rejected = true;
        }

        Require(rejected && replacementObserved && Hash(variant) == variantHash &&
                Hash(master) == externalHash && File.GetLastWriteTimeUtc(master) == masterWrite &&
                !Directory.EnumerateFiles(slot, "*.ayojamaah.tmp").Any() &&
                !Directory.EnumerateFiles(slot, "*.ayojamaah-replaced.tmp").Any(),
            "A master changed during restore-variant replacement must reject the commit and restore the exact displaced variant generation.");
        Console.WriteLine("PASS: a cache master changed during restore-variant replacement rolls the previous variant back.");
    }

    private static async Task VerifyRotationStopsWithoutCacheProofAsync(string root)
    {
        string directory = NewDirectory(root, "rotation-stops");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        File.WriteAllBytes(Path.Combine(slot, "LockScreen.jpg"), SyntheticJpeg);
        File.SetLastWriteTimeUtc(Path.Combine(slot, "LockScreen.jpg"), DateTime.UtcNow.AddMinutes(-5));
        string prayer = Path.Combine(root, "rotation-stop-prayer.png");
        File.WriteAllText(prayer, "synthetic prayer image");
        string original = Path.Combine(root, "rotation-stop-original.jpg");
        File.WriteAllBytes(original, SyntheticJpeg);
        var native = new IsolatedLockScreenPlatform { CurrentImagePath = original, ModeFlags = (0, 0) };
        var store = new FileLockScreenRestoreStore(directory);
        bool locked = true;
        var traces = new List<string>();
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            readSessionLocked: () => locked, readCacheRoot: () => cache,
            trace: (action, detail) => traces.Add(action + " " + detail));
        var transaction = new LockScreenImageTransaction(backend, store);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Require(await transaction.BeginOrExtendAsync(prayer, now, CancellationToken.None, TimeSpan.FromMinutes(1))
                == LockScreenTransactionResult.Applied,
            "The synthetic transaction must apply before the cache gate is tested.");
        Require(await transaction.RecoverAsync(true, now.AddMinutes(1), CancellationToken.None)
                == LockScreenTransactionResult.PendingVerification && store.Load() is { MosqueImage: not null } stopped &&
                stopped.NextMosqueAtUtc is null &&
                traces.Any(line => line.StartsWith("lock-screen.backend.mosque-rotation-stopped", StringComparison.Ordinal)),
            "A readable cache with no slot repainted for the mosque must stop rotation and hold the photo.");
        string image = native.CurrentImagePath!;
        int writes = native.ImageWriteCalls;
        await transaction.RecoverAsync(true, now.AddMinutes(2), CancellationToken.None);
        Require(native.CurrentImagePath == image && native.ImageWriteCalls == writes,
            "A stopped rotation must not select another photo later.");
        Console.WriteLine("PASS: rotation stops when the cache cannot prove the mosque slot.");
    }

    private static async Task VerifyTransientCaptureFailureRemainsRetryableAsync(string root)
    {
        Exception[] transientFailures =
        [
            new IOException("Injected transient lock-screen capture I/O failure."),
            new UnauthorizedAccessException("Injected transient lock-screen capture ACL failure."),
            new System.Security.SecurityException("Injected transient lock-screen capture security failure."),
            new TimeoutException("Injected transient lock-screen capture timeout.")
        ];
        foreach (Exception transientFailure in transientFailures)
        {
            foreach (bool spotlight in new[] { false, true })
            {
                string directory = NewDirectory(root,
                    "transient-capture-" + transientFailure.GetType().Name + "-" + spotlight);
                string prayer = Path.Combine(directory, "prayer.png");
                File.WriteAllBytes(prayer, SyntheticJpeg);
                var native = new IsolatedLockScreenPlatform { ModeFlags = spotlight ? (0, 1) : (0, 0) };
                if (spotlight)
                    native.CaptureStreamFailure = transientFailure;
                else
                    native.CurrentImagePathFailure = transientFailure;
                var store = new FileLockScreenRestoreStore(directory);
                var transaction = new LockScreenImageTransaction(
                    new WindowsLockScreenImageBackend(directory: directory, native: native, readSessionLocked: () => false),
                    store);

                LockScreenTransactionResult result = await transaction.BeginOrExtendAsync(
                    prayer, DateTimeOffset.UtcNow, CancellationToken.None, TimeSpan.FromMinutes(1));

                Require(result == LockScreenTransactionResult.PendingVerification &&
                        native.ImageWriteCalls == 0 && store.Load() is null,
                    $"A transient {transientFailure.GetType().Name} failure during " +
                    $"{spotlight switch { false => "Picture", true => "Spotlight" }} capture must remain retryable " +
                    "without applying or journaling an image.");
            }
        }
    }

    private static async Task VerifyUnverifiedOriginalUsesMosqueWhileLockedAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-unverified-original");
        string prayer = Path.Combine(root, "bridge-unverified-prayer.png");
        File.WriteAllBytes(prayer, [8, 4, 2, 1]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), FailCaptureStream = true };
        var store = new FileLockScreenRestoreStore(directory);
        bool locked = true;
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native, readSessionLocked: () => locked);
        var transaction = new LockScreenImageTransaction(backend, store);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        LockScreenTransactionResult result = await transaction.BeginOrExtendAsync(
            prayer, now, CancellationToken.None, TimeSpan.FromMinutes(1));

        Require(result == LockScreenTransactionResult.Applied && native.ModeFlags == (0, 0) &&
                store.Load() is { PreviousImageUnavailable: true, PreviousMode: LockScreenBackgroundMode.Spotlight },
            "An unavailable Spotlight original must not block apply.");
        string firstMosque = store.Load()!.FallbackMosqueResource!;
        Require(await transaction.BeginOrExtendAsync(prayer, now, CancellationToken.None, TimeSpan.FromMinutes(1))
                == LockScreenTransactionResult.Extended && store.Load() is { FallbackMosqueResource: not null } extended &&
                firstMosque is not null && extended.FallbackMosqueResource != firstMosque && extended.RestoreAtUtc == now.AddMinutes(1),
            "A new trigger picks a different mosque without shortening or unnecessarily extending the deadline.");
        string selectedMosque = store.Load()!.FallbackMosqueResource!;
        var restartedBackend = new WindowsLockScreenImageBackend(directory: directory, native: native, readSessionLocked: () => locked);
        var restarted = new LockScreenImageTransaction(restartedBackend, new FileLockScreenRestoreStore(directory));
        locked = false;
        Require(await restarted.RecoverAsync(true, now.AddSeconds(30), CancellationToken.None) == LockScreenTransactionResult.Active,
            "Unlock before the deadline must not shorten the lease.");
        locked = true;
        Require(await restarted.RecoverAsync(true, now.AddMinutes(1), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                 native.CurrentImagePath is not null && store.Load() is not null &&
                native.ModeFlags == (0, 0) && native.ImageWriteCalls == 2,
            "At locked expiry the app replaces the prayer image with the bundled mosque and retains the journal.");
        using Stream mosque = LockScreenBundledAssets.OpenFallbackMosque(selectedMosque);
        string firstPhotoHash = Convert.ToHexString(SHA256.HashData(mosque));
        Require(Hash(native.CurrentImagePath!) == firstPhotoHash, "The replacement must be the bundled mosque.");
        Require(await restarted.RecoverAsync(true, now.AddSeconds(89), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                native.ImageWriteCalls == 2, "Do not rotate before 30 seconds.");
        string firstPhotoPath = native.CurrentImagePath!;
        var midSlideshow = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: directory, native: native, readSessionLocked: () => locked), store);
        Require(await midSlideshow.RecoverAsync(true, now.AddSeconds(90), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                native.ImageWriteCalls == 3 && native.ModeFlags == (0, 0) && Hash(native.CurrentImagePath!) != firstPhotoHash &&
                !File.Exists(firstPhotoPath), "A restart resumes rotation with a different app-managed photo in Picture mode.");
        var round = new HashSet<string> { firstPhotoHash, Hash(native.CurrentImagePath!) };
        for (int index = 2; index < 8; index++)
        {
            await midSlideshow.RecoverAsync(true, now.AddSeconds(60 + index * 30), CancellationToken.None);
            Require(store.Load() is { MosqueImage.Resource: not null } rotated &&
                    LockScreenBundledAssets.IsMosqueResource(rotated.MosqueImage.Resource) && round.Add(Hash(native.CurrentImagePath!)),
                "All eight bundled mosques must appear once, even across restart.");
        }
        string lastPhotoHash = Hash(native.CurrentImagePath!);
        await midSlideshow.RecoverAsync(true, now.AddSeconds(300), CancellationToken.None);
        Require(round.Count == 8 && round.Contains(Hash(native.CurrentImagePath!)) && Hash(native.CurrentImagePath!) != lastPhotoHash,
            "A new round uses the same eight photos without immediately repeating the last one.");
        string currentMosquePath = native.CurrentImagePath!;
        int imageWrites = native.ImageWriteCalls;
        native.BeforeImageWrite = () => throw new InvalidOperationException("Synthetic rotation rejection");
        await midSlideshow.RecoverAsync(true, now.AddSeconds(330), CancellationToken.None);
        await midSlideshow.RecoverAsync(true, now.AddSeconds(390), CancellationToken.None);
        Require(native.CurrentImagePath == currentMosquePath && native.ImageWriteCalls == imageWrites,
            "A rejected rotation keeps the last confirmed mosque until unlock.");
        native.BeforeImageWrite = null;
        locked = false;
        Require(await midSlideshow.RecoverAsync(true, now.AddSeconds(391), CancellationToken.None) ==
                 LockScreenTransactionResult.PreviousImageUnverified &&
                 native.ModeFlags == (0, 0) && native.ImageWriteCalls == imageWrites &&
                 store.Load() is { RestoreBlockedReason: not null },
            "Unlock without a captured bridge blocks the restore instead of leaving the mosque in the Picture source.");
        store.ClearAll();
        var nextBackend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        string lastSelection = File.ReadAllText(Path.Combine(directory, "last-fallback-mosque.txt"));
        Require(nextBackend.PickFallbackMosque() is { } next && next != lastSelection,
            "A fresh backend avoids repeating the last mosque selection after clearing the journal.");
        Console.WriteLine("PASS: all eight mosques rotate once per round across restart; no repeat between rounds; a rejected rotation stops.");
    }

    private static void VerifyStaleMosqueVariant(string root)
    {
        string directory = NewDirectory(root, "mosque-stale-variant");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        string fallback = Path.Combine(cache, "LockScreen_Z");
        Directory.CreateDirectory(slot);
        Directory.CreateDirectory(fallback);
        string prayer = Path.Combine(directory, "prayer.png");
        string photo = Path.Combine(directory, "mosque.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer)) art.CopyTo(output);
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(photo)) art.CopyTo(output);

        const string displayVariant = "LockScreen___1920_1200_notdimmed.jpg";
        string oldPrayer = Path.Combine(slot, displayVariant);
        string z = Path.Combine(fallback, displayVariant);
        string staleUser = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
        string master = Path.Combine(slot, "LockScreen.jpg");
        var encoder = new WpfLockScreenCacheImageEncoder();
        encoder.Encode(prayer, oldPrayer, 1920, 1200);
        File.Copy(oldPrayer, z);
        encoder.Encode(prayer, staleUser, 640, 480);
        string prayerVariantHash = Hash(oldPrayer), zHash = Hash(z);
        File.Copy(photo, master);
        File.SetLastWriteTimeUtc(master, DateTime.UtcNow.AddSeconds(2));
        var permission = new SyntheticCachePermission();
        var repair = new WindowsLockScreenCacheRepair(directory, cache, permission, new CacheWriteAfterGrant(encoder, permission));
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0, null, null,
            prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        var mosque = new LockScreenMosqueImage(photo, Hash(photo), null, Hash(master));
        repair.RefreshMosqueVariants(snapshot, mosque, () => false, CancellationToken.None);
        Require(Hash(oldPrayer) == prayerVariantHash, "Changing the source must block the cache write.");
        repair.RefreshMosqueVariants(snapshot, mosque, () => true, CancellationToken.None);
        string expected = Path.Combine(directory, "expected.jpg");
        string expectedSmall = Path.Combine(directory, "expected-small.jpg");
        encoder.Encode(photo, expected, 1920, 1200);
        encoder.Encode(photo, expectedSmall, 640, 480);
        Require(permission.Calls == 1 && Hash(oldPrayer) == Hash(expected) &&
                Hash(staleUser) == Hash(expectedSmall) && Hash(z) == zHash,
            "Refresh the cache grant, replace every derivative in the mosque's slot, and leave Slot Z untouched.");
        Console.WriteLine("PASS: stale user and prayer derivatives refreshed after access denial; Slot Z preserved.");
    }

    private static void VerifyMtimeAndJournalDoNotAuthorizeUserVariant(string root)
    {
        string directory = NewDirectory(root, "mosque-mtime-journal-user-content");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        string prayer = Path.Combine(directory, "prayer.png");
        string mosque = Path.Combine(directory, "mosque.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer)) art.CopyTo(output);
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(mosque)) art.CopyTo(output);

        var encoder = new WpfLockScreenCacheImageEncoder();
        string master = Path.Combine(slot, "LockScreen.jpg");
        string variant = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
        encoder.Encode(prayer, master, 800, 600);
        encoder.Encode(prayer, variant, 640, 480);
        DateTime now = DateTime.UtcNow;
        File.SetCreationTimeUtc(mosque, now.AddMinutes(-10));
        File.SetLastWriteTimeUtc(master, now);
        File.SetLastWriteTimeUtc(variant, now.AddMinutes(-2));
        string masterHash = Hash(master), variantHash = Hash(variant);
        var permission = new SyntheticCachePermission();
        var repair = new WindowsLockScreenCacheRepair(directory, cache, permission, encoder);
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        var mosqueImage = new LockScreenMosqueImage(mosque, Hash(mosque), null, Hash(prayer));

        repair.RefreshMosqueVariants(snapshot, mosqueImage, () => true, CancellationToken.None,
            new[] { "LockScreen_A" });

        Require(Hash(master) == masterHash && Hash(variant) == variantHash && permission.Calls == 0,
            "A journal entry and newer master timestamp must not overwrite a user-image variant without positive mosque content proof.");
        Console.WriteLine("PASS: mtime and slot journal alone cannot authorize a mosque cache write.");
    }

    private static void VerifyCacheCommitBoundaryRejectsChangedMaster(string root)
    {
        string directory = NewDirectory(root, "cache-commit-boundary");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        string prayer = Path.Combine(directory, "prayer.png");
        string mosque = Path.Combine(directory, "mosque.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer)) art.CopyTo(output);
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(mosque)) art.CopyTo(output);

        var encoder = new WpfLockScreenCacheImageEncoder();
        string master = Path.Combine(slot, "LockScreen.jpg");
        string variant = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
        File.Copy(mosque, master);
        encoder.Encode(mosque, variant, 640, 480);
        DateTime masterWrite = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(variant, masterWrite.AddMinutes(-2));
        File.SetLastWriteTimeUtc(master, masterWrite);
        string variantHash = Hash(variant);
        var permission = new SyntheticCachePermission();
        var mutatingEncoder = new MutateMasterAfterEncode(encoder, master, prayer, masterWrite);
        var repair = new WindowsLockScreenCacheRepair(directory, cache, permission, mutatingEncoder);
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        var mosqueImage = new LockScreenMosqueImage(mosque, Hash(mosque), null, Hash(master));

        repair.RefreshMosqueVariants(snapshot, mosqueImage, () => true, CancellationToken.None,
            new[] { "LockScreen_A" });

        Require(Hash(variant) == variantHash && Hash(master) == Hash(prayer) &&
                File.GetLastWriteTimeUtc(master) == masterWrite &&
                !Directory.EnumerateFiles(slot, "*.ayojamaah.tmp").Any(),
            "A master changed after encoding must be rejected by content proof at the replacement boundary.");
        Console.WriteLine("PASS: a cache master changed after encode is rejected before variant replacement.");
    }

    private static void VerifyCacheCommitBoundaryRollsBackMasterChangedDuringReplacement(string root)
    {
        string directory = NewDirectory(root, "cache-commit-race");
        string cache = Path.Combine(directory, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        string prayer = Path.Combine(directory, "prayer.png");
        string mosque = Path.Combine(directory, "mosque.jpg");
        string userImage = Path.Combine(directory, "user.jpg");
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(prayer))
        {
            art.CopyTo(output);
        }
        using (Stream art = LockScreenBundledAssets.OpenFallbackMosque(null))
        using (FileStream output = File.Create(mosque))
        {
            art.CopyTo(output);
        }
        using (Stream art = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(userImage))
        {
            art.CopyTo(output);
        }

        var encoder = new WpfLockScreenCacheImageEncoder();
        string master = Path.Combine(slot, "LockScreen.jpg");
        string variant = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
        File.Copy(mosque, master);
        encoder.Encode(prayer, variant, 640, 480);
        DateTime masterWrite = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(variant, masterWrite.AddMinutes(-2));
        File.SetLastWriteTimeUtc(master, masterWrite);
        string variantHash = Hash(variant);
        string userHash = Hash(userImage);
        bool replacementObserved = false;
        bool StillSelected()
        {
            if (!replacementObserved && !string.Equals(Hash(variant), variantHash, StringComparison.OrdinalIgnoreCase))
            {
                replacementObserved = true;
                File.WriteAllBytes(master, File.ReadAllBytes(userImage));
                File.SetLastWriteTimeUtc(master, masterWrite);
            }
            return true;
        }

        var repair = new WindowsLockScreenCacheRepair(directory, cache, new SyntheticCachePermission(), encoder);
        var snapshot = new LockScreenRestoreSnapshot(3, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, prayer, Hash(prayer), DateTimeOffset.UtcNow, true);
        var mosqueImage = new LockScreenMosqueImage(mosque, Hash(mosque), null, Hash(master));

        repair.RefreshMosqueVariants(snapshot, mosqueImage, StillSelected, CancellationToken.None,
            new[] { "LockScreen_A" });

        Require(replacementObserved && Hash(variant) == variantHash && Hash(master) == userHash &&
                File.GetLastWriteTimeUtc(master) == masterWrite &&
                !Directory.EnumerateFiles(slot, "*.ayojamaah.tmp").Any(),
            "A master changed during variant replacement must roll the old variant back instead of leaving mosque artwork over a user-image slot.");
        Console.WriteLine("PASS: a cache master changed during replacement rolls the previous variant back.");
    }

    private sealed class MutateMasterAfterEncode(
        WpfLockScreenCacheImageEncoder encoder,
        string master,
        string replacement,
        DateTime restoredWriteUtc) : ILockScreenCacheImageEncoder
    {
        public void Encode(string sourcePath, string destinationPath, int width, int height)
        {
            encoder.Encode(sourcePath, destinationPath, width, height);
            File.WriteAllBytes(master, File.ReadAllBytes(replacement));
            File.SetLastWriteTimeUtc(master, restoredWriteUtc);
        }
    }

    private sealed class CacheWriteAfterGrant(WpfLockScreenCacheImageEncoder encoder, SyntheticCachePermission permission)
        : ILockScreenCacheImageEncoder
    {
        public void Encode(string sourcePath, string destinationPath, int width, int height)
        {
            if (destinationPath.EndsWith(".ayojamaah.tmp", StringComparison.Ordinal) && permission.Calls == 0)
                throw new UnauthorizedAccessException("Windows generated a new cache ACL.");
            encoder.Encode(sourcePath, destinationPath, width, height);
        }
    }

    private static async Task VerifyMosqueCleanupOrderingAsync(string root, (int Slideshow, int Spotlight) mode)
    {
        string directory = NewDirectory(root, "mosque-cleanup-order-" + mode);
        string cache = Path.Combine(directory, "ReadOnly");
        string prayer = Path.Combine(directory, "prayer.png");
        string original = Path.Combine(directory, "original.jpg");
        File.WriteAllText(prayer, "synthetic prayer image");
        File.WriteAllBytes(original, SyntheticJpeg);
        var native = new IsolatedLockScreenPlatform { CurrentImagePath = original, ModeFlags = mode };
        bool locked = true;
        var history = new LockScreenOwnedHistoryCleanup(directory,
            () => new WindowsLockScreenHistoryCleanup(cache, Path.Combine(directory, "quarantine"), new SyntheticCachePermission()),
            token => new LockScreenActiveImages(native.ModeFlags, native.ReadImageStreamHashAsync(token).Result, Hash(native.CurrentImagePath!)));
        var store = new FileLockScreenRestoreStore(directory);
        var transaction = new LockScreenImageTransaction(new WindowsLockScreenImageBackend(directory: directory, native: native,
            readSessionLocked: () => locked, ownedHistory: history), store);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var cachedPaths = new List<string>();
        string olderSlot = Path.Combine(cache, "LockScreen_G");
        Directory.CreateDirectory(olderSlot);
        string olderPrayer = Path.Combine(olderSlot, "LockScreen.jpg");
        File.Copy(prayer, olderPrayer);
        File.SetLastWriteTimeUtc(olderPrayer, DateTime.UtcNow.AddHours(-1));
        string originalSlot = Path.Combine(cache, "LockScreen_F");
        Directory.CreateDirectory(originalSlot);
        File.Copy(original, Path.Combine(originalSlot, "LockScreen.jpg"));
        native.AfterImageWrite = () =>
        {
            string source = native.CurrentImagePath!;
            string folder = Path.Combine(cache, $"LockScreen_Rotation_{cachedPaths.Count}");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "LockScreen.jpg");
            if (locked && cachedPaths.Count != 0)
            {
                using FileStream input = File.OpenRead(source);
                using FileStream output = File.Create(path);
                var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
                encoder.Frames.Add(BitmapFrame.Create(input));
                encoder.Save(output);
                native.RenderedImagePath = path;
            }
            else
            {
                File.Copy(source, path);
                native.RenderedImagePath = null;
            }
            File.SetLastWriteTimeUtc(path, File.GetCreationTimeUtc(source).AddSeconds(5));
            cachedPaths.Add(path);
        };

        Require(await transaction.BeginOrExtendAsync(prayer, now, CancellationToken.None, TimeSpan.FromMinutes(1)) ==
                LockScreenTransactionResult.Applied, "Apply must establish the prayer image.");
        native.RenderedHashOverride = Hash(prayer);
        Require(await transaction.RecoverAsync(true, now.AddMinutes(1), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                store.Load() is { PendingMosqueImage: not null, MosqueImage: null } && File.Exists(cachedPaths[0]),
            "A mosque URI alone must not delete the still-rendered prayer cache.");
        native.RenderedHashOverride = null;
        string unrelated = Path.Combine(directory, "unrelated.jpg");
        using (FileStream input = File.OpenRead(cachedPaths[1]))
        using (FileStream output = File.Create(unrelated))
        {
            BitmapFrame mosque = BitmapFrame.Create(input);
            int width = mosque.PixelWidth, height = mosque.PixelHeight;
            var blank = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Gray8,
                null, new byte[width * height], width);
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(blank));
            encoder.Save(output);
        }
        native.RenderedImagePath = unrelated;
        Require(await transaction.RecoverAsync(true, now.AddMilliseconds(60500), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                store.Load() is { PendingMosqueImage: not null, MosqueImage: null } && File.Exists(cachedPaths[0]),
            "A different JPEG of the same size must not confirm the mosque or remove the prayer cache.");
        native.RenderedImagePath = cachedPaths[1];
        Require(await transaction.RecoverAsync(true, now.AddSeconds(61), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                store.Load() is { MosqueImage: not null } && !File.Exists(cachedPaths[0]) && File.Exists(cachedPaths[1]) &&
                File.Exists(olderPrayer) && Hash(native.CurrentImagePath!) != Hash(cachedPaths[1]),
            "A re-encoded mosque must verify; delete the new prayer cache, not the older same-hash cache.");
        string lateVariant = Path.Combine(Path.GetDirectoryName(cachedPaths[1])!, "LockScreen___640_480_notdimmed.jpg");
        File.Copy(cachedPaths[1], lateVariant);
        File.SetLastWriteTimeUtc(lateVariant, File.GetLastWriteTimeUtc(cachedPaths[1]).AddSeconds(1));
        string firstMosque = Hash(native.CurrentImagePath!);
        Require(await transaction.RecoverAsync(true, now.AddSeconds(91), CancellationToken.None) == LockScreenTransactionResult.PendingVerification &&
                store.Load() is { MosqueImage: not null, PendingMosqueImage: null } &&
                !File.Exists(cachedPaths[1]) && !File.Exists(lateVariant) && File.Exists(cachedPaths[2]) &&
                Hash(native.CurrentImagePath!) != firstMosque,
            "A re-encoded rotation must be confirmed and clean up the previous mosque and its late derivative.");
        for (int swap = 2; swap <= 8; swap++)
        {
            Require(await transaction.RecoverAsync(true, now.AddSeconds(61 + swap * 30), CancellationToken.None) ==
                LockScreenTransactionResult.PendingVerification && cachedPaths.Count == swap + 2 &&
                cachedPaths.Take(cachedPaths.Count - 1).All(path => !File.Exists(path)) && File.Exists(cachedPaths[^1]),
                "Only the currently verified mosque remains through the full round and its first wrap.");
        }
        locked = false;
        string finalMosque = cachedPaths[^1];
        if (mode != (0, 0)) native.RenderedHashOverride = Hash(finalMosque);
        Require(await transaction.RecoverAsync(true, now.AddSeconds(302), CancellationToken.None) == LockScreenTransactionResult.Restored &&
                store.Load() is null && native.ModeFlags == mode,
            "Unlock must restore the original mode before removing the mosque cache.");
        if (mode != (0, 0))
        {
            Require(File.Exists(finalMosque), "Dynamic mode flags alone do not prove a different image is rendered.");
            native.RenderedHashOverride = null;
            native.CurrentImagePath = original;
            native.RenderedImagePath = null;
            Require(await transaction.RecoverAsync(true, now.AddSeconds(332), CancellationToken.None) ==
                    LockScreenTransactionResult.NoActiveTransaction, "Idle recovery retries cleanup after Windows changes the stream.");
        }
        Require(!File.Exists(finalMosque) && Hash(native.CurrentImagePath!) == Hash(original) &&
                File.Exists(prayer) && File.Exists(olderPrayer),
            "The last mosque cache must be removed once inactive, preserving source artwork and older history.");
        Console.WriteLine($"PASS: mode={mode}; JPEG re-encoding verifies across rotations; cleanup removes new prayer and mosque slots and keeps the older duplicate.");
    }

    private static async Task VerifyStreamCaptureAndJournalAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-stream");
        string prayer = Path.Combine(root, "bridge-stream-prayer.png");
        File.WriteAllBytes(prayer, [1, 2, 3, 4]);
        string userPicture = Path.Combine(root, "bridge-stream-user.jpg");
        File.WriteAllBytes(userPicture, [9, 8, 7, 6]);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 1),
            CurrentImagePath = userPicture
        };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        LockScreenRestoreSnapshot snapshot = await backend.CaptureSnapshotAsync(prayer,
            DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);

        Require(snapshot.Version == 3 && snapshot.PreviousMode == LockScreenBackgroundMode.Spotlight,
            "A dynamic capture must journal the original mode and current journal version.");
        Require(native.CaptureStreamCalls == 1 && snapshot.BridgeImageSource == LockScreenBridgeSource.NativeStream,
            "The lock-screen stream must be preferred over the embedded bundle.");
        Require(snapshot.BridgeImagePath is not null &&
                LockScreenStatePaths.IsManagedFile(snapshot.BridgeImagePath,
                    LockScreenStatePaths.BridgeImagePrefix, directory) &&
                File.Exists(snapshot.BridgeImagePath) &&
                string.Equals(Hash(snapshot.BridgeImagePath), snapshot.BridgeImageSha256,
                    StringComparison.OrdinalIgnoreCase),
            "The captured bridge must be a hash-verified managed file.");
        Require(snapshot.ActiveBridgeImagePath is null && snapshot.BridgeImageSha256 != snapshot.TemporaryImageSha256,
            "Capture must journal only the original bridge and it must differ from the prayer image.");
    }

    private static async Task VerifyMissingBridgeBlocksDynamicRestoreAsync(string root)
    {
        foreach (bool isSpotlight in new[] { true, false })
        {
            string directory = NewDirectory(root, "bridge-uncorroborated-" + isSpotlight);
            string prayer = Path.Combine(directory, "prayer.png");
            File.WriteAllBytes(prayer, [5, 4, 3, 2, 1]);
            string managed = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = isSpotlight ? (0, 1) : (1, 0),
                CurrentImagePath = managed,
                SpotlightCreativeAvailable = false
            };
            var store = new FileLockScreenRestoreStore(directory);
            var traces = new List<string>();
            var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
                trace: (action, detail) => traces.Add(action + " " + detail));
            var transaction = new LockScreenImageTransaction(backend, store);
            Require(await transaction.BeginOrExtendAsync(prayer, DateTimeOffset.UtcNow, CancellationToken.None) ==
                     LockScreenTransactionResult.Applied && native.CaptureStreamCalls == 1 &&
                     store.Load() is { PreviousImageUnavailable: true, BridgeImagePath: null } && File.Exists(managed),
                "An uncorroborated stream must not be treated as the original, but apply still proceeds.");
            int writes = native.ImageWriteCalls;
            (int, int) modeBefore = native.ModeFlags;
            Require(await transaction.RestoreAsync(CancellationToken.None) ==
                     LockScreenTransactionResult.PreviousImageUnverified,
                "Without a verified bridge a dynamic restore must report the original as unverified instead of claiming success.");
            Require(native.ModeFlags == modeBefore && native.ImageWriteCalls == writes &&
                    store.Load() is { RestoreBlockedReason: not null },
                "A blocked dynamic restore must leave the mode and image untouched and keep the blocked journal.");
            Require(traces.Any(line => line.StartsWith("restore-picture-source ", StringComparison.Ordinal) &&
                                       line.Contains("owned=no", StringComparison.Ordinal)) &&
                    traces.Any(line => line.StartsWith("restore-skip ", StringComparison.Ordinal)),
                "A blocked restore must record why the Picture source was not replaced.");
        }
    }

    private static async Task VerifyDynamicManualRestoreInstallsBridgeFirstAsync(string root)
    {
        foreach (bool isSpotlight in new[] { true, false })
        {
            string directory = NewDirectory(root, "bridge-manual-" + isSpotlight);
            string prayer = Path.Combine(directory, "prayer.png");
            File.WriteAllBytes(prayer, [9, 8, 7, 6, 5]);
            // A user-owned source whose bytes match the rendered stream lets the dynamic
            // bridge be corroborated, which is what the manual restore has to install.
            string userImage = Path.Combine(directory, "user-slide.jpg");
            File.WriteAllBytes(userImage, SyntheticJpeg);
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = isSpotlight ? (0, 1) : (1, 0),
                CurrentImagePath = userImage
            };
            var store = new FileLockScreenRestoreStore(directory);
            var traces = new List<string>();
            var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
                trace: (action, detail) => traces.Add(action + " " + detail));
            var transaction = new LockScreenImageTransaction(backend, store);
            DateTimeOffset now = DateTimeOffset.UtcNow;

            Require(await transaction.BeginOrExtendAsync(prayer, now, CancellationToken.None) ==
                    LockScreenTransactionResult.Applied,
                "The manual-restore fixture must first apply the prayer image.");
            LockScreenRestoreSnapshot applied = store.Load()!;
            Require(applied.BridgeImagePath is not null && applied.BridgeImageSha256 is not null,
                "The dynamic fixture must journal a verified bridge image.");
            string temporary = applied.TemporaryImagePath;
            string bridgeHash = applied.BridgeImageSha256!;
            int writes = native.ImageWriteCalls;

            // Manual restore runs while the desktop is unlocked and the lease has not expired.
            Require(await transaction.RestoreAsync(CancellationToken.None) == LockScreenTransactionResult.Restored &&
                    store.Load() is null,
                "An unlocked manual dynamic restore must finish and close the journal.");
            Require(native.ModeFlags == (isSpotlight ? (0, 1) : (1, 0)) && native.ImageWriteCalls == writes + 1 &&
                    native.CurrentImagePath is not null &&
                    Path.GetFileName(native.CurrentImagePath) != Path.GetFileName(temporary) &&
                    Hash(native.CurrentImagePath) == bridgeHash,
                "Manual dynamic restore must select the verified bridge image before restoring the mode flags.");
            Require(traces.Any(line => line.StartsWith("restore-picture-source ", StringComparison.Ordinal) &&
                                       line.Contains("owned=yes", StringComparison.Ordinal)),
                "The restore must trace that the Picture source was replaced with a verified image.");
        }
    }

    private static async Task VerifyPictureRestoreRefusesApplicationArtworkAsync(string root)
    {
        string directory = NewDirectory(root, "restore-picture-no-source");
        string prayer = Path.Combine(directory, "prayer.png");
        File.WriteAllBytes(prayer, [7, 7, 7, 1]);
        string missing = Path.Combine(directory, "user-picture.jpg");
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), MissingImagePath = missing };
        var store = new FileLockScreenRestoreStore(directory);
        var traces = new List<string>();
        var transaction = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: directory, native: native,
                trace: (action, detail) => traces.Add(action + " " + detail)), store);

        Require(await transaction.BeginOrExtendAsync(prayer, DateTimeOffset.UtcNow, CancellationToken.None) ==
                LockScreenTransactionResult.Applied &&
                store.Load() is { PreviousImageUnavailable: true, PreviousImagePath: null },
            "Picture mode with an unreadable original still applies the prayer image and records the missing original.");
        int writes = native.ImageWriteCalls;
        Require(await transaction.RestoreAsync(CancellationToken.None) ==
                LockScreenTransactionResult.PreviousImageUnverified,
            "A Picture restore without a verified original must report it as unverified, never install app artwork.");
        Require(native.ImageWriteCalls == writes && native.ModeFlags == (0, 0) &&
                store.Load() is { RestoreBlockedReason: not null, PreviousImagePath: null },
            "The prayer image must stay selected and the blocked journal must be retained for the repair window.");
        Require(traces.Any(line => line.StartsWith("restore-picture-source ", StringComparison.Ordinal) &&
                                   line.Contains("owned=no", StringComparison.Ordinal)) &&
                traces.Any(line => line.StartsWith("restore-skip ", StringComparison.Ordinal)),
            "The blocked Picture restore must record why it refused to replace the source.");
    }

    private static async Task VerifyRepairImageIsNotAPictureOriginalAsync(string root)
    {
        string directory = NewDirectory(root, "restore-repair-source");
        string prayer = Path.Combine(directory, "prayer.png");
        File.WriteAllBytes(prayer, [3, 3, 3, 9]);
        string repair = Path.Combine(directory, LockScreenStatePaths.RepairImagePrefix + "leftover.jpg");
        File.WriteAllBytes(repair, [0xFF, 0xD8, 0xFF, 0xE0, 0x09, 0x09]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = repair };
        var store = new FileLockScreenRestoreStore(directory);
        var transaction = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: directory, native: native), store);

        Require(await transaction.BeginOrExtendAsync(prayer, DateTimeOffset.UtcNow, CancellationToken.None) ==
                LockScreenTransactionResult.Applied && store.Load() is { PreviousImagePath: null },
            "An application repair image must never be captured as the user's previous Picture image.");

        // The same managed repair file is usable once the provenance record proves it
        // came from the user's own photo; otherwise every test after a repair fails.
        string owned = NewDirectory(root, "restore-repair-provenance");
        string ownedPrayer = Path.Combine(owned, "prayer.png");
        File.WriteAllBytes(ownedPrayer, [7, 1, 4, 2]);
        string ownedRepair = Path.Combine(owned, LockScreenStatePaths.RepairImagePrefix + "user.jpg");
        File.WriteAllBytes(ownedRepair, SyntheticJpeg);
        new LockScreenRepairProvenanceStore(owned).Save(new LockScreenRepairImageProvenance(
            ownedRepair, Hash(ownedRepair), LockScreenRepairSource.User));
        var ownedNative = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = ownedRepair };
        var ownedStore = new FileLockScreenRestoreStore(owned);
        var ownedTransaction = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: owned, native: ownedNative), ownedStore);

        LockScreenTransactionResult ownedResult = await ownedTransaction.BeginOrExtendAsync(
            ownedPrayer, DateTimeOffset.UtcNow, CancellationToken.None);
        LockScreenRestoreSnapshot? ownedSnapshot = ownedStore.Load();
        Require(ownedResult == LockScreenTransactionResult.Applied && ownedSnapshot is { PreviousImagePath: not null } &&
                File.Exists(ownedSnapshot.PreviousImagePath) &&
                string.Equals(Hash(ownedSnapshot.PreviousImagePath), Hash(ownedRepair), StringComparison.OrdinalIgnoreCase),
            "A repair copy with matching user provenance must be captured so the next test can restore it.");
    }

    private static async Task VerifyCreativeChangeAtApplySkipsAsync(string root)
    {
        string directory = NewDirectory(root, "spotlight-changed-before-write");
        string prayer = Path.Combine(directory, "prayer.png");
        File.WriteAllBytes(prayer, [8, 4, 2, 1]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1) };
        native.BeforeImageWrite = () => native.SpotlightCreativeAvailable = false;
        var store = new FileLockScreenRestoreStore(directory);
        var transaction = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: directory, native: native), store);
        Require(await transaction.BeginOrExtendAsync(prayer, DateTimeOffset.UtcNow, CancellationToken.None) ==
                LockScreenTransactionResult.PreviousImageUnverified && store.Load() is null &&
                native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0,
            "If Spotlight refreshes its creative before the setter, skip without leaving a recovery journal.");
    }

    private static async Task VerifyVersionOneRestoresModeOnlyAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-v1-restore");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [41, 42]);
        var snapshot = new LockScreenRestoreSnapshot(1, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 0),
            CurrentImagePath = temporary
        };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        await backend.RestoreAsync(snapshot, CancellationToken.None);

        Require(native.ImageWriteCalls == 0 && native.ModeFlags == (0, 1) && backend.IsRestored(snapshot),
            "A version 1 dynamic journal must restore by mode only, without selecting a bridge image.");
    }

    private static async Task VerifyBridgeRestoreSelectsBeforeFlagsAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-v2-restore");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [51, 52]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.NativeStream);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 0),
            CurrentImagePath = temporary
        };
        var store = new FileLockScreenRestoreStore(directory);
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            persistSnapshot: store.Save);
        store.Save(snapshot);

        await backend.RestoreAsync(snapshot, CancellationToken.None);
        LockScreenRestoreSnapshot restored = store.Load()!;
        Require(native.ImageWriteCalls == 1 && native.ModeFlags == (0, 1) &&
                restored.ActiveBridgeImagePath is not null &&
                native.CurrentImagePath == restored.ActiveBridgeImagePath &&
                backend.IsRestored(restored),
            "Version 2 restore must select a fresh bridge image before restoring the dynamic flags.");
        Require(File.Exists(restored.BridgeImagePath!) && File.Exists(restored.ActiveBridgeImagePath!),
            "Both the captured bridge and its fresh repaint copy must remain until cleanup.");
    }

    private static async Task VerifyEmbeddedBundleBridgeBlocksRestoreAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-embedded-bundle-blocked");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [61, 62]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.EmbeddedBundle);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 0),
            CurrentImagePath = bridge
        };
        var store = new FileLockScreenRestoreStore(directory);
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            persistSnapshot: store.Save);
        store.Save(snapshot);

        bool blocked = false;
        try
        {
            await backend.RestoreAsync(snapshot, CancellationToken.None);
        }
        catch (LockScreenPreviousImageUnverifiedException)
        {
            blocked = true;
        }

        Require(blocked && native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                native.ModeFlags == (0, 0) && File.Exists(bridge),
            "An EmbeddedBundle v2 bridge must block restore without any native image or mode write.");

        var transaction = new LockScreenImageTransaction(backend, store);
        LockScreenTransactionResult result = await transaction.RestoreAsync(CancellationToken.None);
        Require(result == LockScreenTransactionResult.PreviousImageUnverified &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "A blocked EmbeddedBundle restore must keep a journal that the explicit Picture repair can resolve.");
    }

    private static async Task VerifyLegacyPictureRestoreRefusesApplicationArtworkAsync(string root)
    {
        foreach (int version in new[] { 1, 2 })
        {
            string directory = NewDirectory(root, $"legacy-picture-artwork-v{version}");
            string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png",
                [(byte)version, 71, 72]);
            string previous = Path.Combine(directory,
                LockScreenStatePaths.RestoreImagePrefix + $"legacy-v{version}.png");
            using (Stream artwork = LockScreenBundledAssets.OpenPrayerArtwork())
            using (FileStream output = File.Create(previous))
            {
                artwork.CopyTo(output);
            }
            var snapshot = new LockScreenRestoreSnapshot(version, LockScreenBackgroundMode.Picture, 0, 0,
                previous, Hash(previous), temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
                RestoreRequested: true);
            var store = new FileLockScreenRestoreStore(directory);
            var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = temporary };
            var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
                persistSnapshot: store.Save);
            store.Save(snapshot);
            var transaction = new LockScreenImageTransaction(backend, store);

            LockScreenTransactionResult result = await transaction.RestoreAsync(CancellationToken.None);

            Require(result == LockScreenTransactionResult.PreviousImageUnverified &&
                    native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                    native.ModeFlags == (0, 0) &&
                    store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
                $"A version {version} Picture journal containing application artwork must block restore without any native write.");
        }
    }

    private static async Task VerifyLegacyMissingBridgeBlocksRestoreAsync(string root)
    {
        string directory = NewDirectory(root, "legacy-missing-native-bridge");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [81, 82]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.NativeStream);
        var store = new FileLockScreenRestoreStore(directory);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = temporary };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            persistSnapshot: store.Save);
        store.Save(snapshot);
        File.Delete(bridge);
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult? result = null;
        Exception? failure = null;
        try { result = await transaction.RestoreAsync(CancellationToken.None); }
        catch (Exception ex) { failure = ex; }

        Require(failure is null && result == LockScreenTransactionResult.PreviousImageUnverified &&
                native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "A missing legacy NativeStream source must become a blocked journal, not an active journal that blocks every repair.");
    }

    private static async Task VerifyLegacyTransientBridgeFailureRemainsRetryableAsync(string root)
    {
        string directory = NewDirectory(root, "legacy-transient-native-bridge");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [91, 92]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.NativeStream);
        var store = new FileLockScreenRestoreStore(directory);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = temporary };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            persistSnapshot: store.Save);
        store.Save(snapshot);
        var transaction = new LockScreenImageTransaction(backend, store);

        using (FileStream exclusive = new(bridge, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            LockScreenTransactionResult pending = await transaction.RestoreAsync(CancellationToken.None);
            Require(pending == LockScreenTransactionResult.PendingVerification &&
                    store.Load() is { RestoreBlockedReason: null },
                "A transient file lock on a legacy restore source must remain retryable instead of becoming no-verified-source.");
        }

        LockScreenTransactionResult retry = await transaction.RestoreAsync(CancellationToken.None);
        Require(retry == LockScreenTransactionResult.Restored && store.Load() is null &&
                native.ImageWriteCalls == 1 && native.ModeFlags == (0, 1),
            "A legacy restore must succeed after the transient source lock is released.");
    }

    private static async Task VerifyForcedUpdateQuarantinesBlockedLegacyRestoreAsync(string root)
    {
        string directory = NewDirectory(root, "legacy-forced-update-artwork");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [101, 102]);
        string previous = Path.Combine(directory, LockScreenStatePaths.RestoreImagePrefix + "legacy-artwork.png");
        using (Stream artwork = LockScreenBundledAssets.OpenPrayerArtwork())
        using (FileStream output = File.Create(previous))
        {
            artwork.CopyTo(output);
        }
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Picture, 0, 0,
            previous, Hash(previous), temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true);
        var store = new FileLockScreenRestoreStore(directory);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = temporary };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            persistSnapshot: store.Save);
        store.Save(snapshot);
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.ForceRestoreForUpdateAsync(CancellationToken.None);
        string liveJournal = Path.Combine(directory, LockScreenStatePaths.JournalFileName);
        string updateJournal = Path.Combine(directory, LockScreenStatePaths.UpdateRecoveryFileName);

        Require(result == LockScreenTransactionResult.ForcedRestored &&
                native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                !File.Exists(liveJournal) && File.Exists(updateJournal),
            "Forced update must quarantine a blocked legacy journal instead of installing application artwork or deleting the evidence.");
        Require(store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "The quarantined legacy journal must retain its no-verified-source reason for the next startup.");
    }

    private static void VerifyRestoredVerificationRules(string root)
    {
        string directory = NewDirectory(root, "bridge-verification");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [71, 72]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        string userPicture = Path.Combine(root, "bridge-verification-user.jpg");
        File.WriteAllBytes(userPicture, [81, 82]);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.NativeStream);

        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = temporary };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        Require(!backend.IsRestored(snapshot) &&
                backend.CheckTemporaryImage(snapshot) == LockScreenImageOwnership.TemporaryImage,
            "Version 2 must not accept restored flags while the prayer image is still the active URI.");

        native.CurrentImagePath = bridge;
        Require(backend.CheckTemporaryImage(snapshot) == LockScreenImageOwnership.BridgeImage &&
                backend.IsRestored(snapshot),
            "The exact captured bridge identity with a matching hash must verify as restored.");

        native.CurrentImagePath = userPicture;
        Require(backend.CheckTemporaryImage(snapshot) == LockScreenImageOwnership.DifferentImage &&
                backend.IsRestored(snapshot),
            "A distinct user-chosen URI after the original flags must be preserved as an external change.");

        native.CurrentImagePath = null;
        Require(!backend.IsRestored(snapshot with { RestoreRequested = false }) &&
                !backend.IsRestored(snapshot with { RestoreRequested = false, IsApplied = false }) &&
                backend.IsRestored(snapshot),
            "A hidden dynamic URI must only verify restoration after restore was requested, never from matching flags alone.");

        File.Delete(temporary);
        native.CurrentImagePath = temporary;
        Require(backend.CheckTemporaryImage(snapshot) == LockScreenImageOwnership.Unknown &&
                !backend.IsRestored(snapshot),
            "A missing prayer image URI must remain indeterminate instead of closing the journal.");
    }

    private static void VerifyCleanupFailsClosed(string root)
    {
        string directory = NewDirectory(root, "bridge-cleanup-fail-closed");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [91, 92]);
        string userPicture = Path.Combine(root, "bridge-cleanup-user.jpg");
        File.WriteAllBytes(userPicture, [93, 94]);
        var snapshot = new LockScreenRestoreSnapshot(1, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = null };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);
        Require(File.Exists(temporary),
            "Cleanup must not delete a managed file while the active URI cannot be read.");

        native.CurrentImagePath = userPicture;
        backend.Cleanup(snapshot);
        Require(!File.Exists(temporary),
            "Cleanup may delete an inactive managed file once the active URI is readable.");
    }

    private static async Task VerifyOrphanCleanupIncludesBridgeAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-orphan-cleanup");
        string prayer = Path.Combine(root, "bridge-orphan-prayer.png");
        File.WriteAllBytes(prayer, [101, 102]);
        string userPicture = Path.Combine(root, "bridge-orphan-user.jpg");
        File.WriteAllBytes(userPicture, [103, 104]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = userPicture };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        LockScreenRestoreSnapshot first = await backend.CaptureSnapshotAsync(prayer,
            DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);
        LockScreenRestoreSnapshot second = await backend.CaptureSnapshotAsync(prayer,
            DateTimeOffset.UtcNow.AddMinutes(6), CancellationToken.None);

        Require(first.BridgeImagePath is not null && second.BridgeImagePath is not null &&
                first.BridgeImagePath != second.BridgeImagePath && !File.Exists(first.BridgeImagePath) &&
                File.Exists(second.BridgeImagePath),
            "Orphan cleanup must remove stale bridge captures but never the new capture.");
    }

    private static void VerifyLegacyCleanupQueuePreserved(string root)
    {
        string directory = NewDirectory(root, "bridge-cleanup-queue-bundle");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [131, 132]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        string temporaryHash = Hash(temporary);
        string bridgeHash = Hash(bridge);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, temporaryHash, DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: bridgeHash,
            BridgeImageSource: LockScreenBridgeSource.EmbeddedBundle);
        string currentUser = Path.Combine(directory, "current-user.jpg");
        File.WriteAllBytes(currentUser, [211, 212]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = currentUser };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        string queue = Path.Combine(directory, "history-cleanup-hashes.json");
        string originalQueue = JsonSerializer.Serialize(new[] { bridgeHash });
        File.WriteAllText(queue, originalQueue);

        backend.Cleanup(snapshot);

        Require(File.ReadAllText(queue) == originalQueue,
            "Recovery must leave the legacy hash-only queue untouched.");
        Require(!File.Exists(bridge) && !File.Exists(temporary),
            "Inactive managed copies can still be removed without changing Windows history.");
        Require(File.Exists(currentUser), "Cleanup must preserve the selected user image.");
    }

    private static void VerifyNativeStreamBridgeIsNotQueued(string root)
    {
        string directory = NewDirectory(root, "bridge-cleanup-queue-stream");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [133, 134]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        string temporaryHash = Hash(temporary);
        string bridgeHash = Hash(bridge);
        var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, temporaryHash, DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: bridgeHash,
            BridgeImageSource: LockScreenBridgeSource.NativeStream);
        string currentUser = Path.Combine(directory, "current-user.jpg");
        File.WriteAllBytes(currentUser, [213, 214]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = currentUser };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);

        string[] queued = ReadQueue(directory);
        Require(queued.Length == 0, "Dynamic recovery must not queue any hash-only Windows history deletion.");
        Require(!File.Exists(bridge) && !File.Exists(temporary),
            "The managed bridge and prayer files are still deleted after queueing.");
        Require(File.Exists(currentUser), "Cleanup must preserve the selected user image.");
    }

    private static void VerifyCleanupPreservesActiveOrUnreadableBridge(string root)
    {
        foreach (bool unreadable in new[] { false, true })
        {
            string directory = NewDirectory(root, "bridge-cleanup-protected-" + unreadable);
            string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [215, 216]);
            string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
            var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
                null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
                RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
                BridgeImageSource: LockScreenBridgeSource.EmbeddedBundle);
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = (0, 1), CurrentImagePath = unreadable ? null : bridge
            };
            new WindowsLockScreenImageBackend(directory: directory, native: native).Cleanup(snapshot);
            Require(File.Exists(bridge), "An active bridge or unreadable current URI must not authorize deletion.");
            Require(!unreadable || File.Exists(temporary), "Unknown current source must retain all managed candidates.");
            Require(ReadQueue(directory).Length == 0, "An unverified bridge cannot authorize history cleanup.");
        }
        Console.WriteLine("PASS: cleanup retains active or unreadable bridge sources without enqueueing them.");
    }

    private static void VerifyPictureCleanupQueuesNothing(string root)
    {
        string directory = NewDirectory(root, "bridge-cleanup-queue-picture");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [151, 152]);
        string previous = WriteManaged(directory, LockScreenStatePaths.RestoreImagePrefix, ".jpg", [153, 154]);
        var snapshot = new LockScreenRestoreSnapshot(1, LockScreenBackgroundMode.Picture, 0, 0,
            previous, Hash(previous), temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 0), CurrentImagePath = previous };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);

        Require(!File.Exists(Path.Combine(directory, "history-cleanup-hashes.json")),
            "Picture cleanup must keep using the cache-repair slot removal without queueing hashes.");
    }

    private static string[] ReadQueue(string directory)
    {
        string path = Path.Combine(directory, "history-cleanup-hashes.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) ?? [] : [];
    }

    private static void VerifyJournalVersionRules(string root)
    {
        string directory = NewDirectory(root, "bridge-journal-rules");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [111, 112]);
        string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
        var store = new FileLockScreenRestoreStore(directory);
        var versionTwo = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Slideshow, 1, 0,
            null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
            BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
            BridgeImageSource: LockScreenBridgeSource.EmbeddedBundle);
        store.Save(versionTwo);
        LockScreenRestoreSnapshot loaded = store.Load()!;
        Require(loaded.Version == 2 && loaded.BridgeImagePath == bridge &&
                loaded.BridgeImageSource == LockScreenBridgeSource.EmbeddedBundle,
            "A version 2 dynamic journal must round-trip its bridge identity.");

        store.Delete();
        store.Save(versionTwo with { Version = 1, BridgeImagePath = null, BridgeImageSha256 = null,
            BridgeImageSource = LockScreenBridgeSource.None });
        Require(store.Load()!.Version == 1,
            "A version 1 dynamic journal must still load for mode-only recovery.");

        bool missingBridgeRejected = false;
        try
        {
            store.Save(versionTwo with { BridgeImagePath = null, BridgeImageSha256 = null,
                BridgeImageSource = LockScreenBridgeSource.None });
        }
        catch (InvalidDataException) { missingBridgeRejected = true; }
        Require(missingBridgeRejected,
            "A version 2 dynamic journal without a bridge must be rejected.");

        string restore = WriteManaged(directory, LockScreenStatePaths.RestoreImagePrefix, ".jpg", [121, 122]);
        bool pictureBridgeRejected = false;
        try
        {
            store.Save(versionTwo with
            {
                PreviousMode = LockScreenBackgroundMode.Picture,
                PreviousSlideshowEnabled = 0,
                PreviousSpotlightEnabled = 0,
                PreviousImagePath = restore,
                PreviousImageSha256 = Hash(restore)
            });
        }
        catch (InvalidDataException) { pictureBridgeRejected = true; }
        Require(pictureBridgeRejected,
            "A Picture-mode journal must reject dynamic bridge fields.");
    }

    private static string NewDirectory(string root, string name)
    {
        string directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static string WriteManaged(string directory, string prefix, string extension, byte[] bytes)
    {
        string path = Path.Combine(directory, prefix + Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
