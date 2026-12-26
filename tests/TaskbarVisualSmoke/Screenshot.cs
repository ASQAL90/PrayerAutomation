using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingCopyPixelOperation = System.Drawing.CopyPixelOperation;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;
using DrawingSize = System.Drawing.Size;

/// <summary>Result of one screenshot capture.</summary>
internal sealed record ScreenshotResult(string? RelativePath, string? Error, int PixelWidth = 0, int PixelHeight = 0);

/// <summary>Captures screen rectangles into PNG files for the report.</summary>
internal static class Screenshot
{
    private static int _counter;

    /// <summary>Returns the next screenshot sequence number.</summary>
    internal static int NextIndex() => Interlocked.Increment(ref _counter);

    /// <summary>Captures a screen rectangle clamped to the virtual screen.</summary>
    /// <param name="outputDirectory">Report folder.</param>
    /// <param name="fileName">File name without extension.</param>
    /// <param name="bounds">Rectangle in physical pixels.</param>
    /// <returns>Relative path on success, or an error detail.</returns>
    internal static ScreenshotResult Capture(string outputDirectory, string fileName, Rect bounds)
    {
        try
        {
            Rect virtualScreen = NativeMethods.GetVirtualScreenBounds();
            Rect area = Rect.Intersect(bounds, virtualScreen);
            if (area.IsEmpty || area.Width < 1 || area.Height < 1)
                return new ScreenshotResult(null, "Area screenshot kosong atau di luar layar.");
            int left = (int)Math.Floor(area.Left);
            int top = (int)Math.Floor(area.Top);
            int width = Math.Max(1, (int)Math.Ceiling(area.Right) - left);
            int height = Math.Max(1, (int)Math.Ceiling(area.Bottom) - top);
            string safeName = Sanitize(fileName);
            string relative = $"screenshot/{safeName}.png";
            string fullPath = Path.Combine(outputDirectory, "screenshot", safeName + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using var bitmap = new DrawingBitmap(width, height, DrawingPixelFormat.Format32bppArgb);
            using var graphics = DrawingGraphics.FromImage(bitmap);
            graphics.CopyFromScreen(left, top, 0, 0, new DrawingSize(width, height), DrawingCopyPixelOperation.SourceCopy);
            bitmap.Save(fullPath, DrawingImageFormat.Png);
            return new ScreenshotResult(relative, null, width, height);
        }
        catch (Exception ex) when (ex is ExternalException or Win32Exception or IOException or
            UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new ScreenshotResult(null, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string Sanitize(string fileName)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string(fileName.Select(character => invalid.Contains(character) ? '-' : character).ToArray());
    }
}
