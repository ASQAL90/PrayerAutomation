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
        await VerifyStreamCaptureAndJournalAsync(root);
        await VerifyPrayerHashFallsBackToBundleAsync(root);
        await VerifyManagedSourceFallsBackToBundleAsync(root);
        await VerifyEmbeddedBundleFailureIsFatalAsync(root);
        await VerifyVersionOneRestoresModeOnlyAsync(root);
        await VerifyBridgeRestoreSelectsBeforeFlagsAsync(root);
        await VerifyCrashAfterBridgeSkipsSecondSelectionAsync(root);
        VerifyRestoredVerificationRules(root);
        VerifyCleanupFailsClosed(root);
        await VerifyOrphanCleanupIncludesBridgeAsync(root);
        VerifyDynamicCleanupQueuesBridge(root);
        VerifyNativeStreamBridgeIsNotQueued(root);
        VerifyVersionOneCleanupQueuesPrayerOnly(root);
        VerifyPictureCleanupQueuesNothing(root);
        VerifyJournalVersionRules(root);
        Console.WriteLine("PASS: bridge capture, v2 journaling, restore ordering, and fail-closed cleanup.");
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

    private static async Task VerifyPrayerHashFallsBackToBundleAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-prayer-hash");
        string prayer = Path.Combine(root, "bridge-prayer-hash.png");
        File.WriteAllBytes(prayer, [5, 4, 3, 2, 1]);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 1),
            CurrentImagePath = null,
            CaptureStreamBytes = File.ReadAllBytes(prayer)
        };
        int bundleCalls = 0;
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            bridgeBundleProvider: (destination, _) =>
            {
                bundleCalls++;
                File.WriteAllBytes(destination, SyntheticJpeg);
                return Hash(destination);
            });
        LockScreenRestoreSnapshot snapshot = await backend.CaptureSnapshotAsync(prayer,
            DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);

        Require(bundleCalls == 1 && snapshot.BridgeImageSource == LockScreenBridgeSource.EmbeddedBundle,
            "A stream equal to the prayer image must fall back to an embedded mosque image.");
        Require(snapshot.BridgeImagePath is not null && File.Exists(snapshot.BridgeImagePath) &&
                Hash(snapshot.BridgeImagePath) != snapshot.TemporaryImageSha256,
            "The bundle fallback must be a distinct, existing bridge image.");
    }

    private static async Task VerifyManagedSourceFallsBackToBundleAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-managed-source");
        string prayer = Path.Combine(root, "bridge-managed-source.png");
        File.WriteAllBytes(prayer, [11, 12, 13, 14]);
        string managedTemporary = Path.Combine(directory,
            LockScreenStatePaths.TemporaryImagePrefix + "prior.png");
        File.WriteAllBytes(managedTemporary, [21, 22, 23, 24]);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 1),
            CurrentImagePath = managedTemporary
        };
        int bundleCalls = 0;
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            bridgeBundleProvider: (destination, _) =>
            {
                bundleCalls++;
                File.WriteAllBytes(destination, SyntheticJpeg);
                return Hash(destination);
            });
        LockScreenRestoreSnapshot snapshot = await backend.CaptureSnapshotAsync(prayer,
            DateTimeOffset.UtcNow.AddMinutes(5), CancellationToken.None);

        Require(bundleCalls == 1 && snapshot.BridgeImageSource == LockScreenBridgeSource.EmbeddedBundle,
            "A managed native image URI must never become the bridge source.");
    }

    private static async Task VerifyEmbeddedBundleFailureIsFatalAsync(string root)
    {
        string directory = NewDirectory(root, "bridge-bundle-failure");
        string prayer = Path.Combine(root, "bridge-bundle-failure.png");
        File.WriteAllBytes(prayer, [31, 32, 33]);
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 1),
            FailCaptureStream = true
        };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native,
            bridgeBundleProvider: (_, _) => throw new InvalidDataException("Synthetic bundle failure."));
        bool failed = false;
        try
        {
            await backend.CaptureSnapshotAsync(prayer, DateTimeOffset.UtcNow.AddMinutes(5),
                CancellationToken.None);
        }
        catch (InvalidDataException) { failed = true; }

        Require(failed && Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).All(path =>
                !Path.GetFileName(path).StartsWith(LockScreenStatePaths.BridgeImagePrefix, StringComparison.Ordinal)),
            "A failed bundle fallback must not leave a bridge file behind.");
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

    private static void VerifyDynamicCleanupQueuesBridge(string root)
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
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = bridge };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);

        string[] queued = ReadQueue(directory);
        Require(queued.Length == 2 && queued.Contains(temporaryHash) && queued.Contains(bridgeHash),
            "Cleanup of the bundled bridge must queue both the prayer image and the bridge image hash.");
        Require(!File.Exists(bridge) && !File.Exists(temporary),
            "The managed bridge and prayer files are still deleted after queueing.");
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
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = bridge };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);

        string[] queued = ReadQueue(directory);
        Require(queued.Length == 1 && queued[0] == temporaryHash && !queued.Contains(bridgeHash),
            "A captured stream keeps the user's own bytes, so only the prayer hash may be queued.");
        Require(!File.Exists(bridge) && !File.Exists(temporary),
            "The managed bridge and prayer files are still deleted after queueing.");
    }

    private static void VerifyVersionOneCleanupQueuesPrayerOnly(string root)
    {
        string directory = NewDirectory(root, "bridge-cleanup-queue-v1");
        string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [141, 142]);
        string temporaryHash = Hash(temporary);
        var snapshot = new LockScreenRestoreSnapshot(1, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, temporary, temporaryHash, DateTimeOffset.UtcNow.AddMinutes(5), true,
            RestoreRequested: true);
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = temporary };
        var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);

        backend.Cleanup(snapshot);

        string[] queued = ReadQueue(directory);
        Require(queued.Length == 1 && queued[0] == temporaryHash,
            "A version 1 dynamic journal has no bridge and may queue only the prayer image.");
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
