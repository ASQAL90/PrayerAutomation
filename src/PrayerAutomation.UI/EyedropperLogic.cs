namespace PrayerAutomation.UI;

/// <summary>Outcome of one screen eyedropper session.</summary>
internal enum EyedropperOutcome
{
    /// <summary>The user clicked a screen pixel and a color was read.</summary>
    Picked,
    /// <summary>The user cancelled with Escape, right click, or closing the picker.</summary>
    Cancelled,
    /// <summary>The desktop snapshot could not be captured; draft state must stay unchanged.</summary>
    CaptureFailed
}

/// <summary>Result of one eyedropper session; only a picked result carries a color.</summary>
/// <param name="Outcome">Session outcome.</param>
/// <param name="HexColor">Uppercase <c>#RRGGBB</c> for picked results, otherwise empty.</param>
internal readonly record struct EyedropperResult(EyedropperOutcome Outcome, string HexColor)
{
    /// <summary>True when a valid color was picked.</summary>
    public bool IsPicked => Outcome == EyedropperOutcome.Picked && HexColor.Length == 7;

    /// <summary>Creates a picked result normalized to uppercase <c>#RRGGBB</c>.</summary>
    /// <param name="hexColor">Color text returned by the picker.</param>
    /// <returns>A picked result, or a cancelled result when the text is not a valid color.</returns>
    public static EyedropperResult Picked(string? hexColor)
    {
        string normalized = WidgetTextColorLogic.NormalizeHexColor(hexColor);
        return normalized.Length == 7
            ? new EyedropperResult(EyedropperOutcome.Picked, normalized)
            : Cancelled;
    }

    /// <summary>Gets the cancelled session result.</summary>
    public static EyedropperResult Cancelled => new(EyedropperOutcome.Cancelled, string.Empty);

    /// <summary>Gets the failed capture session result.</summary>
    public static EyedropperResult CaptureFailed => new(EyedropperOutcome.CaptureFailed, string.Empty);
}

/// <summary>Rectangle in integer device pixels; width and height are never negative.</summary>
/// <param name="Left">Left edge.</param>
/// <param name="Top">Top edge.</param>
/// <param name="Width">Pixel width.</param>
/// <param name="Height">Pixel height.</param>
internal readonly record struct EyedropperRect(int Left, int Top, int Width, int Height)
{
    /// <summary>Gets the exclusive right edge.</summary>
    public int Right => Left + Width;
    /// <summary>Gets the exclusive bottom edge.</summary>
    public int Bottom => Top + Height;
    /// <summary>Gets whether the rectangle has at least one pixel.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>True when the pixel lies inside the half-open rectangle.</summary>
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    /// <summary>Builds a rectangle from exclusive right/bottom edges, clamping empty spans to zero size.</summary>
    public static EyedropperRect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

    /// <summary>Intersects two rectangles, returning an empty rectangle when they do not overlap.</summary>
    public static EyedropperRect Intersect(EyedropperRect first, EyedropperRect second)
    {
        int left = Math.Max(first.Left, second.Left);
        int top = Math.Max(first.Top, second.Top);
        int right = Math.Min(first.Right, second.Right);
        int bottom = Math.Min(first.Bottom, second.Bottom);
        return FromEdges(left, top, right, bottom);
    }

    /// <summary>Translates this rectangle by subtracting an origin.</summary>
    public EyedropperRect OffsetBy(int x, int y) => new(Left - x, Top - y, Width, Height);
}

/// <summary>One pixel in physical screen coordinates (desktop origin at the primary monitor top-left).</summary>
internal readonly record struct EyedropperPixel(int X, int Y);

/// <summary>
/// Pure geometry and pixel-format rules for the screen eyedropper. Mapping never depends on
/// WPF types, so negative multi-monitor coordinates, mixed DPI scales, and clamped edges are
/// covered directly by unit tests.
/// </summary>
internal static class EyedropperLogic
{
    /// <summary>Opaque color reported when no pixel could be decoded.</summary>
    public const string FallbackHex = "#000000";
    /// <summary>Largest buffer accepted for a 32bpp desktop snapshot (65536 x 65536 is well below .NET's array limit).</summary>
    private const long MaxSnapshotBytes = 1L << 30;

    /// <summary>Maps a monitor-local DIP position to a physical screen pixel clamped to the monitor bounds.</summary>
    /// <param name="localDipX">Horizontal position in DIPs relative to the monitor's top-left.</param>
    /// <param name="localDipY">Vertical position in DIPs relative to the monitor's top-left.</param>
    /// <param name="monitor">Monitor whose physical bounds and DPI scale apply.</param>
    /// <returns>A physical screen pixel inside the monitor.</returns>
    public static EyedropperPixel MapMonitorPoint(double localDipX, double localDipY, DesktopWidgetMonitor monitor) =>
        MapMonitorPoint(localDipX, localDipY, monitor, monitor.ScaleFactor);

    /// <summary>Maps a monitor-local DIP position using an explicit DPI scale.</summary>
    /// <param name="localDipX">Horizontal position in DIPs relative to the monitor's top-left.</param>
    /// <param name="localDipY">Vertical position in DIPs relative to the monitor's top-left.</param>
    /// <param name="monitor">Monitor whose physical bounds apply.</param>
    /// <param name="dpiScale">Physical pixels per DIP measured for the picker surface.</param>
    /// <returns>A physical screen pixel inside the monitor.</returns>
    public static EyedropperPixel MapMonitorPoint(double localDipX, double localDipY,
        DesktopWidgetMonitor monitor, double dpiScale)
    {
        double scale = double.IsFinite(dpiScale) && dpiScale > 0d ? dpiScale : 1d;
        int maxX = Math.Max(monitor.MonitorLeft, monitor.MonitorRight - 1);
        int maxY = Math.Max(monitor.MonitorTop, monitor.MonitorBottom - 1);
        int x = monitor.MonitorLeft + ScaleToPixel(localDipX, scale);
        int y = monitor.MonitorTop + ScaleToPixel(localDipY, scale);
        return new EyedropperPixel(Math.Clamp(x, monitor.MonitorLeft, maxX),
            Math.Clamp(y, monitor.MonitorTop, maxY));
    }

    /// <summary>Converts a DIP offset to a floored physical pixel offset; non-finite values clamp to zero.</summary>
    /// <param name="dip">Offset in DIPs.</param>
    /// <param name="scaleFactor">Physical pixels per DIP.</param>
    /// <returns>Floored non-negative pixel offset.</returns>
    public static int ScaleToPixel(double dip, double scaleFactor)
    {
        double scale = double.IsFinite(scaleFactor) && scaleFactor > 0d ? scaleFactor : 1d;
        if (!double.IsFinite(dip) || dip <= 0d) return 0;
        double scaled = Math.Floor(dip * scale);
        return scaled >= int.MaxValue ? int.MaxValue : (int)scaled;
    }

    /// <summary>Maps a physical screen pixel to a pixel index inside the frozen desktop snapshot.</summary>
    /// <param name="screenPixel">Physical screen pixel.</param>
    /// <param name="snapshotBounds">Physical screen bounds covered by the snapshot.</param>
    /// <param name="snapshotPixel">Snapshot-local pixel coordinates when inside the bounds.</param>
    /// <returns>True when the pixel is inside the snapshot.</returns>
    public static bool TryMapToSnapshot(EyedropperPixel screenPixel, EyedropperRect snapshotBounds,
        out EyedropperPixel snapshotPixel)
    {
        snapshotPixel = default;
        if (!snapshotBounds.Contains(screenPixel.X, screenPixel.Y)) return false;
        snapshotPixel = new EyedropperPixel(screenPixel.X - snapshotBounds.Left,
            screenPixel.Y - snapshotBounds.Top);
        return true;
    }

    /// <summary>Computes the monitor crop region in snapshot-local pixel coordinates.</summary>
    /// <param name="monitor">Monitor to crop.</param>
    /// <param name="snapshotBounds">Physical screen bounds covered by the snapshot.</param>
    /// <returns>Crop rectangle relative to the snapshot origin, or null when the monitor does not overlap.</returns>
    public static EyedropperRect? CropRegionForMonitor(DesktopWidgetMonitor monitor, EyedropperRect snapshotBounds)
    {
        EyedropperRect monitorBounds = EyedropperRect.FromEdges(monitor.MonitorLeft, monitor.MonitorTop,
            monitor.MonitorRight, monitor.MonitorBottom);
        EyedropperRect overlap = EyedropperRect.Intersect(monitorBounds, snapshotBounds);
        if (overlap.IsEmpty) return null;
        return overlap.OffsetBy(snapshotBounds.Left, snapshotBounds.Top);
    }

    /// <summary>Formats raw BGR32 bytes as uppercase <c>#RRGGBB</c>.</summary>
    /// <param name="blue">Blue channel value.</param>
    /// <param name="green">Green channel value.</param>
    /// <param name="red">Red channel value.</param>
    /// <returns>Uppercase RGB hex color.</returns>
    public static string ToHex(byte blue, byte green, byte red) => $"#{red:X2}{green:X2}{blue:X2}";

    /// <summary>Reads one pixel from a top-down 32bpp BGR snapshot as uppercase <c>#RRGGBB</c>.</summary>
    /// <param name="bgr32">Top-down 32bpp snapshot bytes in blue, green, red, unused order.</param>
    /// <param name="width">Snapshot width in pixels.</param>
    /// <param name="height">Snapshot height in pixels.</param>
    /// <param name="x">Pixel column.</param>
    /// <param name="y">Pixel row.</param>
    /// <param name="hex">Decoded uppercase hex color.</param>
    /// <returns>True when the coordinate lies inside the snapshot buffer.</returns>
    public static bool TryReadHex(byte[] bgr32, int width, int height, int x, int y, out string hex)
    {
        hex = FallbackHex;
        if (bgr32 is null || width <= 0 || height <= 0 || x < 0 || y < 0 || x >= width || y >= height) return false;
        long index = ((long)y * width + x) * 4;
        if (index < 0 || index + 3 >= bgr32.Length) return false;
        int offset = (int)index;
        hex = ToHex(bgr32[offset], bgr32[offset + 1], bgr32[offset + 2]);
        return true;
    }

    /// <summary>Reads the color at a physical screen pixel from the frozen snapshot.</summary>
    /// <param name="bgr32">Top-down 32bpp snapshot bytes.</param>
    /// <param name="width">Snapshot width in pixels.</param>
    /// <param name="height">Snapshot height in pixels.</param>
    /// <param name="snapshotBounds">Physical screen bounds covered by the snapshot.</param>
    /// <param name="screenPixel">Physical screen pixel to read.</param>
    /// <param name="hex">Decoded uppercase hex color.</param>
    /// <returns>True when the pixel lies inside the snapshot.</returns>
    public static bool TryPickHex(byte[] bgr32, int width, int height, EyedropperRect snapshotBounds,
        EyedropperPixel screenPixel, out string hex)
    {
        hex = FallbackHex;
        if (!TryMapToSnapshot(screenPixel, snapshotBounds, out EyedropperPixel pixel)) return false;
        return TryReadHex(bgr32, width, height, pixel.X, pixel.Y, out hex);
    }

    /// <summary>Validates snapshot dimensions and computes the 32bpp byte count without overflow.</summary>
    /// <param name="width">Snapshot width in pixels.</param>
    /// <param name="height">Snapshot height in pixels.</param>
    /// <param name="byteCount">Required byte count.</param>
    /// <returns>True when the dimensions are positive and fit an in-memory buffer.</returns>
    public static bool TryComputeSnapshotBytes(int width, int height, out int byteCount)
    {
        byteCount = 0;
        if (width <= 0 || height <= 0) return false;
        long bytes = (long)width * height * 4L;
        if (bytes <= 0 || bytes > MaxSnapshotBytes || bytes > int.MaxValue) return false;
        byteCount = (int)bytes;
        return true;
    }

    /// <summary>Builds the single-monitor fallback description covering the virtual screen at 100%.</summary>
    /// <param name="left">Virtual screen left edge in physical pixels.</param>
    /// <param name="top">Virtual screen top edge in physical pixels.</param>
    /// <param name="width">Virtual screen width in physical pixels.</param>
    /// <param name="height">Virtual screen height in physical pixels.</param>
    /// <param name="scaleFactor">Primary monitor DPI scale, or 1 when unknown.</param>
    /// <returns>Fallback monitor, or null when the virtual screen has no usable area.</returns>
    public static DesktopWidgetMonitor? SingleMonitorFallback(int left, int top, int width, int height, double scaleFactor = 1d)
    {
        if (width <= 0 || height <= 0) return null;
        double scale = double.IsFinite(scaleFactor) && scaleFactor > 0d ? scaleFactor : 1d;
        return new DesktopWidgetMonitor("virtual-screen", true, left, top, left + width, top + height,
            left, top, left + width, top + height, scale);
    }
}
