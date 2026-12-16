using System;
using System.IO;
using System.Security.Cryptography;
using PrayerAutomation.UI;

namespace LockScreenRestorePolicySmoke;

/// <summary>
/// Behavior seams for the fix6 round: the repair window keeps its category after a mode
/// switch, the live test needs saved consent, and Spotlight evidence separates "waiting
/// for Windows" from "no proof" and from "complete".
/// </summary>
internal static class Fix6PolicySmoke
{
    internal static void Run()
    {
        VerifyCategoryStaysAfterModeSwitch();
        VerifySettingsGates();
        VerifyBridgeSlotPriority();
        VerifySlotCopyFollowsPriorityOrder();
        VerifyCacheSlotBridgeIsAccepted();
        VerifySpotlightEvidenceDecision();
        VerifyWindowWiringUsesTheNewPolicies();
    }

    private static void VerifyCategoryStaysAfterModeSwitch()
    {
        Require(LockScreenRepairCategoryPolicy.ShouldAdoptWindowsMode(
                categoryInitialized: false, userSelected: false, windowsModeKnown: true),
            "The first readable Windows mode must choose the category.");
        Require(!LockScreenRepairCategoryPolicy.ShouldAdoptWindowsMode(
                categoryInitialized: true, userSelected: false, windowsModeKnown: true),
            "After the first adoption a later mode switch must not move the guide to Picture.");
        Require(!LockScreenRepairCategoryPolicy.ShouldAdoptWindowsMode(
                categoryInitialized: false, userSelected: true, windowsModeKnown: true),
            "A category the user picked must never be replaced by the Windows mode.");
        Require(!LockScreenRepairCategoryPolicy.ShouldAdoptWindowsMode(
                categoryInitialized: false, userSelected: false, windowsModeKnown: false),
            "An unreadable Windows mode must not force the Picture category.");
    }

    private static void VerifySettingsGates()
    {
        Require(!LockScreenSettingsGate.CanRunLiveTest(
                savedConsent: false, managedByPolicy: false, canChangeTemporarily: true, inProgress: false),
            "The live test must refuse while the consent is only ticked in the form.");
        Require(LockScreenSettingsGate.CanRunLiveTest(
                savedConsent: true, managedByPolicy: false, canChangeTemporarily: true, inProgress: false),
            "Saved consent on a manageable device must allow the live test.");
        Require(!LockScreenSettingsGate.CanRunLiveTest(
                savedConsent: true, managedByPolicy: true, canChangeTemporarily: true, inProgress: false),
            "A managed device must never run the live test.");
        Require(!LockScreenSettingsGate.CanRunLiveTest(
                savedConsent: true, managedByPolicy: false, canChangeTemporarily: false, inProgress: false),
            "The live test needs the temporary-image permission.");
        Require(!LockScreenSettingsGate.CanRunLiveTest(
                savedConsent: true, managedByPolicy: false, canChangeTemporarily: true, inProgress: true),
            "A running live test must not start twice.");

        Require(LockScreenSettingsGate.CanClearHistory(inProgress: false),
            "The history cleanup button is a diagnostic action and must stay enabled without consent.");
        Require(!LockScreenSettingsGate.CanClearHistory(inProgress: true),
            "The history cleanup button must be disabled only while its own work runs.");
    }

    private static void VerifyBridgeSlotPriority()
    {
        string[] spotlight = LockScreenBridgeCapturePolicy.PreferredSlots(LockScreenBackgroundMode.Spotlight);
        Require(spotlight.Length == 9 &&
                spotlight[0] == LockScreenCacheAccess.SpotlightSlotName &&
                spotlight[1] == LockScreenCacheAccess.FallbackSlotName &&
                spotlight[2] == "LockScreen_A" && spotlight[^1] == "LockScreen_G",
            "Spotlight must prefer slot O, then Z, then the A-G ring.");
        string[] slideshow = LockScreenBridgeCapturePolicy.PreferredSlots(LockScreenBackgroundMode.Slideshow);
        Require(slideshow.Length == 8 &&
                slideshow[0] == LockScreenCacheAccess.FallbackSlotName &&
                slideshow[1] == "LockScreen_A" && slideshow[^1] == "LockScreen_G",
            "Slideshow must prefer slot Z, then the A-G ring, and never slot O.");
        Require(LockScreenBridgeCapturePolicy.PreferredSlots(LockScreenBackgroundMode.Picture).Length == 0,
            "Picture mode has no dynamic bridge to capture from the cache slots.");
    }

    private static void VerifySlotCopyFollowsPriorityOrder()
    {
        string root = Path.Combine(Path.GetTempPath(), "AyoJamaah-fix6-slot-" + Guid.NewGuid().ToString("N"));
        string cache = Path.Combine(root, "cache");
        string managed = Path.Combine(root, "managed");
        Directory.CreateDirectory(Path.Combine(cache, "LockScreen_O"));
        Directory.CreateDirectory(Path.Combine(cache, "LockScreen_Z"));
        Directory.CreateDirectory(Path.Combine(cache, "LockScreen_A"));
        try
        {
            byte[] o = [11, 12, 13, 14];
            byte[] z = [21, 22, 23, 24];
            byte[] a = [31, 32, 33, 34];
            File.WriteAllBytes(Path.Combine(cache, "LockScreen_O", "LockScreen.jpg"), o);
            File.WriteAllBytes(Path.Combine(cache, "LockScreen_Z", "LockScreen.jpg"), z);
            File.WriteAllBytes(Path.Combine(cache, "LockScreen_A", "LockScreen.jpg"), a);
            var repair = new WindowsLockScreenCacheRepair(managed, cache, new NoPermission());

            string? first = repair.TryCopyPreferredSlotImage(LockScreenBackgroundMode.Spotlight,
                _ => true, CancellationToken.None);
            Require(first is not null && File.Exists(first) && File.ReadAllBytes(first).SequenceEqual(o),
                "Spotlight must copy the image from slot O first and keep its bytes.");
            Require(File.Exists(Path.Combine(cache, "LockScreen_O", "LockScreen.jpg")),
                "Reading a slot for the bridge must leave the slot file in place.");

            string rejected = Convert.ToHexString(SHA256.HashData(o));
            string? second = repair.TryCopyPreferredSlotImage(LockScreenBackgroundMode.Spotlight,
                hash => !string.Equals(hash, rejected, StringComparison.OrdinalIgnoreCase), CancellationToken.None);
            Require(second is not null && File.ReadAllBytes(second).SequenceEqual(z),
                "When slot O is not acceptable, the next slot in the Windows order (Z) must be used.");

            string? slideshow = repair.TryCopyPreferredSlotImage(LockScreenBackgroundMode.Slideshow,
                _ => true, CancellationToken.None);
            Require(slideshow is not null && File.ReadAllBytes(slideshow).SequenceEqual(z),
                "Slideshow must start from slot Z, never from slot O.");

            string? none = repair.TryCopyPreferredSlotImage(LockScreenBackgroundMode.Picture,
                _ => true, CancellationToken.None);
            Require(none is null, "Picture mode has no dynamic bridge slot to copy from.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void VerifyCacheSlotBridgeIsAccepted()
    {
        const string hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
        LockScreenRestoreSourceDecision decision = LockScreenRestoreSourcePolicy.Choose(
            previousPath: null, previousSha256: null, previousVerified: false,
            previousIsApplicationArtwork: false,
            bridgePath: @"C:\Users\me\AppData\Local\PrayerAutomation\LockScreen\bridge.jpg",
            bridgeSha256: hash, bridgeVerified: true, bridgeIsApplicationArtwork: false,
            bridgeSource: LockScreenBridgeSource.CacheSlot);
        Require(decision.HasVerifiedSource && !decision.Blocked && decision.Role == LockScreenRestoreSourceRole.Bridge,
            "A verified cache-slot bridge must be usable to restore the dynamic mode image.");

        LockScreenRestoreSourceDecision artwork = LockScreenRestoreSourcePolicy.Choose(
            previousPath: null, previousSha256: null, previousVerified: false,
            previousIsApplicationArtwork: false,
            bridgePath: @"C:\Users\me\bridge.jpg", bridgeSha256: hash, bridgeVerified: true,
            bridgeIsApplicationArtwork: true, bridgeSource: LockScreenBridgeSource.CacheSlot);
        Require(!artwork.HasVerifiedSource && artwork.Blocked,
            "Application artwork copied into a cache slot must never return as a restore source.");
    }

    private static void VerifySpotlightEvidenceDecision()
    {
        LockScreenSpotlightFacts Complete(string? slotFile = null, string? streamFile = null,
            bool creative = false, bool streamCreative = false) => new(
                LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true,
                ActiveIsApplicationImage: false, ActiveSlotFileName: null,
                MatchingSlotFileName: slotFile, StreamSlotFileName: streamFile,
                ActiveMatchesCreative: creative, StreamMatchesCreative: streamCreative,
                ActiveIsWindowsDefault: false, SpotlightSlotImageCount: 1, SpotlightAssetCount: 0);

        LockScreenSpotlightDecision slot = LockScreenSpotlightEvidence.Decide(
            Complete(slotFile: "LockScreen___1920_1200_notdimmed.jpg"));
        Require(slot.State == LockScreenSpotlightEvidenceState.Complete && slot.Verified &&
                slot.Description.Contains("slot O: cocok", StringComparison.Ordinal) &&
                slot.Description.Contains("LockScreen___1920_1200_notdimmed.jpg", StringComparison.Ordinal),
            "A file hash that matches slot O must complete Spotlight with the concrete file name.");

        LockScreenSpotlightDecision stream = LockScreenSpotlightEvidence.Decide(
            Complete(streamFile: "LockScreen___1920_1200.jpg"));
        Require(stream.State == LockScreenSpotlightEvidenceState.Complete && stream.Verified &&
                stream.Description.Contains("stream", StringComparison.Ordinal),
            "A rendered stream that matches slot O must complete Spotlight when the file path does not.");

        LockScreenSpotlightDecision creative = LockScreenSpotlightEvidence.Decide(Complete(creative: true));
        Require(creative.State == LockScreenSpotlightEvidenceState.Complete && creative.Verified &&
                creative.Description.Contains("creative", StringComparison.Ordinal),
            "A registered Spotlight creative must complete the evidence.");

        LockScreenSpotlightDecision waiting = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true, ActiveIsApplicationImage: false,
            ActiveSlotFileName: null, MatchingSlotFileName: null, StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: false,
            SpotlightSlotImageCount: 1, SpotlightAssetCount: 0));
        Require(waiting.State == LockScreenSpotlightEvidenceState.ReadyWaiting && !waiting.Verified &&
                waiting.Description.Contains("belum terbukti", StringComparison.Ordinal),
            "A slot that merely contains files must stay waiting instead of complete or failed.");

        LockScreenSpotlightDecision assets = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true, ActiveIsApplicationImage: false,
            ActiveSlotFileName: null, MatchingSlotFileName: null, StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: false,
            SpotlightSlotImageCount: 0, SpotlightAssetCount: 6));
        Require(assets.State == LockScreenSpotlightEvidenceState.ReadyWaiting && !assets.Verified &&
                assets.Description.Contains("aset", StringComparison.OrdinalIgnoreCase),
            "Downloaded Spotlight assets without an active match must stay waiting.");

        LockScreenSpotlightDecision stock = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true, ActiveIsApplicationImage: false,
            ActiveSlotFileName: null, MatchingSlotFileName: null, StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: true,
            SpotlightSlotImageCount: 1, SpotlightAssetCount: 6));
        Require(stock.State == LockScreenSpotlightEvidenceState.ReadyWaiting && !stock.Verified &&
                stock.Description.Contains("bawaan Windows", StringComparison.Ordinal),
            "The stock Windows fallback image must be named instead of reported as unknown evidence.");

        LockScreenSpotlightDecision empty = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true, ActiveIsApplicationImage: false,
            ActiveSlotFileName: null, MatchingSlotFileName: null, StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: false,
            SpotlightSlotImageCount: 0, SpotlightAssetCount: 0));
        Require(empty.State == LockScreenSpotlightEvidenceState.NoProof && !empty.Verified &&
                empty.Description.Contains("slot O", StringComparison.Ordinal),
            "An empty slot O without assets must stay without proof.");

        LockScreenSpotlightDecision artwork = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Spotlight, ActiveHashReadable: true, ActiveIsApplicationImage: true,
            ActiveSlotFileName: null, MatchingSlotFileName: "LockScreen.jpg", StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: false,
            SpotlightSlotImageCount: 1, SpotlightAssetCount: 1));
        Require(artwork.State == LockScreenSpotlightEvidenceState.NoProof && !artwork.Verified &&
                artwork.Description.Contains("milik aplikasi", StringComparison.Ordinal),
            "Application artwork must never count as Spotlight evidence even inside slot O.");

        LockScreenSpotlightDecision picture = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            LockScreenBackgroundMode.Picture, ActiveHashReadable: true, ActiveIsApplicationImage: false,
            ActiveSlotFileName: null, MatchingSlotFileName: null, StreamSlotFileName: null,
            ActiveMatchesCreative: false, StreamMatchesCreative: false, ActiveIsWindowsDefault: false,
            SpotlightSlotImageCount: 1, SpotlightAssetCount: 1));
        Require(picture.State == LockScreenSpotlightEvidenceState.NoProof &&
                picture.Description.Contains("bukan Spotlight", StringComparison.Ordinal),
            "Spotlight evidence must not be collected while Windows reports another mode.");
    }

    private static void VerifyWindowWiringUsesTheNewPolicies()
    {
        string window = ReadSource("LockScreenModeRepairWindow.xaml.cs");
        Require(window.Contains("ShouldAdoptWindowsMode", StringComparison.Ordinal) &&
                !window.Contains("_categoryChosen", StringComparison.Ordinal),
            "The repair window must adopt the Windows mode once through the shared policy.");
        Require(!window.Contains("InspectButton.IsEnabled = false", StringComparison.Ordinal),
            "The three-second refresh must not disable the inspect button; that is what made the cursor blink.");

        string main = ReadSource("MainWindow.xaml.cs");
        Require(main.Contains("LockScreenSettingsGate.CanClearHistory", StringComparison.Ordinal) &&
                main.Contains("LockScreenSettingsGate.CanRunLiveTest", StringComparison.Ordinal),
            "Both lock-screen settings buttons must go through the shared gates.");

        string xaml = ReadSource("MainWindow.xaml");
        Require(!xaml.Contains("Simpan izin gambar layar kunci terlebih dahulu", StringComparison.Ordinal),
            "The history cleanup button must not tell the user to save consent first.");
    }

    private static string ReadSource(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, fileName);
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    private sealed class NoPermission : ILockScreenCachePermission
    {
        public void EnsureAccess() { }
    }

    private static void Require(bool condition, string message)
    {
        if (condition) return;
        Console.WriteLine("FAIL: " + message);
        Environment.ExitCode = 1;
        throw new InvalidOperationException(message);
    }
}
