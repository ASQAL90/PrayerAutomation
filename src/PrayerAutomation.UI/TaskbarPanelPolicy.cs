namespace PrayerAutomation.UI;

/// <summary>Selects taskbar hosts by the user's screen preference.</summary>
internal enum TaskbarScreenMode
{
    /// <summary>Use the primary taskbar only.</summary>
    Primary,
    /// <summary>Use every taskbar that Windows exposes.</summary>
    All
}

/// <summary>Identifies the role of a taskbar host window.</summary>
internal enum TaskbarHostKind
{
    /// <summary>The host is not an accepted taskbar.</summary>
    None,
    /// <summary>The primary Windows taskbar.</summary>
    Primary,
    /// <summary>A secondary Windows taskbar.</summary>
    Secondary
}

/// <summary>Explains why a taskbar host candidate was rejected.</summary>
internal enum TaskbarHostRejectionReason
{
    /// <summary>The candidate was accepted.</summary>
    None,
    /// <summary>The candidate did not describe a window.</summary>
    Missing,
    /// <summary>The candidate was not a top-level window.</summary>
    NotTopLevel,
    /// <summary>The candidate was not visible.</summary>
    Invisible,
    /// <summary>The candidate was owned by a process other than Explorer.</summary>
    UnsupportedOwner,
    /// <summary>The candidate used an unknown window class.</summary>
    UnsupportedClass,
    /// <summary>The candidate did not have usable screen geometry or DPI.</summary>
    InvalidGeometry
}

/// <summary>Persisted or previewed way of hosting the taskbar panel.</summary>
internal enum TaskbarHostMode
{
    /// <summary>Try embedded first, then fall back to overlay per taskbar.</summary>
    Auto,
    /// <summary>Require an embedded child window; never fall back to overlay.</summary>
    Embedded,
    /// <summary>Use the existing top-level overlay.</summary>
    Overlay
}

/// <summary>Concrete window hosting mechanism for one taskbar panel.</summary>
internal enum TaskbarRendererKind
{
    /// <summary>A child window owned by the Explorer taskbar host.</summary>
    Embedded,
    /// <summary>An independent top-level overlay positioned above the taskbar.</summary>
    Overlay
}

/// <summary>Classifies one failed embedded attachment attempt.</summary>
internal enum TaskbarAttachFailure
{
    /// <summary>No failure.</summary>
    None,
    /// <summary>Temporary host or capture condition; embedded may retry.</summary>
    Transient,
    /// <summary>The host explicitly refused or cannot host a child window.</summary>
    Rejected
}

/// <summary>Action chosen after an embedded attachment failure.</summary>
internal enum TaskbarHostAttachAction
{
    /// <summary>Keep using the embedded renderer.</summary>
    UseEmbedded,
    /// <summary>Retry embedded on a later capture.</summary>
    RetryEmbedded,
    /// <summary>Use overlay for this taskbar host in the current session.</summary>
    FallbackToOverlay,
    /// <summary>Use overlay because that is the configured mode.</summary>
    UseOverlay,
    /// <summary>Report that embedded mode is unavailable; never fall back.</summary>
    EmbeddedUnsupported
}

/// <summary>Decision about the renderer for one taskbar host after an embedded failure.</summary>
/// <param name="Renderer">Renderer to use or retry.</param>
/// <param name="Action">Policy action for status and retry handling.</param>
internal readonly record struct TaskbarHostAttachDecision(
    TaskbarRendererKind Renderer,
    TaskbarHostAttachAction Action);

/// <summary>Device-independent rectangle used by pure placement checks.</summary>
/// <param name="Left">Left edge.</param>
/// <param name="Top">Top edge.</param>
/// <param name="Right">Right edge.</param>
/// <param name="Bottom">Bottom edge.</param>
internal readonly record struct TaskbarBounds(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Gets the rectangle width.</summary>
    internal double Width => Right - Left;
    /// <summary>Gets the rectangle height.</summary>
    internal double Height => Bottom - Top;
}

/// <summary>Tracks embedded/overlay fallback decisions for one taskbar host handle.</summary>
internal sealed class TaskbarHostModeState
{
    /// <summary>Number of transient embedded failures that pins Auto to overlay.</summary>
    internal const int MaxTransientEmbeddedFailures = 2;
    private readonly TaskbarHostMode _mode;
    private int _transientEmbeddedFailures;
    private bool _embeddedRejected;

    /// <summary>Initializes state for one taskbar host.</summary>
    /// <param name="mode">Configured host mode.</param>
    internal TaskbarHostModeState(TaskbarHostMode mode)
    {
        _mode = mode;
    }

    /// <summary>Gets the configured host mode.</summary>
    internal TaskbarHostMode Mode => _mode;

    /// <summary>Gets the renderer currently preferred for this taskbar host.</summary>
    internal TaskbarRendererKind DesiredRenderer
    {
        get
        {
            if (_mode == TaskbarHostMode.Overlay) return TaskbarRendererKind.Overlay;
            if (_mode == TaskbarHostMode.Embedded) return TaskbarRendererKind.Embedded;
            return _embeddedRejected ? TaskbarRendererKind.Overlay : TaskbarRendererKind.Embedded;
        }
    }

    /// <summary>Records a failed embedded attachment and selects the next action.</summary>
    /// <param name="failure">Failure classification.</param>
    /// <returns>The next renderer decision.</returns>
    internal TaskbarHostAttachDecision RecordEmbeddedFailure(TaskbarAttachFailure failure)
    {
        if (failure == TaskbarAttachFailure.None) throw new ArgumentException("Failure must be classified.", nameof(failure));
        if (_mode == TaskbarHostMode.Overlay)
            return new(TaskbarRendererKind.Overlay, TaskbarHostAttachAction.UseOverlay);
        if (_mode == TaskbarHostMode.Embedded)
            return failure == TaskbarAttachFailure.Transient
                ? new(TaskbarRendererKind.Embedded, TaskbarHostAttachAction.RetryEmbedded)
                : new(TaskbarRendererKind.Embedded, TaskbarHostAttachAction.EmbeddedUnsupported);
        if (failure == TaskbarAttachFailure.Rejected)
        {
            _embeddedRejected = true;
            return new(TaskbarRendererKind.Overlay, TaskbarHostAttachAction.FallbackToOverlay);
        }
        _transientEmbeddedFailures++;
        if (_transientEmbeddedFailures >= MaxTransientEmbeddedFailures)
        {
            _embeddedRejected = true;
            return new(TaskbarRendererKind.Overlay, TaskbarHostAttachAction.FallbackToOverlay);
        }
        return new(TaskbarRendererKind.Embedded, TaskbarHostAttachAction.RetryEmbedded);
    }

    /// <summary>Clears transient embedded failures after a verified success.</summary>
    internal void RecordEmbeddedSuccess()
    {
        if (_mode == TaskbarHostMode.Auto && !_embeddedRejected) _transientEmbeddedFailures = 0;
    }
}

/// <summary>Describes a possible Windows taskbar host without depending on Win32.</summary>
/// <param name="handle">Native window handle.</param>
/// <param name="className">Top-level window class.</param>
/// <param name="isTopLevel">Whether the candidate is a top-level window.</param>
/// <param name="isVisible">Whether the candidate is visible.</param>
/// <param name="ownerExecutable">Executable that owns the candidate.</param>
/// <param name="hasValidBounds">Whether the candidate has usable screen bounds.</param>
/// <param name="hasValidMonitor">Whether the candidate belongs to one monitor.</param>
/// <param name="dpi">DPI reported for the candidate.</param>
internal sealed record TaskbarHostCandidate(
    IntPtr Handle,
    string ClassName,
    bool IsTopLevel,
    bool IsVisible,
    string OwnerExecutable,
    bool HasValidBounds,
    bool HasValidMonitor,
    int Dpi);

/// <summary>Result of validating one taskbar host candidate.</summary>
/// <param name="Accepted">Whether the candidate can host the panel.</param>
/// <param name="Kind">Role of the accepted host.</param>
/// <param name="Rejection">Reason the candidate was rejected.</param>
internal readonly record struct TaskbarHostDecision(
    bool Accepted,
    TaskbarHostKind Kind,
    TaskbarHostRejectionReason Rejection);

/// <summary>Changes needed to reconcile independent taskbar renderer instances.</summary>
/// <param name="Added">Host handles that require a new renderer.</param>
/// <param name="Removed">Host handles whose renderer must be disposed.</param>
/// <param name="Retained">Host handles whose existing renderer remains active.</param>
internal readonly record struct TaskbarHostReconciliation(
    IReadOnlyList<IntPtr> Added,
    IReadOnlyList<IntPtr> Removed,
    IReadOnlyList<IntPtr> Retained);

/// <summary>Owns independent renderer instances for the accepted taskbar hosts.</summary>
/// <typeparam name="TRenderer">Renderer state owned by one taskbar host.</typeparam>
internal sealed class TaskbarPanelHostRegistry<TRenderer> where TRenderer : class
{
    private readonly List<(IntPtr Handle, TRenderer Renderer)> _renderers = [];
    private readonly Func<IntPtr, TRenderer> _create;
    private readonly Action<TRenderer> _dispose;

    /// <summary>Initializes a host registry.</summary>
    /// <param name="create">Creates one renderer for a host handle.</param>
    /// <param name="dispose">Disposes one renderer when its host is removed.</param>
    internal TaskbarPanelHostRegistry(Func<IntPtr, TRenderer> create, Action<TRenderer> dispose)
    {
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(dispose);
        _create = create;
        _dispose = dispose;
    }

    /// <summary>Gets the current renderer instances in host order.</summary>
    internal IReadOnlyList<TRenderer> Renderers => _renderers.Select(item => item.Renderer).ToArray();

    /// <summary>Gets the current host handles in host order.</summary>
    internal IReadOnlyList<IntPtr> Handles => _renderers.Select(item => item.Handle).ToArray();

    /// <summary>Gets the renderer owned by one host handle.</summary>
    /// <param name="handle">Host handle.</param>
    /// <returns>The renderer, or null when the handle is not registered.</returns>
    internal TRenderer? Get(IntPtr handle) => _renderers
        .FirstOrDefault(item => item.Handle == handle).Renderer;

    /// <summary>Reconciles renderer instances with the desired host handles.</summary>
    /// <param name="desiredHandles">Desired host handles in ranked order.</param>
    /// <returns>The additions, removals, and retained hosts.</returns>
    internal TaskbarHostReconciliation Reconcile(IEnumerable<IntPtr> desiredHandles)
    {
        ArgumentNullException.ThrowIfNull(desiredHandles);
        TaskbarHostReconciliation result = TaskbarPanelPolicy.ReconcileHosts(Handles, desiredHandles);
        foreach (IntPtr handle in result.Removed)
        {
            int index = _renderers.FindIndex(item => item.Handle == handle);
            if (index < 0) continue;
            TRenderer renderer = _renderers[index].Renderer;
            _renderers.RemoveAt(index);
            _dispose(renderer);
        }
        foreach (IntPtr handle in result.Added)
        {
            TRenderer renderer = _create(handle) ?? throw new InvalidOperationException("Renderer taskbar tidak dapat dibuat.");
            _renderers.Add((handle, renderer));
        }
        return result;
    }

    /// <summary>Calculates shared content once and applies it to every renderer.</summary>
    /// <typeparam name="TContent">Shared renderer content type.</typeparam>
    /// <param name="createContent">Calculates the shared content once.</param>
    /// <param name="applyContent">Applies shared content to one renderer.</param>
    internal void UpdateAll<TContent>(Func<TContent> createContent, Action<TRenderer, TContent> applyContent)
    {
        ArgumentNullException.ThrowIfNull(createContent);
        ArgumentNullException.ThrowIfNull(applyContent);
        TContent content = createContent();
        foreach ((_, TRenderer renderer) in _renderers) applyContent(renderer, content);
    }

    /// <summary>Disposes every renderer instance.</summary>
    internal void DisposeAll()
    {
        foreach ((_, TRenderer renderer) in _renderers) _dispose(renderer);
        _renderers.Clear();
    }
}

/// <summary>Inputs that describe the current panel and host state.</summary>
/// <param name="HostAvailable">Whether a valid taskbar host is still available.</param>
/// <param name="PanelVisible">Whether the panel is currently visible.</param>
/// <param name="HasLastVerifiedGeometry">Whether a previously verified placement exists.</param>
/// <param name="CurrentPlacementVerified">Whether the current placement read is verified.</param>
/// <param name="PlacementChanged">Whether the verified placement changed.</param>
internal readonly record struct TaskbarRefreshInputs(
    bool HostAvailable,
    bool PanelVisible,
    bool HasLastVerifiedGeometry,
    bool CurrentPlacementVerified,
    bool PlacementChanged);

/// <summary>Action to take after evaluating the current panel state.</summary>
internal enum TaskbarRefreshAction
{
    /// <summary>Keep the last verified panel visible.</summary>
    KeepVisible,
    /// <summary>Restore a hidden panel.</summary>
    RestoreHidden,
    /// <summary>Move or resize the panel to the verified placement.</summary>
    RefreshPlacement,
    /// <summary>Hide and release the panel after confirmed host loss.</summary>
    HideAfterHostLoss,
    /// <summary>Hide a panel that has no safe verified placement.</summary>
    HideUnverifiedPlacement
}

/// <summary>Decision for starting a taskbar capture.</summary>
internal enum TaskbarCaptureRequestDecision
{
    /// <summary>Start the capture.</summary>
    Start,
    /// <summary>Wait for the layout quiet period to end.</summary>
    WaitForDebounce,
    /// <summary>Do not start a parallel capture.</summary>
    AlreadyRunning
}

/// <summary>Decision for applying a completed taskbar capture.</summary>
internal enum TaskbarCaptureResultDecision
{
    /// <summary>Apply the current capture result.</summary>
    Apply,
    /// <summary>Discard a result from an older layout generation.</summary>
    DiscardStale,
    /// <summary>Discard a timed-out result and retain the last verified panel.</summary>
    RetainAfterTimeout
}

/// <summary>Outcome of one coordinated UI Automation probe.</summary>
internal enum TaskbarAutomationProbeStatus
{
    /// <summary>The probe completed before its deadline.</summary>
    Completed,
    /// <summary>The probe exceeded its deadline; its eventual result must be discarded.</summary>
    TimedOut,
    /// <summary>The probe failed before producing a result.</summary>
    Failed
}

/// <summary>Result of one coordinated UI Automation probe.</summary>
/// <typeparam name="T">Value produced by the probe.</typeparam>
/// <param name="Status">Probe outcome.</param>
/// <param name="Value">Produced value when the status is Completed.</param>
internal readonly record struct TaskbarAutomationProbeResult<T>(
    TaskbarAutomationProbeStatus Status,
    T Value);

/// <summary>Serializes UI Automation probes and discards results that arrive after timeout.</summary>
internal sealed class TaskbarAutomationProbeCoordinator
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Runs one probe after any running probe finishes, or reports timeout if the deadline expires first.</summary>
    /// <typeparam name="T">Value produced by the probe.</typeparam>
    /// <param name="probe">Probe operation.</param>
    /// <param name="timeoutSignal">Task that marks the probe deadline.</param>
    /// <returns>The probe outcome.</returns>
    internal async Task<TaskbarAutomationProbeResult<T>> TryRunAsync<T>(
        Func<Task<T>> probe,
        Task timeoutSignal)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(timeoutSignal);
        Task gate = _gate.WaitAsync();
        if (!gate.IsCompleted &&
            await Task.WhenAny(gate, timeoutSignal).ConfigureAwait(false) != gate)
        {
            _ = gate.ContinueWith(completed =>
            {
                _ = completed.Exception;
                _gate.Release();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new(TaskbarAutomationProbeStatus.TimedOut, default!);
        }

        bool releaseGate = true;
        try
        {
            await gate.ConfigureAwait(false);
            if (timeoutSignal.IsCompleted)
                return new(TaskbarAutomationProbeStatus.TimedOut, default!);
            Task<T> probeTask;
            try
            {
                probeTask = probe() ?? throw new InvalidOperationException("Probe UI Automation tidak dapat dimulai.");
            }
            catch
            {
                return new(TaskbarAutomationProbeStatus.Failed, default!);
            }

            Task completed = await Task.WhenAny(probeTask, timeoutSignal).ConfigureAwait(false);
            if (completed == probeTask)
            {
                try
                {
                    T value = await probeTask.ConfigureAwait(false);
                    return new(TaskbarAutomationProbeStatus.Completed, value);
                }
                catch
                {
                    return new(TaskbarAutomationProbeStatus.Failed, default!);
                }
            }

            // The timed-out probe may still be using UI Automation; keep the gate until it ends.
            releaseGate = false;
            _ = probeTask.ContinueWith(completedProbe =>
            {
                _ = completedProbe.Exception;
                _gate.Release();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new(TaskbarAutomationProbeStatus.TimedOut, default!);
        }
        finally
        {
            if (releaseGate) _gate.Release();
        }
    }
}

/// <summary>Coordinates debounced taskbar captures and their layout generations.</summary>
internal sealed class TaskbarCaptureCoordinator
{
    private readonly TimeSpan _quietPeriod;
    private readonly TimeSpan _maximumWait;
    private DateTimeOffset _lastLayoutChanged;
    private DateTimeOffset? _pendingSince;
    private long _generation;
    private bool _captureInFlight;
    private bool _capturePending;

    /// <summary>Initializes a capture coordinator with a one-second maximum wait.</summary>
    /// <param name="quietPeriod">Minimum delay after the latest layout change.</param>
    internal TaskbarCaptureCoordinator(TimeSpan quietPeriod)
        : this(quietPeriod, TimeSpan.FromSeconds(1)) { }

    /// <summary>Initializes a capture coordinator with an upper bound on waiting for a quiet period.</summary>
    /// <param name="quietPeriod">Minimum delay after the latest layout change.</param>
    /// <param name="maximumWait">Maximum delay from the first pending layout change.</param>
    internal TaskbarCaptureCoordinator(TimeSpan quietPeriod, TimeSpan maximumWait)
    {
        if (quietPeriod < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(quietPeriod));
        if (maximumWait < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maximumWait));
        if (maximumWait < quietPeriod) throw new ArgumentOutOfRangeException(nameof(maximumWait));
        _quietPeriod = quietPeriod;
        _maximumWait = maximumWait;
    }

    /// <summary>Records one accepted layout change and requests one future capture.</summary>
    /// <param name="changedAt">Time of the layout change.</param>
    /// <returns>The new layout generation.</returns>
    internal long NotifyLayoutChanged(DateTimeOffset changedAt)
    {
        if (!_capturePending) _pendingSince = changedAt;
        _lastLayoutChanged = changedAt;
        _generation++;
        _capturePending = true;
        return _generation;
    }

    /// <summary>Starts a capture when the quiet period has elapsed or the maximum wait is reached.</summary>
    /// <param name="now">Current time.</param>
    /// <param name="generation">Started capture generation.</param>
    /// <returns>True when a capture may start.</returns>
    internal bool TryStartCapture(DateTimeOffset now, out long generation)
    {
        if (_captureInFlight || !_capturePending)
        {
            generation = _generation;
            return false;
        }
        bool quietElapsed = now - _lastLayoutChanged >= _quietPeriod;
        bool maximumWaitElapsed = _pendingSince is DateTimeOffset pendingSince &&
            now - pendingSince >= _maximumWait;
        if (!quietElapsed && !maximumWaitElapsed)
        {
            generation = _generation;
            return false;
        }
        _captureInFlight = true;
        _capturePending = false;
        _pendingSince = null;
        generation = _generation;
        return true;
    }

    /// <summary>Completes the active capture and decides whether its result may be applied.</summary>
    /// <param name="resultGeneration">Generation used by the capture.</param>
    /// <param name="timedOut">Whether the capture exceeded its deadline.</param>
    /// <returns>The capture result decision.</returns>
    internal TaskbarCaptureResultDecision CompleteCapture(long resultGeneration, bool timedOut)
    {
        _captureInFlight = false;
        if (resultGeneration != _generation)
        {
            _capturePending = true;
            return TaskbarCaptureResultDecision.DiscardStale;
        }
        _capturePending = false;
        _pendingSince = null;
        return timedOut
            ? TaskbarCaptureResultDecision.RetainAfterTimeout
            : TaskbarCaptureResultDecision.Apply;
    }
}

/// <summary>Current facts used to decide whether panel visibility must be restored.</summary>
/// <param name="HostAvailable">Whether the Explorer taskbar host is still valid.</param>
/// <param name="PanelVisible">Whether the owned panel is visible.</param>
/// <param name="PlacementVerified">Whether the current placement is verified.</param>
/// <param name="PlacementChanged">Whether the verified placement changed.</param>
/// <param name="Covered">Whether another visible window covers the panel.</param>
internal readonly record struct TaskbarVisibilityRestoreInputs(
    bool HostAvailable,
    bool PanelVisible,
    bool PlacementVerified,
    bool PlacementChanged,
    bool Covered);

/// <summary>Action needed to restore taskbar panel visibility.</summary>
internal enum TaskbarVisibilityRestoreAction
{
    /// <summary>No native visibility call is needed.</summary>
    None,
    /// <summary>Show the existing owned panel.</summary>
    Show,
    /// <summary>Reposition the existing owned panel.</summary>
    Reposition,
    /// <summary>Show and reposition the existing owned panel.</summary>
    ShowAndReposition,
    /// <summary>Hide the panel because its host or placement is no longer safe.</summary>
    Hide
}

/// <summary>Pure decisions for taskbar host selection, refresh, and capture coordination.</summary>
internal static class TaskbarPanelPolicy
{
    /// <summary>Validates one candidate as an Explorer-owned taskbar host.</summary>
    /// <param name="candidate">Candidate to validate.</param>
    /// <returns>The validation decision.</returns>
    internal static TaskbarHostDecision EvaluateHost(TaskbarHostCandidate candidate)
    {
        if (candidate.Handle == IntPtr.Zero)
            return Reject(TaskbarHostRejectionReason.Missing);
        if (!candidate.IsTopLevel)
            return Reject(TaskbarHostRejectionReason.NotTopLevel);
        if (!IsExplorerExecutable(candidate.OwnerExecutable))
            return Reject(TaskbarHostRejectionReason.UnsupportedOwner);

        TaskbarHostKind kind = candidate.ClassName switch
        {
            "Shell_TrayWnd" => TaskbarHostKind.Primary,
            "Shell_SecondaryTrayWnd" => TaskbarHostKind.Secondary,
            _ => TaskbarHostKind.None
        };
        if (kind == TaskbarHostKind.None)
            return Reject(TaskbarHostRejectionReason.UnsupportedClass);
        if (!candidate.IsVisible)
            return Reject(TaskbarHostRejectionReason.Invisible);
        if (!candidate.HasValidBounds || !candidate.HasValidMonitor || candidate.Dpi <= 0)
            return Reject(TaskbarHostRejectionReason.InvalidGeometry);
        return new TaskbarHostDecision(true, kind, TaskbarHostRejectionReason.None);
    }

    /// <summary>Normalizes a persisted taskbar screen-mode identifier.</summary>
    /// <param name="value">Persisted identifier.</param>
    /// <returns>The all-screen mode for "all"; otherwise the primary-screen mode.</returns>
    internal static TaskbarScreenMode NormalizeScreenMode(string? value) =>
        string.Equals(value?.Trim(), "all", StringComparison.OrdinalIgnoreCase)
            ? TaskbarScreenMode.All
            : TaskbarScreenMode.Primary;

    /// <summary>Normalizes a persisted taskbar host-mode identifier.</summary>
    /// <param name="value">Persisted identifier or legacy value.</param>
    /// <returns>The canonical host mode; unknown and legacy values become Auto.</returns>
    internal static TaskbarHostMode NormalizeHostMode(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "embedded" => TaskbarHostMode.Embedded,
            "overlay" => TaskbarHostMode.Overlay,
            _ => TaskbarHostMode.Auto
        };

    /// <summary>Returns the persisted identifier for a taskbar host mode.</summary>
    /// <param name="mode">Host mode to encode.</param>
    /// <returns>The canonical lowercase identifier.</returns>
    internal static string HostModeToken(TaskbarHostMode mode) => mode switch
    {
        TaskbarHostMode.Embedded => "embedded",
        TaskbarHostMode.Overlay => "overlay",
        _ => "auto"
    };

    /// <summary>Normalizes a host-mode identifier directly to its persisted token.</summary>
    /// <param name="value">Persisted identifier or legacy value.</param>
    /// <returns>The canonical lowercase identifier.</returns>
    internal static string NormalizeHostModeToken(string? value) =>
        HostModeToken(NormalizeHostMode(value));

    /// <summary>Checks that an embedded child window stays visible inside its taskbar host.</summary>
    /// <param name="hostBounds">Taskbar host bounds in screen coordinates.</param>
    /// <param name="childBounds">Embedded child bounds in screen coordinates.</param>
    /// <returns>True when both rectangles are valid and the child fits inside the host.</returns>
    internal static bool IsEmbeddedPlacementValid(TaskbarBounds hostBounds, TaskbarBounds childBounds)
    {
        static bool IsValid(TaskbarBounds bounds) =>
            double.IsFinite(bounds.Left) && double.IsFinite(bounds.Top) &&
            double.IsFinite(bounds.Right) && double.IsFinite(bounds.Bottom) &&
            bounds.Width > 0 && bounds.Height > 0;
        if (!IsValid(hostBounds) || !IsValid(childBounds)) return false;
        const double tolerance = 1.0;
        return childBounds.Left >= hostBounds.Left - tolerance &&
            childBounds.Top >= hostBounds.Top - tolerance &&
            childBounds.Right <= hostBounds.Right + tolerance &&
            childBounds.Bottom <= hostBounds.Bottom + tolerance;
    }

    /// <summary>Inspects discovered top-level windows and selects accepted taskbar hosts.</summary>
    /// <param name="windowHandles">Top-level window handles returned by the operating system.</param>
    /// <param name="inspect">Reads the facts needed to validate one handle.</param>
    /// <param name="mode">Requested screen mode.</param>
    /// <returns>The selected hosts.</returns>
    internal static IReadOnlyList<TaskbarHostCandidate> DiscoverHosts(
        IEnumerable<IntPtr> windowHandles,
        Func<IntPtr, TaskbarHostCandidate> inspect,
        TaskbarScreenMode mode)
    {
        ArgumentNullException.ThrowIfNull(windowHandles);
        ArgumentNullException.ThrowIfNull(inspect);
        return SelectHosts(windowHandles.Select(inspect), mode);
    }

    /// <summary>Selects accepted hosts for the requested screen mode.</summary>
    /// <param name="candidates">Discovered host candidates.</param>
    /// <param name="mode">Requested screen mode.</param>
    /// <returns>The selected hosts.</returns>
    internal static IReadOnlyList<TaskbarHostCandidate> SelectHosts(
        IEnumerable<TaskbarHostCandidate> candidates, TaskbarScreenMode mode)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var accepted = candidates
            .Select(candidate => (Candidate: candidate, Decision: EvaluateHost(candidate)))
            .Where(item => item.Decision.Accepted)
            .ToArray();
        TaskbarHostCandidate? primary = accepted
            .Where(item => item.Decision.Kind == TaskbarHostKind.Primary)
            .Select(item => item.Candidate)
            .FirstOrDefault();
        if (mode == TaskbarScreenMode.Primary)
            return primary is null ? [] : [primary];

        var selected = new List<TaskbarHostCandidate>();
        var handles = new HashSet<IntPtr>();
        if (primary is not null && handles.Add(primary.Handle)) selected.Add(primary);
        foreach (var item in accepted.Where(item => item.Decision.Kind == TaskbarHostKind.Secondary))
        {
            if (handles.Add(item.Candidate.Handle)) selected.Add(item.Candidate);
        }
        return selected;
    }

    /// <summary>Reconciles current renderer instances with the accepted taskbar hosts.</summary>
    /// <param name="currentHandles">Host handles that currently own a renderer.</param>
    /// <param name="desiredHandles">Accepted host handles in their ranked order.</param>
    /// <returns>The independent renderer additions, removals, and retained instances.</returns>
    internal static TaskbarHostReconciliation ReconcileHosts(
        IEnumerable<IntPtr> currentHandles,
        IEnumerable<IntPtr> desiredHandles)
    {
        ArgumentNullException.ThrowIfNull(currentHandles);
        ArgumentNullException.ThrowIfNull(desiredHandles);
        IntPtr[] current = currentHandles.Distinct().ToArray();
        IntPtr[] desired = desiredHandles.Distinct().ToArray();
        var currentSet = current.ToHashSet();
        var desiredSet = desired.ToHashSet();
        IntPtr[] added = desired.Where(handle => !currentSet.Contains(handle)).ToArray();
        IntPtr[] removed = current.Where(handle => !desiredSet.Contains(handle)).ToArray();
        IntPtr[] retained = desired.Where(currentSet.Contains).ToArray();
        return new TaskbarHostReconciliation(added, removed, retained);
    }

    /// <summary>Chooses the safe refresh action for the current panel state.</summary>
    /// <param name="inputs">Current host and panel state.</param>
    /// <returns>The refresh action.</returns>
    internal static TaskbarRefreshAction DecideRefresh(TaskbarRefreshInputs inputs)
    {
        if (!inputs.HostAvailable) return TaskbarRefreshAction.HideAfterHostLoss;
        if (!inputs.HasLastVerifiedGeometry) return TaskbarRefreshAction.HideUnverifiedPlacement;
        if (!inputs.CurrentPlacementVerified) return TaskbarRefreshAction.KeepVisible;
        if (inputs.PlacementChanged) return TaskbarRefreshAction.RefreshPlacement;
        return inputs.PanelVisible
            ? TaskbarRefreshAction.KeepVisible
            : TaskbarRefreshAction.RestoreHidden;
    }

    /// <summary>Chooses whether a capture may start.</summary>
    /// <param name="quietPeriodElapsed">Whether the layout quiet period has elapsed.</param>
    /// <param name="captureInFlight">Whether a capture is already running.</param>
    /// <returns>The capture request decision.</returns>
    internal static TaskbarCaptureRequestDecision DecideCaptureRequest(
        bool quietPeriodElapsed, bool captureInFlight)
    {
        if (captureInFlight) return TaskbarCaptureRequestDecision.AlreadyRunning;
        return quietPeriodElapsed
            ? TaskbarCaptureRequestDecision.Start
            : TaskbarCaptureRequestDecision.WaitForDebounce;
    }

    /// <summary>Chooses whether a completed capture may be applied.</summary>
    /// <param name="resultVersion">Layout generation used by the result.</param>
    /// <param name="currentVersion">Current layout generation.</param>
    /// <param name="timedOut">Whether the capture exceeded its time limit.</param>
    /// <returns>The capture result decision.</returns>
    internal static TaskbarCaptureResultDecision DecideCaptureResult(
        long resultVersion, long currentVersion, bool timedOut)
    {
        if (resultVersion != currentVersion) return TaskbarCaptureResultDecision.DiscardStale;
        return timedOut
            ? TaskbarCaptureResultDecision.RetainAfterTimeout
            : TaskbarCaptureResultDecision.Apply;
    }

    /// <summary>Chooses the native visibility action needed for the current panel state.</summary>
    /// <param name="inputs">Current host, placement, and visibility facts.</param>
    /// <returns>The minimum visibility action.</returns>
    internal static TaskbarVisibilityRestoreAction DecideVisibilityRestore(
        TaskbarVisibilityRestoreInputs inputs)
    {
        if (!inputs.HostAvailable || !inputs.PlacementVerified) return TaskbarVisibilityRestoreAction.Hide;
        if (!inputs.PanelVisible)
            return inputs.PlacementChanged
                ? TaskbarVisibilityRestoreAction.ShowAndReposition
                : TaskbarVisibilityRestoreAction.Show;
        if (inputs.PlacementChanged) return TaskbarVisibilityRestoreAction.Reposition;
        if (inputs.Covered) return TaskbarVisibilityRestoreAction.Reposition;
        return TaskbarVisibilityRestoreAction.None;
    }

    /// <summary>Merges supplemental occupancy only when the probe completed before its deadline.</summary>
    /// <typeparam name="T">Occupied-region item type.</typeparam>
    /// <param name="nativeOccupancy">Occupied regions found through native child windows.</param>
    /// <param name="supplemental">Supplemental UI Automation probe result.</param>
    /// <returns>Native occupancy alone after timeout or failure, otherwise both sources.</returns>
    internal static IReadOnlyList<T> MergeSupplementalOccupancy<T>(
        IReadOnlyList<T> nativeOccupancy,
        TaskbarAutomationProbeResult<IReadOnlyList<T>> supplemental)
    {
        ArgumentNullException.ThrowIfNull(nativeOccupancy);
        if (supplemental.Status != TaskbarAutomationProbeStatus.Completed ||
            supplemental.Value is null) return nativeOccupancy;
        return nativeOccupancy.Concat(supplemental.Value).ToArray();
    }

    private static TaskbarHostDecision Reject(TaskbarHostRejectionReason reason) =>
        new(false, TaskbarHostKind.None, reason);

    private static bool IsExplorerExecutable(string ownerExecutable)
    {
        if (string.IsNullOrWhiteSpace(ownerExecutable)) return false;
        string value = ownerExecutable.Trim().Trim('"');
        int separator = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        string fileName = separator >= 0 ? value[(separator + 1)..] : value;
        return string.Equals(fileName, "explorer.exe", StringComparison.OrdinalIgnoreCase);
    }
}
