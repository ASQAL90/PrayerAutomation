using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace PrayerAutomation.UI;

/// <summary>Per-phase timings recorded while one taskbar layout capture runs.</summary>
internal readonly record struct TaskbarCaptureTimings(
    long NativeMs,
    long ToolbarMs,
    long UiaMs,
    TaskbarAutomationProbeStatus UiaStatus,
    long PixelGrabMs,
    long DetectMs,
    long EventToCaptureMs,
    long ApplyDelayMs)
{
    /// <summary>Returns the timings with the event-to-capture delay filled in.</summary>
    /// <param name="eventToCaptureMs">Wait between the first pending layout event and the capture start.</param>
    /// <returns>Updated timings.</returns>
    internal TaskbarCaptureTimings WithEventToCapture(long eventToCaptureMs) =>
        this with { EventToCaptureMs = eventToCaptureMs };

    /// <summary>Returns the timings with the capture-to-apply delay filled in.</summary>
    /// <param name="applyDelayMs">Delay between capture completion and applying the snapshot.</param>
    /// <returns>Updated timings.</returns>
    internal TaskbarCaptureTimings WithApplyDelay(long applyDelayMs) =>
        this with { ApplyDelayMs = applyDelayMs };
}

/// <summary>Process and managed memory counters read for memory.snapshot diagnostics.</summary>
internal readonly record struct TaskbarMemorySample(
    long WorkingSetBytes,
    long PrivateBytes,
    long ManagedHeapBytes,
    long GcHeapBytes,
    int Gen0,
    int Gen1,
    int Gen2);

/// <summary>Reads memory counters without forcing a garbage collection.</summary>
internal static class TaskbarMemoryTelemetry
{
    /// <summary>Reads process working set, private bytes, managed heap, GC heap, and collection counts.</summary>
    /// <returns>A point-in-time memory sample.</returns>
    internal static TaskbarMemorySample Read()
    {
        long workingSet = 0, privateBytes = 0, managedHeap = 0, gcHeap = 0;
        try
        {
            using Process process = Process.GetCurrentProcess();
            workingSet = process.WorkingSet64;
            privateBytes = process.PrivateMemorySize64;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }
        try { managedHeap = GC.GetTotalMemory(forceFullCollection: false); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { }
        try { gcHeap = GC.GetGCMemoryInfo().HeapSizeBytes; }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { }
        try
        {
            return new TaskbarMemorySample(workingSet, privateBytes, managedHeap, gcHeap,
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return new TaskbarMemorySample(workingSet, privateBytes, managedHeap, gcHeap, 0, 0, 0);
        }
    }
}

/// <summary>One rate-limited window of taskbar UI thread timings.</summary>
internal readonly record struct TaskbarUiTimingSample(
    long Ticks,
    long SynchronizeMs,
    long ContentMs,
    long ApplyMs,
    long ArrangeMs,
    long WinEventCallbacks,
    long WinEventMs);

/// <summary>Aggregates UI thread timings without storing individual events.</summary>
internal sealed class TaskbarUiTimingAccumulator
{
    private long _ticks;
    private long _winEventCallbacks;
    private double _synchronizeMs, _contentMs, _applyMs, _arrangeMs, _winEventMs;

    /// <summary>Records one panel tick with its synchronization, content, and apply durations.</summary>
    /// <param name="synchronize">Time spent discovering and reconciling hosts.</param>
    /// <param name="content">Time spent computing shared content.</param>
    /// <param name="apply">Time spent applying shared content to renderers.</param>
    internal void RecordTick(TimeSpan synchronize, TimeSpan content, TimeSpan apply)
    {
        _ticks++;
        _synchronizeMs += PositiveMilliseconds(synchronize);
        _contentMs += PositiveMilliseconds(content);
        _applyMs += PositiveMilliseconds(apply);
    }

    /// <summary>Records one content/layout application duration.</summary>
    /// <param name="apply">Elapsed time for one visual content application.</param>
    internal void RecordApply(TimeSpan apply) => _applyMs += PositiveMilliseconds(apply);

    /// <summary>Records one visual measure/arrange duration.</summary>
    /// <param name="arrange">Elapsed time for one arrange call.</param>
    internal void RecordArrange(TimeSpan arrange) => _arrangeMs += PositiveMilliseconds(arrange);

    /// <summary>Records one WinEvent callback and its handler duration.</summary>
    /// <param name="duration">Elapsed time inside the callback handler.</param>
    internal void RecordWinEvent(TimeSpan duration)
    {
        _winEventCallbacks++;
        _winEventMs += PositiveMilliseconds(duration);
    }

    /// <summary>Returns the aggregated window and resets the accumulator for the next window.</summary>
    /// <returns>The accumulated sample.</returns>
    internal TaskbarUiTimingSample Take()
    {
        var sample = new TaskbarUiTimingSample(
            _ticks,
            Round(_synchronizeMs),
            Round(_contentMs),
            Round(_applyMs),
            Round(_arrangeMs),
            _winEventCallbacks,
            Round(_winEventMs));
        _ticks = 0;
        _winEventCallbacks = 0;
        _synchronizeMs = _contentMs = _applyMs = _arrangeMs = _winEventMs = 0;
        return sample;
    }

    private static double PositiveMilliseconds(TimeSpan value) => Math.Max(0, value.TotalMilliseconds);

    private static long Round(double milliseconds) =>
        (long)Math.Round(Math.Max(0, milliseconds), MidpointRounding.AwayFromZero);
}

/// <summary>Normalized visual content compared before touching WPF elements.</summary>
/// <param name="IsAvailable">Whether a schedule is available.</param>
/// <param name="PrayerText">Formatted prayer label line.</param>
/// <param name="CountdownText">Formatted countdown text.</param>
/// <param name="IconKey">Prayer icon key, or an empty string when unavailable.</param>
/// <param name="IconDescription">Accessible description for the icon.</param>
/// <param name="RootDescription">Accessible name for the panel root.</param>
/// <param name="ThemeId">Active theme identifier.</param>
internal readonly record struct TaskbarVisualKey(
    bool IsAvailable,
    string PrayerText,
    string CountdownText,
    string IconKey,
    string IconDescription,
    string RootDescription,
    string ThemeId);

/// <summary>Tracks layout and content changes so idle ticks avoid redundant WPF work.</summary>
internal sealed class TaskbarPanelVisualState
{
    private bool _layoutConfigured;
    private bool _vertical;
    private bool _compact;
    private bool _mini;
    private double _layoutWidth, _layoutHeight;
    private TaskbarVisualKey? _lastKey;
    private bool _arrangePending = true;
    private bool _hasArranged;
    private double _arrangedWidth, _arrangedHeight;

    /// <summary>Updates the remembered layout and reports whether anything changed.</summary>
    /// <param name="vertical">Vertical taskbar orientation.</param>
    /// <param name="compact">Compact mode.</param>
    /// <param name="width">Slot width in DIP.</param>
    /// <param name="height">Slot height in DIP.</param>
    /// <param name="mini">Mini responsive mode for small taskbars.</param>
    /// <returns>True when layout configuration or slot size changed.</returns>
    internal bool ConfigureLayout(bool vertical, bool compact, double width, double height, bool mini = false)
    {
        bool changed = !_layoutConfigured || _vertical != vertical || _compact != compact ||
            _mini != mini || _layoutWidth != width || _layoutHeight != height;
        if (!changed) return false;
        _layoutConfigured = true;
        _vertical = vertical;
        _compact = compact;
        _mini = mini;
        _layoutWidth = width;
        _layoutHeight = height;
        _arrangePending = true;
        return true;
    }

    /// <summary>Reports whether the supplied visual key differs from the last applied one.</summary>
    /// <param name="key">Normalized visual content.</param>
    /// <returns>True when the content must be applied; also requests one fresh arrange.</returns>
    internal bool NeedsContentApply(TaskbarVisualKey key)
    {
        if (_lastKey == key) return false;
        _lastKey = key;
        _arrangePending = true;
        return true;
    }

    /// <summary>Reports whether the root visual must be measured and arranged for this size.</summary>
    /// <param name="width">Root width in DIP.</param>
    /// <param name="height">Root height in DIP.</param>
    /// <returns>True when size or a pending layout/content change requires arrange.</returns>
    internal bool ShouldArrange(double width, double height)
    {
        if (!_arrangePending && _hasArranged && _arrangedWidth == width && _arrangedHeight == height)
            return false;
        _arrangePending = false;
        _hasArranged = true;
        _arrangedWidth = width;
        _arrangedHeight = height;
        return true;
    }
}

/// <summary>Stable identity of the displayed countdown second, ignoring sub-second changes.</summary>
/// <param name="IsAvailable">Whether a schedule is available.</param>
/// <param name="Label">Prayer label.</param>
/// <param name="LocalTime">Prayer time.</param>
/// <param name="DisplayedSeconds">Countdown seconds as shown by the panel.</param>
/// <param name="IconKey">Prayer icon key.</param>
/// <param name="Description">Accessible description.</param>
/// <param name="ShowPrayerTime">True during the mini widget's prayer-time phase.</param>
internal readonly record struct TaskbarContentSignature(
    bool IsAvailable,
    string Label,
    DateTime LocalTime,
    long DisplayedSeconds,
    string IconKey,
    string Description,
    bool ShowPrayerTime = false)
{
    /// <summary>Builds a signature normalized to the displayed second.</summary>
    /// <param name="isAvailable">Whether a schedule is available.</param>
    /// <param name="label">Prayer label.</param>
    /// <param name="localTime">Prayer local time.</param>
    /// <param name="remaining">Time remaining until the prayer.</param>
    /// <param name="iconKey">Prayer icon key.</param>
    /// <param name="description">Accessible description.</param>
    /// <param name="showPrayerTime">Mini widget phase flag.</param>
    /// <returns>The normalized signature.</returns>
    internal static TaskbarContentSignature Create(bool isAvailable, string label, DateTime localTime,
        TimeSpan remaining, string iconKey, string description, bool showPrayerTime = false)
    {
        if (!isAvailable) return new(false, string.Empty, default, 0, string.Empty, string.Empty, false);
        long seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return new(true, label, localTime, seconds, iconKey, description, showPrayerTime);
    }
}

/// <summary>Caches resolved TimeZoneInfo instances by identifier.</summary>
internal sealed class TaskbarTimeZoneCache
{
    private readonly Dictionary<string, TimeZoneInfo> _zones = new(StringComparer.Ordinal);

    /// <summary>Resolves a time zone once per identifier and caches the result.</summary>
    /// <param name="id">Time zone identifier, or null for the default zone.</param>
    /// <param name="resolve">Resolver invoked on a cache miss.</param>
    /// <returns>The cached or freshly resolved time zone.</returns>
    internal TimeZoneInfo Resolve(string? id, Func<string?, TimeZoneInfo> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        string key = id ?? string.Empty;
        if (_zones.TryGetValue(key, out TimeZoneInfo? zone)) return zone;
        zone = resolve(id);
        _zones[key] = zone;
        return zone;
    }
}

/// <summary>Tracks the remaining time budget for one native toolbar probe.</summary>
internal sealed class TaskbarProbeBudget
{
    private readonly long _totalBudgetMs;
    private readonly long _sendTimeoutMs;
    private readonly Func<long> _clock;
    private readonly long _startedAt;

    /// <summary>Initializes a budget starting at the supplied clock value.</summary>
    /// <param name="totalBudgetMs">Total milliseconds allowed for the whole probe.</param>
    /// <param name="sendTimeoutMs">Maximum per-message send timeout.</param>
    /// <param name="clock">Monotonic clock in milliseconds.</param>
    internal TaskbarProbeBudget(long totalBudgetMs, long sendTimeoutMs, Func<long> clock)
    {
        if (totalBudgetMs <= 0) throw new ArgumentOutOfRangeException(nameof(totalBudgetMs));
        if (sendTimeoutMs <= 0) throw new ArgumentOutOfRangeException(nameof(sendTimeoutMs));
        _totalBudgetMs = totalBudgetMs;
        _sendTimeoutMs = sendTimeoutMs;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _startedAt = _clock();
    }

    /// <summary>Returns the timeout for the next message while budget remains.</summary>
    /// <param name="timeoutMs">Per-message timeout, or zero when the budget is exhausted.</param>
    /// <returns>True when another message may be sent.</returns>
    internal bool TryGetSendTimeoutMs(out long timeoutMs)
    {
        timeoutMs = 0;
        long elapsed = _clock() - _startedAt;
        long remaining = _totalBudgetMs - elapsed;
        if (remaining <= 0) return false;
        timeoutMs = Math.Min(_sendTimeoutMs, remaining);
        return timeoutMs > 0;
    }
}
