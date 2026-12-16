// Smoke test: taskbar host selection, refresh decisions, and capture coordination
// remain deterministic without depending on a live Windows shell.
using PrayerAutomation.UI;

TaskbarHostCandidate primary = Candidate(101, "Shell_TrayWnd");
TaskbarHostCandidate secondary = Candidate(202, "Shell_SecondaryTrayWnd");

{
    IReadOnlyList<TaskbarHostCandidate> selected = TaskbarPanelPolicy.SelectHosts(
        [primary, secondary], TaskbarScreenMode.Primary);
    Assert(selected.Count == 1 && selected[0].Handle == primary.Handle,
        "Layar utama must select only the primary Explorer taskbar host.");
}

{
    IReadOnlyList<TaskbarHostCandidate> selected = TaskbarPanelPolicy.SelectHosts(
        [primary, secondary], TaskbarScreenMode.All);
    Assert(selected.Count == 2 &&
           selected[0].Handle == primary.Handle &&
           selected[1].Handle == secondary.Handle,
        "Semua layar must select the primary and secondary Explorer taskbar hosts.");
}

{
    TaskbarHostCandidate proxy = Candidate(303, "Shell_TrayWnd", ownerExecutable: @"C:\Tools\StartAllBack\StartAllBack.exe");
    TaskbarHostDecision decision = TaskbarPanelPolicy.EvaluateHost(proxy);
    Assert(!decision.Accepted && decision.Rejection == TaskbarHostRejectionReason.UnsupportedOwner,
        "A proxy taskbar owned by another process must be rejected instead of treated as Explorer.");
    Assert(TaskbarPanelPolicy.SelectHosts([proxy], TaskbarScreenMode.All).Count == 0,
        "A proxy taskbar must never reach the selected-host set.");
}

{
    TaskbarHostDecision missing = TaskbarPanelPolicy.EvaluateHost(
        Candidate(0, "Shell_TrayWnd"));
    TaskbarHostDecision invisible = TaskbarPanelPolicy.EvaluateHost(
        Candidate(404, "Shell_TrayWnd", visible: false));
    Assert(!missing.Accepted && missing.Rejection == TaskbarHostRejectionReason.Missing,
        "A missing taskbar host must be reported as missing.");
    Assert(!invisible.Accepted && invisible.Rejection == TaskbarHostRejectionReason.Invisible,
        "An invisible taskbar host must not receive a panel.");
}

{
    TaskbarRefreshAction retained = TaskbarPanelPolicy.DecideRefresh(new TaskbarRefreshInputs(
        HostAvailable: true,
        PanelVisible: true,
        HasLastVerifiedGeometry: true,
        CurrentPlacementVerified: false,
        PlacementChanged: false));
    Assert(retained == TaskbarRefreshAction.KeepVisible,
        "A temporary placement read failure must retain the last verified panel geometry.");
}

{
    TaskbarRefreshAction restored = TaskbarPanelPolicy.DecideRefresh(new TaskbarRefreshInputs(
        HostAvailable: true,
        PanelVisible: false,
        HasLastVerifiedGeometry: true,
        CurrentPlacementVerified: true,
        PlacementChanged: false));
    TaskbarRefreshAction refreshed = TaskbarPanelPolicy.DecideRefresh(new TaskbarRefreshInputs(
        HostAvailable: true,
        PanelVisible: true,
        HasLastVerifiedGeometry: true,
        CurrentPlacementVerified: true,
        PlacementChanged: true));
    TaskbarRefreshAction hidden = TaskbarPanelPolicy.DecideRefresh(new TaskbarRefreshInputs(
        HostAvailable: false,
        PanelVisible: true,
        HasLastVerifiedGeometry: true,
        CurrentPlacementVerified: true,
        PlacementChanged: false));
    Assert(restored == TaskbarRefreshAction.RestoreHidden,
        "A hidden panel with a verified placement must be restored.");
    Assert(refreshed == TaskbarRefreshAction.RefreshPlacement,
        "A changed verified placement must refresh the panel position.");
    Assert(hidden == TaskbarRefreshAction.HideAfterHostLoss,
        "A confirmed missing host must hide the panel instead of leaving it floating.");
}

{
    TaskbarCaptureRequestDecision debounced = TaskbarPanelPolicy.DecideCaptureRequest(
        quietPeriodElapsed: false, captureInFlight: false);
    TaskbarCaptureRequestDecision started = TaskbarPanelPolicy.DecideCaptureRequest(
        quietPeriodElapsed: true, captureInFlight: false);
    TaskbarCaptureRequestDecision parallel = TaskbarPanelPolicy.DecideCaptureRequest(
        quietPeriodElapsed: true, captureInFlight: true);
    Assert(debounced == TaskbarCaptureRequestDecision.WaitForDebounce,
        "Layout events inside the quiet period must wait before capturing.");
    Assert(started == TaskbarCaptureRequestDecision.Start,
        "A capture must start after the quiet period when no capture is running.");
    Assert(parallel == TaskbarCaptureRequestDecision.AlreadyRunning,
        "A second capture must not start while another capture is in flight.");
}

{
    TaskbarCaptureResultDecision stale = TaskbarPanelPolicy.DecideCaptureResult(
        resultVersion: 7, currentVersion: 8, timedOut: false);
    TaskbarCaptureResultDecision timeout = TaskbarPanelPolicy.DecideCaptureResult(
        resultVersion: 7, currentVersion: 7, timedOut: true);
    TaskbarCaptureResultDecision current = TaskbarPanelPolicy.DecideCaptureResult(
        resultVersion: 7, currentVersion: 7, timedOut: false);
    Assert(stale == TaskbarCaptureResultDecision.DiscardStale,
        "A capture result from an older layout generation must be discarded.");
    Assert(timeout == TaskbarCaptureResultDecision.RetainAfterTimeout,
        "A capture timeout must retain the last verified panel instead of applying a late result.");
    Assert(current == TaskbarCaptureResultDecision.Apply,
        "A current capture result must be applied.");
}

{
    Assert(TaskbarPanelPolicy.NormalizeScreenMode(null) == TaskbarScreenMode.Primary &&
           TaskbarPanelPolicy.NormalizeScreenMode("") == TaskbarScreenMode.Primary &&
           TaskbarPanelPolicy.NormalizeScreenMode("unsupported") == TaskbarScreenMode.Primary,
        "A missing or invalid taskbar screen mode must fall back to the primary screen.");
    Assert(TaskbarPanelPolicy.NormalizeScreenMode("primary") == TaskbarScreenMode.Primary &&
           TaskbarPanelPolicy.NormalizeScreenMode("all") == TaskbarScreenMode.All &&
           TaskbarPanelPolicy.NormalizeScreenMode(" ALL ") == TaskbarScreenMode.All,
        "The persisted primary and all-screen identifiers must map to their matching screen modes.");
}

Console.WriteLine("PASS: taskbar policy selects Explorer hosts by screen mode, rejects proxies, retains verified geometry, discards stale captures, and prevents parallel or timed-out captures.");

static TaskbarHostCandidate Candidate(long handle, string className,
    bool isTopLevel = true, bool visible = true, string ownerExecutable = "explorer.exe",
    bool hasValidBounds = true, bool hasValidMonitor = true, int dpi = 96) =>
    new(new IntPtr(handle), className, isTopLevel, visible, ownerExecutable,
        hasValidBounds, hasValidMonitor, dpi);

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
