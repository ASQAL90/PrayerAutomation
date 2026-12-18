extern alias ProductUi;

using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

/// <summary>Read-only diagnostics for taskbar occupancy and placement without touching settings or Explorer.</summary>
internal static class OccupancyDiagnostics
{
    private const int MaxNative = 16;
    private const int MaxAutomation = 24;
    private static readonly string[] IgnoredNativeClasses =
    [
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Windows.UI.Input.InputSite.WindowClass",
        "Windows.UI.Core.CoreWindow"
    ];

    /// <summary>Describes native and UI Automation occupancy with a deadline so a stuck provider cannot hang the report.</summary>
    /// <param name="hosts">Taskbar hosts to inspect.</param>
    /// <param name="timeout">Maximum wait for the read-only probe.</param>
    /// <returns>Compact diagnostic text for the report.</returns>
    internal static async Task<string> DescribeAsync(IReadOnlyList<TaskbarHostInfo> hosts, TimeSpan timeout)
    {
        Task<string> probe = Task.Run(() => Describe(hosts));
        if (await Task.WhenAny(probe, Task.Delay(timeout)) == probe) return await probe;
        _ = probe.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return $"diagnostik occupancy timeout setelah {timeout.TotalSeconds:0.#} dtk (UIA tidak merespons)";
    }

    /// <summary>Describes native and UI Automation occupancy for the supplied taskbar hosts.</summary>
    /// <param name="hosts">Taskbar hosts to inspect.</param>
    /// <returns>Compact diagnostic text for the report.</returns>
    internal static string Describe(IReadOnlyList<TaskbarHostInfo> hosts)
    {
        try
        {
            return string.Join(" || ", hosts.Select(DescribeHost));
        }
        catch (Exception ex)
        {
            return $"diagnostik occupancy gagal: {ex.GetType().Name}: {ex.Message}";
        }
    }

    private static string DescribeHost(TaskbarHostInfo host)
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

        var nativeRects = new List<(Rect Rect, string ClassName)>();
        NativeMethods.EnumChildWindows(host.Handle, (window, _) =>
        {
            if (!NativeMethods.IsWindowVisible(window)) return true;
            string className = NativeMethods.GetWindowClassName(window);
            if (IgnoredNativeClasses.Contains(className, StringComparer.Ordinal)) return true;
            if (!NativeMethods.TryGetWindowRect(window, out Rect bounds)) return true;
            Rect client = ToClientRectangle(bounds, hostRect, clientBounds);
            if (!client.IsEmpty) nativeRects.Add((client, className));
            return true;
        }, IntPtr.Zero);

        var automationRects = new List<(Rect Rect, string Label)>();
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
                if (automationRects.Count >= MaxAutomation) break;
                try
                {
                    AutomationElement.AutomationElementInformation info = element.Current;
                    if (info.ProcessId == Environment.ProcessId || info.IsOffscreen) continue;
                    Rect bounds = info.BoundingRectangle;
                    if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
                    Rect client = ToClientRectangle(bounds, hostRect, clientBounds);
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
            automationError = $"; UIA gagal: {ex.GetType().Name}";
        }

        string alignment = ReadTaskbarAlignment(out int? rawValue);
        bool centered = rawValue == 1;
        IReadOnlyList<Rect> nativeOccupancy = nativeRects.Select(item => item.Rect).ToList();
        IReadOnlyList<Rect> automationOccupancy = automationRects.Select(item => item.Rect).ToList();
        IReadOnlyList<Rect> occupied = nativeOccupancy.Concat(automationOccupancy).ToList();
        string nativePlacement = DescribePlacement(clientWidth, clientHeight, scale, nativeOccupancy, centered);
        string automationPlacement = DescribePlacement(clientWidth, clientHeight, scale, automationOccupancy, centered);
        string placement = DescribePlacement(clientWidth, clientHeight, scale, occupied, centered);

        var parts = new List<string>
        {
            $"host {host.ClassName} 0x{host.Handle.ToInt64():X} rect={FormatRect(hostRect)} " +
            $"client={clientWidth}x{clientHeight} DPI {dpi} skala={scale:0.##} {alignment}{automationError}",
            $"gabungan: {placement}; native saja: {nativePlacement}; UIA saja: {automationPlacement}; " +
            $"native={nativeRects.Count} jendela, UIA={automationRects.Count} elemen"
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
        return string.Join("; ", parts);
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

    private static string DescribePlacement(int width, int height, double scale,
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
            if (result is null) return "penempatan=null (tidak ada slot)";
            Type placementType = result.GetType();
            Rect? bounds = placementType.GetProperty("Bounds")?.GetValue(result) as Rect?;
            bool compact = placementType.GetProperty("Compact")?.GetValue(result) is bool compactValue && compactValue;
            bool vertical = placementType.GetProperty("Vertical")?.GetValue(result) is bool verticalValue && verticalValue;
            return $"penempatan={(compact ? "ringkas" : "normal")} {(vertical ? "vertikal" : "horizontal")} " +
                (bounds is Rect rect ? FormatRect(rect) : "rect=tidak terbaca");
        }
        catch (Exception ex)
        {
            Exception inner = ex is TargetInvocationException { InnerException: Exception invocationInner }
                ? invocationInner
                : ex;
            return $"penempatan=tidak terbaca({inner.GetType().Name}: {inner.Message})";
        }
    }

    private static Rect ToClientRectangle(Rect rectangle, Rect hostRect, Rect clientBounds)
    {
        if (rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0) return Rect.Empty;
        rectangle.Offset(-hostRect.Left, -hostRect.Top);
        rectangle.Intersect(clientBounds);
        return rectangle.IsEmpty || rectangle.Width <= 0 || rectangle.Height <= 0 ? Rect.Empty : rectangle;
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
