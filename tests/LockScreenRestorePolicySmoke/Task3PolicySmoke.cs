using System;
using System.IO;
using System.Security.Cryptography;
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
        VerifyRecoveryActionScope();
        await VerifyRepairActionsLeaveCallerThreadAsync();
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

    private static void VerifyCompletionEvidence()
    {
        LockAppProcessStatus noProcess = new(null, 0, "not running");
        LockAppProcessStatus oneProcess = new(123, 1, "verified", IsVerified: true);
        LockAppProcessStatus unverifiedProcess = new(456, 1, "wrong path", IsVerified: false);

        Require(LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None),
            "Picture completion requires Picture mode and a proven user-owned source.");
        Require(!LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.Application,
                    LockScreenRepairRecoveryState.None) &&
                !LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.Unknown,
                    LockScreenRepairRecoveryState.None),
            "Picture completion must reject application-owned and uncertain sources.");
        Require(!LockScreenRepairCompletionPolicy.IsPictureComplete(
                    LockScreenBackgroundMode.Picture, LockScreenRepairSource.User,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true),
            "A managed device must not produce a Picture repair completion banner.");

        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, noProcess, processReloadVerified: false,
                    LockScreenRepairRecoveryState.None),
            "A missing LockApp process is not evidence that a reload happened.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: false,
                    LockScreenRepairRecoveryState.None),
            "A running LockApp process is not evidence that a reload happened.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, noProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None),
            "A missing LockApp process is not evidence that a new process was reloaded.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, unverifiedProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None),
            "A LockApp PID whose path or session was not verified cannot satisfy completion evidence.");
        Require(LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None),
            "Slideshow completion requires an explicit reload and a newly observed LockApp process.");
        Require(!LockScreenRepairCompletionPolicy.IsSlideshowComplete(
                    LockScreenBackgroundMode.Slideshow, oneProcess, processReloadVerified: true,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true),
            "A managed device must not produce a Slideshow repair completion banner.");

        foreach (LockScreenRepairSource source in new[]
        {
            LockScreenRepairSource.Application,
            LockScreenRepairSource.User,
            LockScreenRepairSource.Unknown
        })
        {
            Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                        LockScreenBackgroundMode.Spotlight, source, 0, 0,
                        LockScreenRepairRecoveryState.None),
                "Spotlight completion requires usable assets: " + source);
            bool expected = source != LockScreenRepairSource.Application;
            Require(LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                        LockScreenBackgroundMode.Spotlight, source, 1, 0,
                        LockScreenRepairRecoveryState.None) == expected,
                "Spotlight completion must reject a proven application source and allow otherwise-unproven sources: " + source);
        }

        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                    LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.User, 1, 0,
                    LockScreenRepairRecoveryState.Blocked),
            "A blocked recovery must not produce a completion banner.");
        Require(!LockScreenRepairCompletionPolicy.IsSpotlightComplete(
                    LockScreenBackgroundMode.Spotlight, LockScreenRepairSource.User, 1, 0,
                    LockScreenRepairRecoveryState.None, managedByPolicy: true),
            "A managed device must not produce a Spotlight repair completion banner.");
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
                    managedByPolicy: false),
            "A blocked recovery may prepare Picture mode but must not trust a caller-supplied action flag.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Blocked, LockScreenBackgroundMode.Slideshow,
                    managedByPolicy: false) &&
                !LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Blocked, LockScreenBackgroundMode.Spotlight,
                    managedByPolicy: false),
            "A blocked recovery must not switch to Slideshow or Spotlight.");
        Require(!LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.Active, LockScreenBackgroundMode.Picture,
                    managedByPolicy: false) &&
                !LockScreenRepairRecoveryPolicy.AllowsModeSwitch(
                    LockScreenRepairRecoveryState.None, LockScreenBackgroundMode.Picture,
                    managedByPolicy: true),
            "An active journal blocks every mode switch, and a managed device blocks Picture mode too.");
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
