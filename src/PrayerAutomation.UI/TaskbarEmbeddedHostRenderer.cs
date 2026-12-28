using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>Common contract for one host-specific taskbar panel renderer.</summary>
internal interface ITaskbarHostRenderer : IDisposable
{
    /// <summary>Gets the concrete hosting mechanism used by this renderer.</summary>
    TaskbarRendererKind Kind { get; }
    /// <summary>Gets the owned panel window handle, or zero when not attached.</summary>
    IntPtr PanelHandle { get; }
    /// <summary>Applies shared countdown content to the renderer.</summary>
    /// <param name="content">Shared countdown content.</param>
    void ApplyContent(TaskbarPanelContent content);
    /// <summary>Applies the configured panel background opacity to the renderer.</summary>
    /// <param name="opacityPercent">Background opacity percentage (30..100).</param>
    void ApplyOpacity(int opacityPercent);
    /// <summary>Applies the configured taskbar text color mode and custom color.</summary>
    /// <param name="mode">Text color mode: auto, theme, or custom.</param>
    /// <param name="customColor">Custom hex color, or empty/null when unused.</param>
    void ApplyTextAppearance(string mode, string? customColor);
    /// <summary>Applies the configured taskbar background mode and custom color.</summary>
    /// <param name="mode">Background mode: theme or custom.</param>
    /// <param name="customColor">Custom hex color, or empty/null when unused.</param>
    void ApplyBackgroundAppearance(string mode, string? customColor);
    /// <summary>Applies the configured taskbar background effect (auto, acrylic, or plain).</summary>
    /// <param name="effect">Background effect token.</param>
    void ApplyBackgroundEffect(string effect);
    /// <summary>Reapplies the active theme palette and window frame attributes.</summary>
    void RefreshTheme();
    /// <summary>Processes capture scheduling/completion for this host.</summary>
    void Tick();
    /// <summary>Applies a capture snapshot and returns false only when a window operation failed.</summary>
    /// <param name="snapshot">Capture result to apply.</param>
    bool TryApplySnapshot(TaskbarPanelSnapshot snapshot);
    /// <summary>Releases the owned window without disposing host event hooks.</summary>
    void Detach();
    /// <summary>Optional shared UI timing sink owned by the panel manager.</summary>
    TaskbarUiTimingAccumulator? Timing { get; set; }
}

/// <summary>Child-window renderer embedded in one Explorer taskbar host.</summary>
internal sealed class TaskbarEmbeddedHostRenderer : ITaskbarHostRenderer
{
    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsClipChildren = 0x02000000;
    private const uint WsClipSiblings = 0x04000000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExToolWindow = 0x00000080;
    private const int EmbeddedExtendedStyle = unchecked((int)(WsExNoActivate | WsExToolWindow));
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint SwpNoSendChanging = 0x0400;
    private readonly IntPtr _host;
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly Func<IntPtr, Task<TaskbarPanelSnapshot>> _capture;
    private readonly Func<TaskbarAttachFailure, TaskbarPanelSnapshot, bool> _onAttachFailure;
    private readonly Action _onAttached;
    private readonly TaskbarCaptureCoordinator _captureCoordinator = new(TaskbarPanelPolicy.CaptureQuietPeriod);
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _captureRetry;
    private readonly TaskbarPanelContentVisual _visual;
    private bool _glassActive;
    private bool _backdropWantsAcrylic;
    private string _backgroundEffect = WidgetColorSettingsLogic.BackgroundEffectAuto;
    private int _backdropPercent = -1;
    private Color _backdropColor;
    private int _backdropCornerPreference = int.MinValue;
    private readonly TaskbarPanelLayout.Native.WinEvent _layoutChanged;
    private readonly TaskbarPanelLayout.Native.WinEvent _menuChanged;
    private readonly TaskbarMenuState _menuState = new();
    private readonly DispatcherTimer _transientRetryTimer;
    private IntPtr _trackedHost, _eventHook, _menuHook;
    private int _transientRetryRemaining = MaxTransientRetries;
    private const int MaxTransientRetries = 3;
    private int _menuProbeTick;
    private long? _menuOpenedNativeFingerprint;
    private bool _uiaMenuRetained;
    private long _captureVersion;
    private bool _hostGeometryKnown;
    private long _lastLayoutVerifiedTicks;
    private Rect _hostScreenBounds;
    private Size _hostClientSize;
    private int _hostDpi;
    private Rect _motionMonitor = Rect.Empty;
    private Rect _motionSlot;
    private bool _motionRegistryCentered;
    private int _regionWidth, _regionHeight;
    private HwndSource? _source;
    private Task<TaskbarPanelSnapshot>? _captureTask;
    private long _captureStarted;
    private long _captureFinishedTimestamp;
    private long _captureEventToCaptureMs;
    private string? _lastStatus;
    private bool _disposed;
    private TaskbarPanelSnapshot? _lastSnapshot;
    private IReadOnlyList<Rect> _lastProbeButtons = [];
    private bool _lastProbeLive;
    private int _nullPlacementCount;
    private int _probeTick;
    private DispatcherTimer _nullGraceTimer = null!;
    private DispatcherTimer _variantRetryTimer = null!;
    private TaskbarFreshnessMonitor _freshness = null!;
    private TaskbarVisibleFreshnessMonitor _visibleFreshness = null!;
    private bool _hasAppliedVariant;
    private bool _appliedCompact;
    private bool _appliedMini;
    private bool _appliedVertical;
    private Rect _appliedSlot = Rect.Empty;
    private long? _normalEvidenceSinceMs;
    private long _lastApplyTicks;

    /// <summary>Gets the renderer kind.</summary>
    public TaskbarRendererKind Kind => TaskbarRendererKind.Embedded;
    /// <summary>Gets the handle of the embedded child window, or zero when not attached.</summary>
    public IntPtr PanelHandle => _source?.Handle ?? IntPtr.Zero;
    /// <summary>Optional shared UI timing sink owned by the panel manager.</summary>
    public TaskbarUiTimingAccumulator? Timing { get; set; }

    /// <summary>Initializes one embedded renderer bound to a single taskbar host.</summary>
    /// <param name="host">Taskbar host owned by this renderer.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="publishDiagnostic">Optional technical diagnostic sink.</param>
    /// <param name="capture">Host-specific taskbar capture callback.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="content">Initial shared countdown content.</param>
    /// <param name="onAttachFailure">Policy callback invoked after a failed embed attempt; returns true to retry embedded.</param>
    /// <param name="onAttached">Callback invoked after a verified embed attempt.</param>
    internal TaskbarEmbeddedHostRenderer(IntPtr host, Action openDetail, Action<string>? publishStatus,
        Action<TaskbarDiagnosticEvent>? publishDiagnostic,
        Func<IntPtr, Task<TaskbarPanelSnapshot>> capture, Dispatcher dispatcher, TaskbarPanelContent content,
        Func<TaskbarAttachFailure, TaskbarPanelSnapshot, bool> onAttachFailure, Action onAttached)
    {
        _host = host;
        _freshness = new TaskbarFreshnessMonitor(
            () =>
            {
                if (_disposed || _trackedHost == IntPtr.Zero || _lastSnapshot is not TaskbarPanelSnapshot snap)
                    return null;
                IReadOnlyList<Rect> baseline = snap.FreshnessOccupied;
                if (baseline.Count == 0 && snap.TaskListWindows.Count == 0) return null;
                IntPtr[] windows = snap.TaskListWindows.ToArray();
                IntPtr host = _trackedHost;
                return (baseline, Task.Run<(IReadOnlyList<Rect> Buttons, bool Live)>(() =>
                {
                    if (windows.Length == 0) return (baseline, false);
                    try
                    {
                        return TaskbarPanelLayout.ProbeToolbarButtons(host, windows) is { Count: > 0 } probed
                            ? (probed, true)
                            : (baseline, false);
                    }
                    catch { return (baseline, false); }
                }));
            },
            (buttons, live, needs, safety, sinceMs) => _dispatcher.BeginInvoke(new Action(() =>
            {
                // Only a fresh toolbar probe may feed the never-cover guard; a stale baseline
                // from an older snapshot is not live evidence and caused false hides.
                _lastProbeLive = live;
                _lastProbeButtons = live ? buttons : [];
                if (!needs) return;
                WriteDiagnostic(TaskbarDiagnosticEvents.Freshness(safety ? "safety" : "buttons-changed", buttons.Count, sinceMs));
                _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
                RequestCapture();
            })),
            TaskbarPanelPolicy.FreshnessSafetyAge);
        _visibleFreshness = new TaskbarVisibleFreshnessMonitor(
            () =>
            {
                if (_disposed || _trackedHost == IntPtr.Zero || _lastSnapshot is not { Slot: not null } snap)
                    return (new TaskbarVisibleSignalBaseline([], 0),
                        Task.FromResult(new TaskbarVisibleSignalSample(false, [], false, 0)));
                IntPtr host = _trackedHost;
                IntPtr panel = PanelHandle;
                return (TaskbarPanelLayout.VisibleSignalBaseline(snap),
                    Task.Run(() => TaskbarPanelLayout.SampleVisibleSignal(host, panel,
                        !snap.WidgetRect.IsEmpty)));
            },
            reason =>
            {
                if (_disposed || _dispatcher.HasShutdownStarted) return;
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed) return;
                    WriteDiagnostic(TaskbarDiagnosticEvents.Freshness(reason, 0, 0));
                    _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
                    RequestCapture();
                }));
            },
            () => Environment.TickCount64);
        _publishStatus = publishStatus;
        _publishDiagnostic = publishDiagnostic;
        _capture = capture;
        _dispatcher = dispatcher;
        _captureRetry = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _captureRetry.Tick += (_, _) =>
        {
            _captureRetry.Stop();
            if (TaskbarPanelLayout.Native.IsWindow(_host)) RequestCapture();
        };
        _transientRetryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _transientRetryTimer.Tick += (_, _) =>
        {
            _transientRetryTimer.Stop();
            if (_disposed || !TaskbarPanelLayout.Native.IsWindow(_host)) return;
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            RequestCapture();
        };
        _menuChanged = (_, eventId, _, _, _, _, _) =>
        {
            // Menu start/popup start freeze the panel; end/popup end release one capture only
            // after the native probe agrees the whole menu is gone.
            if (_disposed || _trackedHost == IntPtr.Zero || eventId is < 0x0004 or > 0x0007) return;
            HandleMenuEvent(eventId);
        };
        _nullGraceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _nullGraceTimer.Tick += (_, _) =>
        {
            _nullGraceTimer.Stop();
            if (_disposed) return;
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            RequestCapture();
        };
        _variantRetryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _variantRetryTimer.Tick += (_, _) =>
        {
            _variantRetryTimer.Stop();
            if (_disposed || !TaskbarPanelLayout.Native.IsWindow(_host)) return;
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            RequestCapture();
        };
        _onAttachFailure = onAttachFailure;
        _onAttached = onAttached;
        _visual = new TaskbarPanelContentVisual(openDetail);
        _layoutChanged = (_, eventId, window, objectId, childId, _, _) =>
        {
            long winEventStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                // WinUI creates descendant HWNDs; their own layout events must not invalidate the taskbar.
                if (window != IntPtr.Zero && PanelHandle != IntPtr.Zero &&
                    (window == PanelHandle || TaskbarPanelLayout.Native.IsChild(PanelHandle, window))) return;
                // Foreground changes are handled by the taskbar parent; only layout events matter here.
                if (eventId == 3) return;
                // Focus/selection and accessible button state do not move the taskbar.
                if (eventId is >= 0x8005 and <= 0x8009 ||
                    eventId == 0x800A && (window != _trackedHost || objectId != 0 || childId != 0)) return;
                if (_disposed || _trackedHost == IntPtr.Zero || (window != _trackedHost &&
                    TaskbarPanelLayout.Native.GetAncestor(window, 2) != _trackedHost)) return;
                // Caret/cursor objects have no occupied taskbar surface.
                if (objectId is -8 or -9) return;
                if (!_motionMonitor.IsEmpty)
                {
                    bool translationEvent = window == _trackedHost && eventId == 0x800B && objectId == 0 && childId == 0;
                    // Explorer toggles its composition bridge, not an occupied control, at both ends of the slide.
                    bool bridgeVisibility = eventId is 0x8002 or 0x8003 && objectId == 0 && childId == 0 &&
                        TaskbarPanelLayout.Native.GetParent(window) == _trackedHost &&
                        TaskbarPanelLayout.ReadClassName(window) == "Windows.UI.Composition.DesktopWindowContentBridge";
                    if ((!translationEvent && !bridgeVisibility) || !CanKeepMotionSlot()) InvalidateMotionSlot();
                }
                _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
                // The child belongs to the taskbar, so subtree relayout must not hide it;
                // actual host destruction or geometry loss is handled by capture verification.
                RequestCapture();
            }
            finally
            {
                Timing?.RecordWinEvent(System.Diagnostics.Stopwatch.GetElapsedTime(winEventStarted));
            }
        };
        _visual.ApplyContent(content);
        ApplyBackdrop();
        _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
    }

    /// <summary>Applies shared countdown content to the embedded visual.</summary>
    /// <param name="content">Shared countdown content.</param>
    public void ApplyContent(TaskbarPanelContent content)
    {
        if (_disposed) return;
        _visual.ApplyContent(content);
        ApplyBackdrop();
    }

    /// <summary>Applies the configured panel background opacity to the embedded visual.</summary>
    /// <param name="opacityPercent">Background opacity percentage (30..100).</param>
    public void ApplyOpacity(int opacityPercent)
    {
        if (_disposed) return;
        _visual.ApplyOpacity(opacityPercent);
        ApplyBackdrop();
    }

    /// <summary>Applies the configured taskbar text color mode and custom color.</summary>
    public void ApplyTextAppearance(string mode, string? customColor)
    {
        if (_disposed) return;
        _visual.ApplyTextAppearance(mode, customColor);
    }

    /// <summary>Applies the configured taskbar background mode and custom color.</summary>
    public void ApplyBackgroundAppearance(string mode, string? customColor)
    {
        if (_disposed) return;
        _visual.ApplyBackgroundAppearance(mode, customColor);
        ApplyBackdrop();
    }

    /// <summary>Applies the configured taskbar background effect to the embedded visual.</summary>
    /// <param name="effect">Background effect token: auto, acrylic, or plain.</param>
    public void ApplyBackgroundEffect(string effect)
    {
        if (_disposed) return;
        string normalized = WidgetColorSettingsLogic.NormalizeBackgroundEffect(effect);
        if (_backgroundEffect == normalized) return;
        _backgroundEffect = normalized;
        ApplyBackdrop();
    }

    /// <summary>Reapplies the active theme palette and DWM frame attributes.</summary>
    public void RefreshTheme()
    {
        if (_disposed) return;
        _visual.RefreshTheme();
        ApplyBackdrop(force: true);
    }

    /// <summary>Applies Acrylic to the embedded child and falls back to the plain brush when rejected.</summary>
    private void ApplyBackdrop(bool force = false)
    {
        if (_disposed || _source is null) return;
        int percent = _visual.OpacityPercent;
        Color color = _visual.BackgroundTintColor;
        bool wantsAcrylic = WidgetTextColorLogic.WantsAcrylic(_backgroundEffect);
        int cornerPreference = WidgetGlassLogic.DwmCornerPreferenceFor(ThemeManager.Current.CornerRadius);
        if (!force && _backdropPercent == percent && _backdropColor == color &&
            _backdropWantsAcrylic == wantsAcrylic && _backdropCornerPreference == cornerPreference) return;
        _backdropPercent = percent;
        _backdropColor = color;
        _backdropWantsAcrylic = wantsAcrylic;
        _backdropCornerPreference = cornerPreference;
        bool active = wantsAcrylic && WidgetGlassBackdrop.TryApply(_source.Handle, color, percent);
        if (!active && _glassActive) WidgetGlassBackdrop.Clear(_source.Handle);
        _glassActive = active;
        Version version = Environment.OSVersion.Version;
        bool supportsDwmRounded = WidgetGlassLogic.SupportsDwmRoundedGlass(
            version.Major, version.Minor, version.Build);
        bool dwmRoundedGlass = active && supportsDwmRounded;
        _visual.SetBackdropActive(active, dwmRoundedGlass);
        if (supportsDwmRounded)
            WidgetGlassBackdrop.TrySetDwmCornerPreference(_source.Handle,
                dwmRoundedGlass ? cornerPreference : WidgetGlassLogic.DwmCornerDoNotRound);
        WidgetGlassBackdrop.FlushComposition();
    }

    /// <summary>Processes capture completion for this host.</summary>
    public void Tick()
    {
        if (_disposed) return;
        if (!TaskbarPanelLayout.Native.IsWindow(_host))
        {
            _captureRetry.Stop();
            _menuState.Reset();
            HidePanel(TaskbarHideReason.HostUnavailable);
            return;
        }
        WatchHost(_host); // A host first discovered while auto-hidden must still report its first reveal.
        // Explorer runs a modal loop while its context menu is open. Freeze captures and the
        // visible panel while the menu is traced open, but still hide when host geometry moved.
        if (RefreshMenuState(requestOnClose: true))
        {
            if (PanelHandle != IntPtr.Zero && !HasUnchangedHostGeometry())
                HideForPendingLayout();
            return;
        }
        _freshness.Tick();
        if (_source is not null && PanelHandle != IntPtr.Zero &&
            TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle))
            _visibleFreshness.Tick();
        if (!_motionMonitor.IsEmpty && (!CanKeepMotionSlot() ||
            TaskbarPanelPolicy.MotionSlotAlignmentChanged(_motionRegistryCentered,
                TaskbarPanelLayout.ReadCenteredAlignment())))
        {
            InvalidateMotionSlot();
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        }
        // Narrow space triggers a semantic re-capture every 6 ticks when no native toolbar
        // is available; a loose taskbar is never re-probed.
        if (_captureTask is null && ++_probeTick % 6 == 0 &&
            TaskbarPanelPolicy.ShouldRunPeriodicProbe(
                _lastSnapshot is { ProbePeriodically: true },
                _lastSnapshot?.NativeToolbarButtonCount ?? 1,
                PanelHandle != IntPtr.Zero))
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        if (_captureTask is null)
        {
            RequestCapture();
            return;
        }
        CompleteCapture();
    }

    /// <summary>Starts an asynchronous taskbar layout capture after the debounce window.</summary>
    private void RequestCapture()
    {
        if (_disposed || _captureTask is not null) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!_captureCoordinator.TryStartCapture(now, out long generation, out TimeSpan eventToCapture))
        {
            // Keep one wake-up per host; check the deadline again if more layout events arrived.
            if (!_captureRetry.IsEnabled && _captureCoordinator.GetPendingCaptureDelay(now) is TimeSpan delay)
            {
                _captureRetry.Interval = delay;
                _captureRetry.Start();
            }
            return;
        }
        _captureRetry.Stop();
        IntPtr own = PanelHandle;
        _captureEventToCaptureMs = RoundMilliseconds(eventToCapture);
        _captureStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _captureFinishedTimestamp = 0;
        _captureVersion = generation;
        _captureTask = Task.Run(() => _capture(own));
        _ = _captureTask.ContinueWith(completed =>
        {
            _captureFinishedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            Dispatcher dispatcher = _dispatcher;
            if (_disposed || dispatcher.HasShutdownStarted)
            {
                _ = completed.Exception;
                return;
            }
            try
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_disposed && ReferenceEquals(_captureTask, completed)) CompleteCapture();
                }));
            }
            catch (InvalidOperationException) when (dispatcher.HasShutdownStarted) { _ = completed.Exception; }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Applies the completed capture result, handling staleness and timeouts.</summary>
    private void CompleteCapture()
    {
        if (_captureTask is null) return;
        if (!_captureTask.IsCompleted)
        {
            TimeSpan elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_captureStarted);
            if (elapsed > TimeSpan.FromSeconds(3))
            {
                TaskbarCaptureTimings partial = new(0, 0, 0, TaskbarAutomationProbeStatus.Failed,
                    0, 0, _captureEventToCaptureMs, 0);
                WriteDiagnostic(TaskbarDiagnosticEvents.Capture(
                    elapsed, timedOut: true, TaskbarCaptureResultDecision.RetainAfterTimeout, partial));
                if (!HasUnchangedHostGeometry()) HideForPendingLayout();
                Status("Taskbar sedang tidak merespons. Panel ditahan; widget desktop tetap tersedia.");
            }
            return;
        }
        Task<TaskbarPanelSnapshot> completed = _captureTask;
        _captureTask = null;
        TimeSpan captureDuration = System.Diagnostics.Stopwatch.GetElapsedTime(_captureStarted);
        bool timedOut = captureDuration > TimeSpan.FromSeconds(3);
        TaskbarCaptureResultDecision decision = _captureCoordinator.CompleteCapture(_captureVersion, timedOut);
        _freshness.NoteCaptureCompleted();
        TaskbarCaptureTimings timings = new(0, 0, 0, TaskbarAutomationProbeStatus.Failed, 0, 0,
            _captureEventToCaptureMs, 0);
        if (completed.Status == TaskStatus.RanToCompletion && completed.Result.Timings is TaskbarCaptureTimings captured)
            timings = captured.WithEventToCapture(_captureEventToCaptureMs);
        long finished = _captureFinishedTimestamp;
        long applyDelayMs = finished == 0 ? 0 : RoundMilliseconds(
            System.Diagnostics.Stopwatch.GetElapsedTime(finished));
        timings = timings.WithApplyDelay(applyDelayMs);
        WriteDiagnostic(TaskbarDiagnosticEvents.Capture(captureDuration, timedOut, decision, timings));
        if (decision == TaskbarCaptureResultDecision.DiscardStale)
        {
            _ = completed.Exception;
            RequestCapture();
            return;
        }
        if (decision == TaskbarCaptureResultDecision.RetainAfterTimeout)
        {
            if (!HasUnchangedHostGeometry()) HideForPendingLayout();
            Status("Posisi taskbar belum diperbarui. Panel menunggu pembacaan baru.");
            // Re-arm the coordinator so a timed-out capture is retried on the next tick.
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            return;
        }
        try
        {
            if (!TryApplySnapshot(completed.GetAwaiter().GetResult()))
                _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or COMException or ArgumentException)
        {
            if (!HasUnchangedHostGeometry()) HideForPendingLayout(TaskbarHideReason.CaptureFailed);
            Status("Panel taskbar belum dapat ditampilkan. Taskbar Windows dan konfigurasi tidak diubah.");
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        }
    }

    /// <summary>Validates a snapshot and installs/moves the embedded child window.</summary>
    /// <param name="snapshot">The capture result to apply.</param>
    /// <returns>True when the snapshot was handled without an unhandled window failure.</returns>
    public bool TryApplySnapshot(TaskbarPanelSnapshot snapshot)
    {
        try
        {
            ApplySnapshot(snapshot);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or COMException or ArgumentException or NotSupportedException)
        {
            if (!HasUnchangedHostGeometry()) HideForPendingLayout(TaskbarHideReason.CaptureFailed);
            Status("Panel taskbar belum dapat ditampilkan. Taskbar Windows dan konfigurasi tidak diubah.");
            return false;
        }
    }

    /// <summary>Handles one Explorer menu WinEvent on the UI thread.</summary>
    /// <param name="eventId">Menu range WinEvent identifier.</param>
    private void HandleMenuEvent(uint eventId)
    {
        if (_disposed || _trackedHost == IntPtr.Zero) return;
        bool wasOpen = _menuState.IsOpen;
        bool nativeOpen = TaskbarPanelLayout.IsTaskbarMenuOpen(_trackedHost);
        bool open = _menuState.HandleWinEvent(eventId, nativeOpen, Environment.TickCount64);
        if (open)
        {
            if (!wasOpen) OnMenuOpened(nativeOpen ? $"event-0x{eventId:X4}-confirmed" : $"event-0x{eventId:X4}");
            return;
        }
        if (!wasOpen) return;
        _menuOpenedNativeFingerprint = null;
        WriteDiagnostic(TaskbarDiagnosticEvents.Menu(false, $"event-0x{eventId:X4}-recapture"));
        EnsurePanelOnTop();
        _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        RequestCapture();
    }

    /// <summary>Refreshes the traced menu state from the native probe and releases one capture on close.</summary>
    /// <param name="requestOnClose">Whether closing the menu should request one fresh capture.</param>
    /// <returns>True while a menu should be treated as open.</returns>
    private bool RefreshMenuState(bool requestOnClose)
    {
        bool wasOpen = _menuState.IsOpen;
        bool nativeOpen = (wasOpen || ++_menuProbeTick % 5 == 0) &&
            TaskbarPanelLayout.IsTaskbarMenuOpen(_trackedHost);
        bool open = _menuState.Refresh(nativeOpen, Environment.TickCount64);
        if (open)
        {
            if (!wasOpen) OnMenuOpened("probe");
            return true;
        }
        if (!wasOpen) return false;
        _menuOpenedNativeFingerprint = null;
        WriteDiagnostic(TaskbarDiagnosticEvents.Menu(false, requestOnClose ? "closed-recapture" : "closed"));
        EnsurePanelOnTop();
        if (requestOnClose)
        {
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            RequestCapture();
        }
        return false;
    }

    /// <summary>Raises the visible panel above Explorer's shell siblings without activation.</summary>
    private void EnsurePanelOnTop()
    {
        IntPtr own = PanelHandle;
        if (own == IntPtr.Zero || !TaskbarPanelLayout.Native.IsWindowVisible(own)) return;
        TaskbarPanelLayout.Native.SetWindowPos(own, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpNoSendChanging);
    }

    /// <summary>Freezes capture timers when a menu opens and records the native layout fingerprint.</summary>
    /// <param name="source">Privacy-safe source token.</param>
    private void OnMenuOpened(string source)
    {
        _menuOpenedNativeFingerprint = TaskbarPanelLayout.TryGetLastNativeFingerprint(_trackedHost, out long fingerprint)
            ? fingerprint : null;
        _captureRetry.Stop();
        _nullGraceTimer.Stop();
        _transientRetryTimer.Stop();
        WriteDiagnostic(TaskbarDiagnosticEvents.Menu(true, $"{source} panelAttached={(PanelHandle != IntPtr.Zero)}"));
        EnsurePanelOnTop();
    }

    /// <summary>Checks whether the native layout fingerprint stayed equal since the menu opened.</summary>
    /// <returns>True when unchanged or unknown.</returns>
    private bool NativeLayoutUnchangedSinceMenuOpen() =>
        !_menuOpenedNativeFingerprint.HasValue ||
        !TaskbarPanelLayout.TryGetLastNativeFingerprint(_trackedHost, out long current) ||
        current == _menuOpenedNativeFingerprint.Value;

    /// <summary>Validates and applies one capture snapshot to the embedded child window.</summary>
    /// <param name="snapshot">The capture result to apply.</param>
    private void ApplySnapshot(TaskbarPanelSnapshot snapshot)
    {
        if (_disposed) return;
        // A capture already in flight when a taskbar menu opened must never hide or move a
        // verified panel. Freeze it while host geometry and native layout stay unchanged.
        if (_menuState.IsOpen)
        {
            bool wasVisible = _source is not null && TaskbarPanelLayout.Native.IsWindow(PanelHandle) &&
                TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
            bool geometryUnchanged = HasUnchangedHostGeometry();
            bool nativeUnchanged = NativeLayoutUnchangedSinceMenuOpen();
            if (TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, wasVisible, geometryUnchanged, nativeUnchanged))
            {
                WriteDiagnostic(TaskbarDiagnosticEvents.Menu(true, "snapshot-retained"));
                return;
            }
            if (wasVisible)
            {
                HideForPendingLayout();
                return;
            }
            WriteDiagnostic(TaskbarDiagnosticEvents.Menu(true, "snapshot-deferred"));
            return;
        }
        _lastSnapshot = snapshot;
        if (snapshot.SlotProbeDetail.Length > 0)
            WriteDiagnostic(TaskbarDiagnosticEvents.SlotProbe(snapshot.SlotProbeDetail));
        // A renderer may only apply a snapshot for the exact Explorer host it owns.
        if (snapshot.Parent != _host || !TaskbarPanelLayout.Native.IsWindow(snapshot.Parent) ||
            !TaskbarPanelLayout.Native.IsWindowVisible(snapshot.Parent))
        {
            HidePanel(TaskbarHideReason.HostUnavailable);
            Status("Taskbar Windows tidak ditemukan. Widget desktop tetap dapat digunakan.");
            return;
        }
        if (snapshot.Slot is not Rect slot)
        {
            bool wasVisible = _source is not null && TaskbarPanelLayout.Native.IsWindow(PanelHandle) &&
                TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
            // Windows 11 taskbar menus and shell flyouts (Start/Search/Task View/overflow) are
            // overlays: they may hide UIA evidence or inject tree noise while the taskbar itself
            // is unchanged. Retain the verified panel while the overlay is open and geometry and
            // native layout fingerprints stay identical.
            if (snapshot.OverlayOpen)
            {
                if (_menuOpenedNativeFingerprint is null &&
                    TaskbarPanelLayout.TryGetLastNativeFingerprint(_trackedHost, out long menuNativeFingerprint))
                    _menuOpenedNativeFingerprint = menuNativeFingerprint;
                bool menuGeometryUnchanged = wasVisible && HasUnchangedHostGeometry();
                if (TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(true, wasVisible,
                        menuGeometryUnchanged, NativeLayoutUnchangedSinceMenuOpen()))
                {
                    if (!_uiaMenuRetained)
                    {
                        _uiaMenuRetained = true;
                        WriteDiagnostic(TaskbarDiagnosticEvents.Menu(true,
                            snapshot.UiaMenuOpen ? "uia-menu-retained" : "overlay-retained"));
                    }
                    _nullPlacementCount = 0;
                    _nullGraceTimer.Stop();
                    _nullGraceTimer.Interval = TimeSpan.FromMilliseconds(500);
                    _nullGraceTimer.Start();
                    return;
                }
            }
            if (snapshot.PlacementDetail.Length > 0)
                WriteDiagnostic(TaskbarDiagnosticEvents.PlacementMiss(snapshot.PlacementDetail));
            // A hidden sample provides no new free-space proof. Keep only an already verified child.
            if (snapshot.BottomAutoHideHidden && snapshot.Dpi == _hostDpi && CanKeepMotionSlot()) return;
            bool hiddenGeometryUnchanged = wasVisible && HasUnchangedHostGeometry();
            if (!TaskbarPanelPolicy.ShouldHideOnNull(wasVisible, hiddenGeometryUnchanged, _nullPlacementCount > 0))
            {
                _nullPlacementCount++;
                _nullGraceTimer.Stop();
                _nullGraceTimer.Interval = TimeSpan.FromMilliseconds(500);
                _nullGraceTimer.Start();
                return;
            }
            _nullPlacementCount = 0;
            _nullGraceTimer.Stop();
            HidePanel(TaskbarHideReason.PlacementUnavailable);
            ForceStatus(snapshot.Message);
            TaskbarAutomationProbeStatus probeStatus = snapshot.Timings?.UiaStatus ??
                TaskbarAutomationProbeStatus.Failed;
            if (TaskbarPanelPolicy.ShouldRetryTransientCapture(probeStatus,
                !snapshot.IncompleteEvidence, _transientRetryRemaining))
            {
                _transientRetryRemaining--;
                _transientRetryTimer.Interval = TimeSpan.FromMilliseconds(500);
                _transientRetryTimer.Start();
            }
            return;
        }
        if (_lastProbeLive && _lastProbeButtons.Count > 0)
        {
            Rect probeSlot = new(snapshot.ScreenBounds.Left + slot.Left, snapshot.ScreenBounds.Top + slot.Top,
                slot.Width, slot.Height);
            if (TaskbarFreshnessPolicy.SlotConflictsLiveProbe(probeSlot, _lastProbeButtons, _lastProbeLive))
            {
                WriteDiagnostic(TaskbarDiagnosticEvents.Freshness("guard-conflict", _lastProbeButtons.Count, 0));
                HideForPendingLayout();
                _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
                RequestCapture();
                return;
            }
        }
        // Variant hysteresis: dropping to compact is immediate, but growing compact back to
        // normal requires stable normal evidence so small occupancy jitter cannot flip the size.
        long nowMs = Environment.TickCount64;
        long selfApplyAgeMs = _lastApplyTicks == 0 ? 0 : Math.Max(0, nowMs - _lastApplyTicks);
        bool? appliedCompact = _hasAppliedVariant ? _appliedCompact : null;
        TaskbarVariantDecision variantDecision = TaskbarVariantPolicy.DecideVariant(
            appliedCompact, snapshot.Compact, _normalEvidenceSinceMs, nowMs);
        _normalEvidenceSinceMs = variantDecision.NormalEvidenceSinceMs;
        if (!variantDecision.Accept)
        {
            if (!_variantRetryTimer.IsEnabled)
            {
                _variantRetryTimer.Interval = TimeSpan.FromMilliseconds(400);
                _variantRetryTimer.Start();
            }
            Rect shown = _appliedSlot.IsEmpty ? slot : _appliedSlot;
            WriteDiagnostic(TaskbarDiagnosticEvents.Placement(snapshot.Vertical, true,
                snapshot.AccessibleButtonCount, snapshot.ShellWrappersDropped,
                $"{shown.Left},{shown.Top},{shown.Width},{shown.Height}",
                $"{snapshot.PlacementDetail} trigger=cooldown selfApplyAgeMs={selfApplyAgeMs}"));
            return;
        }
        // Reject stale geometry or an auto-hidden host before touching the embedded window.
        if (!TaskbarPanelLayout.Native.IsWindowVisible(snapshot.Parent) ||
            snapshot.Dpi <= 0 || TaskbarPanelLayout.Native.GetDpiForWindow(snapshot.Parent) != snapshot.Dpi ||
            !TaskbarPanelLayout.Native.GetWindowRect(snapshot.Parent, out var screen) || screen.ToRect() != snapshot.ScreenBounds ||
            !TaskbarPanelLayout.IsHostOnMonitor(snapshot.Parent, snapshot.ScreenBounds) ||
            !TaskbarPanelLayout.Native.GetClientRect(snapshot.Parent, out var client) ||
            !double.IsFinite(slot.Left) || !double.IsFinite(slot.Top) || !double.IsFinite(slot.Right) || !double.IsFinite(slot.Bottom) ||
            slot.Left < 0 || slot.Top < 0 ||
            slot.Right > client.Right || slot.Bottom > client.Bottom || slot.Width <= 0 || slot.Height <= 0)
        {
            Status(HideForPendingLayout(TaskbarHideReason.PlacementUnavailable)
                ? "Panel tetap aktif. Posisi taskbar menunggu pembacaan baru."
                : "Posisi taskbar berubah atau tersembunyi. Panel menunggu posisi baru.");
            return;
        }
        WatchHost(snapshot.Parent);
        if (TaskbarPanelLayout.Native.GetAncestor(snapshot.Parent, 2) != snapshot.Parent)
        {
            HidePanel(TaskbarHideReason.HostUnavailable);
            Status("Host taskbar bukan jendela tingkat atas. Panel menunggu host baru.");
            return;
        }
        if (_source is not null && !HasEmbeddedOwnership(snapshot.Parent))
        {
            HidePanel(TaskbarHideReason.OwnershipLost);
            TaskbarAttachFailure loss = TaskbarPanelLayout.Native.IsWindow(snapshot.Parent) &&
                TaskbarPanelLayout.Native.IsWindowVisible(snapshot.Parent)
                ? TaskbarAttachFailure.Rejected
                : TaskbarAttachFailure.Transient;
            FailAttach(loss, snapshot);
            return;
        }
        bool sourceCreated = _source is null;
        if (sourceCreated)
        {
            TaskbarAttachFailure failure = CreateChild(snapshot, slot);
            if (failure != TaskbarAttachFailure.None)
            {
                FailAttach(failure, snapshot);
                return;
            }
        }
        IntPtr own = (_source ?? throw new InvalidOperationException("Child taskbar belum tersedia.")).Handle;
        int desiredLeft = (int)slot.Left;
        int desiredTop = (int)slot.Top;
        int desiredWidth = (int)slot.Width;
        int desiredHeight = (int)slot.Height;
        bool panelVisible = TaskbarPanelLayout.Native.IsWindowVisible(own);
        double currentLeft = 0, currentTop = 0, currentWidth = 0, currentHeight = 0;
        if (TaskbarPanelLayout.Native.GetWindowRect(own, out var currentChild))
        {
            currentLeft = currentChild.Left;
            currentTop = currentChild.Top;
            currentWidth = currentChild.Right - currentChild.Left;
            currentHeight = currentChild.Bottom - currentChild.Top;
        }
        bool regionMatches = _regionWidth == desiredWidth && _regionHeight == desiredHeight;
        bool variantChanged = !_hasAppliedVariant || _appliedCompact != snapshot.Compact ||
            _appliedMini != snapshot.Mini ||
            _appliedVertical != snapshot.Vertical;
        TaskbarApplyPlan plan = TaskbarApplyPolicy.PlanApply(new(
            sourceCreated, panelVisible, currentLeft, currentTop, currentWidth, currentHeight,
            snapshot.ScreenBounds.Left + desiredLeft, snapshot.ScreenBounds.Top + desiredTop,
            desiredWidth, desiredHeight, regionMatches, variantChanged));
        WriteDiagnostic(TaskbarDiagnosticEvents.Placement(snapshot.Vertical, snapshot.Compact,
            snapshot.AccessibleButtonCount, snapshot.ShellWrappersDropped,
            $"{slot.Left},{slot.Top},{slot.Width},{slot.Height}",
            $"{snapshot.PlacementDetail} trigger={plan.Trigger} selfApplyAgeMs={selfApplyAgeMs}"));
        if (!regionMatches)
        {
            if (!UpdateRegion(own, desiredWidth, desiredHeight))
            {
                FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
                return;
            }
        }
        // Child coordinates are relative to the taskbar client area; Explorer is never moved.
        if (plan.Reposition && !TaskbarPanelLayout.Native.SetWindowPos(own, IntPtr.Zero, desiredLeft, desiredTop,
                desiredWidth, desiredHeight, SwpNoZOrder | SwpNoActivate | SwpFrameChanged))
        {
            FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
            return;
        }
        if (plan.Show) TaskbarPanelLayout.Native.ShowWindow(own, 8); // SW_SHOWNA: no activation.
        if (!HasEmbeddedOwnership(snapshot.Parent) || !IsVerifiedPlacement(snapshot, own))
        {
            FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
            return;
        }
        EnsurePanelOnTop();
        if (sourceCreated) _onAttached();
        if (plan.Reposition || plan.Show)
            WriteDiagnostic(TaskbarDiagnosticEvents.Layout(plan.Reposition && plan.Show
                ? TaskbarVisibilityRestoreAction.ShowAndReposition
                : plan.Reposition ? TaskbarVisibilityRestoreAction.Reposition : TaskbarVisibilityRestoreAction.Show));
        if (plan.UpdateVisual)
        {
            Matrix transform = _source.CompositionTarget.TransformFromDevice;
            var size = new Size(slot.Width * transform.M11, slot.Height * transform.M22);
            long layoutStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            _visual.ConfigureLayout(snapshot.Vertical, snapshot.Compact, size, snapshot.Mini);
            Timing?.RecordApply(System.Diagnostics.Stopwatch.GetElapsedTime(layoutStarted));
            long arrangeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            _visual.Arrange(size);
            Timing?.RecordArrange(System.Diagnostics.Stopwatch.GetElapsedTime(arrangeStarted));
        }
        _lastApplyTicks = nowMs;
        _transientRetryRemaining = MaxTransientRetries;
        _transientRetryTimer.Stop();
        _hasAppliedVariant = true;
        _appliedCompact = snapshot.Compact;
        _appliedMini = snapshot.Mini;
        _appliedVertical = snapshot.Vertical;
        _appliedSlot = slot;
        if (plan.Reposition || plan.Show || plan.UpdateVisual) _variantRetryTimer.Stop();
        _hostScreenBounds = snapshot.ScreenBounds;
        _hostDpi = snapshot.Dpi;
        _lastLayoutVerifiedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _hostGeometryKnown = TaskbarPanelLayout.Native.GetClientRect(snapshot.Parent, out var hostClient);
        _hostClientSize = new Size(Math.Max(0, hostClient.Right - hostClient.Left),
            Math.Max(0, hostClient.Bottom - hostClient.Top));
        _motionMonitor = Rect.Empty;
        if (_hostGeometryKnown && snapshot.AutomationOccupancyVerified && !snapshot.Vertical && slot.Top >= 3 &&
            _eventHook != IntPtr.Zero && TaskbarPanelLayout.TryReadBottomAutoHideMonitor(_host, _hostScreenBounds, out Rect monitor) &&
            _hostScreenBounds.Bottom == monitor.Bottom)
        {
            _motionMonitor = monitor;
            _motionSlot = slot;
            _motionRegistryCentered = TaskbarPanelLayout.ReadCenteredAlignment();
        }
        _nullPlacementCount = 0;
        _nullGraceTimer.Stop();
        _uiaMenuRetained = false;
        _menuOpenedNativeFingerprint = null;
        Status(snapshot.Message);
    }

    /// <summary>Creates the child HwndSource, forces child styles, attaches it, and verifies ownership.</summary>
    /// <param name="snapshot">Verified capture snapshot.</param>
    /// <param name="slot">Client-area panel slot.</param>
    /// <returns>Attach failure classification, or None on success.</returns>
    private TaskbarAttachFailure CreateChild(TaskbarPanelSnapshot snapshot, Rect slot)
    {
        IntPtr context = TaskbarPanelLayout.Native.GetWindowDpiAwarenessContext(snapshot.Parent);
        IntPtr previous = TaskbarPanelLayout.Native.SetThreadDpiAwarenessContext(context);
        if (previous == IntPtr.Zero) return ClassifyHostState(snapshot.Parent);
        try
        {
            var parameters = new HwndSourceParameters("PrayerAutomation.TaskbarCountdownEmbedded")
            {
                ParentWindow = snapshot.Parent,
                WindowStyle = unchecked((int)(WsChild | WsVisible)),
                ExtendedWindowStyle = EmbeddedExtendedStyle,
                PositionX = (int)slot.Left,
                PositionY = (int)slot.Top,
                Width = (int)slot.Width,
                Height = (int)slot.Height,
                AdjustSizingForNonClientArea = false,
                UsesPerPixelTransparency = true
            };
            HwndSource source = new(parameters);
            _source = source;
            IntPtr own = source.Handle;
            uint style = unchecked((uint)TaskbarPanelLayout.Native.GetWindowLongPtrW(own, -16).ToInt64());
            style = (style & ~(WsPopup | WsClipSiblings | WsClipChildren)) | WsChild | WsVisible |
                WsClipSiblings | WsClipChildren;
            uint extended = unchecked((uint)TaskbarPanelLayout.Native.GetWindowLongPtrW(own, -20).ToInt64());
            extended |= WsExNoActivate | WsExToolWindow;
            TaskbarPanelLayout.Native.SetWindowLongPtrW(own, -16, new IntPtr(unchecked((int)style)));
            TaskbarPanelLayout.Native.SetWindowLongPtrW(own, -20, new IntPtr(unchecked((int)extended)));
            source.AddHook(WindowMessage);
            source.RootVisual = _visual.Root;
            TaskbarPanelLayout.Native.SetParent(own, snapshot.Parent);
            ApplyBackdrop(force: true);
            if (!UpdateRegion(own, (int)slot.Width, (int)slot.Height) ||
                !HasEmbeddedOwnership(snapshot.Parent) ||
                !IsVerifiedPlacement(snapshot, own))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return TaskbarAttachFailure.None;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or COMException or ArgumentException or NotSupportedException or ExternalException)
        {
            RemoveChild();
            return ClassifyHostState(snapshot.Parent);
        }
        finally
        {
            TaskbarPanelLayout.Native.SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>Classifies an attach failure as transient when the host disappeared, otherwise rejected.</summary>
    /// <param name="host">Taskbar host handle.</param>
    /// <returns>Transient or Rejected.</returns>
    private static TaskbarAttachFailure ClassifyHostState(IntPtr host) =>
        host != IntPtr.Zero && TaskbarPanelLayout.Native.IsWindow(host) &&
            TaskbarPanelLayout.Native.IsWindowVisible(host)
            ? TaskbarAttachFailure.Rejected
            : TaskbarAttachFailure.Transient;

    /// <summary>Cleans up a failed child attempt and lets the host policy decide retry or fallback.</summary>
    /// <param name="failure">Failure classification.</param>
    /// <param name="snapshot">Snapshot that failed to attach.</param>
    private void FailAttach(TaskbarAttachFailure failure, TaskbarPanelSnapshot snapshot)
    {
        RemoveChild();
        if (_disposed) return;
        bool retry = _onAttachFailure(failure, snapshot);
        if (retry && !_disposed && TaskbarPanelLayout.Native.IsWindow(_host))
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
    }

    /// <summary>Assigns a rectangular window region equal to the widget slot.</summary>
    /// <param name="window">Owned child handle.</param>
    /// <param name="width">Region width in pixels.</param>
    /// <param name="height">Region height in pixels.</param>
    /// <returns>True when the region was assigned.</returns>
    private bool UpdateRegion(IntPtr window, int width, int height)
    {
        if (width <= 0 || height <= 0) return false;
        IntPtr region = TaskbarPanelLayout.Native.CreateRectRgn(0, 0, width, height);
        if (region == IntPtr.Zero) return false;
        if (TaskbarPanelLayout.Native.SetWindowRgn(window, region, true) == 0)
        {
            TaskbarPanelLayout.Native.DeleteObject(region);
            return false;
        }
        _regionWidth = width;
        _regionHeight = height;
        return true;
    }

    /// <summary>Verifies that the child is visible, inside the host, and clipped to a real region.</summary>
    /// <param name="snapshot">Capture snapshot containing the host bounds.</param>
    /// <param name="own">Owned child window handle.</param>
    /// <returns>True when placement and region are valid.</returns>
    private static bool IsVerifiedPlacement(TaskbarPanelSnapshot snapshot, IntPtr own)
    {
        if (!TaskbarPanelLayout.Native.IsWindow(own) || !TaskbarPanelLayout.Native.IsWindowVisible(own) ||
            !TaskbarPanelLayout.Native.GetWindowRect(own, out var child)) return false;
        var host = new TaskbarBounds(snapshot.ScreenBounds.Left, snapshot.ScreenBounds.Top,
            snapshot.ScreenBounds.Right, snapshot.ScreenBounds.Bottom);
        var bounds = new TaskbarBounds(child.Left, child.Top, child.Right, child.Bottom);
        if (!TaskbarPanelPolicy.IsEmbeddedPlacementValid(host, bounds)) return false;
        IntPtr probe = TaskbarPanelLayout.Native.CreateRectRgn(0, 0, 0, 0);
        if (probe == IntPtr.Zero) return false;
        try
        {
            int regionType = TaskbarPanelLayout.Native.GetWindowRgn(own, probe);
            return regionType == 2 || regionType == 3; // SIMPLEREGION or COMPLEXREGION.
        }
        finally { TaskbarPanelLayout.Native.DeleteObject(probe); }
    }

    /// <summary>Verifies the embedded child still has a valid child style and parent.</summary>
    /// <param name="host">The taskbar host window to check against.</param>
    /// <returns>True when child ownership and styles are valid.</returns>
    private bool HasEmbeddedOwnership(IntPtr host)
    {
        IntPtr own = _source?.Handle ?? IntPtr.Zero;
        if (host == IntPtr.Zero || own == IntPtr.Zero ||
            !TaskbarPanelLayout.Native.IsWindow(host) || !TaskbarPanelLayout.Native.IsWindow(own) ||
            TaskbarPanelLayout.Native.GetAncestor(host, 2) != host ||
            TaskbarPanelLayout.Native.GetParent(own) != host ||
            !TaskbarPanelLayout.Native.IsChild(host, own) ||
            TaskbarPanelLayout.Native.GetAncestor(own, 2) != host) return false;
        TaskbarPanelLayout.Native.GetWindowThreadProcessId(own, out uint process);
        if (process != (uint)Environment.ProcessId) return false;
        uint style = unchecked((uint)TaskbarPanelLayout.Native.GetWindowLongPtrW(own, -16).ToInt64());
        uint extended = unchecked((uint)TaskbarPanelLayout.Native.GetWindowLongPtrW(own, -20).ToInt64());
        return (style & WsChild) != 0 && (style & WsPopup) == 0 &&
            (extended & WsExNoActivate) != 0;
    }

    /// <summary>Checks whether the tracked host and child geometry are unchanged since verification.</summary>
    /// <returns>True when host, child, and region still match the last verified state.</returns>
    private bool HasUnchangedHostGeometry()
    {
        if (!_hostGeometryKnown || _lastLayoutVerifiedTicks == 0 || PanelHandle == IntPtr.Zero ||
            !TaskbarPanelLayout.Native.IsWindow(_trackedHost) ||
            !TaskbarPanelLayout.Native.IsWindow(PanelHandle) ||
            !HasEmbeddedOwnership(_trackedHost) ||
            !TaskbarPanelLayout.Native.IsWindowVisible(_trackedHost) ||
            TaskbarPanelLayout.Native.GetDpiForWindow(_trackedHost) != _hostDpi ||
            !TaskbarPanelLayout.Native.GetWindowRect(_trackedHost, out var screen) ||
            new Rect(screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top) != _hostScreenBounds ||
            !TaskbarPanelLayout.IsHostOnMonitor(_trackedHost, _hostScreenBounds) ||
            !TaskbarPanelLayout.Native.GetClientRect(_trackedHost, out var client) ||
            new Size(client.Right - client.Left, client.Bottom - client.Top) != _hostClientSize ||
            !TaskbarPanelLayout.Native.GetWindowRect(PanelHandle, out var panel)) return false;
        if (panel.Right <= panel.Left || panel.Bottom <= panel.Top ||
            panel.Left < screen.Left || panel.Top < screen.Top || panel.Right > screen.Right ||
            panel.Bottom > screen.Bottom) return false;
        return true;
    }

    private bool CanKeepMotionSlot()
    {
        if (_motionMonitor.IsEmpty || !HasEmbeddedOwnership(_host) ||
            !TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle) ||
            TaskbarPanelLayout.Native.GetDpiForWindow(_host) != _hostDpi ||
            !TaskbarPanelLayout.Native.GetWindowRect(_host, out var screen) ||
            !TaskbarPanelLayout.IsBottomAutoHideTranslation(_hostScreenBounds, screen.ToRect(), _motionMonitor) ||
            !TaskbarPanelLayout.Native.GetClientRect(_host, out var client) || client.ToRect().Size != _hostClientSize ||
            !TaskbarPanelLayout.Native.GetWindowRect(PanelHandle, out var child) ||
            !TaskbarPanelLayout.TryReadBottomAutoHideMonitor(_host, screen.ToRect(), out Rect monitor) || monitor != _motionMonitor)
            return false;
        Rect slot = child.ToRect();
        slot.Offset(-screen.Left, -screen.Top);
        return slot == _motionSlot;
    }

    private void InvalidateMotionSlot()
    {
        _motionMonitor = Rect.Empty;
        if (!HasUnchangedHostGeometry()) HidePanel(TaskbarHideReason.LayoutChanged);
    }

    /// <summary>Tracks a host window, hooking its WinEvent layout notifications.</summary>
    /// <param name="host">The taskbar host to watch; zero detaches.</param>
    private void WatchHost(IntPtr host)
    {
        if (_trackedHost == host) return;
        _hostGeometryKnown = false;
        _uiaMenuRetained = false;
        _menuOpenedNativeFingerprint = null;
        RemoveChild();
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        _eventHook = IntPtr.Zero;
        if (_menuHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_menuHook);
        _menuHook = IntPtr.Zero;
        _trackedHost = host;
        if (host == IntPtr.Zero) return;
        _transientRetryRemaining = MaxTransientRetries;
        TaskbarPanelLayout.Native.GetWindowThreadProcessId(host, out uint process);
        if (process != 0)
        {
            _eventHook = TaskbarPanelLayout.Native.SetWinEventHook(0x8000, 0x800B, IntPtr.Zero,
                _layoutChanged, process, 0, 2);
            // Menu end (0x0005) and menu popup end (0x0007) from Explorer close the taskbar
            // context menu; retry the capture so a transient hide recovers immediately.
            _menuHook = TaskbarPanelLayout.Native.SetWinEventHook(0x0004, 0x0007, IntPtr.Zero,
                _menuChanged, process, 0, 2);
        }
    }

    /// <summary>HwndSource hook; handles MA_NOACTIVATE for WM_MOUSEACTIVATE.</summary>
    /// <param name="hwnd">The window handle.</param>
    /// <param name="message">The window message.</param>
    /// <param name="wparam">Message wParam.</param>
    /// <param name="lparam">Message lParam.</param>
    /// <param name="handled">Set to true when the message was handled.</param>
    /// <returns>The message result.</returns>
    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
    {
        if (message == 0x0021) { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
        return IntPtr.Zero;
    }

    /// <summary>Publishes a status message, suppressing repeats of the last one.</summary>
    /// <param name="text">Status message.</param>
    private void Status(string text)
    {
        if (_lastStatus == text) return;
        _lastStatus = text;
        _publishStatus?.Invoke(text);
    }

    /// <summary>Publishes a status message even when it repeats the previous one.</summary>
    /// <param name="text">Status message.</param>
    private void ForceStatus(string text)
    {
        _lastStatus = null;
        Status(text);
    }

    /// <summary>Publishes one technical diagnostic event.</summary>
    /// <param name="diagnostic">Diagnostic event.</param>
    private void WriteDiagnostic(TaskbarDiagnosticEvent diagnostic) => _publishDiagnostic?.Invoke(diagnostic);

    /// <summary>Hides and releases the owned child for a technical reason.</summary>
    /// <param name="reason">Reason the panel is no longer safe to display.</param>
    private void HidePanel(TaskbarHideReason reason)
    {
        WriteDiagnostic(TaskbarDiagnosticEvents.Hide(reason));
        RemoveChild();
    }

    /// <summary>Hides the child while layout is pending, or keeps it when geometry is unchanged.</summary>
    /// <param name="hideReason">Optional technical reason when the panel is actually hidden.</param>
    /// <returns>True when the panel remains attached.</returns>
    private bool HideForPendingLayout(TaskbarHideReason? hideReason = null)
    {
        if (HasUnchangedHostGeometry()) return true;
        _motionMonitor = Rect.Empty;
        // Host geometry changed: the remembered variant and upgrade cooldown belong to the old
        // layout and must not leak into the new taskbar position, DPI, or orientation.
        _hasAppliedVariant = false;
        _appliedSlot = Rect.Empty;
        _normalEvidenceSinceMs = null;
        TaskbarHideReason effectiveReason = hideReason ?? TaskbarHideReason.LayoutChanged;
        if (TaskbarPanelLayout.Native.IsWindow(_trackedHost) &&
            _source is not null && HasEmbeddedOwnership(_trackedHost))
        {
            TaskbarPanelLayout.Native.ShowWindow(PanelHandle, 0);
            WriteDiagnostic(TaskbarDiagnosticEvents.Hide(effectiveReason));
            return false;
        }
        WriteDiagnostic(TaskbarDiagnosticEvents.Hide(effectiveReason));
        RemoveChild();
        return false;
    }

    /// <summary>Releases the embedded surface without disposing host hooks.</summary>
    public void Detach() => RemoveChild();

    private static long RoundMilliseconds(TimeSpan value) =>
        (long)Math.Round(Math.Max(0, value.TotalMilliseconds), MidpointRounding.AwayFromZero);

    /// <summary>Disposes the owned child window and clears root visuals/hooks.</summary>
    private void RemoveChild()
    {
        HwndSource? source = _source;
        _source = null;
        _glassActive = false;
        _backdropWantsAcrylic = false;
        _backdropPercent = -1;
        _visual.SetBackdropActive(false);
        _hostGeometryKnown = false;
        _motionMonitor = Rect.Empty;
        _regionWidth = _regionHeight = 0;
        _hasAppliedVariant = false;
        _appliedSlot = Rect.Empty;
        _normalEvidenceSinceMs = null;
        _variantRetryTimer?.Stop();
        if (source is null || source.IsDisposed) return;
        source.RootVisual = null;
        source.RemoveHook(WindowMessage);
        source.Dispose();
    }

    /// <summary>Unhooks WinEvents and disposes the child owned by this host.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AppLogger.WriteInfo("taskbar.embedded.dispose", "phase=begin");
        _captureRetry.Stop();
        _nullGraceTimer.Stop();
        _variantRetryTimer.Stop();
        _transientRetryTimer.Stop();
        _menuState.Reset();
        _visual.Detach();
        RemoveChild();
        AppLogger.WriteInfo("taskbar.embedded.dispose", "phase=child-released");
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        if (_menuHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_menuHook);
        _eventHook = _menuHook = _trackedHost = IntPtr.Zero;
        AppLogger.WriteInfo("taskbar.embedded.dispose", "phase=hooks-released");
        AppLogger.WriteInfo("taskbar.embedded.dispose", "phase=end");
    }
}
