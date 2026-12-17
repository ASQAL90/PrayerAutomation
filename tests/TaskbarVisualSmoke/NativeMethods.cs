using System.Runtime.InteropServices;
using System.Text;

/// <summary>Win32 probes used by the visual smoke harness.</summary>
internal static class NativeMethods
{
    private const int MonitorInfoFlagPrimary = 0x00000001;
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    /// <summary>Gets a monitor rectangle, primary flag, and device name.</summary>
    internal sealed record MonitorDetails(int Left, int Top, int Right, int Bottom, bool IsPrimary, string DeviceName, int Dpi)
    {
        /// <summary>Gets the monitor width in physical pixels.</summary>
        internal int Width => Right - Left;
        /// <summary>Gets the monitor height in physical pixels.</summary>
        internal int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OsVersionInfoEx
    {
        public uint Size;
        public uint MajorVersion;
        public uint MinorVersion;
        public uint BuildNumber;
        public uint PlatformId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string ServicePack;
        public uint SuiteMask;
        public byte ProductType;
        public byte Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);

    [DllImport("ntdll.dll")]
    private static extern int RtlGetVersion(ref OsVersionInfoEx version);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>Enables Per-Monitor V2 DPI awareness for the process.</summary>
    /// <returns>True when the process runs with Per-Monitor V2 awareness afterwards.</returns>
    internal static bool TryEnablePerMonitorV2()
    {
        if (IsPerMonitorV2()) return true;
        try
        {
            return SetProcessDpiAwarenessContext(PerMonitorAwareV2) || IsPerMonitorV2();
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Gets whether the current thread runs with Per-Monitor V2 DPI awareness.</summary>
    /// <returns>True when Per-Monitor V2 is active.</returns>
    internal static bool IsPerMonitorV2()
    {
        try
        {
            return AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), PerMonitorAwareV2);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Reads the real Windows version through RtlGetVersion.</summary>
    /// <returns>Major, minor, and build numbers.</returns>
    internal static Version GetWindowsVersion()
    {
        var info = new OsVersionInfoEx { Size = (uint)Marshal.SizeOf<OsVersionInfoEx>(), ServicePack = "" };
        int status = RtlGetVersion(ref info);
        if (status != 0) return Environment.OSVersion.Version;
        return new Version((int)info.MajorVersion, (int)info.MinorVersion, (int)info.BuildNumber);
    }

    /// <summary>Enumerates monitors with physical bounds, primary flag, name, and DPI.</summary>
    /// <returns>Monitor details in enumeration order.</returns>
    internal static IReadOnlyList<MonitorDetails> GetMonitors()
    {
        var monitors = new List<MonitorDetails>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>(), DeviceName = "" };
            if (GetMonitorInfoW(monitor, ref info))
            {
                uint dpiX = 96;
                try
                {
                    if (GetDpiForMonitor(monitor, 0, out uint actualX, out _) == 0 && actualX > 0) dpiX = actualX;
                }
                catch (DllNotFoundException)
                {
                }
                monitors.Add(new MonitorDetails(
                    info.Monitor.Left,
                    info.Monitor.Top,
                    info.Monitor.Right,
                    info.Monitor.Bottom,
                    (info.Flags & MonitorInfoFlagPrimary) != 0,
                    info.DeviceName ?? "",
                    (int)dpiX));
            }
            return true;
        }, IntPtr.Zero);
        return monitors;
    }
}
