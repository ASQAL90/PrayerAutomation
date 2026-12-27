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
    TaskbarRefreshAction alreadyValid = TaskbarPanelPolicy.DecideRefresh(new TaskbarRefreshInputs(
        HostAvailable: true,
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
    Assert(alreadyValid == TaskbarRefreshAction.KeepVisible,
        "A visible panel whose verified placement is unchanged must not repeat native placement calls.");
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
    TaskbarCaptureResultDecision staleTimeout = TaskbarPanelPolicy.DecideCaptureResult(
        resultVersion: 7, currentVersion: 8, timedOut: true);
    TaskbarCaptureResultDecision current = TaskbarPanelPolicy.DecideCaptureResult(
        resultVersion: 7, currentVersion: 7, timedOut: false);
    Assert(stale == TaskbarCaptureResultDecision.DiscardStale,
        "A capture result from an older layout generation must be discarded.");
    Assert(staleTimeout == TaskbarCaptureResultDecision.DiscardStale,
        "A stale capture result must be discarded even when it also exceeded the timeout.");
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

{
    var coordinator = new TaskbarCaptureCoordinator(TimeSpan.FromMilliseconds(100));
    DateTimeOffset start = new(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
    long firstGeneration = coordinator.NotifyLayoutChanged(start);
    Assert(!coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(99), out _),
        "A layout capture must remain debounced until the quiet period has elapsed.");
    Assert(coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(100), out long captureGeneration) &&
           captureGeneration == firstGeneration,
        "A capture must start once after the layout quiet period and carry the current generation.");
    Assert(!coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(150), out _),
        "A repeated tick must not start a second capture while one is in flight.");
    long secondGeneration = coordinator.NotifyLayoutChanged(start + TimeSpan.FromMilliseconds(160));
    Assert(secondGeneration != firstGeneration,
        "Each accepted layout change must advance the capture generation.");
    Assert(coordinator.CompleteCapture(captureGeneration, timedOut: false) ==
           TaskbarCaptureResultDecision.DiscardStale,
        "A capture result from an older layout generation must be discarded.");
    Assert(!coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(200), out _),
        "A stale result must wait for the new quiet period before a fresh capture starts.");
    Assert(coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(260), out long freshGeneration) &&
           freshGeneration == secondGeneration,
        "Exactly one fresh capture must start after the latest layout quiet period.");
}

{
    var coordinator = new TaskbarCaptureCoordinator(TimeSpan.FromMilliseconds(100));
    DateTimeOffset start = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    long generation = coordinator.NotifyLayoutChanged(start);
    Assert(coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(100), out long captureGeneration),
        "A timeout-retention test must start one current capture.");
    Assert(coordinator.CompleteCapture(captureGeneration, timedOut: true) ==
           TaskbarCaptureResultDecision.RetainAfterTimeout,
        "A timed-out capture must retain the last verified panel instead of applying a late result.");
    Assert(!coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(300), out _),
        "A timed-out capture must not start an immediate parallel retry.");
}

{
    var coordinator = new TaskbarCaptureCoordinator(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(1000));
    DateTimeOffset start = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
    long generation = coordinator.NotifyLayoutChanged(start);
    for (int elapsed = 50; elapsed < 1000; elapsed += 50)
        generation = coordinator.NotifyLayoutChanged(start.AddMilliseconds(elapsed));

    Assert(!coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(999), out _),
        "A hot layout stream must keep waiting before either the quiet period or the maximum wait is reached.");
    Assert(coordinator.TryStartCapture(start + TimeSpan.FromMilliseconds(1000), out long captureGeneration) &&
           captureGeneration == generation,
        "A continuous layout stream must not starve capture past the maximum wait.");
}

{
    var coordinator = new TaskbarAutomationProbeCoordinator();
    var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    var neverTimesOut = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<TaskbarAutomationProbeResult<int>> first = coordinator.TryRunAsync(
        () =>
        {
            started.TrySetResult(true);
            return release.Task;
        },
        neverTimesOut.Task);
    await started.Task;
    int secondProbeCalls = 0;
    Task<TaskbarAutomationProbeResult<int>> secondTask = coordinator.TryRunAsync(
        () =>
        {
            secondProbeCalls++;
            return Task.FromResult(2);
        },
        Task.Delay(TimeSpan.FromSeconds(1)));
    Assert(!secondTask.IsCompleted && secondProbeCalls == 0,
        "A second UI Automation probe must wait for the running probe instead of running in parallel.");
    release.TrySetResult(1);
    TaskbarAutomationProbeResult<int> firstResult = await first;
    TaskbarAutomationProbeResult<int> second = await secondTask;
    Assert(firstResult.Status == TaskbarAutomationProbeStatus.Completed && firstResult.Value == 1 &&
           second.Status == TaskbarAutomationProbeStatus.Completed && second.Value == 2 && secondProbeCalls == 1,
        "A queued UI Automation probe must run after the first probe completes and publish its own result.");
}

{
    var coordinator = new TaskbarAutomationProbeCoordinator();
    var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    var neverTimesOut = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<TaskbarAutomationProbeResult<int>> running = coordinator.TryRunAsync(() => release.Task, neverTimesOut.Task);
    int queuedProbeCalls = 0;
    TaskbarAutomationProbeResult<int> queued = await coordinator.TryRunAsync(
        () =>
        {
            queuedProbeCalls++;
            return Task.FromResult(3);
        },
        Task.FromResult(true));
    Assert(queued.Status == TaskbarAutomationProbeStatus.TimedOut && queuedProbeCalls == 0,
        "A queued probe whose deadline expires before it starts must time out without running.");
    release.TrySetResult(1);
    Assert((await running).Status == TaskbarAutomationProbeStatus.Completed,
        "The running probe must still complete after a queued probe times out.");
}

{
    var coordinator = new TaskbarAutomationProbeCoordinator();
    var timeout = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var lateResult = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<TaskbarAutomationProbeResult<int>> timedOutTask = coordinator.TryRunAsync(
        () => lateResult.Task,
        timeout.Task);
    timeout.TrySetResult(true);
    TaskbarAutomationProbeResult<int> timedOut = await timedOutTask;
    Assert(timedOut.Status == TaskbarAutomationProbeStatus.TimedOut,
        "A UI Automation probe that misses its deadline must report a timeout.");
    lateResult.TrySetResult(99);
    TaskbarAutomationProbeResult<int> next = await coordinator.TryRunAsync(
        () => Task.FromResult(2),
        Task.Delay(TimeSpan.FromSeconds(1)));
    Assert(next.Status == TaskbarAutomationProbeStatus.Completed && next.Value == 2,
        "A late UI Automation result must be discarded and must not poison the next probe.");
}

{
    IReadOnlyList<string> nativeAfterTimeout = TaskbarPanelPolicy.MergeSupplementalOccupancy(
        new[] { "native" },
        new TaskbarAutomationProbeResult<IReadOnlyList<string>>(
            TaskbarAutomationProbeStatus.TimedOut, new[] { "late-uia" }));
    IReadOnlyList<string> nativeAndCompleted = TaskbarPanelPolicy.MergeSupplementalOccupancy(
        new[] { "native" },
        new TaskbarAutomationProbeResult<IReadOnlyList<string>>(
            TaskbarAutomationProbeStatus.Completed, new[] { "uia" }));
    Assert(nativeAfterTimeout.SequenceEqual(new[] { "native" }),
        "A UI Automation timeout must retain native occupancy and discard the late supplemental result.");
    Assert(nativeAndCompleted.SequenceEqual(new[] { "native", "uia" }),
        "A completed UI Automation probe must supplement native occupancy.");
}

{
    Assert(TaskbarPanelPolicy.IsCompositionHostClass("WorkerW"),
        "The Windows 11 secondary taskbar WorkerW composition host must not count as occupied space.");
    Assert(TaskbarPanelPolicy.IsCompositionHostClass("Windows.UI.Composition.DesktopWindowContentBridge") &&
           TaskbarPanelPolicy.IsCompositionHostClass("Windows.UI.Input.InputSite.WindowClass") &&
           TaskbarPanelPolicy.IsCompositionHostClass("Windows.UI.Core.CoreWindow"),
        "XAML composition host classes must remain excluded from native occupancy.");
    Assert(!TaskbarPanelPolicy.IsCompositionHostClass("TrayNotifyWnd") &&
           !TaskbarPanelPolicy.IsCompositionHostClass("ReBarWindow32") &&
           !TaskbarPanelPolicy.IsCompositionHostClass("MSTaskSwWClass") &&
           !TaskbarPanelPolicy.IsCompositionHostClass("HwndWrapper[AyoJamaah]"),
        "Native taskbar controls and app panel windows must continue to occupy space.");
}

{
    TaskbarVisibilityRestoreAction repeated = TaskbarPanelPolicy.DecideVisibilityRestore(
        new TaskbarVisibilityRestoreInputs(
            HostAvailable: true,
            PanelVisible: true,
            PlacementVerified: true,
            PlacementChanged: false,
            Covered: false));
    TaskbarVisibilityRestoreAction covered = TaskbarPanelPolicy.DecideVisibilityRestore(
        new TaskbarVisibilityRestoreInputs(
            HostAvailable: true,
            PanelVisible: true,
            PlacementVerified: true,
            PlacementChanged: false,
            Covered: true));
    TaskbarVisibilityRestoreAction hidden = TaskbarPanelPolicy.DecideVisibilityRestore(
        new TaskbarVisibilityRestoreInputs(
            HostAvailable: true,
            PanelVisible: false,
            PlacementVerified: true,
            PlacementChanged: false,
            Covered: true));
    TaskbarVisibilityRestoreAction hiddenMoved = TaskbarPanelPolicy.DecideVisibilityRestore(
        new TaskbarVisibilityRestoreInputs(
            HostAvailable: true,
            PanelVisible: false,
            PlacementVerified: true,
            PlacementChanged: true,
            Covered: false));
    Assert(repeated == TaskbarVisibilityRestoreAction.None,
        "Restoring an already visible and valid panel must not repeat ShowWindow or SetWindowPos.");
    Assert(covered == TaskbarVisibilityRestoreAction.Reposition,
        "A covered but otherwise valid panel must be repositioned once to restore visibility.");
    Assert(hidden == TaskbarVisibilityRestoreAction.Show,
        "A hidden panel must be shown even when another window also covers its verified placement.");
    Assert(hiddenMoved == TaskbarVisibilityRestoreAction.ShowAndReposition,
        "A hidden panel whose verified placement changed must be shown and moved to the new slot.");
}

{
    var disposed = new List<FakeRenderer>();
    var registry = new TaskbarPanelHostRegistry<FakeRenderer>(
        handle => new FakeRenderer(handle),
        renderer => disposed.Add(renderer));
    registry.Reconcile([new IntPtr(101)]);
    TaskbarHostReconciliation removal = registry.Reconcile([]);
    Assert(removal.Removed.SequenceEqual([new IntPtr(101)]) &&
           disposed.Count == 1 &&
           disposed[0].Handle == new IntPtr(101) &&
           registry.Renderers.Count == 0,
        "When no valid Explorer taskbar host remains, the taskbar panel must be released instead of left at stale coordinates.");
}

{
    TaskbarHostAvailabilityDecision missingHost = TaskbarWidgetSupport.EvaluateHostAvailability(false);
    TaskbarHostAvailabilityDecision availableHost = TaskbarWidgetSupport.EvaluateHostAvailability(true);
    Assert(!missingHost.ShowTaskbarPanel &&
           missingHost.Status ==
           "Widget di taskbar tidak ditampilkan karena taskbar Windows tidak ditemukan. Widget desktop tetap tersedia.",
        "A missing taskbar must fail closed while preserving the desktop widget and explaining the fallback to the user.");
    Assert(!missingHost.Status.Contains("explorer.exe", StringComparison.OrdinalIgnoreCase),
        "Primary taskbar status text must not expose Explorer process details.");
    Assert(availableHost.ShowTaskbarPanel && availableHost.Status.Length == 0,
        "An accepted Explorer taskbar host must allow the panel without an error status.");

    var statusState = new TaskbarHostStatusState();
    Assert(statusState.Update(missingHost),
        "Losing the taskbar host must publish the missing-host status once.");
    Assert(!statusState.Update(missingHost),
        "Repeated missing-host discovery must not publish the same status again.");
    Assert(statusState.Update(availableHost),
        "Recovering the taskbar host must publish a status transition that clears the missing-host message.");
    Assert(!statusState.Update(availableHost),
        "A recovered taskbar host must not publish repeated empty-status transitions.");
}

{
    var limiter = new TaskbarDiagnosticRateLimiter(TimeSpan.FromSeconds(30));
    DateTimeOffset start = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
    Assert(limiter.ShouldWrite("capture:normal", start),
        "The first matching diagnostic must be written.");
    Assert(!limiter.ShouldWrite("capture:normal", start + TimeSpan.FromSeconds(29)),
        "A repeated diagnostic must be suppressed during the rate-limit window.");
    Assert(limiter.ShouldWrite("capture:normal", start + TimeSpan.FromSeconds(30)),
        "A repeated diagnostic must be allowed after the rate-limit window.");
    Assert(limiter.ShouldWrite("hide:host-unavailable", start),
        "A different diagnostic reason must not be blocked by another reason's rate limit.");
}

{
    TaskbarHostCandidate technicalHost = Candidate(987654321, "Shell_TrayWnd",
        ownerExecutable: @"C:\Program Files\WindowsApps\explorer.exe");
    TaskbarDiagnosticEvent hostEvent = TaskbarDiagnosticEvents.HostSelection(
        TaskbarScreenMode.All, [technicalHost]);
    TaskbarDiagnosticEvent captureEvent = TaskbarDiagnosticEvents.Capture(
        TimeSpan.FromMilliseconds(125), timedOut: true,
        TaskbarCaptureResultDecision.RetainAfterTimeout);
    TaskbarDiagnosticEvent layoutEvent = TaskbarDiagnosticEvents.Layout(
        TaskbarVisibilityRestoreAction.ShowAndReposition);
    TaskbarDiagnosticEvent hideEvent = TaskbarDiagnosticEvents.Hide(
        TaskbarHideReason.HostUnavailable);
    Assert(hostEvent.Message ==
           "mode=all count=1 hosts=[kind=primary class=Shell_TrayWnd owner=explorer.exe]",
        "Host-selection logs must keep technical Explorer names without exposing executable paths or window handles.");
    Assert(captureEvent.Message == "durationMs=125 timeout=true decision=retain-after-timeout",
        "Capture logs must record duration, timeout state, and the applied decision.");
    Assert(layoutEvent.Message == "decision=show-and-reposition",
        "Layout logs must record the minimum native visibility action.");
    Assert(hideEvent.Message == "reason=host-unavailable",
        "Hide logs must record a stable technical reason.");
}

{
    Assert(TaskbarPanelPolicy.NormalizeHostMode(null) == TaskbarHostMode.Auto &&
           TaskbarPanelPolicy.NormalizeHostMode("unknown") == TaskbarHostMode.Auto &&
           TaskbarPanelPolicy.NormalizeHostMode("popup") == TaskbarHostMode.Auto &&
           TaskbarPanelPolicy.NormalizeHostMode("native") == TaskbarHostMode.Auto,
        "Legacy and unknown taskbar host modes must normalize to Auto.");
    Assert(TaskbarPanelPolicy.NormalizeHostMode(" Embedded ") == TaskbarHostMode.Embedded &&
           TaskbarPanelPolicy.NormalizeHostMode("OVERLAY") == TaskbarHostMode.Overlay,
        "Embedded and Overlay must normalize case-insensitively.");
    Assert(TaskbarPanelPolicy.HostModeToken(TaskbarHostMode.Auto) == "auto" &&
           TaskbarPanelPolicy.HostModeToken(TaskbarHostMode.Embedded) == "embedded" &&
           TaskbarPanelPolicy.HostModeToken(TaskbarHostMode.Overlay) == "overlay" &&
           TaskbarPanelPolicy.NormalizeHostModeToken("popup") == "auto",
        "Host mode tokens must stay canonical lowercase identifiers.");
}

{
    var overlay = new TaskbarHostModeState(TaskbarHostMode.Overlay);
    Assert(overlay.DesiredRenderer == TaskbarRendererKind.Overlay &&
           overlay.RecordEmbeddedFailure(TaskbarAttachFailure.Rejected).Action == TaskbarHostAttachAction.UseOverlay,
        "Overlay mode must always choose overlay without falling back to embedded.");

    var embedded = new TaskbarHostModeState(TaskbarHostMode.Embedded);
    TaskbarHostAttachDecision embeddedFailure = embedded.RecordEmbeddedFailure(TaskbarAttachFailure.Rejected);
    Assert(embedded.DesiredRenderer == TaskbarRendererKind.Embedded &&
           embeddedFailure.Renderer == TaskbarRendererKind.Embedded &&
           embeddedFailure.Action == TaskbarHostAttachAction.EmbeddedUnsupported,
        "Embedded mode must never fall back to overlay when embedded attachment is rejected.");
    TaskbarHostAttachDecision embeddedTransient = embedded.RecordEmbeddedFailure(TaskbarAttachFailure.Transient);
    Assert(embeddedTransient.Renderer == TaskbarRendererKind.Embedded &&
           embeddedTransient.Action == TaskbarHostAttachAction.RetryEmbedded &&
           embedded.DesiredRenderer == TaskbarRendererKind.Embedded,
        "Embedded mode must retry a transient host failure instead of declaring embedded unavailable.");

    var auto = new TaskbarHostModeState(TaskbarHostMode.Auto);
    Assert(auto.DesiredRenderer == TaskbarRendererKind.Embedded,
        "Auto mode must try embedded first for each taskbar host.");
    TaskbarHostAttachDecision transient = auto.RecordEmbeddedFailure(TaskbarAttachFailure.Transient);
    Assert(transient.Renderer == TaskbarRendererKind.Embedded &&
           transient.Action == TaskbarHostAttachAction.RetryEmbedded &&
           auto.DesiredRenderer == TaskbarRendererKind.Embedded,
        "A single transient embedded failure must retry embedded instead of pinning overlay.");
    TaskbarHostAttachDecision repeated = auto.RecordEmbeddedFailure(TaskbarAttachFailure.Transient);
    Assert(repeated.Renderer == TaskbarRendererKind.Overlay &&
           repeated.Action == TaskbarHostAttachAction.FallbackToOverlay &&
           auto.DesiredRenderer == TaskbarRendererKind.Overlay,
        "Repeated transient embedded failures must pin this taskbar host to overlay.");
    var reset = new TaskbarHostModeState(TaskbarHostMode.Auto);
    Assert(reset.DesiredRenderer == TaskbarRendererKind.Embedded,
        "A new host handle must start fresh with embedded instead of persisting an old fallback.");

    var rejected = new TaskbarHostModeState(TaskbarHostMode.Auto);
    TaskbarHostAttachDecision rejectedDecision = rejected.RecordEmbeddedFailure(TaskbarAttachFailure.Rejected);
    Assert(rejectedDecision.Renderer == TaskbarRendererKind.Overlay &&
           rejectedDecision.Action == TaskbarHostAttachAction.FallbackToOverlay,
        "A rejected embedded attachment must immediately fall back to overlay in Auto mode.");
    rejected.RecordEmbeddedFailure(TaskbarAttachFailure.Rejected);
    Assert(rejected.DesiredRenderer == TaskbarRendererKind.Overlay,
        "Auto fallback must stay per host until the host handle changes.");

    var acrylicAuto = new TaskbarHostModeState(TaskbarHostMode.Auto);
    acrylicAuto.SetAcrylicOverlayPreference(true);
    Assert(acrylicAuto.DesiredRenderer == TaskbarRendererKind.Overlay,
        "Auto mode must use the top-level overlay when Acrylic is active so blur can render on the taskbar panel.");
    acrylicAuto.SetAcrylicOverlayPreference(false);
    Assert(acrylicAuto.DesiredRenderer == TaskbarRendererKind.Embedded,
        "Turning Acrylic off in Auto mode must return to the embedded surface when the host allows it.");

    var acrylicEmbedded = new TaskbarHostModeState(TaskbarHostMode.Embedded);
    acrylicEmbedded.SetAcrylicOverlayPreference(true);
    Assert(acrylicEmbedded.DesiredRenderer == TaskbarRendererKind.Embedded,
        "Explicit Inside taskbar mode must stay embedded even when Acrylic requests a top-level overlay.");

    var acrylicOverlay = new TaskbarHostModeState(TaskbarHostMode.Overlay);
    acrylicOverlay.SetAcrylicOverlayPreference(false);
    Assert(acrylicOverlay.DesiredRenderer == TaskbarRendererKind.Overlay,
        "Explicit overlay mode must stay overlay regardless of the effect preference.");
}

{
    var host = new TaskbarBounds(0, 1040, 1920, 1080);
    Assert(TaskbarPanelPolicy.IsEmbeddedPlacementValid(host, new TaskbarBounds(1700, 1044, 1800, 1076)),
        "A positive panel rectangle inside the taskbar host must be valid.");
    Assert(!TaskbarPanelPolicy.IsEmbeddedPlacementValid(host, new TaskbarBounds(1900, 1044, 2000, 1076)),
        "A panel extending outside the host must be rejected.");
    Assert(!TaskbarPanelPolicy.IsEmbeddedPlacementValid(host, new TaskbarBounds(1700, 1044, 1700, 1076)),
        "An empty panel rectangle must be rejected.");
    Assert(!TaskbarPanelPolicy.IsEmbeddedPlacementValid(host, new TaskbarBounds(double.NaN, 1044, 1800, 1076)),
        "A non-finite panel rectangle must be rejected.");
}

{
    TaskbarDiagnosticEvent attach = TaskbarDiagnosticEvents.HostAttach(
        TaskbarRendererKind.Embedded, succeeded: false, "verify-failed");
    TaskbarDiagnosticEvent recovery = TaskbarDiagnosticEvents.Recovery("host-changed");
    Assert(attach.Context == "taskbar.host-attach" &&
           attach.Message == "kind=embedded success=false reason=verify-failed",
        "Host attach diagnostics must log renderer kind, success, and stable reason tokens.");
    Assert(recovery.Context == "taskbar.recovery" &&
           recovery.Message == "reason=host-changed",
        "Recovery diagnostics must log stable reason tokens.");
    TaskbarDiagnosticEvent fallback = TaskbarDiagnosticEvents.Recovery("embedded-fallback");
    Assert(fallback.Key == "taskbar.recovery:embedded-fallback" &&
           fallback.Message == "reason=embedded-fallback",
        "Fallback recovery must use the same stable privacy-safe token format.");
    var limiter = new TaskbarDiagnosticRateLimiter(TimeSpan.FromSeconds(30));
    DateTimeOffset now = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
    Assert(limiter.ShouldWrite(attach.Key, now) && !limiter.ShouldWrite(attach.Key, now) &&
           limiter.ShouldWrite(recovery.Key, now),
        "Attach and recovery diagnostics must be rate-limited independently by their stable keys.");
}

{
    Assert(TaskbarWidgetSupport.EmbeddedFallbackStatus.Contains("hamparan sementara", StringComparison.Ordinal) &&
           !TaskbarWidgetSupport.EmbeddedFallbackStatus.Contains("explorer.exe", StringComparison.OrdinalIgnoreCase),
        "Auto fallback status must explain the overlay fallback without exposing process details.");
    Assert(TaskbarWidgetSupport.EmbeddedUnavailableStatus.Contains("tidak tersedia", StringComparison.Ordinal) &&
           TaskbarWidgetSupport.EmbeddedUnavailableStatus.Contains("Widget desktop", StringComparison.Ordinal) &&
           TaskbarWidgetSupport.OverlayUnavailableStatus.Contains("Widget desktop", StringComparison.Ordinal),
        "Embedded-only and overlay failure statuses must explain the result and keep the desktop widget available.");
}

{
    var timings = new TaskbarCaptureTimings(
        12, 3, 300, TaskbarAutomationProbeStatus.TimedOut, 8, 2, 40, 5);
    TaskbarDiagnosticEvent capture = TaskbarDiagnosticEvents.Capture(
        TimeSpan.FromMilliseconds(125), timedOut: true,
        TaskbarCaptureResultDecision.RetainAfterTimeout, timings);
    Assert(capture.Context == "taskbar.capture" &&
           capture.Message ==
           "durationMs=125 timeout=true decision=retain-after-timeout nativeMs=12 toolbarMs=3 uiaMs=300 uiaStatus=timed-out pixelGrabMs=8 detectMs=2 eventToCaptureMs=40 applyDelayMs=5",
        "fix21 capture logs must keep the legacy duration/timeout/decision fields and append per-phase timings and the UIA status.");
}

{
    var sample = new TaskbarMemorySample(
        537395200, 629145600, 104857600, 115343360, 5, 2, 1);
    DateTimeOffset time = new(2026, 12, 20, 10, 15, 30, 250, TimeSpan.Zero);
    TaskbarDiagnosticEvent memory = TaskbarDiagnosticEvents.MemorySnapshot(
        "offline-cache-before", sample, time);
    Assert(memory.Context == "memory.snapshot" &&
           memory.Key == "memory.snapshot:offline-cache-before" &&
           memory.Message ==
           "stage=offline-cache-before workingSetMB=512.5 privateMB=600.0 managedHeapMB=100.0 gcHeapMB=110.0 gen0=5 gen1=2 gen2=1 time=2026-12-20T10:15:30.250+00:00",
        "fix21 memory snapshots must log readable MB counters, GC counts, the stage, and a fixed UTC timestamp.");
    TaskbarMemorySample live = TaskbarMemoryTelemetry.Read();
    Assert(live.WorkingSetBytes > 0 && live.PrivateBytes > 0 && live.ManagedHeapBytes >= 0 &&
           live.GcHeapBytes >= 0 && live.Gen0 >= 0 && live.Gen1 >= 0 && live.Gen2 >= 0,
        "fix21 live memory telemetry must read process and GC counters without throwing.");
}

{
    var accumulator = new TaskbarUiTimingAccumulator();
    accumulator.RecordTick(TimeSpan.FromMilliseconds(12), TimeSpan.FromMilliseconds(3),
        TimeSpan.FromMilliseconds(7));
    accumulator.RecordArrange(TimeSpan.FromMilliseconds(5));
    accumulator.RecordWinEvent(TimeSpan.FromMilliseconds(1));
    accumulator.RecordWinEvent(TimeSpan.FromMilliseconds(4));
    TaskbarUiTimingSample sample = accumulator.Take();
    TaskbarDiagnosticEvent ui = TaskbarDiagnosticEvents.Ui(sample);
    Assert(sample.Ticks == 1 && sample.SynchronizeMs == 12 && sample.ContentMs == 3 &&
           sample.ApplyMs == 7 && sample.ArrangeMs == 5 && sample.WinEventCallbacks == 2 &&
           sample.WinEventMs == 5 &&
           ui.Context == "taskbar.ui" &&
           ui.Message == "ticks=1 syncMs=12 contentMs=3 applyMs=7 arrangeMs=5 winEvents=2 winEventMs=5",
        "fix21 UI timing must aggregate synchronization, content, apply, arrange, and WinEvent callback counts and durations.");
    TaskbarUiTimingSample emptied = accumulator.Take();
    Assert(emptied.Ticks == 0 && emptied.WinEventCallbacks == 0 &&
           emptied.SynchronizeMs == 0 && emptied.ArrangeMs == 0,
        "Taking a UI timing window must reset the accumulator for the next rate-limited window.");
}

{
    var state = new TaskbarPanelVisualState();
    TaskbarVisualKey key = new(true, "Subuh 04:30", "00:10:00", "Fajr",
        "Subuh", "Subuh · 04:30, 00:10:00; buka jadwal Detail", "light");
    Assert(state.ConfigureLayout(false, false, 144, 40),
        "The first layout configuration must be treated as a change.");
    Assert(!state.ConfigureLayout(false, false, 144, 40),
        "Repeating the same layout and slot size must not be treated as a change.");
    Assert(state.NeedsContentApply(key),
        "The first content application must proceed.");
    Assert(!state.NeedsContentApply(key),
        "Reapplying identical text, icon, accessibility, and theme must be skipped.");
    Assert(state.ShouldArrange(144, 40),
        "The first arrange after a layout/content change must proceed.");
    Assert(!state.ShouldArrange(144, 40),
        "Repeating arrange at the same size with no layout or content change must be skipped.");
    TaskbarVisualKey countdown = key with { CountdownText = "00:09:59" };
    Assert(state.NeedsContentApply(countdown),
        "A changed countdown text must be applied.");
    Assert(state.ShouldArrange(144, 40),
        "A content change must request one fresh arrange even at the same size.");
    Assert(state.ConfigureLayout(false, true, 104, 40),
        "A compact layout or slot size change must be treated as a change.");
    Assert(state.ShouldArrange(104, 40),
        "A slot size change must request arrange.");
    Assert(state.ConfigureLayout(true, true, 32, 88),
        "A vertical layout change must be treated as a change.");
    Assert(state.ShouldArrange(32, 88),
        "A vertical layout change must request arrange.");
    TaskbarVisualKey dark = countdown with { ThemeId = "dark" };
    Assert(state.NeedsContentApply(dark) && !state.NeedsContentApply(dark),
        "A theme change must reapply content once, then skip identical calls.");
    Assert(state.ShouldArrange(32, 88) && !state.ShouldArrange(32, 88),
        "A theme change must arrange once, then repeated identical arrange calls must be skipped.");
}

{
    TaskbarContentSignature first = TaskbarContentSignature.Create(true, "Subuh",
        new DateTime(2026, 12, 20, 4, 30, 0), TimeSpan.FromSeconds(90.0), "Fajr", "deskripsi");
    TaskbarContentSignature sameSecond = TaskbarContentSignature.Create(true, "Subuh",
        new DateTime(2026, 12, 20, 4, 30, 0), TimeSpan.FromSeconds(89.2), "Fajr", "deskripsi");
    TaskbarContentSignature nextSecond = TaskbarContentSignature.Create(true, "Subuh",
        new DateTime(2026, 12, 20, 4, 30, 0), TimeSpan.FromSeconds(89.0), "Fajr", "deskripsi");
    TaskbarContentSignature unavailableA = TaskbarContentSignature.Create(false, "x",
        new DateTime(2026, 12, 20, 4, 30, 0), TimeSpan.FromHours(1), "x", "x");
    TaskbarContentSignature unavailableB = TaskbarContentSignature.Create(false, "y",
        new DateTime(2026, 12, 21, 5, 0, 0), TimeSpan.Zero, "y", "y");
    Assert(first == sameSecond,
        "A sub-second countdown change that stays in the same displayed second must not update the content.");
    Assert(first != nextSecond,
        "Crossing a displayed countdown second must produce a new content signature.");
    Assert(unavailableA == unavailableB,
        "Unavailable content must normalize to one stable signature.");
}

{
    var cache = new TaskbarTimeZoneCache();
    int calls = 0;
    TimeZoneInfo zoneA = TimeZoneInfo.CreateCustomTimeZone("fix21-a", TimeSpan.FromHours(7), "A", "A");
    TimeZoneInfo zoneB = TimeZoneInfo.CreateCustomTimeZone("fix21-b", TimeSpan.FromHours(8), "B", "B");
    TimeZoneInfo Resolve(string? id)
    {
        calls++;
        return id == "b" ? zoneB : zoneA;
    }
    Assert(ReferenceEquals(cache.Resolve("a", Resolve), zoneA) &&
           ReferenceEquals(cache.Resolve("a", Resolve), zoneA) && calls == 1,
        "Repeated location-time lookups for the same time-zone id must reuse the cached TimeZoneInfo.");
    Assert(ReferenceEquals(cache.Resolve("b", Resolve), zoneB) &&
           ReferenceEquals(cache.Resolve("b", Resolve), zoneB) && calls == 2,
        "Changing the time-zone id must resolve once and cache the new zone.");
}

{
    Assert(TaskbarPanelPolicy.CaptureQuietPeriod >= TimeSpan.FromMilliseconds(80) &&
           TaskbarPanelPolicy.CaptureQuietPeriod <= TimeSpan.FromMilliseconds(120),
        "fix21 must shorten the capture quiet period to roughly 80-120 ms.");
    Assert(TaskbarPanelPolicy.CaptureMaximumWait >= TimeSpan.FromMilliseconds(400) &&
           TaskbarPanelPolicy.CaptureMaximumWait <= TimeSpan.FromMilliseconds(500),
        "fix21 must shorten the capture maximum wait to roughly 400-500 ms.");
    Assert(TaskbarPanelPolicy.UiAutomationTimeout >= TimeSpan.FromMilliseconds(250) &&
           TaskbarPanelPolicy.UiAutomationTimeout <= TimeSpan.FromMilliseconds(350),
        "fix21 must shorten the UI Automation timeout to roughly 300 ms.");
    Assert(TaskbarPanelPolicy.CaptureQuietPeriod < TaskbarPanelPolicy.CaptureMaximumWait &&
           TaskbarPanelPolicy.UiAutomationTimeout < TaskbarPanelPolicy.CaptureMaximumWait,
        "The UIA deadline and quiet period must fit inside the capture maximum wait.");
}

{
    var coordinator = new TaskbarCaptureCoordinator(TaskbarPanelPolicy.CaptureQuietPeriod);
    DateTimeOffset start = new(2026, 12, 20, 7, 0, 0, TimeSpan.Zero);
    long generation = coordinator.NotifyLayoutChanged(start);
    for (int elapsed = 40; elapsed < 430; elapsed += 40)
        generation = coordinator.NotifyLayoutChanged(start.AddMilliseconds(elapsed));
    Assert(!coordinator.TryStartCapture(start.AddMilliseconds(449), out _),
        "A hot layout stream must still wait until the shortened maximum wait is reached.");
    Assert(coordinator.TryStartCapture(start.AddMilliseconds(450), out long captureGeneration,
               out TimeSpan eventToCapture) &&
           captureGeneration == generation &&
           eventToCapture >= TimeSpan.FromMilliseconds(400),
        "The single-argument coordinator default must cap waiting at the shortened 450 ms deadline and report how long the event waited.");
}

{
    var coordinator = new TaskbarAutomationProbeCoordinator();
    var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    var timeout = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<TaskbarAutomationProbeResult<int>> running = coordinator.TryRunAsync(() => release.Task, timeout.Task);
    timeout.TrySetResult(true);
    TaskbarAutomationProbeResult<int> timedOut = await running;
    Assert(timedOut.Status == TaskbarAutomationProbeStatus.TimedOut,
        "The first probe must time out while its task is still hung.");
    int skippedProbeCalls = 0;
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    TaskbarAutomationProbeResult<int> skipped = await coordinator.TryRunAsync(
        () => { skippedProbeCalls++; return Task.FromResult(5); },
        Task.Delay(TimeSpan.FromSeconds(5)));
    stopwatch.Stop();
    Assert(skipped.Status == TaskbarAutomationProbeStatus.TimedOut && skippedProbeCalls == 0 &&
           stopwatch.ElapsedMilliseconds < 200,
        "A capture must not queue behind a hung probe that already timed out; the next probe must be skipped immediately.");
    release.TrySetResult(1);
    TaskbarAutomationProbeResult<int> recovered = default;
    for (int attempt = 0; attempt < 50; attempt++)
    {
        recovered = await coordinator.TryRunAsync(
            () => Task.FromResult(6),
            Task.Delay(TimeSpan.FromSeconds(1)));
        if (recovered.Status == TaskbarAutomationProbeStatus.Completed) break;
        await Task.Delay(10);
    }
    Assert(recovered.Status == TaskbarAutomationProbeStatus.Completed && recovered.Value == 6,
        "After the hung probe finishes, the UI Automation gate must allow the next probe to run again.");
}

{
    long clock = 1000;
    var budget = new TaskbarProbeBudget(
        TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs, TaskbarPanelPolicy.ToolbarSendTimeoutMs,
        () => clock);
    Assert(TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs > 0 &&
           TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs <= 500 &&
           TaskbarPanelPolicy.ToolbarSendTimeoutMs > 0 &&
           TaskbarPanelPolicy.ToolbarSendTimeoutMs <= 100,
        "fix21 must keep toolbar probing within a short total time budget.");
    Assert(budget.TryGetSendTimeoutMs(out long first) && first == TaskbarPanelPolicy.ToolbarSendTimeoutMs,
        "The first toolbar message must use the per-send timeout cap.");
    clock += first;
    Assert(budget.TryGetSendTimeoutMs(out long second) && second == TaskbarPanelPolicy.ToolbarSendTimeoutMs,
        "Subsequent toolbar messages must keep using the per-send cap while budget remains.");
    clock += 1000;
    Assert(!budget.TryGetSendTimeoutMs(out long expired) && expired == 0,
        "Once the total toolbar probe budget expires, no further messages may be sent.");
}

{
    Assert(TaskbarPanelPolicy.ShouldDiscoverHosts(1, hasRenderers: true) &&
           !TaskbarPanelPolicy.ShouldDiscoverHosts(2, hasRenderers: true) &&
           !TaskbarPanelPolicy.ShouldDiscoverHosts(4, hasRenderers: true) &&
           TaskbarPanelPolicy.ShouldDiscoverHosts(5, hasRenderers: true),
        "Host discovery on the UI thread must be limited to every fourth tick (about 2 s) while hosts are attached.");
    Assert(TaskbarPanelPolicy.ShouldDiscoverHosts(2, hasRenderers: false),
        "With no renderer attached, host discovery must retry on the next tick.");
    Assert(TaskbarPanelPolicy.ShouldDiscoverHosts(2, hasRenderers: true, force: true),
        "A forced discovery (screen-mode change) must bypass the cadence limit.");
}

{
    Assert(!TaskbarPanelPolicy.ShouldRunPeriodicProbe(true, 0, panelAttached: true),
        "fix22 the 3-second periodic probe must not run while the panel is attached and visible.");
    Assert(TaskbarPanelPolicy.ShouldRunPeriodicProbe(true, 0, panelAttached: false) &&
           !TaskbarPanelPolicy.ShouldRunPeriodicProbe(false, 0, panelAttached: false) &&
           !TaskbarPanelPolicy.ShouldRunPeriodicProbe(true, 3, panelAttached: false),
        "fix22 the periodic probe must run only for a hidden panel with narrow space and no native toolbar.");
    TaskbarDiagnosticEvent placement = TaskbarDiagnosticEvents.Placement(false, true, 4, true, "5,5,130,50");
    TaskbarDiagnosticEvent hide = TaskbarDiagnosticEvents.Hide(TaskbarHideReason.PlacementUnavailable);
    TaskbarDiagnosticEvent miss = TaskbarDiagnosticEvents.PlacementMiss("reason=no-fit align=centered");
    Assert(placement.BypassRateLimit && hide.BypassRateLimit &&
           placement.Message == "vertical=False compact=True msaaButtons=4 wrappersDropped=True slot=5,5,130,50" &&
           hide.Message == "reason=placement-unavailable",
        "fix22 placement and hide transitions must bypass the 30-second rate limit so a 2-3 second cycle is visible in full.");
    Assert(miss.Context == "taskbar.placement-miss" && miss.BypassRateLimit &&
           miss.Message == "reason=no-fit align=centered",
        "fix22 captures without placement must log their privacy-safe failure reason without rate limiting.");
}

{
    var key = new TaskbarHostKey(true, true, 120, 0, 0, 70, 1200);
    var memory = TaskbarVariantPolicy.Remember(true, key);
    Assert(TaskbarVariantPolicy.ResolvePreviousCompact(memory, key) == true &&
           TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Dpi = 96 }) is null &&
           TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Centered = false }) is null &&
           TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Vertical = false }) is null &&
           TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Width = 60 }) is null &&
           TaskbarVariantPolicy.ResolvePreviousCompact(null, key) is null,
        "fix23 variant memory must survive hiding, reset on host key changes, and start empty.");

    var waiting = TaskbarVariantPolicy.DecideVariant(true, false, null, 1000, 1000);
    var early = TaskbarVariantPolicy.DecideVariant(true, false, waiting.NormalEvidenceSinceMs, 1900, 1000);
    var ready = TaskbarVariantPolicy.DecideVariant(true, false, early.NormalEvidenceSinceMs, 2000, 1000);
    var interrupted = TaskbarVariantPolicy.DecideVariant(true, true, early.NormalEvidenceSinceMs, 1950, 1000);
    var restarted = TaskbarVariantPolicy.DecideVariant(true, false, interrupted.NormalEvidenceSinceMs, 2500, 1000);
    var dropped = TaskbarVariantPolicy.DecideVariant(false, true, null, 2600, 1000);
    var fresh = TaskbarVariantPolicy.DecideVariant(null, false, null, 0, 1000);
    var stayNormal = TaskbarVariantPolicy.DecideVariant(false, false, null, 100, 1000);
    Assert(!waiting.Accept && waiting.Compact && waiting.NormalEvidenceSinceMs == 1000 &&
           !early.Accept && early.Compact && early.NormalEvidenceSinceMs == 1000 &&
           ready.Accept && !ready.Compact && ready.NormalEvidenceSinceMs is null &&
           interrupted.Accept && interrupted.Compact && interrupted.NormalEvidenceSinceMs is null &&
           !restarted.Accept && restarted.Compact && restarted.NormalEvidenceSinceMs == 2500 &&
           dropped.Accept && dropped.Compact && dropped.NormalEvidenceSinceMs is null &&
           fresh.Accept && !fresh.Compact && stayNormal.Accept && !stayNormal.Compact,
        "fix23 compact-to-normal upgrade must wait for stable evidence while compact drops are immediate.");
}

{
    TaskbarApplyPlan create = TaskbarApplyPolicy.PlanApply(new(
        true, false, 0, 0, 0, 0, 5, 5, 60, 80, false, false));
    TaskbarApplyPlan same = TaskbarApplyPolicy.PlanApply(new(
        false, true, 5, 5, 60, 80, 5, 5, 60, 80, true, false));
    TaskbarApplyPlan variant = TaskbarApplyPolicy.PlanApply(new(
        false, true, 5, 5, 60, 80, 5, 5, 60, 80, true, true));
    TaskbarApplyPlan region = TaskbarApplyPolicy.PlanApply(new(
        false, true, 5, 5, 60, 80, 5, 5, 60, 80, false, false));
    TaskbarApplyPlan hidden = TaskbarApplyPolicy.PlanApply(new(
        false, false, 5, 5, 60, 80, 5, 5, 60, 80, true, false));
    TaskbarApplyPlan moved = TaskbarApplyPolicy.PlanApply(new(
        false, true, 5, 5, 60, 80, 5, 5, 60, 100, true, true));
    Assert(create is { Reposition: true, Show: true, UpdateVisual: true, Trigger: "create" } &&
           same is { Reposition: false, Show: false, UpdateVisual: false, Trigger: "noop" } &&
           variant is { Reposition: false, Show: false, UpdateVisual: true, Trigger: "variant" } &&
           region is { Reposition: true, Show: false, UpdateVisual: false, Trigger: "region" } &&
           hidden is { Reposition: false, Show: true, UpdateVisual: false, Trigger: "show" } &&
           moved is { Reposition: true, Show: false, UpdateVisual: true, Trigger: "bounds" },
        "fix23 applying the same slot twice must be a no-op; only variant changes update visuals, and region/move/hide actions stay minimal.");
}

{
    TaskbarDiagnosticEvent miss = TaskbarDiagnosticEvents.PlacementMiss(
        "reason=no-fit align=centered alignSource=start-rect firstStart=56 appEnd=0 tray=1011 traySource=notify " +
        "previousVisible=true previousCompact=true startRect=5,5,60,60 uia=completed uiaMs=12 runs=7 evidence=3 " +
        "toolbarButtons=0 rejectReason=no-fit");
    TaskbarDiagnosticEvent placed = TaskbarDiagnosticEvents.Placement(false, true, 4, true,
        "5,5,60,80", "trigger=variant selfApplyAgeMs=120 alignSource=start-rect traySource=notify");
    TaskbarDiagnosticEvent slotProbe = TaskbarDiagnosticEvents.SlotProbe(
        "slot=1538,5,130,40 probe=ok slotInk=true slotRuns=1540-1592");
    Assert(slotProbe.BypassRateLimit && slotProbe.Context == "taskbar.slot-probe" &&
           slotProbe.Message.StartsWith("slot=1538,5,130,40 probe=ok slotInk=true"),
        "fix25 probe slot must log the unmasked slot summary without rate limiting.");
    Assert(miss.BypassRateLimit && placed.BypassRateLimit &&
           miss.Message.Contains("traySource=notify") && miss.Message.Contains("evidence=3") &&
           placed.Message.StartsWith("vertical=False compact=True msaaButtons=4 wrappersDropped=True slot=5,5,60,80 ") &&
           placed.Message.Contains("trigger=variant") && placed.Message.Contains("selfApplyAgeMs=120"),
        "fix23 placement diagnostics must carry full state tokens and apply trigger/age without rate limiting.");
}

Console.WriteLine("PASS: taskbar policy selects Explorer hosts by screen mode, rejects proxies, retains verified geometry, debounces layout events, discards stale captures, retains timed-out panels, suppresses repeated visibility changes, prevents parallel UI Automation probes, fails closed without a host, chooses embedded/overlay per host with fallback policy, instruments timing and memory, reuses visual state, and emits rate-limited privacy-safe diagnostics.");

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
