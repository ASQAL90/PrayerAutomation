// Smoke test verifying widget settings interactions against the real WPF UI: live appearance preview, cancel/close rollback, helper consistency, and isolated save behavior.
extern alias ProductUi;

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

/// <summary>Verifies widget settings interactions with synthetic settings and isolated persistence boundaries.</summary>
internal static class WidgetSettingsInteractionSmoke
{
    private const BindingFlags I = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Runs the interaction checks: appearance preview, cancel/close rollback, visibility rollback, helper consistency, and save baseline.</summary>
    /// <param name="application">Application hosting the settings window.</param>
    public static void Run(Application application)
    {
        using (var fixture = new Fixture(application))
        {
            VerifySettingsSectionLayout(fixture);
            VerifyAppearanceChangesOnActualWidget(fixture);
            VerifyDetailWidgetStaysFixedSize(fixture);
            VerifyClickThroughToggle(fixture);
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

        AssertControlInColumn(fixture, "ThemeBox", themeColumn);
        AssertControlInColumn(fixture, "WidgetEnabledCheckBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetModeBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetMotionBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetPositionBox", desktopColumn);
        AssertControlInColumn(fixture, "WidgetAlwaysOnTopCheckBox", optionsColumn);
        AssertControlInColumn(fixture, "WidgetClickThroughCheckBox", optionsColumn);
        AssertControlInColumn(fixture, "WidgetAutoHideCheckBox", optionsColumn);
        AssertControlInColumn(fixture, "TaskbarWidgetEnabledCheckBox", optionsColumn);
        Assert(!ContainsVisual(themeColumn, fixture.Field<FrameworkElement>("TaskbarWidgetEnabledCheckBox")),
            "The taskbar option must move out of the theme column.");
        Assert(!ContainsVisual(desktopColumn, fixture.Field<FrameworkElement>("TaskbarWidgetEnabledCheckBox")),
            "The taskbar option must belong to the widget-options column, not the desktop-widget column.");
        ComboBox taskbarMonitorBox = fixture.Field<ComboBox>("TaskbarWidgetMonitorBox");
        ComboBoxItem[] taskbarMonitorItems = taskbarMonitorBox.Items.OfType<ComboBoxItem>().ToArray();
        Assert(taskbarMonitorItems.Length == 2 &&
               taskbarMonitorItems[0].Content as string == "Layar utama" &&
               taskbarMonitorItems[0].Tag as string == "primary" &&
               taskbarMonitorItems[1].Content as string == "Semua layar" &&
               taskbarMonitorItems[1].Tag as string == "all",
            "The taskbar screen selector must offer Layar utama and Semua layar with their persisted identifiers.");
        Assert(taskbarMonitorBox.ToolTip as string == "Hanya layar yang memakai taskbar yang dapat menampilkan widget.",
            "The taskbar screen selector must explain that only screens with a taskbar can show the widget.");
        Assert(VisualDescendants(optionsColumn).OfType<TextBlock>().Any(text => text.Text == "Tampilkan di:") &&
               VisualDescendants(optionsColumn).OfType<TextBlock>().Any(text =>
                   text.Name == "TaskbarWidgetMonitorHelp" &&
                   text.Text == "Jadwal singkat muncul di taskbar, bar tempat ikon aplikasi berada. Klik untuk melihat jadwal lengkap."),
            "The taskbar screen selector must keep its label and approved explanation.");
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
        Assert(taskbarHostModeBox.IsEnabled == taskbarMonitorBox.IsEnabled,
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
        AssertControlFitsColumn(fixture, "WidgetEnabledCheckBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetModeBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetMotionBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetPositionBox", desktopColumn);
        AssertControlFitsColumn(fixture, "WidgetAlwaysOnTopCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "WidgetClickThroughCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "WidgetAutoHideCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetEnabledCheckBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetMonitorBox", optionsColumn);
        AssertControlFitsColumn(fixture, "TaskbarWidgetHostModeBox", optionsColumn);
        AssertControlFitsColumn(fixture, "ReminderEnabledCheckBox", reminderColumn);
        AssertControlFitsColumn(fixture, "ReminderMinutesBox", reminderColumn);
        AssertControlFitsColumn(fixture, "ReminderMessageBox", reminderColumn);

        Console.WriteLine("SETTINGS_SECTION_LAYOUT PASS: three balanced columns, reminder callout, ownership, and clipping checks.");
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
        Assert(!widget.Topmost,
            "Medium Detail must stay in the normal z-order even while a settings preview is active.");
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
        Assert(!fixture.Field<CheckBox>("WidgetAlwaysOnTopCheckBox").IsEnabled,
            "The always-on-top option must be disabled for Medium Detail.");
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
        fixture.Field<CheckBox>("WidgetClickThroughCheckBox").IsChecked = true;
        Pump();
        Assert(HasTransparentStyle(handle),
            "Enabling click-through must add WS_EX_TRANSPARENT to the real widget window.");
        // Fixture.Prepare() makes the widget inert (Opacity=0, IsHitTestVisible=false), so
        // compare against the value captured before the toggle instead of assuming 1.
        Assert(Math.Abs(widget.Opacity - opacityBefore) < 1e-9,
            $"Click-through must not fade the widget; opacity and the solid panel stay unchanged: before={opacityBefore} after={widget.Opacity}.");
        Assert(fixture.Field<CheckBox>("WidgetAutoHideCheckBox").IsEnabled,
            "The hover auto-hide option must be available for Essential mode.");
        fixture.Field<CheckBox>("WidgetClickThroughCheckBox").IsChecked = false;
        Pump();
        Assert(!HasTransparentStyle(handle),
            "Disabling click-through must remove WS_EX_TRANSPARENT from the real widget window.");
        Console.WriteLine("WIDGET_CLICK_THROUGH PASS: WS_EX_TRANSPARENT applied and removed, opacity unchanged.");
    }

    /// <summary>Checks whether the window has the WS_EX_TRANSPARENT extended style.</summary>
    /// <param name="handle">Window handle.</param>
    /// <returns>True when clicks pass through the window.</returns>
    private static bool HasTransparentStyle(IntPtr handle) =>
        (GetWindowLongPtr(handle, GwlExStyle).ToInt64() & WsExTransparent) != 0;

    /// <summary>Reads a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
    /// <param name="handle">Window handle.</param>
    /// <param name="index">GWL_* index.</param>
    /// <returns>The attribute value.</returns>
    private static IntPtr GetWindowLongPtr(IntPtr handle, int index) => IntPtr.Size == 8
        ? GetWindowLongPtrW(handle, index) : new IntPtr(GetWindowLongW(handle, index));

    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020;

    /// <summary>Reads a 64-bit window-long attribute.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr handle, int index);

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
                               BrushColor(button.Background) == BrushColor(reference.Background) &&
                               BrushColor(button.Foreground) == BrushColor(reference.Foreground) &&
                               BrushColor(button.BorderBrush) == BrushColor(reference.BorderBrush),
                            $"Date/prayer correction helper chrome differs ({theme}, enabled={enabled}).");
                        checks++;
                    }
                }
            }
        }
        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Console.WriteLine($"HELPER_CONSISTENCY PASS: themes={themes.Length} geometry/style/font/color checks={checks} normal+disabled.");
        /// <summary>Returns the solid color of a solid-color brush.</summary>
        /// <param name="brush">Brush to read.</param>
        /// <returns>The brush color.</returns>
        static Color BrushColor(Brush brush) => ((SolidColorBrush)brush).Color;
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
        fixture.Select("TaskbarWidgetMonitorBox", "all");
        Pump();

        Assert(fixture.TaskbarPreviewMonitorMode == "all",
            "Selecting Semua layar must forward the taskbar screen mode to the live preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Changing the taskbar screen mode must not mutate saved settings before Save.");

        fixture.InvokeMain("CancelSettings_Click", fixture.MainWindow, new RoutedEventArgs());
        Pump();
        Assert(fixture.SelectedTag("TaskbarWidgetMonitorBox") == "primary" && fixture.TaskbarPreviewMonitorMode is null,
            "Cancel must restore the saved taskbar screen mode and clear its preview.");
        Assert(JsonSerializer.Serialize(fixture.Settings, fixture.SettingsType) == settingsBefore,
            "Cancel must not persist the taskbar screen mode.");

        fixture.Select("TaskbarWidgetMonitorBox", "all");
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal),
            "The real Save button must persist the taskbar screen mode.");
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(fixture.SavePath!)))
            Assert(saved.RootElement.GetProperty("taskbar_widget_monitor_mode").GetString() == "all",
                "Save must persist Semua layar through the isolated persistence boundary.");
        Assert(fixture.SelectedTag("TaskbarWidgetMonitorBox") == "all" &&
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
        fixture.Field<Button>("SaveSettingsButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert(fixture.Field<TextBlock>("SettingsStatusLabel").Text.StartsWith("Pengaturan tersimpan.", StringComparison.Ordinal),
            "The real Save button must validate and complete the Save handler using isolated boundaries.");
        Assert(fixture.Field<TabControl>("MainTabs").SelectedIndex == 3,
            "Save must keep the active Settings tab instead of returning to the first tab.");
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(fixture.SavePath!)))
            Assert(saved.RootElement.GetProperty("widget_mode").GetString() == "detail" &&
                   saved.RootElement.GetProperty("theme").GetString() == "dark",
                "Save must persist the selected appearance through the isolated persistence boundary.");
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
