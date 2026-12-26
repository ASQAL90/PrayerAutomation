using System;
using System.IO;
using System.Security.Cryptography;
using System.Xml.Linq;
using PrayerAutomation.UI;

namespace LockScreenRestorePolicySmoke;

/// <summary>
/// Verifies the restore-source rules that decide whether a lock-screen restore may
/// install an image at all. These rules are the fail-closed guard that keeps the
/// prayer render and bundled mosque artwork off the lock screen after a restore.
/// </summary>
internal static class Program
{
    private static int _failures;

    private static async Task Main()
    {
        VerifyOriginalIsPreferred();
        VerifyBridgeIsUsedWhenOriginalIsMissing();
        VerifyApplicationArtworkIsNeverARestoreTarget();
        VerifyUnverifiedFilesAreNeverARestoreTarget();
        VerifyRestoreHashVerificationPreservesTransientFailure();
        VerifyUnprovenWindowsFallbacksAreBlocked();
        VerifyLegacyDynamicBridgeRequiresNativeStreamProvenance();
        VerifyLegacyRestoreDecision();
        VerifyAtomicReplacementRollsBackWhenCommitGuardFails();
        VerifyBlockedDecisionCarriesNoPath();
        VerifyDiagnosticTransactionFilterKeepsEvidence();
        VerifyRepairRecoveryStatesAreDistinct();
        VerifyPolicyInspectionFailureFailsClosed();
        await VerifyUnknownPolicyBlocksServiceMutationsAsync();
        VerifyModeInspectionSecurityFailureDoesNotEscape();
        VerifyRepairFailurePolicyHandlesRecoverableFailures();
        VerifyAppliedImageTagRequiresJournal();
        VerifyRepairCopyRequiresUserProvenance();
        VerifyLockAppReloadWithoutProcessIsNotAFailure();
        VerifySpotlightResetWithoutLocalStateIsNotAFailure();
        VerifySpotlightWithoutImageEvidenceWaits();
        VerifySpotlightSlotEvidenceCompletes();
        VerifySlotEvidenceRejectsApplicationArtwork();
        VerifySlideshowRingEvidenceCompletesWithoutLockApp();
        VerifyPictureProvenanceMatchesByContentHash();
        VerifySlotMatchRejectsReparsePoints();
        VerifyInspectionFailureInvalidatesWindowCompletion();
        VerifyRepairWindowUsesRecoveryPolicy();
        VerifyGuidedRepairXamlConstraints();
        VerifyLockScreenColumnsShareTheBottomLine();
        VerifySpotlightWaitingMessage();
        VerifyHistoryDialogRefreshesItself();
        VerifyCacheProofRequiresPositiveContent();
        VerifyReconcileVariantRollsBackWhenMasterChangesDuringReplacement();
        VerifyQuarantinePathRejectsReparsePoints();
        VerifyBlockedJournalDeleteIsConditional();
        VerifyBlockedJournalResolutionUsesConditionalDelete();
        await VerifyBlockedJournalIsInertAsync();
        await VerifyBlockedJournalSurvivesUpdateAsync();
        await VerifyUnreadableJournalSurvivesUpdateAsync();
        await VerifyTransientRestoreIoRemainsRetryableAsync();
        await VerifyUnauthorizedRestoreIoRemainsRetryableAsync();
        await VerifyTransientCompleteRecoveryIoRemainsRetryableAsync();
        await VerifyTransientCaptureIoRemainsRetryableAsync();
        await VerifyUnverifiedCaptureSkipsApplyAsync();
        await VerifyBlockedDynamicJournalReleasesModeAsync();
        await VerifyBlockedPictureJournalStaysBlockedAsync();
        await VerifyPictureRepairRetainsTargetAfterVerificationFailureAsync();
        Fix6PolicySmoke.Run();
        await Task3PolicySmoke.RunAsync();
        Console.WriteLine(_failures == 0
            ? "PASS: restore source policy installs only proven user-owned images, blocks everything else, keeps diagnostic transaction evidence, and separates active recovery from blocked recovery."
            : $"FAIL: {_failures} restore-source policy check(s) failed.");
        Environment.Exit(_failures == 0 ? 0 : 1);
    }

    private static void VerifyOriginalIsPreferred()
    {
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            @"C:\data\PrayerAutomation-Restore-Original-1.jpg", "AAAA", true, false,
            @"C:\data\PrayerAutomation-LockScreen-Bridge-1.jpg", "BBBB", true, false,
            LockScreenBridgeSource.NativeStream);
        Require(decision.HasVerifiedSource && !decision.Blocked &&
                decision.Role == LockScreenRestoreSourceRole.Original &&
                decision.Path!.EndsWith("Restore-Original-1.jpg", StringComparison.Ordinal) &&
                decision.Sha256 == "AAAA",
            "A verified original image must be the restore source.");
    }

    private static void VerifyBridgeIsUsedWhenOriginalIsMissing()
    {
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            null, null, false, false,
            @"C:\data\PrayerAutomation-LockScreen-Bridge-1.jpg", "BBBB", true, false,
            LockScreenBridgeSource.NativeStream);
        Require(decision.HasVerifiedSource && !decision.Blocked &&
                decision.Role == LockScreenRestoreSourceRole.Bridge && decision.Sha256 == "BBBB",
            "A verified bridge must be used when no original was captured.");
    }

    private static void VerifyApplicationArtworkIsNeverARestoreTarget()
    {
        LockScreenRestoreSourceDecision artwork = LockScreenRestoreSourcePolicy.Choose(
            @"C:\data\PrayerAutomation-Restore-Original-1.jpg", "AAAA", true, true,
            null, null, false, false, LockScreenBridgeSource.None);
        Require(artwork.Blocked && !artwork.HasVerifiedSource && artwork.Path is null,
            "Application artwork recorded as the original must block the restore.");

        LockScreenRestoreSourceDecision mosqueBridge = LockScreenRestoreSourcePolicy.Choose(
            null, null, false, false,
            @"C:\data\PrayerAutomation-LockScreen-Bridge-1.jpg", "CCCC", true, true,
            LockScreenBridgeSource.NativeStream);
        Require(mosqueBridge.Blocked && !mosqueBridge.HasVerifiedSource,
            "A bridge that is known application artwork must block the restore.");
    }

    private static void VerifyUnverifiedFilesAreNeverARestoreTarget()
    {
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            @"C:\data\PrayerAutomation-Restore-Original-1.jpg", "AAAA", false, false,
            null, null, false, false, LockScreenBridgeSource.None);
        Require(decision.Blocked && !decision.HasVerifiedSource,
            "A file that no longer matches its journaled hash must block the restore.");
    }

    private static void VerifyRestoreHashVerificationPreservesTransientFailure()
    {
        bool transientFailurePropagated = false;
        try
        {
            LockScreenRestoreFileVerifier.MatchesForRestore(
                "original.jpg", new string('A', 64),
                _ => throw new IOException("Injected transient file-lock failure."));
        }
        catch (IOException)
        {
            transientFailurePropagated = true;
        }

        Require(transientFailurePropagated,
            "A transient I/O failure while hashing a restore source must remain retryable instead of becoming an unverified source.");

        bool missingFileIsInvalid = false;
        try
        {
            missingFileIsInvalid = !LockScreenRestoreFileVerifier.MatchesForRestore(
                "missing.jpg", new string('A', 64),
                path => throw new FileNotFoundException("Missing restore source.", path));
        }
        catch (FileNotFoundException)
        {
            // A truly missing source is handled below as an invalid candidate.
        }
        Require(missingFileIsInvalid,
            "A genuinely missing restore source must be rejected without preserving a retryable I/O state.");
    }

    private static void VerifyUnprovenWindowsFallbacksAreBlocked()
    {
        foreach (LockScreenBridgeSource source in new[]
        {
            LockScreenBridgeSource.WindowsFallback,
            LockScreenBridgeSource.WindowsHistory,
            LockScreenBridgeSource.EmbeddedBundle
        })
        {
            LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
                null, null, false, false,
                @"C:\data\PrayerAutomation-LockScreen-Bridge-1.jpg", "DDDD", true, false, source);
            Require(decision.Blocked && !decision.HasVerifiedSource && decision.Path is null && decision.Sha256 is null,
                "A Windows cache fallback, history entry, or bundled application image must never become a restore target: " + source);
        }
    }

    private static void VerifyLegacyDynamicBridgeRequiresNativeStreamProvenance()
    {
        Require(LockScreenRestoreSourcePolicy.DecideLegacyDynamicRestore(
                    1, hasBridgePath: false, LockScreenBridgeSource.None) ==
                LockScreenLegacyDynamicRestoreDecision.ModeOnly &&
                LockScreenRestoreSourcePolicy.DecideLegacyDynamicRestore(
                    2, hasBridgePath: false, LockScreenBridgeSource.None) ==
                LockScreenLegacyDynamicRestoreDecision.ModeOnly,
            "A dynamic journal without a bridge must remain mode-only.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyDynamicRestore(
                    2, hasBridgePath: true, LockScreenBridgeSource.NativeStream) ==
                LockScreenLegacyDynamicRestoreDecision.ProvenBridge,
            "A legacy dynamic journal may install only a native-stream bridge.");

        foreach (LockScreenBridgeSource source in new[]
        {
            LockScreenBridgeSource.None,
            LockScreenBridgeSource.WindowsFallback,
            LockScreenBridgeSource.WindowsHistory,
            LockScreenBridgeSource.EmbeddedBundle
        })
        {
            Require(LockScreenRestoreSourcePolicy.DecideLegacyDynamicRestore(
                        2, hasBridgePath: true, source) ==
                    LockScreenLegacyDynamicRestoreDecision.Blocked,
                "A legacy dynamic bridge without native-stream provenance must stay blocked: " + source);
        }
    }

    private static void VerifyLegacyRestoreDecision()
    {
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    1, LockScreenBackgroundMode.Picture,
                    previousVerified: true, previousIsApplicationArtwork: false,
                    bridgeVerified: false, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.None) == LockScreenLegacyRestoreDecision.RestorePicture,
            "A verified legacy Picture original must remain eligible for restore.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    1, LockScreenBackgroundMode.Picture,
                    previousVerified: true, previousIsApplicationArtwork: true,
                    bridgeVerified: false, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.None) == LockScreenLegacyRestoreDecision.Blocked,
            "A legacy Picture original containing application artwork must be blocked.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    2, LockScreenBackgroundMode.Picture,
                    previousVerified: false, previousIsApplicationArtwork: false,
                    bridgeVerified: false, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.None) == LockScreenLegacyRestoreDecision.Blocked,
            "A missing legacy Picture original must be blocked instead of remaining an active journal.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    2, LockScreenBackgroundMode.Spotlight,
                    previousVerified: false, previousIsApplicationArtwork: false,
                    bridgeVerified: true, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.NativeStream) == LockScreenLegacyRestoreDecision.RestoreNativeBridge,
            "A verified legacy NativeStream bridge must remain eligible for restore.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    2, LockScreenBackgroundMode.Spotlight,
                    previousVerified: false, previousIsApplicationArtwork: false,
                    bridgeVerified: true, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.EmbeddedBundle) == LockScreenLegacyRestoreDecision.Blocked,
            "A legacy EmbeddedBundle bridge must be blocked.");
        Require(LockScreenRestoreSourcePolicy.DecideLegacyRestore(
                    1, LockScreenBackgroundMode.Slideshow,
                    previousVerified: false, previousIsApplicationArtwork: false,
                    bridgeVerified: false, bridgeIsApplicationArtwork: false,
                    LockScreenBridgeSource.None) == LockScreenLegacyRestoreDecision.RestoreModeOnly,
            "A version 1 dynamic journal must remain mode-only for compatibility.");
    }

    private static void VerifyAtomicReplacementRollsBackWhenCommitGuardFails()
    {
        string root = Path.Combine(Path.GetTempPath(), "lockscreen-atomic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string target = Path.Combine(root, "target.bin");
            string staged = Path.Combine(root, "staged.bin");
            byte[] original = [1, 2, 3];
            byte[] replacement = [4, 5, 6];
            File.WriteAllBytes(target, original);
            File.WriteAllBytes(staged, replacement);
            string originalHash = Convert.ToHexString(SHA256.HashData(original));
            string replacementHash = Convert.ToHexString(SHA256.HashData(replacement));

            bool rejected = false;
            try
            {
                LockScreenCacheAtomicReplacement.ReplaceVerified(staged, target, FileAttributes.Normal, "owner",
                    replacementHash, originalHash, CancellationToken.None, () => false);
            }
            catch (IOException)
            {
                rejected = true;
            }

            Require(rejected && File.ReadAllBytes(target).SequenceEqual(original) &&
                    !Directory.EnumerateFiles(root, "*.ayojamaah-replaced.tmp").Any(),
                "A failed post-replacement commit guard must restore the exact previous target generation.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyBlockedDecisionCarriesNoPath()
    {
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            null, null, false, false, null, null, false, false, LockScreenBridgeSource.None);
        Require(decision.Blocked && decision.Path is null && decision.Sha256 is null &&
                decision.Role == LockScreenRestoreSourceRole.None,
            "A blocked decision must not expose a path that could be installed.");
    }

    private static void VerifyDiagnosticTransactionFilterKeepsEvidence()
    {
        const string log = "INFO unrelated startup line\n" +
                           "INFO lock-screen.restore-picture-source owned=no visual=unverified\n" +
                           "INFO lock-screen.history-cleanup-enumerate slots=9 names=A,B,O,Z skip=0\n" +
                           "INFO ordinary scheduler heartbeat\n";
        string filtered = LockScreenDiagnosticFilter.Filter(log, 80);
        Require(filtered.Contains("restore-picture-source owned=no", StringComparison.Ordinal) &&
                filtered.Contains("history-cleanup-enumerate slots=9", StringComparison.Ordinal) &&
                !filtered.Contains("unrelated startup", StringComparison.Ordinal) &&
                !filtered.Contains("scheduler heartbeat", StringComparison.Ordinal),
            "The diagnostic excerpt must keep lock-screen transaction evidence and drop unrelated log lines.");

        const string many = "lock-screen.snapshot one\nlock-screen.restore one\nlock-screen.bridge one\n";
        string limited = LockScreenDiagnosticFilter.Filter(many, 2);
        Require(limited.Split(Environment.NewLine).Length == 2 &&
                limited.Contains("lock-screen.restore one", StringComparison.Ordinal) &&
                limited.Contains("lock-screen.bridge one", StringComparison.Ordinal) &&
                !limited.Contains("lock-screen.snapshot one", StringComparison.Ordinal),
            "The diagnostic excerpt must keep the newest matching lines when its limit is reached.");
    }

    private static void VerifyRepairRecoveryStatesAreDistinct()
    {
        LockScreenRepairRecoveryState none = LockScreenRepairRecoveryPolicy.Resolve(false, false);
        LockScreenRepairRecoveryState active = LockScreenRepairRecoveryPolicy.Resolve(true, false);
        LockScreenRepairRecoveryState blocked = LockScreenRepairRecoveryPolicy.Resolve(true, true);

        Require(none == LockScreenRepairRecoveryState.None &&
                LockScreenRepairRecoveryPolicy.AllowsRepairActions(none),
            "Without a journal, repair actions must remain available.");
        Require(active == LockScreenRepairRecoveryState.Active &&
                !LockScreenRepairRecoveryPolicy.AllowsRepairActions(active),
            "An active transaction must block repair actions until recovery is completed.");
        Require(blocked == LockScreenRepairRecoveryState.Blocked &&
                !LockScreenRepairRecoveryPolicy.AllowsRepairActions(blocked) &&
                LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    blocked, isPictureRecoveryPath: true, managedByPolicy: false),
            "A blocked recovery must allow only the guided Picture repair that resolves it.");
        Require(LockScreenRepairRecoveryPolicy.Resolve(false, true) == LockScreenRepairRecoveryState.None,
            "A blocked flag without a pending journal must not invent a recovery state.");
    }

    private static void VerifyPolicyInspectionFailureFailsClosed()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-policy-inspection-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            string current = Path.Combine(managed,
                LockScreenModeRepair.RepairImagePrefix + "verified-user.bmp");
            File.WriteAllBytes(current, "synthetic-user-image"u8.ToArray());
            string hash = HashFile(current);
            new LockScreenRepairProvenanceStore(managed).Save(
                new LockScreenRepairImageProvenance(current, hash, LockScreenRepairSource.User));
            var native = new InspectionNative(current);
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: () => throw new IOException("Injected policy inspection failure."),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false));

            LockScreenRepairStatus status = service.Inspect(CancellationToken.None);

            Require(status.PreviousSource == LockScreenRepairSource.User &&
                    !status.ManagedByPolicy &&
                    !status.PolicyStatusReadable &&
                    status.PolicySource == "status kebijakan tidak dapat dibaca" &&
                    status.Summary.Contains("Kebijakan organisasi: tidak dapat dipastikan",
                        StringComparison.Ordinal) &&
                    !LockScreenRepairCompletionPolicy.IsPictureComplete(
                        status.Mode, status.PreviousSource, LockScreenRepairRecoveryState.None,
                        status.ManagedByPolicy, policyStatusReadable: status.PolicyStatusReadable),
                "A policy inspection failure must not be treated as an unmanaged device or qualify for completion.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static async Task VerifyUnknownPolicyBlocksServiceMutationsAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-unknown-policy-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            var modeNative = new MutationCountingNative();
            var modeService = new LockScreenModeRepair(managed, modeNative,
                safetyProbe: () => new LockScreenSafetyInfo(
                    true, LockScreenBackgroundMode.Picture, false, false, true,
                    "Status kebijakan belum dapat dipastikan.", PolicyStatusReadable: false),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false));

            LockScreenRepairOutcome modeOutcome = modeService.SwitchMode(LockScreenBackgroundMode.Slideshow);
            Require(!modeOutcome.Ok && modeNative.ModeWriteCalls == 0,
                "An unreadable policy status must block a service-level mode change before any registry write.");

            string source = Path.Combine(root, "uji-picture.jpg");
            File.WriteAllBytes(source, "synthetic-user-image"u8.ToArray());
            var pictureNative = new MutationCountingNative();
            var pictureService = new LockScreenModeRepair(managed, pictureNative,
                safetyProbe: () => new LockScreenSafetyInfo(
                    true, LockScreenBackgroundMode.Picture, false, false, true,
                    "Status kebijakan belum dapat dipastikan.", PolicyStatusReadable: false),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false));

            LockScreenRepairOutcome pictureOutcome = await pictureService.ReapplyPictureAsync(
                source, CancellationToken.None);
            Require(!pictureOutcome.Ok && pictureNative.ImageWriteCalls == 0,
                "An unreadable policy status must block a service-level Picture repair before any native image write.");

            var extraNative = new MutationCountingNative();
            extraNative.Configure(slideshowEnabled: 0, spotlightEnabled: 1, currentImagePath: source);
            var extraService = new LockScreenModeRepair(managed, extraNative,
                safetyProbe: () => new LockScreenSafetyInfo(
                    true, LockScreenBackgroundMode.Spotlight, false, false, true,
                    "Status kebijakan belum dapat dipastikan.", PolicyStatusReadable: false),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(123, 1, "host test", IsVerified: true));

            LockScreenRepairOutcome spotlightOutcome = extraService.VerifySpotlightRestored();
            Require(!spotlightOutcome.Ok && extraNative.ModeWriteCalls == 0 && extraNative.ImageWriteCalls == 0,
                "An unreadable policy status must block Spotlight verification before any native write or completion claim.");

            LockScreenRepairOutcome resetOutcome = extraService.ResetSpotlightSettings();
            Require(!resetOutcome.Ok && extraNative.ModeWriteCalls == 0 && extraNative.ImageWriteCalls == 0,
                "An unreadable policy status must block a Spotlight reset before any mode or file change.");

            LockScreenRepairOutcome reloadOutcome = extraService.ReloadLockApp();
            Require(!reloadOutcome.Ok && extraNative.ModeWriteCalls == 0 && extraNative.ImageWriteCalls == 0,
                "An unreadable policy status must block a LockApp reload before any process or mode change.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyModeInspectionSecurityFailureDoesNotEscape()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-mode-inspection-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            var native = new SecurityInspectionNative();
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: () => new LockScreenSafetyInfo(
                    true, LockScreenBackgroundMode.Picture, false, false, true, "Host policy fixture"),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false));

            LockScreenRepairStatus status = service.Inspect(CancellationToken.None);

            Require(!status.FlagsReadable && status.PolicyStatusReadable,
                "A security failure while reading mode flags must remain inside the read-only inspection result.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyRepairFailurePolicyHandlesRecoverableFailures()
    {
        Require(LockScreenRepairFailurePolicy.IsHandled(new System.Security.SecurityException("injected")) &&
                LockScreenRepairFailurePolicy.IsHandled(new ArgumentException("injected")) &&
                LockScreenRepairFailurePolicy.IsHandled(new NotSupportedException("injected")) &&
                LockScreenRepairFailurePolicy.IsHandled(new System.ComponentModel.Win32Exception(5)) &&
                LockScreenRepairFailurePolicy.IsHandled(new TimeoutException("injected")) &&
                !LockScreenRepairFailurePolicy.IsHandled(new OutOfMemoryException()),
            "The repair window failure filter must report registry and security failures instead of closing the application.");
    }

    private static void VerifyAppliedImageTagRequiresJournal()
    {
        string temporary = Path.Combine(Path.GetTempPath(), "PrayerAutomation-LockScreen-Temporary-a.png");
        var applied = new LockScreenRestoreSnapshot(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, temporary, new string('A', 64), DateTimeOffset.UtcNow.AddMinutes(1), IsApplied: true);

        Require(LockScreenAppliedImagePolicy.MatchesAppliedTransaction(temporary, applied),
            "An applied journal that owns the reported file must keep the active prayer-image tag.");
        Require(!LockScreenAppliedImagePolicy.MatchesAppliedTransaction(
                temporary.Replace("Temporary-a", "Temporary-b", StringComparison.Ordinal), applied),
            "A different file must never be labelled as the active prayer image.");
        Require(!LockScreenAppliedImagePolicy.MatchesAppliedTransaction(
                temporary, applied with { RestoreRequested = true }),
            "After a restore is requested, the app must stop claiming its image is on screen.");
        Require(!LockScreenAppliedImagePolicy.MatchesAppliedTransaction(
                temporary, applied with { IsApplied = false }),
            "A journal that is not applied must not back an active-image label.");
        Require(!LockScreenAppliedImagePolicy.MatchesAppliedTransaction(temporary, null),
            "Without a journal the active prayer-image tag must stay hidden.");
    }

    private static void VerifyRepairCopyRequiresUserProvenance()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-repair-copy-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            string copy = Path.Combine(managed, LockScreenModeRepair.RepairImagePrefix + "photo.jpg");
            File.WriteAllBytes(copy, [9, 9, 4, 2]);
            string hash = HashFile(copy);
            var user = new LockScreenRepairImageProvenance(copy, hash, LockScreenRepairSource.User);
            var artwork = user with { Source = LockScreenRepairSource.Application };

            Require(LockScreenRepairCopyPolicy.IsVerifiedUserCopy(copy, hash, user),
                "A repair copy with matching user provenance must count as the user's own image.");
            Require(!LockScreenRepairCopyPolicy.IsVerifiedUserCopy(copy, hash, null),
                "Without a provenance record a repair copy must stay refused.");
            Require(!LockScreenRepairCopyPolicy.IsVerifiedUserCopy(copy, hash, artwork),
                "A repair copy recorded as application artwork must never be captured as the previous image.");
            Require(!LockScreenRepairCopyPolicy.IsVerifiedUserCopy(copy, new string('0', 64), user),
                "A repair copy whose content changed must not be trusted from its stored hash.");
            Require(!LockScreenRepairCopyPolicy.IsVerifiedUserCopy(
                    Path.Combine(managed, LockScreenModeRepair.RepairImagePrefix + "other.jpg"), hash, user),
                "A repair copy at a different path must not borrow another file's provenance.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyLockAppReloadWithoutProcessIsNotAFailure()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-lockapp-absent-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            var native = new MutationCountingNative();
            native.Configure(slideshowEnabled: 1, spotlightEnabled: 0, currentImagePath: "host-only.png");
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: () => new LockScreenSafetyInfo(
                    true, LockScreenBackgroundMode.Slideshow, false, false, true, "Host smoke safety probe."),
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0,
                    "tidak berjalan di sesi ini; Windows membukanya saat Win+L", IsVerified: false));

            LockScreenRepairOutcome outcome = service.ReloadLockApp();

            Require(outcome.Ok &&
                    outcome.Message.Contains("Win+L", StringComparison.Ordinal) &&
                    native.ModeWriteCalls == 0 && native.ImageWriteCalls == 0,
                "A LockApp reload with no running instance must guide the user to Win+L instead of reporting a failure.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifySpotlightResetWithoutLocalStateIsNotAFailure()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-spotlight-absent-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            var native = new MutationCountingNative();
            native.Configure(slideshowEnabled: 0, spotlightEnabled: 0, currentImagePath: "host-only.png");
            LockScreenSafetyInfo Safety() => new(
                true, LockScreenBackgroundMode.Picture, false, false, true, "Host smoke safety probe.");
            var absent = new LockScreenModeRepair(managed, native,
                safetyProbe: Safety,
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false),
                contentDeliveryManagerSettings: () => Path.Combine(root, "missing-profile", "Settings"));

            LockScreenRepairOutcome absentOutcome = absent.ResetSpotlightSettings();

            Require(absentOutcome.Ok &&
                    absentOutcome.Message.Contains("Tahap 2", StringComparison.Ordinal),
                "A profile without Content Delivery Manager settings must skip the backup and continue to stage 2.");

            string settings = Path.Combine(root, "profile", "Settings");
            Directory.CreateDirectory(settings);
            File.WriteAllBytes(Path.Combine(settings, "settings.dat"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(settings, "roaming.lock"), [4, 5]);
            var present = new LockScreenModeRepair(managed, native,
                safetyProbe: Safety,
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false),
                contentDeliveryManagerSettings: () => settings);

            LockScreenRepairOutcome presentOutcome = present.ResetSpotlightSettings();

            Require(presentOutcome.Ok &&
                    !File.Exists(Path.Combine(settings, "settings.dat")) &&
                    Directory.EnumerateFiles(Path.Combine(managed, "ModeRepair"), "*", SearchOption.AllDirectories)
                        .Any(file => Path.GetFileName(file) == "settings.dat"),
                "A profile with local Spotlight state must still move the known files into the hash backup.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Spotlight can be active with no downloaded Content Delivery Manager asset. Without
    /// any positive image evidence the reset waits for Windows instead of failing or
    /// claiming completion.
    /// </summary>
    private static void VerifySpotlightWithoutImageEvidenceWaits()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-spotlight-pending-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            string current = Path.Combine(root, "current.jpg");
            File.WriteAllBytes(current, [9, 9, 9, 9]);
            var native = new MutationCountingNative();
            native.Configure(slideshowEnabled: 0, spotlightEnabled: 1, currentImagePath: current);
            LockScreenSafetyInfo Safety() => new(
                true, LockScreenBackgroundMode.Spotlight, false, false, true, "Host smoke safety probe.");
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: Safety,
                currentUserCacheRoot: () => Path.Combine(root, "user-cache"),
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false),
                contentDeliveryManagerSettings: () => Path.Combine(root, "profile", "Settings"),
                spotlightAssetCounter: () => (0, 0));

            LockScreenRepairOutcome outcome = service.VerifySpotlightRestored();

            Require(!outcome.Ok &&
                    outcome.Reason == LockScreenRepairFailureReason.PendingSpotlightEvidence &&
                    outcome.Message.Contains("slot O", StringComparison.Ordinal) &&
                    outcome.Message.Contains("Periksa status sekarang", StringComparison.Ordinal) &&
                    LockScreenRepairLogText.For(outcome.Ok, outcome.Reason) == "Menunggu: " &&
                    native.ModeWriteCalls == 0 && native.ImageWriteCalls == 0 &&
                    new FileLockScreenRestoreStore(managed).Load() is null,
                "Spotlight without any image evidence must wait for Windows, keep the log on Menunggu, and never touch the mode, the image, or the journal.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The Windows binary reads the Spotlight image from <c>LockScreen_O</c>. A stream or
    /// source hash that matches a supported file in that slot is positive evidence even
    /// when the Content Delivery Manager asset folder is empty.
    /// </summary>
    private static void VerifySpotlightSlotEvidenceCompletes()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-spotlight-slot-o-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        string userCache = Path.Combine(root, "user-cache");
        Directory.CreateDirectory(managed);
        try
        {
            string slotDirectory = Path.Combine(userCache, "LockScreen_O");
            Directory.CreateDirectory(slotDirectory);
            string slotFile = Path.Combine(slotDirectory, "LockScreen___1920_1200_notdimmed.jpg");
            File.WriteAllBytes(slotFile, new byte[4096]);
            var native = new MutationCountingNative();
            native.Configure(slideshowEnabled: 0, spotlightEnabled: 1, currentImagePath: slotFile);
            LockScreenSafetyInfo Safety() => new(
                true, LockScreenBackgroundMode.Spotlight, false, false, true, "Host smoke safety probe.");
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: Safety,
                currentUserCacheRoot: () => userCache,
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0, "host test", false),
                contentDeliveryManagerSettings: () => Path.Combine(root, "profile", "Settings"),
                spotlightAssetCounter: () => (0, 0));

            LockScreenRepairOutcome outcome = service.VerifySpotlightRestored();
            LockScreenRepairStatus status = service.Inspect(CancellationToken.None);

            Require(outcome.Ok && outcome.Message.Contains("slot O", StringComparison.Ordinal),
                "Spotlight must complete when the active image matches a supported file in LockScreen_O, even with zero CDM assets.");
            Require(status.SpotlightImageVerified &&
                    status.SpotlightEvidence?.Contains("slot O:", StringComparison.Ordinal) == true &&
                    status.SpotlightEvidence.Contains(
                        "LockScreen___1920_1200_notdimmed.jpg", StringComparison.Ordinal),
                "Status must report the concrete slot O file, not only an asset count.");
            Require(native.ImageWriteCalls == 0 && native.ModeWriteCalls == 0,
                "Spotlight verification must stay read-only.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Application artwork and journaled transaction bytes must never count as Spotlight
    /// or Slideshow proof, even when Windows copied them into its own cache slot.
    /// </summary>
    private static void VerifySlotEvidenceRejectsApplicationArtwork()
    {
        var journal = new LockScreenRestoreSnapshot(
            Version: 3,
            PreviousMode: LockScreenBackgroundMode.Picture,
            PreviousSlideshowEnabled: 0,
            PreviousSpotlightEnabled: 0,
            PreviousImagePath: null,
            PreviousImageSha256: null,
            TemporaryImagePath: @"C:\data\PrayerAutomation-Temporary-1.jpg",
            TemporaryImageSha256: "BBBB",
            RestoreAtUtc: DateTimeOffset.UnixEpoch,
            IsApplied: true,
            BridgeImageSha256: "CCCC",
            BridgeImageSource: LockScreenBridgeSource.EmbeddedBundle);

        Require(LockScreenRepairSourcePolicy.IsApplicationImageHash("AAAA", ["AAAA"], null) &&
                LockScreenRepairSourcePolicy.IsApplicationImageHash("BBBB", [], journal) &&
                LockScreenRepairSourcePolicy.IsApplicationImageHash("CCCC", [], journal),
            "Bundled artwork, the temporary prayer render, and an embedded mosque bridge must count as application images.");
        Require(!LockScreenRepairSourcePolicy.IsApplicationImageHash("DDDD", ["AAAA"], journal) &&
                !LockScreenRepairSourcePolicy.IsApplicationImageHash("CCCC", [],
                    journal with { BridgeImageSource = LockScreenBridgeSource.NativeStream }),
            "A user image, and a native-stream bridge of the user's own image, must stay eligible evidence.");
    }

    /// <summary>
    /// Slideshow completion must rest on Windows rendering an image from the A-G ring,
    /// not on a LockApp process that may never exist while the window is open.
    /// </summary>
    private static void VerifySlideshowRingEvidenceCompletesWithoutLockApp()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-slideshow-ring-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        string userCache = Path.Combine(root, "user-cache");
        Directory.CreateDirectory(managed);
        try
        {
            string slotDirectory = Path.Combine(userCache, "LockScreen_A");
            Directory.CreateDirectory(slotDirectory);
            string slotFile = Path.Combine(slotDirectory, LockScreenCacheAccess.MainImageFileName);
            File.WriteAllBytes(slotFile, new byte[4096]);
            var native = new MutationCountingNative();
            native.Configure(slideshowEnabled: 1, spotlightEnabled: 0, currentImagePath: slotFile);
            LockScreenSafetyInfo Safety() => new(
                true, LockScreenBackgroundMode.Slideshow, false, false, true, "Host smoke safety probe.");
            var service = new LockScreenModeRepair(managed, native,
                safetyProbe: Safety,
                currentUserCacheRoot: () => userCache,
                machineCacheRoot: () => Path.Combine(root, "machine-cache"),
                lockAppInspector: () => new LockAppProcessStatus(null, 0,
                    "tidak berjalan di sesi ini; Windows membukanya saat Win+L", IsVerified: false),
                contentDeliveryManagerSettings: () => Path.Combine(root, "profile", "Settings"),
                spotlightAssetCounter: () => (0, 0));

            LockScreenRepairStatus status = service.Inspect(CancellationToken.None);

            Require(status.SlideshowRingVerified &&
                    status.SlideshowEvidence?.Contains("slot A:", StringComparison.Ordinal) == true &&
                    status.LockApp.ProcessId is null,
                "Slideshow status must report the matching A-G ring image even while LockApp is not running.");
            Require(LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, LockScreenRepairRecoveryState.None,
                    managedByPolicy: false, slideshowRingVerified: status.SlideshowRingVerified,
                    policyStatusReadable: true),
                "Slideshow completion must follow the ring image evidence, not a LockApp process.");
            Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, LockScreenRepairRecoveryState.None,
                    managedByPolicy: false, slideshowRingVerified: false, policyStatusReadable: true),
                "Slideshow without a verified ring image must not complete.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Windows may report the same user image from a cache copy. Provenance therefore has
    /// to match on content, not only on the path recorded when the copy was installed.
    /// </summary>
    private static void VerifyPictureProvenanceMatchesByContentHash()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-picture-provenance-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(managed);
        try
        {
            string active = Path.Combine(root, "active-copy.jpg");
            File.WriteAllBytes(active, [1, 2, 3, 4, 5, 6]);
            string hash = HashFile(active);
            var provenance = new LockScreenRepairImageProvenance(
                Path.Combine(root, "installed-copy.jpg"), hash, LockScreenRepairSource.User);

            Require(LockScreenRepairSourcePolicy.Classify(active, hash, managed, null, provenance) ==
                LockScreenRepairSource.User,
                "A user provenance record must still match when Windows reports a different path with identical bytes.");
            Require(LockScreenRepairSourcePolicy.Classify(active, hash, managed, null,
                    provenance with { Sha256 = new string('0', 64) }) == LockScreenRepairSource.Unknown,
                "A provenance record must not match merely because the path is remembered.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Slot scanning must accept the master image and reject a derived variant that is a
    /// reparse point, so a linked file can never stand in for a Windows-rendered image.
    /// </summary>
    private static void VerifySlotMatchRejectsReparsePoints()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-slot-reparse-" + Guid.NewGuid().ToString("N"));
        string userCache = Path.Combine(root, "user-cache");
        try
        {
            string slotDirectory = Path.Combine(userCache, "LockScreen_O");
            Directory.CreateDirectory(slotDirectory);
            string master = Path.Combine(slotDirectory, LockScreenCacheAccess.MainImageFileName);
            File.WriteAllBytes(master, new byte[4096]);
            string outside = Path.Combine(root, "outside.jpg");
            File.WriteAllBytes(outside, new byte[4097]);
            string link = Path.Combine(slotDirectory, "LockScreen___1920_1200.jpg");
            bool linked;
            try
            {
                File.CreateSymbolicLink(link, outside);
                linked = true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Windows without Developer Mode refuses to create a link for a
                // non-elevated process. The reparse check is still exercised on hosts
                // that allow it, and the master match below runs everywhere.
                linked = false;
                Console.WriteLine("SKIP: this host cannot create a symbolic link; " +
                    "the reparse-point rejection is covered on hosts that can.");
            }

            Require(LockScreenCacheAccess.MatchSlotImage(userCache, "LockScreen_O", HashFile(master)) == master,
                "A supported master image in the slot must match by content.");
            if (linked)
            {
                Require(LockScreenCacheAccess.MatchSlotImage(userCache, "LockScreen_O", HashFile(outside)) is null,
                    "A reparse-point variant must never supply slot evidence.");
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyInspectionFailureInvalidatesWindowCompletion()
    {
        string windowSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepairWindow.xaml.cs"));

        Require(windowSource.Contains("_completionState.InvalidateAfterInspectionFailure();", StringComparison.Ordinal) &&
                windowSource.Contains("_status = null;", StringComparison.Ordinal) &&
                windowSource.Contains("_recoveryState = LockScreenRepairRecoveryState.Active;", StringComparison.Ordinal) &&
                windowSource.Contains("_pending = true;", StringComparison.Ordinal) &&
                windowSource.Contains("RenderDoneBanner();", StringComparison.Ordinal) &&
                windowSource.Contains("GuideStageChip.Visibility = Visibility.Collapsed;", StringComparison.Ordinal) &&
                windowSource.Contains("Status belum dapat diverifikasi", StringComparison.Ordinal) &&
                windowSource.Contains("LockScreenRepairFailurePolicy.IsHandled(ex)", StringComparison.Ordinal),
            "A failed repair-window inspection must invalidate stale completion evidence and hide the old success banner.");
    }

    private static void VerifyRepairWindowUsesRecoveryPolicy()
    {
        string windowSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepairWindow.xaml.cs"));

        Require(windowSource.Contains(
                "LockScreenRepairRecoveryPolicy.Resolve(pending, status.RestoreBlocked)", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "bool actionsAllowed = ActionAllowed(action);", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "LockScreenRepairRecoveryPolicy.AllowsModeSwitch(", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "LockScreenRepairRecoveryPolicy.AllowsRepairAction(", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "LockScreenRepairActionRunner.RunAsync(action)", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "IsEnabled = !_busy && actionsAllowed && step.CanAct", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "private Task RefreshAsync()", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "if (_refreshInFlight is { IsCompleted: false } inFlight)", StringComparison.Ordinal) &&
                windowSource.Contains(
                    "if (_refreshInFlight is { IsCompleted: false } pending)", StringComparison.Ordinal) &&
                windowSource.Contains("status.SpotlightImageVerified", StringComparison.Ordinal) &&
                !windowSource.Contains("Album slide dapat dibaca", StringComparison.Ordinal),
            "The repair window must distinguish active from blocked recovery, scope mutations per action, run slow work off the dispatcher, consume fresh Spotlight evidence, and avoid unverified album claims.");
    }

    private static void VerifyGuidedRepairXamlConstraints()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument repair = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepairWindow.xaml"));
        XElement settingsButton = repair.Descendants(presentation + "Button")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "OpenSettingsButton");
        Require((string?)settingsButton.Attribute("Visibility") == "Collapsed",
            "The Windows Settings fallback must stay hidden until an in-app mode switch is rejected.");

        XDocument main = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml"));
        XElement status = main.Descendants(presentation + "TextBlock")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "LockScreenStatus" ||
                (string?)element.Attribute("Name") == "LockScreenStatus");
        XElement statusArea = status.Ancestors(presentation + "Border").First();
        Require((string?)statusArea.Attribute("MinHeight") == "120" &&
                statusArea.Attribute("Height") is null &&
                statusArea.Attribute("MaxHeight") is null &&
                !statusArea.Descendants(presentation + "ScrollViewer").Any(),
            "The settings recovery-status area must reserve 120 DIP, grow for long messages, and avoid an inner scrollbar.");

        XElement staleImageCallout = main.Descendants(presentation + "Border")
            .Where(element => element.Descendants(presentation + "TextBlock").Any(text =>
                (string?)text.Attribute("Text") == "Layar kunci tidak sesuai mode?"))
            .OrderBy(element => element.Descendants().Count())
            .FirstOrDefault()!;
        Require(staleImageCallout is not null &&
                staleImageCallout.Descendants(presentation + "TextBlock").Count() == 2 &&
                staleImageCallout.Descendants(presentation + "TextBlock").Last()
                    .Attribute("TextWrapping")?.Value == "Wrap" &&
                staleImageCallout.Descendants(presentation + "Button").Any(button =>
                    (string?)button.Attribute("Name") == "LockScreenModeRepairButton"),
            "The mode-repair callout must wrap its description and contain the repair button.");
        Require(!main.Descendants(presentation + "Grid")
                    .Where(grid => (string?)grid.Attribute("Grid.Row") == "1")
                    .SelectMany(grid => grid.Elements(presentation + "Button"))
                    .Any(button => (string?)button.Attribute("Name") == "LockScreenModeRepairButton"),
            "The repair button must leave the settings button grid when it moves into the callout.");

        XElement previewBox = repair.Descendants(presentation + "Border")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "PreviewBox");
        Require(!previewBox.Descendants(presentation + "TextBlock").Any(text =>
                    (string?)text.Attribute(xaml + "Name") == "PreviewNoteText"),
            "The active-image path must leave the preview panel; hover carries it instead.");
        XElement emptyPreviewText = repair.Descendants(presentation + "TextBlock")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "PreviewEmptyText");
        Require((string?)emptyPreviewText.Attribute("TextWrapping") == "Wrap",
            "The empty preview message must wrap instead of clipping inside the image box.");

        XElement logScroll = repair.Descendants(presentation + "ScrollViewer")
            .SingleOrDefault(element => (string?)element.Attribute(xaml + "Name") == "LogScroll")!;
        Require(logScroll is not null &&
                (string?)logScroll.Attribute("VerticalScrollBarVisibility") == "Auto" &&
                logScroll.Descendants(presentation + "StackPanel").Any(panel =>
                    (string?)panel.Attribute(xaml + "Name") == "LogList"),
            "Step notes must scroll inside the right pane instead of running past the window.");

        XElement closeStyle = repair.Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(xaml + "Key") == "RepairCloseButton");
        Require(closeStyle.Descendants(presentation + "Trigger").Any(trigger =>
                    (string?)trigger.Attribute("Property") == "Tag" &&
                    (string?)trigger.Attribute("Value") == "done"),
            "The Tutup highlight must use a style trigger so theme hover and pressed states stay intact.");

        XElement checkBoxText = repair.Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(xaml + "Key") == "RepairCheckBoxText");
        Require(checkBoxText.Descendants(presentation + "Setter").Any(setter =>
                    (string?)setter.Attribute("Property") == "Margin" &&
                    (string?)setter.Attribute("Value") == "14,0,0,0"),
            "The always-on-top label needs the same gap from its checkbox as the main form.");

        XElement categoryStyle = repair.Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(xaml + "Key") == "CategoryButton");
        XElement stepActionStyle = repair.Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(xaml + "Key") == "StepAction");
        Require(((string?)categoryStyle.Attribute("BasedOn"))?.Contains("{x:Type Button}", StringComparison.Ordinal) == true &&
                ((string?)stepActionStyle.Attribute("BasedOn"))?.Contains("{x:Type Button}", StringComparison.Ordinal) == true,
            "Repair-window buttons must build on the application button style so they follow the active theme.");
        Require(repair.Root?.Attribute("Background")?.Value.Contains("AppBackgroundBrush", StringComparison.Ordinal) == true,
            "The repair window must use the same window background as the main form.");
    }

    /// <summary>
    /// The settings lock-screen block has two columns. The left column ends with the four
    /// action buttons and the right column ends with the mode callout. Both columns have to
    /// share one bottom line, and the callout has to sit at its content height with the
    /// slack kept above it so no empty band is left inside the box. Only fixed-size boxes
    /// inside the callout may wrap; the mode pill in the repair window must stay one line.
    /// </summary>
    private static void VerifyLockScreenColumnsShareTheBottomLine()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument main = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml"));

        XElement callout = main.Descendants(presentation + "Border")
            .Where(element => element.Descendants(presentation + "TextBlock").Any(text =>
                (string?)text.Attribute("Text") == "Layar kunci tidak sesuai mode?"))
            .OrderBy(element => element.Descendants().Count())
            .First();
        XElement calloutColumn = callout.Ancestors(presentation + "Grid").First();
        Require((string?)calloutColumn.Attribute(xaml + "Name") == "LockScreenCalloutColumn" &&
                (string?)calloutColumn.Attribute("Grid.Column") == "1" &&
                calloutColumn.Attribute("Grid.RowSpan") is null,
            "The callout must live in its own second column container, not span rows of its own.");
        Require((string?)callout.Attribute("VerticalAlignment") == "Bottom" &&
                (string?)callout.Attribute("Grid.Row") == "6" &&
                calloutColumn.Element(presentation + "Grid.RowDefinitions")!
                    .Elements(presentation + "RowDefinition").Last().Attribute("Height")?.Value == "Auto" &&
                calloutColumn.Element(presentation + "Grid.RowDefinitions")!
                    .Elements(presentation + "RowDefinition").ElementAt(5).Attribute("Height")?.Value == "*" &&
                callout.Parent == calloutColumn,
            "The callout must sit at its content height on the shared bottom line, with the slack kept above it.");

        XElement buttonGrid = main.Descendants(presentation + "Grid").Single(element =>
            element.Elements(presentation + "Button").Any(button =>
                (string?)button.Attribute("Name") == "LockScreenTestNowButton"));
        XElement buttonColumn = (XElement)buttonGrid.Parent!;
        int buttonRow = buttonColumn.Element(presentation + "Grid.RowDefinitions")!
            .Elements(presentation + "RowDefinition").Count() - 1;
        Require((string?)buttonColumn.Attribute(xaml + "Name") == "LockScreenButtonsColumn" &&
                (string?)buttonColumn.Attribute("Grid.Column") == "0" &&
                buttonColumn.Attribute("Grid.RowSpan") is null &&
                (string?)buttonGrid.Attribute("Grid.Row") == buttonRow.ToString() &&
                buttonColumn.Element(presentation + "Grid.RowDefinitions")!
                    .Elements(presentation + "RowDefinition").First().Attribute("Height")?.Value == "Auto",
            "The action buttons must stay in the last row of their own column container.");

        Require(!main.Descendants(presentation + "Button").Any(button =>
                    (string?)button.Attribute("Name") is "LockScreenCancelRecoveryButton" or "LockScreenOptOutButton") &&
                !main.Descendants(presentation + "Button").Any(button =>
                    (string?)button.Attribute("Content") is "Hentikan pemulihan otomatis" or "Matikan fitur ini di PC ini"),
            "The risky cancel-recovery and opt-out buttons must stay out of the Settings page.");
        Require(buttonGrid.Element(presentation + "Grid.ColumnDefinitions")?
                    .Elements(presentation + "ColumnDefinition").Count() == 1 &&
                buttonGrid.Element(presentation + "Grid.RowDefinitions")?
                    .Elements(presentation + "RowDefinition").Count() == 2 &&
                buttonGrid.Elements(presentation + "Button").Count() == 2,
            "The two remaining lock-screen actions must share one column and two stacked rows.");
        XElement testButton = buttonGrid.Elements(presentation + "Button").Single(button =>
            (string?)button.Attribute("Name") == "LockScreenTestNowButton");
        XElement restoreButton = buttonGrid.Elements(presentation + "Button").Single(button =>
            (string?)button.Attribute("Name") == "LockScreenRestoreNowButton");
        Require((string?)testButton.Attribute("Grid.Row") == "0" &&
                ((string?)testButton.Attribute("Grid.Column") ?? "0") == "0" &&
                testButton.Attribute("Grid.ColumnSpan") is null &&
                (string?)testButton.Attribute("HorizontalAlignment") == "Stretch" &&
                (string?)restoreButton.Attribute("Grid.Row") == "1" &&
                ((string?)restoreButton.Attribute("Grid.Column") ?? "0") == "0" &&
                restoreButton.Attribute("Grid.ColumnSpan") is null &&
                (string?)restoreButton.Attribute("HorizontalAlignment") == "Stretch",
            "The test action must sit above the restore action, and each must stretch across the column.");
        string mainWindowSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml.cs"));
        Require(!mainWindowSource.Contains("LockScreenCancelRecovery", StringComparison.Ordinal) &&
                !mainWindowSource.Contains("LockScreenOptOut", StringComparison.Ordinal),
            "The Settings code-behind must not keep handlers or refresh logic for the removed buttons.");

        XElement previewBorder = main.Descendants(presentation + "Border")
            .Single(element => element.Descendants(presentation + "Image").Any(image =>
                (string?)image.Attribute("Name") == "LockScreenPreviewImage"));
        Require((string?)previewBorder.Attribute("VerticalAlignment") == "Stretch" &&
                (string?)previewBorder.Attribute("Grid.Row") == "1" &&
                buttonColumn.Descendants(presentation + "Border").Contains(previewBorder),
            "The preview must stay above the action buttons, inside the same column container.");

        XDocument repair = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepairWindow.xaml"));
        XElement hint = repair.Descendants(presentation + "TextBlock")
            .Single(element => ((string?)element.Attribute("Text"))?.StartsWith(
                "Pilih mode yang bermasalah", StringComparison.Ordinal) == true);
        Require((string?)hint.Attribute("HorizontalAlignment") == "Left",
            "The category instruction must start flush with the left panel instead of being centred.");

        XElement pill = repair.Descendants(presentation + "Border")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "ModePill");
        Require((string?)pill.Attribute("Width") == "258" &&
                (string?)pill.Attribute("Height") == "52" &&
                (string?)pill.Attribute("VerticalAlignment") == "Center",
            "The mode block must keep a fixed size tall enough for the descender in Spotlight.");
        Require(pill.Descendants(presentation + "StackPanel").First().Attribute("Orientation") is null,
            "The mode block must stack its label and value on two fixed lines.");
        XElement modeName = repair.Descendants(presentation + "TextBlock")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "ModeNameText");
        Require((string?)modeName.Attribute("TextWrapping") == "NoWrap",
            "The mode name must stay on a single line without wrapping.");

        string windowSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "LockScreenModeRepairWindow.xaml.cs"));
        Require(windowSource.Contains("LockScreenModeNames.Short(", StringComparison.Ordinal) &&
                !windowSource.Contains("ModeNameText.Text = status.FlagsReadable\n            ? LockScreenModeNames.Describe(",
                    StringComparison.Ordinal),
            "The mode block must show the short mode name without the parenthetical description.");
    }

    /// <summary>
    /// A Spotlight check without positive image evidence reads Menunggu and never counts
    /// as complete, while the compact mode names keep their fixed wording.
    /// </summary>
    private static void VerifySpotlightWaitingMessage()
    {
        Require(LockScreenModeNames.Short(LockScreenBackgroundMode.Picture) == "Picture" &&
                LockScreenModeNames.Short(LockScreenBackgroundMode.Slideshow) == "Slideshow" &&
                LockScreenModeNames.Short(LockScreenBackgroundMode.Spotlight) == "Spotlight" &&
                LockScreenModeNames.Short(LockScreenBackgroundMode.Unknown) == "tidak dapat dipastikan",
            "The compact mode name must drop the parenthetical description.");
        Require(LockScreenModeNames.Describe(LockScreenBackgroundMode.Picture) == "Picture (gambar)",
            "The full mode description must stay available for the category list.");

        Require(LockScreenRepairLogText.For(true, LockScreenRepairFailureReason.None) == "OK: " &&
                LockScreenRepairLogText.For(false, LockScreenRepairFailureReason.PendingSpotlightEvidence) == "Menunggu: " &&
                LockScreenRepairLogText.For(false, LockScreenRepairFailureReason.VerificationFailed) == "Belum berhasil: ",
            "A Spotlight check that only waits for Windows image evidence must read Menunggu, not Belum berhasil.");

        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.Unknown,
                LockScreenRepairRecoveryState.None, managedByPolicy: false, spotlightImageVerified: false,
                policyStatusReadable: true),
            "Spotlight without any verified image must never count as complete.");
    }

    private static void VerifyHistoryDialogRefreshesItself()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenHistoryCleanupWindow.xaml.cs"));
        Require(source.Contains("new DispatcherTimer(DispatcherPriority.Background)", StringComparison.Ordinal) &&
                source.Contains("TimeSpan.FromSeconds(3)", StringComparison.Ordinal) &&
                source.Contains("private async Task AutoRefreshAsync()", StringComparison.Ordinal) &&
                source.Contains("!IsVisible", StringComparison.Ordinal) &&
                source.Contains("ApplyView(view);", StringComparison.Ordinal) &&
                source.Contains("string.Equals(fingerprint, _viewFingerprint, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                source.Contains("SameCell(existing.Cell, cell)", StringComparison.Ordinal),
            "The history dialog must refresh its own slot list, skip unchanged views, and reuse unchanged cards so the active badge and previews follow Windows.");
        Require(source.Contains("_refreshTimer.Stop();", StringComparison.Ordinal),
            "The history dialog must stop its refresh timer when the window closes.");
    }

    private static void VerifyCacheProofRequiresPositiveContent()
    {
        Require(LockScreenCacheProofPolicy.IsMosqueContent("AAAA", "AAAA", null, false) &&
                LockScreenCacheProofPolicy.IsMosqueContent("BBBB", "AAAA", "BBBB", false) &&
                LockScreenCacheProofPolicy.IsMosqueContent("CCCC", "AAAA", "BBBB", true) &&
                !LockScreenCacheProofPolicy.IsMosqueContent("DDDD", "AAAA", "BBBB", false),
            "A mosque cache master must match the source bytes, rendered bytes, or positive re-encoding proof.");
        Require(!LockScreenCacheProofPolicy.CanRefreshVariant(
                    contentMatches: false, journalAvailable: true, journalContainsSlot: true),
            "A newer timestamp and journal entry must not authorize a cache write without content proof.");
        Require(!LockScreenCacheProofPolicy.CanRefreshVariant(
                    contentMatches: true, journalAvailable: true, journalContainsSlot: false),
            "A journal, when present, may narrow the candidate slots but must not widen them.");
        Require(LockScreenCacheProofPolicy.CanRefreshVariant(
                    contentMatches: true, journalAvailable: false, journalContainsSlot: false),
            "Positive content proof must remain sufficient when no slot journal is available.");

        Require(!LockScreenCacheProofPolicy.CanCommitVariantReplacement(false, true, true) &&
                !LockScreenCacheProofPolicy.CanCommitVariantReplacement(true, false, true) &&
                !LockScreenCacheProofPolicy.CanCommitVariantReplacement(true, true, false) &&
                LockScreenCacheProofPolicy.CanCommitVariantReplacement(true, true, true),
            "A cache replacement must require unchanged content, master timestamp, and target bytes at commit time.");
    }

    private static void VerifyReconcileVariantRollsBackWhenMasterChangesDuringReplacement()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-reconcile-race-" + Guid.NewGuid().ToString("N"));
        string cache = Path.Combine(root, "ReadOnly");
        string slot = Path.Combine(cache, "LockScreen_A");
        Directory.CreateDirectory(slot);
        try
        {
            string master = Path.Combine(slot, "LockScreen.jpg");
            string variant = Path.Combine(slot, "LockScreen___640_480_notdimmed.jpg");
            string changedMaster = Path.Combine(root, "changed-master.jpg");
            File.WriteAllBytes(master, "master-v1"u8.ToArray());
            File.WriteAllBytes(variant, "variant-v1"u8.ToArray());
            File.WriteAllBytes(changedMaster, "master-v2"u8.ToArray());
            DateTime masterWrite = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(master, masterWrite);
            File.SetLastWriteTimeUtc(variant, masterWrite.AddMinutes(-2));

            string masterHash = HashFile(master);
            string variantHash = HashFile(variant);
            string changedMasterHash = HashFile(changedMaster);
            bool replacementObserved = false;
            bool StillCurrent()
            {
                if (!replacementObserved && !string.Equals(HashFile(variant), variantHash, StringComparison.OrdinalIgnoreCase))
                {
                    replacementObserved = true;
                    File.WriteAllBytes(master, File.ReadAllBytes(changedMaster));
                    File.SetLastWriteTimeUtc(master, masterWrite);
                }
                return true;
            }

            var repair = new WindowsLockScreenCacheRepair(root, cache, new NoOpCachePermission(),
                new WpfLockScreenCacheImageEncoder());
            var snapshot = new LockScreenRestoreSnapshot(LockScreenRestoreSnapshot.CurrentVersion,
                LockScreenBackgroundMode.Picture, 0, 0, null, null, "temporary.jpg", new string('A', 64),
                DateTimeOffset.UtcNow, true);

            bool rejected = false;
            try
            {
                repair.ReconcileVariantsForMaster(snapshot, masterHash, StillCurrent, CancellationToken.None);
            }
            catch (IOException)
            {
                rejected = true;
            }

            Require(rejected && replacementObserved && HashFile(variant) == variantHash &&
                    HashFile(master) == changedMasterHash &&
                    File.GetLastWriteTimeUtc(master) == masterWrite,
                "A master changed during restore-variant replacement must roll the old variant back byte-for-byte.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyQuarantinePathRejectsReparsePoints()
    {
        Require(!LockScreenPathSafetyPolicy.IsReparseFree(FileAttributes.ReparsePoint) &&
                LockScreenPathSafetyPolicy.IsReparseFree(FileAttributes.Directory),
            "A quarantine root or target with the reparse-point attribute must be rejected before a file move.");

        FileAttributes[] chain =
        [
            FileAttributes.Directory,
            FileAttributes.ReparsePoint,
            FileAttributes.Directory
        ];
        Require(!LockScreenPathSafetyPolicy.IsReparseFreeChain(chain),
            "A reparse point anywhere in the quarantine ancestor chain must be rejected.");
    }

    private static void VerifyBlockedJournalDeleteIsConditional()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-journal-cas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new FileLockScreenRestoreStore(root);
            DateTimeOffset deadline = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
            string temporaryPath = Path.Combine(root,
                LockScreenStatePaths.TemporaryImagePrefix + "conditional-delete.jpg");
            LockScreenRestoreSnapshot blocked = new(
                LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
                null, null, temporaryPath, new string('A', 64), deadline, true,
                RestoreRequested: true, PreviousImageUnavailable: true)
            {
                RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
            };
            store.Save(blocked);

            Require(store.TryDeleteBlocked(),
                "A blocked journal must be deleted when the user has installed a verified Picture source.");
            Require(store.Load() is null,
                "Deleting the verified blocked journal must leave no journal behind.");

            LockScreenRestoreSnapshot active = blocked with { RestoreBlockedReason = null };
            store.Save(active);
            Require(!store.TryDeleteBlocked() && store.Load() is not null,
                "A replacement active journal must never be deleted by blocked-journal resolution.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyBlockedJournalResolutionUsesConditionalDelete()
    {
        string sourcePath = Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepair.cs");
        string source = File.ReadAllText(sourcePath);
        int start = source.IndexOf("private bool ResolveBlockedJournal()", StringComparison.Ordinal);
        int end = source.IndexOf("private void DeleteOtherRepairCopies", start, StringComparison.Ordinal);
        Require(start >= 0 && end > start, "The guided repair source must contain the blocked-journal resolver.");
        string resolver = source[start..end];
        Require(resolver.Contains("store.TryDeleteBlocked()", StringComparison.Ordinal) &&
                !resolver.Contains("store.Delete()", StringComparison.Ordinal),
            "Guided repair must resolve a blocked journal through the guarded compare-and-delete operation.");
    }

    private static async Task VerifyBlockedJournalIsInertAsync()
    {
        DateTimeOffset originalDeadline = new(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot blocked = CreateBlockedSnapshot(originalDeadline);
        var store = new MemoryRestoreStore(blocked);
        var backend = new WorkflowBackend { Ownership = LockScreenImageOwnership.TemporaryImage };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.BeginOrExtendAsync(
            "new-prayer.png", originalDeadline.AddHours(1), CancellationToken.None, TimeSpan.FromMinutes(10));

        Require(result == LockScreenTransactionResult.PreviousImageUnverified &&
                store.Snapshot?.RestoreAtUtc == originalDeadline &&
                store.Snapshot?.RestoreBlockedReason == LockScreenRestoreStatus.BlockedNoVerifiedSource &&
                backend.ApplyCalls == 0 && !store.Deleted,
            "A blocked recovery journal must remain inert when the next prayer trigger arrives.");
    }

    private static async Task VerifyBlockedJournalSurvivesUpdateAsync()
    {
        DateTimeOffset originalDeadline = new(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot blocked = CreateBlockedSnapshot(originalDeadline);
        var store = new MemoryRestoreStore(blocked);
        var backend = new WorkflowBackend
        {
            Ownership = LockScreenImageOwnership.TemporaryImage,
            AlreadyRestored = true
        };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.ForceRestoreForUpdateAsync(CancellationToken.None);

        Require(result == LockScreenTransactionResult.ForcedRestored && store.QuarantinedForUpdate &&
                !store.Cleared && !store.Deleted &&
                store.Snapshot?.RestoreBlockedReason == LockScreenRestoreStatus.BlockedNoVerifiedSource,
            "An update must quarantine, not delete, a journal blocked by no-verified-source.");
    }

    private static async Task VerifyUnreadableJournalSurvivesUpdateAsync()
    {
        var store = new MemoryRestoreStore(null)
        {
            LoadFailure = new IOException("Injected unreadable lock-screen journal.")
        };
        var backend = new WorkflowBackend { Ownership = LockScreenImageOwnership.TemporaryImage };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.ForceRestoreForUpdateAsync(CancellationToken.None);

        Require(result == LockScreenTransactionResult.ForcedRestored && store.QuarantinedForUpdate &&
                !store.Cleared && !store.Deleted,
            "An unreadable journal must be quarantined for the next startup, never cleared during update.");
    }

    private static async Task VerifyTransientRestoreIoRemainsRetryableAsync()
    {
        DateTimeOffset deadline = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot pending = new(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, "temporary.png", new string('A', 64), deadline, true);
        var store = new MemoryRestoreStore(pending);
        var backend = new WorkflowBackend
        {
            Ownership = LockScreenImageOwnership.TemporaryImage,
            TransientRestoreFailures = 1
        };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult? first = null;
        Exception? failure = null;
        try { first = await transaction.RestoreAsync(CancellationToken.None); }
        catch (IOException ex) { failure = ex; }

        Require(failure is null && first == LockScreenTransactionResult.PendingVerification &&
                store.Snapshot is not null && store.Snapshot.RestoreBlockedReason is null && !store.Deleted,
            "A transient I/O failure must remain retryable and must not become a permanent no-verified-source block.");

        if (first == LockScreenTransactionResult.PendingVerification)
        {
            LockScreenTransactionResult retry = await transaction.RestoreAsync(CancellationToken.None);
            Require(retry == LockScreenTransactionResult.Restored && store.Snapshot is null && store.Deleted,
                "A retry after transient restore I/O must complete normally and close the recovered journal.");
        }
    }

    private static async Task VerifyUnauthorizedRestoreIoRemainsRetryableAsync()
    {
        DateTimeOffset deadline = new(2026, 12, 13, 9, 30, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot pending = new(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, "temporary.png", new string('A', 64), deadline, true);
        var store = new MemoryRestoreStore(pending);
        var backend = new WorkflowBackend
        {
            Ownership = LockScreenImageOwnership.TemporaryImage,
            TransientRestoreFailure = new UnauthorizedAccessException("Injected transient ACL failure.")
        };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult? result = null;
        Exception? failure = null;
        try { result = await transaction.RestoreAsync(CancellationToken.None); }
        catch (Exception ex) { failure = ex; }

        Require(failure is null && result == LockScreenTransactionResult.PendingVerification &&
                store.Snapshot is not null && store.Snapshot.RestoreBlockedReason is null && !store.Deleted,
            "An unauthorized transient restore failure must remain retryable and must not block the journal permanently.");
    }

    private static async Task VerifyTransientCompleteRecoveryIoRemainsRetryableAsync()
    {
        DateTimeOffset deadline = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot pending = new(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, "temporary.png", new string('A', 64), deadline, true);
        var store = new MemoryRestoreStore(pending);
        var backend = new WorkflowBackend
        {
            Ownership = LockScreenImageOwnership.TemporaryImage,
            TransientCompleteRecoveryFailures = 1
        };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult? first = null;
        Exception? failure = null;
        try { first = await transaction.RestoreAsync(CancellationToken.None); }
        catch (Exception ex) { failure = ex; }

        Require(failure is null && first == LockScreenTransactionResult.PendingVerification &&
                store.Snapshot is not null && store.Snapshot.RestoreBlockedReason is null && !store.Deleted,
            "A transient cache-recovery I/O failure must remain retryable and must not block the journal permanently.");

        if (first == LockScreenTransactionResult.PendingVerification)
        {
            LockScreenTransactionResult retry = await transaction.RestoreAsync(CancellationToken.None);
            Require(retry == LockScreenTransactionResult.Restored && store.Snapshot is null && store.Deleted,
                "A retry after transient cache-recovery I/O must complete normally and close the recovered journal.");
        }
    }

    private static async Task VerifyTransientCaptureIoRemainsRetryableAsync()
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
            DateTimeOffset deadline = new(2026, 12, 13, 11, 0, 0, TimeSpan.Zero);
            LockScreenRestoreSnapshot captured = new(
                LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
                null, null, "temporary.png", new string('A', 64), deadline, false);
            var store = new MemoryRestoreStore(null);
            var backend = new WorkflowBackend
            {
                CaptureFailure = transientFailure,
                CaptureResult = captured
            };
            var transaction = new LockScreenImageTransaction(backend, store);

            LockScreenTransactionResult? first = null;
            Exception? failure = null;
            try
            {
                first = await transaction.BeginOrExtendAsync("prayer.png", deadline.AddMinutes(-1),
                    CancellationToken.None, TimeSpan.FromMinutes(1));
            }
            catch (Exception ex) { failure = ex; }

            Require(failure is null && first == LockScreenTransactionResult.PendingVerification &&
                    backend.ApplyCalls == 0 && store.Snapshot is null && !store.Deleted,
                $"A transient {transientFailure.GetType().Name} capture failure must return a retryable result " +
                "without applying or journaling an image.");

            if (first == LockScreenTransactionResult.PendingVerification)
            {
                backend.CaptureFailure = null;
                LockScreenTransactionResult retry = await transaction.BeginOrExtendAsync("prayer.png", deadline.AddMinutes(-1),
                    CancellationToken.None, TimeSpan.FromMinutes(1));
                Require(retry == LockScreenTransactionResult.Applied && backend.ApplyCalls == 1 &&
                        store.Snapshot is { IsApplied: true },
                    $"A retry after transient {transientFailure.GetType().Name} capture failure must apply normally.");
            }
        }
    }

    private static async Task VerifyUnverifiedCaptureSkipsApplyAsync()
    {
        DateTimeOffset deadline = new(2026, 12, 14, 15, 10, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot captured = new(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Spotlight, 0, 1,
            null, null, "temporary.png", new string('B', 64), deadline, false,
            PreviousImageUnavailable: true);
        var store = new MemoryRestoreStore(null);
        var backend = new WorkflowBackend { CaptureResult = captured };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.BeginOrExtendAsync(
            "prayer.png", deadline.AddMinutes(-1), CancellationToken.None, TimeSpan.FromMinutes(1));

        Require(result == LockScreenTransactionResult.PreviousImageUnverified &&
                backend.ApplyCalls == 0 && store.Snapshot is null && !store.Deleted,
            "An apply whose previous image cannot be proven must not install the prayer image " +
            "or leave a journal behind.");
    }

    private static async Task VerifyBlockedDynamicJournalReleasesModeAsync()
    {
        foreach (LockScreenBackgroundMode mode in new[]
                 { LockScreenBackgroundMode.Spotlight, LockScreenBackgroundMode.Slideshow })
        {
            DateTimeOffset deadline = new(2026, 12, 14, 15, 10, 0, TimeSpan.Zero);
            LockScreenRestoreSnapshot blocked = new(
                LockScreenRestoreSnapshot.CurrentVersion, mode,
                mode == LockScreenBackgroundMode.Slideshow ? 1 : 0,
                mode == LockScreenBackgroundMode.Spotlight ? 1 : 0,
                null, null, "temporary.png", new string('C', 64), deadline, true,
                RestoreRequested: true)
            {
                RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
            };
            var store = new MemoryRestoreStore(blocked);
            var backend = new WorkflowBackend { Ownership = LockScreenImageOwnership.TemporaryImage };
            var transaction = new LockScreenImageTransaction(backend, store);

            LockScreenTransactionResult result = await transaction.RestoreAsync(CancellationToken.None);

            Require(result == LockScreenTransactionResult.Restored && backend.DynamicModeRestoreCalls == 1 &&
                    backend.ApplyCalls == 0 && store.Deleted,
                $"A blocked {mode} journal must hand the mode flags back instead of leaving the " +
                "prayer image in the Windows Picture source.");
        }

        // The same release must never run on a managed device or while the policy is unreadable.
        foreach ((bool managed, bool readable, LockScreenTransactionResult expected) in new[]
                 {
                     (true, true, LockScreenTransactionResult.PreviousImageUnverified),
                     (false, false, LockScreenTransactionResult.PendingVerification)
                 })
        {
            DateTimeOffset deadline = new(2026, 12, 14, 15, 10, 0, TimeSpan.Zero);
            LockScreenRestoreSnapshot blocked = new(
                LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Spotlight, 0, 1,
                null, null, "temporary.png", new string('D', 64), deadline, true,
                RestoreRequested: true)
            {
                RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
            };
            var store = new MemoryRestoreStore(blocked);
            var backend = new WorkflowBackend { Ownership = LockScreenImageOwnership.TemporaryImage };
            var transaction = new LockScreenImageTransaction(backend, store, () => (managed, readable));

            LockScreenTransactionResult result = await transaction.RestoreAsync(CancellationToken.None);

            Require(result == expected &&
                    backend.DynamicModeRestoreCalls == 0 && !store.Deleted,
                $"A blocked Spotlight journal must not release the mode when managed={managed} " +
                $"readable={readable}; expected {expected}.");
        }
    }

    private static async Task VerifyBlockedPictureJournalStaysBlockedAsync()
    {
        DateTimeOffset deadline = new(2026, 12, 14, 15, 10, 0, TimeSpan.Zero);
        LockScreenRestoreSnapshot blocked = CreateBlockedSnapshot(deadline);
        var store = new MemoryRestoreStore(blocked);
        var backend = new WorkflowBackend { Ownership = LockScreenImageOwnership.TemporaryImage };
        var transaction = new LockScreenImageTransaction(backend, store);

        LockScreenTransactionResult result = await transaction.RestoreAsync(CancellationToken.None);

        Require(result == LockScreenTransactionResult.PreviousImageUnverified &&
                backend.DynamicModeRestoreCalls == 0 && !store.Deleted &&
                store.Snapshot?.RestoreBlockedReason == LockScreenRestoreStatus.BlockedNoVerifiedSource,
            "A blocked Picture journal must stay blocked; only the guided Picture repair may resolve it.");
    }

    private static async Task VerifyPictureRepairRetainsTargetAfterVerificationFailureAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-repair-target-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        string outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        try
        {
            string source = Path.Combine(outside, "user-photo.bmp");
            File.WriteAllBytes(source, "synthetic-bmp"u8.ToArray());
            string temporary = Path.Combine(managed,
                LockScreenStatePaths.TemporaryImagePrefix + "blocked.bmp");
            File.WriteAllBytes(temporary, "synthetic-bmp"u8.ToArray());
            var store = new FileLockScreenRestoreStore(managed);
            var blocked = new LockScreenRestoreSnapshot(
                LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
                null, null, temporary, HashFile(temporary), DateTimeOffset.UtcNow, true,
                RestoreRequested: true, PreviousImageUnavailable: true)
            {
                RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
            };
            store.Save(blocked);
            var native = new RepairVerificationFailureNative();
            var service = new LockScreenModeRepair(managed, native, safetyProbe: () => new LockScreenSafetyInfo(
                true, LockScreenBackgroundMode.Picture, true, false, true, "Host smoke safety probe."));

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
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static LockScreenRestoreSnapshot CreateBlockedSnapshot(DateTimeOffset deadline) =>
        new(LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            null, null, "temporary.png", new string('A', 64), deadline, true,
            RestoreRequested: true)
        {
            RestoreBlockedReason = LockScreenRestoreStatus.BlockedNoVerifiedSource
        };

    private sealed class MemoryRestoreStore(LockScreenRestoreSnapshot? initial) : ILockScreenRestoreStore
    {
        internal LockScreenRestoreSnapshot? Snapshot { get; private set; } = initial;
        internal bool QuarantinedForUpdate { get; private set; }
        internal bool Cleared { get; private set; }
        internal bool Deleted { get; private set; }
        internal Exception? LoadFailure { get; init; }

        public LockScreenRestoreSnapshot? Load() =>
            LoadFailure is null ? Snapshot : throw LoadFailure;
        public void Save(LockScreenRestoreSnapshot snapshot) => Snapshot = snapshot;
        public void Delete()
        {
            Deleted = true;
            Snapshot = null;
        }
        public bool TryDeleteBlocked()
        {
            if (Snapshot?.RestoreBlockedReason is not { Length: > 0 }) return false;
            Deleted = true;
            Snapshot = null;
            return true;
        }
        public void QuarantineForUpdate() => QuarantinedForUpdate = true;
        public void ClearAll()
        {
            Cleared = true;
            Snapshot = null;
        }
    }

    private sealed class WorkflowBackend : ILockScreenImageBackend
    {
        internal LockScreenImageOwnership Ownership { get; set; } = LockScreenImageOwnership.TemporaryImage;
        internal int TransientRestoreFailures { get; set; }
        internal Exception? TransientRestoreFailure { get; set; }
        internal int TransientCompleteRecoveryFailures { get; set; }
        internal Exception? CaptureFailure { get; set; }
        internal LockScreenRestoreSnapshot? CaptureResult { get; set; }
        internal int ApplyCalls { get; private set; }
        internal bool AlreadyRestored { get; set; }
        internal int DynamicModeRestoreCalls { get; private set; }
        internal bool DynamicModeRestoreSucceeds { get; set; } = true;
        private bool _restored;

        public LockScreenRestoreSnapshot CaptureSnapshot(string imagePath, DateTimeOffset restoreAtUtc) =>
            CaptureResult ?? throw new InvalidOperationException("The test must not capture a new transaction.");

        public Task<LockScreenRestoreSnapshot> CaptureSnapshotAsync(string imagePath, DateTimeOffset restoreAtUtc,
            CancellationToken cancellationToken)
        {
            if (CaptureFailure is not null) throw CaptureFailure;
            return Task.FromResult(CaptureSnapshot(imagePath, restoreAtUtc));
        }

        public Task ApplyTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
        {
            ApplyCalls++;
            return Task.CompletedTask;
        }

        public Task MaintainTemporaryImageAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public LockScreenImageOwnership CheckTemporaryImage(LockScreenRestoreSnapshot snapshot) => Ownership;

        public Task RestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken)
        {
            _restored = true;
            return Task.CompletedTask;
        }

        public Task RestoreJournaledAsync(LockScreenRestoreSnapshot snapshot,
            Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
        {
            if (TransientRestoreFailure is not null) throw TransientRestoreFailure;
            if (TransientRestoreFailures > 0)
            {
                TransientRestoreFailures--;
                throw new IOException("Injected transient restore I/O failure.");
            }
            _restored = true;
            return Task.CompletedTask;
        }

        public bool IsRestored(LockScreenRestoreSnapshot snapshot) => AlreadyRestored || _restored;

        public Task<bool> TryRestoreDynamicModeAsync(LockScreenRestoreSnapshot snapshot,
            Action<LockScreenRestoreSnapshot> persist, CancellationToken cancellationToken)
        {
            DynamicModeRestoreCalls++;
            return Task.FromResult(DynamicModeRestoreSucceeds);
        }

        public void CompleteRecovery(LockScreenRestoreSnapshot snapshot)
        {
            if (TransientCompleteRecoveryFailures > 0)
            {
                TransientCompleteRecoveryFailures--;
                throw new IOException("Injected transient cache-recovery I/O failure.");
            }
        }

        public void Cleanup(LockScreenRestoreSnapshot snapshot) { }
    }

    private sealed class NoOpCachePermission : ILockScreenCachePermission
    {
        public void EnsureAccess() { }
    }

    private sealed class InspectionNative(string currentImagePath) : ILockScreenNativePlatform
    {
        public bool MatchesSpotlightCreative(string sha256) => false;
        public bool IsSupported() => true;
        public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags() => (0, 0);
        public string GetCurrentLocalImagePath() => currentImagePath;
        public Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null) { }
    }

    private sealed class MutationCountingNative : ILockScreenNativePlatform
    {
        private (int SlideshowEnabled, int SpotlightEnabled) _flags = (0, 0);
        private string? _currentImagePath;

        internal int ModeWriteCalls { get; private set; }
        internal int ImageWriteCalls { get; private set; }

        internal void Configure(int slideshowEnabled, int spotlightEnabled, string currentImagePath)
        {
            _flags = (slideshowEnabled, spotlightEnabled);
            _currentImagePath = currentImagePath;
        }

        public bool MatchesSpotlightCreative(string sha256) => false;
        public bool IsSupported() => true;
        public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags() => _flags;
        public string GetCurrentLocalImagePath() => _currentImagePath ??
            throw new FileNotFoundException("No current image.");
        public Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken)
        {
            ImageWriteCalls++;
            _currentImagePath = imagePath;
            return Task.CompletedTask;
        }
        public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null)
        {
            ModeWriteCalls++;
            _flags = (slideshowEnabled, spotlightEnabled);
        }
    }

    private sealed class SecurityInspectionNative : ILockScreenNativePlatform
    {
        public bool MatchesSpotlightCreative(string sha256) => false;
        public bool IsSupported() => true;
        public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags() =>
            throw new System.Security.SecurityException("Injected mode inspection failure.");
        public string GetCurrentLocalImagePath() => throw new FileNotFoundException("No current image.");
        public Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null) { }
    }

    private sealed class RepairVerificationFailureNative : ILockScreenNativePlatform
    {
        private int _modeReads;

        internal string? CurrentImagePath { get; private set; }
        internal int ImageWriteCalls { get; private set; }

        public bool MatchesSpotlightCreative(string sha256) => false;
        public bool IsSupported() => true;

        public (int SlideshowEnabled, int SpotlightEnabled) ReadModeFlags()
        {
            _modeReads++;
            if (_modeReads == 2) throw new IOException("Injected Picture verification failure.");
            return (0, 0);
        }

        public string GetCurrentLocalImagePath() =>
            CurrentImagePath ?? throw new FileNotFoundException("Host smoke has no current image.");

        public Task SetImageAsync(string imagePath, Func<bool> canWrite, CancellationToken cancellationToken)
        {
            if (!canWrite()) throw new InvalidOperationException("Host smoke ownership guard rejected the write.");
            ImageWriteCalls++;
            CurrentImagePath = imagePath;
            return Task.CompletedTask;
        }

        public void WriteModeFlags(int slideshowEnabled, int spotlightEnabled, Func<bool>? canWrite = null) { }
    }

    private static string HashFile(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Require(bool condition, string message)
    {
        if (condition) return;
        _failures++;
        Console.WriteLine("FAIL: " + message);
    }
}
