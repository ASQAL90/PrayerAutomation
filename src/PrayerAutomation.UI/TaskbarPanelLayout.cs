using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Point = System.Windows.Point;
using System.Windows.Automation;

namespace PrayerAutomation.UI;

/// <summary>Result of capturing the taskbar layout: parent window, screen bounds, DPI, chosen slot and a message.</summary>
internal sealed record TaskbarPanelSnapshot(IntPtr Parent, Rect ScreenBounds, int Dpi, Rect? Slot, string Message)
{
    /// <summary>True when the chosen placement is the compact variant.</summary>
    public bool Compact { get; init; }
    /// <summary>True when the chosen placement is the mini responsive variant for a small taskbar.</summary>
    public bool Mini { get; init; }
    /// <summary>True when the taskbar is vertical.</summary>
    public bool Vertical { get; init; }
    // No free-space proof; installed visibility is decided by independent host geometry.
    /// <summary>True when occupancy evidence is unavailable; not an authority to hide an installed panel.</summary>
    public bool OccupancyUnavailable { get; init; }
    public bool BottomAutoHideHidden { get; init; }
    public bool AutomationOccupancyVerified { get; init; }
    public bool CenteredAlignment { get; init; }
    /// <summary>Fingerprint of the occupancy used for this placement; drives slot retention.</summary>
    public long OccupancyFingerprintValue { get; init; }
    /// <summary>Fingerprint of native windows only; lets a timed-out capture keep the slot.</summary>
    public long NativeFingerprintValue { get; init; }
    /// <summary>Windows widgets (weather) button rectangle in client coordinates, or empty.</summary>
    public Rect WidgetRect { get; init; }
    /// <summary>Task buttons seen by MSAA in screen coordinates; the freshness poller compares these.</summary>
    public IReadOnlyList<Rect> AccessibleButtonRects { get; init; } = [];
    /// <summary>Verified task-list wrapper handles the freshness poller reads.</summary>
    public IReadOnlyList<IntPtr> TaskListWindows { get; init; } = [];
    /// <summary>Semantic task button rectangles used as the freshness comparison baseline, in screen coordinates.</summary>
    public IReadOnlyList<Rect> FreshnessOccupied { get; init; } = [];
    /// <summary>Number of task buttons read from the native task-list toolbar, if any.</summary>
    public int NativeToolbarButtonCount { get; init; }
    /// <summary>True when the free space before the tray is narrow enough to probe periodically.</summary>
    public bool ProbePeriodically { get; init; }
    /// <summary>True when the capture saw a visible taskbar menu or menu item through UI Automation.</summary>
    public bool UiaMenuOpen { get; init; }
    /// <summary>True when a shell flyout/overlay (Start, Search, Task View, overflow, menu) was detected semantically.</summary>
    public bool ShellOverlayOpen { get; init; }
    /// <summary>True when any taskbar menu or shell overlay is open and may hold a verified slot.</summary>
    public bool OverlayOpen => UiaMenuOpen || ShellOverlayOpen;
    /// <summary>True when the capture lacked required placement evidence instead of finding no fit.</summary>
    public bool IncompleteEvidence { get; init; }
    /// <summary>Number of MSAA task buttons recorded with the capture.</summary>
    public int AccessibleButtonCount { get; init; }
    /// <summary>True when classic shell wrappers were dropped from occupancy.</summary>
    public bool ShellWrappersDropped { get; init; }
    /// <summary>Per-phase timings measured while this snapshot was captured.</summary>
    public TaskbarCaptureTimings? Timings { get; init; }
    /// <summary>Privacy-safe reason tokens explaining why the last capture found no placement.</summary>
    public string PlacementDetail { get; init; } = "";
    /// <summary>Source token for the measured alignment (start-rect, retained-start-rect, registry).</summary>
    public string AlignmentSource { get; init; } = "";
    /// <summary>Start button rectangle in client coordinates used for alignment, or empty.</summary>
    public Rect StartRect { get; init; }
    /// <summary>Tray boundary used by the placement, or null when unresolved.</summary>
    public double? TrayBoundaryHint { get; init; }
    /// <summary>DPI at which TrayBoundaryHint was captured.</summary>
    public int TrayBoundaryDpi { get; init; }
    /// <summary>Variant memory recorded when a placement was applied, or null on a miss.</summary>
    public TaskbarVariantMemory? VariantMemory { get; init; }
    /// <summary>Alignment memory to retain for the next capture of the same host.</summary>
    public TaskbarAlignmentMemory? AlignmentMemory { get; init; }
    /// <summary>Diagnostic detail describing taskbar content hidden under the installed panel, or empty.</summary>
    public string SlotProbeDetail { get; init; } = "";
}
/// <summary>A placement candidate: its bounds, compact/mini/vertical flags.</summary>
internal readonly record struct TaskbarPanelPlacement(Rect Bounds, bool Compact, bool Vertical, bool Mini = false);
/// <summary>Last measured alignment for a host, retained while host geometry and DPI stay stable.</summary>
internal readonly record struct TaskbarAlignmentMemory(bool Centered, string Source, int Dpi, Rect HostBounds);

/// <summary>Read-only discovery and placement math for the taskbar countdown panel; never modifies Explorer.</summary>
internal static class TaskbarPanelLayout
{
    private static readonly TaskbarAutomationProbeCoordinator AutomationProbeCoordinator = new();
    private const long SlotProbeIntervalMs = 15000;
    private static readonly bool TraceDiagnosticsEnabled = string.Equals(
        Environment.GetEnvironmentVariable("AYOJAMAAH_TRACE"), "1", StringComparison.Ordinal);
    private static readonly bool SlotProbeEnabled = TraceDiagnosticsEnabled || string.Equals(
        Environment.GetEnvironmentVariable("AYOJAMAAH_SLOT_PROBE"), "1", StringComparison.Ordinal);
    /// <summary>Gets whether full uncapped taskbar diagnostics are enabled for this process.</summary>
    internal static bool TraceEnabled => TraceDiagnosticsEnabled;
    private static readonly Dictionary<IntPtr, long> LastSlotProbeTicks = [];
    private static readonly object SlotProbeGate = new();
    // Native-only occupancy fingerprint and widgets element per host, kept for the visible
    // monitor and for retaining the slot across a timed-out UI Automation read.
    private static readonly Dictionary<IntPtr, long> LastNativeFingerprints = [];
    private static readonly Dictionary<IntPtr, long> IncompleteRetentionStartedMs = [];
    private static readonly Dictionary<IntPtr, AutomationElement> WidgetElements = [];
    private static readonly object HostCacheGate = new();
    private const double NormalAcrossDip = 40;
    private const double CompactAcrossDip = 32;
    private const double MaxAcrossDip = 80;
    private static readonly string[] TaskbarHostClassNames = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// <summary>Finds a free slot in the taskbar; shorthand for <see cref="FindPlacement"/> bounds.</summary>
    /// <param name="width">Taskbar client width.</param>
    /// <param name="height">Taskbar client height.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <param name="occupied">Rectangles known to be occupied.</param>
    /// <returns>The slot bounds, or null when no placement fits.</returns>
    internal static Rect? FindSlot(double width, double height, double scale, IReadOnlyList<Rect> occupied)
        => FindPlacement(width, height, scale, occupied)?.Bounds;

    /// <summary>Finds a placement without alignment preference.</summary>
    /// <param name="width">Taskbar client width.</param>
    /// <param name="height">Taskbar client height.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <param name="occupied">Rectangles known to be occupied.</param>
    /// <param name="previous">The previously installed slot, when known.</param>
    /// <returns>The placement, or null when none fits.</returns>
    internal static TaskbarPanelPlacement? FindPlacement(double width, double height, double scale,
        IReadOnlyList<Rect> occupied, Rect? previous = null)
        => FindPlacementForAlignment(width, height, scale, occupied, previous, false);

    /// <summary>Finds a placement; horizontal taskbars prefer the trailing (or centered) free gap, vertical taskbars may keep the previous slot.</summary>
    /// <param name="width">Taskbar client width.</param>
    /// <param name="height">Taskbar client height.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <param name="occupied">Rectangles known to be occupied.</param>
    /// <param name="previous">The previously installed slot, when known.</param>
    /// <param name="centered">Whether the taskbar is centered (TaskbarAl=1).</param>
    /// <returns>The placement, or null when none fits.</returns>
    internal static TaskbarPanelPlacement? FindPlacementForAlignment(double width, double height, double scale,
        IReadOnlyList<Rect> occupied, Rect? previous, bool centered) =>
        FindPlacementCore(width, height, scale, occupied, previous, centered, null);

    /// <summary>Finds a placement that moves a leading slot to the gap's trailing end when it
    /// overlaps ambiguous wrappers and occupied content precedes the gap; a screen-edge leading
    /// slot is always kept because no task button can hide there.</summary>
    /// <param name="width">Taskbar client width.</param>
    /// <param name="height">Taskbar client height.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <param name="occupied">Rectangles known to be occupied.</param>
    /// <param name="previous">The previously installed slot, when known.</param>
    /// <param name="centered">Whether the taskbar is centered (TaskbarAl=1).</param>
    /// <param name="ambiguousWrappers">Dropped shell wrappers that may still contain unexposed task buttons.</param>
    /// <param name="previousFingerprint">Occupancy fingerprint when the previous slot was installed;
    /// the previous slot is kept only when the occupancy is unchanged, so any taskbar change
    /// recomputes the placement.</param>
    /// <returns>The placement, or null when none fits.</returns>
    internal static TaskbarPanelPlacement? FindPlacementWithAmbiguousWrappers(double width, double height, double scale,
        IReadOnlyList<Rect> occupied, Rect? previous, bool centered, IReadOnlyList<Rect> ambiguousWrappers,
        long? previousFingerprint = null) =>
        FindPlacementCore(width, height, scale, occupied,
            previous is not null && previousFingerprint == OccupancyFingerprint(occupied) ? previous : null,
            centered, ambiguousWrappers);

    /// <summary>Hashes the occupied rectangles, order-independently and rounded to 2 px.</summary>
    /// <param name="occupied">Occupied rectangles in client coordinates.</param>
    /// <returns>A fingerprint that changes whenever the occupancy meaningfully changes.</returns>
    internal static long OccupancyFingerprint(IReadOnlyList<Rect> occupied)
    {
        var parts = occupied.Where(rectangle => !rectangle.IsEmpty && rectangle.Width > 0 && rectangle.Height > 0)
            .Select(rectangle => (Left: (long)Math.Round(rectangle.Left / 2), Top: (long)Math.Round(rectangle.Top / 2),
                Right: (long)Math.Round(rectangle.Right / 2), Bottom: (long)Math.Round(rectangle.Bottom / 2)))
            .OrderBy(part => part.Left).ThenBy(part => part.Top).ThenBy(part => part.Right).ThenBy(part => part.Bottom)
            .ToArray();
        var hash = new HashCode();
        foreach ((long left, long top, long right, long bottom) in parts)
        {
            hash.Add(left);
            hash.Add(top);
            hash.Add(right);
            hash.Add(bottom);
        }
        return hash.ToHashCode();
    }

    private static TaskbarPanelPlacement? FindPlacementCore(double width, double height, double scale,
        IReadOnlyList<Rect> occupied, Rect? previous, bool centered, IReadOnlyList<Rect>? ambiguousWrappers)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || !double.IsFinite(scale) ||
            width <= 0 || height <= 0 || scale <= 0) return null;
        bool vertical = height > width;
        double length = vertical ? height : width, thickness = vertical ? width : height;
        double gap = Math.Ceiling(4 * scale);
        var intervals = occupied.Where(r => !r.IsEmpty && double.IsFinite(r.Left) && double.IsFinite(r.Top) &&
            double.IsFinite(r.Right) && double.IsFinite(r.Bottom) && r.Width > 0 && r.Height > 0 &&
            r.Bottom > 0 && r.Top < height && r.Right > 0 && r.Left < width)
            .Select(r => (Start: Math.Max(0, (vertical ? r.Top : r.Left) - gap),
                End: Math.Min(length, (vertical ? r.Bottom : r.Right) + gap)))
            .OrderBy(r => r.Start).ToArray();
        foreach ((bool compact, bool mini) in new[] { (false, false), (true, false), (false, true) })
        {
            if (mini && thickness >= Math.Ceiling(CompactAcrossDip * scale) + 2) continue;
            double alongDip = mini
                ? vertical ? 72 : 72
                : vertical ? compact ? 64 : 88 : compact ? 104 : 144;
            double along = Math.Ceiling(alongDip * scale);
            // Fill the effective band with the same gap inset; keep explicit min/max cross bounds.
            double minAcrossDip = mini ? 24 : compact ? CompactAcrossDip : NormalAcrossDip;
            double minAcross = Math.Ceiling(minAcrossDip * scale);
            double maxAcross = Math.Ceiling((mini ? 32 : MaxAcrossDip) * scale);
            double across = Math.Clamp(thickness - 2 * gap, minAcross, maxAcross);
            if (thickness < across + 2 || length < along + 2 * gap) continue;
            double cross = Math.Floor((thickness - across) / 2);
            double start = gap;
            if (vertical && previous is Rect old)
            {
                double oldStart = vertical ? old.Top : old.Left;
                if (oldStart >= gap && oldStart + along <= length - gap &&
                    intervals.All(i => oldStart + along <= i.Start || oldStart >= i.End)) start = oldStart;
                else start = FindGap();
            }
            else start = FindGap();
            if (start + along > length - gap) continue;
            Rect bounds = vertical ? new Rect(cross, Math.Ceiling(start), across, along)
                : new Rect(Math.Ceiling(start), cross, along, across);
            return new(bounds, compact, vertical, mini);

            double FindGap()
            {
                double candidate = gap;
                double? trailing = null;
                foreach (var interval in intervals)
                {
                    if (interval.Start - candidate >= along)
                    {
                        double trailingCandidate = Math.Floor(interval.Start - along);
                        if (vertical || centered)
                        {
                            // A slot at the screen edge has no occupied content before it, so no task
                            // button can hide under it; wrapper overlap there is harmless.
                            if (candidate <= gap || !PrefersTrailing(candidate) || trailingCandidate < candidate)
                                return candidate;
                            return trailingCandidate;
                        }
                        trailing = trailingCandidate;
                    }
                    candidate = Math.Max(candidate, interval.End);
                }
                if (length - gap - candidate >= along)
                {
                    double trailingCandidate = Math.Floor(length - gap - along);
                    if (vertical || centered)
                    {
                        if (candidate <= gap || !PrefersTrailing(candidate) || trailingCandidate < candidate)
                            return candidate;
                        return trailingCandidate;
                    }
                    return trailingCandidate;
                }
                return trailing ?? length;
            }

            bool PrefersTrailing(double alongStart)
            {
                if (ambiguousWrappers is not { Count: > 0 } wrappers) return false;
                Rect leading = vertical
                    ? new Rect(cross, Math.Ceiling(alongStart), across, along)
                    : new Rect(Math.Ceiling(alongStart), cross, along, across);
                foreach (Rect wrapper in wrappers)
                {
                    if (!wrapper.IsEmpty && wrapper.Width > 0 && wrapper.Height > 0 &&
                        wrapper.IntersectsWith(leading)) return true;
                }
                return false;
            }
        }
        return null;
    }

    /// <summary>Decides whether semantic occupancy is complete enough to place the panel.</summary>
    /// <param name="shellWrappersDropped">Whether task-list wrappers were removed because UIA reported controls.</param>
    /// <param name="accessibleButtonCount">Number of app task buttons exposed through UIA/MSAA/toolbar.</param>
    /// <returns>False when the app group is unmeasured and the shell keeps it without exposing buttons.</returns>
    internal static bool HasTrustworthyOccupancy(bool shellWrappersDropped, int accessibleButtonCount) =>
        !shellWrappersDropped || accessibleButtonCount > 0;

    /// <summary>Resolves the along-axis leading limit used to find a safe slot before or
    /// beside centered taskbar content. StartAllBack's centered task icons mode keeps Start
    /// at the leading edge, so the validated app band bounds the leading gap instead.</summary>
    /// <param name="centeredAlignment">Effective Start alignment.</param>
    /// <param name="vertical">Whether the taskbar runs vertically.</param>
    /// <param name="startForAlignment">Measured Start button rectangle in client coordinates.</param>
    /// <param name="startAllBackBandValid">Whether a validated StartAllBack app band exists.</param>
    /// <param name="startAllBackCentered">Whether StartAllBack centers the whole Start group.</param>
    /// <param name="startAllBackCenterMode">StartAllBack TaskbarCenterIcons value.</param>
    /// <param name="startAllBackBand">Validated StartAllBack app band rectangle.</param>
    /// <returns>The leading limit coordinate, or null when leading placement is not allowed.</returns>
    internal static double? ResolveCenteredLeadingLimit(bool centeredAlignment, bool vertical,
        Rect startForAlignment, bool startAllBackBandValid, bool startAllBackCentered,
        int startAllBackCenterMode, Rect startAllBackBand)
    {
        bool iconsCenteredSeparately = startAllBackBandValid && startAllBackCenterMode == 1;
        if (startForAlignment.IsEmpty || (!centeredAlignment && !iconsCenteredSeparately)) return null;
        if (startAllBackBandValid && (startAllBackCentered || iconsCenteredSeparately))
            return vertical ? startAllBackBand.Top : startAllBackBand.Left;
        return vertical ? startForAlignment.Top : startForAlignment.Left;
    }

    /// <summary>Decides whether a StartAllBack app band is authoritative for placement.</summary>
    /// <param name="legacyActive">Whether StartAllBack legacy mode is active.</param>
    /// <param name="centered">Effective Start alignment.</param>
    /// <param name="bandValid">Whether the app band rectangle is valid.</param>
    /// <param name="buttonsConsistent">Whether mapped app buttons agree with the band.</param>
    /// <returns>True when the band may bound the app group and disable weather heuristics.</returns>
    internal static bool IsStartAllBackBandAuthoritative(bool legacyActive, bool centered,
        bool bandValid, bool buttonsConsistent) =>
        bandValid && (!legacyActive || centered || buttonsConsistent);

    /// <summary>Decides whether the legacy StartAllBack wrapper band should be added as an
    /// occupied obstacle. The wrapper spans the whole remaining taskbar up to the tray even when
    /// only a few apps are open, so once every app button is mapped and consistent the band must
    /// not cover the genuinely free gap before the tray. Unverified evidence keeps it as a
    /// conservative obstacle.</summary>
    /// <param name="legacyActive">Whether the legacy StartAllBack taskbar mode is active.</param>
    /// <param name="bandValid">Whether the rebuilt legacy app band is valid.</param>
    /// <param name="appButtonsConsistent">Whether mapped app buttons agree with the band.</param>
    /// <param name="appEvidenceComplete">Whether the app-button read completed.</param>
    /// <param name="mappedButtonCount">Number of mapped app-button rectangles.</param>
    /// <returns>True when the legacy band must be included in placement obstacles.</returns>
    internal static bool ShouldAddLegacyStartAllBackBandObstacle(bool legacyActive, bool bandValid,
        bool appButtonsConsistent, bool appEvidenceComplete, int mappedButtonCount) =>
        bandValid && (!legacyActive || !(appButtonsConsistent && appEvidenceComplete && mappedButtonCount > 0));

    /// <summary>Decides whether the MSAA slot hit-test guard must run. StartAllBack's classic
    /// task-list wrapper (primary and secondary) spans the free area and its accHitTest returns
    /// fail; with complete mapped app buttons the semantic placement already avoids every button,
    /// so the wrapper must not reject a verified free slot. Incomplete evidence keeps the guard.</summary>
    /// <param name="appEvidenceComplete">Whether the app-button read completed.</param>
    /// <param name="mappedButtonCount">Number of mapped app-button rectangles.</param>
    /// <returns>True when the wrapper hit-test guard should still run.</returns>
    internal static bool ShouldRunAccessibleSlotHit(bool appEvidenceComplete, int mappedButtonCount) =>
        !(appEvidenceComplete && mappedButtonCount > 0);

    /// <summary>Decides whether semantic occupancy is complete enough to place the panel,
    /// accepting an explicit validated StartAllBack app band as authoritative evidence.</summary>
    /// <param name="shellWrappersDropped">Whether task-list wrappers were removed.</param>
    /// <param name="accessibleButtonCount">Number of mapped task-button rectangles in client coordinates.</param>
    /// <param name="appGroupAuthoritative">Whether a validated StartAllBack app band bounds the group.</param>
    /// <returns>False when the app group is neither measured nor bounded.</returns>
    internal static bool HasTrustworthyOccupancy(bool shellWrappersDropped, int accessibleButtonCount,
        bool appGroupAuthoritative) =>
        !shellWrappersDropped || accessibleButtonCount > 0 || appGroupAuthoritative;

    /// <summary>Returns true when the TaskbarAl registry value indicates centered alignment.</summary>
    /// <param name="value">Raw registry value.</param>
    /// <returns>True for the centered alignment value.</returns>
    internal static bool IsCenteredAlignmentValue(object? value) => value is int alignment && alignment == 1;

    /// <summary>Returns true when GUI thread flags show menu mode.</summary>
    /// <param name="flags">GUITHREADINFO.flags value.</param>
    /// <returns>True for menu, system-menu, or popup-menu mode.</returns>
    internal static bool IsMenuModeFlags(int flags) =>
        (flags & (0x00000004 | 0x00000008 | 0x00000010)) != 0;

    /// <summary>Checks whether the Explorer thread that owns a taskbar host currently has an open menu.</summary>
    /// <param name="host">Validated taskbar host window.</param>
    /// <returns>True when GetGUIThreadInfo or an Explorer-owned visible popup menu shows a menu.</returns>
    internal static bool IsTaskbarMenuOpen(IntPtr host)
    {
        if (!OperatingSystem.IsWindows() || host == IntPtr.Zero) return false;
        try
        {
            uint hostThread = Native.GetWindowThreadProcessId(host, out uint hostProcess);
            if (hostThread == 0 || hostProcess == 0) return false;
            var info = new Native.GuiThreadInfo { Size = Marshal.SizeOf<Native.GuiThreadInfo>() };
            if (Native.GetGUIThreadInfo(hostThread, ref info) && IsMenuModeFlags((int)info.Flags)) return true;
            IntPtr popup = IntPtr.Zero;
            while ((popup = Native.FindWindowEx(IntPtr.Zero, popup, "#32768", null)) != IntPtr.Zero)
            {
                if (!Native.IsWindowVisible(popup)) continue;
                uint popupThread = Native.GetWindowThreadProcessId(popup, out uint popupProcess);
                if (popupThread == hostThread && popupProcess == hostProcess) return true;
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or InvalidOperationException)
        {
        }
        return false;
    }

    /// <summary>Recognizes native shell flyout, menu, and overlay window classes.</summary>
    /// <param name="className">Native window class name.</param>
    /// <returns>True for shell overlay classes that may cover or interrupt taskbar capture.</returns>
    internal static bool IsShellOverlayClass(string? className)
    {
        string cls = className?.Trim() ?? "";
        return cls is "#32768" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland"
            or "Xaml_WindowedPopupClass" or "NativeHWNDHost" or "Windows.UI.Core.CoreWindow"
            or "MultitaskingViewFrame" or "DV2ControlHost";
    }

    /// <summary>Reports whether UI Automation exposed out-of-band evidence of an open overlay.</summary>
    /// <param name="uiaCompleted">Whether the UI Automation read completed.</param>
    /// <param name="outOfBandCount">Number of interactive descendants outside the taskbar band.</param>
    /// <param name="menuOpen">Whether a taskbar menu element was recognized.</param>
    /// <returns>True when the UIA tree proves an overlay/flyout over the taskbar.</returns>
    internal static bool HasUiaOverlayEvidence(bool uiaCompleted, int outOfBandCount, bool menuOpen) =>
        uiaCompleted && (menuOpen || outOfBandCount > 0);

    private static string NormalizeProcessName(string? processName)
    {
        string name = processName?.Trim() ?? "";
        if (name.Length == 0) return "";
        int slash = name.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }

    /// <summary>Classifies a top-level shell overlay window from semantic identity only.</summary>
    /// <param name="className">Native window class name.</param>
    /// <param name="title">Window title, when readable.</param>
    /// <param name="processName">Owning process executable name or path.</param>
    /// <param name="sameHostProcess">Whether the window belongs to the taskbar host process.</param>
    /// <returns>A stable token such as start, search, taskview, overflow, menu, or empty when not a shell overlay.</returns>
    internal static string ClassifyShellOverlayWindow(string? className, string? title,
        string? processName, bool sameHostProcess)
    {
        string cls = className?.Trim() ?? "";
        if (!IsShellOverlayClass(cls)) return "";
        string process = NormalizeProcessName(processName);
        bool explorerProcess = sameHostProcess || process == "explorer";
        bool shellExperienceProcess = process is "startmenuexperiencehost" or "searchhost"
            or "shellexperiencehost";
        if (cls == "#32768") return explorerProcess ? "menu" : "";
        if (cls is "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland")
            return explorerProcess ? "overflow" : "";
        if (cls == "MultitaskingViewFrame")
            return explorerProcess || shellExperienceProcess ? "taskview" : "";
        if (cls == "DV2ControlHost") return explorerProcess ? "start" : "";
        if (!explorerProcess && !shellExperienceProcess) return "";
        string label = title?.Trim().ToLowerInvariant() ?? "";
        if (label.Contains("start", StringComparison.Ordinal)) return "start";
        if (label.Contains("search", StringComparison.Ordinal)) return "search";
        if (label.Contains("task view", StringComparison.Ordinal) ||
            label.Contains("taskview", StringComparison.Ordinal)) return "taskview";
        if (process == "startmenuexperiencehost") return "start";
        if (process == "searchhost") return "search";
        if (cls == "Xaml_WindowedPopupClass") return "xaml-popup";
        if (cls == "NativeHWNDHost") return "shell-flyout";
        return explorerProcess ? "corewindow" : "shell-flyout";
    }

    /// <summary>Finds a visible top-level shell overlay or flyout on the taskbar monitor.</summary>
    /// <param name="host">Taskbar host window.</param>
    /// <param name="hostProcessId">Process identifier owning the taskbar host.</param>
    /// <returns>Overlay token, or empty when no shell overlay is open.</returns>
    private static string DetectShellOverlay(IntPtr host, uint hostProcessId)
    {
        if (!OperatingSystem.IsWindows() || host == IntPtr.Zero) return "";
        string detected = "";
        IntPtr hostMonitor = Native.MonitorFromWindow(host, 2);
        uint ownProcessId = (uint)Environment.ProcessId;
        Native.EnumWindow callback = (window, _) =>
        {
            if (window == host) return true;
            string className = ReadClassName(window);
            if (!IsShellOverlayClass(className)) return true;
            if (!Native.IsWindowVisible(window) || Native.IsIconic(window)) return true;
            if (Native.GetAncestor(window, 2) != window) return true;
            if (Native.GetWindowThreadProcessId(window, out uint processId) == 0 || processId == 0 ||
                processId == ownProcessId) return true;
            bool sameHost = processId == hostProcessId;
            string processName = sameHost ? "explorer" : ResolveOwnerExecutable(window);
            var titleBuffer = new StringBuilder(256);
            string title = Native.GetWindowTextW(window, titleBuffer, titleBuffer.Capacity) > 0
                ? titleBuffer.ToString() : "";
            string token = ClassifyShellOverlayWindow(className, title, processName, sameHost);
            if (token.Length == 0) return true;
            if (Native.DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 &&
                cloaked != 0) return true;
            if (!Native.GetWindowRect(window, out Native.Bounds bounds) ||
                bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return true;
            if (hostMonitor != IntPtr.Zero && Native.MonitorFromWindow(window, 2) != hostMonitor) return true;
            detected = token;
            return false;
        };
        Native.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return detected;
    }

    /// <summary>Reads the TaskbarAl Explorer preference; missing/unsupported values keep Left behavior.</summary>
    /// <returns>True when the taskbar is configured centered.</returns>
    internal static bool ReadCenteredAlignment()
    {
        // Explorer preference, not a geometry API. Missing/unsupported values keep Left behavior.
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", writable: false);
            return IsCenteredAlignmentValue(key?.GetValue("TaskbarAl"));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>Enumerates and validates Explorer-owned taskbar hosts for the requested screen mode.</summary>
    /// <param name="mode">Requested screen mode.</param>
    /// <returns>The accepted taskbar hosts, with the primary host ranked first.</returns>
    internal static IReadOnlyList<TaskbarHostCandidate> DiscoverHosts(TaskbarScreenMode mode, bool includeBottomAutoHide = false)
    {
        // Query only the taskbar window classes instead of reading every top-level window name.
        var handles = new List<IntPtr>();
        foreach (string className in TaskbarHostClassNames)
        {
            IntPtr previous = IntPtr.Zero;
            while ((previous = Native.FindWindowEx(IntPtr.Zero, previous, className, null)) != IntPtr.Zero)
                handles.Add(previous);
        }
        return TaskbarPanelPolicy.DiscoverHosts(handles, window => InspectHost(window, includeBottomAutoHide), mode);
    }

    /// <summary>Reads one top-level window as a taskbar host candidate.</summary>
    /// <param name="window">Top-level window handle.</param>
    /// <returns>The candidate facts used by the pure host policy.</returns>
    private static TaskbarHostCandidate InspectHost(IntPtr window, bool includeBottomAutoHide)
    {
        string className = ReadClassName(window);
        bool isTopLevel = Native.GetAncestor(window, 2) == window;
        bool isVisible = Native.IsWindowVisible(window);
        string ownerExecutable = ResolveOwnerExecutable(window);
        bool hasValidBounds = Native.GetWindowRect(window, out Native.Bounds bounds) &&
            bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;
        bool hasValidMonitor = hasValidBounds && (IsHostOnMonitor(window, bounds.ToRect()) ||
            includeBottomAutoHide && TryReadBottomAutoHideMonitor(window, bounds.ToRect(), out _));
        int dpi = (int)Native.GetDpiForWindow(window);
        return new TaskbarHostCandidate(window, className, isTopLevel, isVisible, ownerExecutable,
            hasValidBounds, hasValidMonitor, dpi);
    }

    /// <summary>Reads a native window class without throwing when the handle is invalid.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>The class name, or an empty string when it cannot be read.</returns>
    internal static string ReadClassName(IntPtr window)
    {
        var name = new StringBuilder(256);
        return Native.GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : string.Empty;
    }

    /// <summary>Resolves the executable that owns a window.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>The full executable path, or an empty string when it cannot be resolved.</returns>
    private static string ResolveOwnerExecutable(IntPtr window)
    {
        if (Native.GetWindowThreadProcessId(window, out uint processId) == 0 || processId == 0)
            return string.Empty;
        IntPtr process = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return string.Empty;
        try
        {
            var path = new StringBuilder(32768);
            uint size = (uint)path.Capacity;
            return Native.QueryFullProcessImageName(process, 0, path, ref size)
                ? path.ToString()
                : string.Empty;
        }
        finally { Native.CloseHandle(process); }
    }

    /// <summary>Builds the visible-band baseline from an applied snapshot.</summary>
    /// <param name="snapshot">Applied capture snapshot.</param>
    /// <returns>Semantic task buttons and tray boundary recorded for the visible freshness monitor.</returns>
    internal static TaskbarVisibleSignalBaseline VisibleSignalBaseline(TaskbarPanelSnapshot snapshot)
    {
        Rect widget = snapshot.WidgetRect;
        bool widgetKnown = !widget.IsEmpty && widget.Width > 0 && widget.Height > 0;
        double widgetStart = snapshot.Vertical ? widget.Top : widget.Left;
        double widgetEnd = snapshot.Vertical ? widget.Bottom : widget.Right;
        return new(snapshot.FreshnessOccupied, snapshot.TrayBoundaryHint ?? 0,
            widgetKnown, widgetKnown ? widgetStart : 0, widgetKnown ? widgetEnd : 0);
    }

    /// <summary>Samples semantic task buttons, the native tray boundary, and the widgets button
    /// without inspecting pixels.</summary>
    /// <param name="host">Taskbar host window.</param>
    /// <param name="panel">Owned panel window, ignored because semantic geometry never sees our overlay.</param>
    /// <param name="probeWidget">True when the applied placement recorded a widgets button.</param>
    /// <returns>Fresh semantic task buttons, native tray boundary, and widgets signal.</returns>
    internal static TaskbarVisibleSignalSample SampleVisibleSignal(IntPtr host, IntPtr panel,
        bool probeWidget = false)
    {
        _ = panel;
        if (!OperatingSystem.IsWindows() || host == IntPtr.Zero ||
            !Native.IsWindow(host) ||
            !Native.GetWindowRect(host, out Native.Bounds hostScreen) ||
            !Native.GetClientRect(host, out Native.Bounds client))
            return new(false, [], false, 0);
        Rect screenBounds = hostScreen.ToRect();
        Rect clientBounds = new(0, 0, client.Right - client.Left, client.Bottom - client.Top);
        if (screenBounds.IsEmpty || clientBounds.Width <= 0 || clientBounds.Height <= 0)
            return new(false, [], false, 0);
        IntPtr awareness = Native.GetWindowDpiAwarenessContext(host);
        IntPtr previousContext = awareness != IntPtr.Zero
            ? Native.SetThreadDpiAwarenessContext(awareness) : IntPtr.Zero;
        try
        {
            Native.GetWindowThreadProcessId(host, out uint processId);
            var containers = new List<Rect>();
            var wrappers = new List<Rect>();
            var taskListWindows = new List<IntPtr>();
            var trayChildren = new List<(string ClassName, Rect Bounds)>();
            CollectNativeOccupancy(host, IntPtr.Zero, screenBounds, clientBounds, processId,
                containers, wrappers, taskListWindows, trayChildren, [], out Rect trayNotify,
                out _, out _);
            bool vertical = clientBounds.Height > clientBounds.Width;
            double axisLength = vertical ? clientBounds.Height : clientBounds.Width;
            int dpi = (int)Native.GetDpiForWindow(host);
            (double? boundary, _) = TaskbarFreshnessPolicy.ResolveTrayBoundary(
                vertical, axisLength, dpi,
                trayNotify.IsEmpty ? null : trayNotify, trayNotify.IsEmpty ? 0 : dpi,
                trayChildren, null, 0);
            IntPtr[] windows = taskListWindows.ToArray();
            IReadOnlyList<Rect> buttons = windows.Length > 0
                ? ProbeToolbarButtons(host, windows) ?? ProbeAccessibleButtons(awareness, windows)
                : [];
            bool widgetAvailable = false;
            Rect widgetClient = Rect.Empty;
            if (probeWidget)
                widgetAvailable = TryReadWidgetRect(host, screenBounds, clientBounds, out widgetClient);
            bool widgetPresent = widgetAvailable && !widgetClient.IsEmpty &&
                widgetClient.Width > 0 && widgetClient.Height > 0;
            return new(true, buttons, boundary is not null, boundary ?? 0, widgetAvailable,
                widgetPresent,
                widgetPresent ? (vertical ? widgetClient.Top : widgetClient.Left) : 0,
                widgetPresent ? (vertical ? widgetClient.Bottom : widgetClient.Right) : 0);
        }
        finally
        {
            if (previousContext != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(previousContext);
        }
    }

    /// <summary>Reads the widgets button rectangle from the cached element, then one bounded search.</summary>
    /// <param name="host">Taskbar host window.</param>
    /// <param name="screenBounds">Host bounds in screen coordinates.</param>
    /// <param name="clientBounds">Host client bounds.</param>
    /// <param name="client">Widgets rectangle in client coordinates, or empty when absent.</param>
    /// <returns>True when the widgets state was read; false when UI Automation failed.</returns>
    private static bool TryReadWidgetRect(IntPtr host, Rect screenBounds, Rect clientBounds,
        out Rect client)
    {
        client = Rect.Empty;
        try
        {
            AutomationElement? element;
            lock (HostCacheGate) WidgetElements.TryGetValue(host, out element);
            if (element is not null)
            {
                try
                {
                    if (element.Current.IsOffscreen) return true;
                    Rect cached = element.Current.BoundingRectangle;
                    if (cached.IsEmpty || cached.Width <= 0 || cached.Height <= 0) return true;
                    client = ToClientRectangle(cached, screenBounds, clientBounds);
                    return true;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or
                    InvalidOperationException or COMException)
                {
                    lock (HostCacheGate) WidgetElements.Remove(host);
                }
            }
            AutomationElement root = AutomationElement.FromHandle(host);
            AutomationElement? found = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "WidgetsButton"));
            if (found is null || found.Current.IsOffscreen) return true;
            Rect bounds = found.Current.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return true;
            client = ToClientRectangle(bounds, screenBounds, clientBounds);
            return true;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
            COMException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Read-only discovery. Never move, resize, subclass or inject into Explorer.
    /// <summary>Reads one validated taskbar host and its occupied regions.</summary>
    /// <param name="parent">Validated taskbar host handle.</param>
    /// <param name="ownChild">The app-owned popup handle to exclude from occupied regions, or zero.</param>
    /// <param name="previousFingerprint">Occupancy fingerprint when the previous slot was installed;
    /// the previous slot is kept only when the occupancy is unchanged.</param>
    /// <returns>The capture result.</returns>
    internal static async Task<TaskbarPanelSnapshot> CaptureHostAsync(IntPtr parent, IntPtr ownChild,
        bool includeBottomAutoHide = false, long? previousFingerprint = null, bool? previousCompact = null,
        TaskbarVariantMemory? previousVariant = null, TaskbarAlignmentMemory? previousAlignment = null,
        double? lastTrayHint = null, int lastTrayHintDpi = 0)
    {
        IntPtr awarenessContext = Native.GetWindowDpiAwarenessContext(parent);
        IntPtr previousContext = Native.SetThreadDpiAwarenessContext(awarenessContext);
        if (previousContext == IntPtr.Zero)
            return Missing("Taskbar Windows belum tersedia; widget desktop tetap dapat digunakan.");

        TaskbarPanelSnapshot? earlySnapshot = null;
        Rect screenBounds = Rect.Empty;
        Rect clientBounds = Rect.Empty;
        int dpi = 96;
        IReadOnlyList<Rect> nativeOccupancy = [];
        var taskListContainers = new List<Rect>();
        var primaryShellWrappers = new List<Rect>();
        var primaryTaskListWindows = new List<IntPtr>();
        var nativeTrayChildren = new List<(string ClassName, Rect Bounds)>();
        var nativeSabTray = new List<(string Title, Rect Bounds)>();
        List<NativeChildDescriptor> nativeChildInventory = [];
        uint hostProcessId = 0;
        Rect trayNotifyRect = Rect.Empty;
        Rect startButtonRect = Rect.Empty;
        Rect? previous = null;
        long nativeMs = 0, toolbarMs = 0, uiaMs = 0;
        TaskbarAutomationProbeStatus uiaStatus = TaskbarAutomationProbeStatus.Failed;
        long nativeStarted = Stopwatch.GetTimestamp();
        try
        {
            if (!TaskbarPanelPolicy.EvaluateHost(InspectHost(parent, includeBottomAutoHide)).Accepted)
                earlySnapshot = Missing("Taskbar Windows belum tersedia; widget desktop tetap dapat digunakan.");
            else if (!Native.GetWindowRect(parent, out Native.Bounds screen) ||
                !Native.GetClientRect(parent, out Native.Bounds client))
                earlySnapshot = Missing("Taskbar Windows belum tersedia; widget desktop tetap dapat digunakan.");
            else
            {
                screenBounds = screen.ToRect();
                clientBounds = new(0, 0, client.Right - client.Left, client.Bottom - client.Top);
                int reportedDpi = (int)Native.GetDpiForWindow(parent);
                if (reportedDpi > 0) dpi = reportedDpi;
                if (!Native.IsWindowVisible(parent))
                    earlySnapshot = new(parent, screenBounds, dpi, null,
                        "Taskbar tersembunyi. Panel ikut disembunyikan.");
                else if (!IsHostOnMonitor(parent, screenBounds))
                    earlySnapshot = new(parent, screenBounds, dpi, null,
                        "Taskbar tersembunyi. Panel ikut disembunyikan.")
                    { BottomAutoHideHidden = includeBottomAutoHide && TryReadBottomAutoHideMonitor(parent, screenBounds, out _) };
                else
                {
                    Native.GetWindowThreadProcessId(parent, out hostProcessId);
                    nativeOccupancy = CollectNativeOccupancy(parent, ownChild, screenBounds, clientBounds,
                        hostProcessId, taskListContainers, primaryShellWrappers, primaryTaskListWindows,
                        nativeTrayChildren, nativeSabTray, out trayNotifyRect, out startButtonRect,
                        out nativeChildInventory);
                    // Remember whether a panel was installed so the placement requires breathing
                    // room and the diagnostic probe knows the installed slot.
                    previous = ownChild != IntPtr.Zero && Native.IsWindowVisible(ownChild) &&
                        Native.GetWindowRect(ownChild, out var oldBounds)
                        ? new Rect(oldBounds.Left - screenBounds.Left, oldBounds.Top - screenBounds.Top,
                            oldBounds.Right - oldBounds.Left, oldBounds.Bottom - oldBounds.Top)
                        : null;
                }
            }
        }
        finally
        {
            Native.SetThreadDpiAwarenessContext(previousContext);
            nativeMs = ElapsedMilliseconds(nativeStarted);
        }
        if (earlySnapshot is not null)
            return earlySnapshot with { Timings = new(nativeMs, 0, 0, uiaStatus, 0, 0, 0, 0) };

        // StartAllBack publishes its app band as a window property. Once decoded and validated
        // inside the taskbar band it becomes a real semantic obstacle, never just a log token.
        // Legacy StartAllBack builds (TaskbandHWND / LegacyTaskbar=1) publish no TaskListRect;
        // their band is rebuilt from the native task-list and task-switch windows instead.
        IntPtr startAllBackRaw = Native.GetPropW(parent, "TaskListRect");
        IntPtr centerShiftRaw = Native.GetPropW(parent, "CenterShift");
        bool hasCenterShift = centerShiftRaw != IntPtr.Zero &&
            TryDecodeCenterShift(centerShiftRaw.ToInt64(), out _);
        int startAllBackCenterMode = ReadStartAllBackCenterIcons();
        IntPtr taskbandWindow = Native.GetPropW(parent, "TaskbandHWND");
        string taskbandClass = taskbandWindow != IntPtr.Zero ? ReadClassName(taskbandWindow) : "";
        bool taskbandSameProcess = taskbandWindow != IntPtr.Zero &&
            Native.GetWindowThreadProcessId(taskbandWindow, out uint taskbandPid) != 0 &&
            taskbandPid == hostProcessId;
        bool taskbandDescendant = taskbandWindow != IntPtr.Zero && Native.IsChild(parent, taskbandWindow);
        bool startAllBackProperty = startAllBackRaw != IntPtr.Zero || centerShiftRaw != IntPtr.Zero;
        bool startAllBackLegacy = IsStartAllBackLegacyActive(
            HasStartAllBackLegacyContext(ReadStartAllBackLegacyTaskbar(), startAllBackProperty),
            taskbandClass, taskbandSameProcess, taskbandDescendant);
        int winAl = ReadTaskbarAlValue();
        string centerShiftToken = centerShiftRaw == IntPtr.Zero ? "none"
            : $"0x{centerShiftRaw.ToInt64():X}";
        Rect startAllBackBand = Rect.Empty;
        Rect startAllBackScreen = Rect.Empty;
        bool startAllBackDecoded = startAllBackRaw != IntPtr.Zero &&
            TryDecodeStartAllBackTaskListRect(startAllBackRaw.ToInt64(), out startAllBackScreen);
        bool startAllBackBandValid = startAllBackRaw != IntPtr.Zero &&
            TryGetStartAllBackBandRect(startAllBackRaw.ToInt64(), screenBounds, clientBounds, out startAllBackBand);
        if (!startAllBackBandValid && startAllBackLegacy)
        {
            Rect legacyTaskList = Rect.Empty, legacyTaskSw = Rect.Empty;
            foreach (NativeChildDescriptor child in nativeChildInventory)
            {
                if (!child.Visible || child.Bounds.IsEmpty) continue;
                if (legacyTaskList.IsEmpty && child.ClassName == "MSTaskListWClass")
                    legacyTaskList = child.Bounds;
                if (legacyTaskSw.IsEmpty && child.ClassName == "MSTaskSwWClass")
                    legacyTaskSw = child.Bounds;
            }
            if (TryBuildStartAllBackBand(legacyTaskList, legacyTaskSw, clientBounds, out Rect legacyBand))
            {
                startAllBackBand = legacyBand;
                startAllBackBandValid = true;
            }
        }
        Rect startAllBackClient = startAllBackDecoded
            ? ToClientRectangle(startAllBackScreen, screenBounds, clientBounds) : Rect.Empty;
        bool startAllBackTogether = startAllBackBandValid && startAllBackCenterMode == 2;
        bool startAllBackCentered = startAllBackBandValid &&
            (startAllBackTogether || (startAllBackLegacy && startAllBackCenterMode is 1 or 2));
        Rect sabWidgetRect = Rect.Empty;
        bool sabSearchPresent = false, sabTaskViewPresent = false;
        foreach ((string title, Rect bounds) in nativeSabTray)
        {
            if (sabWidgetRect.IsEmpty && title.Contains("Widget", StringComparison.OrdinalIgnoreCase))
                sabWidgetRect = bounds;
            if (title.Contains("Search", StringComparison.OrdinalIgnoreCase)) sabSearchPresent = true;
            if (title.Contains("Task view", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("Task View", StringComparison.OrdinalIgnoreCase)) sabTaskViewPresent = true;
        }
        string startAllBackToken = startAllBackRaw == IntPtr.Zero ? "none"
            : !startAllBackDecoded
                ? $"raw:0x{startAllBackRaw.ToInt64():X16},rect:invalid,centerShift={centerShiftToken}"
                : startAllBackBandValid
                    ? $"raw:0x{startAllBackRaw.ToInt64():X16},rect:{(int)startAllBackClient.Left},{(int)startAllBackClient.Top},{(int)startAllBackClient.Width},{(int)startAllBackClient.Height},centerShift={centerShiftToken},centerMode={startAllBackCenterMode}"
                    : startAllBackClient.IsEmpty
                        ? $"raw:0x{startAllBackRaw.ToInt64():X16},rect:outside,centerShift={centerShiftToken},centerMode={startAllBackCenterMode}"
                        : $"raw:0x{startAllBackRaw.ToInt64():X16},rect:untrusted,centerShift={centerShiftToken},centerMode={startAllBackCenterMode}";

        // Native-only fingerprint: UI Automation timeouts must not force a hide while the
        // native taskbar windows are provably unchanged. StartAllBack's band is included so a
        // movement of its app group also invalidates slot retention.
        IEnumerable<Rect> nativeFingerprintRuns = nativeOccupancy
            .Concat(taskListContainers).Concat(primaryShellWrappers);
        if (!startAllBackBand.IsEmpty) nativeFingerprintRuns = nativeFingerprintRuns.Concat([startAllBackBand]);
        long nativeFingerprint = OccupancyFingerprint(nativeFingerprintRuns.ToArray());
        long? previousNativeFingerprint;
        lock (HostCacheGate)
        {
            previousNativeFingerprint = LastNativeFingerprints.TryGetValue(parent, out long priorNative)
                ? priorNative : null;
            LastNativeFingerprints[parent] = nativeFingerprint;
            if (LastNativeFingerprints.Count > 8) LastNativeFingerprints.Clear();
            LastNativeFingerprints[parent] = nativeFingerprint;
        }

        IntPtr[] taskListWindows = primaryTaskListWindows.ToArray();
        // Native toolbar probe first: TB_BUTTONCOUNT/TB_GETITEMRECT reads the real app buttons
        // without hiding the panel. UIA supplies the remaining semantic rectangles.
        long toolbarStarted = Stopwatch.GetTimestamp();
        IReadOnlyList<Rect> toolbarScreenButtons = taskListWindows.Length > 0
            ? ProbeToolbarButtons(parent, taskListWindows) ?? []
            : [];
        toolbarMs = ElapsedMilliseconds(toolbarStarted);
        long uiaStarted = Stopwatch.GetTimestamp();
        TaskbarAutomationProbeResult<AutomationOccupancy> supplemental = await AutomationProbeCoordinator
            .TryRunAsync(
                () => Task.Run(() => CollectAutomationOccupancy(parent, awarenessContext, taskListWindows)),
                Task.Delay(TaskbarPanelPolicy.UiAutomationTimeout))
            .ConfigureAwait(false);
        uiaMs = ElapsedMilliseconds(uiaStarted);
        uiaStatus = supplemental.Status;
        IReadOnlyList<Rect> ToClient(IReadOnlyList<Rect> rectangles) => rectangles
            .Select(rectangle => ToClientRectangle(rectangle, screenBounds, clientBounds))
            .Where(rectangle => !rectangle.IsEmpty).ToArray();
        bool uiaCompleted = supplemental.Status == TaskbarAutomationProbeStatus.Completed;
        int uiaInBand = uiaCompleted ? supplemental.Value.InBandCount : 0;
        int uiaOutOfBand = uiaCompleted ? supplemental.Value.OutOfBandCount : 0;
        bool uiaMenuOpen = uiaCompleted && supplemental.Value.MenuOpen;
        bool uiaOverlayOpen = HasUiaOverlayEvidence(uiaCompleted, uiaOutOfBand, uiaMenuOpen);
        string shellOverlayToken = DetectShellOverlay(parent, hostProcessId);
        if (shellOverlayToken.Length == 0 && IsTaskbarMenuOpen(parent)) shellOverlayToken = "menu";
        bool shellOverlayOpen = shellOverlayToken.Length > 0;
        bool overlayOpen = shellOverlayOpen || uiaOverlayOpen;
        string overlayToken = !overlayOpen ? "none" : shellOverlayOpen ? shellOverlayToken : "uia";
        IReadOnlyList<Rect> accessibleScreenButtons = uiaCompleted ? supplemental.Value.AccessibleTaskButtons : [];
        IReadOnlyList<Rect> accessibleClientButtons = uiaCompleted ? ToClient(accessibleScreenButtons) : [];
        IReadOnlyList<Rect> uiaTaskClientButtons = uiaCompleted ? ToClient(supplemental.Value.TaskButtons) : [];
        int uiaTaskButtonCount = uiaTaskClientButtons.Count;
        Rect widgetsButtonClient = uiaCompleted
            ? ToClientRectangle(supplemental.Value.WidgetButton, screenBounds, clientBounds)
            : Rect.Empty;
        Rect overflowButtonClient = uiaCompleted
            ? ToClientRectangle(supplemental.Value.OverflowButton, screenBounds, clientBounds)
            : Rect.Empty;
        IReadOnlyList<Rect> occupied = ResolveOccupancy(nativeOccupancy, taskListContainers, primaryShellWrappers,
            uiaCompleted ? ToClient(supplemental.Value.Controls) : [],
            uiaTaskClientButtons, supplemental.Status,
            accessibleClientButtons,
            uiaCompleted && supplemental.Value.AccessibleReadCompleted, out bool shellWrappersDropped);
        IReadOnlyList<Rect> toolbarClientButtons = toolbarScreenButtons
            .Select(rectangle => ToClientRectangle(rectangle, screenBounds, clientBounds))
            .Where(rectangle => !rectangle.IsEmpty).ToArray();
        if (toolbarClientButtons.Count > 0)
            occupied = occupied.Concat(toolbarClientButtons).ToArray();
        IReadOnlyList<Rect> knownAppButtons = accessibleClientButtons
            .Concat(toolbarClientButtons).Concat(uiaTaskClientButtons).ToArray();
        if (!overflowButtonClient.IsEmpty)
            knownAppButtons = knownAppButtons.Concat([overflowButtonClient]).ToArray();

        IReadOnlyList<AutomationElementDescriptor> uiaElements = uiaCompleted && supplemental.Value.Elements is { } rawElements
            ? rawElements.Select(descriptor => descriptor with
                {
                    Bounds = ToClientRectangle(descriptor.Bounds, screenBounds, clientBounds)
                })
                .Where(descriptor => !descriptor.Bounds.IsEmpty).ToArray()
            : [];
        bool verticalTaskbar = clientBounds.Height > clientBounds.Width;
        IReadOnlyList<Rect> appEvidenceButtons;
        bool appEvidenceComplete;
        if (uiaTaskClientButtons.Count > 0)
        {
            appEvidenceButtons = uiaTaskClientButtons;
            appEvidenceComplete = uiaCompleted;
        }
        else if (toolbarClientButtons.Count > 0)
        {
            appEvidenceButtons = toolbarClientButtons;
            appEvidenceComplete = true;
        }
        else
        {
            appEvidenceButtons = accessibleClientButtons;
            appEvidenceComplete = uiaCompleted && supplemental.Value.AccessibleReadCompleted;
        }
        bool appButtonsConsistent = startAllBackBandValid &&
            AreAppButtonsConsistent(appEvidenceButtons, startAllBackBand, verticalTaskbar, appEvidenceComplete);
        double? trayStartHint = null;
        string traySource = "none";
        if (clientBounds.Width > 0 && clientBounds.Height > 0)
        {
            double axisLength = verticalTaskbar ? clientBounds.Height : clientBounds.Width;
            IReadOnlyList<(string ClassName, Rect Bounds)> uiaTrayChildren = uiaCompleted &&
                supplemental.Value.TrayElements is { Count: > 0 } rawTrayElements
                ? rawTrayElements
                    .Select(item => (item.ClassName,
                        ToClientRectangle(item.Bounds, screenBounds, clientBounds)))
                    .Where(item => !item.Item2.IsEmpty).ToArray()
                : [];
            (double? Boundary, string Source) resolvedTray = TaskbarFreshnessPolicy.ResolveTrayBoundary(
                verticalTaskbar, axisLength, dpi,
                trayNotifyRect.IsEmpty ? null : trayNotifyRect, trayNotifyRect.IsEmpty ? 0 : dpi,
                nativeTrayChildren, lastTrayHint, lastTrayHintDpi, uiaTrayChildren);
            trayStartHint = resolvedTray.Boundary;
            traySource = resolvedTray.Source;
        }
        // One consistent semantic obstacle list from native windows, UIA controls, accessible
        // task buttons, and native toolbar buttons. The widgets/weather button is added even when
        // it is not part of the interactive control set, so the panel always stops before it.
        // StartAllBack exposes its widgets button only as an SIBTrayButton title when UIA misses it.
        Rect effectiveWidgetButton = widgetsButtonClient.IsEmpty ? sabWidgetRect : widgetsButtonClient;
        IReadOnlyList<Rect> anchorOccupancy = effectiveWidgetButton.IsEmpty
            ? occupied
            : occupied.Concat([effectiveWidgetButton]).ToArray();
        if (!overflowButtonClient.IsEmpty)
            anchorOccupancy = anchorOccupancy.Concat([overflowButtonClient]).ToArray();
        if (ShouldAddLegacyStartAllBackBandObstacle(startAllBackLegacy, startAllBackBandValid,
                appButtonsConsistent, appEvidenceComplete, appEvidenceButtons.Count))
            anchorOccupancy = anchorOccupancy.Concat([startAllBackBand]).ToArray();
        else if (startAllBackBandValid)
            anchorOccupancy = anchorOccupancy.Concat(TaskbarPanelLayout.StartAllBackBandLeadingGaps(
                startAllBackBand, appEvidenceButtons, verticalTaskbar)).ToArray();
        if (startAllBackCentered)
        {
            Rect phantomStart = !startButtonRect.IsEmpty
                ? startButtonRect
                : uiaCompleted && !supplemental.Value.StartButton.IsEmpty
                    ? ToClientRectangle(supplemental.Value.StartButton, screenBounds, clientBounds)
                    : Rect.Empty;
            anchorOccupancy = TaskbarSemanticLayout.DropPhantomLeadingStart(anchorOccupancy,
                phantomStart, startAllBackBand, Math.Max(2, Math.Ceiling(4 * (dpi / 96d))));
        }
        long fingerprint = OccupancyFingerprint(anchorOccupancy);
        string slotProbeDetail = "";
        if (SlotProbeEnabled && previous is Rect previousSlot && ownChild != IntPtr.Zero)
        {
            long probeNow = Environment.TickCount64;
            bool probeDue = false;
            lock (SlotProbeGate)
            {
                long lastProbe = LastSlotProbeTicks.TryGetValue(parent, out long tick) ? tick : long.MinValue / 2;
                if (probeNow - lastProbe >= SlotProbeIntervalMs)
                {
                    LastSlotProbeTicks[parent] = probeNow;
                    probeDue = true;
                }
            }
            if (probeDue)
            {
                // Diagnostic-only: report semantic occupancy overlapping the installed slot.
                slotProbeDetail = TaskbarSlotProbeFormatter.Format(previousSlot, anchorOccupancy,
                    supplemental.Status, uiaCompleted ? supplemental.Value.Controls.Count : 0,
                    uiaElements, nativeChildInventory);
            }
        }
        TaskbarCaptureTimings captureTimings = new(nativeMs, toolbarMs, uiaMs, uiaStatus, 0, 0, 0, 0);
        // Alignment comes from the Start button rectangle first: StartAllBack keeps TaskbarAl=0
        // while drawing a centered Start. A retained Start-rectangle anchor survives a momentary
        // missing rectangle only while host geometry and taskbar layout are unchanged; registry
        // follows.
        Rect startForAlignment = !startButtonRect.IsEmpty
            ? startButtonRect
            : uiaCompleted && !supplemental.Value.StartButton.IsEmpty
                ? ToClientRectangle(supplemental.Value.StartButton, screenBounds, clientBounds)
                : Rect.Empty;
        bool startMeasured = TaskbarSemanticLayout.TryMeasureCenteredFromStart(startForAlignment,
            clientBounds.Width, clientBounds.Height, out bool fromStart);
        bool hostGeometryUnchanged = previousAlignment is { } priorAlignment &&
            priorAlignment.Dpi == dpi &&
            priorAlignment.HostBounds.Left == screenBounds.Left &&
            priorAlignment.HostBounds.Top == screenBounds.Top &&
            priorAlignment.HostBounds.Width == screenBounds.Width &&
            priorAlignment.HostBounds.Height == screenBounds.Height;
        bool layoutUnchanged = hostGeometryUnchanged &&
            (previousFingerprint is not long priorFingerprint || priorFingerprint == fingerprint);
        (bool Centered, string Source) alignment = TaskbarFreshnessPolicy.ResolveAlignment(
            startMeasured, fromStart, ReadCenteredAlignment(),
            hostGeometryUnchanged, previousAlignment?.Centered, previousAlignment?.Source ?? "",
            layoutUnchanged);
        alignment = startAllBackLegacy
            ? TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(alignment.Centered, alignment.Source,
                startAllBackCenterMode, startAllBackLegacy)
            : TaskbarSemanticLayout.ApplyStartAllBackCenterMode(alignment.Centered,
                alignment.Source, startAllBackCenterMode, startAllBackBandValid, hasCenterShift);
        bool centeredAlignment = alignment.Centered;
        string alignmentSource = alignment.Source;
        // Two anchors only: leading corner when Start is centered, before the tray when Start is
        // left. Semantic occupancy feeds the same anchors; no middle gap search, and no fit means
        // hide.
        double trayBoundary = trayStartHint ?? (verticalTaskbar ? clientBounds.Height : clientBounds.Width);
        double trayTolerance = Math.Max(2, Math.Ceiling(4 * (dpi / 96d)));
        double lastContentEnd = 0;
        foreach (Rect rectangle in anchorOccupancy)
        {
            double start = verticalTaskbar ? rectangle.Top : rectangle.Left;
            double end = verticalTaskbar ? rectangle.Bottom : rectangle.Right;
            // UIA tray buttons can start slightly before TrayNotifyWnd; runs crossing the tray
            // boundary within the tolerance are tray chrome, not app content.
            if (trayStartHint is double boundary && start >= boundary - trayTolerance && end > boundary) continue;
            if (end > lastContentEnd) lastContentEnd = end;
        }
        double normalPanelAlong = Math.Ceiling(144 * (dpi / 96d));
        bool probePeriodically = TaskbarFreshnessPolicy.ShouldProbePeriodically(
            trayBoundary, lastContentEnd, normalPanelAlong);
        IReadOnlyList<Rect> freshnessOccupied = toolbarScreenButtons.Count > 0
            ? toolbarScreenButtons : accessibleScreenButtons;
        int evidenceButtonCount = accessibleClientButtons.Count + toolbarClientButtons.Count +
            uiaTaskClientButtons.Count;
        // Dropped wrappers with no mapped app buttons and no validated StartAllBack band leave
        // only Start/tray chrome in semantic occupancy: any slot would land inside the
        // unexposed app group. Hide instead of covering buttons. Legacy left-aligned StartAllBack
        // keeps the band authoritative only while the mapped buttons agree with the band.
        bool bandAuthoritative = IsStartAllBackBandAuthoritative(startAllBackLegacy,
            centeredAlignment, startAllBackBandValid, appButtonsConsistent);
        bool effectiveWrappersDropped = shellWrappersDropped &&
            !(startAllBackLegacy && appButtonsConsistent && startAllBackBandValid);
        bool legacyLeftUnverified = startAllBackLegacy && !centeredAlignment && shellWrappersDropped &&
            !(appButtonsConsistent && startAllBackBandValid);
        bool trustworthy = !legacyLeftUnverified &&
            HasTrustworthyOccupancy(effectiveWrappersDropped, evidenceButtonCount, bandAuthoritative);
        TaskbarHostKey hostKey = new(centeredAlignment, verticalTaskbar, dpi,
            screenBounds.Left, screenBounds.Top, screenBounds.Width, screenBounds.Height);
        bool? resolvedPreviousCompact = TaskbarVariantPolicy.ResolvePreviousCompact(previousVariant, hostKey);
        if (previousVariant is null && previousCompact is bool legacyCompact)
            resolvedPreviousCompact = legacyCompact;
        TaskbarAlignmentMemory alignmentMemory = new(centeredAlignment, alignmentSource, dpi, screenBounds);
        // Hysteresis: a hidden panel needs the stricter 2x gap before it may appear, while an
        // already visible panel only needs the normal 1x gap to stay.
        double? centeredLeadingLimit = ResolveCenteredLeadingLimit(centeredAlignment, verticalTaskbar,
            startForAlignment, startAllBackBandValid, startAllBackCentered, startAllBackCenterMode,
            startAllBackBand);
        // A primary taskbar must prove its Start button before a slot is trusted: a partial UIA
        // read during a shell rebuild used to report only three runs and placed the panel over
        // the weather. Secondary taskbars have no Start button, so they skip that requirement.
        bool primaryHost = string.Equals(ReadClassName(parent), "Shell_TrayWnd", StringComparison.Ordinal);
        bool startEvidence = !primaryHost || startMeasured;
        bool evidenceComplete = TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(
            anchorOccupancy.Count > 0, trayStartHint is not null, uiaStatus, startEvidence);
        TaskbarPanelPlacement? placement = trustworthy && evidenceComplete
            ? TaskbarSemanticLayout.FindAnchorPlacement(clientBounds.Width, clientBounds.Height,
                dpi / 96d, anchorOccupancy, centeredAlignment, trayStartHint,
                reserveBreathingRoom: previous is null,
                previousCompact: resolvedPreviousCompact,
                centeredLeadingLimit: centeredLeadingLimit,
                widgetsButton: effectiveWidgetButton,
                knownAppButtons: knownAppButtons,
                appGroupAuthoritative: bandAuthoritative)
            : null;
        // MSAA hit-test guard: a candidate slot that lands on a task button child is never used.
        string slotHit = "skip";
        if (placement is TaskbarPanelPlacement candidateSlot)
        {
            IReadOnlyList<IntPtr> hitWindows = taskbandWindow != IntPtr.Zero
                ? taskListWindows.Append(taskbandWindow).ToArray()
                : taskListWindows;
            if (ShouldRunAccessibleSlotHit(appEvidenceComplete, appEvidenceButtons.Count))
            {
                slotHit = ProbeSlotHitToken(hitWindows, candidateSlot.Bounds, screenBounds);
                if (!ShouldAcceptSlotHit(slotHit)) placement = null;
            }
        }
        // Missing evidence (timeout, incomplete UIA, shell flyout modal state) is not proof of
        // a full taskbar. Keep the installed slot while native windows are provably unchanged;
        // the next capture retries in about half a second. Complete no-fit evidence still hides.
        string retainedReason = "";
        bool retainedTimeout = false;
        if (placement is null && previous is Rect retainedSlot)
        {
            retainedTimeout = TaskbarFreshnessPolicy.ShouldRetainOnTimeout(uiaStatus, true,
                hostGeometryUnchanged, previousNativeFingerprint, nativeFingerprint);
            bool retainedIncomplete = retainedTimeout ||
                TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true,
                    hostGeometryUnchanged, previousNativeFingerprint, nativeFingerprint);
            if (retainedIncomplete)
            {
                long nowMs = Environment.TickCount64;
                lock (HostCacheGate)
                {
                    if (!IncompleteRetentionStartedMs.TryGetValue(parent, out long startedMs))
                    {
                        startedMs = nowMs;
                        IncompleteRetentionStartedMs[parent] = startedMs;
                        if (IncompleteRetentionStartedMs.Count > 16) IncompleteRetentionStartedMs.Clear();
                        IncompleteRetentionStartedMs[parent] = startedMs;
                    }
                    retainedIncomplete = TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(
                        evidenceComplete, true, hostGeometryUnchanged, previousNativeFingerprint,
                        nativeFingerprint, nowMs - startedMs);
                }
            }
            else
            {
                lock (HostCacheGate) IncompleteRetentionStartedMs.Remove(parent);
            }
            if (retainedTimeout || retainedIncomplete)
            {
                bool retainedMini = resolvedPreviousCompact is not true &&
                    IsMiniPlacementSlot(retainedSlot, verticalTaskbar, dpi / 96d);
                placement = new TaskbarPanelPlacement(retainedSlot, resolvedPreviousCompact is true,
                    verticalTaskbar, retainedMini);
                retainedReason = retainedTimeout ? "retained-timeout" : "retained-incomplete";
            }
        }
        if (placement is not null || evidenceComplete)
        {
            lock (HostCacheGate) IncompleteRetentionStartedMs.Remove(parent);
        }
        // A shell flyout/overlay (Start, Search, Task View, overflow, menu) can inject UIA noise
        // or move focus without changing the taskbar. Keep the verified slot while geometry and
        // the native layout fingerprint stay identical.
        if (overlayOpen && previous is Rect overlaySlot && hostGeometryUnchanged &&
            previousNativeFingerprint is long overlayNativeFingerprint &&
            overlayNativeFingerprint == nativeFingerprint)
        {
            placement = new TaskbarPanelPlacement(overlaySlot, resolvedPreviousCompact is true,
                verticalTaskbar, resolvedPreviousCompact is not true &&
                IsMiniPlacementSlot(overlaySlot, verticalTaskbar, dpi / 96d));
            retainedReason = "retained-overlay";
        }
        double firstAlong = double.NaN;
        foreach (Rect rectangle in anchorOccupancy)
        {
            double candidateStart = verticalTaskbar ? rectangle.Top : rectangle.Left;
            if (double.IsNaN(firstAlong) || candidateStart < firstAlong) firstAlong = candidateStart;
        }
        string firstToken = double.IsFinite(firstAlong)
            ? Math.Round(firstAlong).ToString(CultureInfo.InvariantCulture) : "none";
        string appEndToken = Math.Round(lastContentEnd).ToString(CultureInfo.InvariantCulture);
        string trayToken = Math.Round(trayBoundary).ToString(CultureInfo.InvariantCulture);
        string startRectToken = startForAlignment.IsEmpty ? "none" :
            $"{(int)startForAlignment.Left},{(int)startForAlignment.Top}," +
            $"{(int)startForAlignment.Width},{(int)startForAlignment.Height}";
        string previousCompactToken = resolvedPreviousCompact is true ? "true"
            : resolvedPreviousCompact is false ? "false" : "none";
        string uiaToken = uiaStatus switch
        {
            TaskbarAutomationProbeStatus.Completed => "completed",
            TaskbarAutomationProbeStatus.TimedOut => "timedOut",
            _ => "failed"
        };
        string widgetToken = widgetsButtonClient.IsEmpty ? "none" :
            $"{(int)widgetsButtonClient.Left},{(int)widgetsButtonClient.Right}";
        string overflowToken = FormatOverflowToken(verticalTaskbar, overflowButtonClient);
        string sabTokens = FormatStartAllBackTokens(startAllBackLegacy, startAllBackCenterMode,
            centeredAlignment, winAl, effectiveWidgetButton, sabSearchPresent, sabTaskViewPresent,
            verticalTaskbar, startAllBackBand, appButtonsConsistent, slotHit);
        string BuildPlacementDetail(string reason) =>
            $"reason={reason} align={(centeredAlignment ? "centered" : "leading")} " +
            $"alignSource={alignmentSource} firstStart={firstToken} appEnd={appEndToken} " +
            $"tray={trayToken} traySource={traySource} " +
            $"previousVisible={(previous is not null ? "true" : "false")} previousCompact={previousCompactToken} " +
            $"startRect={startRectToken} " +
            $"uia={uiaToken} uiaMs={uiaMs} " +
            $"runs={anchorOccupancy.Count} evidence={evidenceButtonCount} " +
            $"toolbarButtons={toolbarClientButtons.Count} " +
            $"uiaTaskButtons={uiaTaskButtonCount} widget={widgetToken} overflow={overflowToken} " +
            $"uiaInBand={uiaInBand} uiaOutBand={uiaOutOfBand} " +
            $"uiaMenu={(uiaMenuOpen ? "true" : "false")} overlay={overlayToken} " +
            $"mini={(placement is { Mini: true } ? "true" : "false")} " +
            $"sab={startAllBackToken} {sabTokens} rejectReason={reason}";
        if (placement is not TaskbarPanelPlacement selected)
        {
            string missReason = !evidenceComplete ? "incomplete" : trustworthy ? "no-fit" : "untrusted";
            return new(parent, screenBounds, dpi, null, "Taskbar penuh. Panel menunggu posisi baru.")
            {
                OccupancyFingerprintValue = fingerprint,
                NativeFingerprintValue = nativeFingerprint,
                WidgetRect = widgetsButtonClient,
                AccessibleButtonRects = accessibleScreenButtons,
                TaskListWindows = taskListWindows,
                FreshnessOccupied = freshnessOccupied,
                NativeToolbarButtonCount = toolbarClientButtons.Count,
                ProbePeriodically = probePeriodically,
                UiaMenuOpen = uiaMenuOpen,
                ShellOverlayOpen = overlayOpen,
                IncompleteEvidence = !evidenceComplete,
                AccessibleButtonCount = accessibleScreenButtons.Count,
                ShellWrappersDropped = shellWrappersDropped,
                Timings = captureTimings,
                CenteredAlignment = centeredAlignment,
                AlignmentSource = alignmentSource,
                StartRect = startForAlignment,
                TrayBoundaryHint = trayStartHint,
                TrayBoundaryDpi = trayStartHint is not null ? dpi : 0,
                AlignmentMemory = alignmentMemory,
                SlotProbeDetail = slotProbeDetail,
                PlacementDetail = BuildPlacementDetail(missReason)
            };
        }
        Rect slot = selected.Bounds;
        return new(parent, screenBounds, dpi, slot, selected.Mini
            ? "Panel ringkas satu baris aktif. Klik untuk membuka Detail."
            : selected.Compact
                ? "Panel ringkas aktif. Klik untuk membuka Detail."
                : "Panel taskbar aktif. Klik untuk membuka Detail.")
        {
            Compact = selected.Compact,
            Mini = selected.Mini,
            Vertical = selected.Vertical,
            AutomationOccupancyVerified = uiaCompleted,
            CenteredAlignment = centeredAlignment,
            AlignmentSource = alignmentSource,
            StartRect = startForAlignment,
            TrayBoundaryHint = trayStartHint,
            TrayBoundaryDpi = trayStartHint is not null ? dpi : 0,
            VariantMemory = TaskbarVariantPolicy.Remember(selected.Compact, hostKey),
            AlignmentMemory = alignmentMemory,
            SlotProbeDetail = slotProbeDetail,
            PlacementDetail = BuildPlacementDetail(retainedReason.Length > 0 ? retainedReason : "placed"),
            OccupancyFingerprintValue = fingerprint,
            NativeFingerprintValue = nativeFingerprint,
            WidgetRect = widgetsButtonClient,
            AccessibleButtonRects = accessibleScreenButtons,
            TaskListWindows = taskListWindows,
            FreshnessOccupied = freshnessOccupied,
            NativeToolbarButtonCount = toolbarClientButtons.Count,
            ProbePeriodically = probePeriodically,
            UiaMenuOpen = uiaMenuOpen,
            ShellOverlayOpen = overlayOpen,
            AccessibleButtonCount = accessibleScreenButtons.Count,
            ShellWrappersDropped = shellWrappersDropped,
            Timings = captureTimings
        };
    }

    private static long ElapsedMilliseconds(long startedTimestamp) =>
        (long)Math.Round(Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds,
            MidpointRounding.AwayFromZero);

    /// <summary>
    /// Reads task buttons from verified native task-list toolbars using TB_BUTTONCOUNT and
    /// TB_GETITEMRECT. Returns null when no toolbar reported a usable button list.
    /// </summary>
    /// <param name="host">Taskbar host window whose DPI awareness context is used.</param>
    /// <param name="windows">Verified primary task-list wrapper handles.</param>
    /// <returns>Task button rectangles in screen coordinates, or null when the probe yields nothing.</returns>
    internal static IReadOnlyList<Rect>? ProbeToolbarButtons(IntPtr host, IReadOnlyList<IntPtr> windows)
    {
        if (!OperatingSystem.IsWindows() || host == IntPtr.Zero || windows.Count == 0) return null;
        IntPtr awareness = Native.GetWindowDpiAwarenessContext(host);
        IntPtr previous = awareness != IntPtr.Zero ? Native.SetThreadDpiAwarenessContext(awareness) : IntPtr.Zero;
        try
        {
            return ReadToolbarButtons(windows);
        }
        finally
        {
            if (previous != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(previous);
        }
    }

    private const int ToolbarButtonLimit = 64;

    private static IReadOnlyList<Rect>? ReadToolbarButtons(IReadOnlyList<IntPtr> windows)
    {
        var buttons = new List<Rect>();
        int bufferSize = Marshal.SizeOf<Native.Bounds>();
        var budget = new TaskbarProbeBudget(TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs,
            TaskbarPanelPolicy.ToolbarSendTimeoutMs, () => Environment.TickCount64);
        foreach (IntPtr window in windows)
        {
            if (!budget.TryGetSendTimeoutMs(out long countTimeoutMs)) break;
            if (!Native.IsWindow(window)) continue;
            if (Native.GetWindowThreadProcessId(window, out uint processId) == 0 || processId == 0) continue;
            IntPtr process = Native.OpenProcess(0x0008 | 0x0010 | 0x0020, false, processId);
            if (process == IntPtr.Zero) continue;
            IntPtr remote = IntPtr.Zero;
            try
            {
                if (!TrySendToolbar(window, 0x0418, IntPtr.Zero, IntPtr.Zero, (uint)countTimeoutMs,
                        out IntPtr countResult)) continue;
                long count = countResult.ToInt64();
                if (count <= 0 || count > ToolbarButtonLimit) continue;
                remote = Native.VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)bufferSize, 0x3000, 0x04);
                if (remote == IntPtr.Zero) continue;
                var origin = new Native.ClientPoint();
                if (!Native.ClientToScreen(window, ref origin)) continue;
                bool allRead = true;
                var windowButtons = new List<Rect>((int)count);
                for (int index = 0; index < count; index++)
                {
                    if (!budget.TryGetSendTimeoutMs(out long rectTimeoutMs))
                    {
                        allRead = false;
                        break;
                    }
                    if (!TrySendToolbar(window, 0x041D, new IntPtr(index), remote, (uint)rectTimeoutMs,
                            out IntPtr rectResult) ||
                        rectResult == IntPtr.Zero)
                    {
                        allRead = false;
                        break;
                    }
                    if (!Native.ReadProcessMemory(process, remote, out Native.Bounds bounds,
                        (UIntPtr)bufferSize, out _))
                    {
                        allRead = false;
                        break;
                    }
                    int width = bounds.Right - bounds.Left;
                    int height = bounds.Bottom - bounds.Top;
                    if (width <= 0 || height <= 0) continue;
                    windowButtons.Add(new Rect(origin.X + bounds.Left, origin.Y + bounds.Top, width, height));
                }
                if (allRead && windowButtons.Count > 0) buttons.AddRange(windowButtons);
            }
            finally
            {
                if (remote != IntPtr.Zero) Native.VirtualFreeEx(process, remote, UIntPtr.Zero, 0x8000);
                Native.CloseHandle(process);
            }
        }
        return buttons.Count > 0 ? buttons : null;
    }

    private static bool TrySendToolbar(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint timeoutMs, out IntPtr result)
    {
        result = IntPtr.Zero;
        // SMTO_ABORTIFHUNG with the budgeted short timeout keeps a hung Explorer from stalling capture.
        return Native.SendMessageTimeout(window, message, wParam, lParam, 0x0002, timeoutMs, out result) != IntPtr.Zero;
    }

    // A task-list HWND can cover free space rather than the actual buttons. Remove only observed
    // Explorer wrappers and only with matching, current UIA evidence.
    internal static IReadOnlyList<Rect> ResolveOccupancy(IReadOnlyList<Rect> native,
        IReadOnlyList<Rect> containers, IReadOnlyList<Rect> shellWrappers,
        IReadOnlyList<Rect> controls, IReadOnlyList<Rect> taskButtons,
        TaskbarAutomationProbeStatus status,
        IReadOnlyList<Rect> accessibleTaskButtons, bool accessibleReadCompleted)
        => ResolveOccupancy(native, containers, shellWrappers, controls, taskButtons, status,
            accessibleTaskButtons, accessibleReadCompleted, out _);

    internal static IReadOnlyList<Rect> ResolveOccupancy(IReadOnlyList<Rect> native,
        IReadOnlyList<Rect> containers, IReadOnlyList<Rect> shellWrappers,
        IReadOnlyList<Rect> controls, IReadOnlyList<Rect> taskButtons,
        TaskbarAutomationProbeStatus status,
        IReadOnlyList<Rect> accessibleTaskButtons, bool accessibleReadCompleted,
        out bool shellWrappersDropped)
    {
        shellWrappersDropped = false;
        bool uiaButtonInside = containers.Count == 1 &&
            taskButtons.Any(button => containers[0].Contains(button) && controls.Contains(button));
        bool accessibleButtonInside = containers.Count == 1 && accessibleReadCompleted &&
            accessibleTaskButtons.Any(button => containers[0].Contains(button));
        bool canReplace = status == TaskbarAutomationProbeStatus.Completed &&
            (uiaButtonInside || accessibleButtonInside);
        bool measuredTaskButtons = taskButtons.Count > 0 || accessibleReadCompleted;
        bool canDropShellWrappers = status == TaskbarAutomationProbeStatus.Completed &&
            shellWrappers.Count > 0 && controls.Count > 0 && measuredTaskButtons;
        shellWrappersDropped = canDropShellWrappers;
        IReadOnlyList<Rect> nativeConservative = !canReplace && containers.Count > 0
            ? native.Concat(containers).ToArray() : native;
        if (!canDropShellWrappers && shellWrappers.Count > 0)
            nativeConservative = nativeConservative.Concat(shellWrappers).ToArray();
        IReadOnlyList<Rect> supplementalControls = accessibleReadCompleted
            ? controls.Concat(accessibleTaskButtons).ToArray() : controls;
        return TaskbarPanelPolicy.MergeSupplementalOccupancy(nativeConservative,
            new(status, supplementalControls));
    }

    /// <summary>Returns true when an MSAA child is a visible push-button task button with usable bounds.</summary>
    /// <param name="role">MSAA role value.</param>
    /// <param name="state">MSAA state flags.</param>
    /// <param name="width">Button width in pixels.</param>
    /// <param name="height">Button height in pixels.</param>
    /// <returns>True for a usable task button child.</returns>
    internal static bool IsUsableAccessibleTaskButton(int role, int state, int width, int height)
    {
        const int RoleSystemPushButton = 43;
        const int StateSystemInvisible = 0x00008000;
        const int StateSystemOffscreen = 0x00010000;
        return role == RoleSystemPushButton && width > 0 && height > 0 &&
            (state & (StateSystemInvisible | StateSystemOffscreen)) == 0;
    }

    /// <summary>Recognizes classic primary taskbar wrapper classes that can cover free space.</summary>
    /// <param name="className">Native child window class name.</param>
    /// <returns>True for wrapper classes only valid under the primary taskbar host.</returns>
    internal static bool IsPrimaryShellWrapperClass(string className) =>
        className is "ReBarWindow32" or "MSTaskSwWClass" or "MSTaskListWClass";

    /// <summary>Validates the primary taskbar wrapper ancestry and owning process.</summary>
    /// <param name="hostClass">Taskbar host class name.</param>
    /// <param name="childClass">Candidate wrapper class name.</param>
    /// <param name="ancestorClasses">Classes between the candidate and the host, nearest first.</param>
    /// <param name="sameHostProcess">Whether the candidate and ancestors belong to the host process.</param>
    /// <returns>True when the window is a verified primary taskbar wrapper.</returns>
    internal static bool IsVerifiedPrimaryShellWrapper(string hostClass, string childClass,
        IReadOnlyList<string> ancestorClasses, bool sameHostProcess) =>
        sameHostProcess && hostClass == "Shell_TrayWnd" && IsPrimaryShellWrapperClass(childClass) &&
        ancestorClasses.All(IsPrimaryShellWrapperClass);

    private static bool IsVerifiedPrimaryShellWrapperWindow(IntPtr host, string hostClass, IntPtr window,
        string className, uint hostProcessId)
    {
        if (hostProcessId == 0 || !IsPrimaryShellWrapperClass(className))
            return false;
        if (Native.GetWindowThreadProcessId(window, out uint ownPid) == 0 || ownPid != hostProcessId)
            return false;
        var ancestors = new List<string>();
        IntPtr current = window;
        while (true)
        {
            IntPtr parent = Native.GetParent(current);
            if (parent == IntPtr.Zero || ancestors.Count >= 4) return false;
            if (parent == host)
                return IsVerifiedPrimaryShellWrapper(hostClass, className, ancestors, true);
            if (Native.GetWindowThreadProcessId(parent, out uint parentPid) == 0 || parentPid != hostProcessId)
                return false;
            ancestors.Add(ReadClassName(parent));
            current = parent;
        }
    }

    internal static bool IsSecondaryTaskListContainer(bool windows11, string hostClass, string childClass,
        bool verifiedWorkerChild, Rect bounds, Rect clientBounds, double? trailingEdgeHint = null)
    {
        if (!windows11 || !verifiedWorkerChild || hostClass != "Shell_SecondaryTrayWnd" ||
            childClass != "MSTaskListWClass" || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 ||
            clientBounds.IsEmpty || clientBounds.Width <= 0 || clientBounds.Height <= 0)
            return false;
        bool vertical = clientBounds.Height > clientBounds.Width;
        double length = vertical ? clientBounds.Height : clientBounds.Width;
        double thickness = vertical ? clientBounds.Width : clientBounds.Height;
        double tolerance = Math.Max(2, Math.Min(clientBounds.Width, clientBounds.Height) * 0.12);
        double alongStart = vertical ? bounds.Top : bounds.Left;
        double alongEnd = vertical ? bounds.Bottom : bounds.Right;
        double crossStart = vertical ? bounds.Left : bounds.Top;
        double crossEnd = vertical ? bounds.Right : bounds.Bottom;
        double taskbarTrailing = vertical ? clientBounds.Bottom : clientBounds.Right;
        double trailingEdge = trailingEdgeHint is double hint && double.IsFinite(hint) &&
            hint > 0 && hint <= taskbarTrailing ? hint : taskbarTrailing;
        double crossMin = vertical ? clientBounds.Left : clientBounds.Top;
        double crossMax = vertical ? clientBounds.Right : clientBounds.Bottom;
        double minStart = vertical ? clientBounds.Top : clientBounds.Left;
        double maxEnd = vertical ? clientBounds.Bottom : clientBounds.Right;
        bool trailing = Math.Abs(alongEnd - trailingEdge) <= tolerance;
        bool crossFull = crossStart <= crossMin + tolerance && crossEnd >= crossMax - tolerance;
        bool inside = alongStart >= minStart - tolerance && alongEnd <= maxEnd + tolerance;
        return trailing && crossFull && inside &&
            alongEnd - alongStart >= length * 0.65 && crossEnd - crossStart >= thickness * 0.6;
    }

    /// <summary>Validates that a secondary task-list candidate belongs to Explorer under its
    /// secondary taskbar host, either directly or through WorkerW containers.</summary>
    /// <param name="windows11">True on Windows 11 builds.</param>
    /// <param name="hostClass">Taskbar host window class.</param>
    /// <param name="childClass">Candidate task-list window class.</param>
    /// <param name="intermediateClasses">Classes between the candidate and the host, nearest first.</param>
    /// <param name="childSameHostProcess">Whether the candidate belongs to the host process.</param>
    /// <param name="intermediatesSameHostProcess">Whether every intermediate belongs to the host process.</param>
    /// <returns>True when the ancestry is a verified secondary task-list wrapper.</returns>
    internal static bool IsVerifiedSecondaryTaskListAncestry(bool windows11, string hostClass,
        string childClass, IReadOnlyList<string> intermediateClasses, bool childSameHostProcess,
        bool intermediatesSameHostProcess) =>
        windows11 && hostClass == "Shell_SecondaryTrayWnd" && childClass == "MSTaskListWClass" &&
        childSameHostProcess && intermediatesSameHostProcess && intermediateClasses.Count <= 4 &&
        intermediateClasses.All(className => className == "WorkerW");

    /// <summary>Collects occupied taskbar regions from native child windows.</summary>
    /// <param name="parent">Validated taskbar host handle.</param>
    /// <param name="ownChild">The app-owned popup handle to exclude, or zero.</param>
    /// <param name="screenBounds">Host bounds in screen coordinates.</param>
    /// <param name="clientBounds">Host client bounds in client coordinates.</param>
    /// <param name="hostProcessId">Explorer process owning the validated host.</param>
    /// <param name="taskListContainers">Receives candidate wrappers held until UIA verifies their buttons.</param>
    /// <param name="primaryShellWrappers">Receives verified primary shell wrappers held until UIA confirms controls.</param>
    /// <param name="trayNotifyBounds">Receives the native system tray bounds in client coordinates, or an empty rectangle.</param>
    /// <param name="startButtonBounds">Receives the native Start button bounds in client coordinates, or an empty rectangle.</param>
    /// <returns>Occupied client rectangles.</returns>
    private static List<Rect> CollectNativeOccupancy(IntPtr parent, IntPtr ownChild,
        Rect screenBounds, Rect clientBounds, uint hostProcessId, List<Rect> taskListContainers,
        List<Rect> primaryShellWrappers, List<IntPtr> primaryTaskListWindows,
        List<(string ClassName, Rect Bounds)> nativeTrayChildren,
        List<(string Title, Rect Bounds)> nativeSabTray, out Rect trayNotifyBounds,
        out Rect startButtonBounds, out List<NativeChildDescriptor> childInventory)
    {
        var occupied = new List<Rect>();
        var inventory = new List<NativeChildDescriptor>();
        Rect trayBounds = Rect.Empty;
        Rect startBounds = Rect.Empty;
        bool windows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        string hostClass = ReadClassName(parent);
        Rect trayHint = Rect.Empty;
        IntPtr trayHintWindow = Native.FindWindowEx(parent, IntPtr.Zero, "TrayNotifyWnd", null);
        if (trayHintWindow != IntPtr.Zero && Native.GetWindowRect(trayHintWindow, out Native.Bounds trayHintBounds))
            trayHint = ToClientRectangle(trayHintBounds.ToRect(), screenBounds, clientBounds);
        double? secondaryTrailingHint = trayHint.IsEmpty ? null
            : clientBounds.Height > clientBounds.Width ? trayHint.Top : trayHint.Left;
        Native.EnumWindow callback = (window, _) =>
        {
            if (window == ownChild || Native.IsChild(ownChild, window)) return true;
            string className = ReadClassName(window);
            bool visible = Native.IsWindowVisible(window);
            if (Native.GetWindowRect(window, out Native.Bounds childBounds))
            {
                Rect childRect = ToClientRectangle(childBounds.ToRect(), screenBounds, clientBounds);
                if (!childRect.IsEmpty && inventory.Count < 64)
                    inventory.Add(new NativeChildDescriptor(className, childRect, visible));
            }
            if (!visible) return true;
            if (TaskbarPanelPolicy.IsCompositionHostClass(className)) return true;
            if (Native.GetWindowRect(window, out Native.Bounds bounds))
            {
                Rect rectangle = ToClientRectangle(bounds.ToRect(), screenBounds, clientBounds);
                if (rectangle.IsEmpty) return true;
                if (className == "TrayNotifyWnd" && trayBounds.IsEmpty) trayBounds = rectangle;
                if (className == "Start" && startBounds.IsEmpty) startBounds = rectangle;
                if (className is "SIBTrayButton" or "TrayClockWClass" or "TrayShowDesktopButtonWClass")
                {
                    nativeTrayChildren.Add((className, rectangle));
                    if (className == "SIBTrayButton")
                    {
                        var titleBuffer = new StringBuilder(128);
                        int titleLength = Native.GetWindowTextW(window, titleBuffer, titleBuffer.Capacity);
                        string title = titleLength > 0 ? titleBuffer.ToString() : "";
                        if (title.Length > 0)
                            nativeSabTray.Add((title, rectangle));
                    }
                }
                bool verifiedWorkerChild = false;
                if (windows11 && hostClass == "Shell_SecondaryTrayWnd" && className == "MSTaskListWClass" &&
                    hostProcessId != 0)
                {
                    bool childSameProcess = Native.GetWindowThreadProcessId(window, out uint childPid) != 0 &&
                        childPid == hostProcessId;
                    var intermediateClasses = new List<string>();
                    bool intermediatesSameProcess = true;
                    IntPtr current = window;
                    while (true)
                    {
                        IntPtr ancestor = Native.GetParent(current);
                        if (ancestor == IntPtr.Zero)
                        {
                            intermediatesSameProcess = false;
                            break;
                        }
                        if (ancestor == parent) break;
                        if (intermediateClasses.Count >= 4)
                        {
                            intermediatesSameProcess = false;
                            break;
                        }
                        if (Native.GetWindowThreadProcessId(ancestor, out uint ancestorPid) == 0 ||
                            ancestorPid != hostProcessId) intermediatesSameProcess = false;
                        intermediateClasses.Add(ReadClassName(ancestor));
                        current = ancestor;
                    }
                    verifiedWorkerChild = IsVerifiedSecondaryTaskListAncestry(windows11, hostClass,
                        className, intermediateClasses, childSameProcess, intermediatesSameProcess);
                }
                if (IsSecondaryTaskListContainer(windows11, hostClass, className, verifiedWorkerChild, rectangle, clientBounds, secondaryTrailingHint))
                {
                    taskListContainers.Add(rectangle);
                    primaryTaskListWindows.Add(window);
                }
                else if (IsVerifiedPrimaryShellWrapperWindow(parent, hostClass, window, className, hostProcessId))
                {
                    primaryShellWrappers.Add(rectangle);
                    if (className == "MSTaskListWClass") primaryTaskListWindows.Add(window);
                }
                else occupied.Add(rectangle);
            }
            return true;
        };
        Native.EnumChildWindows(parent, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        trayNotifyBounds = trayBounds;
        startButtonBounds = startBounds;
        childInventory = inventory;
        return occupied;
    }

    private sealed record AutomationOccupancy(IReadOnlyList<Rect> Controls, IReadOnlyList<Rect> TaskButtons,
        IReadOnlyList<Rect> AccessibleTaskButtons, bool AccessibleReadCompleted, Rect StartButton = default,
        IReadOnlyList<AutomationElementDescriptor>? Elements = null, Rect WidgetButton = default,
        int InBandCount = 0, int OutOfBandCount = 0, bool MenuOpen = false, Rect OverflowButton = default,
        IReadOnlyList<(string ClassName, Rect Bounds)>? TrayElements = null);

    /// <summary>Recognizes a visible taskbar menu element from UI Automation identity.</summary>
    /// <param name="controlTypeName">UI Automation control type programmatic name.</param>
    /// <param name="className">UI Automation class name, when already read.</param>
    /// <param name="automationId">UI Automation automation identifier, when already read.</param>
    /// <returns>True for menu containers, menu items, or XAML menu flyout elements.</returns>
    internal static bool IsTaskbarMenuElement(string? controlTypeName, string? className = null,
        string? automationId = null)
    {
        string type = controlTypeName?.Trim() ?? "";
        if (type.EndsWith("MenuItem", StringComparison.Ordinal) ||
            type.EndsWith(".Menu", StringComparison.Ordinal) || type == "Menu") return true;
        return (className?.Contains("MenuFlyout", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (automationId?.Contains("ContextMenu", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>Recognizes a taskbar app button from its UI Automation identity.</summary>
    /// <param name="automationId">UI Automation automation identifier.</param>
    /// <param name="className">UI Automation class name.</param>
    /// <returns>True for a taskbar task-list button.</returns>
    internal static bool IsTaskListButtonElement(string? automationId, string? className) =>
        (automationId?.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase) ?? false) ||
        (className?.StartsWith("Taskbar.TaskListButton", StringComparison.Ordinal) ?? false);

    /// <summary>Recognizes the Windows widgets (weather) button from its UI Automation identity.</summary>
    /// <param name="automationId">UI Automation automation identifier.</param>
    /// <param name="className">UI Automation class name.</param>
    /// <returns>True for the widgets/weather button.</returns>
    /// <summary>Recognizes the Windows 11 taskbar overflow button ("...") from UI Automation identity.</summary>
    /// <param name="automationId">UI Automation automation identifier.</param>
    /// <param name="className">UI Automation class name.</param>
    /// <param name="name">Accessible name, when available.</param>
    /// <returns>True for the overflow control that holds excess app buttons.</returns>
    internal static bool IsOverflowButtonElement(string? automationId, string? className, string? name)
    {
        string id = automationId?.Trim() ?? "";
        if (id.Equals("OverflowButton", StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith(".OverflowButton", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("TaskbarOverflowButton", StringComparison.OrdinalIgnoreCase)) return true;
        string cls = className?.Trim() ?? "";
        if (cls.StartsWith("Taskbar.OverflowButton", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("OverflowButton", StringComparison.OrdinalIgnoreCase)) return true;
        string label = name?.Trim() ?? "";
        return label is "..." or "…" or "···" or "•••";
    }

    /// <summary>Formats an overflow button rectangle as an along-axis start/end log token.</summary>
    /// <param name="vertical">Whether the taskbar runs vertically.</param>
    /// <param name="rectangle">Overflow button rectangle in taskbar client coordinates.</param>
    /// <returns>An empty marker or a start,end pair along the taskbar axis.</returns>
    internal static string FormatOverflowToken(bool vertical, Rect rectangle)
    {
        if (rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0) return "none";
        int start = (int)Math.Round(vertical ? rectangle.Top : rectangle.Left);
        int end = (int)Math.Round(vertical ? rectangle.Bottom : rectangle.Right);
        return $"{start},{end}";
    }

    /// <summary>Recognizes the Windows widgets (weather) button from its UI Automation identity.</summary>
    /// <param name="automationId">UI Automation automation identifier.</param>
    /// <param name="className">UI Automation class name.</param>
    /// <returns>True for the widgets/weather button.</returns>
    internal static bool IsWidgetsButtonElement(string? automationId, string? className) =>
        string.Equals(automationId, "WidgetsButton", StringComparison.Ordinal) ||
        (className?.StartsWith("Taskbar.WidgetsButton", StringComparison.Ordinal) ?? false);

    /// <summary>Decodes the packed StartAllBack <c>TaskListRect</c> window property.</summary>
    /// <param name="raw">Raw property value as a 64-bit integer.</param>
    /// <param name="rect">Decoded app band rectangle in screen coordinates.</param>
    /// <returns>True only for four 16-bit coordinates that form a positive rectangle.</returns>
    internal static bool TryDecodeStartAllBackTaskListRect(long raw, out Rect rect)
    {
        // StartAllBack stores the four screen coordinates reversed inside the HANDLE value:
        // left in the highest word, then top, right, and bottom in the lowest word.
        rect = Rect.Empty;
        if (raw == 0) return false;
        int left = (short)((raw >> 48) & 0xFFFF);
        int top = (short)((raw >> 32) & 0xFFFF);
        int right = (short)((raw >> 16) & 0xFFFF);
        int bottom = (short)(raw & 0xFFFF);
        if (right <= left || bottom <= top) return false;
        if (right - left > 16384 || bottom - top > 16384) return false;
        rect = new Rect(left, top, right - left, bottom - top);
        return true;
    }

    /// <summary>Decodes StartAllBack's <c>CenterShift</c> window property as a signed offset.</summary>
    /// <param name="raw">Raw property value.</param>
    /// <param name="shift">Signed pixel offset, or zero.</param>
    /// <returns>True when the property holds a non-zero shift.</returns>
    internal static bool TryDecodeCenterShift(long raw, out int shift)
    {
        shift = raw == 0 ? 0 : unchecked((int)(raw & 0xFFFFFFFFL));
        return shift != 0;
    }

    /// <summary>Reads StartAllBack's LegacyTaskbar registry flag.</summary>
    /// <returns>True only when the legacy taskbar value is explicitly 1.</returns>
    internal static bool ReadStartAllBackLegacyTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\StartIsBack", writable: false);
            return key?.GetValue("LegacyTaskbar") is int value && value == 1;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException
            or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>Reads the Windows TaskbarAl value: 1 centered, everything else left.</summary>
    /// <returns>Zero or one.</returns>
    internal static int ReadTaskbarAlValue()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", writable: false);
            object? value = key?.GetValue("TaskbarAl");
            return value is int raw && raw == 1 ? 1 : 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException
            or System.IO.IOException)
        {
            return 0;
        }
    }

    /// <summary>Decides whether a retained slot uses the mini layout based on its cross size.</summary>
    /// <param name="slot">Installed slot rectangle in physical pixels.</param>
    /// <param name="vertical">Whether the taskbar is vertical.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <returns>True when the slot is thinner than the compact cross minimum.</returns>
    internal static bool IsMiniPlacementSlot(Rect slot, bool vertical, double scale)
    {
        if (slot.IsEmpty || !double.IsFinite(scale) || scale <= 0) return false;
        double across = vertical ? slot.Width : slot.Height;
        return across > 0 && across < Math.Ceiling(32 * scale) - 1e-6;
    }

    /// <summary>Decides whether StartAllBack legacy context exists. Native Windows 11 also
    /// exposes TaskbandHWND to MSTaskSwWClass, so that property alone is not evidence; only the
    /// StartAllBack LegacyTaskbar flag or StartAllBack-only TaskListRect/CenterShift properties
    /// count.</summary>
    /// <param name="legacyRegistry">Whether StartAllBack LegacyTaskbar is enabled.</param>
    /// <param name="hasStartAllBackProperty">Whether TaskListRect or CenterShift is present.</param>
    /// <returns>True when the host belongs to StartAllBack legacy mode.</returns>
    internal static bool HasStartAllBackLegacyContext(bool legacyRegistry, bool hasStartAllBackProperty) =>
        legacyRegistry || hasStartAllBackProperty;

    /// <summary>Validates the StartAllBack TaskbandHWND property identity.</summary>
    /// <param name="legacyRegistry">Whether StartAllBack LegacyTaskbar is enabled.</param>
    /// <param name="taskbandClass">Class of the TaskbandHWND window.</param>
    /// <param name="sameHostProcess">Whether the window belongs to the taskbar host process.</param>
    /// <param name="descendant">Whether the window is a child or descendant of the host.</param>
    /// <returns>True when the legacy StartAllBack taskbar is active.</returns>
    internal static bool IsStartAllBackLegacyActive(bool legacyRegistry, string? taskbandClass,
        bool sameHostProcess, bool descendant) =>
        legacyRegistry && sameHostProcess && descendant &&
        string.Equals(taskbandClass, "MSTaskSwWClass", StringComparison.Ordinal);

    /// <summary>Reads a window rectangle converted to taskbar client coordinates.</summary>
    /// <param name="window">Window handle.</param>
    /// <param name="screenBounds">Taskbar host bounds in screen coordinates.</param>
    /// <param name="clientBounds">Taskbar client bounds.</param>
    /// <param name="rectangle">Client rectangle on success.</param>
    /// <returns>True when a usable rectangle was read.</returns>
    internal static bool TryGetClientRectangle(IntPtr window, Rect screenBounds, Rect clientBounds,
        out Rect rectangle)
    {
        rectangle = Rect.Empty;
        if (window == IntPtr.Zero || screenBounds.IsEmpty || clientBounds.IsEmpty) return false;
        if (!Native.GetWindowRect(window, out Native.Bounds bounds)) return false;
        rectangle = ToClientRectangle(bounds.ToRect(), screenBounds, clientBounds);
        return !rectangle.IsEmpty && rectangle.Width > 0 && rectangle.Height > 0;
    }

    /// <summary>Reads StartAllBack's TaskbarCenterIcons setting: 0 off, 1 separately, 2 together.</summary>
    /// <returns>The semantic centering mode, or zero when unset or unreadable.</returns>
    internal static int ReadStartAllBackCenterIcons()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\StartIsBack", writable: false);
            object? value = key?.GetValue("TaskbarCenterIcons");
            return value is int mode && mode is 1 or 2 ? mode : 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException
            or System.IO.IOException)
        {
            return 0;
        }
    }

    /// <summary>Builds StartAllBack's legacy app band from the native list and task-switch windows.</summary>
    /// <param name="taskList">MSTaskListWClass rectangle in taskbar client coordinates.</param>
    /// <param name="taskSw">MSTaskSwWClass rectangle in taskbar client coordinates.</param>
    /// <param name="clientBounds">Taskbar client rectangle.</param>
    /// <param name="band">Resulting band in taskbar client coordinates.</param>
    /// <returns>True when the band is positive and lies inside the taskbar band.</returns>
    internal static bool TryBuildStartAllBackBand(Rect taskList, Rect taskSw, Rect clientBounds, out Rect band)
    {
        band = Rect.Empty;
        if (clientBounds.IsEmpty || taskList.IsEmpty || taskSw.IsEmpty) return false;
        bool vertical = clientBounds.Height > clientBounds.Width;
        double left = vertical
            ? Math.Max(Math.Min(taskList.Left, taskSw.Left), clientBounds.Left)
            : Math.Max(taskList.Left, clientBounds.Left);
        double right = vertical
            ? Math.Min(Math.Max(taskList.Right, taskSw.Right), clientBounds.Right)
            : Math.Min(taskSw.Right, clientBounds.Right);
        double top = vertical
            ? Math.Max(taskList.Top, clientBounds.Top)
            : Math.Max(Math.Min(taskList.Top, taskSw.Top), clientBounds.Top);
        double bottom = vertical
            ? Math.Min(taskSw.Bottom, clientBounds.Bottom)
            : Math.Min(Math.Max(taskList.Bottom, taskSw.Bottom), clientBounds.Bottom);
        if (right <= left || bottom <= top) return false;
        if (left < clientBounds.Left || right > clientBounds.Right || top < clientBounds.Top ||
            bottom > clientBounds.Bottom) return false;
        band = new Rect(left, top, right - left, bottom - top);
        return true;
    }

    /// <summary>Checks whether observed app-button rectangles are complete and consistent with a list band.</summary>
    /// <param name="buttons">App task button rectangles along the taskbar axis.</param>
    /// <param name="listBand">Native task-list band in taskbar client coordinates.</param>
    /// <param name="vertical">Whether the taskbar is vertical.</param>
    /// <param name="readCompleted">Whether every source read finished successfully.</param>
    /// <returns>True only for a complete, non-overlapping button run starting at the list edge.</returns>
    internal static bool AreAppButtonsConsistent(IReadOnlyList<Rect> buttons, Rect listBand,
        bool vertical, bool readCompleted)
    {
        if (!readCompleted || buttons.Count == 0 || listBand.IsEmpty) return false;
        double listStart = vertical ? listBand.Top : listBand.Left;
        double listEnd = vertical ? listBand.Bottom : listBand.Right;
        double tolerance = 8;
        var ordered = new List<(double Start, double End)>();
        foreach (Rect button in buttons)
        {
            if (!IsFiniteRect(button) || button.Width <= 0 || button.Height <= 0) return false;
            double start = vertical ? button.Top : button.Left;
            double end = vertical ? button.Bottom : button.Right;
            if (start < listStart - tolerance || end > listEnd + tolerance) return false;
            ordered.Add((start, end));
        }
        ordered.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Start < ordered[i - 1].End - 1e-6) return false;
        }
        return true;
    }

    /// <summary>Returns unmapped portions of a StartAllBack app band before and between mapped
    /// app buttons. StartAllBack can hide a pinned/leading button from MSAA (for example at
    /// 125% DPI), so the band prefix and any gaps stay conservative obstacles while the free
    /// trailing area after the last mapped button remains usable.</summary>
    /// <param name="band">Validated app band in taskbar client coordinates.</param>
    /// <param name="buttons">Mapped app-button rectangles in taskbar client coordinates.</param>
    /// <param name="vertical">True for a vertical taskbar.</param>
    /// <returns>Unmapped band segments that must remain occupied.</returns>
    internal static IReadOnlyList<Rect> StartAllBackBandLeadingGaps(Rect band,
        IReadOnlyList<Rect> buttons, bool vertical)
    {
        if (band.IsEmpty || !IsFiniteRect(band) || band.Width <= 0 || band.Height <= 0 || buttons.Count == 0) return [];
        double bandStart = vertical ? band.Top : band.Left;
        double bandEnd = vertical ? band.Bottom : band.Right;
        var ranges = new List<(double Start, double End)>();
        foreach (Rect button in buttons)
        {
            if (button.IsEmpty || !IsFiniteRect(button) || button.Width <= 0 || button.Height <= 0) continue;
            double start = Math.Max(bandStart, vertical ? button.Top : button.Left);
            double end = Math.Min(bandEnd, vertical ? button.Bottom : button.Right);
            if (end > start) ranges.Add((start, end));
        }
        if (ranges.Count == 0) return [];
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var gaps = new List<Rect>();
        double cursor = bandStart;
        foreach ((double start, double end) in ranges)
        {
            if (start > cursor + 0.5)
                gaps.Add(vertical
                    ? new Rect(band.Left, cursor, band.Width, start - cursor)
                    : new Rect(cursor, band.Top, start - cursor, band.Height));
            cursor = Math.Max(cursor, end);
        }
        return gaps;
    }

    private static bool IsFiniteRect(Rect rectangle) =>
        double.IsFinite(rectangle.Left) && double.IsFinite(rectangle.Top) &&
        double.IsFinite(rectangle.Right) && double.IsFinite(rectangle.Bottom);

    /// <summary>Classifies an MSAA accHitTest result for a candidate panel slot.</summary>
    /// <param name="hr">HRESULT returned by accHitTest.</param>
    /// <param name="hit">Child object or child id returned by accHitTest.</param>
    /// <returns><c>self</c> for the list itself, <c>child</c> for a task button, or <c>fail</c>.</returns>
    internal static string ClassifyHitTestResult(int hr, object? hit)
    {
        if (hr != 0 || hit is null) return "fail";
        if (hit is int id) return id == 0 ? "self" : "child";
        return "child";
    }

    /// <summary>Returns whether a slot hit-test result permits placing the panel.</summary>
    /// <param name="token">Hit-test token.</param>
    /// <returns>True for <c>self</c> and <c>skip</c> only; failures fail closed.</returns>
    internal static bool ShouldAcceptSlotHit(string token) => token is "self" or "skip";

    /// <summary>Formats StartAllBack semantic log tokens.</summary>
    /// <param name="legacyActive">Whether StartAllBack legacy mode is active.</param>
    /// <param name="centerIconsMode">TaskbarCenterIcons value.</param>
    /// <param name="centered">Effective Start alignment.</param>
    /// <param name="winAl">Windows TaskbarAl value.</param>
    /// <param name="widget">Windows widgets rectangle.</param>
    /// <param name="searchPresent">Whether Search tray button was found.</param>
    /// <param name="taskViewPresent">Whether Task View tray button was found.</param>
    /// <param name="vertical">Whether the taskbar is vertical.</param>
    /// <param name="band">StartAllBack app band.</param>
    /// <param name="buttonsConsistent">Whether app button evidence is consistent.</param>
    /// <param name="slotHit">MSAA hit-test token.</param>
    /// <returns>Space-separated diagnostic tokens.</returns>
    internal static string FormatStartAllBackTokens(bool legacyActive, int centerIconsMode,
        bool centered, int winAl, Rect widget, bool searchPresent, bool taskViewPresent, bool vertical,
        Rect band, bool buttonsConsistent, string slotHit)
    {
        string startToken = !legacyActive
            ? (centered ? "center(measured)" : "left(measured)")
            : centerIconsMode == 2 ? "center(startallback-together)"
            : centerIconsMode == 1 ? "center(startallback-separately)"
            : "left(startallback-left)";
        string widgetToken = widget.IsEmpty ? "hidden" :
            (vertical ? widget.Top : widget.Left) < (vertical ? 600 : 960) ? "left" : "right";
        string widgetRect = FormatOverflowToken(vertical, widget);
        string bandToken = FormatOverflowToken(vertical, band);
        return $"sabStart={startToken} sabStartCfg={centerIconsMode} winAl={winAl} " +
            $"winWidget={widgetToken}:{widgetRect} " +
            $"sabTray=widgets:{(widget.IsEmpty ? 0 : 1)},search:{(searchPresent ? 1 : 0)},taskview:{(taskViewPresent ? 1 : 0)} " +
            $"appBand={bandToken} appButtonsConsistent={(legacyActive ? (buttonsConsistent ? "true" : "false") : "na")} " +
            $"slotHit={slotHit}";
    }

    /// <summary>Decodes and validates StartAllBack's <c>TaskListRect</c> as a taskbar client obstacle.</summary>
    /// <param name="raw">Raw window property value.</param>
    /// <param name="hostScreen">Taskbar host rectangle in screen coordinates.</param>
    /// <param name="clientBounds">Taskbar client rectangle in client coordinates.</param>
    /// <param name="bandRect">Validated app band in taskbar client coordinates.</param>
    /// <returns>True only when the decoded rectangle lies inside the taskbar host band.</returns>
    internal static bool TryGetStartAllBackBandRect(long raw, Rect hostScreen, Rect clientBounds, out Rect bandRect)
    {
        bandRect = Rect.Empty;
        if (!TryDecodeStartAllBackTaskListRect(raw, out Rect screenRect)) return false;
        if (hostScreen.IsEmpty || !hostScreen.Contains(screenRect)) return false;
        if (!TryGetTaskbarBandRect(screenRect, hostScreen, out Rect bandScreen)) return false;
        Rect client = ToClientRectangle(bandScreen, hostScreen, clientBounds);
        if (client.IsEmpty || client.Width <= 0 || client.Height <= 0) return false;
        bandRect = client;
        return true;
    }

    /// <summary>Reads the last native occupancy fingerprint computed for a taskbar host.</summary>
    /// <param name="host">Taskbar host window.</param>
    /// <param name="fingerprint">Last computed native fingerprint.</param>
    /// <returns>True when a fingerprint is cached for the host.</returns>
    internal static bool TryGetLastNativeFingerprint(IntPtr host, out long fingerprint)
    {
        lock (HostCacheGate) return LastNativeFingerprints.TryGetValue(host, out fingerprint);
    }

    /// <summary>Keeps only taskbar controls that belong to the taskbar band itself.</summary>
    /// <param name="element">Control rectangle in screen coordinates.</param>
    /// <param name="host">Taskbar host window rectangle in screen coordinates.</param>
    /// <param name="bandRect">Element rectangle clipped to the taskbar band.</param>
    /// <returns>True when the element center and most of its area lie inside the host band.</returns>
    internal static bool TryGetTaskbarBandRect(Rect element, Rect host, out Rect bandRect)
    {
        // Context menus and flyouts are UI Automation descendants of the taskbar but sit above
        // the taskbar band. They must never extend the occupied app range or shrink the free gap.
        bandRect = Rect.Empty;
        if (host.IsEmpty || element.IsEmpty || element.Width <= 0 || element.Height <= 0) return false;
        double left = Math.Max(element.Left, host.Left);
        double top = Math.Max(element.Top, host.Top);
        double right = Math.Min(element.Right, host.Right);
        double bottom = Math.Min(element.Bottom, host.Bottom);
        if (right <= left || bottom <= top) return false;
        double overlap = (right - left) * (bottom - top);
        if (overlap < element.Width * element.Height * 0.5) return false;
        double centerX = element.Left + element.Width / 2;
        double centerY = element.Top + element.Height / 2;
        if (centerX < host.Left || centerX > host.Right ||
            centerY < host.Top || centerY > host.Bottom) return false;
        bandRect = new Rect(left, top, right - left, bottom - top);
        return true;
    }

    /// <summary>Collects supplemental occupied regions from UI Automation.</summary>
    /// <param name="parent">Validated taskbar host handle.</param>
    /// <param name="awarenessContext">DPI awareness context of the taskbar host.</param>
    /// <param name="primaryTaskListWindows">Verified primary task-list wrappers whose MSAA children may hold hidden task buttons.</param>
    /// <returns>Occupied rectangles and recognized task buttons in screen coordinates.</returns>
    private static AutomationOccupancy CollectAutomationOccupancy(IntPtr parent, IntPtr awarenessContext,
        IReadOnlyList<IntPtr> primaryTaskListWindows)
    {
        IntPtr previousContext = Native.SetThreadDpiAwarenessContext(awarenessContext);
        if (previousContext == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            AutomationElement root = AutomationElement.FromHandle(parent);
            var interactive = new OrCondition(new[]
            {
                ControlType.Button, ControlType.Menu, ControlType.MenuItem, ControlType.ListItem,
                ControlType.TabItem, ControlType.Edit, ControlType.ComboBox, ControlType.CheckBox,
                ControlType.Hyperlink, ControlType.Image, ControlType.Text
            }.Select(t => (System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
            AutomationElementCollection elements = root.FindAll(TreeScope.Descendants, interactive);
            var occupied = new List<Rect>();
            var taskButtons = new List<Rect>();
            var descriptors = new List<AutomationElementDescriptor>();
            var trayElements = new List<(string ClassName, Rect Bounds)>();
            Rect startButton = Rect.Empty;
            Rect widgetButton = Rect.Empty;
            Rect overflowButton = Rect.Empty;
            AutomationElement? widgetElement = null;
            Rect hostRect = Rect.Empty;
            int inBandCount = 0;
            int outOfBandCount = 0;
            bool menuOpen = false;
            _ = Native.GetWindowRect(parent, out Native.Bounds hostBounds);
            hostRect = hostBounds.ToRect();
            foreach (AutomationElement element in elements)
            {
                var current = element.Current;
                if (current.ProcessId != Environment.ProcessId && !current.IsOffscreen)
                {
                    Rect rectangle = current.BoundingRectangle;
                    if (rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0) continue;
                    string controlTypeName = current.ControlType?.ProgrammaticName ?? "";
                    if (!TryGetTaskbarBandRect(rectangle, hostRect, out rectangle))
                    {
                        if (!menuOpen && IsTaskbarMenuElement(controlTypeName))
                            menuOpen = true;
                        if (!menuOpen)
                        {
                            try
                            {
                                menuOpen = IsTaskbarMenuElement(controlTypeName,
                                    current.ClassName, current.AutomationId);
                            }
                            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
                        }
                        outOfBandCount++;
                        continue;
                    }
                    if (!menuOpen && IsTaskbarMenuElement(controlTypeName))
                        menuOpen = true;
                    inBandCount++;
                    occupied.Add(rectangle);
                    if (IsTrailingHalf(rectangle, hostRect))
                    {
                        try
                        {
                            string automationId = current.AutomationId ?? "";
                            string elementClass = current.ClassName ?? "";
                            if (TaskbarFreshnessPolicy.IsTrayElementIdentity(automationId, elementClass))
                                trayElements.Add((automationId.Length > 0 ? automationId : elementClass, rectangle));
                        }
                        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
                    }
                    if (descriptors.Count < 24 && NearTaskbarEnds(rectangle, hostRect))
                    {
                        try
                        {
                            descriptors.Add(new AutomationElementDescriptor(
                                (current.ControlType?.ProgrammaticName ?? "").Replace("ControlType.", ""),
                                current.ClassName ?? "", current.AutomationId ?? "",
                                current.Name?.Length ?? 0, rectangle));
                        }
                        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
                    }
                    if (startButton.IsEmpty &&
                        (current.AutomationId == "StartButton" || current.Name == "Start"))
                        startButton = rectangle;
                    // Classify app buttons by their stable UI Automation identity. The process
                    // gate used to depend on a secondary container count, so the primary taskbar
                    // never classified its own task buttons and kept the wrapper covering the
                    // free area. Appid:/TaskListButton only exists on taskbar app buttons.
                    if (current.ControlType == ControlType.Button &&
                        IsTaskListButtonElement(current.AutomationId, current.ClassName))
                        taskButtons.Add(rectangle);
                    if (widgetButton.IsEmpty &&
                        IsWidgetsButtonElement(current.AutomationId, current.ClassName))
                    {
                        widgetButton = rectangle;
                        widgetElement = element;
                    }
                    if (overflowButton.IsEmpty &&
                        IsOverflowButtonElement(current.AutomationId, current.ClassName, current.Name))
                        overflowButton = rectangle;
                }
            }
            lock (HostCacheGate)
            {
                if (widgetElement is not null) WidgetElements[parent] = widgetElement;
                else WidgetElements.Remove(parent);
                if (WidgetElements.Count > 8) WidgetElements.Clear();
            }
            List<Rect> accessibleTaskButtons = [];
            bool accessibleReadCompleted = false;
            if (primaryTaskListWindows.Count > 0)
                accessibleTaskButtons = CollectAccessibleTaskButtons(primaryTaskListWindows,
                    out accessibleReadCompleted);
            return new(occupied, taskButtons, accessibleTaskButtons, accessibleReadCompleted, startButton,
                descriptors, widgetButton, inBandCount, outOfBandCount, menuOpen, overflowButton, trayElements);
        }
        finally { Native.SetThreadDpiAwarenessContext(previousContext); }
    }

    private static bool IsTrailingHalf(Rect rectangle, Rect host)
    {
        if (host.IsEmpty || host.Width <= 0 || host.Height <= 0) return false;
        return host.Width >= host.Height
            ? rectangle.Left + rectangle.Width / 2 >= host.Left + host.Width / 2
            : rectangle.Top + rectangle.Height / 2 >= host.Top + host.Height / 2;
    }

    private static bool NearTaskbarEnds(Rect rectangle, Rect host)
    {
        if (host.IsEmpty || host.Width <= 0 || host.Height <= 0) return false;
        const double margin = 520;
        bool horizontal = host.Width >= host.Height;
        if (horizontal) return rectangle.Left <= host.Left + margin || rectangle.Right >= host.Right - margin;
        return rectangle.Top <= host.Top + margin || rectangle.Bottom >= host.Bottom - margin;
    }

    private const int AccessibleChildLimit = 64;

    /// <summary>Reads MSAA push-button task children from verified task-list wrappers.</summary>
    /// <param name="windows">Verified primary MSTaskListWClass wrappers.</param>
    /// <param name="completed">True only when every wrapper and child was read successfully.</param>
    /// <returns>Accessible task button rectangles in screen coordinates.</returns>
    private static List<Rect> CollectAccessibleTaskButtons(IReadOnlyList<IntPtr> windows, out bool completed)
    {
        var buttons = new List<Rect>();
        completed = false;
        int init = Native.CoInitializeEx(IntPtr.Zero, 0);
        bool uninitialize = init is 0 or 1;
        if (init < 0 && init != unchecked((int)0x80010106)) return buttons;
        try
        {
            var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            bool allRead = windows.Count > 0;
            foreach (IntPtr window in windows)
            {
                if (Native.AccessibleObjectFromWindow(window, 0xFFFFFFFC, ref iid, out object? accessible) != 0 ||
                    accessible is not Native.IAccessible target)
                {
                    allRead = false;
                    continue;
                }
                try
                {
                    if (target.get_accChildCount(out int count) != 0 || count < 0)
                    {
                        allRead = false;
                        continue;
                    }
                    if (count > AccessibleChildLimit) allRead = false;
                    int limit = Math.Min(count, AccessibleChildLimit);
                    for (int index = 1; index <= limit; index++)
                    {
                        if (target.get_accRole(index, out object? role) != 0 ||
                            target.get_accState(index, out object? state) != 0 ||
                            target.accLocation(out int left, out int top, out int width, out int height, index) != 0 ||
                            role is null || state is null)
                        {
                            allRead = false;
                            continue;
                        }
                        int roleValue = Convert.ToInt32(role, System.Globalization.CultureInfo.InvariantCulture);
                        int stateValue = Convert.ToInt32(state, System.Globalization.CultureInfo.InvariantCulture);
                        if (IsUsableAccessibleTaskButton(roleValue, stateValue, width, height))
                            buttons.Add(new Rect(left, top, width, height));
                    }
                }
                catch (Exception) { allRead = false; }
                finally
                {
                    if (Marshal.IsComObject(accessible))
                    {
                        try { Marshal.ReleaseComObject(accessible); } catch (Exception) { }
                    }
                }
            }
            completed = allRead;
        }
        catch (Exception) { completed = false; }
        finally
        {
            if (uninitialize) Native.CoUninitialize();
        }
        return buttons;
    }

    /// <summary>Runs MSAA accHitTest at a candidate slot center as a never-cover guard.</summary>
    /// <param name="windows">Task-list or taskband windows to hit-test.</param>
    /// <param name="slot">Candidate panel rectangle in taskbar client coordinates.</param>
    /// <param name="screenBounds">Taskbar host bounds in screen coordinates.</param>
    /// <returns><c>self</c>, <c>child</c>, <c>fail</c>, or <c>skip</c> when no window covers the point.</returns>
    private static string ProbeSlotHitToken(IReadOnlyList<IntPtr> windows, Rect slot, Rect screenBounds)
    {
        if (windows.Count == 0 || slot.IsEmpty) return "skip";
        int init = Native.CoInitializeEx(IntPtr.Zero, 0);
        bool uninitialize = init is 0 or 1;
        if (init < 0 && init != unchecked((int)0x80010106)) return "fail";
        int x = (int)Math.Round(screenBounds.Left + slot.Left + slot.Width / 2);
        int y = (int)Math.Round(screenBounds.Top + slot.Top + slot.Height / 2);
        var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        try
        {
            int tested = 0;
            bool anySelf = false;
            foreach (IntPtr window in windows)
            {
                if (window == IntPtr.Zero || !Native.IsWindow(window)) continue;
                if (!Native.GetWindowRect(window, out Native.Bounds bounds)) continue;
                Rect windowRect = bounds.ToRect();
                if (x < windowRect.Left || x >= windowRect.Right ||
                    y < windowRect.Top || y >= windowRect.Bottom) continue;
                tested++;
                if (Native.AccessibleObjectFromWindow(window, 0xFFFFFFFC, ref iid, out object? accessible) != 0 ||
                    accessible is not Native.IAccessible target) continue;
                try
                {
                    int hr = target.accHitTest(x, y, out object? hit);
                    string token = ClassifyHitTestResult(hr, hit);
                    if (token == "child") return "child";
                    if (token == "self") anySelf = true;
                }
                catch (Exception) { }
                finally
                {
                    if (Marshal.IsComObject(accessible))
                    {
                        try { Marshal.ReleaseComObject(accessible); } catch (Exception) { }
                    }
                }
            }
            if (tested == 0) return "skip";
            return anySelf ? "self" : "fail";
        }
        catch (Exception) { return "fail"; }
        finally
        {
            if (uninitialize) Native.CoUninitialize();
        }
    }

    /// <summary>Runs the lightweight MSAA button poll under the host DPI context.</summary>
    /// <param name="awarenessContext">DPI awareness context of the taskbar host.</param>
    /// <param name="windows">Verified task-list wrapper handles.</param>
    /// <returns>Task button rectangles in screen coordinates; empty when the read fails.</returns>
    internal static IReadOnlyList<Rect> ProbeAccessibleButtons(IntPtr awarenessContext,
        IReadOnlyList<IntPtr> windows)
    {
        IntPtr previousContext = Native.SetThreadDpiAwarenessContext(awarenessContext);
        if (previousContext == IntPtr.Zero) return [];
        try { return CollectAccessibleTaskButtons(windows, out _); }
        finally { Native.SetThreadDpiAwarenessContext(previousContext); }
    }

    /// <summary>Converts a screen rectangle to bounded taskbar-client coordinates.</summary>
    /// <param name="rectangle">Rectangle in screen coordinates.</param>
    /// <param name="screenBounds">Host bounds in screen coordinates.</param>
    /// <param name="clientBounds">Host client bounds in client coordinates.</param>
    /// <returns>The bounded client rectangle, or an empty rectangle.</returns>
    internal static Rect ToClientRectangle(Rect rectangle, Rect screenBounds, Rect clientBounds)
    {
        if (rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0 ||
            !double.IsFinite(rectangle.Left) || !double.IsFinite(rectangle.Top)) return Rect.Empty;
        rectangle.Offset(-screenBounds.Left, -screenBounds.Top);
        rectangle.Intersect(clientBounds);
        return rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0 ? Rect.Empty : rectangle;
    }

    /// <summary>Builds a snapshot for the case where the taskbar host is unavailable.</summary>
    /// <param name="message">User-facing explanation.</param>
    /// <returns>The snapshot.</returns>
    private static TaskbarPanelSnapshot Missing(string message) => new(IntPtr.Zero, Rect.Empty, 96, null, message);

    /// <summary>Checks whether the host is on a monitor and its bounds match that monitor.</summary>
    /// <param name="host">The host window.</param>
    /// <param name="screenBounds">Host screen bounds to verify.</param>
    /// <returns>True when the host fully fits on one monitor.</returns>
    internal static bool IsHostOnMonitor(IntPtr host, Rect screenBounds)
    {
        if (screenBounds.IsEmpty || screenBounds.Width <= 0 || screenBounds.Height <= 0 ||
            !Native.GetMonitorInfo(Native.MonitorFromWindow(host, 2), out var monitor)) return false;
        Rect visible = screenBounds;
        visible.Intersect(monitor.Monitor.ToRect());
        return !visible.IsEmpty && visible.Width >= screenBounds.Width - 1 && visible.Height >= screenBounds.Height - 1;
    }

    /// <summary>Recognizes only translation down from the verified, full-width bottom taskbar position.</summary>
    internal static bool IsBottomAutoHideTranslation(Rect shown, Rect current, Rect monitor) =>
        !monitor.IsEmpty && !shown.IsEmpty && !current.IsEmpty && shown.Height > 0 &&
        shown.Left == monitor.Left && shown.Right == monitor.Right && shown.Bottom == monitor.Bottom &&
        shown.Top >= monitor.Top && current.Left == shown.Left && current.Size == shown.Size &&
        current.Top >= shown.Top && current.Top < monitor.Bottom;

    /// <summary>Confirms the exact bottom auto-hide bar and that its travel cannot enter a neighboring display.</summary>
    internal static bool TryReadBottomAutoHideMonitor(IntPtr host, Rect current, out Rect monitor)
    {
        monitor = Rect.Empty;
        if (current.IsEmpty || !Native.GetMonitorInfo(Native.MonitorFromWindow(host, 2), out var info)) return false;
        Rect bounds = info.Monitor.ToRect();
        Rect shown = new(bounds.Left, bounds.Bottom - current.Height, current.Width, current.Height);
        if (!IsBottomAutoHideTranslation(shown, current, bounds)) return false;
        var data = new Native.AppBarData { Size = Marshal.SizeOf<Native.AppBarData>(), Edge = 3, Rect = info.Monitor };
        if (Native.SHAppBarMessage(0x0000000B, ref data) != host) return false; // ABM_GETAUTOHIDEBAREX
        var below = info.Monitor;
        below.Top = below.Bottom;
        below.Bottom += (int)shown.Height;
        if (Native.MonitorFromRect(ref below, 0) != IntPtr.Zero) return false;
        monitor = bounds;
        return true;
    }

    /// <summary>Whether the taskbar host covers a panel rectangle.</summary>
    internal enum CoverState { Clear, Covered, Unknown }

    // Use the caller's screen-coordinate/DPI context; do not sample outside the panel.
    /// <summary>Determines whether the host is covered by another window; used to decide panel visibility.</summary>
    /// <param name="host">The taskbar host window.</param>
    /// <param name="panel">Panel rectangle in screen coordinates.</param>
    /// <param name="ownWindow">The app-owned popup to skip, or zero.</param>
    /// <returns>Clear, Covered, or Unknown.</returns>
    internal static CoverState GetPanelCoverState(IntPtr host, Rect panel, IntPtr ownWindow)
    {
        if (host == IntPtr.Zero || host == ownWindow || !Native.IsWindowVisible(host) ||
            panel.IsEmpty || panel.Width <= 0 || panel.Height <= 0 ||
            !double.IsFinite(panel.Left) || !double.IsFinite(panel.Top) ||
            !double.IsFinite(panel.Right) || !double.IsFinite(panel.Bottom)) return CoverState.Unknown;
        var seen = new HashSet<IntPtr>();
        IntPtr window = Native.GetTopWindow(IntPtr.Zero);
        for (int count = 0; window != IntPtr.Zero && count < 1024; count++)
        {
            if (!seen.Add(window) || !Native.IsWindow(window)) return CoverState.Unknown;
            // The list runs from the top of the Z order downwards. Reaching our own
            // popup before the host means nothing above it overlaps; reaching the
            // host first means our popup sits underneath the taskbar (Show Desktop
            // and shell flyouts can raise the taskbar above it).
            if (window == ownWindow) return CoverState.Clear;
            if (window == host) return ownWindow == IntPtr.Zero ? CoverState.Clear : CoverState.Covered;
            if (window != ownWindow && (ownWindow == IntPtr.Zero || !Native.IsChild(ownWindow, window)) &&
                Native.IsWindowVisible(window))
            {
                if (!Native.GetWindowRect(window, out var bounds)) return CoverState.Unknown;
                bool invalidBounds = bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top;
                // Edge contact is not overlap. Rectangles remain deliberately conservative.
                if (invalidBounds || (bounds.Left < panel.Right && bounds.Right > panel.Left &&
                    bounds.Top < panel.Bottom && bounds.Bottom > panel.Top))
                {
                    if (Native.DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) != 0)
                        return CoverState.Unknown;
                    if (cloaked == 0)
                    {
                        if (invalidBounds) return CoverState.Unknown;
                        // DWM frame bounds are physical; retain raw cover unless the caller is PerMonitorV2.
                        if (!Native.AreDpiAwarenessContextsEqual(Native.GetThreadDpiAwarenessContext(), new IntPtr(-4)))
                            return CoverState.Covered;
                        // GetWindowRect includes invisible resize borders. Refine only a raw-overlap candidate.
                        if (Native.DwmGetWindowAttribute(window, 9, out Native.Bounds frame, Marshal.SizeOf<Native.Bounds>()) != 0 ||
                            frame.Right <= frame.Left || frame.Bottom <= frame.Top ||
                            frame.Left < bounds.Left || frame.Top < bounds.Top ||
                            frame.Right > bounds.Right || frame.Bottom > bounds.Bottom)
                            return CoverState.Unknown;
                        if (frame.Left < panel.Right && frame.Right > panel.Left &&
                            frame.Top < panel.Bottom && frame.Bottom > panel.Top)
                            return CoverState.Covered;
                    }
                }
            }
            window = Native.GetWindow(window, 2); // GW_HWNDNEXT: continue past our own popup to the host.
        }
        return CoverState.Unknown;
    }

    /// <summary>P/Invoke declarations and structures for taskbar discovery.</summary>
    internal static class Native
    {
        /// <summary>Native RECT structure.</summary>
        [StructLayout(LayoutKind.Sequential)] internal struct Bounds
        {
            internal int Left, Top, Right, Bottom;
            /// <summary>Converts the rect to a WPF Rect with non-negative size.</summary>
            /// <returns>The converted rectangle.</returns>
            internal readonly Rect ToRect() => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
        }
        /// <summary>Simple integer point used by WindowFromPoint.</summary>
        [StructLayout(LayoutKind.Sequential)] internal readonly record struct Point(int X, int Y);
        /// <summary>Native MONITORINFO structure.</summary>
        [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo
        {
            /// <summary>Structure size (filled before calling), monitor bounds, work-area bounds, flags.</summary>
            internal int Size; internal Bounds Monitor, Work; internal uint Flags;
        }
        /// <summary>Native GUITHREADINFO structure used to detect an open Explorer menu.</summary>
        [StructLayout(LayoutKind.Sequential)] internal struct GuiThreadInfo
        {
            internal int Size;
            internal uint Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal Bounds CaretRect;
        }
        /// <summary>Reads input and menu state for a GUI thread.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
        /// <summary>Callback for top-level and child window enumeration.</summary>
        internal delegate bool EnumWindow(IntPtr window, IntPtr parameter);
        /// <summary>Callback for SetWinEventHook.</summary>
        internal delegate void WinEvent(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint thread, uint time);
        /// <summary>Gets the top-most child window of a parent.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetTopWindow(IntPtr window);
        /// <summary>Gets a window handle relative to another window.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr window, uint command);
        /// <summary>Reads a DWM window attribute.</summary>
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
        /// <summary>Reads a DWM window attribute.</summary>
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Bounds value, int size);
        /// <summary>Waits until DWM has composed pending changes.</summary>
        [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
        /// <summary>Allocates memory in another process for cross-process toolbar reads.</summary>
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern IntPtr VirtualAllocEx(IntPtr process,
            IntPtr address, UIntPtr size, uint allocationType, uint protection);
        /// <summary>Frees memory allocated in another process.</summary>
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);
        /// <summary>Reads memory from another process.</summary>
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadProcessMemory(IntPtr process, IntPtr address, out Bounds buffer,
            UIntPtr size, out UIntPtr bytesRead);
        /// <summary>Converts a client point to screen coordinates.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ClientToScreen(IntPtr window, ref ClientPoint point);
        /// <summary>Sends a window message with a timeout.</summary>
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SendMessageTimeout(IntPtr window,
            uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
        /// <summary>Client point used by ClientToScreen.</summary>
        [StructLayout(LayoutKind.Sequential)] internal struct ClientPoint { internal int X, Y; }
        /// <summary>Gets the current thread DPI awareness context.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetThreadDpiAwarenessContext();
        /// <summary>Compares two DPI awareness contexts.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
        /// <summary>Gets the ancestor of a window.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flags);
        /// <summary>Gets the window handle at a point.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        /// <summary>Gets the monitor handle nearest a window.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        /// <summary>Reads monitor information (see GetMonitorInfo wrapper).</summary>
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool ReadMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        /// <summary>Reads monitor information, filling in the structure size first.</summary>
        /// <param name="monitor">Monitor handle.</param>
        /// <param name="info">The monitor information.</param>
        /// <returns>True on success.</returns>
        internal static bool GetMonitorInfo(IntPtr monitor, out MonitorInfo info)
        { info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; return ReadMonitorInfo(monitor, ref info); }
        /// <summary>Gets the thread and process IDs owning a window.</summary>
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        /// <summary>Access right for querying a process executable path without elevation.</summary>
        internal const uint ProcessQueryLimitedInformation = 0x1000;
        /// <summary>Opens a process handle with limited query access.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);
        /// <summary>Reads the full executable path for an open process handle.</summary>
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode,
            EntryPoint = "QueryFullProcessImageNameW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageName(IntPtr process, uint flags,
            StringBuilder executablePath, ref uint size);
        /// <summary>Closes an open process handle.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
        /// <summary>Registers a WinEvent hook.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint start, uint end, IntPtr module, WinEvent callback, uint processId, uint threadId, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetPropW(IntPtr window, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowTextW(IntPtr window, StringBuilder text, int capacity);
        /// <summary>Removes a WinEvent hook.</summary>
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        /// <summary>Shows/hides a window.</summary>
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        /// <summary>Finds a top-level or child window by class, optionally continuing after a previous match.</summary>
        [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowTitle);
        /// <summary>Reads a window class name.</summary>
        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr window, StringBuilder text, int capacity);
        /// <summary>Enumerates top-level windows on the current desktop.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
        /// <summary>Enumerates child windows of a window.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumChildWindows(IntPtr window, EnumWindow callback, IntPtr parameter);
        /// <summary>Gets the window bounds in screen coordinates.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
        /// <summary>Gets the client-area bounds of a window.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(IntPtr window, out Bounds bounds);
        /// <summary>Checks whether a window is visible.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindowVisible(IntPtr window);
        /// <summary>Checks whether a handle is a valid window.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(IntPtr window);
        /// <summary>Gets the DPI of a window.</summary>
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr window);
        /// <summary>Gets the parent of a window.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr window);
        /// <summary>Checks whether a window is a child of another.</summary>
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsChild(IntPtr parent, IntPtr window);
        /// <summary>Gets the DPI awareness context of a window.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        /// <summary>Sets the DPI awareness context for the calling thread.</summary>
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        /// <summary>Sets window position, size, and Z-order.</summary>
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        /// <summary>Native APPBARDATA structure used to query taskbar state.</summary>
        [StructLayout(LayoutKind.Sequential)] internal struct AppBarData
        {
            internal int Size;
            internal IntPtr Window;
            internal uint CallbackMessage;
            internal uint Edge;
            internal Bounds Rect;
            internal IntPtr Parameter;
        }
        /// <summary>Sends an appbar message such as ABM_GETSTATE.</summary>
        [DllImport("shell32.dll")] internal static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);
        /// <summary>Queries whether a fullscreen or presentation application is active.</summary>
        [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
        /// <summary>Finds the monitor nearest a rectangle.</summary>
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromRect(ref Bounds rect, uint flags);
        /// <summary>Changes the parent of a window.</summary>
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetParent(IntPtr child, IntPtr newParent);
        /// <summary>Initializes COM for the current thread.</summary>
        [DllImport("ole32.dll")] internal static extern int CoInitializeEx(IntPtr reserved, uint coinit);
        /// <summary>Uninitializes COM for the current thread.</summary>
        [DllImport("ole32.dll")] internal static extern void CoUninitialize();
        /// <summary>Retrieves the MSAA client accessible object for a window.</summary>
        [DllImport("oleacc.dll")]
        internal static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out object? accessible);
        /// <summary>MSAA accessible object vtable used to read task button children.</summary>
        [ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAccessible
        {
            [PreserveSig] int GetTypeInfoCount(out uint count);
            [PreserveSig] int GetTypeInfo(uint index, uint lcid, out IntPtr typeInfo);
            [PreserveSig] int GetIDsOfNames(ref Guid iid,
                [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] names,
                uint count, uint lcid, [MarshalAs(UnmanagedType.LPArray)] int[] ids);
            [PreserveSig] int Invoke(int member, ref Guid iid, uint lcid, ushort flags,
                IntPtr parameters, IntPtr result, IntPtr exceptionInfo, out uint argumentError);
            [PreserveSig] int get_accParent(out IntPtr parent);
            [PreserveSig] int get_accChildCount(out int count);
            [PreserveSig] int get_accChild([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.Interface)] out object? dispatch);
            [PreserveSig] int get_accName([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? name);
            [PreserveSig] int get_accValue([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? value);
            [PreserveSig] int get_accDescription([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? description);
            [PreserveSig] int get_accRole([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.Struct)] out object? role);
            [PreserveSig] int get_accState([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.Struct)] out object? state);
            [PreserveSig] int get_accHelp([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? help);
            [PreserveSig] int get_accHelpTopic([Out, MarshalAs(UnmanagedType.BStr)] out string? helpFile,
                [In, MarshalAs(UnmanagedType.Struct)] object? child, out int topic);
            [PreserveSig] int get_accKeyboardShortcut([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? shortcut);
            [PreserveSig] int get_accFocus([Out, MarshalAs(UnmanagedType.Struct)] out object? focus);
            [PreserveSig] int get_accSelection([Out, MarshalAs(UnmanagedType.Struct)] out object? selection);
            [PreserveSig] int get_accDefaultAction([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [Out, MarshalAs(UnmanagedType.BStr)] out string? action);
            [PreserveSig] int accSelect(int flags, [In, MarshalAs(UnmanagedType.Struct)] object? child);
            [PreserveSig] int accLocation(out int left, out int top, out int width, out int height,
                [In, MarshalAs(UnmanagedType.Struct)] object? child);
            [PreserveSig] int accNavigate(int direction, [In, MarshalAs(UnmanagedType.Struct)] object? start,
                [Out, MarshalAs(UnmanagedType.Struct)] out object? end);
            [PreserveSig] int accHitTest(int x, int y, [Out, MarshalAs(UnmanagedType.Struct)] out object? child);
            [PreserveSig] int accDoDefaultAction([In, MarshalAs(UnmanagedType.Struct)] object? child);
            [PreserveSig] int put_accName([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [MarshalAs(UnmanagedType.BStr)] string name);
            [PreserveSig] int put_accValue([In, MarshalAs(UnmanagedType.Struct)] object? child,
                [MarshalAs(UnmanagedType.BStr)] string value);
        }
        /// <summary>Reads a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
        /// <param name="window">Target window handle.</param>
        /// <param name="index">GWL_* index.</param>
        /// <returns>The attribute value.</returns>
        internal static IntPtr GetWindowLongPtrW(IntPtr window, int index) => IntPtr.Size == 8
            ? GetWindowLongPtr64(window, index) : new IntPtr(GetWindowLong32(window, index));
        /// <summary>Writes a window-long attribute, using the 64-bit or 32-bit entry point as appropriate.</summary>
        /// <param name="window">Target window handle.</param>
        /// <param name="index">GWL_* index.</param>
        /// <param name="value">New value.</param>
        /// <returns>The previous value.</returns>
        internal static IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value) => IntPtr.Size == 8
            ? SetWindowLongPtr64(window, index, value) : new IntPtr(SetWindowLong32(window, index, value.ToInt32()));
        /// <summary>Creates a rectangular GDI region.</summary>
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        /// <summary>Assigns a window region; the system owns the region on success.</summary>
        [DllImport("user32.dll", SetLastError = true)] internal static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
        /// <summary>Reads the type of a window region.</summary>
        [DllImport("user32.dll")] internal static extern int GetWindowRgn(IntPtr window, IntPtr region);
        /// <summary>Deletes a GDI object.</summary>
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr handle);
        /// <summary>Reads a 64-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);
        /// <summary>Writes a 64-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr value);
        /// <summary>Reads a 32-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr window, int index);
        /// <summary>Writes a 32-bit window-long attribute.</summary>
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr window, int index, int value);
    }
}
