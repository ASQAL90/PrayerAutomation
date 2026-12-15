using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace PrayerAutomation.UI;

/// <summary>Who owns the image Windows currently has selected.</summary>
internal enum LockScreenRepairSource
{
    Unknown,
    /// <summary>The image is a transaction or mosque derivative owned by the application.</summary>
    Application,
    /// <summary>The image has verified user provenance.</summary>
    User
}

/// <summary>Verified LockApp process for the interactive console session.</summary>
internal sealed record LockAppProcessStatus(int? ProcessId, int ProcessCount, string Detail,
    bool IsVerified = false);

/// <summary>Reason a guided repair action did not complete.</summary>
internal enum LockScreenRepairFailureReason
{
    None,
    WindowsRejectedModeSwitch,
    ManagedPolicy,
    RecoveryBlocked,
    VerificationFailed,
    PendingSpotlightEvidence
}

/// <summary>Wording of the guided-repair log lines, shared by the window and its tests.</summary>
internal static class LockScreenRepairLogText
{
    /// <summary>Returns the prefix that tells the reader how a repair attempt ended.</summary>
    /// <param name="ok">Whether the repair attempt succeeded.</param>
    /// <param name="reason">Failure reason reported by the repair service.</param>
    /// <returns>"OK: ", "Menunggu: ", or "Belum berhasil: ".</returns>
    internal static string For(bool ok, LockScreenRepairFailureReason reason) =>
        ok
            ? "OK: "
            : reason == LockScreenRepairFailureReason.PendingSpotlightEvidence
                ? "Menunggu: "
                : "Belum berhasil: ";
}

/// <summary>Provenance rules for the image Windows currently reports.</summary>
internal static class LockScreenRepairSourcePolicy
{
    /// <summary>
    /// Returns true only for an outside user-selected image that is not known
    /// application artwork. Files in the managed transaction directory are always
    /// derivatives owned by the application, regardless of their file name.
    /// </summary>
    internal static bool IsEligibleUserSource(string sourcePath, string sourceSha256,
        string managedDirectory, IEnumerable<string> knownApplicationSha256)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(sourceSha256) ||
            string.IsNullOrWhiteSpace(managedDirectory) || knownApplicationSha256 is null)
            return false;

        string fullSource;
        string fullManaged;
        try
        {
            fullSource = Path.GetFullPath(sourcePath);
            fullManaged = Path.TrimEndingDirectorySeparator(Path.GetFullPath(managedDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
            System.Security.SecurityException)
        {
            return false;
        }

        string managedPrefix = fullManaged + Path.DirectorySeparatorChar;
        if (string.Equals(fullSource, fullManaged, StringComparison.OrdinalIgnoreCase) ||
            fullSource.StartsWith(managedPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            LockScreenPathSafetyPolicy.RejectReparseChain(fullSource);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
            UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }

        try
        {
            foreach (string knownHash in knownApplicationSha256)
            {
                if (string.Equals(sourceSha256, knownHash, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// Returns true when the hash belongs to application-produced bytes: bundled artwork,
    /// the prayer render, a mosque derivative, or an embedded-bundle bridge. Windows can
    /// copy those bytes into its own cache slot, so a slot match alone is not proof.
    /// </summary>
    /// <param name="sha256">Hash of the image Windows is displaying.</param>
    /// <param name="knownApplicationSha256">Bundled application artwork hashes.</param>
    /// <param name="snapshot">Pending restore journal, when one exists.</param>
    /// <returns>True when the bytes belong to the application and must not count as evidence.</returns>
    internal static bool IsApplicationImageHash(string? sha256, IEnumerable<string> knownApplicationSha256,
        LockScreenRestoreSnapshot? snapshot)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return true;
        try
        {
            foreach (string known in knownApplicationSha256)
                if (string.Equals(sha256, known, StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The artwork catalog is the exclusion list; failing to read it must refuse
            // the evidence rather than accept bytes that might be application artwork.
            return true;
        }
        if (snapshot is null) return false;
        if (SameHash(sha256, snapshot.TemporaryImageSha256)) return true;
        if (snapshot.MosqueImage is { } mosque &&
            (SameHash(sha256, mosque.Sha256) || SameHash(sha256, mosque.RenderedSha256))) return true;
        if (snapshot.PendingMosqueImage is { } pending &&
            (SameHash(sha256, pending.Sha256) || SameHash(sha256, pending.RenderedSha256))) return true;
        // A native-stream or cache-slot bridge copies bytes Windows was already showing;
        // those are never application artwork. Embedded bundles and the unverified
        // fallbacks still are.
        return snapshot.BridgeImageSource is not (LockScreenBridgeSource.NativeStream or
                LockScreenBridgeSource.CacheSlot) &&
            SameHash(sha256, snapshot.BridgeImageSha256);
    }

    /// <summary>Classifies the current image without treating an arbitrary path as user-owned.</summary>
    internal static LockScreenRepairSource Classify(string? currentPath, string managedDirectory,
        LockScreenRestoreSnapshot? snapshot, LockScreenRepairImageProvenance? provenance = null) =>
        Classify(currentPath, currentSha256: null, managedDirectory, snapshot, provenance);

    /// <summary>Classifies the current image using an already-read content hash when available.</summary>
    internal static LockScreenRepairSource Classify(string? currentPath, string? currentSha256, string managedDirectory,
        LockScreenRestoreSnapshot? snapshot, LockScreenRepairImageProvenance? provenance = null)
    {
        if (string.IsNullOrWhiteSpace(currentPath) || !File.Exists(currentPath)) return LockScreenRepairSource.Unknown;
        string fullPath;
        string managed;
        try
        {
            fullPath = Path.GetFullPath(currentPath);
            managed = Path.GetFullPath(managedDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return LockScreenRepairSource.Unknown;
        }

        string currentHash;
        try { currentHash = currentSha256 ?? ComputeSha256(fullPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LockScreenRepairSource.Unknown;
        }

        // Windows may report a cache copy with the same bytes instead of the path the copy
        // was installed from. Content identity is the durable part of provenance; a
        // different hash is never accepted just because the path is still remembered.
        if (provenance is not null && provenance.Source == LockScreenRepairSource.User &&
            SameHash(currentHash, provenance.Sha256))
            return LockScreenRepairSource.User;

        if (snapshot is not null)
        {
            if (Matches(fullPath, currentHash, snapshot.TemporaryImagePath, snapshot.TemporaryImageSha256))
                return LockScreenRepairSource.Application;
            if (Matches(fullPath, currentHash, snapshot.MosqueImage?.Path, snapshot.MosqueImage?.Sha256) ||
                Matches(fullPath, currentHash, snapshot.PendingMosqueImage?.Path, snapshot.PendingMosqueImage?.Sha256))
                return LockScreenRepairSource.Application;
            if (Matches(fullPath, currentHash, snapshot.PreviousImagePath, snapshot.PreviousImageSha256))
                return LockScreenRepairSource.User;
            if (Matches(fullPath, currentHash, snapshot.ReplacementImagePath, snapshot.ReplacementImageSha256))
            {
                bool copiedFromOriginal = SameHash(currentHash, snapshot.PreviousImageSha256);
                bool copiedFromNativeBridge =
                    snapshot.BridgeImageSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.CacheSlot &&
                    SameHash(currentHash, snapshot.BridgeImageSha256);
                return copiedFromOriginal || copiedFromNativeBridge
                    ? LockScreenRepairSource.User
                    : LockScreenRepairSource.Unknown;
            }
            if (Matches(fullPath, currentHash, snapshot.BridgeImagePath, snapshot.BridgeImageSha256) ||
                Matches(fullPath, currentHash, snapshot.ActiveBridgeImagePath, snapshot.BridgeImageSha256))
            {
                return snapshot.BridgeImageSource switch
                {
                    LockScreenBridgeSource.NativeStream => LockScreenRepairSource.User,
                    LockScreenBridgeSource.CacheSlot => LockScreenRepairSource.User,
                    LockScreenBridgeSource.EmbeddedBundle => LockScreenRepairSource.Application,
                    _ => LockScreenRepairSource.Unknown
                };
            }
        }

        if (LockScreenStatePaths.IsManagedFile(fullPath, LockScreenStatePaths.TemporaryImagePrefix, managed))
            return LockScreenRepairSource.Application;
        return LockScreenRepairSource.Unknown;
    }

    private static bool SameHash(string currentHash, string? expectedHash) =>
        !string.IsNullOrWhiteSpace(expectedHash) &&
        string.Equals(currentHash, expectedHash, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string fullPath, string currentHash, string? expectedPath, string? expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedPath) || string.IsNullOrWhiteSpace(expectedHash)) return false;
        try
        {
            if (!string.Equals(fullPath, Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
        return string.Equals(currentHash, expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}

/// <summary>Three-state result of the read-only Spotlight evidence check.</summary>
internal enum LockScreenSpotlightEvidenceState
{
    /// <summary>Nothing proves that Windows renders its own Spotlight image.</summary>
    NoProof,
    /// <summary>Slot O or the asset folders are populated, but the active image is not proven.</summary>
    ReadyWaiting,
    /// <summary>The active or rendered image is proven to be Windows' Spotlight image.</summary>
    Complete
}

/// <summary>Facts collected during one read-only inspection of the Spotlight state.</summary>
/// <param name="Mode">Mode Windows reports.</param>
/// <param name="ActiveHashReadable">True when the active image could be hashed.</param>
/// <param name="ActiveIsApplicationImage">True when the active bytes belong to the application.</param>
/// <param name="ActiveSlotFileName">Slot O file name when the active path itself lives there.</param>
/// <param name="MatchingSlotFileName">Slot O file whose bytes match the active image.</param>
/// <param name="StreamSlotFileName">Slot O file whose bytes match the Windows image stream.</param>
/// <param name="ActiveMatchesCreative">True when the active bytes match a registered creative.</param>
/// <param name="StreamMatchesCreative">True when the rendered stream matches a registered creative.</param>
/// <param name="ActiveIsWindowsDefault">True when the stock Windows lock-screen image is displayed.</param>
/// <param name="SpotlightSlotImageCount">Number of supported images found in slot O.</param>
/// <param name="SpotlightAssetCount">Number of downloaded Spotlight assets.</param>
internal sealed record LockScreenSpotlightFacts(
    LockScreenBackgroundMode Mode,
    bool ActiveHashReadable,
    bool ActiveIsApplicationImage,
    string? ActiveSlotFileName,
    string? MatchingSlotFileName,
    string? StreamSlotFileName,
    bool ActiveMatchesCreative,
    bool StreamMatchesCreative,
    bool ActiveIsWindowsDefault,
    int SpotlightSlotImageCount,
    int SpotlightAssetCount);

/// <summary>Decision the guided repair window shows for a Spotlight check.</summary>
/// <param name="State">Complete, waiting for Windows, or no proof at all.</param>
/// <param name="Verified">True only for <see cref="LockScreenSpotlightEvidenceState.Complete"/>.</param>
/// <param name="Description">Concrete evidence text, including the matched file name.</param>
internal sealed record LockScreenSpotlightDecision(
    LockScreenSpotlightEvidenceState State, bool Verified, string Description);

/// <summary>
/// Decides whether Windows is really showing its Spotlight image. A slot that merely
/// contains files is not proof: probe v5 kept slot O populated across mode switches, so
/// the active image (or the rendered stream) has to match slot O or a registered
/// creative. Application artwork never counts.
/// </summary>
internal static class LockScreenSpotlightEvidence
{
    /// <summary>Classifies the collected facts.</summary>
    /// <param name="facts">Read-only facts from one inspection.</param>
    /// <returns>The state, whether it is complete, and the text shown to the user.</returns>
    internal static LockScreenSpotlightDecision Decide(LockScreenSpotlightFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Mode != LockScreenBackgroundMode.Spotlight)
            return new(LockScreenSpotlightEvidenceState.NoProof, false,
                "mode Windows bukan Spotlight, jadi bukti Spotlight tidak diperiksa");
        if (facts.ActiveIsApplicationImage)
            return new(LockScreenSpotlightEvidenceState.NoProof, false,
                "gambar aktif milik aplikasi, jadi bukan bukti Spotlight");
        if (facts.ActiveMatchesCreative)
            return new(LockScreenSpotlightEvidenceState.Complete, true,
                "creative Spotlight: cocok dengan gambar aktif");
        if (facts.StreamMatchesCreative)
            return new(LockScreenSpotlightEvidenceState.Complete, true,
                "creative Spotlight: cocok dengan gambar yang dirender Windows");
        if (!string.IsNullOrWhiteSpace(facts.MatchingSlotFileName))
            return new(LockScreenSpotlightEvidenceState.Complete, true,
                "slot O: cocok (" + facts.MatchingSlotFileName + ")");
        if (!string.IsNullOrWhiteSpace(facts.ActiveSlotFileName))
            return new(LockScreenSpotlightEvidenceState.Complete, true,
                "slot O: gambar aktif berada di slot O (" + facts.ActiveSlotFileName + ")");
        if (!string.IsNullOrWhiteSpace(facts.StreamSlotFileName))
            return new(LockScreenSpotlightEvidenceState.Complete, true,
                "slot O: stream Windows cocok (" + facts.StreamSlotFileName + ")");
        if (facts.ActiveIsWindowsDefault)
            return new(LockScreenSpotlightEvidenceState.ReadyWaiting, false,
                "gambar bawaan Windows masih tampil dan gambar Spotlight belum terbukti");
        if (facts.SpotlightSlotImageCount > 0)
            return new(LockScreenSpotlightEvidenceState.ReadyWaiting, false,
                "slot O berisi " + facts.SpotlightSlotImageCount +
                " berkas, tetapi gambar aktifnya belum terbukti berasal dari Spotlight");
        if (facts.SpotlightAssetCount > 0)
            return new(LockScreenSpotlightEvidenceState.ReadyWaiting, false,
                "ada " + facts.SpotlightAssetCount +
                " aset Spotlight, tetapi gambar aktifnya belum terbukti berasal dari Spotlight");
        if (!facts.ActiveHashReadable)
            return new(LockScreenSpotlightEvidenceState.NoProof, false,
                "slot O kosong dan isi gambar aktif tidak terbaca");
        return new(LockScreenSpotlightEvidenceState.NoProof, false, "slot O kosong dan tidak ada aset Spotlight");
    }
}

/// <summary>Evidence required before a guided repair category may be marked complete.</summary>
internal static class LockScreenRepairCompletionPolicy
{
    internal static bool IsPictureComplete(LockScreenBackgroundMode mode, LockScreenRepairSource source,
        LockScreenRepairRecoveryState recoveryState, bool managedByPolicy,
        bool policyStatusReadable) =>
        policyStatusReadable &&
        !managedByPolicy &&
        recoveryState == LockScreenRepairRecoveryState.None &&
        mode == LockScreenBackgroundMode.Picture &&
        source == LockScreenRepairSource.User;

    /// <summary>
    /// Slideshow completion requires Windows to render an image from the A-G ring. The
    /// LockApp process is only the consumer and may not exist while the window is open,
    /// so it is never used as completion evidence.
    /// </summary>
    internal static bool IsSlideshowComplete(LockScreenBackgroundMode mode,
        LockScreenRepairRecoveryState recoveryState, bool managedByPolicy,
        bool slideshowRingVerified, bool policyStatusReadable) =>
        policyStatusReadable &&
        !managedByPolicy &&
        recoveryState == LockScreenRepairRecoveryState.None &&
        mode == LockScreenBackgroundMode.Slideshow &&
        slideshowRingVerified;

    /// <summary>
    /// Spotlight completion requires the active image to match Windows' own Spotlight
    /// cache (slot O) or a registered creative. The Content Delivery Manager asset count
    /// is diagnostic only: build 26200 leaves the registry paths empty while Spotlight
    /// still renders from slot O.
    /// </summary>
    internal static bool IsSpotlightComplete(LockScreenBackgroundMode mode, LockScreenRepairSource source,
        LockScreenRepairRecoveryState recoveryState, bool managedByPolicy,
        bool spotlightImageVerified, bool policyStatusReadable) =>
        policyStatusReadable &&
        !managedByPolicy &&
        recoveryState == LockScreenRepairRecoveryState.None &&
        mode == LockScreenBackgroundMode.Spotlight &&
        source != LockScreenRepairSource.Application &&
        spotlightImageVerified;
}

/// <summary>Tracks completion evidence that may be displayed by the guided repair window.</summary>
internal sealed class LockScreenRepairCompletionState
{
    private readonly HashSet<LockScreenBackgroundMode> _completed = [];

    /// <summary>Categories whose completion evidence is currently known to be valid.</summary>
    internal IReadOnlyCollection<LockScreenBackgroundMode> CompletedCategories => _completed;

    /// <summary>Returns whether a category currently has valid completion evidence.</summary>
    internal bool IsDone(LockScreenBackgroundMode category) => _completed.Contains(category);

    /// <summary>Marks a category as complete after its category-specific evidence was verified.</summary>
    internal void MarkDone(LockScreenBackgroundMode category) => _completed.Add(category);

    /// <summary>Removes completion evidence for one category.</summary>
    internal void Remove(LockScreenBackgroundMode category) => _completed.Remove(category);

    /// <summary>Drops every completion claim because the latest status inspection failed.</summary>
    internal void InvalidateAfterInspectionFailure() => _completed.Clear();
}

/// <summary>Classifies failures that the repair window can report without closing the application.</summary>
internal static class LockScreenRepairFailurePolicy
{
    /// <summary>Returns true for recoverable inspection and action failures.</summary>
    /// <param name="exception">Exception raised by a repair inspection or action.</param>
    /// <returns>True when the window should log the failure and show a message.</returns>
    internal static bool IsHandled(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidOperationException or
            InvalidDataException or COMException or TimeoutException or Win32Exception or
            System.Security.SecurityException or ArgumentException or NotSupportedException;
}

/// <summary>Executes potentially slow repair work away from the WPF dispatcher thread.</summary>
internal static class LockScreenRepairActionRunner
{    internal static async Task<T> RunAsync<T>(Func<Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await LockScreenOperationGate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(action).ConfigureAwait(false); }
        finally { LockScreenOperationGate.Release(); }
    }
}
