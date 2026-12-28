# Riwayat perubahan

## v3.0.2

### Pembersihan repositori

- **Dokumentasi internal dan aset pengembangan dibersihkan dari repositori dan arsip source.** Berkas yang tidak diperlukan untuk membangun atau menjalankan aplikasi tidak lagi disertakan dalam source zip rilis.
- **Teks bantuan pengembangan di jendela Tentang dirapikan.** Identitas pembuat, kontak, lisensi, dan tautan terjemahan tetap tersedia.
- Versi aplikasi dinaikkan ke **3.0.2**; perilaku aplikasi, installer, dan format data tetap sama dengan 3.0.1.

## v3.0.1

### Widget desktop dan panel taskbar

- **Widget desktop mode Rinci sekarang memakai bingkai dan area gulir yang sama dengan dashboard taskbar**, sehingga border bawah tetap di tepi jendela saat jadwal panjang digulir.
- **Border DWM dihapus saat Acrylic atau Otomatis aktif** pada widget desktop dan dashboard taskbar, sehingga border tema tidak tampil ganda. Tema bersudut siku tetap siku.
- **Panel taskbar langsung mengikuti tema baru saat aplikasi berjalan**, termasuk warna teks, latar, dan atribut sudut.
- **Opsi Selalu di atas jendela lain dipasang kembali** ketika Windows melepas flag native `WS_EX_TOPMOST`, termasuk saat widget ditampilkan, dipindahkan, atau muncul lagi setelah auto-hide.
- **Sampling kontras otomatis berhenti saat widget disembunyikan oleh auto-hide dan mengambil sampel baru saat widget muncul lagi.**
- Versi aplikasi dinaikkan ke **3.0.1**.

## v3.0.0

### Bahasa dan terjemahan

- **Dua bahasa bawaan: Bahasa Indonesia dan English.** Seluruh teks antarmuka yang terlihat pengguna (jendela utama, kalender, tab Dzikir & Doa, pengaturan, dialog, About, layar kunci, widget, panel taskbar, pengingat, dan status) mengikuti bahasa aktif. Perubahan bahasa berlaku langsung tanpa restart; tanggal, nama hari/bulan, dan nama sholat display ikut menyesuaikan.
- **Tombol bendera bahasa di title bar kustom.** Jendela utama memakai title bar kustom dengan satu tombol bendera bulat datar (bendera bahasa aktif) di kiri tombol [X]. Menu berisi daftar bahasa dengan bendera, nama asli, penanda bahasa aktif, **Unduh bahasa baru?**, dan **Kelola bahasa terpasang?**. Bila hanya tersedia dua bahasa, kedua bendera tetap dapat dipilih dari menu yang sama; desain ini tetap rapi untuk jumlah bahasa berapa pun. Drag title bar, Alt+F4, dan tombol tutup tetap berfungsi; tombol minimize dihapus karena fungsinya sama dengan [X] (menyembunyikan jendela ke tray).
- **Pilihan bahasa disimpan.** Klik bendera langsung menyimpan `language` di `config.json` tanpa ikut menyimpan perubahan formulir yang belum disimpan; nilai tetap berlaku setelah minimize, keluar, dan buka lagi. Nilai tidak dikenal kembali ke `id`.
- **Doa dan dzikir.** Teks Arab dan transliterasi latin tidak diubah. Hanya arti (`meaning`), catatan bacaan (`note`), judul entri, judul bagian, dan label sumber yang diterjemahkan. Seluruh 45 entri memiliki arti bahasa Inggris.
- **Paket bahasa tambahan.** Bahasa lain berupa paket data (JSON + bendera PNG) yang diunduh dari katalog GitHub Pages (`site/language-packs/index.json`), diverifikasi ukuran dan SHA-256, diekstrak dengan aman tanpa path traversal, divalidasi, lalu disimpan di `%APPDATA%\PrayerAutomation\languages\<kode>`. Berkas eksekusi dan entri arsip lain ditolak. Dialog **Kelola paket bahasa** dapat mengunduh, memperbarui, memakai, dan menghapus paket; tidak perlu rilis aplikasi baru untuk menambah bahasa.
- **Kontribusi terjemahan.** Panduan ada di `docs/TRANSLATION_ID.md` dan `docs/TRANSLATION_EN.md`; halaman publik `site/translation.html`; template `docs/translations/template/`; pemeriksa `dotnet run --project tests/LocalizationSmoke -c Release -- --check-pack <folder>`. Halaman About memiliki bagian Terjemahan dengan tombol **Kontribusi terjemahan** (membuka panduan) dan **Kirim ke email** (`madinalani@gmail.com`).
- **Warna teks, latar, kepekatan, dan efek widget dalam satu overlay.** Widget desktop dan taskbar memakai satu overlay sticky di dalam jendela utama yang dibuka lewat tombol `Atur warna...`; overlay tidak ikut bergulir bersama isi Pengaturan, tetapi tetap bergerak dan tersembunyi bersama jendela utama. Alur desktop punya pratinjau `Lengkap`, `Ringkas`, dan `Rinci` di atas latar uji Wallpaper, Terang, Gelap, atau Checker; alur taskbar punya pratinjau panel taskbar sendiri. Overlay memuat mode warna teks (`Otomatis (kontras)`, `Ikuti tema`, `Kustom`) dan latar (`Ikuti tema`, `Kustom`), palet 12 warna, slider kecerahan, kolom kode heksadesimal 7 karakter, slider kepekatan, serta pilihan efek latar `Otomatis (Acrylic bila didukung)`, `Acrylic / blur`, dan `Transparan biasa (tanpa blur)`. Perubahan langsung terlihat di pratinjau, widget asli, dan taskbar. `Pakai warna` memasukkan pilihan ke form; `Batal` atau `X` mengembalikan warna, kepekatan, dan efek ke nilai sebelum overlay dibuka; penyimpanan permanen tetap lewat `Simpan pengaturan`. Halaman Pengaturan utama kini hanya memuat slider kepekatan, ringkasan warna dan efek, serta tombol `Atur warna...` untuk tiap widget.
- **Pipet warna layar penuh.** Kotak kode warna teks dan latar di overlay kini punya tombol ikon pipet di samping kotak contoh warnanya yang tetap aktif pada semua mode, termasuk `Otomatis` dan `Ikuti tema`. Saat ditekan, jendela Pengaturan dan overlay disembunyikan sementara, seluruh desktop ditangkap sekali ke memori, lalu setiap monitor menampilkan pemilih layar penuh dengan crosshair, kaca pembesar 21x21 piksel, dan kode hex. Klik kiri memilih; `Esc`, klik kanan, atau menutup pemilih membatalkan. Warna yang dipilih masuk sebagai `#RRGGBB` ke target terkait saja, otomatis beralih ke mode `Kustom`, mengembalikan kecerahan ke 100%, dan langsung memperbarui pratinjau serta widget. Bila tangkapan layar gagal, draft tidak berubah dan overlay menampilkan galat sesuai bahasa aktif. `Pakai warna`, `Batal`, dan `X` tetap memakai transaksi draft yang sama.
- **Respons overlay lebih ringan.** Perubahan warna, kepekatan, dan kecerahan kini menggabungkan state pratinjau sebelum satu kali penerapan, memakai cache kuas latar uji, hanya memperbarui tab pratinjau yang terlihat, melewati penggantian kuas swatch dan palet yang tidak berubah, serta memakai ulang sampel latar saat hanya kepekatan berubah. Pada harness `WidgetLayoutSmoke --widget-settings-only` dengan 30 edit per kontrol, alokasi turun dari 9,84/8,84/2,84/10,19 MB menjadi 7,06/7,06/2,65/7,49 MB untuk teks/latar/kepekatan/kecerahan; waktu tempuh latar, kepekatan, dan kecerahan juga turun, sedangkan teks berada dalam rentang variasi yang sama. Polling UI 150 ms tidak dikembalikan.
- **Warna otomatis dan efek latar eksplisit.** Mode teks otomatis mengambil sampel kecil area layar di belakang widget dan memilih teks terang atau gelap berdasarkan luminans latar efektif setelah dicampur kepekatan dan Acrylic. Warna latar kustom dipakai untuk tint, panel, Acrylic, dan perhitungan kontras. Efek `Otomatis` memakai Acrylic bila Windows mendukung dan efek transparansi aktif; `Acrylic / blur` meminta Acrylic secara eksplisit dan jatuh ke latar transparan biasa bila ditolak; `Transparan biasa (tanpa blur)` mematikan Acrylic. Sampel diproses lokal tanpa disimpan; bila sampling gagal, aplikasi memakai tema terang/gelap Windows. Nilai disimpan di `widget_text_mode`, `widget_text_color`, `widget_background_mode`, `widget_background_color`, `widget_background_effect`, serta pasangan `taskbar_widget_*`.

### Installer

- **Dialog bahasa installer sebelum wizard dimulai.** Installer Unicode menampilkan dialog bahasa MUI di `.onInit`; bawaan terpilih Bahasa Indonesia dan seluruh bahasa yang tersedia ditampilkan. Halaman MUI, halaman kustom, prompt versi/admin, dan uninstaller mengikuti bahasa yang dipilih. Pilihan disimpan di registry `InstallerLanguage`.
- **Bahasa awal aplikasi dari installer.** Pada instalasi baru (belum ada `config.json`), installer menulis `InitialLanguage` dan `InitialLanguageExe`; aplikasi membacanya sekali saat first run dan memakai bahasa tersebut sebagai bahasa default. Upgrade/reinstall tidak menimpa bahasa yang sudah tersimpan. Mode pembaruan senyap memakai bahasa installer tersimpan tanpa dialog.
- **Installer language dialog and contributed installer languages.** Template paket bahasa menyertakan `installer.json` berisi 33 kunci teks installer. `installer/apply_installer_language.py` memvalidasi kunci/placeholder lalu menyimpannya di `installer/translations/<kode>.json`; `installer/build_installer_nsis.py` memvalidasi dan meregenerasi include `MUI_LANGUAGE`/`LangString` tambahan sebelum mengompilasi dengan `/INPUTCHARSET UTF8`. Paket bahasa aplikasi menerima `installer.json` sebagai metadata opsional.
- **Uninstaller mengikuti bahasa aplikasi terakhir.** Installer mencatat daftar bahasa yang didukung di `InstallerLanguages`. Aplikasi menyinkronkan `InstallerLanguage` saat startup dan setiap kali bahasa diganti, hanya untuk kode yang tersedia di installer. Bahasa paket yang tidak didukung installer tidak menimpa nilai sebelumnya; nilai kosong atau tidak dikenal tetap jatuh ke Bahasa Indonesia.
- **Payload lebih kecil tanpa proyeksi SDK WinRT terpisah.** Build rilis memakai proyeksi CsWinRT tertanam dan `prune_publish.py --embedded`, sehingga `Microsoft.Windows.SDK.NET.dll` (26 MB) dan `WinRT.Runtime.dll` tidak lagi ikut. Payload portable x64 menyusut dari 255 berkas menjadi 239 berkas (sekitar 133,4 MiB); installer x64 turun dari sekitar 64,2 MB menjadi sekitar 54,7 MB. Aplikasi tetap self-contained, jadi pengguna tidak perlu memasang .NET SDK/runtime.
- **Pembaruan otomatis tidak lagi gagal saat aplikasi lama sedang keluar.** Pada mode `/S /UPDATEMODE`, installer menganggap PID yang hilang di antara pemindaian proses dan `OpenProcess` (`ERROR_INVALID_PARAMETER` 87) sebagai kegagalan identitas proses (`Identitas proses tidak dapat diperiksa (PID ...)`), sehingga pembaruan dari 2.9.8 bisa batal. Sekarang PID yang sudah keluar dianggap selesai; proses yang masih berjalan tetap diperiksa dan ditunggu seperti sebelumnya.

- **Audit terjemahan lanjutan:** menu klik kanan tray, jendela changelog (memakai `CHANGELOG_EN.md` berbahasa Inggris), jendela periksa pembaruan, jendela perbaiki mode layar kunci, dan jendela bersihkan riwayat layar kunci kini mengikuti bahasa aktif. Perubahan teks dinamis (status/unduhan/refresh) ditangkap oleh pembaruan UI otomatis dan komposisi frasa; tombol minimize duplikat dihapus dan nomor versi tampil di title bar kustom.
- **Cakupan terjemahan status dan konten:** status unduhan paket lokasi, ringkasan dan laporan diagnostik, simpan pengaturan, hasil pembersihan riwayat layar kunci, perbaikan mode layar kunci, validasi paket bahasa, lokasi, pembaruan, pengingat, widget, serta judul sumber doa kini diterjemahkan ke English. Laporan diagnostik mengikuti bahasa aktif; teks Arab dan transliterasi latin tetap tidak berubah.
- **Kolom Tema dan widget konsisten:** tiga kolom memakai lebar kontrol yang sama dan jarak vertikal yang sama antar objek; tinggi kolom tidak dipaksa sejajar dengan margin besar. Enam teks bantuan panjang pada kepekatan, warna teks, dan warna latar sudah dihapus; catatan tema dipindah ke tooltip. Pilihan layar taskbar kini berupa centang **Tampilkan di semua layar** yang sama dengan widget desktop, dan bantuan serta status taskbar berada langsung di bawah kolom widget taskbar.
- **Pratinjau warna sesuai target (kini di overlay):** tombol `Pilih warna` di halaman Pengaturan sudah digantikan oleh overlay warna. Aturan pratinjau target tetap berlaku di overlay: warna teks tidak menimpa warna latar kustom, warna latar tidak menimpa warna teks kustom, dan kolom kode warna dibatasi 7 karakter (`#RRGGBB`).
- **Kinerja UI saat scroll dan pindah tab:** polling UI-thread setiap 150 ms yang menelusuri seluruh pohon kontrol dihapus dan diganti pelacakan berbasis event `Loaded`/perubahan tab serta cache terjemahan per bahasa. Pada pengujian build Release, beban CPU diam 5 detik di bahasa Inggris turun dari sekitar 3,6-3,8 detik menjadi sekitar 0,1 detik, dan 48 perpindahan tab tidak lagi lebih lambat daripada bahasa Indonesia.
- **Jendela Perbaiki mode layar kunci tanpa kedipan bahasa:** judul panduan, langkah, status, log, dan cap waktu langsung ditulis dalam bahasa aktif saat dibuat atau diperbarui, sehingga berpindah kategori atau menekan tombol tidak sempat menampilkan teks Indonesia sebelum diterjemahkan. Pesan hasil tindakan yang dikembalikan ke jendela utama juga langsung mengikuti bahasa aktif.
- **Tanda `?` yang salah cetak diperbaiki:** pemisah yang rusak pada ringkasan dzikir, aksesibilitas jadwal taskbar, kalender, dan berkas terjemahan diganti menjadi titik tengah (`·`) atau en dash (`–`) sesuai konteks. Tanda tanya kini hanya muncul pada kalimat pertanyaan.
- **Pengaturan tambahan lebih ringkas:** kalimat pembuka berulang “Dicentang pada pemasangan baru…” dihapus dan deskripsi dipendekkan; detail durasi serta peringatan izin yang panjang dipindah ke tooltip.
- **Konsistensi kartu kalender:** legenda dan catatan kalender Masehi dipindahkan ke dalam kartu putih sudut membulat yang sama dengan detail tanggal, menyamakan tampilan dengan kalender Hijriyah.

### Widget desktop dan taskbar

- Widget desktop kini bisa tampil di semua layar; tiap layar punya widget sendiri dengan pengaturan mode, gerakan, posisi, dan opsi yang sama. Opsi tampil di semua layar tersedia sebagai centang di samping tombol aktif widget desktop.
- Slider **Kepekatan widget desktop** dan **Kepekatan widget taskbar** mengatur latar dari 30% sampai 100%, bawaan 100%. Semakin kecil nilainya, latar makin tembus pandang. Nilai desktop disimpan di `widget_opacity` dan nilai taskbar di `taskbar_widget_opacity`; Dashboard jadwal ikut mengikuti slider taskbar. Pada widget desktop, slider hanya memudarkan satu lapisan latar; teks dan jendela tetap pekat saat widget tampil. Saat auto-hide, jendela sepenuhnya bening dan efek kacanya dilepas supaya tidak ada sisa kotak di layar. Panel taskbar juga memakai satu lapisan latar, jadi tidak ada kotak atau salinan kedua yang tertumpuk saat kepekatan diturunkan.
- Widget desktop dan panel taskbar memakai efek kaca Acrylic Windows bila tersedia, sehingga latar di belakangnya tampak buram. Efek mengikuti warna tema dan nilai kepekatan. Pada widget desktop Windows 11, jendela tidak lagi memakai layered per-pixel alpha; bingkai bulatnya memakai DWM `DWMWA_WINDOW_CORNER_PREFERENCE` sehingga kilau Acrylic ikut terpotong mengikuti sudut dan tidak ada kotak persegi di belakang bingkai. Jendela disembunyikan secara native saat auto-hide lalu ditampilkan kembali tanpa mengubah status terlihat WPF. Pada Windows 10 atau bila efek transparansi Windows dimatikan, widget memakai latar tembus pandang WPF membulat tanpa blur; bila efek pada panel taskbar ditolak, panel juga memakai latar tembus pandang biasa.
- **Efek `Transparan biasa`, kepekatan, auto-hide, dan tombol tutup widget diperbaiki.** Permukaan widget kini mengikuti efek yang berlaku: `plain`/tanpa Acrylic memakai jendela layered WPF (`AllowsTransparency=true`) di semua monitor dan Dashboard taskbar, sedangkan `auto`/`acrylic` pada Windows 11 tetap memakai DWM Acrylic. Mengganti efek di overlay membangun ulang permukaan yang diperlukan tanpa kehilangan posisi, mode, kepekatan, visibilitas, atau pratinjau, sehingga latar 30% langsung terlihat transparan tanpa perlu menutup-buka widget. Perubahan kepekatan dan efek langsung memperbarui kuas, kontras teks, dan komposisi DWM (`DwmFlush`) pada widget serta panel taskbar. Auto-hide widget `plain` memakai opacity WPF tanpa menyembunyikan HWND native, sedangkan Acrylic tetap memakai hide/show native dan digambar ulang saat muncul kembali; hover berulang tidak lagi membuat widget kosong. Tombol `×` widget memakai template datar tanpa bevel 3D di semua tema (termasuk Classic), tetap 28×28 DIP dengan sorotan hover/tekan ringan, dan disembunyikan pada widget desktop saat click-through atau auto-hide on-hover aktif; Dashboard taskbar tetap menampilkan tombol `×`.
- **Acrylic panel taskbar kini aktif di mode Otomatis.** Windows menolak `SetWindowCompositionAttribute` dan backdrop DWM pada child window taskbar (`ERROR_INVALID_HANDLE`/`E_INVALIDARG`), sehingga efek Acrylic pada panel embedded sebelumnya identik dengan `Transparan biasa`. Mode **Otomatis** kini memakai hamparan top-level saat efek Acrylic aktif dan kembali ke jendela anak saat efek `Transparan biasa`; hamparan memakai sudut membulat DWM dengan radius border WPF yang disamakan (`EffectiveCornerRadiusDip`) sehingga ketebalan garis tepi seragam termasuk di sudut. Mode **Di dalam taskbar** tetap memakai jendela anak sesuai pilihannya, sehingga Acrylic di sana memakai fallback transparan biasa tanpa blur. Saat efek diganti, renderer baru langsung memakai snapshot posisi terakhir setelah event pemilihan selesai. Pengamat pohon UI Automation taskbar tidak lagi dipasang karena thread klien UIA-nya (`WindowHideOrCloseTracker`) dapat deadlock dengan `AutomationPeer.UpdateSubtree` WPF saat renderer baru di-layout; perubahan taskbar tetap dideteksi lewat WinEvent dan polling freshness. Panel overlay Acrylic memakai kuas latar transparan beralfa 1 sehingga area latar tetap menerima klik pada layered window dan membuka Dashboard; sebelumnya piksel alfa 0 meneruskan klik ke taskbar.
- **Klik tembus dan selalu di atas di semua mode widget desktop.** Widget desktop kini mengembalikan `HTTRANSPARENT` pada `WM_NCHITTEST` saat klik tembus atau auto-hide aktif; hook dipasang setelah `WindowChrome` agar juga bekerja pada permukaan Acrylic DWM non-layered, dan handler drag menolak `DragMove` saat klik tembus. Opsi **Selalu di atas jendela lain** kini tetap aktif dan diterapkan juga pada tampilan **Rinci**, bukan hanya Lengkap/Ringkas.
- **Sudut siku gaya Windows Classic di widget desktop dan panel taskbar.** `WidgetGlassLogic.DwmCornerPreferenceFor` kini memetakan radius tema `0` atau negatif ke `DWMWCP_DONOTROUND` (`1`), bukan `DWMWCP_ROUND` (`2`), sehingga permukaan Acrylic Windows 11 pada widget desktop, Dashboard taskbar, dan hamparan panel taskbar tidak lagi membulatkan keempat sudut saat tema **Windows Classic** dipilih. Radius bingkai WPF tetap `0` dan border 1 px `#808080` tidak berubah; tema membulat lain tetap memakai `ROUNDSMALL`/`ROUND` sesuai radiusnya.
- Saat opsi **Semua layar** dipilih, panel jadwal kini juga tampil di taskbar monitor lain pada Windows 11. Pembungkus `MSTaskListWClass` di bawah `Shell_SecondaryTrayWnd` diterima bila kelas dan prosesnya cocok dengan Explorer, baik sebagai anak langsung maupun lewat `WorkerW`, dan geometrinya menutupi pita ujung taskbar (mendatar atau vertikal) dengan toleransi tepi. Tombol di dalamnya dibaca lewat MSAA atau UI Automation. Bila taskbar sekunder tidak punya `TrayNotifyWnd`, batas tray diambil dari elemen tray UI Automation seperti `SystemTrayIcon`, `SystemTray.*`, tombol jam, dan Show Desktop. Tidak ada pembacaan piksel.
- **Ukuran taskbar native Windows 11 Small/Default.** Taskbar native dapat diperkecil tanpa kehilangan panel: saat tinggi taskbar tidak cukup untuk panel normal maupun ringkas, panel memakai mode mini responsif. Pada taskbar mendatar, mode mini satu baris menampilkan ikon waktu sholat dan teks yang bergantian tiap 5 detik antara jam sholat berikutnya (`HH:mm`) dan hitung mundur (`HH:MM:SS`). Pada taskbar vertikal, ikon tampil di atas teks bertingkat `HH` / `··` / `MM` / `··` / `SS` atau `HH` / `··` / `MM` yang bergantian dengan aturan yang sama. Panel mini hanya dipakai ketika tinggi/lebar melintang taskbar lebih kecil daripada syarat panel ringkas, sehingga celah sempit pada taskbar normal tetap menyusut ke ringkas lalu bersembunyi seperti sebelumnya.
- **Taskbar native Windows 11** (StartAllBack dimatikan) tidak lagi salah dikenali sebagai StartAllBack legacy hanya karena menyediakan `TaskbandHWND`. Seluruh posisi taskbar native (bawah, atas, kiri, kanan) dan kedua ukuran (Default/Small) diuji; pada Windows ini ukuran Small hanya didukung untuk posisi atas/bawah, sehingga posisi vertikal tetap memakai tinggi default. Taskbar native berukuran kecil yang penuh/overloaded menyembunyikan panel tanpa memunculkannya kembali.
- Pada StartAllBack vertikal dengan **Centered task icons** terpisah, pita aplikasi legacy kini memakai tepi atas `MSTaskListWClass` dan tepi bawah `MSTaskSwWClass`, sehingga celah bebas di atas kelompok ikon tengah tetap bisa dipakai panel.
- StartAllBack dengan opsi **Centered task icons** tidak lagi membuat panel taskbar hilang. Saat ikon aplikasi dipusatkan terpisah dari Start di kiri, panel memakai celah bebas di antara Start dan kelompok ikon tengah. Bila celah dekat tray masih muat, celah itu tetap dipakai lebih dulu. Saat opsi itu dilepas dan tombol Widgets StartAllBack duduk di tengah deretan ikon aplikasi, tombol itu tidak dianggap widget cuaca, sehingga panel tetap tampil di celah bebas sebelum tray. Sejak fix41, nama window property StartAllBack dibaca sebagai Unicode sehingga `TaskListRect`, `CenterShift`, dan `TaskbandHWND` benar-benar terbaca; pita legacy tidak menutup celah bebas bila semua tombol aplikasi sudah terpetakan (awalan atau celah yang belum terpetakan tetap dihitung), pembacaan MSAA yang lengkap melewati hit-test pembungkus yang tidak menyediakan `accHitTest`, dan container taskbar sekunder StartAllBack yang berakhir di batas `TrayNotifyWnd` tetap dikenali.
- **Tema dan widget** tersusun dalam tiga kolom sama lebar. **Tema warna** memuat tema dan grup widget desktop, **Widget desktop** memuat mode serta opsi widget, dan **Opsi widget** memuat pengaturan taskbar. Label dan slider baru lolos pemeriksaan tipografi formulir.
- Widget dan pembaca lokasi offline lebih hemat CPU dan memori: timer widget berhenti saat jendela tersembunyi, ikon minimalis disimpan per waktu sholat, teks pencarian duplikat dihapus, dan data wilayah/negara yang berulang hanya disimpan sekali. Saat slider kepekatan digeser, warna latar diperbarui tanpa menyusun ulang widget atau jadwal taskbar.

### Panel taskbar

- Panel jadwal kini dicoba sebagai jendela anak milik taskbar Explorer (`Shell_TrayWnd` dan `Shell_SecondaryTrayWnd`), lalu memakai hamparan sementara bila jendela anak tidak tersedia pada taskbar itu. Taskbar utama dan taskbar sekunder memutuskan sendiri, dan keputusannya direset saat Explorer mulai ulang atau handle taskbar berganti.
- Posisi panel dihitung dari daftar rintangan semantik: elemen UI Automation, jendela native, tombol toolbar, dan area tray. Aplikasi tidak lagi membaca piksel, warna, tekstur, atau wallpaper taskbar. Cuaca dan tombol aplikasi diperlakukan seperti rintangan lain. Untuk Start di tengah, panel memakai celah bebas paling kiri sebelum Start atau rintangan pertama; untuk Start di kiri, panel duduk tepat di kiri tombol widget/cuaca bawaan Windows, atau memakai celah bebas paling kanan sebelum tray bila tombol itu tidak ada. Panel mencoba ukuran normal lalu ringkas, dan disembunyikan bila tidak muat. Taskbar vertikal memakai aturan yang sama pada sisi atas.
- Posisi panel tidak dipakai bila bukti semantik belum lengkap, misalnya batas tray belum diketahui atau pembacaan UI Automation melewati batas waktu. Posisi terverifikasi terakhir dipertahankan bila geometri host dan sidik jari okupansi tidak berubah; bila berubah, panel menunggu pembacaan ulang atau tetap tersembunyi. Perataan Start dihitung dari rect tombol Start lalu nilai registry `TaskbarAl` sebagai cadangan.
- Saat panel tampil, perubahan taskbar dideteksi dari perubahan daftar tombol atau batas tray pada tick ketiga, pengait perubahan pohon UI Automation, dan batas pemeriksaan paksa 3 detik. Pembacaan yang dimulai saat taskbar berubah lagi diulang otomatis.
- Pengaturan **Mode panel taskbar** ditambahkan di **Opsi widget** dengan pilihan **Otomatis**, **Di dalam taskbar**, dan **Hamparan sementara**. **Di dalam taskbar** tidak berpindah diam-diam ke hamparan. **Hamparan sementara** menyembunyikan panel bila posisi taskbar tidak terverifikasi.
- Setting `taskbar_widget_mode` tidak lagi dipakai. Nilai lama seperti `popup` dan `native` dibaca sebagai `auto`, lalu kunci lama dibuang saat pengaturan disimpan tanpa merusak berkas pengaturan.
- Jendela anak diperiksa setelah dipasang: harus terlihat, memiliki parent dan style anak yang benar, berada di dalam taskbar, dan memakai region sesuai slot. Panel tidak disembunyikan hanya karena layout di sekeliling taskbar berubah selama geometri host tetap sama.
- Pembacaan taskbar dibatasi dengan jeda 250 ms dan batas tunggu 1 detik, sehingga event layout yang beruntun tidak menunda pembaruan tanpa batas. Bila pembacaan melewati batas waktu atau gagal, panel mencoba lagi pada pemeriksaan berikutnya.
- Mode **Di dalam taskbar** mencoba ulang kegagalan sementara sebelum menyatakan panel tidak tersedia untuk taskbar itu.
- Status menjelaskan panel embedded yang tidak tersedia, perpindahan ke hamparan sementara, dan hamparan yang tidak bisa diverifikasi. Log menambah `taskbar.host-attach` dan `taskbar.recovery` tanpa path, handle, atau nama pengguna.
- Untuk menelusuri laporan widget cuaca bawaan taskbar, tersedia log opsional `taskbar.slot-probe`. Fitur ini hanya aktif bila variabel lingkungan `AYOJAMAAH_SLOT_PROBE=1` diset sebelum aplikasi dijalankan. Probe tidak menyembunyikan panel; ia hanya mencatat rintangan semantik di area slot, jumlah serta deskripsi elemen aksesibilitas di dekat slot tanpa teks namanya, dan daftar jendela anak taskbar. Baris `taskbar.placement` dan `taskbar.placement-miss` selalu mencatat status dan lama pembacaan UI Automation (`uia=`, `uiaMs=`).
- Bila ikon cuaca bawaan Windows menempati pojok kiri taskbar saat Start di tengah, panel memakai celah kosong di kiri sebelum tombol Start. Panel tidak menutupi ikon cuaca dan tidak langsung hilang hanya karena pojok kiri terisi. Bila celah di kiri sempit, panel menyusut ke versi ringkas; bila masih tidak muat, panel disembunyikan. Taskbar vertikal memakai aturan yang sama di sisi atas. Jika tidak ada ikon lain di pojok kiri, panel tetap menempel di pojok kiri layar seperti sebelumnya.
- Bila Start di kiri dan ikon cuaca bawaan Windows berada tepat sebelum area tray, panel memakai celah kosong di kiri ikon cuaca setelah posisi normal dan ringkas di antara ikon cuaca dan tray tidak muat. Panel tidak menutupi ikon cuaca maupun tombol aplikasi. Tombol aplikasi lebar atau tombol yang tidak didahului kelompok aplikasi membuat panel bersembunyi. Taskbar vertikal memakai aturan yang sama di sisi atas. Kotak aksesibilitas atau jendela native di sekitar cuaca dihitung sebagai rintangan utuh, jadi panel tetap memakai celah di kiri seluruh kotak tanpa perlu menebak dari gambar.
- Saat Start menu di kiri dan taskbar berada di atas atau bawah layar, ikon, teks, dan area klik cuaca bawaan Windows dibaca sebagai satu kelompok rintangan semantik. Panel memakai celah kosong sebelum seluruh kelompok cuaca. Bila cuaca baru muncul dan rintangannya belum terbaca, panel menunggu pembacaan ulang atau menyembunyikan diri lalu kembali setelah rintangan cuaca tersedia.
- Celah bertekstur di antara segmen taskbar, termasuk mode Segments StartAllBack, serta latar transparan TranslucentTB Clear tidak pernah dibaca sebagai konten karena aplikasi tidak lagi memeriksa piksel. Panel hanya memakai rintangan semantik dari UI Automation, MSAA, toolbar, jendela native, dan batas tray. Modul deteksi piksel lama sudah dihapus dari produksi.
- Tombol aplikasi taskbar sekarang dikenali dari identitas UI Automation-nya, yaitu `Appid:` atau kelas `Taskbar.TaskListButton`, termasuk pada taskbar utama. Sebelumnya PID Explorer hanya diteruskan untuk taskbar sekunder, sehingga kotak pembungkus task list tetap dihitung dan menutupi seluruh ruang kosong; panel lalu tidak menemukan celah dan bersembunyi meski ruang bebasnya besar.
- Tombol Widgets atau cuaca bawaan Windows dipakai sebagai jangkar tetap. Saat Start di kiri, panel duduk tepat di kiri tombol cuaca meskipun pil cuaca lebar dan tidak menyentuh tray. Saat Start di tengah, tombol cuaca di pojok kiri menjadi rintangan pertama dan panel duduk tepat setelahnya. Bila celah di depan cuaca sempit, panel menyusut ke versi ringkas, lalu sembunyi bila tetap tidak muat.
- Taskbar utama wajib membuktikan tombol Start pada pembacaan yang sama sebelum menempatkan panel. Pembacaan UI Automation yang hanya menemukan beberapa elemen saat shell membangun ulang taskbar tidak dipakai untuk menebak posisi; panel menunggu pembacaan berikutnya.
- Baris `taskbar.placement` dan `taskbar.placement-miss` menambah `uiaTaskButtons=` dan `widget=` agar sumber jangkar dan bukti tombol bisa diperiksa tanpa menebak.
- Panel yang sedang tampil kini juga memantau tombol widget Windows tiap sekitar 1,5 detik. Saat widget Windows dimatikan, panel mengklaim area yang ditinggalkan dalam waktu sekitar 1,5 detik, bukan menunggu kejadian lain selama belasan detik. Pemantauan hanya berjalan saat widget Windows aktif, jadi tidak menambah beban saat widget mati.
- Bila pembacaan UI Automation melewati batas waktu tetapi jendela taskbar native tidak berubah, panel mempertahankan posisinya dan mencoba lagi sekitar 1 detik kemudian. Panel tidak lagi berkedip hilang lalu muncul kembali hanya karena satu pembacaan lambat.
- StartAllBack mulai dikenali lewat window property `TaskListRect` dan dicatat pada token `sab=` di log. Pada tahap ini nilainya hanya dicatat untuk verifikasi, belum dipakai menentukan posisi; bila pencatatan cocok dengan posisi nyata di PC, pembacaan itu akan dipakai untuk menutup celah taskbar StartAllBack tanpa piksel.
- Menu klik kanan taskbar native tidak lagi membuat panel taskbar menghilang. Saat menu terbuka, aplikasi mengenali mode menu dari event Explorer dan pemeriksaan thread GUI, menunda pembacaan taskbar, lalu membekukan panel di tempatnya selama ukuran taskbar dan susunan ikonnya tidak berubah. Setelah menu ditutup, pembacaan dijalankan sekali; pemeriksaan cadangan tiap beberapa tick dan batas waktu 15 detik menjaga keadaan menu tetap terdeteksi.
- Panel tidak menimpa tombol aplikasi pada taskbar StartAllBack penuh. Rect `TaskListRect` StartAllBack kini dipakai sebagai rintangan setelah diperiksa berada di dalam pita taskbar. Bila pita itu tidak menyisakan celah yang muat, panel menyusut ke versi ringkas lalu bersembunyi.
- Aplikasi keluar tanpa menggantung saat Explorer sedang sibuk. Pelepasan pengait UI Automation dijalankan di luar thread UI dengan batas waktu 250 ms, langkah keluar dicatat ke log, dan pengaman batas waktu 4 detik mengakhiri proses bila pembersihan tertahan.
- Decode `TaskListRect` StartAllBack dibetulkan: nilai mentahnya menyimpan `left`, `top`, `right`, `bottom` dalam urutan kata terbalik dan memakai koordinat layar. Token `sab=` kini menampilkan rect klien yang valid, ditambah nilai mentah `CenterShift`.
- Log diagnostik penuh untuk pengujian bisa dinyalakan dengan variabel lingkungan `AYOJAMAAH_TRACE=1` sebelum aplikasi dijalankan. Mode ini menulis semua event taskbar tanpa pembatasan laju dan sekaligus menyalakan `taskbar.slot-probe`.
- Keterbatasan yang masih berlaku: alat taskbar yang tidak mengekspos tombol lewat UI Automation, MSAA, toolbar, atau jendela native, taskbar auto-hide, DPI campuran, dan perubahan Windows dapat membuat panel menunggu atau bersembunyi. Cakupan yang dituju mendekati semua kombinasi, tetapi hasil visual tetap harus diuji di Windows.
- Verifikasi visual dilakukan di Windows 11; Windows 10, taskbar auto-hide, DPI campuran, dan shell replacement penuh belum diverifikasi.

### Pengaturan tambahan

- Area gambar layar kunci di **Pengaturan tambahan** sekarang hanya punya dua tombol: **Coba gambar sholat (1 menit)** di atas dan **Kembalikan gambar semula** di bawah, tersusun satu kolom dan masing-masing selebar kolom. Tombol **Hentikan pemulihan otomatis** dan **Matikan fitur ini di PC ini** dihapus karena bisa meninggalkan gambar sholat dan fungsinya sudah tercakup oleh centang izin gambar layar kunci. Tepi bawah tombol **Kembalikan gambar semula** tetap sejajar dengan tepi bawah kotak **Layar kunci tidak sesuai mode?**.
- Pesan installer saat jurnal pemulihan masih ada sekarang mengarahkan pengguna ke **Kembalikan gambar semula** dan jendela **Perbaiki mode layar kunci…**.

### Pengujian dan versi
- Versi aplikasi dinaikkan ke **3.0.0**.
- Tes baru `tests/LocalizationSmoke`: paritas kunci ID/EN dan placeholder, fallback, format/pattern dinamis, 45 arti doa/dzikir dengan Arab/latin identik, normalisasi dan persistensi `AppSettings.Language`, validasi/instalasi/penghapusan paket bahasa, penolakan SHA-256 salah, versi aplikasi terlalu lama, path traversal, serta assertion integrasi title bar/About/installer/dokumen.
- Tes baru `tests/LockScreenRepairLanguageSmoke`: memastikan jendela Perbaiki mode layar kunci tidak pernah menampilkan teks Indonesia sesaat saat berpindah kategori Picture, Slideshow, dan Spotlight. `tests/LocalizationSmoke` juga memeriksa tidak ada pemisah `?` yang rusak di berkas terjemahan dan menguji cache terjemahan. `tests/WidgetLayoutSmoke` memeriksa target pratinjau warna, batas 7 karakter kode warna, keseragaman jarak kolom, serta responsivitas UI saat diam; `tests/PrayerUiLogicSmoke` memeriksa pilihan layar taskbar berbentuk checkbox, posisi bantuan taskbar, dan deskripsi pengaturan tambahan yang ringkas.
- Build rilis 3.0.0 mencakup x64, x86, dan installer universal; rilis dibangun dan diunggah oleh workflow `Release`.

## v2.9.8

### Pengaturan yang lebih rapi

- Bagian **Tema dan widget** memakai tiga kolom dengan lebar sama: **Tema warna**, **Widget desktop**, dan **Opsi widget**. Opsi **Tampilkan jadwal di taskbar** kini berada di kolom **Opsi widget**.
- Pengingat dipindahkan ke bagian baru **Pengingat waktu sholat**. Pengaturannya berada di kiri, sedangkan kotak **Diagnostik popup pengingat** berada di kanan. Kotak itu hanya berisi penjelasan statis dan tombol **Tampilkan contoh popup**.
- Kotak informasi dan kotak status di **Pengaturan** memakai latar yang sama. Kotak informasi memakai garis tepi netral 1 px, sedangkan kotak status memakai garis aksen kiri 3 px. Penanda mode Windows di **Pengaturan** dan jendela **Perbaiki mode layar kunci** mengikuti tema aktif.

### Riwayat gambar layar kunci

- Dialog **Bersihkan riwayat gambar layar kunci** memakai sepuluh sel tetap: A sampai G pada satu baris, lalu O, P, dan Z pada satu baris kartu sendiri. Sel yang belum berisi gambar tetap tampil dengan tulisan “Kosong”, jadi terlihat slot mana yang belum terpakai.
- Jendela dialog tidak bisa diubah ukurannya dan tidak memakai scrollbar. Bila layar lebih kecil, seluruh isi jendela diperkecil agar tetap terlihat.
- Slot P berisi gambar dari kebijakan organisasi. Slot itu hanya ditampilkan, tanpa tombol hapus, dan aplikasi tidak membuat atau membersihkannya. Bila komputer memakai kebijakan, dialog menjelaskan bahwa pembersihan tidak mengubah kebijakan.
- Slot lain yang terdeteksi tetapi belum dikenal, misalnya `LockScreen_Q`, hanya disebut namanya.
- Slot A sampai G yang gambarnya sedang tampil ditandai **Aktif**. Bila Windows tidak memberi gambar yang sedang dipakai, dialog menyebutkan bahwa gambar itu belum bisa dipastikan. Bila dua slot berisi berkas yang sama, yang bertanda adalah slot dengan berkas terbaru.
- Tombol **Muat ulang** membaca ulang isi slot tanpa menutup dialog. Tombol **Batal** menutup dialog, sama seperti Esc dan Alt+F4. Penanda pada kartu berbentuk kotak bersudut lengkung, bukan pil.
- Daftar slot memuat ulang sendiri tiap tiga detik selama dialog terbuka. Tanda **Aktif** dan pratinjau slot ikut berpindah saat Windows mengganti gambar layar kunci, jadi tidak perlu menekan **Muat ulang** lebih dulu. Kartu yang isinya tidak berubah dipakai ulang agar pratinjau tidak berkedip.

### Rotasi foto masjid

- Rotasi mencatat slot cache yang diisi Windows untuk foto masjid. Sebelum foto berikutnya dipilih, varian ukuran layar di slot itu ditulis ulang dari foto masjid, sehingga sisa gambar pengguna di slot lama tidak ikut tampil.
- Bila slot tidak bisa dibuktikan berisi foto masjid, rotasi berhenti dan foto terakhir dipertahankan. Tidak ada perpindahan otomatis ke mode lain atau gambar lain.
- Setelah pemulihan gambar asli dikonfirmasi, varian ukuran layar yang lebih tua di slot yang master-nya sama dengan gambar yang dipulihkan di-encode ulang dari master slot itu. Slot tanpa master tersebut tidak disentuh, dan tidak ada berkas yang dihapus.
- Pohon cache mesin `%ProgramData%\Microsoft\Windows\LockScreen_*` ikut dibaca bila sudah ada untuk hitungan diagnostik. Aplikasi tidak menulis ke pohon mesin dan tidak meminta izin tambahan untuk mengubahnya.
- Ukuran penyimpanan dan ringkasan diagnostik diukur ulang setiap jendela dibuka dari systray, dan selama tab Pengaturan terbuka paling sering tiap lima detik bersama teks mode layar kunci.

### Perbaikan mode layar kunci

- Tombol **Perbaiki mode layar kunci…** di Pengaturan menyediakan satu jendela untuk memeriksa status Windows dan menjalankan langkah perbaikan menurut mode yang sedang aktif. Langkah yang tidak sesuai mode tidak bisa ditekan.
- **Picture:** foto asli disalin ke berkas baru, hash-nya diperiksa, lalu dipasang lewat penyetel gambar yang sama dengan transaksi biasa. Berkas asli tidak diubah.
- **Slideshow:** hanya satu `LockApp.exe` di sesi konsol ini yang dihentikan, setelah path executable, sesi, dan identitas prosesnya diperiksa. Layar yang sedang terkunci menolak tindakan ini.
- **Spotlight:** state lokal Content Delivery Manager (`settings.dat`, `settings.dat.LOG1`, `settings.dat.LOG2`, `roaming.lock`) dipindah ke cadangan ber-hash setelah mode Windows berada di Picture. Tombol di jendela lalu mengembalikan mode ke Spotlight dan memeriksa hasilnya. Aset, album, dan gambar tidak dihapus.
- Status dibaca lebih dulu dan tidak ada perubahan yang berjalan diam-diam. Transaksi pemulihan yang masih aktif memblokir semua langkah. Jurnal `no-verified-source` pada Picture hanya bisa diselesaikan lewat Picture. Jurnal yang sama pada Slideshow atau Spotlight diselesaikan dengan mengembalikan flag mode ke nilai semula, tanpa memasang gambar apa pun. Selama jurnal masih terblokir, perpindahan mode dan cadangan state Spotlight tahap 1 masih bisa dipakai supaya panduan dua tahap tidak macet; panel selesai baru muncul setelah jurnal selesai.
- Jendela perbaikan memakai gaya tombol, kotak centang, dan latar jendela yang sama dengan form utama, termasuk saat tema berganti. Langkah panduan tidak dibangun ulang bila isinya sama, jadi form tidak berkedip saat status dibaca ulang tiap tiga detik. Setelah **Cadangkan & reset** berhasil, panduan langsung pindah ke tahap 2.
- Bila registry kebijakan tidak bisa dibaca, status menjadi **belum dapat dipastikan**, bukan “tidak dikelola”. Aplikasi berhenti sebelum mengubah gambar atau mode dan tidak menyebut komputer dikelola organisasi. Pemicu sholat berikutnya mencoba lagi.
- Pemicu sholat terjadwal tidak membuat snapshot, tidak apply, dan tidak menulis jurnal baru bila status kebijakan belum terbaca. Catatan lama yang sudah tidak cocok dengan gambar Windows dibersihkan lebih dulu. Hasilnya `PendingVerification` dan dicoba lagi pada pemicu berikutnya.
- Panel **✓ Perbaikan selesai** dicabut saat pemeriksaan status gagal. Panel baru muncul lagi setelah bukti kategori itu terbaca ulang dan cocok.
- Kategori panduan tidak lagi berpindah sendiri. Sebelumnya, menekan **Jadikan Picture sekarang** di alur Spotlight membuat penyegaran berikutnya memindahkan seluruh panduan ke kategori Picture. Sekarang kategori diambil sekali dari mode Windows yang pertama terbaca, dan pilihan pengguna di panel kiri mengunci kategori itu sampai jendela ditutup.
- Tombol **Periksa status sekarang** tidak lagi dinyalakan dan dimatikan oleh penyegaran tiga detik. Perubahan status tombol itulah yang membuat kursor berkedip di sekitar tombol selama jendela terbuka.
- Panel **✓ Perbaikan selesai** memakai bukti per kategori. Picture memerlukan foto pengguna dari luar folder aplikasi; path, hash, dan asal gambarnya harus tersimpan dan cocok. Slideshow memerlukan gambar aktif yang cocok dengan salah satu slot A–G; tombol Muat ulang LockApp hanya dorongan, dan proses LockApp tidak perlu berjalan saat jendela diperiksa. Spotlight memerlukan mode Spotlight serta gambar aktif yang cocok dengan berkas sah di slot O, creative yang terdaftar di Windows, atau gambar yang dirender Windows. Komputer yang dikelola organisasi tidak dimutasi dan tidak mendapat panel selesai.
- Tindakan perbaikan yang dapat berjalan lama dipindahkan ke worker thread agar jendela tetap responsif. Apply, pemulihan, perawatan cache, perbaikan terpandu, pembatalan eksplisit, dan pemulihan paksa saat update berbagi satu kunci eksekusi di dalam proses, sehingga aksi baru menunggu transaksi sebelumnya selesai. Tautan **Buka pengaturan layar kunci Windows** baru muncul bila perpindahan mode dari aplikasi ditolak Windows.

### Gambar sedang sholat dan banner installer

- **Gambar sedang sholat baru.** Latar layar kunci 1920×1080 digambar ulang sebagai vektor simetris dengan sumbu cermin di x=960: menara, kubah samping, jendela, lampu, ornamen atap, bulan sabit, dan bintang bercermin; setiap bulan sabit kubah dan menara punya celah bersih dari tiangnya; elips tanah separuh terbenam di luar bingkai. Teks tidak lagi menyatu di PNG: judul `Sedang sholat`/`Currently praying` dan `Mohon tidak mengganggu`/`Please do not disturb` dilukis saat runtime mengikuti bahasa aktif (`strings.id.json`, `strings.en.json`, template 792 kunci) bersama nama sholat, jam, logo, dan `AYO JAMA'AH!`.
- **Banner sidebar installer.** `installer/nsis/wizard-banner.bmp` (164×314) memakai siluet masjid baru dengan skala seragam tanpa peregangan, langit lebih lapang, bintang lebih sedikit, dan badge logo Ayo Jama'ah 32×32.
- **Pratinjau gambar sholat ikut berganti bahasa.** Saat bahasa aplikasi diganti, gambar pratinjau di **Pengaturan tambahan** dirender ulang dengan judul dan pesan bahasa aktif.
- **Tombol tutup seragam di overlay warna dan dialog peta.** Tombol `X` di overlay pengaturan warna serta title bar bawaan Windows di dialog **Pilih lokasi pada peta** diganti tombol teks `Tutup`/`Close` seperti jendela anak lain; dialog peta kini memakai header bertema dengan logo aplikasi dan bisa digeser dari header.
- **Gaya tombol, tab, header, dan titlebar mengikuti tema OS (riset ulang dari sumber resmi).** Tema Light/Dark tetap minimalis dengan tombol dan tab membulat halus serta aksen; Windows Classic bergaya Windows 98 SE: latar dialog/kartu abu-abu `#C0C0C0`, title bar gradien `#000080 → #1084D0`, bevel raised empat warna (`#FFFFFF`/`#000000`/`#DFDFDF`/`#808080`), tombol pressed sunken, tab aktif lebih tinggi dan menyatu ke panel, checkbox putih kotak bercentang hitam, header grup gaya legend tanpa kotak, menu abu-abu dengan sorotan `#000080`, kartu sudut kotak, ikon bendera kotak, dan font Tahoma; Windows XP Luna memakai tombol/tab/header bergradien putih-krem berborder `#003C74`, tombol default krem (bukan biru solid), hover berborder oranye, garis oranye hanya pada tab terpilih/hover, tab terpilih menyatu ke halaman putih, checkbox 16 px bercak hijau, slider bertepi hijau, scrollbar biru bergradien dengan tombol panah, titlebar biru, tombol tutup merah, dan font Tahoma; macOS memakai tombol tutup bulat merah polos 18 px di kiri (seimbang dengan tombol bahasa) yang menampilkan ikon × tipis-gelap rapi dan terpusat tepat di tengah lingkaran saat hover, tombol bahasa di kiri, nama aplikasi di tengah title bar, tombol push bergradien, slider putih bulat, input membulat 6 px, tab membulat dengan panel putih, titlebar netral, serta tombol tutup merah bulat; Linux Adwaita memakai palet resmi `#fafafb/#ffffff/#333336`, headerbar putih dengan shade `#e1e1e2`, tombol datar dengan hover/active bertingkat, tombol bahaya merah muda, tab dengan garis aksen bawah 4 px, checkbox radius 3 px, slider putih bulat, input membulat 6 px, scrollbar overlay tipis, dan tombol tutup bulat; Nord/Dracula memakai kontrol datar gelap sudut 4 dengan aksen tema. Menu, tooltip, progress bar, dan panah ComboBox ikut memakai token tema (Classic/XP bersudut kotak, menu Classic abu-abu `#C0C0C0` dengan sorotan `#000080`, menu XP memakai sorotan biru `#316AC5`, progress XP hijau); menu tray menyalin seluruh resource tema saat dibuka sehingga ikut bahasa dan tema global; jendela pratinjau gambar layar kunci yang diperbesar memakai header/title bar kustom bertema, logo, tombol `Tutup`, bentuk sudut tema, dan bisa digeser/ditutup dengan Esc; popup pengingat notifikasi memakai header bergaya title bar tema, tombol `Tutup` bertema, serta latar/pesan/tombol yang membaca resource tema secara dinamis sehingga ikut tema global (termasuk Classic/XP/macOS/Adwaita); kartu dialog memakai radius kontrol tema. Tombol **Simpan/Pakai/Tetapkan** memakai gaya primer dan **Buang perubahan** memakai gaya bahaya; jendela `ConfirmDialog`, `ColorPickerDialog`, `UnsavedChangesDialog`, dan `LanguageManagerWindow` kini memakai header kustom bertema, bukan titlebar native Windows.
- **Bentuk jendela mengikuti tema OS.** Classic, Light, Dark, Nord, dan Dracula memakai sudut luar kotak lancip; Windows XP Luna membulatkan dua sudut atas (8 DIP) dan membiarkan sudut bawah lancip; macOS membulatkan keempat sudut (10 DIP); Linux Adwaita membulatkan keempat sudut (15 DIP sesuai `--window-radius` resmi libadwaita). `WindowCornerRadius` dan `ThemeWindowChrome` memotong bentuk luar jendela utama, seluruh jendela anak, dan dialog secara anti-aliased dengan latar transparan di sudut.
- **Sorotan menu dan item terpilih terbaca jelas di semua tema.** Saat kursor hover di menu bahasa title bar, menu tray, atau item ComboBox/ListBox/tab yang aktif, teks kini mengikuti warna foreground sorotan tema sehingga tidak lagi gelap di atas latar aksen. Gaya `MenuItem`, `ListBoxItem`, dan `ComboBoxItem` meneruskan `Foreground` ke `TextBlock` yang dihasilkan; `ControlStateContrastSmoke` kini memeriksa teks ter-render (512 pemeriksaan, minimum 4,769:1). Warna teks Error/Success/Note Classic juga digelapkan agar tetap memenuhi WCAG AA di permukaan `#C0C0C0`.
- **Cache data offline dimuat malas agar startup cepat dan hemat memori.** Saat paket data offline terpasang, aplikasi hanya memeriksa metadata cache dengan cepat; dataset reverse-geocoder dan poligon zona waktu baru dimuat saat fitur lokasi pertama kali dipakai, di thread latar. Sebelumnya startup memuat semuanya secara sinkron (~6,5 detik dan ~450 MB working set); kini startup tidak lagi menunggu data besar itu dan memori diam tetap rendah.
- **Ringkasan menampilkan informasi hari ini dan hari besar.** Di bawah tanggal dan lokasi, tab **Ringkasan** kini menampilkan baris informasi hari ini: nama hari dan tanggal, penanda akhir pekan bila Sabtu/Minggu, serta daftar hari besar dan penanda kalender yang berlaku hari itu (misalnya hari libur nasional, Idulfitri/Iduladha, puasa sunnah, atau larangan puasa); bila tidak ada, ditampilkan keterangan bahwa tidak ada hari besar atau peringatan khusus. Teks mengikuti bahasa aktif.
- **Header grup Ringkasan seragam dengan Pengaturan di tema Windows Classic.** Kartu **Jadwal hari ini** kini memakai `CardGroup` yang sama dengan kartu Pengaturan, sehingga header grup di Ringkasan memakai permukaan abu-abu berbingkai khas Windows Classic yang sama; seluruh `GroupBox` di jendela utama memakai style tersebut, sedangkan tab Kalender dan Dzikir & Doa tidak memiliki header grup terpisah.
- **Tombol overlay warna selaras tema global.** Semua tombol di overlay **Atur warna widget desktop/taskbar** kini memakai tinggi seragam 30 DIP dengan gaya, padding, dan jarak yang konsisten. Tombol tutup, **Pakai warna**, dan **Batal** mempertahankan kontras teks saat ditekan seperti tombol jendela anak lain, termasuk pada kontrol yang baru terlihat setelah overlay dibuka. Tab pratinjau **Lengkap/Ringkas/Rinci** memakai gaya, ukuran, dan perilaku yang sama dengan tab aplikasi utama. Tombol latar uji menampilkan warna aksen tema saat dipilih, tombol swatch palet dapat diklik langsung untuk berpindah ke mode Kustom dengan cincin seleksi aksen, dan warna tombol, border pratinjau, serta status overlay ikut berubah saat tema global diganti.

### Pemulihan gambar yang benar

- Bila gambar milik pengguna berhasil diverifikasi, tombol **Kembalikan gambar semula** memasangnya ke sumber Picture **sebelum** flag mode ditulis. Sebelumnya jalur mode dinamis hanya menulis flag tanpa memasang gambar, sehingga gambar sholat tetap menetap di sumber Picture dan muncul lagi saat Picture atau Slideshow dibuka. Tanpa sumber yang terverifikasi, pemulihan berhenti dan flag mode tidak ditulis.
- Pemulihan hanya memakai gambar asli Picture yang hash-nya cocok atau bridge dari stream native Windows yang sumbernya terbukti. Render sholat, foto masjid bawaan, salinan perbaikan, serta cache atau riwayat Windows tanpa asal yang terbukti tidak boleh dipasang sebagai sumber pemulihan. Aturan ini ditegakkan satu tempat (`LockScreenRestoreSourcePolicy`) dan diuji otomatis.
- Apply berhenti sebelum mengubah apa pun bila Windows tidak memberi gambar sebelumnya yang bisa dibuktikan: tanpa setter, tanpa jurnal, dan mode tidak disentuh. Sebelumnya gambar sholat tetap dipasang walau bukti gambar sebelumnya tidak ada, sehingga pemulihan sesudahnya tidak punya sumber untuk dipasang kembali.
- Bila tidak ada gambar milik pengguna yang bisa dibuktikan, pemulihan berhenti fail-closed: hasilnya **Gambar sebelumnya berubah atau tidak bisa diperiksa**, jurnal tidak ditutup diam-diam, dan alasan tersimpan sebagai `no-verified-source`. Pada Spotlight dan Slideshow, aplikasi mengembalikan flag mode semula dan mencatat `restore-mode-only`; Windows memakai gambarnya sendiri lagi tanpa gambar dari aplikasi. Jurnal Picture tetap terblokir setelah update, restart, atau pemicu sholat berikutnya, dan baru ditutup setelah pengguna memasang foto miliknya lewat Picture.
- Galat I/O sementara tetap dapat dicoba ulang sebagai `PendingVerification`. Status `no-verified-source` hanya dipakai bila memang tidak ada sumber yang bisa dibuktikan.
- Penangkapan gambar asal mengabaikan render sholat lama dan salinan perbaikan yang tertinggal, sehingga berkas yang bukan milik pengguna tidak pernah dipakai sebagai “gambar semula”.
- Pada Windows 11 23H2, `LandscapeAssetPath` dan `PortraitAssetPath` di registry Creative kosong. Aplikasi mencocokkan stream dengan berkas di folder `Assets` Content Delivery Manager. Bila tidak ada berkas yang cocok, stream tetap dipakai sebagai bridge selama isinya bukan gambar aplikasi, dengan catatan `bridge-uncorroborated`; byte stream tetap bisa berbeda dari yang tampil di layar, jadi hasilnya `visual=unverified`.
- Blok **Mode Windows saat ini** di jendela perbaikan memakai nama pendek, yaitu Picture, Slideshow, Spotlight, atau “tidak dapat dipastikan”. Kotaknya berukuran tetap 258×52 dengan dua baris rata kiri, jadi lebarnya tidak berubah mengikuti panjang teks dan huruf berekor seperti “g” pada Spotlight tidak lagi terpotong. Label pemandu “Pilih mode yang bermasalah di panel kiri…” rata dengan panel kategori.
- Bukti Spotlight tidak lagi bergantung pada folder aset Content Delivery Manager. Pada PC uji, folder `Assets` dan nilai registry `LandscapeAssetPath`/`PortraitAssetPath` kosong padahal Spotlight berjalan; Windows menyimpan gambar yang tampil di slot `LockScreen_O`. Pemeriksaan penyelesaian kini memakai gambar aktif: hash-nya harus sama dengan berkas sah di slot O atau dengan creative yang terdaftar. Slot O yang terisi tanpa gambar aktif yang cocok tidak dihitung, karena slot itu tetap terisi setelah Windows beralih dari Spotlight. Bila belum ada bukti, catatan langkah berbunyi **Menunggu** dengan panduan koneksi internet dan kunci layar sekali; panel selesai tidak muncul dan aplikasi tidak menulis mode atau gambar.
- Gambar yang dirender Windows ikut diperiksa sebagai sumber bukti kedua. Sebelumnya hanya path gambar aktif yang dibaca, sehingga PC yang melaporkan gambar bawaan Windows tetap dianggap tanpa bukti walaupun slot O berisi gambar Spotlight. Sekarang hash stream Windows dicocokkan dengan berkas sah di slot O dan dengan creative terdaftar; nama berkas yang cocok ditulis di catatan langkah. Hasilnya tetap `visual=unverified` sampai ada tangkapan layar dari Windows.
- Layar biru sesaat setelah uji satu menit tidak lagi berasal dari gambar bawaan Windows. Saat gambar asli tidak terbaca, aplikasi dulu menangkap stream yang ternyata berisi `%WINDIR%\Web\Screen\img100.jpg` lalu memasangnya kembali sebagai gambar Picture sebelum menyalakan flag Spotlight. Stream yang isinya gambar bawaan Windows sekarang ditolak, lalu gambar diambil dari slot cache sesuai urutan Windows: Spotlight memakai slot O, Z, lalu A–G; Slideshow memakai Z lalu A–G. Salinan itu dibaca tanpa hak tulis dan tanpa UAC, disimpan sebagai berkas ber-hash, dan hanya dipakai bila bukan artwork aplikasi.
- Ekspor diagnostik menambah path gambar aktif, hash berkas, hash stream, jumlah berkas di slot O, dan teks bukti Spotlight. Dengan begitu laporan dari PC bisa membedakan “slot O berisi gambar tetapi gambar aktif bukan dari slot O” dari “tidak ada bukti sama sekali”.
- Jejak baru untuk bukti: `restore-picture-source owned=yes|no path=…` dan `restore-skip reason=…`. Keduanya masuk ke ekspor diagnostik.
- **Pemulihan cache lock screen saat slot dihapus Windows.** Restore sekarang melewati backup untuk folder slot cache turunan (`LockScreen_A`–`LockScreen_G`) yang sudah dihapus Windows antara apply dan restore, lalu tetap memulihkan berkas cache lain. Sebelumnya satu folder slot yang hilang menggagalkan seluruh restore, menahan jurnal tetap pending, membuat layar kunci tertahan di foto masjid, dan memblokir langkah Picture di jendela Perbaiki mode layar kunci sampai gambar berhasil dipulihkan.

### Jendela Perbaiki mode layar kunci yang ditulis ulang

- Tata letak mengikuti mock yang disetujui: pratinjau gambar aktif dan daftar kategori di kolom kiri, panduan langkah di tengah, status dan catatan langkah di kanan. Jendela memakai header khusus dengan tombol **Tutup** di kanan atas dan bisa digeser, tanpa scrollbar.
- Status dibaca otomatis tiap tiga detik. Menit pengingat, jam, slot cache, state Spotlight, status LockApp, dan sumber gambar Picture ikut disegarkan tanpa perlu menekan tombol.
- Pratinjau gambar layar kunci aktif memakai berkas gambar yang sama dengan pemeriksaan status. Penandanya membedakan **Gambar aplikasi**, **Gambar pengguna**, **Gambar kebijakan**, dan **belum dapat dipastikan**.
- Mode bisa dipindah dari dalam jendela lewat flag mode Windows, dengan dialog konfirmasi dan pemeriksaan ulang flag. Bila Windows menolak, jalan lewat Pengaturan Windows ditampilkan sebagai cadangan. Mode tidak pernah diam-diam diganti.
- Kemajuan disimpan per kategori. Menyelesaikan Picture tidak menandai Slideshow atau Spotlight selesai. Panel hijau **✓ Perbaikan selesai** muncul hanya setelah pemeriksaan khusus kategori itu lolos, semua langkah kategori tersebut berubah menjadi ✓, dan tombol Tutup disorot. Tombol **Mulai lagi dari awal** mengulang kategori itu saja.
- Tombol langkah tidak lagi lahir nonaktif. Jendela menggambar ulang tombol setelah pemeriksaan status selesai, bukan saat pemeriksaan masih berjalan.
- Penyegaran tiga detik berhenti membangun ulang seluruh form. Daftar langkah hanya digambar ulang bila isi atau status tombolnya berubah, sedangkan baris status dan catatan langkah diperbarui di tempat. Jendela tidak berkedip lagi saat status dibaca ulang.
- Tombol kategori, tombol langkah, dan kotak centang memakai gaya kontrol aplikasi, bukan template Windows polos, jadi warnanya sama dengan form utama pada tema terang dan gelap. Latar jendela juga memakai latar yang sama dengan form utama.
- Kaki jendela dipisah garis tipis dari panel di atasnya. Kotak centang **Selalu di atas jendela lain** diberi jarak ke jam penyegaran dan tombol pengaturan Windows.
- Path gambar aktif tidak lagi ditulis di bawah kotak pratinjau, karena baris panjang membuat panel kiri memanjang dan menekan tombol **Periksa status sekarang**. Path dan SHA-256 tetap bisa dilihat dengan mengarahkan kursor ke kotak gambar. Daftar kategori juga bisa digulir, sehingga tombol periksa status selalu terlihat.
- Kotak pratinjau membungkus teks **Belum terbaca** dan pesan kegagalan lain, jadi teksnya tidak terpotong.
- Panel **Catatan langkah** punya scrollbar sendiri dan tetap mulai dari baris terbaru.
- Tombol **Muat ulang LockApp** menjawab dengan panduan Win+L bila LockApp memang belum berjalan di sesi ini. Tidak ada proses lama yang perlu dihentikan, jadi hasilnya bukan kegagalan.
- **Cadangkan & reset** menyebut bahwa profil ini belum punya state lokal Spotlight, lalu mengarahkan ke Tahap 2. Folder yang tidak ada tidak lagi menghentikan alur Spotlight.
- Tombol **Tutup** memakai gaya tema yang sama dengan jendela lain, jadi warnanya berubah saat kursor di atasnya dan labelnya tidak hilang saat ditekan. Penanda selesai hanya menambah garis tepi dan berat huruf.
- Label kotak centang **Selalu di atas jendela lain** diberi jarak dari kotaknya.

### Pengaturan tambahan

- Area gambar layar kunci memakai dua kolom. Empat tombol uji tersusun dua baris dua tombol di kolom kiri: **Coba gambar sholat (1 menit)** dan **Kembalikan gambar semula** di baris pertama, **Hentikan pemulihan otomatis** dan **Matikan fitur ini di PC ini** di baris kedua. Kotak status memakai tinggi minimum 120 DIP tanpa scrollbar di dalamnya, jadi pesan biasa hingga empat baris muat dan roda mouse di atasnya tetap menggulir halaman Pengaturan. Pesan yang lebih panjang, misalnya path, membuat kotak memanjang. Kedua kolom berakhir pada satu garis bawah: kotak **Layar kunci tidak sesuai mode?** duduk di baris terakhir setinggi isinya, sehingga tepi bawahnya sejajar dengan tepi bawah deretan tombol dan tidak ada rongga kosong di dalam kotak. Sisa ruang, bila ada, berada di atas kotak itu.
- Kotak **Layar kunci tidak sesuai mode?** memuat penjelasan singkat untuk Picture, Slideshow, dan Spotlight yang tidak berjalan normal, dan tombol **Perbaiki mode layar kunci…** sekarang ada di dalam kotak itu.
- Tombol **Coba gambar sholat (1 menit)** tetap bisa dipakai setelah pembatalan eksplisit, shutdown, atau update yang dibatalkan. Mode “pemulihan saja” sebelumnya menjawab setiap uji dengan `NoActiveTransaction`, yang tampil sebagai “status layar kunci belum dapat diverifikasi”.
- **Coba gambar sholat (1 menit)** sekarang mensyaratkan izin yang sudah disimpan. Mencentang kotak izin tanpa menekan **Simpan perubahan** dulu menjalankan uji yang sebenarnya ditolak penjadwal, jadi layar kunci tidak berubah walau status uji tampak berjalan. Tombol tetap bisa diklik: bila izin belum tersimpan, dialog menjelaskan sebabnya dan menyediakan **Simpan pengaturan** atau **Batalkan perubahan** tanpa harus mencari tombol simpan sendiri.
- Tombol **Bersihkan riwayat gambar layar kunci** selalu aktif. Sebelumnya tombol itu ikut mati setelah **Reset pengaturan awal** dan tetap mati setelah aplikasi dibuka ulang, karena statusnya dirangkai dengan izin gambar sementara. Sekarang hanya pekerjaan pembersihan yang sedang berjalan yang menonaktifkannya.
- Label **gambar sholat aktif** hanya muncul bila Windows benar-benar memakai mode Picture dan catatan pemulihan yang masih aktif menunjuk berkas yang sama. URI gambar lama yang masih dilaporkan Windows di mode Spotlight atau Slideshow tidak lagi dianggap gambar aktif.
- Salinan perbaikan Picture yang punya catatan asal pengguna (path dan hash cocok, sumber pengguna) dihitung sebagai foto pengguna saat uji berikutnya, sehingga **Coba gambar sholat (1 menit)** tidak lagi berhenti dengan pesan gambar sebelumnya tidak terbukti. Salinan tanpa catatan, salinan yang hash-nya berubah, dan render aplikasi tetap ditolak.
- Status mode Windows dibuat menonjol sebagai pil: **Mode Windows saat ini: Picture (gambar)**. Saat gambar sholat sedang aktif, pil itu memakai penanda **gambar sholat aktif**. Ringkasan mode memakai satu nama yang sama di Pengaturan, jendela perbaikan, dan ekspor diagnostik.

### Pengingat dan perubahan belum disimpan

- Menutup jendela ke tray atau meminimalkannya dengan draft yang belum disimpan kembali menampilkan **Simpan**, **Buang perubahan**, dan **Kembali mengedit**. Sejak 2.6.0, draft yang valid tersimpan diam-diam pada dua tindakan itu. Pilihan sumber kalender yang sudah disimpan saat dipilih tetap berlaku bila draft lain dibuang.
- Pengingat sholat yang jatuh tempo saat Windows terkunci ditampilkan setelah buka kunci dengan pesan dan jam sholat aslinya, termasuk bila waktu sholatnya sudah lewat. Timer tutup otomatis 12 detik baru berjalan saat popup benar-benar tampil. Antrean hanya tersimpan di memori dan hilang bila aplikasi ditutup sebelum buka kunci.
- Tombol **Tampilkan contoh popup** menampilkan popup contoh dari pesan dan menit yang sedang diisi di form, tanpa menyimpan pengaturan atau mengubah jadwal.

### Log dan diagnostik

- Log mencatat `reminder.show`, `reminder.deferred`, dan `reminder.additional.show` saat popup tampil atau ditunda. Status pengingat nonaktif dicatat sekali setiap perubahan status, bukan pada setiap pemeriksaan 15 detik.
- Ekspor diagnostik memuat menit pengingat sholat dan keenam saklar pengingat tambahan.
- Enumerasi slot riwayat tidak lagi menulis satu baris per slot tiap beberapa detik. Sekarang satu baris ringkasan per enumerasi plus satu baris untuk slot yang dilewati, sehingga bukti transaksi gambar tidak tenggelam.
- Ekspor diagnostik menambah bagian **Cuplikan transaksi layar kunci** berisi maksimal 80 baris peristiwa snapshot, apply, restore, bridge, rotasi masjid, dan perbaikan mode.
- Status kebijakan di ekspor diagnostik dan log memakai tiga keadaan. Bila pembacaan gagal, ekspor menulis **tidak dapat dipastikan** dan sumbernya **tidak dapat dibaca**, bukan “tidak terdeteksi”. Log mencatat `state=unreadable` sehingga kegagalan baca terlihat dan perubahannya tidak tertutup oleh keadaan “tidak dikelola”.

### Karantina

- Semua slot yang dibersihkan dipindah ke satu folder `HistoryQuarantine`. Sebelumnya tiap proses membuat folder `HistoryQuarantine-<GUID>` sendiri, sehingga salinan menumpuk lebih dari 1 GB dalam sepekan.
- Nama entri karantina memakai jam komputer, bukan UTC. Folder induknya tetap satu, `HistoryQuarantine`; akhiran berstempel waktu hanya dipakai bila nama slot di dalamnya sudah ada.
- Berkas dipindahkan, bukan disalin. Ruang langsung kembali dan tidak ada salinan gambar berukuran megabyte yang tersisa.
- Isi karantina dipangkas 48 jam setelah dipindahkan dan dijaga di bawah 200 MB, dengan berkas terlama dihapus lebih dulu. Folder lama berpola `HistoryQuarantine-*` ikut dipangkas.
- Sebelum cache masjid ditulis ulang, isi master slot dibandingkan dengan sumber masjid. Timestamp baru atau catatan jurnal saja tidak cukup untuk memberi izin tulis.
- Folder karantina, target pemindahan, dan seluruh folder yang ada pada rantai target diperiksa sebelum berkas dipindahkan. Reparse point, termasuk junction, ditolak dan tidak pernah diikuti ke lokasi lain.

## v2.9.7

### Izin gambar layar kunci

- Halaman **Penyiapan awal** di installer menawarkan izin mengganti gambar layar kunci sementara untuk pemasangan baru atau setelah memilih mulai dari awal. Kotaknya kosong. Bila dicentang, pilihan disimpan untuk executable yang dipasang lalu diterapkan saat aplikasi pertama dibuka. Izin administrator Windows tetap diminta terpisah.
- Pembaruan memakai izin yang sudah tersimpan. Pengguna portable dengan profil baru bisa memberi izin lewat **Pengaturan → Simpan pengaturan**.
- Instalasi baru tidak lagi mengaktifkan gambar layar kunci tanpa izin. Aplikasi hanya mengganti gambar setelah pengguna mencentang opsi di installer atau memberi izin lewat Pengaturan.

### Rotasi foto masjid

- Setelah durasi gambar sholat habis sementara sesi masih terkunci, aplikasi beralih ke foto masjid dalam mode Picture dan menggantinya tiap 30 detik. Urutannya acak tanpa mengulang foto yang sama dalam satu putaran.
- Aplikasi memeriksa URI dan stream sebelum serta sesudah penggantian, menerima JPEG yang disimpan ulang Windows, dan berhenti bila pergantian berikutnya tidak dapat dikonfirmasi. Setelah unlock, mode asal dipulihkan dan cache masjid dibersihkan setelah Windows benar-benar berganti gambar.

### Pemulihan dan pembersihan

- Gambar sholat tetap dipasang bila mode awal diketahui meski gambar sebelumnya tidak dapat dicadangkan. Jurnal v3 mencatat bukti yang tersedia.
- Picture memakai gambar asli lebih dulu, lalu salinan `LockScreen_Z` yang lolos verifikasi, lalu entri riwayat Windows lain yang memenuhi syarat. Jika tidak ada pilihan aman, foto masjid yang sedang aktif dipertahankan. `img100.jpg` tidak dipakai sebagai sumber pemulihan.
- **Bersihkan riwayat gambar layar kunci** mengikuti slot yang dipilih di semua mode, bukan hanya Picture. Dialog melaporkan slot yang dilewati, tetap menyimpan foto sumber, folder Slideshow, dan catatan pemulihan, serta meminta konfirmasi terpisah bila Slot Z dipilih karena gambar itu bisa muncul di layar PIN.
- Pembersihan otomatis hanya menghapus salinan riwayat milik aplikasi yang terbukti sudah tidak aktif. Slot Z dan salinan yang asalnya belum terbukti dibiarkan. Tombol **Bersihkan cache & log** bisa menghapus salinan milik aplikasi tanpa menunggu masa karantina 7 hari.
- Aplikasi tetap memverifikasi URI, stream, dan generasi cache sebelum memakai salinan pemulihan. Bila gambar sebelumnya tidak dapat dibaca, jurnal hanya menyimpan bukti yang tersedia dan pemulihan tidak memakai berkas yang belum lolos verifikasi.

### Perbaikan lain

- Centang data lokasi dan zona waktu tambahan tetap terlihat setelah update atau instal ulang. Centang itu hanya menunjukkan data masih terpasang; izin mengunduh versi baru tetap mengikuti pengaturan unduhan.
- **Jalankan Ayo Jama'ah! sekarang** di halaman akhir installer sudah tercentang. Pilihan membuka aplikasi saat login dan memulai tersembunyi tetap berdiri sendiri.
- Build uji self-contained bisa memakai proyeksi WinRT tertanam, sehingga `Microsoft.Windows.SDK.NET.dll` dan `WinRT.Runtime.dll` tidak lagi menjadi berkas terpisah. Build rilis tetap memakai proyeksi SDK sampai uji kompatibilitas selesai.
- Pemulihan visual Spotlight, layar jam, dan layar PIN tetap perlu diamati langsung. Hash dan berkas yang cocok belum membuktikan piksel LockApp berubah.

## v2.9.6

Selisih neto dari rilis publik terakhir, v2.9.0. Build 2.9.1–2.9.5 adalah versi uji lokal yang tidak pernah dirilis, jadi tidak dicantumkan sebagai versi terpisah.

### Lock screen

- Riwayat lock screen tidak lagi terisi gambar sholat. Slot gambar sholat tidak disimpan sebagai gambar asli, dan slot milik aplikasi dibersihkan setelah pemulihan berhasil. Untuk Spotlight/Slideshow pembersihan ditunda sampai unlock berikutnya agar layar yang sedang terkunci tidak kosong.
- Sebelum gambar sholat dipasang pada mode Spotlight/Slideshow, gambar yang sedang tampil disalin lebih dulu lewat `LockScreen.GetImageStream()`. Saat durasi selesai, gambar itu dipasang kembali sebelum mode asal dipulihkan, sehingga layar tidak sempat menampilkan gambar yang salah. Jurnal v2 menyimpan path, hash, dan sumber gambar; jurnal v1 lama tetap dipulihkan dengan mode saja.
- Apply kini fail-closed: transaksi hanya mengganti gambar bila gambar sebelumnya bisa dibuktikan. Spotlight memerlukan SHA-256 stream yang sama dengan berkas di folder `Assets` provider yang dirujuk registry `...\CurrentVersion\LockScreen\Creative` (`LandscapeAssetPath`/`PortraitAssetPath`), tanpa reparse point. Slideshow dan Picture memerlukan kecocokan dengan berkas lokal yang dilaporkan Windows dan bukan berkas terkelola. Bila verifikasi gagal, tidak ada setter, jurnal, atau perubahan mode; status menjelaskan bahwa jadwal dan pengingat tetap berjalan.
- Fallback ke delapan foto masjid bawaan dihapus. Aplikasi membiarkan gambar pengguna daripada memasang gambar yang tidak bisa dipulihkan. Foto masjid tetap tertanam di `AyoJamaah.dll` beserta kreditnya, tetapi tidak lagi dipakai sebagai bridge.
- Gambar Picture yang hilang tidak lagi diganti dengan mode Spotlight; transaksi dilewati karena gambar sebelumnya tidak dapat diverifikasi.
- Pemulihan memakai setter alternatif bila Windows menolak penggantian, dan jurnal ditutup hanya setelah verifikasi berhasil.
- Perbaikan cache turunan memulihkan gambar utama slot lebih dulu, lalu varian resolusinya. Varian hanya dihapus bila hash-nya terbukti milik transaksi dan master sudah dipulihkan; gambar pengguna tidak pernah dihapus. Perbaikan mode dinamis dibatasi ke target transaksi dan melewati slot Z.

### Dialog riwayat

- **Pengaturan → Penyimpanan & diagnostik → Bersihkan riwayat gambar lock screen** menampilkan thumbnail dalam grid 8 kolom. Klik di mana saja pada kartu untuk memilih; tombol hapus menampilkan jumlah pilihan; sel kosong tidak ikut terhapus.
- Slot yang hanya berisi `LockScreen___<lebar>_<tinggi>.jpg` (tanpa `LockScreen.jpg`) dikenali dan bisa dihapus. Satu slot diperlakukan sebagai kumpulan berkas: master, varian bernomor, dan `_notdimmed`.
- Penghapusan manual hanya berjalan untuk slot terpilih yang tidak aktif, berada di mode Picture, dan identitasnya (hash + timestamp tiap berkas) tidak berubah antara inspeksi, karantina, dan hapus. Di Spotlight/Slideshow slot dilaporkan dilewati, bukan dihapus.
- `LockScreen_Z` tidak disentuh pembersihan otomatis; dialog menampilkannya dengan label “Layar PIN (Z)” dan keterangan bahwa Windows membuat ulang slot itu. Penghapusan manual tetap mengikuti pilihan pengguna.
- Slot dicadangkan ke folder `HistoryQuarantine-*` sebelum dihapus. Folder itu dipangkas otomatis setelah 7 hari, memakai handle terpin, tidak rekursif; junction dihapus sebagai link tanpa menyentuh target.
- Helper izin memberi akses ke semua berkas yang didukung di slot, termasuk varian bernomor. Sebelumnya master yang sudah hilang membuat varian bernomor gagal dihapus karena akses ditolak.

### Aset dan tampilan

- Gambar sholat dan logo dibaca dari resource di dalam `AyoJamaah.dll`; folder portable tidak lagi memuat berkas PNG/JPG lepas.
- Panel riwayat memakai latar lebih tegas pada tema gelap, dan judul kartu pengaturan Windows Classic memakai header bergaya shell klasik.

### Catatan

- Antrean hash `history-cleanup-hashes.json` dari build uji tidak diproses lagi saat startup atau unlock; slot cache tidak dihapus otomatis. Berkas antrean lama dibiarkan utuh.
- Status verifikasi tetap `verification=file-only visual=unverified`. Hash yang cocok dan berkas yang terhapus tidak membuktikan piksel LockApp sudah berubah.
- Spotlight hanya dapat diuji pada Windows yang benar-benar menampilkan foto native dan mengganti foto otomatis. Uji visual **Pulihkan** Picture, recovery setelah restart, Slideshow, dan pemasangan ulang di tengah siklus belum dilakukan.

## v2.9.0
- Data lokasi bawaan menyimpan zona waktu setiap kota. Memilih kota mengisi zona waktu tanpa paket tambahan; paket akurasi opsional menambah batas wilayah dan zona untuk koordinat arbitrer.
- Pencarian lewat peta, koordinat manual, GPS, dan jaringan memakai zona dari batas wilayah, lalu zona penyedia atau kota terdekat. Zona lokasi sebelumnya tidak diwarisi.
- Pilihan menit pengingat, lama tampil gambar, dan maksimal ulang dibatasi; nilai lama yang valid tetap tersedia. Pesan kesalahan numerik muncul di dekat kolom tanpa menggeser layout.
- Persetujuan gambar dan perbaikan tampilan sementara lock screen cukup sekali per sesi. Refresh, uji, dan pemulihan berikutnya tidak meminta izin Windows lagi; aplikasi tetap responsif selama perbaikan berjalan.
- Uji gambar sholat mencoba mengunci layar lagi setelah jendela izin Windows ditutup.
- Pemulihan lock screen mengembalikan mode asal. Picture langsung terlihat; Spotlight dan Slideshow terlihat pada kunci berikutnya dan status menjelaskan. Gambar Picture yang hilang memakai Spotlight.
- Paket offline disimpan di folder data aplikasi yang netral, versi lama dipindahkan otomatis, dan status tidak lagi tertukar dengan v2. Setelah paket lengkap terpasang, checkbox dan tombol unduh terkunci sampai ada versi atau snapshot lebih baru.
- Paket yang tidak lengkap atau rusak tidak membuat aplikasi berhenti; data bawaan tetap dipakai dan unduhan ulang ditawarkan. Unduhan arsip besar diberi waktu cukup dan berkas sementara dibersihkan saat gagal atau dibatalkan.
- Uninstaller dengan pilihan **Hapus semua pengaturan dan data** juga menghapus paket offline di `%LOCALAPPDATA%\AyoJamaah`.
- Payload default tidak lagi memuat data batas wilayah; data itu tersedia lewat paket akurasi opsional. Proyeksi SDK tetap dipakai.

## v2.7.1
- Pin di peta tampil dengan proporsi aslinya; kotak penampung kini mengikuti tinggi pin.
- Titik putih di tengah pin disesuaikan agar sama dengan pin pada kursor peta.
- Teks berjalan di widget bergerak lebih cepat dan tetap halus.
- Label pilihan gerakan widget diperbarui sesuai kecepatan barunya.

## v2.7.0
- Pemilih lokasi lewat peta: klik ikon peta di kanan kolom Nama Lokasi untuk membuka peta dan menaruh titik.
- Pin merah menandai titik yang dipilih. Tombol Tetapkan titik mengisi nama lokasi, koordinat, ketinggian, zona waktu, dan metode hitung.
- Peta bisa digeser dan di-zoom dengan scroll di posisi kursor. Ada tombol untuk menuju lokasi saat ini dengan GPS atau perkiraan jaringan.
- Saat peta dibuka, pin langsung berada di lokasi yang sedang dipakai di form pada zoom 15. Nama lokasi yang sudah ada ikut tampil di kotak pencarian.
- Tile OpenStreetMap langsung dimuat dan bisa dimatikan lewat centang. Tanpa tile, peta tetap memakai grid dan data lokal.
- Daftar hasil pencarian langsung menutup setelah lokasi dipilih.
- Badge zoom, tombol zoom, kotak pencarian, dan checkbox tile dirapikan agar sesuai tema.
- Atribusi OpenStreetMap dan tautan lisensinya tampil di jendela peta.
- Permintaan tile memakai HTTPS, User-Agent aplikasi, batas ukuran respons, dan cache sementara. Alamat IP tetap terlihat oleh server tile selama tile online aktif.
- Aplikasi tetap tanpa WebView2, dan installer maupun versi portable tetap berjalan sendiri.

## v2.6.0
- Tab Dzikir & Doa berisi dzikir pagi, dzikir petang, dan kumpulan doa dari Rumaysho.Com, lengkap dengan teks Arab, transliterasi, arti, dan tautan sumber.
- Pengingat baru untuk libur nasional dan Id, puasa sunnah, larangan puasa, peringatan hari besar Islam, dzikir pagi, dan dzikir petang. Jamnya bisa diatur sendiri.
- Pengingat yang jatuh pada waktu sama digabung dalam satu popup. Popup tambahan dipisah dari popup sholat dan ditata agar tidak bertabrakan.
- Tombol untuk menghentikan pengingat hari itu dan Ingatkan lagi. Jeda pengulangan dan jumlah maksimalnya bisa diatur.
- Kalender Hijriyah menyorot tanggal hari ini saat pertama dibuka, sama seperti kalender Masehi.
- Pengaturan dan tab terakhir tidak hilang lagi saat jendela ditutup ke tray, diminimalkan, atau keluar.
- Warna tautan dzikir dan doa mengikuti tema, termasuk saat kursor diarahkan.
- Checkbox paket data lengkap langsung tersimpan dan menampilkan tanggal paket yang terpasang.
- Tanggal dan jam di status serta isi pengingat memakai format lokal yang mudah dibaca.
- Kategori pengingat dirapikan supaya hari puasa tidak muncul sebagai hari besar, dan sebaliknya.
- Teks bantuan di Pengaturan diringkas agar tidak terlalu penuh.
- Dua doa hujan belum punya transliterasi di sumbernya, jadi kolom Latinnya sengaja dikosongkan.

## v2.5.4
- Jendela Riwayat perubahan tidak lagi memotong kalimat panjang.
- Tanda Markdown seperti bintang dan backtick tidak ikut tampil di teks riwayat.
- Pratinjau catatan rilis di popup pembaruan sekarang memuat teks yang lebih panjang.

## v2.5.3
- Teks riwayat perubahan tidak lagi terpotong pada batas 220 karakter.
- Aplikasi hanya memuat prayer_core dari folder aplikasi. Berkas kosong, symlink, dan berkas di luar folder aplikasi ditolak.
- Ukuran respons pembaruan dibatasi sebelum diperiksa, baik JSON rilis, manifest, maupun tanda tangan.
- Parser catatan rilis dibuat agar tidak bisa dipaksa bekerja berat oleh teks yang aneh.
- Nama berkas di manifest pembaruan diperiksa, dan nama yang berbahaya ditolak.
- Untuk versi 2.4.0 ke atas, pembaruan berhenti kalau manifest atau tanda tangan gagal diverifikasi. Tidak ada lagi fallback ke aset tanpa tanda tangan.

## v2.5.2
- Uninstaller menanyakan apakah pengaturan dan data pengguna disimpan atau dihapus. Pilihan awal adalah menyimpan data.
- Nomor versi aplikasi dan installer sekarang diambil dari satu tempat, jadi keduanya tidak bisa berbeda.
- Mode pembaruan senyap hanya aktif kalau /UPDATEMODE dikirim sebagai argumen tersendiri.
- Argumen /D= ditolak agar folder instalasi tidak bisa diarahkan ke luar folder yang diizinkan.
- Data pengguna hanya dihapus kalau pengguna memilihnya saat uninstall. Jurnal pemulihan lock screen tidak pernah dihapus.

## v2.5.1
- Tersedia tiga installer: universal (x64 dan x86), x64, dan x86. Updater memilih installer sesuai arsitektur Windows, lalu memakai versi universal kalau yang sesuai tidak tersedia.
- Ukuran paket lebih kecil karena komponen runtime yang tidak dipakai dipangkas. Aplikasi tetap berjalan sendiri tanpa perlu memasang .NET Runtime.
- Menu tray memakai tema aplikasi, termasuk warna latar, hover, dan garis pemisah.
- Tray icon tidak lagi bergantung pada WinForms dan tampil konsisten di tema terang maupun gelap.

## v2.5.0
- Data lokasi offline diperluas dengan daftar kota dunia dan data Indonesia dari Kemendagri yang dipadukan dengan GeoNames. Ketinggian permukiman memakai data GeoNames dan sampel Copernicus bila tersedia.
- Paket data global lengkap bisa diunduh dari Pengaturan, dengan progres, pembatalan, dan cache permanen. Tanpa paket ini aplikasi tetap memakai data bawaan.
- Nominatim online tersedia sebagai pilihan dan default-nya mati. Kalau diaktifkan, koordinat bisa dilengkapi lewat reverse geocoding dan nama tempat bisa dicari sebagai saran.
- Instalasi baru mencoba mendeteksi lokasi otomatis: lokasi perangkat atau GPS lebih dulu, lalu perkiraan jaringan, lalu lokasi bawaan.
- Preset instalasi baru mengaktifkan widget desktop, panel taskbar, mulai tersembunyi, jalankan saat masuk Windows, pemeriksaan pembaruan, dan kunci layar saat waktu sholat.
- Pencarian lokasi sekarang membedakan nama yang mirip, seperti Cibarusa dan Cibarusah.
- Widget dan panel taskbar langsung aktif saat dicentang atau disimpan, tanpa perlu keluar-masuk aplikasi.
- Panel taskbar tidak lagi hilang setelah deteksi lokasi otomatis saat instalasi baru.
- Versi yang tampil di Control Panel dan Programs & Features ikut diperbarui setelah pembaruan.
- Paket data global diperiksa dengan SHA-256 sebelum dipakai. Kalau unduhan atau manifest gagal, aplikasi tetap memakai data bawaan.

## v2.4.3
- Versi yang tampil di Control Panel dan Programs & Features sekarang ikut diperbarui setelah pembaruan.
- Semua cara mengisi lokasi, baik manual, data lokal, perkiraan jaringan, maupun GPS, sekarang mengisi nama, ketinggian, zona waktu, koordinat, dan metode hitung dengan lengkap.
- Karakter panah pada halaman selamat datang installer diganti agar tidak tampil rusak.
- Escape pada pengaman lock screen diperbaiki.

## v2.4.2
- Popup pembaruan menampilkan ringkasan catatan rilis versi terbaru.
- Halaman Tentang punya tombol Riwayat perubahan untuk melihat catatan semua versi.
- Pemulihan lock screen tetap dicoba sebelum pembaruan. Kalau verifikasi pemulihan gagal, pembaruan tetap dilanjutkan.
- Installer manual memberi konfirmasi kalau versi yang terpasang sama atau lebih baru.
- Pembaruan otomatis tidak lagi berhenti di dialog konfirmasi versi.

## v2.4.1
- Pembaruan tidak lagi gagal karena akses lintas-thread saat berpindah dari jendela pembaruan ke proses update.
- Menutup jendela pembaruan lebih awal tidak lagi memunculkan error "window has closed".
- Jendela utama bisa dibuka lagi dari tray setelah ditutup.
- Tombol Periksa lagi aktif kembali setelah pembaruan gagal.

## v2.4.0
- Data lokasi Indonesia dari GeoNames bisa dipakai untuk mencari tempat tanpa internet.
- Kalender 12 bulan tersedia di aplikasi.
- Perhitungan jadwal offline memakai tabel KHGT dan Muhammadiyah.
- Alur gambar lock screen diperbaiki, termasuk penulisan berkas sementara dan pemulihan gambar semula.
- Tombol lock screen di Pengaturan dirapikan, dan pratinjau tema kembali normal saat sumber kalender diganti.

## v2.3.1
- Pembaruan delta bertanda tangan dengan manifest JSON dan berkas tanda tangan.
- Pemulihan otomatis saat aplikasi dibuka lagi setelah pembaruan terputus.
- Setiap manifest pembaruan punya tanda tangan yang diperiksa sebelum dipakai. Kalau verifikasi gagal, aplikasi memakai installer NSIS biasa.

## v2.3.0
- Tabel resmi KHGT ditanam di prayer_core untuk perhitungan jadwal tanpa internet.
- Metode Muhammadiyah mengikuti MTT/Pedoman Hisab.
- Gambar lock screen dinamis menampilkan logo, nama sholat, dan jam.
- Kalender Hijriyah dan Masehi tersedia di aplikasi.

## v2.2.1
- Build 32-bit (x86) kembali bisa diterbitkan.
- Nama berkas rilis mengikuti versi secara otomatis.
- Simbol legenda kalender dirapikan.

## v2.2.0
- Simbol legenda kalender sekarang berada di tengah dan tetap tajam di berbagai ukuran layar.
- Rilis hanya bisa dijalankan manual agar tidak terbit tanpa sengaja.

## v2.1.2
- Baris estimasi waktu sholat di halaman Pengaturan dirapikan agar lebih mudah dibaca.
