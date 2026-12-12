using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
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
        await VerifyUnverifiedOriginalSkipsApplyAsync(root);
        await VerifyStreamCaptureAndJournalAsync(root);
        await VerifyUncorroboratedStreamSkipsAsync(root);
        await VerifyCreativeChangeAtApplySkipsAsync(root);
        await VerifyVersionOneRestoresModeOnlyAsync(root);
        await VerifyBridgeRestoreSelectsBeforeFlagsAsync(root);
        await VerifyCrashAfterBridgeSkipsSecondSelectionAsync(root);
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

    private static async Task VerifyUnverifiedOriginalSkipsApplyAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-unverified-original");
        string prayer = Path.Combine(root, "bridge-unverified-prayer.png");
        File.WriteAllBytes(prayer, [8, 4, 2, 1]);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), FailCaptureStream = true };
        var store = new FileLockScreenRestoreStore(directory);
        var transaction = new LockScreenImageTransaction(
            new WindowsLockScreenImageBackend(directory: directory, native: native), store);

        LockScreenTransactionResult result = await transaction.BeginOrExtendAsync(
            prayer, DateTimeOffset.UtcNow, CancellationToken.None);

        Require(result == LockScreenTransactionResult.PreviousImageUnverified && native.ImageWriteCalls == 0 &&
                native.ModeWriteCalls == 0 && native.ModeFlags == (0, 1) && store.Load() is null &&
                !Directory.EnumerateFiles(directory).Any(),
            "An unavailable Spotlight original must skip apply without Windows writes, a journal, or orphan files.");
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

        Require(snapshot.Version == 2 && snapshot.PreviousMode == LockScreenBackgroundMode.Spotlight,
            "A dynamic capture must journal with version 2 and the previous mode.");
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

    private static async Task VerifyUncorroboratedStreamSkipsAsync(string root)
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
            var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
            var transaction = new LockScreenImageTransaction(backend, store);
            Require(await transaction.BeginOrExtendAsync(prayer, DateTimeOffset.UtcNow, CancellationToken.None) ==
                    LockScreenTransactionResult.PreviousImageUnverified && native.CaptureStreamCalls == 1 &&
                    native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 && store.Load() is null &&
                    File.Exists(managed) && Directory.EnumerateFiles(directory).Count() == 2,
                "A readable stream without a verified provider or Slideshow source must not change Windows.");
        }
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

    private static async Task VerifyCrashAfterBridgeSkipsSecondSelectionAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-crash-after-selection");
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
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
        await backend.RestoreAsync(snapshot, CancellationToken.None);

        Require(native.ImageWriteCalls == 0 && native.ModeFlags == (0, 1),
            "A crash after selecting the bridge must resume with flags only, without a second image write.");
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
