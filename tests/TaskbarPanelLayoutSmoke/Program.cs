using System.Windows;
using PrayerAutomation.UI;

internal static class Program
{
    private const double MaxAcrossDip = 80;

    private static int Main()
    {
        int passed = 0, failed = 0;
        void Check(string name, bool condition, string detail = "")
        {
            if (condition) { passed++; Console.WriteLine($"PASS: {name}"); }
            else { failed++; Console.Error.WriteLine($"FAIL: {name}{(detail.Length > 0 ? $" ({detail})" : "")}"); }
        }

        // Explorer 48 px normal at 96 DPI keeps the validated 40 px cross size and 4 px inset.
        {
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(1920, 48, 1.0, [], null, false);
            bool ok = placement is { Compact: false, Vertical: false } normal &&
                normal.Bounds.Width == 144 && normal.Bounds.Height == 40 && normal.Bounds.Top == 4;
            Check("Explorer 48 px normal 40 px cross and 4 px inset", ok,
                placement is { } shown ? $"bounds={shown.Bounds}" : "null");
        }

        // Explorer 48 px compact is selected in a narrow pocket; along length stays compact,
        // while cross fills the band with the same 4 px inset.
        {
            double scale = 1.0, gap = Math.Ceiling(4 * scale);
            double length = 1920, thickness = 48;
            double block = 40, before = block + gap, rightStart = before + 104 + gap;
            Rect[] occupied = [new(0, 0, block, thickness), new(rightStart, 0, length - rightStart, thickness)];
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(length, thickness, scale, occupied, null, false);
            bool ok = placement is { Compact: true, Vertical: false } compactSlot &&
                compactSlot.Bounds.Width == 104 && compactSlot.Bounds.Height == 40 && compactSlot.Bounds.Top == 4 &&
                !occupied.Any(o => o.IntersectsWith(compactSlot.Bounds));
            Check("Explorer 48 px compact keeps 104 px along and 40 px cross", ok,
                placement is { } shown ? $"bounds={shown.Bounds}" : "null");
        }

        foreach (var edge in new[] { "bawah", "atas", "kiri", "kanan" })
        {
            bool vertical = edge is "kiri" or "kanan";
            double length = vertical ? 1080 : 1920;
            foreach (var (scale, thickness, compact) in Cases(vertical))
            {
                string tag = $"{edge} {thickness}px skala {scale:0.##} {(compact ? "ringkas" : "normal")}";
                double gap = Math.Ceiling(4 * scale);
                double baseAlong = vertical ? (compact ? 64 : 88) : (compact ? 104 : 144);
                double along = Math.Ceiling(baseAlong * scale);
                double expectedAcross = ExpectedAcross(thickness, scale, compact);
                double expectedMargin = Math.Floor((thickness - expectedAcross) / 2);
                double width = vertical ? thickness : length;
                double height = vertical ? length : thickness;
                Rect[] occupied = compact
                    ? CompactOccupancy(vertical, length, thickness, scale)
                    : [];
                var placement = TaskbarPanelLayout.FindPlacementForAlignment(
                    width, height, scale, occupied, null, edge == "atas");
                if (placement is not { } slot)
                {
                    Check(tag, false, "no placement");
                    continue;
                }
                Rect r = slot.Bounds;
                double actualAlong = vertical ? r.Height : r.Width;
                double actualAcross = vertical ? r.Width : r.Height;
                double actualMarginLeftTop = vertical ? r.Left : r.Top;
                double actualMarginRightBottom = vertical ? thickness - r.Right : thickness - r.Bottom;
                bool inside = r.Left >= 0 && r.Top >= 0 && r.Right <= width && r.Bottom <= height;
                bool noOverlap = occupied.All(o => !o.IntersectsWith(r));
                bool ok = slot.Compact == compact && slot.Vertical == vertical &&
                    actualAlong == along && actualAcross == expectedAcross &&
                    actualMarginLeftTop == expectedMargin &&
                    actualMarginRightBottom == Math.Floor((thickness - expectedAcross) / 2) &&
                    actualMarginLeftTop <= gap && actualMarginRightBottom <= gap &&
                    inside && noOverlap;
                Check(tag, ok,
                    $"compact={slot.Compact} vertical={slot.Vertical} bounds={r} along={actualAlong}/{along} " +
                    $"across={actualAcross}/{expectedAcross} margin={actualMarginLeftTop},{actualMarginRightBottom} gap={gap} " +
                    $"inside={inside} overlap={!noOverlap}");
            }
        }

        // The explicit upper bound keeps a corrupt or extreme host from producing an unbounded panel.
        foreach (bool vertical in new[] { false, true })
        foreach (bool compact in new[] { false, true })
        {
            double scale = 1.0, gap = Math.Ceiling(4 * scale);
            double length = vertical ? 1080 : 1920, thickness = 200;
            double width = vertical ? thickness : length, height = vertical ? length : thickness;
            Rect[] occupied = compact ? CompactOccupancy(vertical, length, thickness, scale) : [];
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(width, height, scale, occupied, null, false);
            double expectedAcross = Math.Ceiling(MaxAcrossDip * scale);
            bool ok = placement is { } bounded &&
                (vertical ? bounded.Bounds.Width : bounded.Bounds.Height) == expectedAcross &&
                (vertical ? bounded.Bounds.Left : bounded.Bounds.Top) == 60 && bounded.Compact == compact;
            Check($"batas atas eksplisit {(vertical ? "vertikal" : "horizontal")} {(compact ? "ringkas" : "normal")}", ok,
                placement is { } shown ? $"bounds={shown.Bounds}" : "null");
        }

        // Thin band keeps the minimum compact cross size instead of collapsing below content needs.
        {
            double scale = 1.25, gap = Math.Ceiling(4 * scale);
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(1920, 48, scale, [], null, false);
            bool ok = placement is { Compact: true, Vertical: false } thin &&
                thin.Bounds.Height == 40 && thin.Bounds.Top == 4 && 4 <= gap;
            Check("band tipis 48 px skala 1,25 memakai batas bawah 32 DIP", ok,
                placement is { } shown ? $"bounds={shown.Bounds}" : "null");
        }

        // Existing full-taskbar rule still returns no placement.
        {
            Rect[] full = [new(0, 0, 1920, 60)];
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(1920, 60, 1.25, full, null, false);
            Check("taskbar terisi penuh tetap tanpa slot", placement is null);
        }

        // Start menu left fills the row: no hidden overlay, placement stays null.
        {
            Rect[] full = [new(0, 0, 1920, 60)];
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(1920, 60, 1.25, full, null, true);
            Check("mulai kiri terisi penuh tetap tanpa slot", placement is null);
        }

        // Top band with Start centered leaves exactly 180 px at the left: compact fits with an inset.
        {
            // ReBar 180..1658 px and tray 1658..1920 px leave only the 180 px pocket at the left.
            Rect[] occupied = [new(180, 0, 1478, 60), new(1658, 0, 262, 60)];
            var placement = TaskbarPanelLayout.FindPlacementForAlignment(1920, 60, 1.25, occupied, null, true);
            bool ok = placement is { Compact: true, Vertical: false } top &&
                top.Bounds.Width == 130 && top.Bounds.Height == 50 && top.Bounds.Left == 5 && top.Bounds.Top == 5;
            Check("atas 60 px ruang 180 px memilih ringkas 130x50", ok,
                placement is { } shown ? $"bounds={shown.Bounds}" : "null");
        }

        // Compact horizontal keeps the prayer label visible; only compact vertical hides it.
        Check("label sholat tampil di ringkas horizontal",
            TaskbarPanelText.IsPrayerVisible(vertical: false, compact: true));
        Check("label sholat tampil di vertikal normal",
            TaskbarPanelText.IsPrayerVisible(vertical: true, compact: false));
        Check("label sholat disembunyikan di ringkas vertikal",
            !TaskbarPanelText.IsPrayerVisible(vertical: true, compact: true));

        Check("teks sholat horizontal memakai pemisah titik tengah",
            TaskbarPanelText.FormatPrayer(vertical: false, label: "Subuh", time: "04:20") == "Subuh · 04:20");
        Check("teks sholat vertikal normal terbagi dua baris",
            TaskbarPanelText.FormatPrayer(vertical: true, label: "Subuh", time: "04:20") == "Subuh\n04:20");
        Check("hitungan vertikal normal memuat detik dalam satu baris",
            TaskbarPanelText.FormatCountdown(vertical: true, compact: false, remaining: "08:03:42") == "08:03:42");
        Check("hitungan vertikal ringkas tetap dua baris",
            TaskbarPanelText.FormatCountdown(vertical: true, compact: true, remaining: "08:03:42") == "08:03\n42s");
        Check("hitungan horizontal memuat detik dalam satu baris",
            TaskbarPanelText.FormatCountdown(vertical: false, compact: true, remaining: "08:03:42") == "08:03:42");

        var horizontalNormal = TaskbarPanelMetrics.For(vertical: false, compact: false);
        var horizontalCompact = TaskbarPanelMetrics.For(vertical: false, compact: true);
        Check("ikon mendatar sama 24 DIP untuk ringkas dan normal",
            horizontalNormal.IconSize == 24 && horizontalCompact.IconSize == 24,
            $"normal={horizontalNormal.IconSize} ringkas={horizontalCompact.IconSize}");
        Check("font sholat mendatar sama 11 DIP untuk ringkas dan normal",
            horizontalNormal.PrayerFontSize == 11 && horizontalCompact.PrayerFontSize == 11,
            $"normal={horizontalNormal.PrayerFontSize} ringkas={horizontalCompact.PrayerFontSize}");
        Check("font hitungan mendatar sama 16 DIP untuk ringkas dan normal",
            horizontalNormal.CountdownFontSize == 16 && horizontalCompact.CountdownFontSize == 16,
            $"normal={horizontalNormal.CountdownFontSize} ringkas={horizontalCompact.CountdownFontSize}");
        Check("panel ringkas mendatar merapatkan padding dan margin ikon",
            horizontalCompact.PaddingHorizontal is >= 1 and <= 2 && horizontalCompact.PaddingVertical == 1 &&
            horizontalCompact.IconMargin == 3,
            $"padding={horizontalCompact.PaddingHorizontal},{horizontalCompact.PaddingVertical} margin={horizontalCompact.IconMargin}");

        var verticalNormal = TaskbarPanelMetrics.For(vertical: true, compact: false);
        Check("ikon vertikal normal diperbesar ke 36 DIP", verticalNormal.IconSize == 36, $"ikon={verticalNormal.IconSize}");
        Check("font sholat vertikal normal 12 DIP", verticalNormal.PrayerFontSize == 12, $"font={verticalNormal.PrayerFontSize}");
        Check("font hitungan vertikal normal 10 DIP", verticalNormal.CountdownFontSize == 10, $"font={verticalNormal.CountdownFontSize}");
        Check("padding vertikal normal menyisakan lebar untuk hitungan",
            verticalNormal.PaddingHorizontal == 1 && verticalNormal.IconMargin == 3,
            $"padding={verticalNormal.PaddingHorizontal} margin={verticalNormal.IconMargin}");
        var verticalCompact = TaskbarPanelMetrics.For(vertical: true, compact: true);
        Check("vertikal ringkas tetap 16 DIP dengan padding 2 DIP",
            verticalCompact.IconSize == 16 && verticalCompact.CountdownFontSize == 8 && verticalCompact.PaddingHorizontal == 2,
            $"ikon={verticalCompact.IconSize} font={verticalCompact.CountdownFontSize} padding={verticalCompact.PaddingHorizontal}");

        // Font fitting must keep icon, text, padding, and border inside every slot shape.
        foreach (var (vertical, compact, across, along) in FitCases())
        {
            string label = FormattableString.Invariant($"fit {(vertical ? "vertikal" : "horizontal")} {(compact ? "ringkas" : "normal")} {across:0.##}x{along:0.##} DIP");
            string prayer = TaskbarPanelText.FormatPrayer(vertical, "Dzuhur", "04:20");
            string countdown = TaskbarPanelText.FormatCountdown(vertical, compact, "08:03:42");
            bool prayerVisible = TaskbarPanelText.IsPrayerVisible(vertical, compact);
            TaskbarTextSize Measure(string text, double font, double lineFactor, double charFactor) =>
                new(text.Split('\n').Max(line => line.Length * charFactor * font),
                    text.Split('\n').Length * lineFactor * font);
            double slotWidth = vertical ? across : along;
            double slotHeight = vertical ? along : across;
            TaskbarPanelMetrics fitted = TaskbarPanelFit.Fit(vertical, compact, slotWidth, slotHeight, prayerVisible, false,
                font => Measure(prayer, font, 1.33, 0.56), font => Measure(countdown, font, 1.17, 0.55));
            TaskbarPanelMetrics baseMetrics = TaskbarPanelMetrics.For(vertical, compact);
            TaskbarTextSize prayerSize = prayerVisible ? Measure(prayer, fitted.PrayerFontSize, 1.33, 0.56) : default;
            TaskbarTextSize countdownSize = Measure(countdown, fitted.CountdownFontSize, 1.17, 0.55);
            double innerWidth = slotWidth - 2 * TaskbarPanelFit.BorderThickness - 2 * fitted.PaddingHorizontal;
            double innerHeight = slotHeight - 2 * TaskbarPanelFit.BorderThickness - 2 * fitted.PaddingVertical;
            double requiredWidth, requiredHeight;
            if (vertical)
            {
                requiredWidth = Math.Max(fitted.IconSize, Math.Max(prayerSize.Width, countdownSize.Width));
                requiredHeight = fitted.IconSize + fitted.IconMargin + prayerSize.Height + countdownSize.Height;
            }
            else
            {
                requiredWidth = fitted.IconSize + fitted.IconMargin + Math.Max(prayerSize.Width, countdownSize.Width);
                requiredHeight = Math.Max(fitted.IconSize, prayerSize.Height + countdownSize.Height);
            }
            bool ok = fitted.IconSize <= baseMetrics.IconSize && fitted.PrayerFontSize <= baseMetrics.PrayerFontSize &&
                fitted.CountdownFontSize <= baseMetrics.CountdownFontSize &&
                fitted.PaddingHorizontal >= 1 && fitted.PaddingVertical >= 1 && fitted.IconMargin >= 1 &&
                innerWidth > 0 && innerHeight > 0 &&
                requiredWidth <= innerWidth + 1e-6 && requiredHeight <= innerHeight + 1e-6;
            Check(label, ok,
                $"metrics=ikon{fitted.IconSize:0.##} sholat{fitted.PrayerFontSize:0.##} hitung{fitted.CountdownFontSize:0.##} " +
                $"pad={fitted.PaddingHorizontal:0.##},{fitted.PaddingVertical:0.##} margin{fitted.IconMargin:0.##} " +
                $"isi={requiredWidth:0.##}x{requiredHeight:0.##} dalam={innerWidth:0.##}x{innerHeight:0.##}");
        }
        {
            string prayer = TaskbarPanelText.FormatPrayer(true, "Subuh", "04:20");
            string countdown = TaskbarPanelText.FormatCountdown(true, false, "08:03:42");
            TaskbarTextSize Measure(string text, double font, double lineFactor, double charFactor) =>
                new(text.Split('\n').Max(line => line.Length * charFactor * font),
                    text.Split('\n').Length * lineFactor * font);
            TaskbarPanelMetrics fitted = TaskbarPanelFit.Fit(true, false, 48, 88, true, false,
                font => Measure(prayer, font, 1.33, 0.56), font => Measure(countdown, font, 1.17, 0.55));
            Check("vertikal normal 48x88 DIP mengecilkan font agar tidak menabrak border",
                fitted.CountdownFontSize < verticalNormal.CountdownFontSize &&
                fitted.IconSize < verticalNormal.IconSize,
                $"ikon={fitted.IconSize:0.##} hitung={fitted.CountdownFontSize:0.##}");
            string longPrayer = "Jadwal belum tersedia";
            TaskbarPanelMetrics unavailable = TaskbarPanelFit.Fit(true, false, 48, 88, true, true,
                font => Measure(longPrayer, font, 1.33, 0.56), font => Measure(countdown, font, 1.17, 0.55));
            Check("teks panjang yang dipangkas tidak memaksa font hitungan mengecil",
                unavailable.CountdownFontSize == verticalNormal.CountdownFontSize,
                $"hitung={unavailable.CountdownFontSize:0.##} vs {verticalNormal.CountdownFontSize:0.##}");
        }

        // StartAllBack/classic primary taskbar wrappers cover free space; UIA buttons stay occupied.
        {
            var native = new[]
            {
                new Rect(0, 0, 71, 60), new Rect(71, 0, 283, 60), new Rect(354, 0, 60, 60),
                new Rect(1697, 0, 223, 60), new Rect(1906, 0, 14, 60), new Rect(1876, 0, 30, 60),
                new Rect(1787, 0, 89, 60), new Rect(1757, 0, 30, 60), new Rect(1727, 0, 30, 60),
                new Rect(1697, 0, 30, 60)
            };
            var wrappers = new[]
            {
                new Rect(414, 0, 1283, 60), new Rect(416, 0, 1281, 60), new Rect(416, 0, 1281, 60)
            };
            var controls = new[]
            {
                new Rect(5, 0, 66, 60), new Rect(354, 0, 60, 60), new Rect(71, 0, 283, 60),
                new Rect(1906, 0, 14, 60), new Rect(1876, 0, 30, 60), new Rect(1757, 0, 30, 60),
                new Rect(1727, 0, 30, 60), new Rect(1697, 0, 30, 60)
            };
            Rect[] none = [];
            var resolved = TaskbarPanelLayout.ResolveOccupancy(native, none, wrappers, controls, none,
                TaskbarAutomationProbeStatus.Completed, none, true);
            var slot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 60, 1.25, resolved, null, true, wrappers);
            bool ok = resolved.SequenceEqual(native.Concat(controls)) &&
                slot is { Compact: false, Vertical: false } normal &&
                normal.Bounds.Left == 1512 && normal.Bounds.Top == 5 &&
                normal.Bounds.Width == 180 && normal.Bounds.Height == 50 &&
                resolved.All(rect => !rect.IntersectsWith(normal.Bounds));
            Check("Start kiri horizontal menempatkan widget di ujung dekat tray", ok,
                slot is { } shown ? $"bounds={shown.Bounds} count={resolved.Count}" : "slot=null");

            // StartAllBack vertical Start left: ReBar moves directly under Task view; the widget must
            // not sit at the leading edge of ReBar where the first task button lives.
            Rect[] verticalNative =
            [
                new(0, 0, 70, 71), new(0, 71, 70, 50), new(0, 121, 70, 50),
                new(0, 1041, 70, 159), new(0, 1186, 70, 14), new(0, 1156, 70, 30),
                new(0, 1131, 70, 25), new(0, 1101, 70, 30), new(15, 1071, 40, 30), new(0, 1041, 70, 30)
            ];
            Rect[] verticalWrappers = [new(0, 171, 70, 870), new(0, 173, 70, 868), new(0, 173, 70, 868)];
            Rect[] verticalControls =
            [
                new(2, 5, 66, 66), new(0, 71, 70, 50), new(0, 121, 70, 50),
                new(0, 1186, 70, 14), new(0, 1156, 70, 30), new(0, 1101, 70, 30),
                new(15, 1071, 40, 30), new(0, 1041, 70, 30)
            ];
            var verticalResolved = TaskbarPanelLayout.ResolveOccupancy(verticalNative, none, verticalWrappers,
                verticalControls, none, TaskbarAutomationProbeStatus.Completed, none, true);
            var verticalSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(70, 1200, 1.25,
                verticalResolved, null, true, verticalWrappers);
            bool verticalOk = verticalResolved.SequenceEqual(verticalNative.Concat(verticalControls)) &&
                verticalSlot is { Compact: false, Vertical: true } verticalNormalSlot &&
                verticalNormalSlot.Bounds.Equals(new Rect(5, 926, 60, 110)) &&
                verticalResolved.All(rect => !rect.IntersectsWith(verticalNormalSlot.Bounds));
            Check("Start kiri vertikal menempatkan widget di ujung dekat tray", verticalOk,
                verticalSlot is { } verticalShown ? $"bounds={verticalShown.Bounds}" : "slot=null");

            // Start centered keeps the safe top corner outside the wrapper.
            Rect[] centeredNative =
            [
                new(0, 388, 70, 66), new(0, 454, 70, 50), new(0, 504, 70, 50),
                new(0, 1011, 70, 189), new(0, 1186, 70, 14), new(0, 1156, 70, 30),
                new(0, 1131, 70, 25), new(0, 1101, 70, 30), new(15, 1071, 40, 30), new(0, 1011, 70, 30)
            ];
            Rect[] centeredWrappers = [new(0, 166, 70, 845), new(0, 168, 70, 843)];
            Rect[] centeredControls =
            [
                new(2, 388, 66, 66), new(0, 454, 70, 50), new(0, 504, 70, 50),
                new(0, 1186, 70, 14), new(0, 1156, 70, 30), new(0, 1101, 70, 30),
                new(15, 1071, 40, 30), new(0, 1011, 70, 30)
            ];
            var centeredResolved = TaskbarPanelLayout.ResolveOccupancy(centeredNative, none, centeredWrappers,
                centeredControls, none, TaskbarAutomationProbeStatus.Completed, none, true);
            var centeredSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(70, 1200, 1.25,
                centeredResolved, null, true, centeredWrappers);
            bool centeredOk = centeredSlot is { Compact: false, Vertical: true } centeredNormal &&
                centeredNormal.Bounds.Equals(new Rect(5, 5, 60, 110));
            Check("Start tengah vertikal tetap di pojok atas di luar wrapper", centeredOk,
                centeredSlot is { } centeredShown ? $"bounds={centeredShown.Bounds}" : "slot=null");

            // StartAllBack taskbar atas dengan Start center: ReBar mulai dekat tepi layar, tetapi
            // UIA mengonfirmasi semua tombol. Slot pojok leading tidak mungkin menyimpan tombol
            // tersembunyi, jadi panel harus tetap di pojok kiri (laporan pengguna 2026-12-19).
            Rect[] topNative =
            [
                new(710, 0, 60, 60), new(770, 0, 60, 60), new(830, 0, 60, 60),
                new(1667, 0, 253, 60), new(1902, 0, 18, 60), new(1872, 0, 30, 60),
                new(1787, 0, 85, 60), new(1757, 0, 30, 60), new(1727, 0, 30, 60),
                new(1697, 0, 30, 60), new(1667, 0, 30, 60)
            ];
            Rect[] topWrappers = [new(180, 0, 1487, 60), new(182, 0, 1485, 60), new(892, 0, 1028, 60)];
            Rect[] topControls =
            [
                new(710, 0, 60, 60), new(830, 0, 60, 60), new(770, 0, 60, 60),
                new(1902, 0, 18, 60), new(1872, 0, 30, 60), new(1757, 0, 30, 60),
                new(1727, 0, 30, 60), new(1697, 0, 30, 60), new(1667, 0, 30, 60)
            ];
            var topResolved = TaskbarPanelLayout.ResolveOccupancy(topNative, none, topWrappers,
                topControls, none, TaskbarAutomationProbeStatus.Completed, none, true);
            var topSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 60, 1.25,
                topResolved, null, true, topWrappers);
            bool topOk = topResolved.SequenceEqual(topNative.Concat(topControls)) &&
                topSlot is { Compact: false, Vertical: false } topNormal &&
                topNormal.Bounds.Equals(new Rect(5, 5, 180, 50)) &&
                topResolved.All(rect => !rect.IntersectsWith(topNormal.Bounds));
            Check("Start center taskbar atas tetap di pojok kiri walau ReBar dekat tepi", topOk,
                topSlot is { } topShown ? $"bounds={topShown.Bounds}" : "slot=null");

            // fix10: keeping the previous slot is gated by an occupancy fingerprint, not by a
            // registry alignment flag. StartAllBack's panel toggle moves buttons without updating
            // TaskbarAl (user report 2026-12-19), so measured occupancy is the only reliable
            // "did the taskbar change" signal.
            Rect[] sideButtons = [new(0, 500, 70, 200)];
            Rect sidePrevious = new(5, 1085, 60, 110);
            long sideFingerprint = TaskbarPanelLayout.OccupancyFingerprint(sideButtons);
            var sideKeep = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(70, 1200, 1.25,
                sideButtons, sidePrevious, false, [], sideFingerprint);
            Check("Slot lama dipertahankan bila sidik jari okupansi sama",
                sideKeep is { } sideKeepShown && sideKeepShown.Bounds.Equals(sidePrevious),
                sideKeep is { } sideKeepDetail ? $"bounds={sideKeepDetail.Bounds}" : "slot=null");
            Rect[] sideMovedButtons = [new(0, 300, 70, 200)];
            var sideMove = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(70, 1200, 1.25,
                sideMovedButtons, sidePrevious, false, [],
                TaskbarPanelLayout.OccupancyFingerprint(sideButtons));
            Check("Slot lama dilepas bila okupansi berubah walau slot lama masih kosong",
                sideMove is { } sideMoveShown && sideMoveShown.Bounds.Equals(new Rect(5, 5, 60, 110)),
                sideMove is { } sideMoveDetail ? $"bounds={sideMoveDetail.Bounds}" : "slot=null");
            Check("Sidik jari okupansi tidak bergantung urutan dan dibulatkan ke 2 piksel",
                TaskbarPanelLayout.OccupancyFingerprint([new(0, 300, 70, 200), new(10, 0, 10, 10)]) ==
                TaskbarPanelLayout.OccupancyFingerprint([new(10, 0, 10, 10), new(0, 300, 70, 200)]) &&
                TaskbarPanelLayout.OccupancyFingerprint([new(0.4, 0, 70, 200)]) ==
                TaskbarPanelLayout.OccupancyFingerprint([new(0, 0, 70, 200)]));

            // fix10 freshness policy: a cheap MSAA poller must notice moved/added buttons and a
            // stale capture, because StartAllBack redraws the taskbar without WinEvent notifications.
            Rect[] probeOld = [new(100, 0, 60, 50), new(200, 0, 60, 50)];
            Rect[] probeSame = [new(100, 1, 60, 50), new(200, 0, 61, 50)];
            Rect[] probeMoved = [new(100, 0, 60, 50), new(400, 0, 60, 50)];
            Check("Diff poller menoleransi geser sub-toleransi",
                !TaskbarFreshnessPolicy.RectListsDiffer(probeOld, probeSame, 2));
            Check("Diff poller memicu ulang bila tombol berpindah",
                TaskbarFreshnessPolicy.RectListsDiffer(probeOld, probeMoved, 2));
            Check("Diff poller memicu ulang bila jumlah tombol berubah",
                TaskbarFreshnessPolicy.RectListsDiffer(probeOld, [probeOld[0]], 2));
            Check("Poller memicu capture pengaman setelah batas usia tercapai",
                TaskbarFreshnessPolicy.NeedsFreshCapture(probeOld, probeOld,
                    TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(15)));
            Check("Poller tidak memicu saat okupansi sama dan capture masih muda",
                !TaskbarFreshnessPolicy.NeedsFreshCapture(probeOld, probeOld,
                    TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15)));
            Check("Penjaga anti-timpa menolak slot yang memotong tombol",
                TaskbarFreshnessPolicy.SlotConflictsOccupied(new Rect(150, 0, 130, 50), [new(200, 0, 60, 50)]));
            Check("Penjaga anti-timpa meloloskan slot di celah kosong",
                !TaskbarFreshnessPolicy.SlotConflictsOccupied(new Rect(0, 0, 100, 50), [new(200, 0, 60, 50)]));

            // Left-justified obstacle layout plus a tray run touching the right edge.
            Rect[] leftRuns = [new(0, 0, 60, 50), new(60, 0, 283, 50), new(403, 0, 600, 50), new(1667, 0, 253, 50)];
            Rect[] centeredRuns = [new(700, 0, 500, 50), new(1667, 0, 253, 50)];
            Rect[] verticalCenteredRuns = [new(0, 300, 50, 500), new(0, 1080, 50, 120)];
            Check("Taskbar vertikal: anchor Start tengah di pojok atas",
                TaskbarSemanticLayout.FindAnchorPlacement(50, 1200, 1.25, verticalCenteredRuns, true) is
                    { Vertical: true, Compact: true } vSlot && vSlot.Bounds.Top == 5 && vSlot.Bounds.Left == 5 &&
                    vSlot.Bounds.Width == 40 && vSlot.Bounds.Height == 80,
                TaskbarSemanticLayout.FindAnchorPlacement(50, 1200, 1.25, verticalCenteredRuns, true) is { } vShown
                    ? $"bounds={vShown.Bounds} compact={vShown.Compact}" : "slot=null");
            Check("Taskbar vertikal: blok menempel atas menempatkan widget di pojok bawah sebelum tray",
                TaskbarSemanticLayout.FindAnchorPlacement(50, 1200, 1.25,
                    [new(0, 0, 50, 300), new(0, 1080, 50, 120)], false) is { Vertical: true } vLeft &&
                vLeft.Bounds.Top == 1080 - 5 - 80,
                TaskbarSemanticLayout.FindAnchorPlacement(50, 1200, 1.25,
                    [new(0, 0, 50, 300), new(0, 1080, 50, 120)], false) is { } vLeftShown
                    ? $"bounds={vLeftShown.Bounds}" : "slot=null");

            // Anchor placement: centered puts the widget at the leading corner.
            var anchorCentered = TaskbarSemanticLayout.FindAnchorPlacement(1920, 50, 1.25, centeredRuns, true);
            Check("Perataan tengah menempatkan widget di pojok kiri",
                anchorCentered is { Vertical: false } anchorCenteredShown &&
                anchorCenteredShown.Bounds.Equals(new Rect(5, 5, 130, 40)),
                anchorCentered is { } anchorCenteredDetail ? $"bounds={anchorCenteredDetail.Bounds}" : "slot=null");
            // Left alignment puts the widget at the trailing corner before the tray.
            var anchorLeft = TaskbarSemanticLayout.FindAnchorPlacement(1920, 50, 1.25, leftRuns, false);
            Check("Perataan kiri menempatkan widget di pojok kanan sebelum tray",
                anchorLeft is { Vertical: false } anchorLeftShown &&
                anchorLeftShown.Bounds.Equals(new Rect(1532, 5, 130, 40)),
                anchorLeft is { } anchorLeftDetail ? $"bounds={anchorLeftDetail.Bounds}" : "slot=null");
            // A narrow trailing gap shrinks the widget to the compact variant.
            Rect[] narrowTrayRuns = [new(0, 0, 1500, 50), new(1667, 0, 253, 50)];
            var anchorNarrow = TaskbarSemanticLayout.FindAnchorPlacement(1920, 50, 1.25, narrowTrayRuns, false);
            Check("Celah sempit di anchor kanan menyusutkan widget ke ringkas",
                anchorNarrow is { Vertical: false, Compact: true } anchorNarrowShown &&
                anchorNarrowShown.Bounds.Equals(new Rect(1532, 5, 130, 40)),
                anchorNarrow is { } anchorNarrowDetail ? $"bounds={anchorNarrowDetail.Bounds}" : "slot=null");
            // Apps reaching the tray leave no anchor space: hide instead of covering.
            Rect[] fullTrayRuns = [new(0, 0, 1667, 50), new(1667, 0, 253, 50)];
            Check("Anchor kanan penuh tidak mendapat slot (sembunyi, bukan menimpa)",
                TaskbarSemanticLayout.FindAnchorPlacement(1920, 50, 1.25, fullTrayRuns, false) is null);
            // Centered with apps already at the leading corner also hides instead of covering.
            Rect[] leftFilledCentered = [new(0, 0, 300, 50), new(1667, 0, 253, 50)];
            Check("Anchor kiri yang tertutup konten tidak mendapat slot",
                TaskbarSemanticLayout.FindAnchorPlacement(1920, 50, 1.25, leftFilledCentered, true) is null);

            // fix26: native Windows weather widget sits at the left corner while Start stays
            // centered (real log: firstStart=13, startRect=627, appEnd=1293, tray=1659).
            // The panel moves into the free gap before Start instead of hiding or covering weather.
            Rect[] weatherCentered =
            [
                new(13, 0, 44, 60),
                new(627, 0, 56, 60),
                new(720, 0, 573, 60),
                new(1659, 0, 261, 60)
            ];
            var afterWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                weatherCentered, true, trayStart: 1659, reserveBreathingRoom: true,
                centeredLeadingLimit: 627);
            Check("fix26 Start tengah + widget cuaca native: panel di celah kiri setelah cuaca",
                afterWeather is { Vertical: false, Compact: false } aw &&
                aw.Bounds.Equals(new Rect(67, 5, 180, 50)) &&
                weatherCentered.All(r => !r.IntersectsWith(aw.Bounds)),
                afterWeather is { } awShown ? $"bounds={awShown.Bounds} compact={awShown.Compact}" : "slot=null");

            Rect[] tightAfterWeather = [new(13, 0, 44, 60), new(250, 0, 56, 60), new(1659, 0, 261, 60)];
            var compactAfterWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                tightAfterWeather, true, trayStart: 1659, reserveBreathingRoom: true,
                centeredLeadingLimit: 250);
            var noneAfterWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                [new(13, 0, 44, 60), new(190, 0, 56, 60), new(1659, 0, 261, 60)], true,
                trayStart: 1659, reserveBreathingRoom: true, centeredLeadingLimit: 190);
            Check("fix26 celah kiri sempit menyusutkan panel ringkas lalu sembunyi bila tidak muat",
                compactAfterWeather is { Vertical: false, Compact: true } cw &&
                cw.Bounds.Equals(new Rect(67, 5, 130, 50)) && noneAfterWeather is null,
                $"compact={compactAfterWeather?.Bounds.ToString() ?? "null"} none={(noneAfterWeather is null)}");

            Rect[] packedBeforeStart =
            [
                new(13, 0, 614, 60),
                new(700, 0, 593, 60),
                new(1659, 0, 261, 60)
            ];
            Check("fix26 celah sebelum Start terisi: panel sembunyi dan tidak melompat ke kanan",
                TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25, packedBeforeStart, true,
                    trayStart: 1659, reserveBreathingRoom: true, centeredLeadingLimit: 627) is null);

            Rect[] verticalWeatherCentered =
            [
                new(0, 13, 60, 44),
                new(0, 300, 60, 56),
                new(0, 1080, 60, 120)
            ];
            var verticalAfterWeather = TaskbarSemanticLayout.FindAnchorPlacement(60, 1200, 1.25,
                verticalWeatherCentered, true, trayStart: 1080, reserveBreathingRoom: true,
                centeredLeadingLimit: 300);
            Check("fix26 taskbar vertikal Start tengah + cuaca di atas: panel di celah atas setelah cuaca",
                verticalAfterWeather is { Vertical: true, Compact: false } vaw &&
                vaw.Bounds.Equals(new Rect(5, 67, 50, 110)) &&
                verticalWeatherCentered.All(r => !r.IntersectsWith(vaw.Bounds)),
                verticalAfterWeather is { } vawShown ? $"bounds={vawShown.Bounds}" : "slot=null");

            // fix27: Start kiri, native Windows weather icon sits right before the tray
            // (real log rev26: align=leading, firstStart=0, appEnd=1586, tray=1659).
            // The panel moves into the free gap before the weather icon instead of hiding.
            Rect[] weatherNearTray =
            [
                new(0, 0, 69, 60),
                new(69, 0, 271, 60),
                new(345, 0, 60, 60),
                new(410, 0, 230, 60),
                new(1540, 0, 46, 60),
                new(1659, 0, 261, 60)
            ];
            var beforeWeatherNearTray = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                weatherNearTray, false, trayStart: 1659, reserveBreathingRoom: true);
            Check("fix27 Start kiri + cuaca dekat tray: panel di celah kanan sebelum cuaca",
                beforeWeatherNearTray is { Vertical: false, Compact: false } bwPlace &&
                bwPlace.Bounds.Equals(new Rect(1350, 5, 180, 50)) &&
                weatherNearTray.All(r => !r.IntersectsWith(bwPlace.Bounds)),
                beforeWeatherNearTray is { } bwShown ? $"bounds={bwShown.Bounds} compact={bwShown.Compact}" : "slot=null");

            Rect[] tightNearTray =
            [
                new(0, 0, 69, 60),
                new(69, 0, 271, 60),
                new(345, 0, 60, 60),
                new(410, 0, 950, 60),
                new(1540, 0, 46, 60),
                new(1659, 0, 261, 60)
            ];
            var compactNearTray = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                tightNearTray, false, trayStart: 1659, reserveBreathingRoom: true);
            Rect[] fullNearTray =
            [
                new(0, 0, 69, 60),
                new(69, 0, 271, 60),
                new(345, 0, 60, 60),
                new(410, 0, 1000, 60),
                new(1540, 0, 46, 60),
                new(1659, 0, 261, 60)
            ];
            var noneNearTray = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                fullNearTray, false, trayStart: 1659, reserveBreathingRoom: true);
            Check("fix27 celah sebelum cuaca sempit menyusutkan panel ringkas lalu sembunyi bila tidak muat",
                compactNearTray is { Vertical: false, Compact: true } c27 &&
                c27.Bounds.Equals(new Rect(1400, 5, 130, 50)) && noneNearTray is null,
                $"compact={compactNearTray?.Bounds.ToString() ?? "null"} none={(noneNearTray is null)}");

            Rect[] verticalWeatherNearTray =
            [
                new(0, 0, 60, 69),
                new(0, 69, 60, 271),
                new(0, 345, 60, 60),
                new(0, 410, 60, 230),
                new(0, 940, 60, 46),
                new(0, 1080, 60, 120)
            ];
            var verticalBeforeWeather = TaskbarSemanticLayout.FindAnchorPlacement(60, 1200, 1.25,
                verticalWeatherNearTray, false, trayStart: 1080, reserveBreathingRoom: true);
            Check("fix27 taskbar vertikal Start di atas + cuaca dekat tray: panel di celah sebelum cuaca",
                verticalBeforeWeather is { Vertical: true, Compact: false } v27 &&
                v27.Bounds.Equals(new Rect(5, 820, 50, 110)) &&
                verticalWeatherNearTray.All(r => !r.IntersectsWith(v27.Bounds)),
                verticalBeforeWeather is { } v27Shown ? $"bounds={v27Shown.Bounds}" : "slot=null");

            // fix28: real rev27 log/screenshot geometry (Start left, tray 1699) where a wider
            // UIA/native rectangle 1540-1626 covers the weather. The panel goes before the full
            // semantic rectangle instead of treating the wide chrome as an app button.
            Rect[] weatherCombinedWithChrome =
            [
                new(0, 0, 69, 60),
                new(73, 0, 644, 60),
                new(1540, 0, 86, 60),
                new(1584, 0, 40, 60),
                new(1699, 0, 221, 60)
            ];
            var combinedOnly = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                weatherCombinedWithChrome, false, trayStart: 1699, reserveBreathingRoom: true);
            Check("fix28 cuaca dengan kotak UIA lebar: slot di kiri kotak gabungan",
                combinedOnly is { Vertical: false, Compact: false } c28 &&
                c28.Bounds.Equals(new Rect(1350, 5, 180, 50)) &&
                weatherCombinedWithChrome.All(r => !r.IntersectsWith(c28.Bounds)),
                $"combinedOnly={combinedOnly?.Bounds.ToString() ?? "null"}");

            // fix33: real user geometry (Start left, 1920x60 at 125%, tray 1694). The Windows
            // weather pill is wide (1490-1679) and does not touch the tray, so the old
            // narrow/tray-touching heuristic hid the panel although the app gap was huge.
            Rect[] wideWeather =
            [
                new(0, 0, 69, 60),
                new(73, 0, 271, 60),
                new(410, 0, 180, 60),
                new(1490, 0, 189, 60),
                new(1694, 0, 226, 60)
            ];
            var beforeWideWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                wideWeather, false, trayStart: 1694, reserveBreathingRoom: true,
                widgetsButton: new Rect(1490, 0, 189, 60));
            Check("fix33 Start kiri + widget cuaca lebar: panel tepat di kiri widget",
                beforeWideWeather is { Vertical: false, Compact: false } bw33 &&
                bw33.Bounds.Equals(new Rect(1300, 5, 180, 50)) &&
                wideWeather.All(r => !r.IntersectsWith(bw33.Bounds)),
                beforeWideWeather is { } bw33Shown ? $"bounds={bw33Shown.Bounds}" : "slot=null");

            Rect[] tightWideWeather =
            [
                new(0, 0, 69, 60),
                new(73, 0, 271, 60),
                new(410, 0, 900, 60),
                new(1490, 0, 189, 60),
                new(1694, 0, 226, 60)
            ];
            var compactWideWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                tightWideWeather, false, trayStart: 1694, reserveBreathingRoom: true,
                widgetsButton: new Rect(1490, 0, 189, 60));
            Rect[] fullWideWeather =
            [
                new(0, 0, 69, 60),
                new(73, 0, 271, 60),
                new(410, 0, 980, 60),
                new(1490, 0, 189, 60),
                new(1694, 0, 226, 60)
            ];
            var noneWideWeather = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                fullWideWeather, false, trayStart: 1694, reserveBreathingRoom: true,
                widgetsButton: new Rect(1490, 0, 189, 60));
            Check("fix33 celah sebelum widget lebar menyusut ringkas lalu sembunyi",
                compactWideWeather is { Vertical: false, Compact: true } cw33 &&
                cw33.Bounds.Equals(new Rect(1350, 5, 130, 50)) && noneWideWeather is null,
                $"compact={compactWideWeather?.Bounds.ToString() ?? "null"} none={(noneWideWeather is null)}");

            // A wide trailing gap must not win over the widget: the panel belongs immediately
            // before the Windows widget, not between the widget and the tray.
            Rect[] widgetThenTray =
            [
                new(0, 0, 69, 60),
                new(73, 0, 227, 60),
                new(1200, 0, 200, 60),
                new(1700, 0, 220, 60)
            ];
            var widgetFirst = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                widgetThenTray, false, trayStart: 1700, reserveBreathingRoom: true,
                widgetsButton: new Rect(1200, 0, 200, 60));
            Check("fix33 widget menang atas celah lebar sesudahnya",
                widgetFirst is { Vertical: false, Compact: false } wf33 &&
                wf33.Bounds.Equals(new Rect(1010, 5, 180, 50)) &&
                widgetThenTray.All(r => !r.IntersectsWith(wf33.Bounds)),
                widgetFirst is { } wf33Shown ? $"bounds={wf33Shown.Bounds}" : "slot=null");

            Rect[] verticalWideWeather =
            [
                new(0, 0, 60, 69),
                new(0, 69, 60, 271),
                new(0, 410, 60, 180),
                new(0, 900, 60, 105),
                new(0, 1080, 60, 120)
            ];
            var verticalBeforeWideWeather = TaskbarSemanticLayout.FindAnchorPlacement(60, 1200, 1.25,
                verticalWideWeather, false, trayStart: 1080, reserveBreathingRoom: true,
                widgetsButton: new Rect(0, 900, 60, 105));
            Check("fix33 taskbar vertikal + widget cuaca lebar: panel tepat di atas widget",
                verticalBeforeWideWeather is { Vertical: true, Compact: false } vw33 &&
                vw33.Bounds.Equals(new Rect(5, 780, 50, 110)) &&
                verticalWideWeather.All(r => !r.IntersectsWith(vw33.Bounds)),
                verticalBeforeWideWeather is { } vw33Shown ? $"bounds={vw33Shown.Bounds}" : "slot=null");

            Check("fix33 tombol aplikasi dikenali dari Appid dan kelas TaskListButton",
                TaskbarPanelLayout.IsTaskListButtonElement("Appid: Microsoft.Windows.Explorer", "") &&
                TaskbarPanelLayout.IsTaskListButtonElement("", "Taskbar.TaskListButtonAutomationPeer") &&
                !TaskbarPanelLayout.IsTaskListButtonElement("StartButton", "ToggleButton") &&
                !TaskbarPanelLayout.IsTaskListButtonElement("WidgetsButton", "Taskbar.WidgetsButtonAutomationPeer"));
            Check("fix33 tombol widget dikenali dari WidgetsButton dan kelasnya",
                TaskbarPanelLayout.IsWidgetsButtonElement("WidgetsButton", "") &&
                TaskbarPanelLayout.IsWidgetsButtonElement("", "Taskbar.WidgetsButtonAutomationPeer") &&
                !TaskbarPanelLayout.IsWidgetsButtonElement("Appid: MSEdge", "Taskbar.TaskListButtonAutomationPeer"));
            Check("fix33 Start utama wajib terbukti sebelum menempatkan",
                !TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, true,
                    TaskbarAutomationProbeStatus.Completed, startEvidence: false) &&
                TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, true,
                    TaskbarAutomationProbeStatus.Completed, startEvidence: true));

            // fix34: turning the Windows widgets off leaves task buttons and the tray boundary
            // unchanged, so the visible monitor must compare the widgets rectangle itself.
            var widgetBaseline = new TaskbarVisibleSignalBaseline([], 1694, WidgetKnown: true,
                WidgetStart: 1489, WidgetEnd: 1679);
            Check("fix34 widget hilang memicu widget-changed",
                TaskbarFreshnessPolicy.VisibleSignalChange(widgetBaseline,
                    new TaskbarVisibleSignalSample(true, [], true, 1694, WidgetAvailable: true,
                        WidgetPresent: false)) == "widget-changed");
            Check("fix34 widget tetap tidak memicu perubahan",
                TaskbarFreshnessPolicy.VisibleSignalChange(widgetBaseline,
                    new TaskbarVisibleSignalSample(true, [], true, 1694, WidgetAvailable: true,
                        WidgetPresent: true, WidgetStart: 1490, WidgetEnd: 1680)) is null);
            Check("fix34 widget bergeser memicu widget-changed",
                TaskbarFreshnessPolicy.VisibleSignalChange(widgetBaseline,
                    new TaskbarVisibleSignalSample(true, [], true, 1694, WidgetAvailable: true,
                        WidgetPresent: true, WidgetStart: 1300, WidgetEnd: 1490)) == "widget-changed");
            Check("fix34 tanpa widget tercatat tidak memantau widget",
                TaskbarFreshnessPolicy.VisibleSignalChange(
                    new TaskbarVisibleSignalBaseline([], 1694),
                    new TaskbarVisibleSignalSample(true, [], true, 1694, WidgetAvailable: false,
                        WidgetPresent: false)) is null);
            Check("fix34 timeout dengan bukti native sama mempertahankan slot",
                TaskbarFreshnessPolicy.ShouldRetainOnTimeout(TaskbarAutomationProbeStatus.TimedOut,
                    true, true, 42, 42) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnTimeout(TaskbarAutomationProbeStatus.TimedOut,
                    true, true, 42, 43) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnTimeout(TaskbarAutomationProbeStatus.Completed,
                    true, true, 42, 42) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnTimeout(TaskbarAutomationProbeStatus.TimedOut,
                    false, true, 42, 42));
            Check("fix34 StartAllBack TaskListRect dibaca dari empat koordinat 16-bit",
                TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(
                    PackTaskListRect(410, 0, 1679, 60), out Rect sabRect) &&
                sabRect.Equals(new Rect(410, 0, 1269, 60)) &&
                !TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(0x0000_0000_0000_0001, out _) &&
                !TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(0, out _));
            // fix35: real StartAllBack values put bottom in the low word and left in the high word.
            Check("fix35 StartAllBack nilai nyata log menghasilkan rect layar valid",
                TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(
                    0x019B047405D904B0, out Rect sabStartLeft) &&
                sabStartLeft.Equals(new Rect(411, 1140, 1086, 60)) &&
                TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(
                    0x03B00474056904B0, out Rect sabCentered) &&
                sabCentered.Equals(new Rect(944, 1140, 441, 60)) &&
                TaskbarPanelLayout.TryDecodeStartAllBackTaskListRect(
                    0x019B047E058304B0, out Rect sabContext) &&
                sabContext.Equals(new Rect(411, 1150, 1000, 50)));
            // fix35: the taskbar context menu is a UI Automation descendant above the taskbar band.
            // Only controls that mostly lie inside the host band may count as taskbar occupancy.
            Rect taskbarBand = new(0, 1140, 1920, 60);
            Check("fix35 menu di atas taskbar diabaikan",
                !TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(1155, 1000, 240, 110),
                    taskbarBand, out _));
            Check("fix35 menu yang sedikit menumpuk pita tetap diabaikan",
                !TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(1155, 1030, 240, 115),
                    taskbarBand, out _));
            Check("fix35 tombol taskbar di dalam pita dipertahankan",
                TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(1400, 1145, 50, 40),
                    taskbarBand, out Rect keptButton) &&
                keptButton.Equals(new Rect(1400, 1145, 50, 40)));
            Check("fix35 tombol yang keluar pita dijepit ke pita",
                TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(1400, 1130, 50, 50),
                    taskbarBand, out Rect clippedButton) &&
                clippedButton.Equals(new Rect(1400, 1140, 50, 40)));
            Rect verticalBand = new(0, 0, 60, 1080);
            Check("fix35 pita taskbar vertikal juga menyaring popup",
                TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(10, 200, 40, 30),
                    verticalBand, out _) &&
                !TaskbarPanelLayout.TryGetTaskbarBandRect(new Rect(70, 100, 200, 300),
                    verticalBand, out _));
            Check("fix35 pembacaan transien diulang terbatas",
                TaskbarPanelPolicy.ShouldRetryTransientCapture(
                    TaskbarAutomationProbeStatus.TimedOut, evidenceComplete: false, attemptsRemaining: 1) &&
                TaskbarPanelPolicy.ShouldRetryTransientCapture(
                    TaskbarAutomationProbeStatus.Completed, evidenceComplete: false, attemptsRemaining: 2) &&
                !TaskbarPanelPolicy.ShouldRetryTransientCapture(
                    TaskbarAutomationProbeStatus.Completed, evidenceComplete: true, attemptsRemaining: 2) &&
                !TaskbarPanelPolicy.ShouldRetryTransientCapture(
                    TaskbarAutomationProbeStatus.TimedOut, evidenceComplete: false, attemptsRemaining: 0));
            // fix35: a context menu stays above the band and must not end the free gap before the tray.
            Rect[] normalNative = [new(0, 0, 66, 60), new(410, 0, 300, 60)];
            Rect[] popupOutside = [new(0, 0, 66, 60), new(410, 0, 300, 60),
                new(1155, -140, 240, 110)];
            IReadOnlyList<Rect> filteredNormal = normalNative
                .Select(rect => TaskbarPanelLayout.TryGetTaskbarBandRect(rect, new Rect(0, 0, 1920, 60), out Rect inBand)
                    ? inBand : Rect.Empty)
                .Where(rect => !rect.IsEmpty).ToArray();
            IReadOnlyList<Rect> filteredPopup = popupOutside
                .Select(rect => TaskbarPanelLayout.TryGetTaskbarBandRect(rect, new Rect(0, 0, 1920, 60), out Rect inBand)
                    ? inBand : Rect.Empty)
                .Where(rect => !rect.IsEmpty).ToArray();
            TaskbarPanelPlacement? nativeSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.0,
                filteredNormal, centered: false, trayStart: 1502, widgetsButton: null);
            TaskbarPanelPlacement? popupSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.0,
                filteredPopup, centered: false, trayStart: 1502, widgetsButton: null);
            Check("fix35 menu terbuka tidak menggeser atau menghilangkan panel native",
                nativeSlot is { } nativePlaced && popupSlot is { } popupPlaced &&
                nativePlaced.Bounds.Equals(popupPlaced.Bounds));

            // fix35b: StartAllBack's decoded TaskListRect is a real semantic obstacle. The
            // real 14:26 full-taskbar log had appEnd=1497 and rect=1038,0,252,60; without the
            // band, the fallback gap placed the panel at 1189,5,180,50 straight over the band.
            Rect sabHostScreen = new(0, 1140, 1920, 60);
            Rect sabClient = new(0, 0, 1920, 60);
            bool sabBandOk = TaskbarPanelLayout.TryGetStartAllBackBandRect(
                0x040E0474050A04B0, sabHostScreen, sabClient, out Rect sabBand);
            Check("fix35b pita StartAllBack tervalidasi di dalam taskbar",
                sabBandOk && sabBand.Equals(new Rect(1038, 0, 252, 60)) &&
                !TaskbarPanelLayout.TryGetStartAllBackBandRect(
                    PackTaskListRect(1890, 1140, 1950, 1200), sabHostScreen, sabClient, out _) &&
                !TaskbarPanelLayout.TryGetStartAllBackBandRect(0, sabHostScreen, sabClient, out _));
            Rect[] sabWithoutBand = [new(0, 0, 66, 60), new(1374, 0, 123, 60)];
            TaskbarPanelPlacement? overlappingSlot = TaskbarSemanticLayout.FindAnchorPlacement(
                1920, 60, 1.25, sabWithoutBand, centered: false, trayStart: 1497,
                widgetsButton: null);
            Rect[] sabWithBand = [new(0, 0, 66, 60), sabBand, new(1374, 0, 123, 60)];
            TaskbarPanelPlacement? fullSabSlot = TaskbarSemanticLayout.FindAnchorPlacement(
                1920, 60, 1.25, sabWithBand, centered: false, trayStart: 1497,
                widgetsButton: null);
            Check("fix35b taskbar penuh StartAllBack tidak menimpa pita TaskListRect",
                overlappingSlot is { } overlap && overlap.Bounds.IntersectsWith(sabBand) &&
                fullSabSlot is null,
                fullSabSlot is { } fullSabShown ? $"bounds={fullSabShown.Bounds}" : "slot=null");

            // fix35b: taskbar menus are modal for Explorer's UI thread. Track their open state,
            // freeze the verified panel while open, and close only after the real end event.
            var menu = new TaskbarMenuState();
            long menuClock = 1000;
            bool started = menu.HandleWinEvent(0x0004, nativeMenuOpen: false, menuClock);
            bool popupStarted = menu.HandleWinEvent(0x0006, nativeMenuOpen: true, menuClock + 10);
            bool popupEndedButOpen = menu.HandleWinEvent(0x0007, nativeMenuOpen: true, menuClock + 20);
            bool closed = menu.HandleWinEvent(0x0005, nativeMenuOpen: false, menuClock + 30);
            Check("fix35b event menu membuka dan menutup status menu",
                started && popupStarted && popupEndedButOpen && !closed && !menu.IsOpen);
            bool reopened = menu.HandleWinEvent(0x0004, nativeMenuOpen: false, 5000);
            bool notExpired = menu.Refresh(nativeMenuOpen: false, 5000 + (long)TaskbarPanelPolicy.MenuWatchdog.TotalMilliseconds - 1);
            bool expired = menu.Refresh(nativeMenuOpen: false, 5000 + (long)TaskbarPanelPolicy.MenuWatchdog.TotalMilliseconds);
            bool keptByNative = menu.HandleWinEvent(0x0004, nativeMenuOpen: false, 9000) &&
                menu.Refresh(nativeMenuOpen: true, 9000 + (long)TaskbarPanelPolicy.MenuWatchdog.TotalMilliseconds * 2);
            Check("fix35b status menu punya watchdog dan probe native mempertahankannya",
                reopened && notExpired && !expired && keptByNative);
            Check("fix35b menu terbuka menahan slot hanya jika geometri dan fingerprint tetap",
                TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, panelPreviouslyVisible: true,
                    hostGeometryUnchanged: true, nativeLayoutUnchanged: true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, true, false, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, true, true, false) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(false, true, true, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, false, true, true));
            Check("fix35b flag GUI thread menu dikenali",
                TaskbarPanelLayout.IsMenuModeFlags(0x0004) &&
                TaskbarPanelLayout.IsMenuModeFlags(0x0008 | 0x0001) &&
                TaskbarPanelLayout.IsMenuModeFlags(0x0010) &&
                !TaskbarPanelLayout.IsMenuModeFlags(0x0001));
            // fix35c: the Windows 11 taskbar right-click menu is a XAML popup, not a #32768
            // classic menu, and it fires no menu WinEvent for Explorer. While it is open the
            // taskbar UIA tree exposes only out-of-band menu elements, so the capture loses
            // Start and app-button evidence. Recognize the menu semantically from UIA identity
            // and retain the already verified panel instead of hiding it as incomplete.
            Check("fix35c elemen menu UIA dikenali dari tipe, kelas, atau automation id",
                TaskbarPanelLayout.IsTaskbarMenuElement("ControlType.MenuItem") &&
                TaskbarPanelLayout.IsTaskbarMenuElement("ControlType.Menu") &&
                TaskbarPanelLayout.IsTaskbarMenuElement("", "MenuFlyoutItem", "") &&
                TaskbarPanelLayout.IsTaskbarMenuElement("ControlType.Button", "", "ContextMenuRoot") &&
                !TaskbarPanelLayout.IsTaskbarMenuElement("ControlType.Button", "Taskbar.TaskListButton", "Appid:123") &&
                !TaskbarPanelLayout.IsTaskbarMenuElement("ControlType.Image", "", "") &&
                !TaskbarPanelLayout.IsTaskbarMenuElement("", "", ""));
            Check("fix35c bukti menu UIA menahan panel hanya saat geometri dan fingerprint tetap",
                TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, true, true, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, true, false, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileMenuOpen(true, true, true, false));
            // fix35b: cleanup work (UI Automation handler removal) must run off the UI thread
            // but never hold shutdown past its budget.
            using var releaseCleanup = new ManualResetEventSlim(false);
            var cleanupWatch = System.Diagnostics.Stopwatch.StartNew();
            bool cleanupFinished = TaskbarPanelPolicy.RunCleanupWithTimeout(
                () => releaseCleanup.Wait(5000), TimeSpan.FromMilliseconds(80));
            cleanupWatch.Stop();
            bool quickCleanupFinished = TaskbarPanelPolicy.RunCleanupWithTimeout(
                () => { }, TimeSpan.FromMilliseconds(500));
            releaseCleanup.Set();
            Check("fix35b pembersihan UIA dibatasi waktu dan tidak menahan keluar",
                !cleanupFinished && cleanupWatch.ElapsedMilliseconds >= 50 &&
                cleanupWatch.ElapsedMilliseconds < 1500 && quickCleanupFinished);

            // A free gap outside the wrapper keeps the normal leading placement.
            Rect[] outsideWrapper = [new(600, 0, 800, 60)];
            var leadingSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 60, 1.25,
                outsideWrapper, null, true, outsideWrapper);
            Check("celah di luar wrapper tetap memakai posisi awal",
                leadingSlot is { } leading && leading.Bounds.Left == 5,
                leadingSlot is { } leadingShown ? $"bounds={leadingShown.Bounds}" : "slot=null");
            Check("wrapper utama dipertahankan saat UIA timeout",
                TaskbarPanelLayout.ResolveOccupancy(native, none, wrappers, controls, none,
                    TaskbarAutomationProbeStatus.TimedOut, none, true).SequenceEqual(native.Concat(wrappers)));
            Check("wrapper utama dipertahankan saat UIA gagal",
                TaskbarPanelLayout.ResolveOccupancy(native, none, wrappers, controls, none,
                    TaskbarAutomationProbeStatus.Failed, none, true).SequenceEqual(native.Concat(wrappers)));
            Check("wrapper utama dipertahankan saat UIA kosong",
                TaskbarPanelLayout.ResolveOccupancy(native, none, wrappers, none, none,
                    TaskbarAutomationProbeStatus.Completed, none, false).SequenceEqual(native.Concat(wrappers)));

            // StartAllBack classic horizontal at 125%: UIA only reports Start/Search/Task view/tray.
            // MSAA on MSTaskListWClass reports the real task buttons. The shell wrappers may only
            // be dropped once those content buttons were measured; otherwise the panel must not
            // sit over them.
            Rect[] classicNative =
            [
                new(0, 0, 60, 50), new(60, 0, 283, 50), new(343, 0, 60, 50),
                new(1667, 0, 253, 50), new(1902, 0, 18, 50), new(1872, 0, 30, 50),
                new(1787, 0, 85, 50), new(1757, 0, 30, 50), new(1727, 0, 30, 50),
                new(1697, 0, 30, 50), new(1667, 0, 30, 50)
            ];
            Rect[] classicWrappers = [new(403, 0, 1264, 50), new(405, 0, 1262, 50), new(405, 0, 1262, 50)];
            Rect[] classicControls = classicNative.ToArray();
            Rect[] accessiblePartial = Enumerable.Range(0, 8).Select(i => new Rect(405 + i * 134, 0, 134, 50)).ToArray();
            Rect[] accessibleFull = Enumerable.Range(0, 9).Select(i => new Rect(405 + i * 133, 0, 133, 50)).ToArray();
            var partialResolved = TaskbarPanelLayout.ResolveOccupancy(classicNative, none, classicWrappers,
                classicControls, none, TaskbarAutomationProbeStatus.Completed, accessiblePartial, true);
            var partialSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 50, 1.25,
                partialResolved, null, true, classicWrappers);
            Check("tombol tugas MSAA sebagian mengecilkan panel ke sisa celah nyata",
                !partialResolved.Any(classicWrappers.Contains) &&
                accessiblePartial.All(partialResolved.Contains) &&
                partialSlot is { Compact: true, Vertical: false } partialCompact &&
                partialCompact.Bounds.Equals(new Rect(1532, 5, 130, 40)) &&
                accessiblePartial.All(rect => !rect.IntersectsWith(partialCompact.Bounds)),
                partialSlot is { } partialShown
                    ? $"bounds={partialShown.Bounds} wrappers={partialResolved.Count(classicWrappers.Contains)}"
                    : "slot=null");
            var fullResolved = TaskbarPanelLayout.ResolveOccupancy(classicNative, none, classicWrappers,
                classicControls, none, TaskbarAutomationProbeStatus.Completed, accessibleFull, true);
            var fullSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 50, 1.25,
                fullResolved, null, true, classicWrappers);
            Check("taskbar StartAllBack penuh lewat tombol MSAA tidak mendapat slot",
                fullSlot is null && !fullResolved.Any(classicWrappers.Contains) &&
                accessibleFull.All(fullResolved.Contains),
                fullSlot is { } fullShown ? $"bounds={fullShown.Bounds}" : "slot=null");
            var unreadResolved = TaskbarPanelLayout.ResolveOccupancy(classicNative, none, classicWrappers,
                classicControls, none, TaskbarAutomationProbeStatus.Completed, none, false);
            var unreadSlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 50, 1.25,
                unreadResolved, null, true, classicWrappers);
            Check("wrapper StartAllBack dipertahankan bila tombol MSAA gagal dibaca",
                classicWrappers.All(unreadResolved.Contains) && unreadSlot is null,
                unreadSlot is { } unreadShown ? $"bounds={unreadShown.Bounds}" : "slot=null");
            var emptyResolved = TaskbarPanelLayout.ResolveOccupancy(classicNative, none, classicWrappers,
                classicControls, none, TaskbarAutomationProbeStatus.Completed, none, true);
            var emptySlot = TaskbarPanelLayout.FindPlacementWithAmbiguousWrappers(1920, 50, 1.25,
                emptyResolved, null, true, classicWrappers);
            Check("taskbar StartAllBack tanpa tombol aplikasi tetap menampilkan panel ringkas di ujung tray",
                emptyResolved.SequenceEqual(classicNative.Concat(classicControls)) &&
                emptySlot is { Compact: true, Vertical: false } emptyCompact &&
                emptyCompact.Bounds.Equals(new Rect(1532, 5, 130, 40)),
                emptySlot is { } emptyShown ? $"bounds={emptyShown.Bounds}" : "slot=null");
            Rect[] wrapperButton = [new(414, 0, 120, 50)];
            Rect[] wrapperButtonControls = [new(0, 0, 60, 50), new(414, 0, 120, 50), new(1667, 0, 253, 50)];
            var uiaMeasured = TaskbarPanelLayout.ResolveOccupancy(classicNative, none, classicWrappers,
                wrapperButtonControls, wrapperButton, TaskbarAutomationProbeStatus.Completed, none, false);
            Check("tombol tugas UIA di dalam wrapper tetap menggantikan wrapper",
                !uiaMeasured.Any(classicWrappers.Contains) && wrapperButtonControls.All(uiaMeasured.Contains));
            Check("tombol MSAA hanya menerima pushbutton terlihat dengan ukuran valid",
                TaskbarPanelLayout.IsUsableAccessibleTaskButton(43, 0x40100000, 63, 50) &&
                !TaskbarPanelLayout.IsUsableAccessibleTaskButton(43, 0x00008000, 63, 50) &&
                !TaskbarPanelLayout.IsUsableAccessibleTaskButton(43, 0x00010000, 63, 50) &&
                !TaskbarPanelLayout.IsUsableAccessibleTaskButton(42, 0x40100000, 63, 50) &&
                !TaskbarPanelLayout.IsUsableAccessibleTaskButton(43, 0x40100000, 0, 50) &&
                !TaskbarPanelLayout.IsUsableAccessibleTaskButton(43, 0x40100000, 63, 0));
            Check("basis wrapper utama hanya Shell_TrayWnd dengan leluhur wrapper Explorer",
                TaskbarPanelLayout.IsPrimaryShellWrapperClass("ReBarWindow32") &&
                TaskbarPanelLayout.IsPrimaryShellWrapperClass("MSTaskSwWClass") &&
                TaskbarPanelLayout.IsPrimaryShellWrapperClass("MSTaskListWClass") &&
                !TaskbarPanelLayout.IsPrimaryShellWrapperClass("Start") &&
                TaskbarPanelLayout.IsVerifiedPrimaryShellWrapper("Shell_TrayWnd", "ReBarWindow32", [], true) &&
                TaskbarPanelLayout.IsVerifiedPrimaryShellWrapper("Shell_TrayWnd", "MSTaskListWClass",
                    ["MSTaskSwWClass", "ReBarWindow32"], true) &&
                !TaskbarPanelLayout.IsVerifiedPrimaryShellWrapper("Shell_SecondaryTrayWnd", "ReBarWindow32", [], true) &&
                !TaskbarPanelLayout.IsVerifiedPrimaryShellWrapper("Shell_TrayWnd", "MSTaskListWClass",
                    ["MSTaskSwWClass", "ReBarWindow32"], false) &&
                !TaskbarPanelLayout.IsVerifiedPrimaryShellWrapper("Shell_TrayWnd", "MSTaskListWClass",
                    ["OtherWindow", "ReBarWindow32"], true));
            // fix35c: the 15:55 log had six MSAA task buttons with the sixth touching the tray
            // (1365..1455) and trayStart 1455. The old weather fallback treated that trailing app
            // button as a weather widget and placed the panel in the internal app gap at 1180.
            Rect[] log55Buttons =
            [
                new(414, 0, 100, 60), new(520, 0, 100, 60), new(630, 0, 100, 60),
                new(740, 0, 100, 60), new(850, 0, 113, 60), new(1365, 0, 90, 60)
            ];
            Rect[] log55Occupancy = [new(0, 0, 71, 60), .. log55Buttons];
            var legacyWrong = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                log55Occupancy, centered: false, trayStart: 1455, widgetsButton: null);
            var knownButtonSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                log55Occupancy, centered: false, trayStart: 1455, widgetsButton: null,
                knownAppButtons: log55Buttons);
            Check("fix35c reproduksi log 15:55: fallback lama salah ke celah semu 1180",
                legacyWrong is { } legacyShown && legacyShown.Bounds.Left == 1180,
                legacyWrong is { } legacyRepro ? $"bounds={legacyRepro.Bounds}" : "slot=null");
            Check("fix35c tombol aplikasi di ujung tray tidak dianggap widget cuaca",
                knownButtonSlot is null,
                knownButtonSlot is { } knownShown ? $"bounds={knownShown.Bounds}" : "slot=null");
            Rect[] internalGapOnly = [new(0, 0, 71, 60), new(414, 0, 500, 60), new(1100, 0, 355, 60)];
            var internalGapSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                internalGapOnly, centered: false, trayStart: 1455, widgetsButton: null,
                knownAppButtons: [new(414, 0, 500, 60), new(1100, 0, 355, 60)]);
            Check("fix35c celah internal antar tombol aplikasi tidak pernah jadi anchor",
                internalGapSlot is null,
                internalGapSlot is { } internalShown ? $"bounds={internalShown.Bounds}" : "slot=null");
            Rect[] realWeatherFallback =
            [
                new(0, 0, 71, 60), new(414, 0, 500, 60), new(1400, 0, 55, 60)
            ];
            var realWeatherSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                realWeatherFallback, centered: false, trayStart: 1455, reserveBreathingRoom: true,
                widgetsButton: null, knownAppButtons: [new(414, 0, 500, 60)]);
            Check("fix35c fallback cuaca sah tetap dipakai bila cluster ujung bukan tombol aplikasi",
                realWeatherSlot is { Compact: false } weatherOk &&
                weatherOk.Bounds.Equals(new Rect(1210, 5, 180, 50)),
                realWeatherSlot is { } weatherShown ? $"bounds={weatherShown.Bounds}" : "slot=null");
            Rect[] sabBandFull = [new(0, 0, 71, 60), new(1200, 0, 255, 60)];
            var sabBandFullSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                sabBandFull, centered: false, trayStart: 1455, widgetsButton: null,
                appGroupAuthoritative: true);
            Check("fix35c pita StartAllBack menyentuh tray -> tidak pindah ke celah semu",
                sabBandFullSlot is null,
                sabBandFullSlot is { } sabFullShown ? $"bounds={sabFullShown.Bounds}" : "slot=null");

            // fix35c: StartAllBack CenterShift + registry TaskbarCenterIcons (2 = together with
            // Start, 1 = separately from Start). Together drops the phantom native Start at x=0
            // and anchors the panel at the far-left corner; separately keeps leading rules.
            Rect sabStartPhantom = new(0, 0, 71, 60);
            Rect sabBandCentered = new(1038, 0, 252, 60);
            bool shiftDecoded = TaskbarPanelLayout.TryDecodeCenterShift(0x00000000000000C8, out int shiftPos) &&
                shiftPos == 200 &&
                TaskbarPanelLayout.TryDecodeCenterShift(0x00000000FFFFFE00, out int shiftNeg) &&
                shiftNeg == -512 &&
                !TaskbarPanelLayout.TryDecodeCenterShift(0, out _);
            Check("fix35c CenterShift StartAllBack didekode sebagai geseran bertanda", shiftDecoded);
            Check("fix35c mode TaskbarCenterIcons menentukan together/separately",
                TaskbarSemanticLayout.ApplyStartAllBackCenterMode(false, "start-rect", 2, true, false) ==
                    (true, "startallback-together") &&
                TaskbarSemanticLayout.ApplyStartAllBackCenterMode(true, "start-rect", 1, true, true) ==
                    (false, "startallback-separately") &&
                TaskbarSemanticLayout.ApplyStartAllBackCenterMode(false, "start-rect", 0, true, true) ==
                    (false, "startallback-center-shift") &&
                TaskbarSemanticLayout.ApplyStartAllBackCenterMode(false, "start-rect", 1, false, true) ==
                    (false, "start-rect") &&
                TaskbarSemanticLayout.ApplyStartAllBackCenterMode(true, "start-rect", 0, true, false) ==
                    (true, "start-rect"));
            Rect[] togetherRuns = [sabStartPhantom, sabBandCentered];
            var droppedPhantom = TaskbarSemanticLayout.DropPhantomLeadingStart(togetherRuns,
                sabStartPhantom, sabBandCentered, 5);
            var togetherSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                droppedPhantom, centered: true, trayStart: 1455, reserveBreathingRoom: true,
                centeredLeadingLimit: sabBandCentered.Left);
            Check("fix35c StartAllBack together: Start palsu dibuang, panel di pojok kiri",
                droppedPhantom.SequenceEqual([sabBandCentered]) &&
                togetherSlot is { Compact: false } togetherShown &&
                togetherShown.Bounds.Equals(new Rect(5, 5, 180, 50)),
                togetherSlot is { } togetherOk ? $"bounds={togetherOk.Bounds}" : "slot=null");
            Rect[] togetherWeather = [sabStartPhantom, new(13, 0, 44, 60), sabBandCentered];
            var droppedWeatherPhantom = TaskbarSemanticLayout.DropPhantomLeadingStart(togetherWeather,
                sabStartPhantom, sabBandCentered, 5);
            var togetherWeatherSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                droppedWeatherPhantom, centered: true, trayStart: 1455, reserveBreathingRoom: true,
                centeredLeadingLimit: sabBandCentered.Left);
            Check("fix35c StartAllBack together + widget cuaca: panel setelah widget",
                togetherWeatherSlot is { Compact: false } togetherWeatherOk &&
                togetherWeatherOk.Bounds.Equals(new Rect(67, 5, 180, 50)),
                togetherWeatherSlot is { } togetherWeatherShown
                    ? $"bounds={togetherWeatherShown.Bounds}" : "slot=null");
            Check("fix35c Start normal di pojok kiri tidak dibuang sebagai Start palsu",
                TaskbarSemanticLayout.DropPhantomLeadingStart(
                    [new(0, 0, 71, 60), new(414, 0, 500, 60)],
                    sabStartPhantom, Rect.Empty, 5).Count == 2);
            Check("fix35c occupancy tidak dipercaya tanpa rect tombol nyata atau pita otoritatif",
                !TaskbarPanelLayout.HasTrustworthyOccupancy(true, 0, appGroupAuthoritative: false) &&
                TaskbarPanelLayout.HasTrustworthyOccupancy(true, 0, appGroupAuthoritative: true) &&
                TaskbarPanelLayout.HasTrustworthyOccupancy(true, 3, appGroupAuthoritative: false));
        }
        // fix14: StartAllBack keeps TaskbarAl=0 while drawing a centered Start button. Alignment
        // must come from the Start button geometry, not from the registry or from the first pixel
        // run (which can be a separate app segment). Placement stays on the two anchors only.
        {
            const double scale = 1.25;
            const int width = 1920, height = 50, tray = 1672;
            Rect startLeft = new(0, 0, 60, 50);
            Rect startCentered = new(567, 0, 60, 50);
            Rect startCenteredNearlyFull = new(68, 0, 60, 50);
            Check("fix14 Start kiri dari rect tombol Start, bukan TaskbarAl",
                TaskbarSemanticLayout.TryMeasureCenteredFromStart(startLeft, width, height, out bool leftFromStart) &&
                !leftFromStart);
            Check("fix14 Start tengah dari rect tombol Start meski TaskbarAl=0",
                TaskbarSemanticLayout.TryMeasureCenteredFromStart(startCentered, width, height, out bool centeredFromStart) &&
                centeredFromStart);
            Check("fix14 Start tengah hampir penuh tetap terbaca tengah",
                TaskbarSemanticLayout.TryMeasureCenteredFromStart(startCenteredNearlyFull, width, height,
                    out bool nearlyFullCentered) && nearlyFullCentered);
            Check("fix14 tanpa rect Start tidak mengarang perataan",
                !TaskbarSemanticLayout.TryMeasureCenteredFromStart(Rect.Empty, width, height, out _));

            // Image 6: centered Start at x=68 leaves only 68 px at the leading corner. The app
            // group reaches the tray, so neither the leading nor a middle gap may be used.
            Rect[] image6 =
            [
                new(68, 0, 60, 50), new(128, 0, 283, 50), new(411, 0, 60, 50),
                new(607, 0, 1053, 50), new(tray, 0, 248, 50)
            ];
            Check("fix14 gambar 6: Start tengah hampir penuh -> sembunyi, bukan celah tengah",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, image6, true, tray) is null);

            // Image 9: centered Start with a clear leading corner belongs at the leading corner.
            Rect[] image9 =
            [
                new(567, 0, 60, 50), new(627, 0, 283, 50), new(910, 0, 60, 50),
                new(970, 0, 640, 50), new(tray, 0, 248, 50)
            ];
            var image9Slot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, image9, true, tray);
            Check("fix14 gambar 9: Start tengah -> widget di pojok kiri",
                image9Slot is { Vertical: false } image9Shown &&
                image9Shown.Bounds.Left == Math.Ceiling(4 * scale) &&
                image9.Min(r => r.Left) == 567 &&
                image9.All(r => !r.IntersectsWith(image9Shown.Bounds)),
                image9Slot is { } image9Detail ? $"bounds={image9Detail.Bounds}" : "slot=null");

            // Image 7: left Start with long labels reaching the tray leaves no trailing slot.
            Rect[] image7 =
            [
                new(0, 0, 60, 50), new(60, 0, 283, 50), new(343, 0, 60, 50),
                new(403, 0, 1262, 50), new(tray, 0, 248, 50)
            ];
            Check("fix14 gambar 7: Start kiri label panjang hampir penuh -> sembunyi",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, image7, false, tray) is null);

            // Image 8: left Start with few icon-only apps keeps the trailing anchor.
            Rect[] image8 =
            [
                new(0, 0, 60, 50), new(60, 0, 283, 50), new(343, 0, 60, 50),
                new(664, 0, 61, 50), new(tray, 0, 248, 50)
            ];
            var image8Slot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, image8, false, tray);
            Check("fix14 gambar 8: Start kiri ikon saja -> widget sebelum tray tanpa menimpa",
                image8Slot is { Vertical: false } image8Shown &&
                image8Shown.Bounds.Right <= tray &&
                image8.All(r => !r.IntersectsWith(image8Shown.Bounds)),
                image8Slot is { } image8Detail ? $"bounds={image8Detail.Bounds}" : "slot=null");

            // Segmented StartAllBack: Start is centered, but a separate app segment already
            // occupies the leading corner. The leading anchor must hide, not jump elsewhere.
            Rect[] segmented =
            [
                new(0, 0, 300, 50), new(607, 0, 60, 50), new(667, 0, 283, 50),
                new(950, 0, 60, 50), new(1010, 0, 500, 50), new(tray, 0, 248, 50)
            ];
            Check("fix14 segmented: segmen aplikasi di pojok kiri menutup anchor Start tengah",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, segmented, true, tray) is null);

            // A separated Start with a free trailing corner still uses the trailing anchor.
            Rect[] segmentedLeft =
            [
                new(0, 0, 60, 50), new(60, 0, 283, 50), new(343, 0, 60, 50),
                new(403, 0, 500, 50), new(tray, 0, 248, 50)
            ];
            var segmentedLeftSlot = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, segmentedLeft, false, tray);
            Check("fix14 segmented Start kiri dengan ruang bebas tetap memakai anchor kanan",
                segmentedLeftSlot is { Vertical: false } segmentedShown &&
                segmentedShown.Bounds.Right <= tray &&
                segmentedLeft.All(r => !r.IntersectsWith(segmentedShown.Bounds)),
                segmentedLeftSlot is { } segmentedDetail ? $"bounds={segmentedDetail.Bounds}" : "slot=null");
        }

        // fix15: StartAllBack squeezes app buttons to keep the widget's own slot, so a trailing
        // anchor must prove breathing room beyond the slot. Otherwise adding apps makes the widget
        // reappear in the space it just forced apps to give up (user report 2026-12-20).
        {
            const double scale = 1.25;
            const int width = 1920, height = 50, tray = 1700;
            Rect[] squeezed =
            [
                new(0, 0, 66, 50), new(66, 0, 283, 50), new(349, 0, 60, 50),
                new(409, 0, 1151, 50), new(tray, 0, 220, 50)
            ];
            Check("fix15 aplikasi mendesak slot sendiri -> widget sembunyi",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, squeezed, false, tray,
                    reserveBreathingRoom: true) is null,
                $"slot={TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, squeezed, false, tray, true)?.Bounds}");

            Rect[] roomy =
            [
                new(0, 0, 66, 50), new(66, 0, 283, 50), new(349, 0, 60, 50),
                new(409, 0, 1141, 50), new(tray, 0, 220, 50)
            ];
            var roomySlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, roomy, false, tray,
                reserveBreathingRoom: true);
            Check("fix15 sisa ruang cukup -> widget ringkas sebelum tray",
                roomySlot is { Vertical: false, Compact: true } roomyShown &&
                roomyShown.Bounds.Equals(new Rect(1565, 5, 130, 40)),
                roomySlot is { } roomyDetail ? $"bounds={roomyDetail.Bounds}" : "slot=null");

            Check("fix15 wrapper dibuang tanpa tombol aplikasi -> jangan menempatkan",
                !TaskbarPanelLayout.HasTrustworthyOccupancy(true, 0));
            Check("fix15 tombol aplikasi UIA ada -> tetap boleh",
                TaskbarPanelLayout.HasTrustworthyOccupancy(true, 4));
            Check("fix15 wrapper tidak dibuang -> konservatif tetap boleh",
                TaskbarPanelLayout.HasTrustworthyOccupancy(false, 0));
        }
        // fix16: complete semantic evidence can reject a slot covering buttons; a single
        // transient null placement waits for a remeasure instead of hiding.
        {
            const double scale = 1.25;
            const int width = 1920, height = 50, tray = 1670;
            Rect[] underPanel =
            [
                new(409, 0, 1134, 50), new(1543, 0, 65, 50), new(tray, 0, 250, 50)
            ];
            Check("fix16 slot yang menutupi tombol 1543-1608 ditolak",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, underPanel, false, tray) is null);

            bool nullHides = TaskbarPanelPolicy.ShouldHideOnNull(
                panelPreviouslyVisible: true, hostGeometryUnchanged: true, previousCaptureWasNull: false);
            bool nullAfterNormalHides = TaskbarPanelPolicy.ShouldHideOnNull(
                panelPreviouslyVisible: true, hostGeometryUnchanged: true, previousCaptureWasNull: false);
            Check("fix16 null sekali lalu normal: panel tidak hilang",
                !nullHides && !nullAfterNormalHides);
            Check("fix16 null dua kali berturut: panel disembunyikan",
                TaskbarPanelPolicy.ShouldHideOnNull(true, true, previousCaptureWasNull: true));
            Check("fix16 null saat capture awal atau geometri berubah: langsung sembunyi",
                TaskbarPanelPolicy.ShouldHideOnNull(false, true, false) &&
                TaskbarPanelPolicy.ShouldHideOnNull(true, false, false));

            Check("fix16 probe berkala diminta saat ruang sebelum tray sempit (<= 2x panel normal)",
                TaskbarFreshnessPolicy.ShouldProbePeriodically(1670, 1480, 180) &&
                TaskbarFreshnessPolicy.ShouldProbePeriodically(1670, 1310, 180));
            Check("fix16 probe berkala tidak diminta saat ruang longgar",
                !TaskbarFreshnessPolicy.ShouldProbePeriodically(1670, 700, 180) &&
                !TaskbarFreshnessPolicy.ShouldProbePeriodically(1670, 1300, 180));
        }
        Check("fix18 StartAllBack: perbandingan perataan registry-ke-registry tidak membatalkan motion slot",
            !TaskbarPanelPolicy.MotionSlotAlignmentChanged(
                attachedRegistryCentered: false, currentRegistryCentered: false));
        Check("fix18 perubahan preferensi TaskbarAl membatalkan motion slot",
            TaskbarPanelPolicy.MotionSlotAlignmentChanged(
                attachedRegistryCentered: false, currentRegistryCentered: true) &&
            TaskbarPanelPolicy.MotionSlotAlignmentChanged(
                attachedRegistryCentered: true, currentRegistryCentered: false));

        // fix19: Windows 11 native taskbar, Start left, DPI 125%. TrayNotifyWnd starts at 1659
        // but UIA 'Show Hidden Icons' reports left=1658 (1 px border/glow before the tray).
        // That tray element must not count as app content pushing the anchor slot past the tray.
        {
            const int width = 1920, height = 60;
            const double scale = 1.25;
            var occupied = new List<Rect>
            {
                new(0, 0, 69, 60), new(72, 10, 275, 40), new(349, 0, 55, 60),
                new(404, 0, 55, 60), new(459, 0, 55, 60), new(514, 0, 55, 60),
                new(569, 0, 55, 60), new(1658, 0, 40, 60), new(1659, 0, 261, 60),
                new(1698, 0, 40, 60), new(1738, 0, 35, 60), new(1773, 0, 35, 60),
                new(1808, 0, 97, 60), new(1905, 0, 15, 60)
            };
            var normal = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, occupied, false, 1659);
            var breathing = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, occupied, false, 1659,
                reserveBreathingRoom: true);
            Check("fix19 taskbar native Start kiri: tombol tray UIA 1 px sebelum TrayNotifyWnd tidak menolak widget",
                normal is { Vertical: false, Compact: false } n && n.Bounds.Equals(new Rect(1474, 5, 180, 50)) &&
                breathing is { Vertical: false, Compact: false } b && b.Bounds.Equals(new Rect(1474, 5, 180, 50)),
                $"normal={normal?.Bounds.ToString() ?? "null"} breathing={breathing?.Bounds.ToString() ?? "null"}");

            var crowded = occupied.Concat([new Rect(1450, 0, 150, 60)]).ToList();
            var crowdedSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, crowded, false, 1659,
                reserveBreathingRoom: true);
            Check("fix19 tombol aplikasi nyata sebelum tray tetap menghalangi widget",
                crowdedSlot is null,
                crowdedSlot is { } cs ? $"bounds={cs.Bounds}" : "");
        }
        // fix21: the freshness poller still runs at most once every third tick and never overlaps.
        {
            int calls = 0;
            TaskCompletionSource<(IReadOnlyList<Rect> Buttons, bool Live)>? pending = null;
            var monitor = new TaskbarFreshnessMonitor(
                () =>
                {
                    calls++;
                    pending = new TaskCompletionSource<(IReadOnlyList<Rect>, bool)>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    return ([new Rect(0, 0, 40, 48)], pending.Task);
                },
                (_, _, _, _, _) => { }, TimeSpan.FromSeconds(15));
            monitor.Tick();
            monitor.Tick();
            Check("fix21 freshness poller tidak memanggil probe tiap tick", calls == 0, $"calls={calls}");
            monitor.Tick();
            Check("fix21 freshness poller memanggil probe tiap tick ketiga", calls == 1, $"calls={calls}");
            monitor.Tick();
            monitor.Tick();
            monitor.Tick();
            Check("fix21 freshness poller tidak menjalankan probe kedua saat probe masih berjalan",
                calls == 1, $"calls={calls}");
            pending!.TrySetResult(([new Rect(0, 0, 40, 48)], true));
        }
        // fix22: stable placement thresholds for centered/leading anchors, compact hysteresis,
        // and no false under-panel content from a smooth transparent-taskbar background.
        {
            const int width = 1920, height = 60;
            const double scale = 1.25;
            Rect[] centeredNear = [new Rect(144, 0, 1200, 60)];
            var breathingCentered = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, centeredNear, true, null, reserveBreathingRoom: true);
            Rect[] centeredEnough = [new Rect(145, 0, 1200, 60)];
            var breathingCenteredOk = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, centeredEnough, true, null, reserveBreathingRoom: true);
            var looseCentered = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, [new Rect(140, 0, 1200, 60)], true);
            Check("fix22 Start tengah: breathing room 2x gap menolak konten 144 px dan menerima 145 px",
                breathingCentered is null &&
                breathingCenteredOk is { Compact: true, Vertical: false } bco &&
                bco.Bounds.Equals(new Rect(5, 5, 130, 50)) &&
                looseCentered is { Compact: true, Vertical: false },
                $"near={breathingCentered?.Bounds.ToString() ?? "null"} ok={breathingCenteredOk?.Bounds.ToString() ?? "null"} loose={looseCentered?.Bounds.ToString() ?? "null"}");

            var hiddenNear = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, [new Rect(140, 0, 1200, 60)], true, null, reserveBreathingRoom: true);
            var visibleNear = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, [new Rect(140, 0, 1200, 60)], true, null, reserveBreathingRoom: false);
            Rect[] trailingNear = [new Rect(0, 0, 1510, 60), new Rect(1650, 0, 270, 60)];
            var hiddenTrailing = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, trailingNear, false, null, reserveBreathingRoom: true);
            var visibleTrailing = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, trailingNear, false, null, reserveBreathingRoom: false);
            Check("fix22 histeresis: 2x gap untuk tampil, 1x gap cukup untuk bertahan di kiri dan kanan",
                hiddenNear is null && visibleNear is { Compact: true } vn &&
                vn.Bounds.Equals(new Rect(5, 5, 130, 50)) &&
                hiddenTrailing is null && visibleTrailing is { Compact: true } vt &&
                vt.Bounds.Right == 1645,
                $"hiddenNear={hiddenNear is null} visibleNear={(visibleNear is { } vnb ? $"{vnb.Compact}:{vnb.Bounds.Left},{vnb.Bounds.Top},{vnb.Bounds.Width},{vnb.Bounds.Height}" : "null")} " +
                $"hiddenTrailing={hiddenTrailing is null} visibleTrailing={(visibleTrailing is { } vtb ? $"{vtb.Compact}:{vtb.Bounds.Right}" : "null")}");

            Rect[] compactScope = [new Rect(198, 0, 1200, 60)];
            var keepCompact = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, compactScope, true, null, reserveBreathingRoom: true, previousCompact: true);
            var preferNormal = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, compactScope, true, null, reserveBreathingRoom: true, previousCompact: false);
            var upgradeNormal = TaskbarSemanticLayout.FindAnchorPlacement(
                width, height, scale, [new Rect(201, 0, 1200, 60)], true, null,
                reserveBreathingRoom: true, previousCompact: true);
            Check("fix22 panel ringkas bertahan sampai ruang normal longgar, lalu naik ke normal",
                keepCompact is { Compact: true, Vertical: false } kc && kc.Bounds.Equals(new Rect(5, 5, 130, 50)) &&
                preferNormal is { Compact: false, Vertical: false } pn && pn.Bounds.Equals(new Rect(5, 5, 180, 50)) &&
                upgradeNormal is { Compact: false, Vertical: false } un && un.Bounds.Equals(new Rect(5, 5, 180, 50)),
                $"keep={keepCompact?.Bounds.ToString() ?? "null"}:{keepCompact?.Compact} prefer={preferNormal?.Bounds.ToString() ?? "null"}:{preferNormal?.Compact} upgrade={upgradeNormal?.Bounds.ToString() ?? "null"}:{upgradeNormal?.Compact}");

            Rect slot = new(5, 5, 130, 50);
            Rect[] pixelBaseline = [new Rect(5, 5, 127, 60), new Rect(165, 5, 12, 50)];
            Check("fix22 guard-conflict mengabaikan fallback piksel dan tetap menolak probe toolbar live",
                !TaskbarFreshnessPolicy.SlotConflictsLiveProbe(slot, pixelBaseline, probeIsLiveToolbar: false) &&
                TaskbarFreshnessPolicy.SlotConflictsLiveProbe(slot, pixelBaseline, probeIsLiveToolbar: true));
        }
        // fix23: variant memory and placement stability. Recorded compact state must survive a
        // hidden panel, reset when anchor/DPI/orientation/host geometry changes, and jittered
        // occupancy must not flip the chosen variant; the widget only hides when compact no
        // longer fits, and tray/alignment evidence follow the documented fallback order.
        {
            var key = new TaskbarHostKey(true, true, 120, 0, 0, 70, 1200);
            var memory = TaskbarVariantPolicy.Remember(true, key);
            Check("fix23 memori varian compact bertahan saat panel tersembunyi",
                TaskbarVariantPolicy.ResolvePreviousCompact(memory, key) == true);
            Check("fix23 memori varian reset saat DPI, orientasi, anchor, atau geometri host berubah",
                TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Dpi = 96 }) is null &&
                TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Vertical = false }) is null &&
                TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Centered = false }) is null &&
                TaskbarVariantPolicy.ResolvePreviousCompact(memory, key with { Width = 60 }) is null);

            var first = TaskbarVariantPolicy.DecideVariant(true, false, null, 0, 1000);
            var mid = TaskbarVariantPolicy.DecideVariant(true, false, first.NormalEvidenceSinceMs, 900, 1000);
            var settled = TaskbarVariantPolicy.DecideVariant(true, false, mid.NormalEvidenceSinceMs, 1000, 1000);
            var reset = TaskbarVariantPolicy.DecideVariant(true, true, mid.NormalEvidenceSinceMs, 950, 1000);
            var restart = TaskbarVariantPolicy.DecideVariant(true, false, reset.NormalEvidenceSinceMs, 1600, 1000);
            var drop = TaskbarVariantPolicy.DecideVariant(false, true, restart.NormalEvidenceSinceMs, 1700, 1000);
            var initial = TaskbarVariantPolicy.DecideVariant(null, false, null, 0, 1000);
            var alreadyNormal = TaskbarVariantPolicy.DecideVariant(false, false, null, 100, 1000);
            Check("fix23 cooldown: naik compact-ke-normal menunggu bukti stabil, turun ke compact langsung",
                !first.Accept && first.Compact && first.NormalEvidenceSinceMs == 0 &&
                !mid.Accept && mid.Compact && mid.NormalEvidenceSinceMs == 0 &&
                settled.Accept && !settled.Compact && settled.NormalEvidenceSinceMs is null &&
                reset.Accept && reset.Compact && reset.NormalEvidenceSinceMs is null &&
                !restart.Accept && restart.Compact && restart.NormalEvidenceSinceMs == 1600 &&
                drop.Accept && drop.Compact && drop.NormalEvidenceSinceMs is null &&
                initial.Accept && !initial.Compact && alreadyNormal.Accept && !alreadyNormal.Compact,
                $"first={first} mid={mid} settled={settled} reset={reset} restart={restart} drop={drop}");

            const int width = 1920, height = 60;
            const double scale = 1.25;
            bool normalFlip = false;
            for (int jitter = -4; jitter <= 4; jitter++)
            {
                var placement = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                    [new Rect(203 + jitter, 0, 1200, 60)], true, null,
                    reserveBreathingRoom: false, previousCompact: true);
                if (placement is not { Compact: false }) normalFlip = true;
            }
            bool compactFlip = false;
            for (int jitter = -4; jitter <= 4; jitter++)
            {
                var placement = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                    [new Rect(160 + jitter, 0, 1200, 60)], true, null,
                    reserveBreathingRoom: false, previousCompact: true);
                if (placement is not { Compact: true }) compactFlip = true;
            }
            Check("fix23 jitter konten +-4 px tidak membalik varian normal maupun compact",
                !normalFlip && !compactFlip, $"normalFlip={normalFlip} compactFlip={compactFlip}");

            double? stableLeft = null;
            bool slotJitter = false;
            for (int jitter = -4; jitter <= 4; jitter++)
            {
                var placement = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                    [new Rect(0, 0, 1500 + jitter, 60)], false, 1800);
                if (placement is not { Compact: false } placed ||
                    (stableLeft is not null && stableLeft != placed.Bounds.Left)) slotJitter = true;
                else stableLeft = placed.Bounds.Left;
            }
            Check("fix23 jitter ujung konten +-4 px tidak menggeser slot sebelum tray", !slotJitter,
                $"left={stableLeft?.ToString() ?? "null"}");

            var tooTightVisible = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(139, 0, 1200, 60)], true, null, reserveBreathingRoom: false, previousCompact: false);
            var compactFitsVisible = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(140, 0, 1200, 60)], true, null, reserveBreathingRoom: false, previousCompact: false);
            var tooTightHidden = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(144, 0, 1200, 60)], true, null, reserveBreathingRoom: true, previousCompact: true);
            var compactFitsHidden = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(145, 0, 1200, 60)], true, null, reserveBreathingRoom: true, previousCompact: true);
            var fullTaskbar = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(0, 0, 1920, 60)], true, null, reserveBreathingRoom: false, previousCompact: false);
            Check("fix23 sembunyi hanya saat compact tidak muat (termasuk taskbar penuh)",
                tooTightVisible is null && compactFitsVisible is { Compact: true } &&
                tooTightHidden is null && compactFitsHidden is { Compact: true } && fullTaskbar is null,
                $"vis139={tooTightVisible is null} vis140={compactFitsVisible?.Compact} hid144={tooTightHidden is null} hid145={compactFitsHidden?.Compact} full={fullTaskbar is null}");

            var retained = TaskbarFreshnessPolicy.ResolveAlignment(
                startRectUsable: false, startCentered: false,
                registryCentered: false,
                hostGeometryUnchanged: true,
                previousCentered: true, previousSource: "start-rect");
            var switched = TaskbarFreshnessPolicy.ResolveAlignment(
                startRectUsable: false, startCentered: false,
                registryCentered: false,
                hostGeometryUnchanged: false,
                previousCentered: true, previousSource: "start-rect");
            var fromStart = TaskbarFreshnessPolicy.ResolveAlignment(
                startRectUsable: true, startCentered: false,
                registryCentered: true,
                hostGeometryUnchanged: true,
                previousCentered: true, previousSource: "start-rect");
            Check("fix23 alignment start-rect bertahan saat rect Start sesaat hilang dan geometri host sama",
                retained.Centered && retained.Source == "retained-start-rect" &&
                !switched.Centered && switched.Source == "registry" &&
                !fromStart.Centered && fromStart.Source == "start-rect",
                $"retained={retained} switched={switched} fromStart={fromStart}");
            var leadingSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                [new Rect(0, 0, 60, 60), new Rect(1500, 0, 100, 60)], false, 1800);
            Check("fix23 anchor leading sebelum tray tidak menutupi Start maupun konten",
                leadingSlot is { Compact: false } leading && leading.Bounds.Left >= 1605 &&
                leading.Bounds.Right <= 1795 &&
                !leading.Bounds.IntersectsWith(new Rect(0, 0, 60, 60)) &&
                !leading.Bounds.IntersectsWith(new Rect(1500, 0, 100, 60)),
                leadingSlot is { } ls ? $"bounds={ls.Bounds}" : "null");

            const int dpi = 120;
            const double length = 1200;
            Rect notify = new(0, 1080, 70, 120);
            var fromNotify = TaskbarFreshnessPolicy.ResolveTrayBoundary(true, length, dpi, notify, dpi,
                [("SIBTrayButton", new Rect(0, 1160, 70, 40))], 1100, dpi);
            var fromChild = TaskbarFreshnessPolicy.ResolveTrayBoundary(true, length, dpi, notify, 96,
                [("SIBTrayButton", new Rect(0, 1150, 70, 50)), ("TrayClockWClass", new Rect(0, 1120, 70, 30))],
                1100, dpi);
            var fromHint = TaskbarFreshnessPolicy.ResolveTrayBoundary(true, length, dpi, null, dpi, [], 1150, dpi);
            var staleHint = TaskbarFreshnessPolicy.ResolveTrayBoundary(true, length, dpi, null, dpi, [], 1150, 96);
            Check("fix23 batas tray: TrayNotifyWnd segar, anak tray native, lalu hint dengan guard DPI",
                fromNotify.Boundary == 1080 && fromNotify.Source == "notify" &&
                fromChild.Boundary == 1120 && fromChild.Source == "native-child" &&
                fromHint.Boundary == 1150 && fromHint.Source == "hint" &&
                staleHint.Boundary is null && staleHint.Source == "none",
                $"notify={fromNotify} child={fromChild} hint={fromHint} stale={staleHint}");
        }
        // fix21: capture snapshots carry measured per-phase timings without inventing them.
        {
            var snapshot = new TaskbarPanelSnapshot(
                IntPtr.Zero, new Rect(0, 0, 1920, 48), 96, null, "x");
            Check("fix21 snapshot tanpa pengukuran tidak mengarang timings",
                snapshot.Timings is null);
            var timings = new TaskbarCaptureTimings(
                5, 2, 1, TaskbarAutomationProbeStatus.Completed, 3, 4, 10, 1);
            Check("fix21 snapshot membawa timings per tahap",
                (snapshot with { Timings = timings }).Timings == timings);
        }

        // fix21: the toolbar send timeout shrinks with the remaining total budget.
        {
            long clock = 0;
            var budget = new TaskbarProbeBudget(
                TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs,
                TaskbarPanelPolicy.ToolbarSendTimeoutMs, () => clock);
            clock = TaskbarPanelPolicy.ToolbarProbeTotalBudgetMs - 25;
            Check("fix21 timeout kirim toolbar menyusut mengikuti sisa anggaran",
                budget.TryGetSendTimeoutMs(out long capped) && capped == 25 &&
                capped < TaskbarPanelPolicy.ToolbarSendTimeoutMs,
                $"capped={capped}");
        }
        // fix25 diagnostics: the unmasked slot probe reports hidden content near the panel slot
        // without leaking automation names or unrelated far-away chrome.
        {
            Rect slot = new(1538, 5, 130, 40);
            Rect[] unmasked =
            [
                new(0, 0, 60, 50),
                new(1540, 0, 52, 50),
                new(1680, 0, 40, 50)
            ];
            AutomationElementDescriptor[] elements =
            [
                new("Button", "Taskbar.Weather", "WeatherButton", 17, new Rect(1540, 0, 52, 48)),
                new("Text", "Far.Away", "FarId", 3, new Rect(10, 0, 20, 48))
            ];
            NativeChildDescriptor[] children =
            [
                new("Windows.UI.Composition.DesktopWindowContentBridge", new Rect(0, 0, 1920, 48), true),
                new("IME", new Rect(800, 0, 200, 48), true),
                new("Tooltip", new Rect(1540, 0, 30, 20), false)
            ];
            string detail = TaskbarSlotProbeFormatter.Format(slot, unmasked,
                TaskbarAutomationProbeStatus.TimedOut, 2, elements, children);
            bool ok = detail.Contains("slot=1538,5,130,40") &&
                detail.Contains("probe=ok") && detail.Contains("slotInk=true") &&
                detail.Contains("slotRuns=1540-1592") && detail.Contains("unmaskedRuns=3") &&
                detail.Contains("uia=timedOut") && detail.Contains("uiaControls=2") &&
                detail.Contains("uiaNear=1") &&
                detail.Contains("uiaElements=[Button~Taskbar.Weather~WeatherButton~17~1540,0,52,48]") &&
                detail.Contains("Windows.UI.Composition.DesktopWindowContentBridge~true~0,0,1920,48") &&
                detail.Contains("Tooltip~false~1540,0,30,20") &&
                !detail.Contains("Far.Away") && !detail.Contains("FarId") &&
                !detail.Contains("IME") && !detail.Contains("~10,0,20,48");
            Check("fix25 probe slot mencatat konten di bawah panel, UIA dekat slot, dan anak native tanpa nama aplikasi",
                ok, detail);

            string empty = TaskbarSlotProbeFormatter.Format(slot, null,
                TaskbarAutomationProbeStatus.Completed, 0, [], []);
            Check("fix25 probe slot gagal tetap jujur tanpa mengarang slotInk",
                empty.Contains("probe=failed") && empty.Contains("slotInk=false") &&
                empty.Contains("slotRuns=none") && empty.Contains("uiaElements=none") &&
                empty.Contains("children=none"),
                empty);
        }
        // fix29: one obstacle list, generic free-gap search, complete evidence, and visible
        // taskbar freshness signals. A trailing weather widget is just another obstacle.
        {
            const int width = 1920, height = 60;
            const double scale = 1.25;

            // Screenshot 2: left Start, a small weather icon near the tray, and a wide UIA box
            // that crosses the tray boundary. The free gap before that box must be used.
            Rect[] smallWeatherCombined =
            [
                new(26, 0, 28, 60),
                new(54, 0, 622, 60),
                new(1470, 0, 188, 60),
                new(1504, 0, 39, 60),
                new(1619, 0, 301, 60)
            ];
            var smallWeatherSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                smallWeatherCombined, false, trayStart: 1619, reserveBreathingRoom: true);
            Check("fix29 Start kiri + cuaca kecil screenshot 2 dapat celah sebelum cuaca",
                smallWeatherSlot is { Vertical: false, Compact: false } sw &&
                sw.Bounds.Equals(new Rect(1280, 5, 180, 50)) &&
                smallWeatherCombined.All(run => !run.IntersectsWith(sw.Bounds)),
                smallWeatherSlot is { } swShown ? $"bounds={swShown.Bounds}" : "slot=null");

            // Screenshot 5: a wide labeled weather widget plus nearby icon/text runs. The old
            // narrow-widget heuristic rejected it; the general rightmost-gap search must clear it.
            Rect[] largeWeatherCombined =
            [
                new(26, 0, 28, 60),
                new(54, 0, 622, 60),
                new(1240, 0, 400, 60),
                new(1264, 0, 179, 60),
                new(1468, 0, 29, 60),
                new(1508, 0, 54, 60),
                new(1619, 0, 301, 60)
            ];
            var largeWeatherSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                largeWeatherCombined, false, trayStart: 1619, reserveBreathingRoom: true);
            Check("fix29 cuaca besar berlabel screenshot 5 dihindari sebelum kotak UIA",
                largeWeatherSlot is { Vertical: false, Compact: false } lw &&
                lw.Bounds.Equals(new Rect(1050, 5, 180, 50)) &&
                largeWeatherCombined.All(run => !run.IntersectsWith(lw.Bounds)),
                largeWeatherSlot is { } lwShown ? $"bounds={lwShown.Bounds}" : "slot=null");

            // Left Start with no weather: the panel fills the rightmost gap before the tray.
            Rect[] weatherOff =
            [
                new(26, 0, 28, 60),
                new(54, 0, 622, 60),
                new(1619, 0, 301, 60)
            ];
            var weatherOffSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherOff, false, trayStart: 1619, reserveBreathingRoom: false);
            Check("fix29 cuaca dimatikan panel mengisi celah kanan sebelum tray",
                weatherOffSlot is { Vertical: false, Compact: false } wo &&
                wo.Bounds.Equals(new Rect(1434, 5, 180, 50)) &&
                weatherOff.All(run => !run.IntersectsWith(wo.Bounds)),
                weatherOffSlot is { } woShown ? $"bounds={woShown.Bounds}" : "slot=null");

            // A weather widget appearing under the visible slot forces a move to the next gap.
            Rect[] visibleSlot =
            [
                new(26, 0, 28, 60),
                new(54, 0, 622, 60),
                new(1619, 0, 301, 60)
            ];
            var beforeWeatherAppeared = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                visibleSlot, false, trayStart: 1619, reserveBreathingRoom: false,
                previousCompact: false);
            Rect[] weatherAppeared =
            [
                new(26, 0, 28, 60),
                new(54, 0, 622, 60),
                new(1470, 0, 100, 60),
                new(1480, 0, 80, 60),
                new(1619, 0, 301, 60)
            ];
            var afterWeatherAppeared = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherAppeared, false, trayStart: 1619, reserveBreathingRoom: false,
                previousCompact: false);
            Check("fix29 cuaca muncul di bawah panel tampil memindahkan panel tanpa menimpa",
                beforeWeatherAppeared is { } bwa && bwa.Bounds.IntersectsWith(new Rect(1470, 0, 100, 60)) &&
                afterWeatherAppeared is { Vertical: false, Compact: false } awa &&
                !awa.Bounds.IntersectsWith(new Rect(1470, 0, 100, 60)) &&
                weatherAppeared.All(run => !run.IntersectsWith(awa.Bounds)),
                $"before={beforeWeatherAppeared?.Bounds.ToString() ?? "null"} after={afterWeatherAppeared?.Bounds.ToString() ?? "null"}");

            // Visible-panel freshness: changed task buttons or a moved native tray triggers
            // a fresh capture; unchanged samples do not.
            var baseline = new TaskbarVisibleSignalBaseline(
                [new Rect(26, 0, 28, 60), new Rect(54, 0, 622, 60), new Rect(1619, 0, 301, 60)], 1619);
            var changedPixels = new TaskbarVisibleSignalSample(true,
                [new Rect(26, 0, 28, 60), new Rect(54, 0, 622, 60), new Rect(1480, 0, 80, 60), new Rect(1619, 0, 301, 60)],
                true, 1619);
            var changedTray = new TaskbarVisibleSignalSample(true, baseline.Buttons, true, 1650);
            var unchanged = new TaskbarVisibleSignalSample(true, baseline.Buttons, true, 1619);
            Check("fix29 freshness panel tampil: tombol berubah memicu, tray bergeser memicu, sama tidak",
                TaskbarFreshnessPolicy.VisibleSignalChange(baseline, changedPixels) == "buttons-changed" &&
                TaskbarFreshnessPolicy.VisibleSignalChange(baseline, changedTray) == "tray-changed" &&
                TaskbarFreshnessPolicy.VisibleSignalChange(baseline, unchanged) is null,
                $"buttons={TaskbarFreshnessPolicy.VisibleSignalChange(baseline, changedPixels)} " +
                $"tray={TaskbarFreshnessPolicy.VisibleSignalChange(baseline, changedTray)} " +
                $"same={TaskbarFreshnessPolicy.VisibleSignalChange(baseline, unchanged)}");

            string? signalReason = null;
            var visibleMonitor = new TaskbarVisibleFreshnessMonitor(
                () => (baseline, Task.FromResult(changedPixels)),
                reason => signalReason = reason, () => 2000);
            visibleMonitor.Tick();
            visibleMonitor.Tick();
            Check("fix29 monitor freshness panel tampil memakai kadensi tick ketiga",
                signalReason is null);
            visibleMonitor.Tick();
            Check("fix29 monitor freshness panel tampil melaporkan perubahan tombol",
                signalReason == "buttons-changed", $"reason={signalReason ?? "null"}");

            string? weatherOffReason = null;
            var offMonitor = new TaskbarVisibleFreshnessMonitor(
                () => (new TaskbarVisibleSignalBaseline(
                        [new Rect(26, 0, 28, 60), new Rect(54, 0, 622, 60), new Rect(1480, 0, 80, 60), new Rect(1619, 0, 301, 60)], 1619),
                    Task.FromResult(new TaskbarVisibleSignalSample(true, weatherOff, true, 1619))),
                reason => weatherOffReason = reason, () => 2000);
            offMonitor.Tick();
            offMonitor.Tick();
            offMonitor.Tick();
            Check("fix29 monitor freshness mendeteksi cuaca dimatikan tanpa menunggu 15 detik",
                weatherOffReason == "buttons-changed" &&
                TaskbarPanelPolicy.FreshnessSafetyAge < TimeSpan.FromSeconds(15) &&
                TaskbarPanelPolicy.FreshnessSafetyAge <= TimeSpan.FromSeconds(3),
                $"reason={weatherOffReason ?? "null"} safety={TaskbarPanelPolicy.FreshnessSafetyAge}");

            Check("fix29 bukti kosong atau tidak lengkap tidak boleh menghasilkan slot",
                !TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(false, true, TaskbarAutomationProbeStatus.Completed) &&
                !TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, false, TaskbarAutomationProbeStatus.Completed) &&
                !TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, true, TaskbarAutomationProbeStatus.TimedOut) &&
                !TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, true, TaskbarAutomationProbeStatus.Failed) &&
                TaskbarFreshnessPolicy.IsPlacementEvidenceComplete(true, true, TaskbarAutomationProbeStatus.Completed));

            var staleAlignment = TaskbarFreshnessPolicy.ResolveAlignment(
                startRectUsable: false, startCentered: false,
                registryCentered: false,
                hostGeometryUnchanged: true,
                previousCentered: false, previousSource: "start-rect",
                layoutUnchanged: false);
            Check("fix29 posisi Start lama tidak dipakai lintas perubahan tata letak",
                !staleAlignment.Centered && staleAlignment.Source == "registry",
                $"alignment={staleAlignment}");

            Check("fix29 invarian semua slot baru tidak beririsan dengan rintangan",
                smallWeatherSlot is { } inv1 && smallWeatherCombined.All(run => !run.IntersectsWith(inv1.Bounds)) &&
                largeWeatherSlot is { } inv2 && largeWeatherCombined.All(run => !run.IntersectsWith(inv2.Bounds)) &&
                weatherOffSlot is { } inv3 && weatherOff.All(run => !run.IntersectsWith(inv3.Bounds)) &&
                afterWeatherAppeared is { } inv4 && weatherAppeared.All(run => !run.IntersectsWith(inv4.Bounds)));
        }
        // fix30: Start left on a horizontal taskbar (top or bottom) with native weather active.
        // The weather icon, label, and click target are semantic obstacles. Placement must clear
        // the whole weather cluster and never park on it.
        {
            const int width = 1920, height = 60;
            const double scale = 1.25;

            Rect[] appObstacles = [new(0, 0, 69, 60), new(72, 10, 275, 40), new(349, 0, 55, 60),
                new(404, 0, 55, 60), new(459, 0, 55, 60), new(514, 0, 55, 60), new(569, 0, 55, 60)];
            Rect[] weatherPixels = [new(1503, 0, 29, 60), new(1543, 0, 54, 60)];
            Rect[] weatherTarget = [new(1624, 0, 55, 60)];
            Rect[] weatherVisible = appObstacles.Concat(weatherPixels).Concat(weatherTarget).ToArray();
            var weatherActiveSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherVisible, false, trayStart: 1694, reserveBreathingRoom: true);
            Check("fix30 Start kiri + cuaca aktif: panel di celah sebelum seluruh cluster cuaca",
                weatherActiveSlot is { Vertical: false, Compact: false } wa &&
                weatherVisible.All(run => !run.IntersectsWith(wa.Bounds)),
                weatherActiveSlot is { } waShown ? $"bounds={waShown.Bounds}" : "slot=null");

            var weatherVisibleCompactSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherVisible, false, trayStart: 1694, reserveBreathingRoom: false,
                previousCompact: false);
            Check("fix30 panel sudah tampil tetap sebelum cluster cuaca tanpa bergeser menimpa",
                weatherVisibleCompactSlot is { Vertical: false, Compact: false } wv &&
                weatherVisible.All(run => !run.IntersectsWith(wv.Bounds)),
                weatherVisibleCompactSlot is { } wvShown ? $"bounds={wvShown.Bounds}" : "slot=null");

            Rect[] targetOnly = appObstacles.Concat(weatherTarget).ToArray();
            var weatherLoadingSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                targetOnly, false, trayStart: 1694, reserveBreathingRoom: false);
            Check("fix30 target cuaca semantik saja: panel memakai celah aman, tidak parkir menimpa",
                weatherLoadingSlot is { Vertical: false, Compact: false } loading &&
                targetOnly.All(run => !run.IntersectsWith(loading.Bounds)),
                weatherLoadingSlot is { } wl ? $"bounds={wl.Bounds}" : "");

            var weatherReadySlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherVisible, false, trayStart: 1694, reserveBreathingRoom: false);
            Check("fix30 cluster cuaca lengkap: panel di celah aman",
                weatherReadySlot is { Vertical: false, Compact: false } wr &&
                weatherVisible.All(run => !run.IntersectsWith(wr.Bounds)),
                weatherReadySlot is { } wrShown ? $"bounds={wrShown.Bounds}" : "slot=null");

            Rect[] weatherOffBottom = [new(0, 0, 69, 60), new(72, 10, 275, 40), new(349, 0, 55, 60),
                new(404, 0, 55, 60), new(459, 0, 55, 60), new(514, 0, 55, 60), new(569, 0, 55, 60)];
            var weatherOffSlot30 = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherOffBottom, false, trayStart: 1694, reserveBreathingRoom: false);
            Check("fix30 cuaca nonaktif: panel tetap di pojok kanan sebelum tray",
                weatherOffSlot30 is { Vertical: false, Compact: false } wo30 &&
                wo30.Bounds.Equals(new Rect(1509, 5, 180, 50)),
                weatherOffSlot30 is { } wo30Shown ? $"bounds={wo30Shown.Bounds}" : "slot=null");
        }
        // fix32: placement uses semantic geometry only. Empty transparent areas have no
        // elements, so wallpaper and Clear/Segments backgrounds never become obstacles.
        {
            const int width = 1920, height = 60, tray = 1694;
            const double scale = 1.25;
            Rect[] clearObstacles =
            [
                new(682, 0, 60, 60), new(760, 0, 100, 60),
                new(1503, 0, 120, 60), new(tray, 0, width - tray, 60)
            ];
            var clearSlot = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                clearObstacles, true, trayStart: tray, reserveBreathingRoom: true,
                centeredLeadingLimit: 682);
            Check("fix32 semantik: TranslucentTB Clear tanpa piksel memakai celah pojok kiri",
                clearSlot is { Vertical: false, Compact: false } cs &&
                cs.Bounds.Equals(new Rect(5, 5, 180, 50)) &&
                clearObstacles.All(run => !run.IntersectsWith(cs.Bounds)),
                clearSlot is { } clearShown ? $"bounds={clearShown.Bounds}" : "slot=null");

            Rect[] widgetsCentered =
            [
                new(13, 0, 44, 60), new(627, 0, 56, 60),
                new(720, 0, 573, 60), new(1659, 0, 261, 60)
            ];
            var afterWidgets = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                widgetsCentered, true, trayStart: 1659, reserveBreathingRoom: true,
                centeredLeadingLimit: 627);
            Check("fix32 semantik: tombol Widgets/cuaca menggeser panel ke celah setelahnya",
                afterWidgets is { Vertical: false, Compact: false } aw &&
                aw.Bounds.Equals(new Rect(67, 5, 180, 50)) &&
                widgetsCentered.All(run => !run.IntersectsWith(aw.Bounds)),
                afterWidgets is { } widgetsShown ? $"bounds={widgetsShown.Bounds}" : "slot=null");

            Rect[] weatherNearTray =
            [
                new(0, 0, 69, 60), new(69, 0, 271, 60),
                new(345, 0, 60, 60), new(410, 0, 230, 60),
                new(1540, 0, 46, 60), new(1659, 0, 261, 60)
            ];
            var beforeWeather = TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                weatherNearTray, false, trayStart: 1659, reserveBreathingRoom: true);
            Check("fix32 semantik: Start kiri menaruh panel sebelum cuaca, tanpa piksel",
                beforeWeather is { Vertical: false, Compact: false } bw &&
                bw.Bounds.Equals(new Rect(1350, 5, 180, 50)) &&
                weatherNearTray.All(run => !run.IntersectsWith(bw.Bounds)),
                beforeWeather is { } weatherShown ? $"bounds={weatherShown.Bounds}" : "slot=null");

            Rect[] full =
            [
                new(0, 0, 69, 60), new(69, 0, 271, 60), new(345, 0, 60, 60),
                new(410, 0, 1000, 60), new(1540, 0, 46, 60), new(1659, 0, 261, 60)
            ];
            Check("fix32 semantik: celah sempit menyusut ke ringkas lalu sembunyi",
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale,
                    [new(0, 0, 69, 60), new(69, 0, 271, 60), new(345, 0, 60, 60),
                        new(410, 0, 950, 60), new(1540, 0, 46, 60), new(1659, 0, 261, 60)],
                    false, trayStart: 1659, reserveBreathingRoom: true) is
                    { Vertical: false, Compact: true } compact &&
                compact.Bounds.Equals(new Rect(1400, 5, 130, 50)) &&
                TaskbarSemanticLayout.FindAnchorPlacement(width, height, scale, full, false,
                    trayStart: 1659, reserveBreathingRoom: true) is null);

            Check("fix32 semantik: bukti tombol wajib; wrapper terbuang tanpa tombol ditolak",
                TaskbarPanelLayout.HasTrustworthyOccupancy(false, 0) &&
                !TaskbarPanelLayout.HasTrustworthyOccupancy(true, 0) &&
                TaskbarPanelLayout.HasTrustworthyOccupancy(true, 1));

            Check("fix32 semantik: alignment dari rect Start lalu registry, tanpa piksel",
                TaskbarFreshnessPolicy.ResolveAlignment(true, true, false, false, null, "") ==
                    (true, "start-rect") &&
                TaskbarFreshnessPolicy.ResolveAlignment(false, false, true, true,
                    true, "start-rect", true) == (true, "retained-start-rect") &&
                TaskbarFreshnessPolicy.ResolveAlignment(false, false, false, false, null, "") ==
                    (false, "registry"));

            Check("fix32 semantik: batas tray dari TrayNotifyWnd/anak native/hint, tanpa piksel",
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96,
                    new Rect(1694, 0, 226, 60), 96, [], null, 0) == (1694d, "notify") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0,
                    [("TrayClockWClass", new Rect(1710, 0, 80, 60))], null, 0) == (1710d, "native-child") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0, [], 1700, 96) ==
                    (1700d, "hint"));

            Check("fix32 semantik: perubahan tombol/tray memicu freshness tanpa piksel",
                TaskbarFreshnessPolicy.VisibleSignalChange(
                    new TaskbarVisibleSignalBaseline([new Rect(700, 0, 50, 60)], 1694),
                    new TaskbarVisibleSignalSample(true, [new Rect(700, 0, 50, 60)], true, 1694)) is null &&
                TaskbarFreshnessPolicy.VisibleSignalChange(
                    new TaskbarVisibleSignalBaseline([new Rect(700, 0, 50, 60)], 1694),
                    new TaskbarVisibleSignalSample(true, [new Rect(760, 0, 50, 60)], true, 1694)) ==
                    "buttons-changed" &&
                TaskbarFreshnessPolicy.VisibleSignalChange(
                    new TaskbarVisibleSignalBaseline([new Rect(700, 0, 50, 60)], 1694),
                    new TaskbarVisibleSignalSample(true, [new Rect(700, 0, 50, 60)], true, 1660)) ==
                    "tray-changed");

            // fix38: secondary taskbars selected by "Semua layar" must produce a semantic slot
            // even though Win11 secondary bars have no TrayNotifyWnd and wrap the app list in a
            // WorkerW/MSTaskListWClass pair. No pixel, color, or wallpaper input is involved.
            Rect secondaryHost = new(0, 0, 1920, 48);
            Rect secondaryContainer = new(48, 0, 1872, 48);
            Check("fix38 wrapper MSTaskList sekunder: toleran tepi dan vertikal, tolak kotak kecil/kelas salah",
                TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, secondaryContainer, secondaryHost) &&
                TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, new Rect(48, 1, 1871, 46), secondaryHost) &&
                TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, new Rect(1, 40, 58, 1040), new Rect(0, 0, 60, 1080)) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, new Rect(1700, 0, 220, 48), secondaryHost) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, new Rect(800, 4, 48, 40), secondaryHost) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_TrayWnd",
                    "MSTaskListWClass", true, secondaryContainer, secondaryHost) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(false, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, secondaryContainer, secondaryHost));

            // fix41: A StartAllBack secondary taskbar puts TrayNotifyWnd after the WorkerW
            // task-list wrapper, so the wrapper ends at the tray boundary rather than the screen
            // edge. With the tray boundary as trailing hint it must be accepted as the secondary
            // task-list container; small/other-process-like boxes still fail.
            var sabSecondaryContainer = new Rect(332, 0, 1299, 48);
            Check("fix41 container task-list sekunder berakhir di batas tray",
                TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, sabSecondaryContainer, secondaryHost, 1631) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, sabSecondaryContainer, secondaryHost) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, new Rect(1500, 0, 420, 48), secondaryHost, 1631) &&
                !TaskbarPanelLayout.IsSecondaryTaskListContainer(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", true, sabSecondaryContainer, secondaryHost, 2000));
            Check("fix38 keturunan task-list sekunder: anak langsung/WorkerW Explorer, tolak kelas/proses lain",
                TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", [], childSameHostProcess: true, intermediatesSameHostProcess: true) &&
                TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["WorkerW"], true, true) &&
                TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["WorkerW", "WorkerW"], true, true) &&
                !TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["OtherWindow"], true, true) &&
                !TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["WorkerW"], false, true) &&
                !TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["WorkerW"], true, false) &&
                !TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(false, "Shell_SecondaryTrayWnd",
                    "MSTaskListWClass", ["WorkerW"], true, true) &&
                !TaskbarPanelLayout.IsVerifiedSecondaryTaskListAncestry(true, "Shell_TrayWnd",
                    "MSTaskListWClass", ["WorkerW"], true, true));

            Rect[] secondaryNative = [new Rect(0, 0, 48, 48)];
            Rect[] secondaryContainers = [secondaryContainer];
            Rect[] secondaryButtons = [new Rect(800, 5, 48, 40)];
            Rect[] none = [];
            IReadOnlyList<Rect> msaaOnly = TaskbarPanelLayout.ResolveOccupancy(secondaryNative,
                secondaryContainers, none, none, none, TaskbarAutomationProbeStatus.Completed,
                secondaryButtons, accessibleReadCompleted: true);
            IReadOnlyList<Rect> msaaOutside = TaskbarPanelLayout.ResolveOccupancy(secondaryNative,
                secondaryContainers, none, none, none, TaskbarAutomationProbeStatus.Completed,
                [new Rect(10, 4, 20, 40)], accessibleReadCompleted: true);
            IReadOnlyList<Rect> msaaIncomplete = TaskbarPanelLayout.ResolveOccupancy(secondaryNative,
                secondaryContainers, none, none, none, TaskbarAutomationProbeStatus.Completed,
                secondaryButtons, accessibleReadCompleted: false);
            Check("fix38 bukti tombol MSAA lengkap melepas container sekunder; bukti luar/tak lengkap ditolak",
                msaaOnly.SequenceEqual(secondaryNative.Concat(secondaryButtons)) &&
                !msaaOnly.Contains(secondaryContainer) &&
                msaaOutside.Contains(secondaryContainer) &&
                msaaIncomplete.Contains(secondaryContainer),
                $"only={msaaOnly.Count} outside={msaaOutside.Count} incomplete={msaaIncomplete.Count}");

            Check("fix38 identitas elemen tray UIA bahasa-agnostik",
                TaskbarFreshnessPolicy.IsTrayElementIdentity("SystemTrayIcon", "") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("", "SystemTray.OmniButton") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("", "SystemTray.ShowDesktopButton") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("ClockButton", "") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("ShowDesktopButton", "") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("NotifyItemIcon", "") &&
                TaskbarFreshnessPolicy.IsTrayElementIdentity("", "TrayClockWClass") &&
                !TaskbarFreshnessPolicy.IsTrayElementIdentity("Appid:foo", "Taskbar.TaskListButton") &&
                !TaskbarFreshnessPolicy.IsTrayElementIdentity("StartButton", "Start") &&
                !TaskbarFreshnessPolicy.IsTrayElementIdentity("", "MSTaskListWClass") &&
                !TaskbarFreshnessPolicy.IsTrayElementIdentity("", ""));

            Check("fix38 batas tray sekunder dari elemen UIA, tetap utamakan notify/anak native",
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0, [], null, 0,
                    [("SystemTrayIcon", new Rect(1694, 0, 226, 48))]) == (1694d, "uia-tray") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(true, 1080, 96, null, 0, [], null, 0,
                    [("SystemTrayIcon", new Rect(0, 980, 60, 100))]) == (980d, "uia-tray") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0,
                    [("TrayClockWClass", new Rect(1710, 0, 80, 60))], null, 0,
                    [("SystemTrayIcon", new Rect(1694, 0, 226, 48))]) == (1710d, "native-child") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0, [], 1650, 96,
                    [("SystemTrayIcon", new Rect(1694, 0, 226, 48))]) == (1694d, "uia-tray") &&
                TaskbarFreshnessPolicy.ResolveTrayBoundary(false, 1920, 96, null, 0, [], 1650, 96) ==
                    (1650d, "hint"));

            // fix39: StartAllBack "centered task icons" (TaskbarCenterIcons=1, centered app
            // icons separately from a left Start) can fill the trailing gap all the way to
            // the tray. The leading gap between Start and the centered app band must remain a
            // valid place; otherwise the panel disappears when that option is checked.
            Rect[] centeredIconsRuns =
            [
                new(0, 0, 71, 60), new(416, 0, 1039, 60), new(1455, 0, 465, 60)
            ];
            Check("fix39 batas leading StartAllBack ikut mode ikon tengah terpisah",
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(false, false, new Rect(0, 0, 71, 60),
                    true, false, 1, new Rect(416, 0, 1039, 60)) == 416 &&
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(false, false, new Rect(0, 0, 71, 60),
                    true, false, 0, new Rect(416, 0, 1039, 60)) is null &&
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(true, false, new Rect(900, 0, 71, 60),
                    true, true, 2, new Rect(1038, 0, 252, 60)) == 1038 &&
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(true, false, new Rect(900, 0, 71, 60),
                    false, false, 0, Rect.Empty) == 900 &&
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(true, true, new Rect(0, 900, 60, 71),
                    true, true, 2, new Rect(0, 1038, 60, 252)) == 1038 &&
                TaskbarPanelLayout.ResolveCenteredLeadingLimit(true, false, Rect.Empty,
                    true, true, 2, new Rect(1038, 0, 252, 60)) is null);
            var centeredIconsSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                centeredIconsRuns, centered: false, trayStart: 1455, reserveBreathingRoom: true,
                centeredLeadingLimit: 416, appGroupAuthoritative: true);
            Check("fix39 StartAllBack ikon tengah: panel di celah kiri sebelum pita aplikasi",
                centeredIconsSlot is { Compact: false, Vertical: false } centeredIconsShown &&
                centeredIconsShown.Bounds.Equals(new Rect(226, 5, 180, 50)) &&
                centeredIconsRuns.All(run => !run.IntersectsWith(centeredIconsShown.Bounds)),
                centeredIconsSlot is { } centeredIconsResult
                    ? $"bounds={centeredIconsResult.Bounds}" : "slot=null");
            // A trailing gap before the tray stays preferred when it fits, so the fix does
            // not move panels that already had a valid trailing slot.
            Rect[] centeredIconsWithTrailing =
            [
                new(0, 0, 71, 60), new(600, 0, 500, 60), new(1455, 0, 465, 60)
            ];
            var centeredIconsTrailingSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                centeredIconsWithTrailing, centered: false, trayStart: 1455, reserveBreathingRoom: true,
                centeredLeadingLimit: 600, appGroupAuthoritative: true);
            Check("fix39 celah kanan sebelum tray tetap dipakai bila muat",
                centeredIconsTrailingSlot is { Compact: false } trailingShown &&
                trailingShown.Bounds.Equals(new Rect(1270, 5, 180, 50)),
                centeredIconsTrailingSlot is { } trailingResult
                    ? $"bounds={trailingResult.Bounds}" : "slot=null");
            // fix40: StartAllBack classic taskbar shows its Widgets button inside the app row
            // (414..474), with app buttons continuing to 791. That button is not a trailing
            // weather widget: the old anchor skipped the free gap before the tray and hid
            // the panel when "Centered task icons" was unchecked.
            Rect sabWidgetsInsideApps = new(414, 0, 60, 60);
            Rect[] classicAppRow =
            [
                new(0, 0, 71, 60), new(76, 0, 228, 60), new(344, 0, 60, 60),
                sabWidgetsInsideApps, new(478, 0, 313, 60)
            ];
            Rect[] classicAppButtons =
            [
                new(478, 0, 100, 60), new(578, 0, 100, 60), new(678, 0, 113, 60)
            ];
            var sabClassicSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                classicAppRow, centered: false, trayStart: 1660, reserveBreathingRoom: true,
                widgetsButton: sabWidgetsInsideApps, knownAppButtons: classicAppButtons);
            Check("fix40 tombol Widgets di dalam kelompok aplikasi tidak dianggap widget cuaca",
                sabClassicSlot is { Compact: false, Vertical: false } sabClassicShown &&
                sabClassicShown.Bounds.Equals(new Rect(1475, 5, 180, 50)) &&
                classicAppRow.All(run => !run.IntersectsWith(sabClassicShown.Bounds)),
                sabClassicSlot is { } sabClassicResult
                    ? $"bounds={(int)sabClassicResult.Bounds.Left},{(int)sabClassicResult.Bounds.Top}," +
                      $"{(int)sabClassicResult.Bounds.Width},{(int)sabClassicResult.Bounds.Height}" +
                      $" compact={sabClassicResult.Compact}" : "slot=null");
            Rect[] weatherAnchorRow =
            [
                new(0, 0, 71, 60), new(76, 0, 300, 60), new(1360, 0, 120, 60)
            ];
            var sabWeatherAnchorSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                weatherAnchorRow, centered: false, trayStart: 1660, reserveBreathingRoom: true,
                widgetsButton: new Rect(1360, 0, 120, 60),
                knownAppButtons: [new(478, 0, 100, 60)]);
            Check("fix40 widget cuaca di ujung tetap menjadi jangkar sebelum tray",
                sabWeatherAnchorSlot is { Compact: false } sabWeatherShown &&
                sabWeatherShown.Bounds.Equals(new Rect(1170, 5, 180, 50)),
                sabWeatherAnchorSlot is { } sabWeatherResult
                    ? $"bounds={sabWeatherResult.Bounds}" : "slot=null");
            // fix41: StartAllBack window properties are Unicode (GetPropW). The previous
            // ANSI default marshaled the property name as garbage, so TaskListRect,
            // CenterShift and TaskbandHWND were never read on real machines.
            var nativeType = typeof(TaskbarPanelLayout).GetNestedType("Native",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var getPropMethod = nativeType?.GetMethod("GetPropW",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var getPropDllImport = getPropMethod?.GetCustomAttributes(typeof(System.Runtime.InteropServices.DllImportAttribute), false)
                .OfType<System.Runtime.InteropServices.DllImportAttribute>().FirstOrDefault();
            Check("fix41 GetPropW memakai marshaling Unicode",
                getPropMethod is not null && getPropDllImport is not null &&
                getPropDllImport.Value == "user32.dll" &&
                getPropDllImport.CharSet == System.Runtime.InteropServices.CharSet.Unicode,
                getPropDllImport is null ? "DllImport tidak ditemukan" : $"CharSet={getPropDllImport.CharSet}");
            // fix41: A legacy StartAllBack app band (TaskListRect missing) spans the whole
            // remaining taskbar up to the tray even when only a few app buttons are open.
            // Once every app button is mapped by MSAA, that band must not become an obstacle
            // or it covers the genuinely free gap before the tray. Unverified evidence keeps
            // the conservative band obstacle.
            Check("fix41 pita legacy tidak menutup celah bila tombol aplikasi lengkap",
                !TaskbarPanelLayout.ShouldAddLegacyStartAllBackBandObstacle(
                    legacyActive: true, bandValid: true, appButtonsConsistent: true,
                    appEvidenceComplete: true, mappedButtonCount: 5) &&
                TaskbarPanelLayout.ShouldAddLegacyStartAllBackBandObstacle(
                    legacyActive: false, bandValid: true, appButtonsConsistent: true,
                    appEvidenceComplete: true, mappedButtonCount: 5) &&
                TaskbarPanelLayout.ShouldAddLegacyStartAllBackBandObstacle(
                    legacyActive: true, bandValid: true, appButtonsConsistent: false,
                    appEvidenceComplete: true, mappedButtonCount: 5) &&
                TaskbarPanelLayout.ShouldAddLegacyStartAllBackBandObstacle(
                    legacyActive: true, bandValid: true, appButtonsConsistent: true,
                    appEvidenceComplete: false, mappedButtonCount: 5) &&
                !TaskbarPanelLayout.ShouldAddLegacyStartAllBackBandObstacle(
                    legacyActive: true, bandValid: false, appButtonsConsistent: true,
                    appEvidenceComplete: true, mappedButtonCount: 5));
            // fix41: The StartAllBack task-list wrapper covers the free area and its MSAA
            // accHitTest is not implemented (returns fail). With complete mapped app buttons
            // the semantic placement already avoids every button, so the wrapper hit-test
            // must not reject a free slot. Incomplete evidence still runs the guard.
            Check("fix41 slot hit wrapper dilewati hanya bila tombol aplikasi lengkap",
                !TaskbarPanelLayout.ShouldRunAccessibleSlotHit(
                    appEvidenceComplete: true, mappedButtonCount: 5) &&
                !TaskbarPanelLayout.ShouldRunAccessibleSlotHit(
                    appEvidenceComplete: true, mappedButtonCount: 1) &&
                TaskbarPanelLayout.ShouldRunAccessibleSlotHit(
                    appEvidenceComplete: false, mappedButtonCount: 5) &&
                TaskbarPanelLayout.ShouldRunAccessibleSlotHit(
                    appEvidenceComplete: false, mappedButtonCount: 0) &&
                TaskbarPanelLayout.ShouldRunAccessibleSlotHit(
                    appEvidenceComplete: true, mappedButtonCount: 0));
            // fix41 reproduction of the reported unchecked "Centered task icons" layout:
            // Start/Search/Task view/Widgets occupy 0..380, mapped app buttons 382..632,
            // legacy wrapper band 382..1241 (not an obstacle when buttons are complete),
            // tray starts at 1241. The panel must land in the free gap before the tray.
            Rect[] reportedLeftRuns =
            [
                new(0, 0, 58, 48), new(58, 0, 226, 48), new(284, 0, 48, 48),
                new(332, 0, 48, 48), new(382, 0, 44, 48), new(426, 0, 44, 48),
                new(470, 0, 44, 48), new(514, 0, 44, 48), new(558, 0, 44, 48),
                new(602, 0, 30, 48)
            ];
            Rect[] reportedLeftButtons =
            [
                new(382, 0, 44, 48), new(426, 0, 44, 48), new(470, 0, 44, 48),
                new(514, 0, 44, 48), new(558, 0, 44, 48)
            ];
            var reportedLeftSlot = TaskbarSemanticLayout.FindAnchorPlacement(1440, 48, 1.0,
                reportedLeftRuns, centered: false, trayStart: 1241, reserveBreathingRoom: true,
                widgetsButton: new Rect(332, 0, 48, 48), knownAppButtons: reportedLeftButtons,
                appGroupAuthoritative: true);
            Check("fix41 ikon kiri StartAllBack: panel di celah bebas sebelum tray",
                reportedLeftSlot is { Compact: false, Vertical: false } reportedLeftShown &&
                reportedLeftShown.Bounds.Equals(new Rect(1093, 4, 144, 40)) &&
                !reportedLeftShown.Bounds.IntersectsWith(new Rect(332, 0, 48, 48)) &&
                reportedLeftRuns.All(run => !run.IntersectsWith(reportedLeftShown.Bounds)),
                reportedLeftSlot is { } reportedLeftResult
                    ? $"bounds={reportedLeftResult.Bounds}" : "slot=null");
            // fix41: At 125% DPI StartAllBack hides one pinned/leading app button from MSAA
            // (band 416..1555, mapped buttons start 479). The band prefix must stay occupied so
            // the panel still trusts the mapped trailing gap and lands before the tray/weather.
            Rect primaryBand125 = new(416, 0, 1139, 60);
            Rect[] primaryButtons125 =
            [
                new(479, 0, 63, 60), new(542, 0, 63, 60), new(605, 0, 63, 60),
                new(668, 0, 63, 60), new(731, 0, 63, 60)
            ];
            var primaryGaps125 = TaskbarPanelLayout.StartAllBackBandLeadingGaps(
                primaryBand125, primaryButtons125, vertical: false);
            Rect[] primaryRuns125 =
            [
                new(0, 0, 71, 60), new(71, 0, 283, 60), new(354, 0, 60, 60),
                new(479, 0, 63, 60), new(542, 0, 63, 60), new(605, 0, 63, 60),
                new(668, 0, 63, 60), new(731, 0, 63, 60)
            ];
            var primaryOccupancy125 = primaryRuns125.Concat(primaryGaps125).ToArray();
            var primarySlot125 = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                primaryOccupancy125, centered: false, trayStart: 1555, reserveBreathingRoom: true,
                widgetsButton: new Rect(1555, 0, 112, 60), knownAppButtons: primaryButtons125,
                appGroupAuthoritative: true);
            Check("fix41 DPI 125%: awalan pita tak terpetakan tetap terhalang, panel ke celah sebelum tray",
                primaryGaps125.Count == 1 &&
                primaryGaps125[0].Equals(new Rect(416, 0, 63, 60)) &&
                primarySlot125 is { Compact: false, Vertical: false } primaryShown125 &&
                primaryShown125.Bounds.Equals(new Rect(1370, 5, 180, 50)) &&
                primaryOccupancy125.All(run => !run.IntersectsWith(primaryShown125.Bounds)),
                primarySlot125 is { } primaryResult125 ? $"bounds={primaryResult125.Bounds}" : "slot=null");
            // fix41: Overloaded taskbar — app buttons fill the StartAllBack band right up to
            // the tray (with StartAllBack overflow arrows inside the band). No slot may appear
            // in either left-aligned or centered-separately mode.
            Rect overloadedBand = new(416, 0, 1097, 60);
            var overloadedButtons = new List<Rect>();
            for (int x = 416; x < 1513; x += 63)
                overloadedButtons.Add(new Rect(x, 0, Math.Min(63, 1513 - x), 60));
            Rect[] overloadedRuns =
            [
                new(0, 0, 71, 60), new(71, 0, 283, 60), new(354, 0, 60, 60),
                .. overloadedButtons
            ];
            var overloadedLeftSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                TaskbarPanelLayout.StartAllBackBandLeadingGaps(overloadedBand, overloadedButtons, false)
                    .Concat(overloadedRuns).ToArray(),
                centered: false, trayStart: 1513, reserveBreathingRoom: true,
                widgetsButton: new Rect(1513, 0, 154, 60), knownAppButtons: overloadedButtons,
                appGroupAuthoritative: true);
            var overloadedCenteredSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                TaskbarPanelLayout.StartAllBackBandLeadingGaps(overloadedBand, overloadedButtons, false)
                    .Concat(overloadedRuns).ToArray(),
                centered: true, trayStart: 1513, reserveBreathingRoom: true,
                centeredLeadingLimit: 416, widgetsButton: new Rect(1513, 0, 154, 60),
                knownAppButtons: overloadedButtons, appGroupAuthoritative: true);
            Check("fix41 taskbar overloaded: tidak ada slot yang muncul kembali",
                overloadedLeftSlot is null && overloadedCenteredSlot is null &&
                TaskbarPanelLayout.StartAllBackBandLeadingGaps(overloadedBand, overloadedButtons, false).Count == 0);
            // fix42: Native Windows 11 small taskbar (TaskbarSize=1 -> 32 px height at 100%,
            // 40 px at 125%) has no room for the normal/compact cross size. Placement must fall
            // back to a mini one-line horizontal slot or a mini vertical icon + HH:/MM:/SS slot.
            var miniHorizontal = TaskbarPanelLayout.FindPlacement(1440, 32, 1.0, [], null);
            var miniHorizontal125 = TaskbarPanelLayout.FindPlacement(1920, 40, 1.25, [], null);
            var miniVertical = TaskbarPanelLayout.FindPlacement(32, 1080, 1.0, [], null);
            static string ShowBounds(TaskbarPanelPlacement? p) => p is { } v
                ? $"{v.Bounds.Left:0},{v.Bounds.Top:0},{v.Bounds.Width:0},{v.Bounds.Height:0} mini={v.Mini} compact={v.Compact}"
                : "null";
            Check("fix42 taskbar kecil: slot mini horizontal dan vertikal",
                miniHorizontal is { Mini: true, Compact: false, Vertical: false } miniH &&
                miniH.Bounds.Equals(new Rect(1364, 4, 72, 24)) &&
                miniHorizontal125 is { Mini: true, Compact: false, Vertical: false } miniH125 &&
                miniH125.Bounds.Equals(new Rect(1825, 5, 90, 30)) &&
                miniVertical is { Mini: true, Compact: false, Vertical: true } miniV &&
                miniV.Bounds.Equals(new Rect(4, 4, 24, 72)),
                $"h={ShowBounds(miniHorizontal)} h125={ShowBounds(miniHorizontal125)} v={ShowBounds(miniVertical)}");
            Rect[] smallNativeRuns =
            [
                new(10, 0, 44, 32), new(501, 0, 220, 32), new(723, 0, 44, 32),
                new(767, 0, 145, 32)
            ];
            var smallNativeSlot = TaskbarSemanticLayout.FindAnchorPlacement(1440, 32, 1.0,
                smallNativeRuns, centered: true, trayStart: 1304, reserveBreathingRoom: true,
                centeredLeadingLimit: 529, widgetsButton: new Rect(10, 0, 44, 32));
            Check("fix42 taskbar native kecil: panel mini di celah leading sebelum Start",
                smallNativeSlot is { Mini: true, Compact: false, Vertical: false } smallShown &&
                smallShown.Bounds.Equals(new Rect(62, 4, 72, 24)) &&
                smallNativeRuns.All(run => !run.IntersectsWith(smallShown.Bounds)),
                smallNativeSlot is { } smallResult ? $"bounds={smallResult.Bounds}" : "slot=null");
            TaskbarPanelMetrics miniMetricsH = TaskbarPanelMetrics.For(false, false, mini: true);
            TaskbarPanelMetrics miniMetricsV = TaskbarPanelMetrics.For(true, true, mini: true);
            Check("fix42 metrik mini satu baris dan vertikal",
                miniMetricsH == new TaskbarPanelMetrics(14, 8, 10, 3, 1, 2) &&
                miniMetricsV == new TaskbarPanelMetrics(12, 6, 8, 1, 1, 1),
                $"h={miniMetricsH} v={miniMetricsV}");
            TaskbarPanelMetrics miniFitH = TaskbarPanelFit.Fit(false, false, 72, 24,
                prayerVisible: false, allowPrayerEllipsis: false, mini: true,
                measurePrayer: _ => new TaskbarTextSize(0, 0),
                measureCountdown: size => new TaskbarTextSize(size * 4.8, size * 1.3));
            TaskbarPanelMetrics miniFitV = TaskbarPanelFit.Fit(true, true, 24, 72,
                prayerVisible: false, allowPrayerEllipsis: false, mini: true,
                measurePrayer: _ => new TaskbarTextSize(0, 0),
                measureCountdown: size => new TaskbarTextSize(size * 2.2, size * 6.5));
            Check("fix42 metrik mini muat di slot kecil",
                miniFitH == miniMetricsH && miniFitV == miniMetricsV,
                $"fitH={miniFitH} fitV={miniFitV}");
            // fix42: Native Windows 11 taskbar also exposes TaskbandHWND to MSTaskSwWClass.
            // Legacy StartAllBack must be inferred from LegacyTaskbar or StartAllBack-only
            // window properties (TaskListRect/CenterShift), not TaskbandHWND alone.
            Check("fix42 taskbar native tidak dianggap legacy StartAllBack",
                !TaskbarPanelLayout.HasStartAllBackLegacyContext(legacyRegistry: false, hasStartAllBackProperty: false) &&
                TaskbarPanelLayout.HasStartAllBackLegacyContext(legacyRegistry: true, hasStartAllBackProperty: false) &&
                TaskbarPanelLayout.HasStartAllBackLegacyContext(legacyRegistry: false, hasStartAllBackProperty: true) &&
                TaskbarPanelLayout.HasStartAllBackLegacyContext(legacyRegistry: true, hasStartAllBackProperty: true));
            // fix35g: StartAllBack legacy rules derived from user reports 19:53, 19:58, and
            // 20:25. Mode comes from TaskbarCenterIcons (0 left, 1/2 centered); the app band is
            // [MSTaskList.Left .. MSTaskSw.Right] when the TaskListRect property is absent.
            Check("fix35g mode Start StartAllBack legacy dari TaskbarCenterIcons",
                TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(false, "start-rect", 0, true) ==
                    (false, "startallback-left") &&
                TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(true, "start-rect", 0, true) ==
                    (false, "startallback-left") &&
                TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(true, "start-rect", 1, true) ==
                    (true, "startallback-separately") &&
                TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(false, "start-rect", 2, true) ==
                    (true, "startallback-together") &&
                TaskbarSemanticLayout.ResolveStartAllBackLegacyStart(true, "start-rect", 2, false) ==
                    (true, "start-rect"));

            Rect sabHost = new(0, 1140, 1920, 60);
            Rect sabClient = new(0, 0, 1920, 60);
            Check("fix35g pita legacy dari MSTaskList.Left sampai MSTaskSw.Right",
                TaskbarPanelLayout.TryBuildStartAllBackBand(
                    new Rect(416, 0, 1081, 60), new Rect(416, 0, 1081, 60), sabClient, out Rect leftBand) &&
                leftBand.Equals(new Rect(416, 0, 1081, 60)) &&
                TaskbarPanelLayout.TryBuildStartAllBackBand(
                    new Rect(697, 0, 1372, 60), new Rect(416, 0, 1081, 60), sabClient, out Rect centeredBand) &&
                centeredBand.Equals(new Rect(697, 0, 800, 60)) &&
                TaskbarPanelLayout.TryBuildStartAllBackBand(
                    new Rect(0, 409, 56, 838), new Rect(0, 140, 56, 569),
                    new Rect(0, 0, 56, 900), out Rect verticalCenteredBand) &&
                verticalCenteredBand.Equals(new Rect(0, 409, 56, 300)) &&
                !TaskbarPanelLayout.TryBuildStartAllBackBand(
                    new Rect(1500, 0, 100, 60), new Rect(416, 0, 1081, 60), sabClient, out _) &&
                !TaskbarPanelLayout.TryBuildStartAllBackBand(
                    new Rect(416, 0, 1081, 60), Rect.Empty, sabClient, out _));

            Rect[] consistentButtons =
            [
                new(416, 0, 180, 60), new(602, 0, 210, 60),
                new(818, 0, 195, 60), new(1019, 0, 189, 60)
            ];
            Check("fix35g tombol aplikasi konsisten: mulai di tepi pita, di dalam, tanpa tumpang tindih",
                TaskbarPanelLayout.AreAppButtonsConsistent(consistentButtons,
                    new Rect(416, 0, 1081, 60), vertical: false, readCompleted: true) &&
                TaskbarPanelLayout.AreAppButtonsConsistent(
                    [new(500, 0, 180, 60), new(690, 0, 180, 60)],
                    new Rect(416, 0, 1081, 60), vertical: false, readCompleted: true) &&
                !TaskbarPanelLayout.AreAppButtonsConsistent(consistentButtons,
                    new Rect(416, 0, 1081, 60), vertical: false, readCompleted: false) &&
                !TaskbarPanelLayout.AreAppButtonsConsistent(
                    [new(416, 0, 180, 60), new(580, 0, 180, 60)],
                    new Rect(416, 0, 1081, 60), vertical: false, readCompleted: true) &&
                !TaskbarPanelLayout.AreAppButtonsConsistent(
                    [new(416, 0, 180, 60), new(700, 0, 900, 60)],
                    new Rect(416, 0, 1081, 60), vertical: false, readCompleted: true) &&
                !TaskbarPanelLayout.AreAppButtonsConsistent([], new Rect(416, 0, 1081, 60),
                    vertical: false, readCompleted: true));

            Check("fix35g klasifikasi accHitTest slot",
                TaskbarPanelLayout.ClassifyHitTestResult(0, 0) == "self" &&
                TaskbarPanelLayout.ClassifyHitTestResult(0, new object()) == "child" &&
                TaskbarPanelLayout.ClassifyHitTestResult(0, 1) == "child" &&
                TaskbarPanelLayout.ClassifyHitTestResult(0, null) == "fail" &&
                TaskbarPanelLayout.ClassifyHitTestResult(-1, null) == "fail" &&
                TaskbarPanelLayout.ShouldAcceptSlotHit("self") &&
                TaskbarPanelLayout.ShouldAcceptSlotHit("skip") &&
                !TaskbarPanelLayout.ShouldAcceptSlotHit("child") &&
                !TaskbarPanelLayout.ShouldAcceptSlotHit("fail"));

            Check("fix35g deteksi taskband legacy StartAllBack",
                TaskbarPanelLayout.IsStartAllBackLegacyActive(true, "MSTaskSwWClass", true, true) &&
                !TaskbarPanelLayout.IsStartAllBackLegacyActive(false, "MSTaskSwWClass", true, true) &&
                !TaskbarPanelLayout.IsStartAllBackLegacyActive(true, "MSTaskListWClass", true, true) &&
                !TaskbarPanelLayout.IsStartAllBackLegacyActive(true, "MSTaskSwWClass", false, true) &&
                !TaskbarPanelLayout.IsStartAllBackLegacyActive(true, "MSTaskSwWClass", true, false));
            Check("fix35g pita StartAllBack otoritatif sesuai mode dan bukti tombol",
                TaskbarPanelLayout.IsStartAllBackBandAuthoritative(true, true, true, false) &&
                TaskbarPanelLayout.IsStartAllBackBandAuthoritative(true, false, true, true) &&
                !TaskbarPanelLayout.IsStartAllBackBandAuthoritative(true, false, true, false) &&
                TaskbarPanelLayout.IsStartAllBackBandAuthoritative(false, false, true, false) &&
                !TaskbarPanelLayout.IsStartAllBackBandAuthoritative(false, false, false, true));

            Rect[] legacyCentered =
            [
                new(416, 0, 1081, 60), new(1497, 0, 112, 60)
            ];
            var legacyCenteredSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                legacyCentered, centered: true, trayStart: 1497,
                widgetsButton: new Rect(1497, 0, 112, 60), appGroupAuthoritative: true,
                centeredLeadingLimit: 416);
            Check("fix35g StartAllBack tengah penuh: panel tetap di pojok kiri sebelum Start",
                legacyCenteredSlot is { Compact: false } legacyCenteredShown &&
                legacyCenteredShown.Bounds.Equals(new Rect(5, 5, 180, 50)),
                legacyCenteredSlot is { } legacyCenteredResult
                    ? $"bounds={legacyCenteredResult.Bounds}" : "slot=null");

            Rect[] legacyCenteredCorner =
            [
                new(0, 0, 1497, 60), new(1497, 0, 112, 60)
            ];
            var legacyCenteredCornerSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                legacyCenteredCorner, centered: true, trayStart: 1497,
                widgetsButton: new Rect(1497, 0, 112, 60), appGroupAuthoritative: true,
                centeredLeadingLimit: 0);
            Check("fix35g StartAllBack tengah penuh sampai pojok kiri -> sembunyi",
                legacyCenteredCornerSlot is null,
                legacyCenteredCornerSlot is { } legacyCornerShown
                    ? $"bounds={legacyCornerShown.Bounds}" : "slot=null");

            Rect[] legacyLeftFour =
            [
                new(0, 0, 71, 60), new(71, 0, 283, 60), new(354, 0, 60, 60),
                .. consistentButtons, new(1497, 0, 112, 60)
            ];
            var legacyLeftSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                legacyLeftFour, centered: false, trayStart: 1497,
                widgetsButton: new Rect(1497, 0, 112, 60), knownAppButtons: consistentButtons);
            Check("fix35g StartAllBack kiri: tombol 416..1208 -> panel di 1312",
                legacyLeftSlot is { Compact: false } legacyLeftShown &&
                legacyLeftShown.Bounds.Equals(new Rect(1312, 5, 180, 50)),
                legacyLeftSlot is { } legacyLeftResult ? $"bounds={legacyLeftResult.Bounds}" : "slot=null");

            Check("fix35g log StartAllBack memuat sumbu dan bukti",
                TaskbarPanelLayout.FormatStartAllBackTokens(
                    legacyActive: true, centerIconsMode: 0, centered: false,
                    winAl: 0, widget: new Rect(1497, 0, 112, 60), searchPresent: true,
                    taskViewPresent: true, vertical: false, band: new Rect(416, 0, 1081, 60),
                    buttonsConsistent: false, slotHit: "fail").Contains("sabStart=left") &&
                TaskbarPanelLayout.FormatStartAllBackTokens(
                    legacyActive: true, centerIconsMode: 0, centered: false,
                    winAl: 0, widget: new Rect(1497, 0, 112, 60), searchPresent: true,
                    taskViewPresent: true, vertical: false, band: new Rect(416, 0, 1081, 60),
                    buttonsConsistent: false, slotHit: "fail").Contains("slotHit=fail") &&
                TaskbarPanelLayout.FormatStartAllBackTokens(
                    legacyActive: true, centerIconsMode: 2, centered: true,
                    winAl: 0, widget: new Rect(0, 0, 112, 60), searchPresent: true,
                    taskViewPresent: false, vertical: false, band: new Rect(411, 0, 1086, 60),
                    buttonsConsistent: true, slotHit: "skip").Contains("sabStart=center(startallback-together)"));

            // fix35f: native Windows 11 overflow button ("...") is a semantic obstacle. A full
            // centered taskbar keeps Start in place and collapses excess apps into the overflow
            // button on the trailing side, so the panel still fits in the reserved leading gap
            // after the widgets button. A full left-aligned taskbar puts the overflow button
            // immediately before the widgets button, leaving no room to anchor there.
            Check("fix35f overflow native dikenali dari identitas UIA",
                TaskbarPanelLayout.IsOverflowButtonElement("OverflowButton", null, null) &&
                TaskbarPanelLayout.IsOverflowButtonElement(null, "Taskbar.OverflowButton", null) &&
                TaskbarPanelLayout.IsOverflowButtonElement(null, null, "...") &&
                TaskbarPanelLayout.IsOverflowButtonElement(null, null, "…") &&
                !TaskbarPanelLayout.IsOverflowButtonElement("Appid:foo", "Taskbar.TaskListButton", "App") &&
                !TaskbarPanelLayout.IsOverflowButtonElement("WidgetsButton", "Taskbar.WidgetsButton", "Widgets"));

            Check("fix35f token log overflow memakai sumbu taskbar",
                TaskbarPanelLayout.FormatOverflowToken(false, new Rect(1375, 0, 55, 60)) == "1375,1430" &&
                TaskbarPanelLayout.FormatOverflowToken(true, new Rect(0, 1200, 60, 70)) == "1200,1270" &&
                TaskbarPanelLayout.FormatOverflowToken(false, Rect.Empty) == "none" &&
                TaskbarPanelLayout.FormatOverflowToken(true, Rect.Empty) == "none");
            Rect[] centeredOverflowNative =
            [
                new(0, 0, 112, 60), new(500, 0, 56, 60), new(558, 0, 236, 60),
                new(796, 0, 48, 60), new(850, 0, 400, 60), new(1254, 0, 116, 60),
                new(1375, 0, 55, 60)
            ];
            var centeredOverflowSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                centeredOverflowNative, centered: true, trayStart: 1497,
                centeredLeadingLimit: 500, widgetsButton: new Rect(0, 0, 112, 60));
            Check("fix35f native tengah penuh + overflow tetap menempatkan panel setelah widget",
                centeredOverflowSlot is { Compact: false } centeredOverflowShown &&
                centeredOverflowShown.Bounds.Left == 117 &&
                centeredOverflowShown.Bounds.Top == 5 &&
                centeredOverflowNative.All(o => !o.IntersectsWith(centeredOverflowShown.Bounds)),
                centeredOverflowSlot is { } centeredOverflowResult
                    ? $"bounds={centeredOverflowResult.Bounds}" : "slot=null");

            Rect[] leftOverflowNative =
            [
                new(0, 0, 66, 60), new(66, 0, 236, 60), new(302, 0, 48, 60),
                new(410, 0, 900, 60), new(1380, 0, 55, 60), new(1497, 0, 112, 60)
            ];
            var leftOverflowSlot = TaskbarSemanticLayout.FindAnchorPlacement(1920, 60, 1.25,
                leftOverflowNative, centered: false, trayStart: 1497,
                widgetsButton: new Rect(1497, 0, 112, 60),
                knownAppButtons: [new Rect(410, 0, 900, 60), new Rect(1380, 0, 55, 60)]);
            Check("fix35f native kiri penuh + overflow tidak menimpa tombol overflow/widget",
                leftOverflowSlot is null,
                leftOverflowSlot is { } leftOverflowShown ? $"bounds={leftOverflowShown.Bounds}" : "slot=null");

            // fix35h: Start, Search, Task View, Resume, systray overflow ("show more"), and
            // native context menus are shell overlays/flyouts, not taskbar fullness. Their
            // transient UIA noise (out-of-band elements, missing Start, timeout) must keep a
            // verified slot while host geometry and native windows stay unchanged. Real full
            // taskbar evidence still hides; an actual geometry/fingerprint change still hides.
            Check("fix35h kelas flyout shell dikenali tanpa piksel",
                TaskbarPanelLayout.IsShellOverlayClass("TopLevelWindowForOverflowXamlIsland") &&
                TaskbarPanelLayout.IsShellOverlayClass("NotifyIconOverflowWindow") &&
                TaskbarPanelLayout.IsShellOverlayClass("Xaml_WindowedPopupClass") &&
                TaskbarPanelLayout.IsShellOverlayClass("Windows.UI.Core.CoreWindow") &&
                TaskbarPanelLayout.IsShellOverlayClass("MultitaskingViewFrame") &&
                TaskbarPanelLayout.IsShellOverlayClass("DV2ControlHost") &&
                TaskbarPanelLayout.IsShellOverlayClass("#32768") &&
                !TaskbarPanelLayout.IsShellOverlayClass("Shell_TrayWnd") &&
                !TaskbarPanelLayout.IsShellOverlayClass("Shell_SecondaryTrayWnd") &&
                !TaskbarPanelLayout.IsShellOverlayClass("CabinetWClass") &&
                !TaskbarPanelLayout.IsShellOverlayClass("ApplicationFrameWindow") &&
                !TaskbarPanelLayout.IsShellOverlayClass("Progman") &&
                !TaskbarPanelLayout.IsShellOverlayClass("tooltips_class32"));

            Check("fix35h klasifikasi jendela overlay shell memakai proses dan judul",
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "TopLevelWindowForOverflowXamlIsland", "", "explorer", true) == "overflow" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "NotifyIconOverflowWindow", "", "explorer", true) == "overflow" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "Windows.UI.Core.CoreWindow", "Start", "StartMenuExperienceHost", false) == "start" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "Windows.UI.Core.CoreWindow", "Search", "SearchHost", false) == "search" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "MultitaskingViewFrame", "Task View", "explorer", true) == "taskview" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "#32768", "", "explorer", true) == "menu" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "Xaml_WindowedPopupClass", "", "explorer", true) == "xaml-popup" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "CabinetWClass", "Download", "explorer", true) == "" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "Windows.UI.Core.CoreWindow", "Calculator", "ApplicationFrameHost", false) == "" &&
                TaskbarPanelLayout.ClassifyShellOverlayWindow(
                    "Windows.UI.Core.CoreWindow", "Start", "SomeApp", false) == "");

            Check("fix35h bukti UIA di luar pita menandai overlay terbuka",
                TaskbarPanelLayout.HasUiaOverlayEvidence(true, outOfBandCount: 4, menuOpen: false) &&
                TaskbarPanelLayout.HasUiaOverlayEvidence(true, outOfBandCount: 0, menuOpen: true) &&
                !TaskbarPanelLayout.HasUiaOverlayEvidence(false, outOfBandCount: 4, menuOpen: true) &&
                !TaskbarPanelLayout.HasUiaOverlayEvidence(true, outOfBandCount: 0, menuOpen: false));

            Check("fix35h snapshot overlay menahan panel lewat kebijakan sama",
                new TaskbarPanelSnapshot(IntPtr.Zero, new Rect(0, 0, 1920, 60), 96, null, "")
                    { ShellOverlayOpen = true }.OverlayOpen &&
                !new TaskbarPanelSnapshot(IntPtr.Zero, new Rect(0, 0, 1920, 60), 96, null, "").OverlayOpen &&
                TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(true, true, true, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(true, true, false, true) &&
                !TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(true, true, true, false) &&
                !TaskbarPanelPolicy.ShouldRetainWhileOverlayOpen(false, true, true, true));

            Check("fix35h bukti tidak lengkap menahan slot hanya jika geometri dan sidik jari tetap",
                TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, 77, 77) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(true, true, true, 77, 77) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, false, true, 77, 77) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, false, 77, 77) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, 77, 78) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, null, 0));

            Check("fix35h retensi bukti tidak lengkap dibatasi waktu",
                TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, 77, 77,
                    retentionElapsedMs: 3000) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, 77, 77,
                    retentionElapsedMs: 3001) &&
                !TaskbarFreshnessPolicy.ShouldRetainOnIncompleteEvidence(false, true, true, 77, 77,
                    retentionElapsedMs: -1));

        }

        Console.WriteLine($"{passed}/{passed + failed} placement checks passed (no windows created).");
        return failed == 0 ? 0 : 1;
    }
    private static IEnumerable<(double Scale, int Thickness, bool Compact)> Cases(bool vertical)
    {
        _ = vertical;
        // Normal fits at 60/70 px @125% and 48/64/80 px @96%; compact is exercised on the same bands.
        foreach (int thickness in new[] { 60, 70 })
            yield return (1.25, thickness, false);
        foreach (int thickness in new[] { 48, 64, 80 })
            yield return (1.0, thickness, false);
        yield return (1.25, 48, true);
        yield return (1.25, 50, true);
        foreach (int thickness in new[] { 60, 70 })
            yield return (1.25, thickness, true);
        foreach (int thickness in new[] { 48, 64, 80 })
            yield return (1.0, thickness, true);
    }

    private static IEnumerable<(bool Vertical, bool Compact, double Across, double Along)> FitCases()
    {
        foreach (double across in new[] { 40d, 48, 56, 72, 80 })
            yield return (true, false, across, 88);
        foreach (double across in new[] { 32d, 40, 48, 56 })
            yield return (true, true, across, 64);
        foreach (double across in new[] { 40d, 48, 56, 72, 80 })
            yield return (false, false, across, 144);
        foreach (double across in new[] { 32d, 40, 48, 56 })
            yield return (false, true, across, 104);
    }

    private static long PackTaskListRect(int left, int top, int right, int bottom) =>
        ((long)left & 0xFFFFL) << 48 | ((long)top & 0xFFFFL) << 32 |
        ((long)right & 0xFFFFL) << 16 | ((long)bottom & 0xFFFFL);

    private static double ExpectedAcross(double thickness, double scale, bool compact)
    {
        double gap = Math.Ceiling(4 * scale);
        double minimum = Math.Ceiling((compact ? 32 : 40) * scale);
        double maximum = Math.Ceiling(MaxAcrossDip * scale);
        return Math.Clamp(thickness - 2 * gap, minimum, maximum);
    }

    private static Rect[] CompactOccupancy(bool vertical, double length, double thickness, double scale)
    {
        double gap = Math.Ceiling(4 * scale);
        double compactAlong = Math.Ceiling((vertical ? 64 : 104) * scale);
        double block = Math.Ceiling(40 * scale);
        double before = block + gap;
        double rightStart = before + compactAlong + gap;
        return vertical
            ? [new Rect(0, 0, thickness, block), new Rect(0, rightStart, thickness, length - rightStart)]
            : [new Rect(0, 0, block, thickness), new Rect(rightStart, 0, length - rightStart, thickness)];
    }
}
