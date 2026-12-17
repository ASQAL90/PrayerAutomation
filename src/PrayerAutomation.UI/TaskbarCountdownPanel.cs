using System.ComponentModel;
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
internal readonly record struct TaskbarPanelContent(
    bool IsAvailable,
    string PrayerLabel,
    DateTime LocalTime,
    TimeSpan Remaining,
    string IconKey,
    string AccessibleDescription)
{
    /// <summary>Gets content used when the schedule cannot be calculated.</summary>
    internal static TaskbarPanelContent Unavailable => new(false, "", default, TimeSpan.Zero, "", "");
}

/// <summary>Owned popup renderer for one Windows taskbar host.</summary>
internal sealed class TaskbarHostRenderer : IDisposable
{
    private const int PopupStyle = unchecked((int)0x90000000);
    private const int NoActivateToolWindow = 0x08000000 | 0x00000080 | 0x00000008;
    private readonly IntPtr _host;
    private readonly Action _openDetail;
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly Func<IntPtr, Task<TaskbarPanelSnapshot>> _capture;
    private readonly TaskbarCaptureCoordinator _captureCoordinator = new(TimeSpan.FromMilliseconds(250));
    private readonly Dispatcher _dispatcher;
    /// <summary>The renderer mode of the panel (always "popup").</summary>
    internal string RendererMode { get; }
    /// <summary>Handle of the owned popup window, or zero when not installed.</summary>
    private IntPtr PanelHandle => _source?.Handle ?? IntPtr.Zero;
    private string _iconKey = "";
    private TaskbarPanelContent _content = TaskbarPanelContent.Unavailable;
    private readonly Border _root;
    private readonly Image _icon;
    private readonly TextBlock _prayer;
    private readonly TextBlock _countdown;
    private readonly Grid _grid;
    private readonly TaskbarPanelLayout.Native.WinEvent _layoutChanged;
    private IntPtr _trackedHost, _eventHook, _foregroundHook;
    private long _captureVersion;
    private bool _vertical, _compact, _layoutConfigured;
    private bool _hostGeometryKnown;
    private long _lastLayoutVerifiedTicks;
    private Rect _hostScreenBounds;
    private Size _hostClientSize;
    private int _hostDpi;
    private HwndSource? _source;
    private Task<TaskbarPanelSnapshot>? _captureTask;
    private long _captureStarted;
    private string? _lastStatus;
    private bool _disposed;

    /// <summary>Initializes one renderer bound to a single taskbar host.</summary>
    /// <param name="host">Taskbar host owned by this renderer.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="publishDiagnostic">Optional technical diagnostic sink.</param>
    /// <param name="capture">Host-specific taskbar capture callback.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="content">Initial shared countdown content.</param>
    internal TaskbarHostRenderer(IntPtr host, Action openDetail, Action<string>? publishStatus,
        Action<TaskbarDiagnosticEvent>? publishDiagnostic,
        Func<IntPtr, Task<TaskbarPanelSnapshot>> capture, Dispatcher dispatcher, TaskbarPanelContent content)
    {
        _host = host;
        _openDetail = openDetail;
        _publishStatus = publishStatus;
        _publishDiagnostic = publishDiagnostic;
        _capture = capture;
        _dispatcher = dispatcher;
        _content = content;
        RendererMode = "popup";
        _icon = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _prayer = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        _countdown = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 16, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        var grid = _grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRowSpan(_icon, 2);
        Grid.SetColumn(_prayer, 1);
        Grid.SetColumn(_countdown, 1);
        Grid.SetRow(_countdown, 1);
        grid.Children.Add(_icon);
        grid.Children.Add(_prayer);
        grid.Children.Add(_countdown);
        _root = new Border { Child = grid, Padding = new Thickness(5, 2, 5, 2), BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true, ToolTip = "Klik untuk membuka jadwal Detail " + AppBranding.DisplayName };
        _root.MouseLeftButtonUp += (_, e) => { if (!_disposed) _openDetail(); e.Handled = true; };
        AutomationProperties.SetAutomationId(_root, "EmbeddedTaskbarMinimalist");
        AutomationProperties.SetAutomationId(_prayer, "EmbeddedTaskbarNextPrayer");
        AutomationProperties.SetAutomationId(_countdown, "EmbeddedTaskbarCountdown");
        _layoutChanged = (_, eventId, window, objectId, childId, _, _) =>
        {
            // WinUI creates descendant HWNDs; their own layout events must not invalidate the taskbar.
            if (window != IntPtr.Zero && PanelHandle != IntPtr.Zero &&
                (window == PanelHandle || TaskbarPanelLayout.Native.IsChild(PanelHandle, window))) return;
            if (eventId == 3) // EVENT_SYSTEM_FOREGROUND: restore the Shell-covered popup without waiting for discovery.
            {
                if (!_disposed && !_dispatcher.HasShutdownStarted && _trackedHost != IntPtr.Zero &&
                    RendererMode == "popup" && TaskbarPanelLayout.Native.IsWindow(window))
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
        };
        ApplyContent(_content);
        _captureCoordinator.NotifyLayoutChanged(DateTimeOffset.UtcNow);
    }

    /// <summary>Applies shared countdown content to this host-specific renderer.</summary>
    /// <param name="content">Shared countdown content.</param>
    internal void ApplyContent(TaskbarPanelContent content)
    {
        if (_disposed) return;
        _content = content;
        ThemePalette palette = ThemeManager.Current;
        _root.Background = ThemeManager.ToBrush(palette.WidgetBackground);
        _root.BorderBrush = ThemeManager.ToBrush(palette.Border);
        _root.CornerRadius = new CornerRadius(Math.Max(0, palette.CornerRadius));
        _prayer.Foreground = ThemeManager.ToBrush(palette.WidgetText);
        _countdown.Foreground = ThemeManager.ToBrush(palette.WidgetText);
        if (!content.IsAvailable)
        {
            _prayer.Text = "Jadwal belum tersedia";
            _countdown.Text = "--:--:--";
            _countdown.Foreground = ThemeManager.ToBrush(palette.ErrorText);
            _icon.Source = null;
            _iconKey = "";
            AutomationProperties.SetName(_icon, "Jadwal sholat belum tersedia");
            AutomationProperties.SetName(_root, $"{_prayer.Text}, {_countdown.Text}; buka jadwal Detail");
            return;
        }
        _prayer.Text = $"{content.PrayerLabel} · {content.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        string remaining = PrayerUiLogic.FormatCountdown(content.Remaining);
        int separator = remaining.LastIndexOf(':');
        _countdown.Text = _vertical && separator > 0
            ? remaining[..separator] + "\n" + remaining[(separator + 1)..] + "s" : remaining;
        _iconKey = content.IconKey;
        _icon.Source = PrayerWidgetIcons.Create(content.IconKey, _prayer.Foreground);
        AutomationProperties.SetName(_icon, content.AccessibleDescription);
        AutomationProperties.SetName(_root, $"{_prayer.Text}, {_countdown.Text}; buka jadwal Detail");
    }

    /// <summary>Processes capture completion for this host.</summary>
    internal void Tick()
    {
        if (_disposed) return;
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
            return;
        }
        try { ApplySnapshot(completed.GetAwaiter().GetResult()); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or COMException or ArgumentException)
        {
            if (!HasUnchangedHostGeometry()) HideForPendingLayout(TaskbarHideReason.CaptureFailed);
            Status("Panel taskbar belum dapat ditampilkan. Taskbar Windows dan konfigurasi tidak diubah.");
        }
    }

    /// <summary>Validates a capture snapshot and installs/moves the owned popup accordingly.</summary>
    /// <param name="snapshot">The capture result to apply.</param>
    private void ApplySnapshot(TaskbarPanelSnapshot snapshot)
    {
        if (_disposed) return;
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
            HidePanel(TaskbarHideReason.PlacementUnavailable);
            Status(snapshot.Message);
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
                _source.RootVisual = _root;
                // Exclude only our independent HWND from fading during another window's Peek.
                if (!HasPopupOwnership(snapshot.Parent)) throw new Win32Exception(Marshal.GetLastWin32Error());
                int excludedFromPeek = 1; // Win32 BOOL, not a one-byte managed bool.
                Marshal.ThrowExceptionForHR(PopupNative.DwmSetWindowAttribute(_source.Handle, 12,
                    ref excludedFromPeek, sizeof(int))); // DWMWA_EXCLUDED_FROM_PEEK
                int transitionsForcedDisabled = 1; // Disable transitions only on our independent popup.
                Marshal.ThrowExceptionForHR(PopupNative.DwmSetWindowAttribute(_source.Handle, 3,
                    ref transitionsForcedDisabled, sizeof(int))); // DWMWA_TRANSITIONS_FORCEDISABLED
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
        WriteDiagnostic(TaskbarDiagnosticEvents.Layout(visibilityAction));

        // Only our HWND moves; neither taskbar nor application buttons are repositioned.
        if (visibilityAction is TaskbarVisibilityRestoreAction.Reposition or TaskbarVisibilityRestoreAction.ShowAndReposition)
        {
            if (!TaskbarPanelLayout.Native.SetWindowPos(own, new IntPtr(-1),
                desiredLeft, desiredTop, desiredWidth, desiredHeight, 0x0010 | 0x0040 | 0x0200) ||
                !HasPopupOwnership(snapshot.Parent))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if (visibilityAction is TaskbarVisibilityRestoreAction.Show or TaskbarVisibilityRestoreAction.ShowAndReposition)
            TaskbarPanelLayout.Native.ShowWindow(own, 8); // SW_SHOWNA: no activation.
        Matrix transform = _source.CompositionTarget.TransformFromDevice;
        var size = new Size(slot.Width * transform.M11, slot.Height * transform.M22);
        _root.Width = size.Width;
        _root.Height = size.Height;
        ConfigureLayout(snapshot.Vertical, snapshot.Compact);
        _root.Measure(size);
        _root.Arrange(new Rect(size));
        _hostScreenBounds = snapshot.ScreenBounds;
        _hostDpi = snapshot.Dpi;
        _lastLayoutVerifiedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _hostGeometryKnown = TaskbarPanelLayout.Native.GetClientRect(snapshot.Parent, out var hostClient);
        _hostClientSize = new Size(Math.Max(0, hostClient.Right - hostClient.Left),
            Math.Max(0, hostClient.Bottom - hostClient.Top));
        _root.UpdateLayout();
        Status(snapshot.Message);
    }

    /// <summary>Reconfigures the grid for vertical/horizontal and compact/full layouts.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact rendering mode.</param>
    private void ConfigureLayout(bool vertical, bool compact)
    {
        bool changed = _vertical != vertical || _compact != compact;
        if (_layoutConfigured && !changed) return;
        _layoutConfigured = true;
        _vertical = vertical;
        _compact = compact;
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = vertical ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        if (!vertical) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < (vertical ? 3 : 2); row++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_icon, 0); Grid.SetRow(_icon, 0); Grid.SetRowSpan(_icon, vertical ? 1 : 2);
        Grid.SetColumn(_prayer, vertical ? 0 : 1); Grid.SetRow(_prayer, vertical ? 1 : 0);
        Grid.SetColumn(_countdown, vertical ? 0 : 1); Grid.SetRow(_countdown, vertical ? 2 : 1);
        _prayer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        _prayer.FontSize = vertical ? 9 : 11;
        _prayer.TextAlignment = _countdown.TextAlignment = TextAlignment.Center;
        _icon.Width = _icon.Height = compact ? 18 : 24;
        _icon.Margin = vertical ? new Thickness(0, 0, 0, 3) : new Thickness(0, 0, 7, 0);
        _countdown.FontSize = vertical ? compact ? 8 : 10 : compact ? 13 : 16;
        _root.Padding = vertical ? new Thickness(3, 2, 3, 2) : new Thickness(5, 2, 5, 2);
        if (changed) ApplyContent(_content);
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
            if (RendererMode == "popup")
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

    /// <summary>Restores the owned popup only when its current visibility is not already valid.</summary>
    /// <returns>True when the popup remains visible.</returns>
    private bool RestorePopupVisibility()
    {
        if (_disposed || RendererMode != "popup" || !HasUnchangedHostGeometry()) return false;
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
            TaskbarPanelLayout.Native.ShowWindow(PanelHandle, 8); // SW_SHOWNA: no activation.
        if (action is TaskbarVisibilityRestoreAction.Reposition or TaskbarVisibilityRestoreAction.ShowAndReposition)
        {
            if (!TaskbarPanelLayout.Native.SetWindowPos(PanelHandle, new IntPtr(-1), 0, 0, 0, 0,
                0x0001 | 0x0002 | 0x0010 | 0x0200)) return false;
        }
        return TaskbarPanelLayout.Native.IsWindowVisible(PanelHandle);
    }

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
        // The renderer keeps its HWND only while the actual host still exists.
        // A lost host/parent still releases the renderer and its resources.
        if (TaskbarPanelLayout.Native.IsWindow(_trackedHost) &&
            _source is not null && HasPopupOwnership(_trackedHost))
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

    /// <summary>Disposes the owned popup window and clears root visuals/hooks.</summary>
    private void RemoveChild()
    {
        HwndSource? source = _source;
        _source = null;
        _hostGeometryKnown = false;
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
        RemoveChild();
        if (_eventHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_eventHook);
        if (_foregroundHook != IntPtr.Zero) TaskbarPanelLayout.Native.UnhookWinEvent(_foregroundHook);
        _eventHook = _foregroundHook = _trackedHost = IntPtr.Zero;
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
    private readonly TaskbarHostStatusState _hostStatusState = new();
    private DateTime _scheduleDay;
    private TaskbarScreenMode _screenMode;
    private bool _disposed;

    /// <summary>Gets the canonical configured host mode for this panel manager.</summary>
    internal string HostModeToken => TaskbarPanelPolicy.NormalizeHostModeToken(_settings.TaskbarWidgetHostMode);
    /// <summary>Gets the renderer mode of the panel (always "popup" until embedded hosting is wired).</summary>
    internal string RendererMode => "popup";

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
        _discoverHosts = discoverHosts ?? TaskbarPanelLayout.DiscoverHosts;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        _renderers = new TaskbarPanelHostRegistry<TaskbarHostRenderer>(
            host => new TaskbarHostRenderer(host, openDetail, publishStatus, WriteDiagnostic,
                capture is null
                    ? ownChild => TaskbarPanelLayout.CaptureHostAsync(host, ownChild)
                    : ownChild => Task.FromResult(capture(ownChild)),
                dispatcher, TaskbarPanelContent.Unavailable),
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
        UpdateSharedContent();
    }

    /// <summary>Applies a new taskbar screen selection without recreating retained host renderers.</summary>
    /// <param name="mode">Requested taskbar screen mode.</param>
    internal void SetScreenMode(TaskbarScreenMode mode)
    {
        if (_disposed || _screenMode == mode) return;
        _screenMode = mode;
        SynchronizeHosts();
        UpdateSharedContent();
    }

    /// <summary>Updates shared content and lets every host-specific renderer capture independently.</summary>
    private void Tick()
    {
        if (_disposed) return;
        try { SynchronizeHosts(); }
        catch (Exception ex) { AppLogger.Write("taskbar.host-discovery", ex); }
        UpdateSharedContent();
        foreach (TaskbarHostRenderer renderer in _renderers.Renderers) renderer.Tick();
    }

    /// <summary>Reconciles renderer instances with the currently accepted taskbar hosts.</summary>
    private void SynchronizeHosts()
    {
        if (_disposed) return;
        IReadOnlyList<TaskbarHostCandidate> hosts = _discoverHosts(_screenMode);
        _renderers.Reconcile(hosts.Select(host => host.Handle).Where(handle => handle != IntPtr.Zero));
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
            !_diagnosticLimiter.ShouldWrite(diagnostic.Key, DateTimeOffset.UtcNow)) return;
        _publishDiagnostic(diagnostic);
    }

    /// <summary>Calculates shared content once and updates every renderer.</summary>
    private void UpdateSharedContent()
    {
        if (_disposed || _renderers.Renderers.Count == 0) return;
        _renderers.UpdateAll(
            () => BuildContent(GetLocationNow()),
            (renderer, content) => renderer.ApplyContent(content));
    }

    /// <summary>Returns the location-local current time; honors the clock override when set.</summary>
    /// <returns>The location-local current time.</returns>
    private DateTime GetLocationNow() => _clock?.Invoke() ?? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        PrayerScheduleService.ResolveTimeZone(_settings.TimeZoneId)).DateTime;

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
                accessibleDescription);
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
