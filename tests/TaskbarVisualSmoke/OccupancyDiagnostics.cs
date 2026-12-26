extern alias ProductUi;

using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

/// <summary>Read-only occupancy and geometry result for one taskbar host.</summary>
internal sealed record HostOccupancyProbe(
    string Description,
    bool UiaComplete,
    string UiaStatus,
    Rect? Placement);

/// <summary>Read-only occupancy result for one or more taskbar hosts.</summary>
internal sealed record OccupancyProbeResult(
    string Description,
    bool Complete,
    string Status,
    IReadOnlyList<HostOccupancyProbe> Hosts);

/// <summary>Read-only diagnostics for taskbar occupancy and placement without touching settings or Explorer.</summary>
internal static class OccupancyDiagnostics
{
    private const int MaxNative = 16;
    private const int MaxAutomation = 24;
    private const string PanelTitlePrefix = "PrayerAutomation.TaskbarCountdown";
    private static readonly string[] IgnoredNativeClasses =
    [
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Windows.UI.Input.InputSite.WindowClass",
        "Windows.UI.Core.CoreWindow",
        "WorkerW"
    ];

    /// <summary>Describes native and UI Automation occupancy with a deadline so a stuck provider cannot hang the report.</summary>
    /// <param name="hosts">Taskbar hosts to inspect.</param>
    /// <param name="timeout">Maximum wait for the read-only probe.</param>
    /// <returns>Compact diagnostic text for the report.</returns>
    internal static async Task<string> DescribeAsync(IReadOnlyList<TaskbarHostInfo> hosts, TimeSpan timeout)
        => (await ProbeAsync(hosts, timeout)).Description;

    /// <summary>Runs one host's occupancy and geometry probe with a deadline.</summary>
    /// <param name="host">Taskbar host to inspect.</param>
    /// <param name="timeout">Maximum wait for the read-only probe.</param>
    /// <param name="excludedProcessIds">Processes whose windows and UIA elements are not taskbar occupancy.</param>
    /// <returns>Structured probe result for the host.</returns>
    internal static async Task<HostOccupancyProbe> ProbeHostAsync(TaskbarHostInfo host, TimeSpan timeout,
        IReadOnlySet<uint>? excludedProcessIds = null)
    {
        OccupancyProbeResult result = await ProbeAsync([host], timeout, excludedProcessIds);
        if (result.Hosts.Count > 0) return result.Hosts[0];
        return new HostOccupancyProbe(
            $"host {host.ClassName} 0x{host.Handle.ToInt64():X}: {result.Description}",
            false, result.Status, null);
    }

    /// <summary>Probes native and UI Automation occupancy for the supplied hosts with a deadline.</summary>
    /// <param name="hosts">Taskbar hosts to inspect.</param>
    /// <param name="timeout">Maximum wait for the read-only probe.</param>
    /// <param name="excludedProcessIds">Processes whose windows and UIA elements are not taskbar occupancy.</param>
    /// <returns>Combined and per-host results.</returns>
    internal static async Task<OccupancyProbeResult> ProbeAsync(IReadOnlyList<TaskbarHostInfo> hosts, TimeSpan timeout,
        IReadOnlySet<uint>? excludedProcessIds = null)
    {
        Task<OccupancyProbeResult> probe = Task.Run(() => DescribeHosts(hosts, excludedProcessIds));
        if (await Task.WhenAny(probe, Task.Delay(timeout)) == probe) return await probe;
        _ = probe.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        string message = $"diagnostik occupancy timeout setelah {timeout.TotalSeconds:0.#} dtk (UIA tidak merespons)";
        var timeoutHosts = hosts.Select(host => new HostOccupancyProbe(
            $"host {host.ClassName} 0x{host.Handle.ToInt64():X}: {message}",
            false, "timeout", null)).ToList();
        return new OccupancyProbeResult(message, false, "timeout", timeoutHosts);
    }

    /// <summary>Describes native and UI Automation occupancy for the supplied taskbar hosts.</summary>
    /// <param name="hosts">Taskbar hosts to inspect.</param>
    /// <returns>Compact diagnostic text for the report.</returns>
    internal static string Describe(IReadOnlyList<TaskbarHostInfo> hosts)
        => DescribeHosts(hosts, null).Description;

    private static OccupancyProbeResult DescribeHosts(IReadOnlyList<TaskbarHostInfo> hosts,
        IReadOnlySet<uint>? excludedProcessIds)
    {
        try
        {
            List<HostOccupancyProbe> probes = hosts
                .Select(host => DescribeHost(host, excludedProcessIds))
                .ToList();
            bool complete = probes.Count > 0 && probes.All(probe => probe.UiaComplete);
            string status = probes.Count == 0 ? "tidak ada host"
                : complete ? "lengkap"
                : string.Join("; ", probes.Where(probe => !probe.UiaComplete)
                    .Select(probe => probe.UiaStatus).Distinct());
            return new OccupancyProbeResult(
                string.Join(" || ", probes.Select(probe => probe.Description)),
                complete, status, probes);
        }
        catch (Exception ex)
        {
            string status = $"gagal: {ex.GetType().Name}";
            return new OccupancyProbeResult(
                $"diagnostik occupancy gagal: {ex.GetType().Name}: {ex.Message}",
                false, status, []);
        }
    }

    private static HostOccupancyProbe DescribeHost(TaskbarHostInfo host,
        IReadOnlySet<uint>? excludedProcessIds)
    {
        IntPtr awareness = NativeMethods.GetWindowDpiAwarenessContext(host.Handle);
        IntPtr previousContext = awareness != IntPtr.Zero
            ? NativeMethods.SetThreadDpiAwarenessContext(awareness)
            : IntPtr.Zero;
        try
        {
            return DescribeHostCore(host, excludedProcessIds);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
                NativeMethods.SetThreadDpiAwarenessContext(previousContext);
        }
    }

    private static HostOccupancyProbe DescribeHostCore(TaskbarHostInfo host,
        IReadOnlySet<uint>? excludedProcessIds)
    {
        Rect hostRect = NativeMethods.TryGetWindowRect(host.Handle, out Rect current) ? current : host.Bounds;
        if (!NativeMethods.GetClientRect(host.Handle, out NativeMethods.NativeRect clientRect))
        {
            clientRect = new NativeMethods.NativeRect
            {
                Right = (int)Math.Round(hostRect.Width),
                Bottom = (int)Math.Round(hostRect.Height)
            };
        }
        int clientWidth = Math.Max(0, clientRect.Right - clientRect.Left);
        int clientHeight = Math.Max(0, clientRect.Bottom - clientRect.Top);
        int dpi = (int)NativeMethods.GetDpiForWindow(host.Handle);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var clientBounds = new Rect(0, 0, clientWidth, clientHeight);
        bool hasClientOrigin = NativeMethods.TryGetClientOriginOnScreen(
            host.Handle, out int clientOriginX, out int clientOriginY);
        Rect clientScreen = hasClientOrigin
            ? new Rect(clientOriginX, clientOriginY, clientWidth, clientHeight)
            : Rect.Empty;
        NativeMethods.NativeRegionInfo hostRegion = NativeMethods.ReadWindowRegion(host.Handle);

        var nativeRects = new List<(Rect Rect, string ClassName)>();
        NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
        {
            if (!NativeMethods.IsWindowVisible(window)) return true;
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerProcessId);
            if (ownerProcessId == (uint)Environment.ProcessId) return true;
            if (excludedProcessIds is not null && excludedProcessIds.Contains(ownerProcessId)) return true;
            string title = NativeMethods.GetWindowTitle(window);
            if (title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) return true;
            string className = NativeMethods.GetWindowClassName(window);
            if (IgnoredNativeClasses.Contains(className, StringComparer.Ordinal)) return true;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return true;
            if (!NativeMethods.TryMapScreenRectToClient(host.Handle, bounds, out Rect mapped)) return true;
            Rect client = ClipToClient(mapped, clientBounds);
            if (!client.IsEmpty) nativeRects.Add((client, className));
            return true;
        }, IntPtr.Zero);

        var automationRects = new List<(Rect Rect, string Label)>();
        bool automationTruncated = false;
        string automationError = "";
        try
        {
            AutomationElement root = AutomationElement.FromHandle(host.Handle);
            ControlType[] controlTypes =
            [
                ControlType.Button, ControlType.MenuItem, ControlType.ListItem, ControlType.TabItem,
                ControlType.Edit, ControlType.ComboBox, ControlType.CheckBox, ControlType.Hyperlink,
                ControlType.Image, ControlType.Text
            ];
            System.Windows.Automation.Condition condition = new OrCondition(controlTypes
                .Select(type => (System.Windows.Automation.Condition)new PropertyCondition(
                    AutomationElement.ControlTypeProperty, type))
                .ToArray());
            AutomationElementCollection elements = root.FindAll(TreeScope.Descendants, condition);
            foreach (AutomationElement element in elements)
            {
                if (automationRects.Count >= MaxAutomation)
                {
                    automationTruncated = true;
                    break;
                }
                try
                {
                    AutomationElement.AutomationElementInformation info = element.Current;
                    if (info.ProcessId == Environment.ProcessId ||
                        (excludedProcessIds is not null && excludedProcessIds.Contains((uint)info.ProcessId)) ||
                        info.IsOffscreen) continue;
                    Rect bounds = info.BoundingRectangle;
                    if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
                    if (!NativeMethods.TryMapScreenRectToClient(host.Handle, bounds, out Rect mapped)) continue;
                    Rect client = ClipToClient(mapped, clientBounds);
                    if (client.IsEmpty) continue;
                    string typeName = info.ControlType.ProgrammaticName.Replace(
                        "ControlType.", "", StringComparison.Ordinal);
                    automationRects.Add((client, $"{typeName} '{Truncate(info.Name, 32)}'"));
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
                {
                    // The element vanished while the taskbar rebuilt.
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
            COMException or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            automationError = ex.GetType().Name;
        }

        bool uiaComplete = automationError.Length == 0 && !automationTruncated && automationRects.Count > 0;
        string uiaStatus = automationError.Length > 0
            ? $"gagal: {automationError}"
            : automationTruncated
                ? $"terpotong di {MaxAutomation} elemen"
                : automationRects.Count == 0 ? "kosong (tidak ada elemen terlihat)" : "lengkap";
        string alignment = ReadTaskbarAlignment(out int? rawValue);
        bool centered = rawValue == 1;
        IReadOnlyList<Rect> nativeOccupancy = nativeRects.Select(item => item.Rect).ToList();
        IReadOnlyList<Rect> automationOccupancy = automationRects.Select(item => item.Rect).ToList();
        IReadOnlyList<Rect> occupied = nativeOccupancy.Concat(automationOccupancy).ToList();
        Rect? placement = null;
        string placementText;
        string nativePlacement = "";
        string automationPlacement = "";
        if (uiaComplete)
        {
            (string combinedText, placement) = EvaluatePlacement(clientWidth, clientHeight, scale, occupied, centered);
            nativePlacement = EvaluatePlacement(clientWidth, clientHeight, scale, nativeOccupancy, centered).Text;
            automationPlacement = EvaluatePlacement(clientWidth, clientHeight, scale, automationOccupancy, centered).Text;
            placementText = $"gabungan: {combinedText}; native saja: {nativePlacement}; UIA saja: {automationPlacement}";
        }
        else
        {
            placementText = $"gabungan: tidak dinilai (UIA {uiaStatus})";
        }

        string regionText = DescribeHostRegion(hostRect, clientWidth, clientHeight, hostRegion);
        string originText = hasClientOrigin ? $"({clientOriginX},{clientOriginY})" : "tidak terbaca";
        string clientScreenText = hasClientOrigin ? FormatRect(clientScreen) : "tidak terbaca";
        string ownPanelText = DescribeOwnPanelState();
        var parts = new List<string>
        {
            $"host {host.ClassName} 0x{host.Handle.ToInt64():X} rect={FormatRect(hostRect)} " +
            $"client={clientWidth}x{clientHeight} clientOrigin={originText} clientScreen={clientScreenText} " +
            $"DPI {dpi} skala={scale:0.##} {alignment} {regionText}" +
            (automationError.Length > 0 ? $"; UIA error={automationError}" : ""),
            $"{placementText}; UIA={uiaStatus}; " +
            $"native={nativeRects.Count} jendela, UIA={automationRects.Count} elemen; " +
            $"{ownPanelText}"
        };
        if (nativeRects.Count > 0)
        {
            parts.Add("native: " + string.Join(", ", nativeRects.Take(MaxNative).Select(item =>
                $"[{FormatRect(item.Rect)}] {item.ClassName}")));
        }
        if (automationRects.Count > 0)
        {
            parts.Add("UIA: " + string.Join(", ", automationRects.Take(MaxAutomation).Select(item =>
                $"[{FormatRect(item.Rect)}] {item.Label}")));
        }
        return new HostOccupancyProbe(string.Join("; ", parts), uiaComplete, uiaStatus, placement);
    }

    private static string DescribeHostRegion(Rect hostRect, int clientWidth, int clientHeight,
        NativeMethods.NativeRegionInfo region)
    {
        string label = region.Type switch
        {
            0 => "tanpa-region (seluruh jendela)",
            1 => "kosong",
            2 => "sederhana",
            3 => "kompleks",
            _ => $"jenis-{region.Type}"
        };
        if (region.Type == 1)
            return $"region={label} box=- bandEfektif=0x0";
        if (region.Type is 2 or 3 && region.HasBox)
        {
            int width = Math.Max(0, region.Box.Right - region.Box.Left);
            int height = Math.Max(0, region.Box.Bottom - region.Box.Top);
            var screenBox = new Rect(
                hostRect.Left + region.Box.Left, hostRect.Top + region.Box.Top, width, height);
            bool vertical = height > width;
            int thickness = vertical ? width : height;
            return $"region={label} boxWindow=({region.Box.Left},{region.Box.Top})-({region.Box.Right},{region.Box.Bottom}) " +
                $"boxScreen={FormatRect(screenBox)} orientasi={(vertical ? "vertikal" : "horizontal")} " +
                $"bandEfektif={width}x{height} tebal={thickness}";
        }
        bool hostVertical = hostRect.Height > hostRect.Width;
        int hostThickness = hostVertical ? clientWidth : clientHeight;
        return $"region={label} box=- orientasi={(hostVertical ? "vertikal" : "horizontal")} " +
            $"bandEfektif={clientWidth}x{clientHeight} tebal={hostThickness}";
    }

    private static Rect ClipToClient(Rect rectangle, Rect clientBounds)
    {
        if (rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0) return Rect.Empty;
        rectangle.Intersect(clientBounds);
        return rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0 ? Rect.Empty : rectangle;
    }

    private static string ReadTaskbarAlignment(out int? rawValue)
    {
        rawValue = null;
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", writable: false);
            object? value = key?.GetValue("TaskbarAl");
            if (value is int number)
            {
                rawValue = number;
                return $"TaskbarAl={number}";
            }
            return value is null ? "TaskbarAl=tidak ada" : $"TaskbarAl={value}";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return "TaskbarAl=tidak terbaca";
        }
    }

    private static (string Text, Rect? Bounds) EvaluatePlacement(int width, int height, double scale,
        IReadOnlyList<Rect> occupied, bool centered)
    {
        try
        {
            Assembly assembly = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
            Type layoutType = assembly.GetType("PrayerAutomation.UI.TaskbarPanelLayout", throwOnError: true)!;
            MethodInfo method = layoutType.GetMethod(
                "FindPlacementForAlignment", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(layoutType.FullName, "FindPlacementForAlignment");
            object? result = method.Invoke(null,
                [(double)width, (double)height, scale, occupied, null, centered]);
            if (result is null) return ("penempatan=null (tidak ada slot)", null);
            Type placementType = result.GetType();
            Rect? bounds = placementType.GetProperty("Bounds")?.GetValue(result) as Rect?;
            bool compact = placementType.GetProperty("Compact")?.GetValue(result) is bool compactValue && compactValue;
            bool vertical = placementType.GetProperty("Vertical")?.GetValue(result) is bool verticalValue && verticalValue;
            return ($"penempatan={(compact ? "ringkas" : "normal")} {(vertical ? "vertikal" : "horizontal")} " +
                (bounds is Rect rect ? FormatRect(rect) : "rect=tidak terbaca"), bounds);
        }
        catch (Exception ex)
        {
            Exception inner = ex is TargetInvocationException { InnerException: Exception invocationInner }
                ? invocationInner
                : ex;
            return ($"penempatan=tidak terbaca({inner.GetType().Name}: {inner.Message})", null);
        }
    }

    private static string DescribeOwnPanelState()
    {
        uint processId = (uint)Environment.ProcessId;
        var windows = new HashSet<IntPtr>();
        foreach (IntPtr topLevel in NativeMethods.EnumerateTopLevelWindows())
        {
            windows.Add(topLevel);
            NativeMethods.EnumChildWindows(topLevel, (child, _) =>
            {
                windows.Add(child);
                return true;
            }, IntPtr.Zero);
        }
        var panels = new List<IntPtr>();
        foreach (IntPtr window in windows)
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint ownerProcessId);
            if (ownerProcessId != processId) continue;
            string title = NativeMethods.GetWindowTitle(window);
            if (title.StartsWith(PanelTitlePrefix, StringComparison.Ordinal)) panels.Add(window);
        }
        if (panels.Count == 0) return "panel sendiri=tidak ada (tersembunyi saat pengukuran)";
        int displayed = panels.Count(NativeMethods.IsWindowDisplayed);
        return displayed == 0
            ? $"panel sendiri=0/{panels.Count} tampil (tersembunyi saat pengukuran)"
            : $"panel sendiri={displayed}/{panels.Count} tampil";
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string normalized = value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal).Trim();
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength] + "...";
    }

    private static string FormatRect(Rect rect) =>
        $"({rect.Left:0},{rect.Top:0})-({rect.Right:0},{rect.Bottom:0}) {rect.Width:0}x{rect.Height:0}";
}
