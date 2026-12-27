using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>Selects and owns the embedded or overlay renderer for one taskbar host.</summary>
internal sealed class TaskbarHostRenderer : IDisposable
{
    private readonly IntPtr _host;
    private readonly TaskbarHostModeState _modeState;
    private readonly Action _openDetail;
    private readonly Action<string>? _publishStatus;
    private readonly Action<TaskbarDiagnosticEvent>? _publishDiagnostic;
    private readonly Func<IntPtr, Task<TaskbarPanelSnapshot>> _capture;
    private readonly Dispatcher _dispatcher;
    private TaskbarStructureWatch? _structureWatch;
    private ITaskbarHostRenderer? _renderer;
    private TaskbarPanelContent _content;
    private int _opacityPercent = WidgetSettingsLogic.MaximumOpacityPercent;
    private string _textMode = WidgetTextColorLogic.ModeAuto;
    private string _textColor = string.Empty;
    private string _backgroundMode = WidgetTextColorLogic.BackgroundModeTheme;
    private string _backgroundCustomColor = string.Empty;
    private string _backgroundEffect = WidgetColorSettingsLogic.BackgroundEffectAuto;
    private TaskbarUiTimingAccumulator? _timing;
    private TaskbarPanelSnapshot? _lastSnapshot;
    private bool _unsupported;
    private bool _disposed;

    /// <summary>Gets the active renderer kind token, or "none" when no renderer is attached.</summary>
    internal string RendererMode => _renderer?.Kind switch
    {
        TaskbarRendererKind.Overlay => "overlay",
        TaskbarRendererKind.Embedded => "embedded",
        _ => "none"
    };

    /// <summary>Gets or sets the shared UI timing sink forwarded to the active renderer.</summary>
    internal TaskbarUiTimingAccumulator? Timing
    {
        get => _timing;
        set
        {
            _timing = value;
            if (_renderer is not null) _renderer.Timing = value;
        }
    }

    /// <summary>Initializes one host renderer facades with per-host fallback state.</summary>
    /// <param name="host">Taskbar host owned by this renderer.</param>
    /// <param name="hostMode">Configured host mode for this host.</param>
    /// <param name="openDetail">Callback to open the Detail dashboard.</param>
    /// <param name="publishStatus">Optional status message sink.</param>
    /// <param name="publishDiagnostic">Optional technical diagnostic sink.</param>
    /// <param name="capture">Host-specific taskbar capture callback.</param>
    /// <param name="dispatcher">Dispatcher that owns the renderer.</param>
    /// <param name="content">Initial shared countdown content.</param>
    /// <param name="backgroundEffect">Initial configured background effect token.</param>
    internal TaskbarHostRenderer(IntPtr host, TaskbarHostMode hostMode, Action openDetail,
        Action<string>? publishStatus, Action<TaskbarDiagnosticEvent>? publishDiagnostic,
        Func<IntPtr, Task<TaskbarPanelSnapshot>> capture, Dispatcher dispatcher, TaskbarPanelContent content,
        string backgroundEffect = WidgetColorSettingsLogic.BackgroundEffectAuto)
    {
        _host = host;
        _backgroundEffect = WidgetColorSettingsLogic.NormalizeBackgroundEffect(backgroundEffect);
        _modeState = new TaskbarHostModeState(hostMode);
        _modeState.SetAcrylicOverlayPreference(ShouldPreferOverlay(_backgroundEffect));
        _openDetail = openDetail;
        _publishStatus = publishStatus;
        _publishDiagnostic = publishDiagnostic;
        _capture = capture;
        _dispatcher = dispatcher;
        _content = content;
        _structureWatch = TaskbarStructureWatch.TryAttach(host, dispatcher, () =>
        {
            if (_disposed) return;
            _renderer?.NotifyLayoutChanged();
        });
        EnsureRenderer();
    }

    /// <summary>Applies shared countdown content to the active renderer.</summary>
    /// <param name="content">Shared countdown content.</param>
    internal void ApplyContent(TaskbarPanelContent content)
    {
        if (_disposed) return;
        _content = content;
        EnsureRenderer();
        _renderer?.ApplyContent(content);
    }

    /// <summary>Applies the configured panel background opacity to the active renderer.</summary>
    /// <param name="opacityPercent">Background opacity percentage (30..100).</param>
    internal void ApplyOpacity(int opacityPercent)
    {
        if (_disposed) return;
        _opacityPercent = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        _renderer?.ApplyOpacity(_opacityPercent);
    }

    /// <summary>Applies the configured taskbar text color mode to the active renderer.</summary>
    internal void ApplyTextAppearance(string mode, string? customColor)
    {
        if (_disposed) return;
        _textMode = WidgetTextColorLogic.NormalizeMode(mode);
        _textColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        _renderer?.ApplyTextAppearance(_textMode, _textColor);
    }

    /// <summary>Applies the configured taskbar background mode to the active renderer.</summary>
    internal void ApplyBackgroundAppearance(string mode, string? customColor)
    {
        if (_disposed) return;
        _backgroundMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        _backgroundCustomColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        _renderer?.ApplyBackgroundAppearance(_backgroundMode, _backgroundCustomColor);
    }

    /// <summary>Applies the configured taskbar background effect to the active renderer.</summary>
    internal void ApplyBackgroundEffect(string effect)
    {
        if (_disposed) return;
        _backgroundEffect = WidgetColorSettingsLogic.NormalizeBackgroundEffect(effect);
        _modeState.SetAcrylicOverlayPreference(ShouldPreferOverlay(_backgroundEffect));
        EnsureRenderer();
        _renderer?.ApplyBackgroundEffect(_backgroundEffect);
    }

    /// <summary>Processes capture scheduling/completion for the active renderer.</summary>
    internal void Tick()
    {
        if (_disposed) return;
        EnsureRenderer();
        _renderer?.Tick();
    }

    /// <summary>True when the active effect needs the top-level overlay so Windows can render Acrylic blur.</summary>
    private static bool ShouldPreferOverlay(string effect) =>
        WidgetColorSettingsLogic.IsAcrylicActive(effect, WidgetGlassBackdrop.IsAvailable());

    /// <summary>Remembers the latest host snapshot before a renderer switch reuses it immediately.</summary>
    private async Task<TaskbarPanelSnapshot> CaptureTrackedAsync(IntPtr ownChild)
    {
        TaskbarPanelSnapshot snapshot = await _capture(ownChild).ConfigureAwait(false);
        Volatile.Write(ref _lastSnapshot, snapshot);
        return snapshot;
    }

    /// <summary>Creates or replaces the renderer selected by the current per-host policy.</summary>
    private void EnsureRenderer()
    {
        if (_disposed || _unsupported) return;
        TaskbarRendererKind desired = _modeState.DesiredRenderer;
        TaskbarPanelSnapshot? pending = null;
        if (_renderer is not null && _renderer.Kind != desired)
        {
            pending = Volatile.Read(ref _lastSnapshot);
            DisposeRenderer();
        }
        if (_renderer is not null) return;
        if (desired == TaskbarRendererKind.Embedded)
        {
            _renderer = new TaskbarEmbeddedHostRenderer(_host, _openDetail, _publishStatus,
                _publishDiagnostic, CaptureTrackedAsync, _dispatcher, _content, OnEmbeddedAttachFailure, OnEmbeddedAttached)
            {
                Timing = _timing
            };
        }
        else
        {
            _renderer = new TaskbarOverlayHostRenderer(_host, _openDetail, _publishStatus,
                _publishDiagnostic, CaptureTrackedAsync, _dispatcher, _content)
            {
                Timing = _timing
            };
        }
        ITaskbarHostRenderer created = _renderer;
        created.ApplyOpacity(_opacityPercent);
        created.ApplyTextAppearance(_textMode, _textColor);
        created.ApplyBackgroundAppearance(_backgroundMode, _backgroundCustomColor);
        created.ApplyBackgroundEffect(_backgroundEffect);
        if (pending is null) return;
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed && ReferenceEquals(_renderer, created)) created.TryApplySnapshot(pending);
        }));
    }

    /// <summary>Records a verified embedded attachment and clears transient counters.</summary>
    private void OnEmbeddedAttached()
    {
        _modeState.RecordEmbeddedSuccess();
        WriteDiagnostic(TaskbarDiagnosticEvents.HostAttach(TaskbarRendererKind.Embedded, true, "verified"));
    }

    /// <summary>Applies per-host fallback policy after an embedded attachment failure.</summary>
    /// <param name="failure">Failure classification.</param>
    /// <param name="snapshot">Snapshot that failed to embed.</param>
    /// <returns>True when the embedded renderer should retry on the same host.</returns>
    private bool OnEmbeddedAttachFailure(TaskbarAttachFailure failure, TaskbarPanelSnapshot snapshot)
    {
        if (_disposed) return false;
        TaskbarHostAttachDecision decision = _modeState.RecordEmbeddedFailure(failure);
        string reason = failure == TaskbarAttachFailure.Transient ? "transient" : "rejected";
        WriteDiagnostic(TaskbarDiagnosticEvents.HostAttach(TaskbarRendererKind.Embedded, false, reason));
        switch (decision.Action)
        {
            case TaskbarHostAttachAction.RetryEmbedded:
                Status("Panel di dalam taskbar belum dapat dipasang. Mencoba ulang.");
                return true;
            case TaskbarHostAttachAction.FallbackToOverlay:
                WriteDiagnostic(TaskbarDiagnosticEvents.Recovery("embedded-fallback"));
                Status(TaskbarWidgetSupport.EmbeddedFallbackStatus);
                SwitchToOverlay(snapshot);
                return false;
            case TaskbarHostAttachAction.EmbeddedUnsupported:
                WriteDiagnostic(TaskbarDiagnosticEvents.Hide(TaskbarHideReason.EmbeddedUnavailable));
                Status(TaskbarWidgetSupport.EmbeddedUnavailableStatus);
                _unsupported = true;
                DisposeRenderer();
                return false;
            default:
                return false;
        }
    }

    /// <summary>Replaces a failed embedded renderer with the overlay and applies the pending snapshot.</summary>
    /// <param name="snapshot">Snapshot that triggered the fallback.</param>
    private void SwitchToOverlay(TaskbarPanelSnapshot snapshot)
    {
        DisposeRenderer();
        if (_disposed) return;
        var overlay = new TaskbarOverlayHostRenderer(_host, _openDetail, _publishStatus,
            _publishDiagnostic, CaptureTrackedAsync, _dispatcher, _content,
            activeStatus: TaskbarWidgetSupport.EmbeddedFallbackStatus)
        {
            Timing = _timing
        };
        overlay.ApplyOpacity(_opacityPercent);
        overlay.ApplyTextAppearance(_textMode, _textColor);
        overlay.ApplyBackgroundAppearance(_backgroundMode, _backgroundCustomColor);
        overlay.ApplyBackgroundEffect(_backgroundEffect);
        _renderer = overlay;
        if (!overlay.TryApplySnapshot(snapshot) ||
            overlay.PanelHandle == IntPtr.Zero && snapshot.Slot is not null)
        {
            WriteDiagnostic(TaskbarDiagnosticEvents.Hide(TaskbarHideReason.OverlayUnavailable));
            Status(TaskbarWidgetSupport.OverlayUnavailableStatus);
        }
        else
        {
            Status(TaskbarWidgetSupport.EmbeddedFallbackStatus);
        }
    }

    /// <summary>Publishes a status message for this host.</summary>
    /// <param name="text">Status text.</param>
    private void Status(string text) => _publishStatus?.Invoke(text);

    /// <summary>Publishes one technical diagnostic event.</summary>
    /// <param name="diagnostic">Diagnostic event.</param>
    private void WriteDiagnostic(TaskbarDiagnosticEvent diagnostic) => _publishDiagnostic?.Invoke(diagnostic);

    /// <summary>Disposes and clears the active renderer.</summary>
    private void DisposeRenderer()
    {
        ITaskbarHostRenderer? renderer = _renderer;
        _renderer = null;
        renderer?.Dispose();
    }

    /// <summary>Disposes the active renderer and per-host state.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        TaskbarStructureWatch? watch = _structureWatch;
        _structureWatch = null;
        watch?.Dispose();
        DisposeRenderer();
    }
}
