using System.Runtime.InteropServices;

namespace PrayerAutomation.UI;

/// <summary>Physical bounds, work area, and DPI scale of one connected display.</summary>
/// <param name="DeviceName">Stable Windows device name such as <c>\\.\DISPLAY1</c>.</param>
/// <param name="IsPrimary">True when Windows marks this display as the primary monitor.</param>
/// <param name="MonitorLeft">Monitor left edge in physical screen pixels.</param>
/// <param name="MonitorTop">Monitor top edge in physical screen pixels.</param>
/// <param name="MonitorRight">Monitor right edge in physical screen pixels.</param>
/// <param name="MonitorBottom">Monitor bottom edge in physical screen pixels.</param>
/// <param name="WorkLeft">Work-area left edge in physical screen pixels.</param>
/// <param name="WorkTop">Work-area top edge in physical screen pixels.</param>
/// <param name="WorkRight">Work-area right edge in physical screen pixels.</param>
/// <param name="WorkBottom">Work-area bottom edge in physical screen pixels.</param>
/// <param name="ScaleFactor">Effective DPI divided by 96 for this monitor.</param>
internal readonly record struct DesktopWidgetMonitor(
    string DeviceName,
    bool IsPrimary,
    int MonitorLeft,
    int MonitorTop,
    int MonitorRight,
    int MonitorBottom,
    int WorkLeft,
    int WorkTop,
    int WorkRight,
    int WorkBottom,
    double ScaleFactor)
{
    /// <summary>Gets the usable work-area width in physical screen pixels.</summary>
    internal int WorkWidth => Math.Max(0, WorkRight - WorkLeft);

    /// <summary>Gets the usable work-area height in physical screen pixels.</summary>
    internal int WorkHeight => Math.Max(0, WorkBottom - WorkTop);
}

/// <summary>Enumerates connected displays for independent desktop widget windows.</summary>
internal static class DesktopWidgetMonitors
{
    private const uint MonitorInfoPrimary = 0x00000001;
    private const int EffectiveDpi = 0;

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr deviceContext, ref NativeRect monitorRect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        internal int Size;
        internal NativeRect Monitor;
        internal NativeRect Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string DeviceName;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr deviceContext, IntPtr clipRect,
        MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>Enumerates displays, primary first, and returns an empty list when Windows cannot be queried.</summary>
    /// <returns>Connected displays with their work areas and DPI scales.</returns>
    internal static IReadOnlyList<DesktopWidgetMonitor> Enumerate()
    {
        var monitors = new List<DesktopWidgetMonitor>();
        try
        {
            MonitorEnumProc callback = (monitor, _, ref _, _) => CaptureMonitor(monitor, monitors);
            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
                return Array.Empty<DesktopWidgetMonitor>();
            GC.KeepAlive(callback);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return Array.Empty<DesktopWidgetMonitor>();
        }
        return monitors
            .OrderByDescending(monitor => monitor.IsPrimary)
            .ThenBy(monitor => monitor.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(monitor => monitor.MonitorLeft)
            .ThenBy(monitor => monitor.MonitorTop)
            .ToArray();
    }

    /// <summary>Reads one monitor's work area and DPI scale into the enumeration list.</summary>
    /// <param name="monitor">Native monitor handle supplied by the callback.</param>
    /// <param name="monitors">Collected monitor descriptions.</param>
    /// <returns>True so enumeration continues to every display.</returns>
    private static bool CaptureMonitor(IntPtr monitor, List<DesktopWidgetMonitor> monitors)
    {
        var info = new MonitorInfoEx
        {
            Size = Marshal.SizeOf<MonitorInfoEx>(),
            DeviceName = string.Empty
        };
        if (!ReadMonitorInfo(monitor, ref info) || info.Work.Right <= info.Work.Left ||
            info.Work.Bottom <= info.Work.Top) return true;
        double scale = ReadScaleFactor(monitor);
        string deviceName = string.IsNullOrWhiteSpace(info.DeviceName)
            ? $"monitor-{monitors.Count + 1}"
            : info.DeviceName.Trim();
        monitors.Add(new DesktopWidgetMonitor(
            deviceName,
            (info.Flags & MonitorInfoPrimary) != 0,
            info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom,
            info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom,
            scale));
        return true;
    }

    /// <summary>Reads a monitor's effective DPI scale, falling back to 100% when unavailable.</summary>
    /// <param name="monitor">Native monitor handle.</param>
    /// <returns>Effective DPI divided by 96.</returns>
    private static double ReadScaleFactor(IntPtr monitor)
    {
        try
        {
            if (GetDpiForMonitor(monitor, EffectiveDpi, out uint dpiX, out _) == 0 && dpiX > 0)
                return dpiX / 96d;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        return 1d;
    }
}
