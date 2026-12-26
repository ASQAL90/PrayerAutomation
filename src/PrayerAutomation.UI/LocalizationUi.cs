using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrayerAutomation.UI;

/// <summary>
/// Applies the active language to live WPF text without editing every XAML literal.
/// Static text set in XAML or code is remembered as the Indonesian source and re-translated
/// whenever the language changes; data-bound values are left untouched.
/// </summary>
internal static class LocalizationUi
{
    private sealed class ElementState
    {
        public HashSet<DependencyProperty> Tracked { get; } = [];
        public Dictionary<DependencyProperty, string> Sources { get; } = [];
        public Dictionary<DependencyProperty, string> Applied { get; } = [];
        // DependencyPropertyDescriptor holds the value-changed subscription; keep it rooted
        // for the lifetime of the element or the handler is lost after garbage collection.
        public List<DependencyPropertyDescriptor> Descriptors { get; } = [];
        public bool Applying { get; set; }
    }

    private static readonly ConditionalWeakTable<DependencyObject, ElementState> States = new();
    private static readonly object InitSync = new();
    private static bool _initialized;
    private static readonly Dictionary<(string Code, string Flag), ImageSource> FlagCache = [];

    /// <summary>Installs class handlers and subscribes to language changes; safe to call repeatedly.</summary>
    internal static void Initialize()
    {
        lock (InitSync)
        {
            if (_initialized) return;
            _initialized = true;
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnFrameworkElementLoaded), handledEventsToo: true);
            EventManager.RegisterClassHandler(typeof(TabControl), Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler(OnTabSelectionChanged), handledEventsToo: true);
            LocalizationService.LanguageChanged += OnLanguageChanged;
            // Loaded/tab-change tracking plus value-changed descriptors cover live UI updates.
            // A periodic full-tree poll was removed because it blocked scrolling and tab switches.
        }
    }

    private static void OnFrameworkElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window)
        {
            // Some tab and ScrollViewer children never raise their own Loaded event. Reconcile the
            // complete logical tree once when a window loads; there is no periodic polling.
            ReconcileElement(window);
            return;
        }
        if (sender is FrameworkElement element) TrackAndTranslate(element);
    }

    private static void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabControl tab || !ReferenceEquals(e.Source, tab) || !tab.IsLoaded) return;
        if (tab.SelectedItem is TabItem item) ReconcileElement(item);
    }

    private static void ReconcileElement(DependencyObject root)
    {
        if (root is FrameworkElement framework)
        {
            ElementState? state = TrackFrameworkElement(framework);
            if (state is not null && !state.Applying) ApplyAllTracked(framework, state, fromSources: false);
        }
        else if (root is Run run)
        {
            ElementState state = GetState(run);
            Track(run, Run.TextProperty, state);
            if (!state.Applying) ApplyAllTracked(run, state, fromSources: false);
        }
        object[] children;
        try { children = LogicalTreeHelper.GetChildren(root).Cast<object>().ToArray(); }
        catch (InvalidOperationException) { return; }
        foreach (object? child in children)
            if (child is DependencyObject dependency) ReconcileElement(dependency);
    }

    private static ElementState GetState(DependencyObject element) => States.GetValue(element, _ => new ElementState());

    private static void TrackAndTranslate(FrameworkElement element)
    {
        ElementState state = TrackFrameworkElement(element);
        if (state is null) return;
        ApplyAllTracked(element, state, fromSources: false);
    }

    private static ElementState? TrackFrameworkElement(FrameworkElement element)
    {
        ElementState state = GetState(element);
        switch (element)
        {
            case TextBlock textBlock:
                Track(textBlock, TextBlock.TextProperty, state);
                TrackInlines(textBlock.Inlines);
                break;
            case AccessText accessText:
                Track(accessText, AccessText.TextProperty, state);
                break;
            case Window window:
                Track(window, Window.TitleProperty, state);
                TrackInlinesFromLogicalTree(window);
                break;
            case HeaderedContentControl headeredContent:
                Track(headeredContent, HeaderedContentControl.HeaderProperty, state);
                break;
            case HeaderedItemsControl headeredItems:
                Track(headeredItems, HeaderedItemsControl.HeaderProperty, state);
                break;
            case ContentControl contentControl:
                Track(contentControl, ContentControl.ContentProperty, state);
                break;
        }
        Track(element, ToolTipService.ToolTipProperty, state);
        Track(element, System.Windows.Automation.AutomationProperties.NameProperty, state);
        return element is TextBoxBase or PasswordBox ? null : state;
    }

    private static void TrackInlinesFromLogicalTree(DependencyObject root)
    {
        object[] children;
        try { children = LogicalTreeHelper.GetChildren(root).Cast<object>().ToArray(); }
        catch (InvalidOperationException) { return; }
        foreach (object? child in children)
        {
            if (child is TextBlock textBlock) TrackInlines(textBlock.Inlines);
            else if (child is DependencyObject dependency) TrackInlinesFromLogicalTree(dependency);
        }
    }

    private static void TrackInlines(InlineCollection inlines)
    {
        Inline[] snapshot;
        try { snapshot = inlines.Cast<Inline>().ToArray(); }
        catch (InvalidOperationException) { return; }
        foreach (Inline inline in snapshot)
        {
            if (inline is Run run)
            {
                ElementState runState = GetState(run);
                Track(run, Run.TextProperty, runState);
                ApplyAllTracked(run, runState, fromSources: false);
            }
            else if (inline is Span span)
            {
                TrackInlines(span.Inlines);
            }
        }
    }

    private static void Track(DependencyObject element, DependencyProperty property, ElementState state)
    {
        if (!state.Tracked.Add(property)) return;
        DependencyPropertyDescriptor? descriptor = DependencyPropertyDescriptor.FromProperty(property, element.GetType());
        if (descriptor is null) return;
        state.Descriptors.Add(descriptor);
        descriptor.AddValueChanged(element, OnValueChanged);
    }

    private static void OnValueChanged(object? sender, EventArgs e)
    {
        if (sender is not DependencyObject element) return;
        ElementState state = GetState(element);
        if (state.Applying) return;
        foreach (DependencyProperty property in state.Tracked.ToArray())
        {
            if (IsDataBound(element, property)) continue;
            if (!TryGetString(element, property, out string? value)) continue;
            if (state.Applied.TryGetValue(property, out string? applied) && string.Equals(value, applied, StringComparison.Ordinal))
                continue;
            string source = value;
            state.Sources[property] = source;
            string translated = LocalizationService.T(source);
            if (string.Equals(translated, source, StringComparison.Ordinal))
            {
                state.Applied.Remove(property);
                continue;
            }
            ApplyValue(element, property, translated, state);
        }
    }

    private static void ApplyAllTracked(DependencyObject element, ElementState state, bool fromSources)
    {
        foreach (DependencyProperty property in state.Tracked.ToArray())
        {
            if (IsDataBound(element, property)) continue;
            if (fromSources)
            {
                if (!state.Sources.TryGetValue(property, out string? source)) continue;
                string translated = LocalizationService.T(source);
                if (TryGetString(element, property, out string? currentValue) && string.Equals(currentValue, translated, StringComparison.Ordinal)) continue;
                if (string.Equals(translated, source, StringComparison.Ordinal))
                {
                    state.Applied.Remove(property);
                    ApplyRawValue(element, property, source, state);
                    continue;
                }
                ApplyValue(element, property, translated, state);
            }
            else
            {
                if (!TryGetString(element, property, out string? value)) continue;
                if (state.Applied.TryGetValue(property, out string? applied) && string.Equals(value, applied, StringComparison.Ordinal))
                {
                    // Already translated; retain the saved source and ensure it matches the active language.
                    if (state.Sources.TryGetValue(property, out string? savedSource))
                    {
                        string translated = LocalizationService.T(savedSource);
                        if (!string.Equals(translated, value, StringComparison.Ordinal))
                        {
                            if (string.Equals(translated, savedSource, StringComparison.Ordinal))
                            {
                                state.Applied.Remove(property);
                                ApplyRawValue(element, property, savedSource, state);
                            }
                            else ApplyValue(element, property, translated, state);
                        }
                    }
                    continue;
                }
                // A code assignment may already be the active translation of a known source.
                string? source = FindSourceForTranslation(value);
                if (source is null)
                {
                    state.Sources[property] = value;
                    string translated = LocalizationService.T(value);
                    if (string.Equals(translated, value, StringComparison.Ordinal))
                    {
                        state.Applied.Remove(property);
                        continue;
                    }
                    ApplyValue(element, property, translated, state);
                }
                else
                {
                    state.Sources[property] = source;
                    string translated = LocalizationService.T(source);
                    if (string.Equals(translated, value, StringComparison.Ordinal))
                    {
                        state.Applied[property] = value;
                        continue;
                    }
                    ApplyValue(element, property, translated, state);
                }
            }
        }
    }

    private static string? FindSourceForTranslation(string value) =>
        LocalizationService.FindSourceForTranslation(value);

    private static void ApplyValue(DependencyObject element, DependencyProperty property, string translated, ElementState state)
    {
        state.Applying = true;
        try
        {
            element.SetValue(property, translated);
            state.Applied[property] = translated;
        }
        finally
        {
            state.Applying = false;
        }
    }

    private static void ApplyRawValue(DependencyObject element, DependencyProperty property, string value, ElementState state)
    {
        state.Applying = true;
        try { element.SetValue(property, value); }
        finally { state.Applying = false; }
    }

    private static bool IsDataBound(DependencyObject element, DependencyProperty property) =>
        BindingOperations.IsDataBound(element, property);

    private static bool TryGetString(DependencyObject element, DependencyProperty property, out string value)
    {
        if (element.GetValue(property) is string text)
        {
            value = text;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static void OnLanguageChanged()
    {
        Application? app = Application.Current;
        if (app is null) return;
        void Apply()
        {
            if (app.Windows is null) return;
            var windows = new List<Window>();
            foreach (Window window in app.Windows) windows.Add(window);
            foreach (Window window in windows)
            {
                try { WalkAndApply(window); }
                catch (Exception ex) when (ex is InvalidOperationException or InvalidCastException)
                {
                    AppLogger.Write("localization.ui-refresh", ex);
                }
            }
        }
        if (app.Dispatcher.CheckAccess()) Apply();
        else app.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, Apply);
    }

    private static void WalkAndApply(DependencyObject root)
    {
        ApplyStored(root);
        object[] children;
        try { children = LogicalTreeHelper.GetChildren(root).Cast<object>().ToArray(); }
        catch (InvalidOperationException) { return; }
        foreach (object? child in children)
        {
            if (child is DependencyObject dependency) WalkAndApply(dependency);
        }
    }

    private static void ApplyStored(DependencyObject element)
    {
        if (!States.TryGetValue(element, out ElementState? state)) return;
        ApplyAllTracked(element, state, fromSources: true);
    }

    /// <summary>Loads a round flag image for a built-in or installed language.</summary>
    internal static ImageSource? GetFlagImage(LanguageOption option)
    {
        string key = option.IsBuiltIn ? "builtin:" + option.FlagFileName : "pack:" + (option.FlagPath ?? option.Code);
        if (FlagCache.TryGetValue((option.Code, key), out ImageSource? cached)) return cached;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            if (option.IsBuiltIn)
                image.UriSource = new Uri("pack://application:,,,/Localization/flags/" + option.FlagFileName, UriKind.Absolute);
            else if (option.FlagPath is not null && System.IO.File.Exists(option.FlagPath))
                image.UriSource = new Uri(option.FlagPath, UriKind.Absolute);
            else
                return null;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            FlagCache[(option.Code, key)] = image;
            return image;
        }
        catch (Exception ex) when (ex is UriFormatException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
