// Evaluates whether the taskbar widget is supported on the current Windows version.
using System.Globalization;

namespace PrayerAutomation.UI;

/// <summary>Availability of the taskbar widget on the running OS.</summary>
/// <param name="CanEnable">True when the taskbar widget can be enabled.</param>
/// <param name="OsBuild">Build number of the OS.</param>
/// <param name="Message">User-facing explanation of the availability.</param>
internal sealed record TaskbarWidgetAvailability(bool CanEnable, int OsBuild, string Message);

/// <summary>Decision about the taskbar host after Explorer ownership has been validated.</summary>
/// <param name="ShowTaskbarPanel">Whether the taskbar panel may be shown.</param>
/// <param name="Status">User-facing status, or an empty string when no error applies.</param>
internal readonly record struct TaskbarHostAvailabilityDecision(bool ShowTaskbarPanel, string Status);

/// <summary>Tracks taskbar host status transitions so a recovered host clears stale messages.</summary>
internal sealed class TaskbarHostStatusState
{
    private string? _lastStatus;

    /// <summary>Records the latest host decision.</summary>
    /// <param name="decision">Current host availability decision.</param>
    /// <returns>True when the user-facing status changed and must be published.</returns>
    internal bool Update(TaskbarHostAvailabilityDecision decision)
    {
        if (string.Equals(_lastStatus, decision.Status, StringComparison.Ordinal)) return false;
        _lastStatus = decision.Status;
        return true;
    }
}

/// <summary>Technical reason why a taskbar panel was hidden.</summary>
internal enum TaskbarHideReason
{
    /// <summary>The Explorer taskbar host was missing or replaced.</summary>
    HostUnavailable,
    /// <summary>No verified placement could be used safely.</summary>
    PlacementUnavailable,
    /// <summary>The owned popup no longer belonged to the expected host.</summary>
    OwnershipLost,
    /// <summary>The taskbar capture failed before producing a usable placement.</summary>
    CaptureFailed,
    /// <summary>Embedded hosting was unavailable and the configured mode forbids overlay.</summary>
    EmbeddedUnavailable,
    /// <summary>Overlay placement could not be verified safely.</summary>
    OverlayUnavailable,
    /// <summary>The shell layout changed while the host geometry no longer matched the verified placement.</summary>
    LayoutChanged
}

/// <summary>Privacy-safe diagnostic event ready for the application log.</summary>
/// <param name="Context">Log context tag.</param>
/// <param name="Key">Stable key used for rate limiting; it is not written to the log.</param>
/// <param name="Message">Technical message without user data, paths, geometry, or window handles.</param>
internal readonly record struct TaskbarDiagnosticEvent(string Context, string Key, string Message)
{
    /// <summary>True when this visibility transition must be written even inside the rate-limit window.</summary>
    internal bool BypassRateLimit { get; init; }
}

/// <summary>Limits repeated taskbar diagnostics independently by event key.</summary>
internal sealed class TaskbarDiagnosticRateLimiter
{
    private readonly TimeSpan _minimumInterval;
    private readonly Dictionary<string, DateTimeOffset> _lastWritten = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>Initializes a rate limiter.</summary>
    /// <param name="minimumInterval">Minimum interval between writes of the same key.</param>
    internal TaskbarDiagnosticRateLimiter(TimeSpan minimumInterval)
    {
        if (minimumInterval < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(minimumInterval));
        _minimumInterval = minimumInterval;
    }

    /// <summary>Returns whether one diagnostic may be written at the supplied time.</summary>
    /// <param name="key">Stable event key.</param>
    /// <param name="now">Current time.</param>
    /// <returns>True when the event is outside its rate-limit window.</returns>
    internal bool ShouldWrite(string key, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Kunci diagnostik tidak boleh kosong.", nameof(key));
        lock (_gate)
        {
            if (_lastWritten.TryGetValue(key, out DateTimeOffset lastWritten) &&
                now - lastWritten < _minimumInterval) return false;
            _lastWritten[key] = now;
            return true;
        }
    }
}

/// <summary>Builds privacy-safe technical events for taskbar diagnostics.</summary>
internal static class TaskbarDiagnosticEvents
{
    /// <summary>Builds an event describing the accepted Explorer taskbar hosts.</summary>
    /// <param name="mode">Requested taskbar screen mode.</param>
    /// <param name="hosts">Accepted taskbar hosts.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent HostSelection(
        TaskbarScreenMode mode,
        IReadOnlyList<TaskbarHostCandidate> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        string modeToken = mode == TaskbarScreenMode.All ? "all" : "primary";
        string hostSummary = string.Join(",", hosts.Select(DescribeHost));
        return new(
            "taskbar.host-selection",
            $"taskbar.host-selection:{modeToken}:{hostSummary}",
            $"mode={modeToken} count={hosts.Count} hosts=[{hostSummary}]");
    }

    /// <summary>Builds an event describing one completed capture.</summary>
    /// <param name="duration">Elapsed capture duration.</param>
    /// <param name="timedOut">Whether the capture exceeded its deadline.</param>
    /// <param name="decision">Decision applied to the capture result.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Capture(
        TimeSpan duration,
        bool timedOut,
        TaskbarCaptureResultDecision decision)
    {
        long durationMs = (long)Math.Round(
            Math.Max(0, duration.TotalMilliseconds),
            MidpointRounding.AwayFromZero);
        string timeout = timedOut ? "true" : "false";
        string decisionToken = Slug(decision.ToString());
        return new(
            "taskbar.capture",
            $"taskbar.capture:{decisionToken}:{timeout}",
            $"durationMs={durationMs} timeout={timeout} decision={decisionToken}");
    }

    /// <summary>Builds a capture event with per-phase timings while keeping the legacy fields first.</summary>
    /// <param name="duration">Elapsed capture duration.</param>
    /// <param name="timedOut">Whether the capture exceeded its deadline.</param>
    /// <param name="decision">Decision applied to the capture result.</param>
    /// <param name="timings">Per-phase capture and scheduling timings.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Capture(
        TimeSpan duration,
        bool timedOut,
        TaskbarCaptureResultDecision decision,
        TaskbarCaptureTimings timings)
    {
        long durationMs = (long)Math.Round(
            Math.Max(0, duration.TotalMilliseconds),
            MidpointRounding.AwayFromZero);
        string timeout = timedOut ? "true" : "false";
        string decisionToken = Slug(decision.ToString());
        string uiaStatus = Slug(timings.UiaStatus.ToString());
        return new(
            "taskbar.capture",
            $"taskbar.capture:{decisionToken}:{timeout}",
            $"durationMs={durationMs} timeout={timeout} decision={decisionToken} " +
            $"nativeMs={Math.Max(0, timings.NativeMs)} toolbarMs={Math.Max(0, timings.ToolbarMs)} " +
            $"uiaMs={Math.Max(0, timings.UiaMs)} uiaStatus={uiaStatus} " +
            $"pixelGrabMs={Math.Max(0, timings.PixelGrabMs)} detectMs={Math.Max(0, timings.DetectMs)} " +
            $"eventToCaptureMs={Math.Max(0, timings.EventToCaptureMs)} applyDelayMs={Math.Max(0, timings.ApplyDelayMs)}");
    }

    /// <summary>Builds a memory snapshot event with readable megabytes, GC counts, stage, and UTC time.</summary>
    /// <param name="stage">Stable startup or periodic stage token.</param>
    /// <param name="sample">Process and GC counters.</param>
    /// <param name="time">Snapshot time.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent MemorySnapshot(string stage, TaskbarMemorySample sample,
        DateTimeOffset time)
    {
        string stageToken = SafeToken(stage);
        string timeToken = time.ToUniversalTime().ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        return new(
            "memory.snapshot",
            $"memory.snapshot:{stageToken}",
            $"stage={stageToken} workingSetMB={Megabytes(sample.WorkingSetBytes)} " +
            $"privateMB={Megabytes(sample.PrivateBytes)} managedHeapMB={Megabytes(sample.ManagedHeapBytes)} " +
            $"gcHeapMB={Megabytes(sample.GcHeapBytes)} gen0={sample.Gen0} gen1={sample.Gen1} gen2={sample.Gen2} " +
            $"time={timeToken}");
    }

    /// <summary>Builds one aggregated taskbar UI timing event.</summary>
    /// <param name="sample">Aggregated UI timings.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Ui(TaskbarUiTimingSample sample) =>
        new("taskbar.ui",
            "taskbar.ui",
            $"ticks={sample.Ticks} syncMs={sample.SynchronizeMs} contentMs={sample.ContentMs} " +
            $"applyMs={sample.ApplyMs} arrangeMs={sample.ArrangeMs} winEvents={sample.WinEventCallbacks} " +
            $"winEventMs={sample.WinEventMs}");

    private static string Megabytes(long bytes) =>
        (Math.Max(0, bytes) / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>Builds an event describing taskbar menu freeze and release decisions.</summary>
    /// <param name="open">Whether a taskbar menu is open.</param>
    /// <param name="detail">Privacy-safe action tokens.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Menu(bool open, string detail) =>
        new("taskbar.menu",
            $"taskbar.menu:{(open ? "open" : "closed")}:{SafeToken(detail)}",
            $"open={(open ? "true" : "false")} {detail}")
        {
            BypassRateLimit = true
        };

    /// <summary>Builds an event describing one freshness poll result or guard decision.</summary>
    /// <param name="reason">Why the poll asked for a capture, such as buttons-changed or safety.</param>
    /// <param name="buttons">Number of MSAA task buttons seen by the poll.</param>
    /// <param name="sinceMs">Age of the last applied capture in milliseconds.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Freshness(string reason, int buttons, long sinceMs) =>
        new("taskbar.freshness",
            $"taskbar.freshness:{Slug(reason)}",
            $"reason={Slug(reason)} buttons={buttons} sinceMs={sinceMs}");

    /// <summary>Builds an event describing the placement applied for one capture.</summary>
    /// <param name="vertical">Whether the taskbar is vertical.</param>
    /// <param name="compact">Whether the compact panel variant was applied.</param>
    /// <param name="msaaButtons">Number of MSAA task buttons recorded with the capture.</param>
    /// <param name="wrappersDropped">Whether classic shell wrappers were dropped from occupancy.</param>
    /// <param name="slotToken">Slot as x,y,w,h in client pixels, or "none".</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Placement(bool vertical, bool compact, int msaaButtons,
        bool wrappersDropped, string slotToken, string detail = "")
    {
        string suffix = string.IsNullOrWhiteSpace(detail) ? "" : $" {detail}";
        return new("taskbar.placement",
            $"taskbar.placement:{(vertical ? "vertical" : "horizontal")}:{(compact ? "compact" : "normal")}",
            $"vertical={vertical} compact={compact} msaaButtons={msaaButtons} wrappersDropped={wrappersDropped} slot={slotToken}{suffix}")
        {
            BypassRateLimit = true
        };
    }

    /// <summary>Builds an event describing what an unmasked slot probe found under the installed panel.</summary>
    /// <param name="detail">Privacy-safe tokens describing runs, UIA elements, and native children near the slot.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent SlotProbe(string detail) =>
        new("taskbar.slot-probe", "taskbar.slot-probe", detail)
        {
            BypassRateLimit = true
        };

    /// <summary>Builds an event describing why a capture produced no placement.</summary>
    /// <param name="detail">Privacy-safe reason tokens from the capture.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent PlacementMiss(string detail) =>
        new("taskbar.placement-miss", "taskbar.placement-miss", detail)
        {
            BypassRateLimit = true
        };

    /// <summary>Builds an event describing the native visibility action.</summary>
    /// <param name="action">Selected visibility action.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Layout(TaskbarVisibilityRestoreAction action)
    {
        string actionToken = Slug(action.ToString());
        return new(
            "taskbar.layout",
            $"taskbar.layout:{actionToken}",
            $"decision={actionToken}");
    }

    /// <summary>Builds an event describing why the panel was hidden.</summary>
    /// <param name="reason">Technical hide reason.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Hide(TaskbarHideReason reason)
    {
        string reasonToken = Slug(reason.ToString());
        return new(
            "taskbar.hide",
            $"taskbar.hide:{reasonToken}",
            $"reason={reasonToken}")
        {
            BypassRateLimit = true
        };
    }

    /// <summary>Builds an event describing an embedded or overlay attachment attempt.</summary>
    /// <param name="kind">Renderer kind attempted.</param>
    /// <param name="succeeded">Whether the attachment succeeded.</param>
    /// <param name="reason">Stable privacy-safe reason token.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent HostAttach(
        TaskbarRendererKind kind,
        bool succeeded,
        string reason)
    {
        string kindToken = kind == TaskbarRendererKind.Embedded ? "embedded" : "overlay";
        string successToken = succeeded ? "true" : "false";
        string reasonToken = SafeToken(reason);
        return new(
            "taskbar.host-attach",
            $"taskbar.host-attach:{kindToken}:{successToken}:{reasonToken}",
            $"kind={kindToken} success={successToken} reason={reasonToken}")
        {
            BypassRateLimit = true
        };
    }

    /// <summary>Builds an event describing a host recovery or fallback transition.</summary>
    /// <param name="reason">Stable privacy-safe reason token.</param>
    /// <returns>The diagnostic event.</returns>
    internal static TaskbarDiagnosticEvent Recovery(string reason)
    {
        string reasonToken = SafeToken(reason);
        return new(
            "taskbar.recovery",
            $"taskbar.recovery:{reasonToken}",
            $"reason={reasonToken}");
    }

    private static string DescribeHost(TaskbarHostCandidate host)
    {
        TaskbarHostKind kind = TaskbarPanelPolicy.EvaluateHost(host).Kind;
        string kindToken = kind switch
        {
            TaskbarHostKind.Primary => "primary",
            TaskbarHostKind.Secondary => "secondary",
            _ => "unknown"
        };
        return $"kind={kindToken} class={SafeToken(host.ClassName)} owner={SafeToken(OwnerFileName(host.OwnerExecutable))}";
    }

    private static string OwnerFileName(string ownerExecutable)
    {
        string value = ownerExecutable.Trim().Trim('"');
        int separator = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        return separator >= 0 ? value[(separator + 1)..] : value;
    }

    private static string SafeToken(string value)
    {
        string token = new(value.Trim().Select(character =>
            char.IsLetterOrDigit(character) || character is '.' or '_' or '-' ? character : '-').ToArray());
        return token.Length == 0 ? "unknown" : token;
    }

    private static string Slug(string value)
    {
        var characters = new List<char>(value.Length + 4);
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (char.IsUpper(character) && index > 0 && value[index - 1] != '-') characters.Add('-');
            characters.Add(char.ToLowerInvariant(character));
        }
        return new string(characters.ToArray());
    }
}

/// <summary>Checks Windows version requirements for the taskbar widget.</summary>
internal static class TaskbarWidgetSupport
{
    internal const string MissingHostStatus =
        "Widget di taskbar tidak ditampilkan karena taskbar Windows tidak ditemukan. Widget desktop tetap tersedia.";
    internal const string EmbeddedUnavailableStatus =
        "Panel di dalam taskbar tidak tersedia untuk taskbar ini. Widget desktop tetap dapat digunakan.";
    internal const string EmbeddedFallbackStatus =
        "Panel di dalam taskbar tidak tersedia; panel dialihkan ke hamparan sementara.";
    internal const string OverlayUnavailableStatus =
        "Hamparan sementara tidak dapat diverifikasi pada taskbar ini. Widget desktop tetap dapat digunakan.";

    /// <summary>Inspects the current OS to determine taskbar widget availability.</summary>
    /// <returns>The availability result for this machine.</returns>
    public static TaskbarWidgetAvailability Inspect() => Evaluate(Environment.OSVersion.Version);

    /// <summary>Evaluates taskbar widget availability for a specific OS version.</summary>
    /// <param name="version">OS version to evaluate.</param>
    /// <returns>The availability result for the given version.</returns>
    internal static TaskbarWidgetAvailability Evaluate(Version version)
    {
        bool knownWindows = version.Major == 10 && version.Minor == 0;
        bool supported = knownWindows && version.Build >= 19041;
        string os = knownWindows ? version.Build >= 22000 ? "Windows 11" : "Windows 10"
            : version.Major < 10 ? "Windows versi lama" : "Versi Windows belum dikenali";
        string note = supported
            ? "Panel mengikuti ruang kosong taskbar di semua sisi. Saat sempit, panel diringkas; saat penuh, disembunyikan. Klik membuka Detail. Centang lalu Simpan."
            : "Memerlukan Windows 10 build 19041 atau lebih baru. Gunakan widget desktop.";
        return new TaskbarWidgetAvailability(supported, version.Build,
            $"{os}. {note} Tanpa admin; pengaturan Windows tidak diubah.");
    }

    /// <summary>Chooses the fail-closed taskbar action for the current host state.</summary>
    /// <param name="hostAvailable">Whether a validated Explorer taskbar host exists.</param>
    /// <returns>The taskbar availability decision and user-facing status.</returns>
    internal static TaskbarHostAvailabilityDecision EvaluateHostAvailability(bool hostAvailable) =>
        hostAvailable
            ? new TaskbarHostAvailabilityDecision(true, string.Empty)
            : new TaskbarHostAvailabilityDecision(false, MissingHostStatus);
}
