using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PrayerAutomation.UI;

/// <summary>Behavioral regression checks for the guided lock-screen repair service.</summary>
internal static class LockScreenModeRepairSmoke
{
    internal static async Task RunAsync(string root)
    {
        await VerifyPictureRepairRejectsUntrustedSourcesAsync(root);
        await VerifyPictureRepairAcceptsUserSourceAsync(root);
        await VerifyPictureRepairRetainsTargetAfterVerificationFailureAsync(root);
        await VerifySpotlightCompletionRequiresCreativeMatchAsync(root);
        await VerifySpotlightPendingEvidenceAsync(root);
        VerifyBlockedJournalScopesServiceMutations(root);
        VerifyManagedDeviceBlocksMutations(root);
        await VerifyPictureJunctionSourceRejectedAsync(root);
    }

    private static async Task VerifyPictureRepairRejectsUntrustedSourcesAsync(string root)
    {
        foreach (string kind in new[] { "managed", "application-artwork" })
        {
            string directory = Path.Combine(root, "repair-reject-" + kind);
            string managed = Path.Combine(directory, "managed");
            string outside = Path.Combine(directory, "outside");
            Directory.CreateDirectory(managed);
            Directory.CreateDirectory(outside);

            string source = kind == "managed"
                ? WriteBitmap(Path.Combine(managed, LockScreenStatePaths.TemporaryImagePrefix + "managed.bmp"))
                : WritePrayerArtwork(Path.Combine(outside, "known-prayer-artwork.png"));
            string sentinel = WriteBitmap(Path.Combine(outside, "windows-selected.bmp"));
            var store = new FileLockScreenRestoreStore(managed);
            LockScreenRestoreSnapshot blocked = CreateBlockedJournal(managed);
            store.Save(blocked);
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = (0, 0),
                CurrentImagePath = sentinel
            };
            var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety);

            LockScreenRepairOutcome outcome = await service.ReapplyPictureAsync(source, CancellationToken.None);

            LockScreenRestoreSnapshot? retained = store.Load();
            Require(!outcome.Ok && outcome.Reason == LockScreenRepairFailureReason.VerificationFailed &&
                    native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                    native.ImageReadCalls == 0 && native.ModeReadCalls == 1 &&
                    string.Equals(native.CurrentImagePath, sentinel, StringComparison.OrdinalIgnoreCase) &&
                    !Directory.EnumerateFiles(managed, LockScreenModeRepair.RepairImagePrefix + "*").Any() &&
                    new LockScreenRepairProvenanceStore(managed).Load() is null &&
                    retained is not null &&
                    retained.RestoreBlockedReason == LockScreenRestoreStatus.BlockedNoVerifiedSource &&
                    retained.RestoreAtUtc == blocked.RestoreAtUtc &&
                    retained.TemporaryImagePath == blocked.TemporaryImagePath,
                $"An untrusted {kind} Picture source must be rejected before copy, native write, provenance, or blocked-journal resolution.");
        }
    }

    private static async Task VerifyPictureRepairAcceptsUserSourceAsync(string root)
    {
        string directory = Path.Combine(root, "repair-accept-user");
        string managed = Path.Combine(directory, "managed");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        string source = WriteBitmap(Path.Combine(outside, "user-photo.bmp"));
        string sentinel = WriteBitmap(Path.Combine(outside, "windows-selected.bmp"));
        var store = new FileLockScreenRestoreStore(managed);
        store.Save(CreateBlockedJournal(managed));
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 0),
            CurrentImagePath = sentinel
        };
        var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety);

        LockScreenRepairOutcome outcome = await service.ReapplyPictureAsync(source, CancellationToken.None);

        LockScreenRepairImageProvenance? provenance = new LockScreenRepairProvenanceStore(managed).Load();
        string expectedHash = Hash(source);
        Require(outcome.Ok && outcome.Reason == LockScreenRepairFailureReason.None &&
                native.ImageWriteCalls == 1 && native.ModeWriteCalls == 0 &&
                native.ModeReadCalls == 2 && native.ImageReadCalls == 1 &&
                native.CurrentImagePath is not null &&
                Path.GetFileName(native.CurrentImagePath).StartsWith(
                    LockScreenModeRepair.RepairImagePrefix, StringComparison.Ordinal) &&
                File.Exists(native.CurrentImagePath) &&
                Hash(native.CurrentImagePath) == expectedHash &&
                provenance is not null && provenance.Source == LockScreenRepairSource.User &&
                string.Equals(Path.GetFullPath(provenance.Path), Path.GetFullPath(native.CurrentImagePath),
                    StringComparison.OrdinalIgnoreCase) &&
                provenance.Sha256 == expectedHash && store.Load() is null &&
                LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "A verified outside user photo must be copied and installed with exact provenance before the blocked journal is closed.");
    }

    private static async Task VerifyPictureRepairRetainsTargetAfterVerificationFailureAsync(string root)
    {
        string directory = Path.Combine(root, "repair-target-after-write");
        string managed = Path.Combine(directory, "managed");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        string source = WriteBitmap(Path.Combine(outside, "user-photo.bmp"));
        var store = new FileLockScreenRestoreStore(managed);
        store.Save(CreateBlockedJournal(managed));
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 0),
            FailModeReadAfterImageWrite = true
        };
        var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety);

        Exception? failure = null;
        try { await service.ReapplyPictureAsync(source, CancellationToken.None); }
        catch (Exception ex) { failure = ex; }

        string[] targets = Directory.Exists(managed)
            ? Directory.EnumerateFiles(managed, LockScreenModeRepair.RepairImagePrefix + "*").ToArray()
            : [];
        Require(failure is IOException && native.ImageWriteCalls == 1 && targets.Length == 1 &&
                File.Exists(targets[0]) && native.CurrentImagePath == targets[0] &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource } &&
                new LockScreenRepairProvenanceStore(managed).Load() is null,
            "A Picture setter that may already be active must keep its target copy when later verification fails.");
    }

    private static async Task VerifySpotlightCompletionRequiresCreativeMatchAsync(string root)
    {
        foreach (bool creativeMatch in new[] { true, false })
        {
            string directory = Path.Combine(root, "spotlight-creative-" + creativeMatch);
            string managed = Path.Combine(directory, "managed");
            string outside = Path.Combine(directory, "outside");
            Directory.CreateDirectory(managed);
            Directory.CreateDirectory(outside);
            string current = WriteBitmap(Path.Combine(outside, "spotlight-current.bmp"));
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = (0, 1),
                CurrentImagePath = current,
                SpotlightCreativeMatchOverride = creativeMatch
            };
            int assetCountCalls = 0;
            var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety,
                spotlightAssetCounter: () =>
                {
                    assetCountCalls++;
                    return (1, 0);
                });

            LockScreenRepairOutcome outcome = service.VerifySpotlightRestored();

            Require(outcome.Ok == creativeMatch &&
                    (creativeMatch
                        ? outcome.Reason == LockScreenRepairFailureReason.None
                        : outcome.Reason == LockScreenRepairFailureReason.PendingSpotlightEvidence) &&
                    native.SpotlightCreativeMatchCalls == 1 && native.LastSpotlightCreativeHash == Hash(current) &&
                    native.ModeReadCalls == 1 && native.ImageReadCalls == 1 &&
                    native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                    assetCountCalls == 0 && new FileLockScreenRestoreStore(managed).Load() is null,
                $"Spotlight completion must follow native creative-match evidence (match={creativeMatch}).");

            var inspectNative = new IsolatedLockScreenPlatform
            {
                ModeFlags = (0, 1),
                CurrentImagePath = current,
                SpotlightCreativeMatchOverride = creativeMatch
            };
            int inspectAssetCountCalls = 0;
            var inspectService = new LockScreenModeRepair(managed, inspectNative,
                safetyProbe: () => UnmanagedSafety,
                spotlightAssetCounter: () =>
                {
                    inspectAssetCountCalls++;
                    return (1, 0);
                });
            LockScreenRepairStatus status = inspectService.Inspect(CancellationToken.None);

            Require(status.SpotlightImageVerified == creativeMatch &&
                    status.SpotlightAssetCount == 1 && status.SpotlightStagedCount == 0 &&
                    inspectAssetCountCalls == 1 && inspectNative.SpotlightCreativeMatchCalls == 1 &&
                    inspectNative.LastSpotlightCreativeHash == Hash(current),
                $"Inspect must report the same Spotlight creative-match and injected asset evidence (match={creativeMatch}).");
        }
    }

    private static Task VerifySpotlightPendingEvidenceAsync(string root)
    {
        string directory = Path.Combine(root, "spotlight-pending-evidence");
        string managed = Path.Combine(directory, "managed");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        string current = WriteBitmap(Path.Combine(outside, "spotlight-current.bmp"));
        var native = new IsolatedLockScreenPlatform
        {
            ModeFlags = (0, 1),
            CurrentImagePath = current
        };
        int assetCountCalls = 0;
        var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety,
            currentUserCacheRoot: () => Path.Combine(directory, "user-cache"),
            machineCacheRoot: () => Path.Combine(directory, "machine-cache"),
            spotlightAssetCounter: () =>
            {
                assetCountCalls++;
                return (0, 0);
            });

        LockScreenRepairOutcome outcome = service.VerifySpotlightRestored();

        Require(!outcome.Ok && outcome.Reason == LockScreenRepairFailureReason.PendingSpotlightEvidence &&
                outcome.Message.Contains("slot O", StringComparison.Ordinal) &&
                LockScreenRepairLogText.For(outcome.Ok, outcome.Reason) == "Menunggu: " &&
                native.ModeReadCalls == 1 && native.ModeWriteCalls == 0 &&
                native.ImageWriteCalls == 0 && native.ImageReadCalls == 1 &&
                native.SpotlightCreativeMatchCalls == 1 && assetCountCalls == 0 &&
                new FileLockScreenRestoreStore(managed).Load() is null,
            "Spotlight without slot O, a creative, or a downloaded asset must wait for Windows instead of failing and must not touch the mode, the image, or the journal.");
        return Task.CompletedTask;
    }

    private static void VerifyBlockedJournalScopesServiceMutations(string root)
    {
        string directory = Path.Combine(root, "blocked-journal-service-scope");
        string managed = Path.Combine(directory, "managed");
        Directory.CreateDirectory(managed);
        var store = new FileLockScreenRestoreStore(managed);
        store.Save(CreateBlockedJournal(managed));
        var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1) };
        var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety);

        LockScreenRepairOutcome blocked = service.SwitchMode(LockScreenBackgroundMode.Slideshow);
        Require(!blocked.Ok && blocked.Reason == LockScreenRepairFailureReason.RecoveryBlocked &&
                native.ModeFlags == (0, 1) && native.ModeReadCalls == 0 &&
                native.ModeWriteCalls == 0 && native.ImageWriteCalls == 0 &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "A blocked journal must let the service reject non-Picture mode switches before touching Windows.");

        LockScreenRepairOutcome picture = service.SwitchMode(LockScreenBackgroundMode.Picture);
        Require(picture.Ok && native.ModeFlags == (0, 0) && native.ModeReadCalls == 2 &&
                native.ModeWriteCalls == 1 && native.ImageWriteCalls == 0 &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "A blocked journal may prepare Picture mode, but the mode switch alone must not close the journal.");
    }

    private static void VerifyManagedDeviceBlocksMutations(string root)
    {
        string directory = Path.Combine(root, "managed-device-guards");
        string managed = Path.Combine(directory, "managed");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        string source = WriteBitmap(Path.Combine(outside, "user-photo.bmp"));
        var store = new FileLockScreenRestoreStore(managed);
        store.Save(CreateBlockedJournal(managed));

        var switchNative = new IsolatedLockScreenPlatform { ModeFlags = (0, 1) };
        LockScreenRepairOutcome switchOutcome = new LockScreenModeRepair(
            managed, switchNative, safetyProbe: () => ManagedSafety)
            .SwitchMode(LockScreenBackgroundMode.Slideshow);
        Require(switchOutcome.Reason == LockScreenRepairFailureReason.ManagedPolicy &&
                !switchOutcome.Ok && switchNative.ModeFlags == (0, 1) &&
                switchNative.ModeReadCalls == 0 && switchNative.ImageReadCalls == 0 &&
                switchNative.ModeWriteCalls == 0 && switchNative.ImageWriteCalls == 0 &&
                switchNative.SpotlightCreativeMatchCalls == 0,
            "A managed device must reject a mode switch before reading or writing native state.");

        var pictureNative = new IsolatedLockScreenPlatform { ModeFlags = (0, 0) };
        LockScreenRepairOutcome pictureOutcome = new LockScreenModeRepair(
            managed, pictureNative, safetyProbe: () => ManagedSafety)
            .ReapplyPictureAsync(source, CancellationToken.None).GetAwaiter().GetResult();
        Require(pictureOutcome.Reason == LockScreenRepairFailureReason.ManagedPolicy &&
                !pictureOutcome.Ok && pictureNative.ModeReadCalls == 0 &&
                pictureNative.ImageReadCalls == 0 && pictureNative.ModeWriteCalls == 0 &&
                pictureNative.ImageWriteCalls == 0 &&
                !Directory.EnumerateFiles(managed, LockScreenModeRepair.RepairImagePrefix + "*").Any() &&
                new LockScreenRepairProvenanceStore(managed).Load() is null &&
                store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
            "A managed device must reject a Picture repair before copy, native write, provenance, or journal resolution.");

        var spotlightNative = new IsolatedLockScreenPlatform { ModeFlags = (0, 1) };
        LockScreenRepairOutcome spotlightOutcome = new LockScreenModeRepair(
            managed, spotlightNative, safetyProbe: () => ManagedSafety)
            .ResetSpotlightSettings();
        Require(spotlightOutcome.Reason == LockScreenRepairFailureReason.ManagedPolicy &&
                !spotlightOutcome.Ok && spotlightNative.ModeReadCalls == 0 &&
                spotlightNative.ImageReadCalls == 0 && spotlightNative.ModeWriteCalls == 0 &&
                spotlightNative.ImageWriteCalls == 0,
            "A managed device must reject Spotlight settings reset before native state is touched.");

        var slideshowNative = new IsolatedLockScreenPlatform { ModeFlags = (1, 0) };
        LockScreenRepairOutcome slideshowOutcome = new LockScreenModeRepair(
            managed, slideshowNative, safetyProbe: () => ManagedSafety)
            .ReloadLockApp();
        Require(slideshowOutcome.Reason == LockScreenRepairFailureReason.ManagedPolicy &&
                !slideshowOutcome.Ok && slideshowNative.ModeReadCalls == 0 &&
                slideshowNative.ImageReadCalls == 0 && slideshowNative.ModeWriteCalls == 0 &&
                slideshowNative.ImageWriteCalls == 0,
            "A managed device must reject LockApp reload before native state is touched.");
    }

    private static async Task VerifyPictureJunctionSourceRejectedAsync(string root)
    {
        string directory = Path.Combine(root, "picture-junction-source");
        string managed = Path.Combine(directory, "managed");
        string outside = Path.Combine(directory, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        string managedImage = WriteBitmap(Path.Combine(managed, "managed-photo.bmp"));
        string junction = Path.Combine(outside, "source-junction");
        NativeJunctionFixture.Create(junction, managed);
        try
        {
            string selectedThroughJunction = Path.Combine(junction, Path.GetFileName(managedImage));
            string sentinel = WriteBitmap(Path.Combine(outside, "windows-selected.bmp"));
            var store = new FileLockScreenRestoreStore(managed);
            store.Save(CreateBlockedJournal(managed));
            var native = new IsolatedLockScreenPlatform
            {
                ModeFlags = (0, 0),
                CurrentImagePath = sentinel
            };
            var service = new LockScreenModeRepair(managed, native, safetyProbe: () => UnmanagedSafety);

            LockScreenRepairOutcome outcome = await service.ReapplyPictureAsync(
                selectedThroughJunction, CancellationToken.None);

            Require(!outcome.Ok && outcome.Reason == LockScreenRepairFailureReason.VerificationFailed &&
                    native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0 &&
                    native.ImageReadCalls == 0 && native.ModeReadCalls == 1 &&
                    string.Equals(native.CurrentImagePath, sentinel, StringComparison.OrdinalIgnoreCase) &&
                    !Directory.EnumerateFiles(managed, LockScreenModeRepair.RepairImagePrefix + "*").Any() &&
                    new LockScreenRepairProvenanceStore(managed).Load() is null &&
                    store.Load() is { RestoreBlockedReason: LockScreenRestoreStatus.BlockedNoVerifiedSource },
                "A managed image reached through an outside junction must not be accepted as a user-owned Picture source.");
        }
        finally
        {
            if (Directory.Exists(junction)) Directory.Delete(junction, recursive: false);
        }
    }

    private static LockScreenRestoreSnapshot CreateBlockedJournal(string managed)
    {
        string temporary = Path.Combine(managed,
            LockScreenStatePaths.TemporaryImagePrefix + "blocked.bmp");
        File.WriteAllBytes(temporary, BitmapBytes());
        DateTimeOffset deadline = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        return new LockScreenRestoreSnapshot(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, temporary, Hash(temporary), deadline, true,
            RestoreRequested: true, PreviousImageUnavailable: true)
        {
            RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
        };
    }

    private static LockScreenSafetyInfo UnmanagedSafety => new(
        true, LockScreenBackgroundMode.Picture, true, false, true,
        "Synthetic unmanaged device.");

    private static LockScreenSafetyInfo ManagedSafety => new(
        true, LockScreenBackgroundMode.Picture, true, false, false,
        "Synthetic managed device.", ManagedByPolicy: true, PolicySource: "Synthetic policy");

    private static string WriteBitmap(string path)
    {
        File.WriteAllBytes(path, BitmapBytes());
        return path;
    }

    private static string WritePrayerArtwork(string path)
    {
        using Stream artwork = LockScreenBundledAssets.OpenPrayerArtwork();
        using FileStream output = File.Create(path);
        artwork.CopyTo(output);
        return path;
    }

    private static byte[] BitmapBytes() => Convert.FromHexString(
        "424D3A0000000000000036000000280000000100000001000000010018000000000004000000000000000000000000000000000000000000FF00");

    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
