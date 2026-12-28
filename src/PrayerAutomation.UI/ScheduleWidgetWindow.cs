using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;

namespace PrayerAutomation.UI;

/// <summary>Borderless schedule widget window showing prayer times, countdown, and optional marquee; also hosts the taskbar dashboard.</summary>
internal sealed class ScheduleWidgetWindow : Window
{
    private const double MarqueePixelsPerTick = 1.25;
    private const int GwlExStyle = -20;
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const long WsExTransparent = 0x00000020;
    private const long WsExTopmost = 0x00000008;
    private const double AutoHideMarginDips = 6;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private static readonly Color DefaultBackdrop = Color.FromRgb(0xF3, 0xF3, 0xF3);
    private static CultureInfo IndonesianCulture => LocalizationService.CurrentCulture;

    private readonly AppSettings _settings;
    private readonly bool _taskbarDashboard;
    private DesktopWidgetMonitor? _targetMonitor;
    private int _targetLeft;
    private int _targetTop;
    private int _targetWidth;
    private int _targetHeight;
    private bool _hasTargetBounds;
    private bool _allowClose;
    private bool _dashboardPlaced;
    private bool _restoringWindowState;
    private string? _taskbarIconKey;
    private System.Windows.Controls.Image _nextPrayerIcon = null!;
    private (string Mode, string Motion, string Position)? _appearancePreview;
    private bool? _previewAlwaysOnTop;
    private bool? _previewClickThrough;
    private bool? _previewAutoHideOnHover;
    private int? _previewOpacityPercent;
    private string? _previewTextMode;
    private string? _previewTextColor;
    private string? _previewBackgroundMode;
    private string? _previewBackgroundColor;
    private string? _previewBackgroundEffect;
    private Color _sampledBackdrop = DefaultBackdrop;
    private bool _hasSampledBackdrop;
    private WidgetTextColors _activeTextColors = new(Colors.White, Colors.White, Colors.White);
    private Brush _activePrimaryBrush = Brushes.White;
    private Brush _activeSecondaryBrush = Brushes.White;
    private Brush _activeAccentBrush = Brushes.White;
    private bool _autoContrastRefreshPending;
    private bool _autoHidden;
    private bool _glassActive;
    private bool _windowMessageHookInstalled;
    private readonly bool _dwmRoundedGlass;
    private bool _nativeHidden;
    private readonly Dictionary<DateTime, IReadOnlyList<PrayerEntry>> _scheduleCache = new();
    private string? _nextPrayerIconKey;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _marqueeTimer;
    private readonly DispatcherTimer _marqueeStartTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _contrastTimer;
    private Border _frame = null!;
    private System.Windows.Controls.Panel _body = null!;
    private System.Windows.Controls.Panel _schedule = null!;
    private Grid _marqueeHost = null!;
    private TextBlock _marqueeLine = null!;
    private TranslateTransform _marqueeTranslation = null!;
    private TextBlock _clock = null!;
    private TextBlock _date = null!;
    private TextBlock _location = null!;
    private TextBlock _context = null!;
    private TextBlock _nextPrayer = null!;
    private TextBlock _countdown = null!;
    private DateTime _lastScheduleDate = DateTime.MinValue;
    private string _marqueeContent = string.Empty;
    private string _marqueeConfiguredContent = string.Empty;
    private double _marqueeOffset;
    private double _marqueeCycleWidth;
    private long _marqueeCompletedCycles;
    private double _marqueeViewportWidth = double.NaN;
    private bool _marqueeAnimationReady;
    private string? _scheduleError;

    /// <summary>Initializes the desktop schedule widget.</summary>
    /// <param name="settings">Application settings.</param>
    public ScheduleWidgetWindow(AppSettings settings)
        : this(settings, taskbarDashboard: false, targetMonitor: null)
    {
    }

    /// <summary>Initializes the widget on a specific secondary monitor.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="targetMonitor">Monitor that hosts this independent widget window.</param>
    internal ScheduleWidgetWindow(AppSettings settings, DesktopWidgetMonitor targetMonitor)
        : this(settings, taskbarDashboard: false, targetMonitor)
    {
    }

    /// <summary>Initializes the widget as either the desktop widget or the taskbar dashboard detail window.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="taskbarDashboard">True to act as the taskbar dashboard (hidden instead of closed).</param>
    internal ScheduleWidgetWindow(AppSettings settings, bool taskbarDashboard)
        : this(settings, taskbarDashboard, targetMonitor: null)
    {
    }

    /// <summary>Initializes a desktop widget with an explicit effective background effect.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="initialBackgroundEffect">Effective background effect (auto, acrylic, or plain).</param>
    internal ScheduleWidgetWindow(AppSettings settings, string initialBackgroundEffect)
        : this(settings, false, null, initialBackgroundEffect)
    {
    }

    /// <summary>Initializes a secondary-monitor widget with an explicit effective background effect.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="targetMonitor">Monitor that hosts this independent widget window.</param>
    /// <param name="initialBackgroundEffect">Effective background effect (auto, acrylic, or plain).</param>
    internal ScheduleWidgetWindow(AppSettings settings, DesktopWidgetMonitor targetMonitor, string initialBackgroundEffect)
        : this(settings, false, targetMonitor, initialBackgroundEffect)
    {
    }

    /// <summary>Initializes the taskbar dashboard with an explicit effective background effect.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="taskbarDashboard">True to act as the taskbar dashboard (hidden instead of closed).</param>
    /// <param name="initialBackgroundEffect">Effective background effect (auto, acrylic, or plain).</param>
    internal ScheduleWidgetWindow(AppSettings settings, bool taskbarDashboard, string initialBackgroundEffect)
        : this(settings, taskbarDashboard, null, initialBackgroundEffect)
    {
    }

    /// <summary>True when the selected effect cannot use the DWM Acrylic glass surface and needs a layered WPF surface.</summary>
    /// <param name="effect">Background effect token: auto, acrylic, or plain.</param>
    /// <returns>True when the widget window must use AllowsTransparency for per-pixel alpha.</returns>
    internal static bool RequiresLayeredSurface(string? effect)
    {
        if (!WidgetTextColorLogic.WantsAcrylic(effect)) return true;
        if (!WidgetGlassBackdrop.IsAvailable()) return true;
        Version version = Environment.OSVersion.Version;
        return !WidgetGlassLogic.SupportsDwmRoundedGlass(version.Major, version.Minor, version.Build);
    }

    /// <summary>True when this window uses the layered WPF transparency surface instead of DWM Acrylic glass.</summary>
    internal bool UsesLayeredSurface => !_dwmRoundedGlass;

    /// <summary>Initializes the widget with an optional secondary monitor target.</summary>
    /// <param name="settings">Application settings.</param>
    /// <param name="taskbarDashboard">True to act as the taskbar dashboard (hidden instead of closed).</param>
    /// <param name="targetMonitor">Secondary monitor target, or null for the primary desktop path.</param>
    /// <param name="initialBackgroundEffect">Optional effective effect overriding the saved setting at construction.</param>
    private ScheduleWidgetWindow(AppSettings settings, bool taskbarDashboard, DesktopWidgetMonitor? targetMonitor,
        string? initialBackgroundEffect = null)
    {
        _settings = settings;
        _settings.Normalize();
        _taskbarDashboard = taskbarDashboard;
        _targetMonitor = targetMonitor;
        string defaultEffect = taskbarDashboard ? _settings.TaskbarWidgetBackgroundEffect : _settings.WidgetBackgroundEffect;
        _dwmRoundedGlass = !RequiresLayeredSurface(initialBackgroundEffect ?? defaultEffect);
        Title = AppBranding.DisplayName + " — Jadwal";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = !_dwmRoundedGlass;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = !taskbarDashboard;
        if (taskbarDashboard)
        {
            ShowActivated = false;
            WindowState = WindowState.Normal;
        }
        if (targetMonitor is not null)
            ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            ConfigureDwmRoundedGlassSurface();
            EnsureWindowMessageHook(handle);
            ApplyOpacityAndBackdrop();
            ApplyAutoHideVisualState();
            ApplyTargetMonitorBounds();
            EnsureNativeTopmost();
        };
        StateChanged += (_, _) => RestoreFixedPlacementAfterStateChange();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                // A manual hide/show must not leave the widget transparent or click-through.
                SetAutoHidden(false);
                ApplyOpacityAndBackdrop();
                StopVisibleTimers();
                return;
            }
            _clockTimer.Start();
            ApplyOpacityAndBackdrop();
            EnsureNativeTopmost();
            RefreshClockAndCountdown();
            RefreshAutoHide();
            StartAutoContrastTimer();
            QueueAutoContrastRefresh();
            if (!IsMarqueeMode) return;
            if (_marqueeAnimationReady) ConfigureMarquee();
            else _marqueeStartTimer.Start();
        };
        Closing += (_, e) =>
        {
            if (_taskbarDashboard && !_allowClose)
            {
                e.Cancel = true;
                Hide();
            }
        };

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => RefreshClockAndCountdown();
        _marqueeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _marqueeTimer.Tick += (_, _) => AdvanceMarquee();
        _marqueeStartTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _marqueeStartTimer.Tick += (_, _) =>
        {
            _marqueeStartTimer.Stop();
            _marqueeAnimationReady = true;
            ConfigureMarquee(force: true);
        };
        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _autoHideTimer.Tick += (_, _) => UpdateAutoHide();
        _contrastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _contrastTimer.Tick += (_, _) => RefreshAutoContrast();
        Closed += (_, _) => StopVisibleTimers();

        RefreshSchedule();
    }

    /// <summary>Stops every timer that only serves a visible widget window.</summary>
    private void StopVisibleTimers()
    {
        _clockTimer.Stop();
        _marqueeTimer.Stop();
        _marqueeStartTimer.Stop();
        _autoHideTimer.Stop();
        _contrastTimer.Stop();
    }

    /// <summary>Raised when the user asks to hide the desktop widget from its close button.</summary>
    internal event Action? HideRequested;

    /// <summary>Gets the device name of the secondary monitor targeted by this window, or null for the primary window.</summary>
    internal string? TargetMonitorDeviceName => _targetMonitor?.DeviceName;

    /// <summary>Effective display mode, honoring an active preview and the taskbar dashboard flag.</summary>
    private string Mode => _taskbarDashboard ? "detail" : WidgetSettingsLogic.NormalizeMode(_appearancePreview?.Mode ?? _settings.WidgetMode);

    /// <summary>Moves this widget window to a changed work area on its assigned monitor.</summary>
    /// <param name="monitor">Latest monitor bounds and scale.</param>
    internal void UpdateTargetMonitor(DesktopWidgetMonitor monitor)
    {
        if (_taskbarDashboard) return;
        _targetMonitor = monitor;
        ApplyPlacement(RequestedWidth(Mode), RequestedHeight(Mode));
    }

    /// <summary>Allows closing (even for the taskbar dashboard) and closes the window.</summary>
    internal void ClosePermanently()
    {
        _allowClose = true;
        Close();
    }
    /// <summary>Effective motion, honoring an active preview over saved settings.</summary>
    private string Motion => _appearancePreview?.Motion ?? _settings.WidgetMotion;
    /// <summary>Effective position, honoring an active preview over saved settings.</summary>
    private string Position => _appearancePreview?.Position ?? _settings.WidgetPosition;
    /// <summary>True when the effective mode is "essential".</summary>
    private bool IsEssentialMode => Mode == "essential";
    /// <summary>True when essential mode uses the marquee motion.</summary>
    private bool IsMarqueeMode => IsEssentialMode && string.Equals(Motion, "marquee", StringComparison.OrdinalIgnoreCase);
    /// <summary>True when the effective mode is "minimalist".</summary>
    private bool IsMinimalistMode => Mode == "minimalist";
    /// <summary>True when the effective mode is "detail".</summary>
    private bool IsDetailMode => Mode == "detail";
    /// <summary>True when clicks should pass through the desktop widget to the window below it.</summary>
    private bool ClickThrough => !_taskbarDashboard && (_previewClickThrough ?? _settings.WidgetClickThrough);
    /// <summary>True when the thin Essential/Minimalist widget hides while the cursor is near it.</summary>
    private bool AutoHideOnHover => !_taskbarDashboard && !IsDetailMode &&
        (_previewAutoHideOnHover ?? _settings.WidgetAutoHideOnHover);
    /// <summary>True when the desktop widget close button is usable; hidden for click-through or hover auto-hide.</summary>
    private bool ShowCloseButton => _taskbarDashboard || (!ClickThrough && !AutoHideOnHover);
    /// <summary>Effective desktop widget background opacity percentage.</summary>
    private int WidgetOpacityPercent => _taskbarDashboard
        ? WidgetSettingsLogic.NormalizeOpacityPercent(_previewOpacityPercent ?? _settings.TaskbarWidgetOpacityPercent)
        : WidgetSettingsLogic.NormalizeOpacityPercent(_previewOpacityPercent ?? _settings.WidgetOpacityPercent);
    private string EffectiveTextMode => _previewTextMode ??
        (_taskbarDashboard ? _settings.TaskbarWidgetTextMode : _settings.WidgetTextMode);
    private string EffectiveTextCustomColor => _previewTextColor ??
        (_taskbarDashboard ? _settings.TaskbarWidgetTextColor : _settings.WidgetTextColor);
    private string EffectiveBackgroundMode => _previewBackgroundMode ??
        (_taskbarDashboard ? _settings.TaskbarWidgetBackgroundMode : _settings.WidgetBackgroundMode);
    private string EffectiveBackgroundCustomColor => _previewBackgroundColor ??
        (_taskbarDashboard ? _settings.TaskbarWidgetBackgroundColor : _settings.WidgetBackgroundColor);
    private string EffectiveBackgroundEffect => _previewBackgroundEffect ??
        (_taskbarDashboard ? _settings.TaskbarWidgetBackgroundEffect : _settings.WidgetBackgroundEffect);
    private Color ResolveActiveBackgroundColor() => WidgetTextColorLogic.ResolveBackgroundColor(
        EffectiveBackgroundMode, EffectiveBackgroundCustomColor, ThemeManager.Current.WidgetBackground);
    private bool UseThemeTextColors =>
        WidgetTextColorLogic.NormalizeMode(EffectiveTextMode) == WidgetTextColorLogic.ModeTheme;

    /// <summary>Stores background color preview fields without rebuilding the widget yet.</summary>
    internal void SetBackgroundColorPreviewState(string mode, string? customColor)
    {
        _previewBackgroundMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        _previewBackgroundColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
    }

    /// <summary>Applies a transient or taskbar dashboard background color without changing saved settings.</summary>
    internal void ApplyBackgroundColorAppearance(string mode, string? customColor)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_previewBackgroundMode == normalizedMode && _previewBackgroundColor == normalizedColor && _frame is not null) return;
        _previewBackgroundMode = normalizedMode;
        _previewBackgroundColor = normalizedColor;
        if (_frame is null) return;
        RefreshSchedule();
        StartAutoContrastTimer();
        QueueAutoContrastRefresh();
    }

    /// <summary>Stores the background effect preview without rebuilding the widget yet.</summary>
    internal void SetBackgroundEffectPreviewState(string effect)
    {
        _previewBackgroundEffect = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
    }

    /// <summary>Applies a transient or taskbar dashboard background effect without saving settings.</summary>
    internal void ApplyBackgroundEffectAppearance(string effect)
    {
        string normalized = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
        if (_previewBackgroundEffect == normalized && _frame is not null) return;
        _previewBackgroundEffect = normalized;
        if (_frame is null) return;
        ApplyOpacityAndBackdrop();
        RefreshAutoContrast(force: true);
    }

    /// <summary>Stores text color preview fields without rebuilding the widget yet.</summary>
    internal void SetTextColorPreviewState(string mode, string? customColor)
    {
        _previewTextMode = WidgetTextColorLogic.NormalizeMode(mode);
        _previewTextColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
    }

    /// <summary>Applies a transient or taskbar dashboard text color without changing saved settings.</summary>
    internal void ApplyTextColorAppearance(string mode, string? customColor)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(customColor);
        if (_previewTextMode == normalizedMode && _previewTextColor == normalizedColor && _frame is not null) return;
        _previewTextMode = normalizedMode;
        _previewTextColor = normalizedColor;
        if (_frame is null) return;
        RefreshScheduleForTextChange();
    }

    private void RefreshScheduleForTextChange()
    {
        RefreshSchedule();
        StartAutoContrastTimer();
        QueueAutoContrastRefresh();
    }

    private void StartAutoContrastTimer()
    {
        if (IsVisible && !_autoHidden &&
            WidgetTextColorLogic.NormalizeMode(EffectiveTextMode) == WidgetTextColorLogic.ModeAuto)
            _contrastTimer.Start();
        else
            _contrastTimer.Stop();
    }

    private void QueueAutoContrastRefresh()
    {
        if (_autoContrastRefreshPending || !IsVisible || _autoHidden ||
            WidgetTextColorLogic.NormalizeMode(EffectiveTextMode) != WidgetTextColorLogic.ModeAuto) return;
        _autoContrastRefreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _autoContrastRefreshPending = false;
            RefreshAutoContrast(force: true);
        }));
    }

    private WidgetTextColors ResolveActiveTextColors()
    {
        ThemePalette palette = ThemeManager.Current;
        Color tint = ResolveActiveBackgroundColor();
        Color backdrop = _hasSampledBackdrop
            ? _sampledBackdrop
            : WidgetTextColorLogic.FallbackBackdropColor(_taskbarDashboard,
                WidgetBackgroundSampler.IsSystemDarkTheme(_taskbarDashboard));
        Color effective = WidgetTextColorLogic.EffectiveBackground(tint, backdrop, WidgetOpacityPercent,
            _dwmRoundedGlass && _glassActive);
        return WidgetTextColorLogic.Resolve(EffectiveTextMode, EffectiveTextCustomColor, effective, palette);
    }

    private static Brush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void ApplyResolvedTextColors()
    {
        _activeTextColors = ResolveActiveTextColors();
        _activePrimaryBrush = FrozenBrush(_activeTextColors.Primary);
        _activeSecondaryBrush = FrozenBrush(_activeTextColors.Secondary);
        _activeAccentBrush = FrozenBrush(_activeTextColors.Accent);
    }

    private void RefreshAutoContrast(bool force = false, bool reuseBackdrop = false)
    {
        if (!IsVisible || _autoHidden ||
            WidgetTextColorLogic.NormalizeMode(EffectiveTextMode) != WidgetTextColorLogic.ModeAuto)
            return;
        if (!reuseBackdrop || !_hasSampledBackdrop)
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            Color sampled = WidgetBackgroundSampler.SampleOrFallback(handle, excludeWindow: true, taskbar: _taskbarDashboard);
            bool backdropChanged = !_hasSampledBackdrop || sampled != _sampledBackdrop;
            _sampledBackdrop = sampled;
            _hasSampledBackdrop = true;
            if (!force && !backdropChanged) return;
        }
        WidgetTextColors resolved = ResolveActiveTextColors();
        if (!force && resolved == _activeTextColors) return;
        if (_frame is not null) RefreshSchedule();
    }

    /// <summary>Applies a transient appearance preview without saving settings.</summary>
    /// <param name="mode">Mode to preview.</param>
    /// <param name="motion">Motion to preview.</param>
    /// <param name="position">Position to preview.</param>
    /// <param name="alwaysOnTop">Whether the previewed widget should stay above other windows.</param>
    /// <param name="clickThrough">Whether clicks pass through the previewed widget.</param>
    /// <param name="autoHideOnHover">Whether the previewed widget hides while the cursor is near it.</param>
    /// <param name="opacityPercent">Widget background opacity percentage (30..100).</param>
    internal void ApplyAppearancePreview(string mode, string motion, string position, bool alwaysOnTop,
        bool clickThrough, bool autoHideOnHover, int opacityPercent, bool forceRefresh = false)
    {
        (string Mode, string Motion, string Position) appearance = (
            WidgetSettingsLogic.NormalizeMode(mode),
            WidgetSettingsLogic.NormalizeMotion(motion, legacyMinimalMode: false),
            WidgetSettingsLogic.NormalizePosition(position));
        int normalizedOpacity = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        bool onlyOpacityChanged = !forceRefresh &&
            _appearancePreview == appearance &&
            _previewAlwaysOnTop == alwaysOnTop &&
            _previewClickThrough == clickThrough &&
            _previewAutoHideOnHover == autoHideOnHover &&
            _previewOpacityPercent != normalizedOpacity;
        _appearancePreview = appearance;
        _previewAlwaysOnTop = alwaysOnTop;
        _previewClickThrough = clickThrough;
        _previewAutoHideOnHover = autoHideOnHover;
        _previewOpacityPercent = normalizedOpacity;
        if (onlyOpacityChanged)
        {
            ApplyOpacityAndBackdrop();
            RefreshAutoContrast(force: true, reuseBackdrop: true);
            return;
        }
        RefreshSchedule();
        StartAutoContrastTimer();
        QueueAutoContrastRefresh();
    }

    /// <summary>Clears any active appearance preview and refreshes the schedule.</summary>
    internal void ClearAppearancePreview()
    {
        if (_appearancePreview is null && _previewAlwaysOnTop is null && _previewClickThrough is null &&
            _previewAutoHideOnHover is null && _previewOpacityPercent is null &&
            _previewTextMode is null && _previewTextColor is null &&
            _previewBackgroundMode is null && _previewBackgroundColor is null &&
            _previewBackgroundEffect is null) return;
        _appearancePreview = null;
        _previewAlwaysOnTop = null;
        _previewClickThrough = null;
        _previewAutoHideOnHover = null;
        _previewOpacityPercent = null;
        _previewTextMode = null;
        _previewTextColor = null;
        _previewBackgroundMode = null;
        _previewBackgroundColor = null;
        _previewBackgroundEffect = null;
        RefreshSchedule();
        StartAutoContrastTimer();
        QueueAutoContrastRefresh();
    }

    /// <summary>Applies a taskbar opacity preview to the taskbar dashboard without rebuilding it.</summary>
    /// <param name="opacityPercent">Widget background opacity percentage (30..100).</param>
    internal void ApplyTaskbarOpacityPreview(int opacityPercent)
    {
        if (!_taskbarDashboard) return;
        int normalized = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        if (_previewOpacityPercent == normalized) return;
        _previewOpacityPercent = normalized;
        if (_frame is not null)
        {
            ApplyOpacityAndBackdrop();
            RefreshAutoContrast(force: true, reuseBackdrop: true);
        }
    }

    /// <summary>Rebuilds the layout and re-renders the schedule from settings.</summary>
    public void RefreshSchedule()
    {
        DateTime now = GetLocationNow();
        _lastScheduleDate = now.Date;
        _scheduleCache.Clear();
        if (_taskbarDashboard) _taskbarIconKey = null;
        _nextPrayerIconKey = null;
        _scheduleError = null;
        _marqueeTimer.Stop();
        _marqueeStartTimer.Stop();
        _marqueeContent = string.Empty;
        _marqueeConfiguredContent = string.Empty;
        _marqueeOffset = 0;
        _marqueeCycleWidth = 0;
        _marqueeCompletedCycles = 0;
        _marqueeViewportWidth = double.NaN;
        _marqueeAnimationReady = false;

        BuildLayout();
        RefreshClockAndDate(now);

        try
        {
            IReadOnlyList<PrayerEntry> entries = GetScheduleForDate(now.Date);
            if (IsEssentialMode)
                RenderEssentialSchedule(entries);
            else if (IsMinimalistMode)
                RenderMinimalistSchedule();
            else
                RenderDetailSchedule(entries);

            if (!IsEssentialMode)
                UpdateCountdown(now);
        }
        catch (Exception ex) when (IsScheduleFailure(ex))
        {
            RecordScheduleFailure("widget.schedule", ex);
            ShowScheduleError();
        }
    }

    /// <summary>Builds the visual tree for the current mode, including marquee, clock, and schedule areas.</summary>
    private void BuildLayout()
    {
        ApplyResolvedTextColors();
        ThemePalette palette = ThemeManager.Current;
        string mode = Mode;
        double requestedWidth = RequestedWidth(mode);
        double requestedHeight = RequestedHeight(mode);

        if (_taskbarDashboard)
        {
            requestedWidth = _dashboardPlaced ? Width : 440;
            requestedHeight = _dashboardPlaced ? Height : 300;
        }
        // Every widget window is a fixed-size panel. A window that was snapped or
        // maximized by Windows must return to Normal before its size is assigned,
        // otherwise Width/Height are ignored and the panel stays full-screen.
        MinWidth = 0;
        MinHeight = 0;
        if (WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;
        ResizeMode = ResizeMode.NoResize;
        bool alwaysOnTop = _previewAlwaysOnTop ?? _settings.WidgetAlwaysOnTop;
        Topmost = !_taskbarDashboard && alwaysOnTop;
        Width = requestedWidth;
        Height = requestedHeight;
        Background = System.Windows.Media.Brushes.Transparent;

        _frame = new Border
        {
            Background = ApplyFrameOpacity(FrozenBrush(ResolveActiveBackgroundColor())),
            BorderBrush = ThemeManager.ToBrush(palette.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(WidgetGlassLogic.EffectiveCornerRadiusDip(
                palette.CornerRadius, _dwmRoundedGlass)),
            Padding = IsEssentialMode || IsMinimalistMode ? new Thickness(9, 2, 9, 2) : new Thickness(8, 8, 8, 2),
            SnapsToDevicePixels = true
        };
        ApplyDwmCornerPreference(new WindowInteropHelper(this).Handle);

        var host = new Grid();
        host.ColumnDefinitions.Add(new ColumnDefinition());
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _body = IsEssentialMode || IsMinimalistMode
            ? new Grid { VerticalAlignment = VerticalAlignment.Center }
            : new StackPanel
            {
                Orientation = IsDetailMode ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
        AutomationProperties.SetAutomationId(_body, $"ScheduleWidgetContent_{mode}");
        host.Children.Add(_body);

        var hideButton = new Button
        {
            Content = "×",
            ToolTip = _taskbarDashboard ? "Sembunyikan dashboard; panel taskbar tetap berjalan" : "Sembunyikan widget",
            MinWidth = 28,
            MinHeight = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(IsDetailMode ? 2 : 6, 0, 0, 0),
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = _activeSecondaryBrush,
            BorderThickness = new Thickness(0),
            Template = CreateFlatCloseButtonTemplate(),
            Visibility = ShowCloseButton ? Visibility.Visible : Visibility.Collapsed,
            VerticalAlignment = IsDetailMode ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        AutomationProperties.SetName(hideButton, "Sembunyikan widget jadwal");
        hideButton.Click += (_, _) =>
        {
            if (HideRequested is not null)
                HideRequested();
            else
                Hide();
        };
        Grid.SetColumn(hideButton, 1);
        host.Children.Add(hideButton);

        _schedule = IsEssentialMode
            ? new Grid { VerticalAlignment = VerticalAlignment.Center }
            : new StackPanel
            {
                Orientation = IsDetailMode ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
        AutomationProperties.SetAutomationId(_schedule, "ScheduleWidgetSchedule");
        _marqueeHost = new Grid { ClipToBounds = true, Height = 26, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(_marqueeHost, "EssentialMarqueeViewport");
        _marqueeLine = new TextBlock
        {
            FontSize = Width < 520 ? 11 : 12,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Foreground = _activePrimaryBrush
        };
        _marqueeTranslation = new TranslateTransform();
        _marqueeLine.RenderTransform = _marqueeTranslation;
        AutomationProperties.SetAutomationId(_marqueeLine, "EssentialMarqueeText");
        // Measure the complete line before applying the viewport clip.
        // A direct Grid child receives a layout clip that moves with the text.
        var marqueeTrack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        marqueeTrack.Children.Add(_marqueeLine);
        _marqueeHost.Children.Add(marqueeTrack);
        _marqueeHost.SizeChanged += (_, _) => ConfigureMarquee(force: true);

        _clock = new TextBlock
        {
            FontSize = 25,
            FontWeight = FontWeights.SemiBold,
            Foreground = _activePrimaryBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        _date = new TextBlock
        {
            FontSize = 11,
            Foreground = _activeSecondaryBrush,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _location = new TextBlock
        {
            FontSize = 11,
            Foreground = _activeSecondaryBrush,
            Margin = new Thickness(0, 3, 0, 0)
        };
        _context = new TextBlock
        {
            FontSize = 10,
            Foreground = _activeSecondaryBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 5)
        };
        _nextPrayer = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = _activePrimaryBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        _countdown = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = _activeAccentBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = IsDetailMode ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Margin = new Thickness(IsDetailMode ? 0 : 14, IsDetailMode ? 4 : 0, 0, 0)
        };

        if (IsEssentialMode)
        {
            _body.Children.Add(_schedule);
        }
        else if (IsMinimalistMode)
        {
            _nextPrayerIcon = new System.Windows.Controls.Image
            {
                Width = 18, Height = 18, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
            };
            var minimalistGrid = (Grid)_body;
            minimalistGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            minimalistGrid.ColumnDefinitions.Add(new ColumnDefinition());
            minimalistGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_nextPrayerIcon, 0);
            Grid.SetColumn(_nextPrayer, 1);
            Grid.SetColumn(_countdown, 2);
            AutomationProperties.SetAutomationId(_nextPrayerIcon, "MinimalistNextPrayerIcon");
            _body.Children.Add(_nextPrayerIcon);
            _countdown.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
            AutomationProperties.SetAutomationId(_nextPrayer, "MinimalistNextPrayer");
            AutomationProperties.SetAutomationId(_countdown, "MinimalistCountdown");
            _body.Children.Add(_nextPrayer);
            _body.Children.Add(_countdown);
        }
        else
        {
            var clockAndDate = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            clockAndDate.ColumnDefinitions.Add(new ColumnDefinition());
            clockAndDate.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            clockAndDate.Children.Add(_clock);
            Grid.SetColumn(_date, 1);
            clockAndDate.Children.Add(_date);
            _body.Children.Add(clockAndDate);
            _location.Text = _settings.LocationName;
            _body.Children.Add(_location);
            _context.Text = $"{_settings.TimeZoneId} · {_settings.CalculationStandard}";
            _body.Children.Add(_context);
            _body.Children.Add(_countdown);
            _body.Children.Add(new TextBlock
            {
                Text = "JADWAL HARI INI",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = _activeSecondaryBrush,
                Margin = new Thickness(0, 9, 0, 4)
            });
            _body.Children.Add(_schedule);
        }

        _frame.Child = IsDetailMode
            ? new ScrollViewer
            {
                Content = host,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            }
            : host;
        Content = _frame;
        _frame.MouseLeftButtonDown += (_, e) =>
        {
            if (ClickThrough || _autoHidden) return;
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            {
                DragMove();
                e.Handled = true;
            }
        };
        ApplyPlacement(requestedWidth, requestedHeight);
        ApplyOpacityAndBackdrop();
        RefreshAutoHide();
        ApplyClickThrough();
        EnsureNativeTopmost();
    }

    /// <summary>Starts or stops cursor polling based on the effective auto-hide option.</summary>
    private void RefreshAutoHide()
    {
        if (AutoHideOnHover)
        {
            if (IsVisible && !_autoHideTimer.IsEnabled) _autoHideTimer.Start();
            return;
        }
        _autoHideTimer.Stop();
        SetAutoHidden(false);
    }

    /// <summary>Hides the widget when the cursor is inside its bounds and restores it after the cursor leaves.</summary>
    private void UpdateAutoHide()
    {
        if (!IsVisible || !AutoHideOnHover)
        {
            if (_autoHidden) SetAutoHidden(false);
            return;
        }
        SetAutoHidden(CursorIsNearWidget());
    }

    /// <summary>Checks the global cursor position against the widget's physical screen bounds.</summary>
    /// <returns>True when the cursor is inside the widget plus a small margin.</returns>
    private bool CursorIsNearWidget()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !GetCursorPos(out NativePoint cursor) ||
            !GetWindowRect(handle, out NativeRect bounds)) return false;
        double margin = AutoHideMarginDips * VisualTreeHelper.GetDpi(this).DpiScaleX;
        return cursor.X >= bounds.Left - margin && cursor.X <= bounds.Right + margin &&
            cursor.Y >= bounds.Top - margin && cursor.Y <= bounds.Bottom + margin;
    }

    /// <summary>Applies the auto-hidden state: invisible and temporarily click-through.</summary>
    /// <param name="hidden">True to hide the widget until the cursor moves away.</param>
    private void SetAutoHidden(bool hidden)
    {
        if (_autoHidden == hidden) return;
        _autoHidden = hidden;
        ApplyAutoHideVisualState();
        StartAutoContrastTimer();
        if (hidden) return;
        QueueAutoContrastRefresh();
        EnsureNativeTopmost();
    }

    /// <summary>Applies the configured background opacity without changing window-wide auto-hide opacity.</summary>
    /// <param name="brush">Base widget background brush.</param>
    /// <returns>The brush with the effective opacity applied.</returns>
    private Brush ApplyFrameOpacity(Brush brush)
    {
        int percent = WidgetOpacityPercent;
        double opacity = WidgetSettingsLogic.OpacityFromPercent(percent);
        if (opacity >= 1d) return brush;
        if (opacity <= 0d) return System.Windows.Media.Brushes.Transparent;
        if (brush is SolidColorBrush solid)
        {
            var faded = new SolidColorBrush(solid.Color) { Opacity = opacity };
            faded.Freeze();
            return faded;
        }
        Brush clone = brush.Clone();
        clone.Opacity = opacity;
        if (clone.CanFreeze) clone.Freeze();
        return clone;
    }

    /// <summary>Prepares a non-layered window so Windows 11 DWM can clip the Acrylic backdrop to
    /// rounded corners. A per-pixel-alpha layered WPF window ignores both window regions and DWM
    /// rounding, which left a square Acrylic box behind the rounded frame.</summary>
    private void ConfigureDwmRoundedGlassSurface()
    {
        if (!_dwmRoundedGlass) return;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        if (HwndSource.FromHwnd(handle) is { CompositionTarget: { } target })
            target.BackgroundColor = Colors.Transparent;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });
        ApplyDwmCornerPreference(handle);
    }

    /// <summary>Applies the DWM frame attributes that match the current theme: clears the
    /// DWM-drawn border so only the WPF frame is visible, then matches the corner rounding.</summary>
    private void ApplyDwmCornerPreference(IntPtr handle)
    {
        if (!_dwmRoundedGlass || handle == IntPtr.Zero) return;
        WidgetGlassBackdrop.TryClearDwmBorder(handle);
        WidgetGlassBackdrop.TrySetDwmCornerPreference(handle,
            WidgetGlassLogic.DwmCornerPreferenceFor(ThemeManager.Current.CornerRadius));
    }

    /// <summary>Applies Acrylic glass or the plain translucent fallback and refreshes window opacity.
    /// On Windows 11 the Acrylic backdrop is clipped by DWM rounded corners and the native window is
    /// hidden on auto-hide; on older systems the layered WPF rounded fallback is used.</summary>
    private void ApplyOpacityAndBackdrop()
    {
        int percent = WidgetOpacityPercent;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (_dwmRoundedGlass && IsVisible && _autoHidden)
        {
            if (!_nativeHidden && handle != IntPtr.Zero)
            {
                ShowWindow(handle, SwHide);
                _nativeHidden = true;
            }
            ApplyWindowOpacity();
            return;
        }
        if (_dwmRoundedGlass && _nativeHidden && IsVisible)
        {
            if (handle != IntPtr.Zero)
            {
                ShowWindow(handle, SwShowNoActivate);
                _frame?.InvalidateVisual();
            }
            _nativeHidden = false;
        }
        bool wantsAcrylic = WidgetTextColorLogic.WantsAcrylic(EffectiveBackgroundEffect);
        bool glass = _dwmRoundedGlass && IsVisible && !_autoHidden && handle != IntPtr.Zero &&
            wantsAcrylic && WidgetGlassBackdrop.TryApply(handle, ResolveActiveBackgroundColor(), percent);
        if (!glass && _glassActive && handle != IntPtr.Zero)
            WidgetGlassBackdrop.Clear(handle);
        _glassActive = glass;
        _frame.Background = glass
            ? System.Windows.Media.Brushes.Transparent
            : ApplyFrameOpacity(FrozenBrush(ResolveActiveBackgroundColor()));
        if (!glass) _frame.InvalidateVisual();
        ApplyWindowOpacity();
        WidgetGlassBackdrop.FlushComposition();
    }

    /// <summary>Keeps the window and its text fully opaque while only the background responds to the opacity slider; auto-hide stays fully transparent in the layered fallback.</summary>
    private void ApplyWindowOpacity()
    {
        Opacity = _autoHidden && !_dwmRoundedGlass ? 0 : 1;
    }

    /// <summary>Applies opacity, backdrop visibility, hit testing, and click-through for the current auto-hide state.</summary>
    private void ApplyAutoHideVisualState()
    {
        ApplyOpacityAndBackdrop();
        IsHitTestVisible = !_autoHidden;
        ApplyClickThrough();
    }

    /// <summary>Installs the hit-test hook once after the window handle exists.</summary>
    private void EnsureWindowMessageHook(IntPtr handle)
    {
        if (_windowMessageHookInstalled || handle == IntPtr.Zero) return;
        HwndSource? source = HwndSource.FromHwnd(handle) ?? PresentationSource.FromVisual(this) as HwndSource;
        if (source is null) return;
        source.AddHook(WidgetWindowMessage);
        _windowMessageHookInstalled = true;
    }

    /// <summary>Lets non-layered DWM glass windows pass hit tests through while click-through or auto-hidden.</summary>
    private IntPtr WidgetWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmNcHitTest && (ClickThrough || _autoHidden))
        {
            handled = true;
            return new IntPtr(HtTransparent);
        }
        return IntPtr.Zero;
    }

    /// <summary>Adds or removes WS_EX_TRANSPARENT so clicks pass through the widget without changing its appearance.</summary>
    private void ApplyClickThrough()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        EnsureWindowMessageHook(handle);
        long style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        bool passThrough = ClickThrough || _autoHidden;
        long updated = passThrough ? style | WsExTransparent : style & ~WsExTransparent;
        if (updated == style) return;
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(updated));
    }

    /// <summary>Reasserts the native WS_EX_TOPMOST flag when Windows removed it while the widget
    /// should stay above other windows. The WPF Topmost property alone does not restore the flag.</summary>
    private void EnsureNativeTopmost()
    {
        if (_taskbarDashboard || !IsVisible || _autoHidden || _nativeHidden || !Topmost) return;
        bool alwaysOnTop = _previewAlwaysOnTop ?? _settings.WidgetAlwaysOnTop;
        if (!alwaysOnTop) return;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        long style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        if ((style & WsExTopmost) != 0) return;
        SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>Reads a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
    /// <param name="window">Target window handle.</param>
    /// <param name="index">GWL_* index.</param>
    /// <returns>The attribute value.</returns>
    private static IntPtr GetWindowLongPtr(IntPtr window, int index) => IntPtr.Size == 8
        ? GetWindowLongPtr64(window, index) : new IntPtr(GetWindowLong32(window, index));

    /// <summary>Writes a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
    /// <param name="window">Target window handle.</param>
    /// <param name="index">GWL_* index.</param>
    /// <param name="value">The new attribute value.</param>
    /// <returns>The previous attribute value.</returns>
    private static IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value) => IntPtr.Size == 8
        ? SetWindowLongPtr64(window, index, value) : new IntPtr(SetWindowLong32(window, index, value.ToInt32()));

    /// <summary>Reads a 64-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

    /// <summary>Reads a 32-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr window, int index);

    /// <summary>Writes a 64-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr value);

    /// <summary>Writes a 32-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr window, int index, int value);

    /// <summary>Native cursor coordinates used by GetCursorPos.</summary>
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint
    {
        public int X, Y;
    }

    /// <summary>Native window bounds in physical screen pixels.</summary>
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>Reads the current cursor position in physical screen pixels.</summary>
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>Reads the window rectangle in physical screen pixels.</summary>
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

    /// <summary>Shows or hides the native window without activating it.</summary>
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    /// <summary>Moves and sizes a window in physical screen pixels without changing activation or z-order.</summary>
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    /// <summary>Positions the window on the work area according to mode, dashboard flag, and configured position.</summary>
    /// <param name="requestedWidth">Requested width before placement adjustment.</param>
    /// <param name="requestedHeight">Requested height before placement adjustment.</param>
    private void ApplyPlacement(double requestedWidth, double requestedHeight)
    {
        Rect workArea = SystemParameters.WorkArea;
        if (_taskbarDashboard)
        {
            Width = Math.Min(requestedWidth, workArea.Width);
            Height = Math.Min(requestedHeight, workArea.Height);
            if (!_dashboardPlaced)
            {
                Left = workArea.Left + (workArea.Width - Width) / 2;
                Top = workArea.Top + (workArea.Height - Height) / 2;
                _dashboardPlaced = true;
            }
            return;
        }
        if (_targetMonitor is { } monitor)
        {
            double scale = monitor.ScaleFactor > 0 && double.IsFinite(monitor.ScaleFactor) ? monitor.ScaleFactor : 1d;
            double workWidth = monitor.WorkWidth / scale;
            double workHeight = monitor.WorkHeight / scale;
            WidgetPlacement mirrorPlacement = WidgetSettingsLogic.PlaceWidget(
                Mode,
                Position,
                0,
                0,
                workWidth,
                workHeight,
                requestedWidth,
                requestedHeight,
                margin: 4);
            Width = mirrorPlacement.Width;
            Height = mirrorPlacement.Height;
            _targetLeft = monitor.WorkLeft + (int)Math.Round(mirrorPlacement.Left * scale);
            _targetTop = monitor.WorkTop + (int)Math.Round(mirrorPlacement.Top * scale);
            _targetWidth = Math.Max(1, (int)Math.Round(mirrorPlacement.Width * scale));
            _targetHeight = Math.Max(1, (int)Math.Round(mirrorPlacement.Height * scale));
            _hasTargetBounds = true;
            Left = monitor.WorkLeft + mirrorPlacement.Left;
            Top = monitor.WorkTop + mirrorPlacement.Top;
            ApplyTargetMonitorBounds();
            return;
        }
        WidgetPlacement placement = WidgetSettingsLogic.PlaceWidget(
            Mode,
            Position,
            workArea.Left,
            workArea.Top,
            workArea.Width,
            workArea.Height,
            requestedWidth,
            requestedHeight,
            margin: 4);
        Width = placement.Width;
        Height = placement.Height;
        Left = placement.Left;
        Top = placement.Top;
        EnsureNativeTopmost();
    }

    /// <summary>Places a secondary-monitor widget window with its monitor's physical work-area coordinates.</summary>
    private void ApplyTargetMonitorBounds()
    {
        if (!_hasTargetBounds || _targetMonitor is null) return;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        SetWindowPos(handle, IntPtr.Zero, _targetLeft, _targetTop, _targetWidth, _targetHeight,
            SwpNoZOrder | SwpNoActivate);
        EnsureNativeTopmost();
    }

    /// <summary>Builds a flat, bevel-free close button template that stays flat in every theme, including Classic.</summary>
    /// <returns>Control template with transparent background and subtle hover/pressed overlay.</returns>
    private static ControlTemplate CreateFlatCloseButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        chrome.SetValue(Border.SnapsToDevicePixelsProperty, true);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, false);
        presenter.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
            new TemplateBindingExtension(Control.ForegroundProperty));
        presenter.SetValue(System.Windows.Documents.TextElement.FontSizeProperty,
            new TemplateBindingExtension(Control.FontSizeProperty));
        presenter.SetValue(System.Windows.Documents.TextElement.FontWeightProperty,
            new TemplateBindingExtension(Control.FontWeightProperty));
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty,
            FrozenBrush(Color.FromArgb(30, 0, 0, 0)), "Chrome"));
        var pressed = new Trigger
        {
            Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,
            Value = true
        };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty,
            FrozenBrush(Color.FromArgb(56, 0, 0, 0)), "Chrome"));
        template.Triggers.Add(hover);
        template.Triggers.Add(pressed);
        return template;
    }

    /// <summary>Returns the requested window width for a widget mode.</summary>
    /// <param name="mode">Normalized widget mode.</param>
    /// <returns>Width in device-independent pixels.</returns>
    private static double RequestedWidth(string mode) => mode switch
    {
        "essential" => 700,
        "minimalist" => 470,
        _ => 440
    };

    /// <summary>Returns the requested window height for a widget mode.</summary>
    /// <param name="mode">Normalized widget mode.</param>
    /// <returns>Height in device-independent pixels.</returns>
    private static double RequestedHeight(string mode) => mode switch
    {
        "essential" => 34,
        "minimalist" => 34,
        _ => 300
    };

    /// <summary>Restores the fixed widget size and configured position; used when the window is shown again.</summary>
    internal void RestoreFixedPlacement()
    {
        if (_taskbarDashboard)
        {
            if (WindowState != WindowState.Normal)
                WindowState = WindowState.Normal;
            return;
        }
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;
        ApplyPlacement(RequestedWidth(Mode), RequestedHeight(Mode));
    }

    /// <summary>Undoes a Windows snap/maximize so the widget stays fixed-size.</summary>
    private void RestoreFixedPlacementAfterStateChange()
    {
        if (_restoringWindowState || WindowState != WindowState.Maximized) return;
        _restoringWindowState = true;
        try
        {
            RestoreFixedPlacement();
        }
        finally
        {
            _restoringWindowState = false;
        }
    }

    /// <summary>Renders the essential (five obligatory prayers) mode, or configures the marquee.</summary>
    /// <param name="entries">Prayer times for today.</param>
    /// <exception cref="InvalidOperationException">The five obligatory prayers are not available.</exception>
    private void RenderEssentialSchedule(IReadOnlyList<PrayerEntry> entries)
    {
        IReadOnlyList<PrayerEntry> essential = PrayerUiLogic.EssentialPrayerTimes(entries);
        if (essential.Count == 0)
            throw new InvalidOperationException("Jadwal lima waktu wajib tidak tersedia.");

        _schedule.Children.Clear();
        if (IsMarqueeMode)
        {
            UpdateMarqueeContent(GetLocationNow());
            _schedule.Children.Add(_marqueeHost);
            ConfigureMarquee(force: true);
            if (IsVisible) _marqueeStartTimer.Start();
            return;
        }

        if (_schedule is Grid essentialGrid)
        {
            essentialGrid.ColumnDefinitions.Clear();
            for (int index = 0; index < essential.Count; index++)
            {
                essentialGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (index < essential.Count - 1)
                    essentialGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
        }

        for (int index = 0; index < essential.Count; index++)
        {
            PrayerEntry entry = essential[index];
            string time = entry.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            var prayerText = new TextBlock
            {
                Text = $"{entry.Label}  {time}",
                FontSize = Width < 540 ? 10 : 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _activePrimaryBrush,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 0, 3, 0)
            };
            AutomationProperties.SetAutomationId(prayerText, $"EssentialPrayer_{entry.Key}");
            AutomationProperties.SetName(prayerText, $"{entry.Label} {time}");
            if (_schedule is Grid)
                Grid.SetColumn(prayerText, index * 2);
            _schedule.Children.Add(prayerText);
            if (index < essential.Count - 1)
            {
                var separator = new Border
                {
                    Width = 1,
                    Height = 22,
                    Background = ThemeManager.ToBrush(ThemeManager.Current.Border),
                    Margin = new Thickness(5, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (_schedule is Grid)
                    Grid.SetColumn(separator, index * 2 + 1);
                _schedule.Children.Add(separator);
            }
        }
    }

    /// <summary>Renders the minimalist placeholder texts; the countdown is updated separately.</summary>
    private void RenderMinimalistSchedule()
    {
        _nextPrayer.Text = "Sholat berikutnya";
        _countdown.Text = "Menghitung…";
    }

    /// <summary>Renders the detail list of prayer times with icons.</summary>
    /// <param name="entries">Prayer times to render.</param>
    private void RenderDetailSchedule(IReadOnlyList<PrayerEntry> entries)
    {
        _schedule.Children.Clear();
        foreach (PrayerEntry entry in entries.OrderBy(item => item.Time))
        {
            string prayerColor = ThemeCatalog.PrayerColor(ThemeManager.Current, entry.Key);
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Border
            {
                Background = ThemeManager.ToBrush(prayerColor),
                CornerRadius = new CornerRadius(1),
                Margin = new Thickness(0, 2, 7, 2)
            });
            var label = new TextBlock
            {
                Text = entry.Label,
                FontSize = 12,
                Foreground = _activePrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            var icon = new System.Windows.Controls.Image
            {
                Source = PrayerWidgetIcons.Create(entry.Key, _activePrimaryBrush),
                Width = 18, Height = 18, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(icon, $"DetailPrayerIcon_{entry.Key}");
            AutomationProperties.SetName(icon, PrayerUiLogic.PresentationFor(entry.Key, entry.Label).AccessibleDescription);
            Grid.SetColumn(icon, 1);
            row.Children.Add(icon);
            Grid.SetColumn(label, 2);
            row.Children.Add(label);
            var time = new TextBlock
            {
                Text = entry.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _activeAccentBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
            _schedule.Children.Add(row);
        }
    }

    /// <summary>Builds and applies the marquee text for the current time.</summary>
    /// <param name="now">Location-local current time.</param>
    private void UpdateMarqueeContent(DateTime now)
    {
        if (_scheduleError is not null) return;
        DateTime calendarDate = now.Date;
        DateTime correctedDate = calendarDate.AddDays(_settings.HijriDateCorrectionDays);
        // Fall back to the civil calendar when the date sits outside the KHGT table.
        if (!NativePrayerCore.TryHijriDate(correctedDate, _settings.UsesKhgtCalendar, out NativeCalendarDate hijri))
            hijri = NativePrayerCore.HijriDate(correctedDate);
        _marqueeContent = WidgetMarqueeContent.Build(now, _settings, hijri, GetScheduleForDate(now.Date),
            PrayerUiLogic.NextPrayerAfter(now, GetScheduleForDate),
            NativePrayerCore.CalendarObservances(calendarDate, _settings.HijriDateCorrectionDays, _settings.UsesKhgtCalendar),
            WidgetMarqueeContent.ReligiousMessageAt(_marqueeCompletedCycles));
        AutomationProperties.SetName(_marqueeLine, _marqueeContent);
        ConfigureMarquee();
    }

    /// <summary>Advances the marquee offset; wraps and rebuilds content after a full cycle.</summary>
    private void AdvanceMarquee()
    {
        if (!ConfigureMarquee()) return;
        if (_marqueeCycleWidth <= 0) return;

        _marqueeOffset += MarqueePixelsPerTick;
        if (_marqueeOffset >= _marqueeCycleWidth)
        {
            _marqueeOffset -= _marqueeCycleWidth;
            _marqueeCompletedCycles++;
            UpdateMarqueeContent(GetLocationNow());
        }
        _marqueeTranslation.X = -_marqueeOffset;
    }

    /// <summary>Measures and configures the marquee text repeat/clip based on the viewport.</summary>
    /// <param name="force">Reconfigure even when content and viewport are unchanged.</param>
    /// <returns>True when the marquee is ready to animate.</returns>
    private bool ConfigureMarquee(bool force = false)
    {
        if (!IsMarqueeMode ||
            string.IsNullOrEmpty(_marqueeContent))
            return false;

        double viewportWidth = _marqueeHost.ActualWidth;
        if (viewportWidth <= 0)
            return false;

        if (!force &&
            string.Equals(_marqueeConfiguredContent, _marqueeContent, StringComparison.Ordinal) &&
            Math.Abs(_marqueeViewportWidth - viewportWidth) < 0.5)
            return true;

        _marqueeConfiguredContent = _marqueeContent;
        _marqueeViewportWidth = viewportWidth;
        string cycle = _marqueeContent + "   •   ";
        _marqueeCycleWidth = MeasureMarqueeWidth(cycle);

        int repeats = Math.Max(2, (int)Math.Ceiling(viewportWidth / _marqueeCycleWidth) + 1);
        string repeated = string.Concat(Enumerable.Repeat(cycle, repeats));
        _marqueeLine.Text = repeated;
        _marqueeLine.Width = MeasureMarqueeWidth(repeated);
        _marqueeLine.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _marqueeOffset %= _marqueeCycleWidth;
        _marqueeTranslation.X = -_marqueeOffset;
        if (_marqueeAnimationReady && IsVisible)
            _marqueeTimer.Start();
        return true;
    }

    /// <summary>Measures the rendered width of a marquee line.</summary>
    /// <param name="text">The text to measure.</param>
    /// <returns>The width in device-independent pixels.</returns>
    private double MeasureMarqueeWidth(string text)
    {
        var typeface = new Typeface(_marqueeLine.FontFamily, _marqueeLine.FontStyle, _marqueeLine.FontWeight, _marqueeLine.FontStretch);
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            _marqueeLine.FlowDirection,
            typeface,
            _marqueeLine.FontSize,
            _marqueeLine.Foreground,
            VisualTreeHelper.GetDpi(_marqueeLine).PixelsPerDip);
        return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
    }

    /// <summary>Per-second tick: refreshes clock, date, countdown, and marquee as applicable.</summary>
    private void RefreshClockAndCountdown()
    {
        EnsureNativeTopmost();
        DateTime now = GetLocationNow();
        if (now.Date != _lastScheduleDate)
        {
            RefreshSchedule();
            return;
        }

        RefreshClockAndDate(now);
        if (IsMarqueeMode)
            UpdateMarqueeContent(now);
        else if (!IsEssentialMode)
            UpdateCountdown(now);
    }

    /// <summary>Updates the clock and date texts in detail mode.</summary>
    /// <param name="now">Location-local current time.</param>
    private void RefreshClockAndDate(DateTime now)
    {
        if (IsDetailMode)
        {
            _clock.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _date.Text = now.ToString("dddd, d MMM yyyy", IndonesianCulture);
        }
    }

    /// <summary>Updates next-prayer and countdown texts (and icon) for detail/minimalist modes.</summary>
    /// <param name="now">Location-local current time.</param>
    private void UpdateCountdown(DateTime now)
    {
        if (_scheduleError is not null)
        {
            SetCountdownError();
            return;
        }

        try
        {
            PrayerCountdown? next = PrayerUiLogic.NextPrayerAfter(now, GetScheduleForDate);
            if (next is not PrayerCountdown countdown)
            {
                _nextPrayer.Text = "Sholat berikutnya belum tersedia.";
                _countdown.Text = "--:--:--";
                return;
            }

            string time = countdown.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture);
            string remaining = PrayerUiLogic.FormatCountdown(countdown.Remaining);
            string expectedKey = "Fajr";
            foreach (PrayerEntry entry in GetScheduleForDate(countdown.LocalTime.Date))
            {
                if (entry.Label != countdown.PrayerLabel) continue;
                expectedKey = entry.Key;
                break;
            }
            string key = expectedKey;
            if (_taskbarDashboard)
            {
                if (_taskbarIconKey != key)
                {
                    PrayerPresentation presentation = PrayerUiLogic.PresentationFor(key, countdown.PrayerLabel);
                    Icon = PrayerWidgetIcons.Create(key,
                        UseThemeTextColors ? ThemeManager.ToBrush(presentation.Foreground) : _activePrimaryBrush,
                        taskbar: true);
                    _taskbarIconKey = key;
                }
            }
            else if (IsMinimalistMode && _nextPrayerIconKey != key)
            {
                _nextPrayerIconKey = key;
                _nextPrayerIcon.Source = PrayerWidgetIcons.Create(key, _activePrimaryBrush);
                AutomationProperties.SetName(_nextPrayerIcon, PrayerUiLogic.PresentationFor(key, countdown.PrayerLabel).AccessibleDescription);
            }
            if (IsMinimalistMode)
            {
                _nextPrayer.Text = $"Berikutnya: {countdown.PrayerLabel} · {time}";
                _countdown.Text = remaining;
            }
            else
            {
                _countdown.Text = $"Berikutnya: {countdown.PrayerLabel} pukul {time} · {remaining}";
            }
            _countdown.Foreground = _activeAccentBrush;
        }
        catch (Exception ex) when (IsScheduleFailure(ex))
        {
            RecordScheduleFailure("widget.countdown", ex);
            SetCountdownError();
        }
    }

    /// <summary>Shows the countdown error message.</summary>
    private void SetCountdownError()
    {
        if (IsMinimalistMode)
            _nextPrayer.Text = "Jadwal sholat belum tersedia";
        _countdown.Text = "Hitung mundur belum tersedia. Periksa lokasi dan perhitungan inti.";
        _countdown.Foreground = ThemeManager.ToBrush(ThemeManager.Current.ErrorText);
    }

    /// <summary>Shows the schedule error message in the current mode.</summary>
    private void ShowScheduleError()
    {
        var error = new TextBlock
        {
            Text = "Jadwal sholat belum bisa dihitung. Periksa lokasi, zona waktu, dan perhitungan inti.",
            FontSize = 12,
            Foreground = ThemeManager.ToBrush(ThemeManager.Current.ErrorText),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 4)
        };
        if (IsEssentialMode)
        {
            _schedule.Children.Clear();
            _schedule.Children.Add(error);
        }
        else if (IsMinimalistMode)
        {
            _nextPrayer.Text = "Jadwal sholat belum tersedia";
            SetCountdownError();
        }
        else
        {
            _schedule.Children.Clear();
            _schedule.Children.Add(error);
            SetCountdownError();
        }
    }

    /// <summary>Returns the prayer schedule for a date, cached per day.</summary>
    /// <param name="date">The date to get the schedule for.</param>
    /// <returns>The prayer entries for the date.</returns>
    private IReadOnlyList<PrayerEntry> GetScheduleForDate(DateTime date)
    {
        DateTime key = date.Date;
        if (!_scheduleCache.TryGetValue(key, out IReadOnlyList<PrayerEntry>? entries) || entries is null)
        {
            entries = PrayerScheduleService.ForDate(key, _settings);
            _scheduleCache[key] = entries;
        }
        return entries;
    }

    /// <summary>Returns the current time in the configured time zone; falls back to local time on failure.</summary>
    /// <returns>The location-local current time.</returns>
    private DateTime GetLocationNow()
    {
        try
        {
            TimeZoneInfo zone = PrayerScheduleService.ResolveTimeZone(_settings.TimeZoneId);
            return TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return DateTime.Now;
        }
    }

    /// <summary>Records the first schedule failure of this render and logs it.</summary>
    /// <param name="category">Log category tag.</param>
    /// <param name="exception">The failure.</param>
    private void RecordScheduleFailure(string category, Exception exception)
    {
        if (_scheduleError is not null) return;
        _scheduleError = exception.GetType().Name;
        AppLogger.Write(category, exception);
    }

    /// <summary>Returns true for exceptions that indicate a schedule failure.</summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>True when the exception is a schedule failure.</returns>
    private static bool IsScheduleFailure(Exception exception) =>
        exception is InvalidOperationException or TimeZoneNotFoundException or InvalidTimeZoneException or
            ArgumentException or DllNotFoundException or EntryPointNotFoundException or
            BadImageFormatException or TypeInitializationException;
}

/// <summary>Creates frozen drawing images for prayer icons used by the widget.</summary>
internal static class PrayerWidgetIcons
{
    /// <summary>Creates a frozen drawing image for a prayer key.</summary>
    /// <param name="key">Prayer key used to resolve icon paths and colors.</param>
    /// <param name="foreground">Brush used to draw the glyph.</param>
    /// <param name="taskbar">Draw a background ellipse for the taskbar renderer.</param>
    /// <returns>The frozen drawing image.</returns>
    internal static DrawingImage Create(string key, System.Windows.Media.Brush foreground, bool taskbar = false)
    {
        PrayerPresentation presentation = PrayerUiLogic.PresentationFor(key);
        var drawing = new DrawingGroup();
        using (DrawingContext context = drawing.Open())
        {
            context.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            if (taskbar)
                context.DrawEllipse(ThemeManager.ToBrush(presentation.Background), null, new Point(12, 12), 11.5, 11.5);
            foreach (string data in PrayerAutomation.Shared.PrayerIconPaths.ForKey(key))
                context.DrawGeometry(foreground, null, Geometry.Parse(data));
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}

