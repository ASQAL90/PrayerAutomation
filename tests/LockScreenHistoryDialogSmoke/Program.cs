extern alias ProductUi;

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Xml.Linq;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>WPF smoke test for the fixed ten-cell lock-screen history dialog.</summary>
internal static class Program
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<string> Failures = [];
    private const string PngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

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
            LoadProductStyles(application);
            Type themeType = ui.GetType("PrayerAutomation.UI.ThemeManager", true)!;
            themeType.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, [application, "light"]);

            RunFixedLayoutCase(ui, scratch);
            RunActiveBadgeCase(ui, scratch);
            RunAllEmptyCase(ui, scratch);
            RunSlotZConfirmation(ui, scratch);
            RunActiveSlotConfirmation(ui, scratch);
            RunGuidedRepairLayoutCase();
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
            Console.WriteLine("PASS: dialog riwayat lock screen 10 sel tetap, A-G satu baris, O/P/Z sejajar, slot kebijakan dan layar PIN terlindungi.");
            return 0;
        }
        foreach (string failure in Failures) Console.WriteLine("FAIL: " + failure);
        return 1;
    }

    /// <summary>Loads the production App.xaml resource dictionary without constructing the x:Class App startup logic.</summary>
    /// <param name="application">Application host to receive the resources.</param>
    private static void LoadProductStyles(Application application)
    {
        XDocument document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "App.xaml"));
        XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XElement resources = document.Root!.Element(p + "Application.Resources")!;
        var dictionary = new XElement(p + "ResourceDictionary",
            document.Root!.Attributes().Where(attribute => attribute.IsNamespaceDeclaration),
            resources.Elements().Select(element => new XElement(element)));
        dictionary.SetAttributeValue(XNamespace.Xmlns + "local", "clr-namespace:PrayerAutomation.UI;assembly=AyoJamaah");
        application.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(dictionary.ToString());
    }

    private static void RunFixedLayoutCase(Assembly ui, string scratch)
    {
        (object view, Window dialog, IList cells) = OpenDialog(ui, scratch, withPolicy: true, withUnknown: true);
        try
        {
            dialog.UpdateLayout();
            Pump();

            Check(dialog.ResizeMode == ResizeMode.NoResize, "Jendela harus tetap (NoResize).");
            Check(!Descendants(dialog).OfType<ScrollViewer>().Any(), "Jendela tidak boleh memakai scrollbar.");

            var history = (ItemsControl)dialog.FindName("HistoryList");
            var active = (ItemsControl)dialog.FindName("ActiveList");
            var policy = (ItemsControl)dialog.FindName("PolicyList");
            var secure = (ItemsControl)dialog.FindName("SecureList");
            Check(history.Items.Count == 7, "Baris riwayat harus berisi tepat 7 sel A sampai G.");
            Check(active.Items.Count == 1 && policy.Items.Count == 1 && secure.Items.Count == 1,
                "O, P, dan Z masing-masing harus tetap tampil sebagai satu sel.");
            Check(cells.Count == 10, "Total sel harus 10.");

            string letters = string.Concat(cells.Cast<object>().Select(item => Prop<string>(item, "Letter")));
            Check(letters == "ABCDEFGOPZ", "Urutan sel harus A-G lalu O, P, Z; ditemukan " + letters + ".");

            var historyCount = (TextBlock)dialog.FindName("HistoryCountText");
            Check(historyCount.Text == "2 dari 7 terisi", "Jumlah riwayat terisi harus 2 dari 7, ditemukan " + historyCount.Text + ".");

            object cellG = cells.Cast<object>().Single(item => Prop<string>(item, "Letter") == "G");
            Check(Prop<bool>(cellG, "IsEmpty") && !Prop<bool>(cellG, "CanDelete"),
                "Slot G yang kosong harus tetap tampil dan tidak bisa dihapus.");
            var unknownSlots = (IReadOnlyList<string>)view.GetType().GetProperty("UnknownSlots", Members)!
                .GetValue(view)!;
            Check(unknownSlots.SequenceEqual(["LockScreen_Q"]),
                "Slot Q yang tidak dikenal harus dicatat di daftar read-only, bukan di sepuluh sel tetap.");

            var unknownText = (TextBlock)dialog.FindName("UnknownSlotsText");
            Check(unknownText.Visibility == Visibility.Visible && unknownText.Text.Contains("LockScreen_Q"),
                "Slot tak dikenal harus disebut di catatan read-only.");

            List<ToggleButton> activeToggles = Descendants(active).OfType<ToggleButton>().ToList();
            List<ToggleButton> policyToggles = Descendants(policy).OfType<ToggleButton>().ToList();
            List<ToggleButton> secureToggles = Descendants(secure).OfType<ToggleButton>().ToList();
            Check(activeToggles.Count == 1 && policyToggles.Count == 1 && secureToggles.Count == 1,
                "O, P, dan Z harus benar-benar dirender sebagai satu kartu.");
            if (activeToggles.Count == 1 && policyToggles.Count == 1 && secureToggles.Count == 1)
            {
                double activeY = activeToggles[0].TranslatePoint(new Point(0, 0), dialog).Y;
                double policyY = policyToggles[0].TranslatePoint(new Point(0, 0), dialog).Y;
                double secureY = secureToggles[0].TranslatePoint(new Point(0, 0), dialog).Y;
                Check(Math.Abs(activeY - policyY) < 1 && Math.Abs(policyY - secureY) < 1,
                    $"Kartu O, P, Z harus sejajar: O={activeY:0.0}, P={policyY:0.0}, Z={secureY:0.0}.");
                Check(!policyToggles[0].IsEnabled, "Slot P tidak boleh bisa dipilih atau dihapus.");
                Check(activeToggles[0].IsEnabled && secureToggles[0].IsEnabled,
                    "Slot O dan Z harus bisa dipilih untuk pembersihan manual.");
            }

            var status = (TextBlock)dialog.FindName("StatusText");
            Check(status.Text.Contains("kebijakan organisasi", StringComparison.OrdinalIgnoreCase),
                "Banner kebijakan harus muncul saat komputer dikelola organisasi.");

            var delete = (Button)dialog.FindName("DeleteButton");
            Check(!delete.IsEnabled, "Tombol hapus harus mati sebelum ada pilihan.");

            List<Button> buttons = Descendants(dialog).OfType<Button>().ToList();
            Check(buttons.Any(button => button.Content?.ToString() == "Muat ulang"),
                "Dialog harus punya tombol Muat ulang tanpa menutup jendela.");
            Check(buttons.Any(button => button.Content?.ToString() == "Batal"),
                "Dialog harus punya tombol Batal untuk menutup jendela.");
            List<Border> badges = Descendants(history).OfType<Border>().Where(border => border.Name == "Badge").ToList();
            Check(badges.Count > 0 && badges.All(badge => badge.CornerRadius.TopLeft is > 0 and < 10),
                "Penanda harus kotak bersudut lengkung, bukan pil/elips dengan radius besar.");

            ToggleButton cardA = Descendants(history).OfType<ToggleButton>()
                .Single(toggle => Prop<string>(toggle.DataContext, "Letter") == "A");
            Select(cardA);
            Check(delete.IsEnabled && delete.Content?.ToString()?.Contains("(1)", StringComparison.Ordinal) == true,
                "Tombol hapus harus aktif dan menampilkan jumlah pilihan.");
            IReadOnlyList<string> selected = InvokeSelected(dialog);
            Check(selected.Count == 1 && selected[0] == "LockScreen_A",
                "Pilihan harus berisi tepat LockScreen_A.");

            var detail = (TextBlock)dialog.FindName("DetailTitle");
            Check(detail.Text.Contains("Slot A", StringComparison.Ordinal), "Panel detail harus menampilkan Slot A.");

            int reloads = 0;
            var reloadProperty = dialog.GetType().GetProperty("ReloadAsync", Members)!;
            reloadProperty.SetValue(dialog, StoredReload(view, reloadProperty.PropertyType, () => reloads++));
            var reload = (Button)dialog.FindName("ReloadButton");
            reload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Check(reloads == 1 && history.Items.Count == 7 && dialog.IsVisible,
                "Muat ulang harus membaca ulang data tanpa menutup dialog.");
            Check(delete.IsEnabled, "Muat ulang harus mempertahankan pilihan yang masih ada di slot.");
        }
        finally { dialog.Close(); Pump(); }
    }

    private static void RunGuidedRepairLayoutCase()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument repair = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "LockScreenModeRepairWindow.xaml"));
        XElement settingsButton = repair.Descendants(presentation + "Button")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "OpenSettingsButton");
        Check((string?)settingsButton.Attribute("Visibility") == "Collapsed",
            "Tombol Pengaturan Windows harus tersembunyi secara default dan hanya muncul setelah perpindahan mode ditolak.");

        XDocument main = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml"));
        XElement status = main.Descendants(presentation + "TextBlock")
            .Single(element => (string?)element.Attribute(xaml + "Name") == "LockScreenStatus" ||
                (string?)element.Attribute("Name") == "LockScreenStatus");
        XElement statusArea = status.Ancestors(presentation + "Border").First();
        Check((string?)statusArea.Attribute("MinHeight") == "120" &&
                statusArea.Attribute("Height") is null &&
                statusArea.Attribute("MaxHeight") is null &&
                !statusArea.Descendants(presentation + "ScrollViewer").Any(),
            "Area status uji dan pemulihan harus menyediakan tinggi minimum 120 DIP, memanjang untuk pesan panjang, dan tidak memakai scrollbar internal.");
    }

    private static void RunActiveBadgeCase(Assembly ui, string scratch)
    {
        Type slotType = ui.GetType("PrayerAutomation.UI.LockScreenHistorySlot", true)!;
        Type fileType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryFile", true)!;
        Type viewType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryView", true)!;
        Type dialogType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryCleanupWindow", true)!;
        ConstructorInfo slotConstructor = slotType.GetConstructors(Members)
            .Single(constructor => constructor.GetParameters().Length == 5);
        IList slots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(slotType))!;
        string caseDirectory = Path.Combine(scratch, "active-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(caseDirectory);

        object slotA = CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_A", "img-a",
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        object slotB = CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_B", "img-shared",
            new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        object slotF = CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_F", "img-shared",
            new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        slots.Add(slotA);
        slots.Add(slotB);
        slots.Add(slotF);
        string sharedHash = Prop<string>(slotB, "Hash");

        object view = viewType.GetMethod("BuildWithActive", Statics)!.Invoke(null,
            [slots, null, null, false, null, "Mode layar kunci saat ini: Gambar", new[] { sharedHash }])!;
        Window dialog = (Window)Activator.CreateInstance(dialogType, Members, null, [view], null)!;
        dialog.ShowInTaskbar = false;
        dialog.ShowActivated = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -3000;
        dialog.Top = -3000;
        dialog.Opacity = 0;
        try
        {
            dialog.Show();
            Pump();
            IList cells = (IList)typeof(Enumerable)
                .GetMethod(nameof(Enumerable.ToList))!
                .MakeGenericMethod(ui.GetType("PrayerAutomation.UI.LockScreenHistoryCell", true)!)
                .Invoke(null, [viewType.GetProperty("All", Members)!.GetValue(view)])!;
            string active = string.Join(",", cells.Cast<object>()
                .Where(cell => Prop<string>(cell, "BadgeText") == "Aktif")
                .Select(cell => Prop<string>(cell, "Letter")));
            Check(active == "F",
                "Hanya slot terbaru berisi gambar yang sedang tampil yang boleh bertanda Aktif; ditemukan " + active + ".");
            var status = (TextBlock)dialog.FindName("StatusText");
            Check(status.Text.Contains("Slot F", StringComparison.Ordinal),
                "Banner harus menyebut slot yang sedang tampil.");
        }
        finally { dialog.Close(); Pump(); }
    }

    private static Delegate StoredReload(object view, Type delegateType, Action onCall)
    {
        Type viewType = delegateType.GetGenericArguments()[1].GetGenericArguments()[0];
        return (Delegate)typeof(Program)
            .GetMethod(nameof(ReloadStub), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(viewType)
            .Invoke(null, [view, onCall])!;
    }

    private static Func<CancellationToken, Task<T>> ReloadStub<T>(object view, Action onCall) where T : class =>
        _ =>
        {
            onCall();
            return Task.FromResult((T)view);
        };

    private static void RunAllEmptyCase(Assembly ui, string scratch)    {
        (object view, Window dialog, IList cells) = OpenDialog(ui, scratch, withPolicy: false, withUnknown: false,
            includeImages: false, managedByPolicy: false, statusMessage: "Mode layar kunci saat ini: Gambar");
        try
        {
            dialog.UpdateLayout();
            Pump();
            Check(cells.Count == 10 && cells.Cast<object>().All(item => Prop<bool>(item, "IsEmpty")),
                "Semua 10 sel harus tetap tampil walau kosong.");
            Check(cells.Cast<object>().All(item => !Prop<bool>(item, "CanDelete")),
                "Sel kosong tidak boleh menawarkan penghapusan.");
            var historyCount = (TextBlock)dialog.FindName("HistoryCountText");
            Check(historyCount.Text == "0 dari 7 terisi", "Riwayat kosong harus menulis 0 dari 7 terisi.");
            var status = (TextBlock)dialog.FindName("StatusText");
            Check(!status.Text.Contains("kebijakan organisasi", StringComparison.OrdinalIgnoreCase),
                "Banner kebijakan tidak boleh muncul di komputer pribadi.");
            var delete = (Button)dialog.FindName("DeleteButton");
            Check(!delete.IsEnabled, "Tombol hapus harus mati saat semua sel kosong.");
        }
        finally { dialog.Close(); Pump(); }
    }

    private static void RunSlotZConfirmation(Assembly ui, string scratch) =>
        RunConfirmation(ui, scratch, "Z", "LockScreen_Z", "gambar cadangan", "PIN atau kata sandi");

    private static void RunActiveSlotConfirmation(Assembly ui, string scratch) =>
        RunConfirmation(ui, scratch, "O", "LockScreen_O", "gambar aktif", "salinan gambar");

    private static void RunConfirmation(Assembly ui, string scratch, string letter, string slotName,
        string expectedFirst, string expectedSecond)
    {
        (object view, Window dialog, IList cells) = OpenDialog(ui, scratch, withPolicy: true, withUnknown: false);
        Type dialogType = dialog.GetType();
        var delete = (Button)dialog.FindName("DeleteButton");
        PropertyInfo selection = dialogType.GetProperty("SelectedSlots", Members)!;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -3000;
        dialog.Top = -3000;
        dialog.Opacity = 0;
        var list = letter == "Z" ? (ItemsControl)dialog.FindName("SecureList") : (ItemsControl)dialog.FindName("ActiveList");

        dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            ToggleButton toggle = Descendants(list).OfType<ToggleButton>().Single();
            Select(toggle);
            ClickDelete(accept: false);
            Check(dialog.IsVisible && selection.GetValue(dialog) is IReadOnlyList<string> { Count: 0 },
                $"Membatalkan peringatan Slot {letter} harus mempertahankan pilihan tanpa menghapus apa pun.");
            if (dialog.IsVisible) Select(toggle);
            if (dialog.IsVisible) ClickDelete(accept: true);
            if (dialog.IsVisible) dialog.Close();
        }));
        Check(dialog.ShowDialog() == true && selection.GetValue(dialog) is IReadOnlyList<string> selected &&
            selected.SequenceEqual([slotName]),
            $"Setelah peringatan Slot {letter} disetujui, slot yang dipilih harus dikembalikan.");

        void ClickDelete(bool accept)
        {
            DispatcherOperation closeWarning = dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                Window? warning = dialog.OwnedWindows.Cast<Window>().SingleOrDefault(window => window.IsVisible);
                Check(warning is not null, $"Hapus Slot {letter} harus membuka peringatan.");
                if (warning is null) return;
                var message = (TextBlock)warning.FindName("MessageText");
                Check(message.Text.Contains(expectedFirst) && message.Text.Contains(expectedSecond) &&
                    warning.FindName("CancelButton") is Button { IsDefault: true },
                    $"Peringatan Slot {letter} harus menjelaskan risikonya dan Batal menjadi pilihan bawaan.");
                warning.DialogResult = accept;
            }));
            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (closeWarning.Abort()) Check(false, $"Konfirmasi Slot {letter} harus muncul sebelum dialog ditutup.");
        }
    }

    private static (object View, Window Dialog, IList Cells) OpenDialog(Assembly ui, string scratch,
        bool withPolicy, bool withUnknown, bool includeImages = true, bool managedByPolicy = true,
        string statusMessage = "")
    {
        Type slotType = ui.GetType("PrayerAutomation.UI.LockScreenHistorySlot", true)!;
        Type fileType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryFile", true)!;
        Type viewType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryView", true)!;
        Type dialogType = ui.GetType("PrayerAutomation.UI.LockScreenHistoryCleanupWindow", true)!;
        ConstructorInfo slotConstructor = slotType.GetConstructors(Members)
            .Single(constructor => constructor.GetParameters().Length == 5);
        IList slots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(slotType))!;
        string caseDirectory = Path.Combine(scratch, "case-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(caseDirectory);

        if (includeImages)
        {
            slots.Add(CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_A", "img-a"));
            slots.Add(CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_B", "img-b"));
        }
        slots.Add(CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_O", "img-o"));
        slots.Add(CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_Z", "img-z"));
        if (withUnknown)
            slots.Add(CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_Q", "img-q"));
        object? policySlot = withPolicy
            ? CreateSlot(slotType, fileType, slotConstructor, caseDirectory, "LockScreen_P", "img-p")
            : null;

        MethodInfo build = viewType.GetMethod("Build", Statics)!;
        object view = build.Invoke(null,
            [slots, policySlot, null, managedByPolicy, managedByPolicy ? "policy" : null, statusMessage])!;
        Window dialog = (Window)Activator.CreateInstance(dialogType, Members, null, [view], null)!;
        dialog.ShowInTaskbar = false;
        dialog.ShowActivated = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -3000;
        dialog.Top = -3000;
        dialog.Opacity = 0;
        dialog.Show();
        Pump();

        IList cells = (IList)typeof(Enumerable)
            .GetMethod(nameof(Enumerable.ToList))!
            .MakeGenericMethod(ui.GetType("PrayerAutomation.UI.LockScreenHistoryCell", true)!)
            .Invoke(null, [viewType.GetProperty("All", Members)!.GetValue(view)])!;
        return (view, dialog, cells);
    }

    private static object CreateSlot(Type slotType, Type fileType, ConstructorInfo slotConstructor,
        string directory, string slotName, string content, DateTime? lastWriteUtc = null)
    {
        string slotDirectory = Path.Combine(directory, slotName + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(slotDirectory);
        string path = Path.Combine(slotDirectory, "LockScreen.jpg");
        File.WriteAllBytes(path, Convert.FromBase64String(PngBase64));
        if (content.Length > 0) File.AppendAllText(path, content);
        if (lastWriteUtc is { } write) File.SetLastWriteTimeUtc(path, write);
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        Array files = Array.CreateInstance(fileType, 1);
        files.SetValue(Activator.CreateInstance(fileType, Members, null,
            [path, hash, File.GetLastWriteTimeUtc(path)], null)!, 0);
        return slotConstructor.Invoke([slotName, path, hash, DateTimeOffset.UtcNow, files]);
    }

    private static void Select(ToggleButton toggle)
    {
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, toggle));
        Pump();
    }

    private static IReadOnlyList<string> InvokeSelected(Window dialog) =>
        (IReadOnlyList<string>)dialog.GetType().GetMethod("CollectSelectedSlotNames", Members)!
            .Invoke(dialog, null)!;

    private static T Prop<T>(object item, string name) =>
        (T)item.GetType().GetProperty(name, Members)!.GetValue(item)!;

    private static void Check(bool condition, string failure)
    {
        if (!condition) Failures.Add(failure);
    }

    private static void Pump() =>
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }
}
