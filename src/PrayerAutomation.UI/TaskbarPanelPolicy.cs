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
        if (timedOut) return TaskbarCaptureResultDecision.RetainAfterTimeout;
        return resultVersion == currentVersion
            ? TaskbarCaptureResultDecision.Apply
            : TaskbarCaptureResultDecision.DiscardStale;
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
