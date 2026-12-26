using System.Text.Json;
using PrayerAutomation.UI;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("GAGAL: " + message);
    Console.WriteLine("OK: " + message);
}

static double ChannelLuminance(byte value)
{
    double channel = value / 255d;
    return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}

static double RelativeLuminance(string hex)
{
    string value = hex.TrimStart('#');
    return 0.2126 * ChannelLuminance(Convert.ToByte(value.Substring(0, 2), 16)) +
           0.7152 * ChannelLuminance(Convert.ToByte(value.Substring(2, 2), 16)) +
           0.0722 * ChannelLuminance(Convert.ToByte(value.Substring(4, 2), 16));
}

static double ContrastRatio(string first, string second)
{
    double a = RelativeLuminance(first);
    double b = RelativeLuminance(second);
    return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
}

Assert(AppDateTimeFormat.Date("2026-11-22") == "22 Nov 2026", "Tanggal snapshot memakai format 22 Nov 2026.");
Assert(AppDateTimeFormat.DateTime(new DateTime(2026, 11, 25, 8, 10, 0)) == "25 Nov 2026 08.10",
    "Waktu pengingat memakai format 25 Nov 2026 08.10.");
Assert(AppDateTimeFormat.TryParseTime("08.10", out TimeSpan eightTen) && eightTen == new TimeSpan(8, 10, 0),
    "Jam HH.mm dapat dibaca.");
Assert(AppDateTimeFormat.NormalizeTime("8:5", "08.10") == "08.05", "Jam fallback dinormalisasi ke HH.mm.");

AppSettings settings = AppSettings.CreateFreshInstall();
Assert(settings.SunnahFastingReminderTime == "16.00" && settings.PublicHolidayReminderTime == "08.10" &&
       settings.IslamicHolidayReminderTime == "08.10" && settings.NoFastReminderTime == "16.00" &&
       settings.MorningDzikirReminderTime == "08.10" &&
       settings.EveningDzikirReminderTime == "17.00", "Default 16.00 untuk puasa dan larangan puasa besok; 08.10/17.00 untuk lainnya.");
Assert(settings.ReminderRepeatSeconds == 300 && settings.ReminderRepeatCount == 3,
    "Jeda ulang default 300 detik dan maksimal 3 kali.");
Assert(settings.SunnahFastingReminderEnabled && settings.PublicHolidayReminderEnabled &&
       settings.IslamicHolidayReminderEnabled && settings.NoFastReminderEnabled &&
       settings.MorningDzikirReminderEnabled &&
       settings.EveningDzikirReminderEnabled, "Enam pengingat tambahan aktif pada instal baru.");

settings.ReminderRepeatSeconds = 1;
settings.ReminderRepeatCount = 99;
settings.MorningDzikirReminderTime = "25.90";
settings.Normalize();
Assert(settings.ReminderRepeatSeconds == 30 && settings.ReminderRepeatCount == 10 &&
       settings.MorningDzikirReminderTime == "08.10", "Nilai pengingat di luar rentang dinormalisasi.");

settings.FullOfflineDataEnabled = true;
string settingsJson = JsonSerializer.Serialize(settings);
AppSettings? restoredSettings = JsonSerializer.Deserialize<AppSettings>(settingsJson);
Assert(restoredSettings is not null && restoredSettings.FullOfflineDataEnabled,
    "Centang paket data lengkap ikut tersimpan di config.");

string defaultHostModeJson = JsonSerializer.Serialize(AppSettings.CreateFreshInstall());
Assert(defaultHostModeJson.Contains("\"taskbar_widget_host_mode\":\"auto\"", StringComparison.Ordinal) &&
       !defaultHostModeJson.Contains("taskbar_widget_mode", StringComparison.Ordinal),
    "New settings must persist taskbar_widget_host_mode=auto and drop the retired taskbar_widget_mode key.");
AppSettings legacyHostMode = JsonSerializer.Deserialize<AppSettings>(
    "{\"taskbar_widget_mode\":\"popup\",\"taskbar_widget_host_mode\":\"embedded\"}")!;
legacyHostMode.Normalize();
Assert(legacyHostMode.TaskbarWidgetHostMode == "embedded" &&
       !JsonSerializer.Serialize(legacyHostMode).Contains("taskbar_widget_mode", StringComparison.Ordinal),
    "The host mode setting must persist while the retired taskbar_widget_mode key is removed.");
AppSettings legacyOnly = JsonSerializer.Deserialize<AppSettings>("{\"taskbar_widget_mode\":\"popup\"}")!;
legacyOnly.Normalize();
Assert(legacyOnly.TaskbarWidgetHostMode == "auto",
    "A legacy popup taskbar_widget_mode must normalize to the safe Auto host mode.");
AppSettings invalidHostMode = JsonSerializer.Deserialize<AppSettings>("{\"taskbar_widget_host_mode\":\"native\"}")!;
invalidHostMode.Normalize();
Assert(invalidHostMode.TaskbarWidgetHostMode == "auto",
    "An unknown or retired native host mode must normalize to Auto.");
AppSettings overlayHostMode = JsonSerializer.Deserialize<AppSettings>("{\"taskbar_widget_host_mode\":\"overlay\"}")!;
overlayHostMode.Normalize();
Assert(overlayHostMode.TaskbarWidgetHostMode == "overlay",
    "A valid overlay host mode must survive normalization.");

DateTime reminderDate = new(2026, 11, 25, 0, 0, 0, DateTimeKind.Unspecified);
CalendarObservance[] todayObservances =
[
    new(0, "Tahun Baru Masehi", "Tahun Baru Masehi", CalendarObservanceKind.PublicHoliday)
];
CalendarObservance[] tomorrowObservances =
[
    new(16, "Ayyamul Bidh — puasa sunnah (13–15 Hijriyah)", "Ayyamul Bidh", CalendarObservanceKind.SunnahFast)
];
IReadOnlyList<AdditionalReminderGroup> groups = AdditionalReminderLogic.BuildGroups(
    AppSettings.CreateFreshInstall(), reminderDate, todayObservances, tomorrowObservances);
Assert(groups.Count == 3, "08.10 gabungan observansi, 16.00 puasa besok, 17.00 dzikir petang.");
AdditionalReminderGroup morning = groups.Single(item => item.Time == new TimeSpan(8, 10, 0));
Assert(morning.Message.Contains("25 Nov 2026 08.10", StringComparison.Ordinal) &&
       morning.Message.Contains("Tahun Baru Masehi (hari libur nasional)", StringComparison.Ordinal) &&
       morning.Message.Contains("Dzikir pagi", StringComparison.Ordinal) &&
       !morning.Message.Contains("Ayyamul Bidh", StringComparison.Ordinal),
    "Popup 08.10 memuat kejadian hari ini tanpa menyertakan puasa besok.");
AdditionalReminderGroup fasting = groups.Single(item => item.Time == new TimeSpan(16, 0, 0));
Assert(fasting.Key == "2026-11-25|16.00" &&
       fasting.Message.Contains("25 Nov 2026 16.00", StringComparison.Ordinal) &&
       fasting.Message.Contains("Besok, 26 Nov 2026: Ayyamul Bidh (puasa sunnah)", StringComparison.Ordinal),
    "Puasa sunnah mengingatkan 26 Nov 2026 pukul 16.00 dengan key tanggal eksekusi 25 Nov 2026.");
Assert(groups.Single(item => item.Time == new TimeSpan(17, 0, 0)).Message.Contains("Dzikir petang", StringComparison.Ordinal),
    "Dzikir petang tetap menjadi popup terpisah pukul 17.00.");
Assert(fasting.NavigationTarget is null && morning.NavigationTarget == "morning" &&
       morning.NavigationLabel == "Buka dzikir pagi" &&
       groups.Single(item => item.Time == new TimeSpan(17, 0, 0)).NavigationTarget == "evening",
    "Popup dzikir membawa target navigasi pagi/petang sesuai konteks.");

CalendarObservance[] tasyrikTomorrow =
[
    new(15, "Hari Tasyriq — tidak berpuasa (11–13 Zulhijah)", "Tasyrik", CalendarObservanceKind.NoFast)
];
IReadOnlyList<AdditionalReminderGroup> tasyrikGroups = AdditionalReminderLogic.BuildGroups(
    AppSettings.CreateFreshInstall(), reminderDate, [], tasyrikTomorrow);
AdditionalReminderGroup tasyrik = tasyrikGroups.Single(item => item.Time == new TimeSpan(16, 0, 0));
Assert(tasyrik.Message.Contains("Besok, 26 Nov 2026: Tasyrik (dilarang berpuasa)", StringComparison.Ordinal) &&
       tasyrikGroups.Where(item => item.Time == new TimeSpan(8, 10, 0))
           .All(item => !item.Message.Contains("Tasyrik", StringComparison.Ordinal)),
    "Hari Tasyriq masuk pengingat larangan puasa besok, bukan peringatan hari ini.");

CalendarObservance[] maulidToday =
[
    new(6, "Maulid Nabi Muhammad SAW — perkiraan", "Maulid Nabi", CalendarObservanceKind.ReligiousEvent)
];
AdditionalReminderGroup maulid = AdditionalReminderLogic.BuildGroups(
        AppSettings.CreateFreshInstall(), reminderDate, maulidToday, [])
    .Single(item => item.Time == new TimeSpan(8, 10, 0));
Assert(maulid.Message.Contains("Maulid Nabi (peringatan Islam)", StringComparison.Ordinal) &&
       !maulid.Message.Contains("puasa sunnah", StringComparison.Ordinal),
    "Peringatan Islam hanya muncul sebagai peringatan hari ini.");

CalendarObservance[] eidToday =
[
    new(8, "Idulfitri — perkiraan; tidak berpuasa", "Idulfitri", CalendarObservanceKind.EidNoFast)
];
IReadOnlyList<AdditionalReminderGroup> eidGroups = AdditionalReminderLogic.BuildGroups(
    AppSettings.CreateFreshInstall(), reminderDate, eidToday, []);
Assert(eidGroups.Single(item => item.Time == new TimeSpan(8, 10, 0)).Message
           .Contains("Idulfitri (hari raya Id)", StringComparison.Ordinal) &&
       eidGroups.All(item => item.Time != new TimeSpan(16, 0, 0)),
    "Idulfitri masuk kategori hari libur/Id, bukan puasa sunnah atau peringatan Islam.");

CalendarObservance[] seninToday =
[
    new(18, "Puasa sunnah Senin", "Puasa Senin", CalendarObservanceKind.SunnahFast)
];
Assert(AdditionalReminderLogic.BuildGroups(AppSettings.CreateFreshInstall(), reminderDate, seninToday, [])
        .All(item => !item.Message.Contains("Puasa Senin", StringComparison.Ordinal)),
    "Puasa Senin bukan hari besar Islam dan tidak muncul pada popup hari ini.");

DateTime lateTick = new(2026, 11, 25, 18, 23, 0, DateTimeKind.Unspecified);
IReadOnlyList<AdditionalReminderGroup> lateGroups = AdditionalReminderLogic.BuildGroups(
    AppSettings.CreateFreshInstall(), lateTick, todayObservances, tomorrowObservances);
Assert(lateGroups.Single(item => item.Time == new TimeSpan(16, 0, 0)).Message
        .Contains("25 Nov 2026 16.00", StringComparison.Ordinal),
    "Stempel popup memakai jam jadwal, bukan jam saat pemeriksaan berjalan.");

AppSettings combinedDzikir = AppSettings.CreateFreshInstall();
combinedDzikir.SunnahFastingReminderEnabled = false;
combinedDzikir.PublicHolidayReminderEnabled = false;
combinedDzikir.IslamicHolidayReminderEnabled = false;
combinedDzikir.EveningDzikirReminderTime = combinedDzikir.MorningDzikirReminderTime;
IReadOnlyList<AdditionalReminderGroup> combinedGroups = AdditionalReminderLogic.BuildGroups(
    combinedDzikir, reminderDate, [], []);
Assert(combinedGroups.Count == 1 &&
       combinedGroups[0].NavigationTarget == "dzikir" &&
       combinedGroups[0].NavigationLabel == "Buka Dzikir & Doa" &&
       combinedGroups[0].Message.Contains("Dzikir pagi", StringComparison.Ordinal) &&
       combinedGroups[0].Message.Contains("Dzikir petang", StringComparison.Ordinal),
    "Dzikir pagi dan petang yang bersamaan menjadi satu popup dengan navigasi tab Dzikir & Doa.");

AppSettings customTimes = AppSettings.CreateFreshInstall();
customTimes.PublicHolidayReminderTime = "07.00";
IReadOnlyList<AdditionalReminderGroup> splitGroups = AdditionalReminderLogic.BuildGroups(
    customTimes, reminderDate, todayObservances, tomorrowObservances);
Assert(splitGroups.Count == 4,
    "Jadwal pada jam berbeda tetap menghasilkan popup terpisah.");

DateTime scheduled = reminderDate.AddHours(16);
Assert(AdditionalReminderLogic.DueCycle(scheduled.AddMinutes(-1), scheduled, 300, 3) == -1,
    "Jadwal yang belum tiba belum menghasilkan pengingat.");
Assert(AdditionalReminderLogic.DueCycle(scheduled.AddMinutes(2), scheduled, 300, 3) == 0,
    "Jadwal yang baru terlewat dua menit berada pada siklus awal.");
Assert(AdditionalReminderLogic.DueCycle(scheduled.AddMinutes(15), scheduled, 300, 3) == 3,
    "Perulangan dihitung sejak jadwal terlewat, bukan sejak popup ditutup.");
Assert(AdditionalReminderLogic.DueCycle(scheduled.AddMinutes(15), scheduled, 300, 0) == 0,
    "Jadwal terlewat tetap muncul sekali walaupun pengulangan dimatikan.");

Assert(ReminderDeliveryLogic.Decide(180, 3, false) == ReminderDeliveryAction.Show &&
       ReminderDeliveryLogic.Decide(1, 3, false) == ReminderDeliveryAction.Show,
    "Pengingat tampil pada batas awal dan akhir jendela menit yang dipilih.");
Assert(ReminderDeliveryLogic.Decide(0, 3, false) == ReminderDeliveryAction.Skip &&
       ReminderDeliveryLogic.Decide(-1, 3, false) == ReminderDeliveryAction.Skip &&
       ReminderDeliveryLogic.Decide(181, 3, false) == ReminderDeliveryAction.Skip &&
       ReminderDeliveryLogic.Decide(60, 0, false) == ReminderDeliveryAction.Skip,
    "Waktu yang sudah lewat, di luar jendela, atau menit nol tidak menghasilkan pengingat baru.");
Assert(ReminderDeliveryLogic.Decide(120, 3, true) == ReminderDeliveryAction.Defer &&
       ReminderDeliveryLogic.Decide(120, 3, null) == ReminderDeliveryAction.Show,
    "Sesi terkunci menunda pengingat; status kunci yang tidak diketahui tidak menahannya.");
Assert(ReminderDeliveryLogic.FormatMessage("{prayer} {time} {minutes_before} {location} {prayer_key}",
        "Dhuhr", "Dzuhur", new TimeSpan(12, 15, 0), 3, "Bandung") == "Dzuhur 12:15 3 Bandung Dhuhr",
    "Pratinjau dan pengingat nyata memakai pemformat pesan yang sama.");
Assert(ReminderDeliveryLogic.FormatMessage(" ", "Dhuhr", "Dzuhur", new TimeSpan(12, 15, 0), 3, "Bandung")
        .Contains("Dzuhur", StringComparison.Ordinal),
    "Templat kosong jatuh ke pesan bawaan yang menyebut nama sholat.");

string popupSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReminderPopup.cs"));
Assert(popupSource.Contains("public static void ShowCustom", StringComparison.Ordinal) &&
       popupSource.Contains("Hentikan pengingat ini untuk hari ini", StringComparison.Ordinal) &&
       popupSource.Contains("Ingatkan lagi", StringComparison.Ordinal),
    "Popup pengingat tambahan memakai tombol ✕ hentikan dan tombol ingat lagi.");
Assert(popupSource.Contains("MaxVisiblePopups = 3", StringComparison.Ordinal) &&
       popupSource.Contains("PendingPrayerPopups", StringComparison.Ordinal) &&
       popupSource.Contains("PendingAdditionalPopups", StringComparison.Ordinal) &&
       popupSource.Contains("QueuePopup(popup)", StringComparison.Ordinal) &&
       popupSource.Contains("PumpQueue();", StringComparison.Ordinal),
    "Maksimal 3 popup aktif; antrean sholat diprioritaskan dan antrean tambahan terpisah.");
Assert(popupSource.Contains("requiredHeight > availableHeight", StringComparison.Ordinal) &&
       popupSource.Contains("popup.Hide();", StringComparison.Ordinal) &&
       popupSource.Contains("PopupGap = 8", StringComparison.Ordinal) &&
       popupSource.Contains("ScreenMargin = 16", StringComparison.Ordinal),
    "Popup baru masuk antrean bila ruang vertikal tidak cukup, sehingga tidak bertabrakan.");
Assert(popupSource.Contains("ReminderPopupNavigate", StringComparison.Ordinal) &&
       popupSource.Contains("_onNavigate?.Invoke()", StringComparison.Ordinal) &&
       popupSource.Contains("if (popup._stopKey is null) popup._closeTimer?.Start();", StringComparison.Ordinal),
    "Tombol buka dzikir tersedia dan timer auto-close 12 detik hanya berjalan saat popup sholat tampil.");
Assert(popupSource.Contains("Action? onShown", StringComparison.Ordinal) &&
       popupSource.Contains("popup._onShown?.Invoke();", StringComparison.Ordinal) &&
       popupSource.IndexOf("popup.Opacity = 1;", StringComparison.Ordinal) <
       popupSource.IndexOf("popup._onShown?.Invoke();", StringComparison.Ordinal),
    "Callback log baru dipanggil setelah popup benar-benar terlihat, bukan saat masih dalam antrean.");
string additionalSchedulerSource = File.ReadAllText(
    Path.Combine(AppContext.BaseDirectory, "AdditionalReminderScheduler.cs"));
Assert(additionalSchedulerSource.Contains("now.Date.AddDays(1)", StringComparison.Ordinal) &&
       additionalSchedulerSource.Contains("OpenDzikirTab", StringComparison.Ordinal) &&
       additionalSchedulerSource.Contains("group.NavigationTarget", StringComparison.Ordinal),
    "Penjadwal memakai observansi besok dan meneruskan navigasi dzikir ke popup.");
Assert(additionalSchedulerSource.Contains("reminder.additional.show", StringComparison.Ordinal),
    "Popup pengingat tambahan yang benar-benar tampil dicatat di log.");
string loggerSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReminderScheduler.cs"));
Assert(loggerSource.Contains("DateTimeOffset.Now:O} INFO", StringComparison.Ordinal) &&
       !loggerSource.Contains("DateTimeOffset.UtcNow:O} INFO", StringComparison.Ordinal),
    "Semua baris INFO log memakai waktu lokal sistem.");
Assert(loggerSource.Contains("ReminderDeliveryLogic.Decide", StringComparison.Ordinal) &&
       loggerSource.Contains("FlushDeferred", StringComparison.Ordinal) &&
       loggerSource.Contains("reminder.deferred", StringComparison.Ordinal) &&
       loggerSource.Contains("reminder.show", StringComparison.Ordinal),
    "Penjadwal sholat menunda popup saat sesi terkunci dan mencatat tampil serta penundaannya.");
string offlineSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OfflineDataDownloadService.cs"));
Assert(offlineSource.Contains("installed.json", StringComparison.Ordinal) &&
       offlineSource.Contains("WriteInstalledMetadata(staging, manifest)", StringComparison.Ordinal) &&
       !offlineSource.Contains("tersedia dari cache", StringComparison.Ordinal),
    "Metadata snapshot ditulis saat unduh dan status lama dihapus.");
Assert(offlineSource.Contains("InstallDirectory", StringComparison.Ordinal) &&
       offlineSource.Contains("MigrateLegacyV3Cache", StringComparison.Ordinal) &&
       offlineSource.Contains("IsUpdateAvailableAsync", StringComparison.Ordinal),
    "Paket baru memakai folder netral dan membandingkan versi manifest.");
string mainSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml.cs"));
Assert(mainSource.Contains("PersistFullOfflineDataChoice", StringComparison.Ordinal) &&
       mainSource.Contains("OfflinePackStatus.Installed(_offlinePackVersion)", StringComparison.Ordinal) &&
       mainSource.Contains("UpdateOfflineDataControls", StringComparison.Ordinal) &&
       mainSource.Contains("_offlineDataUpdateAvailable", StringComparison.Ordinal) &&
       mainSource.Contains("DzikirDoaLink_RequestNavigate", StringComparison.Ordinal),
    "Checkbox, status versi, gating versi, dan tautan kredit tersambung di jendela utama.");
Assert(mainSource.Contains("_savedFormBaseline[FullOfflineDataDraftIndex] = enabled", StringComparison.Ordinal),
    "Centang paket data hanya memperbarui baseline checkbox, bukan seluruh form.");
Assert(mainSource.Contains("bool isChecked = !canDownload || _settings.FullOfflineDataEnabled;", StringComparison.Ordinal) &&
       mainSource.Contains("if (_loadingSettings || _offlineDataDownloadCancellation is not null) return;", StringComparison.Ordinal) &&
       mainSource.Contains("candidate.FullOfflineDataEnabled = _settings.FullOfflineDataEnabled;", StringComparison.Ordinal),
     "Paket lengkap tetap dicentang saat tombol terkunci walau pengaturan direset; status terpasang tidak menjadi izin unduh.");
Assert(mainSource.Contains("DownloadFullDataCheckBox.IsEnabled = false;", StringComparison.Ordinal) &&
       mainSource.Contains("DownloadFullDataButton.IsEnabled = true;", StringComparison.Ordinal) &&
       mainSource.Contains("DownloadFullDataButton.Content = \"Batalkan unduhan\";", StringComparison.Ordinal),
    "Saat unduhan dimulai, checkbox dinonaktifkan dan tombol unduhan tetap aktif untuk membatalkan.");
int populateStart = mainSource.IndexOf("private void PopulateSettingsForm()", StringComparison.Ordinal);
int populateEnd = mainSource.IndexOf("private string Correction(", populateStart, StringComparison.Ordinal);
string populateForm = populateStart >= 0 && populateEnd > populateStart
    ? mainSource[populateStart..populateEnd]
    : string.Empty;
Assert(!populateForm.Contains("DownloadFullDataButton.IsEnabled = _settings.FullOfflineDataEnabled", StringComparison.Ordinal) &&
       populateForm.Contains("UpdateOfflineDataControls();", StringComparison.Ordinal),
    "PopulateSettingsForm tidak mengaktifkan tombol unduh dari centang; gating memakai status paket.");
Assert(mainSource.Contains("checkedSnapshot == _offlinePackSnapshot", StringComparison.Ordinal) &&
       mainSource.Contains("checkedVersion == _offlinePackVersion", StringComparison.Ordinal) &&
       mainSource.Contains("checkedComplete == _offlinePackComplete", StringComparison.Ordinal),
    "Hasil pemeriksaan manifest yang selesai setelah unduhan tidak mengaktifkan ulang tombol.");
Assert(OfflinePackStatus.Installed(3) ==
       "Data tambahan v3 terpasang. Data lokasi, batas wilayah, dan zona waktu bisa dipakai tanpa internet." &&
       !OfflinePackStatus.Installed(3).Contains("Nov 2026", StringComparison.Ordinal),
    "Status paket lengkap menampilkan versi v3, bukan tanggal snapshot.");
Assert(OfflinePackStatus.LocationOnly(2) ==
       "Paket lokasi global v2 belum memuat batas wilayah. Pencarian kota masih memakai data bawaan.",
    "Status cache lokasi saja menampilkan versi v2.");
Assert(OfflinePackStatus.IncompleteCache.Contains("tidak lengkap", StringComparison.Ordinal) &&
       OfflinePackStatus.IncompleteCache.Contains("Unduh ulang", StringComparison.Ordinal),
    "Cache paket yang tidak lengkap memberi pesan unduh ulang yang jelas.");
Assert(LockScreenRestoreStatus.ForMode(LockScreenBackgroundMode.Picture) ==
       "Windows mengonfirmasi gambar sebelumnya. Periksa tampilannya pada layar kunci dan layar masuk.",
    "Status Picture membedakan konfirmasi Windows dari tampilan sebenarnya.");
Assert(LockScreenRestoreStatus.ForMode(LockScreenBackgroundMode.Spotlight).Contains("Kunci layar sekali lagi", StringComparison.Ordinal) &&
       LockScreenRestoreStatus.ForMode(LockScreenBackgroundMode.Slideshow).Contains("Kunci layar sekali lagi", StringComparison.Ordinal),
    "Status Spotlight dan Slideshow meminta kunci layar sekali lagi.");
Assert(!LockScreenRestoreStatus.ForMode(LockScreenBackgroundMode.Spotlight).Contains("basi", StringComparison.OrdinalIgnoreCase) &&
       !LockScreenRestoreStatus.ForMode(LockScreenBackgroundMode.Slideshow).Contains("cache", StringComparison.OrdinalIgnoreCase),
    "Status pemulihan tidak memakai istilah teknis.");
Assert(mainSource.Contains("result = await app.RestoreLockScreenNowAsync();", StringComparison.Ordinal) &&
       mainSource.Contains("RefreshLockScreenSafety(LockScreenStatus.Text);", StringComparison.Ordinal),
    "Tombol Kembalikan gambar semula mempertahankan pesan pemulihan per mode.");
Assert(mainSource.Contains("RestoreLastTabs()", StringComparison.Ordinal) &&
       mainSource.Contains("_settings.LastMainTabIndex", StringComparison.Ordinal) &&
       mainSource.Contains("_settings.LastDzikirTabIndex", StringComparison.Ordinal) &&
       mainSource.Contains("MainTabs.SelectedIndex = 2", StringComparison.Ordinal) &&
       mainSource.Contains("MainTabs.SelectedIndex = 3", StringComparison.Ordinal),
    "Tab terakhir dipulihkan; Dzikir memakai indeks 2 dan Pengaturan menjadi tab terakhir (3).");
Assert(!mainSource.Contains("if (!TrySaveSettings() && !ConfirmUnsavedSettingsChanges()) return;", StringComparison.Ordinal) &&
       mainSource.Contains("InitializeReminderTimePickers()", StringComparison.Ordinal),
    "Tutup ke tray dan minimize menanyakan draft sebelum menyimpan; picker jam dipasang saat jendela dibuat.");
Assert(mainSource.Contains("TryReminder_Click", StringComparison.Ordinal) &&
       mainSource.Contains("ReminderDeliveryLogic.FormatMessage", StringComparison.Ordinal),
    "Tombol Tampilkan contoh popup memakai pesan form tanpa menjalankan penyimpanan pengaturan.");
Assert(mainSource.Contains("candidate.NoFastReminderEnabled", StringComparison.Ordinal) &&
       mainSource.Contains("candidate.NoFastReminderTime", StringComparison.Ordinal) &&
       mainSource.Contains("destination.NoFastReminderTime", StringComparison.Ordinal) &&
       mainSource.Contains("LaranganPuasaReminderCheckBox.IsChecked", StringComparison.Ordinal),
    "Pengingat larangan puasa dimuat, divalidasi, disimpan, dan disalin.");
Assert(mainSource.Contains("_hasHijriSelection", StringComparison.Ordinal) &&
       mainSource.Contains("UpdateHijriSelection();", StringComparison.Ordinal) &&
       mainSource.Contains("UpdateHijriDateButton(cellDate, button, today);", StringComparison.Ordinal) &&
       mainSource.Contains("\"HijriTodayRing-\"", StringComparison.Ordinal) &&
       mainSource.Contains("RestoreHijriSelection(year, calendarToday)", StringComparison.Ordinal) &&
       mainSource.Contains("SelectHijriDate(todayHijri.Year, todayHijri.Month, todayHijri.Day, calendarToday.Date)", StringComparison.Ordinal),
    "Klik tanggal Hijriyah mewarnai ulang cell terpilih, dan tampilan pertama menyorot tanggal hari ini seperti kalender Masehi.");

string mainXaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml"));
Assert(mainXaml.Contains("AutomationProperties.AutomationId=\"TryReminderButton\"", StringComparison.Ordinal) &&
       mainXaml.Contains("Content=\"Tampilkan contoh popup\"", StringComparison.Ordinal) &&
       mainXaml.Contains("Click=\"TryReminder_Click\"", StringComparison.Ordinal),
    "Tombol Tampilkan contoh popup tersedia di pengaturan dan terhubung ke handler.");
string[] hourIds = ["SunnahFastingTimeBox", "PublicHolidayTimeBox", "IslamicHolidayTimeBox",
    "LaranganPuasaTimeBox", "MorningDzikirTimeBox", "EveningDzikirTimeBox"];
string[] minuteIds = ["SunnahFastingMinuteBox", "PublicHolidayMinuteBox", "IslamicHolidayMinuteBox",
    "LaranganPuasaMinuteBox", "MorningDzikirMinuteBox", "EveningDzikirMinuteBox"];
Assert(hourIds.All(id => mainXaml.Contains($"AutomationProperties.AutomationId=\"{id}\"", StringComparison.Ordinal)) &&
       minuteIds.All(id => mainXaml.Contains($"AutomationProperties.AutomationId=\"{id}\"", StringComparison.Ordinal)) &&
       mainXaml.Contains("AutomationProperties.AutomationId=\"LaranganPuasaReminderCheckBox\"", StringComparison.Ordinal),
    "Enam pemilih jam dan menit serta checkbox larangan puasa tersedia.");
Assert(mainXaml.Contains("DzikirDoaLink", StringComparison.Ordinal) &&
       mainXaml.Contains("DynamicResource AccentBrush", StringComparison.Ordinal) &&
       mainXaml.Contains("{Binding EntryTitle}", StringComparison.Ordinal) &&
       mainXaml.Contains("FontSize=\"20\"", StringComparison.Ordinal) &&
       mainXaml.Contains("SelectionChanged=\"DzikirDoaTabs_SelectionChanged\"", StringComparison.Ordinal),
    "Hyperlink mengikuti tema, judul doa terikat dan diperbesar, dan sub-tab dzikir tercatat.");
Assert(!mainXaml.Contains("Pengingat puasa untuk esok hari.", StringComparison.Ordinal) &&
       !mainXaml.Contains("Pengingat larangan berpuasa untuk esok hari.", StringComparison.Ordinal) &&
       !mainXaml.Contains("Batas waktu dzikir pagi.", StringComparison.Ordinal) &&
       !mainXaml.Contains("Pengingat peringatan Islam hari ini.", StringComparison.Ordinal) &&
       mainXaml.Split("Maksimal tiga jendela pengingat tampil sekaligus.", StringSplitOptions.None).Length - 1 == 1 &&
       !mainXaml.Contains("10 menit setelah jam masuk kantor", StringComparison.Ordinal) &&
       !mainXaml.Contains("selepas Ashar sebelum menjelang malam", StringComparison.Ordinal),
    "Baris bantuan per pengingat tidak diulang; catatan jadwal pengingat tampil sekali tanpa detail jam kantor atau jam default.");
string legend = "Larangan puasa / Tasyrik";
string islamicLegend = "Peringatan Islam";
Assert(mainXaml.Split(legend, StringSplitOptions.None).Length - 1 == 2 &&
       mainXaml.Split(islamicLegend, StringSplitOptions.None).Length - 1 == 2 &&
       !mainXaml.Contains("Tasyrik / larangan puasa", StringComparison.Ordinal) &&
       !mainXaml.Contains("Text=\"Peringatan\"", StringComparison.Ordinal),
    "Legenda Masehi dan Hijriyah memakai istilah yang sama.");
string traySource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TrayService.cs"));
string appSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "App.xaml.cs"));
Assert(traySource.Contains("Pengaturan", StringComparison.Ordinal) &&
       traySource.Contains("Dzikir & Doa", StringComparison.Ordinal),
    "Menu systray memuat Pengaturan dan shortcut Dzikir & Doa.");
Assert(appSource.Contains("internal void OpenDzikir()", StringComparison.Ordinal) &&
       appSource.Contains("internal void OpenDzikirTab(string target)", StringComparison.Ordinal),
    "App membuka tab Dzikir dari systray dan sub-tab dari popup pengingat.");
Assert(appSource.Contains("_reminders?.FlushDeferred()", StringComparison.Ordinal) &&
       appSource.Contains("SessionSwitchReason.SessionUnlock", StringComparison.Ordinal),
    "Buka kunci sesi mengeluarkan pengingat sholat yang tertunda.");
string diagnosticsSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StorageMaintenance.cs"));
Assert(diagnosticsSource.Contains("Menit pengingat sholat", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("PublicHolidayReminderEnabled", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("IslamicHolidayReminderEnabled", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("SunnahFastingReminderEnabled", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("NoFastReminderEnabled", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("MorningDzikirReminderEnabled", StringComparison.Ordinal) &&
       diagnosticsSource.Contains("EveningDzikirReminderEnabled", StringComparison.Ordinal),
    "Ekspor diagnostik memuat menit dan keenam saklar pengingat tambahan.");

using JsonDocument catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "dzikir-doa.json")));
JsonElement root = catalog.RootElement;
Assert(root.GetProperty("schema").GetInt32() == 1, "Skema data dzikir-doa adalah 1.");
JsonElement sections = root.GetProperty("sections");
Assert(sections.GetArrayLength() == 3, "Data memuat tiga bagian: dzikir pagi, dzikir petang, dan doa.");
foreach (JsonElement section in sections.EnumerateArray())
{
    string sectionId = section.GetProperty("id").GetString() ?? string.Empty;
    Assert(new[] { "dzikir-pagi", "dzikir-petang", "doa" }.Contains(sectionId),
        "Bagian " + sectionId + " dikenal.");
    Assert(!string.IsNullOrWhiteSpace(section.GetProperty("credit").GetString()), "Bagian " + sectionId + " memuat kredit.");
    int count = 0;
    foreach (JsonElement entry in section.GetProperty("entries").EnumerateArray())
    {
        count++;
        Assert(!string.IsNullOrWhiteSpace(entry.GetProperty("arabic").GetString()),
            "Entri " + sectionId + "#" + count + " memuat teks Arab.");
        Assert(!string.IsNullOrWhiteSpace(entry.GetProperty("meaning").GetString()),
            "Entri " + sectionId + "#" + count + " memuat arti.");
        string? entryTitle = entry.TryGetProperty("entry_title", out JsonElement titleElement)
            ? titleElement.GetString()
            : null;
        if (sectionId == "doa")
        {
            Assert(!string.IsNullOrWhiteSpace(entryTitle) &&
                   !string.Equals(entryTitle, entry.GetProperty("source_title").GetString(), StringComparison.Ordinal),
                "Entri doa " + count + " memakai judul deskriptif buatan, bukan judul halaman sumber.");
        }
        else
        {
            Assert(string.IsNullOrWhiteSpace(entryTitle),
                "Entri dzikir " + sectionId + "#" + count + " tidak diberi judul buatan.");
        }
        string source = entry.GetProperty("source_url").GetString() ?? string.Empty;
        Assert(Uri.TryCreate(source, UriKind.Absolute, out Uri? sourceUri) &&
               sourceUri.Scheme == Uri.UriSchemeHttps &&
               string.Equals(sourceUri.Host, "rumaysho.com", StringComparison.OrdinalIgnoreCase),
            "Entri " + sectionId + "#" + count + " memuat tautan kredit Rumaysho.");
    }
    Assert(count > 0, "Bagian " + sectionId + " tidak kosong.");
    Console.WriteLine("INFO: " + sectionId + " memuat " + count + " entri.");
}

string[] darkThemeIds = ["dark", "nord", "dracula"];
foreach (ThemePalette palette in ThemeCatalog.All)
{
    string callout = ThemeCatalog.CalloutBackground(palette);
    if (darkThemeIds.Contains(palette.Id))
    {
        Assert(callout != palette.SurfaceAlt,
            "Callout tema gelap " + palette.Id + " harus berbeda dari SurfaceAlt.");
        double ratio = ContrastRatio(callout, palette.Surface);
        Assert(ratio >= 1.25,
            "Callout tema gelap " + palette.Id + " harus memiliki kontras minimal 1,25:1; aktual " +
            ratio.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ":1.");
    }
    else
    {
        Assert(callout == palette.SurfaceAlt,
            "Callout tema terang " + palette.Id + " harus tetap memakai SurfaceAlt.");
    }
}
foreach (ThemePalette palette in ThemeCatalog.All)
    Assert(ThemeCatalog.IsDark(palette) == darkThemeIds.Contains(palette.Id),
        "Klasifikasi tema gelap untuk " + palette.Id + " tidak sesuai.");

ThemePalette classicTheme = ThemeCatalog.Get("classic");
Assert(ThemeCatalog.CardGroupHeaderBackground(classicTheme) == classicTheme.Canvas,
    "Header kartu classic memakai warna shell canvas.");
Assert(ThemeCatalog.CardGroupHeaderBorder(classicTheme) == "Transparent",
    "Header kartu classic bergaya legend Windows 98 tidak memakai kotak border.");
Assert(ThemeCatalog.CardGroupHeaderThickness(classicTheme) == 0,
    "Header kartu classic bergaya legend Windows 98 memakai border 0 px.");
ThemePalette xpTheme = ThemeCatalog.Get("xp");
Assert(ThemeCatalog.CardGroupHeaderBackground(xpTheme) == "#FFFFFF" &&
       ThemeCatalog.CardGroupHeaderBorder(xpTheme) == "#003C74" &&
       ThemeCatalog.CardGroupHeaderThickness(xpTheme) == 1,
    "Header kartu Windows XP memakai bentuk tombol Luna bergaris biru.");
foreach (ThemePalette palette in ThemeCatalog.All.Where(item => item.Id is not ("classic" or "xp")))
{
    Assert(ThemeCatalog.CardGroupHeaderBackground(palette) == "Transparent",
        "Header kartu tema " + palette.Id + " tetap transparan.");
    Assert(ThemeCatalog.CardGroupHeaderBorder(palette) == "Transparent",
        "Border header kartu tema " + palette.Id + " tetap transparan.");
    Assert(ThemeCatalog.CardGroupHeaderThickness(palette) == 0,
        "Header kartu tema " + palette.Id + " tidak menambah border.");
}

Console.WriteLine("Semua pemeriksaan tambahan 2.6.0 lulus.");

namespace PrayerAutomation.UI
{
    // Minimal stand-in: PrayerUiLogic needs this record, not the full schedule service.
    internal sealed record PrayerEntry(string Key, string Label, TimeSpan Time);
}
