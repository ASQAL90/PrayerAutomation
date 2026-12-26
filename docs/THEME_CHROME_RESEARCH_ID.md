# Riset Gaya Tombol, Tab, Header, dan Titlebar per Tema

Tanggal: 26 Desember 2026. Ruang lingkup: delapan tema bawaan (`light`, `dark`, `classic`, `xp`, `macos`, `adwaita`, `nord`, `dracula`) pada jendela utama, jendela anak, dialog, dan overlay warna. Dokumen ini adalah hasil riset sebelum perubahan template; belum ada template tombol/tab/titlebar yang diubah untuk riset ini.

## Ringkasan

Saat ini tema baru mengganti warna, radius kartu, dan header `CardGroup` Classic. Bentuk tombol, tab, tombol caption, dan titlebar masih memakai template bawaan WPF/Aero2 yang sama untuk semua tema. Akibatnya tema Windows Classic, Windows XP Luna, macOS, dan Adwaita belum terasa seperti sistem operasinya; Nord/Dracula pun hanya berbeda palet. Hasil audit visual delapan tema ada di `D:\AyoJamaah-work\visual\theme-audit\settings-contact.png` dan `overview-contact.png`.

Rekomendasi: satu set template yang digerakkan resource tema (`DynamicResource`) untuk tombol, tab, header kartu, titlebar, dan tombol caption. Dengan begitu perilaku, aksesibilitas, dan pengujian kontras tetap satu jalur, sementara bentuk/radius/gradien mengikuti tema.

## Kondisi saat ini

| Bagian | Implementasi sekarang | Akibat untuk tema OS |
| --- | --- | --- |
| Token tema | `ThemePalette` di `ThemeCatalog.cs` menyimpan warna, radius kartu, dan warna widget | Tidak ada token radius tombol/tab, gradien, bevel, atau font kontrol |
| Tombol | Style implisit `App.xaml` hanya mengatur `Background`, `Foreground`, `BorderBrush`, trigger hover/pressed/disabled; template tetap Aero2 | Classic tidak berbevel 3D, XP tidak bergradien/Tahoma, macOS/Adwaita tidak membulat, Nord/Dracula tetap kotak |
| Tab | Style implisit `TabItem` hanya mengubah warna; template default WPF | Semua tema memakai tab datar Aero2; XP tidak punya tab bergradien dengan garis oranye, Classic tidak punya tab berbevel |
| Header kartu | `CardGroup` memakai `CardHeader*`; hanya Classic yang diberi latar abu-abu berbingkai | Tab Ringkasan sempat beda karena kartu "Jadwal hari ini" bukan `GroupBox`; sudah diseragamkan menjadi `CardGroup` |
| Titlebar utama | `ChromeCaptionButton`/`ChromeCloseButton` di `MainWindow.xaml` memakai radius 5 dan hover merah hardcoded `#C42B1C` | Tidak mengikuti gaya Classic/XP/macOS/Adwaita/dark theme |
| Header jendela anak | Header kustom memakai `SurfaceBrush`; beberapa jendela masih memakai titlebar native Windows | Titlebar tidak seragam dengan tema aplikasi |
| Overlay | `OverlayButton`, `OverlaySegmentButton`, `OverlaySwatchButton` sudah memakai resource warna tema, radius 2 | Warna sudah sinkron, bentuk masih datar untuk semua tema |

Catatan pengujian yang membatasi: `VisualAcceptanceSmoke` dan `PrayerUiLogicSmoke` saat ini secara eksplisit mewajibkan template tab default WPF dan menolak sudut membulat. Aturan itu perlu diubah menjadi pemeriksaan kontras dan bentuk per tema bila tab bertema diterapkan.

## Gaya acuan tiap sistem operasi

- **Windows Classic**: sudut 0, tombol abu-abu berbevel 3D (tepi atas/kiri terang, bawah/kanan gelap), titlebar biru tua `#000080` dengan teks putih tebal, tombol caption kotak abu-abu, tab aktif berbevel dan menyatu dengan panel.
- **Windows XP Luna**: tombol radius 3 px, gradien putih ke `#ECE9D8`, border `#003C74`, hover/fokus oranye `#F8B330`/`#FCE8BD`; tombol primer biru bergradien; tab sudut atas 3 px dengan gradien putih-krem dan garis atas oranye saat aktif; titlebar biru bergradien (`#3D95FF → #0054E3 → #0144D0`), teks putih tebal, tombol tutup merah bergradien radius 3; font kontrol Tahoma.
- **macOS**: radius 6 px; tombol standar putih/abu-abu dengan border rambut dan bayangan halus, tombol default biru aksen dengan teks putih; tab sudut atas membulat, tab aktif putih dan tab nonaktif abu-abu; titlebar netral dengan garis bawah tipis dan tombol tutup merah bulat.
- **Linux Adwaita**: radius 6 px; tombol datar `#ebebeb` berborder `#cdc7c2`, hover lebih terang, pressed lebih gelap; tombol aksi utama (`suggested-action`) biru aksen; headerbar terang dengan bayangan bawah, tombol tutup bulat; tab sudut atas 6 px dengan tab aktif putih/aksen.
- **Nord / Dracula**: datar dan gelap, radius 4 px, border tipis, hover `SurfaceAlt`, pressed memakai `AccentBrush`/`AccentTextBrush`; titlebar gelap dengan border tipis; tanpa gradien atau bevel.
- **Light / Dark**: gaya modern Windows 11 yang sekarang dipertahankan, ditambah radius 4 px dan pressed aksen; titlebar 36 px, tombol caption radius 5, hover tutup merah.

## Matriks usulan

| Tema | Radius kontrol | Tombol | Tab | Header kartu | Titlebar & tombol caption |
| --- | --- | --- | --- | --- | --- |
| `light`, `dark` | 4 | Latar `Surface`, border `AppBorder`, pressed aksen, tombol default aksen | Sudut atas 4, tab aktif `Accent`, nonaktif `Surface` | Transparan seperti sekarang | 36 px, `AppBackground`, tombol caption radius 5, tutup merah |
| `classic` | 0 | Bevel 3D abu-abu, pressed gelap, default border hitam 2 px | Bevel kotak, tab aktif terangkat/abu-abu | Latar `Canvas` + border `Border` | Biru tua `#000080`, teks putih, tombol kotak bevel |
| `xp` | 3 | Gradien putih→`#ECE9D8`, border `#003C74`, hover oranye; default/primer biru Luna | Sudut atas 3, gradien putih-krem, garis oranye saat aktif/hover | Bentuk kapsul/tombol XP: radius 3, gradien putih→`#F0F0EA`, border `#003C74`, teks biru tua | Gradien biru Luna, teks putih, tombol tutup merah radius 3 |
| `macos` | 6 | Putih/abu-abu berbayang halus; default biru aksen teks putih | Sudut atas 6, tab aktif putih, nonaktif abu-abu | Transparan, judul tebal | Netral `#F6F6F6`, garis bawah tipis, tutup merah bulat |
| `adwaita` | 6 | Datar `#EBEBEB`, border `#CDC7C2`, hover terang, pressed gelap; aksi utama biru aksen | Sudut atas 6, tab aktif putih dengan aksen | Transparan, judul tebal | Headerbar `#FFFFFF`/`#EBEBEB`, garis bawah, tutup bulat |
| `nord`, `dracula` | 4 | Latar `Surface`, border `AppBorder`, hover `SurfaceAlt`, pressed aksen | Sudut atas 4, tab aktif memakai aksen | Transparan | `SurfaceAlt`, border bawah, tutup mengikuti aksen/merah |

## Status tombol yang wajib dibedakan

- **Primer/default** (`Simpan pengaturan`, `Pakai warna`, `Simpan`): pada XP memakai gradien biru Luna; macOS/Adwaita memakai aksen; Classic memakai border hitam 2 px; tema datar memakai aksen.
- **Bahaya** (`Buang perubahan`): gaya khusus dengan border/teks merah tema (`ErrorTextBrush`) dan latar merah transparan; tetap kontras minimal 4.5:1.
- **Sekunder** (`Batal`, `Tutup`, `Keluar`, `Kembali mengedit`, tombol pengaturan lain): mengikuti gaya tombol standar tema.
- **Tombol caption** (`Tutup jendela` X di titlebar utama): Classic kotak abu-abu, XP merah membulat, macOS/Adwaita bulat, Nord/Dracula dan Light/Dark mengikuti palet.
- **Overlay warna**: tetap memakai 30 DIP dan logika `OverlaySelection`; hanya radius, gradien, dan bevel yang mengikuti token tema.

## Pendekatan teknis

1. **Template berbasis resource (disarankan).** `ThemeManager.Apply` mengisi token tambahan: `ControlCornerRadius`, `ButtonBackgroundBrush`, `ButtonHoverBrush`, `ButtonPressedBrush`, `ButtonBorderBrush`, `ButtonDefaultBackgroundBrush`, `ButtonBevelBrush`, `TabCornerRadius`, `TabBackgroundBrush`, `TabSelectedBrush`, `TabSelectedAccentBrush`, `CardHeader*`, `TitleBarBackgroundBrush`, `TitleBarForegroundBrush`, `TitleBarBorderBrush`, `CaptionButtonCornerRadius`, `CaptionCloseBrush`. `App.xaml` memakai satu template tombol dan satu template `TabItem` yang membaca token itu; tidak ada duplikasi delapan template.
2. **Style per peran.** Tambahkan style `PrimaryButton` dan `DangerButton` di `App.xaml`, lalu pasang pada `SaveSettingsButton`, `OverlayApplyButton`, `SaveButton` (UnsavedChanges), `ConfirmMapPointButton` untuk primer dan `DiscardButton`/`DiscardRecoveryButton` untuk bahaya.
3. **Titlebar bersama.** Pindahkan latar, foreground, border, radius, dan warna hover/tutup ke resource; pakai di `MainWindow.xaml` dan header kustom jendela anak. Untuk jendela yang masih memakai titlebar native (`LanguageManagerWindow`, `UnsavedChangesDialog`, `LockScreenHistoryCleanupWindow`, `ColorPickerDialog`, `ConfirmDialog`), putuskan apakah diubah ke header kustom atau hanya diatur mode gelap DWM.
4. **Header XP.** `CardGroup` memakai token header yang sama; Classic tetap kotak abu-abu, XP memakai bentuk tombol/kapsul Luna, tema lain transparan atau judul tebal.

## Dampak pengujian

- Perbarui `VisualAcceptanceSmoke` dan `PrayerUiLogicSmoke` yang sekarang menolak template tab kustom dan sudut membulat; ganti dengan pemeriksaan bahwa setiap tema memakai token bentuk yang benar dan teks tetap memenuhi kontras.
- `ControlStateContrastSmoke`, `RenderedTextContrast`, `FormTypographySmoke`, dan probe visual delapan tema harus dijalankan ulang; ambil tangkapan layar semua tema untuk tombol, tab, header, titlebar, dan dialog.
- `ThemeControlChrome` perlu disesuaikan agar tidak menimpa bevel/gradien template baru, tetapi tetap memperbaiki kontrol yang baru terlihat (perbaikan `IsVisibleChanged` tetap dipakai).

## Riset ulang dari sumber resmi dan aset tema (26 Desember 2026)

Riset diperbarui setelah umpan balik bahwa tab Classic kurang 3D/terpotong dan tema OS lain perlu lebih mirip aslinya. Aset tema di mesin uji (`C:\Windows\Resources\Themes`) hanya berisi Aero/Dark/Spotlight dan `aero.msstyles`; tidak ada berkas Luna, macOS, atau Adwaita di DLL/shell lokal yang bisa dipakai sebagai acuan. Karena itu acuan diambil dari pedoman resmi Microsoft, dokumentasi Apple HIG, dan kode stylesheet resmi GNOME, lalu diverifikasi dengan tangkapan layar aplikasi.

| Tema | Sumber acuan | Temuan yang diterapkan |
| --- | --- | --- |
| Windows Classic (Windows 98 SE) | LibWinUI "Win32 Theme Stacks" (palet Win95/98 SE: face `#C0C0C0`, highlight `#FFFFFF`, light `#DFDFDF`, shadow `#808080`, dark `#000000`), 98.css four-color bevel, default Windows 98 Standard scheme (title bar `#000080 → #1084D0`, menu/highlight `#C0C0C0`/`#000080`) | Bevel raised 4 warna: outer highlight `#FFFFFF` kiri/atas, outer dark `#000000` kanan/bawah, inner light `#DFDFDF` kiri/atas, inner shadow `#808080` kanan/bawah; face dialog/kartu `#C0C0C0`, field input putih; title bar gradien horizontal `#000080 → #1084D0`; menu abu-abu `#C0C0C0` dengan sorotan `#000080`; group box gaya legend tanpa kotak; kartu dan jendela sudut 0; font Tahoma; checkbox putih kotak 14 px dengan centang hitam; tombol pressed memakai bevel sunken. |
| Windows XP Luna | Microsoft Windows XP Visual Guidelines (2001): Colors, Controls, Command Buttons, Tabs, Scroll Bars, Check Boxes, Slider, Group Boxes, Window Frame | Orange `#E68B2C` hanya pada tab terpilih/hover (bukan semua tab); tab terpilih putih menyatu ke halaman putih; tombol perintah dan tombol default berlatar krem-putih dengan border `#003C74` (default bukan biru solid); hover memakai border oranye; checkbox 16x16 putih dengan centang hijau; scrollbar bergradien biru `#6487DC`/`#8CAAE6` dengan tombol panah; slider bertepi hijau; font Tahoma; hanya dua sudut atas jendela yang membulat (8 px). |
| macOS | Apple Human Interface Guidelines (Buttons, Windows, Layout) dan spesifikasi komunitas Big Sur yang banyak dikutip (traffic lights 12 px `#FF5F57`/`#E0443E`, radius jendela 10 px, title bar netral) | Traffic light tutup 12 px bulat merah di kiri; ikon × hanya muncul saat hover/tekan; tombol push bergradien putih-abu dengan border rambut; tombol default biru aksen; jendela empat sudut membulat 10 px; panel tab putih; input membulat 6 px; scrollbar overlay. |
| Linux Adwaita | Dokumentasi resmi libadwaita "CSS Variables" (1.11) dan `libadwaita`/GTK 4 `_colors.scss`, `_buttons.scss`, `_common.scss` | `window-bg #fafafb`, `view-bg #ffffff`, `headerbar #ffffff` dengan shade `rgb(0 0 6 / 12%)`, fg `#333336`, accent biru GNOME (dipakai versi lebih gelap `#1c71d8` agar teks putih tetap memenuhi kontras 4.5:1), destructive merah `#e01b24` sebagai tint; `window-radius: 15px`; tombol datar `color-mix(currentColor 10%)` dengan hover 15% dan active 30%; headerbar title bold; checkbox radius 3 px; thumb slider putih bulat 18 px; tab aktif dengan garis aksen bawah. |
| Light/Dark/Nord/Dracula | Tidak ada padanan OS; dipertahankan sebagai tema aplikasi | Minimalis, tombol/tab datar atau aksen tipis, jendela kotak, tidak diubah gayanya oleh riset OS. |

Catatan aksesibilitas: beberapa warna resmi (mis. `#3584e4` Adwaita dengan teks putih, atau `#A1A192` teks disabled XP) tidak memenuhi ambang kontras 4.5:1 yang diwajibkan tes aplikasi; karena itu dipilih varian resmi yang lebih gelap/terang (`blue-4 #1c71d8`, `MutedText` gelap) sambil mempertahankan bentuk, radius, posisi aksen, dan pola gradien aslinya.

## Keputusan yang disetujui

1. Pendekatan template berbasis resource (opsi 1) disetujui.
2. macOS memakai tombol tutup merah bulat di kiri; Adwaita memakai tombol tutup bulat di kanan; jendela anak tetap memakai tombol teks `Tutup`/`Close` yang dibentuk sesuai gaya caption OS.
3. Light/Dark tetap minimalis dengan tombol dan tab membulat halus serta aksen; perubahan bentuk utama berlaku untuk Classic/XP/macOS/Adwaita/Nord/Dracula.
4. Jendela yang masih memakai titlebar native (`ConfirmDialog`, `ColorPickerDialog`, `UnsavedChangesDialog`, `LanguageManagerWindow`) diubah ke header kustom bertema.

## Status implementasi

- `ThemeManager.ApplyChrome` mengisi token `ControlCornerRadius`, `ControlFontFamily`, `Button*`, `PrimaryButton*`, `DangerButton*`, `Tab*`, `CardHeader*`, `TitleBar*`, `Caption*`, `WindowClose*`, `MacCloseVisibility`, dan `StandardCloseVisibility`.
- `App.xaml` memakai template tombol dan tab bertema; `PrimaryButton`, `DangerButton`, `WindowHeaderTitle`, dan `WindowCloseButton` dipakai pada tombol utama, tombol buang perubahan, dan tombol tutup jendela anak.
- `MainWindow.xaml` memakai titlebar bertema; macOS menampilkan tombol tutup merah bulat di kiri dan menyembunyikan tombol tutup kanan; Classic/XP memakai caption bevel/gradien dan teks judul putih.
- Header kustom jendela anak serta empat jendela yang sebelumnya memakai titlebar native sudah memakai permukaan header tema dan dapat digeser dari header.
- **Elemen shell lain:** menu konteks memakai `Menu*` (latar, highlight, border, radius, padding, separator; Classic abu-abu `#C0C0C0` bersorotan `#000080`, XP putih bersorotan `#316AC5`), tooltip memakai `ToolTip*` (Classic/XP kotak `#FFFFE1`), progress bar memakai `ProgressBar*` (XP hijau bergradien), panah ComboBox memakai `ComboBoxArrowBrush` (biru tua XP), dan kartu di dialog Riwayat/Perbaiki/About/ColorPicker/Peta memakai `ControlCornerRadius` agar ikut kotak/membulat sesuai tema. `TrayService.SyncTheme` menyalin **seluruh** `Application.Current.Resources` ke `ContextMenu` tray saat menu dibuka (termasuk `Menu*`, style `ContextMenu`/`MenuItem`/`Separator`) sehingga menu tray selalu mengikuti tema dan bahasa global. Jendela pratinjau gambar layar kunci yang diperbesar kini `ImagePreviewWindow.xaml/.cs` dengan `WindowStyle="None"`, `AllowsTransparency`, `ThemeWindowChrome`, header `WindowHeaderBackgroundBrush`, judul `WindowHeaderTitle`, logo, tombol `Tutup` bertema, border `WindowCornerRadius`, dan dapat digeser/ditutup Esc. Glyph × macOS memakai `Grid` 8x8 dengan geometri 0.7–7.3 di dalam lingkaran 18 px sehingga tepat terpusat horizontal/vertikal. `ReminderPopup` kini memakai `PopupCornerRadius`/`PopupHeaderCornerRadius`, header `WindowHeaderBackgroundBrush`+`WindowHeaderTitle`, tombol `WindowCloseButton` berteks `Tutup`, dan tombol aksi `PrimaryButton`/tombol default yang semuanya membaca resource dinamis sehingga toast pengingat mengikuti tema global.
- **Bentuk luar jendela** memakai token `WindowCornerRadius` dan attached behavior `ThemeWindowChrome`: Classic/Light/Dark/Nord/Dracula tetap kotak lancip `0`; XP Luna `(8,8,0,0)` sehingga hanya dua sudut atas membulat; macOS `10`; Adwaita `15` (sesuai `--window-radius` libadwaita). Seluruh 11 XAML jendela (utama, anak, dan dialog) memakai `AllowsTransparency="True"`, latar transparan, `ThemeWindowChrome.Enabled="True"`, serta border ber-`CornerRadius` agar sudut terklip anti-aliased dan tidak ada latar kotak yang bocor.
- **Penyempurnaan Classic/XP:** tombol, tombol caption, dan tab Classic memakai bevel raised 4 warna Win32 (outer highlight `#FFFFFF`, outer dark `#404040`, inner light `#DFDFDF`, inner shadow `#808080`) dan tombol pressed memakai bevel sunken; tab aktif Classic lebih tinggi 2 px, memakai `SelectedSeam`, dan menyatu ke panel; tab nonaktif tetap penuh dengan bevel. Tab XP hanya menampilkan garis oranye `#E68B2C` saat terpilih/hover, tab terpilih menyatu ke halaman putih, tombol default XP kembali ke gaya krem-putih berborder `#003C74`, checkbox XP 16 px bercak hijau, slider bertepi hijau, dan scrollbar memakai track/thumb/tombol panah Luna. Bendera bahasa di title bar Classic/XP memakai potongan ikon kotak; input Classic/XP bersudut kotak/1 px dengan latar putih; font Classic/XP Tahoma.
- **Penyempurnaan macOS/Adwaita:** macOS memakai tombol tutup bulat merah polos 18 px di kiri (diperbesar dari 12 px agar sebanding dengan tombol bendera 22 px; glyph × tipis-gelap hanya tampil saat hover/tekan), tombol bahasa di kiri, nama aplikasi di tengah title bar (sesuai tata letak title bar macOS), tombol push bergradien, slider putih bulat, input membulat 6 px, panel tab putih, dan scrollbar overlay. Adwaita memakai palet resmi `#fafafb/#ffffff/#333336`, headerbar putih dengan shade `#e1e1e2`, tombol datar, destructive merah muda, tab dengan garis aksen bawah 4 px, checkbox radius 3 px, slider putih bulat, input membulat 6 px, scrollbar overlay lebih tipis, dan jendela membulat 15 px.
- Verifikasi akhir: `FormTypographySmoke` (termasuk `WindowCornerRadius`, geometri klip delapan tema, dan tata letak title bar macOS: tombol tutup 18 px, tombol bahasa kiri, judul tengah), `PrayerUiLogicSmoke`, `LocalizationSmoke`, `--check-pack docs\translations\template` (792 kunci), `AdditionalReminderSmoke`, `LockScreenRepairLanguageSmoke`, `CalendarSmoke`, `MapPickerSmoke`, dan `WidgetLayoutSmoke` penuh (exit 0, `CONTROL_STATE_CONTRAST` 368 pemeriksaan minimum 4,769:1, `RENDERED_TEXT_CONTRAST` 11.416 pemeriksaan minimum 4,521:1) lulus. Audit visual akhir ada di `D:\AyoJamaah-work\visual\theme-check9\` dan screenshot dokumentasi 1440x900 di `D:\AyoJamaah-work\docs-v3\raw\` (41 berkas) yang dikonversi ke `site/screenshot-3.0.0-*.webp`.
