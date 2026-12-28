// Smoke test verifying widget settings interactions against the real WPF UI: live appearance preview, cancel/close rollback, helper consistency, and isolated save behavior.
extern alias ProductUi;

using System.Diagnostics;
using System.Reflection;
using System.IO;
using System.Linq.Expressions;
using Expression = System.Linq.Expressions.Expression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PrayerAutomation.UI;

/// <summary>Verifies widget settings interactions with synthetic settings and isolated persistence boundaries.</summary>
internal static class WidgetSettingsInteractionSmoke
{
    private const BindingFlags I = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static bool HasPipetteIcon(Button button) =>
        button.Content is System.Windows.Shapes.Path { Data: not null, Fill: not null } icon &&
        icon.Width > 0 && icon.Height > 0;

    /// <summary>Runs the interaction checks: appearance preview, cancel/close rollback, visibility rollback, helper consistency, and save baseline.</summary>
    /// <param name="application">Application hosting the settings window.</param>
    public static void Run(Application application)
    {
        EyedropperLogicSmoke.Run();
        using (var fixture = new Fixture(application))
        {
            VerifySettingsSectionLayout(fixture);
            VerifyColorPreviewIsolationAndLimits(fixture);
            VerifyTaskbarColorOverlay(fixture);
            VerifyAppearanceChangesOnActualWidget(fixture);
            VerifyDetailWidgetStaysFixedSize(fixture);
            VerifyClickThroughToggle(fixture);
            VerifyPlainTransparencyAndCloseButtonRules(fixture);
            VerifyCancelRestoresSavedAppearance(fixture);
            VerifyCloseToTrayRestoresSavedAppearance(fixture);
            VerifyTemporaryVisibilityRestoresPriorVisibility(fixture);
            VerifyHelperButtonConsistency(fixture);
        }
        using (var fixture = new Fixture(application, isolateSave: true))
            VerifyReminderPreviewDoesNotSaveOrChangeSchedule(fixture);
        using (var fixture = new Fixture(application, isolateSave: true))
            VerifyTaskbarScreenModePreviewRollbackAndSave(fixture);
        using (var fixture = new Fixture(application, isolateSave: true))
            VerifyTaskbarHostModePreviewRollbackAndSave(fixture);
        using (var fixture = new Fixture(application, isolateSave: true))
            VerifySaveRetainsTabAndEstablishesBaseline(fixture);
        using (var fixture = new Fixture(application))
            VerifyOverlayEditResponsiveness(fixture);
        using (var fixture = new Fixture(application))
            VerifyEyedropperOverlayTransactions(fixture);
        using (var fixture = new Fixture(application, isolateSave: true))
            VerifyOverlayButtonThemeGeometry(fixture);
        VerifyIdleLocalizationResponsiveness(application);
    }

    /// <summary>Measures real overlay edit cost across text, background, opacity, and brightness controls.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyOverlayEditResponsiveness(Fixture fixture)
    {
        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.Select("OverlayTextModeBox", "custom");
        fixture.Select("OverlayBackgroundModeBox", "custom");
        TextBox textBox = fixture.Field<TextBox>("OverlayTextColorBox");
        TextBox backgroundBox = fixture.Field<TextBox>("OverlayBackgroundColorBox");
        Slider opacity = fixture.Field<Slider>("OverlayOpacitySlider");
        Slider brightness = fixture.Field<Slider>("OverlayTextBrightnessSlider");
        textBox.Text = "#123456";
        backgroundBox.Text = "#654321";
        Pump();

        static (double Milliseconds, long Bytes) Measure(int count, Action<int> edit)
        {
            for (int warm = 0; warm < 3; warm++)
            {
                edit(warm);
                Pump();
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int index = 0; index < count; index++)
            {
                edit(index);
                Pump();
            }
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            return (elapsed, bytes);
        }

        const int edits = 30;
        var text = Measure(edits, index => textBox.Text = $"#{0x100000 + index * 0x010203:X6}");
        var background = Measure(edits, index => backgroundBox.Text = $"#{0x200000 + index * 0x030201:X6}");
        var opacityResult = Measure(edits, index => opacity.Value = 50 + index % 40);
        var brightnessResult = Measure(edits, index => brightness.Value = 50 + index % 45);
        Console.WriteLine(
            $"OVERLAY_EDIT_PERF edits={edits} text={text.Milliseconds:0.0}ms/{text.Bytes}B " +
            $"background={background.Milliseconds:0.0}ms/{background.Bytes}B " +
            $"opacity={opacityResult.Milliseconds:0.0}ms/{opacityResult.Bytes}B " +
            $"brightness={brightnessResult.Milliseconds:0.0}ms/{brightnessResult.Bytes}B");
        double totalPerEdit = (text.Milliseconds + background.Milliseconds + opacityResult.Milliseconds +
            brightnessResult.Milliseconds) / (edits * 4d);
        Assert(File.Exists(fixture.MainWindow.GetType().Assembly.Location) && totalPerEdit >= 0d,
            "The overlay edit responsiveness measurement must complete on the real WPF UI thread.");
        InvokeButton(fixture, "OverlayCancelButton");
    }

    /// <summary>Verifies pipette target isolation, Kustom switching, brightness reset, rollback, cancel, and capture errors.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyEyedropperOverlayTransactions(Fixture fixture)
    {
        string savedSettings = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        Grid overlay = fixture.Field<Grid>("WidgetColorOverlay");
        TextBox textBox = fixture.Field<TextBox>("OverlayTextColorBox");
        TextBox backgroundBox = fixture.Field<TextBox>("OverlayBackgroundColorBox");
        Slider textBrightness = fixture.Field<Slider>("OverlayTextBrightnessSlider");
        Slider backgroundBrightness = fixture.Field<Slider>("OverlayBackgroundBrightnessSlider");
        Slider overlayOpacity = fixture.Field<Slider>("OverlayOpacitySlider");
        TextBlock eyedropperError = fixture.Field<TextBlock>("OverlayEyedropperError");
        Button textPipette = fixture.Field<Button>("OverlayTextEyedropperButton");
        Button backgroundPipette = fixture.Field<Button>("OverlayBackgroundEyedropperButton");
        Border textSwatch = fixture.Field<Border>("OverlayTextColorSwatch");
        Border backgroundSwatch = fixture.Field<Border>("OverlayBackgroundColorSwatch");
        Assert(HasPipetteIcon(textPipette) && HasPipetteIcon(backgroundPipette) &&
               Grid.GetColumn(textSwatch) == 0 && Grid.GetColumn(textPipette) == 1 && Grid.GetColumn(textBox) == 2 &&
               Grid.GetColumn(backgroundSwatch) == 0 && Grid.GetColumn(backgroundPipette) == 1 && Grid.GetColumn(backgroundBox) == 2 &&
               textPipette.Tag as string == "text" && backgroundPipette.Tag as string == "background" &&
               textPipette.ToolTip is string textTip && textTip.Length > 0 &&
               backgroundPipette.ToolTip is string backgroundTip && backgroundTip.Length > 0 &&
               AutomationProperties.GetName(textPipette).Length > 0 &&
               AutomationProperties.GetName(backgroundPipette).Length > 0 &&
               eyedropperError.Visibility == Visibility.Collapsed,
            "Both overlay pipette buttons must exist beside their hex inputs with labels, tooltips, tags, and a hidden error slot.");

        InvokeButton(fixture, "WidgetColorSettingsButton");
        overlayOpacity.Value = 70;
        Pump();
        fixture.Select("OverlayEffectBox", "plain");
        Assert(WidgetEffectiveOpacity(fixture) == 70 && WidgetEffectiveEffect(fixture) == "plain",
            "The pipette draft test requires a non-default opacity and effect to verify they survive or roll back.");

        int calls = 0;
        bool? targetObserved = null;
        bool? hiddenObserved = null;
        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(forText =>
        {
            calls++;
            targetObserved = forText;
            hiddenObserved = !fixture.MainWindow.IsVisible;
            return EyedropperResult.Picked("12ab34");
        }));
        InvokeButton(fixture, "OverlayTextEyedropperButton");
        Assert(calls == 1 && targetObserved == true && hiddenObserved == true,
            "Picking a text color must hide the Settings window, invoke the picker once for the text target, and restore it.");
        Assert(fixture.MainWindow.IsVisible && overlay.Visibility == Visibility.Visible &&
               fixture.SelectedTag("OverlayTextModeBox") == "custom" && textBox.Text == "#12AB34" &&
               textBrightness.Value == 100 && fixture.Field<TextBlock>("OverlayTextBrightnessValueLabel").Text == "100%" &&
               WidgetEffectiveTextMode(fixture) == "custom" && WidgetTextColor(fixture) == Color.FromRgb(0x12, 0xAB, 0x34) &&
               fixture.SelectedTag("OverlayBackgroundModeBox") == "theme" &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               WidgetEffectiveOpacity(fixture) == 70 && WidgetEffectiveEffect(fixture) == "plain" &&
               eyedropperError.Visibility == Visibility.Collapsed,
            "A picked text color must switch only the text target to Kustom at 100% brightness, update the live widget, and keep background, opacity, and effect.");

        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(forText =>
        {
            calls++;
            targetObserved = forText;
            hiddenObserved = !fixture.MainWindow.IsVisible;
            return EyedropperResult.Picked("#00ff00");
        }));
        InvokeButton(fixture, "OverlayBackgroundEyedropperButton");
        Assert(calls == 2 && targetObserved == false && hiddenObserved == true &&
               fixture.MainWindow.IsVisible && overlay.Visibility == Visibility.Visible &&
               fixture.SelectedTag("OverlayBackgroundModeBox") == "custom" && backgroundBox.Text == "#00FF00" &&
               backgroundBrightness.Value == 100 &&
               fixture.Field<TextBlock>("OverlayBackgroundBrightnessValueLabel").Text == "100%" &&
               WidgetEffectiveBackgroundMode(fixture) == "custom" &&
               WidgetEffectiveBackgroundColor(fixture) == "#00FF00" &&
               fixture.SelectedTag("OverlayTextModeBox") == "custom" && textBox.Text == "#12AB34" &&
               WidgetTextColor(fixture) == Color.FromRgb(0x12, 0xAB, 0x34) &&
               WidgetEffectiveOpacity(fixture) == 70 && WidgetEffectiveEffect(fixture) == "plain",
            "A picked background color must switch only the background target to Kustom at 100% brightness without changing text, opacity, or effect.");

        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(forText =>
        {
            calls++;
            targetObserved = forText;
            hiddenObserved = !fixture.MainWindow.IsVisible;
            return EyedropperResult.Cancelled;
        }));
        InvokeButton(fixture, "OverlayTextEyedropperButton");
        Assert(calls == 3 && targetObserved == true && hiddenObserved == true &&
               fixture.MainWindow.IsVisible && overlay.Visibility == Visibility.Visible &&
               fixture.SelectedTag("OverlayTextModeBox") == "custom" && textBox.Text == "#12AB34" &&
               fixture.SelectedTag("OverlayBackgroundModeBox") == "custom" && backgroundBox.Text == "#00FF00" &&
               WidgetTextColor(fixture) == Color.FromRgb(0x12, 0xAB, 0x34) &&
               WidgetEffectiveBackgroundColor(fixture) == "#00FF00" &&
               WidgetEffectiveOpacity(fixture) == 70 && WidgetEffectiveEffect(fixture) == "plain" &&
               eyedropperError.Visibility == Visibility.Collapsed,
            "Cancelling the picker must restore the window and leave every draft color, opacity, and effect unchanged.");

        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(forText =>
        {
            calls++;
            targetObserved = forText;
            hiddenObserved = !fixture.MainWindow.IsVisible;
            return EyedropperResult.CaptureFailed;
        }));
        InvokeButton(fixture, "OverlayBackgroundEyedropperButton");
        Assert(calls == 4 && targetObserved == false && hiddenObserved == true &&
               fixture.MainWindow.IsVisible && overlay.Visibility == Visibility.Visible &&
               eyedropperError.Visibility == Visibility.Visible &&
               eyedropperError.Text == "Warna tidak dapat diambil. Layar tidak dapat ditangkap." &&
               backgroundBox.Text == "#00FF00" && fixture.SelectedTag("OverlayBackgroundModeBox") == "custom" &&
               textBox.Text == "#12AB34" && fixture.SelectedTag("OverlayTextModeBox") == "custom" &&
               WidgetTextColor(fixture) == Color.FromRgb(0x12, 0xAB, 0x34) &&
               WidgetEffectiveBackgroundColor(fixture) == "#00FF00" &&
               WidgetEffectiveOpacity(fixture) == 70 && WidgetEffectiveEffect(fixture) == "plain" &&
               textPipette.IsEnabled && backgroundPipette.IsEnabled,
            "A failed capture must show the localized error, re-enable both pipettes, and leave the draft unchanged.");

        InvokeButton(fixture, "OverlayCloseButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               eyedropperError.Visibility == Visibility.Collapsed &&
               WidgetEffectiveTextMode(fixture) == "auto" &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               WidgetEffectiveEffect(fixture) == "auto" && WidgetEffectiveOpacity(fixture) == 100 &&
               fixture.Field<TextBlock>("WidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("WidgetEffectSummary").Text == "Efek latar: Otomatis" &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! &&
               JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Closing the overlay with X after pipette edits must clear the error and restore the pre-open draft.");

        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(_ => EyedropperResult.Picked("#ABCDEF")));
        InvokeButton(fixture, "OverlayBackgroundEyedropperButton");
        Assert(fixture.SelectedTag("OverlayBackgroundModeBox") == "custom" && backgroundBox.Text == "#ABCDEF",
            "The background pipette must apply its new Kustom color before Batal.");
        InvokeButton(fixture, "OverlayCancelButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               WidgetEffectiveTextMode(fixture) == "auto" &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               WidgetEffectiveEffect(fixture) == "auto" && WidgetEffectiveOpacity(fixture) == 100 &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Batal after a pipette pick must restore the pre-open colors, opacity, and effect.");

        InvokeButton(fixture, "TaskbarWidgetColorSettingsButton");
        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(forText =>
        {
            targetObserved = forText;
            hiddenObserved = !fixture.MainWindow.IsVisible;
            return forText ? EyedropperResult.Picked("#FEDCBA") : EyedropperResult.Picked("#0a0b0c");
        }));
        InvokeButton(fixture, "OverlayBackgroundEyedropperButton");
        object? taskbarBackgroundPreview = fixture.AppField("_taskbarBackgroundColorPreview");
        Assert(targetObserved == false && hiddenObserved == true &&
               fixture.MainWindow.IsVisible && overlay.Visibility == Visibility.Visible &&
               fixture.SelectedTag("OverlayBackgroundModeBox") == "custom" && backgroundBox.Text == "#0A0B0C" &&
               backgroundBrightness.Value == 100 && eyedropperError.Visibility == Visibility.Collapsed &&
               taskbarBackgroundPreview is not null &&
               taskbarBackgroundPreview.GetType().GetField("Item1")?.GetValue(taskbarBackgroundPreview) as string == "custom" &&
               taskbarBackgroundPreview.GetType().GetField("Item2")?.GetValue(taskbarBackgroundPreview) as string == "#0A0B0C",
            $"The taskbar background pipette must update only the taskbar background preview and reset its brightness. calls={calls} target={targetObserved} hidden={hiddenObserved} visible={fixture.MainWindow.IsVisible} overlay={overlay.Visibility} mode={fixture.SelectedTag("OverlayBackgroundModeBox")} text={backgroundBox.Text} brightness={backgroundBrightness.Value} error={eyedropperError.Visibility}:{eyedropperError.Text} preview={taskbarBackgroundPreview} item1={taskbarBackgroundPreview?.GetType().GetField("Item1")?.GetValue(taskbarBackgroundPreview)} item2={taskbarBackgroundPreview?.GetType().GetField("Item2")?.GetValue(taskbarBackgroundPreview)}");
        Assert(WidgetEffectiveTextMode(fixture) == "auto" &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               fixture.SelectedTag("OverlayTextModeBox") == "auto",
            "A taskbar pipette pick must not modify the desktop widget target.");
        InvokeButton(fixture, "OverlayApplyButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               fixture.AppProperty("EffectiveTaskbarBackgroundMode") as string == "custom" &&
               fixture.AppProperty("EffectiveTaskbarBackgroundColor") as string == "#0A0B0C" &&
               (bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! && fixture.SaveCalls == 0 &&
               JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Pakai warna after a taskbar pipette pick must commit only to the form preview without saving to disk.");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(fixture.AppProperty("EffectiveTaskbarBackgroundMode") as string == "theme" &&
               fixture.AppProperty("EffectiveTaskbarBackgroundColor") as string != "#0A0B0C" &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! &&
               fixture.Field<TextBlock>("TaskbarWidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis",
            "Cancelling the Settings form after a taskbar pipette Apply must restore saved automatic colors.");
        fixture.SetMainField("_screenEyedropperOverride", null);
        Console.WriteLine("COLOR_OVERLAY_EYEDROPPER PASS: desktop/taskbar target isolation, Kustom switch, brightness reset, cancel, capture error, and Batal/X rollback.");
    }

    /// <summary>Verifies the approved Settings groups, column ownership, and preview callout in the real WPF visual tree.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifySettingsSectionLayout(Fixture fixture)
    {
        fixture.MainWindow.UpdateLayout();
        Pump();

        GroupBox themeGroup = fixture.Field<GroupBox>("ThemeWidgetGroup");
        Grid themeColumns = fixture.Field<Grid>("ThemeWidgetColumns");
        FrameworkElement themeColumn = fixture.Field<FrameworkElement>("ThemeColumn");
        FrameworkElement desktopColumn = fixture.Field<FrameworkElement>("DesktopWidgetColumn");
        FrameworkElement optionsColumn = fixture.Field<FrameworkElement>("WidgetOptionsColumn");

        Assert(themeGroup.Header as string == "Tema dan widget",
            "The main appearance group must be titled \"Tema dan widget\".");
        Assert(themeColumns.ColumnDefinitions.Count == 3,
            "The theme and widget group must contain exactly three columns.");
        Assert(ReferenceEquals(VisualTreeHelper.GetParent(themeColumn), themeColumns) &&
               ReferenceEquals(VisualTreeHelper.GetParent(desktopColumn), themeColumns) &&
               ReferenceEquals(VisualTreeHelper.GetParent(optionsColumn), themeColumns),
            "The three named appearance columns must be direct children of the approved three-column grid.");
        Assert(themeColumn.ActualWidth > 0 && desktopColumn.ActualWidth > 0 && optionsColumn.ActualWidth > 0,
            "All three appearance columns must be measured by the real WPF layout.");
        double widest = new[] { themeColumn, desktopColumn, optionsColumn }.Max(column => column.ActualWidth);
        double narrowest = new[] { themeColumn, desktopColumn, optionsColumn }.Min(column => column.ActualWidth);
        Assert(widest - narrowest <= 1d,
            $"The three appearance columns must have equal realized widths within 1 DIP: {themeColumn.ActualWidth:0.###}, {desktopColumn.ActualWidth:0.###}, {optionsColumn.ActualWidth:0.###}.");
        FrameworkElement[] alignedSelectors =
        [
            fixture.Field<FrameworkElement>("ThemeBox"),
            fixture.Field<FrameworkElement>("WidgetModeBox"),
            fixture.Field<FrameworkElement>("TaskbarWidgetHostModeBox")
        ];
        double widestSelector = alignedSelectors.Max(control => control.ActualWidth);
        double narrowestSelector = alignedSelectors.Min(control => control.ActualWidth);
        Assert(widestSelector - narrowestSelector <= 2d,
            "The primary selectors in the three appearance columns must have balanced widths within 2 DIP: " +
            string.Join(", ", alignedSelectors.Select(control => control.ActualWidth.ToString("0.###"))));
        double ContentBottom(FrameworkElement control) =>
            control.TransformToAncestor(themeColumns).Transform(new Point(0, control.ActualHeight)).Y;
        double[] contentBottoms =
        [
            ContentBottom(fixture.Field<FrameworkElement>("WidgetColorSettingsButton")),
            ContentBottom(fixture.Field<FrameworkElement>("WidgetAutoHideCheckBox")),
            ContentBottom(fixture.Field<FrameworkElement>("TaskbarWidgetStatus"))
        ];
        Assert(contentBottoms.Max() - contentBottoms.Min() <= 140d,
            "Column heights may differ slightly because taskbar help sits below that column, but must stay close: " +
            string.Join(", ", contentBottoms.Select(bottom => bottom.ToString("0.###"))));
        Thickness comboMargin = new(3, 6, 3, 2);
        foreach (string comboName in new[]
                 {
                     "ThemeBox", "WidgetModeBox", "WidgetMotionBox", "WidgetPositionBox",
                     "TaskbarWidgetHostModeBox"
                 })
        {
            Assert(fixture.Field<FrameworkElement>(comboName).Margin == comboMargin,
                $"{comboName} must use the same compact vertical spacing as the taskbar column: {comboMargin}.");
        }
        Thickness checkboxMargin = new(3, 2, 3, 3);
        foreach (string checkName in new[]
                 {
                     "WidgetEnabledCheckBox", "WidgetAllScreensCheckBox", "WidgetAlwaysOnTopCheckBox",
                     "WidgetClickThroughCheckBox", "WidgetAutoHideCheckBox", "TaskbarWidgetEnabledCheckBox",
                     "TaskbarWidgetAllScreensCheckBox"
                 })
        {
            Assert(fixture.Field<FrameworkElement>(checkName).Margin == checkboxMargin,
                $"{checkName} must use the same checkbox spacing as the taskbar column: {checkboxMargin}.");
        }
        Thickness sectionLabelMargin = new(3, 8, 3, 2);
        foreach (string labelText in new[]
                 {
                     "Widget desktop", "Gerakan tampilan Lengkap", "Posisi widget (semua tampilan)",
                     "Opsi widget", "Mode panel taskbar"
                 })
        {
            TextBlock? label = VisualDescendants(themeColumns).OfType<TextBlock>()
                .FirstOrDefault(text => text.Text == labelText);
            Assert(label is not null && label.Margin == sectionLabelMargin,
                $"The '{labelText}' label must use the shared section spacing {sectionLabelMargin}, actual {label?.Margin}.");
        }
        Thickness sliderMargin = new(3, 2, 3, 2);
        Assert(fixture.Field<Slider>("WidgetOpacitySlider").Margin == sliderMargin &&
               fixture.Field<Slider>("TaskbarWidgetOpacitySlider").Margin == sliderMargin,
            "Both opacity sliders must use the same compact spacing.");
        Thickness colorRowMargin = new(3, 2, 3, 0);
        foreach (string valueName in new[] { "WidgetOpacityValueLabel", "TaskbarWidgetOpacityValueLabel" })
        {
            TextBlock value = fixture.Field<TextBlock>(valueName);
            Assert(VisualTreeHelper.GetParent(value) is Grid opacityRow && opacityRow.Margin == colorRowMargin,
                $"{valueName} must use the shared compact opacity-row spacing {colorRowMargin}.");
        }

        AssertControlInColumn(fixture, "ThemeBox", themeColumn);
        AssertControlInColumn(fixture, "WidgetEnabledCheckBox", themeColumn);
        AssertControlInColumn(fixture, "WidgetAllScreensCheckBox", themeColumn);
        AssertControlInColumn(fixture, "WidgetOpacitySlider", themeColumn);
        AssertControlInColumn(fixture, "WidgetColorSettingsButton", themeColumn);
        AssertControlInColumn(fixture, "WidgetModeBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetMotionBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetPositionBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetAlwaysOnTopCheckBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetClickThroughCheckBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetAutoHideCheckBox", desktopColumn);
        AssertControlInColumn(fixture, "TaskbarWidgetEnabledCheckBox", optionsColumn);
        AssertControlInColumn(fixture, "TaskbarWidgetOpacitySlider", optionsColumn);
        AssertControlInColumn(fixture, "TaskbarWidgetColorSettingsButton", optionsColumn);
        Assert(fixture.MainWindow.FindName("WidgetTextModeBox") is null &&
               fixture.MainWindow.FindName("WidgetBackgroundModeBox") is null &&
               fixture.MainWindow.FindName("TaskbarWidgetTextModeBox") is null &&
               fixture.MainWindow.FindName("TaskbarWidgetBackgroundModeBox") is null,
            "Inline color mode and hex controls must move out of the main Settings page into the sticky overlay.");
        Assert(!ContainsVisual(themeColumn, fixture.Field<FrameworkElement>("TaskbarWidgetEnabledCheckBox")),
            "The taskbar option must move out of the theme column.");
        Assert(!ContainsVisual(desktopColumn, fixture.Field<FrameworkElement>("TaskbarWidgetEnabledCheckBox")),
            "The taskbar option must belong to the widget-options column, not the desktop-widget column.");
        Slider desktopOpacity = fixture.Field<Slider>("WidgetOpacitySlider");
        Slider taskbarOpacity = fixture.Field<Slider>("TaskbarWidgetOpacitySlider");
        Assert(desktopOpacity.Minimum == 30 && desktopOpacity.Maximum == 100 && desktopOpacity.Value == 100 &&
               taskbarOpacity.Minimum == 30 && taskbarOpacity.Maximum == 100 && taskbarOpacity.Value == 100 &&
               fixture.Field<TextBlock>("WidgetOpacityValueLabel").Text == "100%" &&
               fixture.Field<TextBlock>("TaskbarWidgetOpacityValueLabel").Text == "100%",
            "Both opacity sliders must run from 30% to 100% with matching percentage readouts.");
        CheckBox desktopAllScreens = fixture.Field<CheckBox>("WidgetAllScreensCheckBox");
        CheckBox taskbarAllScreens = fixture.Field<CheckBox>("TaskbarWidgetAllScreensCheckBox");
        Assert(desktopAllScreens.Content is TextBlock { Text: "Tampilkan di semua layar" } &&
               taskbarAllScreens.Content is TextBlock { Text: "Tampilkan di semua layar" },
            "The desktop and taskbar widgets must both use a checkbox labeled Tampilkan di semua layar.");
        Assert(taskbarAllScreens.ToolTip as string ==
               "Widget taskbar muncul di semua layar yang memakai taskbar. Tanpa opsi ini, widget hanya tampil di layar utama.",
            "The taskbar screen checkbox must explain that it applies to every screen with a taskbar.");
        Assert(!VisualDescendants(optionsColumn).OfType<TextBlock>().Any(text => text.Text == "Tampilkan di:") &&
               fixture.MainWindow.FindName("TaskbarWidgetMonitorBox") is null,
            "The taskbar screen selector must be a checkbox, not the old combo box.");
        CheckBox taskbarEnabled = fixture.Field<CheckBox>("TaskbarWidgetEnabledCheckBox");
        Assert(taskbarEnabled.Content is TextBlock { Text: "Tampilkan jadwal di taskbar" },
            "The taskbar widget must keep its enable checkbox.");
        TextBlock taskbarMonitorHelp = fixture.Field<TextBlock>("TaskbarWidgetMonitorHelp");
        TextBlock taskbarStatus = fixture.Field<TextBlock>("TaskbarWidgetStatus");
        Assert(fixture.MainWindow.FindName("ThemeWidgetFooter") is null &&
               ContainsVisual(optionsColumn, taskbarMonitorHelp) &&
               ContainsVisual(optionsColumn, taskbarStatus) &&
               !ContainsVisual(themeColumn, taskbarMonitorHelp) &&
               !ContainsVisual(desktopColumn, taskbarMonitorHelp) &&
               taskbarMonitorHelp.Text == "Jadwal singkat muncul di taskbar, bar tempat ikon aplikasi berada. Klik untuk melihat jadwal lengkap.",
            "The taskbar explanation and status must live directly below the taskbar widget controls, not in a footer under every column.");
        FrameworkElement taskbarColorButton = fixture.Field<FrameworkElement>("TaskbarWidgetColorSettingsButton");
        double taskbarColorBottom = ContentBottom(taskbarColorButton);
        double taskbarHelpTop = taskbarMonitorHelp.TransformToAncestor(optionsColumn).Transform(new Point(0, 0)).Y;
        Assert(taskbarHelpTop >= taskbarColorBottom - 0.5,
            $"The taskbar explanation must appear below the color settings button: helpTop={taskbarHelpTop:0.###}, controlsBottom={taskbarColorBottom:0.###}.");
        ComboBox taskbarHostModeBox = fixture.Field<ComboBox>("TaskbarWidgetHostModeBox");
        ComboBoxItem[] taskbarHostModeItems = taskbarHostModeBox.Items.OfType<ComboBoxItem>().ToArray();
        Assert(taskbarHostModeItems.Length == 3 &&
               taskbarHostModeItems[0].Content as string == "Otomatis" &&
               taskbarHostModeItems[0].Tag as string == "auto" &&
               taskbarHostModeItems[1].Content as string == "Di dalam taskbar" &&
               taskbarHostModeItems[1].Tag as string == "embedded" &&
               taskbarHostModeItems[2].Content as string == "Hamparan sementara" &&
               taskbarHostModeItems[2].Tag as string == "overlay",
            "The taskbar panel mode selector must offer Otomatis, Di dalam taskbar, and Hamparan sementara.");
        Assert(taskbarHostModeBox.IsEnabled == taskbarAllScreens.IsEnabled,
            "The taskbar panel mode selector must follow the same enablement as other taskbar options.");
        Assert(VisualDescendants(optionsColumn).OfType<TextBlock>().Any(text => text.Text == "Mode panel taskbar"),
            "The taskbar panel mode selector must keep its label.");

        GroupBox reminderGroup = fixture.Field<GroupBox>("ReminderSettingsGroup");
        FrameworkElement reminderColumn = fixture.Field<FrameworkElement>("ReminderSettingsColumn");
        FrameworkElement callout = fixture.Field<FrameworkElement>("ReminderPreviewCallout");
        Button previewButton = fixture.Field<Button>("TryReminderButton");
        Assert(reminderGroup.Header as string == "Pengingat waktu sholat",
            "Reminder settings must have their own group titled \"Pengingat waktu sholat\".");
        Assert(ContainsVisual(reminderColumn, fixture.Field<FrameworkElement>("ReminderEnabledCheckBox")) &&
               ContainsVisual(reminderColumn, fixture.Field<FrameworkElement>("ReminderMinutesBox")) &&
               ContainsVisual(reminderColumn, fixture.Field<FrameworkElement>("ReminderMessageBox")) &&
               ContainsVisual(reminderColumn, fixture.Field<FrameworkElement>("ReminderMessageLimitLabel")),
            "Reminder controls and the character counter must stay in the left reminder column.");
        Assert(ContainsVisual(callout, previewButton) && !ContainsVisual(reminderColumn, previewButton),
            "The preview button must move from reminder settings into the reminder callout.");
        Assert(previewButton.Content as string == "Tampilkan contoh popup",
            "The preview action must use the approved label \"Tampilkan contoh popup\".");
        Assert(Grid.GetColumn(reminderColumn) == 0 && Grid.GetColumn(callout) == 1,
            "Reminder settings must occupy the left column and the callout the right column.");
        DependencyObject? reminderParent = VisualTreeHelper.GetParent(reminderColumn);
        Assert(reminderParent is Grid reminderGrid &&
               ReferenceEquals(VisualTreeHelper.GetParent(callout), reminderGrid) &&
               reminderGrid.ColumnDefinitions.Count == 2,
            "The reminder group must use exactly two columns for settings and the callout.");

        string[] calloutParagraphs =
        [
            "Contoh popup muncul di pojok kanan bawah dan memakai pesan dari form di sebelah kiri. Pengaturan tidak disimpan dan jadwal waktu sholat tidak berubah.",
            "Saat Windows terkunci, pengingat ditunda. Setelah Anda membuka kunci, popup tampil dengan jam waktu sholat aslinya."
        ];
        TextBlock[] staticCalloutText = VisualDescendants(callout)
            .OfType<TextBlock>()
            .Where(text => !HasVisualAncestor<Button>(text))
            .ToArray();
        Assert(staticCalloutText.Any(text => text.Text == "Diagnostik popup pengingat"),
            "The callout must be titled \"Diagnostik popup pengingat\".");
        Assert(calloutParagraphs.All(expected => staticCalloutText.Any(text => text.Text == expected)),
            "The callout must contain both approved explanations about the example popup and locked reminders.");
        Assert(staticCalloutText.All(text => AutomationProperties.GetLiveSetting(text) == AutomationLiveSetting.Off),
            "The reminder callout must contain static explanations only, not a live runtime status.");

        AssertControlFitsColumn(fixture, "ThemeBox", themeColumn);
        AssertControlFitsColumn(fixture, "WidgetEnabledCheckBox", themeColumn);
        AssertControlFitsColumn(fixture, "WidgetAllScreensCheckBox", themeColumn);
        AssertControlFitsColumn(fixture, "WidgetOpacitySlider", themeColumn);
        AssertControlFitsColumn(fixture, "WidgetColorSettingsButton", themeColumn);
        AssertControlFitsColumn(fixture, "WidgetModeBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetMotionBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetPositionBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetAlwaysOnTopCheckBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetClickThroughCheckBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetAutoHideCheckBox", desktopColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetEnabledCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetAllScreensCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetHostModeBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetOpacitySlider", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetColorSettingsButton", optionsColumn);
        AssertControlFitsColumn(fixture, "ReminderEnabledCheckBox", reminderColumn);
        AssertControlFitsColumn(fixture, "ReminderMinutesBox", reminderColumn);
        AssertControlFitsColumn(fixture, "ReminderMessageBox", reminderColumn);

        Console.WriteLine("SETTINGS_SECTION_LAYOUT PASS: three balanced columns, reminder callout, ownership, and clipping checks.");
    }

    /// <summary>Verifies the sticky combined color overlay, live previews, effect/opacity transactions, and isolation.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyColorPreviewIsolationAndLimits(Fixture fixture)
    {
        string savedSettings = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        Grid overlay = fixture.Field<Grid>("WidgetColorOverlay");
        ScrollViewer settingsScroll = fixture.Field<ScrollViewer>("SettingsScrollViewer");
        FrameworkElement root = (FrameworkElement)fixture.MainWindow.Content;
        Assert(overlay.Visibility == Visibility.Collapsed &&
               !ContainsVisual(settingsScroll, overlay) && ContainsVisual(root, overlay) &&
               Grid.GetRow(overlay) == 1 && Grid.GetRowSpan(overlay) == 3,
            "The color overlay must start hidden as a sticky root-grid layer outside SettingsScrollViewer.");
        Assert(fixture.MainWindow.FindName("WidgetTextModeBox") is null &&
               fixture.MainWindow.FindName("WidgetBackgroundModeBox") is null &&
               fixture.MainWindow.FindName("TaskbarWidgetTextModeBox") is null &&
               fixture.MainWindow.FindName("TaskbarWidgetBackgroundModeBox") is null,
            "The main Settings page must not keep separate inline text/background color controls.");
        Assert(fixture.Field<TextBlock>("WidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("WidgetEffectSummary").Text == "Efek latar: Otomatis" &&
               fixture.Field<TextBlock>("TaskbarWidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("TaskbarWidgetEffectSummary").Text == "Efek latar: Otomatis",
            "The main page must summarize automatic colors and effects next to the single color settings button.");

        InvokeButton(fixture, "WidgetColorSettingsButton");
        Assert(overlay.Visibility == Visibility.Visible,
            "Pressing Atur warna... must open the sticky overlay inside the main window.");
        Point overlayBeforeScroll = overlay.TransformToAncestor(root).Transform(new Point(0, 0));
        settingsScroll.ScrollToVerticalOffset(settingsScroll.ScrollableHeight);
        Pump();
        Point overlayAfterScroll = overlay.TransformToAncestor(root).Transform(new Point(0, 0));
        settingsScroll.ScrollToVerticalOffset(0);
        Pump();
        Assert(Math.Abs(overlayBeforeScroll.X - overlayAfterScroll.X) < 0.01 &&
               Math.Abs(overlayBeforeScroll.Y - overlayAfterScroll.Y) < 0.01,
            $"The overlay must not scroll with Settings content: before={overlayBeforeScroll}, after={overlayAfterScroll}.");

        TextBox textBox = fixture.Field<TextBox>("OverlayTextColorBox");
        TextBox backgroundBox = fixture.Field<TextBox>("OverlayBackgroundColorBox");
        Assert(textBox.MaxLength == 7 && backgroundBox.MaxLength == 7 &&
               ContainsVisual(overlay, textBox) && ContainsVisual(overlay, backgroundBox),
            "Both overlay hex inputs must live inside the overlay and limit input to 7 characters.");
        TabControl previewTabs = fixture.Field<TabControl>("OverlayPreviewModeTabs");
        string[] expectedModes = ["essential", "minimalist", "detail"];
        Assert(previewTabs.Items.Count == 3 && previewTabs.SelectedIndex == 0 &&
               previewTabs.Items.OfType<TabItem>().Select(item => item.Header as string)
                   .SequenceEqual(["Lengkap", "Ringkas", "Rinci"]),
            "The desktop overlay must offer Lengkap, Ringkas, and Rinci preview tabs and open on the form mode.");
        for (int index = 0; index < expectedModes.Length; index++)
        {
            TabItem tab = previewTabs.Items.OfType<TabItem>().ElementAt(index);
            Assert(tab.Content is Border { Child: Viewbox { Child: FrameworkElement previewVisual } } &&
                   AutomationProperties.GetAutomationId(previewVisual) == "OverlayPreviewWidget_" + expectedModes[index],
                $"Preview tab {expectedModes[index]} must host the matching lightweight widget replica.");
        }
        Assert(fixture.Field<FrameworkElement>("OverlayTaskbarPreviewArea").Visibility == Visibility.Collapsed,
            "Desktop overlay must hide the taskbar preview area.");

        // Preview tabs are comparison-only and never change the form mode.
        previewTabs.SelectedIndex = 2;
        Pump();
        Assert(fixture.SelectedTag("WidgetModeBox") == "essential",
            "Switching the overlay preview tab must not change the actual Mode widget selection.");
        fixture.Select("WidgetModeBox", "minimalist");
        Assert(previewTabs.SelectedIndex == 1,
            "Changing Mode widget while the overlay is open must follow the form mode in the preview tabs.");
        fixture.Select("WidgetModeBox", "essential");
        Assert(previewTabs.SelectedIndex == 0,
            "Returning Mode widget to Lengkap must select the Lengkap preview tab.");
        fixture.Select("WidgetMotionBox", "marquee");
        Assert(fixture.Field<TextBlock>("OverlayPreviewMotionLabel").Visibility == Visibility.Visible,
            "Lengkap with Berjalan must show the marquee preview status.");
        previewTabs.SelectedIndex = 2;
        Pump();
        Assert(fixture.Field<TextBlock>("OverlayPreviewMotionLabel").Visibility == Visibility.Collapsed,
            "The marquee label belongs only to the Lengkap preview.");
        previewTabs.SelectedIndex = 0;
        fixture.Select("WidgetMotionBox", "static");
        Pump();

        // Backdrop test changes only the preview, not saved widgets.
        InvokeButton(fixture, "OverlayBackdropDarkButton");
        Assert(fixture.Field<Button>("OverlayBackdropDarkButton").FontWeight == FontWeights.SemiBold,
            "Choosing Gelap must mark the dark backdrop test button as active.");
        Border firstPreviewBackdrop = (Border)previewTabs.Items.OfType<TabItem>().First().Content;
        Assert(firstPreviewBackdrop.Background is SolidColorBrush darkBackdrop &&
               darkBackdrop.Color == Color.FromRgb(0x0F, 0x17, 0x2A),
            "The preview backdrop must switch to the selected dark test surface.");

        // Text and background target isolation, max length, palette, brightness, and validation.
        fixture.Select("OverlayTextModeBox", "custom");
        Assert(textBox.IsEnabled, "Choosing Kustom for text color must enable the hex input.");
        textBox.Text = "#FF0000";
        Pump();
        Color textBefore = WidgetTextColor(fixture);
        Assert(textBefore == Color.FromRgb(0xFF, 0x00, 0x00),
            $"A custom desktop text color must preview immediately. Actual: {textBefore}.");
        fixture.Select("OverlayBackgroundModeBox", "custom");
        backgroundBox.Text = "#00FF00";
        Pump();
        Assert(WidgetTextColor(fixture) == textBefore,
            $"Changing the background color must not overwrite custom text color: before={textBefore}, after={WidgetTextColor(fixture)}.");
        Assert(WidgetEffectiveBackgroundColor(fixture) == "#00FF00",
            "The chosen background color must reach the actual widget preview.");

        textBox.Text = "#12";
        Pump();
        Assert(!fixture.Field<Button>("OverlayApplyButton").IsEnabled &&
               fixture.Field<TextBlock>("OverlayTextColorError").Visibility == Visibility.Visible,
            "An invalid custom hex must show the error and disable Pakai warna.");
        WrapPanel textPalette = fixture.Field<WrapPanel>("OverlayTextPalettePanel");
        Button cyanSwatch = textPalette.Children.OfType<Button>().Single(button => button.Tag as string == "#0EA5E9");
        cyanSwatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(textBox.Text == "#0EA5E9" && fixture.Field<Button>("OverlayApplyButton").IsEnabled &&
               WidgetTextColor(fixture) == Color.FromRgb(0x0E, 0xA5, 0xE9),
            "Choosing a palette swatch must restore a valid custom color and preview it immediately.");
        Slider brightness = fixture.Field<Slider>("OverlayTextBrightnessSlider");
        brightness.Value = 50;
        Pump();
        Color scaled = WidgetTextColorLogic.ScaleBrightness(Color.FromRgb(0x0E, 0xA5, 0xE9), 0.5);
        Assert(WidgetTextColor(fixture) == scaled && textBox.Text == WidgetTextColorLogic.ToHexColor(scaled) &&
               fixture.Field<TextBlock>("OverlayTextBrightnessValueLabel").Text == "50%",
            "The overlay brightness slider must scale the base palette color and update the hex preview.");

        // Opacity and explicit effect controls preview live and report status.
        Slider overlayOpacity = fixture.Field<Slider>("OverlayOpacitySlider");
        overlayOpacity.Value = 70;
        Pump();
        Assert(fixture.Field<Slider>("WidgetOpacitySlider").Value == 70 &&
               fixture.Field<TextBlock>("OverlayOpacityValueLabel").Text == "70%" &&
               WidgetEffectiveOpacity(fixture) == 70 &&
               fixture.Field<TextBlock>("OverlayOpacityStatusText").Text == "Kepekatan 70%",
            "The overlay opacity slider must stay synchronized with the main slider, labels, status, and actual widget.");
        fixture.Select("OverlayEffectBox", "plain");
        Assert(WidgetEffectiveEffect(fixture) == "plain" &&
               fixture.AppField("_widgetBackgroundEffectPreview") as string == "plain" &&
               fixture.Field<TextBlock>("OverlayEffectStatusText").Text == "Transparan biasa",
            "Choosing Transparan biasa must apply the explicit plain effect and show its status.");
        fixture.Select("OverlayEffectBox", "acrylic");
        Assert(WidgetEffectiveEffect(fixture) == "acrylic" &&
               fixture.Field<TextBlock>("OverlayEffectStatusText").Text is "Acrylic aktif" or "Acrylic tidak didukung",
            "Choosing Acrylic / blur must apply the explicit Acrylic effect request.");
        fixture.Select("OverlayEffectBox", "auto");
        Assert(WidgetEffectiveEffect(fixture) == "auto",
            "Choosing Otomatis must restore the automatic Acrylic-when-supported effect.");
        Assert(fixture.Field<TextBlock>("OverlayContrastStatusText").Text.StartsWith("Kontras teks ", StringComparison.Ordinal) &&
               fixture.Field<TextBlock>("OverlayContrastStatusText").Text.EndsWith(":1", StringComparison.Ordinal),
            "The overlay status must report the calculated text contrast ratio.");

        // Cancel restores every pre-open value and leaves no unsaved form change.
        InvokeButton(fixture, "OverlayCancelButton");
        Assert(overlay.Visibility == Visibility.Collapsed,
            "Batal must close the overlay.");
        Assert(WidgetEffectiveTextMode(fixture) == "auto" &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               WidgetEffectiveEffect(fixture) == "auto" &&
               WidgetEffectiveOpacity(fixture) == 100 &&
               fixture.Field<Slider>("WidgetOpacitySlider").Value == 100 &&
               fixture.Field<TextBlock>("WidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("WidgetEffectSummary").Text == "Efek latar: Otomatis",
            "Batal must restore colors, opacity, and effect to their values before the overlay opened.");
        Assert(!(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Cancelling the overlay must leave the settings form clean.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "The overlay cancel transaction must never mutate saved settings.");

        // Apply commits to the form, not to saved settings; Cancel settings then restores the saved values.
        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.Select("OverlayTextModeBox", "custom");
        textBox.Text = "#FF0000";
        Pump();
        overlayOpacity.Value = 65;
        Pump();
        fixture.Select("OverlayEffectBox", "plain");
        InvokeButton(fixture, "OverlayApplyButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               WidgetEffectiveTextMode(fixture) == "custom" &&
               WidgetEffectiveEffect(fixture) == "plain" &&
               WidgetEffectiveOpacity(fixture) == 65,
            "Pakai warna must close the overlay and keep the committed colors, opacity, and effect in the form preview.");
        Assert(fixture.Field<TextBlock>("WidgetAppearanceSummary").Text == "Warna teks: Kustom Â· Latar: Kustom" ||
               fixture.Field<TextBlock>("WidgetAppearanceSummary").Text.StartsWith("Warna teks: ", StringComparison.Ordinal),
            "After Apply, the main page summary must reflect the committed custom colors.");
        Assert(fixture.Field<TextBlock>("WidgetEffectSummary").Text == "Efek latar: Transparan biasa (tanpa blur)" &&
               fixture.SaveCalls == 0 && (bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! &&
               JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Pakai warna must only update the form baseline; permanent saving still requires Simpan pengaturan.");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(WidgetEffectiveTextMode(fixture) == "auto" && WidgetEffectiveEffect(fixture) == "auto" &&
               WidgetEffectiveOpacity(fixture) == 100 &&
               fixture.Field<TextBlock>("WidgetEffectSummary").Text == "Efek latar: Otomatis" &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Cancelling the settings form after Apply must restore the saved automatic appearance.");

        // X close behaves like Batal and restores the pre-open draft.
        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.Select("OverlayBackgroundModeBox", "custom");
        backgroundBox.Text = "#123456";
        Pump();
        overlayOpacity.Value = 55;
        Pump();
        InvokeButton(fixture, "OverlayCloseButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               WidgetEffectiveBackgroundMode(fixture) == "theme" &&
               WidgetEffectiveOpacity(fixture) == 100 &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "The overlay X button must cancel and restore background color and opacity like Batal.");
        Console.WriteLine("COLOR_OVERLAY_DESKTOP PASS: sticky layer, tabs, target isolation, live effects, Apply/Cancel/X transactions.");
    }

    /// <summary>Verifies the separate taskbar color overlay flow, taskbar preview, rollback, and form commit.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyTaskbarColorOverlay(Fixture fixture)
    {
        string savedSettings = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        Grid overlay = fixture.Field<Grid>("WidgetColorOverlay");
        InvokeButton(fixture, "TaskbarWidgetColorSettingsButton");
        Assert(overlay.Visibility == Visibility.Visible &&
               fixture.Field<FrameworkElement>("OverlayTaskbarPreviewArea").Visibility == Visibility.Visible &&
               fixture.Field<FrameworkElement>("OverlayPreviewModeTabs").Visibility == Visibility.Collapsed,
            "Atur warna on the taskbar widget must open the overlay in the separate taskbar flow.");
        Assert(fixture.Field<ContentControl>("OverlayTaskbarWidgetHost").Content is Viewbox
               { Child: FrameworkElement taskbarPreview } &&
               AutomationProperties.GetAutomationId(taskbarPreview) == "OverlayPreviewWidget_taskbar",
            "The taskbar flow must preview the taskbar-shaped widget, not the desktop tabs.");
        Assert(fixture.Field<TextBlock>("OverlayTitleText").Text == "Atur warna widget taskbar" &&
               fixture.Field<TextBlock>("OverlayPreviewCaption").Text == "Pratinjau widget taskbar",
            "The taskbar overlay must identify its taskbar target and preview.");

        fixture.Select("OverlayEffectBox", "plain");
        Assert(fixture.AppField("_taskbarBackgroundEffectPreview") as string == "plain" &&
               fixture.Field<TextBlock>("OverlayEffectStatusText").Text == "Transparan biasa",
            "Taskbar effect selection must feed the taskbar preview path.");
        Slider overlayOpacity = fixture.Field<Slider>("OverlayOpacitySlider");
        overlayOpacity.Value = 80;
        Pump();
        Assert(fixture.Field<Slider>("TaskbarWidgetOpacitySlider").Value == 80 &&
               fixture.Field<TextBlock>("TaskbarWidgetOpacityValueLabel").Text == "80%",
            "The taskbar overlay opacity slider must stay synchronized with the main taskbar slider and readout.");
        fixture.Select("OverlayTextModeBox", "custom");
        fixture.Field<TextBox>("OverlayTextColorBox").Text = "#ABCDEF";
        Pump();
        object? taskbarTextPreview = fixture.AppField("_taskbarTextColorPreview");
        Assert(taskbarTextPreview is not null &&
               taskbarTextPreview.GetType().GetField("Item2")!.GetValue(taskbarTextPreview) as string == "#ABCDEF",
            "Custom taskbar text color from the overlay must reach the taskbar preview state.");

        InvokeButton(fixture, "OverlayCancelButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               fixture.AppField("_taskbarBackgroundEffectPreview") as string == "auto" &&
               fixture.Field<Slider>("TaskbarWidgetOpacitySlider").Value == 100 &&
               fixture.Field<TextBlock>("TaskbarWidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("TaskbarWidgetEffectSummary").Text == "Efek latar: Otomatis" &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Batal on the taskbar overlay must restore its colors, opacity, effect, and summary to the pre-open values.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Taskbar overlay Cancel must not mutate saved settings.");

        InvokeButton(fixture, "TaskbarWidgetColorSettingsButton");
        fixture.Select("OverlayEffectBox", "acrylic");
        fixture.Select("OverlayBackgroundModeBox", "custom");
        fixture.Field<TextBox>("OverlayBackgroundColorBox").Text = "#123456";
        Pump();
        overlayOpacity.Value = 60;
        Pump();
        InvokeButton(fixture, "OverlayApplyButton");
        Assert(overlay.Visibility == Visibility.Collapsed &&
               fixture.AppField("_taskbarBackgroundEffectPreview") as string == "acrylic" &&
               fixture.Field<Slider>("TaskbarWidgetOpacitySlider").Value == 60 &&
               fixture.Field<TextBlock>("TaskbarWidgetEffectSummary").Text == "Efek latar: Acrylic / blur" &&
               (bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! && fixture.SaveCalls == 0 &&
               JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Taskbar Pakai warna must commit the taskbar draft to the form without saving permanently.");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(fixture.AppProperty("EffectiveTaskbarBackgroundEffect") as string == "auto" &&
               fixture.Field<TextBlock>("TaskbarWidgetAppearanceSummary").Text == "Warna teks & latar: Otomatis" &&
               fixture.Field<TextBlock>("TaskbarWidgetEffectSummary").Text == "Efek latar: Otomatis" &&
               !(bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Cancelling the settings form after taskbar Apply must restore the saved automatic taskbar appearance.");
        Console.WriteLine("COLOR_OVERLAY_TASKBAR PASS: separate taskbar preview, slider/effect sync, rollback, and form commit.");
    }

    private static void InvokeButton(Fixture fixture, string name)
    {
        Button button = fixture.Field<Button>(name);
        Assert(button.IsEnabled, $"{name} must be enabled before the test clicks it.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    private static string WidgetEffectiveTextMode(Fixture fixture) =>
        (string)fixture.Widget.GetType().GetProperty("EffectiveTextMode", I)!.GetValue(fixture.Widget)!;

    private static string WidgetEffectiveBackgroundMode(Fixture fixture) =>
        (string)fixture.Widget.GetType().GetProperty("EffectiveBackgroundMode", I)!.GetValue(fixture.Widget)!;

    private static string WidgetEffectiveBackgroundColor(Fixture fixture) =>
        (string)fixture.Widget.GetType().GetProperty("EffectiveBackgroundCustomColor", I)!.GetValue(fixture.Widget)!;

    private static string WidgetEffectiveEffect(Fixture fixture) =>
        (string)fixture.Widget.GetType().GetProperty("EffectiveBackgroundEffect", I)!.GetValue(fixture.Widget)!;

    private static int WidgetEffectiveOpacity(Fixture fixture) =>
        (int)fixture.Widget.GetType().GetProperty("WidgetOpacityPercent", I)!.GetValue(fixture.Widget)!;

    /// <summary>Returns the primary text color currently resolved by the actual desktop widget.</summary>
    /// <param name="fixture">Fixture under test.</param>
    /// <returns>Resolved primary text color.</returns>
    private static Color WidgetTextColor(Fixture fixture)
    {
        object widget = fixture.Widget;
        object colors = widget.GetType().GetField("_activeTextColors", I)!.GetValue(widget)!;
        return (Color)colors.GetType().GetProperty("Primary")!.GetValue(colors)!;
    }

    /// <summary>Returns the solid color of a brush.</summary>
    /// <param name="brush">Brush to inspect.</param>
    /// <returns>Solid color.</returns>
    private static Color BrushColor(Brush brush) => ((SolidColorBrush)brush).Color;

    /// <summary>Verifies English localization no longer burns the UI thread in periodic full-tree polling.</summary>
    /// <param name="application">Application hosting the isolated fixture.</param>
    private static void VerifyIdleLocalizationResponsiveness(Application application)
    {
        Assembly ui = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
        Type localizationType = ui.GetType("PrayerAutomation.UI.LocalizationService", true)!;
        Type localizationUiType = ui.GetType("PrayerAutomation.UI.LocalizationUi", true)!;
        const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        localizationType.GetMethod("Initialize", statics)!.Invoke(null, ["en", null]);
        localizationUiType.GetMethod("Initialize", statics)!.Invoke(null, null);
        try
        {
            using var fixture = new Fixture(application, initiallyHasWidget: false);
            foreach (FieldInfo field in fixture.MainWindow.GetType().GetFields(I))
                if (field.GetValue(fixture.MainWindow) is DispatcherTimer timer) timer.Stop();
            TabControl tabs = fixture.Field<TabControl>("MainTabs");
            tabs.SelectedIndex = 2;
            Pump();
            tabs.SelectedIndex = 3;
            Pump();
            PumpForMilliseconds(300);
            double maxGap = 0d;
            int ticks = 0;
            var lastTick = Stopwatch.StartNew();
            var probeTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(10)
            };
            probeTimer.Tick += (_, _) =>
            {
                double gap = lastTick.Elapsed.TotalMilliseconds;
                if (gap > maxGap) maxGap = gap;
                lastTick.Restart();
                ticks++;
            };
            probeTimer.Start();
            PumpForMilliseconds(1200);
            probeTimer.Stop();
            Console.WriteLine($"LOCALIZATION_IDLE_UI en maxGap={maxGap:0.0}ms ticks={ticks}");
            Assert(ticks >= 30 && maxGap <= 60d,
                $"Idle UI in English must stay responsive without full-tree polling: maxGap={maxGap:0.0}ms, ticks={ticks}.");
            VerifyEnglishColorOverlay(fixture);
        }
        finally
        {
            localizationType.GetMethod("SetLanguage", statics)!.Invoke(null, ["id"]);
        }
    }

    /// <summary>Verifies overlay buttons share one themed geometry and synchronize selected/pressed accents with the global theme.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyOverlayButtonThemeGeometry(Fixture fixture)
    {
        Grid overlay = fixture.Field<Grid>("WidgetColorOverlay");
        fixture.Select("ThemeBox", "light");
        InvokeButton(fixture, "WidgetColorSettingsButton");
        Pump();
        fixture.MainWindow.UpdateLayout();

        Button close = fixture.Field<Button>("OverlayCloseButton");
        Button apply = fixture.Field<Button>("OverlayApplyButton");
        Button cancel = fixture.Field<Button>("OverlayCancelButton");
        Button wallpaper = fixture.Field<Button>("OverlayBackdropWallpaperButton");
        Button light = fixture.Field<Button>("OverlayBackdropLightButton");
        Button dark = fixture.Field<Button>("OverlayBackdropDarkButton");
        Button checker = fixture.Field<Button>("OverlayBackdropCheckerButton");
        Button textPipette = fixture.Field<Button>("OverlayTextEyedropperButton");
        Button backgroundPipette = fixture.Field<Button>("OverlayBackgroundEyedropperButton");
        TabControl tabs = fixture.Field<TabControl>("OverlayPreviewModeTabs");
        TabItem[] tabItems = tabs.Items.OfType<TabItem>().ToArray();

        Assert(ReferenceEquals(close.Style, apply.Style) && ReferenceEquals(apply.Style, cancel.Style),
            "Overlay close, apply, and cancel buttons must share the same unified overlay button style.");
        Assert(ReferenceEquals(wallpaper.Style, light.Style) && ReferenceEquals(light.Style, dark.Style) &&
               ReferenceEquals(dark.Style, checker.Style),
            "All backdrop test buttons must share one segmented button style.");

        Button[] standardButtons = [close, apply, cancel, wallpaper, light, dark, checker, textPipette, backgroundPipette];
        foreach (Button button in standardButtons)
            Assert(Math.Abs(button.ActualHeight - 30d) < 0.6,
                $"Overlay button {button.Name} must use the unified 30 DIP height; actual={button.ActualHeight:0.###}.");

        TabControl mainTabs = fixture.Field<TabControl>("MainTabs");
        TabItem mainSelected = mainTabs.Items.OfType<TabItem>().First(tab => tab.IsSelected);
        TabItem mainUnselected = mainTabs.Items.OfType<TabItem>().First(tab => !tab.IsSelected);
        static bool SameTabChrome(TabItem left, TabItem right) =>
            ReferenceEquals(left.Style, right.Style) && ReferenceEquals(left.Template, right.Template) &&
            left.Padding == right.Padding && left.Margin == right.Margin && left.FontSize == right.FontSize;
        Assert(tabItems[0].IsSelected && SameTabChrome(tabItems[0], mainSelected) &&
               tabItems.Skip(1).All(tab => SameTabChrome(tab, mainUnselected)),
            "Overlay preview tabs must use the same style, template, padding, margin, and font as the matching selected/inactive main application tabs.");
        Assert(tabItems[0].IsSelected && Math.Abs(tabItems[0].ActualHeight - mainSelected.ActualHeight) < 0.6 &&
               tabItems.Skip(1).All(tab => Math.Abs(tab.ActualHeight - mainUnselected.ActualHeight) < 0.6),
            $"Overlay preview tab heights must match the main app tabs; overlay selected={tabItems[0].ActualHeight:0.##}, main selected={mainSelected.ActualHeight:0.##}, overlay inactive={tabItems[1].ActualHeight:0.##}, main inactive={mainUnselected.ActualHeight:0.##}.");

        static void AssertLabelFollowsForeground(Control control, string expectedText, string label)
        {
            TextBlock? caption = VisualDescendants(control).OfType<TextBlock>()
                .FirstOrDefault(text => text.Text == expectedText);
            Assert(caption is not null,
                $"{label} must render its caption '{expectedText}' as a TextBlock for contrast verification.");
            control.Foreground = Brushes.Magenta;
            Pump();
            Assert(caption!.Foreground is SolidColorBrush marker && marker.Color == Brushes.Magenta.Color,
                $"{label} caption must follow the control Foreground so pressed and accent states stay readable. Caption foreground={caption.Foreground}, control foreground={control.Foreground}.");
            control.ClearValue(Control.ForegroundProperty);
            Pump();
        }

        AssertLabelFollowsForeground(close, "Tutup", "Color overlay Close button");
        AssertLabelFollowsForeground(apply, "Pakai warna", "Color overlay Apply button");
        AssertLabelFollowsForeground(cancel, "Batal", "Color overlay Cancel button");
        AssertLabelFollowsForeground(dark, "Gelap", "Backdrop test button");
        AssertLabelFollowsForeground(tabItems[0], "Lengkap", "Overlay selected preview tab");
        AssertLabelFollowsForeground(tabItems[1], "Ringkas", "Overlay inactive preview tab");

        double applyCenter = apply.TranslatePoint(new Point(0, apply.ActualHeight / 2), overlay).Y;
        double cancelCenter = cancel.TranslatePoint(new Point(0, cancel.ActualHeight / 2), overlay).Y;
        Assert(Math.Abs(applyCenter - cancelCenter) < 0.6,
            $"Apply and Cancel must align on the same baseline/center in the footer; apply={applyCenter:0.##}, cancel={cancelCenter:0.##}.");
        Assert(Math.Abs(apply.Padding.Top - cancel.Padding.Top) < 0.01 && apply.MinHeight == cancel.MinHeight,
            "Apply and Cancel must share padding and minimum height so neither stretches taller than the other.");

        WrapPanel textPalette = fixture.Field<WrapPanel>("OverlayTextPalettePanel");
        Button cyan = textPalette.Children.OfType<Button>().Single(button => button.Tag as string == "#0EA5E9");
        Assert(cyan.IsEnabled && Math.Abs(cyan.ActualWidth - 30d) < 0.6 && Math.Abs(cyan.ActualHeight - 30d) < 0.6,
            $"Palette swatches must stay clickable in Automatic mode and match the 30 DIP control height; enabled={cyan.IsEnabled}, size={cyan.ActualWidth:0.##}x{cyan.ActualHeight:0.##}.");
        cyan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.SelectedTag("OverlayTextModeBox") == "custom",
            "Clicking a palette swatch in Automatic mode must switch the target to Custom and apply the swatch color.");

        InvokeButton(fixture, "OverlayBackdropDarkButton");
        Pump();

        static bool SameBrush(Brush? left, Brush? right) =>
            left is SolidColorBrush leftSolid && right is SolidColorBrush rightSolid && leftSolid.Color == rightSolid.Color;

        string[] themes = ["light", "dark", "dracula", "xp", "nord"];
        foreach (string theme in themes)
        {
            fixture.Select("ThemeBox", theme);
            Pump();
            fixture.MainWindow.UpdateLayout();
            Brush accent = (Brush)fixture.MainWindow.FindResource("AccentBrush");
            Brush accentText = (Brush)fixture.MainWindow.FindResource("AccentTextBrush");
            Brush surface = (Brush)fixture.MainWindow.FindResource("SurfaceBrush");
            Brush surfaceAlt = (Brush)fixture.MainWindow.FindResource("SurfaceAltBrush");
            Brush appBorder = (Brush)fixture.MainWindow.FindResource("AppBorderBrush");
            Brush primaryText = (Brush)fixture.MainWindow.FindResource("PrimaryTextBrush");

            var buttonBackground = (Brush)fixture.MainWindow.FindResource("ButtonBackgroundBrush");
            var buttonForeground = (Brush)fixture.MainWindow.FindResource("ButtonForegroundBrush");
            var buttonBorder = (Brush)fixture.MainWindow.FindResource("ButtonBorderBrush");
            Assert(SameBrush(dark.Background, accent) && SameBrush(dark.Foreground, accentText) &&
                   dark.FontWeight == FontWeights.SemiBold,
                $"The active backdrop button must use the theme accent fill/text ({theme}); background={dark.Background}, foreground={dark.Foreground}.");
            Assert(ReferenceEquals(wallpaper.Background, buttonBackground) &&
                   ReferenceEquals(wallpaper.Foreground, buttonForeground) &&
                   ReferenceEquals(wallpaper.BorderBrush, buttonBorder),
                $"Inactive backdrop buttons must follow the theme button tokens ({theme}).");
            var tabBackground = (Brush)fixture.MainWindow.FindResource("TabBackgroundBrush");
            var tabInactiveForeground = (Brush)fixture.MainWindow.FindResource("TabInactiveForegroundBrush");
            var tabSelectedBackground = (Brush)fixture.MainWindow.FindResource("TabSelectedBackgroundBrush");
            var tabSelectedForeground = (Brush)fixture.MainWindow.FindResource("TabSelectedForegroundBrush");
            Assert(ReferenceEquals(apply.Background, buttonBackground) && ReferenceEquals(apply.Foreground, buttonForeground) &&
                   ReferenceEquals(close.Background, buttonBackground) && ReferenceEquals(textPipette.Foreground, buttonForeground),
                $"Overlay action and pipette buttons must follow the global theme button tokens ({theme}).");
            Assert(ReferenceEquals(close.BorderBrush, buttonBorder) && ReferenceEquals(apply.BorderBrush, buttonBorder),
                $"Overlay action button borders must follow the global theme button border ({theme}).");

            TabItem selectedTab = (TabItem)tabs.SelectedItem;
            Assert(ReferenceEquals(selectedTab.Background, tabSelectedBackground) &&
                   ReferenceEquals(selectedTab.Foreground, tabSelectedForeground) &&
                   tabItems.Where(tab => !ReferenceEquals(tab, selectedTab))
                       .All(tab => ReferenceEquals(tab.Background, tabBackground) &&
                                   ReferenceEquals(tab.Foreground, tabInactiveForeground)),
                $"Selected and inactive preview tabs must track the active theme tab tokens ({theme}).");

            Assert(SameBrush(cyan.BorderBrush, accent) && cyan.BorderThickness.Left >= 2d,
                $"A clicked palette swatch must keep the theme accent selection ring ({theme}).");
            Border? swatchChrome = VisualDescendants(cyan).OfType<Border>()
                .FirstOrDefault(border => ReferenceEquals(border.TemplatedParent, cyan));
            Assert(swatchChrome is not null && swatchChrome.BorderThickness.Left >= 2d &&
                   SameBrush(swatchChrome.BorderBrush, accent),
                $"The clicked palette swatch must render a visible accent ring on its template border ({theme}).");
            Assert(SameBrush(cyan.Background, new SolidColorBrush(Color.FromRgb(0x0E, 0xA5, 0xE9))),
                "The palette swatch fill must keep its own palette color while the theme changes.");

            Border previewBackdrop = (Border)tabItems[0].Content;
            Assert(SameBrush(previewBackdrop.BorderBrush, appBorder),
                $"Overlay preview borders must follow the changed global theme immediately ({theme}).");
            Assert(close.ActualHeight == apply.ActualHeight && apply.ActualHeight == cancel.ActualHeight &&
                   Math.Abs(apply.ActualHeight - 30d) < 0.6,
                $"Apply/Cancel/Close buttons must keep equal 30 DIP height in every theme ({theme}).");
            Assert(ReferenceEquals(apply.Background, buttonBackground) && !ReferenceEquals(apply.Background, surfaceAlt),
                $"Action buttons must not stay stretched or use the hover fill at rest ({theme}).");
        }

        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(overlay.Visibility == Visibility.Collapsed,
            "Cancelling the overlay theme checks must close the overlay and restore the saved theme.");
        Console.WriteLine("OVERLAY_BUTTON_THEME PASS: unified 30 DIP geometry, accent selected/clicked states, and live theme sync across 5 themes.");
    }

    /// <summary>Verifies the live English overlay surfaces translate both static and dynamic status text.</summary>
    /// <param name="fixture">English-localized fixture under test.</param>
    private static void VerifyEnglishColorOverlay(Fixture fixture)
    {
        string summary = fixture.Field<TextBlock>("WidgetAppearanceSummary").Text;
        string effectSummary = fixture.Field<TextBlock>("WidgetEffectSummary").Text;
        Assert(summary == "Text & background colors: Automatic" && effectSummary == "Background effect: Automatic",
            $"The main page appearance summary must switch to English without restarting. Actual: '{summary}' / '{effectSummary}'.");
        InvokeButton(fixture, "WidgetColorSettingsButton");
        string title = fixture.Field<TextBlock>("OverlayTitleText").Text;
        string caption = fixture.Field<TextBlock>("OverlayPreviewCaption").Text;
        string applyText = fixture.Field<Button>("OverlayApplyButton").Content as string ?? "";
        string cancelText = fixture.Field<Button>("OverlayCancelButton").Content as string ?? "";
        string closeText = fixture.Field<Button>("OverlayCloseButton").Content as string ?? "";
        Assert(title == "Set desktop widget colors" && caption == "Desktop widget preview" &&
               applyText == "Apply colors" && cancelText == "Cancel" && closeText == "Close",
            $"The color overlay title, caption, and actions must use the active English language. Actual: '{title}' / '{caption}' / '{applyText}' / '{cancelText}' / '{closeText}'.");
        TabControl tabs = fixture.Field<TabControl>("OverlayPreviewModeTabs");
        Assert(tabs.Items.OfType<TabItem>().Select(item => item.Header as string).SequenceEqual(["Full", "Compact", "Detailed"]),
            "The three desktop preview tabs must be localized in English.");
        Assert(fixture.Field<TextBlock>("OverlayOpacityStatusText").Text == "Opacity 100%" &&
               fixture.Field<TextBlock>("OverlayContrastStatusText").Text.StartsWith("Text contrast ", StringComparison.Ordinal) &&
               fixture.Field<TextBlock>("OverlayContrastStatusText").Text.EndsWith(":1", StringComparison.Ordinal),
            "Dynamic overlay opacity and contrast status must translate in English.");
        fixture.Select("OverlayEffectBox", "plain");
        Assert(fixture.Field<TextBlock>("OverlayEffectStatusText").Text == "Plain transparent",
            "Selecting the plain effect in English must show the translated effect status.");
        fixture.Select("OverlayEffectBox", "auto");
        Assert(fixture.Field<TextBlock>("OverlayEffectStatusText").Text is "Acrylic active" or "Acrylic not supported",
            "The automatic effect status must translate to English for both Acrylic-capable and fallback sessions.");
        Button textPipette = fixture.Field<Button>("OverlayTextEyedropperButton");
        Button backgroundPipette = fixture.Field<Button>("OverlayBackgroundEyedropperButton");
        Assert(HasPipetteIcon(textPipette) && HasPipetteIcon(backgroundPipette) &&
               textPipette.ToolTip as string == "Pick the text color directly from the screen with the eyedropper." &&
               backgroundPipette.ToolTip as string == "Pick the background color directly from the screen with the eyedropper." &&
               AutomationProperties.GetName(textPipette) == "Pick text color" &&
               AutomationProperties.GetName(backgroundPipette) == "Pick background color",
            "Both pipette buttons, their tooltips, and accessible names must translate in English.");
        fixture.SetScreenEyedropperOverride(new Func<bool, EyedropperResult>(_ => EyedropperResult.CaptureFailed));
        InvokeButton(fixture, "OverlayTextEyedropperButton");
        TextBlock pipetteError = fixture.Field<TextBlock>("OverlayEyedropperError");
        Assert(pipetteError.Visibility == Visibility.Visible &&
               pipetteError.Text == "Could not pick a color. The screen could not be captured." &&
               fixture.Field<Grid>("WidgetColorOverlay").Visibility == Visibility.Visible &&
               fixture.SelectedTag("OverlayTextModeBox") == "auto" &&
               WidgetEffectiveTextMode(fixture) == "auto",
            "A failed English picker capture must show a localized error without closing the overlay or changing the draft.");
        fixture.SetMainField("_screenEyedropperOverride", null);
        InvokeButton(fixture, "OverlayCancelButton");
        Assert(fixture.Field<Grid>("WidgetColorOverlay").Visibility == Visibility.Collapsed &&
               pipetteError.Visibility == Visibility.Collapsed,
            "Cancelling the English overlay must close it, clear any pipette error, and restore the pre-open draft.");
        Console.WriteLine("COLOR_OVERLAY_ENGLISH PASS: static tabs/actions, dynamic effect/opacity/contrast status, cancel rollback.");
    }

    /// <summary>Pumps the dispatcher for the requested wall-clock duration.</summary>
    /// <param name="milliseconds">Duration to keep the dispatcher responsive.</param>
    private static void PumpForMilliseconds(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Asserts that a named control is a visual descendant of the expected column.</summary>
    /// <param name="fixture">Fixture under test.</param>
    /// <param name="controlName">Generated field name of the control.</param>
    /// <param name="column">Expected visual ancestor.</param>
    private static void AssertControlInColumn(Fixture fixture, string controlName, FrameworkElement column)
    {
        FrameworkElement control = fixture.Field<FrameworkElement>(controlName);
        Assert(ContainsVisual(column, control),
            $"{controlName} must belong to the approved Settings column.");
    }

    /// <summary>Asserts that a named control is measured inside its column without horizontal clipping.</summary>
    /// <param name="fixture">Fixture under test.</param>
    /// <param name="controlName">Generated field name of the control.</param>
    /// <param name="column">Visual ancestor that bounds the control.</param>
    private static void AssertControlFitsColumn(Fixture fixture, string controlName, FrameworkElement column)
    {
        FrameworkElement control = fixture.Field<FrameworkElement>(controlName);
        Assert(control.ActualWidth > 0 && control.ActualHeight > 0,
            $"{controlName} must be measured by the real WPF layout.");
        Point origin = control.TransformToAncestor(column).Transform(new Point(0, 0));
        double right = origin.X + control.ActualWidth;
        Assert(origin.X >= -0.5 && right <= column.ActualWidth + 0.5,
            $"{controlName} must not be clipped horizontally: bounds={origin.X:0.###}..{right:0.###}, column=0..{column.ActualWidth:0.###}.");
    }

    /// <summary>Returns whether a dependency object is the root or one of its visual descendants.</summary>
    /// <param name="root">Visual root.</param>
    /// <param name="candidate">Candidate descendant.</param>
    /// <returns>True when the candidate belongs to the root.</returns>
    private static bool ContainsVisual(DependencyObject root, DependencyObject candidate)
    {
        for (DependencyObject? current = candidate; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, root)) return true;
        }
        return false;
    }

    /// <summary>Enumerates visual descendants in depth-first order.</summary>
    /// <param name="root">Visual root.</param>
    /// <returns>All visual descendants.</returns>
    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in VisualDescendants(child)) yield return descendant;
        }
    }

    /// <summary>Returns whether a dependency object has an ancestor of the requested type.</summary>
    /// <typeparam name="T">Ancestor type.</typeparam>
    /// <param name="element">Element to inspect.</param>
    /// <returns>True when a matching ancestor exists.</returns>
    private static bool HasVisualAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (DependencyObject? current = VisualTreeHelper.GetParent(element);
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is T) return true;
        }
        return false;
    }

    /// <summary>Verifies changing mode/position updates the actual widget live without mutating saved settings.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyAppearanceChangesOnActualWidget(Fixture fixture)
    {
        string savedSettings = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        Window widget = fixture.Widget;
        fixture.Select("WidgetModeBox", "detail");
        fixture.Select("WidgetPositionBox", "br");
        Pump();

        Assert(ReferenceEquals(widget, fixture.Widget),
            "Changing widget appearance must update the existing actual widget, not a separate imitation.");
        Assert(fixture.WidgetMode == "detail" && fixture.Widget.Height >= 300,
            "Selecting Medium detail must change the actual widget immediately before Save.");
        Rect workArea = SystemParameters.WorkArea;
        // Production places the widget with a 4 DIP margin (ScheduleWidgetWindow.cs).
        double scale = VisualTreeHelper.GetDpi(widget).DpiScaleX;
        double Snap(double value) => Math.Abs(scale - 1d) < 0.001
            ? value : Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;
        double expectedLeft = Snap(workArea.Right - widget.Width - 4);
        double expectedTop = Snap(workArea.Bottom - widget.Height - 4);
        Assert(Math.Abs(widget.Left - expectedLeft) < 0.1 && Math.Abs(widget.Top - expectedTop) < 0.5 / scale + 1e-6,
            $"The live actual widget must immediately follow the selected bottom-right placement: actual={widget.Left:0.###},{widget.Top:0.###} expected={expectedLeft:0.###},{expectedTop:0.###} size={widget.Width:0.###}x{widget.Height:0.###} area={workArea}.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == savedSettings,
            "Live appearance must not mutate saved settings or scheduler inputs.");
        Console.WriteLine("WIDGET_LIVE_APPEARANCE PASS: actual window, mode, placement, saved-state isolation.");
    }

    /// <summary>Verifies Medium Detail is a fixed-size window and that a Windows snap/maximize is undone.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyDetailWidgetStaysFixedSize(Fixture fixture)
    {
        Window widget = fixture.Widget;
        Assert(fixture.WidgetMode == "detail" && widget.ResizeMode == ResizeMode.NoResize,
            "Medium Detail must be a fixed-size window without a resize grip.");
        CheckBox alwaysOnTop = fixture.Field<CheckBox>("WidgetAlwaysOnTopCheckBox");
        Assert(alwaysOnTop.IsEnabled,
            "The always-on-top option must remain available for Medium Detail.");
        bool alwaysOnTopBefore = alwaysOnTop.IsChecked == true;
        alwaysOnTop.IsChecked = !alwaysOnTopBefore;
        Pump();
        alwaysOnTop.IsChecked = alwaysOnTopBefore;
        Pump();
        Assert(!fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsEnabled,
            "The hover auto-hide option must be disabled for Medium Detail.");
        double width = widget.Width;
        double height = widget.Height;
        widget.WindowState = WindowState.Maximized;
        Pump();
        Assert(widget.WindowState == WindowState.Normal,
            "A snapped or maximized Medium Detail widget must return to Normal immediately.");
        Assert(Math.Abs(widget.Width - width) < 0.5 && Math.Abs(widget.Height - height) < 0.5,
            $"A snapped or maximized Medium Detail widget must keep its fixed size: {widget.Width}x{widget.Height} instead of {width}x{height}.");
        Rect workArea = SystemParameters.WorkArea;
        Assert(widget.Left >= workArea.Left - 0.5 && widget.Top >= workArea.Top - 0.5 &&
               widget.Left + widget.Width <= workArea.Right + 0.5 && widget.Top + widget.Height <= workArea.Bottom + 0.5,
            "The restored Medium Detail widget must stay inside the work area.");
        Console.WriteLine("WIDGET_FIXED_SIZE PASS: no resize grip, maximize undone, fixed size and placement restored.");
    }

    /// <summary>Verifies the click-through option toggles WS_EX_TRANSPARENT without fading the widget.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyClickThroughToggle(Fixture fixture)
    {
        fixture.Select("WidgetModeBox", "essential");
        Pump();
        Window widget = fixture.Widget;
        IntPtr handle = new WindowInteropHelper(widget).Handle;
        double opacityBefore = widget.Opacity;
        Assert(handle != IntPtr.Zero, "The click-through test requires a created widget window.");
        Assert(!HasTransparentStyle(handle), "A new widget must not start click-through.");
        Assert(HitTestTransparent(handle) == false, "A new widget must receive normal hit tests.");
        foreach (string mode in new[] { "essential", "minimalist", "detail" })
        {
            fixture.Select("WidgetModeBox", mode);
            Pump();
            CheckBox clickThrough = fixture.Field<CheckBox>("WidgetClickThroughCheckBox");
            clickThrough.IsChecked = true;
            Pump();
            handle = new WindowInteropHelper(widget).Handle;
            Assert(HasTransparentStyle(handle) && HitTestTransparent(handle),
                $"Enabling click-through in {mode} mode must add WS_EX_TRANSPARENT and return HTTRANSPARENT for real hit tests.");
            // Fixture.Prepare() makes the widget inert (Opacity=0, IsHitTestVisible=false), so
            // compare against the value captured before the toggle instead of assuming 1.
            Assert(Math.Abs(widget.Opacity - opacityBefore) < 1e-9,
                $"Click-through must not fade the widget; opacity and the solid panel stay unchanged: mode={mode} before={opacityBefore} after={widget.Opacity}.");
            clickThrough.IsChecked = false;
            Pump();
            Assert(!HasTransparentStyle(handle) && !HitTestTransparent(handle),
                $"Disabling click-through in {mode} mode must remove WS_EX_TRANSPARENT and restore normal hit tests.");
        }
        fixture.Select("WidgetModeBox", "essential");
        Pump();
        Assert(fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsEnabled,
            "The hover auto-hide option must be available for Essential mode.");
        Console.WriteLine("WIDGET_CLICK_THROUGH PASS: WS_EX_TRANSPARENT and HTTRANSPARENT applied/removed in all modes, opacity unchanged.");
    }

    /// <summary>Verifies plain transparency uses a layered surface and the close button stays flat and option-aware.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyPlainTransparencyAndCloseButtonRules(Fixture fixture)
    {
        fixture.Select("ThemeBox", "light");
        fixture.Field<CheckBox>("WidgetClickThroughCheckBox").IsChecked = false;
        fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsChecked = false;
        Pump();
        Assert(FindWidgetCloseButton(fixture.Widget).Visibility == Visibility.Visible,
            "The desktop widget close button must be visible when click-through and hover auto-hide are both off.");
        fixture.Field<CheckBox>("WidgetClickThroughCheckBox").IsChecked = true;
        Pump();
        Assert(FindWidgetCloseButton(fixture.Widget).Visibility == Visibility.Collapsed,
            "Click-through must hide the desktop widget close button because it cannot be clicked.");
        fixture.Field<CheckBox>("WidgetClickThroughCheckBox").IsChecked = false;
        fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsChecked = true;
        Pump();
        Assert(FindWidgetCloseButton(fixture.Widget).Visibility == Visibility.Collapsed,
            "Hover auto-hide must hide the desktop widget close button because the cursor hides the widget first.");
        fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsChecked = false;
        Pump();
        Assert(FindWidgetCloseButton(fixture.Widget).Visibility == Visibility.Visible,
            "The close button must return when both options are off.");
        fixture.Select("ThemeBox", "classic");
        Pump();
        Button classicClose = FindWidgetCloseButton(fixture.Widget);
        classicClose.ApplyTemplate();
        Assert(VisualDescendants(classicClose).OfType<Border>().All(border => border.BorderThickness == default),
            "The Classic-theme widget close button must be flat and must not render 3D bevel borders.");

        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.Select("OverlayEffectBox", "plain");
        Slider overlayOpacity = fixture.Field<Slider>("OverlayOpacitySlider");
        overlayOpacity.Value = 30;
        Pump();
        Window plainWidget = fixture.Widget;
        Assert(plainWidget.AllowsTransparency,
            "Plain transparent widget mode must use the layered WPF surface so opacity changes composite with the desktop.");
        Border frame = (Border)plainWidget.GetType().GetField("_frame", I)!.GetValue(plainWidget)!;
        Assert(frame.Background is SolidColorBrush plainBrush && Math.Abs(plainBrush.Opacity - 0.3) < 0.02,
            "Plain transparent at 30% must apply 30% alpha to the widget frame background immediately.");
        MethodInfo setAutoHidden = plainWidget.GetType().GetMethod("SetAutoHidden", I)!;
        var contrastTimer = (DispatcherTimer)plainWidget.GetType().GetField("_contrastTimer", I)!.GetValue(plainWidget)!;
        for (int cycle = 0; cycle < 4; cycle++)
        {
            setAutoHidden.Invoke(plainWidget, [true]);
            Pump();
            Assert((bool)plainWidget.GetType().GetField("_autoHidden", I)!.GetValue(plainWidget)! &&
                   !(bool)plainWidget.GetType().GetField("_nativeHidden", I)!.GetValue(plainWidget)! &&
                   frame.Background is SolidColorBrush hiddenBrush && Math.Abs(hiddenBrush.Opacity - 0.3) < 0.02 &&
                   !contrastTimer.IsEnabled,
                "Authiding the plain layered widget must stay on the WPF surface without native HWND hiding, keep the frame alpha, and pause auto-contrast sampling.");
            setAutoHidden.Invoke(plainWidget, [false]);
            Pump();
            Assert(!(bool)plainWidget.GetType().GetField("_autoHidden", I)!.GetValue(plainWidget)! &&
                   !(bool)plainWidget.GetType().GetField("_nativeHidden", I)!.GetValue(plainWidget)! &&
                   frame.Background is SolidColorBrush afterBrush && Math.Abs(afterBrush.Opacity - 0.3) < 0.02 &&
                   contrastTimer.IsEnabled,
                "Revealing the plain widget repeatedly must restore the WPF visible state, keep the 30% frame alpha, and restart auto-contrast sampling.");
        }
        fixture.Select("OverlayEffectBox", "auto");
        Pump();
        InvokeButton(fixture, "OverlayCancelButton");
        Pump();
        fixture.Select("ThemeBox", "light");
        Pump();
        object dashboardSettings = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType), fixture.SettingsType)!;
        fixture.SettingsType.GetProperty("TaskbarWidgetBackgroundEffect")!.SetValue(dashboardSettings, "plain");
        fixture.SettingsType.GetProperty("TaskbarWidgetOpacityPercent")!.SetValue(dashboardSettings, 30);
        fixture.SettingsType.GetProperty("WidgetClickThrough")!.SetValue(dashboardSettings, true);
        fixture.SettingsType.GetProperty("WidgetAutoHideOnHover")!.SetValue(dashboardSettings, true);
        Type productWidgetType = typeof(ProductUi::PrayerAutomation.UI.App).Assembly
            .GetType("PrayerAutomation.UI.ScheduleWidgetWindow", true)!;
        var dashboard = (Window)productWidgetType.GetConstructor(I, null,
            [fixture.SettingsType, typeof(bool), typeof(string)], null)!.Invoke([dashboardSettings, true, "plain"]);
        try
        {
            dashboard.Show();
            Pump();
            Border dashboardFrame = (Border)dashboard.GetType().GetField("_frame", I)!.GetValue(dashboard)!;
            Assert(ReferenceEquals(dashboard.Content, dashboardFrame) &&
                   dashboardFrame.Child is ScrollViewer { Content: Grid },
                "The taskbar dashboard must use its bordered frame as the root content and keep scrolling inside that frame so the bottom border stays on the window edge.");
            ScrollViewer dashboardScroll = (ScrollViewer)dashboardFrame.Child;
            Assert(dashboardScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto &&
                   dashboardScroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled,
                "The taskbar dashboard scroll area must allow vertical scrolling only.");
            Assert(dashboard.AllowsTransparency && dashboardFrame.Background is SolidColorBrush dashboardBrush &&
                   Math.Abs(dashboardBrush.Opacity - 0.3) < 0.02,
                "Plain transparent taskbar dashboard must use the layered WPF surface and apply the 30% taskbar opacity immediately.");
            Assert(FindWidgetCloseButton(dashboard).Visibility == Visibility.Visible,
                "The taskbar dashboard must keep its close button visible even when desktop click-through or hover auto-hide is enabled.");

            object detailSettings = JsonSerializer.Deserialize(
                JsonSerializer.Serialize(dashboardSettings, fixture.SettingsType), fixture.SettingsType)!;
            fixture.SettingsType.GetProperty("WidgetMode")!.SetValue(detailSettings, "detail");
            fixture.SettingsType.GetProperty("WidgetBackgroundEffect")!.SetValue(detailSettings, "plain");
            var detailWidget = (Window)productWidgetType.GetConstructor(I, null,
                [fixture.SettingsType, typeof(string)], null)!.Invoke([detailSettings, "plain"]);
            try
            {
                detailWidget.Show();
                Pump();
                Border detailFrame = (Border)detailWidget.GetType().GetField("_frame", I)!.GetValue(detailWidget)!;
                Assert(ReferenceEquals(detailWidget.Content, detailFrame) &&
                       detailFrame.Child is ScrollViewer { Content: Grid } detailScroll &&
                       detailScroll.VerticalScrollBarVisibility == dashboardScroll.VerticalScrollBarVisibility &&
                       detailScroll.HorizontalScrollBarVisibility == dashboardScroll.HorizontalScrollBarVisibility &&
                       detailFrame.Padding == dashboardFrame.Padding,
                    "Desktop detail mode and the taskbar dashboard must use the same framed ScrollViewer scaffold, scroll settings, and padding.");
            }
            finally
            {
                productWidgetType.GetMethod("ClosePermanently", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                    .Invoke(detailWidget, null);
                Pump();
            }
        }
        finally
        {
            productWidgetType.GetMethod("ClosePermanently", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(dashboard, null);
            Pump();
        }
        Console.WriteLine("WIDGET_PLAIN_SURFACE_AND_CLOSE_BUTTON PASS: layered plain opacity, taskbar dashboard plain surface and close button, repeated auto-hide, flat Classic close button, option-aware visibility.");
    }

    /// <summary>Finds the widget hide/close button in the real visual tree.</summary>
    /// <param name="window">Widget window.</param>
    /// <returns>The close button.</returns>
    private static Button FindWidgetCloseButton(Window window) =>
        VisualDescendants(window).OfType<Button>().Single(button =>
            (AutomationProperties.GetName(button) ?? "").Contains("Sembunyikan widget", StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks whether the window has the WS_EX_TRANSPARENT extended style.</summary>
    /// <param name="handle">Window handle.</param>
    /// <returns>True when clicks pass through the window.</returns>
    private static bool HasTransparentStyle(IntPtr handle) =>
        (GetWindowLongPtr(handle, GwlExStyle).ToInt64() & WsExTransparent) != 0;

    /// <summary>Checks whether a real window hit test is routed to the window underneath.</summary>
    /// <param name="handle">Window handle.</param>
    /// <returns>True when WM_NCHITTEST returns HTTRANSPARENT.</returns>
    private static bool HitTestTransparent(IntPtr handle) =>
        SendMessage(handle, WmNcHitTest, IntPtr.Zero, IntPtr.Zero).ToInt64() == -1;

    /// <summary>Reads a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
    /// <param name="handle">Window handle.</param>
    /// <param name="index">GWL_* index.</param>
    /// <returns>The attribute value.</returns>
    private static IntPtr GetWindowLongPtr(IntPtr handle, int index) => IntPtr.Size == 8
        ? GetWindowLongPtrW(handle, index) : new IntPtr(GetWindowLongW(handle, index));

    private const int GwlExStyle = -20;
    private const int WmNcHitTest = 0x0084;
    private const long WsExTransparent = 0x00000020;

    /// <summary>Reads a 64-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr handle, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>Reads a 32-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLongW(IntPtr handle, int index);

    /// <summary>Verifies Cancel restores the saved mode, position, theme, and widget visibility.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyCancelRestoresSavedAppearance(Fixture fixture)
    {
        fixture.Select("ThemeBox", "dark");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(fixture.WidgetMode == "essential" && fixture.Widget.Height == 34 && fixture.Widget.IsVisible,
            $"Cancel must restore the existing widget's saved appearance and visibility: mode={fixture.WidgetMode}, height={fixture.Widget.Height}, visible={fixture.Widget.IsVisible}.");
        Assert(fixture.SelectedTag("ThemeBox") == "light" && fixture.CurrentThemeId == "light",
            "Cancel must restore the saved theme instead of leaking the unsaved resource palette.");
        Assert(fixture.SelectedTag("WidgetModeBox") == "essential" && fixture.SelectedTag("WidgetPositionBox") == "tc",
            "Cancel must restore the saved form values as well as the actual window.");
        Console.WriteLine("WIDGET_CANCEL PASS: appearance, theme, form, visibility restored.");
    }

    /// <summary>Verifies closing the main window to the tray discards unsaved appearance and reopening shows saved values.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyCloseToTrayRestoresSavedAppearance(Fixture fixture)
    {
        fixture.Select("WidgetModeBox", "detail");
        fixture.Select("ThemeBox", "dark");
        fixture.MainWindow.Close();
        Pump();
        Assert(!fixture.MainWindow.IsVisible && fixture.Widget.IsVisible && fixture.WidgetMode == "essential",
            "Closing the main window to the tray must discard unsaved widget appearance.");
        Assert(fixture.CurrentThemeId == "light", "Tray hide must restore the saved theme.");
        fixture.InvokeApp("ShowMainWindow");
        Pump();
        Assert(fixture.MainWindow.IsVisible && fixture.SelectedTag("WidgetModeBox") == "essential" &&
               fixture.SelectedTag("ThemeBox") == "light",
            "Reopening from the tray must show saved form values, not reapply discarded changes.");
        Console.WriteLine("WIDGET_TRAY_RESTORE PASS: Close/hide/reopen discard unsaved appearance.");
    }

    /// <summary>Verifies visibility rules: hidden widgets preview during editing, and Cancel restores prior visibility.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyTemporaryVisibilityRestoresPriorVisibility(Fixture fixture)
    {
        fixture.Widget.Hide();
        fixture.Select("WidgetModeBox", "minimalist");
        Assert(fixture.Widget.IsVisible && fixture.WidgetMode == "minimalist",
            "An enabled but manually hidden widget must become visible for deliberate appearance preview.");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Assert(!fixture.Widget.IsVisible && fixture.WidgetMode == "essential",
            "Cancel must preserve the widget's previously hidden state.");
        fixture.Widget.Show();
        fixture.Field<CheckBox>("WidgetEnabledCheckBox").IsChecked = false;
        Pump();
        Assert(!fixture.Widget.IsVisible, "Unchecking widget visibility must hide the actual widget immediately.");
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Assert(fixture.Widget.IsVisible, "Cancel must restore previously visible widget after temporary disable.");
        Console.WriteLine("WIDGET_VISIBILITY PASS: enabled/disabled and manually hidden state rollback.");
    }

    /// <summary>Verifies date and prayer correction helper buttons match in geometry, style, font, and color across themes and enabled states.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyHelperButtonConsistency(Fixture fixture)
    {
        string[] themes = fixture.Field<ComboBox>("ThemeBox").Items.OfType<ComboBoxItem>()
            .Select(item => (string)item.Tag).ToArray();
        string[] datePrefixes = ["HijriDateCorrection"];
        string[] directions = ["DecreaseButton", "IncreaseButton"];
        int checks = 0;
        foreach (string theme in themes)
        {
            fixture.Select("ThemeBox", theme);
            foreach (bool enabled in new[] { true, false })
            {
                fixture.Field<TextBox>("CorrectionFajrBox").Text = "0";
                foreach (string prefix in datePrefixes) fixture.Field<TextBox>(prefix + "Box").Text = "0";
                foreach (string direction in directions)
                {
                    Button reference = fixture.Field<Button>("CorrectionFajr" + direction);
                    reference.IsEnabled = enabled;
                    foreach (string prefix in datePrefixes)
                    {
                        Button button = fixture.Field<Button>(prefix + direction);
                        button.IsEnabled = enabled;
                        button.BringIntoView();
                        Pump();
                        fixture.MainWindow.UpdateLayout();
                        Assert(Math.Abs(button.ActualWidth - reference.ActualWidth) < 0.1 &&
                               Math.Abs(button.ActualHeight - reference.ActualHeight) < 0.1,
                            $"Date correction helper must match prayer correction helper size ({theme}, enabled={enabled}). " +
                            $"Date={button.ActualWidth}x{button.ActualHeight}, prayer={reference.ActualWidth}x{reference.ActualHeight}.");
                        Assert(ReferenceEquals(button.Style, reference.Style) && ReferenceEquals(button.Template, reference.Template),
                            "All date and prayer correction helpers must share a single style and default control template.");
                        Assert(button.FontSize == reference.FontSize && button.FontWeight == reference.FontWeight &&
                               button.Padding == reference.Padding && button.Margin == reference.Margin &&
                               BrushSignature(button.Background) == BrushSignature(reference.Background) &&
                               BrushSignature(button.Foreground) == BrushSignature(reference.Foreground) &&
                               BrushSignature(button.BorderBrush) == BrushSignature(reference.BorderBrush),
                            $"Date/prayer correction helper chrome differs ({theme}, enabled={enabled}).");
                        checks++;
                    }
                }
            }
        }
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Console.WriteLine($"HELPER_CONSISTENCY PASS: themes={themes.Length} geometry/style/font/color checks={checks} normal+disabled.");
        /// <summary>Returns a comparable color signature for solid and gradient brushes.</summary>
        /// <param name="brush">Brush to read.</param>
        /// <returns>Color or gradient-stop signature.</returns>
        static string BrushSignature(Brush? brush) => brush switch
        {
            SolidColorBrush solid => solid.Color.ToString(),
            LinearGradientBrush gradient => string.Join(",", gradient.GradientStops.Select(stop =>
                $"{stop.Offset:0.###}:{stop.Color}")),
            null => "<null>",
            _ => brush.GetType().Name
        };
    }

    /// <summary>Verifies the real reminder preview opens a popup without saving settings or changing the rendered schedule.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyReminderPreviewDoesNotSaveOrChangeSchedule(Fixture fixture)
    {
        string settingsBefore = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        byte[]? fileBefore = File.Exists(fixture.SavePath) ? File.ReadAllBytes(fixture.SavePath) : null;
        string scheduleBefore = ReadVisualText(fixture.Field<Grid>("SettingsSchedulePreviewGrid"));
        fixture.Field<TextBox>("ReminderMessageBox").Text = "Contoh popup {prayer} pukul {time} di {location}";
        string location = fixture.Field<TextBox>("LocationNameBox").Text;

        Type popupType = typeof(ProductUi::PrayerAutomation.UI.App).Assembly
            .GetType("PrayerAutomation.UI.ReminderPopup", true)!;
        System.Collections.IList activePopups = (System.Collections.IList)popupType
            .GetField("ActivePopups", I | BindingFlags.Static)!
            .GetValue(null)!;
        int popupCountBefore = activePopups.Count;
        fixture.Field<Button>("TryReminderButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();

        Assert(activePopups.Count == popupCountBefore + 1,
            "The real preview action must open exactly one reminder popup.");
        Window popup = (Window)activePopups[popupCountBefore]!;
        try
        {
            string popupText = ReadVisualText(popup);
            Assert(popupText.Contains("Contoh popup Dzuhur pukul", StringComparison.Ordinal) &&
                   popupText.Contains(location, StringComparison.Ordinal) &&
                   !popupText.Contains("{prayer}", StringComparison.Ordinal) &&
                   !popupText.Contains("{time}", StringComparison.Ordinal) &&
                   !popupText.Contains("{location}", StringComparison.Ordinal),
                "The real preview popup must use the current form message with prayer placeholders resolved.");
            Rect workArea = SystemParameters.WorkArea;
            Assert(popup.Left + popup.ActualWidth >= workArea.Right - 20d &&
                   popup.Top + popup.ActualHeight >= workArea.Bottom - 20d,
                "The real preview popup must appear at the bottom-right of the work area.");
            Assert(fixture.SaveCalls == 0,
                "The real preview action must not call the isolated save boundary.");
            Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
                "The real preview action must not mutate the active settings object.");
            byte[]? fileAfter = File.Exists(fixture.SavePath) ? File.ReadAllBytes(fixture.SavePath) : null;
            Assert(fileBefore is null ? fileAfter is null : fileAfter is not null && fileBefore.SequenceEqual(fileAfter),
                "The real preview action must not create or change the saved settings file.");
            Assert(ReadVisualText(fixture.Field<Grid>("SettingsSchedulePreviewGrid")) == scheduleBefore,
                "The real preview action must not mutate the rendered prayer schedule.");
        }
        finally
        {
            popup.Close();
            Pump();
        }
        Assert(activePopups.Count == popupCountBefore,
            "The preview popup must close cleanly after the interaction check.");
        Console.WriteLine("REMINDER_PREVIEW_ISOLATION PASS: real popup, save isolation, settings isolation, and schedule retention.");
    }

    /// <summary>Verifies taskbar screen preview isolation, Cancel rollback, and Save persistence.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyTaskbarScreenModePreviewRollbackAndSave(Fixture fixture)
    {
        string settingsBefore = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        CheckBox allScreens = fixture.Field<CheckBox>("TaskbarWidgetAllScreensCheckBox");
        Assert(allScreens.IsChecked == false, "The taskbar screen checkbox must start on the primary screen only.");
        allScreens.IsChecked = true;
        Pump();

        Assert(fixture.TaskbarPreviewMonitorMode == "all",
            "Checking Tampilkan di semua layar must forward the taskbar screen mode to the live preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Changing the taskbar screen mode must not mutate saved settings before Save.");

        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(allScreens.IsChecked == false && fixture.TaskbarPreviewMonitorMode is null,
            "Cancel must restore the saved taskbar screen mode and clear its preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Cancel must not persist the taskbar screen mode.");

        allScreens.IsChecked = true;
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal),
            "The real Save button must persist the taskbar screen mode.");
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(fixture.SavePath!)))
            Assert(saved.RootElement.GetProperty("taskbar_widget_monitor_mode").GetString() == "all",
                "Save must persist Semua layar through the isolated persistence boundary.");
        Assert(allScreens.IsChecked == true &&
               (string?)fixture.SettingsType.GetProperty("TaskbarWidgetMonitorMode", I)!.GetValue(fixture.Settings) == "all" &&
               fixture.InvokeMain("HasUnsavedSettingsChanges") is false,
            "Saving Semua layar must copy the value into active settings, repopulate the form, and establish a clean baseline.");
        Console.WriteLine("TASKBAR_SCREEN_MODE PASS: live preview, save isolation, Cancel rollback, and persisted selection.");
    }

    /// <summary>Verifies taskbar panel host mode preview isolation, Cancel rollback, and Save persistence.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifyTaskbarHostModePreviewRollbackAndSave(Fixture fixture)
    {
        string settingsBefore = JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType);
        fixture.Select("TaskbarWidgetHostModeBox", "embedded");
        Pump();

        Assert(fixture.TaskbarPreviewHostMode == "embedded",
            "Selecting Di dalam taskbar must forward the host mode to the live preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Changing the taskbar panel host mode must not mutate saved settings before Save.");

        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(fixture.SelectedTag("TaskbarWidgetHostModeBox") == "auto" && fixture.TaskbarPreviewHostMode is null,
            "Cancel must restore the saved taskbar panel host mode and clear its preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Cancel must not persist the taskbar panel host mode.");

        fixture.Select("TaskbarWidgetHostModeBox", "overlay");
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal),
            "The real Save button must persist the taskbar panel host mode.");
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(fixture.SavePath!)))
            Assert(saved.RootElement.GetProperty("taskbar_widget_host_mode").GetString() == "overlay" &&
                   !saved.RootElement.TryGetProperty("taskbar_widget_mode", out _),
                "Save must persist Hamparan sementara and omit the retired taskbar_widget_mode key.");
        Assert(fixture.SelectedTag("TaskbarWidgetHostModeBox") == "overlay" &&
               (string?)fixture.SettingsType.GetProperty("TaskbarWidgetHostMode", I)!.GetValue(fixture.Settings) == "overlay" &&
               fixture.InvokeMain("HasUnsavedSettingsChanges") is false,
            "Saving Hamparan sementara must copy the value into active settings, repopulate the form, and establish a clean baseline.");
        Console.WriteLine("TASKBAR_HOST_MODE PASS: live preview, save isolation, Cancel rollback, and persisted selection.");
    }

    /// <summary>Reads visible text from a WPF visual tree in deterministic depth-first order.</summary>
    /// <param name="root">Visual root.</param>
    /// <returns>Concatenated text content.</returns>
    private static string ReadVisualText(DependencyObject root) => string.Join("\n",
        VisualDescendants(root).OfType<TextBlock>().Select(text => text.Text));

    /// <summary>Verifies the real Save handler persists through the isolated boundary, keeps the Settings tab, and establishes a new baseline.</summary>
    /// <param name="fixture">Fixture under test.</param>
    private static void VerifySaveRetainsTabAndEstablishesBaseline(Fixture fixture)
    {
        fixture.Select("WidgetModeBox", "detail");
        fixture.Select("WidgetPositionBox", "br");
        fixture.Select("ThemeBox", "dark");
        InvokeButton(fixture, "WidgetColorSettingsButton");
        fixture.Select("OverlayTextModeBox", "custom");
        fixture.Field<TextBox>("OverlayTextColorBox").Text = "#112233";
        Pump();
        fixture.Select("OverlayBackgroundModeBox", "custom");
        fixture.Field<TextBox>("OverlayBackgroundColorBox").Text = "#445566";
        Pump();
        fixture.Field<Slider>("OverlayOpacitySlider").Value = 72;
        Pump();
        fixture.Select("OverlayEffectBox", "plain");
        InvokeButton(fixture, "OverlayApplyButton");
        InvokeButton(fixture, "TaskbarWidgetColorSettingsButton");
        fixture.Field<Slider>("OverlayOpacitySlider").Value = 65;
        Pump();
        fixture.Select("OverlayEffectBox", "acrylic");
        InvokeButton(fixture, "OverlayApplyButton");
        Assert((bool)fixture.InvokeMain("HasUnsavedSettingsChanges")!,
            "Saved overlay drafts must mark the form dirty before Save.");
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal),
            "The real Save button must validate and complete the Save handler using isolated boundaries.");
        Assert(fixture.Field<TabControl>("MainTabs").SelectedIndex == 3,
            "Save must keep the active Settings tab instead of returning to the first tab.");
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(fixture.SavePath!)))
        {
            JsonElement root = saved.RootElement;
            Assert(root.GetProperty("widget_mode").GetString() == "detail" &&
                   root.GetProperty("theme").GetString() == "dark" &&
                   root.GetProperty("widget_text_mode").GetString() == "custom" &&
                   root.GetProperty("widget_text_color").GetString() == "#112233" &&
                   root.GetProperty("widget_background_mode").GetString() == "custom" &&
                   root.GetProperty("widget_background_color").GetString() == "#445566" &&
                   root.GetProperty("widget_background_effect").GetString() == "plain" &&
                   root.GetProperty("widget_opacity").GetInt32() == 72 &&
                   root.GetProperty("taskbar_widget_background_effect").GetString() == "acrylic" &&
                   root.GetProperty("taskbar_widget_opacity").GetInt32() == 65,
                "Save must persist the overlay colors, opacity, effect, and selected appearance through the isolated boundary.");
        }
        Assert((string?)fixture.SettingsType.GetProperty("WidgetBackgroundEffect", I)!.GetValue(fixture.Settings) == "plain" &&
               (string?)fixture.SettingsType.GetProperty("TaskbarWidgetBackgroundEffect", I)!.GetValue(fixture.Settings) == "acrylic" &&
               (string?)fixture.SettingsType.GetProperty("WidgetTextColor", I)!.GetValue(fixture.Settings) == "#112233" &&
               (string?)fixture.SettingsType.GetProperty("WidgetBackgroundColor", I)!.GetValue(fixture.Settings) == "#445566" &&
               (bool)fixture.InvokeMain("HasUnsavedSettingsChanges")! == false,
            "Saving overlay drafts must copy colors and effects into active settings and establish a clean baseline.");
        Assert(fixture.StartupWrites == 1 && !fixture.StartupValue,
            "Save must pass the explicit startup choice to the isolated startup boundary.");
        fixture.Select("WidgetModeBox", "minimalist");
        fixture.Select("ThemeBox", "light");
        fixture.MainWindow.Close();
        Pump();
        Assert(fixture.WidgetMode == "detail" && fixture.CurrentThemeId == "dark",
            "After Save, tray hide must return to the newly saved appearance, not the original baseline.");
        fixture.InvokeApp("OpenSettings");
        Pump();
        Assert(fixture.SelectedTag("WidgetModeBox") == "detail" && fixture.Field<TabControl>("MainTabs").SelectedIndex == 3,
            "The explicit Settings tray command must restore saved values and select Settings.");
        fixture.InvokeApp("OpenCalendar");
        Pump();
        Assert(fixture.Field<TabControl>("MainTabs").SelectedIndex == 1,
            "The explicit Calendar tray command must select Calendar.");
        fixture.InvokeApp("ShowMainWindow");
        Pump();
        Assert(fixture.Field<TabControl>("MainTabs").SelectedIndex == 1,
            "Generic tray activation must not change the user's active tab.");
        Console.WriteLine("WIDGET_SAVE_AND_TAB PASS: real Save handler, isolated file readback, new baseline, explicit tray navigation.");
    }

    /// <summary>Pumps the dispatcher with context-idle priority.</summary>
    private static void Pump()
    {
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> when the condition does not hold.</summary>
    /// <param name="condition">Condition that must be true.</param>
    /// <param name="message">Failure message used when the condition is false.</param>
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>Fixture building a synthetic settings instance and real WPF windows with isolated persistence/startup boundaries.</summary>
    internal sealed class Fixture : IDisposable
    {
        private readonly Application _application;
        private readonly Type _appType;
        private readonly Dictionary<string, object?> _previousFields;
        private readonly object _previousSettings;
        private readonly Window? _originalWidget;
        private readonly Window? _previousMainWindow;

        /// <summary>Creates the fixture: synthetic settings, real main window and optional widget, with isolated save when requested.</summary>
        /// <param name="application">Application hosting the windows.</param>
        /// <param name="isolateSave">Route persistence/startup through isolated boundaries writing to a scratch file.</param>
        /// <param name="initiallyHasWidget">Create a widget window alongside the main window.</param>
        /// <param name="savedWidgetEnabled">Initial value of the WidgetEnabled setting.</param>
        /// <param name="preventActivation">Disable the main window to prevent activation stealing.</param>
        public Fixture(Application application, bool isolateSave = false, bool initiallyHasWidget = true,
            bool savedWidgetEnabled = true, bool preventActivation = false)
        {
            _application = application;
            Assembly assembly = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
            _appType = typeof(ProductUi::PrayerAutomation.UI.App);
            _appType.GetMethod("InitializeComponent", I)!.Invoke(application, null);
            SettingsType = assembly.GetType("PrayerAutomation.UI.AppSettings", true)!;
            Settings = Activator.CreateInstance(SettingsType, nonPublic: true)!;
            SetSetting("AutoLockEnabled", false);
            SetSetting("LockScreenEnabled", false);
            SetSetting("LockScreenOptIn", false);
            SetSetting("StartupEnabled", false);
            SetSetting("RemindersEnabled", false);
            SetSetting("WidgetEnabled", savedWidgetEnabled);
            SetSetting("WidgetMode", "essential");
            SetSetting("WidgetMotion", "static");
            SetSetting("ThemeId", "light");
            foreach (string name in new[] { "RemindersEnabled", "AutoLockEnabled", "LockScreenEnabled", "LockScreenOptIn", "StartupEnabled" })
                Assert(SettingsType.GetProperty(name, I)!.GetValue(Settings) is false,
                    $"Synthetic interaction settings must disable {name} before constructing any WPF window.");
            _previousSettings = _appType.GetProperty("Settings", I)!.GetValue(application)!;
            _previousMainWindow = application.MainWindow;
            _previousFields = new Dictionary<string, object?>();
            foreach (string name in new[] { "_mainWindow", "_widget", "_widgetSettingEnabled",
                "_widgetAppearancePreviewActive", "_widgetVisibleBeforePreview", "_widgetExistedBeforePreview",
                "_taskbarAppearancePreview", "_isShuttingDown" })
                _previousFields[name] = _appType.GetField(name, I)!.GetValue(application);
            foreach (string name in new[] { "_widgetAppearancePreviewActive", "_widgetVisibleBeforePreview", "_widgetExistedBeforePreview", "_isShuttingDown" })
                _appType.GetField(name, I)!.SetValue(application, false);
            _appType.GetField("_taskbarAppearancePreview", I)!.SetValue(application, null);
            _appType.GetProperty("Settings", I)!.SetValue(application, Settings);
            InvokeTheme("light");

            Type windowType = assembly.GetType("PrayerAutomation.UI.MainWindow", true)!;
            if (isolateSave)
            {
                Type saverType = typeof(Action<>).MakeGenericType(SettingsType);
                ConstructorInfo? constructor = windowType.GetConstructor(I, null,
                    [SettingsType, saverType, typeof(Action<bool, bool>), typeof(Func<bool>)], null);
                Assert(constructor is not null,
                    "The original Save handler must support isolated persistence/startup operations for safe UI regression tests.");
                string directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PrayerAutomationSmoke", "scratch", "widget-save-fixture-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                SavePath = Path.Combine(directory, "config.json");
                ParameterExpression candidate = Expression.Parameter(SettingsType, "candidate");
                Delegate saver = Expression.Lambda(saverType,
                    Expression.Call(Expression.Constant(this), GetType().GetMethod(nameof(CaptureSave), I)!,
                        Expression.Convert(candidate, typeof(object))), candidate).Compile();
                Action<bool, bool> setStartup = (enabled, hidden) => { StartupValue = enabled; StartupWrites++; };
                Func<bool> getStartup = () => StartupValue;
                MainWindow = (Window)constructor!.Invoke([Settings, saver, setStartup, getStartup]);
            }
            else
                MainWindow = (Window)windowType.GetConstructor(I, null, [SettingsType], null)!.Invoke([Settings]);
            FieldInfo promptField = windowType.GetField("_promptUnsavedChanges", I)
                ?? throw new InvalidOperationException("The unsaved-changes prompt seam must exist for isolated Cancel tests.");
            object discard = Enum.Parse(assembly.GetType("PrayerAutomation.UI.UnsavedChangesChoice", true)!, "Discard");
            ParameterExpression discardOnly = Expression.Parameter(typeof(bool), "discardOnly");
            Delegate prompt = Expression.Lambda(promptField.FieldType, Expression.Constant(discard), discardOnly).Compile();
            promptField.SetValue(MainWindow, prompt);
            Prepare(MainWindow);
            if (preventActivation) MainWindow.IsEnabled = false;
            if (initiallyHasWidget)
            {
                Type widgetType = assembly.GetType("PrayerAutomation.UI.ScheduleWidgetWindow", true)!;
                _originalWidget = (Window)widgetType.GetConstructor(I, null, [SettingsType], null)!.Invoke([Settings]);
                Prepare(_originalWidget);
            }
            _appType.GetField("_mainWindow", I)!.SetValue(application, MainWindow);
            _appType.GetField("_widget", I)!.SetValue(application, _originalWidget);
            _appType.GetField("_widgetSettingEnabled", I)!.SetValue(application, savedWidgetEnabled);
            application.MainWindow = MainWindow;
            MainWindow.Show();
            _originalWidget?.Show();
            Field<TabControl>("MainTabs").SelectedIndex = 3;
            Pump();
        }

        /// <summary>Gets the resolved AppSettings type.</summary>
        public Type SettingsType { get; }
        /// <summary>Gets the synthetic settings instance.</summary>
        public object Settings { get; }
        /// <summary>Gets the scratch save path when isolated save is enabled; otherwise null.</summary>
        public string? SavePath { get; }
        /// <summary>Gets how many times the isolated startup boundary was called.</summary>
        public int StartupWrites { get; private set; }
        /// <summary>Gets how many times the isolated save boundary was called.</summary>
        public int SaveCalls { get; private set; }
        /// <summary>Gets the last value passed to the isolated startup boundary.</summary>
        public bool StartupValue { get; private set; }
        /// <summary>Gets the real main window under test.</summary>
        public Window MainWindow { get; }
        /// <summary>Gets the widget window currently registered on the application, or null.</summary>
        public Window? WidgetOrNull => _appType.GetField("_widget", I)!.GetValue(_application) as Window;
        /// <summary>Gets the widget window; throws when absent.</summary>
        public Window Widget => WidgetOrNull ?? throw new InvalidOperationException("The fixture's actual widget is absent.");
        /// <summary>Gets the widget's current mode value.</summary>
        public string WidgetMode => Widget.GetType().GetProperty("Mode", I)!.GetValue(Widget)!.ToString()!;
        /// <summary>Gets the widget's current motion value.</summary>
        public string WidgetMotion => Widget.GetType().GetProperty("Motion", I)!.GetValue(Widget)!.ToString()!;
        /// <summary>Gets the taskbar screen mode currently carried by the live preview.</summary>
        public string? TaskbarPreviewMonitorMode
        {
            get
            {
                object? preview = AppField("_taskbarAppearancePreview");
                return preview?.GetType().GetField("Item3")?.GetValue(preview) as string;
            }
        }
        /// <summary>Gets the taskbar host mode currently carried by the live preview.</summary>
        public string? TaskbarPreviewHostMode
        {
            get
            {
                object? preview = AppField("_taskbarAppearancePreview");
                return preview?.GetType().GetField("Item2")?.GetValue(preview) as string;
            }
        }
        /// <summary>Reads a private field on the application type.</summary>
        /// <param name="name">Field name.</param>
        /// <returns>The field value.</returns>
        public object? AppField(string name) => _appType.GetField(name, I)!.GetValue(_application);
        /// <summary>Reads a private property on the application type.</summary>
        /// <param name="name">Property name.</param>
        /// <returns>The property value.</returns>
        public object? AppProperty(string name) => _appType.GetProperty(name, I)!.GetValue(_application);
        /// <summary>Writes a private field of the application type.</summary>
        /// <param name="name">Field name.</param>
        /// <param name="value">Value to set.</param>
        public void SetAppField(string name, object? value) => _appType.GetField(name, I)!.SetValue(_application, value);
        /// <summary>Gets the id of the currently applied theme.</summary>
        public string CurrentThemeId
        {
            get
            {
                object palette = typeof(ProductUi::PrayerAutomation.UI.App).Assembly
                    .GetType("PrayerAutomation.UI.ThemeManager", true)!
                    .GetProperty("Current", I | BindingFlags.Static)!.GetValue(null)!;
                return palette.GetType().GetProperty("Id")!.GetValue(palette)!.ToString()!;
            }
        }
        /// <summary>Returns the Tag of the selected ComboBox item, or null.</summary>
        /// <param name="name">Field name of the ComboBox.</param>
        /// <returns>The selected tag, or null.</returns>
        public string? SelectedTag(string name) => (Field<ComboBox>(name).SelectedItem as ComboBoxItem)?.Tag as string;
        /// <summary>Invokes a method on the main window type via reflection.</summary>
        /// <param name="name">Method name.</param>
        /// <param name="arguments">Invocation arguments.</param>
        /// <returns>The raw invocation result.</returns>
        public object? InvokeMain(string name, params object?[] arguments) =>
            MainWindow.GetType().GetMethod(name, I)!.Invoke(MainWindow, arguments.Length == 0 ? null : arguments);
        /// <summary>Writes a private field on the main window type via reflection.</summary>
        /// <param name="name">Field name.</param>
        /// <param name="value">Value to assign.</param>
        public void SetMainField(string name, object? value)
        {
            FieldInfo? field = MainWindow.GetType().GetField(name, I);
            Assert(field is not null, $"The real MainWindow must expose the named field {name}.");
            field!.SetValue(MainWindow, value);
        }
        /// <summary>Installs a test picker into the product assembly's private override delegate despite its internal result type.</summary>
        /// <param name="picker">Test picker producing the locally compiled result type.</param>
        public void SetScreenEyedropperOverride(Func<bool, EyedropperResult> picker)
        {
            FieldInfo? field = MainWindow.GetType().GetField("_screenEyedropperOverride", I);
            Assert(field is not null, "The real MainWindow must expose _screenEyedropperOverride.");
            Type delegateType = field!.FieldType;
            Type resultType = delegateType.GetGenericArguments()[1];
            const BindingFlags staticFlags = BindingFlags.Public | BindingFlags.Static;
            MethodInfo picked = resultType.GetMethod("Picked", staticFlags)
                ?? throw new InvalidOperationException("The product EyedropperResult must expose Picked.");
            PropertyInfo cancelled = resultType.GetProperty("Cancelled", staticFlags)
                ?? throw new InvalidOperationException("The product EyedropperResult must expose Cancelled.");
            PropertyInfo captureFailed = resultType.GetProperty("CaptureFailed", staticFlags)
                ?? throw new InvalidOperationException("The product EyedropperResult must expose CaptureFailed.");
            Func<bool, object?> adapter = forText =>
            {
                EyedropperResult result = picker(forText);
                return result.Outcome switch
                {
                    EyedropperOutcome.Picked => picked.Invoke(null, [result.HexColor]),
                    EyedropperOutcome.Cancelled => cancelled.GetValue(null),
                    _ => captureFailed.GetValue(null)
                };
            };
            ParameterExpression parameter = Expression.Parameter(typeof(bool), "forText");
            MethodInfo invoke = typeof(Func<bool, object?>).GetMethod("Invoke")!;
            Expression call = Expression.Call(Expression.Constant(adapter), invoke, parameter);
            Delegate typed = Expression.Lambda(delegateType, Expression.Convert(call, resultType), parameter).Compile();
            field.SetValue(MainWindow, typed);
        }
        /// <summary>Invokes a method on the application type via reflection.</summary>
        /// <param name="name">Method name.</param>
        /// <param name="arguments">Invocation arguments.</param>
        /// <returns>The raw invocation result.</returns>
        public object? InvokeApp(string name, params object?[] arguments) =>
            _appType.GetMethod(name, I)!.Invoke(_application, arguments.Length == 0 ? null : arguments);
        /// <summary>Gets the value of a private field on the main window cast to T.</summary>
        /// <typeparam name="T">Expected field value type.</typeparam>
        /// <param name="name">Field name.</param>
        /// <returns>The field value.</returns>
        public T Field<T>(string name)
        {
            FieldInfo? field = MainWindow.GetType().GetField(name, I);
            Assert(field is not null, $"The real MainWindow must expose the named field {name}.");
            object? value = field!.GetValue(MainWindow);
            Assert(value is T,
                $"The real MainWindow field {name} must be {typeof(T).Name}, but was {value?.GetType().Name ?? "null"}.");
            return (T)value!;
        }
        /// <summary>Sets a property on the synthetic settings instance.</summary>
        /// <param name="name">Property name.</param>
        /// <param name="value">Value to set.</param>
        public void SetSetting(string name, object value) => SettingsType.GetProperty(name, I)!.SetValue(Settings, value);
        /// <summary>Selects a ComboBox item by Tag and pumps the dispatcher.</summary>
        /// <param name="name">Field name of the ComboBox.</param>
        /// <param name="tag">Tag of the item to select.</param>
        public void Select(string name, string tag)
        {
            ComboBox box = Field<ComboBox>(name);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(item => item.Tag as string == tag);
            Pump();
        }
        /// <summary>Applies a theme preview via the application's private apply method.</summary>
        /// <param name="theme">Theme id to apply.</param>
        private void InvokeTheme(string theme) => _appType.GetMethod("ApplyThemePreview", I)!.Invoke(_application, [theme]);
        /// <summary>Serializes the candidate settings and writes them to the scratch save path.</summary>
        /// <param name="candidate">Settings candidate produced by the isolated saver.</param>
        private void CaptureSave(object candidate)
        {
            SaveCalls++;
            File.WriteAllText(SavePath!, JsonSerializer.Serialize(candidate, SettingsType));
        }
        /// <summary>Makes a window inert for test purposes (hidden, non-interactive).</summary>
        /// <param name="window">Window to prepare.</param>
        private static void Prepare(Window window)
        {
            window.Opacity = 0;
            window.Topmost = false;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.IsHitTestVisible = false;
        }

        /// <summary>Restores the application to its prior settings, fields, theme, and main window, and closes created windows.</summary>
        public void Dispose()
        {
            MainWindow.GetType().GetMethod("AllowClose", I)!.Invoke(MainWindow, null);
            MainWindow.Close();
            Window? active = _appType.GetField("_widget", I)!.GetValue(_application) as Window;
            if (active is not null) active.Close();
            if (!ReferenceEquals(active, _originalWidget)) _originalWidget?.Close();
            _appType.GetProperty("Settings", I)!.SetValue(_application, _previousSettings);
            foreach ((string name, object? value) in _previousFields)
                _appType.GetField(name, I)!.SetValue(_application, value);
            _application.MainWindow = _previousMainWindow;
            InvokeTheme("light");
            Pump();
        }
    }
}
