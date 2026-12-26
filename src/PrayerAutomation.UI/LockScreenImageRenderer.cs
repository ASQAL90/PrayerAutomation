// Renders the dynamic lock-screen prayer image: the bundled "sedang_sholat" artwork with
// the localized prayer-time title and notice, prayer name and time, and the app logo,
// saved as a managed temporary file.
using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using Application = System.Windows.Application;

namespace PrayerAutomation.UI;

/// <summary>Builds the temporary lock-screen image shown during prayer times.</summary>
internal static class LockScreenImageRenderer
{
    // The approved 1920x1080 artwork leaves a clean central sky for the title/notice
    // and an empty dome interior (axis x=960, y 624..898) for the prayer name/time.
    // Positions and sizes are fractions of the artwork height so the settings preview
    // keeps the same composition as the lock-screen output.
    private const double TitleBaselineFraction = 430.0 / 1080.0;
    private const double TitleFontFraction = 78.0 / 1080.0;
    private const double TitleMaxWidthFraction = 0.48;
    private const double SubtitleBaselineFraction = 512.0 / 1080.0;
    private const double SubtitleFontFraction = 29.0 / 1080.0;
    private const double SubtitleMaxWidthFraction = 0.50;
    private const double DividerCenterFraction = 464.0 / 1080.0;
    private const double DividerOuterOffsetFraction = 92.0 / 1080.0;
    private const double DividerInnerOffsetFraction = 20.0 / 1080.0;
    private const double DividerDiamondHalfFraction = 7.0 / 1080.0;
    private const double DividerStrokeFraction = 1.6 / 1080.0;
    // Windows fills the lock screen by cropping the 16:9 artwork to the monitor's
    // aspect ratio (and Win11 adds a slight zoom/pan). A logo at 2.7%/1.6% sat
    // inside that crop and arrived clipped on non-16:9 displays. ~12%/15% adds
    // extra margin beyond the 10%/13% trial while staying in the upper left and
    // clear of the top-centre system clock and the dome text.
    private const double LogoFractionOfWidth = 0.12;
    private const double LogoTopFraction = 0.15;
    private const double LogoFractionOfHeight = 92.0 / 1080.0;
    private const double BrandBaselineFraction = 272.0 / 1080.0;
    private const double BrandFontFraction = 18.0 / 1080.0;
    private const double PrayerNameBaselineFraction = 766.0 / 1080.0;
    private const double PrayerNameFontFraction = 24.0 / 1080.0;
    private const double PrayerTimeBaselineFraction = 818.0 / 1080.0;
    private const double PrayerTimeFontFraction = 37.0 / 1080.0;

    /// <summary>Renders the prayer image for the given trigger and returns its path.</summary>
    /// <param name="triggerKey">Prayer key (e.g. Fajr, Dhuhr).</param>
    /// <param name="scheduledTime">Prayer time shown on the image, not the render time.</param>
    /// <returns>Path to the rendered PNG inside the managed directory.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a required asset is missing.</exception>
    internal static string RenderPrayerImage(string triggerKey, TimeSpan scheduledTime)
    {
        BitmapSource target = RenderBitmap(triggerKey, scheduledTime, 0);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(target));
        string directory = LockScreenStatePaths.DefaultDirectory;
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory,
            LockScreenStatePaths.TemporaryImagePrefix + Guid.NewGuid().ToString("N") + ".png");
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
        return path;
    }

    /// <summary>Renders the same layout at preview resolution for the settings window.</summary>
    /// <param name="triggerKey">Prayer key (e.g. Fajr, Dhuhr).</param>
    /// <param name="scheduledTime">Prayer time shown on the image.</param>
    /// <returns>The rendered bitmap, frozen for cross-thread use.</returns>
    internal static BitmapSource RenderPreview(string triggerKey, TimeSpan scheduledTime) =>
        RenderBitmap(triggerKey, scheduledTime, 1280);

    /// <summary>Renders the overlay at native or preview width.</summary>
    /// <param name="triggerKey">Prayer key to label.</param>
    /// <param name="scheduledTime">Scheduled prayer time to display.</param>
    /// <param name="previewWidth">Target width, or 0 for the artwork's native width.</param>
    /// <returns>The rendered bitmap.</returns>
    private static BitmapSource RenderBitmap(string triggerKey, TimeSpan scheduledTime, int previewWidth)
    {
        BitmapImage background;
        using (Stream artwork = LockScreenBundledAssets.OpenPrayerArtwork())
            background = LoadBitmap(artwork);

        int width = previewWidth > 0 ? previewWidth : Math.Max(1, background.PixelWidth);
        int height = Math.Max(1, (int)Math.Round(width * (double)background.PixelHeight / Math.Max(1, background.PixelWidth)));
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(background, new Rect(0, 0, width, height));
            double pixelsPerDip = ResolvePixelsPerDip();
            var typefaceBlack = new Typeface(new FontFamily("Segoe UI Black"),
                FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var typefaceBold = new Typeface(new FontFamily("Segoe UI"),
                FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var typefaceRegular = new Typeface(new FontFamily("Segoe UI"),
                FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var culture = LocalizationService.CurrentCulture;
            double scale = height / 1080.0;
            double centerX = width / 2.0;
            var titleBrush = new SolidColorBrush(Color.FromRgb(0xF7, 0xD9, 0x8B));
            var subtitleBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0xE7, 0xF4));
            var dividerBrush = new SolidColorBrush(Color.FromArgb(204, 0xD8, 0xAE, 0x5C));

            try
            {
                using Stream logoStream = LockScreenBundledAssets.OpenLogo();
                BitmapImage logo = LoadBitmap(logoStream);
                double logoSize = height * LogoFractionOfHeight;
                double logoX = width * LogoFractionOfWidth;
                double logoY = height * LogoTopFraction;
                dc.DrawImage(logo, new Rect(logoX, logoY, logoSize, logoSize));
                var brand = new FormattedText("AYO JAMA'AH!", culture,
                    FlowDirection.LeftToRight, typefaceBold, height * BrandFontFraction,
                    new SolidColorBrush(Color.FromArgb(215, 246, 250, 254)), pixelsPerDip);
                dc.DrawText(brand, new Point(logoX + (logoSize - brand.Width) / 2,
                    height * BrandBaselineFraction - brand.Baseline));
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
            {
                // The artwork remains usable when the optional brand mark cannot be read.
            }

            // Localized title and notice are drawn at runtime so every language pack
            // can supply its own wording without re-rendering the artwork asset.
            string titleText = LocalizationService.T("Sedang sholat").ToUpper(culture);
            FormattedText title = CreateFittedText(titleText, culture, typefaceBlack,
                height * TitleFontFraction, width * TitleMaxWidthFraction, titleBrush, pixelsPerDip);
            dc.DrawText(title, new Point(centerX - title.Width / 2,
                height * TitleBaselineFraction - title.Baseline));

            double dividerY = height * DividerCenterFraction;
            var dividerPen = new Pen(dividerBrush, Math.Max(1.0, height * DividerStrokeFraction));
            dc.DrawLine(dividerPen,
                new Point(centerX - height * DividerOuterOffsetFraction, dividerY),
                new Point(centerX - height * DividerInnerOffsetFraction, dividerY));
            dc.DrawLine(dividerPen,
                new Point(centerX + height * DividerInnerOffsetFraction, dividerY),
                new Point(centerX + height * DividerOuterOffsetFraction, dividerY));
            double diamond = height * DividerDiamondHalfFraction;
            var diamondGeometry = new StreamGeometry();
            using (StreamGeometryContext context = diamondGeometry.Open())
            {
                context.BeginFigure(new Point(centerX, dividerY - diamond), isFilled: true, isClosed: true);
                context.LineTo(new Point(centerX + diamond, dividerY), isStroked: true, isSmoothJoin: false);
                context.LineTo(new Point(centerX, dividerY + diamond), isStroked: true, isSmoothJoin: false);
                context.LineTo(new Point(centerX - diamond, dividerY), isStroked: true, isSmoothJoin: false);
            }
            diamondGeometry.Freeze();
            dc.DrawGeometry(dividerBrush, null, diamondGeometry);

            string subtitleText = LocalizationService.T("Mohon tidak mengganggu");
            FormattedText subtitle = CreateFittedText(subtitleText, culture, typefaceRegular,
                height * SubtitleFontFraction, width * SubtitleMaxWidthFraction, subtitleBrush, pixelsPerDip);
            dc.DrawText(subtitle, new Point(centerX - subtitle.Width / 2,
                height * SubtitleBaselineFraction - subtitle.Baseline));

            string prayerName = PrayerScheduleService.LabelFor(triggerKey)?.ToUpper(culture)
                ?? triggerKey.ToUpper(culture);
            string prayerTime = scheduledTime.ToString(@"hh\.mm", CultureInfo.InvariantCulture);
            var name = new FormattedText(prayerName, culture,
                FlowDirection.LeftToRight, typefaceBold, height * PrayerNameFontFraction,
                new SolidColorBrush(Color.FromArgb(235, 226, 175, 74)), pixelsPerDip);
            var time = new FormattedText(prayerTime, culture,
                FlowDirection.LeftToRight, typefaceBlack, height * PrayerTimeFontFraction,
                new SolidColorBrush(Color.FromRgb(246, 250, 254)), pixelsPerDip);
            dc.DrawText(name, new Point(centerX - name.Width / 2,
                height * PrayerNameBaselineFraction - name.Baseline));
            dc.DrawText(time, new Point(centerX - time.Width / 2,
                height * PrayerTimeBaselineFraction - time.Baseline));
        }

        RenderTargetBitmap target = new(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>Creates text at the requested size, shrinking it once when it exceeds the allowed width.</summary>
    /// <param name="text">Text to draw.</param>
    /// <param name="culture">Culture used for shaping and case rules.</param>
    /// <param name="typeface">Typeface to use.</param>
    /// <param name="fontSize">Desired font size in pixels.</param>
    /// <param name="maxWidth">Maximum allowed width in pixels; zero or negative disables shrinking.</param>
    /// <param name="brush">Foreground brush.</param>
    /// <param name="pixelsPerDip">Pixels per device-independent pixel for glyph hinting.</param>
    /// <returns>The formatted text, fitted to the maximum width when possible.</returns>
    private static FormattedText CreateFittedText(string text, CultureInfo culture, Typeface typeface,
        double fontSize, double maxWidth, Brush brush, double pixelsPerDip)
    {
        var formatted = new FormattedText(text, culture, FlowDirection.LeftToRight, typeface,
            fontSize, brush, pixelsPerDip);
        if (maxWidth > 0 && formatted.Width > maxWidth && formatted.Width > 0)
            formatted = new FormattedText(text, culture, FlowDirection.LeftToRight, typeface,
                Math.Max(1.0, fontSize * maxWidth / formatted.Width), brush, pixelsPerDip);
        return formatted;
    }

    /// <summary>Resolves the monitor DPI used for glyph hinting, falling back to 96 DPI.</summary>
    /// <returns>Pixels per device-independent pixel.</returns>
    private static double ResolvePixelsPerDip()
    {
        try
        {
            Window? window = Application.Current?.MainWindow;
            if (window is not null)
                return VisualTreeHelper.GetDpi(window).PixelsPerDip;
        }
        catch (Exception)
        {
            // Rendering must not fail because the window is closing or unavailable.
        }
        return 1.0;
    }

    /// <summary>Decodes a PNG stream into a usable bitmap image.</summary>
    /// <param name="stream">Seekable stream owned by the caller.</param>
    /// <returns>The decoded bitmap.</returns>
    private static BitmapImage LoadBitmap(Stream stream)
    {
        BitmapImage image = new();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
