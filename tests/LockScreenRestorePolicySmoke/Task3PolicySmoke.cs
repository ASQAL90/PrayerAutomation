using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PrayerAutomation.UI;

namespace LockScreenRestorePolicySmoke;

/// <summary>Behavioral seams for the guided lock-screen repair window.</summary>
internal static class Task3PolicySmoke
{
    internal static async Task RunAsync()
    {
        VerifySourceProvenance();
        VerifyCompletionEvidence();
        VerifyInspectionFailureInvalidatesCompletion();
        VerifyRepairUserSourceEligibility();
        VerifyRecoveryActionScope();
        await VerifyRepairActionsLeaveCallerThreadAsync();
        await VerifyRepairActionWaitsForTransactionAsync();
        await VerifyExplicitCancellationWaitsForTransactionAsync();
        await VerifyExplicitCancellationWaitsForSchedulerTickAsync();
        await VerifyForcedRestoreWaitsForSchedulerTickAsync();
        await VerifyTestApplyIsDrainedBeforeCancellationAndForcedRestoreAsync();
        await VerifyTestApplyResumesAfterCancellationAsync();
        await VerifyRestoreOnlyRejectsLateSchedulerTicksAsync();
    }

    private static void VerifySourceProvenance()
    {
        string root = Path.Combine(Path.GetTempPath(), "ayojamaah-repair-policy-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        string outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);

        string temporary = CreateFile(managed, LockScreenStatePaths.TemporaryImagePrefix + "prayer.jpg");
        string previous = CreateFile(managed, LockScreenStatePaths.RestoreImagePrefix + "original.jpg");
        string replacement = CreateFile(managed, LockScreenStatePaths.RestoreImagePrefix + "replacement.jpg");
        File.WriteAllText(replacement, File.ReadAllText(previous));
        string nativeBridge = CreateFile(managed, LockScreenStatePaths.BridgeImagePrefix + "native.jpg");
        string bundledBridge = CreateFile(managed, LockScreenStatePaths.BridgeImagePrefix + "bundled.jpg");
        string mosque = CreateFile(managed, LockScreenStatePaths.RestoreImagePrefix + "mosque.jpg");
        string repair = CreateFile(managed, LockScreenStatePaths.RepairImagePrefix + "user.jpg");
        string uncertain = CreateFile(outside, "windows-selected.jpg");

        var snapshot = new LockScreenRestoreSnapshot(
            LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
            previous, Hash(previous), temporary, Hash(temporary),
            DateTimeOffset.UtcNow.AddMinutes(30), true,
            BridgeImagePath: nativeBridge, BridgeImageSha256: Hash(nativeBridge),
            BridgeImageSource: LockScreenBridgeSource.NativeStream,
            ReplacementImagePath: replacement, ReplacementImageSha256: Hash(replacement),
            MosqueImage: new LockScreenMosqueImage(mosque, Hash(mosque), null));
        LockScreenRestoreSnapshot bundledSnapshot = snapshot with
        {
            BridgeImagePath = bundledBridge,
            BridgeImageSha256 = Hash(bundledBridge),
            BridgeImageSource = LockScreenBridgeSource.EmbeddedBundle
        };

        Require(LockScreenRepairSourcePolicy.Classify(temporary, managed, snapshot) == LockScreenRepairSource.Application,
            "The prayer temporary image must be classified as application-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(mosque, managed, snapshot) == LockScreenRepairSource.Application,
            "A journaled mosque image must be classified as application-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(previous, managed, snapshot) == LockScreenRepairSource.User,
            "A captured original with journaled user provenance must be classified as user-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(replacement, managed, snapshot) == LockScreenRepairSource.User,
            "A successful restore replacement must be classified as user-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(nativeBridge, managed, snapshot) == LockScreenRepairSource.User,
            "A native-stream bridge with user provenance must be classified as user-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(repair, managed, snapshot) == LockScreenRepairSource.Unknown,
            "A repair-copy path without persisted path-and-hash provenance must remain unknown.");
        var repairProvenance = new LockScreenRepairImageProvenance(
            repair, Hash(repair), LockScreenRepairSource.User);
        Require(LockScreenRepairSourcePolicy.Classify(repair, managed, snapshot, repairProvenance) ==
                LockScreenRepairSource.User,
            "A repair copy with persisted path, hash, and user source role must be classified as user-owned.");
        var mismatchedProvenance = repairProvenance with { Sha256 = new string('F', 64) };
        Require(LockScreenRepairSourcePolicy.Classify(repair, managed, snapshot, mismatchedProvenance) ==
                LockScreenRepairSource.Unknown,
            "A repair provenance record with a different hash must not prove user ownership.");

        var provenanceStore = new LockScreenRepairProvenanceStore(managed);
        provenanceStore.Save(repairProvenance);
        LockScreenRepairImageProvenance? loadedProvenance = provenanceStore.Load();
        Require(loadedProvenance == repairProvenance,
            "The repair provenance store must round-trip the exact path, hash, and source role.");
        Require(LockScreenRepairSourcePolicy.Classify(bundledBridge, managed, bundledSnapshot) ==
                LockScreenRepairSource.Application,
            "A bundled mosque bridge must be classified as application-owned.");
        Require(LockScreenRepairSourcePolicy.Classify(uncertain, managed, snapshot) == LockScreenRepairSource.Unknown,
            "An arbitrary Windows-selected file without provenance must remain unknown.");
        Require(LockScreenRepairSourcePolicy.Classify(bundledBridge, managed, null) == LockScreenRepairSource.Unknown,
            "A managed bridge path without journaled provenance must remain unknown.");

        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private static void VerifyRepairUserSourceEligibility()
    {
        string root = Path.Combine(Path.GetTempPath(), "ayojamaah-user-source-" + Guid.NewGuid().ToString("N"));
        string managed = Path.Combine(root, "managed");
        string outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(managed);
        Directory.CreateDirectory(outside);
        try
        {
            string temporary = CreateFile(managed, LockScreenStatePaths.TemporaryImagePrefix + "prayer.jpg");
            string repair = CreateFile(managed, LockScreenStatePaths.RepairImagePrefix + "copy.jpg");
            string applicationArtwork = CreateFile(outside, "known-artwork.jpg");
            string userPhoto = CreateFile(outside, "user-photo.jpg");
            string artworkHash = Hash(applicationArtwork);

            Require(!LockScreenRepairSourcePolicy.IsEligibleUserSource(
                    temporary, Hash(temporary), managed, Array.Empty<string>()),
                "A managed prayer derivative must not be accepted as a user-owned Picture source.");
            Require(!LockScreenRepairSourcePolicy.IsEligibleUserSource(
                    repair, Hash(repair), managed, Array.Empty<string>()),
                "A managed repair copy must not be accepted as a user-owned Picture source.");
            Require(!LockScreenRepairSourcePolicy.IsEligibleUserSource(
                    applicationArtwork, artworkHash, managed, new[] { artworkHash }),
                "Known bundled application artwork must not be accepted as a user-owned Picture source.");
            Require(LockScreenRepairSourcePolicy.IsEligibleUserSource(
                    userPhoto, Hash(userPhoto), managed, new[] { artworkHash }),
                "An outside user-selected photo that is not application artwork must remain eligible.");

            string sourceLink = Path.Combine(root, "source-link");
            Directory.CreateSymbolicLink(sourceLink, managed);
            string linkedManagedFile = Path.Combine(sourceLink, Path.GetFileName(temporary));
            bool rejected = !LockScreenRepairSourcePolicy.IsEligibleUserSource(
                linkedManagedFile, Hash(linkedManagedFile), managed, Array.Empty<string>());
            Directory.Delete(sourceLink);
            Require(rejected,
                "A managed derivative reached through an outside directory link must not be accepted as a user-owned Picture source.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyCompletionEvidence()
    {
        LockAppProcessStatus noProcess = new(null, 0, "not running");
        LockAppProcessStatus oneProcess = new(123, 1, "verified", IsVerified: true);
        LockAppProcessStatus unverifiedProcess = new(456, 1, "wrong path", IsVerified: false);

        Require(LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "Picture completion requires Picture mode and a proven user-owned source.");
        Require(!LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.Application,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true) &&
                !LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.Unknown,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "Picture completion must reject application-owned and uncertain sources.");
        Require(!LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true, policyStatusReadable: true),
            "A managed device must not produce a Picture repair completion banner.");
        Require(!LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: false),
            "An unreadable policy status must not produce a Picture repair completion banner.");

        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, noProcess, processReloadVerified: false,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "A missing LockApp process is not evidence that a reload happened.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: false,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "A running LockApp process is not evidence that a reload happened.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, noProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "A missing LockApp process is not evidence that a new process was reloaded.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, unverifiedProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "A LockApp PID whose path or session was not verified cannot satisfy completion evidence.");
        Require(LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: true),
            "Slideshow completion requires an explicit reload and a newly observed LockApp process.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true, policyStatusReadable: true),
            "A managed device must not produce a Slideshow repair completion banner.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, policyStatusReadable: false),
            "An unreadable policy status must not produce a Slideshow repair completion banner.");

        foreach (LockScreenRepairSource source in new[]
        {
            LockScreenRepairSource.Application,
            LockScreenRepairSource.User,
            LockScreenRepairSource.Unknown
        })
        {
            Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                        LockScreenBackgroundMode.Spotlight, source, 0, 0,
                        LockScreenRepairRecoveryState.None, managedByPolicy: false, spotlightImageVerified: false,
                        policyStatusReadable: true),
                "Spotlight completion requires usable assets: " + source);
            Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                        LockScreenBackgroundMode.Spotlight, source, 1, 0,
                        LockScreenRepairRecoveryState.None, managedByPolicy: false, spotlightImageVerified: false,
                        policyStatusReadable: true),
                "Spotlight completion must require positive creative-image evidence, not merely usable assets: " + source);
            bool expected = source != LockScreenRepairSource.Application;
            Require(LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                        LockScreenBackgroundMode.Spotlight, source, 1, 0,
                        LockScreenRepairRecoveryState.None, managedByPolicy: false,
                        spotlightImageVerified: true, policyStatusReadable: true) == expected,
                "Spotlight completion may proceed only after the active image matches the selected Spotlight creative: " + source);
        }

        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                    LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.User, 1, 0,
                    LockScreenRepairRecoveryState.Blocked, managedByPolicy: false, spotlightImageVerified: false,
                    policyStatusReadable: true),
            "A blocked recovery must not produce a completion banner.");
        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                    LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.User, 1, 0,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true, spotlightImageVerified: false,
                    policyStatusReadable: true),
            "A managed device must not produce a Spotlight repair completion banner.");
        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                    LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.User, 1, 0,
                    LockScreenRepairRecoveryState.None, managedByPolicy: false, spotlightImageVerified: true,
                    policyStatusReadable: false),
            "An unreadable policy status must not produce a Spotlight repair completion banner.");
    }

    private static void VerifyInspectionFailureInvalidatesCompletion()
    {
        var completion = new LockScreenRepairCompletionState();
        completion.MarkDone(LockScreenBackgroundMode.Picture);
        completion.MarkDone(LockScreenBackgroundMode.Slideshow);
        Require(completion.IsDone(LockScreenBackgroundMode.Picture) &&
                completion.IsDone(LockScreenBackgroundMode.Slideshow),
            "The completion-state fixture must start with two verified categories.");

        completion.InvalidateAfterInspectionFailure();

        Require(!completion.IsDone(LockScreenBackgroundMode.Picture) &&
                !completion.IsDone(LockScreenBackgroundMode.Slideshow) &&
                completion.CompletedCategories.Count == 0,
            "A failed status inspection must invalidate every stale completion category.");
    }

    private static void VerifyRecoveryActionScope()
    {
        Require(LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    LockScreenRepairRecoveryState.None, isPictureRecoveryPath: false, managedByPolicy: false),
            "A normal repair may run when no journal or managed policy is active.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    LockScreenRepairRecoveryState.Active, isPictureRecoveryPath: true, managedByPolicy: false),
            "An active journal must block every repair action.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    LockScreenRepairRecoveryState.Blocked, isPictureRecoveryPath: false, managedByPolicy: false),
            "A blocked journal must block actions other than the explicit Picture repair.");
        Require(LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    LockScreenRepairRecoveryState.Blocked, isPictureRecoveryPath: true, managedByPolicy: false),
            "The explicit Picture repair must remain available to resolve a blocked journal.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsRepairAction(
                    LockScreenRepairRecoveryState.None, isPictureRecoveryPath: true, managedByPolicy: true),
            "A managed device must block every mutating repair action.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsVerification(
                    LockScreenRepairRecoveryState.Active),
            "An active journal must block every repair-window action, including verification.");
        Require(LockScreenRepairRecoveryPolicy.AllowsVerification(
                    LockScreenRepairRecoveryState.Blocked),
            "A blocked journal may still be inspected read-only, but only Picture repair can resolve it.");
        Require(LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Blocked, LockScreenBackgroundMode.Picture,
                    managedByPolicy: false) &&
                LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Blocked, LockScreenBackgroundMode.Slideshow,
                    managedByPolicy: false) &&
                LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Blocked, LockScreenBackgroundMode.Spotlight,
                    managedByPolicy: false),
            "A blocked journal may still switch modes: the switch neither resolves nor deletes the journal, " +
            "and the finished banner still requires no pending journal.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Active, LockScreenBackgroundMode.Picture,
                    managedByPolicy: false) &&
                !LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.None, LockScreenBackgroundMode.Picture,
                    managedByPolicy: true),
            "An active journal blocks every mode switch, and a managed device blocks Picture mode too.");
        Require(LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(
                    LockScreenRepairRecoveryState.Blocked, managedByPolicy: false) &&
                LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(
                    LockScreenRepairRecoveryState.None, managedByPolicy: false),
            "The Spotlight stage-one reset may run without a journal or while the journal is blocked.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(
                    LockScreenRepairRecoveryState.Active, managedByPolicy: false) &&
                !LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(
                    LockScreenRepairRecoveryState.None, managedByPolicy: true),
            "An active transaction or a managed device must block the Spotlight stage-one reset.");
    }

    private static async Task VerifyRepairActionsLeaveCallerThreadAsync()
    {
        int callerThread = Environment.CurrentManagedThreadId;
        int actionThread = 0;
        await LockScreenRepairActionRunner.RunAsync(() =>
        {
            actionThread = Environment.CurrentManagedThreadId;
            return Task.FromResult(true);
        });
        Require(actionThread != 0 && actionThread != callerThread,
            "A repair action must run outside the UI dispatcher thread.");
    }

    private static async Task VerifyRepairActionWaitsForTransactionAsync()
    {
        var applyEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var repairEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new BlockingApplyBackend(applyEntered, releaseApply);
        var store = new TransactionMemoryStore();
        var transaction = new LockScreenImageTransaction(backend, store);

        Task<LockScreenTransactionResult> applyTask = transaction.BeginOrExtendAsync(
            "temporary.png", DateTimeOffset.UtcNow, CancellationToken.None);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<bool> repairTask = LockScreenRepairActionRunner.RunAsync(() =>
        {
            repairEntered.TrySetResult(true);
            return Task.FromResult(true);
        });

        await Task.Delay(200);
        Require(!repairEntered.Task.IsCompleted,
            "A guided repair action must wait while a lock-screen transaction is applying an image.");
        releaseApply.TrySetResult(true);
        await Task.WhenAll(applyTask, repairTask).WaitAsync(TimeSpan.FromSeconds(5));
        Require(repairEntered.Task.IsCompleted,
            "A guided repair action must continue after the active lock-screen transaction releases the shared gate.");
    }

    private static async Task VerifyExplicitCancellationWaitsForTransactionAsync()
    {
        var applyEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new BlockingApplyBackend(applyEntered, releaseApply);
        var store = new TransactionMemoryStore();
        var transaction = new LockScreenImageTransaction(backend, store);

        Task<LockScreenTransactionResult> applyTask = transaction.BeginOrExtendAsync(
            "temporary.png", DateTimeOffset.UtcNow, CancellationToken.None);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task clearTask = transaction.ClearPendingAsync(CancellationToken.None);

        await Task.Delay(200);
        Require(!clearTask.IsCompleted && store.HasSnapshot,
            "Explicit recovery cancellation must wait without clearing the journal during an active transaction.");
        releaseApply.TrySetResult(true);
        await Task.WhenAll(applyTask, clearTask).WaitAsync(TimeSpan.FromSeconds(5));
        Require(!store.HasSnapshot,
            "Explicit recovery cancellation must clear the journal after the active transaction releases the shared gate.");
    }

    private static async Task VerifyExplicitCancellationWaitsForSchedulerTickAsync()
    {
        var providerEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        var store = new TransactionMemoryStore();
        var transaction = new LockScreenImageTransaction(backend, store);
        using var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            transaction,
            imagePathProvider: (_, _) =>
            {
                providerEntered.TrySetResult(true);
                releaseProvider.Task.GetAwaiter().GetResult();
                return "temporary.png";
            });

        DateTimeOffset due = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
        Task tick = Task.Run(async () => await scheduler.ProcessTickAsync(due));
        await providerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Task cancellation = scheduler.CancelPendingRecoveryAsync();
        await Task.Delay(200);
        Require(!cancellation.IsCompleted,
            "Explicit recovery cancellation must wait for an in-flight scheduler tick before clearing the journal.");

        releaseProvider.TrySetResult(true);
        await Task.WhenAll(tick, cancellation).WaitAsync(TimeSpan.FromSeconds(5));
        Require(backend.ApplyCalls == 0 && !store.HasSnapshot,
            "Explicit recovery cancellation must prevent the in-flight tick from applying a new image and leave no journal.");
    }

    private static async Task VerifyForcedRestoreWaitsForSchedulerTickAsync()
    {
        var providerEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        var store = new TransactionMemoryStore();
        var transaction = new LockScreenImageTransaction(backend, store);
        using var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            transaction,
            imagePathProvider: (_, _) =>
            {
                providerEntered.TrySetResult(true);
                releaseProvider.Task.GetAwaiter().GetResult();
                return "temporary.png";
            });

        DateTimeOffset due = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
        Task tick = Task.Run(async () => await scheduler.ProcessTickAsync(due));
        await providerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Task<LockScreenTransactionResult> forcedRestore = scheduler.ForceRestoreForUpdateAsync();
        await Task.Delay(200);
        Require(!forcedRestore.IsCompleted,
            "Forced update restore must wait for an in-flight scheduler tick before closing the journal.");

        releaseProvider.TrySetResult(true);
        await Task.WhenAll(tick, forcedRestore).WaitAsync(TimeSpan.FromSeconds(5));
        Require(backend.ApplyCalls == 0 && !store.HasSnapshot,
            "Forced update restore must prevent the in-flight tick from applying a new image and leave no journal.");
    }

    private static async Task VerifyTestApplyIsDrainedBeforeCancellationAndForcedRestoreAsync()
    {
        bool cancellationWaited = false;
        bool forcedRestoreWaited = false;
        bool cancellationLeftNoApply = false;
        bool forcedRestoreLeftNoApply = false;

        var cancellationProviderEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationReleaseProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationReleaseApply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationBackend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            cancellationReleaseApply);
        var cancellationStore = new TransactionMemoryStore();
        var cancellationTransaction = new LockScreenImageTransaction(cancellationBackend, cancellationStore);
        using (var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            cancellationTransaction,
            imagePathProvider: (_, _) =>
            {
                cancellationProviderEntered.TrySetResult(true);
                cancellationReleaseProvider.Task.GetAwaiter().GetResult();
                return "temporary.png";
            }))
        {
            Task<LockScreenTransactionResult> applyTask = Task.Run(async () =>
                await scheduler.ApplyTestAsync(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));
            await cancellationProviderEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Task cancellationTask = scheduler.CancelPendingRecoveryAsync();
            await Task.Delay(200);
            cancellationWaited = !cancellationTask.IsCompleted;

            cancellationReleaseApply.TrySetResult(true);
            cancellationReleaseProvider.TrySetResult(true);
            await Task.WhenAll(applyTask, cancellationTask).WaitAsync(TimeSpan.FromSeconds(5));
            cancellationLeftNoApply = cancellationBackend.ApplyCalls == 0 && !cancellationStore.HasSnapshot;
        }

        var forcedProviderEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forcedReleaseProvider = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forcedReleaseApply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forcedBackend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            forcedReleaseApply);
        var forcedStore = new TransactionMemoryStore();
        var forcedTransaction = new LockScreenImageTransaction(forcedBackend, forcedStore);
        using var forcedScheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            forcedTransaction,
            imagePathProvider: (_, _) =>
            {
                forcedProviderEntered.TrySetResult(true);
                forcedReleaseProvider.Task.GetAwaiter().GetResult();
                return "temporary.png";
            });
        Task<LockScreenTransactionResult> forcedApplyTask = Task.Run(async () =>
            await forcedScheduler.ApplyTestAsync(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1)));
        await forcedProviderEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Task<LockScreenTransactionResult> forcedRestoreTask = forcedScheduler.ForceRestoreForUpdateAsync();
        await Task.Delay(200);
        forcedRestoreWaited = !forcedRestoreTask.IsCompleted;

        forcedReleaseApply.TrySetResult(true);
        forcedReleaseProvider.TrySetResult(true);
        await Task.WhenAll(forcedApplyTask, forcedRestoreTask).WaitAsync(TimeSpan.FromSeconds(5));
        forcedRestoreLeftNoApply = forcedBackend.ApplyCalls == 0 && !forcedStore.HasSnapshot;

        Require(cancellationWaited && forcedRestoreWaited &&
                cancellationLeftNoApply && forcedRestoreLeftNoApply,
            "Cancellation and forced update must drain an in-flight test apply before closing the journal, and the apply must not recreate one afterwards.");
    }

    private static async Task VerifyRestoreOnlyRejectsLateSchedulerTicksAsync()
    {
        var cancellationBackend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        var cancellationStore = new TransactionMemoryStore();
        using (var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            new LockScreenImageTransaction(cancellationBackend, cancellationStore),
            imagePathProvider: (_, _) => "temporary.png"))
        {
            await scheduler.CancelPendingRecoveryAsync();
            IReadOnlyList<LockScreenTransactionResult> results = await scheduler.ProcessTickAsync(
                new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero));

            Require(results.Count == 0 && cancellationBackend.ApplyCalls == 0 &&
                    cancellationBackend.RetryInactiveHistoryCalls == 0,
                "A scheduler tick that starts after explicit cancellation must be ignored without recovery or apply work.");
        }

        var forcedBackend = new BlockingApplyBackend(
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        var forcedStore = new TransactionMemoryStore();
        using (var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            new LockScreenImageTransaction(forcedBackend, forcedStore),
            imagePathProvider: (_, _) => "temporary.png"))
        {
            await scheduler.ForceRestoreForUpdateAsync();
            IReadOnlyList<LockScreenTransactionResult> results = await scheduler.ProcessTickAsync(
                new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero));

            Require(results.Count == 0 && forcedBackend.ApplyCalls == 0 &&
                    forcedBackend.RetryInactiveHistoryCalls == 0,
                "A scheduler tick that starts after forced update restore must be ignored without recovery or apply work.");
        }
    }

    /// <summary>An explicit one-minute test must work again after an explicit cancellation.</summary>
    private static async Task VerifyTestApplyResumesAfterCancellationAsync()
    {
        var applyEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        releaseApply.TrySetResult(true);
        var backend = new BlockingApplyBackend(applyEntered, releaseApply);
        var store = new TransactionMemoryStore();
        using var scheduler = new LockScreenImageScheduler(
            () => true,
            _ => [new LockScreenPrayerTrigger("Dhuhr", TimeSpan.FromHours(12))],
            () => TimeZoneInfo.Utc,
            null,
            new LockScreenImageTransaction(backend, store),
            imagePathProvider: (_, _) => "temporary.png");

        await scheduler.CancelPendingRecoveryAsync();
        LockScreenTransactionResult result = await scheduler.ApplyTestAsync(
            new DateTimeOffset(2026, 12, 14, 15, 20, 0, TimeSpan.Zero), TimeSpan.FromMinutes(1));

        Require(result == LockScreenTransactionResult.Applied && backend.ApplyCalls == 1 && store.HasSnapshot,
            "Pressing the one-minute test after an explicit cancellation must apply the prayer image " +
            "instead of answering NoActiveTransaction forever.");
    }

    private sealed class BlockingApplyBackend(
        TaskCompletionSource<bool> applyEntered,
        TaskCompletionSource<bool> releaseApply) : ILockScreenImageBackend
    {
        internal int ApplyCalls { get; private set; }
        internal int RetryInactiveHistoryCalls { get; private set; }

        public LockScreenRestoreSnapshot CaptureSnapshot(string imagePath, DateTimeOffset restoreAtUtc) =>
            new(LockScreenRestoreSnapshot.CurrentVersion, LockScreenBackgroundMode.Picture, 0, 0,
                null, null, imagePath, new string('A', 64), restoreAtUtc, false);

        public async Task ApplyTemporaryImageAsync(LockScreenRestoreSnapshot snapshot,
            CancellationToken cancellationToken)
        {
            ApplyCalls++;
            applyEntered.TrySetResult(true);
            await releaseApply.Task.WaitAsync(cancellationToken);
        }

        public Task MaintainTemporaryImageAsync(LockScreenRestoreSnapshot snapshot,
            CancellationToken cancellationToken) => Task.CompletedTask;
        public LockScreenImageOwnership CheckTemporaryImage(LockScreenRestoreSnapshot snapshot) =>
            LockScreenImageOwnership.TemporaryImage;
        public Task RestoreAsync(LockScreenRestoreSnapshot snapshot, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public Task RetryInactiveHistoryAsync(CancellationToken cancellationToken)
        {
            RetryInactiveHistoryCalls++;
            return Task.CompletedTask;
        }
        public bool IsRestored(LockScreenRestoreSnapshot snapshot) => false;
        public void Cleanup(LockScreenRestoreSnapshot snapshot) { }
    }

    private sealed class TransactionMemoryStore : ILockScreenRestoreStore
    {
        private LockScreenRestoreSnapshot? _snapshot;
        internal bool HasSnapshot => _snapshot is not null;
        public LockScreenRestoreSnapshot? Load() => _snapshot;
        public void Save(LockScreenRestoreSnapshot snapshot) => _snapshot = snapshot;
        public void Delete() => _snapshot = null;
        public void ClearAll() => _snapshot = null;
    }

    private static string CreateFile(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, name);
        return path;
    }

    private static string Hash(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Require(bool condition, string message)
    {
        if (condition) return;
        Console.WriteLine("FAIL: " + message);
        Environment.Exit(1);
    }
}
