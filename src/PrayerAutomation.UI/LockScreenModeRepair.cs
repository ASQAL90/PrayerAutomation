using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace PrayerAutomation.UI;

/// <summary>Result of one guided lock-screen repair step.</summary>
internal sealed record LockScreenRepairOutcome(
    bool Ok,
    string Message,
    LockScreenRepairFailureReason Reason = LockScreenRepairFailureReason.None);

/// <summary>Read-only snapshot used by the guided repair window.</summary>
internal sealed record LockScreenRepairStatus(
    LockScreenBackgroundMode Mode,
    bool FlagsReadable,
    bool ManagedByPolicy,
    string? PolicySource,
    string? CurrentImagePath,
    string? CurrentImageSha256,
    string? CurrentImageError,
    int UserCacheSlots,
    int MachineCacheSlots,
    bool SpotlightSettingsPresent,
    int SpotlightAssetCount,
    int SpotlightStagedCount,
    LockAppProcessStatus LockApp,
    string Summary,
    LockScreenRepairSource PreviousSource = LockScreenRepairSource.Unknown,
    bool RestoreBlocked = false,
    bool SpotlightImageVerified = false,
    bool PolicyStatusReadable = true,
    string? SpotlightEvidence = null,
    bool SlideshowRingVerified = false,
    string? SlideshowEvidence = null,
    string? CurrentImageStreamSha256 = null,
    int SpotlightSlotImageCount = 0);

/// <summary>Positive proof that Windows renders an image the selected mode can use.</summary>
/// <param name="Verified">True only when a slot file or a registered creative matched.</param>
/// <param name="Description">Short text naming the evidence, or why none was found.</param>
/// <param name="Pending">True when Windows simply has not settled yet (waiting, not failed).</param>
internal sealed record LockScreenModeEvidence(bool Verified, string Description, bool Pending = false);

/// <summary>
/// Guided repair for the three Windows lock-screen modes. Every step is mapped to the
/// flow the app already relies on: the WinRT image source, the two mode flags, the
/// per-user derived cache slots, the Content Delivery Manager settings folder, and the
/// LockApp consumer. No step deletes a whole cache tree or changes a mode silently.
/// </summary>
internal sealed class LockScreenModeRepair
{
    internal const string RepairImagePrefix = LockScreenStatePaths.RepairImagePrefix;
    private const string ContentDeliveryManagerPackage = "Microsoft.Windows.ContentDeliveryManager_cw5n1h2txyewy";

    private readonly ILockScreenNativePlatform _native;
    private readonly string _directory;
    private readonly Action<string, string>? _trace;
    private readonly Func<LockScreenSafetyInfo> _safetyProbe;
    private readonly Func<(int Assets, int Staged)>? _spotlightAssetCounter;
    private readonly Func<string> _currentUserCacheRoot;
    private readonly Func<string> _machineCacheRoot;
    private readonly Func<LockAppProcessStatus> _lockAppInspector;
    private readonly Func<string> _contentDeliveryManagerSettings;

    // Auto-refresh runs every few seconds; hashing a multi-megabyte photo each time is
    // wasted I/O, so the last (path, size, mtime) result is reused.
    private readonly object _hashLock = new();
    private string? _hashPath;
    private long _hashLength;
    private DateTime _hashWriteUtc;
    private string? _hashValue;

    // The rendered stream is a second, independent read of what Windows paints. It is
    // only needed when slot O and the registered creative both fail to match, and a
    // WinRT read is expensive, so the result is reused for a few seconds.
    private DateTime _streamHashAtUtc;
    private string? _streamHashValue;

    /// <summary>Initializes the repair service with the real Windows platform by default.</summary>
    /// <param name="directory">Managed state directory used for journals, provenance, and repair copies.</param>
    /// <param name="native">Native platform boundary; the real Windows implementation is used by default.</param>
    /// <param name="trace">Optional diagnostic trace sink.</param>
    /// <param name="safetyProbe">Optional managed-policy safety probe.</param>
    /// <param name="spotlightAssetCounter">Optional Spotlight asset-count provider for isolated verification.</param>
    /// <param name="currentUserCacheRoot">Optional current-user cache-root provider for isolated verification.</param>
    /// <param name="machineCacheRoot">Optional machine cache-root provider for isolated verification.</param>
    /// <param name="lockAppInspector">Optional LockApp inspector for isolated verification.</param>
    /// <param name="contentDeliveryManagerSettings">Optional Content Delivery Manager
    /// <c>Settings</c> folder provider for isolated verification.</param>
    internal LockScreenModeRepair(string? directory = null, ILockScreenNativePlatform? native = null,
        Action<string, string>? trace = null, Func<LockScreenSafetyInfo>? safetyProbe = null,
        Func<(int Assets, int Staged)>? spotlightAssetCounter = null, Func<string>? currentUserCacheRoot = null,
        Func<string>? machineCacheRoot = null, Func<LockAppProcessStatus>? lockAppInspector = null,
        Func<string>? contentDeliveryManagerSettings = null)
    {
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
        _native = native ?? new WindowsLockScreenNativePlatform();
        _trace = trace;
        _safetyProbe = safetyProbe ?? LockScreenSafetyProbe.Inspect;
        _spotlightAssetCounter = spotlightAssetCounter;
        _currentUserCacheRoot = currentUserCacheRoot ?? LockScreenCacheAccess.CurrentUserCacheRoot;
        _machineCacheRoot = machineCacheRoot ?? LockScreenCacheAccess.MachineCacheRoot;
        _lockAppInspector = lockAppInspector ?? LockAppProcessGuard.Inspect;
        _contentDeliveryManagerSettings = contentDeliveryManagerSettings ?? DefaultContentDeliveryManagerSettings;
    }

    /// <summary>Content Delivery Manager <c>Settings</c> folder for the current user.</summary>
    internal static string DefaultContentDeliveryManagerSettings()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        return Path.Combine(local, "Packages", ContentDeliveryManagerPackage, "Settings");
    }

    /// <summary>Reads mode, policy, current image, cache-slot counts, and consumer state without changing anything.</summary>
    internal LockScreenRepairStatus Inspect(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool flagsReadable = true;
        LockScreenBackgroundMode mode = LockScreenBackgroundMode.Unknown;
        try { mode = LockScreenModeLogic.Resolve(_native.ReadModeFlags().SlideshowEnabled, _native.ReadModeFlags().SpotlightEnabled); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or
            COMException or System.Security.SecurityException)
        {
            flagsReadable = false;
        }

        LockScreenSafetyInfo safety;
        try { safety = _safetyProbe(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            safety = new LockScreenSafetyInfo(
                false,
                mode,
                false,
                false,
                false,
                "Status kebijakan Windows tidak dapat dibaca.",
                PolicySource: "status kebijakan tidak dapat dibaca",
                PolicyStatusReadable: false);
        }

        string? currentPath = null, currentHash = null, currentError = null;
        try
        {
            currentPath = _native.GetCurrentLocalImagePath();
            currentHash = ReadCurrentImageHash(currentPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            COMException or System.Security.SecurityException)
        {
            currentError = ex is FileNotFoundException
                ? "Berkas gambar yang dilaporkan Windows tidak ditemukan."
                : "Windows tidak memberi path gambar yang sedang dipakai.";
        }

        LockScreenRestoreSnapshot? snapshot = null;
        bool restoreBlocked = false;
        try
        {
            snapshot = new FileLockScreenRestoreStore(_directory).Load();
            restoreBlocked = snapshot?.RestoreBlockedReason is { Length: > 0 };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }
        LockScreenRepairSource source = ClassifySource(currentPath, currentHash, snapshot);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string settings = _contentDeliveryManagerSettings();
        bool settingsPresent = File.Exists(Path.Combine(settings, "settings.dat"));
        (int assets, int staged) = _spotlightAssetCounter?.Invoke() ?? CountSpotlightAssets(local);
        // Slot scanning, the creative lookup, and the stream read cost I/O, so they run
        // only for the mode being reported; the other category reports why it was not
        // checked.
        LockScreenModeEvidence spotlightEvidence = mode == LockScreenBackgroundMode.Spotlight
            ? InspectSpotlightEvidence(currentPath, currentHash, snapshot, assets)
            : new(false, "tidak diperiksa karena mode Windows bukan Spotlight");
        LockScreenModeEvidence slideshowEvidence = mode == LockScreenBackgroundMode.Slideshow
            ? InspectSlideshowRingEvidence(currentPath, currentHash, snapshot)
            : new(false, "tidak diperiksa karena mode Windows bukan Slideshow");
        bool spotlightImageVerified = spotlightEvidence.Verified;
        // Diagnostic export names the concrete evidence. The stream is only read while
        // Spotlight is the active mode; the rest of the time it would be a wasted WinRT
        // call on every three-second refresh.
        string? streamHash = mode == LockScreenBackgroundMode.Spotlight ? ReadStreamHash() : null;
        int spotlightSlotImages = mode == LockScreenBackgroundMode.Spotlight
            ? CountSlotImages(LockScreenCacheAccess.SpotlightSlotName)
            : 0;

        int userSlots = CountSlotDirectories(_currentUserCacheRoot());
        int machineSlots = CountSlotDirectories(_machineCacheRoot());

        LockAppProcessStatus lockApp = _lockAppInspector();
        string modeText = LockScreenModeNames.Describe(mode);
        string summary =
            "Mode Windows: " + modeText + (flagsReadable ? "." : " (flag mode tidak terbaca).") + "\n" +
            "Kebijakan organisasi: " + (!safety.PolicyStatusReadable
                ? "tidak dapat dipastikan"
                : safety.ManagedByPolicy
                    ? "ya, " + (string.IsNullOrWhiteSpace(safety.PolicySource)
                        ? "sumber tidak bernama"
                        : safety.PolicySource)
                    : "tidak terdeteksi") + "\n" +
            "Gambar yang dipakai Windows: " + (currentPath is null ? "tidak terbaca" : currentPath) +
            " (" + (restoreBlocked ? DescribeSource(source) + ", pemulihan terblokir" : DescribeSource(source)) + ")" +
            (currentHash is null ? "" : "\nSHA-256: " + currentHash) +
            (currentError is null ? "" : "\n" + currentError) + "\n" +
            "Slot cache pengguna: " + userSlots + "; slot cache mesin: " + machineSlots + ".\n" +
            "State Spotlight: " + (settingsPresent ? "settings.dat ada" : "settings.dat tidak ada") +
            ", Assets " + assets + " berkas, StagedAssets " + staged + " berkas.\n" +
            (mode == LockScreenBackgroundMode.Spotlight
                ? "Bukti Spotlight: " + spotlightEvidence.Description + ".\n"
                : "") +
            (mode == LockScreenBackgroundMode.Slideshow
                ? "Bukti Slideshow: " + slideshowEvidence.Description + ".\n"
                : "") +
            "LockApp: " + lockApp.Detail + ".";

        return new LockScreenRepairStatus(mode, flagsReadable, safety.ManagedByPolicy, safety.PolicySource,
            currentPath, currentHash, currentError, userSlots, machineSlots, settingsPresent, assets, staged,
            lockApp, summary, source, restoreBlocked, spotlightImageVerified, safety.PolicyStatusReadable,
            spotlightEvidence.Description, slideshowEvidence.Verified, slideshowEvidence.Description,
            streamHash, spotlightSlotImages);
    }

    /// <summary>
    /// Returns the Indonesian label for who owns the selected lock-screen image.
    /// </summary>
    /// <param name="source">Ownership classification.</param>
    /// <returns>A short label for the repair window.</returns>
    internal static string DescribeSource(LockScreenRepairSource source) => source switch
    {
        LockScreenRepairSource.Application => "milik aplikasi",
        LockScreenRepairSource.User => "milik pengguna",
        _ => "belum dapat dipastikan"
    };

    private LockScreenRepairSource ClassifySource(string? currentPath, string? currentHash,
        LockScreenRestoreSnapshot? snapshot) =>
        LockScreenRepairSourcePolicy.Classify(currentPath, currentHash, _directory, snapshot,
            LoadRepairProvenance());

    private bool MatchesSpotlightCreative(string? currentHash)
    {
        if (string.IsNullOrWhiteSpace(currentHash)) return false;
        try { return _native.MatchesSpotlightCreative(currentHash); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            COMException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads positive proof that Windows displays its Spotlight image. The image has to
    /// match a supported file in <c>LockScreen_O</c>, be that file itself, match a
    /// registered creative, or match the stream Windows renders. A slot that merely
    /// contains files is not proof: on the measured PC slot O kept its image after
    /// Windows left Spotlight.
    /// </summary>
    private LockScreenModeEvidence InspectSpotlightEvidence(string? currentPath, string? currentHash,
        LockScreenRestoreSnapshot? snapshot, int spotlightAssets = 0)
    {
        bool activeReadable = !string.IsNullOrWhiteSpace(currentHash);
        bool application = activeReadable && IsApplicationImage(currentHash!, snapshot);
        string? matchingSlot = activeReadable && !application
            ? MatchSlot(currentPath!, currentHash!, LockScreenCacheAccess.SpotlightSlotName)
            : null;
        bool activeCreative = activeReadable && !application && MatchesSpotlightCreative(currentHash);

        // The stream is the second independent source: Windows can report the blue stock
        // image as the active file while it really renders a Spotlight creative. Read it
        // only when the cheaper checks did not settle the answer.
        string? streamHash = null;
        string? streamSlot = null;
        bool streamCreative = false;
        if (!application && matchingSlot is null && !activeCreative)
        {
            streamHash = ReadStreamHash();
            if (!string.IsNullOrWhiteSpace(streamHash) && !IsApplicationImage(streamHash, snapshot))
            {
                if (!string.Equals(streamHash, currentHash, StringComparison.OrdinalIgnoreCase))
                    streamCreative = MatchesSpotlightCreative(streamHash);
                streamSlot = MatchSlotByHash(streamHash, LockScreenCacheAccess.SpotlightSlotName);
            }
        }

        bool windowsDefault = LockScreenWindowsDefaultImages.IsDefaultImagePath(currentPath) ||
            LockScreenWindowsDefaultImages.MatchesHash(currentHash) ||
            LockScreenWindowsDefaultImages.MatchesHash(streamHash);
        bool activeSlotFile = string.Equals(Path.GetFileName(currentPath), Path.GetFileName(matchingSlot),
            StringComparison.OrdinalIgnoreCase) && matchingSlot is not null;

        LockScreenSpotlightDecision decision = LockScreenSpotlightEvidence.Decide(new LockScreenSpotlightFacts(
            Mode: LockScreenBackgroundMode.Spotlight,
            ActiveHashReadable: activeReadable,
            ActiveIsApplicationImage: application,
            ActiveSlotFileName: activeSlotFile ? Path.GetFileName(matchingSlot) : null,
            MatchingSlotFileName: matchingSlot is null ? null : Path.GetFileName(matchingSlot),
            StreamSlotFileName: streamSlot is null ? null : Path.GetFileName(streamSlot),
            ActiveMatchesCreative: activeCreative,
            StreamMatchesCreative: streamCreative,
            ActiveIsWindowsDefault: windowsDefault,
            SpotlightSlotImageCount: CountSlotImages(LockScreenCacheAccess.SpotlightSlotName),
            SpotlightAssetCount: spotlightAssets));
        return new(decision.Verified, decision.Description,
            decision.State == LockScreenSpotlightEvidenceState.ReadyWaiting);
    }

    /// <summary>
    /// Reads positive proof that Slideshow renders an image from the A-G ring. LockApp is
    /// only the consumer, so its process state is never part of this evidence.
    /// </summary>
    private LockScreenModeEvidence InspectSlideshowRingEvidence(string? currentPath, string? currentHash,
        LockScreenRestoreSnapshot? snapshot)
    {
        if (string.IsNullOrWhiteSpace(currentPath))
            return new(false, "slot A–G: gambar aktif tidak terbaca");
        if (string.IsNullOrWhiteSpace(currentHash))
            return new(false, "slot A–G: isi gambar aktif tidak terbaca");
        if (IsApplicationImage(currentHash, snapshot))
            return new(false, "slot A–G: gambar aktif milik aplikasi");
        foreach (string slot in LockScreenCacheAccess.RingSlotNames)
        {
            string? match = MatchSlot(currentPath, currentHash, slot);
            if (match is not null)
                return new(true, "slot " + slot[^1] + ": cocok (" + Path.GetFileName(match) + ")");
        }
        return new(false, "slot A–G: belum ada gambar yang cocok");
    }

    /// <summary>
    /// Finds the slot file that supplies the displayed bytes, or the active file when it
    /// already lives in the slot under a name the parser does not accept.
    /// </summary>
    private string? MatchSlot(string currentPath, string currentHash, string slotName)
    {
        foreach (Func<string> root in new[] { _currentUserCacheRoot, _machineCacheRoot })
        {
            string? cacheRoot;
            try { cacheRoot = root(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidOperationException or System.Security.SecurityException)
            {
                continue;
            }
            if (string.IsNullOrWhiteSpace(cacheRoot)) continue;
            string? match = LockScreenCacheAccess.MatchSlotImage(cacheRoot, slotName, currentHash);
            if (match is not null) return match;
            if (IsActiveFileInSlot(currentPath, cacheRoot, slotName)) return currentPath;
        }
        return null;
    }

    private static bool IsActiveFileInSlot(string currentPath, string cacheRoot, string slotName)
    {
        try
        {
            string directory = LockScreenCacheAccess.NormalizeCacheRoot(Path.Combine(cacheRoot, slotName));
            string? parent = Path.GetDirectoryName(Path.GetFullPath(currentPath));
            if (parent is null ||
                !string.Equals(Path.TrimEndingDirectorySeparator(parent), directory,
                    StringComparison.OrdinalIgnoreCase))
                return false;
            LockScreenPathSafetyPolicy.RejectReparseChain(currentPath);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
            UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Finds a slot file whose bytes match the given hash, without an active path.</summary>
    /// <param name="hash">SHA-256 of the rendered Windows image.</param>
    /// <param name="slotName">Slot directory name.</param>
    /// <returns>The matching file, or null when no slot file matches.</returns>
    private string? MatchSlotByHash(string hash, string slotName)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        foreach (Func<string> root in new[] { _currentUserCacheRoot, _machineCacheRoot })
        {
            string? cacheRoot;
            try { cacheRoot = root(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidOperationException or System.Security.SecurityException)
            {
                continue;
            }
            if (string.IsNullOrWhiteSpace(cacheRoot)) continue;
            string? match = LockScreenCacheAccess.MatchSlotImage(cacheRoot, slotName, hash);
            if (match is not null) return match;
        }
        return null;
    }

    /// <summary>Counts the supported images Windows keeps in one slot.</summary>
    /// <param name="slotName">Slot directory name.</param>
    /// <returns>Number of supported image files; zero when the slot is missing.</returns>
    private int CountSlotImages(string slotName)
    {
        foreach (Func<string> root in new[] { _currentUserCacheRoot, _machineCacheRoot })
        {
            try
            {
                string cacheRoot = root();
                if (string.IsNullOrWhiteSpace(cacheRoot)) continue;
                string directory = Path.Combine(cacheRoot, slotName);
                if (!Directory.Exists(directory)) continue;
                int count = LockScreenCacheAccess.EnumerateSupportedImages(cacheRoot, directory).Count;
                if (count > 0) return count;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or
                UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }
        return 0;
    }

    /// <summary>Reads the hash of the image stream Windows renders, with a short-lived cache.</summary>
    /// <returns>Uppercase SHA-256, or null when the stream is not available.</returns>
    private string? ReadStreamHash()
    {
        lock (_hashLock)
        {
            if (_streamHashValue is not null && DateTime.UtcNow - _streamHashAtUtc < TimeSpan.FromSeconds(10))
                return _streamHashValue;
        }
        try
        {
            string hash = _native.ReadImageStreamHashAsync(CancellationToken.None).GetAwaiter().GetResult();
            if (hash?.Length != 64) return null;
            lock (_hashLock)
            {
                _streamHashAtUtc = DateTime.UtcNow;
                _streamHashValue = hash;
            }
            return hash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            COMException or NotSupportedException or TimeoutException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool IsApplicationImage(string currentHash, LockScreenRestoreSnapshot? snapshot)
    {
        IEnumerable<string> known;
        try { known = LockScreenBundledAssets.ReadKnownArtworkHashes(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or
            UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
        return LockScreenRepairSourcePolicy.IsApplicationImageHash(currentHash, known, snapshot);
    }

    private LockScreenRepairImageProvenance? LoadRepairProvenance()
    {
        try { return new LockScreenRepairProvenanceStore(_directory).Load(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or
            System.Security.SecurityException)
        {
            return null;
        }
    }

    private string ReadCurrentImageHash(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The reported lock-screen image does not exist.", path);
        long length = info.Length;
        DateTime writeUtc = info.LastWriteTimeUtc;
        lock (_hashLock)
        {
            if (_hashValue is not null && _hashPath is not null &&
                string.Equals(_hashPath, info.FullName, StringComparison.OrdinalIgnoreCase) &&
                _hashLength == length && _hashWriteUtc == writeUtc)
                return _hashValue;
        }

        string hash;
        using (FileStream stream = new(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            hash = Convert.ToHexString(SHA256.HashData(stream));

        lock (_hashLock)
        {
            _hashPath = info.FullName;
            _hashLength = length;
            _hashWriteUtc = writeUtc;
            _hashValue = hash;
        }
        return hash;
    }

    /// <summary>
    /// Switches the Windows lock-screen mode through the same two registry flags the
    /// image transaction uses, then re-reads them before reporting success. Nothing is
    /// claimed unless Windows reports the requested mode.
    /// </summary>
    /// <param name="target">Mode to select.</param>
    /// <returns>The verified outcome.</returns>
    internal LockScreenRepairOutcome SwitchMode(LockScreenBackgroundMode target)
    {
        if (target is not (LockScreenBackgroundMode.Picture or LockScreenBackgroundMode.Slideshow or
            LockScreenBackgroundMode.Spotlight))
            return new(false, "Mode tujuan tidak dikenal.", LockScreenRepairFailureReason.VerificationFailed);

        if (!TryReadRepairSafety(out LockScreenSafetyInfo safety, out string policyError))
            return new(false, policyError, LockScreenRepairFailureReason.VerificationFailed);
        if (safety.ManagedByPolicy)
            return new(false, "Mode layar kunci dikelola organisasi, jadi aplikasi tidak menggantinya. " +
                "Gunakan Pengaturan layar kunci Windows bila tetap perlu diubah.",
                LockScreenRepairFailureReason.ManagedPolicy);

        if (!CanRunRepairAction(out string recoveryMessage, isPictureRecoveryPath: false, safety,
                targetMode: target))
            return new(false, recoveryMessage, LockScreenRepairFailureReason.RecoveryBlocked);

        (int slideshow, int spotlight) = _native.ReadModeFlags();
        LockScreenBackgroundMode current = LockScreenModeLogic.Resolve(slideshow, spotlight);
        if (current == target)
            return new(true, "Windows sudah memakai mode " + LockScreenModeNames.Describe(target) + ".");

        (int targetSlideshow, int targetSpotlight) = target switch
        {
            LockScreenBackgroundMode.Slideshow => (1, 0),
            LockScreenBackgroundMode.Spotlight => (0, 1),
            _ => (0, 0)
        };
        try
        {
            _native.WriteModeFlags(targetSlideshow, targetSpotlight, canWrite: () => true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or COMException)
        {
            _trace?.Invoke("mode-repair-switch", $"target={target} result=write-failed visual=unverified");
            return new(false, "Windows menolak perubahan mode: " + ex.Message +
                " Buka Pengaturan layar kunci Windows sebagai jalan cadangan.",
                LockScreenRepairFailureReason.WindowsRejectedModeSwitch);
        }

        (int verifySlideshow, int verifySpotlight) = _native.ReadModeFlags();
        LockScreenBackgroundMode after = LockScreenModeLogic.Resolve(verifySlideshow, verifySpotlight);
        if (after != target)
        {
            _trace?.Invoke("mode-repair-switch",
                $"target={target} result=unconfirmed actual={after} visual=unverified");
            return new(false, "Windows belum memakai mode " + LockScreenModeNames.Describe(target) + " (masih " +
                LockScreenModeNames.Describe(after) + "). Bila ada kebijakan organisasi atau aplikasi lain, " +
                "buka Pengaturan layar kunci Windows sebagai jalan cadangan.",
                LockScreenRepairFailureReason.WindowsRejectedModeSwitch);
        }

        _trace?.Invoke("mode-repair-switch", $"target={target} result=ok visual=unverified");
        return new(true, "Windows sudah memakai mode " + LockScreenModeNames.Describe(target) +
            ". Gambar, album, dan aset yang ada tidak dihapus.");
    }

    /// <summary>
    /// Re-applies a user-chosen Picture file through the same WinRT setter the normal
    /// transaction uses. A fresh, hash-verified copy is used because Windows keys its
    /// derived cache by source path.
    /// </summary>
    internal async Task<LockScreenRepairOutcome> ReapplyPictureAsync(string sourcePath,
        CancellationToken cancellationToken)
    {
        if (!TryReadRepairSafety(out LockScreenSafetyInfo safety, out string policyError))
            return new(false, policyError, LockScreenRepairFailureReason.VerificationFailed);
        if (safety.ManagedByPolicy)
            return new(false, "Gambar layar kunci dikelola organisasi. Perbaikan ini tidak mengubah kebijakan.",
                LockScreenRepairFailureReason.ManagedPolicy);
        if (!CanRunRepairAction(out string recoveryMessage, isPictureRecoveryPath: true, safety))
            return new(false, recoveryMessage, LockScreenRepairFailureReason.RecoveryBlocked);
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Picture)
            return new(false, "Pilih mode Picture lebih dulu. Gunakan tombol 'Jadikan Picture sekarang' di jendela ini " +
                "atau Pengaturan Windows, lalu periksa lagi.");

        string source = ValidatePictureSource(sourcePath);
        string sourceHash = ComputeSha256(source);
        if (!LockScreenRepairSourcePolicy.IsEligibleUserSource(source, sourceHash, _directory,
                LockScreenBundledAssets.ReadKnownArtworkHashes()))
            return new(false,
                "Gambar ini adalah aset aplikasi atau file yang dikelola aplikasi, jadi aplikasi tidak memakainya sebagai foto pengguna. Pilih foto lain dari luar folder aplikasi.",
                LockScreenRepairFailureReason.VerificationFailed);
        Directory.CreateDirectory(_directory);
        RejectReparsePoint(_directory);
        string target = Path.Combine(_directory,
            RepairImagePrefix + Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant());
        CopyVerify(source, target, sourceHash);
        bool nativeWriteAttempted = false;
        try
        {
            nativeWriteAttempted = true;
            await _native.SetImageAsync(target, () => true, cancellationToken).ConfigureAwait(false);
            if (_native.ReadModeFlags() != (0, 0))
                throw new InvalidOperationException("Mode berubah menjadi bukan Picture saat gambar dipasang.");
            string current = Path.GetFullPath(_native.GetCurrentLocalImagePath());
            if (!string.Equals(current, target, StringComparison.OrdinalIgnoreCase) ||
                ComputeSha256(current) != sourceHash)
                throw new InvalidOperationException("Windows tidak memakai salinan gambar yang baru diverifikasi.");

            try
            {
                new LockScreenRepairProvenanceStore(_directory).Save(
                    new LockScreenRepairImageProvenance(target, sourceHash, LockScreenRepairSource.User));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new(false,
                    "Gambar sudah terpasang, tetapi bukti kepemilikan foto tidak dapat disimpan. Jurnal pemulihan " +
                    "tetap dipertahankan dan hasil belum dinyatakan selesai.",
                    LockScreenRepairFailureReason.VerificationFailed);
            }

            DeleteOtherRepairCopies(target);
            bool journalResolved = ResolveBlockedJournal();
            _trace?.Invoke("mode-repair-picture", "result=ok source=fresh-copy visual=unverified");
            return new(true, "Gambar Picture dipasang ulang dari salinan baru yang hash-nya cocok. " +
                (journalResolved
                    ? "Catatan pemulihan yang sebelumnya terblokir ditutup karena gambar Anda sudah terpasang. "
                    : "") +
                "Kunci layar sekali untuk memeriksa hasilnya.");
        }
        catch
        {
            // The native setter can succeed before a later read fails. Once the write was
            // attempted, Windows may already reference this copy, so deleting it would
            // leave the lock screen pointing at a missing file.
            if (!nativeWriteAttempted) TryDelete(target);
            throw;
        }
    }

    /// <summary>
    /// Moves the Content Delivery Manager settings generation to a hash-verified backup.
    /// Windows holds the file while Spotlight is active, so the caller must switch to
    /// Picture first; the guard is re-checked before every move.
    /// </summary>
    internal LockScreenRepairOutcome ResetSpotlightSettings()
    {
        if (!TryReadRepairSafety(out LockScreenSafetyInfo safety, out string policyError))
            return new(false, policyError, LockScreenRepairFailureReason.VerificationFailed);
        if (safety.ManagedByPolicy)
            return new(false, "Pengaturan layar kunci dikelola organisasi; reset lokal tidak dijalankan.",
                LockScreenRepairFailureReason.ManagedPolicy);
        if (!CanRunStageOnePrep(out string recoveryMessage, safety))
            return new(false, recoveryMessage, LockScreenRepairFailureReason.RecoveryBlocked);
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Picture)
            return new(false, "Pilih Picture lebih dulu. Gunakan tombol 'Jadikan Picture sekarang' di jendela ini " +
                "atau Pengaturan Windows. Windows mengunci state Spotlight selama mode itu aktif, jadi berkasnya " +
                "belum bisa dicadangkan.");

        string settings = _contentDeliveryManagerSettings();
        string settingsDat = Path.Combine(settings, "settings.dat");
        // A profile that never used Spotlight has no local state at all. There is
        // nothing to back up, and stopping here left the user unable to reach stage 2.
        if (!Directory.Exists(settings) || !File.Exists(settingsDat))
        {
            _trace?.Invoke("mode-repair-spotlight-reset", "result=absent path=" + settings);
            return new(true, "Windows belum menyimpan state lokal Spotlight di profil ini, jadi tidak ada yang " +
                "perlu dicadangkan. Lanjut ke Tahap 2: kembalikan mode ke Spotlight.", LockScreenRepairFailureReason.None);
        }
        string backupRoot = Path.Combine(_directory, "ModeRepair");
        Directory.CreateDirectory(backupRoot);
        string backup;
        try
        {
            backup = SpotlightSettingsReset.Reset(settings, backupRoot, () =>
            {
                (int currentSlideshow, int currentSpotlight) = _native.ReadModeFlags();
                return LockScreenModeLogic.Resolve(currentSlideshow, currentSpotlight) == LockScreenBackgroundMode.Picture;
            }, _trace);
        }
        catch (InvalidOperationException ex)
        {
            // The folder path belongs in the message: without it the report cannot tell
            // a missing profile folder from a profile owned by another Windows account.
            return new(false, "Reset tidak dijalankan: " + ex.Message + "\nFolder: " + settings,
                LockScreenRepairFailureReason.VerificationFailed);
        }
        _trace?.Invoke("mode-repair-spotlight-reset", "result=ok visual=unverified");
        return new(true, "State lokal Spotlight dicadangkan ke:\n" + backup +
            "\nKembali ke Spotlight dari jendela ini, lalu tekan Selesaikan reset.");
    }

    /// <summary>
    /// Verifies that Windows reports Spotlight and that the image it displays is the
    /// Spotlight image. The Content Delivery Manager asset count is diagnostic only,
    /// because Windows can render Spotlight from slot O while that folder stays empty.
    /// </summary>
    internal LockScreenRepairOutcome VerifySpotlightRestored()
    {
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        LockScreenBackgroundMode mode = LockScreenModeLogic.Resolve(slideshow, spotlight);
        if (mode != LockScreenBackgroundMode.Spotlight)
            return new(false, "Windows belum melaporkan mode Spotlight. Kembalikan ke Spotlight dari jendela ini, " +
                "lalu periksa lagi.", LockScreenRepairFailureReason.VerificationFailed);

        string currentPath;
        string currentHash;
        try
        {
            currentPath = _native.GetCurrentLocalImagePath();
            currentHash = ReadCurrentImageHash(currentPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            return new(false, "Gambar aktif tidak dapat diperiksa, jadi hasil Spotlight belum dinyatakan selesai.",
                LockScreenRepairFailureReason.VerificationFailed);
        }

        LockScreenRestoreSnapshot? snapshot;
        try { snapshot = new FileLockScreenRestoreStore(_directory).Load(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new(false, "Catatan pemulihan tidak dapat dibaca, jadi hasil Spotlight belum dinyatakan selesai.",
                LockScreenRepairFailureReason.VerificationFailed);
        }
        if (snapshot is not null)
            return new(false, "Ada catatan pemulihan yang belum selesai, jadi hasil Spotlight belum dinyatakan selesai.",
                LockScreenRepairFailureReason.RecoveryBlocked);

        LockScreenRepairSource source = ClassifySource(currentPath, currentHash, snapshot: null);
        if (!TryReadRepairSafety(out LockScreenSafetyInfo safety, out string policyError))
            return new(false, policyError, LockScreenRepairFailureReason.VerificationFailed);
        bool managedByPolicy = safety.ManagedByPolicy;
        if (source == LockScreenRepairSource.Application)
            return new(false, "Gambar yang tampil masih milik aplikasi, jadi belum ada bukti bahwa Spotlight " +
                "dipakai Windows. Kunci layar sekali (Win+L), lalu tekan Periksa status sekarang.",
                LockScreenRepairFailureReason.VerificationFailed);

        (int assets, _) = _spotlightAssetCounter?.Invoke() ?? CountSpotlightAssets(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        LockScreenModeEvidence evidence = InspectSpotlightEvidence(currentPath, currentHash, snapshot: null, assets);
        if (!evidence.Verified)
        {
            string message = evidence.Pending
                ? "Spotlight aktif dan siap. " + evidence.Description + ". Kunci layar sekali (Win+L) " +
                  "agar Windows memakai gambar Spotlight, lalu tekan Periksa status sekarang."
                : "Spotlight aktif, tetapi belum ada bukti gambar Spotlight tampil (" + evidence.Description +
                  "). Sambungkan internet, kunci layar sekali (Win+L), lalu tekan Periksa status sekarang.";
            return new(false, message, LockScreenRepairFailureReason.PendingSpotlightEvidence);
        }
        if (!LockScreenRepairCompletionPolicy.IsSpotlightComplete(mode, source,
                LockScreenRepairRecoveryState.None, managedByPolicy, evidence.Verified,
                safety.PolicyStatusReadable))
            return new(false, "Spotlight aktif, tetapi sumber gambarnya belum memenuhi syarat verifikasi.",
                LockScreenRepairFailureReason.VerificationFailed);
        _trace?.Invoke("mode-repair-spotlight-verify", "result=ok evidence=" + evidence.Description +
            " visual=unverified");
        return new(true, "Spotlight aktif kembali. Bukti: " + evidence.Description +
            ". Sumber gambar: " + DescribeSource(source) + ". Kunci layar sekali untuk memeriksa gambarnya.");
    }

    /// <summary>
    /// Restarts only the LockApp instance that belongs to this interactive console
    /// session, after its path, session, and single-instance identity are verified.
    /// </summary>
    internal LockScreenRepairOutcome ReloadLockApp()
    {
        if (!TryReadRepairSafety(out LockScreenSafetyInfo safety, out string policyError))
            return new(false, policyError, LockScreenRepairFailureReason.VerificationFailed);
        if (safety.ManagedByPolicy)
            return new(false, "Perangkat dikelola organisasi, jadi LockApp tidak boleh dimuat ulang.",
                LockScreenRepairFailureReason.ManagedPolicy);
        if (!CanRunRepairAction(out string recoveryMessage, isPictureRecoveryPath: false, safety))
            return new(false, recoveryMessage, LockScreenRepairFailureReason.RecoveryBlocked);
        (int slideshow, int spotlight) = _native.ReadModeFlags();
        if (LockScreenModeLogic.Resolve(slideshow, spotlight) != LockScreenBackgroundMode.Slideshow)
            return new(false, "Muat ulang LockApp hanya untuk mode Slideshow. Pilih mode itu lebih dulu.");
        // When LockApp is not running there is no stale consumer to stop: Windows starts
        // a fresh one on the next lock. Treat that as the expected outcome and let the
        // completion policy verify the instance once the user returns from Win+L.
        LockAppProcessStatus status = _lockAppInspector();
        if (status.ProcessId is null)
        {
            if (status.ProcessCount == 0)
            {
                _trace?.Invoke("mode-repair-lockapp", "result=not-running visual=unverified");
                return new(true, "LockApp belum berjalan di sesi ini, jadi tidak ada proses lama yang perlu " +
                    "dihentikan. Kunci layar sekali (Win+L) lalu kembali; Windows membukanya baru dan jendela " +
                    "ini memverifikasinya.", LockScreenRepairFailureReason.None);
            }
            return new(false, "LockApp tidak dihentikan: " + status.Detail + ".",
                LockScreenRepairFailureReason.VerificationFailed);
        }
        LockScreenRepairOutcome outcome = LockAppProcessGuard.ReloadVerified(_trace);
        if (outcome.Ok) _trace?.Invoke("mode-repair-lockapp", "result=ok visual=unverified");
        return outcome;
    }

    private static (int Assets, int Staged) CountSpotlightAssets(string local)
    {
        string localState = Path.Combine(local, "Packages", ContentDeliveryManagerPackage, "LocalState");
        return (CountFiles(Path.Combine(localState, "Assets")), CountFiles(Path.Combine(localState, "StagedAssets")));
    }

    private static int CountFiles(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                    .Count(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static int CountSlotDirectories(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return 0;
            return Directory.EnumerateDirectories(root, "LockScreen_*", SearchOption.TopDirectoryOnly)
                .Count(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return 0;
        }
    }

    private static string ValidatePictureSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Pilih berkas gambar dengan path lengkap.");
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("Berkas gambar tidak ditemukan.", full);
        RejectReparsePoint(full);
        string extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
            throw new InvalidDataException("Gunakan berkas JPG, PNG, atau BMP.");
        try
        {
            using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) throw new InvalidDataException("Berkas gambar tidak memiliki frame.");
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FileFormatException)
        {
            throw new InvalidDataException("Berkas gambar tidak bisa dibaca sebagai JPG, PNG, atau BMP.", ex);
        }
        return full;
    }

    private static void CopyVerify(string source, string target, string expectedSha256)
    {
        File.Copy(source, target, overwrite: false);
        if (ComputeSha256(target) != expectedSha256 ||
            ComputeSha256(source) != expectedSha256)
        {
            TryDelete(target);
            throw new InvalidDataException("Salinan gambar berubah saat disiapkan; perbaikan dibatalkan.");
        }
    }

    /// <summary>
    /// Reads the policy gate used by every service-level repair action. An unreadable
    /// policy status is unknown, not unmanaged, so it blocks mutation without claiming
    /// that an organisation policy exists.
    /// </summary>
    private bool TryReadRepairSafety(out LockScreenSafetyInfo safety, out string error)
    {
        try
        {
            safety = _safetyProbe();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.Security.SecurityException or COMException or
            ArgumentException or NotSupportedException)
        {
            safety = new LockScreenSafetyInfo(
                false,
                LockScreenBackgroundMode.Unknown,
                false,
                false,
                false,
                "Status kebijakan Windows tidak dapat dibaca.",
                PolicySource: "status kebijakan tidak dapat dibaca",
                PolicyStatusReadable: false);
            error = "Status kebijakan Windows belum dapat dipastikan, jadi aplikasi tidak mengubah gambar atau mode.";
            return false;
        }

        if (!safety.PolicyStatusReadable)
        {
            error = "Status kebijakan Windows belum dapat dipastikan, jadi aplikasi tidak mengubah gambar atau mode.";
            return false;
        }

        error = "";
        return true;
    }

    /// <summary>
    /// Allows the stage-one Spotlight reset when no image transaction is running and the
    /// lock screen is not managed by policy. A blocked journal is not the journal itself
    /// being touched here, so it may still be backed up and reset; the finish line stays
    /// with <see cref="LockScreenRepairRecoveryState.None"/>.
    /// </summary>
    private bool CanRunStageOnePrep(out string reason, LockScreenSafetyInfo safety)
    {
        try
        {
            LockScreenRestoreSnapshot? snapshot = new FileLockScreenRestoreStore(_directory).Load();
            LockScreenRepairRecoveryState state = LockScreenRepairRecoveryPolicy.Resolve(
                snapshot is not null, snapshot?.RestoreBlockedReason is { Length: > 0 });
            if (LockScreenRepairRecoveryPolicy.AllowsStageOnePrep(state, safety.ManagedByPolicy))
            {
                reason = "";
                return true;
            }

            reason = safety.ManagedByPolicy
                ? "Layar kunci dikelola organisasi, jadi aplikasi tidak mengubah state Spotlight."
                : "Ada transaksi gambar yang belum selesai. Selesaikan atau batalkan dulu, " +
                  "baru state Spotlight bisa dicadangkan.";
            return false;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            reason = "Catatan pemulihan gambar tidak dapat dibaca. Perbaiki atau batalkan catatan itu terlebih dahulu.";
            return false;
        }
    }

    /// <summary>
    /// Allows one mutating repair action only when the journal and managed-policy state
    /// permit it. A blocked journal can be resolved only by the explicit Picture action.
    /// An unreadable journal is treated as active and therefore fail-closed.
    /// </summary>
    private bool CanRunRepairAction(out string reason, bool isPictureRecoveryPath,
        LockScreenSafetyInfo safety, LockScreenBackgroundMode? targetMode = null)
    {
        try
        {
            LockScreenRestoreSnapshot? snapshot = new FileLockScreenRestoreStore(_directory).Load();
            LockScreenRepairRecoveryState state = LockScreenRepairRecoveryPolicy.Resolve(
                snapshot is not null, snapshot?.RestoreBlockedReason is { Length: > 0 });
            bool managed = safety.ManagedByPolicy;
            bool allowed = targetMode is { } mode
                ? LockScreenRepairRecoveryPolicy.AllowsModeSwitch(state, mode, managed)
                : LockScreenRepairRecoveryPolicy.AllowsRepairAction(state, isPictureRecoveryPath, managed);
            if (allowed)
            {
                reason = "";
                return true;
            }

            if (managed)
            {
                reason = "Layar kunci dikelola organisasi, jadi aplikasi tidak mengubah gambar atau mode.";
            }
            else if (state == LockScreenRepairRecoveryState.Blocked)
            {
                reason = "Pemulihan masih terblokir. Pilih Picture dan pasang foto milik Anda terlebih dahulu.";
            }
            else
            {
                reason = "Ada transaksi gambar yang belum selesai. Selesaikan atau batalkan dulu, " +
                    "baru perbaikan lain bisa dijalankan.";
            }
            return false;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            reason = "Catatan pemulihan gambar tidak dapat dibaca. Perbaiki atau batalkan catatan itu terlebih dahulu.";
            return false;
        }
    }

    /// <summary>
    /// Closes a blocked restore journal after the user explicitly installed their own
    /// Picture image. The journal is only removed when it is blocked, so an unfinished
    /// transaction is never dropped silently.
    /// </summary>
    /// <returns><c>true</c> when a blocked journal was closed.</returns>
    private bool ResolveBlockedJournal()
    {
        try
        {
            var store = new FileLockScreenRestoreStore(_directory);
            if (!store.TryDeleteBlocked()) return false;
            _trace?.Invoke("mode-repair-journal-resolved", "reason=user-picture-installed visual=unverified");
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DeleteOtherRepairCopies(string keep)
    {
        try
        {
            foreach (string path in Directory.EnumerateFiles(_directory, RepairImagePrefix + "*",
                         SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(Path.GetFullPath(path), keep, StringComparison.OrdinalIgnoreCase)) continue;
                TryDelete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Path perbaikan tidak boleh berupa link atau reparse point.");
    }
}

/// <summary>
/// Process-identity guard for the LockApp consumer. Restarting it is never the way to
/// edit the cache; it only makes the running consumer re-read Windows state.
/// </summary>
internal static class LockAppProcessGuard
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessTerminate = 0x0001;
    private const uint Synchronize = 0x00100000;
    private const uint WaitTimeout = 258;
    private const uint WaitObject0 = 0;
    private const int UoiName = 2;

    internal static LockAppProcessStatus Inspect()
    {
        try
        {
            uint currentSession = CurrentSession();
            Process[] processes = Process.GetProcessesByName("LockApp");
            try
            {
                var matches = new List<(int Pid, int Session, string? Path)>();
                foreach (Process process in processes)
                {
                    int session;
                    try { session = process.SessionId; }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { continue; }
                    if (session != currentSession) continue;
                    matches.Add((process.Id, session, TryReadPath(process.Id)));
                }
                if (matches.Count == 0)
                    return new LockAppProcessStatus(null, 0,
                        "tidak berjalan di sesi ini; Windows membukanya saat Win+L");
                if (matches.Count > 1)
                    return new LockAppProcessStatus(null, matches.Count,
                        "lebih dari satu proses di sesi ini; tidak dihentikan");
                var only = matches[0];
                string expected = ExpectedLockAppPath();
                if (!string.Equals(only.Path, expected, StringComparison.OrdinalIgnoreCase))
                    return new LockAppProcessStatus(only.Pid, 1,
                        "PID " + only.Pid + " tidak cocok dengan LockApp.exe yang dikenal; tidak dihentikan",
                        IsVerified: false);
                return new LockAppProcessStatus(only.Pid, 1,
                    "PID " + only.Pid + " terverifikasi di sesi ini", IsVerified: true);
            }
            finally
            {
                foreach (Process process in processes) process.Dispose();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return new LockAppProcessStatus(null, 0, "tidak bisa diperiksa: " + ex.Message);
        }
    }

    internal static LockScreenRepairOutcome ReloadVerified(Action<string, string>? trace)
    {
        uint session = CurrentSession();
        if (session == 0 || session != NativeMethods.WTSGetActiveConsoleSessionId())
            return new(false, "Perbaikan ini harus dijalankan dari desktop konsol lokal.");
        if (!DesktopIsDefault())
            return new(false, "Layar sedang terkunci atau desktop bukan desktop Default. Masuk kembali dulu, lalu ulangi.");

        LockAppProcessStatus status = Inspect();
        if (status.ProcessId is null)
            return new(false, status.ProcessCount == 0
                ? "LockApp belum berjalan di sesi ini, jadi tidak ada reload yang dapat diverifikasi. " +
                  "Buka layar kunci sekali, lalu ulangi."
                : "LockApp tidak dihentikan: " + status.Detail + ".",
                LockScreenRepairFailureReason.VerificationFailed);

        int pid = status.ProcessId.Value;
        IntPtr handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation | ProcessTerminate | Synchronize,
            false, (uint)pid);
        if (handle == IntPtr.Zero)
            return new(false, "Proses LockApp tidak bisa dibuka untuk dihentikan (izin ditolak).");
        try
        {
            if (!string.Equals(TryReadPath(handle), ExpectedLockAppPath(), StringComparison.OrdinalIgnoreCase) ||
                NativeMethods.WaitForSingleObject(handle, 0) != WaitTimeout ||
                ProcessSession(pid) != session)
                return new(false, "Identitas proses berubah sebelum dihentikan; tidak ada tindakan.");
            if (!NativeMethods.TerminateProcess(handle, 0))
                return new(false, "Windows menolak menghentikan LockApp (kode " + Marshal.GetLastWin32Error() + ").");
            if (NativeMethods.WaitForSingleObject(handle, 5000) != WaitObject0)
                return new(false, "LockApp belum berhenti dalam 5 detik. Jangan ulangi secara buta.");
            trace?.Invoke("lockapp-reload", "result=ok pid=" + pid + " visual=unverified");
            return new(true, "LockApp PID " + pid + " sudah berhenti. Windows memuatnya lagi saat Win+L.");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static uint CurrentSession()
    {
        return NativeMethods.ProcessIdToSessionId((uint)Environment.ProcessId, out uint session) ? session : 0;
    }

    private static uint ProcessSession(int pid) =>
        NativeMethods.ProcessIdToSessionId((uint)pid, out uint session) ? session : 0;

    private static string ExpectedLockAppPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps",
        "Microsoft.LockApp_cw5n1h2txyewy", "LockApp.exe");

    private static string? TryReadPath(int pid)
    {
        IntPtr handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return null;
        try { return TryReadPath(handle); }
        finally { NativeMethods.CloseHandle(handle); }
    }

    private static string? TryReadPath(IntPtr handle)
    {
        var buffer = new char[32768];
        uint size = (uint)buffer.Length;
        return NativeMethods.QueryFullProcessImageNameW(handle, 0, buffer, ref size)
            ? new string(buffer, 0, (int)size)
            : null;
    }

    private static bool DesktopIsDefault()
    {
        IntPtr desktop = NativeMethods.OpenInputDesktop(0, false, 0x0001);
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var buffer = new char[256];
            if (!NativeMethods.GetUserObjectInformationW(desktop, UoiName, buffer,
                    (uint)(buffer.Length * sizeof(char)), out uint needed)) return false;
            string? name = new string(buffer, 0, (int)(needed / sizeof(char))).TrimEnd('\0');
            return string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { NativeMethods.CloseDesktop(desktop); }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

        [DllImport("kernel32.dll")]
        internal static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll")]
        internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags,
            [Out] char[] buffer, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit,
            uint access);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetUserObjectInformationW(IntPtr obj, int index,
            [Out] char[] info, uint length, out uint needed);
    }
}
