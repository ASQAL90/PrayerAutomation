using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Image = System.Windows.Controls.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace PrayerAutomation.UI;

/// <summary>Frozen in-memory desktop snapshot: pixels for exact color reads and one immutable bitmap for the picker.</summary>
internal sealed class DesktopScreenSnapshot
{
    /// <summary>Creates a snapshot over the physical screen bounds covered by the captured bitmap.</summary>
    /// <param name="pixels">Top-down 32bpp BGR32 bytes.</param>
    /// <param name="width">Snapshot width in pixels.</param>
    /// <param name="height">Snapshot height in pixels.</param>
    /// <param name="bounds">Physical screen bounds covered by the snapshot.</param>
    /// <param name="image">Frozen bitmap backed by the same pixels.</param>
    internal DesktopScreenSnapshot(byte[] pixels, int width, int height, EyedropperRect bounds, BitmapSource image)
    {
        Pixels = pixels;
        Width = width;
        Height = height;
        Bounds = bounds;
        Image = image;
    }

    /// <summary>Gets the top-down BGR32 snapshot bytes.</summary>
    internal byte[] Pixels { get; }
    /// <summary>Gets the snapshot width in physical pixels.</summary>
    internal int Width { get; }
    /// <summary>Gets the snapshot height in physical pixels.</summary>
    internal int Height { get; }
    /// <summary>Gets the physical screen rectangle covered by the snapshot.</summary>
    internal EyedropperRect Bounds { get; }
    /// <summary>Gets the frozen snapshot bitmap at physical pixel size.</summary>
    internal BitmapSource Image { get; }

    /// <summary>Reads the snapshot color at a physical screen pixel.</summary>
    /// <param name="screenPixel">Physical screen pixel.</param>
    /// <param name="hex">Uppercase <c>#RRGGBB</c> color.</param>
    /// <returns>True when the pixel lies inside the snapshot.</returns>
    internal bool TryGetHex(EyedropperPixel screenPixel, out string hex) =>
        EyedropperLogic.TryPickHex(Pixels, Width, Height, Bounds, screenPixel, out hex);

    /// <summary>Creates a frozen snapshot crop for one monitor.</summary>
    /// <param name="monitor">Monitor whose physical rectangle is cropped.</param>
    /// <returns>Frozen cropped bitmap, or null when the monitor does not overlap the snapshot.</returns>
    internal BitmapSource? CreateMonitorCrop(DesktopWidgetMonitor monitor)
    {
        if (EyedropperLogic.CropRegionForMonitor(monitor, Bounds) is not { } region || region.IsEmpty) return null;
        if (region.Left < 0 || region.Top < 0 || region.Right > Width || region.Bottom > Height) return null;
        var cropped = new CroppedBitmap(Image, new Int32Rect(region.Left, region.Top, region.Width, region.Height));
        cropped.Freeze();
        return cropped;
    }
}

/// <summary>
/// Captures the full virtual desktop once into memory and runs a borderless per-monitor picker.
/// No pixels are written to disk and the capture never includes the temporarily hidden settings window.
/// </summary>
internal static class DesktopEyedropper
{
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const int SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const int DibRgbColors = 0;

    /// <summary>Returns connected monitors or one fallback covering the virtual screen when enumeration is empty.</summary>
    /// <returns>Monitors ordered primary first.</returns>
    internal static IReadOnlyList<DesktopWidgetMonitor> EnumerateMonitors()
    {
        IReadOnlyList<DesktopWidgetMonitor> monitors = DesktopWidgetMonitors.Enumerate();
        if (monitors.Count > 0) return monitors;
        DesktopWidgetMonitor? fallback = EyedropperLogic.SingleMonitorFallback(
            GetSystemMetrics(SmXVirtualScreen), GetSystemMetrics(SmYVirtualScreen),
            GetSystemMetrics(SmCxVirtualScreen), GetSystemMetrics(SmCyVirtualScreen), ReadSystemScale());
        return fallback is { } monitor ? [monitor] : Array.Empty<DesktopWidgetMonitor>();
    }

    /// <summary>Flushes queued DWM composition so a just-hidden window is absent from the next capture.</summary>
    internal static void FlushCompositor()
    {
        try
        {
            DwmFlush();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    /// <summary>Captures the whole virtual desktop once into an immutable in-memory snapshot.</summary>
    /// <returns>Frozen snapshot, or null when GDI capture is unavailable or fails.</returns>
    internal static DesktopScreenSnapshot? Capture()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            return CaptureCore();
        }
        catch (Exception ex) when (ex is Win32Exception or ExternalException or DllNotFoundException or
            EntryPointNotFoundException or ArgumentException or OutOfMemoryException or OverflowException or
            NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Runs capture and the multi-monitor picker; never throws to the caller.</summary>
    /// <returns>Picked color, cancellation, or a capture failure result.</returns>
    internal static EyedropperResult PickColor()
    {
        try
        {
            IReadOnlyList<DesktopWidgetMonitor> monitors = EnumerateMonitors();
            if (monitors.Count == 0) return EyedropperResult.CaptureFailed;
            DesktopScreenSnapshot? snapshot = Capture();
            if (snapshot is null) return EyedropperResult.CaptureFailed;
            var picker = new DesktopEyedropperPicker(monitors, snapshot);
            return picker.Pick();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLogger.Write("eyedropper.pick", ex);
            return EyedropperResult.CaptureFailed;
        }
    }

    private static DesktopScreenSnapshot? CaptureCore()
    {
        int left = GetSystemMetrics(SmXVirtualScreen);
        int top = GetSystemMetrics(SmYVirtualScreen);
        int width = GetSystemMetrics(SmCxVirtualScreen);
        int height = GetSystemMetrics(SmCyVirtualScreen);
        if (!EyedropperLogic.TryComputeSnapshotBytes(width, height, out int byteCount)) return null;
        IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            memory = CreateCompatibleDC(screen);
            if (memory == IntPtr.Zero) return null;
            bitmap = CreateCompatibleBitmap(screen, width, height);
            if (bitmap == IntPtr.Zero) return null;
            previous = SelectObject(memory, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;
            bool copied = BitBlt(memory, 0, 0, width, height, screen, left, top, (uint)(SrcCopy | CaptureBlt));
            if (!copied) copied = BitBlt(memory, 0, 0, width, height, screen, left, top, SrcCopy);
            if (!copied) return null;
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
            byte[] bits = new byte[byteCount];
            if (GetDIBits(memory, bitmap, 0, (uint)height, bits, ref info, DibRgbColors) != height) return null;
            BitmapSource image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, bits, width * 4);
            image.Freeze();
            return new DesktopScreenSnapshot(bits, width, height, new EyedropperRect(left, top, width, height), image);
        }
        finally
        {
            if (previous != IntPtr.Zero && previous != new IntPtr(-1) && memory != IntPtr.Zero)
                SelectObject(memory, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static double ReadSystemScale()
    {
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi > 0 ? dpi / 96d : 1d;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 1d;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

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

/// <summary>Owns one borderless picker window per monitor and a single dispatcher frame until a result arrives.</summary>
internal sealed class DesktopEyedropperPicker
{
    private readonly IReadOnlyList<DesktopWidgetMonitor> _monitors;
    private readonly DesktopScreenSnapshot _snapshot;
    private readonly List<EyedropperPickerWindow> _windows = [];
    private DispatcherFrame? _frame;
    private EyedropperResult _result = EyedropperResult.Cancelled;
    private bool _finished;

    internal DesktopEyedropperPicker(IReadOnlyList<DesktopWidgetMonitor> monitors, DesktopScreenSnapshot snapshot)
    {
        _monitors = monitors;
        _snapshot = snapshot;
    }

    internal bool IsFinished => _finished;
    internal DesktopScreenSnapshot Snapshot => _snapshot;

    /// <summary>Shows the per-monitor picker surfaces and blocks in a nested dispatcher frame until picked or cancelled.</summary>
    internal EyedropperResult Pick()
    {
        foreach (DesktopWidgetMonitor monitor in _monitors)
        {
            BitmapSource? crop = _snapshot.CreateMonitorCrop(monitor);
            if (crop is null) continue;
            _windows.Add(new EyedropperPickerWindow(this, monitor, crop));
        }
        if (_windows.Count == 0) return EyedropperResult.CaptureFailed;
        try
        {
            foreach (EyedropperPickerWindow window in _windows) window.Show();
            foreach (EyedropperPickerWindow window in _windows) window.PlaceOverMonitor();
            _frame = new DispatcherFrame();
            EyedropperPickerWindow focusWindow = _windows.FirstOrDefault(window => window.Monitor.IsPrimary) ?? _windows[0];
            focusWindow.ActivateWindow();
            Dispatcher.PushFrame(_frame);
            return _finished ? _result : EyedropperResult.Cancelled;
        }
        finally
        {
            _frame = null;
            foreach (EyedropperPickerWindow window in _windows) window.CloseWindow();
        }
    }

    internal void Finish(EyedropperResult result)
    {
        if (_finished) return;
        _finished = true;
        _result = result;
        if (_frame is not null) _frame.Continue = false;
    }
}

/// <summary>One borderless full-monitor picker surface with frozen snapshot, crosshair, 21x21 magnifier, and hex readout.</summary>
internal sealed class EyedropperPickerWindow : Window
{
    private const int MagnifierSourceSize = 21;
    private const double LensOffset = 22d;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly Brush PanelBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xEE, 0x0B, 0x12, 0x20)));
    private static readonly Brush LensBorderBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush HintBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xDD, 0x0B, 0x12, 0x20)));

    private readonly DesktopEyedropperPicker _picker;
    private readonly Grid _root;
    private readonly Rectangle _horizontalLine;
    private readonly Rectangle _verticalLine;
    private readonly Ellipse _ring;
    private readonly Border _lens;
    private readonly Rectangle _magnifier;
    private readonly TextBlock _hexText;
    private readonly ImageBrush _magnifierBrush;
    private bool _closing;

    internal EyedropperPickerWindow(DesktopEyedropperPicker picker, DesktopWidgetMonitor monitor, BitmapSource crop)
    {
        _picker = picker;
        Monitor = monitor;
        Title = "Ayo Jama'ah - " + LocalizationService.T("Ambil warna dari layar");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = false;
        Background = Brushes.Black;
        double scale = double.IsFinite(monitor.ScaleFactor) && monitor.ScaleFactor > 0d ? monitor.ScaleFactor : 1d;
        Left = monitor.MonitorLeft / scale;
        Top = monitor.MonitorTop / scale;
        Width = Math.Max(1, (monitor.MonitorRight - monitor.MonitorLeft) / scale);
        Height = Math.Max(1, (monitor.MonitorBottom - monitor.MonitorTop) / scale);
        Cursor = Cursors.Cross;

        _root = new Grid { Background = Brushes.Black, ClipToBounds = true };
        var frozenImage = new Image
        {
            Source = crop,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(frozenImage, BitmapScalingMode.NearestNeighbor);
        _root.Children.Add(frozenImage);

        var overlay = new Canvas { IsHitTestVisible = false };
        _horizontalLine = new Rectangle
        {
            Height = 1,
            Fill = Brushes.White,
            Opacity = 0.85,
            Visibility = Visibility.Collapsed
        };
        _verticalLine = new Rectangle
        {
            Width = 1,
            Fill = Brushes.White,
            Opacity = 0.85,
            Visibility = Visibility.Collapsed
        };
        _ring = new Ellipse
        {
            Width = 11,
            Height = 11,
            Stroke = Brushes.White,
            StrokeThickness = 1,
            Visibility = Visibility.Collapsed
        };
        overlay.Children.Add(_horizontalLine);
        overlay.Children.Add(_verticalLine);
        overlay.Children.Add(_ring);

        _magnifierBrush = new ImageBrush(picker.Snapshot.Image)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, MagnifierSourceSize, MagnifierSourceSize)
        };
        _magnifier = new Rectangle
        {
            Width = 106,
            Height = 106,
            Fill = _magnifierBrush,
            RadiusX = 3,
            RadiusY = 3
        };
        RenderOptions.SetBitmapScalingMode(_magnifier, BitmapScalingMode.NearestNeighbor);
        _hexText = new TextBlock
        {
            Text = EyedropperLogic.FallbackHex,
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var lensStack = new StackPanel();
        lensStack.Children.Add(_magnifier);
        lensStack.Children.Add(_hexText);
        _lens = new Border
        {
            Background = PanelBrush,
            BorderBrush = LensBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6),
            Visibility = Visibility.Collapsed,
            Child = lensStack
        };
        overlay.Children.Add(_lens);
        _root.Children.Add(overlay);

        var hint = new Border
        {
            Background = HintBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 28),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = LocalizationService.T("Klik untuk memilih warna. Esc atau klik kanan untuk membatalkan."),
                Foreground = Brushes.White,
                FontSize = 12
            }
        };
        _root.Children.Add(hint);
        Content = _root;

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
        _root.MouseMove += OnMouseMove;
        _root.MouseEnter += (_, _) => ActivateWindow();
        _root.MouseLeftButtonDown += OnMouseLeftButtonDown;
        _root.MouseRightButtonDown += OnMouseRightButtonDown;
    }

    internal DesktopWidgetMonitor Monitor { get; }

    /// <summary>Moves the borderless window exactly over its monitor's physical pixel rectangle.</summary>
    internal void PlaceOverMonitor()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        int width = Math.Max(1, Monitor.MonitorRight - Monitor.MonitorLeft);
        int height = Math.Max(1, Monitor.MonitorBottom - Monitor.MonitorTop);
        SetWindowPos(handle, HwndTopmost, Monitor.MonitorLeft, Monitor.MonitorTop, width, height,
            SwpNoActivate | SwpShowWindow);
    }

    /// <summary>Activates and focuses this picker surface so Escape is routed to it.</summary>
    internal void ActivateWindow()
    {
        if (_closing || !IsVisible) return;
        Activate();
        Focus();
    }

    /// <summary>Closes the picker surface after the session has ended and ignores the resulting Closing event.</summary>
    internal void CloseWindow()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private static Brush Frozen(Brush brush)
    {
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        _picker.Finish(EyedropperResult.Cancelled);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closing) return;
        e.Cancel = true;
        _picker.Finish(EyedropperResult.Cancelled);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_picker.IsFinished) return;
        UpdateAt(e.GetPosition(_root));
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_picker.IsFinished) return;
        e.Handled = true;
        UpdateAt(e.GetPosition(_root));
        _picker.Finish(EyedropperResult.Picked(_hexText.Text));
    }

    private void OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_picker.IsFinished) return;
        e.Handled = true;
        _picker.Finish(EyedropperResult.Cancelled);
    }

    private void UpdateAt(Point localDip)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(_root);
        EyedropperPixel screenPixel = EyedropperLogic.MapMonitorPoint(localDip.X, localDip.Y, Monitor, dpi.DpiScaleX);
        string hex = _picker.Snapshot.TryGetHex(screenPixel, out string sampled)
            ? sampled
            : EyedropperLogic.FallbackHex;
        _hexText.Text = hex;

        _horizontalLine.Width = Math.Max(1, _root.ActualWidth);
        _horizontalLine.Height = 1;
        _verticalLine.Height = Math.Max(1, _root.ActualHeight);
        _verticalLine.Width = 1;
        double lineX = Math.Clamp(localDip.X, 0, Math.Max(0, _root.ActualWidth - 1));
        double lineY = Math.Clamp(localDip.Y, 0, Math.Max(0, _root.ActualHeight - 1));
        Canvas.SetLeft(_horizontalLine, 0);
        Canvas.SetTop(_horizontalLine, lineY);
        Canvas.SetLeft(_verticalLine, lineX);
        Canvas.SetTop(_verticalLine, 0);
        Canvas.SetLeft(_ring, lineX - 5);
        Canvas.SetTop(_ring, lineY - 5);
        _horizontalLine.Visibility = Visibility.Visible;
        _verticalLine.Visibility = Visibility.Visible;
        _ring.Visibility = Visibility.Visible;

        EyedropperRect bounds = _picker.Snapshot.Bounds;
        int snapshotX = screenPixel.X - bounds.Left;
        int snapshotY = screenPixel.Y - bounds.Top;
        int width = _picker.Snapshot.Width;
        int height = _picker.Snapshot.Height;
        double viewX = Math.Clamp(snapshotX - MagnifierSourceSize / 2, 0,
            Math.Max(0, width - MagnifierSourceSize));
        double viewY = Math.Clamp(snapshotY - MagnifierSourceSize / 2, 0,
            Math.Max(0, height - MagnifierSourceSize));
        _magnifierBrush.Viewbox = new Rect(viewX, viewY,
            Math.Min(MagnifierSourceSize, width), Math.Min(MagnifierSourceSize, height));

        double lensWidth = 120d;
        double lensHeight = _lens.ActualHeight > 0 ? _lens.ActualHeight : 148d;
        double left = lineX + LensOffset + lensWidth <= _root.ActualWidth
            ? lineX + LensOffset
            : lineX - LensOffset - lensWidth;
        double top = lineY + LensOffset + lensHeight <= _root.ActualHeight
            ? lineY + LensOffset
            : lineY - LensOffset - lensHeight;
        Canvas.SetLeft(_lens, Math.Clamp(left, 0, Math.Max(0, _root.ActualWidth - lensWidth)));
        Canvas.SetTop(_lens, Math.Clamp(top, 0, Math.Max(0, _root.ActualHeight - lensHeight)));
        _lens.Visibility = Visibility.Visible;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height,
        uint flags);
}
