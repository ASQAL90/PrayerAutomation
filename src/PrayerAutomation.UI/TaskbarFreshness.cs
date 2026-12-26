using System.Windows;

namespace PrayerAutomation.UI;

/// <summary>Pure decisions for the cheap MSAA freshness poller and the never-cover guard.</summary>
internal static class TaskbarFreshnessPolicy
{
    /// <summary>Compares two button lists, ignoring sub-tolerance jitter.</summary>
    /// <param name="last">Buttons seen by the last applied capture.</param>
    /// <param name="current">Buttons seen by the latest poll.</param>
    /// <param name="tolerance">Maximum per-edge jitter in pixels that still counts as unchanged.</param>
    /// <returns>True when the button lists differ beyond tolerance or in count.</returns>
    internal static bool RectListsDiffer(IReadOnlyList<Rect> last, IReadOnlyList<Rect> current, double tolerance)
    {
        if (last.Count != current.Count) return true;
        var sortedLast = last.OrderBy(r => r.Left).ThenBy(r => r.Top).ToArray();
        var sortedCurrent = current.OrderBy(r => r.Left).ThenBy(r => r.Top).ToArray();
        for (int index = 0; index < sortedLast.Length; index++)
        {
            Rect previous = sortedLast[index];
            Rect probe = sortedCurrent[index];
            if (Math.Abs(previous.Left - probe.Left) > tolerance ||
                Math.Abs(previous.Top - probe.Top) > tolerance ||
                Math.Abs(previous.Right - probe.Right) > tolerance ||
                Math.Abs(previous.Bottom - probe.Bottom) > tolerance) return true;
        }
        return false;
    }

    /// <summary>Decides whether a poll must trigger a full capture.</summary>
    /// <param name="last">Buttons from the last applied capture.</param>
    /// <param name="current">Buttons from the latest poll.</param>
    /// <param name="sinceLastCapture">Time elapsed since the last capture completed.</param>
    /// <param name="maxAge">Age at which a capture is forced even without a diff.</param>
    /// <returns>True when a fresh capture is required.</returns>
    internal static bool NeedsFreshCapture(IReadOnlyList<Rect> last, IReadOnlyList<Rect> current,
        TimeSpan sinceLastCapture, TimeSpan maxAge) =>
        RectListsDiffer(last, current, 2) || sinceLastCapture >= maxAge;

    /// <summary>
    /// Decides whether periodic semantic re-captures are needed. They only run when the free
    /// space in front of the tray is at most twice the normal panel width.
    /// </summary>
    /// <param name="trayBoundary">Leading coordinate of the system tray along the taskbar axis.</param>
    /// <param name="lastContentEnd">Trailing coordinate of the last app or chrome element before the tray.</param>
    /// <param name="normalPanelWidth">Along-axis length of the normal panel in pixels.</param>
    /// <returns>True when the space before the tray is narrow enough to probe periodically.</returns>
    internal static bool ShouldProbePeriodically(double trayBoundary, double lastContentEnd,
        double normalPanelWidth)
    {
        if (!double.IsFinite(trayBoundary) || !double.IsFinite(lastContentEnd) ||
            !double.IsFinite(normalPanelWidth) || trayBoundary <= 0 || normalPanelWidth <= 0) return false;
        double remaining = Math.Max(0, trayBoundary - lastContentEnd);
        return remaining <= 2 * normalPanelWidth;
    }

    /// <summary>Checks a candidate slot against occupied rectangles.</summary>
    /// <param name="slot">Candidate panel slot.</param>
    /// <param name="occupied">Occupied rectangles, including freshly polled task buttons.</param>
    /// <returns>True when the slot overlaps any occupied rectangle.</returns>
    internal static bool SlotConflictsOccupied(Rect slot, IReadOnlyList<Rect> occupied) =>
        !slot.IsEmpty && slot.Width > 0 && slot.Height > 0 &&
        occupied.Any(rectangle => !rectangle.IsEmpty && rectangle.Width > 0 &&
            rectangle.Height > 0 && rectangle.IntersectsWith(slot));

    /// <summary>Checks a candidate slot only against a fresh live native toolbar probe.</summary>
    /// <param name="slot">Candidate panel slot in screen coordinates.</param>
    /// <param name="probe">Fresh probe rectangles.</param>
    /// <param name="probeIsLiveToolbar">True only when the probe read real toolbar buttons.</param>
    /// <returns>True when a live probe shows the slot overlapping task buttons.</returns>
    internal static bool SlotConflictsLiveProbe(Rect slot, IReadOnlyList<Rect> probe, bool probeIsLiveToolbar) =>
        probeIsLiveToolbar && SlotConflictsOccupied(slot, probe);

    /// <summary>Resolves the tray boundary along the taskbar axis from semantic evidence only:
    /// a fresh TrayNotifyWnd rectangle, then native tray children, then UI Automation tray
    /// elements, and finally the last known hint when its DPI still matches.
    /// </summary>
    /// <param name="vertical">True for a vertical taskbar.</param>
    /// <param name="length">Taskbar length in pixels along its axis.</param>
    /// <param name="currentDpi">DPI of the current capture.</param>
    /// <param name="trayNotifyBounds">Current TrayNotifyWnd bounds in client coordinates, if any.</param>
    /// <param name="trayNotifyDpi">DPI at which the TrayNotifyWnd bounds were captured.</param>
    /// <param name="nativeTrayChildren">Visible native tray child windows with their class names.</param>
    /// <param name="lastHint">Last accepted tray boundary along the axis, if any.</param>
    /// <param name="lastHintDpi">DPI at which the last hint was captured.</param>
    /// <param name="uiaTrayChildren">UI Automation tray elements in client coordinates, if any.</param>
    /// <returns>The boundary coordinate and its source token, or null with source "none".</returns>
    internal static (double? Boundary, string Source) ResolveTrayBoundary(
        bool vertical, double length, int currentDpi,
        Rect? trayNotifyBounds, int trayNotifyDpi,
        IReadOnlyList<(string ClassName, Rect Bounds)> nativeTrayChildren,
        double? lastHint, int lastHintDpi,
        IReadOnlyList<(string ClassName, Rect Bounds)>? uiaTrayChildren = null)
    {
        static double Along(Rect bounds, bool verticalAxis) => verticalAxis ? bounds.Top : bounds.Left;
        bool Valid(double value) => double.IsFinite(value) && value > 0 && value <= length;
        if (!double.IsFinite(length) || length <= 0) return (null, "none");
        if (trayNotifyBounds is Rect notify && !notify.IsEmpty && notify.Width > 0 && notify.Height > 0 &&
            trayNotifyDpi == currentDpi && Valid(Along(notify, vertical)))
            return (Along(notify, vertical), "notify");
        double? childBoundary = null;
        foreach (var (className, bounds) in nativeTrayChildren)
        {
            if (className is not ("SIBTrayButton" or "TrayClockWClass" or "TrayShowDesktopButtonWClass") ||
                bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
            double start = Along(bounds, vertical);
            if (!Valid(start)) continue;
            if (childBoundary is null || start < childBoundary) childBoundary = start;
        }
        if (childBoundary is double child) return (child, "native-child");
        double? uiaBoundary = null;
        if (uiaTrayChildren is { Count: > 0 })
        {
            foreach (var (identity, bounds) in uiaTrayChildren)
            {
                if (!IsTrayElementIdentity(identity, identity) ||
                    bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
                double start = Along(bounds, vertical);
                if (!Valid(start)) continue;
                if (uiaBoundary is null || start < uiaBoundary) uiaBoundary = start;
            }
        }
        if (uiaBoundary is double fromUia) return (fromUia, "uia-tray");
        if (lastHint is double hint && lastHintDpi == currentDpi && Valid(hint)) return (hint, "hint");
        return (null, "none");
    }

    /// <summary>Recognizes taskbar notification-area elements from language-independent
    /// UI Automation identity or window class names.</summary>
    /// <param name="automationId">UI Automation automation identifier.</param>
    /// <param name="className">UI Automation class name or native window class.</param>
    /// <returns>True for tray, clock, or show-desktop elements.</returns>
    internal static bool IsTrayElementIdentity(string? automationId, string? className)
    {
        string id = automationId?.Trim() ?? "";
        string cls = className?.Trim() ?? "";
        if (id.Equals("SystemTrayIcon", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("ClockButton", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("ShowDesktopButton", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("NotifyItemIcon", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("SystemTray.", StringComparison.OrdinalIgnoreCase)) return true;
        return cls.Equals("TrayClockWClass", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("TrayShowDesktopButtonWClass", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("TrayNotifyWnd", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("SIBTrayButton", StringComparison.OrdinalIgnoreCase) ||
            cls.StartsWith("SystemTray.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resolves alignment from the Start rectangle, retained Start anchor, or registry.</summary>
    /// <param name="layoutUnchanged">True when the taskbar layout and host geometry are unchanged.</param>
    internal static (bool Centered, string Source) ResolveAlignment(
        bool startRectUsable, bool startCentered,
        bool registryCentered,
        bool hostGeometryUnchanged,
        bool? previousCentered, string previousSource,
        bool layoutUnchanged = true)
    {
        if (startRectUsable) return (startCentered, "start-rect");
        if (hostGeometryUnchanged && layoutUnchanged && previousCentered is bool retained &&
            previousSource is "start-rect" or "retained-start-rect")
            return (retained, "retained-start-rect");
        return (registryCentered, "registry");
    }

    /// <summary>Decides whether placement evidence is complete enough to produce a slot.</summary>
    /// <param name="hasRuns">Whether any obstacle run was measured.</param>
    /// <param name="trayKnown">Whether the tray boundary was resolved.</param>
    /// <param name="uiaStatus">Outcome of the supplemental UI Automation probe.</param>
    /// <param name="startEvidence">Whether a primary taskbar proved its Start button in this capture.</param>
    /// <returns>True only when runs, tray boundary, UI Automation evidence, and the required Start
    /// evidence are all usable.</returns>
    internal static bool IsPlacementEvidenceComplete(bool hasRuns, bool trayKnown,
        TaskbarAutomationProbeStatus uiaStatus, bool startEvidence = true) =>
        hasRuns && trayKnown && uiaStatus == TaskbarAutomationProbeStatus.Completed && startEvidence;

    /// <summary>Reports whether a visible taskbar band changed since its baseline.</summary>
    /// <param name="baseline">Semantic task button rectangles and tray boundary from the last applied capture.</param>
    /// <param name="sample">Fresh semantic task button rectangles and native tray boundary.</param>
    /// <returns>"buttons-changed", "tray-changed", or null when the taskbar layout is stable.</returns>
    internal static string? VisibleSignalChange(TaskbarVisibleSignalBaseline baseline,
        TaskbarVisibleSignalSample sample)
    {
        if (sample.ButtonsAvailable && RectListsDiffer(baseline.Buttons, sample.Buttons, 2))
            return "buttons-changed";
        if (sample.TrayAvailable && double.IsFinite(sample.TrayBoundary) &&
            double.IsFinite(baseline.TrayBoundary) &&
            Math.Abs(sample.TrayBoundary - baseline.TrayBoundary) > 2)
            return "tray-changed";
        // The Windows widgets button is the only semantic element that disappears without
        // changing task buttons or the tray boundary. Compare it directly so the panel claims
        // the vacated area within one probe instead of waiting for an unrelated layout event.
        if (sample.WidgetAvailable && baseline.WidgetKnown)
        {
            if (!sample.WidgetPresent) return "widget-changed";
            if (Math.Abs(sample.WidgetStart - baseline.WidgetStart) > 2 ||
                Math.Abs(sample.WidgetEnd - baseline.WidgetEnd) > 2) return "widget-changed";
        }
        return null;
    }

    /// <summary>Decides whether a timed-out UI Automation read may keep the installed slot.</summary>
    /// <param name="status">Outcome of the supplemental UI Automation probe.</param>
    /// <param name="previousVisible">Whether a panel slot was installed before this capture.</param>
    /// <param name="hostGeometryUnchanged">Whether host bounds and DPI are unchanged.</param>
    /// <param name="previousNativeFingerprint">Native occupancy fingerprint of the installed slot, or null.</param>
    /// <param name="nativeFingerprint">Native occupancy fingerprint measured by this capture.</param>
    /// <returns>True when the slot may stay because native evidence is unchanged.</returns>
    internal static bool ShouldRetainOnTimeout(TaskbarAutomationProbeStatus status, bool previousVisible,
        bool hostGeometryUnchanged, long? previousNativeFingerprint, long nativeFingerprint) =>
        status == TaskbarAutomationProbeStatus.TimedOut && previousVisible && hostGeometryUnchanged &&
        previousNativeFingerprint is long previous && previous == nativeFingerprint;

    /// <summary>Decides whether an incomplete capture may keep the verified slot unchanged.</summary>
    /// <param name="evidenceComplete">Whether the capture proved all placement evidence.</param>
    /// <param name="previousVisible">Whether a panel slot was installed before this capture.</param>
    /// <param name="hostGeometryUnchanged">Whether host bounds and DPI are unchanged.</param>
    /// <param name="previousNativeFingerprint">Native occupancy fingerprint of the installed slot, or null.</param>
    /// <param name="nativeFingerprint">Native occupancy fingerprint measured by this capture.</param>
    /// <returns>True only for missing evidence while native layout stayed identical.</returns>
    internal static bool ShouldRetainOnIncompleteEvidence(bool evidenceComplete, bool previousVisible,
        bool hostGeometryUnchanged, long? previousNativeFingerprint, long nativeFingerprint,
        long retentionElapsedMs = 0, long maxRetentionMs = MaxIncompleteEvidenceRetentionMs) =>
        !evidenceComplete && previousVisible && hostGeometryUnchanged &&
        previousNativeFingerprint is long previous && previous == nativeFingerprint &&
        retentionElapsedMs >= 0 && retentionElapsedMs <= maxRetentionMs;

    /// <summary>Upper bound for keeping a slot on repeatedly incomplete captures.</summary>
    internal const long MaxIncompleteEvidenceRetentionMs = 3000;
}

/// <summary>Baseline of the visible taskbar compared by the fast visible freshness poller.</summary>
/// <param name="Buttons">Semantic task button rectangles observed when the placement was applied.</param>
/// <param name="TrayBoundary">Tray boundary along the taskbar axis when the placement was applied.</param>
/// <param name="WidgetKnown">Whether the Windows widgets button existed when the placement was applied.</param>
/// <param name="WidgetStart">Leading coordinate of the widgets button when it existed.</param>
/// <param name="WidgetEnd">Trailing coordinate of the widgets button when it existed.</param>
internal sealed record TaskbarVisibleSignalBaseline(IReadOnlyList<Rect> Buttons, double TrayBoundary,
    bool WidgetKnown = false, double WidgetStart = 0, double WidgetEnd = 0);

/// <summary>Fresh semantic taskbar sample used to detect layout changes while the panel is shown.</summary>
/// <param name="ButtonsAvailable">Whether semantic button sampling succeeded.</param>
/// <param name="Buttons">Task button rectangles observed now.</param>
/// <param name="TrayAvailable">Whether the native tray boundary was resolved.</param>
/// <param name="TrayBoundary">Fresh tray boundary along the taskbar axis.</param>
/// <param name="WidgetAvailable">Whether the widgets button was probed in this sample.</param>
/// <param name="WidgetPresent">Whether the widgets button still exists.</param>
/// <param name="WidgetStart">Fresh leading coordinate of the widgets button.</param>
/// <param name="WidgetEnd">Fresh trailing coordinate of the widgets button.</param>
internal sealed record TaskbarVisibleSignalSample(bool ButtonsAvailable, IReadOnlyList<Rect> Buttons,
    bool TrayAvailable, double TrayBoundary, bool WidgetAvailable = false,
    bool WidgetPresent = false, double WidgetStart = 0, double WidgetEnd = 0);

/// <summary>Polls semantic task buttons and the native tray boundary every third tick.</summary>
internal sealed class TaskbarVisibleFreshnessMonitor
{
    private readonly Func<(TaskbarVisibleSignalBaseline Baseline, Task<TaskbarVisibleSignalSample> Sample)> _inputs;
    private readonly Action<string> _onSignal;
    private readonly Func<long> _clockMs;
    private Task<TaskbarVisibleSignalSample>? _task;
    private int _tick;
    private long _lastProbeMs;

    /// <summary>Initializes the visible-band monitor.</summary>
    /// <param name="inputs">Supplies the applied baseline and a fresh sample task.</param>
    /// <param name="onSignal">Invoked after a change with "buttons-changed" or "tray-changed".</param>
    /// <param name="clockMs">Monotonic millisecond clock used to bound probe frequency.</param>
    internal TaskbarVisibleFreshnessMonitor(
        Func<(TaskbarVisibleSignalBaseline Baseline, Task<TaskbarVisibleSignalSample> Sample)> inputs,
        Action<string> onSignal, Func<long> clockMs)
    {
        _inputs = inputs;
        _onSignal = onSignal;
        _clockMs = clockMs;
    }

    /// <summary>Starts at most one probe every third tick without overlapping a pending probe.</summary>
    internal void Tick()
    {
        if (++_tick % 3 != 0 || _task is { IsCompleted: false }) return;
        long now = _clockMs();
        if (_lastProbeMs != 0 && now - _lastProbeMs < 1000) return;
        _lastProbeMs = now;
        (TaskbarVisibleSignalBaseline baseline, Task<TaskbarVisibleSignalSample> sample) = _inputs();
        _task = sample;
        _ = sample.ContinueWith(completed =>
        {
            _task = null;
            if (completed.IsFaulted || completed.IsCanceled) return;
            string? reason = TaskbarFreshnessPolicy.VisibleSignalChange(baseline, completed.Result);
            if (reason is not null) _onSignal(reason);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}

/// <summary>Polls MSAA task buttons between full captures and reports stale occupancy.</summary>
internal sealed class TaskbarFreshnessMonitor
{
    private readonly TimeSpan _safety;
    private readonly Func<(IReadOnlyList<Rect> Last, Task<(IReadOnlyList<Rect> Buttons, bool Live)> Probe)?> _inputs;
    private readonly Action<IReadOnlyList<Rect>, bool, bool, bool, long> _onDiff;
    private Task<(IReadOnlyList<Rect> Buttons, bool Live)>? _task;
    private int _tick;
    private DateTimeOffset _lastCaptureCompleted = DateTimeOffset.MinValue;

    /// <summary>Initializes the monitor.</summary>
    /// <param name="inputs">Supplies poll inputs, or null when polling is impossible.</param>
    /// <param name="onDiff">Invoked off the UI thread after every poll with the current buttons,
    /// whether a fresh capture is required, whether the safety age was reached, and the capture age.</param>
    /// <param name="safety">Maximum age between captures before a capture is forced.</param>
    internal TaskbarFreshnessMonitor(Func<(IReadOnlyList<Rect> Last, Task<(IReadOnlyList<Rect> Buttons, bool Live)> Probe)?> inputs,
        Action<IReadOnlyList<Rect>, bool, bool, bool, long> onDiff, TimeSpan safety)
    {
        _inputs = inputs;
        _onDiff = onDiff;
        _safety = safety;
    }

    /// <summary>Records that a full capture completed; restarts the safety age.</summary>
    internal void NoteCaptureCompleted() => _lastCaptureCompleted = DateTimeOffset.UtcNow;

    /// <summary>Starts at most one poll every third renderer tick (about 1.5 s).</summary>
    internal void Tick()
    {
        if (++_tick % 3 != 0 || _task is { IsCompleted: false }) return;
        if (_inputs() is not (IReadOnlyList<Rect> last, Task<(IReadOnlyList<Rect> Buttons, bool Live)> probe)) return;
        TimeSpan since = DateTimeOffset.UtcNow - _lastCaptureCompleted;
        _task = probe;
        Task<(IReadOnlyList<Rect> Buttons, bool Live)> started = _task;
        _ = started.ContinueWith(completed =>
        {
            if (completed.IsFaulted || completed.IsCanceled) return;
            (IReadOnlyList<Rect> current, bool live) = completed.Result;
            _onDiff(current, live, TaskbarFreshnessPolicy.NeedsFreshCapture(last, current, since, _safety),
                since >= _safety, (long)since.TotalMilliseconds);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
