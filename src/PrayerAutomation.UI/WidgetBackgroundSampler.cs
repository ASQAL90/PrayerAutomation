using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Media;
using Microsoft.Win32;

namespace PrayerAutomation.UI;

/// <summary>
/// Samples a small screen region behind a widget to feed the auto-contrast text color. The
/// sample stays in memory and never leaves the process. Failures fall back to the Windows
/// light/dark theme so widget rendering never depends on capture availability.
/// </summary>
internal static class WidgetBackgroundSampler
{
    private const uint WdaNone = 0;
    private const uint WdaExcludeFromCapture = 0x11;
    private const uint Srccopy = 0x00CC0020;
    private const int DibRgbColors = 0;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    /// <summary>Returns the sampled backdrop, or a light/dark heuristic when capture is unavailable.</summary>
    /// <param name="windowHandle">Top-level or child widget window handle.</param>
    /// <param name="excludeWindow">True for top-level windows that can be excluded from capture.</param>
    /// <param name="taskbar">True when sampling for the taskbar widget fallback theme.</param>
    internal static Color SampleOrFallback(IntPtr windowHandle, bool excludeWindow, bool taskbar)
    {
        if (windowHandle != IntPtr.Zero && TrySampleWindow(windowHandle, excludeWindow, out Color sampled))
            return sampled;
        return WidgetTextColorLogic.FallbackBackdropColor(taskbar, IsSystemDarkTheme(taskbar));
    }

    /// <summary>Samples the backdrop behind a window; false leaves the caller to use the fallback.</summary>
    internal static bool TrySampleWindow(IntPtr windowHandle, bool excludeWindow, out Color backdrop)
    {
        backdrop = default;
        if (windowHandle == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        if (!GetWindowRect(windowHandle, out NativeRect rect)) return false;
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width < 4 || height < 4) return false;

        if (excludeWindow && SetWindowDisplayAffinity(windowHandle, WdaExcludeFromCapture))
        {
            bool captured = false;
            try
            {
                DwmFlush();
                captured = TryCaptureCenter(rect, out backdrop);
            }
            finally
            {
                SetWindowDisplayAffinity(windowHandle, WdaNone);
                DwmFlush();
            }
            if (captured) return true;
        }
        return TryCaptureRing(rect, out backdrop);
    }

    private static bool TryCaptureCenter(NativeRect rect, out Color color)
    {
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        int sampleWidth = Math.Min(width, 200);
        int sampleHeight = Math.Min(height, 120);
        int x = rect.Left + (width - sampleWidth) / 2;
        int y = rect.Top + (height - sampleHeight) / 2;
        return TryCaptureRegion(x, y, sampleWidth, sampleHeight, out color);
    }

    private static bool TryCaptureRing(NativeRect rect, out Color color)
    {
        const int thickness = 6;
        NativeRect[] strips =
        [
            new() { Left = rect.Left - thickness, Top = rect.Top, Right = rect.Left, Bottom = rect.Bottom },
            new() { Left = rect.Right, Top = rect.Top, Right = rect.Right + thickness, Bottom = rect.Bottom },
            new() { Left = rect.Left, Top = rect.Top - thickness, Right = rect.Right, Bottom = rect.Top },
            new() { Left = rect.Left, Top = rect.Bottom, Right = rect.Right, Bottom = rect.Bottom + thickness }
        ];
        long red = 0, green = 0, blue = 0, count = 0;
        foreach (NativeRect strip in strips)
        {
            if (strip.Right - strip.Left < 1 || strip.Bottom - strip.Top < 1) continue;
            if (!TryCaptureRegion(strip.Left, strip.Top, strip.Right - strip.Left, strip.Bottom - strip.Top,
                    out Color stripColor, out int stripPixels)) continue;
            // Approximate the strip's weighted contribution by its average and pixel count.
            red += stripColor.R * (long)stripPixels;
            green += stripColor.G * (long)stripPixels;
            blue += stripColor.B * (long)stripPixels;
            count += stripPixels;
        }
        if (count == 0)
        {
            color = default;
            return false;
        }
        color = Color.FromRgb((byte)(red / count), (byte)(green / count), (byte)(blue / count));
        return true;
    }

    private static bool TryCaptureRegion(int x, int y, int width, int height, out Color color) =>
        TryCaptureRegion(x, y, width, height, out color, out _);

    private static bool TryCaptureRegion(int x, int y, int width, int height, out Color color, out int sampledPixels)
    {
        color = default;
        sampledPixels = 0;
        if (width < 1 || height < 1) return false;
        int screenX = GetSystemMetrics(SmXVirtualScreen);
        int screenY = GetSystemMetrics(SmYVirtualScreen);
        int screenW = GetSystemMetrics(SmCxVirtualScreen);
        int screenH = GetSystemMetrics(SmCyVirtualScreen);
        int left = Math.Max(x, screenX);
        int top = Math.Max(y, screenY);
        int right = Math.Min(x + width, screenX + screenW);
        int bottom = Math.Min(y + height, screenY + screenH);
        if (right - left < 1 || bottom - top < 1) return false;
        width = Math.Min(right - left, 240);
        height = Math.Min(bottom - top, 160);
        IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            memory = CreateCompatibleDC(screen);
            bitmap = CreateCompatibleBitmap(screen, width, height);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero) return false;
            previous = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, left, top, Srccopy)) return false;
            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };
            byte[] bits = new byte[width * height * 4];
            if (GetDIBits(memory, bitmap, 0, (uint)height, bits, ref info, DibRgbColors) != height) return false;
            int stepX = Math.Max(1, width / 48);
            int stepY = Math.Max(1, height / 32);
            long red = 0, green = 0, blue = 0, count = 0;
            for (int py = 0; py < height; py += stepY)
            {
                for (int px = 0; px < width; px += stepX)
                {
                    int index = (py * width + px) * 4;
                    blue += bits[index];
                    green += bits[index + 1];
                    red += bits[index + 2];
                    count++;
                }
            }
            if (count == 0) return false;
            sampledPixels = checked((int)count);
            color = Color.FromRgb((byte)(red / count), (byte)(green / count), (byte)(blue / count));
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            if (previous != IntPtr.Zero && memory != IntPtr.Zero) SelectObject(memory, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Reads the Windows app/taskbar light-vs-dark preference used only as a fallback.</summary>
    internal static bool IsSystemDarkTheme(bool taskbar)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            string name = taskbar ? "SystemUsesLightTheme" : "AppsUseLightTheme";
            return key?.GetValue(name) is int value && value == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint rasterOperation);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr bitmap, uint start, uint lines,
        byte[] bits, ref BitmapInfo info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }
}
