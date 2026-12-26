using PrayerAutomation.UI;

/// <summary>Pure geometry, pixel decode, and result rules for the full-screen eyedropper.</summary>
internal static class EyedropperLogicSmoke
{
    /// <summary>Runs multi-monitor mapping, DPI scaling, snapshot crop, hex decode, and result tests.</summary>
    internal static void Run()
    {
        DesktopWidgetMonitor primary = Monitor("\\\\.\\DISPLAY1", true, 0, 0, 2560, 1440, 1.25);
        DesktopWidgetMonitor secondary = Monitor("\\\\.\\DISPLAY2", false, -1920, -200, -640, 880, 1.0);
        DesktopWidgetMonitor partial = Monitor("partial", false, 2500, 1300, 2800, 1600, 2.0);
        DesktopWidgetMonitor outside = Monitor("outside", false, 3000, 0, 4000, 1000, 1.0);

        // Monitor-local DIP to physical pixel mapping uses each monitor origin and 1.25-2x scales.
        Assert(EyedropperLogic.MapMonitorPoint(10, 20, primary) == new EyedropperPixel(12, 25),
            "A 125% primary monitor maps DIP 10,20 to physical pixel 12,25.");
        Assert(EyedropperLogic.MapMonitorPoint(10, 20, primary, 2.0) == new EyedropperPixel(20, 40),
            "An explicit 2x DPI scale must override the monitor record scale.");
        Assert(EyedropperLogic.MapMonitorPoint(-40, -1, primary) == new EyedropperPixel(0, 0),
            "Negative local DIP coordinates must clamp to the monitor top-left.");
        Assert(EyedropperLogic.MapMonitorPoint(99999, 99999, primary) == new EyedropperPixel(2559, 1439),
            "Oversized DIP coordinates must clamp to the last physical pixel inside the monitor.");
        Assert(EyedropperLogic.MapMonitorPoint(double.NaN, double.PositiveInfinity, primary, 1.25) ==
               new EyedropperPixel(0, 0), "Non-finite DIP coordinates must map to the monitor origin.");
        Assert(EyedropperLogic.MapMonitorPoint(10, 20, primary, 0) == new EyedropperPixel(10, 20) &&
               EyedropperLogic.MapMonitorPoint(10, 20, primary, double.NaN) == new EyedropperPixel(10, 20),
            "Invalid DPI scales must fall back to 1 physical pixel per DIP.");

        // Negative monitor origins keep secondary-monitor selections in physical screen space.
        Assert(EyedropperLogic.MapMonitorPoint(0, 0, secondary) == new EyedropperPixel(-1920, -200),
            "A monitor with negative desktop origin must map local 0,0 to its physical top-left.");
        Assert(EyedropperLogic.MapMonitorPoint(640, 540, secondary) == new EyedropperPixel(-1280, 340),
            "A 640x540 DIP click on a 100% secondary monitor must land at -1280,340.");
        Assert(EyedropperLogic.MapMonitorPoint(9999, 9999, secondary) == new EyedropperPixel(-641, 879),
            "Secondary-monitor clamping must stop at the last physical pixel.");

        Assert(EyedropperLogic.ScaleToPixel(-5, 1.5) == 0 &&
               EyedropperLogic.ScaleToPixel(double.NaN, 1.5) == 0 &&
               EyedropperLogic.ScaleToPixel(double.NegativeInfinity, 1.5) == 0,
            "Negative and non-finite DIP offsets must floor to zero.");
        Assert(EyedropperLogic.ScaleToPixel(10, 1.25) == 12 &&
               EyedropperLogic.ScaleToPixel(10, double.NaN) == 10 &&
               EyedropperLogic.ScaleToPixel(10, double.PositiveInfinity) == 10,
            "Scaling must floor at positive DPI scales and fall back to identity for invalid scales.");
        Assert(EyedropperLogic.ScaleToPixel(1e300, 2) == int.MaxValue,
            "Huge DIP coordinates must saturate instead of overflowing.");

        EyedropperRect snapshot = EyedropperRect.FromEdges(-1920, -200, 2560, 1440);
        Assert(snapshot is { Left: -1920, Top: -200, Width: 4480, Height: 1640 } && !snapshot.IsEmpty &&
               snapshot.Contains(-1920, -200) && snapshot.Contains(2559, 1439) &&
               !snapshot.Contains(2560, 1439) && !snapshot.Contains(-1921, -200),
            "Snapshot bounds must be a half-open physical rectangle covering negative monitor origins.");
        Assert(EyedropperLogic.TryMapToSnapshot(new EyedropperPixel(-1920, -200), snapshot,
                   out EyedropperPixel mappedTopLeft) && mappedTopLeft == new EyedropperPixel(0, 0),
            "The snapshot top-left physical pixel must map to buffer pixel 0,0.");
        Assert(EyedropperLogic.TryMapToSnapshot(new EyedropperPixel(2559, 1439), snapshot,
                   out EyedropperPixel mappedBottomRight) && mappedBottomRight == new EyedropperPixel(4479, 1639),
            "The last physical snapshot pixel must map to width-1,height-1.");
        Assert(!EyedropperLogic.TryMapToSnapshot(new EyedropperPixel(2560, 1439), snapshot, out _) &&
               !EyedropperLogic.TryMapToSnapshot(new EyedropperPixel(-1921, -200), snapshot, out _),
            "Pixels outside the snapshot rectangle must be rejected.");

        Assert(EyedropperLogic.CropRegionForMonitor(secondary, snapshot) == new EyedropperRect(0, 0, 1280, 1080),
            "A negative-origin secondary monitor must crop from snapshot origin.");
        Assert(EyedropperLogic.CropRegionForMonitor(primary, snapshot) == new EyedropperRect(1920, 200, 2560, 1440),
            "The primary monitor must crop at its physical offset inside the virtual snapshot.");
        Assert(EyedropperLogic.CropRegionForMonitor(partial, snapshot) == new EyedropperRect(4420, 1500, 60, 140),
            "A partially covered monitor must crop only its overlapping snapshot region.");
        Assert(EyedropperLogic.CropRegionForMonitor(outside, snapshot) is null,
            "A monitor outside the snapshot rectangle must not produce a crop.");

        Assert(EyedropperLogic.ToHex(0x33, 0x22, 0x11) == "#112233" &&
               EyedropperLogic.ToHex(0x0F, 0xA5, 0xFF) == "#FFA50F" &&
               EyedropperLogic.ToHex(0, 0, 0) == "#000000",
            "BGR bytes must format as uppercase #RRGGBB with leading zeros.");

        byte[] pixels =
        [
            0x33, 0x22, 0x11, 0x00, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0x00, 0x0A, 0x0B, 0x0C, 0x00, 0x01, 0x02, 0x03, 0x00
        ];
        Assert(EyedropperLogic.TryReadHex(pixels, 3, 2, 0, 0, out string first) && first == "#112233",
            "The top-left BGR32 pixel must decode to #112233.");
        Assert(EyedropperLogic.TryReadHex(pixels, 3, 2, 1, 0, out string blue) && blue == "#0000FF" &&
               EyedropperLogic.TryReadHex(pixels, 3, 2, 0, 1, out string red) && red == "#FF0000" &&
               EyedropperLogic.TryReadHex(pixels, 3, 2, 2, 1, out string last) && last == "#030201",
            "Top-down rows must decode blue, red, and final pixels in the correct channel order.");
        Assert(!EyedropperLogic.TryReadHex(pixels, 3, 2, -1, 0, out string invalidX) &&
               invalidX == EyedropperLogic.FallbackHex &&
               !EyedropperLogic.TryReadHex(pixels, 3, 2, 3, 0, out _) &&
               !EyedropperLogic.TryReadHex(pixels, 3, 2, 0, -1, out _) &&
               !EyedropperLogic.TryReadHex(pixels, 3, 2, 0, 2, out _),
            "Out-of-range snapshot coordinates must fail with the fallback hex.");
        Assert(!EyedropperLogic.TryReadHex(pixels[..^1], 3, 2, 2, 1, out string truncated) &&
               truncated == EyedropperLogic.FallbackHex,
            "A truncated snapshot buffer must fail instead of reading past the end.");
        Assert(!EyedropperLogic.TryReadHex(pixels, 0, 2, 0, 0, out _) &&
               !EyedropperLogic.TryReadHex(pixels, 3, 0, 0, 0, out _) &&
               !EyedropperLogic.TryReadHex(null!, 3, 2, 0, 0, out _),
            "Null and zero-dimension snapshots must fail cleanly.");

        Assert(EyedropperLogic.TryPickHex(pixels, 3, 2, snapshot,
                   new EyedropperPixel(-1919, -199), out string picked) && picked == "#0C0B0A",
            "A physical pixel inside a negative-origin snapshot must read its mapped buffer pixel.");
        Assert(!EyedropperLogic.TryPickHex(pixels, 3, 2, snapshot,
                   new EyedropperPixel(-1921, -199), out string outsidePicked) &&
               outsidePicked == EyedropperLogic.FallbackHex,
            "A physical pixel outside snapshot bounds must fail with the fallback hex.");

        Assert(EyedropperLogic.TryComputeSnapshotBytes(1440, 900, out int fullHd) && fullHd == 5_184_000 &&
               EyedropperLogic.TryComputeSnapshotBytes(1, 1, out int single) && single == 4,
            "Snapshot byte counts must be 32bpp with no overflow.");
        Assert(!EyedropperLogic.TryComputeSnapshotBytes(0, 900, out _) &&
               !EyedropperLogic.TryComputeSnapshotBytes(1440, -1, out _) &&
               !EyedropperLogic.TryComputeSnapshotBytes(65536, 65536, out _) &&
               !EyedropperLogic.TryComputeSnapshotBytes(int.MaxValue, int.MaxValue, out _),
            "Invalid or oversized snapshot dimensions must be rejected.");

        DesktopWidgetMonitor? fallback = EyedropperLogic.SingleMonitorFallback(-1280, -100, 2560, 1440, 1.25);
        Assert(fallback is { DeviceName: "virtual-screen", IsPrimary: true, MonitorLeft: -1280, MonitorTop: -100,
                   MonitorRight: 1280, MonitorBottom: 1340, ScaleFactor: 1.25 } &&
               EyedropperLogic.SingleMonitorFallback(0, 0, 0, 1440) is null &&
               EyedropperLogic.SingleMonitorFallback(0, 0, 1920, 1080, double.NaN)!.Value.ScaleFactor == 1d,
            "Single-monitor fallback must preserve virtual bounds and normalize invalid scale to 1.");

        Assert(EyedropperResult.Picked("abc") == new EyedropperResult(EyedropperOutcome.Picked, "#AABBCC") &&
               EyedropperResult.Picked(" #12ab34 ") == new EyedropperResult(EyedropperOutcome.Picked, "#12AB34"),
            "Picked results must normalize short and lowercase hex colors.");
        Assert(EyedropperResult.Picked("not-a-color") == EyedropperResult.Cancelled &&
               EyedropperResult.Picked(null) == EyedropperResult.Cancelled &&
               EyedropperResult.Picked("") == EyedropperResult.Cancelled &&
               EyedropperResult.Picked("12") == EyedropperResult.Cancelled,
            "Invalid picked text must become a cancelled result, never a picked color.");
        Assert(EyedropperResult.Picked("#12AB34").IsPicked &&
               !EyedropperResult.Cancelled.IsPicked && !EyedropperResult.CaptureFailed.IsPicked &&
               !new EyedropperResult(EyedropperOutcome.Picked, "bad").IsPicked &&
               EyedropperResult.Cancelled.Outcome == EyedropperOutcome.Cancelled &&
               EyedropperResult.CaptureFailed.Outcome == EyedropperOutcome.CaptureFailed &&
               EyedropperResult.Picked("#12AB34").HexColor == "#12AB34",
            "Result outcomes and IsPicked must distinguish picked, cancelled, and capture failure.");
        Console.WriteLine("EYEDROPPER_LOGIC PASS: DPI scaling, negative multi-monitor mapping, snapshot crops, hex pixels, bounds, and result rules.");
    }

    /// <summary>Builds a monitor record for a synthetic layout.</summary>
    /// <param name="name">Device name.</param>
    /// <param name="isPrimary">Whether the monitor is primary.</param>
    /// <param name="left">Left physical edge.</param>
    /// <param name="top">Top physical edge.</param>
    /// <param name="right">Right physical edge.</param>
    /// <param name="bottom">Bottom physical edge.</param>
    /// <param name="scale">DPI scale factor.</param>
    /// <returns>Synthetic monitor record.</returns>
    private static DesktopWidgetMonitor Monitor(string name, bool isPrimary, int left, int top, int right, int bottom,
        double scale) => new(name, isPrimary, left, top, right, bottom, left, top, right, bottom - 40, scale);

    /// <summary>Throws when a condition does not hold.</summary>
    /// <param name="condition">Condition that must be true.</param>
    /// <param name="message">Failure message.</param>
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
