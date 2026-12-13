using System;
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

    private static void Main()
    {
        VerifyOriginalIsPreferred();
        VerifyBridgeIsUsedWhenOriginalIsMissing();
        VerifyApplicationArtworkIsNeverARestoreTarget();
        VerifyUnverifiedFilesAreNeverARestoreTarget();
        VerifyWindowsFallbackRole();
        VerifyBlockedDecisionCarriesNoPath();
        VerifyDiagnosticTransactionFilterKeepsEvidence();
        Console.WriteLine(_failures == 0
            ? "PASS: restore source policy installs only proven user-owned images, blocks everything else, and keeps diagnostic transaction evidence."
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

    private static void VerifyWindowsFallbackRole()
    {
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            null, null, false, false,
            @"C:\data\PrayerAutomation-LockScreen-Bridge-1.jpg", "DDDD", true, false,
            LockScreenBridgeSource.WindowsFallback);
        Require(decision.HasVerifiedSource && decision.Role == LockScreenRestoreSourceRole.WindowsFallback,
            "A Windows history fallback must be reported with its own role.");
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

    private static void Require(bool condition, string message)
    {
        if (condition) return;
        _failures++;
        Console.WriteLine("FAIL: " + message);
    }
}
