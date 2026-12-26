using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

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

    internal delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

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
        public ushort ServicePackMajor;
        public ushort ServicePackMinor;
        public ushort SuiteMask;
        public byte ProductType;
        public byte Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRegionInfo
    {
        public int Type;
        public bool HasBox;
        public NativeRect Box;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public NativeRect Monitor;
        public NativeRect Work;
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

    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? windowName);

    [DllImport("user32.dll")]
    internal static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);

    [DllImport("user32.dll")]
    internal static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr data);

    /// <summary>Enumerates all top-level windows, including windows in higher shell z-bands.</summary>
    /// <returns>Top-level window handles in enumeration order.</returns>
    internal static IReadOnlyList<IntPtr> EnumerateTopLevelWindows()
    {
        // EnumWindows only walks the default desktop bands on Windows 11, so
        // Start and Search windows can be missing. FindWindowEx with a null
        // parent starts from the desktop window list and crosses bands.
        var windows = new List<IntPtr>();
        var seen = new HashSet<IntPtr>();
        IntPtr after = IntPtr.Zero;
        while (true)
        {
            IntPtr found = FindWindowEx(IntPtr.Zero, after, null, null);
            if (found == IntPtr.Zero || !seen.Add(found)) break;
            windows.Add(found);
            after = found;
        }
        return windows;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsIconic(IntPtr window);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);

    /// <summary>Checks whether a window is visible, not minimized, and not cloaked by DWM.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>True when the window is actually painted on screen.</returns>
    internal static bool IsWindowDisplayed(IntPtr window) =>
        DescribeDisplayState(window) == "tampil";

    /// <summary>Describes why a window is not painted on screen, or "tampil" when it is.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Short Indonesian state label for report details.</returns>
    internal static string DescribeDisplayState(IntPtr window)
    {
        if (!IsWindowVisible(window)) return "tidak terlihat (WS_VISIBLE mati)";
        if (IsIconic(window)) return "terminimize";
        // DWMWA_CLOAKED (14) is nonzero when DWM hides the window, e.g. during
        // Show Desktop or virtual-desktop switches.
        if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return $"ter-cloak DWM (0x{cloaked:X})";
        return "tampil";
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsChild(IntPtr parent, IntPtr window);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetParent(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr window, int index);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>Requests the Aero Peek preview window to close, as DWM itself does on deactivation.</summary>
    /// <param name="window">LivePreview window handle.</param>
    /// <param name="error">Win32 error code when the message was rejected, otherwise zero.</param>
    /// <returns>True when the close message was queued.</returns>
    internal static bool TryClosePeekWindow(IntPtr window, out int error)
    {
        bool queued = window != IntPtr.Zero && PostMessageW(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
        error = queued ? 0 : Marshal.GetLastWin32Error();
        return queued;
    }

    /// <summary>Reads the owner window handle (GW_OWNER), or zero when unowned.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Owner window handle.</returns>
    internal static IntPtr GetOwner(IntPtr window) => GetWindow(window, 4);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    internal static extern bool GetClientRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int MapWindowPoints(IntPtr from, IntPtr to, [In, Out] NativePoint[] points, uint count);

    [DllImport("gdi32.dll")]
    private static extern int GetRgnBox(IntPtr region, out NativeRect rect);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int mode);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool GetLayeredWindowAttributes(IntPtr window, out uint colorKey, out byte alpha, out uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowEnabled(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);

    [DllImport("user32.dll")]
    internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("gdi32.dll", SetLastError = true)]
    internal static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("user32.dll")]
    internal static extern int GetWindowRgn(IntPtr window, IntPtr region);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    internal static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClipCursor(out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true,
        CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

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

    /// <summary>Reads whether a window is on its monitor's primary display.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>True when the window is on the primary monitor.</returns>
    internal static bool IsOnPrimaryMonitor(IntPtr window)
    {
        IntPtr monitor = MonitorFromWindow(window, 2); // MONITOR_DEFAULTTONEAREST
        if (monitor == IntPtr.Zero) return false;
        var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>(), DeviceName = "" };
        return GetMonitorInfoW(monitor, ref info) && (info.Flags & MonitorInfoFlagPrimary) != 0;
    }

    /// <summary>Reads the window bounds as a WPF rectangle.</summary>
    /// <param name="window">Window handle.</param>
    /// <param name="bounds">Window bounds in physical pixels.</param>
    /// <returns>True when bounds were read.</returns>
    internal static bool TryGetWindowRect(IntPtr window, out Rect bounds)
    {
        if (GetWindowRect(window, out NativeRect rect))
        {
            bounds = new Rect(rect.Left, rect.Top, Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
            return true;
        }
        bounds = Rect.Empty;
        return false;
    }

    /// <summary>Reads the window style bits (GWL_STYLE).</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Style as an unsigned 32-bit value.</returns>
    internal static uint GetWindowStyle(IntPtr window) => IntPtr.Size == 8
        ? unchecked((uint)GetWindowLongPtr64(window, -16).ToInt64())
        : unchecked((uint)GetWindowLong32(window, -16));

    /// <summary>Reads the extended window style bits (GWL_EXSTYLE).</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Extended style as an unsigned 32-bit value.</returns>
    internal static uint GetWindowExStyle(IntPtr window) => IntPtr.Size == 8
        ? unchecked((uint)GetWindowLongPtr64(window, -20).ToInt64())
        : unchecked((uint)GetWindowLong32(window, -20));

    /// <summary>Reads a window title.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Window title, or an empty string when unavailable.</returns>
    internal static string GetWindowTitle(IntPtr window)
    {
        var builder = new StringBuilder(256);
        int length = GetWindowTextW(window, builder, builder.Capacity);
        return length > 0 ? builder.ToString(0, length) : "";
    }

    /// <summary>Reads a window class name.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Window class name, or an empty string when unavailable.</returns>
    internal static string GetWindowClassName(IntPtr window)
    {
        var builder = new StringBuilder(256);
        int length = GetClassNameW(window, builder, builder.Capacity);
        return length > 0 ? builder.ToString(0, length) : "";
    }

    /// <summary>Resolves the executable path of the process that owns a window.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Executable path, or an empty string when the process cannot be queried.</returns>
    internal static string ResolveOwnerExecutable(IntPtr window)
    {
        GetWindowThreadProcessId(window, out uint processId);
        if (processId == 0) return "";
        IntPtr process = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return "";
        try
        {
            var builder = new StringBuilder(1024);
            uint size = (uint)builder.Capacity;
            return QueryFullProcessImageName(process, 0, builder, ref size) ? builder.ToString(0, (int)size) : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Reads the window region kind for a window.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>0 for no region or error, 1 for empty, 2 for simple, 3 for complex.</returns>
    internal static int GetRegionType(IntPtr window) => ReadWindowRegion(window).Type;

    /// <summary>Reads the window region kind and bounding box in window coordinates.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Region kind and bounding box when available.</returns>
    internal static NativeRegionInfo ReadWindowRegion(IntPtr window)
    {
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero) return default;
        try
        {
            int type = GetWindowRgn(window, region);
            int boxResult = GetRgnBox(region, out NativeRect box);
            return new NativeRegionInfo { Type = type, HasBox = boxResult != 0, Box = box };
        }
        finally
        {
            DeleteObject(region);
        }
    }

    /// <summary>Checks whether a window region contains a whole rectangle, including any holes.</summary>
    /// <param name="window">Window handle.</param>
    /// <param name="left">Rectangle left in window coordinates.</param>
    /// <param name="top">Rectangle top in window coordinates.</param>
    /// <param name="right">Rectangle right in window coordinates.</param>
    /// <param name="bottom">Rectangle bottom in window coordinates.</param>
    /// <param name="detail">Short result description, or the remaining uncovered area.</param>
    /// <returns>True when no part of the rectangle lies outside the window region.</returns>
    internal static bool RegionContainsRect(IntPtr window, int left, int top, int right, int bottom, out string detail)
    {
        if (right <= left || bottom <= top)
        {
            detail = "rect kosong";
            return false;
        }
        IntPtr hostRegion = CreateRectRgn(0, 0, 0, 0);
        IntPtr slotRegion = CreateRectRgn(left, top, right, bottom);
        IntPtr remainder = CreateRectRgn(0, 0, 0, 0);
        if (hostRegion == IntPtr.Zero || slotRegion == IntPtr.Zero || remainder == IntPtr.Zero)
        {
            if (hostRegion != IntPtr.Zero) DeleteObject(hostRegion);
            if (slotRegion != IntPtr.Zero) DeleteObject(slotRegion);
            if (remainder != IntPtr.Zero) DeleteObject(remainder);
            detail = "region gagal dibuat";
            return false;
        }
        try
        {
            int type = GetWindowRgn(window, hostRegion);
            if (type == 0)
            {
                bool insideWindow = TryGetWindowRect(window, out Rect bounds) &&
                    left >= 0 && top >= 0 && right <= bounds.Width && bottom <= bounds.Height;
                detail = insideWindow ? "tanpa-region; di dalam jendela" : "tanpa-region; di luar jendela";
                return insideWindow;
            }
            if (type == 1)
            {
                detail = "region jendela kosong";
                return false;
            }
            int combined = CombineRgn(remainder, slotRegion, hostRegion, 4); // RGN_DIFF
            if (combined == 1)
            {
                detail = "seluruh slot di dalam region";
                return true;
            }
            if (combined == 0)
            {
                detail = $"CombineRgn gagal ({Marshal.GetLastWin32Error()})";
                return false;
            }
            int boxResult = GetRgnBox(remainder, out NativeRect box);
            detail = boxResult == 0
                ? "ada bagian di luar region (box gagal dibaca)"
                : $"ada bagian di luar region, sisa=({box.Left},{box.Top})-({box.Right},{box.Bottom})";
            return false;
        }
        finally
        {
            DeleteObject(hostRegion);
            DeleteObject(slotRegion);
            DeleteObject(remainder);
        }
    }

    /// <summary>Maps a client-area origin from a window to physical screen coordinates.</summary>
    /// <param name="window">Source window handle.</param>
    /// <param name="x">Client origin X in screen pixels.</param>
    /// <param name="y">Client origin Y in screen pixels.</param>
    /// <returns>True when MapWindowPoints succeeded.</returns>
    internal static bool TryGetClientOriginOnScreen(IntPtr window, out int x, out int y)
    {
        var points = new[] { new NativePoint() };
        if (!TryMapPoints(window, IntPtr.Zero, points))
        {
            x = 0;
            y = 0;
            return false;
        }
        x = points[0].X;
        y = points[0].Y;
        return true;
    }

    /// <summary>Maps a screen rectangle into another window's client coordinates.</summary>
    /// <param name="window">Target window handle.</param>
    /// <param name="screen">Rectangle in physical screen pixels.</param>
    /// <param name="client">Rectangle in target client coordinates.</param>
    /// <returns>True when both corners were mapped.</returns>
    internal static bool TryMapScreenRectToClient(IntPtr window, Rect screen, out Rect client)
    {
        client = Rect.Empty;
        if (screen.IsEmpty || !double.IsFinite(screen.Left) || !double.IsFinite(screen.Top) ||
            !double.IsFinite(screen.Right) || !double.IsFinite(screen.Bottom)) return false;
        var leftTop = new[] { new NativePoint { X = (int)Math.Round(screen.Left), Y = (int)Math.Round(screen.Top) } };
        var rightBottom = new[] { new NativePoint { X = (int)Math.Round(screen.Right), Y = (int)Math.Round(screen.Bottom) } };
        if (!TryMapPoints(IntPtr.Zero, window, leftTop) || !TryMapPoints(IntPtr.Zero, window, rightBottom))
            return false;
        int left = Math.Min(leftTop[0].X, rightBottom[0].X);
        int right = Math.Max(leftTop[0].X, rightBottom[0].X);
        int top = Math.Min(leftTop[0].Y, rightBottom[0].Y);
        int bottom = Math.Max(leftTop[0].Y, rightBottom[0].Y);
        client = new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        return true;
    }

    private static bool TryMapPoints(IntPtr from, IntPtr to, NativePoint[] points)
    {
        Marshal.SetLastPInvokeError(0);
        int result = MapWindowPoints(from, to, points, (uint)points.Length);
        return result != 0 || Marshal.GetLastWin32Error() == 0;
    }

    /// <summary>Gets the virtual screen bounds in physical pixels.</summary>
    /// <returns>The virtual screen rectangle.</returns>
    internal static Rect GetVirtualScreenBounds()
    {
        int left = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
        int top = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
        int width = GetSystemMetrics(78); // SM_CXVIRTUALSCREEN
        int height = GetSystemMetrics(79); // SM_CYVIRTUALSCREEN
        if (width <= 0 || height <= 0)
        {
            width = GetSystemMetrics(0);
            height = GetSystemMetrics(1);
        }
        return new Rect(left, top, Math.Max(0, width), Math.Max(0, height));
    }

    /// <summary>Sends one keyboard key press or release with SendInput.</summary>
    /// <param name="vk">Virtual-key code.</param>
    /// <param name="keyDown">True for key down, false for key up.</param>
    /// <returns>True when the input event was accepted.</returns>
    internal static bool SendKey(ushort vk, bool keyDown) => SendKey(vk, keyDown, out _);

    /// <summary>Sends one keyboard key press or release and reports the Win32 error on failure.</summary>
    /// <param name="vk">Virtual-key code.</param>
    /// <param name="keyDown">True for key down, false for key up.</param>
    /// <param name="error">Win32 error code when the event was rejected, otherwise zero.</param>
    /// <returns>True when the input event was accepted.</returns>
    internal static bool SendKey(ushort vk, bool keyDown, out int error)
    {
        Input[] inputs = [CreateKeyInput(vk, keyDown)];
        bool accepted = SendInput(1, inputs, Marshal.SizeOf<Input>()) == 1;
        error = accepted ? 0 : Marshal.GetLastWin32Error();
        return accepted;
    }

    /// <summary>Sends a shortcut by pressing keys in order and releasing them in reverse.</summary>
    /// <param name="keys">Virtual-key codes in press order.</param>
    /// <returns>True when every input event was accepted.</returns>
    internal static bool SendShortcut(params ushort[] keys)
    {
        if (keys.Length == 0) return true;
        var inputs = new List<Input>(keys.Length * 2);
        foreach (ushort vk in keys) inputs.Add(CreateKeyInput(vk, keyDown: true));
        for (int index = keys.Length - 1; index >= 0; index--)
            inputs.Add(CreateKeyInput(keys[index], keyDown: false));
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == (uint)inputs.Count;
    }

    /// <summary>Result of one synthetic left click attempt.</summary>
    internal readonly record struct MouseClickResult(
        bool Accepted, int Error, bool CursorLanded, int ActualX, int ActualY);

    /// <summary>Moves the cursor to a virtual-screen point and clicks the left button in steps.</summary>
    /// <param name="x">X coordinate in physical screen pixels.</param>
    /// <param name="y">Y coordinate in physical screen pixels.</param>
    /// <returns>Whether the click was accepted and where the cursor actually landed.</returns>
    internal static async Task<MouseClickResult> SendLeftClickAtAsync(int x, int y)
    {
        Rect screen = GetVirtualScreenBounds();
        if (screen.Width <= 1 || screen.Height <= 1) return new(false, 0, false, 0, 0);
        // Send the move, button down, and button up as separate calls with gaps.
        // A single SendInput batch can deliver the click to the window under the
        // old cursor position while the shell is still processing the warp.
        bool moved = SendMouseMoveAbsolute(screen, x, y);
        await Task.Delay(140);
        if (!GetCursorPosition(out int actualX, out int actualY))
            return new(false, Marshal.GetLastWin32Error(), false, 0, 0);
        bool landed = Math.Abs(actualX - x) <= 2 && Math.Abs(actualY - y) <= 2;
        if (!landed)
        {
            moved = SendMouseMoveAbsolute(screen, x, y);
            await Task.Delay(140);
            if (GetCursorPosition(out actualX, out actualY))
                landed = Math.Abs(actualX - x) <= 2 && Math.Abs(actualY - y) <= 2;
        }
        if (!landed)
        {
            // Some shell states swallow injected relative moves; SetCursorPos
            // moves the pointer directly and is verified the same way.
            bool positioned = SetCursorPos(x, y);
            await Task.Delay(140);
            if (positioned && GetCursorPosition(out actualX, out actualY))
            {
                landed = Math.Abs(actualX - x) <= 2 && Math.Abs(actualY - y) <= 2;
                moved = moved || landed;
            }
        }
        if (!moved || !landed) return new(false, Marshal.GetLastWin32Error(), landed, actualX, actualY);
        Input[] down = [CreateMouseInput(0x0002, 0, 0)]; // MOUSEEVENTF_LEFTDOWN
        if (SendInput(1, down, Marshal.SizeOf<Input>()) != 1)
            return new(false, Marshal.GetLastWin32Error(), true, actualX, actualY);
        await Task.Delay(70);
        Input[] up = [CreateMouseInput(0x0004, 0, 0)]; // MOUSEEVENTF_LEFTUP
        if (SendInput(1, up, Marshal.SizeOf<Input>()) != 1)
            return new(false, Marshal.GetLastWin32Error(), true, actualX, actualY);
        return new(true, 0, true, actualX, actualY);
    }

    private static bool SendMouseMoveAbsolute(Rect screen, int x, int y)
    {
        int normalizedX = (int)Math.Round((x - screen.Left) * 65535.0 / (screen.Width - 1));
        int normalizedY = (int)Math.Round((y - screen.Top) * 65535.0 / (screen.Height - 1));
        Input[] inputs = [CreateMouseInput(0x0001 | 0x8000 | 0x4000, normalizedX, normalizedY)];
        return SendInput(1, inputs, Marshal.SizeOf<Input>()) == 1;
    }

    /// <summary>Returns the window under a physical screen point.</summary>
    /// <param name="x">X coordinate in physical screen pixels.</param>
    /// <param name="y">Y coordinate in physical screen pixels.</param>
    /// <returns>Window handle, or zero when none is found.</returns>
    internal static IntPtr GetWindowAtPoint(int x, int y) =>
        WindowFromPoint(new NativePoint { X = x, Y = y });

    /// <summary>Checks whether a point actually hits the supplied window or one of its children.</summary>
    /// <param name="window">Expected window handle.</param>
    /// <param name="x">X coordinate in physical screen pixels.</param>
    /// <param name="y">Y coordinate in physical screen pixels.</param>
    /// <returns>True when the point hits the window instead of a covering window.</returns>
    internal static bool IsWindowAtPoint(IntPtr window, int x, int y)
    {
        IntPtr hit = GetWindowAtPoint(x, y);
        return hit != IntPtr.Zero && (hit == window || IsChild(window, hit));
    }

    /// <summary>Checks whether the supplied window is what the user sees at a point.</summary>
    /// <param name="window">Expected window handle.</param>
    /// <param name="x">X coordinate in physical screen pixels.</param>
    /// <param name="y">Y coordinate in physical screen pixels.</param>
    /// <param name="allowLivePreview">True only while the test explicitly expects Aero Peek to be active.</param>
    /// <returns>True when the window is painted at the point.</returns>
    internal static bool IsWindowVisiblyAtPoint(IntPtr window, int x, int y, bool allowLivePreview = false)
    {
        IntPtr hit = GetWindowAtPoint(x, y);
        if (hit == IntPtr.Zero) return false;
        if (hit == window || IsChild(window, hit)) return true;
        // DWM's LivePreview window carries the Aero Peek desktop preview. Windows
        // with DWMWA_EXCLUDED_FROM_PEEK (our panel) stay painted above that
        // preview even though it sits higher in z-order and catches hit-testing.
        // Outside the Peek check itself this layer means Peek got stuck, so it
        // must not be treated as a transparent pass-through.
        return allowLivePreview &&
            string.Equals(GetWindowClassName(hit), "LivePreview", StringComparison.Ordinal);
    }

    /// <summary>Finds a displayed Aero Peek (LivePreview) window, or zero when Peek is not active.</summary>
    /// <returns>LivePreview window handle, or zero.</returns>
    internal static IntPtr FindLivePreviewWindow()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero && IsWindow(foreground) &&
            string.Equals(GetWindowClassName(foreground), "LivePreview", StringComparison.Ordinal) &&
            IsWindowDisplayed(foreground)) return foreground;
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (!string.Equals(GetWindowClassName(window), "LivePreview", StringComparison.Ordinal)) return true;
            if (!IsWindowDisplayed(window)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;
        foreach (IntPtr window in EnumerateTopLevelWindows())
        {
            if (!string.Equals(GetWindowClassName(window), "LivePreview", StringComparison.Ordinal)) continue;
            if (!IsWindowDisplayed(window)) continue;
            return window;
        }
        return IntPtr.Zero;
    }

    /// <summary>Describes whether Aero Peek is currently active, including the preview window and foreground state.</summary>
    /// <returns>Short Indonesian status text.</returns>
    internal static string DescribePeekState()
    {
        IntPtr preview = FindLivePreviewWindow();
        return preview == IntPtr.Zero
            ? "Peek tidak aktif"
            : $"Peek aktif: {DescribePeekWindow(preview)}";
    }

    private static string DescribePeekWindow(IntPtr window)
    {
        var parts = new List<string> { $"hwnd=0x{window.ToInt64():X}", DescribeWindow(window) };
        string executable = ResolveOwnerExecutable(window);
        if (!string.IsNullOrEmpty(executable))
        {
            int separator = Math.Max(executable.LastIndexOf('\\'), executable.LastIndexOf('/'));
            parts.Add($"exe='{(separator >= 0 ? executable[(separator + 1)..] : executable)}'");
        }
        string bounds = GetWindowRect(window, out NativeRect rect)
            ? $"({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom}) " +
              $"{Math.Max(0, rect.Right - rect.Left)}x{Math.Max(0, rect.Bottom - rect.Top)}"
            : "tidak terbaca";
        parts.Add($"rect={bounds}");
        parts.Add($"style=0x{GetWindowStyle(window):X8}");
        parts.Add($"terlihat={IsWindowVisible(window)} aktif={IsWindowEnabled(window)} " +
            $"tampil={DescribeDisplayState(window)} depan={GetForegroundWindow() == window}");
        parts.Add($"owner=0x{GetOwner(window).ToInt64():X} parent=0x{GetParent(window).ToInt64():X} " +
            $"root=0x{GetAncestor(window, 2).ToInt64():X}");
        uint exStyle = GetWindowExStyle(window);
        if ((exStyle & 0x00080000) != 0)
        {
            parts.Add(GetLayeredWindowAttributes(window, out uint colorKey, out byte alpha, out uint flags)
                ? $"layered(alpha={alpha}, flags=0x{flags:X}, key=0x{colorKey:X6})"
                : $"layered=tidak terbaca(kode {Marshal.GetLastWin32Error()})");
        }
        parts.Add($"region={GetRegionType(window)}");
        IntPtr above = GetWindow(window, 3); // GW_HWNDPREV
        IntPtr below = GetWindow(window, 2); // GW_HWNDNEXT
        parts.Add($"z-atas='{GetWindowClassName(above)}' z-bawah='{GetWindowClassName(below)}'");
        return string.Join(" ", parts);
    }

    private static readonly (string Name, ushort VirtualKey)[] ObservedKeys =
    [
        ("LWIN", 0x5B), ("RWIN", 0x5C), ("comma", 0xBC), ("Esc", 0x1B),
        ("LShift", 0xA0), ("RShift", 0xA1), ("LCtrl", 0xA2), ("RCtrl", 0xA3),
        ("LAlt", 0xA4), ("RAlt", 0xA5)
    ];

    /// <summary>Lists synthetic and real keys currently reported as down by GetAsyncKeyState.</summary>
    /// <returns>Comma-separated key names, or "tidak ada" when none are down.</returns>
    internal static string DescribeKeyStates()
    {
        string pressed = string.Join(",", ObservedKeys
            .Where(key => IsKeyDown(key.VirtualKey))
            .Select(key => key.Name));
        return pressed.Length == 0 ? "tidak ada" : pressed;
    }

    /// <summary>Describes the window currently under a screen point for failure details.</summary>
    /// <param name="x">X coordinate in physical screen pixels.</param>
    /// <param name="y">Y coordinate in physical screen pixels.</param>
    /// <returns>Class name, process id, title, and extended style flags of the window at the point.</returns>
    internal static string DescribeWindowAt(int x, int y) =>
        DescribeWindow(GetWindowAtPoint(x, y));

    /// <summary>Describes a window for failure details.</summary>
    /// <param name="window">Window handle.</param>
    /// <returns>Class name, process id, title, and visibility flags.</returns>
    internal static string DescribeWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return "tidak ada jendela";
        GetWindowThreadProcessId(window, out uint processId);
        string className = GetWindowClassName(window);
        string title = GetWindowTitle(window);
        uint extended = GetWindowExStyle(window);
        bool cloaked = DwmGetWindowAttribute(window, 14, out int cloakedValue, sizeof(int)) == 0 && cloakedValue != 0;
        return $"kelas '{className}' pid {processId}" +
            (string.IsNullOrEmpty(title) ? "" : $" judul '{title}'") +
            $" exstyle=0x{extended:X8}" +
            (cloaked ? " ter-cloak" : "");
    }

    /// <summary>Summarizes foreground, cursor, clip, and pressed-key state for input failure details.</summary>
    /// <returns>Foreground window description, cursor position, clip rectangle, and pressed keys.</returns>
    internal static string DescribeInputEnvironment()
    {
        string clip = GetClipCursor(out NativeRect rect)
            ? $"({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom})"
            : "tidak diketahui";
        string cursor = GetCursorPosition(out int cursorX, out int cursorY)
            ? $"({cursorX},{cursorY})"
            : "tidak diketahui";
        return $"fokus depan: {DescribeWindow(GetForegroundWindow())}; clip kursor: {clip}; " +
            $"kursor: {cursor}; tombol ditekan: {DescribeKeyStates()}";
    }

    /// <summary>Reads the Win32 error code of the last failed input call.</summary>
    /// <returns>Win32 error code.</returns>
    internal static int GetLastInputError() => Marshal.GetLastWin32Error();

    /// <summary>Moves the cursor to physical screen coordinates.</summary>
    /// <param name="x">X coordinate.</param>
    /// <param name="y">Y coordinate.</param>
    /// <returns>True when the cursor moved.</returns>
    internal static bool SetCursorPosition(int x, int y) => SetCursorPos(x, y);

    /// <summary>Reads the cursor position in physical screen coordinates.</summary>
    /// <param name="x">X coordinate.</param>
    /// <param name="y">Y coordinate.</param>
    /// <returns>True when the position was read.</returns>
    internal static bool GetCursorPosition(out int x, out int y)
    {
        if (GetCursorPos(out NativePoint point))
        {
            x = point.X;
            y = point.Y;
            return true;
        }
        x = 0;
        y = 0;
        return false;
    }

    /// <summary>Gets the foreground window handle.</summary>
    /// <returns>Foreground window handle, or zero when none.</returns>
    internal static IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    /// <summary>Checks whether a virtual key is currently reported as down.</summary>
    /// <param name="vk">Virtual-key code.</param>
    /// <returns>True when the high bit of GetAsyncKeyState is set.</returns>
    internal static bool IsKeyDown(ushort vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static Input CreateKeyInput(ushort vk, bool keyDown)
    {
        const uint KeyUp = 0x0002;
        const uint ExtendedKey = 0x0001;
        uint flags = keyDown ? 0u : KeyUp;
        // Right Alt/Ctrl and the right Windows key are extended keys. The left
        // Windows key (VK_LWIN) is NOT extended: tagging it makes the shell see
        // mismatched keyboard state, which can leave Aero Peek stuck and make
        // Win+S fail to open Search.
        if (vk is 0xA3 or 0xA5 or 0x5C) flags |= ExtendedKey;
        return new Input
        {
            Type = 1, // INPUT_KEYBOARD
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    Vk = vk,
                    Scan = (ushort)MapVirtualKey(vk, 0),
                    Flags = flags,
                    Time = 0,
                    ExtraInfo = IntPtr.Zero
                }
            }
        };
    }

    private static Input CreateMouseInput(uint flags, int dx, int dy) => new()
    {
        Type = 0, // INPUT_MOUSE
        Union = new InputUnion
        {
            Mouse = new MouseInput
            {
                Dx = dx,
                Dy = dy,
                MouseData = 0,
                Flags = flags,
                Time = 0,
                ExtraInfo = IntPtr.Zero
            }
        }
    };
}
