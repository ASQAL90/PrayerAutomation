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

Console.WriteLine("PASS: taskbar policy selects Explorer hosts by screen mode, rejects proxies, retains verified geometry, debounces layout events, discards stale captures, retains timed-out panels, suppresses repeated visibility changes, prevents parallel UI Automation probes, fails closed without a host, chooses embedded/overlay per host with fallback policy, and emits rate-limited privacy-safe diagnostics.");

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
