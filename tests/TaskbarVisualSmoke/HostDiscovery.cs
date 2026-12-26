using System.Windows;

/// <summary>Discovered Explorer taskbar window with geometry, DPI, and owner details.</summary>
internal sealed record TaskbarHostInfo(
    IntPtr Handle,
    string ClassName,
    Rect Bounds,
    bool IsPrimary,
    int Dpi,
    uint ProcessId,
    string OwnerExecutable);

/// <summary>Read-only discovery of taskbar host windows.</summary>
internal static class HostDiscovery
{
    private static readonly string[] TaskbarClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// <summary>Finds all visible top-level taskbar windows.</summary>
    /// <returns>Taskbar host details in discovery order.</returns>
    internal static IReadOnlyList<TaskbarHostInfo> FindHosts()
    {
        var hosts = new List<TaskbarHostInfo>();
        var seen = new HashSet<IntPtr>();
        foreach (string className in TaskbarClasses)
        {
            IntPtr found = IntPtr.Zero;
            while ((found = NativeMethods.FindWindowEx(IntPtr.Zero, found, className, null)) != IntPtr.Zero)
            {
                if (!seen.Add(found)) continue;
                if (!NativeMethods.IsWindow(found) || !NativeMethods.IsWindowVisible(found)) continue;
                if (NativeMethods.GetParent(found) != IntPtr.Zero || NativeMethods.GetAncestor(found, 2) != found) continue;
                if (!NativeMethods.TryGetWindowRect(found, out Rect bounds) || bounds.Width <= 0 || bounds.Height <= 0) continue;
                NativeMethods.GetWindowThreadProcessId(found, out uint processId);
                hosts.Add(new TaskbarHostInfo(
                    found,
                    className,
                    bounds,
                    NativeMethods.IsOnPrimaryMonitor(found),
                    (int)NativeMethods.GetDpiForWindow(found),
                    processId,
                    NativeMethods.ResolveOwnerExecutable(found)));
            }
        }
        return hosts;
    }

    /// <summary>Selects hosts for the requested monitor mode.</summary>
    /// <param name="hosts">Usable hosts.</param>
    /// <param name="monitorMode">"primary" or "all".</param>
    /// <returns>Hosts in scope for the scenario.</returns>
    internal static IReadOnlyList<TaskbarHostInfo> SelectForMonitor(IReadOnlyList<TaskbarHostInfo> hosts, string monitorMode) =>
        monitorMode == "all" ? hosts.ToList() : hosts.Where(host => host.IsPrimary).ToList();

    /// <summary>Gets whether a taskbar host is owned by explorer.exe.</summary>
    /// <param name="host">Taskbar host to check.</param>
    /// <returns>True when the owner executable file name is explorer.exe.</returns>
    internal static bool IsExplorerHost(TaskbarHostInfo host)
    {
        string value = host.OwnerExecutable.Trim().Trim('"');
        int separator = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        string fileName = separator >= 0 ? value[(separator + 1)..] : value;
        return string.Equals(fileName, "explorer.exe", StringComparison.OrdinalIgnoreCase);
    }
}
