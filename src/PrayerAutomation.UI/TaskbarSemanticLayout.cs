using System.Windows;

namespace PrayerAutomation.UI;

/// <summary>
/// Pure placement math for the taskbar panel. Every decision comes from semantic geometry
/// (native windows, toolbars, MSAA, and UI Automation rectangles). Drawn pixels, colors,
/// textures, and wallpaper are never inspected, so transparent shells such as TranslucentTB
/// Clear and StartAllBack Segments leave the empty area genuinely free.
/// </summary>
internal static class TaskbarSemanticLayout
{
    private const double CompactAcrossDip = 32;
    private const double NormalAcrossDip = 40;
    private const double MaxAcrossDip = 80;
    private const double MiniAcrossDip = 24;
    private const double MiniMaxAcrossDip = 32;
    private const double MiniHorizontalAlongDip = 72;
    private const double MiniVerticalAlongDip = 72;

    /// <summary>Measures alignment from the Start button itself, not from the registry or drawn ink.</summary>
    /// <param name="startButton">Start button rectangle in taskbar client coordinates.</param>
    /// <param name="width">Taskbar client width in pixels.</param>
    /// <param name="height">Taskbar client height in pixels.</param>
    /// <param name="centered">True when Start sits away from the leading edge; false when left-aligned.</param>
    /// <returns>False when no usable Start rectangle was supplied.</returns>
    internal static bool TryMeasureCenteredFromStart(Rect startButton, double width, double height,
        out bool centered)
    {
        centered = false;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return false;
        if (startButton.IsEmpty || startButton.Width <= 0 || startButton.Height <= 0) return false;
        bool vertical = height > width;
        double length = vertical ? height : width;
        double thickness = vertical ? width : height;
        double startAlong = vertical ? startButton.Top : startButton.Left;
        double startEnd = vertical ? startButton.Bottom : startButton.Right;
        if (!double.IsFinite(startAlong) || !double.IsFinite(startEnd) || startEnd <= startAlong ||
            startAlong >= length) return false;
        // A left-aligned Start button hugs the leading edge, allowing only the inner padding a
        // plumpness setting adds inside the band. A centered Start stays far from that edge even
        // when the app group is nearly full and pushes it close to the corner (StartAllBack
        // keeps TaskbarAl=0 while drawing a centered Start, so the rectangle is the evidence).
        double edgeTolerance = Math.Max(6, thickness * 0.35);
        centered = startAlong > edgeTolerance;
        return true;
    }

    /// <summary>Places the panel at its anchor: the leading corner or after a leading widget for
    /// centered Start, and immediately before the tray or the trailing widgets button for left Start.</summary>
    /// <param name="width">Taskbar client width in pixels.</param>
    /// <param name="height">Taskbar client height in pixels.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <param name="occupied">Semantic occupied rectangles in taskbar client coordinates.</param>
    /// <param name="centered">Measured alignment of the taskbar.</param>
    /// <param name="trayStart">Known leading coordinate of the system tray, when available from the native tray window.</param>
    /// <param name="reserveBreathingRoom">True while the panel is hidden: appearance requires the
    /// stricter 2x gap. False while the panel is visible: keeping the slot only needs 1x.</param>
    /// <param name="centeredLeadingLimit">Leading coordinate of the centered Start button when known.
    /// If the corner is occupied by another item such as the native weather widget, centered
    /// placement may use a free gap before Start; without this limit only the corner is used.</param>
    /// <param name="widgetsButton">Rectangle of the Windows widgets (weather) button when UI
    /// Automation reported it. With left-aligned Start it marks the trailing widget the panel must
    /// sit before, even when the widget is wide and does not touch the tray.</param>
    /// <param name="knownAppButtons">App task button rectangles in taskbar client coordinates.
    /// A narrow trailing obstacle that contains one of these is an app button, not a weather widget.</param>
    /// <param name="appGroupAuthoritative">True when the shell exposes an explicit app-group band
    /// (StartAllBack TaskListRect); the heuristic weather fallback must not override it.</param>
    /// <returns>The anchored placement, or null when the anchor cannot fit without covering content.</returns>
    internal static TaskbarPanelPlacement? FindAnchorPlacement(double width, double height, double scale,
        IReadOnlyList<Rect> occupied, bool centered, double? trayStart = null,
        bool reserveBreathingRoom = false, bool? previousCompact = null,
        double? centeredLeadingLimit = null, Rect? widgetsButton = null,
        IReadOnlyList<Rect>? knownAppButtons = null, bool appGroupAuthoritative = false)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || !double.IsFinite(scale) ||
            width <= 0 || height <= 0 || scale <= 0) return null;
        bool vertical = height > width;
        double length = vertical ? height : width, thickness = vertical ? width : height;
        double gap = Math.Ceiling(4 * scale);

        List<Rect> allRuns = Order(occupied, length, vertical);

        double trayBoundary = ResolveTrayBoundaryHint(allRuns, trayStart, length, vertical);
        double tolerance = Math.Max(2, gap);
        List<(double Start, double End)> obstacles =
            MergeObstacles(allRuns, trayBoundary, tolerance, length, vertical);
        double requiredGap = reserveBreathingRoom ? 2 * gap : gap;
        double clusterGap = Math.Ceiling(28 * scale);

        var gaps = new List<(double Lo, double Hi, bool EndsAtTray)>();
        if (centered)
        {
            double firstObstacleStart = obstacles.Count > 0 ? obstacles[0].Start : trayBoundary;
            double limit = centeredLeadingLimit is double rawLimit && double.IsFinite(rawLimit) && rawLimit > 0
                ? Math.Min(length, rawLimit)
                : firstObstacleStart;
            double cursor = 0;
            foreach (var (start, end) in obstacles)
            {
                if (start >= limit) break;
                if (start > cursor) gaps.Add((cursor, Math.Min(start, limit), false));
                cursor = Math.Max(cursor, Math.Min(end, limit));
                if (cursor >= limit) break;
            }
            if (cursor < limit) gaps.Add((cursor, limit, false));
        }
        else
        {
            double cursor = 0;
            foreach (var (start, end) in obstacles)
            {
                if (start > cursor) gaps.Add((cursor, Math.Min(start, trayBoundary), false));
                cursor = Math.Max(cursor, end);
                if (cursor >= trayBoundary) break;
            }
            if (cursor < trayBoundary) gaps.Add((cursor, trayBoundary, true));
        }

        if (centered)
        {
            foreach (var gapRange in gaps)
            {
                TaskbarPanelPlacement? selected = PlaceInGap(gapRange.Lo, gapRange.Hi, gapRange.EndsAtTray);
                if (selected is not null) return selected;
            }
            return null;
        }

        // Left-aligned Start anchors at the trailing end: immediately before the Windows widgets
        // (weather) button when it is the last semantic cluster, otherwise immediately before the
        // tray. The widgets button is a fixed semantic anchor, so a wide weather pill never makes
        // the panel jump into the middle of the app group or hide while space is free.
        var leftCandidates = new List<(double Lo, double Hi, bool EndsAtTray)>();
        (double Start, double End) trailingCluster = obstacles.Count > 0
            ? ResolveTrailingCluster(obstacles, clusterGap)
            : (0, 0);
        bool widgetAnchored = false;
        if (obstacles.Count > 0 && widgetsButton is Rect widget && IsUsable(widget))
        {
            double widgetAlong = vertical ? widget.Top : widget.Left;
            double widgetEnd = vertical ? widget.Bottom : widget.Right;
            bool inTrailingCluster = widgetEnd > widgetAlong &&
                widgetAlong >= trailingCluster.Start - 1e-6 &&
                widgetAlong <= trailingCluster.End + 1e-6;
            // A Widgets button inside the app row (for example StartAllBack's classic
            // taskbar button with app icons continuing after it) is not the trailing weather
            // widget; anchoring there used to hide the panel even with a free gap before the tray.
            bool appButtonAfterWidget = HasAppButtonAfter(knownAppButtons, widgetEnd, vertical);
            if (inTrailingCluster && !appButtonAfterWidget &&
                widgetAlong > 0 && widgetAlong < trayBoundary)
            {
                double anchor = ClusterStartAt(obstacles, widgetAlong, clusterGap);
                double lo = LastObstacleEndBefore(obstacles, anchor);
                if (anchor - lo > 0) leftCandidates.Add((lo, anchor, false));
                widgetAnchored = true;
            }
        }
        if (!widgetAnchored)
        {
            // Default: the trailing gap immediately before the tray. When the trailing obstacle
            // touches the tray, the last gap is before that trailing cluster: only a weather-like
            // cluster qualifies. A cluster containing known app buttons or an authoritative app
            // band is the app group, so the panel must compact or hide instead of parking in an
            // internal gap between app buttons.
            if (gaps.Count > 0)
            {
                var lastGap = gaps[^1];
                bool trailingClusterIsApp = obstacles.Count > 0 && !appGroupAuthoritative &&
                    ClusterContainsAppButton(knownAppButtons, trailingCluster.Start,
                        obstacles[^1].End, vertical);
                if (lastGap.EndsAtTray || (obstacles.Count > 0 &&
                    !appGroupAuthoritative && !trailingClusterIsApp))
                {
                    if (lastGap.Lo > 0 || lastGap.EndsAtTray) leftCandidates.Add(lastGap);
                }
            }
            // Fallback for shells that do not expose the widgets button: a narrow or
            // tray-touching trailing cluster is treated as the widget and the panel sits before
            // it. This is only a fallback; the semantic widgets rectangle above is authoritative,
            // an explicit app-group band is authoritative, and a cluster containing known app
            // task buttons is an app button, never a weather widget.
            if (!appGroupAuthoritative && gaps.Count >= 2 && obstacles.Count > 0)
            {
                var lastObstacle = obstacles[^1];
                double clusterStart = trailingCluster.Start;
                bool lastGapEndsAtTray = gaps[^1].EndsAtTray;
                bool lastTouchesTray = lastObstacle.End >= trayBoundary - 1e-6;
                double compactAlong = Math.Ceiling((vertical ? 64 : 104) * scale);
                bool lastIsNarrow = lastObstacle.End - lastObstacle.Start <= compactAlong + 1e-6;
                bool clusterHasAppButton = ClusterContainsAppButton(knownAppButtons, clusterStart,
                    lastObstacle.End, vertical);
                if (!clusterHasAppButton && lastGapEndsAtTray &&
                    (lastTouchesTray || lastIsNarrow) && clusterStart > 0)
                {
                    for (int gapIndex = gaps.Count - 2; gapIndex >= 0; gapIndex--)
                    {
                        var preceding = gaps[gapIndex];
                        if (preceding.Hi > clusterStart + 1e-6) continue;
                        if (preceding.Lo > 0) leftCandidates.Add(preceding);
                        break;
                    }
                }
            }
        }
        foreach (var gapRange in leftCandidates)
        {
            TaskbarPanelPlacement? selected = PlaceInGap(gapRange.Lo, gapRange.Hi, gapRange.EndsAtTray);
            if (selected is not null) return selected;
        }
        // StartAllBack can center app icons separately from a left Start. When the centered
        // app band fills the trailing gap, the free leading gap between Start and that band
        // is still a safe semantic anchor; never search internal gaps inside the band.
        if (!centered && centeredLeadingLimit is double fallbackLimit &&
            double.IsFinite(fallbackLimit) && fallbackLimit > 0)
        {
            double limit = Math.Min(length, fallbackLimit);
            double cursor = 0;
            var leadingGaps = new List<(double Lo, double Hi, bool EndsAtTray)>();
            foreach (var (start, end) in obstacles)
            {
                if (start >= limit) break;
                if (start > cursor) leadingGaps.Add((cursor, Math.Min(start, limit), false));
                cursor = Math.Max(cursor, Math.Min(end, limit));
                if (cursor >= limit) break;
            }
            if (cursor < limit) leadingGaps.Add((cursor, limit, false));
            foreach (var gapRange in leadingGaps)
            {
                TaskbarPanelPlacement? selected = PlaceInGap(gapRange.Lo, gapRange.Hi, gapRange.EndsAtTray);
                if (selected is not null) return selected;
            }
        }
        return null;

        TaskbarPanelPlacement? PlaceInGap(double lo, double hi, bool endsAtTray)
        {
            TaskbarPanelPlacement? TryFit(bool compact, double spacing, bool mini = false)
            {
                double alongDip = vertical
                    ? mini ? MiniVerticalAlongDip : compact ? 64 : 88
                    : mini ? MiniHorizontalAlongDip : compact ? 104 : 144;
                double along = Math.Ceiling(alongDip * scale);
                double minAcrossDip = mini ? MiniAcrossDip : compact ? CompactAcrossDip : NormalAcrossDip;
                double maxAcrossDip = mini ? MiniMaxAcrossDip : MaxAcrossDip;
                double minAcross = Math.Ceiling(minAcrossDip * scale);
                double across = Math.Clamp(thickness - 2 * gap, minAcross, Math.Ceiling(maxAcrossDip * scale));
                if (thickness < across + 2 || length < along + 2 * gap) return null;
                double cross = Math.Floor((thickness - across) / 2);
                double rawStart = centered
                    ? (lo <= 0 ? gap : lo + spacing)
                    : hi - (endsAtTray ? gap : spacing) - along;
                double start = Math.Ceiling(rawStart);
                if (start < gap || start + along > hi + 1e-6) return null;
                if (centered)
                {
                    if (start + along + spacing > hi + 1e-6) return null;
                }
                else
                {
                    double spacingToLeft = lo <= 0 ? gap : spacing;
                    if (start < lo + spacingToLeft - 1e-6) return null;
                }
                Rect bounds = vertical
                    ? new Rect(cross, Math.Ceiling(start), across, along)
                    : new Rect(Math.Ceiling(start), cross, along, across);
                return new(bounds, compact, vertical, mini);
            }
            if (previousCompact is true)
            {
                TaskbarPanelPlacement? kept = TryFit(true, requiredGap);
                if (kept is not null)
                {
                    TaskbarPanelPlacement? upgraded = TryFit(false, requiredGap + gap);
                    return upgraded ?? kept;
                }
            }
            else if (previousCompact is false)
            {
                TaskbarPanelPlacement? kept = TryFit(false, requiredGap);
                if (kept is not null) return kept;
            }
            bool miniAllowed = thickness < Math.Ceiling(CompactAcrossDip * scale) + 2;
            return TryFit(false, requiredGap) ?? TryFit(true, requiredGap) ??
                (miniAllowed ? TryFit(false, requiredGap, true) : null);
        }
    }

    private static bool IsUsable(Rect rectangle) =>
        !rectangle.IsEmpty && rectangle.Width > 0 && rectangle.Height > 0 &&
        double.IsFinite(rectangle.Left) && double.IsFinite(rectangle.Top) &&
        double.IsFinite(rectangle.Right) && double.IsFinite(rectangle.Bottom);

    private static bool HasAppButtonAfter(IReadOnlyList<Rect>? knownAppButtons,
        double widgetEnd, bool vertical)
    {
        if (knownAppButtons is not { Count: > 0 }) return false;
        foreach (Rect button in knownAppButtons)
        {
            if (!IsUsable(button)) continue;
            double end = vertical ? button.Bottom : button.Right;
            if (end > widgetEnd + 1e-6) return true;
        }
        return false;
    }

    private static bool ClusterContainsAppButton(IReadOnlyList<Rect>? knownAppButtons,
        double clusterStart, double clusterEnd, bool vertical)
    {
        if (knownAppButtons is not { Count: > 0 }) return false;
        foreach (Rect button in knownAppButtons)
        {
            if (!IsUsable(button)) continue;
            double buttonStart = vertical ? button.Top : button.Left;
            double buttonEnd = vertical ? button.Bottom : button.Right;
            if (buttonEnd > clusterStart + 1e-6 && buttonStart < clusterEnd - 1e-6) return true;
        }
        return false;
    }

    /// <summary>Resolves Start position for StartAllBack legacy mode from its own setting.</summary>
    /// <param name="centered">Measured alignment.</param>
    /// <param name="source">Measured alignment source.</param>
    /// <param name="centerIconsMode">TaskbarCenterIcons: 0 left, 1 separately, 2 together.</param>
    /// <param name="legacyActive">Whether StartAllBack legacy taskbar was verified.</param>
    /// <returns>Effective alignment and its source.</returns>
    internal static (bool Centered, string Source) ResolveStartAllBackLegacyStart(bool centered,
        string source, int centerIconsMode, bool legacyActive)
    {
        if (!legacyActive) return (centered, source);
        return centerIconsMode switch
        {
            1 => (true, "startallback-separately"),
            2 => (true, "startallback-together"),
            _ => (false, "startallback-left")
        };
    }

    /// <summary>Applies StartAllBack's semantic centering mode to the measured alignment.</summary>
    /// <param name="centered">Alignment measured from the Start rectangle and registry.</param>
    /// <param name="source">Alignment source label.</param>
    /// <param name="centerIconsMode">StartAllBack TaskbarCenterIcons value: 0 none, 1 separately, 2 together.</param>
    /// <param name="bandValid">Whether the StartAllBack app band was decoded and validated.</param>
    /// <param name="hasCenterShift">Whether StartAllBack published a non-zero CenterShift property.</param>
    /// <returns>The effective alignment and its source.</returns>
    internal static (bool Centered, string Source) ApplyStartAllBackCenterMode(bool centered,
        string source, int centerIconsMode, bool bandValid, bool hasCenterShift)
    {
        if (!bandValid) return (centered, source);
        if (centerIconsMode == 2) return (true, "startallback-together");
        if (centerIconsMode == 1) return (false, "startallback-separately");
        if (hasCenterShift) return (false, "startallback-center-shift");
        return (centered, source);
    }

    /// <summary>Drops the phantom leading Start rectangle StartAllBack leaves at the corner
    /// while drawing the centered "together" Start with the app band.</summary>
    /// <param name="occupied">Semantic occupied rectangles.</param>
    /// <param name="startRect">Measured Start rectangle.</param>
    /// <param name="band">Validated StartAllBack app band, or empty.</param>
    /// <param name="tolerance">Edge tolerance in pixels.</param>
    /// <returns>Occupied rectangles without the phantom leading Start.</returns>
    internal static IReadOnlyList<Rect> DropPhantomLeadingStart(IReadOnlyList<Rect> occupied,
        Rect startRect, Rect band, double tolerance)
    {
        if (!IsUsable(startRect) || !IsUsable(band)) return occupied;
        if (band.Left <= tolerance + 1e-6) return occupied;
        if (startRect.Left > tolerance + 1e-6 || startRect.Right > band.Left - tolerance + 1e-6)
            return occupied;
        var filtered = occupied.Where(rectangle => !(Math.Abs(rectangle.Left - startRect.Left) <= 1 &&
            Math.Abs(rectangle.Top - startRect.Top) <= 1 &&
            Math.Abs(rectangle.Right - startRect.Right) <= 1 &&
            Math.Abs(rectangle.Bottom - startRect.Bottom) <= 1)).ToArray();
        return filtered.Length == occupied.Count ? occupied : filtered;
    }

    private static (double Start, double End) ResolveTrailingCluster(
        IReadOnlyList<(double Start, double End)> obstacles, double clusterGap)
    {
        int index = obstacles.Count - 1;
        while (index > 0 && obstacles[index].Start - obstacles[index - 1].End <= clusterGap)
            index--;
        return (obstacles[index].Start, obstacles[^1].End);
    }

    private static double ClusterStartAt(IReadOnlyList<(double Start, double End)> obstacles,
        double point, double clusterGap)
    {
        int index = -1;
        for (int candidate = 0; candidate < obstacles.Count; candidate++)
        {
            if (obstacles[candidate].End >= point - 1e-6)
            {
                index = candidate;
                break;
            }
        }
        if (index < 0 || obstacles[index].Start > point + 1e-6) return point;
        while (index > 0 && obstacles[index].Start - obstacles[index - 1].End <= clusterGap)
            index--;
        return obstacles[index].Start;
    }

    private static double LastObstacleEndBefore(
        IReadOnlyList<(double Start, double End)> obstacles, double anchor)
    {
        double end = 0;
        foreach (var obstacle in obstacles)
        {
            if (obstacle.Start >= anchor - 1e-6) break;
            end = Math.Max(end, Math.Min(obstacle.End, anchor));
        }
        return end;
    }

    private static double ResolveTrayBoundaryHint(IReadOnlyList<Rect> orderedRuns, double? trayStart,
        double length, bool vertical)
    {
        if (trayStart is double hint && double.IsFinite(hint) && hint > 0 && hint <= length)
            return hint;
        if (orderedRuns.Count > 0)
        {
            Rect last = orderedRuns[^1];
            double lastEnd = vertical ? last.Bottom : last.Right;
            if (lastEnd >= length - 2) return vertical ? last.Top : last.Left;
        }
        return length;
    }

    private static List<(double Start, double End)> MergeObstacles(IReadOnlyList<Rect> orderedRuns,
        double trayBoundary, double tolerance, double length, bool vertical)
    {
        var obstacles = new List<(double Start, double End)>();
        foreach (Rect run in orderedRuns)
        {
            double start = vertical ? run.Top : run.Left;
            double end = vertical ? run.Bottom : run.Right;
            // Semantic tray buttons may start a few pixels before TrayNotifyWnd. Runs that
            // begin at or just before the boundary and cross into the tray are tray chrome.
            if (start >= trayBoundary ||
                (start >= trayBoundary - tolerance && end > trayBoundary)) continue;
            start = Math.Max(0, start);
            end = Math.Min(Math.Min(end, trayBoundary), length);
            if (end <= start) continue;
            if (obstacles.Count > 0 && start <= obstacles[^1].End)
            {
                (double prevStart, double prevEnd) = obstacles[^1];
                if (end > prevEnd) obstacles[^1] = (prevStart, end);
            }
            else
            {
                obstacles.Add((start, end));
            }
        }
        return obstacles;
    }

    private static List<Rect> Order(IReadOnlyList<Rect> runs, double length, bool vertical) =>
        runs.Where(rectangle => !rectangle.IsEmpty && rectangle.Width > 0 && rectangle.Height > 0 &&
            (vertical ? rectangle.Bottom > 0 && rectangle.Top < length
                : rectangle.Right > 0 && rectangle.Left < length))
            .OrderBy(rectangle => vertical ? rectangle.Top : rectangle.Left).ToList();
}
