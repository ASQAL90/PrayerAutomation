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
    /// <summary>Processes capture scheduling/completion for this host.</summary>
    void Tick();
    /// <summary>Applies a capture snapshot and returns false only when a window operation failed.</summary>
    /// <param name="snapshot">Capture result to apply.</param>
    bool TryApplySnapshot(TaskbarPanelSnapshot snapshot);
    /// <summary>Releases the owned window without disposing host event hooks.</summary>
    void Detach();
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
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private readonly IntPtr _host;
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly Func<IntPtr, Task<TaskbarPanelSnapshot>> _capture;
    private readonly Func<TaskbarAttachFailure, TaskbarPanelSnapshot, bool> _onAttachFailure;
    private readonly Action _onAttached;
    private readonly TaskbarCaptureCoordinator _captureCoordinator = new(TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1));
    private readonly Dispatcher _dispatcher;
    private readonly TaskbarPanelContentVisual _visual;
    private readonly TaskbarPanelLayout.Native.WinEvent _layoutChanged;
    private IntPtr _trackedHost, _eventHook;
    private long _captureVersion;
    private bool _hostGeometryKnown;
    private long _lastLayoutVerifiedTicks;
    private Rect _hostScreenBounds;
    private Size _hostClientSize;
    private int _hostDpi;
    private int _regionWidth, _regionHeight;
    private HwndSource? _source;
    private Task<TaskbarPanelSnapshot>? _captureTask;
    private long _captureStarted;
    private string? _lastStatus;
    private bool _disposed;

    /// <summary>Gets the renderer kind.</summary>
    public TaskbarRendererKind Kind => TaskbarRendererKind.Embedded;
    /// <summary>Gets the handle of the embedded child window, or zero when not attached.</summary>
    public IntPtr PanelHandle => _source?.Handle ?? IntPtr.Zero;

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
        _publishStatus = publishStatus;
        _publishDiagnostic = publishDiagnostic;
        _capture = capture;
        _dispatcher = dispatcher;
        _onAttachFailure = onAttachFailure;
        _onAttached = onAttached;
        _visual = new TaskbarPanelContentVisual(openDetail);
        _layoutChanged = (_, eventId, window, objectId, childId, _, _) =>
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
            _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
            // The child belongs to the taskbar, so subtree relayout must not hide it;
            // actual host destruction or geometry loss is handled by capture verification.
            RequestCapture();
        };
        _visual.ApplyContent(content);
        _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
    }

    /// <summary>Applies shared countdown content to the embedded visual.</summary>
    /// <param name="content">Shared countdown content.</param>
    public void ApplyContent(TaskbarPanelContent content)
    {
        if (_disposed) return;
        _visual.ApplyContent(content);
    }

    /// <summary>Processes capture completion for this host.</summary>
    public void Tick()
    {
        if (_disposed) return;
        if (!TaskbarPanelLayout.Native.IsWindow(_host))
        {
            HidePanel(TaskbarHideReason.HostUnavailable);
            return;
        }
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
        if (!_captureCoordinator.TryStartCapture(DateTimeOffset.UtcNow, out long generation)) return;
        IntPtr own = PanelHandle;
        _captureStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _captureVersion = generation;
        _captureTask = Task.Run(() => _capture(own));
        _ = _captureTask.ContinueWith(completed =>
        {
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
                WriteDiagnostic(TaskbarDiagnosticEvents.Capture(
                    elapsed, timedOut: true, TaskbarCaptureResultDecision.RetainAfterTimeout));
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
        WriteDiagnostic(TaskbarDiagnosticEvents.Capture(captureDuration, timedOut, decision));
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

    /// <summary>Validates and applies one capture snapshot to the embedded child window.</summary>
    /// <param name="snapshot">The capture result to apply.</param>
    private void ApplySnapshot(TaskbarPanelSnapshot snapshot)
    {
        if (_disposed) return;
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
            HidePanel(TaskbarHideReason.PlacementUnavailable);
            Status(snapshot.Message);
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
        if (_regionWidth != desiredWidth || _regionHeight != desiredHeight)
        {
            if (!UpdateRegion(own, desiredWidth, desiredHeight))
            {
                FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
                return;
            }
        }
        // Child coordinates are relative to the taskbar client area; Explorer is never moved.
        if (!TaskbarPanelLayout.Native.SetWindowPos(own, IntPtr.Zero, desiredLeft, desiredTop,
                desiredWidth, desiredHeight, SwpNoZOrder | SwpNoActivate | SwpFrameChanged))
        {
            FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
            return;
        }
        TaskbarPanelLayout.Native.ShowWindow(own, 8); // SW_SHOWNA: no activation.
        if (!HasEmbeddedOwnership(snapshot.Parent) || !IsVerifiedPlacement(snapshot, own))
        {
            FailAttach(ClassifyHostState(snapshot.Parent), snapshot);
            return;
        }
        if (sourceCreated) _onAttached();
        WriteDiagnostic(TaskbarDiagnosticEvents.Layout(TaskbarVisibilityRestoreAction.Reposition));
        Matrix transform = _source.CompositionTarget.TransformFromDevice;
        var size = new Size(slot.Width * transform.M11, slot.Height * transform.M22);
        _visual.ConfigureLayout(snapshot.Vertical, snapshot.Compact);
        _visual.Arrange(size);
        _hostScreenBounds = snapshot.ScreenBounds;
        _hostDpi = snapshot.Dpi;
        _lastLayoutVerifiedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _hostGeometryKnown = TaskbarPanelLayout.Native.GetClientRect(snapshot.Parent, out var hostClient);
        _hostClientSize = new Size(Math.Max(0, hostClient.Right - hostClient.Left),
            Math.Max(0, hostClient.Bottom - hostClient.Top));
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

    /// <summary>Tracks a host window, hooking its WinEvent layout notifications.</summary>
    /// <param name="host">The taskbar host to watch; zero detaches.</param>
    private void WatchHost(IntPtr host)
    {
        if (_trackedHost == host) return;
        _hostGeometryKnown = false;
        RemoveChild();
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        _eventHook = IntPtr.Zero;
        _trackedHost = host;
        if (host == IntPtr.Zero) return;
        TaskbarPanelLayout.Native.GetWindowThreadProcessId(host, out uint process);
        if (process != 0)
        {
            _eventHook = TaskbarPanelLayout.Native.SetWinEventHook(0x8000, 0x800B, IntPtr.Zero,
                _layoutChanged, process, 0, 2);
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
        if (TaskbarPanelLayout.Native.IsWindow(_trackedHost) &&
            _source is not null && HasEmbeddedOwnership(_trackedHost))
        {
            TaskbarPanelLayout.Native.ShowWindow(PanelHandle, 0);
            if (hideReason is TaskbarHideReason reason)
                WriteDiagnostic(TaskbarDiagnosticEvents.Hide(reason));
            return false;
        }
        if (hideReason is TaskbarHideReason releaseReason)
            WriteDiagnostic(TaskbarDiagnosticEvents.Hide(releaseReason));
        RemoveChild();
        return false;
    }

    /// <summary>Releases the embedded surface without disposing host hooks.</summary>
    public void Detach() => RemoveChild();

    /// <summary>Disposes the owned child window and clears root visuals/hooks.</summary>
    private void RemoveChild()
    {
        HwndSource? source = _source;
        _source = null;
        _hostGeometryKnown = false;
        _regionWidth = _regionHeight = 0;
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
        _visual.Detach();
        RemoveChild();
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        _eventHook = _trackedHost = IntPtr.Zero;
    }
}
