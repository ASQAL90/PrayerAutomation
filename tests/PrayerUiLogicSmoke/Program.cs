using PrayerAutomation.UI;
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

Assert(DeviceLocationLogic.SourceLabel(DeviceLocationSource.Satellite).Contains("GPS", StringComparison.OrdinalIgnoreCase),
    "Satellite-backed device location must be labeled as GPS/GNSS.");
Assert(DeviceLocationLogic.SourceLabel(DeviceLocationSource.WiFi).Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase),
    "Wi-Fi-backed position must not be mislabeled as GPS.");
Assert(DeviceLocationLogic.SourceLabel(DeviceLocationSource.IPAddress).Contains("perkiraan", StringComparison.OrdinalIgnoreCase),
    "IP-based device location must be explicitly described as an estimate.");
Assert(!DeviceLocationLogic.HasValidCoordinates(91.0, 0.0) &&
       !DeviceLocationLogic.HasValidCoordinates(0.0, 181.0) &&
       DeviceLocationLogic.HasValidCoordinates(-6.2, 106.8),
    "Device coordinates must be range-checked before entering settings.");
Assert(DeviceLocationLogic.HasValidAccuracy(25.0) &&
       !DeviceLocationLogic.HasValidAccuracy(double.NaN) &&
       !DeviceLocationLogic.HasValidAccuracy(double.PositiveInfinity) &&
       !DeviceLocationLogic.HasValidAccuracy(-1.0) &&
       DeviceLocationLogic.AccuracyLabel(35.0).Contains("35 m", StringComparison.Ordinal) &&
       DeviceLocationLogic.AccuracyLabel(null).Contains("tidak dilaporkan", StringComparison.OrdinalIgnoreCase),
    "Reported accuracy must be validated and labeled honestly when unavailable.");
MethodInfo localLocationNameMethod = RequireMethod(
    typeof(DeviceLocationLogic), "FormatLocalLocationName", BindingFlags.Public | BindingFlags.Static);
string localGpsLocationName = (string)localLocationNameMethod.Invoke(null,
    [DeviceLocationSource.Satellite, -6.4336368, 107.1934549])!;
Assert(localGpsLocationName.Contains("GPS/GNSS", StringComparison.Ordinal) &&
       localGpsLocationName.Contains("-6.4336", StringComparison.Ordinal) &&
       localGpsLocationName.Contains("107.1935", StringComparison.Ordinal) &&
       !localGpsLocationName.Contains("Bojongmangu", StringComparison.OrdinalIgnoreCase) &&
       !localGpsLocationName.Contains("Bekasi", StringComparison.OrdinalIgnoreCase),
    "GPS location names must be generated locally from the reported source and coordinates, without inventing a city.");

/// <summary>Throws <see cref="InvalidOperationException"/> when the condition does not hold.</summary>
/// <param name="condition">Condition that must be true.</param>
/// <param name="message">Failure message used when the condition is false.</param>
static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

/// <summary>Deserializes and re-normalizes settings JSON, returning the normalized document.</summary>
/// <param name="json">Raw settings JSON.</param>
/// <returns>The normalized settings document.</returns>
static JsonDocument NormalizeSettings(string json)
{
    AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    settings.Normalize();
    return JsonDocument.Parse(JsonSerializer.Serialize(settings));
}

/// <summary>Checks whether a JSON property exists as a string with the expected value.</summary>
/// <param name="root">Root element to inspect.</param>
/// <param name="propertyName">Property name.</param>
/// <param name="expected">Expected string value (ordinal comparison).</param>
/// <returns>True when the property is a matching string.</returns>
static bool IsJsonString(JsonElement root, string propertyName, string expected) =>
    root.TryGetProperty(propertyName, out JsonElement value) &&
    value.ValueKind == JsonValueKind.String &&
    string.Equals(value.GetString(), expected, StringComparison.Ordinal);

/// <summary>Finds the implicit (keyless) style targeting the given XAML type.</summary>
/// <param name="document">XAML document to search.</param>
/// <param name="presentation">WPF presentation namespace.</param>
/// <param name="xaml">XAML namespace.</param>
/// <param name="typeName">Target type name (e.g. ComboBoxItem).</param>
/// <returns>The implicit style element, or null when absent.</returns>
static XElement? FindImplicitStyle(XDocument document, XNamespace presentation, XNamespace xaml, string typeName) =>
    document.Descendants(presentation + "Style").SingleOrDefault(style =>
        (string?)style.Attribute("TargetType") == $"{{x:Type {typeName}}}" &&
        style.Attribute(xaml + "Key") is null);

/// <summary>Checks whether a style trigger sets a property to a value.</summary>
/// <param name="style">Style element to inspect (may be null).</param>
/// <param name="presentation">WPF presentation namespace.</param>
/// <param name="triggerProperty">Trigger property name (e.g. IsHighlighted).</param>
/// <param name="setterProperty">Setter property name.</param>
/// <param name="setterValue">Setter value.</param>
/// <returns>True when a matching trigger/setter pair exists.</returns>
static bool HasTriggerSetter(XElement? style, XNamespace presentation, string triggerProperty, string setterProperty, string setterValue) =>
    style?.Descendants(presentation + "Trigger").Any(trigger =>
        (string?)trigger.Attribute("Property") == triggerProperty &&
        trigger.Elements(presentation + "Setter").Any(setter =>
            (string?)setter.Attribute("Property") == setterProperty &&
            (string?)setter.Attribute("Value") == setterValue)) == true;

/// <summary>Reflects a required property or throws when it is missing.</summary>
/// <param name="type">Type to inspect.</param>
/// <param name="name">Property name.</param>
/// <param name="flags">Binding flags for the lookup.</param>
/// <returns>The property info.</returns>
static PropertyInfo RequireProperty(Type type, string name, BindingFlags flags)
{
    PropertyInfo? property = type.GetProperty(name, flags);
    Assert(property is not null, $"Required test property '{type.Name}.{name}' is missing.");
    return property!;
}

/// <summary>Reflects a required method or throws when it is missing.</summary>
/// <param name="type">Type to inspect.</param>
/// <param name="name">Method name.</param>
/// <param name="flags">Binding flags for the lookup.</param>
/// <returns>The method info.</returns>
static MethodInfo RequireMethod(Type type, string name, BindingFlags flags)
{
    MethodInfo? method = type.GetMethod(name, flags);
    Assert(method is not null, $"Required test method '{type.Name}.{name}' is missing.");
    return method!;
}

/// <summary>Computes the WCAG contrast ratio between two hex colors.</summary>
/// <param name="foreground">Foreground hex color.</param>
/// <param name="background">Background hex color.</param>
/// <returns>Contrast ratio (>= 1).</returns>
static double ContrastRatio(string foreground, string background)
{
    /// <summary>Computes relative luminance of a hex color.</summary>
    /// <param name="hex">Hex color string.</param>
    /// <returns>Relative luminance.</returns>
    static double Luminance(string hex)
    {
        /// <summary>Linearizes one hex channel at the given pair offset.</summary>
        /// <param name="index">Start index of the channel pair in the hex string.</param>
        /// <returns>Linearized channel value.</returns>
        double Channel(int index)
        {
            double value = Convert.ToInt32(hex.Substring(index, 2), 16) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    double first = Luminance(foreground);
    double second = Luminance(background);
    return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
}

using (JsonDocument defaults = NormalizeSettings("{}"))
{
    Assert(IsJsonString(defaults.RootElement, "widget_mode", "essential") &&
           IsJsonString(defaults.RootElement, "widget_motion", "static") &&
           IsJsonString(defaults.RootElement, "widget_position", "tc") &&
           IsJsonString(defaults.RootElement, "taskbar_widget_monitor_mode", "primary") &&
           IsJsonString(defaults.RootElement, "theme", "light") &&
           defaults.RootElement.TryGetProperty("auto_lock_enabled", out JsonElement autoLockEnabled) &&
           autoLockEnabled.ValueKind == JsonValueKind.False &&
           defaults.RootElement.TryGetProperty("widget_always_on_top", out JsonElement widgetAlwaysOnTop) &&
           widgetAlwaysOnTop.ValueKind == JsonValueKind.True &&
           defaults.RootElement.TryGetProperty("widget_click_through", out JsonElement widgetClickThrough) &&
           widgetClickThrough.ValueKind == JsonValueKind.False &&
           defaults.RootElement.TryGetProperty("widget_auto_hide_on_hover", out JsonElement widgetAutoHideOnHover) &&
           widgetAutoHideOnHover.ValueKind == JsonValueKind.False &&
           defaults.RootElement.TryGetProperty("lock_enabled", out JsonElement lockEnabled) &&
           lockEnabled.ValueKind == JsonValueKind.False &&
           defaults.RootElement.TryGetProperty("lock_screen_opt_in", out JsonElement lockScreenOptIn) &&
           lockScreenOptIn.ValueKind == JsonValueKind.False &&
           defaults.RootElement.TryGetProperty("start_hidden", out JsonElement startHidden) &&
           startHidden.ValueKind == JsonValueKind.False &&
           IsJsonString(defaults.RootElement, "online_geocoding_endpoint", AppSettings.DefaultOnlineGeocodingEndpoint) &&
           !defaults.RootElement.TryGetProperty("online_geocoding_consent", out _),
        "New installs must default to the readable one-line widget, static text, top-center position, always-on-top enabled, click-through and hover auto-hide disabled, Light theme, lock screen and auto-lock disabled, startup visible, and explicit non-persisted geocoding consent.");
}

using (JsonDocument legacyMinimal = NormalizeSettings("{\"widget_mode\":\"minimal\"}"))
{
    Assert(IsJsonString(legacyMinimal.RootElement, "widget_mode", "essential") &&
           IsJsonString(legacyMinimal.RootElement, "widget_motion", "marquee"),
        "The legacy minimal marquee setting must migrate to the five-prayer essential mode without losing its motion preference.");
}

using (JsonDocument legacyNormal = NormalizeSettings("{\"widget_mode\":\"normal\"}"))
{
    Assert(IsJsonString(legacyNormal.RootElement, "widget_mode", "detail"),
        "The legacy normal schedule setting must migrate to the medium-detail mode.");
}

using (JsonDocument invalidSettings = NormalizeSettings("{\"widget_mode\":\"unknown\",\"widget_position\":\"invalid\",\"taskbar_widget_monitor_mode\":\"unsupported\",\"theme\":\"unknown\"}"))
{
    Assert(IsJsonString(invalidSettings.RootElement, "widget_mode", "essential") &&
           IsJsonString(invalidSettings.RootElement, "widget_position", "tc") &&
           IsJsonString(invalidSettings.RootElement, "taskbar_widget_monitor_mode", "primary") &&
           IsJsonString(invalidSettings.RootElement, "theme", "light"),
        "Invalid widget positions, taskbar screen modes, and themes must normalize to safe defaults.");
}

using (JsonDocument persistedSettings = NormalizeSettings(
           "{\"widget_mode\":\"detail\",\"widget_motion\":\"marquee\",\"widget_position\":\"br\",\"taskbar_widget_monitor_mode\":\"all\",\"theme\":\"nord\",\"unrelated_existing_setting\":\"preserve-me\"}"))
{
    Assert(IsJsonString(persistedSettings.RootElement, "widget_mode", "detail") &&
           IsJsonString(persistedSettings.RootElement, "widget_motion", "marquee") &&
           IsJsonString(persistedSettings.RootElement, "widget_position", "br") &&
           IsJsonString(persistedSettings.RootElement, "taskbar_widget_monitor_mode", "all") &&
           IsJsonString(persistedSettings.RootElement, "theme", "nord") &&
           IsJsonString(persistedSettings.RootElement, "unrelated_existing_setting", "preserve-me"),
        "Widget, taskbar screen, position, motion, and theme choices must persist without dropping unrelated legacy config.");
}

Type? themeCatalogType = typeof(AppSettings).Assembly.GetType("PrayerAutomation.UI.ThemeCatalog");
Assert(themeCatalogType is not null, "A shared theme catalog must drive both configuration and WPF presentation.");
BindingFlags publicStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
BindingFlags publicInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
PropertyInfo paletteListProperty = RequireProperty(themeCatalogType!, "All", publicStatic);
var themePalettes = ((IEnumerable)paletteListProperty.GetValue(null)!).Cast<object>().ToArray();
string[] expectedThemeIds = ["light", "dark", "classic", "xp", "macos", "adwaita", "nord", "dracula"];
string[] actualThemeIds = themePalettes.Select(palette =>
    (string?)RequireProperty(palette.GetType(), "Id", publicInstance).GetValue(palette) ?? "").ToArray();
Assert(actualThemeIds.SequenceEqual(expectedThemeIds), "The theme catalog must contain all eight requested presets in stable order.");
MethodInfo normalizeThemeMethod = RequireMethod(themeCatalogType!, "NormalizeId", publicStatic);
Assert(string.Equals(normalizeThemeMethod.Invoke(null, ["unsupported"]) as string, "light", StringComparison.Ordinal),
    "Unknown theme identifiers must fail back to Light.");
foreach (object palette in themePalettes)
{
    string themeId = (string)RequireProperty(palette.GetType(), "Id", publicInstance).GetValue(palette)!;
    /// <summary>Gets one palette color property by name from the current palette.</summary>
    /// <param name="name">Palette property name.</param>
    /// <returns>The color value.</returns>
    string PaletteColor(string name) => (string)RequireProperty(palette.GetType(), name, publicInstance).GetValue(palette)!;
    Assert(ContrastRatio(PaletteColor("PrimaryText"), PaletteColor("Canvas")) >= 4.5 &&
           ContrastRatio(PaletteColor("PrimaryText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("PrimaryText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("MutedText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("MutedText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("MutedText"), PaletteColor("Canvas")) >= 4.5 &&
           ContrastRatio(PaletteColor("AccentText"), PaletteColor("Accent")) >= 4.5 &&
           ContrastRatio(PaletteColor("ErrorText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("ErrorText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("SuccessText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("SuccessText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("WarningText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("WarningText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("NoteText"), PaletteColor("Surface")) >= 4.5 &&
           ContrastRatio(PaletteColor("NoteText"), PaletteColor("SurfaceAlt")) >= 4.5 &&
           ContrastRatio(PaletteColor("WidgetText"), PaletteColor("WidgetBackground")) >= 4.5 &&
           ContrastRatio(PaletteColor("WidgetMuted"), PaletteColor("WidgetBackground")) >= 4.5 &&
           ContrastRatio(PaletteColor("WidgetAccent"), PaletteColor("WidgetBackground")) >= 4.5,
        $"Theme '{themeId}' must keep readable text and widget accents at WCAG AA contrast.");
}

DateTime themeToday = new(2026, 10, 19);
CalendarMarker themeSelection = PrayerUiLogic.CalendarMarkerFor(themeToday.AddDays(1), themeToday, isSelected: true, isHoliday: false);
CalendarMarker themeHoliday = PrayerUiLogic.CalendarMarkerFor(themeToday.AddDays(2), themeToday, isSelected: false, isHoliday: true);
CalendarMarker themeWeekend = PrayerUiLogic.CalendarMarkerFor(themeToday.AddDays(5), themeToday, isSelected: false, isHoliday: false);
string[] themePrayerKeys = ["Fajr", "Sunrise", "Dhuha", "Dhuhr", "Asr", "Maghrib", "Isha"];
foreach (ThemePalette palette in ThemeCatalog.All)
{
    CalendarThemeColors selectedColors = ThemeCatalog.CalendarColorsFor(palette, themeSelection);
    CalendarThemeColors holidayColors = ThemeCatalog.CalendarColorsFor(palette, themeHoliday);
    CalendarThemeColors weekendColors = ThemeCatalog.CalendarColorsFor(palette, themeWeekend);
    Assert(selectedColors.Background == palette.Accent && selectedColors.Foreground == palette.AccentText && selectedColors.Border == palette.Accent,
        $"Selected calendar dates must use the active '{palette.Id}' theme accent.");
    Assert(holidayColors.Background == palette.SurfaceAlt && holidayColors.Foreground == palette.ErrorText &&
           holidayColors.Border == palette.ErrorText && holidayColors.Marker == palette.ErrorText,
        $"Holiday calendar markers must use the active '{palette.Id}' theme error palette.");
    Assert(themeWeekend.IsWeekend && weekendColors.Background != palette.Surface &&
           weekendColors.Border != palette.Border && weekendColors.Foreground == palette.PrimaryText &&
           ContrastRatio(weekendColors.Foreground, weekendColors.Background) >= 4.5,
        $"Weekend calendar cells must use a theme-derived shade with readable text in '{palette.Id}'.");
    for (int index = 0; index < themePrayerKeys.Length; index++)
    {
        Assert(ThemeCatalog.PrayerColor(palette, themePrayerKeys[index]) == palette.PrayerColors[index],
            $"Prayer '{themePrayerKeys[index]}' must map to the active '{palette.Id}' color slot.");
        Assert(ContrastRatio(palette.PrayerColors[index], palette.SurfaceAlt) >= 4.5,
            $"Prayer '{themePrayerKeys[index]}' must remain readable on the actual '{palette.Id}' schedule-card surface.");
    }
}

XDocument xaml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml"));
XDocument appXaml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "App.xaml"));
XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
XNamespace xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
string? rootBackground = (string?)xaml.Root?.Attribute("Background");
string? rootForeground = (string?)xaml.Root?.Attribute("Foreground");
string? frameBackground = (string?)xaml.Root?.Elements(presentation + "Grid").FirstOrDefault()?.Attribute("Background");
string? allowsTransparency = (string?)xaml.Root?.Attribute("AllowsTransparency");
Assert(rootBackground == "Transparent" && allowsTransparency == "True" &&
       frameBackground == "{DynamicResource AppBackgroundBrush}" && rootForeground == "{DynamicResource PrimaryTextBrush}",
    "The main window must bind to the active theme instead of a hard-coded color palette and keep transparent corners.");
var overviewGrid = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "ScheduleOverviewGrid");
Assert(overviewGrid is not null, "Overview schedule must use an explicit Grid with one vertical column.");
Assert(overviewGrid!.Element(presentation + "Grid.ColumnDefinitions")?.Elements(presentation + "ColumnDefinition").Count() == 1,
    "The overview schedule must render in a single vertical column.");
var overviewTab = xaml.Descendants(presentation + "TabItem")
    .SingleOrDefault(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "OverviewTab");
Assert(overviewTab?.Descendants(presentation + "ScrollViewer").Any(element =>
           (string?)element.Attribute("VerticalScrollBarVisibility") == "Auto" &&
           (string?)element.Attribute("HorizontalScrollBarVisibility") == "Disabled") == true,
    "The complete overview must scroll vertically instead of clipping at short window heights.");
Assert(!overviewTab!.Descendants(presentation + "Grid").Any(element =>
           (element.Element(presentation + "Grid.ColumnDefinitions")?.Elements(presentation + "ColumnDefinition").Count() ?? 0) > 1),
    "All overview sections must remain in one vertical column.");

var settingsTab = xaml.Descendants(presentation + "TabItem")
    .SingleOrDefault(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "SettingsTab");
var settingsScroll = settingsTab?.Descendants(presentation + "ScrollViewer")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "SettingsScrollViewer" ||
                                (string?)element.Attribute(xamlNamespace + "Name") == "SettingsScrollViewer");
var settingsStack = settingsScroll?.Element(presentation + "StackPanel");
string[] settingsSections = settingsStack?.Elements().Select(element =>
        (string?)element.Attribute("Name") ?? (string?)element.Attribute("Header") ?? "")
    .ToArray() ?? [];
Assert(settingsSections.SequenceEqual(new[]
       {
           "Estimasi waktu sholat hari ini", "Lokasi dan standar perhitungan", "CorrectionsRow",
            "Tema dan widget", "Pengingat waktu sholat", "Pengingat tambahan",
       "Pengaturan tambahan", "Penyimpanan & diagnostik"
       }),
    "Settings sections must be grouped in the requested order.");
var taskbarMonitorCheckBox = xaml.Descendants(presentation + "CheckBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "TaskbarWidgetAllScreensCheckBox");
Assert(taskbarMonitorCheckBox is not null &&
       (string?)taskbarMonitorCheckBox.Attribute("AutomationProperties.AutomationId") == "TaskbarWidgetAllScreensCheckBox" &&
       (string?)taskbarMonitorCheckBox.Attribute("Checked") == "TaskbarPreviewOptions_Changed" &&
       (string?)taskbarMonitorCheckBox.Attribute("Unchecked") == "TaskbarPreviewOptions_Changed" &&
       (string?)taskbarMonitorCheckBox.Attribute("ToolTip") ==
           "Widget taskbar muncul di semua layar yang memakai taskbar. Tanpa opsi ini, widget hanya tampil di layar utama." &&
       taskbarMonitorCheckBox.Descendants(presentation + "TextBlock")
           .Any(label => (string?)label.Attribute("Text") == "Tampilkan di semua layar"),
    "Settings must expose the taskbar screen selector as a checkbox matching the desktop widget.");
Assert(!xaml.Descendants(presentation + "ComboBox").Any(element =>
           (string?)element.Attribute("Name") == "TaskbarWidgetMonitorBox") &&
       !xaml.Descendants(presentation + "TextBlock").Any(element => (string?)element.Attribute("Text") == "Tampilkan di:"),
    "The old Tampilkan di taskbar combo box must be removed.");
var taskbarMonitorHelp = xaml.Descendants(presentation + "TextBlock")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "TaskbarWidgetMonitorHelp");
Assert((string?)taskbarMonitorHelp?.Attribute("Text") ==
       "Jadwal singkat muncul di taskbar, bar tempat ikon aplikasi berada. Klik untuk melihat jadwal lengkap.",
    "The taskbar screen selector must keep the approved explanation.");
var taskbarHostModeBox = xaml.Descendants(presentation + "ComboBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "TaskbarWidgetHostModeBox");
Assert(taskbarHostModeBox is not null,
    "Settings must expose a taskbar panel mode selector.");
var taskbarHostModeItems = taskbarHostModeBox?.Elements(presentation + "ComboBoxItem")
    .Select(element => (element.Attribute("Content")?.Value ?? string.Empty,
        element.Attribute("Tag")?.Value ?? string.Empty))
    .ToArray() ?? [];
Assert(taskbarHostModeItems.SequenceEqual(new[]
       {
           ("Otomatis", "auto"), ("Di dalam taskbar", "embedded"), ("Hamparan sementara", "overlay")
       }),
    "The taskbar panel mode selector must offer Otomatis, Di dalam taskbar, and Hamparan sementara with canonical tags.");
var taskbarOptionsColumn = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => (string?)element.Attribute(xamlNamespace + "Name") == "WidgetOptionsColumn");
var taskbarOptionsStack = taskbarOptionsColumn?.Element(presentation + "StackPanel");
var taskbarOptionChildren = taskbarOptionsStack?.Elements().ToArray() ?? [];
int taskbarCheckboxIndex = Array.FindIndex(taskbarOptionChildren, element =>
    (string?)element.Attribute(xamlNamespace + "Name") == "TaskbarWidgetEnabledCheckBox" ||
    (string?)element.Attribute("Name") == "TaskbarWidgetEnabledCheckBox");
int taskbarMonitorIndex = Array.FindIndex(taskbarOptionChildren, element =>
    (string?)element.Attribute(xamlNamespace + "Name") == "TaskbarWidgetAllScreensCheckBox" ||
    (string?)element.Attribute("Name") == "TaskbarWidgetAllScreensCheckBox");
int taskbarHostModeIndex = Array.FindIndex(taskbarOptionChildren, element =>
    element.Descendants(presentation + "ComboBox")
        .Any(descendant => (string?)descendant.Attribute("Name") == "TaskbarWidgetHostModeBox"));
int taskbarHelpIndex = Array.FindIndex(taskbarOptionChildren, element =>
    element.Name == presentation + "TextBlock" &&
    ((string?)element.Attribute("Name") == "TaskbarWidgetMonitorHelp" ||
     (string?)element.Attribute(xamlNamespace + "Name") == "TaskbarWidgetMonitorHelp"));
int taskbarStatusIndex = Array.FindIndex(taskbarOptionChildren, element =>
    element.Name == presentation + "TextBlock" &&
    ((string?)element.Attribute("Name") == "TaskbarWidgetStatus" ||
     (string?)element.Attribute(xamlNamespace + "Name") == "TaskbarWidgetStatus"));
Assert(taskbarCheckboxIndex >= 0 && taskbarMonitorIndex > taskbarCheckboxIndex,
    "The taskbar all-screens checkbox must appear below Tampilkan jadwal di taskbar.");
Assert(taskbarHostModeIndex > taskbarMonitorIndex,
    "The taskbar panel mode selector must appear below the Tampilkan di semua layar checkbox.");
Assert(taskbarHelpIndex > taskbarHostModeIndex && taskbarStatusIndex > taskbarHelpIndex &&
       taskbarOptionsColumn?.Descendants(presentation + "TextBlock")
           .Any(element => (string?)element.Attribute("Name") == "TaskbarWidgetStatus") == true &&
       !xaml.Descendants(presentation + "Grid").Any(element =>
           (string?)element.Attribute(xamlNamespace + "Name") == "ThemeWidgetFooter"),
    "The taskbar explanation and status must appear below the taskbar widget controls, not in a cross-column footer.");
var additionalSettingsGroup = xaml.Descendants(presentation + "GroupBox")
    .SingleOrDefault(element => (string?)element.Attribute("Header") == "Pengaturan tambahan");
string[] additionalTexts = additionalSettingsGroup?.Descendants(presentation + "TextBlock")
    .Select(element => (string?)element.Attribute("Text") ?? "")
    .Where(text => text.Length > 0)
    .ToArray() ?? [];
Assert(additionalSettingsGroup is not null &&
       additionalTexts.Contains("Buka aplikasi otomatis saat Anda masuk ke Windows.") &&
       additionalTexts.Contains("Periksa versi baru di GitHub saat aplikasi dibuka.") &&
       additionalTexts.Contains("Durasi dibatasi oleh waktu sholat berikutnya.") &&
       additionalTexts.Contains("Perbaiki Picture, Slideshow, atau Spotlight yang tidak berganti.") &&
       !additionalTexts.Any(text => text.Contains("Dicentang pada pemasangan baru", StringComparison.Ordinal) ||
                                    text.Length > 180),
    "Additional settings descriptions must stay short and direct.");
var globalButtonStyle = xaml.Descendants(presentation + "Style")
    .SingleOrDefault(element => (string?)element.Attribute("TargetType") == "Button" &&
                                element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key") is null);
Assert(globalButtonStyle?.Elements(presentation + "Setter").Any(element =>
           (string?)element.Attribute("Property") == "Margin" && (string?)element.Attribute("Value") == "4") == true,
    "Standard buttons must retain a visible, consistent margin.");

var estimateSection = xaml.Descendants(presentation + "GroupBox")
    .SingleOrDefault(element => (string?)element.Attribute("Header") == "Estimasi waktu sholat hari ini");
var locationSection = xaml.Descendants(presentation + "GroupBox")
    .SingleOrDefault(element => (string?)element.Attribute("Header") == "Lokasi dan standar perhitungan");
Assert(estimateSection is not null && locationSection is not null &&
       estimateSection.ElementsBeforeSelf().Contains(locationSection) == false &&
       locationSection.Element(presentation + "Grid")?.Element(presentation + "Grid.ColumnDefinitions")?
           .Elements(presentation + "ColumnDefinition").Count() == 2,
    "Today's estimate and location/calculation controls must stay in separate, ordered sections.");
var correctionRow = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "CorrectionsRow");
Assert(correctionRow?.Element(presentation + "Grid.ColumnDefinitions")?.Elements(presentation + "ColumnDefinition").Count() == 2,
    "Prayer-time and calendar corrections must be side-by-side.");
foreach (string prayerKey in new[] { "Fajr", "Sunrise", "Dhuha", "Dhuhr", "Asr", "Maghrib", "Isha" })
{
    string correctionName = $"Correction{prayerKey}Box";
    string decreaseName = $"Correction{prayerKey}DecreaseButton";
    string increaseName = $"Correction{prayerKey}IncreaseButton";
    Assert(xaml.Descendants(presentation + "TextBox").Any(element =>
               (string?)element.Attribute("Name") == correctionName &&
               (string?)element.Attribute("AutomationProperties.AutomationId") == correctionName) &&
           xaml.Descendants(presentation + "Button").Any(element =>
               (string?)element.Attribute("Name") == decreaseName &&
               (string?)element.Attribute("AutomationProperties.AutomationId") == decreaseName) &&
           xaml.Descendants(presentation + "Button").Any(element =>
               (string?)element.Attribute("Name") == increaseName &&
               (string?)element.Attribute("AutomationProperties.AutomationId") == increaseName),
        $"Prayer correction '{prayerKey}' must expose stable input, decrement, and increment UI Automation controls.");
}
foreach ((string editorName, string decreaseName, string increaseName, string decreaseLabel, string increaseLabel) in new[]
         {
             ("HijriDateCorrectionBox", "HijriDateCorrectionDecreaseButton", "HijriDateCorrectionIncreaseButton", "Kurangi geser tanggal Hijriyah", "Tambah geser tanggal Hijriyah")
         })
{
    var editor = xaml.Descendants(presentation + "TextBox").SingleOrDefault(element =>
        (string?)element.Attribute("Name") == editorName &&
        (string?)element.Attribute("AutomationProperties.AutomationId") == editorName);
    var decrease = xaml.Descendants(presentation + "Button").SingleOrDefault(element =>
        (string?)element.Attribute("Name") == decreaseName &&
        (string?)element.Attribute("AutomationProperties.AutomationId") == decreaseName &&
        (string?)element.Attribute("AutomationProperties.Name") == decreaseLabel &&
        (string?)element.Attribute("Content") == "−");
    var increase = xaml.Descendants(presentation + "Button").SingleOrDefault(element =>
        (string?)element.Attribute("Name") == increaseName &&
        (string?)element.Attribute("AutomationProperties.AutomationId") == increaseName &&
        (string?)element.Attribute("AutomationProperties.Name") == increaseLabel &&
        (string?)element.Attribute("Content") == "+");
    Assert(editor is not null && decrease is not null && increase is not null,
        $"Calendar correction '{editorName}' must expose accessible decrement and increment helper buttons.");
}

var settingsPreview = xaml.Descendants().SingleOrDefault(element => (string?)element.Attribute("Name") == "SettingsSchedulePreviewGrid");
Assert(settingsPreview is not null, "Settings must show a live prayer-time estimate for the current form values.");
var detectButton = xaml.Descendants(presentation + "Button")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "DetectNetworkLocationButton");
Assert(detectButton is not null && (string?)detectButton.Attribute("Click") == "DetectNetworkLocation_Click",
    "Network location detection must remain an enabled, explicitly user-triggered action.");
var gpsButton = xaml.Descendants(presentation + "Button")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "DetectGpsLocationButton");
Assert(gpsButton is not null && (string?)gpsButton.Attribute("Click") == "DetectGpsLocation_Click",
    "GPS/device-location detection must be available from Settings.");
var locationNameBox = xaml.Descendants(presentation + "TextBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "LocationNameBox");
var mapButton = xaml.Descendants(presentation + "Button")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "OpenLocationMapButton");
Assert(locationNameBox is not null && mapButton is not null &&
       (string?)mapButton.Attribute("AutomationProperties.AutomationId") == "OpenLocationMapButton" &&
       (string?)mapButton.Attribute("AutomationProperties.Name") == "Buka peta lokasi" &&
       (string?)mapButton.Attribute("Click") == "OpenLocationMap_Click" &&
       mapButton.Parent == locationNameBox.Parent &&
       mapButton.Parent != detectButton?.Parent && mapButton.Parent != gpsButton?.Parent,
    "The location name field must own an inset map-picker button, separate from network/GPS detection.");
var widgetMode = xaml.Descendants(presentation + "ComboBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "WidgetModeBox");
string[] widgetModeTags = widgetMode?.Elements(presentation + "ComboBoxItem")
    .Select(item => (string?)item.Attribute("Tag") ?? "").ToArray() ?? [];
Assert(widgetModeTags.SequenceEqual(new[] { "essential", "minimalist", "detail" }),
    "Settings must expose the three distinct essential, minimalist, and detail widget modes.");
var widgetMotion = xaml.Descendants(presentation + "ComboBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "WidgetMotionBox");
string[] widgetMotionTags = widgetMotion?.Elements(presentation + "ComboBoxItem")
    .Select(item => (string?)item.Attribute("Tag") ?? "").ToArray() ?? [];
Assert(widgetMotionTags.SequenceEqual(new[] { "static", "marquee" }),
    "Essential mode must offer static and marquee motion settings.");
var widgetPosition = xaml.Descendants(presentation + "ComboBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "WidgetPositionBox");
string[] widgetPositionTags = widgetPosition?.Elements(presentation + "ComboBoxItem")
    .Select(item => (string?)item.Attribute("Tag") ?? "").ToArray() ?? [];
Assert(widgetPositionTags.SequenceEqual(new[] { "tc", "tl", "tr", "bl", "br" }),
    "The detail widget must offer top-center and all four screen corners.");
var themeBox = xaml.Descendants(presentation + "ComboBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "ThemeBox");
string[] themeTags = themeBox?.Elements(presentation + "ComboBoxItem")
    .Select(item => (string?)item.Attribute("Tag") ?? "").ToArray() ?? [];
Assert(themeTags.SequenceEqual(new[] { "light", "dark", "classic", "xp", "macos", "adwaita", "nord", "dracula" }),
    "Settings must expose the eight requested theme presets.");
foreach (var (sliderName, handler, valueLabel) in new[]
         {
             ("WidgetOpacitySlider", "WidgetOpacitySlider_ValueChanged", "WidgetOpacityValueLabel"),
             ("TaskbarWidgetOpacitySlider", "TaskbarWidgetOpacitySlider_ValueChanged", "TaskbarWidgetOpacityValueLabel")
         })
{
    var slider = xaml.Descendants(presentation + "Slider").SingleOrDefault(element =>
        (string?)element.Attribute("Name") == sliderName);
    Assert(slider is not null &&
           (string?)slider.Attribute("Minimum") == "30" &&
           (string?)slider.Attribute("Maximum") == "100" &&
           (string?)slider.Attribute("Value") == "100" &&
           (string?)slider.Attribute("ValueChanged") == handler &&
           (string?)slider.Attribute("AutomationProperties.AutomationId") == sliderName,
        $"{sliderName} must be a 30..100 opacity slider wired to {handler} with a stable automation id.");
    Assert(xaml.Descendants(presentation + "TextBlock").Any(element =>
               (string?)element.Attribute("Name") == valueLabel && (string?)element.Attribute("Text") == "100%"),
        $"{sliderName} must show its percentage readout.");
}
foreach (string removedHelpName in new[]
         {
             "WidgetOpacityHelp", "WidgetTextColorHelp", "WidgetBackgroundColorHelp",
             "TaskbarWidgetOpacityHelp", "TaskbarWidgetTextColorHelp", "TaskbarWidgetBackgroundColorHelp"
         })
{
    Assert(!xaml.Descendants(presentation + "TextBlock").Any(element =>
               (string?)element.Attribute("Name") == removedHelpName),
        $"{removedHelpName} must stay removed so the theme and widget columns remain balanced.");
}
var themeColumnForSlider = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => (string?)element.Attribute(xamlNamespace + "Name") == "ThemeColumn");
var desktopColumnForSlider = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => (string?)element.Attribute(xamlNamespace + "Name") == "DesktopWidgetColumn");
Assert(themeColumnForSlider?.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetEnabledCheckBox") == true &&
       themeColumnForSlider.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetAllScreensCheckBox") &&
       themeColumnForSlider.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetOpacitySlider") &&
       desktopColumnForSlider?.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetAlwaysOnTopCheckBox") == true &&
       desktopColumnForSlider.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetClickThroughCheckBox") &&
       desktopColumnForSlider.Descendants().Any(element => (string?)element.Attribute("Name") == "WidgetAutoHideCheckBox") &&
       taskbarOptionsStack?.Descendants().Any(element => (string?)element.Attribute("Name") == "TaskbarWidgetOpacitySlider") == true,
    "Widget controls must be redistributed under the theme selector so the three settings columns stay balanced.");
Assert(appXaml.Descendants(presentation + "Style").Any(element =>
           (string?)element.Attribute("TargetType") == "{x:Type Slider}" &&
           element.Attribute(xamlNamespace + "Key") is null),
    "The settings sliders must use a theme-aware implicit Slider style.");
Assert((string?)themeBox?.Attribute("SelectionChanged") == "ThemeBox_SelectionChanged",
    "Theme selection must preview immediately without persisting the unsaved value.");
var textBoxStyle = xaml.Descendants(presentation + "Style").SingleOrDefault(element =>
    (string?)element.Attribute("TargetType") == "TextBox" &&
    element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key") is null);
Assert(textBoxStyle?.Elements(presentation + "Setter").Any(setter =>
           (string?)setter.Attribute("Property") == "Background" &&
           (string?)setter.Attribute("Value") == "{DynamicResource InputBackgroundBrush}") == true &&
       textBoxStyle.Elements(presentation + "Setter").Any(setter =>
           (string?)setter.Attribute("Property") == "Foreground" &&
           (string?)setter.Attribute("Value") == "{DynamicResource PrimaryTextBrush}") == true,
    "TextBox foreground and background must follow the active theme palette.");
var comboBoxItemStyle = FindImplicitStyle(appXaml, presentation, xamlNamespace, "ComboBoxItem");
Assert(HasTriggerSetter(comboBoxItemStyle, presentation, "IsHighlighted", "Background", "{DynamicResource AccentBrush}") &&
       HasTriggerSetter(comboBoxItemStyle, presentation, "IsHighlighted", "Foreground", "{DynamicResource AccentTextBrush}") &&
       HasTriggerSetter(comboBoxItemStyle, presentation, "IsSelected", "Background", "{DynamicResource AccentBrush}") &&
       HasTriggerSetter(comboBoxItemStyle, presentation, "IsSelected", "Foreground", "{DynamicResource AccentTextBrush}") &&
       HasTriggerSetter(comboBoxItemStyle, presentation, "IsEnabled", "Foreground", "{DynamicResource MutedTextBrush}") &&
       HasTriggerSetter(comboBoxItemStyle, presentation, "IsKeyboardFocusWithin", "BorderBrush", "{DynamicResource AccentBrush}"),
    "ComboBox popup hover, selected, disabled, and keyboard-focus states must use explicit readable theme colors.");
var tabControlStyle = FindImplicitStyle(appXaml, presentation, xamlNamespace, "TabControl");
var tabItemStyle = FindImplicitStyle(appXaml, presentation, xamlNamespace, "TabItem");
Assert(tabItemStyle is not null && tabItemStyle.Elements(presentation + "Setter").Any(setter =>
           (string?)setter.Attribute("Property") == "Template"),
    "Tab headers must use the theme-aware template with per-theme corner radius and accent tokens.");
Assert(tabControlStyle is not null &&
       HasTriggerSetter(tabItemStyle, presentation, "IsMouseOver", "Background", "{DynamicResource TabHoverBackgroundBrush}") &&
       HasTriggerSetter(tabItemStyle, presentation, "IsSelected", "Background", "{DynamicResource TabSelectedBackgroundBrush}") &&
       HasTriggerSetter(tabItemStyle, presentation, "IsSelected", "Foreground", "{DynamicResource TabSelectedForegroundBrush}") &&
       HasTriggerSetter(tabItemStyle, presentation, "IsEnabled", "Foreground", "{DynamicResource MutedTextBrush}"),
    "Tab headers must expose readable hover, selected, and disabled states from the active theme.");
var listBoxStyle = FindImplicitStyle(appXaml, presentation, xamlNamespace, "ListBox");
var listBoxItemStyle = FindImplicitStyle(appXaml, presentation, xamlNamespace, "ListBoxItem");
Assert(listBoxStyle?.Elements(presentation + "Setter").Any(setter =>
           (string?)setter.Attribute("Property") == "Background" &&
           (string?)setter.Attribute("Value") == "{DynamicResource InputBackgroundBrush}") == true &&
       listBoxStyle.Elements(presentation + "Setter").Any(setter =>
           (string?)setter.Attribute("Property") == "Foreground" &&
           (string?)setter.Attribute("Value") == "{DynamicResource PrimaryTextBrush}") == true &&
       HasTriggerSetter(listBoxItemStyle, presentation, "IsMouseOver", "Background", "{DynamicResource SurfaceAltBrush}") &&
       HasTriggerSetter(listBoxItemStyle, presentation, "IsSelected", "Background", "{DynamicResource AccentBrush}") &&
       HasTriggerSetter(listBoxItemStyle, presentation, "IsSelected", "Foreground", "{DynamicResource AccentTextBrush}") &&
       HasTriggerSetter(listBoxItemStyle, presentation, "IsEnabled", "Foreground", "{DynamicResource MutedTextBrush}") &&
       HasTriggerSetter(listBoxItemStyle, presentation, "IsKeyboardFocusWithin", "BorderBrush", "{DynamicResource AccentBrush}"),
    "Selection lists must have theme-aware, readable hover, selected, disabled, and keyboard-focus states.");
var lockScreen = xaml.Descendants(presentation + "CheckBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "LockScreenCheckBox");
Assert(lockScreen is not null && (string?)lockScreen.Attribute("IsEnabled") == "False",
    "Lock-screen writes must stay disabled while the active image cannot be safely snapshotted and restored.");
var autoLock = xaml.Descendants(presentation + "CheckBox")
    .SingleOrDefault(element => (string?)element.Attribute("Name") == "AutoLockEnabledCheckBox");
Assert(autoLock is not null &&
       (string?)autoLock.Attribute("AutomationProperties.AutomationId") == "AutoLockEnabledCheckBox" &&
       (((string?)autoLock.Attribute("Content")) ?? string.Join(" ", autoLock.Descendants(presentation + "TextBlock")
           .Select(element => (string?)element.Attribute("Text"))))
           .Contains("lima waktu", StringComparison.OrdinalIgnoreCase),
    "Auto-lock must be exposed as a separate, accessible five-prayer opt-in control.");

var lockScreenButtonGrid = xaml.Descendants(presentation + "Grid")
    .SingleOrDefault(element => element.Elements(presentation + "Button").Any(button =>
        (string?)button.Attribute("Name") == "LockScreenTestNowButton"));
Assert(lockScreenButtonGrid is not null &&
       lockScreenButtonGrid.Element(presentation + "Grid.ColumnDefinitions")?
           .Elements(presentation + "ColumnDefinition").Count() == 1 &&
       lockScreenButtonGrid.Element(presentation + "Grid.RowDefinitions")?
           .Elements(presentation + "RowDefinition").Count() == 2 &&
       lockScreenButtonGrid.Elements(presentation + "Button").Count() == 2,
    "The two safe lock-screen actions must share one column and two stacked rows.");
foreach ((string name, string row) in new[]
         {
             ("LockScreenTestNowButton", "0"),
             ("LockScreenRestoreNowButton", "1")
         })
{
    var button = lockScreenButtonGrid!.Elements(presentation + "Button").SingleOrDefault(element =>
        (string?)element.Attribute("Name") == name);
    Assert(button is not null &&
           (string?)button.Attribute("Grid.Row") == row &&
           ((string?)button.Attribute("Grid.Column") ?? "0") == "0" &&
           button.Attribute("Grid.ColumnSpan") is null,
        $"Lock-screen button '{name}' must stay aligned in row {row} of the single column.");
}
Assert(!xaml.Descendants(presentation + "Button").Any(button =>
        (string?)button.Attribute("Name") is "LockScreenCancelRecoveryButton" or "LockScreenOptOutButton" ||
        (string?)button.Attribute("Content") is "Hentikan pemulihan otomatis" or "Matikan fitur ini di PC ini"),
    "The risky cancel-recovery and opt-out buttons must be removed from the Settings page.");
var repairButton = xaml.Descendants(presentation + "Button")
    .Single(element => (string?)element.Attribute("Name") == "LockScreenModeRepairButton");
Assert(!lockScreenButtonGrid!.Elements(presentation + "Button").Contains(repairButton),
    "The repair button must leave the action grid so the stacked buttons keep their shared column.");
var staleImageCallout = xaml.Descendants(presentation + "Border")
    .Where(element => element.Descendants(presentation + "TextBlock").Any(text =>
        (string?)text.Attribute("Text") == "Layar kunci tidak sesuai mode?"))
    .OrderBy(element => element.Descendants().Count())
    .FirstOrDefault();
Assert(staleImageCallout is not null &&
       staleImageCallout.Descendants(presentation + "Button").Contains(repairButton) &&
       staleImageCallout.Descendants(presentation + "TextBlock").Any(text =>
           ((string?)text.Attribute("Text"))?.Contains("Slideshow", StringComparison.Ordinal) == true &&
           (string?)text.Attribute("TextWrapping") == "Wrap"),
    "The mode callout must explain the abnormal modes and contain the repair button.");
var resetButton = xaml.Descendants(presentation + "Button")
    .SingleOrDefault(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ResetConfigButton");
Assert(resetButton is not null &&
       (string?)resetButton.Attribute("Content") == "Reset pengaturan awal" &&
       (string?)resetButton.Attribute("Click") == "ResetConfig_Click" &&
       ((string?)resetButton.Attribute("ToolTip"))?.Contains("nilai awal", StringComparison.Ordinal) == true,
    "Storage settings must expose a factory reset instead of one-click backup restore.");
Assert(AppSettings.CreateFreshInstall().UsesKhgtCalendar,
    "A factory reset must start on the official KHGT calendar like a new installation.");

string codeBehind = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml.cs"));
Assert(codeBehind.Contains("{0} dzikir pagi · {1} dzikir petang · {2} doa.", StringComparison.Ordinal) &&
       !codeBehind.Contains("dzikir pagi ?", StringComparison.Ordinal),
    "The dzikir summary must use middle-dot separators, not literal question marks.");
Assert(codeBehind.Contains("CorrectionInputBehavior.Attach", StringComparison.Ordinal) &&
       codeBehind.Contains("CorrectionInputBehavior.TryParseCorrection", StringComparison.Ordinal),
    "Prayer correction controls must use the filtered editor behavior and the same bounded save/preview parser.");
Assert(codeBehind.Contains("CorrectionInputBehavior.AttachDateCorrection(HijriDateCorrectionBox, HijriDateCorrectionDecreaseButton, HijriDateCorrectionIncreaseButton)", StringComparison.Ordinal) &&
       codeBehind.Contains("CorrectionInputBehavior.TryParseDateCorrection(HijriDateCorrectionBox.Text", StringComparison.Ordinal),
    "The Hijri date correction must use a filtered ±7-day editor and the same bounded save parser.");
Assert(codeBehind.Contains("AutoLockEnabledCheckBox.IsChecked = _settings.AutoLockEnabled", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.AutoLockEnabled = AutoLockEnabledCheckBox.IsChecked == true", StringComparison.Ordinal) &&
       codeBehind.Contains("destination.AutoLockEnabled = source.AutoLockEnabled", StringComparison.Ordinal),
    "The auto-lock opt-in must load, persist, and copy independently of reminders and lock-screen images.");
Assert(codeBehind.Contains("private void ResetConfig_Click", StringComparison.Ordinal) &&
       codeBehind.Contains("SettingsStore.Reset()", StringComparison.Ordinal) &&
       codeBehind.Contains("settings.reset-factory", StringComparison.Ordinal) &&
       !codeBehind.Contains("RestoreConfig_Click", StringComparison.Ordinal),
    "Factory reset must delete saved settings through SettingsStore.Reset and replace the old restore handler.");
int applyCalendarStart = codeBehind.IndexOf("private void ApplyCalendarSource", StringComparison.Ordinal);
int themeHandlerStart = codeBehind.IndexOf("private void ThemeBox_SelectionChanged", StringComparison.Ordinal);
Assert(applyCalendarStart >= 0 && themeHandlerStart > applyCalendarStart,
    "Calendar-source application must be inspectable between its declaration and the theme handler.");
string applyCalendarBody = codeBehind[applyCalendarStart..themeHandlerStart];
int dependentRefreshIndex = applyCalendarBody.IndexOf("_refreshDependentViews()", StringComparison.Ordinal);
int previewRestoreIndex = applyCalendarBody.IndexOf("_applyThemePreview(SelectedThemeId)", StringComparison.Ordinal);
Assert(applyCalendarBody.Contains("hadUnsavedChanges", StringComparison.Ordinal) &&
       dependentRefreshIndex >= 0 && previewRestoreIndex > dependentRefreshIndex,
    "A calendar-source change must restore the unsaved theme preview after refreshing dependent views.");
int constructorStart = codeBehind.IndexOf("internal MainWindow(AppSettings settings)", StringComparison.Ordinal);
int initializeComponent = codeBehind.IndexOf("InitializeComponent();", constructorStart, StringComparison.Ordinal);
int loadingGuard = codeBehind.IndexOf("_loadingSettings = true;", constructorStart, StringComparison.Ordinal);
Assert(constructorStart >= 0 && loadingGuard >= constructorStart && initializeComponent > loadingGuard,
    "Initial XAML selection events must not replace the previously saved theme before settings are loaded.");
Assert(codeBehind.Contains("private async void DetectGpsLocation_Click", StringComparison.Ordinal),
    "The GPS button must have an asynchronous device-location handler.");
Assert(codeBehind.Contains("private async void OpenLocationMap_Click", StringComparison.Ordinal) &&
       codeBehind.Contains("private async Task ApplyMapLocationAsync", StringComparison.Ordinal) &&
       codeBehind.Contains("dialog.ShowDialog()", StringComparison.Ordinal) &&
       codeBehind.Contains("UpdateLocationNameFromCoordinatesAsync", StringComparison.Ordinal),
    "The map button must show a dialog, apply the chosen point as a draft, and reuse the coordinate-name lookup.");
string mapDialogXaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LocationMapDialog.xaml"));
string mapDialogSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LocationMapDialog.xaml.cs"));
string mapCursorSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MapCursorFactory.cs"));
string tileServiceSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OpenStreetMapTileService.cs"));
Assert(mapDialogXaml.Contains("© OpenStreetMap contributors", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("x:Name=\"MapOnlineConsentCheckBox\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Muat peta OpenStreetMap lewat internet", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("x:Name=\"ConfirmMapPointButton\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("IsCancel=\"True\"", StringComparison.Ordinal) &&
       !mapDialogXaml.Contains("WebView2", StringComparison.Ordinal),
    "The map dialog must show OSM attribution, an online-tile toggle, and confirm/cancel without WebView2.");
Assert(mapDialogSource.Contains("MapOnlineConsentCheckBox.IsChecked", StringComparison.Ordinal) &&
       mapDialogSource.Contains("MapOnlineConsentCheckBox.IsChecked = true", StringComparison.Ordinal) &&
       mapDialogSource.Contains("userConsentGranted: true", StringComparison.Ordinal) &&
       mapDialogSource.Contains("OfflineReverseGeocoder.Current", StringComparison.Ordinal) &&
       !mapDialogSource.Contains("WebView2", StringComparison.Ordinal),
    "The map dialog must load online tiles by default while keeping offline search available.");
Assert(!mapDialogXaml.Contains("LoadOnlineTilesButton", StringComparison.Ordinal) &&
       mapDialogSource.Contains("MapOnlineConsentCheckBox_Changed", StringComparison.Ordinal) &&
       mapDialogSource.Contains("_tilesRequested = true", StringComparison.Ordinal) &&
       mapDialogSource.Contains("_tilesRequested = false", StringComparison.Ordinal),
    "Online tiles must load on open, with no separate load button, and unchecking must clear them.");
Assert(tileServiceSource.Contains("https://tile.openstreetmap.org/", StringComparison.Ordinal) &&
       tileServiceSource.Contains("userConsentGranted", StringComparison.Ordinal) &&
       tileServiceSource.Contains("throw new InvalidOperationException", StringComparison.Ordinal) &&
       tileServiceSource.Contains("UriKind.Absolute", StringComparison.Ordinal),
    "Tile loading must target HTTPS OSM only and reject calls without explicit consent.");
Assert(mapDialogXaml.Contains("MouseWheel=\"MapCanvas_MouseWheel\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("MouseLeftButtonDown=\"MapCanvas_MouseLeftButtonDown\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("MouseMove=\"MapCanvas_MouseMove\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Text=\"100%\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("MapCheckBoxText", StringComparison.Ordinal),
    "The map must expose wheel zoom, drag panning, a percentage zoom badge, and themed field/checkbox styles.");
Assert(mapDialogXaml.Contains("ZoomLevelBadge", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("FontSize=\"18\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Height=\"30\"", StringComparison.Ordinal),
    "The zoom badge must match the +/- button height and use larger zoom glyphs.");
Assert(mapDialogXaml.Contains("x:Name=\"MapMarker\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Fill=\"#E5484D\"", StringComparison.Ordinal) &&
       !mapDialogXaml.Contains("x:Name=\"MapMarker\" Width=\"14\"", StringComparison.Ordinal) &&
       mapDialogSource.Contains("y - MapMarker.Height", StringComparison.Ordinal),
    "The chosen point must render as a red pin whose tip sits on the clicked coordinate.");
Assert(mapDialogXaml.Contains("x:Name=\"MapMarker\" Width=\"26\" Height=\"28.5\"", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Width=\"7.2\" Height=\"7.2\"", StringComparison.Ordinal),
    "The map pin must keep the cursor's 26 x 28.5 proportions and 7.2 dot size.");
Assert(mapDialogSource.Contains("MapCanvas_MouseWheel", StringComparison.Ordinal) &&
       mapDialogSource.Contains("MapCanvas_MouseMove", StringComparison.Ordinal) &&
       mapDialogSource.Contains("HideSearchResults", StringComparison.Ordinal) &&
       mapDialogSource.Contains("UpdateZoomLabel", StringComparison.Ordinal) &&
       mapDialogSource.Contains("ShiftTiles", StringComparison.Ordinal),
    "Wheel zoom, pointer panning, search-result closing, and the percentage zoom label must be implemented.");
Assert(mapDialogSource.Contains("MapCursorFactory.Pin", StringComparison.Ordinal) &&
       mapDialogSource.Contains("MapCursorFactory.ZoomIn", StringComparison.Ordinal) &&
       mapDialogSource.Contains("MapCursorFactory.ZoomOut", StringComparison.Ordinal) &&
       mapDialogSource.Contains("Cursors.SizeAll", StringComparison.Ordinal) &&
       mapDialogSource.Contains("_cursorResetTimer.Start()", StringComparison.Ordinal),
    "The map must switch between pin, pan, zoom-in, and zoom-out cursors dynamically.");
Assert(mapCursorSource.Contains("CreatePinDrawing", StringComparison.Ordinal) &&
       mapCursorSource.Contains("CreateZoomDrawing", StringComparison.Ordinal) &&
       mapCursorSource.Contains("CreateIconIndirect", StringComparison.Ordinal) &&
       mapCursorSource.Contains("CursorInteropHelper.Create", StringComparison.Ordinal) &&
       mapCursorSource.Contains("zoomIn: true", StringComparison.Ordinal) &&
       mapCursorSource.Contains("zoomIn: false", StringComparison.Ordinal),
    "Custom pin and zoom cursors must be generated without new assets or dependencies.");
Assert(mapDialogXaml.Contains("GoToCurrentLocationButton", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("GoToCurrentLocation_Click", StringComparison.Ordinal) &&
       mapDialogXaml.Contains("Menuju lokasi saat ini", StringComparison.Ordinal),
    "The map must expose a small icon button that navigates to the current location.");
Assert(mapDialogSource.Contains("_deviceLocationService.DetectAsync", StringComparison.Ordinal) &&
       mapDialogSource.Contains("_locationDetectionService.DetectNetworkLocationAsync", StringComparison.Ordinal) &&
       mapDialogSource.Contains("DeviceLocationStatus.PermissionDenied", StringComparison.Ordinal) &&
       mapDialogSource.Contains("LocationDetectionService.Midpoint", StringComparison.Ordinal),
    "The current-location button must prefer the device fix and fall back to the network estimate.");
Assert(mapDialogSource.Contains("InitialZoom = 15", StringComparison.Ordinal) &&
       mapDialogSource.Contains("ApplyInitialSelection", StringComparison.Ordinal) &&
       mapDialogSource.Contains("_pendingLatitude = _centerLatitude", StringComparison.Ordinal) &&
       codeBehind.Contains("LocationNameBox.Text.Trim()", StringComparison.Ordinal),
    "Opening the map must pin the current form coordinates at a readable zoom and keep the known name.");
Assert(mapDialogSource.Contains("MapSearchBox.Text = initialName", StringComparison.Ordinal) &&
       mapDialogSource.Contains("DescribeInitialPoint", StringComparison.Ordinal) &&
       mapDialogSource.Contains("FindNearest(latitude, longitude)", StringComparison.Ordinal),
    "Opening the map must show the current location name in the search box, with an offline nearest-place fallback.");
Assert(codeBehind.Contains("WidgetModeBox", StringComparison.Ordinal) &&
       codeBehind.Contains("WidgetMotionBox", StringComparison.Ordinal) &&
       codeBehind.Contains("WidgetPositionBox", StringComparison.Ordinal) &&
       codeBehind.Contains("ThemeBox", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.WidgetMode", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.WidgetMotion", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.WidgetPosition", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.ThemeId", StringComparison.Ordinal) &&
       codeBehind.Contains("destination.WidgetMode", StringComparison.Ordinal) &&
       codeBehind.Contains("destination.WidgetMotion", StringComparison.Ordinal) &&
       codeBehind.Contains("destination.WidgetPosition", StringComparison.Ordinal) &&
       codeBehind.Contains("destination.ThemeId", StringComparison.Ordinal),
    "Widget mode/motion/position and theme must be loaded, validated, persisted, and copied into active settings.");
string themeManagerSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ThemeManager.cs"));
Assert(themeManagerSource.Contains("Current = ThemeCatalog.Get(themeId)", StringComparison.Ordinal) &&
       themeManagerSource.Contains("resources[\"AppBackgroundBrush\"]", StringComparison.Ordinal) &&
       themeManagerSource.Contains("resources[\"AccentBrush\"]", StringComparison.Ordinal) &&
       themeManagerSource.Contains("resources[\"CardCornerRadius\"]", StringComparison.Ordinal) &&
       codeBehind.Contains("ThemeCatalog.CalendarColorsFor(ThemeManager.Current", StringComparison.Ordinal),
    "The saved theme must map to application resources and calendar markers.");
string reminderPopupSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReminderPopup.cs"));
Assert(reminderPopupSource.Contains("SetResourceReference(Border.BackgroundProperty, \"WindowHeaderBackgroundBrush\")", StringComparison.Ordinal) &&
       reminderPopupSource.Contains("SetResourceReference(Border.BackgroundProperty, \"SurfaceBrush\")", StringComparison.Ordinal) &&
       reminderPopupSource.Contains("SetResourceReference(Border.BorderBrushProperty, \"AppBorderBrush\")", StringComparison.Ordinal) &&
       reminderPopupSource.Contains("SetResourceReference(TextBlock.ForegroundProperty, \"PrimaryTextBrush\")", StringComparison.Ordinal) &&
       reminderPopupSource.Contains("SetResourceReference(FrameworkElement.StyleProperty, \"WindowCloseButton\")", StringComparison.Ordinal) &&
       reminderPopupSource.Contains("SetResourceReference(FrameworkElement.StyleProperty, \"PrimaryButton\")", StringComparison.Ordinal),
    "Reminder popups must share the active application theme resources.");
Assert(!xaml.Descendants().Attributes().Any(attribute =>
           (attribute.Name.LocalName is "Background" or "Foreground" or "BorderBrush") &&
           attribute.Value.StartsWith("#", StringComparison.Ordinal) &&
           !(attribute.Parent?.Attributes().FirstOrDefault(candidate => candidate.Name.LocalName == "Name")?.Value.EndsWith("ColorSwatch", StringComparison.Ordinal) ?? false)),
    "Main-window presentation colors must be theme resources rather than fixed hex values, except live color-picker swatches.");
Assert(codeBehind.Contains("LockScreenCheckBox.IsChecked = _settings.LockScreenEnabled && _settings.LockScreenOptIn", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.LockScreenEnabled = lockScreenOptIn", StringComparison.Ordinal) &&
       codeBehind.Contains("candidate.LockScreenOptIn = lockScreenOptIn", StringComparison.Ordinal) &&
       codeBehind.Contains("LockScreenCheckBox.IsEnabled = !safety.ManagedByPolicy && (safety.CanChangeTemporarily || alreadyEnabled)", StringComparison.Ordinal) &&
       codeBehind.Contains("_inspectLockScreenSafety().CanChangeTemporarily", StringComparison.Ordinal) &&
       codeBehind.Contains("LockScreenSafetyProbe.Inspect", StringComparison.Ordinal),
    "The explicit lock-screen opt-in must persist only when preflight indicates a safe snapshot and restore path.");
string lockScreenProbe = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenSafetyProbe.cs"));
Assert(lockScreenProbe.Contains("UserProfilePersonalizationSettings.IsSupported", StringComparison.Ordinal) &&
       lockScreenProbe.Contains("LockScreen.OriginalImageFile", StringComparison.Ordinal) &&
       !lockScreenProbe.Contains("TrySetLockScreenImageAsync", StringComparison.Ordinal) &&
       !lockScreenProbe.Contains("SystemParametersInfo", StringComparison.Ordinal) &&
       !lockScreenProbe.Contains("LockWorkStation", StringComparison.Ordinal),
    "The lock-screen probe must stay read-only and must not use desktop wallpaper or session-lock APIs.");
string lockScreenBackend = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "WindowsLockScreenImageBackend.cs"));
string lockScreenWorkflow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenImageWorkflow.cs"));
string lockScreenScheduler = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenImageScheduler.cs"));
string lockScreenStore = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenRestoreStore.cs"));
string appStartup = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App.xaml.cs"));
string uiProject = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PrayerAutomation.UI.csproj"));
string lockScreenNative = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LockScreenNativePlatform.cs"));
Assert(lockScreenNative.Contains("LockScreen.SetImageFileAsync", StringComparison.Ordinal) &&
       lockScreenNative.Contains("Registry.CurrentUser.OpenSubKey", StringComparison.Ordinal) &&
       lockScreenBackend.Contains("WriteModeFlags(snapshot.PreviousSlideshowEnabled, snapshot.PreviousSpotlightEnabled,", StringComparison.Ordinal) &&
       !lockScreenBackend.Contains("Control Panel\\Desktop", StringComparison.Ordinal) &&
       !lockScreenBackend.Contains("SystemParametersInfo", StringComparison.Ordinal) &&
       !lockScreenBackend.Contains("requireAdministrator", StringComparison.OrdinalIgnoreCase),
    "The Windows backend must touch only the lock-screen API and current-user mode flags, never desktop wallpaper or elevation.");
var lockScreenModeWriteCalls = System.Text.RegularExpressions.Regex.Matches(lockScreenBackend, @"_native\.WriteModeFlags\(([^;]*)\);");
var unguardedModeWrites = lockScreenModeWriteCalls.Cast<System.Text.RegularExpressions.Match>()
    .Where(write => !write.Groups[1].Value.Contains("canWrite:", StringComparison.Ordinal)).ToArray();
int forcedStart = lockScreenBackend.IndexOf("ForceRestoreAsync", StringComparison.Ordinal);
int forcedEnd = lockScreenBackend.IndexOf("/// <inheritdoc/>", forcedStart, StringComparison.Ordinal);
string forcedRestoreBody = forcedStart >= 0 && forcedEnd > forcedStart
    ? lockScreenBackend[forcedStart..forcedEnd]
    : string.Empty;
Assert(lockScreenModeWriteCalls.Count > 1 && unguardedModeWrites.Length == 0 &&
       forcedRestoreBody.Contains("RestoreJournaledAsync", StringComparison.Ordinal),
    "Apply, maintenance, and every restore path must pass an ownership guard, including forced update restore.");
Assert(lockScreenWorkflow.Contains("TemporaryDuration = TimeSpan.FromMinutes(60)", StringComparison.Ordinal) &&
       lockScreenWorkflow.Contains("CheckTemporaryImage", StringComparison.Ordinal) &&
       lockScreenWorkflow.Contains("IsRestored", StringComparison.Ordinal) &&
       lockScreenScheduler.Contains("\"Fajr\", \"Dhuhr\", \"Asr\", \"Maghrib\", \"Isha\"", StringComparison.Ordinal) &&
       lockScreenScheduler.Contains("RestoreAsync(CancellationToken.None)", StringComparison.Ordinal),
    "The workflow must schedule only the five obligatory prayers, persist a bounded restoration deadline, and restore on exit.");
Assert(lockScreenStore.Contains("Flush(flushToDisk: true)", StringComparison.Ordinal) &&
       lockScreenStore.Contains("QuarantineInvalidJournal", StringComparison.Ordinal) &&
       appStartup.Contains("new LockScreenImageScheduler", StringComparison.Ordinal) &&
       appStartup.Contains("StartAsync(DateTimeOffset.UtcNow)", StringComparison.Ordinal) &&
       uiProject.Contains("PrayerAutomation.UI.Assets.sedang_sholat.png", StringComparison.Ordinal) &&
       uiProject.Contains("PrayerAutomation.UI.Assets.Mosques.%(Filename)%(Extension)", StringComparison.Ordinal),
    "The recovery journal must be durable, startup must recover it before scheduling, and the bundled artwork must be embedded in the assembly.");
AppSettings newProfile = AppSettings.CreateFreshInstall();
Assert(!newProfile.LockScreenEnabled && !newProfile.LockScreenOptIn && newProfile.LockScreenDurationMinutes == 15 &&
       newProfile.StartupEnabled && newProfile.StartHidden && newProfile.AutoLockEnabled && newProfile.UpdateAutoCheck,
    "A new profile must wait for explicit image consent and preserve the other additional-settings defaults.");
string startupSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupRegistration.cs"));
Assert(startupSource.Contains("Registry.CurrentUser.CreateSubKey", StringComparison.Ordinal) &&
       codeBehind.Contains("StartupRegistration.SetEnabled", StringComparison.Ordinal) &&
       codeBehind.Contains("StartupRegistration.IsEnabled", StringComparison.Ordinal),
    "Startup control must use the current-user Run key and read back the registration state.");
string widgetSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ScheduleWidgetWindow.cs"));
Assert(widgetSource.Contains("RenderEssentialSchedule", StringComparison.Ordinal) &&
       widgetSource.Contains("RenderMinimalistSchedule", StringComparison.Ordinal) &&
       widgetSource.Contains("RenderDetailSchedule", StringComparison.Ordinal) &&
       widgetSource.Contains("PrayerUiLogic.NextPrayerAfter", StringComparison.Ordinal) &&
       widgetSource.Contains("PrayerUiLogic.FormatCountdown", StringComparison.Ordinal) &&
       widgetSource.Contains("WidgetSettingsLogic.PlaceWidget", StringComparison.Ordinal) &&
       widgetSource.Contains("ThemeManager.Current", StringComparison.Ordinal),
    "The widget must have three distinct layouts, actual prayer countdowns, themed colors, and safe screen placement.");
Assert(widgetSource.Contains("PrayerUiLogic.EssentialPrayerTimes(entries)", StringComparison.Ordinal) &&
       widgetSource.Contains("for (int index = 0; index < essential.Count; index++)", StringComparison.Ordinal) &&
       widgetSource.Contains("Text = $\"{entry.Label}  {time}\"", StringComparison.Ordinal) &&
       widgetSource.Contains("new GridLength(1, GridUnitType.Star)", StringComparison.Ordinal) &&
       widgetSource.Contains("EssentialMarqueeViewport", StringComparison.Ordinal) &&
       widgetSource.Contains("Motion, \"marquee\"", StringComparison.Ordinal) &&
       widgetSource.Contains("_appearancePreview?.Motion ?? _settings.WidgetMotion", StringComparison.Ordinal),
    "Essential mode must render five prayer labels/times across the static layout and retain its marquee viewport.");
Assert(widgetSource.Contains("Berikutnya: {countdown.PrayerLabel} · {time}", StringComparison.Ordinal) &&
       widgetSource.Contains("_countdown.Text = remaining", StringComparison.Ordinal),
    "Minimalist mode must contain only the next obligatory prayer and its remaining countdown.");
Assert(widgetSource.Contains("StopVisibleTimers", StringComparison.Ordinal) &&
       widgetSource.Contains("if (AutoHideOnHover)\n        {\n            if (IsVisible && !_autoHideTimer.IsEnabled) _autoHideTimer.Start();", StringComparison.Ordinal) &&
       widgetSource.Contains("if (_marqueeAnimationReady && IsVisible)", StringComparison.Ordinal) &&
       !widgetSource.Contains("RefreshSchedule();\n        _clockTimer.Start();", StringComparison.Ordinal) &&
       widgetSource.Contains("onlyOpacityChanged", StringComparison.Ordinal) &&
       widgetSource.Contains("_nextPrayerIconKey", StringComparison.Ordinal),
    "Hidden widgets must stop timer polling, and opacity-only preview updates must not rebuild the full widget layout or icon each tick.");
Assert(widgetSource.Contains("JADWAL HARI INI", StringComparison.Ordinal) &&
       widgetSource.Contains("_clock.Text = now.ToString(\"HH:mm:ss\"", StringComparison.Ordinal) &&
       widgetSource.Contains("_date.Text = now.ToString(\"dddd, d MMM yyyy\"", StringComparison.Ordinal) &&
       widgetSource.Contains("pukul {time} · {remaining}", StringComparison.Ordinal),
    "Medium detail mode must show live clock, date, daily schedule, and next-prayer countdown.");
var countdownSchedule = new PrayerEntry[]
{
    new("Fajr", "Subuh", TimeSpan.FromHours(4)),
    new("Sunrise", "Terbit", TimeSpan.FromHours(5)),
    new("Dhuha", "Duha", TimeSpan.FromHours(6)),
    new("Dhuhr", "Dzuhur", TimeSpan.FromHours(12)),
    new("Asr", "Ashar", TimeSpan.FromHours(15)),
    new("Maghrib", "Maghrib", TimeSpan.FromHours(18)),
    new("Isha", "Isya", TimeSpan.FromHours(19))
};
MethodInfo essentialMethod = RequireMethod(typeof(PrayerUiLogic), "EssentialPrayerTimes", publicStatic);
var essentialSchedule = ((IEnumerable<PrayerEntry>)essentialMethod.Invoke(null, [countdownSchedule])!).ToArray();
Assert(essentialSchedule.Select(entry => entry.Key).SequenceEqual(new[] { "Fajr", "Dhuhr", "Asr", "Maghrib", "Isha" }),
    "The essential one-line widget must include only the five daily obligatory prayers, in time order.");
Type? widgetSettingsLogicType = typeof(AppSettings).Assembly.GetType("PrayerAutomation.UI.WidgetSettingsLogic");
Assert(widgetSettingsLogicType is not null, "Widget mode and placement normalization must be shared and unit-testable.");
MethodInfo placeWidgetMethod = RequireMethod(widgetSettingsLogicType!, "PlaceWidget", publicStatic);
(object placement, double left, double top)[] placements =
[
    (placeWidgetMethod.Invoke(null, ["detail", "tc", 0d, 0d, 1920d, 1080d, 420d, 360d, 12d])!, 750d, 0d),
    (placeWidgetMethod.Invoke(null, ["detail", "tl", 0d, 0d, 1920d, 1080d, 420d, 360d, 12d])!, 12d, 0d),
    (placeWidgetMethod.Invoke(null, ["detail", "tr", 0d, 0d, 1920d, 1080d, 420d, 360d, 12d])!, 1488d, 0d),
    (placeWidgetMethod.Invoke(null, ["detail", "bl", 0d, 0d, 1920d, 1080d, 420d, 360d, 12d])!, 12d, 708d),
    (placeWidgetMethod.Invoke(null, ["detail", "br", 0d, 0d, 1920d, 1080d, 420d, 360d, 12d])!, 1488d, 708d),
    (placeWidgetMethod.Invoke(null, ["essential", "br", 0d, 0d, 1920d, 1080d, 420d, 64d, 12d])!, 1488d, 1004d)
];
foreach ((object placement, double expectedLeft, double expectedTop) in placements)
{
    double actualLeft = Convert.ToDouble(RequireProperty(placement.GetType(), "Left", publicInstance).GetValue(placement));
    double actualTop = Convert.ToDouble(RequireProperty(placement.GetType(), "Top", publicInstance).GetValue(placement));
    Assert(Math.Abs(actualLeft - expectedLeft) < 0.01 && Math.Abs(actualTop - expectedTop) < 0.01,
        "All widget modes must honor top-center defaults and the selected screen corners.");
}
object clippedPlacement = placeWidgetMethod.Invoke(null,
    ["detail", "br", 100d, 20d, 300d, 220d, 420d, 360d, 12d])!;
Assert(Convert.ToDouble(RequireProperty(clippedPlacement.GetType(), "Width", publicInstance).GetValue(clippedPlacement)) == 276d &&
       Convert.ToDouble(RequireProperty(clippedPlacement.GetType(), "Height", publicInstance).GetValue(clippedPlacement)) == 196d,
    "Widget placement must clamp medium-layout dimensions to the usable work area.");
MethodInfo normalizeOpacityMethod = RequireMethod(widgetSettingsLogicType!, "NormalizeOpacityPercent", publicStatic);
MethodInfo opacityFromPercentMethod = RequireMethod(widgetSettingsLogicType!, "OpacityFromPercent", publicStatic);
MethodInfo formatOpacityMethod = RequireMethod(widgetSettingsLogicType!, "FormatOpacityPercent", publicStatic);
Assert((int)normalizeOpacityMethod.Invoke(null, [10])! == 30 &&
       (int)normalizeOpacityMethod.Invoke(null, [30])! == 30 &&
       (int)normalizeOpacityMethod.Invoke(null, [73])! == 73 &&
       (int)normalizeOpacityMethod.Invoke(null, [250])! == 100,
    "Widget opacity percentages must clamp to 30..100.");
Assert(Math.Abs((double)opacityFromPercentMethod.Invoke(null, [100])! - 1.0) < 0.0001 &&
       Math.Abs((double)opacityFromPercentMethod.Invoke(null, [50])! - 0.5) < 0.0001 &&
       Math.Abs((double)opacityFromPercentMethod.Invoke(null, [5])! - 0.3) < 0.0001 &&
       (string)formatOpacityMethod.Invoke(null, [50])! == "50%" &&
       (string)formatOpacityMethod.Invoke(null, [5])! == "30%",
    "Widget opacity helpers must convert clamped percentages to brush opacity and readable labels.");
AppSettings opacityDefaults = AppSettings.CreateFreshInstall();
Assert(opacityDefaults.WidgetOpacityPercent == 100 && opacityDefaults.TaskbarWidgetOpacityPercent == 100,
    "Fresh installs must keep desktop and taskbar widgets fully opaque.");
opacityDefaults.WidgetOpacityPercent = 12;
opacityDefaults.TaskbarWidgetOpacityPercent = 300;
opacityDefaults.Normalize();
Assert(opacityDefaults.WidgetOpacityPercent == 30 && opacityDefaults.TaskbarWidgetOpacityPercent == 100,
    "Normalization must clamp saved desktop and taskbar opacity percentages.");
using (JsonDocument opacityJson = JsonDocument.Parse(JsonSerializer.Serialize(opacityDefaults)))
{
    Assert(opacityJson.RootElement.GetProperty("widget_opacity").GetInt32() == 30 &&
           opacityJson.RootElement.GetProperty("taskbar_widget_opacity").GetInt32() == 100,
        "Desktop and taskbar opacity must persist under their approved JSON keys.");
}
Assert(!WidgetGlassLogic.SupportsAcrylic(10, 0, 17133) &&
       WidgetGlassLogic.SupportsAcrylic(10, 0, 17134) &&
       WidgetGlassLogic.SupportsAcrylic(10, 0, 22621),
    "Acrylic glass must require Windows 10 build 17134 or newer.");
Assert(Math.Abs(WidgetGlassLogic.TintOpacityFromPercent(100) - 0.82) < 0.0001 &&
       Math.Abs(WidgetGlassLogic.TintOpacityFromPercent(30) - 0.246) < 0.0001 &&
       Math.Abs(WidgetGlassLogic.TintOpacityFromPercent(5) - 0.246) < 0.0001 &&
       WidgetGlassLogic.BuildGradientColor(0x12, 0x34, 0x56, 1.0) == unchecked((int)0xFF563412) &&
       WidgetGlassLogic.BuildGradientColor(0x12, 0x34, 0x56, 0.5) == unchecked((int)0x80563412),
    "Acrylic tint must cap at 82 percent, clamp the slider, and encode ABGR for the Windows accent policy.");
Assert(WidgetGlassLogic.SupportsDwmRoundedGlass(10, 0, 21999) == false &&
       WidgetGlassLogic.SupportsDwmRoundedGlass(10, 0, 22000) &&
       WidgetGlassLogic.SupportsDwmRoundedGlass(10, 0, 26200) &&
       WidgetGlassLogic.DwmCornerPreferenceFor(2) == 3 &&
       WidgetGlassLogic.DwmCornerPreferenceFor(4) == 3 &&
       WidgetGlassLogic.DwmCornerPreferenceFor(8) == 2 &&
       WidgetGlassLogic.DwmCornerPreferenceFor(14) == 2 &&
       Math.Abs(WidgetGlassLogic.EffectiveCornerRadiusDip(2, true) - 4) < 0.0001 &&
       Math.Abs(WidgetGlassLogic.EffectiveCornerRadiusDip(14, true) - 8) < 0.0001 &&
       Math.Abs(WidgetGlassLogic.EffectiveCornerRadiusDip(14, false) - 14) < 0.0001 &&
       Math.Abs(WidgetGlassLogic.EffectiveCornerRadiusDip(-5, false)) < 0.0001,
    "DWM-rounded Acrylic must require Windows 11 22000+, use the small/regular DWM corner preference, and match the WPF frame radius to the DWM clip radius.");
Assert(ThemeCatalog.Get("classic").CornerRadius == 0 &&
       WidgetGlassLogic.DwmCornerPreferenceFor(0) == 1 &&
       WidgetGlassLogic.DwmCornerPreferenceFor(-5) == 1 &&
       Math.Abs(WidgetGlassLogic.EffectiveCornerRadiusDip(0, true)) < 0.0001,
    "Classic theme's zero corner radius must request DWM donotround so Classic widget frames and taskbar panels keep square corners.");
Assert(typeof(WidgetGlassLogic).GetMethod("ReadableTextBackingOpacity",
           BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) is null &&
       typeof(WidgetGlassLogic).GetMethod("CompositeBackgroundOpacity",
           BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) is null,
    "Widget glass helpers must not add a second text backing layer that shows as a box or duplicate when opacity drops.");
string glassBackdropSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "WidgetGlassBackdrop.cs"));
Assert(glassBackdropSource.Contains("SetWindowCompositionAttribute", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("AccentEnableAcrylicBlurBehind = 4", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("EnableTransparency", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("TryApply", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("Clear", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("DwmSetWindowAttribute", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("TrySetDwmCornerPreference", StringComparison.Ordinal) &&
       !glassBackdropSource.Contains("ApplyRoundedRegion", StringComparison.Ordinal) &&
       !glassBackdropSource.Contains("SetWindowRgn", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("DwmWindowBorderColor", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("DwmColorNone", StringComparison.Ordinal) &&
       glassBackdropSource.Contains("TryClearDwmBorder", StringComparison.Ordinal),
    "The Acrylic backdrop helper must call SetWindowCompositionAttribute, respect Windows transparency, clip rounded corners through DWM rounding, clear the DWM border around taskbar glass, and support clearing; SetWindowRgn does not clip Acrylic.");
Assert(widgetSource.Contains("WidgetGlassBackdrop.TryApply", StringComparison.Ordinal) &&
       widgetSource.Contains("WidgetGlassBackdrop.Clear", StringComparison.Ordinal) &&
       widgetSource.Contains("WidgetGlassBackdrop.TrySetDwmCornerPreference", StringComparison.Ordinal) &&
       widgetSource.Contains("AllowsTransparency = !_dwmRoundedGlass;", StringComparison.Ordinal) &&
       widgetSource.Contains("WindowChrome.SetWindowChrome", StringComparison.Ordinal) &&
       widgetSource.Contains("EffectiveCornerRadiusDip", StringComparison.Ordinal) &&
       widgetSource.Contains("ShowWindow(handle, SwHide);", StringComparison.Ordinal) &&
       widgetSource.Contains("ShowWindow(handle, SwShowNoActivate);", StringComparison.Ordinal) &&
       widgetSource.Contains("_dwmRoundedGlass && IsVisible && !_autoHidden && handle != IntPtr.Zero", StringComparison.Ordinal) &&
       !widgetSource.Contains("ApplyRoundedRegion", StringComparison.Ordinal) &&
       !widgetSource.Contains("ApplyWindowRegion", StringComparison.Ordinal) &&
       widgetSource.Contains("_taskbarDashboard\n        ? WidgetSettingsLogic.NormalizeOpacityPercent(_previewOpacityPercent ?? _settings.TaskbarWidgetOpacityPercent)", StringComparison.Ordinal) &&
       widgetSource.Contains("ApplyTaskbarOpacityPreview", StringComparison.Ordinal) &&
       widgetSource.Contains("Opacity = _autoHidden && !_dwmRoundedGlass ? 0 : 1;", StringComparison.Ordinal) &&
       !widgetSource.Contains("_textBacking", StringComparison.Ordinal) &&
       widgetSource.Contains("_frame.Child = IsDetailMode", StringComparison.Ordinal) &&
       widgetSource.Contains("Content = _frame;", StringComparison.Ordinal) &&
       !widgetSource.Contains("new ScrollViewer { Content = _frame", StringComparison.Ordinal) &&
       !widgetSource.Contains("WidgetSettingsLogic.OpacityFromPercent(WidgetOpacityPercent)", StringComparison.Ordinal),
    "Desktop widgets must use DWM-rounded Acrylic on Windows 11, fall back to the WPF rounded translucent frame elsewhere, keep text and window opaque, and fade a single background layer without a second box.");
Assert(widgetSource.Contains("_frame.Child = IsDetailMode\n            ? new ScrollViewer", StringComparison.Ordinal) &&
       widgetSource.Contains("Content = host,", StringComparison.Ordinal) &&
       widgetSource.Contains("Content = _frame;", StringComparison.Ordinal),
    "Desktop detail widgets and the taskbar dashboard must share the same framed ScrollViewer scaffold, so their layout matches and the bottom border stays on the window edge.");
Assert(widgetSource.Contains("WidgetGlassBackdrop.TryClearDwmBorder(handle);", StringComparison.Ordinal) &&
       widgetSource.Contains("private void ApplyDwmCornerPreference(IntPtr handle)\n    {\n        if (!_dwmRoundedGlass || handle == IntPtr.Zero) return;\n        WidgetGlassBackdrop.TryClearDwmBorder(handle);", StringComparison.Ordinal),
    "Both desktop widgets and the taskbar dashboard must clear the DWM-drawn border whenever DWM-rounded Acrylic frame attributes are applied.");
Assert(widgetSource.Contains("IsVisible && !_autoHidden && handle != IntPtr.Zero", StringComparison.Ordinal) &&
       widgetSource.Contains("ApplyAutoHideVisualState()\n    {\n        ApplyOpacityAndBackdrop();", StringComparison.Ordinal) &&
       widgetSource.Contains("ShowWindow(handle, SwHide);", StringComparison.Ordinal) &&
       widgetSource.Contains("ShowWindow(handle, SwShowNoActivate);", StringComparison.Ordinal),
    "Desktop widget auto-hide must hide the native DWM Acrylic window and restore it on reveal, so no rectangular blur stays behind.");
Assert(widgetSource.Contains("Topmost = !_taskbarDashboard && alwaysOnTop;", StringComparison.Ordinal) &&
       !widgetSource.Contains("!IsDetailMode && alwaysOnTop", StringComparison.Ordinal) &&
       widgetSource.Contains("WidgetWindowMessage", StringComparison.Ordinal) &&
       widgetSource.Contains("return new IntPtr(HtTransparent);", StringComparison.Ordinal) &&
       codeBehind.Contains("WidgetAlwaysOnTopCheckBox.IsEnabled = true;", StringComparison.Ordinal) &&
       !codeBehind.Contains("WidgetAlwaysOnTopCheckBox.IsEnabled = !isDetailMode", StringComparison.Ordinal),
    "Desktop widgets must allow always-on-top in Detail mode and route click-through with HTTRANSPARENT so non-layered DWM glass windows stop dragging and pass clicks through.");
string glassAppSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App.xaml.cs"));
Assert(glassAppSource.Contains("_taskbarWidget?.ApplyTaskbarOpacityPreview(normalizedOpacity);", StringComparison.Ordinal) &&
       glassAppSource.Contains("_taskbarWidget?.ApplyTaskbarOpacityPreview(EffectiveTaskbarWidgetOpacityPercent);", StringComparison.Ordinal),
    "Appearance preview and taskbar synchronization must push the effective opacity to the taskbar dashboard.");
string panelVisualSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TaskbarPanelContentVisual.cs"));
string embeddedSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TaskbarEmbeddedHostRenderer.cs"));
Assert(panelVisualSource.Contains("SetBackdropActive", StringComparison.Ordinal) &&
       panelVisualSource.Contains("_backdropActive ? HitTestSafeTransparentBrush", StringComparison.Ordinal) &&
       panelVisualSource.Contains("Color.FromArgb(1, 0, 0, 0)", StringComparison.Ordinal) &&
       !panelVisualSource.Contains("_textBacking", StringComparison.Ordinal) &&
       embeddedSource.Contains("WidgetGlassBackdrop.TryApply", StringComparison.Ordinal),
    "Taskbar visuals must use a hit-test-safe transparent brush when Acrylic is active, fall back to the alpha brush when it fails, and fade one background layer without duplicates.");
string taskbarPanelSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TaskbarCountdownPanel.cs"));
Assert(panelVisualSource.Contains("EffectiveCornerRadiusDip", StringComparison.Ordinal) &&
       panelVisualSource.Contains("_dwmRoundedGlass", StringComparison.Ordinal) &&
       taskbarPanelSource.Contains("SetBackdropActive(active, dwmRoundedGlass)", StringComparison.Ordinal),
    "Taskbar Acrylic overlay must match the WPF border radius to the DWM rounded clip so the border stays the same thickness around corners.");
Assert(panelVisualSource.Contains("RefreshTheme", StringComparison.Ordinal) &&
       embeddedSource.Contains("RefreshTheme", StringComparison.Ordinal) &&
       embeddedSource.Contains("WidgetGlassBackdrop.TrySetDwmCornerPreference", StringComparison.Ordinal) &&
       taskbarPanelSource.Contains("TryClearDwmBorder", StringComparison.Ordinal) &&
       taskbarPanelSource.Contains("_backdropCornerPreference", StringComparison.Ordinal) &&
       taskbarPanelSource.Contains("void RefreshTheme()", StringComparison.Ordinal) &&
       glassAppSource.Contains("_taskbarPanel?.RefreshTheme();", StringComparison.Ordinal),
    "Taskbar theme refresh must reapply WPF theme colors, DWM corner preference, and the DWM border state on both renderers.");
Assert(glassAppSource.Contains("_taskbarPanel?.RefreshTheme();", StringComparison.Ordinal) &&
       glassAppSource.Contains("_taskbarPanel.RefreshTheme();", StringComparison.Ordinal),
    "Theme preview and widget synchronization must explicitly refresh the taskbar renderer theme.");
Assert(widgetSource.Contains("WsExTopmost", StringComparison.Ordinal) &&
       widgetSource.Contains("EnsureNativeTopmost", StringComparison.Ordinal) &&
       widgetSource.Contains("SwpNoMove", StringComparison.Ordinal) &&
       widgetSource.Contains("SwpNoSize", StringComparison.Ordinal) &&
       widgetSource.Contains("RefreshClockAndCountdown();", StringComparison.Ordinal) &&
       widgetSource.Contains("SetAutoHidden(bool hidden)", StringComparison.Ordinal),
    "The desktop widget must reassert native WS_EX_TOPMOST when Windows drops it and restart auto-contrast sampling after reveal.");
Assert(!widgetSource.Contains("if (!IsVisible || _autoHidden ||\n            WidgetTextColorLogic.NormalizeMode(EffectiveTextMode) != WidgetTextColorLogic.ModeAuto)\n        {\n            _contrastTimer.Stop();", StringComparison.Ordinal) &&
       widgetSource.Contains("if (IsVisible && !_autoHidden &&", StringComparison.Ordinal),
    "Auto-contrast refresh must not stop its timer solely because the widget is auto-hidden; the timer must restart when the widget is revealed.");
string taskbarHostRendererSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TaskbarHostRenderer.cs"));
Assert(!taskbarHostRendererSource.Contains("TaskbarStructureWatch", StringComparison.Ordinal) &&
       !taskbarPanelSource.Contains("TaskbarStructureWatch", StringComparison.Ordinal) &&
       !embeddedSource.Contains("TaskbarStructureWatch", StringComparison.Ordinal),
    "Taskbar renderers must not install a UIA structure watch; its client event thread deadlocked with WPF AutomationPeer layout events during renderer switches.");
// fix42: Responsive small native taskbar widget. It alternates every 5 seconds between the
// next prayer clock and the countdown; horizontal uses one line, vertical stacks the fields.
DateTime phaseBase = new(2026, 12, 24, 11, 52, 0);
Assert(TaskbarSmallWidgetLogic.PhaseSeconds == 5 &&
       !TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(0)) &&
       !TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(4)) &&
       TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(5)) &&
       TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(9)) &&
       !TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(10)) &&
       TaskbarSmallWidgetLogic.ShowPrayerTime(phaseBase.AddSeconds(15)),
    "Small taskbar widget must alternate countdown and prayer time every five seconds.");
Assert(TaskbarSmallWidgetLogic.FormatHorizontal(true, "11:52", "06:19:56") == "11:52" &&
       TaskbarSmallWidgetLogic.FormatHorizontal(false, "11:52", "06:19:56") == "06:19:56" &&
       TaskbarSmallWidgetLogic.FormatVertical(true, "11:52", "06:19:56") == "11\n··\n52" &&
       TaskbarSmallWidgetLogic.FormatVertical(false, "11:52", "06:19:56") == "06\n··\n19\n··\n56" &&
       TaskbarSmallWidgetLogic.FormatVertical(false, "--:--", "--:--:--") == "--\n··\n--\n··\n--",
    "Small taskbar widget must format horizontal prayer time/countdown and vertical HH/··/MM/··/SS lines with a lying colon separator.");
Assert(panelVisualSource.Contains("Mini", StringComparison.Ordinal) &&
       panelVisualSource.Contains("ShowPrayerTime", StringComparison.Ordinal) &&
       panelVisualSource.Contains("TaskbarSmallWidgetLogic.FormatVertical", StringComparison.Ordinal) &&
       panelVisualSource.Contains("TaskbarSmallWidgetLogic.FormatHorizontal", StringComparison.Ordinal) &&
       panelVisualSource.Contains("Visibility.Collapsed", StringComparison.Ordinal),
    "Taskbar panel visual must render the one-line/stacked mini mode with hidden prayer label and alternating content.");
PrayerCountdown? nextPrayer = PrayerUiLogic.NextPrayerAfter(
    new DateTime(2026, 5, 1, 19, 30, 0), _ => countdownSchedule);
Assert(nextPrayer is { PrayerLabel: "Subuh", Remaining: var remaining } && remaining == TimeSpan.FromHours(8.5) &&
       PrayerUiLogic.FormatCountdown(remaining) == "08:30:00",
    "The countdown must skip Sunrise/Dhuha and roll forward to the next mandatory prayer.");
string locationService = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "DeviceLocationService.cs"));
Assert(locationService.Contains("Geolocator.RequestAccessAsync", StringComparison.Ordinal) &&
       locationService.Contains("PositionSource", StringComparison.Ordinal),
    "Device location must request Windows permission and report the actual platform source.");
int locationMethodStart = locationService.IndexOf("public async Task<DeviceLocationResult> DetectAsync", StringComparison.Ordinal);
int locationRequest = locationService.IndexOf("Geolocator.RequestAccessAsync", locationMethodStart, StringComparison.Ordinal);
int locationTry = locationService.IndexOf("try", locationMethodStart, StringComparison.Ordinal);
Assert(locationMethodStart >= 0 && locationTry > locationMethodStart && locationRequest > locationTry &&
       locationService.Contains("catch (TimeoutException)", StringComparison.Ordinal) &&
       locationService.Contains("catch (OperationCanceledException)", StringComparison.Ordinal) &&
       locationService.Contains("DeviceLocationStatus.PermissionDenied", StringComparison.Ordinal),
    "Permission requests and position reads must map timeouts/cancellation and denied access to explicit statuses.");
int gpsHandlerStart = codeBehind.IndexOf("private async void DetectGpsLocation_Click", StringComparison.Ordinal);
int gpsHandlerEnd = codeBehind.IndexOf("private static string DescribeLocationProvider", gpsHandlerStart, StringComparison.Ordinal);
Assert(gpsHandlerStart >= 0 && gpsHandlerEnd > gpsHandlerStart &&
       codeBehind[gpsHandlerStart..gpsHandlerEnd].Contains("DeviceLocationLogic.FormatLocalLocationName", StringComparison.Ordinal) &&
       (codeBehind[gpsHandlerStart..gpsHandlerEnd].Contains("GeoTimeZone.TimeZoneLookup.GetTimeZone", StringComparison.Ordinal) ||
        codeBehind[gpsHandlerStart..gpsHandlerEnd].Contains("LocationDefaults.ResolveTimeZoneForCoordinates", StringComparison.Ordinal)),
    "GPS detection must update the local source/coordinate label and map timezone offline from coordinates.");
Assert(codeBehind.Contains("TodayRing-", StringComparison.Ordinal) &&
       codeBehind.Contains("HijriTodayRing-", StringComparison.Ordinal),
    "Today's date must receive a distinct marker in both Gregorian and Hijri calendars.");
Assert(codeBehind.Contains("PrayerUiLogic.PresentationFor", StringComparison.Ordinal),
    "The overview schedule must use the tested prayer-specific icon/color presentation.");

var positions = PrayerUiLogic.ColumnFirstPositions(7, 2);
var expectedPositions = new[]
{
    new GridCellPosition(0, 0), new GridCellPosition(0, 1), new GridCellPosition(0, 2),
    new GridCellPosition(0, 3), new GridCellPosition(1, 0), new GridCellPosition(1, 1),
    new GridCellPosition(1, 2)
};
Assert(positions.SequenceEqual(expectedPositions), "The two-column settings preview must fill its first column top-to-bottom before column two.");
Assert(WidgetLifecycleLogic.ForSettingsChange(false, false) == WidgetVisibilityAction.None &&
       WidgetLifecycleLogic.ForSettingsChange(false, true) == WidgetVisibilityAction.Show &&
       WidgetLifecycleLogic.ForSettingsChange(true, false) == WidgetVisibilityAction.Hide &&
       WidgetLifecycleLogic.ForSettingsChange(true, true) == WidgetVisibilityAction.None,
    "Widget visibility must change only when the saved enabled setting changes.");
string appSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App.xaml.cs"));
Assert(appSource.Contains("onlyOpacityChanged", StringComparison.Ordinal) &&
       appSource.Contains("_taskbarPanel.SetOpacityPercent(normalizedOpacity);\n            _taskbarWidget?.ApplyTaskbarOpacityPreview(normalizedOpacity);\n            return;", StringComparison.Ordinal),
    "Opacity-only slider previews must bypass full widget mirror enumeration and taskbar schedule refresh.");
Assert(appSource.Contains("new AutoLockScheduler(Settings)", StringComparison.Ordinal) &&
       appSource.Contains("_autoLock?.Refresh()", StringComparison.Ordinal) &&
       appSource.Contains("_autoLock?.Dispose()", StringComparison.Ordinal),
    "The separate auto-lock scheduler must start, refresh, and stop with the app lifecycle.");
Assert(appSource.Contains("WidgetLifecycleLogic.ForSettingsChange", StringComparison.Ordinal) &&
       appSource.Contains("ShowWidget();", StringComparison.Ordinal) &&
       appSource.Contains("_widget?.Hide();", StringComparison.Ordinal),
    "Saving widget settings must create/show it when enabled and hide it when disabled.");
Assert(appSource.Split("ThemeManager.Apply(this, Settings.ThemeId)", StringSplitOptions.None).Length >= 3 &&
       appSource.Contains("ApplyThemePreview(string themeId)", StringComparison.Ordinal) &&
       System.Text.RegularExpressions.Regex.IsMatch(appSource, @"\b\w+\.RestoreSavedSettingsPreview\(\);") &&
       codeBehind.Contains("internal void RestoreSavedSettingsPreview()", StringComparison.Ordinal) &&
       codeBehind.Contains("RestoreWidgetAppearancePreview();", StringComparison.Ordinal) &&
       codeBehind.Contains("ThemeBox_SelectionChanged", StringComparison.Ordinal) &&
       codeBehind.Contains("_applyThemePreview(themeId)", StringComparison.Ordinal) &&
       codeBehind.Contains("RestoreSavedThemePreview();", StringComparison.Ordinal) &&
       appSource.Contains("_widget?.RefreshSchedule()", StringComparison.Ordinal) &&
       codeBehind.Contains("RefreshCalendarViews();", StringComparison.Ordinal),
    "Theme preview must update dependent views and restore the saved palette on Cancel, close, and tray reopen.");

string[] prayerKeys = ["Fajr", "Sunrise", "Dhuha", "Dhuhr", "Asr", "Maghrib", "Isha"];
var presentations = prayerKeys.Select(PrayerUiLogic.PresentationFor).ToArray();
Assert(presentations.Select(p => p.Foreground).Distinct(StringComparer.OrdinalIgnoreCase).Count() == prayerKeys.Length,
    "Each schedule entry must have its own color.");
Assert(presentations[0].IconKind == PrayerIconKind.Moon && presentations[6].IconKind == PrayerIconKind.Moon,
    "Fajr and Isha must use the moon icon.");
Assert(presentations.Skip(1).Take(5).All(p => p.IconKind == PrayerIconKind.Sun),
    "Sunrise through Maghrib must use the sun icon.");
Assert(presentations.Select(p => p.AccessibleDescription).All(s => !string.IsNullOrWhiteSpace(s)),
    "Every icon needs an accessible description.");

var today = new DateTime(2026, 10, 19);
var todayMarker = PrayerUiLogic.CalendarMarkerFor(today, today, isSelected: false, isHoliday: false);
Assert(todayMarker.IsToday && todayMarker.BorderThickness >= 3 && todayMarker.Border == "#0067B8",
    "Today must have a prominent blue ring even when it is not selected.");
var selectedMarker = PrayerUiLogic.CalendarMarkerFor(today.AddDays(1), today, isSelected: true, isHoliday: false);
Assert(!selectedMarker.IsToday && selectedMarker.IsSelected && selectedMarker.BorderThickness >= 2,
    "Selected dates must remain visually distinct from today.");
var ordinaryMarker = PrayerUiLogic.CalendarMarkerFor(today.AddDays(2), today, isSelected: false, isHoliday: false);
Assert(!ordinaryMarker.IsToday && ordinaryMarker.BorderThickness == 1,
    "Ordinary dates must retain a quiet baseline style.");

DateTime locationLocalNow = new(2026, 10, 19, 23, 55, 0);
Assert(PrayerUiLogic.PrayerScheduleDate(locationLocalNow) == new DateTime(2026, 10, 19),
    "Prayer times must be calculated for the location's actual date.");

WidgetMarqueeContentSmoke.VerifyOfflineHadithContent(countdownSchedule);
Console.WriteLine("PASS: layout grouping/scrolling, widget setting lifecycle, countdown, GPS status handling, safe lock-screen gate, startup registration, calendar markers, and presentation logic.");
