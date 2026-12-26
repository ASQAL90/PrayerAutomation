using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using Microsoft.Win32;
using PrayerAutomation.UI;

if (args.Length >= 2 && args[0] == "--check-pack")
{
    Environment.ExitCode = CheckPack(args[1]);
    return;
}

string tempRoot = Path.Combine(Path.GetTempPath(), "AyoJamaah-l10n-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempRoot);
try
{
    // 1. Built-in language switching and exact/format translation.
    LocalizationService.Initialize("id", Path.Combine(tempRoot, "languages"));
    Assert(LocalizationService.CurrentLanguage == "id", "Default language must be Indonesian.");
    Assert(LocalizationService.T("Keluar") == "Keluar", "Indonesian must keep the source text.");
    Assert(LocalizationService.AvailableLanguages.Any(l => l.Code == "id" && l.IsBuiltIn) &&
           LocalizationService.AvailableLanguages.Any(l => l.Code == "en" && l.IsBuiltIn),
        "Built-in manifest must expose Indonesian and English.");
    Assert(LocalizationService.SetLanguage("en"), "Switching to built-in English must succeed.");
    Assert(LocalizationService.CurrentLanguage == "en", "Current language must become English.");
    Assert(LocalizationService.T("Keluar") == "Exit", "English must translate a known source string.");
    Assert(LocalizationService.T("Sekarang waktu Subuh") == "It is time for Subuh",
        "Pattern translation must handle dynamic status strings with arguments.");
    Assert(LocalizationService.T("Jadwal 24 Desember 2026 dihitung tanpa internet (metode 20). Sudut dan sumber mengikuti metode yang dipilih. Koreksi menit dapat diatur.") ==
           "The schedule for 24 Desember 2026 is calculated offline (method 20). Angles and sources follow the selected method. Minute corrections can be adjusted.",
        "Pattern translation must preserve substituted values.");
    Assert(LocalizationService.T("Anda sudah memakai versi terbaru (v3.0.0).") ==
           "You are already using the latest version (v3.0.0).",
        "Update window status patterns must be translated.");
    Assert(LocalizationService.T("Anda sudah memakai versi terbaru (v3.0.0). Tidak ada yang perlu diunduh.") ==
           "You are already using the latest version (v3.0.0). Nothing to download.",
        "Full update status sentence must be translated.");
    Assert(LocalizationService.T("Hapus gambar di Slot Z?") == "Delete the image in Slot Z?",
        "Lock-screen cleanup confirmations must be translated.");
    Assert(LocalizationService.T("3 dari 7 terisi") == "3 of 7 filled",
        "Lock-screen cleanup dynamic count fragments must be translated.");
    Assert(LocalizationService.T("Status kebijakan Windows belum dapat dipastikan. Aplikasi tidak mengubah gambar atau mode sampai status tersebut dapat dibaca.") ==
           "Policy status cannot be determined. The app does not change the image or mode until that status can be read.",
        "Concatenated lock-screen repair sentences must be translated through phrase composition.");
    Assert(LocalizationService.T("Pembersihan di sini tidak mengubah kebijakan, dan slot kebijakan tidak disentuh.") ==
           "Cleanup here does not change the policy, and policy slots are not touched.",
        "Policy explanation fragments must be translated.");
    Assert(LocalizationService.T("Memuat ulang daftar slot…") is "Reloading slot list." or "Reloading slot list…",
        "Slot reload status must be translated.");
    Assert(LocalizationService.T("Tidak ada kunci seperti ini") == "Tidak ada kunci seperti ini",
        "Unknown keys fall back to the source text instead of throwing.");
    Assert(!LocalizationService.SetLanguage("zz"), "Unknown language codes must be rejected.");
    Assert(LocalizationService.CurrentLanguage == "en", "Rejected codes must not change the active language.");
    string? formatted = LocalizationService.Format("Dibaca {0} x", 3);
    Assert(formatted == "Recited 3 times" || formatted == "Read 3 times",
        "Format must translate the template and substitute arguments, got: " + formatted);
    // 1b. Regression coverage for dynamic status text that is composed from literals
    // or expanded at runtime: offline pack, diagnostics, history cleanup, lock-screen
    // repair, language-pack validation, location, update, reminder, and widget.
    AssertTr("Membaca manifest data…", "Reading data manifest.", "Offline manifest progress");
    AssertTr("Mengunduh cities500.tsv.gz. 45%", "Downloading cities500.tsv.gz. 45%", "Offline file progress");
    AssertTr("Integritas cities500.tsv.gz gagal diverifikasi. Data lama tetap dipakai.",
        "Integrity of cities500.tsv.gz failed verification. Old data is still used.", "Offline integrity failure");
    AssertTr("Manifest memuat nama berkas yang tidak aman.", "Manifest contains an unsafe file name.", "Offline manifest validation");
    AssertTr("Data tambahan v3 terpasang. Data lokasi, batas wilayah, dan zona waktu bisa dipakai tanpa internet.",
        "Additional data v3 installed. Location, boundary, and time zone data can be used without the internet.",
        "Offline pack installed status");
    AssertTr("Paket lokasi global v3 belum memuat batas wilayah. Pencarian kota masih memakai data bawaan.",
        "Global location pack v3 does not include boundary data yet. City search still uses built-in data.",
        "Offline location-only status");
    AssertTr("Pengaturan tersimpan. Aplikasi dijadwalkan untuk dibuka saat Anda masuk Windows.",
        "Settings saved. The app is scheduled to open when you sign in to Windows.", "Settings save startup status");
    AssertTr("Pengaturan tersimpan. Pilihan untuk membuka aplikasi saat masuk Windows gagal diterapkan.",
        "Settings saved. The choice to open the app at Windows sign-in failed to apply.", "Settings save startup failure");
    AssertTr("Pengaturan tidak berhasil disimpan. Nilai aktif tidak diubah; periksa izin dan ruang penyimpanan.",
        "Settings could not be saved. Active values are unchanged; check permissions and storage space.",
        "Settings save failure");
    AssertTr("Total 1.0 MB · Log 2.0 MB · Unduhan pembaruan 3.0 MB · Gambar lock screen 4.0 MB · Cadangan pengaturan ada.",
        "Total 1.0 MB · Log 2.0 MB · Update downloads 3.0 MB · Lock screen images 4.0 MB · Settings backup available.",
        "Storage summary with backup");
    AssertTr("Total 1.0 MB · Log 2.0 MB · Unduhan pembaruan 3.0 MB · Gambar lock screen 4.0 MB · Cadangan pengaturan belum ada.",
        "Total 1.0 MB · Log 2.0 MB · Update downloads 3.0 MB · Lock screen images 4.0 MB · Settings backup not yet available.",
        "Storage summary without backup");
    AssertTr("Folder data tidak bisa dibuka: Akses ditolak.", "Data folder could not be opened: Access denied.",
        "Storage folder error");
    AssertTr("Log tidak bisa dibuka: Akses ditolak.", "Log could not be opened: Access denied.", "Storage log error");
    AssertTr("Cache dibersihkan; sekitar 1.0 MB ruang dibebaskan. Riwayat gambar Windows tetap disimpan.",
        "Cache cleared; about 1.0 MB space freed. Windows image history is kept.", "Storage cache cleanup status");
    AssertTr("Laporan tidak bisa disimpan: Akses ditolak.", "Report could not be saved: Access denied.",
        "Storage diagnostics export error");
    AssertTr("Reset gagal: Akses ditolak.", "Reset failed: Access denied.", "Settings reset error");
    AssertTr("3 slot dibersihkan; 2 slot lain dipertahankan.", "3 slots cleaned; 2 other slots kept.",
        "Lock-screen history cleanup result");
    AssertTr("3 slot dibersihkan; 2 slot lain dipertahankan.\nLockScreen_A: gambar berubah saat diperiksa\nLockScreen_B: masih dipakai Windows",
        "3 slots cleaned; 2 other slots kept.\nLockScreen_A: image changed while being checked\nLockScreen_B: still in use by Windows",
        "Lock-screen history cleanup skip reasons");
    AssertTr("Slot B berisi gambar yang sedang tampil.", "Slot B holds the currently displayed image.",
        "Lock-screen history active slot suffix");
    AssertTr("Lock screen belum siap.", "Lock screen is not ready yet.", "Lock-screen history not ready");
    AssertTr("Sedang sholat", "Currently praying", "Lock-screen artwork title");
    AssertTr("Mohon tidak mengganggu", "Please do not disturb", "Lock-screen artwork notice");
    AssertTr("Izin sistem ditolak. Setujui permintaan administrator lalu coba lagi.",
        "System permission denied. Approve the administrator request and try again.", "Lock-screen history denied");
    AssertTr("Selesai · perbaikan tuntas", "Done · repair complete", "Lock-screen repair complete label");
    AssertTr("Transaksi aktif · tunggu pemulihan", "Active transaction · wait for restore", "Lock-screen repair active state");
    AssertTr("Pemulihan terblokir · perlu diperbaiki", "Restore blocked · needs fixing", "Lock-screen repair blocked state");
    AssertTr("Bukan mode aktif · pindah mode dipandu", "Not the active mode · guided mode switch", "Lock-screen repair inactive state");
    AssertTr("Mode Windows · perlu diperbaiki", "Windows mode · needs fixing", "Lock-screen repair mode state");
    AssertTr("Panduan: Picture (gambar)", "Guide: Picture", "Lock-screen repair guide title");
    AssertTr("Panduan: Slideshow (tayangan slide)", "Guide: Slideshow", "Lock-screen repair slideshow guide title");
    AssertTr("• Mode Windows: Picture\n• Sumber gambar Picture: milik pengguna\n• Hash sumber dan gambar aktif cocok",
        "• Windows mode: Picture\n• Picture image source: owned by user\n• Source and active image hashes match",
        "Lock-screen repair completion checks");
    AssertTr("Spotlight aktif kembali. Bukti: creative Spotlight: cocok dengan gambar aktif. Sumber gambar: milik pengguna. Kunci layar sekali untuk memeriksa gambarnya.",
        "Spotlight active again. Evidence: Spotlight creative: matches the active image. Image source: owned by user. Lock the screen once to check the image.",
        "Lock-screen repair spotlight evidence");
    AssertTr("LockApp tidak dihentikan: akses Windows ditolak.",
        "LockApp was not stopped: Windows access denied.", "Lock-screen repair LockApp denial");
    AssertTr("Status layar kunci tidak bisa dibaca sekarang. Akses ditolak.",
        "Lock screen status cannot be read right now. Access denied.", "Lock-screen repair unreadable status");
    AssertTr("Windows belum memakai mode Spotlight (masih Picture). Bila ada kebijakan organisasi atau aplikasi lain, buka Pengaturan layar kunci Windows sebagai jalan cadangan.",
        "Windows is not using Spotlight (still Picture). If an organization policy or another app is present, open Windows lock screen Settings as a fallback.",
        "Lock-screen repair mode switch result");
    AssertTr("Paket bahasa tidak valid: strings.json harus berupa objek pasangan teks.",
        "Invalid language pack: strings.json must be an object of text pairs.", "Language pack validation message");
    AssertTr("Dzikir dan doa belum dapat dimuat: Data dzikir dan doa tidak lengkap.",
        "Dhikr and supplications could not be loaded: Dhikr and du'a data is incomplete.", "Dhikr load error");
    AssertTr("Titik sementara: -6.43, 107.19. Mencari permukiman terdekat…",
        "Temporary point: -6.43, 107.19. Looking for the nearest settlement.", "Location map temporary status");
    AssertTr("Titik dari peta: Bojongmangu. Mencari permukiman terdekat…",
        "Map point: Bojongmangu. Looking for the nearest settlement.", "Location map point status");
    AssertTr("Lokasi perkiraan diisi (ID); nama dicocokkan lokal; belum disimpan.",
        "Estimated location filled (ID); name matched locally; not saved yet.", "Network location status");
    AssertTr("Catatan ini disimpan bersama aplikasi dan dapat dibaca tanpa koneksi internet.",
        "These notes are stored with the app and can be read without an internet connection.", "Release notes footer");
    AssertTr("Sebentar lagi waktu sholat {prayer} ({minutes_before} menit lagi).",
        "The {prayer} prayer is coming up in {minutes_before} minutes.", "Default reminder template display");
    AssertTr("Sebentar lagi waktu sholat Dhuhr (3 menit lagi).",
        "The Dhuhr prayer is coming up in 3 minutes.", "Default reminder popup message");
    AssertTr("Waktu Dhuhr", "Time for Dhuhr", "Reminder popup title");
    AssertTr("Pengingat waktu Dhuhr", "Reminder for Dhuhr", "Reminder popup accessible name");
    AssertTr("lagi", "remaining", "Widget countdown suffix");
    AssertTr("- Dukungan API profil: ", "- Profile API support: ", "Diagnostics profile API label");
    AssertTr("tidak terdeteksi", "not detected", "Diagnostics policy state");
    AssertTr("dikelola perangkat", "managed by device", "Diagnostics managed policy state");
    AssertTr("aktif", "active", "Diagnostics active flag");
    AssertTr("nonaktif", "inactive", "Diagnostics inactive flag");
    AssertTr("Masehi: Friday, 25 December 2026   Hijriyah: 5 Rajab 1448 H (KHGT, perkiraan)   Jam: 12:00:00 (Asia/Jakarta)   Berikutnya: Dhuhr 12:10 - 00:09:00 remaining   Lokasi: Bojongmangu",
        "Gregorian: Friday, 25 December 2026   Hijri: 5 Rajab 1448 H (KHGT, estimate)   Time: 12:00:00 (Asia/Jakarta)   Next: Dhuhr 12:10 - 00:09:00 remaining   Location: Bojongmangu",
        "Widget marquee composition");
    AssertTr("5 dzikir pagi · 5 dzikir petang · 35 doa. Teks Arab, transliterasi, dan arti dari Rumaysho.Com; tautan kredit tersedia tiap entri.",
        "5 morning dhikr · 5 evening dhikr · 35 supplications. Arabic text, transliteration, and meanings from Rumaysho.Com; credit links are provided for each entry.",
        "Dzikir summary separators");
    AssertTr("Dhuhr · 12:10, 00:09:00; buka jadwal Detail",
        "Dhuhr · 12:10, 00:09:00; open the Detail schedule", "Taskbar accessible schedule summary");
    Assert(LocalizationService.T("Waktu sholat Subuh · 04.30") == "Subuh prayer · 04.30",
        "Taskbar accessible prayer time must use the middle-dot pattern and translate the suffix.");
    AssertTr("Tahun 1448 H · 12 bulan dimuat (354 hari).", "Year 1448 H · 12 months loaded (354 days).",
        "Hijri year summary separator");
    AssertTr("Buka aplikasi otomatis saat Anda masuk ke Windows.",
        "Open the app automatically when you sign in to Windows.", "Additional settings startup help");
    AssertTr("Mulai tanpa jendela; ikon tetap di area notifikasi. Menutup jendela juga menyembunyikannya. Pilih Keluar dari menu ikon untuk berhenti.",
        "Start without a window; the icon stays in the notification area. Closing the window also hides it. Choose Exit from the tray menu to quit.",
        "Additional settings hidden start help");
    AssertTr("Periksa versi baru di GitHub saat aplikasi dibuka.",
        "Check GitHub for a new version when the app opens.", "Additional settings update help");
    AssertTr("Kunci sesi Windows pada lima waktu sholat tanpa mengubah gambar layar kunci.",
        "Lock the Windows session at the five prayer times without changing the lock screen image.",
        "Additional settings auto-lock help");
    AssertTr("Berlaku setelah Simpan pengaturan; Windows dapat meminta izin administrator.",
        "Applies after Save settings; Windows may request administrator permission.",
        "Additional settings lock-screen consent help");
    AssertTr("Pratinjau gambar saat waktu sholat:", "Preview of the image at prayer time:",
        "Lock-screen preview label");
    AssertTr("Gambar 16:9. Klik untuk memperbesar.", "16:9 image. Click to enlarge.",
        "Lock-screen preview caption");
    AssertTr("Durasi dibatasi oleh waktu sholat berikutnya.", "Duration is limited by the next prayer time.",
        "Lock-screen duration help");
    AssertTr("Pilihan 1-60 menit, nilai awal 15 menit. Perubahan berlaku untuk gambar berikutnya.",
        "Choose 1-60 minutes; default 15 minutes. Changes apply to the next image.",
        "Lock-screen duration tooltip");
    AssertTr("Perbaiki Picture, Slideshow, atau Spotlight yang tidak berganti.",
        "Fix Picture, Slideshow, or Spotlight when it does not switch.", "Lock-screen repair callout description");
    AssertTr("Widget taskbar muncul di semua layar yang memakai taskbar. Tanpa opsi ini, widget hanya tampil di layar utama.",
        "The taskbar widget appears on every screen with a taskbar. Without this option, it appears only on the primary screen.",
        "Taskbar all-screens checkbox tooltip");
    AssertTr("Warna teks & latar: Otomatis", "Text & background colors: Automatic", "Color overlay automatic summary");
    AssertTr("Atur warna...", "Set colors...", "Color overlay entry button");
    AssertTr("Atur warna widget desktop", "Set desktop widget colors", "Desktop color overlay title");
    AssertTr("Pratinjau widget taskbar", "Taskbar widget preview", "Taskbar overlay preview caption");
    AssertTr("Otomatis (Acrylic bila didukung)", "Auto (Acrylic when supported)", "Auto effect option");
    AssertTr("Transparan biasa (tanpa blur)", "Plain transparent (no blur)", "Plain effect option");
    AssertTr("Acrylic aktif", "Acrylic active", "Acrylic active status");
    AssertTr("Acrylic tidak didukung", "Acrylic not supported", "Acrylic unavailable status");
    AssertTr("Berjalan (marquee)", "Scrolling (marquee)", "Marquee preview status");
    AssertTr("Efek latar: Otomatis", "Background effect: Automatic", "Automatic effect summary");
    Assert(LocalizationService.Format("Kepekatan {0}%", 85) == "Opacity 85%" &&
           LocalizationService.Format("Kontras teks {0}:1", "4.8") == "Text contrast 4.8:1" &&
           LocalizationService.Format("Warna teks: {0} \u00b7 Latar: {1}", "Custom", "Follow theme") ==
               "Text color: Custom \u00b7 Background: Follow theme" &&
           LocalizationService.Format("{0} menuju {1}", "00:09:00", "Dhuhr") == "00:09:00 to Dhuhr",
        "Dynamic color-overlay status and summary templates must translate with placeholders.");
    const string repeatedUnknown = "Kunci uji cache terjemahan yang tidak dikenal";
    Assert(LocalizationService.T(repeatedUnknown) == repeatedUnknown,
        "Unknown keys must still fall back to their source text.");
    var translationTimer = System.Diagnostics.Stopwatch.StartNew();
    bool cacheResultsStable = true;
    for (int i = 0; i < 5000; i++)
        cacheResultsStable &= LocalizationService.T(repeatedUnknown) == repeatedUnknown;
    translationTimer.Stop();
    Assert(cacheResultsStable && translationTimer.ElapsedMilliseconds < 300,
        "Repeated translation of the same missing key must use a per-language cache instead of rescanning every pattern and phrase; elapsed=" +
        translationTimer.ElapsedMilliseconds + " ms.");

    LocalizationService.SetLanguage("id");
    string localizationDir = Path.Combine(AppContext.BaseDirectory, "Localization");
    Dictionary<string, string> idMap = ReadMap(Path.Combine(localizationDir, "strings.id.json"));
    Dictionary<string, string> enMap = ReadMap(Path.Combine(localizationDir, "strings.en.json"));
    string localizationSource = Path.Combine(FindRepoRoot(), "src", "PrayerAutomation.UI", "Localization");
    foreach (string file in new[] { "strings.id.json", "strings.en.json", "patterns.en.json", "phrases.en.json" })
    {
        string json = File.ReadAllText(Path.Combine(localizationSource, file));
        Assert(!json.Contains(" ? ", StringComparison.Ordinal) &&
               !System.Text.RegularExpressions.Regex.IsMatch(json, @"\d\?\d"),
            "Localization resource must not contain corrupted question-mark separators: " + file);
    }
    Assert(idMap.Count >= 300, "The canonical Indonesian dictionary must be populated; got " + idMap.Count);
    foreach (string key in idMap.Keys)
    {
        Assert(enMap.ContainsKey(key), "English dictionary is missing key: " + key);
        Assert(idMap[key] == key, "Indonesian dictionary must map each source string to itself: " + key);
        Assert(!string.IsNullOrWhiteSpace(enMap[key]), "English translation is empty for: " + key);
        Assert(Placeholders(idMap[key]).SetEquals(Placeholders(enMap[key])) || Placeholders(idMap[key]).Count == 0,
            "Placeholder mismatch for: " + key);
    }
    string[] partialEnglish = ["Keluar", "Batal", "Simpan pengaturan", "Tentang", "Pengaturan", "Kontribusi terjemahan"];
    foreach (string key in partialEnglish)
        Assert(enMap.ContainsKey(key) && enMap[key] != key, "English dictionary must translate: " + key);

    // Overview "today" summary: weekday/date, weekend marker, and today's observances in both languages.
    var ordinaryToday = new DateTime(2026, 12, 26);
    CalendarObservance[] ordinaryObservances = [];
    string idToday = PrayerUiLogic.TodayOverviewSummary(ordinaryToday, ordinaryObservances, LocalizationService.CurrentCulture);
    Assert(idToday == "Hari ini: Sabtu, 26 Desember 2026 (Akhir pekan) — Tidak ada hari besar atau peringatan khusus hari ini.",
        "Overview today summary in Indonesian must name the weekday, date, weekend marker, and no-observance state. Actual: " + idToday);
    var holidayToday = new DateTime(2026, 12, 25);
    string ayyamulKey = idMap.Keys.First(key => key.StartsWith("Ayyamul Bidh", StringComparison.Ordinal));
    CalendarObservance[] holidayObservances =
    [
        new(4, "Hari Natal", "Natal", CalendarObservanceKind.PublicHoliday),
        new(16, ayyamulKey, "Ayyamul Bidh", CalendarObservanceKind.SunnahFast)
    ];
    string idHoliday = PrayerUiLogic.TodayOverviewSummary(holidayToday, holidayObservances, LocalizationService.CurrentCulture);
    Assert(idHoliday.Contains("Hari besar & penanda hari ini:", StringComparison.Ordinal) &&
           idHoliday.Contains("Hari Natal", StringComparison.Ordinal) &&
           idHoliday.Contains("Ayyamul Bidh", StringComparison.Ordinal),
        "Overview today summary must list today's major holiday and other calendar markers. Actual: " + idHoliday);
    string idWeekday = PrayerUiLogic.TodayOverviewSummary(new DateTime(2026, 12, 28), [], LocalizationService.CurrentCulture);
    Assert(idWeekday.StartsWith("Hari ini: Senin, 28 Desember 2026 — ", StringComparison.Ordinal) &&
           !idWeekday.Contains("(Akhir pekan)", StringComparison.Ordinal),
        "Weekday overview summary must not inherit the weekend marker. Actual: " + idWeekday);
    LocalizationService.SetLanguage("en");
    string enToday = PrayerUiLogic.TodayOverviewSummary(ordinaryToday, ordinaryObservances, LocalizationService.CurrentCulture);
    Assert(enToday == "Today: Saturday, 26 December 2026 (Weekend) — No major holidays or special observances today.",
        "Overview today summary must translate fully to English. Actual: " + enToday);
    string enHoliday = PrayerUiLogic.TodayOverviewSummary(holidayToday, holidayObservances, LocalizationService.CurrentCulture);
    Assert(enHoliday.Contains("Major holidays & markers today:", StringComparison.Ordinal) &&
           enHoliday.Contains("Christmas Day", StringComparison.Ordinal),
        "English overview today summary must list translated observances. Actual: " + enHoliday);
    LocalizationService.SetLanguage("id");
    string overviewXaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "PrayerAutomation.UI", "MainWindow.xaml"));
    var groupBoxTags = System.Text.RegularExpressions.Regex.Matches(overviewXaml, @"<GroupBox\b[^>]*>");
    Assert(groupBoxTags.Count >= 10 && groupBoxTags.Cast<System.Text.RegularExpressions.Match>()
               .All(match => match.Value.Contains("Style=\"{StaticResource CardGroup}\"", StringComparison.Ordinal)),
        "Every GroupBox card header, including Overview, must use the shared CardGroup style so Classic headers match Settings.");
    Assert(overviewXaml.Contains("AutomationProperties.AutomationId=\"TodayInfoText\"", StringComparison.Ordinal) &&
           overviewXaml.Contains("Header=\"Jadwal hari ini\"", StringComparison.Ordinal),
        "Overview must expose the TodayInfoText summary and use a CardGroup for Jadwal hari ini.");

    // 3. Dzikir/doa: only meaning/notes translated; Arabic and Latin stay identical to the source.
    var catalogId = DzikirDoaCatalog.LoadForLanguage("id");
    var catalogEn = DzikirDoaCatalog.LoadForLanguage("en");
    Assert(catalogId.Sections.Count == 3 && catalogEn.Sections.Count == 3, "Catalog must have three sections.");
    int totalEntries = catalogId.Sections.Sum(s => s.Entries.Count);
    Assert(totalEntries == 45, "Catalog must contain 45 entries; got " + totalEntries);
    int changedMeanings = 0;
    for (int s = 0; s < catalogId.Sections.Count; s++)
    {
        var idSection = catalogId.Sections[s];
        var enSection = catalogEn.Sections[s];
        Assert(!string.IsNullOrWhiteSpace(enSection.Title) && enSection.Title != idSection.Title,
            "Section title must be translated for: " + idSection.Id);
        Assert(idSection.Entries.Count == enSection.Entries.Count, "Entry count mismatch in " + idSection.Id);
        for (int e = 0; e < idSection.Entries.Count; e++)
        {
            var idEntry = idSection.Entries[e];
            var enEntry = enSection.Entries[e];
            Assert(idEntry.Id == enEntry.Id, "Entry order must be stable.");
            Assert(idEntry.Arabic == enEntry.Arabic && idEntry.Latin == enEntry.Latin,
                "Arabic and Latin text must never be translated: " + idEntry.Id);
            Assert(!string.IsNullOrWhiteSpace(enEntry.Meaning), "English meaning is empty: " + idEntry.Id);
            if (enEntry.Meaning != idEntry.Meaning) changedMeanings++;
            Assert(enEntry.Meaning != idEntry.Meaning, "Every doa/dzikir meaning must have an English translation: " + idEntry.Id);
        }
    }
    Assert(changedMeanings == 45, "All 45 meanings must be translated, got " + changedMeanings);
    Assert(catalogEn.Find("doa")!.Entries.All(entry => !entry.SourceTitle.StartsWith("Doa ", StringComparison.Ordinal)) &&
           catalogEn.Find("doa")!.Entries.Any(entry => entry.SourceTitle.Contains("Supplication", StringComparison.Ordinal)),
        "Supplication source titles must follow the active language.");
    Assert(catalogEn.Find("dzikir-pagi")!.Entries.All(e => e.SourceTitle == "Morning dhikr") &&
           catalogEn.Find("dzikir-petang")!.Entries.All(e => e.SourceTitle == "Evening dhikr"),
        "Dzikir source titles must follow the active language instead of staying Indonesian.");

    // 4. AppSettings language persistence and normalization.
    var defaults = new AppSettings();
    Assert(defaults.Language == "id", "Fresh settings must default to Indonesian.");
    var english = new AppSettings { Language = "EN" };
    english.Normalize();
    Assert(english.Language == "en", "Language code must be normalized to lowercase.");
    string roundTrip = JsonSerializer.Serialize(english);
    Assert(roundTrip.Contains("\"language\":\"en\""), "Language must serialize into config.json.");
    var parsed = JsonSerializer.Deserialize<AppSettings>(roundTrip)!;
    parsed.Normalize();
    Assert(parsed.Language == "en", "Language must survive a settings round-trip.");
    var invalid = new AppSettings { Language = "../bad code" };
    invalid.Normalize();
    Assert(invalid.Language == "id", "Invalid language codes must normalize to Indonesian.");

    // 5. Language pack validation and installation through the same service the app uses.
    string packSource = Path.Combine(tempRoot, "pack-src");
    Directory.CreateDirectory(packSource);
    byte[] flagBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    File.WriteAllBytes(Path.Combine(packSource, "flag.png"), flagBytes);
    var packMeta = new Dictionary<string, object?>
    {
        ["schema"] = 1,
        ["code"] = "xx",
        ["native_name"] = "Bahasa Uji",
        ["english_name"] = "Test Language",
        ["culture"] = "id-ID",
        ["version"] = "1.0.0",
        ["min_app_version"] = "3.0.0",
        ["translator"] = "Contributor",
        ["flag"] = "flag.png"
    };
    File.WriteAllText(Path.Combine(packSource, "pack.json"), JsonSerializer.Serialize(packMeta));
    var testStrings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Keluar"] = "Keluar-Uji", ["Batal"] = "Batal-Uji" };
    File.WriteAllText(Path.Combine(packSource, "strings.json"), JsonSerializer.Serialize(testStrings));
    File.WriteAllText(Path.Combine(packSource, "dzikir-doa.json"),
        JsonSerializer.Serialize(new { schema = 1, entries = new Dictionary<string, object> { ["doa-01"] = new { meaning = "Uji arti" } } }));
    // Optional installer translation metadata must be allowed as data (and ignored by the app runtime).
    File.WriteAllText(Path.Combine(packSource, "installer.json"),
        JsonSerializer.Serialize(new { schema = 1, nsis_language = "Indonesian", native_name = "Bahasa Uji", strings = new Dictionary<string, string> { ["STR_INFO_DESKTOP"] = "Uji" } }));
    string packZipPath = Path.Combine(tempRoot, "xx.zip");
    ZipFile.CreateFromDirectory(packSource, packZipPath);
    byte[] packBytes = File.ReadAllBytes(packZipPath);
    string sha = Convert.ToHexString(SHA256.HashData(packBytes)).ToLowerInvariant();
    var entry = new LanguagePackCatalogEntry("xx", "Bahasa Uji", "Test Language", "id-ID", "1.0.0", "3.0.0", "Contributor", "xx.zip", packBytes.Length, sha);
    string indexJson = JsonSerializer.Serialize(new
    {
        schema = 1,
        packs = new[]
        {
            new Dictionary<string, object?>
            {
                ["code"] = "xx", ["native_name"] = "Bahasa Uji", ["english_name"] = "Test Language",
                ["culture"] = "id-ID", ["version"] = "1.0.0", ["min_app_version"] = "3.0.0",
                ["translator"] = "Contributor", ["file"] = "xx.zip", ["size"] = packBytes.Length, ["sha256"] = sha
            }
        }
    });
    string languagesDir = Path.Combine(tempRoot, "languages");
    var handler = new FakeHandler(new Dictionary<string, byte[]>
    {
        ["https://example.test/language-packs/index.json"] = Encoding.UTF8.GetBytes(indexJson),
        ["https://example.test/language-packs/xx.zip"] = packBytes
    });
    using var http = new HttpClient(handler);
    var catalog = await LanguagePackService.LoadCatalogAsync(http, new Uri("https://example.test/language-packs/index.json"));
    Assert(catalog.Ok && catalog.Packs.Count == 1 && catalog.Packs[0].Code == "xx", "Catalog must parse one pack.");
    var install = await LanguagePackService.InstallAsync(http, new Uri("https://example.test/language-packs/"), catalog.Packs[0], languagesDir, "3.0.0");
    Assert(install.Ok, "Valid language pack must install: " + install.Message);
    Assert(LanguagePackService.ValidatePackDirectory(Path.Combine(languagesDir, "xx"), "xx").Count == 0,
        "Installed pack must pass validation.");
    LocalizationService.Initialize("xx", languagesDir);
    Assert(LocalizationService.CurrentLanguage == "xx", "Installed pack language must become active.");
    Assert(LocalizationService.T("Keluar") == "Keluar-Uji", "Installed pack must provide translations.");
    Assert(LocalizationService.AvailableLanguages.Any(l => l.Code == "xx" && !l.IsBuiltIn), "Installed pack must appear in language list.");
    Assert(LocalizationService.SetLanguage("en") && LocalizationService.T("Keluar") == "Exit", "Built-in fallback must still work.");
    Assert(LanguagePackService.RemoveInstalledPack(languagesDir, "xx"), "Removing an installed pack must succeed.");
    Assert(!Directory.Exists(Path.Combine(languagesDir, "xx")), "Removed pack directory must be gone.");

    // 5b. Tampered pack must be rejected.
    var badEntry = entry with { Sha256 = new string('0', 64) };
    var badInstall = await LanguagePackService.InstallAsync(http, new Uri("https://example.test/language-packs/"), badEntry, languagesDir, "3.0.0");
    Assert(!badInstall.Ok && !Directory.Exists(Path.Combine(languagesDir, "xx")), "SHA-256 mismatch must reject the pack.");
    var tooNew = entry with { MinAppVersion = "9.0.0" };
    var tooNewResult = await LanguagePackService.InstallAsync(http, new Uri("https://example.test/language-packs/"), tooNew, languagesDir, "3.0.0");
    Assert(!tooNewResult.Ok, "Packs requiring a newer app must be rejected.");

    // 5c. Zip with path traversal or unexpected executable must be rejected.
    string badZip = Path.Combine(tempRoot, "bad.zip");
    using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Create))
    {
        var evil = archive.CreateEntry("../evil.txt");
        using var writer = new StreamWriter(evil.Open(), Encoding.UTF8);
        writer.Write("nope");
    }
    byte[] badZipBytes = File.ReadAllBytes(badZip);
    string badSha = Convert.ToHexString(SHA256.HashData(badZipBytes)).ToLowerInvariant();
    handler.Files["https://example.test/language-packs/bad.zip"] = badZipBytes;
    var badEntry2 = new LanguagePackCatalogEntry("yy", "Bad", "Bad", "id-ID", "1.0.0", null, "X", "bad.zip", badZipBytes.Length, badSha);
    var badZipResult = await LanguagePackService.InstallAsync(http, new Uri("https://example.test/language-packs/"), badEntry2, languagesDir, "3.0.0");
    Assert(!badZipResult.Ok && !Directory.Exists(Path.Combine(languagesDir, "yy")), "Unsafe zip entries must be rejected.");

    // 5d. Uninstaller language follows the last supported app language.
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("id", null) == "id",
        "Built-in Indonesian must be supported when the installer list is absent.");
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("en", "") == "en",
        "Built-in English must be supported when the installer list is empty.");
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("fr", "id,en,fr") == "fr",
        "A contributed installer language must be accepted when listed.");
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("pt-br", "id,en,pt-BR") == "pt-BR",
        "Matching must be case-insensitive but preserve the installer's registered code.");
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("fr", "id,en") is null,
        "A language pack not present in the installer must not be selected.");
    Assert(InstallerLanguageRegistry.ResolveInstallerLanguage("zz", null) is null,
        "Unknown language codes must not be synced.");
    string registryPath = @"Software\AyoJamaahSmokeTest_" + Guid.NewGuid().ToString("N");
    try
    {
        using (RegistryKey setup = Registry.CurrentUser.CreateSubKey(registryPath))
        {
            setup.SetValue(InstallerLanguageRegistry.LanguageValueName, "id");
            setup.SetValue(InstallerLanguageRegistry.SupportedLanguagesValueName, "id,en,fr");
        }
        Assert(InstallerLanguageRegistry.Sync("fr", registryPath), "Sync must write a supported app language.");
        using (RegistryKey check = Registry.CurrentUser.OpenSubKey(registryPath)!)
            Assert((check.GetValue(InstallerLanguageRegistry.LanguageValueName) as string) == "fr",
                "Supported app language must update InstallerLanguage.");
        Assert(!InstallerLanguageRegistry.Sync("de", registryPath),
            "Unsupported app language pack must not overwrite InstallerLanguage.");
        using (RegistryKey check = Registry.CurrentUser.OpenSubKey(registryPath)!)
            Assert((check.GetValue(InstallerLanguageRegistry.LanguageValueName) as string) == "fr",
                "Unsupported language must leave the previous installer language intact.");
        Assert(!InstallerLanguageRegistry.Sync("en", registryPath + "Missing"),
            "Portable/uninstalled state without registry key must not create installer values.");
        Assert(Registry.CurrentUser.OpenSubKey(registryPath + "Missing") is null,
            "Sync must not create the AyoJamaah registry key.");
        using (RegistryKey oldInstall = Registry.CurrentUser.OpenSubKey(registryPath, writable: true)!)
        {
            oldInstall.SetValue(InstallerLanguageRegistry.LanguageValueName, "id");
            oldInstall.DeleteValue(InstallerLanguageRegistry.SupportedLanguagesValueName, throwOnMissingValue: false);
        }
        Assert(InstallerLanguageRegistry.Sync("en", registryPath),
            "Installers without the supported list must fall back to built-in id/en.");
        using (RegistryKey check = Registry.CurrentUser.OpenSubKey(registryPath)!)
            Assert((check.GetValue(InstallerLanguageRegistry.LanguageValueName) as string) == "en",
                "Fallback sync must update InstallerLanguage to English.");
    }
    finally
    {
        Registry.CurrentUser.DeleteSubKeyTree(registryPath, throwOnMissingSubKey: false);
    }

    // 5e. Widget auto-contrast text color logic and settings.
    Assert(WidgetTextColorLogic.NormalizeMode(" AUTO ") == "auto" &&
           WidgetTextColorLogic.NormalizeMode("theme") == "theme" &&
           WidgetTextColorLogic.NormalizeMode("custom") == "custom" &&
           WidgetTextColorLogic.NormalizeMode("unknown") == "auto" &&
           WidgetTextColorLogic.NormalizeMode(null) == "auto",
        "Widget text color modes must normalize to auto/theme/custom with auto fallback.");
    Assert(WidgetTextColorLogic.NormalizeHexColor("#fff") == "#FFFFFF" &&
           WidgetTextColorLogic.NormalizeHexColor("22d3ee") == "#22D3EE" &&
           WidgetTextColorLogic.NormalizeHexColor("#12345") == "" &&
           WidgetTextColorLogic.NormalizeHexColor("red") == "" &&
           WidgetTextColorLogic.NormalizeHexColor(null) == "",
        "Widget text color hex normalization must accept RGB/RRGGBB and reject invalid input.");
    Assert(Math.Abs(WidgetTextColorLogic.RelativeLuminance(Colors.Black)) < 0.0001 &&
           Math.Abs(WidgetTextColorLogic.RelativeLuminance(Colors.White) - 1.0) < 0.0001 &&
           Math.Abs(WidgetTextColorLogic.ContrastRatio(Colors.Black, Colors.White) - 21.0) < 0.05,
        "Relative luminance and WCAG contrast ratio must be correct.");
    Color blended = WidgetTextColorLogic.Blend(Colors.White, Colors.Black, 0.3);
    Assert(blended.R is >= 75 and <= 78 && blended.G == blended.R && blended.B == blended.R,
        "Blend must composite tint over the backdrop with the given alpha.");
    Color effective = WidgetTextColorLogic.EffectiveBackground(Colors.White, Colors.Black, 30, acrylicActive: false);
    Assert(effective.R is >= 75 and <= 78,
        "Non-Acrylic effective background must use the opacity slider percentage.");
    Color acrylic = WidgetTextColorLogic.EffectiveBackground(Colors.White, Colors.Black, 100, acrylicActive: true);
    Assert(acrylic.R is >= 208 and <= 210,
        "Acrylic effective background must use the capped tint opacity.");
    Assert(WidgetTextColorLogic.AutoTextColor(Colors.Black) == WidgetTextColorLogic.AutoLight &&
           WidgetTextColorLogic.AutoTextColor(Colors.White) == WidgetTextColorLogic.AutoDark &&
           WidgetTextColorLogic.AutoTextColor(Color.FromRgb(40, 44, 52)) == WidgetTextColorLogic.AutoLight &&
           WidgetTextColorLogic.AutoTextColor(Color.FromRgb(220, 224, 230)) == WidgetTextColorLogic.AutoDark,
        "Auto contrast must pick near-white on dark backgrounds and near-black on light backgrounds.");
    ThemePalette lightPalette = ThemeCatalog.Get("light");
    WidgetTextColors autoColors = WidgetTextColorLogic.Resolve("auto", "", Colors.Black, lightPalette);
    Assert(autoColors.Primary == WidgetTextColorLogic.AutoLight && autoColors.Secondary == autoColors.Primary &&
           autoColors.Accent == autoColors.Primary,
        "Auto mode must use the contrast text color for every widget text role.");
    WidgetTextColors themeColors = WidgetTextColorLogic.Resolve("theme", "#22D3EE", Colors.Black, lightPalette);
    Assert(themeColors.Primary == WidgetTextColorLogic.FromHex(lightPalette.WidgetText) &&
           themeColors.Secondary == WidgetTextColorLogic.FromHex(lightPalette.WidgetMuted) &&
           themeColors.Accent == WidgetTextColorLogic.FromHex(lightPalette.WidgetAccent),
        "Theme mode must preserve the active theme widget colors.");
    WidgetTextColors customColors = WidgetTextColorLogic.Resolve("custom", "#22d3ee", Colors.Black, lightPalette);
    Color cyan = Color.FromRgb(0x22, 0xD3, 0xEE);
    Assert(customColors.Primary == cyan && customColors.Secondary == cyan && customColors.Accent == cyan,
        "Custom mode must apply the normalized color to every widget text role.");
    WidgetTextColors invalidCustom = WidgetTextColorLogic.Resolve("custom", "nope", Colors.White, lightPalette);
    Assert(invalidCustom.Primary == WidgetTextColorLogic.AutoDark,
        "Invalid custom color must fall back to automatic contrast.");
    Color halfBright = WidgetTextColorLogic.ScaleBrightness(cyan, 0.5);
    Assert(WidgetTextColorLogic.NormalizeHexColor("#22d3ee") == "#22D3EE" &&
           WidgetTextColorLogic.ToHexColor(cyan) == "#22D3EE" &&
           Math.Abs(halfBright.R - 17) <= 1 && Math.Abs(halfBright.G - 106) <= 1 && Math.Abs(halfBright.B - 119) <= 1,
        "Color picker helpers must convert colors to hex and scale brightness.");
    Assert(WidgetTextColorLogic.NormalizeBackgroundMode("CUSTOM") == "custom" &&
           WidgetTextColorLogic.NormalizeBackgroundMode("theme") == "theme" &&
           WidgetTextColorLogic.NormalizeBackgroundMode("unknown") == "theme" &&
           WidgetTextColorLogic.NormalizeBackgroundMode(null) == "theme",
        "Widget background mode must normalize to theme/custom with theme fallback.");
    Assert(WidgetTextColorLogic.ResolveBackgroundColor("custom", "#22d3ee", "#ffffff") == cyan &&
           WidgetTextColorLogic.ResolveBackgroundColor("theme", "#22D3EE", "#ffffff") == Colors.White &&
           WidgetTextColorLogic.ResolveBackgroundColor("custom", "invalid", "#ffffff") == Colors.White,
        "Custom widget background must resolve to the chosen color and fall back to theme when invalid.");
    var backgroundDefaults = AppSettings.CreateFreshInstall();
    Assert(backgroundDefaults.WidgetBackgroundMode == "theme" &&
           backgroundDefaults.TaskbarWidgetBackgroundMode == "theme" &&
           backgroundDefaults.WidgetBackgroundColor == "" &&
           backgroundDefaults.TaskbarWidgetBackgroundColor == "",
        "Fresh widget background settings must follow the theme.");
    var backgroundSettings = new AppSettings
    {
        WidgetBackgroundMode = "CUSTOM", WidgetBackgroundColor = "22d3ee",
        TaskbarWidgetBackgroundMode = "custom", TaskbarWidgetBackgroundColor = "#abc"
    };
    backgroundSettings.Normalize();
    Assert(backgroundSettings.WidgetBackgroundMode == "custom" && backgroundSettings.WidgetBackgroundColor == "#22D3EE" &&
           backgroundSettings.TaskbarWidgetBackgroundMode == "custom" && backgroundSettings.TaskbarWidgetBackgroundColor == "#AABBCC",
        "Custom background modes and colors must normalize.");
    backgroundSettings.WidgetBackgroundColor = "invalid";
    backgroundSettings.TaskbarWidgetBackgroundMode = "nonsense";
    backgroundSettings.Normalize();
    Assert(backgroundSettings.WidgetBackgroundMode == "theme" && backgroundSettings.WidgetBackgroundColor == "" &&
           backgroundSettings.TaskbarWidgetBackgroundMode == "theme",
        "Invalid custom background must clear to theme and unknown background modes must fall back to theme.");
    string backgroundSettingsJson = JsonSerializer.Serialize(new AppSettings
    {
        WidgetBackgroundMode = "custom", WidgetBackgroundColor = "#22D3EE",
        TaskbarWidgetBackgroundMode = "theme", TaskbarWidgetBackgroundColor = "#111827"
    });
    Assert(backgroundSettingsJson.Contains("\"widget_background_mode\":\"custom\"", StringComparison.Ordinal) &&
           backgroundSettingsJson.Contains("\"widget_background_color\":\"#22D3EE\"", StringComparison.Ordinal) &&
           backgroundSettingsJson.Contains("\"taskbar_widget_background_mode\":\"theme\"", StringComparison.Ordinal) &&
           backgroundSettingsJson.Contains("\"taskbar_widget_background_color\":\"#111827\"", StringComparison.Ordinal),
        "Widget background settings must persist under their config.json keys.");
    var effectDefaults = AppSettings.CreateFreshInstall();
    Assert(effectDefaults.WidgetBackgroundEffect == "auto" && effectDefaults.TaskbarWidgetBackgroundEffect == "auto" &&
           WidgetTextColorLogic.NormalizeBackgroundEffect("ACRYLIC") == "acrylic" &&
           WidgetTextColorLogic.NormalizeBackgroundEffect("plain") == "plain" &&
           WidgetTextColorLogic.NormalizeBackgroundEffect("nonsense") == "auto" &&
           WidgetTextColorLogic.WantsAcrylic("auto") && WidgetTextColorLogic.WantsAcrylic("acrylic") &&
           !WidgetTextColorLogic.WantsAcrylic("plain") &&
           WidgetTextColorLogic.IsAcrylicActive("auto", true) && !WidgetTextColorLogic.IsAcrylicActive("acrylic", false),
        "Widget background effects must normalize and map auto/acrylic/plain to Acrylic availability.");
    string effectSettingsJson = JsonSerializer.Serialize(new AppSettings
    {
        WidgetBackgroundEffect = "acrylic", TaskbarWidgetBackgroundEffect = "plain"
    });
    Assert(effectSettingsJson.Contains("\"widget_background_effect\":\"acrylic\"", StringComparison.Ordinal) &&
           effectSettingsJson.Contains("\"taskbar_widget_background_effect\":\"plain\"", StringComparison.Ordinal),
        "Widget background effect settings must persist under their config.json keys.");
    var textDefaults = AppSettings.CreateFreshInstall();
    Assert(textDefaults.WidgetTextMode == "auto" && textDefaults.TaskbarWidgetTextMode == "auto" &&
           textDefaults.WidgetTextColor == "" && textDefaults.TaskbarWidgetTextColor == "",
        "Fresh widget text color settings must default to auto with no custom hex.");
    var textSettings = new AppSettings
    {
        WidgetTextMode = "CUSTOM", WidgetTextColor = "22d3ee",
        TaskbarWidgetTextMode = "custom", TaskbarWidgetTextColor = "#abc"
    };
    textSettings.Normalize();
    Assert(textSettings.WidgetTextMode == "custom" && textSettings.WidgetTextColor == "#22D3EE" &&
           textSettings.TaskbarWidgetTextMode == "custom" && textSettings.TaskbarWidgetTextColor == "#AABBCC",
        "Custom widget text color modes and colors must normalize.");
    textSettings.WidgetTextColor = "invalid";
    textSettings.TaskbarWidgetTextMode = "nonsense";
    textSettings.Normalize();
    Assert(textSettings.WidgetTextMode == "auto" && textSettings.WidgetTextColor == "" &&
           textSettings.TaskbarWidgetTextMode == "auto",
        "Invalid custom color must clear to auto and unknown modes must fall back to auto.");
    string textSettingsJson = JsonSerializer.Serialize(new AppSettings
    {
        WidgetTextMode = "custom", WidgetTextColor = "#22D3EE",
        TaskbarWidgetTextMode = "theme", TaskbarWidgetTextColor = "#FFFFFF"
    });
    Assert(textSettingsJson.Contains("\"widget_text_mode\":\"custom\"", StringComparison.Ordinal) &&
           textSettingsJson.Contains("\"widget_text_color\":\"#22D3EE\"", StringComparison.Ordinal) &&
           textSettingsJson.Contains("\"taskbar_widget_text_mode\":\"theme\"", StringComparison.Ordinal) &&
           textSettingsJson.Contains("\"taskbar_widget_text_color\":\"#FFFFFF\"", StringComparison.Ordinal),
        "Widget text color settings must persist under their config.json keys.");
    Assert(WidgetTextColorLogic.FallbackBackdropColor(true, systemDark: true) !=
           WidgetTextColorLogic.FallbackBackdropColor(true, systemDark: false) &&
           WidgetTextColorLogic.FallbackBackdropColor(false, systemDark: true) !=
           WidgetTextColorLogic.FallbackBackdropColor(false, systemDark: false),
        "Sampler fallback must distinguish system light and dark backdrops for both widgets.");

    // 6. Source-level integration assertions for the title bar, About page, installer, and contributor docs.
    string repoRoot = FindRepoRoot();
    string mainXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "MainWindow.xaml"));
    Assert(mainXaml.Contains("WindowChrome", StringComparison.Ordinal), "Main window must use a custom title bar via WindowChrome.");
    Assert(mainXaml.Contains("LanguageButton", StringComparison.Ordinal) &&
           mainXaml.Contains("LanguageButton_OnClick", StringComparison.Ordinal),
        "Title bar must contain the language flag button.");
    Assert(mainXaml.Contains("CloseChromeButton", StringComparison.Ordinal), "Custom title bar must have a close button.");
    string mainCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "MainWindow.xaml.cs"));
    Assert(!mainXaml.Contains("MinimizeChromeButton", StringComparison.Ordinal) &&
           !mainCode.Contains("MinimizeChromeButton", StringComparison.Ordinal),
        "Title bar must not duplicate the tray-hide action with a separate minimize button.");
    Assert(mainXaml.Contains("AppBranding.WindowTitle", StringComparison.Ordinal),
        "Custom title bar must show the app name with its version.");
    Assert(mainCode.Contains("ShowLanguageMenu", StringComparison.Ordinal) &&
           mainCode.Contains("LanguageManagerWindow", StringComparison.Ordinal),
        "Language menu must offer download/manage language packs.");
    string aboutXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "AboutWindow.xaml"));
    string aboutCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "AboutWindow.xaml.cs"));
    Assert(aboutXaml.Contains("ContributeTranslationButton", StringComparison.Ordinal),
        "About window must expose the translation contribution button.");
    Assert(aboutCode.Contains("translation.html", StringComparison.Ordinal) &&
           aboutCode.Contains("madinalani@gmail.com", StringComparison.Ordinal),
        "About contribution button must open the website guide and keep the email visible.");
    string nsi = File.ReadAllText(Path.Combine(repoRoot, "installer", "nsis", "AyoJamaah.nsi"));
    Assert(nsi.Contains("MUI_LANGUAGE \"English\"", StringComparison.Ordinal) &&
           nsi.Contains("MUI_LANGUAGE \"Indonesian\"", StringComparison.Ordinal),
        "Installer must declare Indonesian and English MUI languages.");
    Assert(nsi.Contains("MUI_LANGDLL_DISPLAY", StringComparison.Ordinal) &&
           nsi.Contains("MUI_LANGDLL_ALLLANGUAGES", StringComparison.Ordinal) &&
           nsi.Contains("AYOJAMAAH_LANGUAGE_CODE_FROM_ID", StringComparison.Ordinal) &&
           nsi.Contains("InitialLanguage", StringComparison.Ordinal) &&
           !nsi.Contains("LanguagePageCreate", StringComparison.Ordinal),
        "Installer must choose its language in .onInit through the MUI dialog and pass it to the app.");
    Assert(File.Exists(Path.Combine(repoRoot, "installer", "generate_installer_languages.py")) &&
           File.Exists(Path.Combine(repoRoot, "installer", "apply_installer_language.py")) &&
           File.Exists(Path.Combine(repoRoot, "docs", "translations", "template", "installer.json")),
        "Contributed installer language generator, apply script, and template must exist.");
    Assert(nsi.Contains("AYOJAMAAH_INSTALLER_LANGUAGES", StringComparison.Ordinal) &&
           nsi.Contains("\"InstallerLanguages\"", StringComparison.Ordinal),
        "Installer must record its supported language codes so the app can sync the uninstaller language.");
    string appCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "App.xaml.cs"));
    Assert(appCode.Contains("InstallerLanguageRegistry.Sync", StringComparison.Ordinal) &&
           appCode.Contains("SyncUninstallerLanguage(Settings.Language)", StringComparison.Ordinal) &&
           appCode.Contains("SyncUninstallerLanguage(option.Code)", StringComparison.Ordinal),
        "App must sync InstallerLanguage at startup and after every language change.");
    Assert(mainXaml.Contains("WidgetColorOverlay", StringComparison.Ordinal) &&
           mainXaml.Contains("WidgetColorOverlayCard", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayTextModeBox", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayBackgroundModeBox", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayTextColorBox", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayBackgroundColorBox", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayEffectBox", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayOpacitySlider", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayPreviewModeTabs", StringComparison.Ordinal) &&
           mainXaml.Contains("OverlayTaskbarPreviewArea", StringComparison.Ordinal) &&
           mainXaml.Contains("WidgetColorSettingsButton", StringComparison.Ordinal) &&
           mainXaml.Contains("TaskbarWidgetColorSettingsButton", StringComparison.Ordinal) &&
           mainXaml.Contains("MaxLength=\"7\"", StringComparison.Ordinal) &&
           !mainXaml.Contains("WidgetTextModeBox", StringComparison.Ordinal) &&
           !mainXaml.Contains("TaskbarWidgetTextModeBox", StringComparison.Ordinal) &&
           !mainXaml.Contains("WidgetBackgroundModeBox", StringComparison.Ordinal) &&
           !mainXaml.Contains("TaskbarWidgetBackgroundModeBox", StringComparison.Ordinal) &&
           !mainXaml.Contains("ColorPickerDialog", StringComparison.Ordinal),
        "Settings must expose one sticky color overlay with text, background, opacity, effect, and preview controls instead of inline pickers.");
    Assert(mainCode.Contains("OpenColorOverlay", StringComparison.Ordinal) &&
           mainCode.Contains("CloseColorOverlay", StringComparison.Ordinal) &&
           mainCode.Contains("ApplyOverlayLivePreview", StringComparison.Ordinal) &&
           mainCode.Contains("RefreshOverlayPreview", StringComparison.Ordinal) &&
           mainCode.Contains("TryValidateFormAppearance", StringComparison.Ordinal) &&
           mainCode.Contains("BuildOverlayPreviewVisuals", StringComparison.Ordinal) &&
           mainCode.Contains("OverlayEffectBox_SelectionChanged", StringComparison.Ordinal) &&
           mainCode.Contains("ApplyWidgetBackgroundEffectPreview", StringComparison.Ordinal) &&
           mainCode.Contains("ApplyTaskbarBackgroundEffectPreview", StringComparison.Ordinal),
        "MainWindow must implement the transactional sticky overlay, live previews, effect selection, and form-level validation.");
    Assert(appCode.Contains("ApplyWidgetBackgroundEffectPreview", StringComparison.Ordinal) &&
           appCode.Contains("ApplyTaskbarBackgroundEffectPreview", StringComparison.Ordinal) &&
           appCode.Contains("EffectiveWidgetBackgroundEffect", StringComparison.Ordinal) &&
           appCode.Contains("SetBackgroundEffect", StringComparison.Ordinal) &&
           appCode.Contains("TaskbarWidgetBackgroundEffect = EffectiveTaskbarBackgroundEffect", StringComparison.Ordinal),
        "App must propagate background effect previews and saved effects to desktop and taskbar widgets.");
    Assert(appCode.Contains("ApplyWidgetTextColorPreview", StringComparison.Ordinal) &&
           appCode.Contains("ApplyTaskbarTextColorPreview", StringComparison.Ordinal) &&
           appCode.Contains("SetTextColor", StringComparison.Ordinal) &&
           appCode.Contains("TaskbarWidgetTextMode = EffectiveTaskbarTextMode", StringComparison.Ordinal),
        "App must propagate text color settings and previews to desktop and taskbar widgets.");
    string widgetCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "ScheduleWidgetWindow.cs"));
    Assert(widgetCode.Contains("RefreshAutoContrast", StringComparison.Ordinal) &&
           widgetCode.Contains("WidgetBackgroundSampler.SampleOrFallback", StringComparison.Ordinal) &&
           widgetCode.Contains("ApplyResolvedTextColors", StringComparison.Ordinal),
        "Desktop widget must auto-sample its backdrop and resolve contrast colors.");
    string taskbarVisualCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "TaskbarPanelContentVisual.cs"));
    string samplerCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "WidgetBackgroundSampler.cs"));
    Assert(taskbarVisualCode.Contains("RefreshAutoContrast", StringComparison.Ordinal) &&
           taskbarVisualCode.Contains("ApplyTextAppearance", StringComparison.Ordinal) &&
           samplerCode.Contains("WdaExcludeFromCapture", StringComparison.Ordinal) &&
           samplerCode.Contains("DwmFlush", StringComparison.Ordinal),
        "Taskbar visual and background sampler must implement automatic contrast sampling.");
    Assert(File.Exists(Path.Combine(repoRoot, "docs", "TRANSLATION_ID.md")) &&
           File.Exists(Path.Combine(repoRoot, "docs", "TRANSLATION_EN.md")) &&
           File.Exists(Path.Combine(repoRoot, "docs", "CHANGELOG_EN.md")) &&
           File.Exists(Path.Combine(repoRoot, "site", "translation.html")) &&
           File.Exists(Path.Combine(repoRoot, "site", "language-packs", "index.json")),
        "Contributor guide, English changelog, website page, and language-pack catalog must exist.");
    string trayCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "TrayService.cs"));
    Assert(trayCode.Contains("RefreshLanguage()", StringComparison.Ordinal) &&
           trayCode.Contains("LocalizationService.T", StringComparison.Ordinal),
        "Tray context menu must refresh its localized headers when the language changes.");
    string releaseCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "ReleaseNotesWindow.xaml.cs"));
    Assert(releaseCode.Contains("CHANGELOG_EN.md", StringComparison.Ordinal) &&
           releaseCode.Contains("LanguageChanged", StringComparison.Ordinal),
        "Changelog window must load English notes and react to language changes.");
    string repairXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "MainWindow.xaml"));
    int gregorianStart = repairXaml.IndexOf("Masehi / Gregorian", StringComparison.Ordinal);
    int selectedPanel = repairXaml.IndexOf("Name=\"SelectedDatePanel\"", gregorianStart, StringComparison.Ordinal);
    int notePos = repairXaml.IndexOf("Name=\"GregorianCalendarNote\"", selectedPanel, StringComparison.Ordinal);
    int borderEnd = repairXaml.IndexOf("</Border>", selectedPanel, StringComparison.Ordinal);
    Assert(selectedPanel >= 0 && notePos > selectedPanel && notePos < borderEnd,
        "Gregorian legend and note must be grouped inside the white rounded summary card like the Hijri calendar.");
    string csproj = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "PrayerAutomation.UI.csproj"));
    Assert(csproj.Contains("<Version>3.0.0</Version>", StringComparison.Ordinal), "App version must be 3.0.0.");
    int overlayCloseStart = mainXaml.IndexOf("Name=\"OverlayCloseButton\"", StringComparison.Ordinal);
    Assert(overlayCloseStart >= 0 &&
           mainXaml.IndexOf("Content=\"Tutup\"", overlayCloseStart, StringComparison.Ordinal) is var overlayCloseContent &&
           overlayCloseContent > overlayCloseStart && overlayCloseContent - overlayCloseStart < 220,
        "Color overlay close button must use the localized text button like other child windows, not an X glyph.");
    string mapDialogXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "LocationMapDialog.xaml"));
    string mapDialogCode = File.ReadAllText(Path.Combine(repoRoot, "src", "PrayerAutomation.UI", "LocationMapDialog.xaml.cs"));
    Assert(mapDialogXaml.Contains("WindowStyle=\"None\"", StringComparison.Ordinal) &&
           mapDialogXaml.Contains("x:Name=\"CloseMapButton\"", StringComparison.Ordinal) &&
           mapDialogXaml.Contains("Content=\"Tutup\"", StringComparison.Ordinal) &&
           mapDialogCode.Contains("CloseMap_Click", StringComparison.Ordinal) &&
           mapDialogCode.Contains("OnHeaderMouseLeftButtonDown", StringComparison.Ordinal),
        "Location map dialog must use the themed header with the same Tutup/Close button as other child windows.");

    Console.WriteLine("PASS: localization manifest/parity/format, 45 doa/dzikir English meanings with untouched Arabic/Latin, settings persistence, language pack validation/install/removal/security, title bar/About/installer/docs integration, version 3.0.0.");
}
finally
{
    try { Directory.Delete(tempRoot, recursive: true); } catch { }
}

static int CheckPack(string folder)
{
    string full = Path.GetFullPath(folder);
    var errors = new List<string>(LanguagePackService.ValidatePackDirectory(full));
    string root = FindRepoRoot();
    Dictionary<string, string> canonical = ReadMap(Path.Combine(root, "src", "PrayerAutomation.UI", "Localization", "strings.id.json"));
    Dictionary<string, string>? pack = null;
    string stringsPath = Path.Combine(full, "strings.json");
    if (File.Exists(stringsPath))
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(stringsPath));
            JsonElement element = doc.RootElement;
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("strings", out JsonElement wrapped))
                element = wrapped;
            pack = element.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
        }
        catch (JsonException ex) { errors.Add("strings.json tidak dapat dibaca: " + ex.Message); }
    }
    if (pack is not null)
    {
        foreach (string key in canonical.Keys)
        {
            if (!pack.TryGetValue(key, out string? value)) errors.Add("Kunci terjemahan hilang: " + key);
            else if (string.IsNullOrWhiteSpace(value)) errors.Add("Terjemahan kosong: " + key);
            else if (!Placeholders(key).SetEquals(Placeholders(value))) errors.Add("Placeholder tidak cocok: " + key);
        }
        foreach (string key in pack.Keys)
            if (!canonical.ContainsKey(key)) errors.Add("Kunci tidak dikenal (periksa ejaan): " + key);
    }
    try
    {
        using JsonDocument baseDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "PrayerAutomation.UI", "Data", "dzikir-doa.json")));
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement section in baseDoc.RootElement.GetProperty("sections").EnumerateArray())
            foreach (JsonElement entry in section.GetProperty("entries").EnumerateArray())
                needed.Add(entry.GetProperty("id").GetString() ?? string.Empty);
        HashSet<string> translated = [];
        string doaPath = Path.Combine(full, "dzikir-doa.json");
        if (File.Exists(doaPath))
        {
            using JsonDocument doaDoc = JsonDocument.Parse(File.ReadAllText(doaPath));
            foreach (JsonProperty property in doaDoc.RootElement.GetProperty("entries").EnumerateObject())
            {
                bool hasMeaning = property.Value.ValueKind == JsonValueKind.Object &&
                    property.Value.TryGetProperty("meaning", out JsonElement meaning) &&
                    meaning.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(meaning.GetString());
                if (hasMeaning) translated.Add(property.Name);
                else errors.Add("Arti doa kosong: " + property.Name);
            }
        }
        foreach (string id in needed)
            if (!translated.Contains(id)) errors.Add("Id doa/dzikir belum diterjemahkan: " + id);
    }
    catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
    {
        errors.Add("Data doa/dzikir sumber/paket tidak dapat dibaca: " + ex.Message);
    }
    if (errors.Count == 0)
    {
        Console.WriteLine($"PASS: paket bahasa {Path.GetFileName(full)} valid ({canonical.Count} kunci teks, 45 arti doa/dzikir, bendera, metadata).");
        return 0;
    }
    foreach (string error in errors) Console.WriteLine("FAIL: " + error);
    Console.WriteLine($"{errors.Count} masalah ditemukan.");
    return 1;
}

static Dictionary<string, string> ReadMap(string path)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    if (doc.RootElement.TryGetProperty("strings", out JsonElement strings))
    {
        return strings.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
    }
    return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
}

static HashSet<int> Placeholders(string text)
{
    var result = new HashSet<int>();
    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\{(\d+)(?::[^}]*)?\}"))
        result.Add(int.Parse(m.Groups[1].Value));
    return result;
}

static void AssertTr(string source, string expectedEnglish, string label)
{
    string actual = LocalizationService.T(source);
    Assert(actual == expectedEnglish, label + " must translate to English. Expected: " + expectedEnglish + " | Got: " + actual);
    string repeat = LocalizationService.T(expectedEnglish);
    Assert(repeat == expectedEnglish, label + " English output must be translation-idempotent. Got: " + repeat);
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static string FindRepoRoot()
{
    DirectoryInfo? dir = new(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "src", "PrayerAutomation.UI", "MainWindow.xaml"))) return dir.FullName;
        dir = dir.Parent;
    }
    throw new InvalidOperationException("Repository root not found.");
}

internal sealed class FakeHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files { get; } = files;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Files.TryGetValue(request.RequestUri!.AbsoluteUri, out byte[]? bytes))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
