using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrayerAutomation.UI;

/// <summary>Encodes JPEG cache derivatives at their expected dimensions using a centred fill/crop.</summary>
internal sealed class WpfLockScreenCacheImageEncoder : ILockScreenCacheImageEncoder
{
    /// <inheritdoc/>
    public void Encode(string sourcePath, string destinationPath, int width, int height)
    {
        BitmapImage source = new();
        using (FileStream input = new(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            source.BeginInit();
            source.StreamSource = input;
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.EndInit();
        }
        source.Freeze();
        int targetWidth = width > 0 ? width : Math.Max(1, source.PixelWidth);
        int targetHeight = height > 0 ? height : Math.Max(1, source.PixelHeight);

        double scale = Math.Max(targetWidth / (double)source.PixelWidth, targetHeight / (double)source.PixelHeight);
        double drawnWidth = source.PixelWidth * scale;
        double drawnHeight = source.PixelHeight * scale;
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawImage(source, new Rect(
                (targetWidth - drawnWidth) / 2,
                (targetHeight - drawnHeight) / 2,
                drawnWidth,
                drawnHeight));
        }
        var bitmap = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream output = new(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(output);
        output.Flush(flushToDisk: true);
    }
}
