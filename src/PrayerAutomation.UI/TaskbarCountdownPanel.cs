using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Image = System.Windows.Controls.Image;
using FontFamily = System.Windows.Media.FontFamily;
using Size = System.Windows.Size;

namespace PrayerAutomation.UI;

/// <summary>Shared countdown content calculated once for every taskbar renderer.</summary>
/// <param name="IsAvailable">Whether the next prayer is available.</param>
/// <param name="PrayerLabel">Display label of the next prayer.</param>
/// <param name="LocalTime">Local time of the next prayer.</param>
/// <param name="Remaining">Time remaining until the next prayer.</param>
/// <param name="IconKey">Prayer key used to select the icon.</param>
/// <param name="AccessibleDescription">Accessible icon description.</param>
/// <param name="ShowPrayerTime">True in the mini widget's prayer-time phase; false for countdown.</param>
internal readonly record struct TaskbarPanelContent(
    bool IsAvailable,
    string PrayerLabel,
    DateTime LocalTime,
    TimeSpan Remaining,
    string IconKey,
    string AccessibleDescription,
    bool ShowPrayerTime = false)
{
    /// <summary>Gets content used when the schedule cannot be calculated.</summary>
    internal static TaskbarPanelContent Unavailable => new(false, "", default, TimeSpan.Zero, "", "", false);
}

/// <summary>Owned overlay renderer for one Windows taskbar host.</summary>
internal sealed class TaskbarOverlayHostRenderer : ITaskbarHostRenderer
{
    private const int PopupStyle = unchecked((int)0x90000000);
    private const int NoActivateToolWindow = 0x08000000 | 0x00000080 | 0x00000008;
    private readonly IntPtr _host;
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly Func<IntPtr, Task<TaskbarPanelSnapshot>> _capture;
    private readonly TaskbarCaptureCoordinator _captureCoordinator = new(TaskbarPanelPolicy.CaptureQuietPeriod);
    private readonly Dispatcher _dispatcher;
    private readonly TaskbarPanelContentVisual _visual;
    private readonly string? _activeStatus;
    private bool _glassActive;
    private bool _backdropWantsAcrylic;
    private string _backgroundEffect = WidgetColorSettingsLogic.BackgroundEffectAuto;
    private int _backdropPercent = -1;
    private Color _backdropColor;
    private int _backdropCornerPreference = int.MinValue;
    /// <summary>Gets the renderer kind.</summary>
    public TaskbarRendererKind Kind => TaskbarRendererKind.Overlay;
    /// <summary>Gets the handle of the owned popup window, or zero when not installed.</summary>
    public IntPtr PanelHandle => _source?.Handle ?? IntPtr.Zero;
    /// <summary>Optional shared UI timing sink owned by the panel manager.</summary>
    public TaskbarUiTimingAccumulator? Timing { get; set; }
    private readonly TaskbarPanelLayout.Native.WinEvent _layoutChanged;
    private IntPtr _trackedHost, _eventHook, _foregroundHook;
    private long _captureVersion;
    private bool _hostGeometryKnown;
    private long _lastLayoutVerifiedTicks;
    private Rect _hostScreenBounds;
    private Size _hostClientSize;
    private int _hostDpi;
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
    private bool _overlayRetained;
    private long? _overlayNativeFingerprint;
    private int _transientRetryRemaining = 3;
    private DispatcherTimer _captureRetry = null!, _nullGraceTimer = null!, _variantRetryTimer = null!,
        _transientRetryTimer = null!;
    private TaskbarFreshnessMonitor _freshness = null!;
    private TaskbarVisibleFreshnessMonitor _visibleFreshness = null!;
    private bool _hasAppliedVariant;
    private bool _appliedCompact;
    private bool _appliedMini;
    private bool _appliedVertical;
    private Rect _appliedSlot = Rect.Empty;
    private long? _normalEvidenceSinceMs;
    private long _lastApplyTicks;

    /// <summary>Initializes one renderer bound to a single taskbar host.</summary>
    /// <param name="host">Taskbar host owned by this renderer.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="publishDiagnostic">Optional technical diagnostic sink.</param>
    /// <param name="capture">Host-specific taskbar capture callback.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="content">Initial shared countdown content.</param>
    /// <param name="activeStatus">Optional status kept while a placement is active, such as a fallback notice.</param>
    internal TaskbarOverlayHostRenderer(IntPtr host, Action openDetail, Action<string>? publishStatus,
        Action<TaskbarDiagnosticEvent>? publishDiagnostic,
        Func<IntPtr, Task<TaskbarPanelSnapshot>> capture, Dispatcher dispatcher, TaskbarPanelContent content,
        string? activeStatus = null)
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
            if (!_disposed && TaskbarPanelLayout.Native.IsWindow(_host)) RequestCapture();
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
        _transientRetryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _transientRetryTimer.Tick += (_, _) =>
        {
            _transientRetryTimer.Stop();
            if (_disposed || !TaskbarPanelLayout.Native.IsWindow(_host)) return;
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            RequestCapture();
        };
        _activeStatus = activeStatus;
        _visual = new TaskbarPanelContentVisual(openDetail);
        _layoutChanged = (_, eventId, window, objectId, childId, _, _) =>
        {
            long winEventStarted = Stopwatch.GetTimestamp();
            try
            {
                // WinUI creates descendant HWNDs; their own layout events must not invalidate the taskbar.
                if (window != IntPtr.Zero && PanelHandle != IntPtr.Zero &&
                    (window == PanelHandle || TaskbarPanelLayout.Native.IsChild(PanelHandle, window))) return;
                if (eventId == 3) // EVENT_SYSTEM_FOREGROUND: restore the Shell-covered popup without waiting for discovery.
                {
                    if (!_disposed && !_dispatcher.HasShutdownStarted && _trackedHost != IntPtr.Zero &&
                        TaskbarPanelLayout.Native.IsWindow(window))
                        RestorePopupVisibility();
                    return;
                }
                // Focus/selection and accessible button state do not move the taskbar.
                if (eventId is >= 0x8005 and <= 0x8009 ||
                    eventId == 0x800A && (window != _trackedHost || objectId != 0 || childId != 0)) return;
                if (_disposed || _trackedHost == IntPtr.Zero || (window != _trackedHost &&
                    TaskbarPanelLayout.Native.GetAncestor(window, 2) != _trackedHost)) return;
                // Caret/cursor objects have no occupied taskbar surface.
                if (objectId is -8 or -9) return;
                _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
                // Shell subtree relayout invalidates discovery, not an independently safe
                // installed placement. Actual host visibility/geometry loss still hides.
                if (PanelHandle != IntPtr.Zero) HideForPendingLayout();
                RequestCapture();
            }
            finally
            {
                Timing?.RecordWinEvent(Stopwatch.GetElapsedTime(winEventStarted));
            }
        };
        _visual.ApplyContent(content);
        ApplyBackdrop();
        _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
    }

    /// <summary>Applies shared countdown content to this host-specific renderer.</summary>
    /// <param name="content">Shared countdown content.</param>
    public void ApplyContent(TaskbarPanelContent content)
    {
        if (_disposed) return;
        _visual.ApplyContent(content);
        ApplyBackdrop();
    }

    /// <summary>Applies the configured panel background opacity to this host-specific renderer.</summary>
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

    /// <summary>Applies the configured taskbar background effect to the overlay popup.</summary>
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

    /// <summary>Applies Acrylic to the overlay popup and falls back to the plain brush when rejected.</summary>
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
        {
            WidgetGlassBackdrop.TryClearDwmBorder(_source.Handle);
            WidgetGlassBackdrop.TrySetDwmCornerPreference(_source.Handle,
                dwmRoundedGlass ? cornerPreference : WidgetGlassLogic.DwmCornerDoNotRound);
        }
        WidgetGlassBackdrop.FlushComposition();
    }

    /// <summary>Processes capture completion for this host.</summary>
    public void Tick()
    {
        if (_disposed) return;
        _freshness.Tick();
        if (_source is not null && PanelHandle != IntPtr.Zero &&
            TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle))
            _visibleFreshness.Tick();
        // Narrow space triggers a semantic re-capture every 6 ticks when no native toolbar
        // is available; a loose taskbar is never re-probed.
        if (_captureTask is null && ++_probeTick % 6 == 0 &&
            TaskbarPanelPolicy.ShouldRunPeriodicProbe(
                _lastSnapshot is { ProbePeriodically: true },
                _lastSnapshot?.NativeToolbarButtonCount ?? 1,
                PanelHandle != IntPtr.Zero))
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
        // Show Desktop and shell flyouts can raise the taskbar or desktop above
        // the owned popup without changing its geometry. Re-assert visibility
        // every tick instead of waiting for a layout event that may never come.
        // Never re-show the panel while a capture task is sampling the band hidden.
        if (_source is not null && _captureTask is null && HasUnchangedHostGeometry())
            RestorePopupVisibility();
        if (_captureTask is null)
        {
            RequestCapture();
            return;
        }
        CompleteCapture();
    }

    /// <summary>Starts an asynchronous taskbar layout capture after the quiet period.</summary>
    private void RequestCapture()
    {
        if (_disposed || _captureTask is not null) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!_captureCoordinator.TryStartCapture(now, out long generation, out TimeSpan eventToCapture))
        {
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
        _captureStarted = Stopwatch.GetTimestamp();
        _captureFinishedTimestamp = 0;
        _captureVersion = generation;
        _captureTask = Task.Run(() => _capture(own));
        _ = _captureTask.ContinueWith(completed =>
        {
            _captureFinishedTimestamp = Stopwatch.GetTimestamp();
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
            TimeSpan elapsed = Stopwatch.GetElapsedTime(_captureStarted);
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
        TimeSpan captureDuration = Stopwatch.GetElapsedTime(_captureStarted);
        bool timedOut = captureDuration > TimeSpan.FromSeconds(3);
        TaskbarCaptureResultDecision decision = _captureCoordinator.CompleteCapture(_captureVersion, timedOut);
        _freshness.NoteCaptureCompleted();
        TaskbarCaptureTimings timings = new(0, 0, 0, TaskbarAutomationProbeStatus.Failed, 0, 0,
            _captureEventToCaptureMs, 0);
        if (completed.Status == TaskStatus.RanToCompletion && completed.Result.Timings is TaskbarCaptureTimings captured)
            timings = captured.WithEventToCapture(_captureEventToCaptureMs);
        long finished = _captureFinishedTimestamp;
        long applyDelayMs = finished == 0 ? 0 : RoundMilliseconds(Stopwatch.GetElapsedTime(finished));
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

    /// <summary>Applies a snapshot and converts window creation/move failures into a fail-closed status.</summary>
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
            WriteDiagnostic(TaskbarDiagnosticEvents.HostAttach(TaskbarRendererKind.Overlay, false, "create-failed"));
            if (!HasUnchangedHostGeometry()) HideForPendingLayout(TaskbarHideReason.CaptureFailed);
            Status("Panel taskbar belum dapat ditampilkan. Taskbar Windows dan konfigurasi tidak diubah.");
            return false;
        }
    }

    /// <summary>Validates a capture snapshot and installs/moves the owned popup accordingly.</summary>
    /// <param name="snapshot">The capture result to apply.</param>
    private void ApplySnapshot(TaskbarPanelSnapshot snapshot)
    {
        if (_disposed) return;
        _lastSnapshot = snapshot;
        if (snapshot.SlotProbeDetail.Length > 0)
            WriteDiagnostic(TaskbarDiagnosticEvents.SlotProbe(snapshot.SlotProbeDetail));
        // A renderer may only apply a snapshot for the exact Explorer host it owns.
        // A missing or replaced host closes this renderer instead of floating it.
        if (snapshot.Parent != _host || !TaskbarPanelLayout.Native.IsWindow(snapshot.Parent) ||
            !TaskbarPanelLayout.Native.IsWindowVisible(snapshot.Parent))
        {
            HidePanel(TaskbarHideReason.HostUnavailable);
            Status("Taskbar Windows tidak ditemukan. Widget desktop tetap dapat digunakan.");
            return;
        }
        if (snapshot.Slot is not Rect slot)
        {
            if (snapshot.PlacementDetail.Length > 0)
                WriteDiagnostic(TaskbarDiagnosticEvents.PlacementMiss(snapshot.PlacementDetail));
            bool wasVisible = _source is not null && TaskbarPanelLayout.Native.IsWindow(PanelHandle) &&
                TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
            bool hiddenGeometryUnchanged = wasVisible && HasUnchangedHostGeometry();
            // Shell flyouts/menus may hide UIA evidence while the host and native layout stay
            // exactly the same. Retain the verified popup slot instead of hiding on a null capture.
            if (snapshot.OverlayOpen)
            {
                if (_overlayNativeFingerprint is null &&
                    TaskbarPanelLayout.TryGetLastNativeFingerprint(_trackedHost, out long overlayNative))
                    _overlayNativeFingerprint = overlayNative;
                bool overlayFingerprintUnchanged = !_overlayNativeFingerprint.HasValue ||
                    !TaskbarPanelLayout.TryGetLastNativeFingerprint(_trackedHost, out long currentNative) ||
                    currentNative == _overlayNativeFingerprint.Value;
                if (TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(true, wasVisible,
                        hiddenGeometryUnchanged, overlayFingerprintUnchanged))
                {
                    if (!_overlayRetained)
                    {
                        _overlayRetained = true;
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
        // Variant hysteresis: drops to compact are immediate, compact-to-normal upgrades wait
        // for stable evidence so small occupancy jitter cannot flip the popup size.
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
        // A same-epoch result may still describe old geometry or an auto-hidden host.
        // Reject it before changing the tracked host or moving/showing either renderer.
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
        if (_source is not null && !HasPopupOwnership(snapshot.Parent))
            HidePanel(TaskbarHideReason.OwnershipLost);
        bool sourceCreated = _source is null;
        if (sourceCreated)
        {
            // Owned popup follows a verified free rectangle; Explorer is never modified.
            IntPtr context = TaskbarPanelLayout.Native.GetWindowDpiAwarenessContext(snapshot.Parent);
            IntPtr previous = TaskbarPanelLayout.Native.SetThreadDpiAwarenessContext(context);
            if (previous == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var parameters = new HwndSourceParameters("PrayerAutomation.TaskbarCountdown")
                {
                    ParentWindow = snapshot.Parent, WindowStyle = PopupStyle, ExtendedWindowStyle = NoActivateToolWindow,
                    PositionX = (int)(snapshot.ScreenBounds.Left + slot.Left), PositionY = (int)(snapshot.ScreenBounds.Top + slot.Top),
                    Width = (int)slot.Width, Height = (int)slot.Height,
                    AdjustSizingForNonClientArea = false, UsesPerPixelTransparency = true
                };
                _source = new HwndSource(parameters);
                _source.AddHook(WindowMessage);
                _source.RootVisual = _visual.Root;
                // Exclude only our independent HWND from fading during another window's Peek.
                if (!HasPopupOwnership(snapshot.Parent)) throw new Win32Exception(Marshal.GetLastWin32Error());
                int excludedFromPeek = 1; // Win32 BOOL, not a one-byte managed bool.
                Marshal.ThrowExceptionForHR(PopupNative.DwmSetWindowAttribute(_source.Handle, 12,
                    ref excludedFromPeek, sizeof(int))); // DWMWA_EXCLUDED_FROM_PEEK
                int transitionsForcedDisabled = 1; // Disable transitions only on our independent popup.
                Marshal.ThrowExceptionForHR(PopupNative.DwmSetWindowAttribute(_source.Handle, 3,
                    ref transitionsForcedDisabled, sizeof(int))); // DWMWA_TRANSITIONS_FORCEDISABLED
                ApplyBackdrop(force: true);
                WriteDiagnostic(TaskbarDiagnosticEvents.HostAttach(TaskbarRendererKind.Overlay, true, "verified"));
            }
            finally { TaskbarPanelLayout.Native.SetThreadDpiAwarenessContext(previous); }
        }
        IntPtr own = (_source ?? throw new InvalidOperationException("Popup taskbar belum tersedia.")).Handle;
        int desiredLeft = (int)(snapshot.ScreenBounds.Left + slot.Left);
        int desiredTop = (int)(snapshot.ScreenBounds.Top + slot.Top);
        int desiredWidth = (int)slot.Width;
        int desiredHeight = (int)slot.Height;
        bool panelVisible = !sourceCreated && TaskbarPanelLayout.Native.IsWindowVisible(own);
        bool placementChanged = sourceCreated;
        bool covered = false;
        if (!sourceCreated)
        {
            if (TaskbarPanelLayout.Native.GetWindowRect(own, out var currentBounds))
            {
                placementChanged = currentBounds.Left != desiredLeft || currentBounds.Top != desiredTop ||
                    currentBounds.Right - currentBounds.Left != desiredWidth ||
                    currentBounds.Bottom - currentBounds.Top != desiredHeight;
                covered = panelVisible && TaskbarPanelLayout.GetPanelCoverState(
                    snapshot.Parent, currentBounds.ToRect(), own) == TaskbarPanelLayout.CoverState.Covered;
            }
            else placementChanged = true;
        }
        TaskbarVisibilityRestoreAction visibilityAction = TaskbarPanelPolicy.DecideVisibilityRestore(
            new TaskbarVisibilityRestoreInputs(
                HostAvailable: true,
                PanelVisible: panelVisible,
                PlacementVerified: true,
                PlacementChanged: placementChanged,
                Covered: covered));
        bool variantChanged = !_hasAppliedVariant || _appliedCompact != snapshot.Compact ||
            _appliedMini != snapshot.Mini ||
            _appliedVertical != snapshot.Vertical;
        bool updateVisual = sourceCreated || placementChanged || variantChanged ||
            visibilityAction is not TaskbarVisibilityRestoreAction.None;
        string trigger = sourceCreated ? "create"
            : visibilityAction switch
            {
                TaskbarVisibilityRestoreAction.Reposition => "bounds",
                TaskbarVisibilityRestoreAction.ShowAndReposition => "show",
                TaskbarVisibilityRestoreAction.Show => "show",
                _ => variantChanged ? "variant" : "noop"
            };
        if (visibilityAction is TaskbarVisibilityRestoreAction.Reposition or
            TaskbarVisibilityRestoreAction.ShowAndReposition)
            WriteDiagnostic(TaskbarDiagnosticEvents.Layout(visibilityAction));
        WriteDiagnostic(TaskbarDiagnosticEvents.Placement(snapshot.Vertical, snapshot.Compact,
            snapshot.AccessibleButtonCount, snapshot.ShellWrappersDropped,
            $"{slot.Left},{slot.Top},{slot.Width},{slot.Height}",
            $"{snapshot.PlacementDetail} trigger={trigger} selfApplyAgeMs={selfApplyAgeMs}"));

        // Only our HWND moves; neither taskbar nor application buttons are repositioned.
        if (visibilityAction is TaskbarVisibilityRestoreAction.Reposition or TaskbarVisibilityRestoreAction.ShowAndReposition)
        {
            if (!TaskbarPanelLayout.Native.SetWindowPos(own, new IntPtr(-1),
                desiredLeft, desiredTop, desiredWidth, desiredHeight, 0x0010 | 0x0040 | 0x0200) ||
                !HasPopupOwnership(snapshot.Parent))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if (visibilityAction is TaskbarVisibilityRestoreAction.Show or TaskbarVisibilityRestoreAction.ShowAndReposition)
            ShowPopupWithoutActivation(own);
        if (updateVisual)
        {
            Matrix transform = _source.CompositionTarget.TransformFromDevice;
            var size = new Size(slot.Width * transform.M11, slot.Height * transform.M22);
            long layoutStarted = Stopwatch.GetTimestamp();
            _visual.ConfigureLayout(snapshot.Vertical, snapshot.Compact, size, snapshot.Mini);
            Timing?.RecordApply(Stopwatch.GetElapsedTime(layoutStarted));
            long arrangeStarted = Stopwatch.GetTimestamp();
            _visual.Arrange(size);
            Timing?.RecordArrange(Stopwatch.GetElapsedTime(arrangeStarted));
        }
        _lastApplyTicks = nowMs;
        _transientRetryRemaining = 3;
        _transientRetryTimer.Stop();
        _hasAppliedVariant = true;
        _appliedCompact = snapshot.Compact;
        _appliedMini = snapshot.Mini;
        _appliedVertical = snapshot.Vertical;
        _appliedSlot = slot;
        if (updateVisual) _variantRetryTimer.Stop();
        _hostScreenBounds = snapshot.ScreenBounds;
        _hostDpi = snapshot.Dpi;
        _lastLayoutVerifiedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _hostGeometryKnown = TaskbarPanelLayout.Native.GetClientRect(snapshot.Parent, out var hostClient);
        _hostClientSize = new Size(Math.Max(0, hostClient.Right - hostClient.Left),
            Math.Max(0, hostClient.Bottom - hostClient.Top));
        _nullPlacementCount = 0;
        _nullGraceTimer.Stop();
        _overlayRetained = false;
        _overlayNativeFingerprint = null;
        Status(_activeStatus ?? snapshot.Message);
    }

    /// <summary>Verifies the owned popup still has valid ownership and styles against the host.</summary>
    /// <param name="host">The taskbar host window to check against.</param>
    /// <returns>True when ownership and window styles are valid.</returns>
    private bool HasPopupOwnership(IntPtr host)
    {
        IntPtr own = _source?.Handle ?? IntPtr.Zero;
        if (host == IntPtr.Zero || own == IntPtr.Zero ||
            !TaskbarPanelLayout.Native.IsWindow(host) || !TaskbarPanelLayout.Native.IsWindow(own) ||
            TaskbarPanelLayout.Native.GetAncestor(host, 2) != host ||
            TaskbarPanelLayout.Native.GetAncestor(own, 2) != own ||
            TaskbarPanelLayout.Native.IsChild(host, own)) return false;
        // Shell flyouts can clear GW_OWNER without removing the live taskbar.
        // Keep our independent popup; a different nonzero owner is still invalid.
        IntPtr owner = TaskbarPanelLayout.Native.GetWindow(own, 4);
        if (owner != IntPtr.Zero && owner != host) return false;
        TaskbarPanelLayout.Native.GetWindowThreadProcessId(own, out uint process);
        if (process != (uint)Environment.ProcessId) return false;
        uint style = unchecked((uint)PopupNative.GetWindowLongPtrW(own, -16).ToInt64());
        uint extended = unchecked((uint)PopupNative.GetWindowLongPtrW(own, -20).ToInt64());
        const uint requiredExtended = 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008;
        return (style & 0x80000000) != 0 && (style & 0x40000000) == 0 &&
            (extended & requiredExtended) == requiredExtended;
    }

    /// <summary>P/Invoke declarations for DWM attributes and window-long styles used by the popup.</summary>
    private static class PopupNative
    {
        /// <summary>Sets a DWM window attribute.</summary>
        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        /// <summary>Reads a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
        /// <param name="window">Target window handle.</param>
        /// <param name="index">GWL_* index.</param>
        /// <returns>The attribute value.</returns>
        internal static IntPtr GetWindowLongPtrW(IntPtr window, int index) => IntPtr.Size == 8
            ? GetWindowLongPtr64(window, index) : new IntPtr(GetWindowLong32(window, index));

        /// <summary>Reads a 64-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

        /// <summary>Reads a 32-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr window, int index);
    }

    /// <summary>Checks whether the tracked host and panel geometry are unchanged since verification.</summary>
    /// <returns>True when host and panel geometry still match the last verified state.</returns>
    private bool HasUnchangedHostGeometry()
    {
        if (!_hostGeometryKnown || _lastLayoutVerifiedTicks == 0 || PanelHandle == IntPtr.Zero ||
            !TaskbarPanelLayout.Native.IsWindow(_trackedHost) ||
            !TaskbarPanelLayout.Native.IsWindow(PanelHandle) ||
            !HasPopupOwnership(_trackedHost) ||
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

    private static long RoundMilliseconds(TimeSpan value) =>
        (long)Math.Round(Math.Max(0, value.TotalMilliseconds), MidpointRounding.AwayFromZero);

    /// <summary>Tracks a host window, hooking its WinEvent layout notifications.</summary>
    /// <param name="host">The taskbar host to watch; zero detaches.</param>
    private void WatchHost(IntPtr host)
    {
        if (_trackedHost == host) return;
        _hostGeometryKnown = false;
        RemoveChild();
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        if (_foregroundHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_foregroundHook);
        _eventHook = _foregroundHook = IntPtr.Zero;
        _trackedHost = host;
        if (host == IntPtr.Zero) return;
        TaskbarPanelLayout.Native.GetWindowThreadProcessId(host, out uint process);
        if (process != 0)
        {
            _eventHook = TaskbarPanelLayout.Native.SetWinEventHook(0x8000, 0x800B, IntPtr.Zero,
                _layoutChanged, process, 0, 2);
            _foregroundHook = TaskbarPanelLayout.Native.SetWinEventHook(3, 3, IntPtr.Zero, _layoutChanged, process, 0, 2);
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

    /// <summary>Hides and releases the owned popup for a technical reason.</summary>
    /// <param name="reason">Reason the panel is no longer safe to display.</param>
    private void HidePanel(TaskbarHideReason reason)
    {
        WriteDiagnostic(TaskbarDiagnosticEvents.Hide(reason));
        RemoveChild();
    }

    /// <summary>Releases the owned overlay surface without disposing the host event hooks.</summary>
    public void Detach() => RemoveChild();

    /// <summary>Restores the owned popup only when its current visibility is not already valid.</summary>
    /// <returns>True when the popup remains visible.</returns>
    private bool RestorePopupVisibility()
    {
        if (_disposed || _captureTask is not null || !HasUnchangedHostGeometry()) return false;
        bool visible = TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
        bool covered = TaskbarPanelLayout.GetPanelCoverState(_trackedHost, GetPanelScreenRect(), PanelHandle) ==
            TaskbarPanelLayout.CoverState.Covered;
        TaskbarVisibilityRestoreAction action = TaskbarPanelPolicy.DecideVisibilityRestore(
            new TaskbarVisibilityRestoreInputs(
                HostAvailable: true,
                PanelVisible: visible,
                PlacementVerified: true,
                PlacementChanged: false,
                Covered: covered));
        if (action == TaskbarVisibilityRestoreAction.None) return visible;
        if (action is TaskbarVisibilityRestoreAction.Show or TaskbarVisibilityRestoreAction.ShowAndReposition)
            ShowPopupWithoutActivation(PanelHandle);
        if (action is TaskbarVisibilityRestoreAction.Reposition or TaskbarVisibilityRestoreAction.ShowAndReposition)
        {
            if (!TaskbarPanelLayout.Native.SetWindowPos(PanelHandle, new IntPtr(-1), 0, 0, 0, 0,
                0x0001 | 0x0002 | 0x0010 | 0x0200)) return false;
        }
        return TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
    }

    /// <summary>Shows or restores the owned popup without activating it.</summary>
    /// <param name="window">Owned popup handle.</param>
    private static void ShowPopupWithoutActivation(IntPtr window) =>
        TaskbarPanelLayout.Native.ShowWindow(window, TaskbarPanelLayout.Native.IsIconic(window) ? 4 : 8); // SW_SHOWNOACTIVATE or SW_SHOWNA.

    /// <summary>Returns the owned popup bounds in screen coordinates.</summary>
    /// <returns>The panel screen rectangle.</returns>
    private Rect GetPanelScreenRect()
    {
        if (PanelHandle == IntPtr.Zero || !TaskbarPanelLayout.Native.GetWindowRect(PanelHandle, out var bounds))
            return Rect.Empty;
        return bounds.ToRect();
    }

    /// <summary>Hides the panel while layout is pending, or re-pins it when geometry is unchanged.</summary>
    /// <param name="hideReason">Optional technical reason when the panel is actually hidden.</param>
    /// <returns>True when the panel remains visible.</returns>
    private bool HideForPendingLayout(TaskbarHideReason? hideReason = null)
    {
        // Discovery/cover rejection does not hide an independently valid placement.
        // Popup retention re-pins without replaying ShowWindow on an already-visible surface.
        if (HasUnchangedHostGeometry()) return RestorePopupVisibility();
        // Host geometry changed: variant memory and upgrade cooldown belong to the old layout.
        _hasAppliedVariant = false;
        _appliedSlot = Rect.Empty;
        _normalEvidenceSinceMs = null;
        _variantRetryTimer?.Stop();
        TaskbarHideReason effectiveReason = hideReason ?? TaskbarHideReason.LayoutChanged;
        // The renderer keeps its HWND only while the actual host still exists.
        // A lost host/parent still releases the renderer and its resources.
        if (TaskbarPanelLayout.Native.IsWindow(_trackedHost) &&
            _source is not null && HasPopupOwnership(_trackedHost))
        {
            TaskbarPanelLayout.Native.ShowWindow(PanelHandle, 0);
            WriteDiagnostic(TaskbarDiagnosticEvents.Hide(effectiveReason));
            return false;
        }
        WriteDiagnostic(TaskbarDiagnosticEvents.Hide(effectiveReason));
        RemoveChild();
        return false;
    }

    /// <summary>Disposes the owned popup window and clears root visuals/hooks.</summary>
    private void RemoveChild()
    {
        HwndSource? source = _source;
        _source = null;
        _glassActive = false;
        _backdropWantsAcrylic = false;
        _backdropPercent = -1;
        _visual.SetBackdropActive(false);
        _hostGeometryKnown = false;
        _hasAppliedVariant = false;
        _appliedSlot = Rect.Empty;
        _normalEvidenceSinceMs = null;
        _overlayRetained = false;
        _overlayNativeFingerprint = null;
        _variantRetryTimer?.Stop();
        if (source is null || source.IsDisposed) return;
        source.RootVisual = null;
        source.RemoveHook(WindowMessage);
        source.Dispose();
    }

    /// <summary>Unhooks WinEvents and disposes the popup owned by this host.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AppLogger.WriteInfo("taskbar.overlay.dispose", "phase=begin");
        _captureRetry.Stop();
        _nullGraceTimer.Stop();
        _variantRetryTimer.Stop();
        _transientRetryTimer.Stop();
        _visual.Detach();
        RemoveChild();
        AppLogger.WriteInfo("taskbar.overlay.dispose", "phase=child-released");
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        if (_foregroundHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_foregroundHook);
        _eventHook = _foregroundHook = _trackedHost = IntPtr.Zero;
        AppLogger.WriteInfo("taskbar.overlay.dispose", "phase=hooks-released");
        AppLogger.WriteInfo("taskbar.overlay.dispose", "phase=end");
    }
}

/// <summary>Manages shared countdown state and one independent renderer per selected taskbar host.</summary>
internal sealed class TaskbarCountdownPanel : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Func<DateTime>? _clock;
    private readonly Func<DateTime, IReadOnlyList<PrayerEntry>>? _schedule;
    private readonly Func<TaskbarScreenMode, IReadOnlyList<TaskbarHostCandidate>> _discoverHosts;
    private readonly DispatcherTimer _timer;
    private readonly TaskbarPanelHostRegistry<TaskbarHostRenderer> _renderers;
    private readonly Dictionary<DateTime, IReadOnlyList<PrayerEntry>> _schedules = [];
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly TaskbarDiagnosticRateLimiter _diagnosticLimiter = new(TimeSpan.FromSeconds(30));
    private readonly TaskbarUiTimingAccumulator _uiTimings = new();
    private readonly TaskbarTimeZoneCache _timeZoneCache = new();
    private readonly TaskbarHostStatusState _hostStatusState = new();
    private readonly Dictionary<IntPtr, long> _lastFingerprintByHost = [];
    private readonly Dictionary<IntPtr, TaskbarVariantMemory> _variantMemoryByHost = [];
    private readonly Dictionary<IntPtr, TaskbarAlignmentMemory> _alignmentByHost = [];
    private readonly Dictionary<IntPtr, (double Hint, int Dpi)> _trayHintByHost = [];
    private TaskbarContentSignature? _lastContentSignature;
    private bool _forceContentApply = true;
    private int _tick;
    private DateTime _scheduleDay;
    private TaskbarScreenMode _screenMode;
    private bool _lostAllHosts;
    private bool _disposed;

    /// <summary>Gets the canonical configured host mode for this panel manager.</summary>
    internal string HostModeToken => TaskbarPanelPolicy.NormalizeHostModeToken(_settings.TaskbarWidgetHostMode);
    /// <summary>Gets the active renderer mode, or the configured host mode before one attaches.</summary>
    internal string RendererMode => _renderers.Renderers.FirstOrDefault()?.RendererMode ?? HostModeToken;

    /// <summary>Initializes the panel and starts its timer; delegates to the full constructor.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="capture">Optional taskbar capture override (for testing).</param>
    internal TaskbarCountdownPanel(AppSettings settings, Action openDetail, Action<string>? publishStatus,
        Func<IntPtr, TaskbarPanelSnapshot>? capture = null)
        : this(settings, openDetail, publishStatus, capture, null, null, true, null, null) { }

    /// <summary>Initializes the panel; optionally starts the timer immediately.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="capture">Optional taskbar capture override (for testing).</param>
    /// <param name="clock">Optional clock override (for testing).</param>
    /// <param name="schedule">Optional schedule provider override (for testing).</param>
    /// <param name="start">Start the timer and process an immediate tick when true.</param>
    /// <param name="discoverHosts">Optional host discovery override (for testing).</param>
    /// <param name="publishDiagnostic">Optional technical diagnostic sink.</param>
    internal TaskbarCountdownPanel(AppSettings settings, Action openDetail, Action<string>? publishStatus,
        Func<IntPtr, TaskbarPanelSnapshot>? capture, Func<DateTime>? clock,
        Func<DateTime, IReadOnlyList<PrayerEntry>>? schedule, bool start,
        Func<TaskbarScreenMode, IReadOnlyList<TaskbarHostCandidate>>? discoverHosts = null,
        Action<TaskbarDiagnosticEvent>? publishDiagnostic = null)
    {
        _settings = settings;
        _clock = clock;
        _schedule = schedule;
        _publishStatus = publishStatus;
        _publishDiagnostic = publishDiagnostic;
        _screenMode = TaskbarPanelPolicy.NormalizeScreenMode(settings.TaskbarWidgetMonitorMode);
        TaskbarHostMode hostMode = TaskbarPanelPolicy.NormalizeHostMode(settings.TaskbarWidgetHostMode);
        bool includeBottomAutoHide = hostMode != TaskbarHostMode.Overlay;
        _discoverHosts = discoverHosts ?? (mode => TaskbarPanelLayout.DiscoverHosts(mode, includeBottomAutoHide));
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        _renderers = new TaskbarPanelHostRegistry<TaskbarHostRenderer>(
            host =>
            {
                var created = new TaskbarHostRenderer(host, hostMode, openDetail, publishStatus, WriteDiagnostic,
                    capture is null
                        ? ownChild => CaptureHostTrackedAsync(host, ownChild, includeBottomAutoHide)
                        : ownChild => Task.FromResult(capture(ownChild)),
                    dispatcher, TaskbarPanelContent.Unavailable, _settings.TaskbarWidgetBackgroundEffect)
                {
                    Timing = _uiTimings
                };
                created.ApplyTextAppearance(_settings.TaskbarWidgetTextMode, _settings.TaskbarWidgetTextColor);
                created.ApplyBackgroundAppearance(_settings.TaskbarWidgetBackgroundMode, _settings.TaskbarWidgetBackgroundColor);
                created.ApplyBackgroundEffect(_settings.TaskbarWidgetBackgroundEffect);
                return created;
            },
            renderer => renderer.Dispose());
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
        RefreshSchedule();
        if (start)
        {
            _timer.Start();
            Tick();
        }
    }

    /// <summary>Clears cached schedules and refreshes the shared countdown content.</summary>
    internal void RefreshSchedule()
    {
        if (_disposed) return;
        _schedules.Clear();
        _scheduleDay = default;
        _forceContentApply = true;
        UpdateSharedContent();
    }

    /// <summary>Applies a new taskbar screen selection without recreating retained host renderers.</summary>
    /// <param name="mode">Requested taskbar screen mode.</param>
    internal void SetScreenMode(TaskbarScreenMode mode)
    {
        if (_disposed || _screenMode == mode) return;
        _screenMode = mode;
        _forceContentApply = true;
        SynchronizeHosts();
        UpdateSharedContent();
    }

    /// <summary>Applies a new taskbar widget opacity without recreating retained host renderers.</summary>
    /// <param name="opacityPercent">Requested background opacity percentage (30..100).</param>
    internal void SetOpacityPercent(int opacityPercent)
    {
        if (_disposed) return;
        int normalized = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        if (_settings.TaskbarWidgetOpacityPercent == normalized) return;
        _settings.TaskbarWidgetOpacityPercent = normalized;
        UpdateSharedContent();
    }

    /// <summary>Applies a new taskbar text color without recreating retained host renderers.</summary>
    internal void SetTextColor(string mode, string? customColor)
    {
        if (_disposed) return;
        string normalizedMode = WidgetTextColorLogic.NormalizeMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_settings.TaskbarWidgetTextMode == normalizedMode &&
            _settings.TaskbarWidgetTextColor == normalizedColor) return;
        _settings.TaskbarWidgetTextMode = normalizedMode;
        _settings.TaskbarWidgetTextColor = normalizedColor;
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers)
            renderer.ApplyTextAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Applies a new taskbar background color without recreating retained host renderers.</summary>
    internal void SetBackgroundColor(string mode, string? customColor)
    {
        if (_disposed) return;
        string normalizedMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_settings.TaskbarWidgetBackgroundMode == normalizedMode &&
            _settings.TaskbarWidgetBackgroundColor == normalizedColor) return;
        _settings.TaskbarWidgetBackgroundMode = normalizedMode;
        _settings.TaskbarWidgetBackgroundColor = normalizedColor;
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers)
            renderer.ApplyBackgroundAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Reapplies the active theme palette to every retained host renderer.</summary>
    internal void RefreshTheme()
    {
        if (_disposed) return;
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers)
            renderer.RefreshTheme();
    }

    /// <summary>Applies a new taskbar background effect without recreating retained host renderers.</summary>
    /// <param name="effect">Background effect token: auto, acrylic, or plain.</param>
    internal void SetBackgroundEffect(string effect)
    {
        if (_disposed) return;
        string normalized = WidgetColorSettingsLogic.NormalizeBackgroundEffect(effect);
        if (_settings.TaskbarWidgetBackgroundEffect == normalized) return;
        _settings.TaskbarWidgetBackgroundEffect = normalized;
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers)
            renderer.ApplyBackgroundEffect(normalized);
    }

    /// <summary>Updates shared content and lets every host-specific renderer capture independently.</summary>
    private void Tick()
    {
        if (_disposed) return;
        _tick++;
        long syncStarted = Stopwatch.GetTimestamp();
        try
        {
            if (TaskbarPanelPolicy.ShouldDiscoverHosts(_tick, _renderers.Renderers.Count > 0))
                SynchronizeHosts();
        }
        catch (Exception ex) { AppLogger.Write("taskbar.host-discovery", ex); }
        TimeSpan synchronize = Stopwatch.GetElapsedTime(syncStarted);
        UpdateSharedContent(out TimeSpan content, out TimeSpan apply);
        _uiTimings.RecordTick(synchronize, content, apply);
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers) renderer.Tick();
        if (_tick % 60 == 0)
            WriteDiagnostic(TaskbarDiagnosticEvents.Ui(_uiTimings.Take()));
    }

    /// <summary>Captures one host while remembering its occupancy fingerprint, so a changed
    /// taskbar forces the next capture to recompute instead of keeping the previous slot.</summary>
    private async Task<TaskbarPanelSnapshot> CaptureHostTrackedAsync(IntPtr host, IntPtr ownChild,
        bool includeBottomAutoHide)
    {
        long? previousFingerprint = _lastFingerprintByHost.TryGetValue(host, out long fingerprint) ? fingerprint : null;
        TaskbarVariantMemory? previousVariant = _variantMemoryByHost.TryGetValue(host, out var variant)
            ? variant : null;
        TaskbarAlignmentMemory? previousAlignment = _alignmentByHost.TryGetValue(host, out var alignment)
            ? alignment : null;
        double? lastTrayHint = _trayHintByHost.TryGetValue(host, out var tray) ? tray.Hint : null;
        int lastTrayHintDpi = _trayHintByHost.TryGetValue(host, out tray) ? tray.Dpi : 0;
        TaskbarPanelSnapshot snapshot = await TaskbarPanelLayout.CaptureHostAsync(host, ownChild,
            includeBottomAutoHide, previousFingerprint, null, previousVariant, previousAlignment,
            lastTrayHint, lastTrayHintDpi);
        _lastFingerprintByHost[host] = snapshot.OccupancyFingerprintValue;
        if (snapshot.Slot is not null && snapshot.VariantMemory is { } placedVariant)
            _variantMemoryByHost[host] = placedVariant;
        if (snapshot.AlignmentMemory is { } capturedAlignment) _alignmentByHost[host] = capturedAlignment;
        if (snapshot.TrayBoundaryHint is double hint) _trayHintByHost[host] = (hint, snapshot.TrayBoundaryDpi);
        return snapshot;
    }

    /// <summary>Reconciles renderer instances with the currently accepted taskbar hosts.</summary>
    private void SynchronizeHosts()
    {
        if (_disposed) return;
        IReadOnlyList<TaskbarHostCandidate> hosts = _discoverHosts(_screenMode);
        TaskbarHostReconciliation reconciliation = _renderers.Reconcile(
            hosts.Select(host => host.Handle).Where(handle => handle != IntPtr.Zero));
        foreach (IntPtr handle in reconciliation.Removed)
        {
            _lastFingerprintByHost.Remove(handle);
            _variantMemoryByHost.Remove(handle);
            _alignmentByHost.Remove(handle);
            _trayHintByHost.Remove(handle);
        }
        if (reconciliation.Added.Count > 0) _forceContentApply = true;
        bool replaced = reconciliation.Removed.Count > 0 && reconciliation.Added.Count > 0;
        if (replaced || _lostAllHosts && reconciliation.Added.Count > 0)
            WriteDiagnostic(TaskbarDiagnosticEvents.Recovery("host-changed"));
        if (reconciliation.Removed.Count > 0 && _renderers.Renderers.Count == 0)
            _lostAllHosts = true;
        else if (_renderers.Renderers.Count > 0)
            _lostAllHosts = false;
        WriteDiagnostic(TaskbarDiagnosticEvents.HostSelection(_screenMode, hosts));
        TaskbarHostAvailabilityDecision availability =
            TaskbarWidgetSupport.EvaluateHostAvailability(hosts.Count > 0);
        if (_hostStatusState.Update(availability)) PublishStatus(availability.Status);
        if (!availability.ShowTaskbarPanel)
            WriteDiagnostic(TaskbarDiagnosticEvents.Hide(TaskbarHideReason.HostUnavailable));
    }

    /// <summary>Publishes a manager-level status.</summary>
    /// <param name="text">Status text.</param>
    private void PublishStatus(string text) => _publishStatus?.Invoke(text);

    /// <summary>Publishes one rate-limited technical diagnostic event.</summary>
    /// <param name="diagnostic">Diagnostic event.</param>
    private void WriteDiagnostic(TaskbarDiagnosticEvent diagnostic)
    {
        if (_publishDiagnostic is null ||
            (!TaskbarPanelLayout.TraceEnabled && !diagnostic.BypassRateLimit &&
             !_diagnosticLimiter.ShouldWrite(diagnostic.Key, DateTimeOffset.UtcNow))) return;
        _publishDiagnostic(diagnostic);
    }

    /// <summary>Calculates shared content once and updates every renderer.</summary>
    private void UpdateSharedContent() => UpdateSharedContent(out _, out _);

    /// <summary>
    /// Calculates shared content once and updates renderers only when the displayed countdown
    /// second changed or a layout/schedule refresh forced one application.
    /// </summary>
    private void UpdateSharedContent(out TimeSpan contentTime, out TimeSpan applyTime)
    {
        contentTime = TimeSpan.Zero;
        applyTime = TimeSpan.Zero;
        if (_disposed || _renderers.Renderers.Count == 0) return;
        long contentStarted = Stopwatch.GetTimestamp();
        TaskbarPanelContent content = BuildContent(GetLocationNow());
        contentTime = Stopwatch.GetElapsedTime(contentStarted);
        TaskbarContentSignature signature = TaskbarContentSignature.Create(content.IsAvailable,
            content.PrayerLabel, content.LocalTime, content.Remaining, content.IconKey,
            content.AccessibleDescription, content.ShowPrayerTime);
        int opacityPercent = WidgetSettingsLogic.NormalizeOpacityPercent(
            _settings.TaskbarWidgetOpacityPercent);
        if (!_forceContentApply && _lastContentSignature == signature)
        {
            long opacityStarted = Stopwatch.GetTimestamp();
            foreach (TaskbarHostRenderer renderer in _renderers.Renderers)
                renderer.ApplyOpacity(opacityPercent);
            applyTime = Stopwatch.GetElapsedTime(opacityStarted);
            return;
        }
        _forceContentApply = false;
        _lastContentSignature = signature;
        long applyStarted = Stopwatch.GetTimestamp();
        _renderers.UpdateAll(
            () => content,
            (renderer, shared) =>
            {
                renderer.ApplyOpacity(opacityPercent);
                renderer.ApplyContent(shared);
            });
        applyTime = Stopwatch.GetElapsedTime(applyStarted);
    }

    /// <summary>Returns the location-local current time; honors the clock override when set.</summary>
    /// <returns>The location-local current time.</returns>
    private DateTime GetLocationNow() => _clock?.Invoke() ?? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        _timeZoneCache.Resolve(_settings.TimeZoneId, id => PrayerScheduleService.ResolveTimeZone(id ?? string.Empty))).DateTime;

    /// <summary>Builds the shared countdown content for every taskbar renderer.</summary>
    /// <param name="now">Location-local current time.</param>
    /// <returns>The shared content.</returns>
    private TaskbarPanelContent BuildContent(DateTime now)
    {
        if (now.Date != _scheduleDay)
        {
            _schedules.Clear();
            _scheduleDay = now.Date;
        }
        try
        {
            PrayerCountdown? next = PrayerUiLogic.NextPrayerAfter(now, GetSchedule);
            if (next is not PrayerCountdown countdown)
                throw new InvalidOperationException("Jadwal berikutnya belum tersedia.");
            string key = GetSchedule(countdown.LocalTime.Date)
                .FirstOrDefault(entry => entry.Label == countdown.PrayerLabel)?.Key ?? "Fajr";
            string accessibleDescription = PrayerUiLogic.PresentationFor(key, countdown.PrayerLabel).AccessibleDescription;
            return new(true, countdown.PrayerLabel, countdown.LocalTime, countdown.Remaining, key,
                accessibleDescription, TaskbarSmallWidgetLogic.ShowPrayerTime(now));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeZoneNotFoundException or
            InvalidTimeZoneException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            return TaskbarPanelContent.Unavailable;
        }
    }

    /// <summary>Returns the prayer schedule for a date, cached per day.</summary>
    /// <param name="date">The date to get the schedule for.</param>
    /// <returns>The prayer entries for the date.</returns>
    private IReadOnlyList<PrayerEntry> GetSchedule(DateTime date)
    {
        if (!_schedules.TryGetValue(date.Date, out IReadOnlyList<PrayerEntry>? entries))
        {
            entries = _schedule?.Invoke(date.Date) ?? PrayerScheduleService.ForDate(date.Date, _settings);
            _schedules[date.Date] = entries;
        }
        return entries;
    }

    /// <summary>Stops the manager timer and disposes every host-specific renderer.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _renderers.DisposeAll();
    }
}
