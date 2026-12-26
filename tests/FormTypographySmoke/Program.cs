extern alias ProductUi;

using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Expression = System.Linq.Expressions.Expression;

/// <summary>Smoke test verifying shared settings-form typography, spacing, focus, and dropdown contrast in a real WPF window.</summary>
internal static class Program
{
    /// <summary>Binding flags used for reflection access to non-public members.</summary>
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>Collected check failures for the final report.</summary>
    private static readonly List<string> Failures = [];
    /// <summary>Layout measurements captured for both form widths.</summary>
    private static readonly List<object> Layouts = [];
    /// <summary>Consequential settings flags forced false for the synthetic fixture.</summary>
    private static readonly string[] SafetyFlags = ["RemindersEnabled", "AutoLockEnabled", "LockScreenEnabled", "LockScreenOptIn", "StartupEnabled", "WidgetEnabled"];
    /// <summary>Last harness phase reached, kept in the report to localize unexpected crashes.</summary>
    private static string Phase = "init";
    /// <summary>Full exception text when the harness aborts unexpectedly.</summary>
    private static string? CrashDetail;
    /// <summary>TextBlock fields expected to use the shared paragraph help typography.</summary>
    private static readonly string[] HelpFields = ["OverviewCalculationNote", "OverviewCalendarStatus", "SelectedDateDetail", "HijriSelectedDateDetail", "SettingsScheduleDateLabel", "SettingsSchedulePreviewStatus", "NetworkLocationStatus", "GpsLocationStatus", "OfflineReverseGeocodeStatus", "LockScreenSafetyText"];
    /// <summary>Production field-specific overrides of the shared paragraph margin.</summary>
    private static readonly Dictionary<string, Thickness> HelpFieldMargins = new()
    {
        ["SelectedDateDetail"] = new Thickness(0, 0, 10, 0),
        ["HijriSelectedDateDetail"] = new Thickness(0, 0, 10, 0),
        ["SettingsSchedulePreviewStatus"] = new Thickness(3, 12, 3, 8),
        ["NetworkLocationStatus"] = new Thickness(0, 0, 0, 8),
        ["OfflineReverseGeocodeStatus"] = new Thickness(0, 8, 0, 0)
    };
    /// <summary>CheckBox fields whose labels must wrap with the shared typography.</summary>
    private static readonly string[] CheckboxFields = ["ReminderEnabledCheckBox", "WidgetEnabledCheckBox", "WidgetAllScreensCheckBox", "TaskbarWidgetAllScreensCheckBox", "StartupEnabledCheckBox", "StartHiddenCheckBox", "AutoLockEnabledCheckBox", "LockScreenCheckBox"];

    /// <summary>Runs the form typography smoke suite; returns 0 on success, 1 on failure.</summary>
    /// <returns>Process exit code.</returns>
    [STAThread]
    private static int Main()
    {
        string scratch = Environment.GetEnvironmentVariable("SMOKE_SCRATCH") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrayerAutomationSmoke", "scratch");
        string output = Path.Combine(scratch, "form-typography-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        Application? application = null;
        Window? window = null;
        bool isolated = false;
        try
        {
            if (System.Security.Principal.WindowsIdentity.GetCurrent().Owner is null)
                throw new InvalidOperationException("The isolated test requires a Windows user session.");
            application = CreateApplicationWithoutStartup();
            application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            application.DispatcherUnhandledException += (_, e) => { Failures.Add("Dispatcher: " + e.Exception.GetType().Name + ": " + e.Exception.Message); e.Handled = true; };
            Type appType = typeof(ProductUi::PrayerAutomation.UI.App);
            Phase = "resources";
            appType.GetMethod("InitializeComponent", Members)!.Invoke(application, null);
            Assembly assembly = appType.Assembly;
            Type settingsType = assembly.GetType("PrayerAutomation.UI.AppSettings", true)!;
            Phase = "settings";
            object settings = Activator.CreateInstance(settingsType, nonPublic: true)!;
            foreach (string name in SafetyFlags) settingsType.GetProperty(name, Members)!.SetValue(settings, false);
            foreach (string name in SafetyFlags)
                if (settingsType.GetProperty(name, Members)!.GetValue(settings) is not false)
                    throw new InvalidOperationException("Fail closed: synthetic settings must disable " + name + ".");
            appType.GetProperty("Settings", Members)!.SetValue(application, settings);
            Type themeType = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!;
            Phase = "theme";
            themeType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [application, "light"]);
            Type windowType = assembly.GetType("PrayerAutomation.UI.MainWindow", true)!;
            Type safetyType = assembly.GetType("PrayerAutomation.UI.LockScreenSafetyInfo", true)!;
            Type backgroundModeType = assembly.GetType("PrayerAutomation.UI.LockScreenBackgroundMode", true)!;
            object pictureMode = Enum.Parse(backgroundModeType, "Picture");
            object supportedSafety = CreateSyntheticSafety(safetyType, pictureMode, false, true);
            object unsupportedSafety = CreateSyntheticSafety(safetyType, pictureMode, false, false);
            var safetyHolder = new SyntheticSafetyHolder { Current = supportedSafety };
            Phase = "window";
            window = CreateSyntheticWindow(windowType, settingsType, settings, safetyHolder);
            foreach (FieldInfo field in windowType.GetFields(Members))
                if (field.GetValue(window) is DispatcherTimer timer) timer.Stop();
            window.Opacity = 0;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.IsHitTestVisible = false;
            window.Topmost = false;
            Phase = "show";
            window.Show();
            Pump();
            VerifyStartupAbsent(application);
            isolated = true;
            Phase = "help-fields";
            TabControl tabs = Field<TabControl>(window, "MainTabs");
            Check(window.TryFindResource("FormHelpText") is Style, "Descriptions need one shared FormHelpText style.");
            Check(window.TryFindResource("FormBodyText") is Style, "Labels and paragraphs need a shared readable body style.");
            foreach (string field in HelpFields)
            {
                TextBlock text = Field<TextBlock>(window, field);
                Check(text.FontSize == 14 && text.LineHeight == 20 && text.LineStackingStrategy == LineStackingStrategy.BlockLineHeight,
                    field + " must use 14-DIP text with a fixed 20-DIP line step, not " + text.FontSize + "/" + text.LineHeight + ".");
                Check(text.TextAlignment == TextAlignment.Left && text.TextWrapping == TextWrapping.Wrap, field + " must wrap and align left.");
                Thickness expectedMargin = HelpFieldMargins.TryGetValue(field, out Thickness configured)
                    ? configured
                    : new Thickness(3, 4, 3, 8);
                Check(text.Margin == expectedMargin,
                    field + " must keep its production paragraph inset/gap; actual " + text.Margin + ".");
            }
            Phase = "checkbox-fields";
            foreach (string field in CheckboxFields)
            {
                CheckBox check = Field<CheckBox>(window, field);
                Check(check.Content is TextBlock label && label.TextWrapping == TextWrapping.Wrap && label.LineHeight == 20 && label.FontSize == 14,
                    field + " needs a short, wrapped label without replacing the default checkbox template.");
            }
            Phase = "corrections";
            tabs.SelectedIndex = 3;
            Pump();
            FrameworkElement correctionsRow = Field<FrameworkElement>(window, "CorrectionsRow");
            // The production row starts collapsed; realize its visual children before measuring them.
            correctionsRow.Visibility = Visibility.Visible;
            correctionsRow.UpdateLayout();
            Pump();
            TextBlock? correctionHelp = Descendants(correctionsRow).OfType<TextBlock>()
                .FirstOrDefault(text => text.Text.Contains("Atur selisih tiap waktu", StringComparison.Ordinal));
            Check(correctionHelp is not null && correctionHelp.FontSize == 14 && correctionHelp.LineHeight == 20 &&
                  correctionHelp.TextWrapping == TextWrapping.Wrap && correctionHelp.TextAlignment == TextAlignment.Left &&
                  IsAllowedDescriptionMargin(correctionHelp.Margin),
                "Prayer correction guidance must share the paragraph typography and a production paragraph margin.");
            Phase = "schedule-error";
            MethodInfo? errorTextFactory = windowType.GetMethod("CreateScheduleErrorText", Members);
            if (errorTextFactory is null)
                Check(false, "Schedule error paragraphs need the actual shared production text builder so both error paths can be checked without logging or inducing a native failure.");
            else
            {
                const string syntheticError = "Synthetic schedule error: no native operation or log write performed.";
                TextBlock errorText = (TextBlock)errorTextFactory.Invoke(window, [syntheticError])!;
                Check(errorText.Text == syntheticError && errorText.FontSize == 14 && errorText.LineHeight == 20 &&
                      errorText.LineStackingStrategy == LineStackingStrategy.BlockLineHeight && errorText.TextWrapping == TextWrapping.Wrap &&
                      errorText.TextAlignment == TextAlignment.Left && errorText.Margin == new Thickness(3, 4, 3, 8),
                    "The actual schedule error text builder must preserve the message and share readable paragraph typography.");
                object palette = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                string expectedInk = (string)palette.GetType().GetProperty("ErrorText")!.GetValue(palette)!;
                Check(errorText.Foreground is SolidColorBrush errorInk && errorInk.Color == (Color)ColorConverter.ConvertFromString(expectedInk),
                    "Shared error typography must preserve the theme's error foreground.");
            }
            object safety = safetyHolder.Current!;
            Phase = "safety-refresh";
            string safetyDetail = (string)safety.GetType().GetProperty("ModeDetail")!.GetValue(safety)!;
            windowType.GetMethod("RefreshLockScreenSafety", Members)!.Invoke(window, [null]);
            Pump();
            TextBlock safetyText = Field<TextBlock>(window, "LockScreenSafetyText");
            TextBlock statusText = Field<TextBlock>(window, "LockScreenStatus");
            TextBlock modeText = Field<TextBlock>(window, "LockScreenSafetyModeText");
            Check(safetyText.Text == safetyDetail,
                "Keep the current lock-screen detail from the synthetic safety fixture.");
            Check(modeText.Text == "Picture (gambar)",
                "The lock-screen mode pill must render the synthetic background mode.");
            Check(safetyText.Visibility == Visibility.Visible && statusText.Visibility == Visibility.Visible &&
                  !statusText.Text.Contains(safetyDetail, StringComparison.Ordinal),
                "Do not display the same default lock-screen detail twice.");
            const string syntheticStatus = "Synthetic scheduler status: no native operation performed.";
            windowType.GetMethod("SetLockScreenStatus", Members)!.Invoke(window, [syntheticStatus]);
            Check(Field<TextBlock>(window, "LockScreenStatus").Text == syntheticStatus && Field<TextBlock>(window, "LockScreenStatus").Visibility == Visibility.Visible && safetyText.Text == safetyDetail,
                "A scheduler status must not hide the current mode/API/recovery safety reason.");
            string settingsBefore = JsonSerializer.Serialize(settings, settingsType);
            Phase = "safety-controls";
            VerifyLockScreenControls(window, windowType, settings, safety, safetyText, statusText,
                syntheticStatus, safetyHolder, unsupportedSafety);
            foreach (double width in new[] { 940d, 1180d })
            {
                Phase = "layout-" + width.ToString(CultureInfo.InvariantCulture);
                window.Width = width;
                window.Height = width == 940 ? 650 : 820;
                tabs.SelectedIndex = 3;
                Pump();
                FrameworkElement settingsRoot = (FrameworkElement)((TabItem)tabs.SelectedItem).Content;
                ScrollViewer settingsScroll = Descendants(settingsRoot).OfType<ScrollViewer>().First();
                FrameworkElement content = (FrameworkElement)settingsScroll.Content;
                content.UpdateLayout();
                // Re-realize the production-collapsed correction section for this layout pass,
                // so spacing measurements always include the seven correction rows.
                correctionsRow.Visibility = Visibility.Visible;
                correctionsRow.UpdateLayout();
                Pump();
                TextBlock[] descriptions = Descendants(content).OfType<TextBlock>()
                    .Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text) &&
                        ReferenceEquals(t.Style, window.TryFindResource("FormHelpText")))
                    .ToArray();
                foreach (TextBlock text in descriptions)
                {
                    Check(text.FontSize == 14 && text.LineHeight == 20 && text.TextAlignment == TextAlignment.Left,
                        "Settings paragraph must share typography: " + Short(text.Text));
                    Check(text.Text.Length <= 300, "Split the long settings explanation into short paragraphs: " + Short(text.Text));
                    Check(IsAllowedDescriptionMargin(text.Margin) || text.Parent is CheckBox,
                        "Description indentation is inconsistent: " + Short(text.Text) + " actual " + text.Margin + ".");
                    if (text.Parent is FrameworkElement parent)
                    {
                        Rect bounds = text.TransformToAncestor(parent).TransformBounds(new Rect(text.RenderSize));
                        Check(bounds.Left >= -1 && bounds.Right <= parent.ActualWidth + 1, "Description extends outside its parent: " + Short(text.Text));
                    }
                }
                var checkboxGaps = new List<object>();
                foreach (string field in CheckboxFields)
                {
                    CheckBox checkbox = Field<CheckBox>(window, field);
                    checkbox.ApplyTemplate();
                    if (checkbox.Template.FindName("CheckBoxGlyphBackground", checkbox) is Border glyph && checkbox.Content is TextBlock label)
                    {
                        AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(checkbox);
                        Check(peer is not null && peer.GetName() == label.Text, field + " must retain an accessible label after text wrapping.");
                        Rect glyphBounds = glyph.TransformToAncestor(checkbox).TransformBounds(new Rect(glyph.RenderSize));
                        Rect labelBounds = label.TransformToAncestor(checkbox).TransformBounds(new Rect(label.RenderSize));
                        double gap = labelBounds.Left - glyphBounds.Right;
                        Check(gap >= 14, field + " needs at least 14 DIP between the checkbox glyph and label; actual gap=" + gap + ".");
                        checkboxGaps.Add(new { field, gap, glyph_margin = glyph.Margin.ToString() });
                        bool wasEnabled = checkbox.IsEnabled;
                        foreach (bool enabled in new[] { true, false })
                        {
                            checkbox.IsEnabled = enabled;
                            Pump();
                            Check(label.Foreground is SolidColorBrush labelInk && checkbox.Foreground is SolidColorBrush controlInk && labelInk.Color == controlInk.Color,
                                field + " label must follow the checkbox foreground in normal and disabled states.");
                        }
                        checkbox.IsEnabled = wasEnabled;
                        Pump();
                    }
                    else Check(false, field + " must retain the existing application checkbox template.");
                }
                string allText = string.Join("\n", Descendants(content).OfType<TextBlock>().Select(t => t.Text));
                Check(descriptions.All(text => !text.Text.Contains("Dicentang pada pemasangan baru", StringComparison.OrdinalIgnoreCase)),
                    "Additional settings must not repeat the fresh-install boilerplate in every description.");
                Check(allText.Contains("Buka aplikasi otomatis saat Anda masuk ke Windows.", StringComparison.Ordinal) &&
                      allText.Contains("Periksa versi baru di GitHub saat aplikasi dibuka.", StringComparison.Ordinal),
                    "Additional settings descriptions must stay short and direct.");
                TextBlock? previewHelp = Descendants(content).OfType<TextBlock>()
                    .FirstOrDefault(text => text.Text.Contains("Pratinjau gambar saat waktu sholat:",
                        StringComparison.OrdinalIgnoreCase));
                TextBlock? ratioHelp = Descendants(content).OfType<TextBlock>()
                    .FirstOrDefault(text => text.Text.Contains("Gambar 16:9", StringComparison.OrdinalIgnoreCase));
                Check(previewHelp is not null && ratioHelp is not null &&
                      allText.Contains("Kunci Windows saat lima waktu sholat", StringComparison.OrdinalIgnoreCase) &&
                      allText.Contains("tanpa mengubah gambar layar kunci", StringComparison.OrdinalIgnoreCase),
                    "Lock-screen preview help must remain distinct from optional session auto-lock.");
                ComboBox lockScreenDuration = Field<ComboBox>(window, "LockScreenDurationBox");
                string durationHelp = lockScreenDuration.ToolTip?.ToString() ?? "";
                Check(durationHelp.Contains("1-60 menit", StringComparison.OrdinalIgnoreCase) &&
                      durationHelp.Contains("nilai awal 15 menit", StringComparison.OrdinalIgnoreCase) &&
                      durationHelp.Contains("berlaku untuk gambar berikutnya", StringComparison.OrdinalIgnoreCase) &&
                      allText.Contains("Durasi dibatasi oleh waktu sholat berikutnya.", StringComparison.OrdinalIgnoreCase),
                    "The short visible duration help must keep the selectable interval, previous default, and next-change limitation available on hover.");
                Button repair = Field<Button>(window, "LockScreenModeRepairButton");
                string repairTooltip = repair.ToolTip?.ToString() ?? "";
                Check(repairTooltip.Contains("Memeriksa status lebih dulu", StringComparison.OrdinalIgnoreCase) &&
                      repairTooltip.Contains("tidak mengganti mode diam-diam", StringComparison.OrdinalIgnoreCase),
                    "The guided repair action must state that it checks first and does not silently change the Windows mode.");
                TextBlock[] fieldLabels = Descendants(content).OfType<TextBlock>().Where(t => ReferenceEquals(t.Style, window.TryFindResource("FieldLabel"))).ToArray();
                foreach (TextBlock label in fieldLabels)
                    Check(label.TextAlignment == TextAlignment.Left && label.TextWrapping == TextWrapping.Wrap && IsAllowedFieldLabelMargin(label.Margin), "Field labels need a known production inset and room before their input: " + Short(label.Text) + " actual " + label.Margin + ".");
                Phase = "layout-spacing-" + width.ToString(CultureInfo.InvariantCulture);
                object spacing = VerifyFormSpacing(content, window);
                Phase = "layout-capture-" + width.ToString(CultureInfo.InvariantCulture);
                Capture(content, Path.Combine(output, "settings-" + width + ".png"));
                Capture(Field<CheckBox>(window, "ReminderEnabledCheckBox"), Path.Combine(output, "checkbox-" + width + ".png"));
                Capture(Field<ComboBox>(window, "MethodBox"), Path.Combine(output, "method-" + width + ".png"));
                Capture(Field<FrameworkElement>(window, "CorrectionsRow"), Path.Combine(output, "corrections-" + width + ".png"));
                settingsScroll.ScrollToEnd();
                Pump();
                Button save = Field<Button>(window, "SaveSettingsButton");
                Rect saveBounds = save.TransformToAncestor(window).TransformBounds(new Rect(save.RenderSize));
                Check(save.IsVisible && saveBounds.Bottom <= window.ActualHeight + 1, "Save must remain reachable at the minimum form size.");
                Layouts.Add(new { width, window_height = window.ActualHeight, content_width = content.ActualWidth, content_height = content.ActualHeight, help_paragraphs = descriptions.Length, field_labels = fieldLabels.Length, checkbox_gaps = checkboxGaps, spacing, actual_dpi = VisualTreeHelper.GetDpi(window).PixelsPerInchX, bottom_reached = settingsScroll.VerticalOffset >= settingsScroll.ScrollableHeight - 1 });
                Check(settingsScroll.VerticalOffset >= settingsScroll.ScrollableHeight - 1, "The complete settings content must remain reachable by scrolling.");
            }
            Check(JsonSerializer.Serialize(settings, settingsType) == settingsBefore, "Layout/copy tests must not change synthetic saved settings.");
            bool managedByPolicy = safety.GetType().GetProperty("ManagedByPolicy", Members)!.GetValue(safety) is true;
            Phase = "theme-surfaces";
            VerifyThemeSurfaces(window, application, assembly, tabs, managedByPolicy, output);
            Phase = "callout-layout";
            VerifyCalloutLayoutAndAccessibility(window, assembly);
            Phase = "mode-pill-policy";
            VerifyModePillPolicyFollowsTheme(application, assembly, settings);
            Check(JsonSerializer.Serialize(settings, settingsType) == settingsBefore, "Callout tests must not change synthetic saved settings.");
            Phase = "dropdown";
            VerifyDropdownText(window, application, assembly, tabs, output);
            VerifyStartupAbsent(application);
            Phase = "done";
        }
        catch (Exception ex)
        {
            while (ex is TargetInvocationException { InnerException: not null }) ex = ex.InnerException;
            CrashDetail = Phase + Environment.NewLine + ex;
            Failures.Add(ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (window is not null)
            {
                window.GetType().GetMethod("AllowClose", Members)!.Invoke(window, null);
                window.Close();
            }
        }
        var report = new { complete = Failures.Count == 0, isolated_startup = isolated, main_app_run = false, synthetic_safety_flags_disabled = SafetyFlags, phase = Phase, crash = CrashDetail, layouts = Layouts, failures = Failures.Distinct().ToArray(), screenshots = Directory.GetFiles(output, "*.png") };
        File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("FORM_TYPOGRAPHY_EVIDENCE " + Path.Combine(output, "results.json"));
        Console.WriteLine(JsonSerializer.Serialize(new { complete = Failures.Count == 0, isolated_startup = isolated, layouts = Layouts.Count, failures = Failures.Distinct().Count(), phase = Phase }));
        if (CrashDetail is not null) Console.WriteLine("FORM_TYPOGRAPHY_CRASH " + CrashDetail);
        foreach (string failure in Failures.Distinct()) Console.WriteLine("FAIL: " + failure);
        return Failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Accepts the shared paragraph inset plus the field-specific production overrides.</summary>
    /// <param name="margin">Margin measured on a settings description.</param>
    /// <returns>True when the margin is one of the known production values.</returns>
    private static bool IsAllowedDescriptionMargin(Thickness margin) =>
        margin == new Thickness(0) ||
        margin == new Thickness(0, 0, 0, 6) ||
        margin == new Thickness(0, 0, 0, 8) ||
        margin == new Thickness(0, 0, 10, 0) ||
        margin == new Thickness(0, 2, 0, 0) ||
        margin == new Thickness(0, 3, 0, 0) ||
        margin == new Thickness(0, 4, 0, 0) ||
        margin == new Thickness(0, 4, 0, 2) ||
        margin == new Thickness(0, 4, 0, 6) ||
        margin == new Thickness(0, 5, 0, 0) ||
        margin == new Thickness(0, 6, 0, 0) ||
        margin == new Thickness(0, 8, 0, 0) ||
        margin == new Thickness(2, 4, 2, 0) ||
        margin == new Thickness(3, 0, 3, 0) ||
        margin == new Thickness(3, 0, 3, 4) ||
        margin == new Thickness(3, 4, 3, 0) ||
        margin == new Thickness(3, 4, 3, 8) ||
        margin == new Thickness(3, 8, 3, 0) ||
        margin == new Thickness(3, 10, 3, 2) ||
        margin == new Thickness(3, 12, 3, 8) ||
        margin == new Thickness(5, 0, 0, 0) ||
        margin == new Thickness(6, 4, 6, 2);

    private static void VerifyLockScreenControls(Window window, Type windowType, object settings, object safety,
        TextBlock safetyText, TextBlock statusText, string currentStatus, SyntheticSafetyHolder holder,
        object unsupportedSafety)
    {
        CheckBox consent = Field<CheckBox>(window, "LockScreenCheckBox");
        Button test = Field<Button>(window, "LockScreenTestNowButton");
        Button restore = Field<Button>(window, "LockScreenRestoreNowButton");
        Button history = Field<Button>(window, "ClearLockScreenHistoryButton");
        ComboBox duration = Field<ComboBox>(window, "LockScreenDurationBox");
        void Refresh()
        {
            windowType.GetMethod("RefreshLockScreenSafety", Members)!.Invoke(window, [null]);
            Pump();
        }
        void CheckState(bool testEnabled, bool durationEnabled, bool historyEnabled, bool restoreEnabled,
            string reason)
        {
            Check(test.IsEnabled == testEnabled && duration.IsEnabled == durationEnabled &&
                  history.IsEnabled == historyEnabled && restore.IsEnabled == restoreEnabled,
                reason + " actual test=" + test.IsEnabled + ", duration=" + duration.IsEnabled +
                ", history=" + history.IsEnabled + ", restore=" + restore.IsEnabled + ".");
        }

        Check(safety.GetType().GetProperty("CanChangeTemporarily")!.GetValue(safety) is true,
            "The supported safety fixture must allow temporary image changes.");
        CheckState(true, false, true, true,
            "Before consent, the test and diagnostic actions must remain available while duration stays disabled.");
        consent.IsChecked = true;
        consent.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        CheckState(true, true, true, true,
            "Checking consent must enable duration while the unsaved consent is explained by the test action.");
        Type settingsType = settings.GetType();
        PropertyInfo enabled = settingsType.GetProperty("LockScreenEnabled", Members)!;
        PropertyInfo optIn = settingsType.GetProperty("LockScreenOptIn", Members)!;
        enabled.SetValue(settings, true);
        optIn.SetValue(settings, true);
        Refresh();
        CheckState(true, true, true, true,
            "Saved and checked consent must keep the supported lock-screen controls available.");
        consent.IsChecked = false;
        consent.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        CheckState(true, false, true, true,
            "Clearing the checkbox must disable duration immediately without disabling diagnostic actions.");
        enabled.SetValue(settings, false);
        optIn.SetValue(settings, false);
        Refresh();

        holder.Current = unsupportedSafety;
        consent.IsChecked = false;
        Refresh();
        Check(!consent.IsEnabled,
            "A profile that forbids temporary images must disable the consent checkbox.");
        CheckState(false, false, true, true,
            "A profile that forbids temporary images must fail closed while keeping diagnostic and restore actions available.");
        holder.Current = safety;
        Refresh();
        CheckState(true, false, true, true,
            "Returning to the supported fixture must restore the normal control states.");

        Type gateType = windowType.Assembly.GetType("PrayerAutomation.UI.LockScreenSettingsGate", true)!;
        MethodInfo canRunLiveTest = gateType.GetMethod("CanRunLiveTest", Members | BindingFlags.Static) ??
            throw new InvalidOperationException("LockScreenSettingsGate.CanRunLiveTest is missing.");
        bool CanRun(bool savedConsent, bool managedByPolicy, bool canChangeTemporarily, bool inProgress) =>
            (bool)canRunLiveTest.Invoke(null, [savedConsent, managedByPolicy, canChangeTemporarily, inProgress])!;
        Check(CanRun(true, false, true, false),
            "Saved consent on a supported profile must allow the live test.");
        Check(!CanRun(false, false, true, false),
            "An unsaved consent must not allow the live test.");
        Check(!CanRun(true, true, true, false),
            "A policy-managed profile must not allow the live test.");
        Check(!CanRun(true, false, false, false),
            "A profile that forbids temporary images must not allow the live test.");
        Check(!CanRun(true, false, true, true),
            "A live test already in progress must not start another run.");

        TabControl tabs = Field<TabControl>(window, "MainTabs");
        int oldTab = tabs.SelectedIndex;
        tabs.SelectedIndex = 3;
        MethodInfo poll = windowType.GetMethod("RefreshVisibleLockScreenMode", Members)!;
        string mode = safetyText.Text;
        safetyText.Text = "stale";
        poll.Invoke(window, [false]);
        Check(safetyText.Text == "stale", "Periodic mode refresh must wait until its five-second deadline.");
        windowType.GetField("_nextLockScreenModeCheck", Members)!.SetValue(window, Environment.TickCount64 - 1);
        poll.Invoke(window, [false]);
        Check(safetyText.Text == mode && statusText.Text == currentStatus,
            "A due mode refresh must update the mode and preserve the live test status.");
        Border? statusCallout = Ancestors(statusText).OfType<Border>().FirstOrDefault();
        Check(statusCallout is not null && statusCallout.BorderThickness.Left > 0,
            "The live test status must have a distinct callout.");
        tabs.SelectedIndex = oldTab;
    }

    /// <param name="margin">Margin measured on a field label.</param>
    /// <returns>True when the margin is one of the known production values.</returns>
    private static bool IsAllowedFieldLabelMargin(Thickness margin) =>
        margin == new Thickness(3, 4, 12, 6) ||
        margin == new Thickness(0, 8, 0, 0) ||
        margin == new Thickness(3, 0, 3, 2) ||
        margin == new Thickness(3, 8, 3, 2) ||
        margin == new Thickness(0, 12, 0, 2);

    /// <summary>Verifies inline and stacked label/input spacing and the correction-group gaps; returns measurements.</summary>
    /// <param name="content">Settings tab content root to inspect.</param>
    /// <param name="window">Owning window used for the shared FieldLabel resource lookup.</param>
    /// <returns>Spacing measurements and containment counts.</returns>
    private static object VerifyFormSpacing(FrameworkElement content, Window window)
    {
        var gaps = new List<object>();
        int containmentChecks = 0;
        foreach (StackPanel row in Descendants(content).OfType<StackPanel>().Where(p => p.Orientation == Orientation.Horizontal && p.IsVisible))
        {
            FrameworkElement[] children = row.Children.OfType<FrameworkElement>().Where(c => c.IsVisible).ToArray();
            for (int i = 0; i < children.Length; i++)
            {
                FrameworkElement child = children[i];
                Rect bounds = Bounds(child, row);
                containmentChecks++;
                Check(bounds.Left >= -0.5 && bounds.Right <= row.ActualWidth + 0.5,
                    "Inline controls must fit their row without a clipped button: " + (child.Name.Length > 0 ? child.Name : child.GetType().Name));
                if (i == 0) continue;
                FrameworkElement previous = children[i - 1];
                if (previous is TextBlock text && text.Text.Trim() != ":" && IsInput(child))
                {
                    double gap = bounds.Left - TextInkBounds(text, row).Right;
                    Check(gap >= 10, "Leave at least 10 DIP from a field label to its input: " + Short(text.Text));
                    gaps.Add(new { kind = "inline-label-input", label = Short(text.Text), gap });
                }
                else if (IsInput(previous) && IsInput(child))
                {
                    double gap = bounds.Left - Bounds(previous, row).Right;
                    Check(gap >= 4, "Grouped input buttons/boxes need at least 4 DIP between controls.");
                    gaps.Add(new { kind = "grouped-controls", label = child.Name, gap });
                }
            }
        }
        foreach (TextBlock label in Descendants(content).OfType<TextBlock>().Where(t => ReferenceEquals(t.Style, window.TryFindResource("FieldLabel")) && t.IsVisible))
        {
            if (label.Parent is StackPanel stack)
            {
                int index = stack.Children.IndexOf(label);
                if (index + 1 < stack.Children.Count && stack.Children[index + 1] is FrameworkElement next && IsInput(next) && next.IsVisible)
                {
                    double gap = Bounds(next, stack).Top - Bounds(label, stack).Bottom;
                    Check(gap >= 8, "Leave at least 8 DIP between a stacked label and selection/input box: " + Short(label.Text) + " actual " + gap.ToString("0.#") + ".");
                    gaps.Add(new { kind = "stacked-label-input", label = Short(label.Text), gap });
                }
            }
            else if (label.Parent is Grid grid && Grid.GetColumnSpan(label) == 1)
            {
                FrameworkElement? adjacent = grid.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.IsVisible && Grid.GetRow(c) == Grid.GetRow(label) && Grid.GetColumn(c) > Grid.GetColumn(label));
                FrameworkElement? input = adjacent is not null ? Descendants(adjacent).OfType<FrameworkElement>().Where(IsInput).Where(c => c.IsVisible).OrderBy(c => Bounds(c, grid).Left).FirstOrDefault() : null;
                if (input is not null)
                {
                    double gap = Bounds(input, grid).Left - TextInkBounds(label, grid).Right;
                    Check(gap >= 10, "Leave at least 10 DIP between a side label and selection/input box: " + Short(label.Text));
                    gaps.Add(new { kind = "side-label-input", label = Short(label.Text), gap });
                }
            }
        }
        // Measure from the realized settings content itself; the named correction grid can be
        // replaced by a layout pass, while this root is the one used for all other spacing checks.
        StackPanel[] groups = Descendants(content).OfType<StackPanel>()
            .Where(p => p.Orientation == Orientation.Horizontal && p.Children.OfType<Button>().Count() == 2 && p.Children.OfType<TextBox>().Any()).ToArray();
        for (int i = 0; i < groups.Length; i++)
            for (int j = i + 1; j < groups.Length; j++)
            {
                Rect left = Bounds(groups[i], content), right = Bounds(groups[j], content);
                if (Math.Abs(left.Top - right.Top) > 1) continue;
                if (left.Left > right.Left) (left, right) = (right, left);
                double gap = right.Left - left.Right;
                Check(gap >= 12, "Separate neighboring prayer-correction groups by at least 12 DIP, or wrap them to another row.");
                gaps.Add(new { kind = "correction-groups", label = "adjacent groups", gap });
            }
        ComboBox method = Field<ComboBox>(window, "MethodBox");
        string selectedName = (string)method.SelectedItem!.GetType().GetProperty("Name")!.GetValue(method.SelectedItem)!;
        TextBlock? selectedText = Descendants(method).OfType<TextBlock>().FirstOrDefault(t => t.Text == selectedName);
        Check(method.SelectedValuePath == "Id", "Display layout must preserve the method selection Id.");
        double? methodExpectedHeight = selectedText is null ? null : RealizedTextHeight(selectedText);
        Check(selectedText is not null && selectedText.TextWrapping == TextWrapping.Wrap && selectedText.ActualHeight >= methodExpectedHeight - 1,
            "The full calculation-method name must wrap inside the closed selection box, not be clipped; actual=" + selectedText?.ActualHeight + ", WPF measured=" + methodExpectedHeight + ", width=" + selectedText?.ActualWidth + ".");
        Check(groups.Length >= 7 && containmentChecks > 20 && gaps.Count > 20,
            "Spacing checks must cover the seven prayer-correction rows and real field/input pairs; actual groups=" + groups.Length +
            ", containment=" + containmentChecks + ", gaps=" + gaps.Count + ".");
        return new { containment_checks = containmentChecks, correction_groups = groups.Length, gaps, method_name_wraps = selectedText?.TextWrapping == TextWrapping.Wrap,
            method_width = selectedText?.ActualWidth, method_height = selectedText?.ActualHeight, method_expected_height = methodExpectedHeight };
    }

    /// <summary>Measures the wrapped height of the realized text using actual WPF layout.</summary>
    /// <param name="text">TextBlock to measure.</param>
    /// <returns>Measured height in DIP.</returns>
    private static double RealizedTextHeight(TextBlock text)
    {
        var measured = new TextBlock
        {
            Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize,
            FontStyle = text.FontStyle, FontWeight = text.FontWeight, FontStretch = text.FontStretch,
            FlowDirection = text.FlowDirection, TextWrapping = text.TextWrapping,
            TextAlignment = text.TextAlignment, LineHeight = text.LineHeight,
            LineStackingStrategy = text.LineStackingStrategy, UseLayoutRounding = text.UseLayoutRounding
        };
        // Use the actual WPF text layout; FormattedText can wrap one DIP earlier
        // than a rounded TextBlock at the exact end of a word.
        measured.Measure(new Size(text.ActualWidth + 1, double.PositiveInfinity));
        return measured.DesiredSize.Height;
    }

    /// <summary>Verifies the callout visual contract and settings-card header surfaces across all themes.</summary>
    /// <param name="window">Main window under test.</param>
    /// <param name="application">Application used to apply theme presets.</param>
    /// <param name="assembly">Product assembly containing the theme catalog.</param>
    /// <param name="tabs">Main tab control.</param>
    /// <param name="managedByPolicy">Whether the active lock-screen state is managed by policy.</param>
    /// <param name="output">Output directory for focused screenshots.</param>
    private static void VerifyThemeSurfaces(Window window, Application application, Assembly assembly, TabControl tabs,
        bool managedByPolicy, string output)
    {
        Type manager = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!;
        MethodInfo apply = manager.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!;
        Type catalogType = assembly.GetType("PrayerAutomation.UI.ThemeCatalog", true)!;
        var catalog = (IEnumerable)catalogType
            .GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        MethodInfo calloutOf = catalogType.GetMethod("CalloutBackground", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo headerBackgroundOf = catalogType.GetMethod("CardGroupHeaderBackground", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo headerThicknessOf = catalogType.GetMethod("CardGroupHeaderThickness", BindingFlags.Public | BindingFlags.Static)!;
        Border reminder = (Border)window.FindName("ReminderPreviewCallout")!;
        Border history = (Border)window.FindName("LockScreenHistoryCallout")!;
        Border settingsMode = (Border)window.FindName("LockScreenModePill")!;
        Border status = (Border?)window.FindName("LockScreenStatusCallout") ??
            throw new InvalidOperationException("The lock-screen test-status callout is missing.");
        Border repair = (Border?)window.FindName("LockScreenRepairCallout") ??
            throw new InvalidOperationException("The lock-screen repair callout is missing.");
        Window repairWindow = CreateRepairWindow(assembly);
        Border repairMode = (Border)repairWindow.FindName("ModePill")!;
        GroupBox storage = (GroupBox)window.FindName("StorageDiagnosticsGroup")!;
        tabs.SelectedIndex = 3;
        Pump();
        storage.ApplyTemplate();
        storage.UpdateLayout();
        Pump();
        int themes = 0, calloutChecks = 0, headerChecks = 0, contrastChecks = 0, windowShapeChecks = 0;
        try
        {
            foreach (object theme in catalog)
            {
                string id = (string)theme.GetType().GetProperty("Id")!.GetValue(theme)!;
                apply.Invoke(null, [application, id]);
                window.GetType().GetMethod("RefreshThemeDependentViews", Members)!.Invoke(window, null);
                Pump();
                themes++;

                CornerRadius expectedWindowRadius = id switch
                {
                    "xp" => new CornerRadius(8, 8, 0, 0),
                    "macos" => new CornerRadius(10),
                    "adwaita" => new CornerRadius(15),
                    _ => new CornerRadius(0)
                };
                CornerRadius actualWindowRadius = window.FindResource("WindowCornerRadius") is CornerRadius corners
                    ? corners : new CornerRadius(-1);
                Check(actualWindowRadius == expectedWindowRadius,
                    id + ": WindowCornerRadius must match the OS window shape; actual=" + actualWindowRadius + ".");
                bool squareWindow = expectedWindowRadius == default;
                Check(squareWindow ? window.Clip is null : window.Clip is Geometry,
                    id + ": window clip must follow the themed corner shape.");
                if (window.Clip is Geometry windowClip)
                {
                    double right = window.ActualWidth - 1.5;
                    double bottom = window.ActualHeight - 1.5;
                    Check(windowClip.Bounds == new Rect(0, 0, window.ActualWidth, window.ActualHeight) &&
                          windowClip.FillContains(new Point(1.5, 1.5)) == (expectedWindowRadius.TopLeft < 2) &&
                          windowClip.FillContains(new Point(right, 1.5)) == (expectedWindowRadius.TopRight < 2) &&
                          windowClip.FillContains(new Point(1.5, bottom)) == (expectedWindowRadius.BottomLeft < 2) &&
                          windowClip.FillContains(new Point(right, bottom)) == (expectedWindowRadius.BottomRight < 2),
                        id + ": the window clip must leave only the themed corners transparent.");
                    windowShapeChecks++;
                }
                else
                {
                    Check(squareWindow, id + ": rounded window is missing its clip geometry.");
                    windowShapeChecks++;
                }
                // macOS title bar: close button on the left, language button on the left, app name centered.
                Button macClose = Field<Button>(window, "MacCloseChromeButton");
                Button languageButton = Field<Button>(window, "LanguageButton");
                FrameworkElement leftLanguageHost = Field<FrameworkElement>(window, "TitleBarLeftLanguageHost");
                FrameworkElement rightLanguageHost = Field<FrameworkElement>(window, "TitleBarRightLanguageHost");
                TextBlock leftTitle = Field<TextBlock>(window, "TitleBarTitle");
                TextBlock centeredTitle = Field<TextBlock>(window, "TitleBarCenteredTitle");
                if (id == "macos")
                {
                    Check(ReferenceEquals(languageButton.Parent, leftLanguageHost) &&
                          !ReferenceEquals(languageButton.Parent, rightLanguageHost) &&
                          leftTitle.Visibility == Visibility.Collapsed &&
                          centeredTitle.Visibility == Visibility.Visible &&
                          centeredTitle.HorizontalAlignment == HorizontalAlignment.Center &&
                          macClose.Visibility == Visibility.Visible && macClose.Width == 18 && macClose.Height == 18,
                        "macOS: close button must be an 18-DIP red circle on the left, language button on the left, and the title centered.");
                }
                else
                {
                    Check(ReferenceEquals(languageButton.Parent, rightLanguageHost) &&
                          leftTitle.Visibility == Visibility.Visible &&
                          centeredTitle.Visibility == Visibility.Collapsed,
                        id + ": non-macOS title bar must keep the title left and language/close controls right.");
                }

                Brush calloutBackground = (Brush)window.FindResource("CalloutBackgroundBrush");
                Brush surface = (Brush)window.FindResource("SurfaceBrush");
                Brush surfaceAlt = (Brush)window.FindResource("SurfaceAltBrush");
                Brush appBorder = (Brush)window.FindResource("AppBorderBrush");
                Brush accent = (Brush)window.FindResource("AccentBrush");
                Brush warning = (Brush)window.FindResource("WarningTextBrush");
                Brush primary = (Brush)window.FindResource("PrimaryTextBrush");
                Brush muted = (Brush)window.FindResource("MutedTextBrush");
                string expectedCallout = (string)calloutOf.Invoke(null, [theme])!;
                Check(calloutBackground is SolidColorBrush calloutInk &&
                      calloutInk.Color == (Color)ColorConverter.ConvertFromString(expectedCallout),
                    id + ": CalloutBackgroundBrush must match the derived theme color.");
                if (calloutBackground is SolidColorBrush calloutSurfaceInk && surface is SolidColorBrush surfaceInk &&
                    surfaceAlt is SolidColorBrush surfaceAltInk)
                {
                    if (id is "dark" or "nord" or "dracula")
                    {
                        double surfaceRatio = Contrast(calloutSurfaceInk.Color, surfaceInk.Color);
                        Check(surfaceRatio >= 1.25, id + ": callout contrast against the main surface must be at least 1.25:1; actual=" +
                            surfaceRatio.ToString("0.00", CultureInfo.InvariantCulture) + ":1.");
                    }
                    else Check(calloutSurfaceInk.Color == surfaceAltInk.Color, id + ": non-dark callout must stay SurfaceAlt.");
                }
                else Check(false, id + ": callout, surface, and alternate-surface brushes must be solid.");
                if (calloutBackground is SolidColorBrush calloutColor && primary is SolidColorBrush primaryInk &&
                    muted is SolidColorBrush mutedInk)
                {
                    double primaryRatio = Contrast(primaryInk.Color, calloutColor.Color);
                    double mutedRatio = Contrast(mutedInk.Color, calloutColor.Color);
                    Check(primaryRatio >= 4.5, id + ": primary text contrast against the callout must be at least 4.5:1; actual=" +
                        primaryRatio.ToString("0.000", CultureInfo.InvariantCulture) + ":1.");
                    Check(mutedRatio >= 4.5, id + ": muted text contrast against the callout must be at least 4.5:1; actual=" +
                        mutedRatio.ToString("0.000", CultureInfo.InvariantCulture) + ":1.");
                    contrastChecks += 2;
                }
                else Check(false, id + ": callout, primary text, and muted text brushes must be solid.");

                VerifyCalloutAppearance(reminder, calloutBackground, appBorder, new Thickness(1), id + " reminder callout");
                VerifyCalloutAppearance(history, calloutBackground, appBorder, new Thickness(1), id + " history callout");
                VerifyCalloutAppearance(settingsMode, calloutBackground,
                    managedByPolicy ? warning : accent, new Thickness(3, 0, 0, 0), id + " settings mode pill");
                VerifyCalloutAppearance(status, calloutBackground, accent, new Thickness(3, 0, 0, 0), id + " status callout");
                VerifyCalloutAppearance(repair, calloutBackground, accent, new Thickness(3, 0, 0, 0), id + " repair callout");
                VerifyCalloutAppearance(repairMode, calloutBackground, accent, new Thickness(3, 0, 0, 0), id + " repair-window mode pill");
                calloutChecks += 6;

                if (id is "light" or "dark" or "classic" or "dracula")
                {
                    Capture(reminder, Path.Combine(output, "callout-reminder-" + id + ".png"));
                    Capture(settingsMode, Path.Combine(output, "callout-settings-mode-" + id + ".png"));
                    Capture(status, Path.Combine(output, "callout-status-" + id + ".png"));
                    Capture(repair, Path.Combine(output, "callout-repair-" + id + ".png"));
                    repairMode.Measure(new Size(258, 52));
                    repairMode.Arrange(new Rect(0, 0, 258, 52));
                    repairMode.UpdateLayout();
                    Capture(repairMode, Path.Combine(output, "callout-repair-mode-" + id + ".png"));
                }

                DependencyObject? headerText = Descendants(storage)
                    .Where(element => element is TextBlock or AccessText)
                    .FirstOrDefault(element => element switch
                    {
                        TextBlock textBlock => textBlock.Text == "Penyimpanan & diagnostik",
                        AccessText accessText => accessText.Text == "Penyimpanan & diagnostik",
                        _ => false
                    });
                Border? headerBox = headerText is null ? null : Ancestors(headerText).OfType<Border>().FirstOrDefault();
                Check(headerBox is not null, id + ": the settings card header must render inside a Border.");
                string expectedHeader = (string)headerBackgroundOf.Invoke(null, [theme])!;
                double expectedHeaderThickness = (double)headerThicknessOf.Invoke(null, [theme])!;
                if (headerBox?.Background is SolidColorBrush headerInk)
                {
                    Check(headerInk.Color == (Color)ColorConverter.ConvertFromString(expectedHeader),
                        id + ": card header background must match the theme.");
                    Check(headerBox.BorderThickness.Left == expectedHeaderThickness,
                        id + ": card header border thickness must match the theme.");
                    headerChecks++;
                }
                else if (headerBox?.Background is LinearGradientBrush headerGradient &&
                         headerGradient.GradientStops.Count > 0)
                {
                    Check(headerGradient.GradientStops[0].Color == (Color)ColorConverter.ConvertFromString(expectedHeader),
                        id + ": card header gradient must start with the theme color.");
                    Check(headerBox.BorderThickness.Left == expectedHeaderThickness,
                        id + ": card header border thickness must match the theme.");
                    headerChecks++;
                }
                if (id == "classic")
                {
                    tabs.SelectedIndex = 0;
                    Pump();
                    GroupBox overviewSchedule = (GroupBox?)window.FindName("OverviewScheduleGroup") ??
                        throw new InvalidOperationException("Overview must render Jadwal hari ini as a CardGroup GroupBox.");
                    GroupBox overviewMethod = (GroupBox)window.FindName("OverviewMethodGroup")!;
                    GroupBox overviewStatus = (GroupBox)window.FindName("OverviewStatusGroup")!;
                    GroupBox[] classicGroups = [overviewSchedule, overviewMethod, overviewStatus, storage];
                    Check(classicGroups.All(group => ReferenceEquals(group.Style, storage.Style)),
                        "Classic: every Overview and Settings card header must share the CardGroup style.");
                    Border?[] classicHeaders = classicGroups.Select(GroupHeaderBorder).ToArray();
                    Check(classicHeaders.All(box => box is not null &&
                                                     box.Background is SolidColorBrush ink &&
                                                     ink.Color == Color.FromRgb(0xC0, 0xC0, 0xC0) &&
                                                     box.BorderThickness == new Thickness(0) &&
                                                     box.Padding == new Thickness(4, 0, 4, 0)),
                        "Classic: Overview and Settings card headers must share the Windows 98 legend-style gray header without a boxed border.");
                    Check(classicGroups.All(group => Math.Abs(group.FontSize - storage.FontSize) < 0.01),
                        "Classic: Overview and Settings card header font sizes must match.");
                    tabs.SelectedIndex = 3;
                    Pump();
                }
            }
        }
        finally
        {
            repairWindow.Close();
            apply.Invoke(null, [application, "light"]);
            Pump();
        }
        Check(themes == 8 && calloutChecks == 48 && headerChecks == 8 && contrastChecks == 16 && windowShapeChecks == 8,
            "Theme surface checks must cover six callouts, eight themes, readable text, and window shapes: themes=" + themes +
            ", callout=" + calloutChecks + ", header=" + headerChecks + ", contrast=" + contrastChecks +
            ", windowShape=" + windowShapeChecks + ".");
    }

    /// <summary>Finds the rendered Border that contains a GroupBox header's text.</summary>
    /// <param name="group">GroupBox whose template header is inspected.</param>
    /// <returns>The header Border, or null when the header text is not realized.</returns>
    private static Border? GroupHeaderBorder(GroupBox group)
    {
        group.ApplyTemplate();
        group.UpdateLayout();
        Pump();
        string header = group.Header?.ToString() ?? string.Empty;
        DependencyObject? headerText = Descendants(group)
            .Where(element => element is TextBlock or AccessText)
            .FirstOrDefault(element => element switch
            {
                TextBlock textBlock => textBlock.Text == header,
                AccessText accessText => accessText.Text == header,
                _ => false
            });
        return headerText is null ? null : Ancestors(headerText).OfType<Border>().FirstOrDefault();
    }

    /// <summary>Finds the nearest rendered Border containing the supplied text marker.</summary>
    /// <param name="root">Visual root to search.</param>
    /// <param name="markerText">Text that identifies the callout.</param>
    /// <returns>The containing Border, or null when the marker is absent.</returns>
    private static Border? FindBorderContainingText(DependencyObject root, string markerText)
    {
        TextBlock? marker = Descendants(root).OfType<TextBlock>()
            .FirstOrDefault(text => text.Text.Contains(markerText, StringComparison.Ordinal));
        return marker is null ? null : Ancestors(marker).OfType<Border>().FirstOrDefault();
    }

    /// <summary>Verifies the rendered background, border, and thickness of a callout.</summary>
    /// <param name="element">Callout Border to inspect.</param>
    /// <param name="expectedBackground">Expected background brush.</param>
    /// <param name="expectedBorder">Expected border brush.</param>
    /// <param name="expectedThickness">Expected border thickness.</param>
    /// <param name="label">Human-readable assertion label.</param>
    private static void VerifyCalloutAppearance(Border element, Brush expectedBackground,
        Brush expectedBorder, Thickness expectedThickness, string label)
    {
        Check(element.Background is SolidColorBrush, label + " must render a solid background.");
        Check(element.BorderBrush is SolidColorBrush, label + " must render a solid border.");
        Check(BrushMatches(element.Background, expectedBackground), label + " background must match the active theme resource.");
        Check(BrushMatches(element.BorderBrush, expectedBorder), label + " border must match the active theme resource.");
        Check(element.BorderThickness == expectedThickness,
            label + " border thickness must be " + expectedThickness + "; actual=" + element.BorderThickness + ".");
    }

    /// <summary>Compares two brushes by their rendered solid color.</summary>
    /// <param name="actual">Rendered brush.</param>
    /// <param name="expected">Expected brush.</param>
    /// <returns>True when both brushes render the same solid color.</returns>
    private static bool BrushMatches(Brush? actual, Brush? expected) =>
        actual is SolidColorBrush actualInk && expected is SolidColorBrush expectedInk &&
        actualInk.Color == expectedInk.Color;

    /// <summary>Creates the repair window without showing it or starting its native refresh.</summary>
    /// <param name="assembly">Product assembly containing the window type.</param>
    /// <returns>An inert repair window suitable for visual inspection.</returns>
    private static Window CreateRepairWindow(Assembly assembly)
    {
        Type repairType = assembly.GetType("PrayerAutomation.UI.LockScreenModeRepairWindow", true)!;
        ConstructorInfo constructor = repairType.GetConstructor(Members, null, [typeof(Func<bool>)], null) ??
            throw new InvalidOperationException("The inert repair-window constructor is missing.");
        return (Window)constructor.Invoke([(Func<bool>)(() => false)]);
    }

    /// <summary>Verifies callout layout, semantic result banners, and accessibility contracts.</summary>
    /// <param name="window">Main window under test.</param>
    /// <param name="assembly">Product assembly containing the repair window.</param>
    private static void VerifyCalloutLayoutAndAccessibility(Window window, Assembly assembly)
    {
        Border reminder = (Border)window.FindName("ReminderPreviewCallout")!;
        Border settingsMode = (Border)window.FindName("LockScreenModePill")!;
        Border status = FindBorderContainingText(window, "Status uji dan pemulihan") ??
            throw new InvalidOperationException("The lock-screen test-status callout is missing.");
        Border repair = FindBorderContainingText(window, "Layar kunci tidak sesuai mode?") ??
            throw new InvalidOperationException("The lock-screen repair callout is missing.");
        Border history = (Border)window.FindName("LockScreenHistoryCallout")!;
        Check(reminder.Margin == new Thickness(8, 0, 0, 0), "Reminder callout must keep its left margin.");
        Check(reminder.CornerRadius == new CornerRadius(4), "Reminder callout must keep its four-DIP corner radius.");
        Check(reminder.Padding == new Thickness(12), "Reminder callout must keep its 12-DIP padding.");
        Check(settingsMode.CornerRadius == new CornerRadius(4), "Settings mode pill must keep its four-DIP corner radius.");
        Check(settingsMode.Padding == new Thickness(9, 6, 9, 6), "Settings mode pill must keep its 9-by-6-DIP padding.");
        Check(settingsMode.Margin == new Thickness(0, 8, 0, 6), "Settings mode pill must keep its surrounding margins.");
        Check(status.MinHeight == 120 && double.IsNaN(status.Height) && double.IsPositiveInfinity(status.MaxHeight),
            "Lock-screen status callout must reserve 120 DIP and grow only for unusually long messages.");
        Check(!Descendants(status).OfType<ScrollViewer>().Any(),
            "Lock-screen status callout must not trap the settings mouse wheel in an inner ScrollViewer.");
        Check(status.CornerRadius == new CornerRadius(4), "Lock-screen status callout must keep its four-DIP corner radius.");
        Check(status.Padding == new Thickness(10, 8, 10, 8), "Lock-screen status callout must keep its 10-by-8-DIP padding.");
        Check(status.Margin == new Thickness(0, 8, 0, 0), "Lock-screen status callout must keep its top margin.");
        Check(repair.CornerRadius == new CornerRadius(4), "Lock-screen repair callout must keep its four-DIP corner radius.");
        Check(repair.Padding == new Thickness(10, 8, 10, 8), "Lock-screen repair callout must keep its 10-by-8-DIP padding.");
        Check(repair.Margin == new Thickness(0, 10, 0, 0), "Lock-screen repair callout must keep its top margin.");
        CornerRadius cardRadius = (CornerRadius)window.FindResource("CardCornerRadius");
        Check(history.CornerRadius == cardRadius, "Lock-screen history callout must keep the shared card corner radius.");
        Check(history.Padding == new Thickness(10, 10, 10, 10), "Lock-screen history callout must keep its 10-DIP padding.");
        Check(history.Margin == new Thickness(0, 10, 0, 0), "Lock-screen history callout must keep its top margin.");
        Check(Descendants(reminder).All(element => AutomationProperties.GetLiveSetting(element) == AutomationLiveSetting.Off),
            "Reminder callout and its descendants must not create a live region.");

        TextBlock lockScreenStatus = Field<TextBlock>(window, "LockScreenStatus");
        Check(AutomationProperties.GetLiveSetting(lockScreenStatus) == AutomationLiveSetting.Polite,
            "Lock-screen status must remain a polite live region.");
        VerifyStatusCalloutMeasurement(window, status, lockScreenStatus);

        Window repairWindow = CreateRepairWindow(assembly);
        try
        {
            Border repairMode = (Border)repairWindow.FindName("ModePill")!;
            Check(repairMode.Width == 258 && repairMode.Height == 52,
                "Repair-window mode pill must keep its 258-by-52-DIP size.");
            Check(repairMode.CornerRadius == new CornerRadius(6), "Repair-window mode pill must keep its six-DIP corner radius.");
            Check(repairMode.Padding == new Thickness(9, 5, 9, 5), "Repair-window mode pill must keep its 9-by-5-DIP padding.");

            Brush calloutBackground = (Brush)repairWindow.FindResource("CalloutBackgroundBrush");
            Brush success = (Brush)repairWindow.FindResource("SuccessTextBrush");
            Brush warning = (Brush)repairWindow.FindResource("WarningTextBrush");
            Border done = (Border)repairWindow.FindName("DoneBanner")!;
            VerifyCalloutAppearance(done, calloutBackground, success, new Thickness(1), "repair success banner");
            TextBlock? doneTitle = Descendants(done).OfType<TextBlock>()
                .FirstOrDefault(text => text.Text == "✓ Perbaikan selesai");
            Check(doneTitle is not null && BrushMatches(doneTitle.Foreground, success),
                "Repair success banner title must keep the semantic success foreground.");
            Border warn = (Border)repairWindow.FindName("WarnBox")!;
            VerifyCalloutAppearance(warn, calloutBackground, warning, new Thickness(1), "repair warning banner");
        }
        finally
        {
            repairWindow.Close();
        }
    }

    /// <summary>Measures the longest user-facing status messages against the callout's reserved height.</summary>
    /// <param name="window">Main window under test.</param>
    /// <param name="callout">Status callout Border.</param>
    /// <param name="statusText">Status message TextBlock inside the callout.</param>
    private static void VerifyStatusCalloutMeasurement(Window window, Border callout, TextBlock statusText)
    {
        string original = statusText.Text;
        var samples = new (string Label, string Text, bool MustFitReserved)[]
        {
            ("restore-blocked",
                "Gambar semula belum bisa diverifikasi, jadi aplikasi tidak memasang gambar pengganti. " +
                "Gambar layar kunci tetap seperti saat ini dan catatan pemulihan disimpan. " +
                "Buka Perbaiki mode layar kunci untuk memilih gambar Picture yang benar.", true),
            ("spotlight-no-proof",
                "Spotlight aktif, tetapi belum ada bukti gambar Spotlight tampil (ada 12 aset Spotlight, " +
                "tetapi gambar aktifnya belum terbukti berasal dari Spotlight). " +
                "Sambungkan internet, kunci layar sekali (Win+L), lalu tekan Periksa status sekarang.", true),
            ("spotlight-reset-folder",
                "Reset tidak dijalankan: Folder Spotlight tidak ditemukan atau sedang dipakai proses lain.\n" +
                "Folder: C:\\Users\\NamaPengguna\\AppData\\Local\\Packages\\" +
                "Microsoft.Windows.ContentDeliveryManager_cw5n1h2txyewy\\Settings", false)
        };
        try
        {
            foreach ((string label, string message, bool mustFitReserved) in samples)
            {
                statusText.Text = message;
                window.UpdateLayout();
                Pump();
                if (callout.Child is not FrameworkElement content)
                {
                    Check(false, "Lock-screen status callout must contain a measurable content panel.");
                    continue;
                }
                double required = content.ActualHeight + callout.Padding.Top + callout.Padding.Bottom +
                    callout.BorderThickness.Top + callout.BorderThickness.Bottom;
                Check(callout.ActualHeight + 0.5 >= required,
                    "Lock-screen status callout must not clip status text (" + label + "): actual=" +
                    callout.ActualHeight.ToString("0.#", CultureInfo.InvariantCulture) + ", required=" +
                    required.ToString("0.#", CultureInfo.InvariantCulture) + ".");
                if (mustFitReserved)
                    Check(callout.ActualHeight <= callout.MinHeight + 0.5,
                        "The longest normal status message (" + label + ") must fit within the reserved " +
                        callout.MinHeight.ToString("0.#", CultureInfo.InvariantCulture) + " DIP; actual=" +
                        callout.ActualHeight.ToString("0.#", CultureInfo.InvariantCulture) + ".");
                Console.WriteLine("FORM_STATUS_CALLOUT_HEIGHT sample=" + label +
                    " min_height=" + callout.MinHeight.ToString("0.#", CultureInfo.InvariantCulture) +
                    " actual_height=" + callout.ActualHeight.ToString("0.#", CultureInfo.InvariantCulture) +
                    " content_height=" + content.ActualHeight.ToString("0.#", CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            statusText.Text = original;
            window.UpdateLayout();
            Pump();
        }
    }

    /// <summary>Verifies policy state and theme changes on the rendered settings mode pill.</summary>
    /// <param name="application">Application used to apply theme presets.</param>
    /// <param name="assembly">Product assembly containing the main window and safety record.</param>
    /// <param name="settings">Synthetic settings fixture that must remain unchanged.</param>
    private static void VerifyModePillPolicyFollowsTheme(Application application, Assembly assembly, object settings)
    {
        Type settingsType = settings.GetType();
        Type safetyType = assembly.GetType("PrayerAutomation.UI.LockScreenSafetyInfo", true)!;
        Type backgroundModeType = assembly.GetType("PrayerAutomation.UI.LockScreenBackgroundMode", true)!;
        object pictureMode = Enum.Parse(backgroundModeType, "Picture");
        object normalSafety = CreateSyntheticSafety(safetyType, pictureMode, false, true);
        object policySafety = CreateSyntheticSafety(safetyType, pictureMode, true, false);
        var holder = new SyntheticSafetyHolder { Current = normalSafety };
        Type windowType = assembly.GetType("PrayerAutomation.UI.MainWindow", true)!;
        object syntheticSettings = JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, settingsType), settingsType)!;
        Window second = CreateSyntheticWindow(windowType, settingsType, syntheticSettings, holder);
        try
        {
            foreach (FieldInfo field in windowType.GetFields(Members))
                if (field.GetValue(second) is DispatcherTimer timer) timer.Stop();
            MethodInfo refresh = windowType.GetMethod("RefreshLockScreenSafety", Members) ??
                throw new InvalidOperationException("RefreshLockScreenSafety is missing.");
            MethodInfo apply = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!
                .GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!;
            Border modePill = (Border)second.FindName("LockScreenModePill")!;

            refresh.Invoke(second, [null]);
            Pump();
            Check(BrushMatches(modePill.BorderBrush, (Brush)second.FindResource("AccentBrush")),
                "Normal lock-screen policy must render the active accent border.");

            holder.Current = policySafety;
            refresh.Invoke(second, [null]);
            Pump();
            Check(BrushMatches(modePill.BorderBrush, (Brush)second.FindResource("WarningTextBrush")),
                "Policy-managed lock-screen state must render the active warning border.");

            apply.Invoke(null, [application, "dark"]);
            Pump();
            Check(BrushMatches(modePill.BorderBrush, (Brush)second.FindResource("WarningTextBrush")),
                "A theme change must update the policy warning border without another safety refresh.");

            holder.Current = normalSafety;
            refresh.Invoke(second, [null]);
            Pump();
            Check(BrushMatches(modePill.BorderBrush, (Brush)second.FindResource("AccentBrush")),
                "Returning to normal policy must restore the active accent border.");

            apply.Invoke(null, [application, "nord"]);
            Pump();
            Check(BrushMatches(modePill.BorderBrush, (Brush)second.FindResource("AccentBrush")),
                "A theme change must update the normal accent border without another safety refresh.");
        }
        finally
        {
            foreach (FieldInfo field in windowType.GetFields(Members))
                if (field.GetValue(second) is DispatcherTimer timer) timer.Stop();
            windowType.GetMethod("AllowClose", Members)!.Invoke(second, null);
            second.Close();
            Type manager = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!;
            manager.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [application, "light"]);
            Pump();
        }
    }

    /// <summary>Creates one inert lock-screen safety record for the synthetic window.</summary>
    /// <param name="safetyType">Internal safety record type.</param>
    /// <param name="pictureMode">Resolved Picture enum value.</param>
    /// <param name="managedByPolicy">Whether policy manages the lock-screen state.</param>
    /// <param name="canChangeTemporarily">Whether a temporary image may be installed.</param>
    /// <returns>An inert safety record with eleven ordered constructor arguments.</returns>
    private static object CreateSyntheticSafety(Type safetyType, object pictureMode, bool managedByPolicy,
        bool canChangeTemporarily)
    {
        ConstructorInfo constructor = safetyType.GetConstructors(Members)
            .Single(candidate => candidate.GetParameters().Length == 11);
        string detail = managedByPolicy
            ? "Synthetic detail: policy manages the lock-screen state."
            : canChangeTemporarily
                ? "Synthetic detail: no native lock-screen operation was performed."
                : "Synthetic detail: temporary image changes are not allowed.";
        object?[] arguments =
        [
            true,
            pictureMode,
            false,
            false,
            canChangeTemporarily,
            "Synthetic safety fixture: no native lock-screen operation was performed.",
            managedByPolicy,
            null,
            "Mode Windows saat ini: Picture (gambar)",
            detail,
            true
        ];
        return constructor.Invoke(arguments);
    }

    /// <summary>Creates a settings window whose external services are inert.</summary>
    /// <param name="windowType">Product main-window type.</param>
    /// <param name="settingsType">Product settings type.</param>
    /// <param name="settings">Synthetic settings fixture.</param>
    /// <param name="holder">Mutable source of the synthetic safety record.</param>
    /// <returns>An unshown settings window.</returns>
    private static Window CreateSyntheticWindow(Type windowType, Type settingsType, object settings,
        SyntheticSafetyHolder holder)
    {
        object currentSafety = holder.Current ??
            throw new InvalidOperationException("The synthetic safety holder must contain a safety record.");
        Type safetyType = currentSafety.GetType();
        Type saveType = typeof(Action<>).MakeGenericType(settingsType);
        ParameterExpression candidate = Expression.Parameter(settingsType, "candidate");
        Delegate save = Expression.Lambda(saveType, Expression.Empty(), candidate).Compile();
        Type inspectType = typeof(Func<>).MakeGenericType(safetyType);
        Delegate inspect = Expression.Lambda(inspectType,
            Expression.Convert(Expression.Property(Expression.Constant(holder), nameof(SyntheticSafetyHolder.Current)),
                safetyType)).Compile();
        ConstructorInfo constructor = windowType.GetConstructor(Members, null,
            [settingsType, saveType, typeof(Action<bool, bool>), typeof(Func<bool>), inspectType], null) ??
            throw new InvalidOperationException("The five-argument MainWindow constructor is missing.");
        return (Window)constructor.Invoke([settings, save,
            (Action<bool, bool>)((_, _) => { }), (Func<bool>)(() => false), inspect]);
    }

    /// <summary>Holds the safety record returned by the synthetic inspection delegate.</summary>
    private sealed class SyntheticSafetyHolder
    {
        /// <summary>Current inert safety record.</summary>
        public object? Current { get; set; }
    }

    /// <summary>Verifies dropdown popup item contrast across all themes, selectors, and item states.</summary>
    /// <param name="window">Main window under test.</param>
    /// <param name="application">Application used to apply theme presets.</param>
    /// <param name="assembly">Product UI assembly.</param>
    /// <param name="tabs">Main tab control used to switch tabs.</param>
    /// <param name="output">Output directory for captured screenshots.</param>
    private static void VerifyDropdownText(Window window, Application application, Assembly assembly, TabControl tabs, string output)
    {
        Type manager = assembly.GetType("PrayerAutomation.UI.ThemeManager", true)!;
        MethodInfo apply = manager.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!;
        var catalog = (IEnumerable)assembly.GetType("PrayerAutomation.UI.ThemeCatalog", true)!.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        DependencyPropertyKey highlighted = (DependencyPropertyKey)typeof(ComboBoxItem).GetField("IsHighlightedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        window.GetType().GetField("_loadingSettings", Members)!.SetValue(window, true);
        int themes = 0, checks = 0;
        double minimum = double.MaxValue;
        foreach (object theme in catalog)
        {
            string id = (string)theme.GetType().GetProperty("Id")!.GetValue(theme)!;
            apply.Invoke(null, [application, id]);
            themes++;
            foreach ((string field, int tab) in new[] { ("CalendarYearBox", 1), ("HijriYearBox", 1), ("MethodBox", 3), ("WidgetModeBox", 3), ("WidgetMotionBox", 3), ("WidgetPositionBox", 3), ("ThemeBox", 3) })
            {
                tabs.SelectedIndex = tab;
                if (tab == 1) Field<TabControl>(window, "CalendarModeTabs").SelectedIndex = field == "HijriYearBox" ? 1 : 0;
                ComboBox combo = Field<ComboBox>(window, field);
                int savedIndex = combo.SelectedIndex;
                bool wasEnabled = combo.IsEnabled;
                combo.IsEnabled = true;
                combo.BringIntoView();
                combo.IsDropDownOpen = true;
                Pump();
                try
                {
                    int[] indices = new[] { 0, Math.Min(1, combo.Items.Count - 1), Math.Max(0, savedIndex) }.Distinct().ToArray();
                    foreach (int index in indices)
                    {
                        var item = combo.ItemContainerGenerator.ContainerFromIndex(index) as ComboBoxItem;
                        Check(item is not null, field + " must realize actual popup items for contrast checks.");
                        if (item is null) continue;
                        item.ApplyTemplate();
                        foreach (string state in new[] { "normal", "highlighted", "selected", "disabled" })
                        {
                            item.IsSelected = state == "selected";
                            item.SetValue(highlighted, state == "highlighted");
                            item.IsEnabled = state != "disabled";
                            Pump();
                            Border? surface = Descendants(item).OfType<Border>().FirstOrDefault(b => b.Background is SolidColorBrush ink && ink.Color.A == 255);
                            TextBlock[] texts = Descendants(item).OfType<TextBlock>().Where(t => !string.IsNullOrWhiteSpace(t.Text)).ToArray();
                            Check(texts.Length > 0 && surface is not null, field + "/" + state + " requires rendered text and item background.");
                            foreach (TextBlock text in texts)
                            {
                                checks++;
                                if (text.Foreground is not SolidColorBrush fg || surface?.Background is not SolidColorBrush bg) { Check(false, "Popup brushes must be solid."); continue; }
                                double ratio = Contrast(fg.Color, bg.Color);
                                minimum = Math.Min(minimum, ratio);
                                Check(ratio >= 4.5, "Rendered dropdown text contrast " + field + "/" + state + "/" + id + ": " + ratio.ToString("0.000", CultureInfo.InvariantCulture) + ":1.");
                            }
                            if (index == 1 && state == "highlighted" && field is "ThemeBox" or "CalendarYearBox" && id is "light" or "dark")
                                Capture(item, Path.Combine(output, "dropdown-" + field + "-" + id + ".png"));
                        }
                        item.SetValue(highlighted, false);
                        item.IsEnabled = true;
                    }
                }
                finally
                {
                    combo.SelectedIndex = savedIndex;
                    combo.IsDropDownOpen = false;
                    combo.IsEnabled = wasEnabled;
                    Pump();
                }
            }
        }
        apply.Invoke(null, [application, "light"]);
        window.GetType().GetField("_loadingSettings", Members)!.SetValue(window, false);
        Check(themes == 8 && checks >= 7 * 8 * 4, "Dropdown contrast must cover seven real selectors in all eight themes and four states.");
        Console.WriteLine("FORM_DROPDOWN_TEXT_CONTRAST themes=" + themes + " selectors=7 checks=" + checks + " minimum=" + minimum.ToString("0.000", CultureInfo.InvariantCulture) + ":1.");
    }

    /// <summary>Computes the WCAG contrast ratio between two colors.</summary>
    /// <param name="a">First color.</param>
    /// <param name="b">Second color.</param>
    /// <returns>Contrast ratio (>= 1).</returns>
    private static double Contrast(Color a, Color b)
    {
        /// <summary>Computes relative luminance of a color.</summary>
        /// <param name="c">Color to evaluate.</param>
        /// <returns>Relative luminance.</returns>
        static double L(Color c)
        {
            /// <summary>Linearizes one 8-bit channel value.</summary>
            /// <param name="value">Channel value 0-255.</param>
            /// <returns>Linearized channel.</returns>
            static double C(byte value) { double x = value / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
            return .2126 * C(c.R) + .7152 * C(c.G) + .0722 * C(c.B);
        }
        double x = L(a), y = L(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    /// <summary>Determines whether an element is treated as an input control for spacing checks.</summary>
    /// <param name="element">Element to test.</param>
    /// <returns>True for buttons, text boxes, and combo boxes.</returns>
    private static bool IsInput(FrameworkElement element) => element is Button or TextBox or ComboBox;
    /// <summary>Bounds of an element relative to an ancestor visual.</summary>
    /// <param name="element">Element to measure.</param>
    /// <param name="ancestor">Ancestor visual used as the coordinate origin.</param>
    /// <returns>Element bounds in ancestor coordinates.</returns>
    private static Rect Bounds(FrameworkElement element, Visual ancestor) => element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));
    /// <summary>Builds formatted text metrics matching the TextBlock's typography.</summary>
    /// <param name="text">Source text block.</param>
    /// <returns>Formatted text for measurement.</returns>
    private static FormattedText TextMetrics(TextBlock text)
    {
        double pixelsPerDip = VisualTreeHelper.GetDpi(text).PixelsPerDip;
        if (pixelsPerDip <= 0) pixelsPerDip = 1;
        var formatted = new FormattedText(text.Text, CultureInfo.CurrentCulture, text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, text.Foreground, pixelsPerDip)
        { MaxTextWidth = Math.Max(1, text.ActualWidth), TextAlignment = text.TextAlignment };
        if (!double.IsNaN(text.LineHeight)) formatted.LineHeight = text.LineHeight;
        return formatted;
    }
    /// <summary>Bounds of the rendered ink of a TextBlock relative to an ancestor visual.</summary>
    /// <param name="text">Text block to measure.</param>
    /// <param name="ancestor">Ancestor visual used as the coordinate origin.</param>
    /// <returns>Ink bounds in ancestor coordinates.</returns>
    private static Rect TextInkBounds(TextBlock text, Visual ancestor) => text.TransformToAncestor(ancestor).TransformBounds(TextMetrics(text).BuildGeometry(new Point()).Bounds);

    /// <summary>Creates the product application with its implicit WPF startup callback aborted exactly once.</summary>
    /// <returns>The created application, with startup suppressed.</returns>
    private static Application CreateApplicationWithoutStartup()
    {
        FieldInfo callbackField = typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Fail closed: WPF startup-callback inspection is unavailable.");
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        DispatcherOperation? startup = null;
        int aborted = 0;
        dispatcher.Hooks.OperationPosted += AbortStartup;
        Application application;
        try { application = (Application)Activator.CreateInstance(typeof(ProductUi::PrayerAutomation.UI.App))!; }
        finally { dispatcher.Hooks.OperationPosted -= AbortStartup; }
        if (aborted != 1 || startup?.Status != DispatcherOperationStatus.Aborted)
            throw new InvalidOperationException("Fail closed: implicit startup must be suppressed exactly once before pumping WPF.");
        VerifyStartupAbsent(application);
        return application;

        /// <summary>Aborts the single implicit WPF startup callback while it is still pending; throws on any unexpected shape.</summary>
        /// <param name="sender">Event sender (unused).</param>
        /// <param name="e">Dispatcher hook event carrying the posted operation.</param>
        void AbortStartup(object? sender, DispatcherHookEventArgs e)
        {
            if (callbackField.GetValue(e.Operation) is not Delegate callback || callback.Method.DeclaringType != typeof(Application) || callback.Method.Name != "<.ctor>b__1_0") return;
            if (e.Operation.Priority != DispatcherPriority.Send || e.Operation.Status != DispatcherOperationStatus.Pending || !e.Operation.Abort())
                throw new InvalidOperationException("Fail closed: startup must be aborted while pending.");
            startup = e.Operation;
            aborted++;
        }
    }

    /// <summary>Fails closed when any consequential startup object was created on the application.</summary>
    /// <param name="application">Application to inspect.</param>
    private static void VerifyStartupAbsent(Application application)
    {
        foreach (string name in new[] { "_singleInstanceMutex", "_tray", "_reminders", "_autoLock", "_lockScreenScheduler", "_widget" })
            if (typeof(ProductUi::PrayerAutomation.UI.App).GetField(name, Members)!.GetValue(application) is not null)
                throw new InvalidOperationException("Fail closed: no startup/session actions may run (" + name + ").");
    }

    /// <summary>Reflects a field from the window, cast to the requested type.</summary>
    /// <typeparam name="T">Field value type.</typeparam>
    /// <param name="window">Window instance to inspect.</param>
    /// <param name="name">Field name.</param>
    /// <returns>The field value.</returns>
    private static T Field<T>(Window window, string name) => (T)window.GetType().GetField(name, Members)!.GetValue(window)!;
    /// <summary>Records a failure message when the condition does not hold.</summary>
    /// <param name="condition">Condition that must hold.</param>
    /// <param name="failure">Failure message recorded when false.</param>
    private static void Check(bool condition, string failure) { if (!condition) Failures.Add(failure); }
    /// <summary>Truncates a string to 70 characters for reports.</summary>
    /// <param name="value">Value to shorten.</param>
    /// <returns>The original or truncated value.</returns>
    private static string Short(string value) => value.Length <= 70 ? value : value[..70] + "…";
    /// <summary>Pumps the dispatcher at ContextIdle priority.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
    /// <summary>Enumerates a dependency object and its descendants depth-first.</summary>
    /// <param name="root">Root to enumerate.</param>
    /// <returns>The root followed by all descendants.</returns>
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    /// <summary>Enumerates the visual ancestors of a dependency object, nearest first.</summary>
    /// <param name="child">Object whose ancestors are enumerated.</param>
    /// <returns>Visual parents starting with the immediate parent.</returns>
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        DependencyObject? current = child;
        while (current is not null)
        {
            DependencyObject? parent = null;
            try { parent = VisualTreeHelper.GetParent(current); }
            catch (InvalidOperationException) { }
            if (parent is null) yield break;
            yield return parent;
            current = parent;
        }
    }
    /// <summary>Renders an element to a PNG file with the themed background brush.</summary>
    /// <param name="element">Element to capture.</param>
    /// <param name="path">Destination PNG path.</param>
    private static void Capture(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        int width = (int)Math.Ceiling(element.ActualWidth);
        int height = (int)Math.Ceiling(element.ActualHeight);
        if (width <= 0 || height <= 0) return;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (DrawingContext context = background.RenderOpen())
            context.DrawRectangle((Brush)element.FindResource("AppBackgroundBrush"), null, new Rect(element.RenderSize));
        bitmap.Render(background);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }
}
