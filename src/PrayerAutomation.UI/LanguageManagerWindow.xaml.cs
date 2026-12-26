using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Dialog for switching languages, downloading new language packs, updating, and removing them.</summary>
internal partial class LanguageManagerWindow : Window
{
    private static readonly HttpClient Http = CreateHttpClient();
    private LanguagePackCatalog? _catalog;
    private bool _busy;

    public LanguageManagerWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            BuildList();
            await LoadCatalogAsync();
        };
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AyoJamaah/3.0");
        return client;
    }

    private async Task LoadCatalogAsync()
    {
        ManagerStatusText.Text = LocalizationService.T("Memuat katalog…");
        _catalog = await LanguagePackService.LoadCatalogAsync(Http, new Uri(LanguagePackService.DefaultCatalogUrl));
        ManagerStatusText.Text = _catalog.Ok
            ? (_catalog.Packs.Count == 0
                ? LocalizationService.T("Belum ada paket bahasa tambahan di katalog.")
                : string.Empty)
            : LocalizationService.T(_catalog.Error ?? "Katalog tidak dapat dimuat. Periksa koneksi internet.");
        BuildList();
    }

    private void BuildList()
    {
        if (LanguageListPanel is null) return;
        LanguageListPanel.Children.Clear();
        IReadOnlyList<LanguageOption> available = LocalizationService.AvailableLanguages;
        LanguageListPanel.Children.Add(SectionHeader(LocalizationService.T("Bahasa aplikasi")));
        foreach (LanguageOption option in available)
        {
            bool active = string.Equals(option.Code, LocalizationService.CurrentLanguage, StringComparison.OrdinalIgnoreCase);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!active)
            {
                var use = new Button { Content = LocalizationService.T("Pakai"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(4, 0, 0, 0) };
                string code = option.Code;
                use.Click += (_, _) => ActivateLanguage(code);
                actions.Children.Add(use);
            }
            if (!option.IsBuiltIn)
            {
                var remove = new Button { Content = LocalizationService.T("Hapus paket"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(4, 0, 0, 0) };
                string code = option.Code;
                string name = option.NativeName;
                remove.Click += (_, _) => RemovePack(code, name);
                actions.Children.Add(remove);
            }
            string subtitle = option.IsBuiltIn
                ? LocalizationService.T("Bawaan")
                : LocalizationService.Format("Penerjemah: {0}", option.Translator);
            string status = active ? LocalizationService.T("Aktif") : string.Empty;
            LanguageListPanel.Children.Add(LanguageRow(option, option.NativeName, subtitle, status, actions));
        }

        if (_catalog is not { Ok: true }) return;
        List<LanguagePackCatalogEntry> downloadable = _catalog.Packs
            .Where(entry => !available.Any(l => string.Equals(l.Code, entry.Code, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        List<LanguagePackCatalogEntry> updatable = _catalog.Packs
            .Where(entry =>
            {
                LanguageOption? current = available.FirstOrDefault(l => string.Equals(l.Code, entry.Code, StringComparison.OrdinalIgnoreCase));
                return current is { IsBuiltIn: false } && LanguagePackService.CompareVersions(entry.Version, current.Version) > 0;
            }).ToList();

        if (downloadable.Count > 0)
        {
            LanguageListPanel.Children.Add(SectionHeader(LocalizationService.T("Tersedia untuk diunduh")));
            foreach (LanguagePackCatalogEntry entry in downloadable)
            {
                var download = new Button
                {
                    Content = LocalizationService.T("Unduh"),
                    Padding = new Thickness(12, 4, 12, 4)
                };
                LanguagePackCatalogEntry captured = entry;
                download.Click += async (_, _) => await InstallPackAsync(captured);
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                actions.Children.Add(download);
                string subtitle = $"{LocalizationService.Format("Penerjemah: {0}", entry.Translator)} · {LocalizationService.Format("Versi {0}", entry.Version)} · {LocalizationService.Format("Ukuran {0} KB", Math.Max(1, entry.Size / 1024))}";
                LanguageListPanel.Children.Add(LanguageRow(null, entry.NativeName, subtitle, entry.EnglishName, actions));
            }
        }
        if (updatable.Count > 0)
        {
            LanguageListPanel.Children.Add(SectionHeader(LocalizationService.T("Tersedia untuk diunduh")));
            foreach (LanguagePackCatalogEntry entry in updatable)
            {
                var update = new Button
                {
                    Content = LocalizationService.T("Perbarui"),
                    Padding = new Thickness(12, 4, 12, 4)
                };
                LanguagePackCatalogEntry captured = entry;
                update.Click += async (_, _) => await InstallPackAsync(captured);
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                actions.Children.Add(update);
                string subtitle = $"{LocalizationService.Format("Penerjemah: {0}", entry.Translator)} · {LocalizationService.Format("Versi {0}", entry.Version)}";
                LanguageListPanel.Children.Add(LanguageRow(null, entry.NativeName, subtitle, entry.EnglishName, actions));
            }
        }
    }

    private static TextBlock SectionHeader(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 12, 0, 6)
    };

    private UIElement LanguageRow(LanguageOption? option, string title, string subtitle, string badge, UIElement actions)
    {
        var border = new Border
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("AppBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 6)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ImageSource? flag = option is null ? null : LocalizationUi.GetFlagImage(option);
        if (flag is null && option is not null)
        {
            // Installed packs know their flag file; catalog-only rows do not carry one yet.
        }
        var flagCircle = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            ClipToBounds = true,
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = flag is null ? null : new Image { Source = flag, Width = 30, Height = 30, Stretch = Stretch.UniformToFill }
        };
        grid.Children.Add(flagCircle);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrWhiteSpace(subtitle))
            text.Children.Add(new TextBlock { Text = subtitle, Foreground = (Brush)FindResource("MutedTextBrush"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(badge))
            right.Children.Add(new TextBlock
            {
                Text = badge,
                Foreground = (Brush)FindResource("MutedTextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0)
            });
        right.Children.Add(actions);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        border.Child = grid;
        return border;
    }

    private void ActivateLanguage(string code)
    {
        if (!(_busy))
        {
            if (Application.Current is App app) app.ChangeLanguage(code);
            else LocalizationService.SetLanguage(code);
            BuildList();
        }
    }

    private async Task InstallPackAsync(LanguagePackCatalogEntry entry)
    {
        if (_busy) return;
        _busy = true;
        ManagerStatusText.Text = LocalizationService.T("Memuat…");
        try
        {
            LanguagePackInstallResult result = await LanguagePackService.InstallAsync(
                Http, new Uri(LanguagePackService.DefaultCatalogUrl), entry,
                LocalizationService.LanguagesDirectory, AppBranding.Version);
            ManagerStatusText.Text = result.Ok
                ? LocalizationService.T("Paket bahasa dipasang. Pilih dari menu bahasa untuk memakainya.")
                : LocalizationService.T(result.Message);
            if (result.Ok)
            {
                LocalizationService.RefreshInstalledLanguages();
                if (Application.Current is App app) app.NotifyLanguagePacksChanged();
            }
            BuildList();
        }
        finally
        {
            _busy = false;
        }
    }

    private void RemovePack(string code, string nativeName)
    {
        if (_busy) return;
        MessageBoxResult answer = MessageBox.Show(this,
            LocalizationService.Format("Anda yakin ingin menghapus paket bahasa {0}?", nativeName),
            LocalizationService.T("Kelola paket bahasa"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        string activeBefore = LocalizationService.CurrentLanguage;
        if (string.Equals(activeBefore, code, StringComparison.OrdinalIgnoreCase))
        {
            if (Application.Current is App app) app.ChangeLanguage("id");
            else LocalizationService.SetLanguage("id");
        }
        bool removed = LanguagePackService.RemoveInstalledPack(LocalizationService.LanguagesDirectory, code);
        LocalizationService.RefreshInstalledLanguages();
        if (Application.Current is App currentApp) currentApp.NotifyLanguagePacksChanged();
        ManagerStatusText.Text = LocalizationService.T(removed ? "Paket bahasa dihapus." : "Paket bahasa gagal dihapus.");
        BuildList();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Lets the custom header drag the dialog.</summary>
    private void OnHeaderMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }
}
