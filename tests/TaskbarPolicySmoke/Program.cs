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
    var candidates = new Dictionary<IntPtr, TaskbarHostCandidate>
    {
        [new IntPtr(202)] = secondary,
        [new IntPtr(303)] = Candidate(303, "Shell_TrayWnd",
            ownerExecutable: @"C:\Tools\StartAllBack\StartAllBack.exe"),
        [new IntPtr(404)] = Candidate(404, "Shell_TrayWnd", visible: false),
        [new IntPtr(505)] = Candidate(505, "Shell_SecondaryTrayWnd", isTopLevel: false),
        [new IntPtr(606)] = Candidate(606, "Shell_SecondaryTrayWnd", hasValidBounds: false),
        [new IntPtr(101)] = primary,
    };
    IReadOnlyList<TaskbarHostCandidate> primaryHosts = TaskbarPanelPolicy.DiscoverHosts(
        candidates.Keys, handle => candidates[handle], TaskbarScreenMode.Primary);
    IReadOnlyList<TaskbarHostCandidate> allHosts = TaskbarPanelPolicy.DiscoverHosts(
        candidates.Keys, handle => candidates[handle], TaskbarScreenMode.All);
    Assert(primaryHosts.Count == 1 && primaryHosts[0].Handle == primary.Handle,
        "Discovered Layar utama hosts must contain only the ranked primary Explorer taskbar.");
    Assert(allHosts.Count == 2 &&
           allHosts[0].Handle == primary.Handle &&
           allHosts[1].Handle == secondary.Handle,
        "Discovered Semua layar hosts must rank primary first and exclude proxy or invalid hosts.");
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
    TaskbarHostDecision wrongClass = TaskbarPanelPolicy.EvaluateHost(
        Candidate(505, "OtherTaskbarWindow"));
    TaskbarHostDecision notTopLevel = TaskbarPanelPolicy.EvaluateHost(
        Candidate(606, "Shell_TrayWnd", isTopLevel: false));
    TaskbarHostDecision invalidGeometry = TaskbarPanelPolicy.EvaluateHost(
        Candidate(707, "Shell_TrayWnd", hasValidBounds: false));
    TaskbarHostDecision explorerPath = TaskbarPanelPolicy.EvaluateHost(
        Candidate(808, "Shell_TrayWnd", ownerExecutable: @"C:\Windows\explorer.exe"));
    Assert(!wrongClass.Accepted && wrongClass.Rejection == TaskbarHostRejectionReason.UnsupportedClass,
        "A window outside the two Explorer taskbar classes must be rejected.");
    Assert(!notTopLevel.Accepted && notTopLevel.Rejection == TaskbarHostRejectionReason.NotTopLevel,
        "A taskbar-class window that is not top-level must be rejected.");
    Assert(!invalidGeometry.Accepted && invalidGeometry.Rejection == TaskbarHostRejectionReason.InvalidGeometry,
        "A taskbar window without usable geometry or DPI must be rejected.");
    Assert(explorerPath.Accepted && explorerPath.Kind == TaskbarHostKind.Primary,
        "The full executable path of explorer.exe must resolve to an accepted primary host.");
}

{
    TaskbarHostReconciliation addSecondary = TaskbarPanelPolicy.ReconcileHosts(
        [new IntPtr(101)], [new IntPtr(101), new IntPtr(202)]);
    TaskbarHostReconciliation removeSecondary = TaskbarPanelPolicy.ReconcileHosts(
        [new IntPtr(101), new IntPtr(202)], [new IntPtr(101)]);
    TaskbarHostReconciliation replaceSecondary = TaskbarPanelPolicy.ReconcileHosts(
        [new IntPtr(101), new IntPtr(202)], [new IntPtr(101), new IntPtr(303)]);
    Assert(addSecondary.Added.SequenceEqual([new IntPtr(202)]) &&
           addSecondary.Removed.Count == 0 &&
           addSecondary.Retained.SequenceEqual([new IntPtr(101)]),
        "Switching to Semua layar must retain the primary renderer and add one independent secondary renderer.");
    Assert(removeSecondary.Added.Count == 0 &&
           removeSecondary.Removed.SequenceEqual([new IntPtr(202)]) &&
           removeSecondary.Retained.SequenceEqual([new IntPtr(101)]),
        "Switching to Layar utama must remove only the secondary renderer.");
    Assert(replaceSecondary.Added.SequenceEqual([new IntPtr(303)]) &&
           replaceSecondary.Removed.SequenceEqual([new IntPtr(202)]) &&
           replaceSecondary.Retained.SequenceEqual([new IntPtr(101)]),
        "Replacing one taskbar must leave the primary renderer independent and unchanged.");
}

{
    var created = new List<FakeRenderer>();
    var disposed = new List<FakeRenderer>();
    var registry = new TaskbarPanelHostRegistry<FakeRenderer>(
        handle =>
        {
            var renderer = new FakeRenderer(handle);
            created.Add(renderer);
            return renderer;
        },
        renderer => disposed.Add(renderer));
    TaskbarHostReconciliation initial = registry.Reconcile([new IntPtr(101), new IntPtr(202)]);
    int contentCalculations = 0;
    registry.UpdateAll(
        () => { contentCalculations++; return "jadwal Berikutnya"; },
        (renderer, content) => renderer.Content = content);
    FakeRenderer? retainedPrimary = registry.Get(new IntPtr(101));
    Assert(initial.Added.Count == 2 && created.Count == 2 && contentCalculations == 1 &&
           retainedPrimary is not null &&
           registry.Renderers.All(renderer => renderer.Content == "jadwal Berikutnya"),
        "One schedule calculation must update every independent taskbar renderer.");
    TaskbarHostReconciliation replaced = registry.Reconcile([new IntPtr(101), new IntPtr(303)]);
    Assert(replaced.Added.SequenceEqual([new IntPtr(303)]) &&
           replaced.Removed.SequenceEqual([new IntPtr(202)]) &&
           disposed.Count == 1 && disposed[0].Handle == new IntPtr(202) &&
           ReferenceEquals(registry.Get(new IntPtr(101)), retainedPrimary),
        "Replacing one taskbar must dispose only that host while retaining the other renderer instance.");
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

internal sealed class FakeRenderer(IntPtr handle)
{
    internal IntPtr Handle { get; } = handle;
    internal string Content { get; set; } = "";
}
