extern alias ProductUi;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>WPF smoke test for the selective lock-screen history cleanup dialog.</summary>
internal static class Program
{
    /// <summary>Binding flags used for reflection access to non-public members.</summary>
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>Collected check failures for the final report.</summary>
    private static readonly List<string> Failures = [];
    /// <summary>Minimal valid 1x1 PNG used for synthetic slot previews.</summary>
    private const string PngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    /// <summary>Runs the dialog smoke suite; returns 0 on success, 1 on failure.</summary>
    /// <returns>Process exit code.</returns>
    [STAThread]
    private static int Main()
    {
        string scratch = Path.Combine(Path.GetTempPath(),
            "AyoJamaahLockScreenDialogSmoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        Application? application = null;
        try
        {
            application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Assembly ui = typeof(ProductUi::PrayerAutomation.UI.App).Assembly;
            Type themeType = ui.GetType("PrayerAutomation.UI.ThemeManager", true)!;
            themeType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, [application, "light"]);

            RunCase(ui, scratch, 7, expectedCells: 8, expectedRows: 1, brokenPreview: false, testSelection: true);
            RunCase(ui, scratch, 8, expectedCells: 8, expectedRows: 1, brokenPreview: false, testSelection: false);
            RunCase(ui, scratch, 9, expectedCells: 16, expectedRows: 2, brokenPreview: false, testSelection: false);
            RunCase(ui, scratch, 2, expectedCells: 8, expectedRows: 1, brokenPreview: true, testSelection: false);
        }
        catch (Exception ex)
        {
            Failures.Add("Unhandled: " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
        }
        finally
        {
            application?.Shutdown();
            try { Directory.Delete(scratch, recursive: true); } catch (Exception) { }
        }

        if (Failures.Count == 0)
        {
            Console.WriteLine("PASS: dialog riwayat lock screen (label dan konfirmasi Slot Z, grid 8 kolom, pilihan, preview, tanpa scroll horizontal).");
            return 0;
        }
        foreach (string failure in Failures) Console.WriteLine("FAIL: " + failure);
        return 1;
    }

    /// <summary>Builds synthetic slots, opens the real dialog, and verifies layout and selection behavior.</summary>
    private static void RunCase(Assembly ui, string scratch, int slotCount, int expectedCells, int expectedRows,
        bool brokenPreview, bool testSelection)
    {
        Type slotType = ui.GetType("PrayerAutomation.UI.LockScreenHistorySlot", true)!;
        Type fileType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryFile", true)!;
        ConstructorInfo slotConstructor = slotType.GetConstructors(Members)
            .Single(constructor => constructor.GetParameters().Length == 5);
        IList slots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(slotType))!;
        string caseDirectory = Path.Combine(scratch, "slots-" + slotCount + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(caseDirectory);
        for (int i = 0; i < slotCount; i++)
        {
            string slotName = "LockScreen_" + (i == slotCount - 1 ? 'Z' : (char)('A' + i));
            string slotDirectory = Path.Combine(caseDirectory, slotName);
            Directory.CreateDirectory(slotDirectory);
            string path = Path.Combine(slotDirectory, i == 0 ? "LockScreen___0194_0194.jpg" : "LockScreen.jpg");
            if (brokenPreview && i == slotCount - 1) File.WriteAllText(path, "bukan gambar");
            else File.WriteAllBytes(path, Convert.FromBase64String(PngBase64));
            string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            Array files = Array.CreateInstance(fileType, 1);
            files.SetValue(Activator.CreateInstance(fileType, Members, null, [path, hash, File.GetLastWriteTimeUtc(path)], null)!, 0);
            slots.Add(slotConstructor.Invoke([slotName, path, hash, DateTimeOffset.UtcNow, files]));
        }

        Type dialogType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryCleanupWindow", true)!;
        Window dialog = (Window)Activator.CreateInstance(dialogType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [slots], null)!;
        try
        {
            dialog.ShowInTaskbar = false;
            dialog.ShowActivated = false;
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -3000;
            dialog.Top = -3000;
            dialog.Opacity = 0;
            dialog.Show();
            Pump();

            ListBox list = dialog.FindName("SlotsList") as ListBox
                ?? throw new InvalidOperationException("SlotsList tidak ditemukan.");
            Check(list.Items.Count == expectedCells,
                $"Kasus {slotCount} slot: jumlah sel {list.Items.Count}, seharusnya {expectedCells}.");
            Check(list.SelectionMode == SelectionMode.Multiple,
                $"Kasus {slotCount} slot: SelectionMode harus Multiple.");
            Check(list.Items.Cast<object>().Count(item => IsPlaceholder(item)) == expectedCells - slotCount,
                $"Kasus {slotCount} slot: jumlah sel kosong tidak sesuai.");

            dialog.UpdateLayout();
            Pump();

            UniformGrid panel = Descendants(list).OfType<UniformGrid>().FirstOrDefault()
                ?? throw new InvalidOperationException("UniformGrid tidak ditemukan.");
            Check(panel.Columns == 8, $"Kasus {slotCount} slot: kolom grid {panel.Columns}, seharusnya 8.");
            // Rows=0 means automatic layout; inspect the arranged row positions instead.
            int renderedRows = panel.Children.Cast<UIElement>()
                .Select(child => Math.Round(child.TranslatePoint(new Point(), panel).Y, 1)).Distinct().Count();
            Check(renderedRows == expectedRows,
                $"Kasus {slotCount} slot: baris grid ter-render {renderedRows}, seharusnya {expectedRows}.");
            Check(panel.Children.Count == expectedCells,
                $"Kasus {slotCount} slot: child grid {panel.Children.Count}, seharusnya {expectedCells}.");

            ScrollViewer scroll = Descendants(list).OfType<ScrollViewer>().FirstOrDefault()
                ?? throw new InvalidOperationException("ScrollViewer tidak ditemukan.");
            Check(scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled,
                $"Kasus {slotCount} slot: scroll horizontal harus Disabled.");
            Check(scroll.ComputedHorizontalScrollBarVisibility == Visibility.Collapsed,
                $"Kasus {slotCount} slot: scroll horizontal masih terlihat.");
            Check(scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto,
                $"Kasus {slotCount} slot: scroll vertikal harus Auto.");

            object firstItem = list.Items[0];
            BitmapImage? preview = firstItem.GetType().GetProperty("Preview", Members)!.GetValue(firstItem) as BitmapImage;
            Check(preview is not null, $"Kasus {slotCount} slot: preview slot pertama kosong.");
            Check(Descendants(list).OfType<Image>().Any(image => image.Source is BitmapImage),
                $"Kasus {slotCount} slot: tidak ada gambar pratinjau yang terpasang lewat binding.");
            Check(Descendants(list).OfType<TextBlock>().Any(text => text.Text == "Slot A"),
                $"Kasus {slotCount} slot: kartu pertama tidak menampilkan label \"Slot A\".");
            TextBlock zLabel = Descendants(list).OfType<TextBlock>().Single(text => text.Text == "Slot Z (cadangan Windows)");
            var fullLabel = new FormattedText(zLabel.Text, CultureInfo.CurrentUICulture, zLabel.FlowDirection,
                new Typeface(zLabel.FontFamily, zLabel.FontStyle, zLabel.FontWeight, zLabel.FontStretch),
                zLabel.FontSize, zLabel.Foreground, VisualTreeHelper.GetDpi(zLabel).PixelsPerDip)
            {
                MaxTextWidth = zLabel.ActualWidth
            };
            Check(zLabel.TextTrimming == TextTrimming.None && zLabel.ActualHeight >= fullLabel.Height - 1,
                $"Kasus {slotCount} slot: label Slot Z harus menyediakan ruang untuk seluruh tulisan dalam kurung.");
            Check(!File.Exists(Path.Combine(caseDirectory, "LockScreen_A", "LockScreen.jpg")),
                "Preview slot pertama harus benar-benar memakai varian tanpa master.");
            ListBoxItem? firstCard = list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
            Check(firstCard is not null, $"Kasus {slotCount} slot: kartu pertama belum direalisasikan.");
            if (firstCard is not null)
            {
                firstCard.ApplyTemplate();
                firstCard.UpdateLayout();
                Image? previewImage = Descendants(firstCard).OfType<Image>()
                    .FirstOrDefault(image => image.Source is BitmapImage);
                CheckBox? indicator = Descendants(firstCard).OfType<CheckBox>().FirstOrDefault();
                TextBlock? slotLabel = Descendants(firstCard).OfType<TextBlock>()
                    .FirstOrDefault(text => text.Text == "Slot A");
                Check(previewImage is not null && indicator is not null && slotLabel is not null,
                    $"Kasus {slotCount} slot: gambar, checkbox, dan label Slot A harus ada di kartu pertama.");
                if (previewImage is not null && indicator is not null && slotLabel is not null)
                {
                    // UniformToFill may exceed the clipped preview viewport for a 1x1 fixture.
                    Border previewViewport = Descendants(firstCard).OfType<Border>().Single(border => border.ClipToBounds);
                    Rect imageBounds = previewViewport.TransformToAncestor(firstCard)
                        .TransformBounds(new Rect(previewViewport.RenderSize));
                    Rect checkBounds = indicator.TransformToAncestor(firstCard)
                        .TransformBounds(new Rect(indicator.RenderSize));
                    Rect labelBounds = slotLabel.TransformToAncestor(firstCard)
                        .TransformBounds(new Rect(slotLabel.RenderSize));
                    Check(!checkBounds.IntersectsWith(imageBounds) && checkBounds.Top >= imageBounds.Bottom - 0.5,
                        $"Kasus {slotCount} slot: checkbox tidak boleh menutupi thumbnail.");
                    Check(checkBounds.Left <= firstCard.ActualWidth * 0.25,
                        $"Kasus {slotCount} slot: checkbox harus di sisi kiri baris label.");
                    double cardCenter = firstCard.ActualWidth / 2;
                    double labelCenter = labelBounds.Left + labelBounds.Width / 2;
                    Check(Math.Abs(labelCenter - cardCenter) <= 2,
                        $"Kasus {slotCount} slot: label Slot A harus tetap di tengah kartu.");
                    Check(!indicator.IsHitTestVisible && !indicator.Focusable,
                        $"Kasus {slotCount} slot: checkbox hanya indikator, bukan target klik.");
                }
            }
            if (brokenPreview)
            {
                object brokenItem = list.Items[slotCount - 1];
                BitmapImage? broken = brokenItem.GetType().GetProperty("Preview", Members)!.GetValue(brokenItem) as BitmapImage;
                Check(broken is null, "Preview berkas rusak harus kosong agar placeholder terlihat.");
                Check(Descendants(list).OfType<TextBlock>()
                        .Any(text => text.Text == "Pratinjau tidak tersedia" && text.IsVisible),
                    "Pratinjau rusak harus menampilkan teks \"Pratinjau tidak tersedia\".");
            }

            if (expectedCells > slotCount)
            {
                ListBoxItem placeholder = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(slotCount);
                Check(!placeholder.IsHitTestVisible && !placeholder.Focusable,
                    $"Kasus {slotCount} slot: sel kosong tidak boleh bisa dipilih.");
            }

            Check(firstItem.GetType().GetProperty("IsPlaceholder", Members)!.GetValue(firstItem) is false,
                "Slot nyata tidak boleh ditandai sebagai sel kosong.");

            Button? deleteButton = dialog.FindName("DeleteButton") as Button;
            Check(deleteButton is not null, "Tombol DeleteButton tidak ditemukan.");
            if (deleteButton is not null)
            {
                Check(!deleteButton.IsEnabled, "Tombol hapus harus mati sebelum ada pilihan.");
                Check(deleteButton.Content?.ToString()?.Contains("Hapus", StringComparison.Ordinal) == true,
                    "Tombol hapus harus berlabel Hapus.");
            }

            if (testSelection)
            {
                list.SelectedItems.Add(list.Items[0]);
                list.SelectedItems.Add(list.Items[1]);
                Pump();
                Check(Descendants(list).OfType<CheckBox>().FirstOrDefault() is { IsChecked: true },
                    "Indikator checkbox kartu terpilih harus tercentang.");
                Check(deleteButton is { IsEnabled: true },
                    "Tombol hapus harus aktif setelah dua kartu dipilih.");
                Check(deleteButton?.Content?.ToString()?.Contains("(2)", StringComparison.Ordinal) == true,
                    "Label tombol hapus harus memuat jumlah pilihan.");
                MethodInfo? collect = dialogType.GetMethod("CollectSelectedSlotNames", Members);
                Check(collect is not null, "CollectSelectedSlotNames tidak ditemukan.");
                if (collect?.Invoke(dialog, null) is IReadOnlyList<string> selected)
                {
                    Check(selected.Count == 2 && selected.Contains("LockScreen_A") && selected.Contains("LockScreen_B"),
                        "Pilihan yang dikembalikan harus berisi tepat dua slot nyata.");
                }

                list.SelectedItems.Clear();
                Pump();
                Check(deleteButton is { IsEnabled: false },
                    "Tombol hapus harus mati lagi setelah pilihan dikosongkan.");
            }
        }
        finally
        {
            dialog.Close();
            Pump();
        }
        if (testSelection) VerifySlotZConfirmation(dialogType, slots, slotCount - 1);
    }

    private static void VerifySlotZConfirmation(Type dialogType, IList slots, int slotZIndex)
    {
        var dialog = (Window)Activator.CreateInstance(dialogType, Members, null, [slots], null)!;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -3000;
        dialog.Top = -3000;
        dialog.Opacity = 0;
        var list = (ListBox)dialog.FindName("SlotsList");
        var delete = (Button)dialog.FindName("DeleteButton");
        var selection = dialogType.GetProperty("SelectedSlots", Members)!;
        dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            list.SelectedItems.Add(list.Items[0]);
            list.SelectedItems.Add(list.Items[slotZIndex]);
            ClickDelete(false);
            Check(dialog.IsVisible && list.SelectedItems.Count == 2 &&
                selection.GetValue(dialog) is IReadOnlyList<string> { Count: 0 },
                "Membatalkan peringatan Slot Z harus mempertahankan pilihan tanpa menghapus apa pun.");
            if (dialog.IsVisible) ClickDelete(true);
            if (dialog.IsVisible) dialog.Close();
        }));
        Check(dialog.ShowDialog() == true && selection.GetValue(dialog) is IReadOnlyList<string> selected &&
            selected.SequenceEqual(["LockScreen_A", "LockScreen_Z"]),
            "Setelah peringatan disetujui, penghapusan harus menerima semua slot yang dipilih.");

        void ClickDelete(bool accept)
        {
            DispatcherOperation closeWarning = dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                Window? warning = dialog.OwnedWindows.Cast<Window>().SingleOrDefault(window => window.IsVisible);
                Check(warning is not null, "Hapus dengan Slot Z terpilih harus membuka peringatan.");
                if (warning is null) return;
                var message = (TextBlock)warning.FindName("MessageText");
                Check(message.Text.Contains("gambar cadangan") && message.Text.Contains("PIN atau kata sandi") &&
                    warning.FindName("CancelButton") is Button { IsDefault: true },
                    "Peringatan harus menjelaskan gambar cadangan dan layar PIN; Batal menjadi pilihan bawaan.");
                warning.DialogResult = accept;
            }));
            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (closeWarning.Abort()) Check(false, "Konfirmasi Slot Z harus muncul sebelum dialog riwayat ditutup.");
        }
    }

    /// <summary>Returns true when the item is a padding cell.</summary>
    private static bool IsPlaceholder(object item) =>
        item.GetType().GetProperty("IsPlaceholder", Members)!.GetValue(item) is true;

    /// <summary>Records a failure message when the condition does not hold.</summary>
    private static void Check(bool condition, string failure)
    {
        if (!condition) Failures.Add(failure);
    }

    /// <summary>Pumps the dispatcher at ContextIdle priority.</summary>
    private static void Pump() =>
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));

    /// <summary>Enumerates a dependency object and its descendants depth-first.</summary>
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }
}
