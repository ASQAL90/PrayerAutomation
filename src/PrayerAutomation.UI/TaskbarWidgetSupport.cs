// Evaluates whether the taskbar widget is supported on the current Windows version.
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
internal readonly record struct TaskbarDiagnosticEvent(string Context, string Key, string Message);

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
            $"reason={reasonToken}");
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
            $"kind={kindToken} success={successToken} reason={reasonToken}");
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
