using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace PrayerAutomation.UI;

/// <summary>WPF application entry point; owns tray, schedulers, widget, and single-instance lifetime.</summary>
public partial class App : Application
{
    /// <summary>Applies process-wide WPF switches before any window is created.</summary>
    static App()
    {
        // The legacy selection adorner covers glyphs at SelectionOpacity=1.
        // Use TextBox background rendering so SelectionTextBrush is respected.
        AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false);
    }

    private TrayService? _tray;
    private ReminderScheduler? _reminders;
    private AdditionalReminderScheduler? _additionalReminders;
    private AutoLockScheduler? _autoLock;
    private LockScreenImageScheduler? _lockScreenScheduler;
    private LockScreenOwnedHistoryCleanup? _ownedLockScreenHistory;
    private ScheduleWidgetWindow? _widget;
    private readonly List<ScheduleWidgetWindow> _widgetMirrors = [];
    private ScheduleWidgetWindow? _taskbarWidget;
    private TaskbarCountdownPanel? _taskbarPanel;
    private (bool Enabled, string Mode, string Motion, string Position, bool AlwaysOnTop, bool ClickThrough,
        bool AutoHideOnHover, bool AllScreens, int OpacityPercent)? _widgetAppearancePreviewOptions;
    private (bool Enabled, string Mode, string MonitorMode, int OpacityPercent)? _taskbarAppearancePreview;
    private (string Mode, string Color)? _widgetTextColorPreview;
    private (string Mode, string Color)? _taskbarTextColorPreview;
    private (string Mode, string Color)? _widgetBackgroundColorPreview;
    private (string Mode, string Color)? _taskbarBackgroundColorPreview;
    private string? _widgetBackgroundEffectPreview;
    private string? _taskbarBackgroundEffectPreview;
    private string _taskbarStatus = string.Empty;
    /// <summary>Gets the desktop widget text mode, honoring an active preview.</summary>
    private string EffectiveWidgetTextMode =>
        _widgetTextColorPreview?.Mode ?? WidgetTextColorLogic.NormalizeMode(Settings.WidgetTextMode);
    /// <summary>Gets the desktop widget custom text color, honoring an active preview.</summary>
    private string EffectiveWidgetTextColor =>
        _widgetTextColorPreview?.Color ?? WidgetTextColorLogic.NormalizeHexColor(Settings.WidgetTextColor);
    /// <summary>Gets the taskbar widget text mode, honoring an active preview.</summary>
    private string EffectiveTaskbarTextMode =>
        _taskbarTextColorPreview?.Mode ?? WidgetTextColorLogic.NormalizeMode(Settings.TaskbarWidgetTextMode);
    /// <summary>Gets the taskbar widget custom text color, honoring an active preview.</summary>
    private string EffectiveTaskbarTextColor =>
        _taskbarTextColorPreview?.Color ?? WidgetTextColorLogic.NormalizeHexColor(Settings.TaskbarWidgetTextColor);
    /// <summary>Gets the desktop widget background mode, honoring an active preview.</summary>
    private string EffectiveWidgetBackgroundMode =>
        _widgetBackgroundColorPreview?.Mode ?? WidgetTextColorLogic.NormalizeBackgroundMode(Settings.WidgetBackgroundMode);
    /// <summary>Gets the desktop widget custom background color, honoring an active preview.</summary>
    private string EffectiveWidgetBackgroundColor =>
        _widgetBackgroundColorPreview?.Color ?? WidgetTextColorLogic.NormalizeHexColor(Settings.WidgetBackgroundColor);
    /// <summary>Gets the taskbar widget background mode, honoring an active preview.</summary>
    private string EffectiveTaskbarBackgroundMode =>
        _taskbarBackgroundColorPreview?.Mode ?? WidgetTextColorLogic.NormalizeBackgroundMode(Settings.TaskbarWidgetBackgroundMode);
    /// <summary>Gets the taskbar widget custom background color, honoring an active preview.</summary>
    private string EffectiveTaskbarBackgroundColor =>
        _taskbarBackgroundColorPreview?.Color ?? WidgetTextColorLogic.NormalizeHexColor(Settings.TaskbarWidgetBackgroundColor);
    /// <summary>Gets the desktop widget background effect, honoring an active preview.</summary>
    private string EffectiveWidgetBackgroundEffect =>
        _widgetBackgroundEffectPreview ?? WidgetTextColorLogic.NormalizeBackgroundEffect(Settings.WidgetBackgroundEffect);
    /// <summary>Gets the taskbar widget background effect, honoring an active preview.</summary>
    private string EffectiveTaskbarBackgroundEffect =>
        _taskbarBackgroundEffectPreview ?? WidgetTextColorLogic.NormalizeBackgroundEffect(Settings.TaskbarWidgetBackgroundEffect);
    /// <summary>Gets the taskbar widget enabled state, honoring an active preview over saved settings.</summary>
    private bool EffectiveTaskbarWidgetEnabled => _taskbarAppearancePreview?.Enabled ?? Settings.TaskbarWidgetEnabled;
    /// <summary>Gets the taskbar panel host mode, honoring an active preview over saved settings.</summary>
    private string EffectiveTaskbarWidgetMode =>
        _taskbarAppearancePreview?.Mode ?? TaskbarPanelPolicy.NormalizeHostModeToken(Settings.TaskbarWidgetHostMode);
    /// <summary>Gets the taskbar screen selection, honoring an active preview over saved settings.</summary>
    private string EffectiveTaskbarWidgetMonitorMode =>
        _taskbarAppearancePreview?.MonitorMode ?? Settings.TaskbarWidgetMonitorMode;
    /// <summary>Gets the taskbar widget opacity, honoring an active preview over saved settings.</summary>
    private int EffectiveTaskbarWidgetOpacityPercent =>
        _taskbarAppearancePreview?.OpacityPercent ??
        WidgetSettingsLogic.NormalizeOpacityPercent(Settings.TaskbarWidgetOpacityPercent);
    private MainWindow? _mainWindow;
    private Mutex? _singleInstanceMutex;
    private readonly TaskbarTimeZoneCache _taskbarTimeZoneCache = new();
    private readonly TaskbarDiagnosticRateLimiter _memoryLimiter = new(TimeSpan.FromSeconds(25));
    private DispatcherTimer? _memoryTimer;
    private bool _widgetSettingEnabled;
    private bool _widgetAppearancePreviewActive;
    private bool _widgetVisibleBeforePreview;
    private bool _widgetExistedBeforePreview;
    private bool _isShuttingDown;
    private System.Threading.Timer? _shutdownWatchdog;

    /// <summary>Raised after a theme palette has been applied to the application resources.</summary>
    internal event Action? ThemeChanged;

    /// <summary>Gets the current application settings.</summary>
    internal AppSettings Settings { get; private set; } = new();

    /// <summary>Initializes single-instance enforcement, settings, theme, tray, main window, and schedulers at startup.</summary>
    /// <param name="e">Startup event arguments containing command-line args.</param>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool crashHandled = false;
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Write("app.unhandled", args.Exception);
            args.Handled = true;
            if (crashHandled) return;
            crashHandled = true;
            try { MessageBox.Show("Ayo Jama'ah gagal memulai: " + args.Exception.GetBaseException().Message, AppBranding.DisplayName, MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
            try { Shutdown(); } catch { }
        };
        try
        {

        // The updater helper is a copy of this executable. It must run before the
        // single-instance mutex, otherwise it would shut itself down immediately.
        if (UpdateApplier.TryHandleCommandLine(e.Args, out int updateExitCode))
        {
            Environment.ExitCode = updateExitCode;
            Shutdown();
            return;
        }
        if (LockScreenCachePermissionHelper.TryHandleCommandLine(e.Args, out int cacheHelperExitCode))
        {
            Environment.ExitCode = cacheHelperExitCode;
            Shutdown();
            return;
        }
        if (LockScreenCachePermissionHelper.IsServerCommand(e.Args))
        {
            Environment.ExitCode = await LockScreenCachePermissionHelper.RunServerAsync(e.Args);
            Shutdown();
            return;
        }

        try
        {
            _singleInstanceMutex = new Mutex(false, @"Global\PrayerAutomation.Desktop.SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Shutdown();
                return;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            AppLogger.Write("app.single_instance", ex);
            Shutdown();
            return;
        }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool firstRun = !File.Exists(SettingsStore.ConfigPath);
        Settings = SettingsStore.Load();
        string? installerLanguage = ReadInitialInstallerLanguage(firstRun);
        ApplyInitialLockScreenConsent(firstRun, installerLanguage);
        if (firstRun && installerLanguage is not null && !string.Equals(Settings.Language, installerLanguage, StringComparison.Ordinal))
        {
            Settings.Language = installerLanguage;
            SettingsStore.Save(Settings);
        }
        LocalizationUi.Initialize();
        LocalizationService.Initialize(Settings.Language);
        if (!string.Equals(Settings.Language, LocalizationService.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
            Settings.Language = LocalizationService.CurrentLanguage;
        SyncUninstallerLanguage(Settings.Language);
        StartupRegistration.SelfHeal(Settings.StartupEnabled, Environment.ProcessPath);
        StartupRegistration.SyncInstalledVersion(
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory,
            AppBranding.Version);
        StorageMaintenance.DeleteFinishedUpdateJobs();
        WriteMemorySnapshot("startup");
        ThemeManager.Apply(this, Settings.ThemeId);
        _widgetSettingEnabled = Settings.WidgetEnabled;
        _tray = new TrayService(this);
        _mainWindow = CreateMainWindow();
        WriteMemorySnapshot("main-window-created");
        if (firstRun || !StartupRegistration.ShouldStartHidden(e.Args, Settings.StartHidden))
            _mainWindow.Show();
        _reminders = new ReminderScheduler(Settings);
        _reminders.Start();
        _additionalReminders = new AdditionalReminderScheduler(Settings);
        _additionalReminders.Start();
        _autoLock = new AutoLockScheduler(Settings);
        _autoLock.Start();
        var lockScreenStore = new FileLockScreenRestoreStore();
        var nativeHistory = new WindowsLockScreenNativePlatform();
        var ownedHistory = new LockScreenOwnedHistoryCleanup(LockScreenStatePaths.DefaultDirectory,
            () => new WindowsLockScreenHistoryCleanup(trace: AppLogger.WriteInfo),
            nativeHistory.ReadActiveImages, AppLogger.Write);
        _ownedLockScreenHistory = ownedHistory;
        var lockScreenCacheRepair = new WindowsLockScreenCacheRepair(
            LockScreenStatePaths.DefaultDirectory, trace: AppLogger.WriteInfo);
        _lockScreenScheduler = new LockScreenImageScheduler(
            () => Settings.LockScreenEnabled && Settings.LockScreenOptIn,
            date => PrayerScheduleService.ReminderEntries(PrayerScheduleService.ForDate(date, Settings))
                .Select(entry => new LockScreenPrayerTrigger(entry.Key, entry.Time)).ToArray(),
            () => PrayerScheduleService.ResolveTimeZone(Settings.TimeZoneId),
            imagePath: null,
            transaction: new LockScreenImageTransaction(
                new WindowsLockScreenImageBackend(AppLogger.Write, trace: AppLogger.WriteInfo,
                    cacheRepair: lockScreenCacheRepair,
                    cacheRepairEnabled: () => Settings.LockScreenEnabled && Settings.LockScreenOptIn,
                    persistSnapshot: lockScreenStore.Save, ownedHistory: ownedHistory),
                lockScreenStore,
                policyProbe: () =>
                {
                    LockScreenSafetyInfo safety = LockScreenSafetyProbe.Inspect();
                    return (safety.ManagedByPolicy, safety.PolicyStatusReadable);
                }),
            log: AppLogger.Write,
            durationMinutes: () => Settings.LockScreenDurationMinutes,
            executionRequest: new WindowsLockScreenExecutionRequest(AppLogger.WriteInfo),
            trace: AppLogger.WriteInfo,
            imagePathProvider: LockScreenImageRenderer.RenderPrayerImage);
        _lockScreenScheduler.StatusChanged += message => _mainWindow?.SetLockScreenStatus(message);
        // Session events are only interesting while a temporary image is active;
        // outside a transaction they would flood the log on every lock/unlock.
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        await PrepareLockScreenPermissionAsync();
        _ = Task.Run(() => WindowsLockScreenHistoryCleanup.PruneQuarantine(
            LockScreenStatePaths.DefaultDirectory, WindowsLockScreenHistoryCleanup.QuarantineMaxAge,
            DateTime.UtcNow, WindowsLockScreenHistoryCleanup.QuarantineMaxBytes));
        try
        {
            await _lockScreenScheduler.StartAsync(DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            AppLogger.Write("lock-screen.startup", ex);
            _mainWindow?.SetLockScreenStatus("Lock screen belum bisa dipastikan; tidak ada perubahan baru yang dijalankan.");
        }
        _ = RetryOwnedLockScreenHistoryAsync();
        CompleteWidgetStartup();
        StartMemoryTelemetryTimer();
        _ = Task.Run(() =>
        {
            int removed = StorageMaintenance.DeleteOldInstallers();
            if (removed > 0) AppLogger.WriteInfo("storage.cleanup", $"oldInstallersRemoved={removed}");
        });
        if (firstRun)
        {
            try { StartupRegistration.SetEnabled(Settings.StartupEnabled, Settings.StartHidden); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
            { AppLogger.Write("startup.first-run", ex); }
            _ = RunFirstRunLocationDetectionAsync();
        }
        if (Settings.UpdateAutoCheck)
            _ = AutoCheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Write("app.startup", ex);
            try { MessageBox.Show("Ayo Jama'ah gagal memulai: " + ex.Message, AppBranding.DisplayName, MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
            try { Shutdown(); } catch { }
        }
    }

    /// <summary>
    /// Reads and consumes the one-time installer language choice. The value is honoured only on a
    /// fresh install (no config.json yet) and only when written for this executable; upgrades keep
    /// the language already stored in config.json.
    /// </summary>
    private static string? ReadInitialInstallerLanguage(bool firstRun)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\AyoJamaah", writable: true);
            if (key is null) return null;
            string? code = key.GetValue("InitialLanguage") as string;
            string? installedExecutable = key.GetValue("InitialLanguageExe") as string;
            key.DeleteValue("InitialLanguage", throwOnMissingValue: false);
            key.DeleteValue("InitialLanguageExe", throwOnMissingValue: false);
            if (!firstRun || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(installedExecutable)) return null;
            if (!string.Equals(installedExecutable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return null;
            string normalized = AppSettings.NormalizeLanguageCode(code);
            return normalized is "id" or "en" ? normalized : normalized;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Security.SecurityException)
        {
            AppLogger.Write("settings.installer-language", ex);
            return null;
        }
    }

    // The installer leaves a one-time choice for this executable. It does not create
    // config.json, which would suppress first-run setup and location detection.
    private void ApplyInitialLockScreenConsent(bool firstRun, string? initialLanguage = null)
    {
        const string consentValue = "InitialLockScreenConsent";
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\AyoJamaah", writable: true);
            if (key?.GetValue(consentValue) is not string installedExecutable ||
                !string.Equals(installedExecutable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return;

            if (firstRun)
            {
                AppSettings candidate = AppSettings.CreateFreshInstall();
                candidate.LockScreenEnabled = candidate.LockScreenOptIn = true;
                if (initialLanguage is not null) candidate.Language = initialLanguage;
                SettingsStore.Save(candidate);
                Settings = candidate;
            }
            key.DeleteValue(consentValue, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or System.Text.Json.JsonException)
        {
            AppLogger.Write("settings.installer-consent", ex);
        }
    }

    /// <summary>
    /// Switches the application language immediately and persists it in config.json.
    /// Saving here is independent from unsaved settings-form edits.
    /// </summary>
    /// <param name="languageCode">Language code from the title-bar menu or language manager.</param>
    /// <returns>True when the language exists and was activated.</returns>
    internal bool ChangeLanguage(string? languageCode)
    {
        LanguageOption? option = LocalizationService.FindOption(languageCode);
        if (option is null) return false;
        bool changed = !string.Equals(Settings.Language, option.Code, StringComparison.OrdinalIgnoreCase);
        if (changed)
        {
            Settings.Language = option.Code;
            try { SettingsStore.Save(Settings); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                AppLogger.Write("settings.language-save", ex);
            }
            LocalizationService.SetLanguage(option.Code);
            _tray?.RefreshLanguage();
            _mainWindow?.OnApplicationLanguageChanged();
            _widget?.RefreshSchedule();
            RefreshWidgetMirrors();
            _taskbarWidget?.RefreshSchedule();
            _taskbarPanel?.RefreshSchedule();
        }
        else
        {
            LocalizationService.SetLanguage(option.Code);
        }
        SyncUninstallerLanguage(option.Code);
        return true;
    }

    /// <summary>
    /// Mirrors the active language into the installer registry when the installed installer
    /// supports it, so the uninstaller follows the last in-app choice.
    /// </summary>
    private static void SyncUninstallerLanguage(string? languageCode)
    {
        try
        {
            InstallerLanguageRegistry.Sync(languageCode);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLogger.Write("settings.installer-language-sync", ex);
        }
    }

    /// <summary>Re-raises the language change event after installing/removing a language pack.</summary>
    internal void NotifyLanguagePacksChanged()
    {
        LocalizationService.RefreshInstalledLanguages();
        _mainWindow?.RefreshLanguageButton();
        _mainWindow?.RefreshLanguageMenuState();
    }

    /// <summary>Completes widget startup after the main window is shown, respecting any active appearance preview.</summary>
    private void CompleteWidgetStartup()
    {
        if (_isShuttingDown) return;
        SynchronizeTaskbarWidget();
        if (_widgetAppearancePreviewActive)
        {
            // Startup establishes the saved-enabled baseline, not the active draft.
            if (Settings.WidgetEnabled && !_widgetExistedBeforePreview)
            {
                EnsureWidget();
                _widgetExistedBeforePreview = true;
                _widgetVisibleBeforePreview = true;
            }
            return;
        }
        if (Settings.WidgetEnabled)
        {
            if (_widget is null) ShowWidget();
            else if (Settings.WidgetShowOnAllScreens) SynchronizeWidgetMirrors(true);
        }
    }

    /// <summary>Creates the main window and tracks its closure so a tray action can recreate it.</summary>
    /// <returns>The new main window.</returns>
    private MainWindow CreateMainWindow()
    {
        var window = new MainWindow(Settings);
        window.SetTaskbarWidgetStatus(_taskbarStatus);
        string? updateFailure = UpdateApplier.FindLastFailure();
        if (updateFailure is not null)
            window.SetStorageStatus("Pembaruan terakhir gagal dan sudah dikembalikan: " + updateFailure + ".");
        window.Closed += (_, _) =>
        {
            // WPF forbids Show() on a closed Window; drop the reference instead.
            if (ReferenceEquals(_mainWindow, window)) _mainWindow = null;
            if (ReferenceEquals(MainWindow, window)) MainWindow = null;
        };
        MainWindow = window;
        return window;
    }

    /// <summary>Shows, restores, and activates the main window, recreating it after a real close.</summary>
    internal void ShowMainWindow()
    {
        if (_isShuttingDown) return;
        MainWindow? window = _mainWindow ??= CreateMainWindow();
        if (!window.IsVisible)
        {
            window.RestoreSavedSettingsPreview();
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        // Storage sizes and the lock-screen summary are snapshots of the disk. Reopening
        // the window from the tray must show current values, not those measured at startup.
        window.RefreshStorageAndSafety();
        window.Activate();
    }

    /// <summary>Shows the main window and selects the calendar tab.</summary>
    internal void OpenCalendar()
    {
        ShowMainWindow();
        _mainWindow?.SelectCalendarTab();
    }

    /// <summary>Shows the main window and selects the settings tab.</summary>
    internal void OpenSettings()
    {
        ShowMainWindow();
        _mainWindow?.SelectSettingsTab();
    }

    /// <summary>Shows the main window on the Dzikir &amp; Doa tab.</summary>
    internal void OpenDzikir()
    {
        ShowMainWindow();
        _mainWindow?.SelectDzikirTab();
    }

    /// <summary>Shows the main window on the requested dzikir sub-tab.</summary>
    /// <param name="target"><c>morning</c>, <c>evening</c>, or <c>dzikir</c> to keep the current sub-tab.</param>
    internal void OpenDzikirTab(string target)
    {
        ShowMainWindow();
        _mainWindow?.SelectDzikirTab(target);
    }

    /// <summary>Gets whether the desktop widget should appear on every connected monitor.</summary>
    private bool EffectiveWidgetAllScreens =>
        _widgetAppearancePreviewOptions?.AllScreens ?? Settings.WidgetShowOnAllScreens;

    /// <summary>Toggles the schedule widget visibility on every desktop monitor.</summary>
    internal void ToggleWidget()
    {
        if ((_widget is not null && _widget.IsVisible) || _widgetMirrors.Any(mirror => mirror.IsVisible))
        {
            HideDesktopWidgets();
            return;
        }

        ShowWidget();
    }

    /// <summary>True when the widget is enabled in settings, so the tray entry makes sense.</summary>
    internal bool IsWidgetMenuAvailable => Settings.WidgetEnabled;

    /// <summary>True when the schedule widget currently exists and is visible on any monitor.</summary>
    internal bool IsScheduleWidgetVisible =>
        (_widget is not null && _widget.IsVisible) || _widgetMirrors.Any(mirror => mirror.IsVisible);

    /// <summary>Creates a desktop widget window with the currently effective background effect.</summary>
    /// <returns>The new desktop widget window.</returns>
    private ScheduleWidgetWindow CreateDesktopWidget() =>
        new(Settings, EffectiveWidgetBackgroundEffect);

    /// <summary>Creates a secondary-monitor widget window with the currently effective background effect.</summary>
    /// <param name="target">Monitor that hosts the widget.</param>
    /// <returns>The new mirror widget window.</returns>
    private ScheduleWidgetWindow CreateMirrorWidget(DesktopWidgetMonitor target) =>
        new(Settings, target, EffectiveWidgetBackgroundEffect);

    /// <summary>Replaces the primary desktop widget when the effective effect changes between layered and DWM glass surfaces.</summary>
    private void ReplacePrimaryWidget()
    {
        ScheduleWidgetWindow? old = _widget;
        if (old is null) return;
        bool visible = old.IsVisible;
        double opacity = old.Opacity;
        bool hitTestVisible = old.IsHitTestVisible;
        bool topmost = old.Topmost;
        bool showInTaskbar = old.ShowInTaskbar;
        _widget = null;
        old.HideRequested -= HideDesktopWidgets;
        old.ClosePermanently();
        ScheduleWidgetWindow replacement = CreateDesktopWidget();
        _widget = replacement;
        replacement.HideRequested += HideDesktopWidgets;
        replacement.Closed += (_, _) => { if (ReferenceEquals(_widget, replacement)) _widget = null; };
        ApplyWidgetPreviewOptions(replacement);
        if (!visible) return;
        bool showActivated = replacement.ShowActivated;
        replacement.ShowActivated = false;
        try { replacement.Show(); }
        finally { replacement.ShowActivated = showActivated; }
        replacement.Opacity = opacity;
        replacement.IsHitTestVisible = hitTestVisible;
        replacement.Topmost = topmost;
        replacement.ShowInTaskbar = showInTaskbar;
    }

    /// <summary>Recreates the primary widget only when its composition surface no longer matches the effective effect.</summary>
    private void EnsurePrimaryWidgetSurface()
    {
        if (_widget is null) return;
        bool needsLayered = ScheduleWidgetWindow.RequiresLayeredSurface(EffectiveWidgetBackgroundEffect);
        if (_widget.UsesLayeredSurface != needsLayered) ReplacePrimaryWidget();
    }

    /// <summary>Returns the schedule widget, creating or replacing it when its surface mode no longer matches.</summary>
    /// <returns>The schedule widget instance.</returns>
    private ScheduleWidgetWindow EnsureWidget()
    {
        EnsurePrimaryWidgetSurface();
        if (_widget is null)
        {
            ScheduleWidgetWindow created = CreateDesktopWidget();
            _widget = created;
            _widget.HideRequested += HideDesktopWidgets;
            _widget.Closed += (_, _) => { if (ReferenceEquals(_widget, created)) _widget = null; };
        }
        return _widget;
    }

    /// <summary>Shows and activates the schedule widget, creating it if needed.</summary>
    private void ShowWidget()
    {
        ScheduleWidgetWindow widget = EnsureWidget();
        widget.RestoreFixedPlacement();
        if (!widget.IsVisible) widget.Show();
        widget.Activate();
        if (EffectiveWidgetAllScreens)
            SynchronizeWidgetMirrors(true);
        else
            CloseWidgetMirrors();
    }

    /// <summary>Hides the desktop widget on the primary monitor and every mirrored monitor.</summary>
    private void HideDesktopWidgets()
    {
        _widget?.Hide();
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.Hide();
    }

    /// <summary>Closes and forgets every mirrored desktop widget window.</summary>
    private void CloseWidgetMirrors()
    {
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
        {
            mirror.HideRequested -= HideDesktopWidgets;
            mirror.ClosePermanently();
        }
        _widgetMirrors.Clear();
    }

    /// <summary>Refreshes the schedule content of every mirrored desktop widget window.</summary>
    private void RefreshWidgetMirrors()
    {
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.RefreshSchedule();
    }

    /// <summary>Applies the active appearance preview to a widget window, or clears it between previews.</summary>
    /// <param name="window">Primary or mirrored widget window.</param>
    private void ApplyWidgetPreviewOptions(ScheduleWidgetWindow window)
    {
        if (_widgetAppearancePreviewOptions is { } preview)
        {
            window.SetTextColorPreviewState(EffectiveWidgetTextMode, EffectiveWidgetTextColor);
            window.SetBackgroundColorPreviewState(EffectiveWidgetBackgroundMode, EffectiveWidgetBackgroundColor);
            window.SetBackgroundEffectPreviewState(EffectiveWidgetBackgroundEffect);
            window.ApplyAppearancePreview(preview.Mode, preview.Motion, preview.Position,
                preview.AlwaysOnTop, preview.ClickThrough, preview.AutoHideOnHover, preview.OpacityPercent);
        }
        else
            window.ClearAppearancePreview();
    }

    /// <summary>Creates, updates, or removes one desktop widget window for each secondary monitor.</summary>
    /// <param name="showMirrors">True to keep all secondary-monitor widgets visible.</param>
    private void SynchronizeWidgetMirrors(bool showMirrors)
    {
        if (_isShuttingDown || !showMirrors)
        {
            CloseWidgetMirrors();
            return;
        }
        IReadOnlyList<DesktopWidgetMonitor> monitors = DesktopWidgetMonitors.Enumerate();
        DesktopWidgetMonitor? primary = null;
        foreach (DesktopWidgetMonitor monitor in monitors)
        {
            if (!monitor.IsPrimary) continue;
            primary = monitor;
            break;
        }
        if (primary is null)
        {
            CloseWidgetMirrors();
            return;
        }
        DesktopWidgetMonitor[] targets = monitors
            .Where(monitor => !string.Equals(monitor.DeviceName, primary.Value.DeviceName,
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
        bool needsLayered = ScheduleWidgetWindow.RequiresLayeredSurface(EffectiveWidgetBackgroundEffect);
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
        {
            if (targets.Any(target => string.Equals(target.DeviceName, mirror.TargetMonitorDeviceName,
                    StringComparison.OrdinalIgnoreCase)) && mirror.UsesLayeredSurface == needsLayered) continue;
            mirror.HideRequested -= HideDesktopWidgets;
            mirror.ClosePermanently();
            _widgetMirrors.Remove(mirror);
        }
        foreach (DesktopWidgetMonitor target in targets)
        {
            ScheduleWidgetWindow? mirror = _widgetMirrors.FirstOrDefault(candidate =>
                string.Equals(candidate.TargetMonitorDeviceName, target.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (mirror is null)
            {
                var created = CreateMirrorWidget(target);
                created.ShowActivated = false;
                created.HideRequested += HideDesktopWidgets;
                created.Closed += (_, _) => _widgetMirrors.Remove(created);
                _widgetMirrors.Add(created);
                ApplyWidgetPreviewOptions(created);
                created.Show();
                continue;
            }
            mirror.UpdateTargetMonitor(target);
            ApplyWidgetPreviewOptions(mirror);
            if (!mirror.IsVisible) mirror.Show();
        }
    }

    /// <summary>Applies a transient widget appearance preview without saving settings.</summary>
    /// <param name="enabled">Whether the preview shows the widget.</param>
    /// <param name="mode">Widget mode to preview.</param>
    /// <param name="motion">Widget motion to preview.</param>
    /// <param name="position">Widget position to preview.</param>
    /// <param name="alwaysOnTop">Whether the previewed widget stays above other windows.</param>
    /// <param name="clickThrough">Whether clicks pass through the previewed widget.</param>
    /// <param name="autoHideOnHover">Whether the previewed widget hides while the cursor is near it.</param>
    /// <param name="allScreens">Whether the previewed widget appears on secondary monitors too.</param>
    /// <param name="opacityPercent">Widget background opacity percentage (30..100).</param>
    internal void ApplyWidgetAppearancePreview(bool enabled, string mode, string motion, string position, bool alwaysOnTop,
        bool clickThrough, bool autoHideOnHover, bool allScreens, int opacityPercent, bool forceRefresh = false)
    {
        if (!_widgetAppearancePreviewActive)
        {
            _widgetAppearancePreviewActive = true;
            _widgetVisibleBeforePreview = (_widget?.IsVisible == true) || _widgetMirrors.Any(mirror => mirror.IsVisible);
            _widgetExistedBeforePreview = _widget is not null;
        }
        string normalizedMode = WidgetSettingsLogic.NormalizeMode(mode);
        string normalizedMotion = WidgetSettingsLogic.NormalizeMotion(motion, legacyMinimalMode: false);
        string normalizedPosition = WidgetSettingsLogic.NormalizePosition(position);
        int normalizedOpacity = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        bool onlyOpacityChanged = !forceRefresh && _widgetAppearancePreviewOptions is { } previous &&
            previous.Enabled == enabled &&
            previous.Mode == normalizedMode &&
            previous.Motion == normalizedMotion &&
            previous.Position == normalizedPosition &&
            previous.AlwaysOnTop == alwaysOnTop &&
            previous.ClickThrough == clickThrough &&
            previous.AutoHideOnHover == autoHideOnHover &&
            previous.AllScreens == allScreens &&
            previous.OpacityPercent != normalizedOpacity;
        _widgetAppearancePreviewOptions = (enabled, normalizedMode, normalizedMotion, normalizedPosition,
            alwaysOnTop, clickThrough, autoHideOnHover, allScreens, normalizedOpacity);

        if (!enabled)
        {
            HideDesktopWidgets();
            return;
        }
        EnsurePrimaryWidgetSurface();
        if (onlyOpacityChanged && _widget is not null)
        {
            _widget.SetTextColorPreviewState(EffectiveWidgetTextMode, EffectiveWidgetTextColor);
            _widget.SetBackgroundColorPreviewState(EffectiveWidgetBackgroundMode, EffectiveWidgetBackgroundColor);
            _widget.SetBackgroundEffectPreviewState(EffectiveWidgetBackgroundEffect);
            _widget.ApplyAppearancePreview(normalizedMode, normalizedMotion, normalizedPosition,
                alwaysOnTop, clickThrough, autoHideOnHover, normalizedOpacity, forceRefresh);
            foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            {
                mirror.SetTextColorPreviewState(EffectiveWidgetTextMode, EffectiveWidgetTextColor);
                mirror.SetBackgroundColorPreviewState(EffectiveWidgetBackgroundMode, EffectiveWidgetBackgroundColor);
                mirror.SetBackgroundEffectPreviewState(EffectiveWidgetBackgroundEffect);
                mirror.ApplyAppearancePreview(normalizedMode, normalizedMotion, normalizedPosition,
                    alwaysOnTop, clickThrough, autoHideOnHover, normalizedOpacity, forceRefresh);
            }
            return;
        }

        ScheduleWidgetWindow widget = EnsureWidget();
        widget.SetTextColorPreviewState(EffectiveWidgetTextMode, EffectiveWidgetTextColor);
        widget.SetBackgroundColorPreviewState(EffectiveWidgetBackgroundMode, EffectiveWidgetBackgroundColor);
        widget.SetBackgroundEffectPreviewState(EffectiveWidgetBackgroundEffect);
        widget.ApplyAppearancePreview(normalizedMode, normalizedMotion, normalizedPosition,
            alwaysOnTop, clickThrough, autoHideOnHover, normalizedOpacity, forceRefresh);
        if (!widget.IsVisible)
        {
            bool showActivated = widget.ShowActivated;
            widget.ShowActivated = false;
            try { widget.Show(); }
            finally { widget.ShowActivated = showActivated; }
        }
        if (allScreens)
        {
            SynchronizeWidgetMirrors(true);
            foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            {
                mirror.SetTextColorPreviewState(EffectiveWidgetTextMode, EffectiveWidgetTextColor);
                mirror.SetBackgroundColorPreviewState(EffectiveWidgetBackgroundMode, EffectiveWidgetBackgroundColor);
                mirror.SetBackgroundEffectPreviewState(EffectiveWidgetBackgroundEffect);
                mirror.ApplyAppearancePreview(normalizedMode, normalizedMotion, normalizedPosition,
                    alwaysOnTop, clickThrough, autoHideOnHover, normalizedOpacity, forceRefresh);
                if (mirror.IsVisible) continue;
                bool showActivated = mirror.ShowActivated;
                mirror.ShowActivated = false;
                try { mirror.Show(); }
                finally { mirror.ShowActivated = showActivated; }
            }
        }
        else
        {
            CloseWidgetMirrors();
        }
    }

    /// <summary>Applies text color, background color, effect, and appearance in one widget refresh pass.</summary>
    /// <param name="textMode">Text color mode to preview.</param>
    /// <param name="textColor">Custom text color to preview.</param>
    /// <param name="backgroundMode">Background color mode to preview.</param>
    /// <param name="backgroundColor">Custom background color to preview.</param>
    /// <param name="effect">Background effect to preview.</param>
    internal void ApplyWidgetOverlayAppearancePreview(string textMode, string? textColor, string backgroundMode,
        string? backgroundColor, string effect, bool enabled, string mode, string motion, string position,
        bool alwaysOnTop, bool clickThrough, bool autoHideOnHover, bool allScreens, int opacityPercent)
    {
        var nextText = (WidgetTextColorLogic.NormalizeMode(textMode), WidgetTextColorLogic.NormalizeHexColor(textColor));
        var nextBackground = (WidgetTextColorLogic.NormalizeBackgroundMode(backgroundMode),
            WidgetTextColorLogic.NormalizeHexColor(backgroundColor));
        string nextEffect = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
        bool colorsChanged = _widgetTextColorPreview != nextText ||
            _widgetBackgroundColorPreview != nextBackground ||
            !string.Equals(_widgetBackgroundEffectPreview, nextEffect, StringComparison.Ordinal);
        _widgetTextColorPreview = nextText;
        _widgetBackgroundColorPreview = nextBackground;
        _widgetBackgroundEffectPreview = nextEffect;
        ApplyWidgetAppearancePreview(enabled, mode, motion, position, alwaysOnTop, clickThrough,
            autoHideOnHover, allScreens, opacityPercent, forceRefresh: colorsChanged);
    }

    /// <summary>Applies a transient desktop widget text color preview without saving settings.</summary>
    internal void ApplyWidgetTextColorPreview(string mode, string? color)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(color);
        _widgetTextColorPreview = (normalizedMode, normalizedColor);
        _widget?.ApplyTextColorAppearance(normalizedMode, normalizedColor);
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.ApplyTextColorAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Applies a transient taskbar widget text color preview without saving settings.</summary>
    internal void ApplyTaskbarTextColorPreview(string mode, string? color)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(color);
        _taskbarTextColorPreview = (normalizedMode, normalizedColor);
        _taskbarPanel?.SetTextColor(normalizedMode, normalizedColor);
        _taskbarWidget?.ApplyTextColorAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Applies a transient desktop widget background color preview without saving settings.</summary>
    internal void ApplyWidgetBackgroundColorPreview(string mode, string? color)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(color);
        _widgetBackgroundColorPreview = (normalizedMode, normalizedColor);
        _widget?.ApplyBackgroundColorAppearance(normalizedMode, normalizedColor);
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.ApplyBackgroundColorAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Applies a transient taskbar widget background color preview without saving settings.</summary>
    internal void ApplyTaskbarBackgroundColorPreview(string mode, string? color)
    {
        string normalizedMode = WidgetTextColorLogic.NormalizeBackgroundMode(mode);
        string normalizedColor = WidgetTextColorLogic.NormalizeHexColor(color);
        _taskbarBackgroundColorPreview = (normalizedMode, normalizedColor);
        _taskbarPanel?.SetBackgroundColor(normalizedMode, normalizedColor);
        _taskbarWidget?.ApplyBackgroundColorAppearance(normalizedMode, normalizedColor);
    }

    /// <summary>Applies a transient desktop widget background effect preview without saving settings.</summary>
    internal void ApplyWidgetBackgroundEffectPreview(string effect)
    {
        string normalized = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
        _widgetBackgroundEffectPreview = normalized;
        EnsurePrimaryWidgetSurface();
        _widget?.ApplyBackgroundEffectAppearance(normalized);
        bool needsLayered = ScheduleWidgetWindow.RequiresLayeredSurface(normalized);
        if (_widgetMirrors.Any(mirror => mirror.UsesLayeredSurface != needsLayered))
        {
            SynchronizeWidgetMirrors(true);
            return;
        }
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.ApplyBackgroundEffectAppearance(normalized);
    }

    /// <summary>Applies a transient taskbar widget background effect preview without saving settings.</summary>
    internal void ApplyTaskbarBackgroundEffectPreview(string effect)
    {
        string normalized = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
        _taskbarBackgroundEffectPreview = normalized;
        _taskbarPanel?.SetBackgroundEffect(normalized);
        EnsureTaskbarDashboardSurface();
        _taskbarWidget?.ApplyBackgroundEffectAppearance(normalized);
    }

    /// <summary>Applies taskbar text color, background color, effect, and appearance with one panel sync.</summary>
    /// <param name="textMode">Text color mode to preview.</param>
    /// <param name="textColor">Custom text color to preview.</param>
    /// <param name="backgroundMode">Background color mode to preview.</param>
    /// <param name="backgroundColor">Custom background color to preview.</param>
    /// <param name="effect">Background effect to preview.</param>
    internal void ApplyTaskbarOverlayAppearancePreview(string textMode, string? textColor, string backgroundMode,
        string? backgroundColor, string effect, bool enabled, string mode, string monitorMode, int opacityPercent)
    {
        var nextText = (WidgetTextColorLogic.NormalizeMode(textMode), WidgetTextColorLogic.NormalizeHexColor(textColor));
        var nextBackground = (WidgetTextColorLogic.NormalizeBackgroundMode(backgroundMode),
            WidgetTextColorLogic.NormalizeHexColor(backgroundColor));
        string nextEffect = WidgetTextColorLogic.NormalizeBackgroundEffect(effect);
        bool colorsChanged = _taskbarTextColorPreview != nextText ||
            _taskbarBackgroundColorPreview != nextBackground ||
            !string.Equals(_taskbarBackgroundEffectPreview, nextEffect, StringComparison.Ordinal);
        _taskbarTextColorPreview = nextText;
        _taskbarBackgroundColorPreview = nextBackground;
        _taskbarBackgroundEffectPreview = nextEffect;
        ApplyTaskbarAppearancePreview(enabled, mode, monitorMode, opacityPercent, forceRefresh: colorsChanged);
    }

    /// <summary>Restores the widget state captured before the appearance preview began.</summary>
    internal void RestoreWidgetAppearancePreview()
    {
        if (!_widgetAppearancePreviewActive && _widgetTextColorPreview is null &&
            _widgetBackgroundColorPreview is null && _widgetBackgroundEffectPreview is null) return;
        bool wasActive = _widgetAppearancePreviewActive;
        _widgetAppearancePreviewActive = false;
        _widgetAppearancePreviewOptions = null;
        _widgetTextColorPreview = null;
        _widgetBackgroundColorPreview = null;
        _widgetBackgroundEffectPreview = null;
        if (!wasActive)
        {
            _widget?.ClearAppearancePreview();
            foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
                mirror.ClearAppearancePreview();
            EnsurePrimaryWidgetSurface();
            if (Settings.WidgetEnabled && Settings.WidgetShowOnAllScreens && _widget?.IsVisible == true)
                SynchronizeWidgetMirrors(true);
            return;
        }
        if (!_widgetExistedBeforePreview)
        {
            _widget?.Close();
            CloseWidgetMirrors();
            return;
        }
        _widget?.ClearAppearancePreview();
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.ClearAppearancePreview();
        EnsurePrimaryWidgetSurface();
        if (_widgetVisibleBeforePreview)
        {
            _widget?.Show();
            if (Settings.WidgetEnabled && Settings.WidgetShowOnAllScreens)
                SynchronizeWidgetMirrors(true);
            else
                CloseWidgetMirrors();
        }
        else
        {
            HideDesktopWidgets();
            CloseWidgetMirrors();
        }
    }

    /// <summary>Applies a theme and refreshes theme-dependent views.</summary>
    /// <param name="themeId">Theme identifier to apply.</param>
    internal void ApplyThemePreview(string themeId)
    {
        ThemeManager.Apply(this, themeId);
        _widget?.RefreshSchedule();
        RefreshWidgetMirrors();
        _taskbarWidget?.RefreshSchedule();
        _mainWindow?.RefreshThemeDependentViews();
        _taskbarPanel?.RefreshSchedule();
        _taskbarPanel?.RefreshTheme();
        ThemeChanged?.Invoke();
    }

    /// <summary>Reapplies saved settings across theme, schedulers, widget, and dependent views after a save.</summary>
    internal void RefreshDependentViews()
    {
        _taskbarAppearancePreview = null;
        _widgetAppearancePreviewActive = false;
        _widgetAppearancePreviewOptions = null;
        _widgetTextColorPreview = null;
        _taskbarTextColorPreview = null;
        _widgetBackgroundColorPreview = null;
        _taskbarBackgroundColorPreview = null;
        _widgetBackgroundEffectPreview = null;
        _taskbarBackgroundEffectPreview = null;
        _widget?.ClearAppearancePreview();
        foreach (ScheduleWidgetWindow mirror in _widgetMirrors.ToArray())
            mirror.ClearAppearancePreview();
        EnsurePrimaryWidgetSurface();
        ThemeManager.Apply(this, Settings.ThemeId);
        ThemeChanged?.Invoke();
        _reminders?.Refresh();
        _additionalReminders?.Refresh();
        _autoLock?.Refresh();
        _ = RefreshLockScreenSchedulerAsync();
        WidgetVisibilityAction action = WidgetLifecycleLogic.ForSettingsChange(_widgetSettingEnabled, Settings.WidgetEnabled);
        if (action == WidgetVisibilityAction.Show)
            ShowWidget();
        else if (action == WidgetVisibilityAction.Hide)
        {
            HideDesktopWidgets();
            CloseWidgetMirrors();
        }
        _widgetSettingEnabled = Settings.WidgetEnabled;
        _widget?.RefreshSchedule();
        if (Settings.WidgetEnabled && Settings.WidgetShowOnAllScreens && _widget?.IsVisible == true)
            SynchronizeWidgetMirrors(true);
        else
            CloseWidgetMirrors();
        RefreshWidgetMirrors();
        // Sync handles enable/disable/mode changes and refresh; avoid hard
        // recreate on every refresh because first-run/background refreshes can
        // tear down a healthy panel.
        SynchronizeTaskbarWidget();
        _mainWindow?.RefreshOverview();
    }

    /// <summary>Applies a transient taskbar widget appearance preview without saving settings.</summary>
    /// <param name="enabled">Whether the preview shows the taskbar widget.</param>
    /// <param name="mode">Taskbar panel host mode ("auto", "embedded", or "overlay").</param>
    /// <param name="monitorMode">Taskbar screen selection ("primary" or "all").</param>
    /// <param name="opacityPercent">Taskbar widget background opacity percentage (30..100).</param>
    internal void ApplyTaskbarAppearancePreview(bool enabled, string mode, string monitorMode, int opacityPercent,
        bool forceRefresh = false)
    {
        if (_isShuttingDown) return;
        string normalizedHostMode = TaskbarPanelPolicy.NormalizeHostModeToken(mode);
        string normalizedMonitorMode = TaskbarPanelPolicy.NormalizeScreenMode(monitorMode) == TaskbarScreenMode.All
            ? AppSettings.TaskbarWidgetMonitorModeAll
            : AppSettings.TaskbarWidgetMonitorModePrimary;
        int normalizedOpacity = WidgetSettingsLogic.NormalizeOpacityPercent(opacityPercent);
        bool onlyOpacityChanged = !forceRefresh && _taskbarAppearancePreview is { } previous &&
            previous.Enabled == enabled &&
            previous.Mode == normalizedHostMode &&
            previous.MonitorMode == normalizedMonitorMode &&
            previous.OpacityPercent != normalizedOpacity;
        _taskbarAppearancePreview = (enabled, normalizedHostMode, normalizedMonitorMode, normalizedOpacity);
        if (onlyOpacityChanged && enabled && _taskbarPanel is not null &&
            _taskbarPanel.HostModeToken == normalizedHostMode)
        {
            _taskbarPanel.SetOpacityPercent(normalizedOpacity);
            _taskbarWidget?.ApplyTaskbarOpacityPreview(normalizedOpacity);
            return;
        }
        SynchronizeTaskbarWidget();
    }

    /// <summary>Restores the taskbar widget state captured before the appearance preview began.</summary>
    internal void RestoreTaskbarAppearancePreview()
    {
        if (_taskbarAppearancePreview is null && _taskbarTextColorPreview is null &&
            _taskbarBackgroundColorPreview is null && _taskbarBackgroundEffectPreview is null) return;
        _taskbarAppearancePreview = null;
        _taskbarTextColorPreview = null;
        _taskbarBackgroundColorPreview = null;
        _taskbarBackgroundEffectPreview = null;
        SynchronizeTaskbarWidget();
    }

    /// <summary>Creates, refreshes, or disposes the taskbar panel to match effective settings and support state.</summary>
    private void SynchronizeTaskbarWidget()
    {
        try
        {
            string mode = EffectiveTaskbarWidgetMode;
            string monitorMode = EffectiveTaskbarWidgetMonitorMode;
            TaskbarWidgetAvailability availability = TaskbarWidgetSupport.Inspect();
            if (!_isShuttingDown && EffectiveTaskbarWidgetEnabled && availability.CanEnable)
            {
                if (_taskbarPanel is not null && _taskbarPanel.HostModeToken != mode)
                {
                    _taskbarPanel.Dispose();
                    _taskbarPanel = null;
                }
                if (_taskbarPanel is null)
                {
                    // Only renderer choice is transient. Clock and schedules always use
                    // the shared saved settings, including later successful Save updates.
                    _taskbarPanel = new TaskbarCountdownPanel(new AppSettings
                    {
                        TaskbarWidgetHostMode = mode,
                        TaskbarWidgetMonitorMode = monitorMode,
                        TaskbarWidgetOpacityPercent = EffectiveTaskbarWidgetOpacityPercent,
                        TaskbarWidgetTextMode = EffectiveTaskbarTextMode,
                        TaskbarWidgetTextColor = EffectiveTaskbarTextColor,
                        TaskbarWidgetBackgroundMode = EffectiveTaskbarBackgroundMode,
                        TaskbarWidgetBackgroundColor = EffectiveTaskbarBackgroundColor,
                        TaskbarWidgetBackgroundEffect = EffectiveTaskbarBackgroundEffect
                    },
                        ShowTaskbarDetail, PublishTaskbarStatus,
                        null, () => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
                            _taskbarTimeZoneCache.Resolve(Settings.TimeZoneId,
                                id => PrayerScheduleService.ResolveTimeZone(id ?? string.Empty))).DateTime,
                        date => PrayerScheduleService.ForDate(date, Settings), true,
                        publishDiagnostic: PublishTaskbarDiagnostic);
                    WriteMemorySnapshot("taskbar-panel-created");
                }
                else
                {
                    _taskbarPanel.SetScreenMode(TaskbarPanelPolicy.NormalizeScreenMode(monitorMode));
                    _taskbarPanel.SetOpacityPercent(EffectiveTaskbarWidgetOpacityPercent);
                    _taskbarPanel.SetTextColor(EffectiveTaskbarTextMode, EffectiveTaskbarTextColor);
                    _taskbarPanel.SetBackgroundColor(EffectiveTaskbarBackgroundMode, EffectiveTaskbarBackgroundColor);
                    _taskbarPanel.SetBackgroundEffect(EffectiveTaskbarBackgroundEffect);
                    _taskbarPanel.RefreshSchedule();
                    _taskbarPanel.RefreshTheme();
                }
                EnsureTaskbarDashboardSurface();
                _taskbarWidget?.RefreshSchedule();
                _taskbarWidget?.ApplyTaskbarOpacityPreview(EffectiveTaskbarWidgetOpacityPercent);
                _taskbarWidget?.ApplyTextColorAppearance(EffectiveTaskbarTextMode, EffectiveTaskbarTextColor);
                _taskbarWidget?.ApplyBackgroundColorAppearance(EffectiveTaskbarBackgroundMode, EffectiveTaskbarBackgroundColor);
                _taskbarWidget?.ApplyBackgroundEffectAppearance(EffectiveTaskbarBackgroundEffect);
            }
            else
            {
                _taskbarPanel?.Dispose();
                _taskbarPanel = null;
                _taskbarWidget?.ClosePermanently();
                _taskbarWidget = null;
                if (!_isShuttingDown)
                    PublishTaskbarStatus(EffectiveTaskbarWidgetEnabled && !availability.CanEnable
                        ? availability.Message
                        : string.Empty);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("app.taskbar-widget-sync", ex);
            try { _taskbarPanel?.Dispose(); }
            catch (Exception disposeEx) { AppLogger.Write("app.taskbar-widget-sync.dispose", disposeEx); }
            _taskbarPanel = null;
        }
    }

    /// <summary>Publishes the taskbar widget status to the Settings window.</summary>
    /// <param name="status">User-facing status text.</param>
    private void PublishTaskbarStatus(string status)
    {
        _taskbarStatus = status;
        _mainWindow?.SetTaskbarWidgetStatus(status);
    }

    /// <summary>Writes one privacy-safe technical taskbar diagnostic.</summary>
    /// <param name="diagnostic">Diagnostic event.</param>
    private static void PublishTaskbarDiagnostic(TaskbarDiagnosticEvent diagnostic) =>
        AppLogger.WriteInfo(diagnostic.Context, diagnostic.Message);

    /// <summary>Logs one rate-limited memory snapshot without forcing garbage collection.</summary>
    /// <param name="stage">Startup or periodic stage token.</param>
    private void WriteMemorySnapshot(string stage)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!_memoryLimiter.ShouldWrite("memory.snapshot:" + stage, now)) return;
        PublishTaskbarDiagnostic(TaskbarDiagnosticEvents.MemorySnapshot(
            stage, TaskbarMemoryTelemetry.Read(), now));
    }

    /// <summary>Starts the periodic 30-second memory telemetry timer.</summary>
    private void StartMemoryTelemetryTimer()
    {
        if (_memoryTimer is not null) return;
        _memoryTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _memoryTimer.Tick += (_, _) => WriteMemorySnapshot("periodic");
        _memoryTimer.Start();
    }

    /// <summary>Recreates the taskbar dashboard when the effective taskbar effect changes composition surface.</summary>
    private void EnsureTaskbarDashboardSurface()
    {
        if (_taskbarWidget is null) return;
        bool needsLayered = ScheduleWidgetWindow.RequiresLayeredSurface(EffectiveTaskbarBackgroundEffect);
        if (_taskbarWidget.UsesLayeredSurface == needsLayered) return;
        bool wasVisible = _taskbarWidget.IsVisible;
        _taskbarWidget.ClosePermanently();
        _taskbarWidget = null;
        if (wasVisible && !_isShuttingDown && EffectiveTaskbarWidgetEnabled) ShowTaskbarDetail();
    }

    /// <summary>Shows the taskbar dashboard detail window, creating it if needed.</summary>
    private void ShowTaskbarDetail()
    {
        if (_isShuttingDown || !EffectiveTaskbarWidgetEnabled) return;
        if (_taskbarWidget is not null &&
            _taskbarWidget.UsesLayeredSurface != ScheduleWidgetWindow.RequiresLayeredSurface(EffectiveTaskbarBackgroundEffect))
        {
            _taskbarWidget.ClosePermanently();
            _taskbarWidget = null;
        }
        _taskbarWidget ??= new ScheduleWidgetWindow(Settings, true, EffectiveTaskbarBackgroundEffect);
        _taskbarWidget.ApplyTaskbarOpacityPreview(EffectiveTaskbarWidgetOpacityPercent);
        _taskbarWidget.ApplyTextColorAppearance(EffectiveTaskbarTextMode, EffectiveTaskbarTextColor);
        _taskbarWidget.ApplyBackgroundColorAppearance(EffectiveTaskbarBackgroundMode, EffectiveTaskbarBackgroundColor);
        _taskbarWidget.ApplyBackgroundEffectAppearance(EffectiveTaskbarBackgroundEffect);
        _taskbarWidget.WindowState = WindowState.Normal;
        if (!_taskbarWidget.IsVisible) _taskbarWidget.Show();
        _taskbarWidget.Activate();
    }

    /// <summary>Shuts down the application, restoring the lock screen first and aborting if restoration is unverified.</summary>
    internal async void ShutdownApplication()
    {
        if (_isShuttingDown) return;
        if (_mainWindow?.ConfirmUnsavedSettingsChanges() == false) return;
        _isShuttingDown = true;
        try
        {
            if (_lockScreenScheduler is not null)
            {
                LockScreenTransactionResult restoreResult = await _lockScreenScheduler.StopAndRestoreAsync();
                if (restoreResult == LockScreenTransactionResult.PendingVerification)
                {
                    _mainWindow?.SetLockScreenStatus("Lock screen belum bisa dipastikan; aplikasi tetap berjalan agar pemulihan bisa dicoba lagi.");
                    _isShuttingDown = false;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write("lock-screen.shutdown", ex);
            _mainWindow?.SetLockScreenStatus("Lock screen tidak dapat dipulihkan sekarang; aplikasi tetap berjalan untuk percobaan berikutnya.");
            _isShuttingDown = false;
            return;
        }

        ReleaseAndShutdown();
    }

    /// <summary>Runs one named shutdown cleanup step and logs its begin, end, and failure.</summary>
    /// <param name="step">Short stable step name.</param>
    /// <param name="action">Cleanup action.</param>
    private static void RunShutdownStep(string step, Action action)
    {
        long started = Stopwatch.GetTimestamp();
        AppLogger.WriteInfo($"app.shutdown-{step}", "phase=begin");
        try { action(); }
        catch (Exception ex) { AppLogger.Write($"app.shutdown-{step}", ex); }
        finally
        {
            long elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            AppLogger.WriteInfo($"app.shutdown-{step}", $"phase=end elapsedMs={elapsed}");
        }
    }

    /// <summary>Releases windows, tray, schedulers, and the single-instance mutex, then exits.</summary>
    private void ReleaseAndShutdown()
    {
        long shutdownStarted = Stopwatch.GetTimestamp();
        // Emergency guard: if any UI-thread cleanup blocks on Explorer or a COM call past the
        // budget, end the process instead of leaving a ghost in Task Manager.
        _shutdownWatchdog ??= new System.Threading.Timer(_ =>
        {
            AppLogger.WriteInfo("app.shutdown-watchdog",
                $"step=force-exit timeoutMs={(int)TaskbarPanelPolicy.ShutdownWatchdogTimeout.TotalMilliseconds}");
            Environment.Exit(0);
        }, null, TaskbarPanelPolicy.ShutdownWatchdogTimeout, Timeout.InfiniteTimeSpan);
        try
        {
            // Allow the real close first: Shutdown() must not be blocked by a
            // later cleanup failure leaving the window in hide-to-tray mode.
            _mainWindow?.AllowClose();
            RunShutdownStep("events", () =>
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                _updateReminderTimer?.Stop();
                _memoryTimer?.Stop();
                _memoryTimer = null;
            });
            RunShutdownStep("lock-screen", () => _lockScreenScheduler?.Dispose());
            RunShutdownStep("widget", () =>
            {
                _widget?.Close();
                CloseWidgetMirrors();
            });
            RunShutdownStep("panel-dispose", () => { _taskbarPanel?.Dispose(); _taskbarPanel = null; });
            RunShutdownStep("taskbar-widget", () => { _taskbarWidget?.ClosePermanently(); _taskbarWidget = null; });
            RunShutdownStep("tray", () => _tray?.Dispose());
            RunShutdownStep("reminders", () =>
            {
                _reminders?.Dispose();
                _additionalReminders?.Dispose();
                _autoLock?.Dispose();
            });
            long elapsed = (long)Stopwatch.GetElapsedTime(shutdownStarted).TotalMilliseconds;
            AppLogger.WriteInfo("app.shutdown-steps", $"phase=complete elapsedMs={elapsed}");
        }
        catch (Exception ex)
        {
            // A cleanup failure must not leave a half-shut app whose window can no longer be shown.
            AppLogger.Write("app.shutdown-cleanup", ex);
        }
        finally { Shutdown(); }
    }

    /// <summary>Releases taskbar panel, tray, schedulers, lock-screen scheduler, and the single-instance mutex on exit.</summary>
    /// <param name="e">Exit event arguments.</param>
    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.WriteInfo("app.exit", "phase=begin");
        RunShutdownStep("exit-events", () =>
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _updateReminderTimer?.Stop();
            _memoryTimer?.Stop();
            _memoryTimer = null;
        });
        RunShutdownStep("exit-panel", () => { _taskbarPanel?.Dispose(); _taskbarPanel = null; });
        RunShutdownStep("exit-widgets", () =>
        {
            _taskbarWidget?.ClosePermanently();
            _taskbarWidget = null;
            _tray?.Dispose();
            _reminders?.Dispose();
            _additionalReminders?.Dispose();
            _autoLock?.Dispose();
            _lockScreenScheduler?.Dispose();
            _singleInstanceMutex?.Dispose();
        });
        base.OnExit(e);
        _shutdownWatchdog?.Dispose();
        _shutdownWatchdog = null;
        AppLogger.WriteInfo("app.exit", "phase=end");
    }

    /// <summary>Starts or reuses the approved session helper before any image apply.</summary>
    private async Task PrepareLockScreenPermissionAsync()
    {
        if (_isShuttingDown || !Settings.LockScreenEnabled || !Settings.LockScreenOptIn) return;
        bool alreadyGranted = LockScreenCachePermissionClient.HasGranted;
        if (!alreadyGranted && !LockScreenSafetyProbe.Inspect().CanChangeTemporarily) return;
        try
        {
            if (alreadyGranted)
            {
                // A refresh after a successful approval must never reopen the UAC prompt
                // or disable the feature just because the helper missed one ping.
                bool alive = await Task.Run(LockScreenCachePermissionClient.TryPingApprovedServer);
                if (!alive)
                    AppLogger.WriteInfo("lock-screen.permission-refresh",
                        "helper-unavailable feature=unchanged action=retry-on-next-apply");
                return;
            }
            await Task.Run(LockScreenCachePermissionClient.PrepareServer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            AppLogger.Write("lock-screen.permission-startup", ex);
            if (alreadyGranted) return;
            Settings.LockScreenEnabled = false;
            try { SettingsStore.Save(Settings); }
            catch (Exception saveError) { AppLogger.Write("lock-screen.permission-save", saveError); }
            // Reflect the disabled state in the form before showing the explanation;
            // ReloadSettingsFromApp resets the status text, so set the message after it.
            _mainWindow?.ReloadSettingsFromApp();
            _mainWindow?.SetLockScreenStatus(
                "Windows belum memberi izin administrator untuk fitur gambar. Anda bisa mencoba lagi dari Pengaturan.");
        }
    }

    /// <summary>Refreshes the lock-screen scheduler, surfacing failures as a status message.</summary>
    /// <returns>A task representing the asynchronous refresh.</returns>
    private async Task RefreshLockScreenSchedulerAsync()
    {
        if (_isShuttingDown) return;
        try
        {
            await PrepareLockScreenPermissionAsync();
            if (_isShuttingDown || _lockScreenScheduler is null) return;
            await _lockScreenScheduler.RefreshAsync(DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            AppLogger.Write("lock-screen.refresh", ex);
            _mainWindow?.SetLockScreenStatus("Lock screen belum bisa dipastikan; perubahan ditahan demi keamanan.");
        }
    }

    /// <summary>True when a pending lock-screen restore journal is blocking install/uninstall.</summary>
    internal bool HasPendingLockScreenRecovery => _lockScreenScheduler?.HasPendingRecovery == true;

    /// <summary>Reconciles desktop widget windows when monitors are added, removed, or rearranged.</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_isShuttingDown) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (_isShuttingDown) return;
            if (_widget is not null && _widget.IsVisible)
                _widget.RestoreFixedPlacement();
            bool widgetVisible = _widget?.IsVisible == true &&
                (_widgetAppearancePreviewOptions is not { } preview || preview.Enabled);
            if (EffectiveWidgetAllScreens && widgetVisible)
                SynchronizeWidgetMirrors(true);
            else if (!EffectiveWidgetAllScreens || !widgetVisible)
                CloseWidgetMirrors();
        });
    }

    /// <summary>Reconciles scheduling and application-owned derived cache state after power resume.</summary>
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _isShuttingDown || _lockScreenScheduler is null) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (_isShuttingDown || _lockScreenScheduler is null) return;
            try
            {
                AppLogger.WriteInfo("lock-screen.power.resume",
                    $"transaction={(_lockScreenScheduler.HasActiveImage ? "active" : "inactive")} visual=unverified");
                await _lockScreenScheduler.HandlePowerResumeAsync(DateTimeOffset.UtcNow);
            }
            catch (Exception ex)
            {
                AppLogger.Write("lock-screen.power-resume", ex);
                _mainWindow?.SetLockScreenStatus("Lock screen belum bisa dipastikan setelah perangkat aktif kembali; pemulihan akan dicoba lagi.");
            }
        });
    }

    /// <summary>Logs active sessions and resumes deferred restoration on unlock.</summary>
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (_isShuttingDown) return;
        string context = e.Reason switch
        {
            SessionSwitchReason.SessionLock => "lock-screen.session.lock",
            SessionSwitchReason.SessionUnlock => "lock-screen.session.unlock",
            _ => string.Empty
        };
        if (context.Length > 0 && _lockScreenScheduler?.HasActiveImage == true)
            AppLogger.WriteInfo(context, "transaction=active visual=unverified");
        if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            Dispatcher.InvokeAsync(() => _reminders?.FlushDeferred());
            Dispatcher.InvokeAsync(RecoverOnUnlockAsync);
        }
    }

    private async Task RecoverOnUnlockAsync()
    {
        if (_isShuttingDown || _lockScreenScheduler is not { IsRestoreOnly: false } scheduler) return;
        try { await scheduler.HandleSessionUnlockAsync(DateTimeOffset.UtcNow); }
        catch (Exception ex) { AppLogger.Write("lock-screen.unlock-recovery", ex); }
        await RetryOwnedLockScreenHistoryAsync();
    }

    private async Task RetryOwnedLockScreenHistoryAsync()
    {
        if (_isShuttingDown || _lockScreenScheduler is not { IsRestoreOnly: false } scheduler ||
            _ownedLockScreenHistory is not { } history) return;
        try
        {
            await scheduler.InspectCacheAsync(snapshot =>
            {
                history.Retry(snapshot, CancellationToken.None);
                return true;
            });
        }
        catch (Exception ex) { AppLogger.Write("lock-screen.owned-history", ex); }
    }

    /// <summary>Restores the previous lock-screen state immediately, without waiting for the scheduled restore.</summary>
    /// <returns>The transaction outcome, or null when the scheduler is unavailable or the attempt failed.</returns>
    internal async Task<LockScreenTransactionResult?> RestoreLockScreenNowAsync()
    {
        if (_lockScreenScheduler is null) return null;
        try
        {
            return await _lockScreenScheduler.RequestRestoreNowAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Write("lock-screen.restore-now", ex);
            _mainWindow?.SetLockScreenStatus(
                "Pemulihan lock screen belum berhasil; aplikasi tetap berjalan untuk percobaan berikutnya.");
            return null;
        }
    }

    /// <summary>Builds the fixed ten-cell lock-screen history view for the cleanup dialog.</summary>
    internal async Task<LockScreenHistoryView> GetLockScreenHistoryViewAsync()
    {
        return await Task.Run(() =>
        {
            var cleanup = new WindowsLockScreenHistoryCleanup(trace: AppLogger.WriteInfo);
            IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
            LockScreenHistorySlot? policy = WindowsLockScreenHistoryCleanup.TryReadPolicySlot(out string? policyReason);
            LockScreenSafetyInfo safety = LockScreenSafetyProbe.Inspect();
            LockScreenActiveImages? active = new WindowsLockScreenNativePlatform()
                .ReadActiveImages(CancellationToken.None);
            string[] activeHashes = active is null
                ? []
                : new[] { active.RenderedHash, active.SourceHash }
                    .Where(hash => !string.IsNullOrEmpty(hash))
                    .Select(hash => hash!)
                    .ToArray();
            return LockScreenHistoryView.BuildWithActive(slots, policy, policyReason, safety.ManagedByPolicy,
                safety.PolicySource, safety.Message, activeHashes);
        });
    }

    /// <summary>Serializes app-owned image cleanup with lock-screen recovery and history maintenance.</summary>
    internal Task<(long Freed, bool ManagedImagesKept)> ClearLockScreenImageCopiesAsync() =>
        _lockScreenScheduler?.RunCacheMaintenanceAsync(StorageMaintenance.ClearLockScreenImages) ??
        Task.FromResult((0L, true));

    /// <summary>Deletes only explicitly selected lock-screen history slots.</summary>
    internal async Task<LockScreenHistoryCleanupOutcome> DeleteLockScreenHistorySlotsAsync(
        IReadOnlyList<LockScreenHistorySlot> slots)
    {
        if (slots.Count == 0)
            return new LockScreenHistoryCleanupOutcome(false, "Tidak ada slot yang dipilih.");
        if (_lockScreenScheduler is not { } scheduler)
            return new LockScreenHistoryCleanupOutcome(false, "Lock screen belum siap.");
        try
        {
            var cleanup = new WindowsLockScreenHistoryCleanup(trace: AppLogger.WriteInfo);
            LockScreenHistoryCleanupResult result = await scheduler.RunCacheMaintenanceAsync(() =>
                cleanup.DeleteSelectedSlots(slots, CancellationToken.None));
            string message = result.RemovedSlots + " slot dibersihkan; " +
                result.KeptSlots + " slot lain dipertahankan.";
            if (result.SkippedSlots > 0)
                message += "\n" + string.Join("\n", result.SkipReasons);
            return new LockScreenHistoryCleanupOutcome(true, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            AppLogger.Write("lock-screen.history-cleanup", ex);
            return new LockScreenHistoryCleanupOutcome(false,
                ex is UnauthorizedAccessException
                    ? "Izin sistem ditolak. Setujui permintaan administrator lalu coba lagi."
                    : "Riwayat belum bisa dibersihkan. Coba lagi nanti.");
        }
    }

    /// <summary>Applies the real lock-screen image for one minute, then restores automatically.</summary>
    /// <returns>The outcome of the test transaction.</returns>
    internal async Task<LockScreenTransactionResult> TestLockScreenNowAsync()
    {
        if (!Settings.LockScreenEnabled || !Settings.LockScreenOptIn)
            throw new InvalidOperationException("Simpan persetujuan lock screen sebelum menjalankan uji.");
        if (_lockScreenScheduler is null)
            throw new InvalidOperationException("Lock screen belum siap.");
        if (_lockScreenScheduler.HasPendingRecovery)
            throw new InvalidOperationException("Pemulihan lock screen masih tertunda; selesaikan dulu sebelum menguji.");
        return await _lockScreenScheduler.ApplyTestAsync(
            DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    /// <summary>Cancels a pending lock-screen recovery after explicit user confirmation.</summary>
    /// <returns>A task that completes after the recovery journal is cleared.</returns>
    internal async Task CancelLockScreenRecoveryAsync()
    {
        if (_lockScreenScheduler is not null)
            await _lockScreenScheduler.CancelPendingRecoveryAsync();
        Settings.LockScreenEnabled = false;
        Settings.LockScreenOptIn = false;
        SettingsStore.Save(Settings);
        _mainWindow?.SetLockScreenStatus(
            "Pemulihan lock screen dibatalkan. Gambar lock screen dibiarkan seperti saat ini; catatan pemulihan dihapus.");
    }

    /// <summary>Closes the lock-screen restore journal before an update without blocking it.</summary>
    /// <remarks>
    /// One normal restore attempt runs first. An unresolved or failed verification is forced
    /// closed immediately; the update continues even when verification cannot be proven.
    /// </remarks>
    /// <param name="progress">Optional callback used by the update window.</param>
    /// <param name="cancellationToken">Cancels the preflight when the update window closes.</param>
    /// <returns>Always true unless the preflight was cancelled.</returns>
    internal async Task<bool> EnsureLockScreenReadyForUpdateAsync(
        Action<LockScreenRecoveryProgress>? progress,
        CancellationToken cancellationToken)
    {
        LockScreenImageScheduler? scheduler = _lockScreenScheduler;
        if (scheduler is null) return true;
        try
        {
            LockScreenTransactionResult result = await scheduler.StopAndRestoreAsync();
            if (UpdateRecoveryPolicy.IsReady(result))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return true;
            }
            progress?.Invoke(new LockScreenRecoveryProgress(0, scheduler.RestoreDeadlineUtc));
        }
        catch (OperationCanceledException)
        {
            // Closing the update window must not leave the scheduler in restore-only mode.
            await ResumeLockScreenAfterUpdateCancelAsync();
            throw;
        }
        catch (Exception ex)
        {
            AppLogger.Write("update.lock-screen-restore", ex);
        }

        try
        {
            await scheduler.ForceRestoreForUpdateAsync();
            _mainWindow?.SetLockScreenStatus(
                "Pemulihan lock screen diselesaikan secara paksa; pembaruan tetap dilanjutkan.");
        }
        catch (OperationCanceledException)
        {
            await ResumeLockScreenAfterUpdateCancelAsync();
            throw;
        }
        catch (Exception ex)
        {
            AppLogger.Write("update.lock-screen-force", ex);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    /// <summary>Detects location on first run and persists the resolved settings.</summary>
    private async Task RunFirstRunLocationDetectionAsync()
    {
        if (_isShuttingDown) return;
        try
        {
            try { SettingsStore.Save(Settings); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { AppLogger.Write("settings.first-run-save", ex); }

            bool detected = await TryDetectDeviceLocationForFirstRunAsync().ConfigureAwait(false);
            if (!detected)
                detected = await TryDetectNetworkLocationForFirstRunAsync().ConfigureAwait(false);

            if (!detected)
            {
                ApplyDefaultFirstRunLocation();
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (_isShuttingDown) return;
                try { SettingsStore.Save(Settings); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { AppLogger.Write("settings.first-run-save", ex); }
                _mainWindow?.ReloadSettingsFromApp();
                RefreshDependentViews();
            });
        }
        catch (Exception ex)
        {
            AppLogger.Write("location.first-run", ex);
        }
    }

    private void ApplyDefaultFirstRunLocation()
    {
        Settings.Latitude = -6.4336368;
        Settings.Longitude = 107.1934549;
        Settings.LocationName = "Bojongmangu, Bekasi";
        Settings.TimeZoneId = "Asia/Jakarta";
        Settings.ElevationMeters = 55;
        var method = LocationDefaults.ResolveAutoCalculationMethod("ID", Settings.TimeZoneId, Settings.MethodId);
        Settings.MethodId = method.Id;
        Settings.CalculationStandard = method.Name;
    }

    private async Task<bool> TryDetectDeviceLocationForFirstRunAsync()
    {
        try
        {
            DeviceLocationResult? result = await Dispatcher.InvokeAsync(async () =>
            {
                var service = new DeviceLocationService();
                return await service.DetectAsync();
            }).Task.Unwrap();
            if (result.Status != DeviceLocationStatus.Success || !result.Latitude.HasValue || !result.Longitude.HasValue)
                return false;
            return await ApplyFirstRunCoordinatesAsync(result.Latitude.Value, result.Longitude.Value, null).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLogger.Write("location.first-run-device", ex);
            return false;
        }
    }

    private async Task<bool> TryDetectNetworkLocationForFirstRunAsync()
    {
        try
        {
            var service = new LocationDetectionService();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            NetworkLocationResult result = await service.DetectNetworkLocationAsync(cts.Token).ConfigureAwait(false);
            ProviderLocation best = result.ProvidersAgree ? result.IpApi : result.IpApi;
            if (!result.ProvidersAgree)
            {
                // Jika provider tidak selaras, tetap coba titik tengah; lebih baik daripada default kasar.
                var mid = LocationDetectionService.Midpoint(result.IpApi, result.IpWho);
                best = result.IpApi with { Latitude = mid.Latitude, Longitude = mid.Longitude };
            }
            if (!double.IsFinite(best.Latitude) || !double.IsFinite(best.Longitude))
                return false;
            string? countryCode = best.CountryCode;
            return await ApplyFirstRunCoordinatesAsync(best.Latitude, best.Longitude, countryCode).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLogger.Write("location.first-run-network", ex);
            return false;
        }
    }

    private async Task<bool> ApplyFirstRunCoordinatesAsync(double latitude, double longitude, string? countryCodeHint)
    {
        try
        {
            OfflineLocationResult? place = null;
            try
            {
                place = await Task.Run(
                    () => OfflineReverseGeocoder.Current.FindNearest(latitude, longitude)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // The timezone lookup can still succeed without the offline name layer.
                AppLogger.Write("location.first-run-offline", ex);
            }
            string tz = await Task.Run(() => LocationDefaults.ResolveTimeZoneForCoordinates(latitude, longitude,
                place?.TimeZoneId ?? OfflineReverseGeocoder.FindBundledTimeZoneId(latitude, longitude))).ConfigureAwait(false);
            Settings.Latitude = latitude;
            Settings.Longitude = longitude;
            Settings.TimeZoneId = tz;
            Settings.LocationName = place?.DisplayName ?? "Lokasi terdeteksi";
            Settings.ElevationMeters = place?.ElevationMeters is int e ? Math.Clamp(e, 0, 9000) : 55;
            string? countryCode = place?.CountryCode ?? countryCodeHint;
            var method = LocationDefaults.ResolveAutoCalculationMethod(countryCode, tz, Settings.MethodId);
            Settings.MethodId = method.Id;
            Settings.CalculationStandard = method.Name;
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Write("location.first-run-apply", ex);
            return false;
        }
    }

    private UpdateWindow? _updateWindow;
    private DispatcherTimer? _updateReminderTimer;
    private UpdateRelease? _snoozedUpdate;
    private DateTimeOffset _updateReminderDueUtc;

    /// <summary>Checks GitHub quietly at startup and opens the update window only when something new exists.</summary>
    internal async Task AutoCheckForUpdatesAsync()
    {
        if (_isShuttingDown) return;
        // Capture before ConfigureAwait(false): the Dispatcher getter itself
        // calls VerifyAccess and throws when read from the worker thread.
        Dispatcher ui = Dispatcher;
        try
        {
            bool installed = StartupRegistration.IsInstalledPath(
                Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty) ?? AppContext.BaseDirectory);
            UpdateRelease? release = await new UpdateService()
                .CheckAsync(AppBranding.Version, installed, CancellationToken.None).ConfigureAwait(false);
            if (release is null || release.Tag == Settings.IgnoredUpdateVersion || _isShuttingDown) return;
            _ = ui.BeginInvoke(() => ShowUpdateWindow(release));
        }
        catch (Exception ex)
        {
            // Automatic checks stay silent; the window is reserved for explicit checks.
            AppLogger.Write("update.check", ex);
        }
    }

    /// <summary>Opens (or focuses) the update window.</summary>
    /// <param name="info">Known release to display, or null to check first.</param>
    /// <param name="autoInstall">True to start the download immediately after a confirmed reminder.</param>
    internal void ShowUpdateWindow(UpdateRelease? info = null, bool autoInstall = false)
    {
        if (_isShuttingDown) return;
        StopUpdateReminder();
        if (_updateWindow is not null)
        {
            _updateWindow.Activate();
            if (autoInstall) _updateWindow.BeginInstall();
            return;
        }
        _updateWindow = new UpdateWindow(this, info);
        _updateWindow.Closed += (_, _) => _updateWindow = null;
        _updateWindow.Show();
        if (autoInstall) _updateWindow.BeginInstall();
    }

    /// <summary>Defers the update offer and counts down until lock-screen recovery is finished.</summary>
    /// <param name="release">Release to remind the user about.</param>
    internal void SnoozeUpdate(UpdateRelease release)
    {
        if (_isShuttingDown) return;
        _snoozedUpdate = release;
        _updateReminderDueUtc = ResolveUpdateReminderDueUtc();
        if (_updateReminderTimer is null)
        {
            _updateReminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _updateReminderTimer.Tick += OnUpdateReminderTick;
        }
        _updateReminderTimer.Start();
        UpdateUpdateReminderTooltip();
    }

    /// <summary>Uses the journal deadline while recovery is active; otherwise falls back to 15 minutes.</summary>
    /// <returns>UTC time when the reminder popup may appear.</returns>
    private DateTimeOffset ResolveUpdateReminderDueUtc()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        LockScreenImageScheduler? scheduler = _lockScreenScheduler;
        return UpdateReminderPolicy.ResolveDue(
            now,
            scheduler?.HasActiveImage == true,
            scheduler?.HasPendingRecovery == true,
            scheduler?.RestoreDeadlineUtc);
    }

    /// <summary>Updates the tray countdown and opens the app-styled reminder when recovery is clear.</summary>
    /// <param name="sender">Timer source.</param>
    /// <param name="e">Event arguments.</param>
    private void OnUpdateReminderTick(object? sender, EventArgs e)
    {
        if (_isShuttingDown || _snoozedUpdate is null)
        {
            StopUpdateReminder();
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        LockScreenImageScheduler? scheduler = _lockScreenScheduler;
        if (scheduler?.HasPendingRecovery == true)
        {
            _updateReminderDueUtc = now + UpdateReminderPolicy.RecoveryPollDelay;
            _tray?.SetTooltip($"Pembaruan {_snoozedUpdate.Tag}: menunggu pemulihan lock screen");
            return;
        }
        if (scheduler?.HasActiveImage == true)
        {
            DateTimeOffset? deadline = scheduler.RestoreDeadlineUtc;
            if (deadline is { } value && value > now)
            {
                _updateReminderDueUtc = value;
                _tray?.SetTooltip($"Pembaruan {_snoozedUpdate.Tag}: pemulihan lock screen {UpdateReminderPolicy.FormatRemaining(value - now)}");
            }
            else
            {
                _updateReminderDueUtc = now + UpdateReminderPolicy.RecoveryPollDelay;
                _tray?.SetTooltip($"Pembaruan {_snoozedUpdate.Tag}: menunggu pemulihan lock screen");
            }
            return;
        }

        if (now < _updateReminderDueUtc)
        {
            _tray?.SetTooltip($"Pembaruan {_snoozedUpdate.Tag} diingatkan dalam {UpdateReminderPolicy.FormatRemaining(_updateReminderDueUtc - now)}");
            return;
        }

        UpdateRelease release = _snoozedUpdate;
        StopUpdateReminder();
        ShowUpdateReminder(release);
    }

    /// <summary>Paints the current countdown into the tray tooltip.</summary>
    private void UpdateUpdateReminderTooltip()
    {
        if (_snoozedUpdate is null) return;
        _tray?.SetTooltip($"Pembaruan {_snoozedUpdate.Tag} diingatkan dalam {UpdateReminderPolicy.FormatRemaining(_updateReminderDueUtc - DateTimeOffset.UtcNow)}");
    }

    /// <summary>Asks again with the app-styled dialog, then installs or snoozes once more.</summary>
    /// <param name="release">Release to offer.</param>
    private void ShowUpdateReminder(UpdateRelease release)
    {
        if (_isShuttingDown || _mainWindow is null) return;
        Window? owner = _mainWindow.IsVisible ? _mainWindow : null;
        bool install = ConfirmDialog.Ask(owner, "Pembaruan tersedia",
            $"Waktu tunggu selesai. Versi {release.Tag} sudah menunggu. Mau memasang sekarang?",
            "Pasang sekarang", "Nanti lagi", confirmIsDefault: true);
        if (install) ShowUpdateWindow(release, autoInstall: true);
        else SnoozeUpdate(release);
    }

    /// <summary>Stops the tray countdown and restores the default tooltip.</summary>
    private void StopUpdateReminder()
    {
        _updateReminderTimer?.Stop();
        _snoozedUpdate = null;
        _tray?.SetTooltip(AppBranding.DisplayName);
    }


    /// <summary>Remembers a release the user chose not to be offered again.</summary>
    /// <param name="tag">Release tag, e.g. v2.2.2.</param>
    internal void IgnoreUpdate(string tag)
    {
        Settings.IgnoredUpdateVersion = tag;
        SettingsStore.Save(Settings);
    }

    /// <summary>Launches the downloaded installer after this process exits so files are not locked.</summary>
    /// <param name="installerPath">Downloaded installer executable.</param>
    /// <param name="progress">Optional lock-screen restore progress callback.</param>
    /// <param name="cancellationToken">Cancels the restore wait when the update window closes.</param>
    /// <returns>Started, Cancelled, or LockScreenPending.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the update cannot be prepared or started.</exception>
    internal async Task<UpdateLaunchResult> InstallUpdateAsync(
        string installerPath,
        Action<LockScreenRecoveryProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("Pemasang tidak ditemukan.", installerPath);
        if (_isShuttingDown) return UpdateLaunchResult.Cancelled;

        // Resolve prompts and pending lock-screen recovery before starting the
        // installer: it waits only briefly for this process to exit.
        if (_mainWindow?.ConfirmUnsavedSettingsChanges() == false) return UpdateLaunchResult.Cancelled;
        if (!await EnsureLockScreenReadyForUpdateAsync(progress, cancellationToken))
            return UpdateLaunchResult.LockScreenPending;
        _isShuttingDown = true;

        // The installer waits for this process to exit (see /UPDATEMODE in the
        // NSIS script), so no PowerShell helper or console window is needed.
        var launcher = new ProcessStartInfo(installerPath)
        {
            UseShellExecute = true,
            Arguments = "/S /UPDATEMODE"
        };
        try
        {
            Process.Start(launcher);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppLogger.Write("update.launch", ex);
            await AbortUpdatePreparationAsync();
            throw new InvalidOperationException("Pemasang tidak bisa dijalankan: " + ex.Message, ex);
        }
        ReleaseAndShutdown();
        return UpdateLaunchResult.Started;
    }

    /// <summary>Stages a verified delta, writes its job, and hands it to the updater helper.</summary>
    /// <param name="plan">Verified update plan.</param>
    /// <param name="deltaZipPath">Downloaded and hash-checked delta zip.</param>
    /// <param name="progress">Optional lock-screen restore progress callback.</param>
    /// <param name="cancellationToken">Cancels the restore wait when the update window closes.</param>
    /// <returns>Started, Cancelled, or LockScreenPending.</returns>
    /// <remarks>Staging must stay on the UI thread: ReleaseAndShutdown touches windows and the tray.</remarks>
    /// <exception cref="InvalidOperationException">Thrown when the delta cannot be prepared.</exception>
    internal async Task<UpdateLaunchResult> InstallDeltaAsync(
        UpdatePlan plan,
        string deltaZipPath,
        Action<LockScreenRecoveryProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(deltaZipPath))
            throw new FileNotFoundException("Berkas pembaruan tidak ditemukan.", deltaZipPath);
        if (plan.Needed.Count == 0) return UpdateLaunchResult.Cancelled;
        if (_isShuttingDown) return UpdateLaunchResult.Cancelled;
        if (_mainWindow?.ConfirmUnsavedSettingsChanges() == false) return UpdateLaunchResult.Cancelled;
        if (!await EnsureLockScreenReadyForUpdateAsync(progress, cancellationToken))
            return UpdateLaunchResult.LockScreenPending;
        _isShuttingDown = true;

        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("Path aplikasi tidak dapat ditentukan.");
        string root = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory;
        string jobFolder = Path.Combine(StorageMaintenance.UpdateFolder, "jobs",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(jobFolder);
            string stage = Path.Combine(jobFolder, "stage");
            ZipFile.ExtractToDirectory(deltaZipPath, stage);
            foreach (ManifestFile file in plan.Needed)
            {
                string source = Path.Combine(stage, file.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(source) || new FileInfo(source).Length != file.Size ||
                    !string.Equals(await UpdatePlanner.ComputeSha256Async(source, CancellationToken.None),
                        file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Isi pembaruan tidak lolos pemeriksaan keutuhan.");
            }

            var job = new UpdateJob
            {
                TargetRoot = root,
                SourceFolder = stage,
                BackupFolder = Path.Combine(jobFolder, "backup"),
                JournalPath = Path.Combine(jobFolder, "journal.json"),
                Files = plan.Needed.Select(file => file.Path).ToList(),
                Deleted = plan.Deleted.ToList(),
                TargetVersion = plan.Manifest.Version,
                IsInstalled = StartupRegistration.IsInstalledPath(root)
            };
            string jobPath = Path.Combine(jobFolder, "job.json");
            job.Save(jobPath);

            // PublishSingleFile is false, so the helper needs the rest of the
            // application files next to it. Copy the whole folder, then give the
            // copy a different name so the locked AyoJamaah.exe can be replaced.
            string updateFolder = StorageMaintenance.UpdateFolder;
            Directory.CreateDirectory(updateFolder);
            foreach (string sourceFile in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(updateFolder, Path.GetRelativePath(root, sourceFile));
                string? parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(sourceFile, destination, overwrite: true);
            }
            string helper = Path.Combine(updateFolder, "Updater.exe");
            File.Copy(executable, helper, overwrite: true);
            var start = new ProcessStartInfo(helper)
            {
                UseShellExecute = true,
                WorkingDirectory = StorageMaintenance.UpdateFolder,
                Arguments = "--apply-update \"" + jobPath + "\" " +
                    Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
            };
            Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            await AbortUpdatePreparationAsync().ConfigureAwait(false);
            AppLogger.Write("update.stage-delta", ex);
            throw new InvalidOperationException("Pembaruan tidak bisa disiapkan: " + ex.Message, ex);
        }
        ReleaseAndShutdown();
        return UpdateLaunchResult.Started;
    }

    /// <summary>Resumes normal lock-screen scheduling after the user cancels a blocked update.</summary>
    internal async Task ResumeLockScreenAfterUpdateCancelAsync()
    {
        if (_isShuttingDown) return;
        LockScreenImageScheduler? scheduler = _lockScreenScheduler;
        if (scheduler is null) return;
        try { await scheduler.ResumeSchedulingAsync(DateTimeOffset.UtcNow); }
        catch (Exception ex) { AppLogger.Write("update.cancel-resume", ex); }
    }

    /// <summary>Restores scheduling after a cancelled update preparation.</summary>
    private async Task AbortUpdatePreparationAsync()
    {
        _isShuttingDown = false;
        if (_lockScreenScheduler is null) return;
        // Keep the resume on the UI thread; the scheduler recreates its DispatcherTimer there.
        try { await _lockScreenScheduler.ResumeSchedulingAsync(DateTimeOffset.UtcNow); }
        catch (Exception ex) { AppLogger.Write("update.prepare-resume", ex); }
    }

    /// <summary>Triggers an update check requested by the user.</summary>
    internal void CheckForUpdatesNow() => ShowUpdateWindow();

    /// <summary>Loads the application icon from the base directory, or null if it is missing.</summary>
    /// <returns>The decoded icon frame, or null when the icon file does not exist.</returns>
    internal static BitmapFrame? LoadApplicationIcon()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "AyoJamaah.ico");
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        var decoder = IconBitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return decoder.Frames.FirstOrDefault();
    }
}

