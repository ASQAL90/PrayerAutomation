# Desain smoke visual panel taskbar 2.9.9

Tanggal: 2026-12-17
Status: menunggu persetujuan

## Tujuan

Mengganti checklist manual di notepad dengan harness Windows yang bisa dijalankan
berulang di PC. Harness memasang panel uji ke taskbar Explorer asli, memeriksa
syarat teknis secara otomatis, menyimpan screenshot tiap langkah, lalu menulis
laporan HTML dan JSON. Manusia cukup menilai hal yang memang butuh mata.

## Batasan

- Harness berjalan di sesi desktop interaktif Windows 10 build 19041+ atau
  Windows 11. Tidak dijalankan di runner CI headless.
- Harness tidak mengubah `config.json` pengguna dan tidak memakai profil
  AyoJama'ah yang sedang berjalan.
- Panel yang diuji adalah panel produksi `TaskbarCountdownPanel` dengan
  `AppSettings` baru di memori. Perubahan perilaku produk bukan bagian dari
  pekerjaan ini.
- Shell replacement penuh tidak diotomatiskan. Bila tidak ada host Explorer,
  harness berhenti dengan status lingkungan tidak didukung.
- Screenshot tetap dinilai manusia. Harness tidak mengklaim dapat menilai
  kerapian visual, kontras, atau animasi Peek.

## Pendekatan yang dipilih

1. **Harness C# terpisah (dipilih).** Proyek `tests/TaskbarVisualSmoke` berupa
   aplikasi WPF x64 yang mereferensikan proyek UI lewat alias dan membuat panel
   lewat refleksi, mengikuti pola `FormTypographySmoke`. Kode panel yang diuji
   tetap kode produksi, tanpa menambah API khusus test ke produk.
2. **Script yang menggerakkan aplikasi asli.** Lebih dekat ke pengalaman
   pengguna, tetapi harus mencadangkan dan memulihkan pengaturan, serta rapuh
   saat jendela utama atau dialog ikut merebut fokus. Tidak dipilih.
3. **PowerShell saja.** Cepat dibuat, tetapi tidak bisa memakai langsung tipe
   panel produksi dan sulit membaca status renderer. Tidak dipilih.

## Rancangan harness

### Proyek dan cara menjalankan

- Proyek: `tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj`,
  `net10.0-windows10.0.26100.0`, `Exe`, `UseWPF`, `RuntimeIdentifier win-x64`.
- Referensi: `PrayerAutomation.UI` dengan alias `ProductUi`, ditambah salinan
  `prayer_core.dll` seperti proyek WPF smoke lain.
- Panel dibuat lewat refleksi: tipe `TaskbarCountdownPanel` dan `AppSettings`,
  konstruktor 4 argumen, dengan callback `openDetail` dan `publishStatus`
  buatan harness. Pengaturan monitor dan mode diisi langsung dari argumen atau
  skenario.
- Harness menetapkan mode DPI Per-Monitor V2 sebelum membuat jendela apa pun,
  sehingga koordinat klik, screenshot, dan pembacaan bounds memakai piksel
  fisik yang sama di semua monitor.
- Pembungkus: `tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd`. Script menjalankan
  exe dan meneruskan argumen; harness membuka `laporan.html` dengan browser
  bawaan setelah selesai.
- Publish self-contained win-x64 disiapkan agar PC tanpa .NET SDK tetap bisa
  menjalankan harness. CI hanya membangun dan mengunggah artefak ini; CI tidak
  menjalankan skenario visual.

Argumen yang direncanakan:

| Argumen | Arti |
| --- | --- |
| `--out <folder>` | Folder laporan; default `hasil-uji-taskbar-YYYYMMDD-HHMMSS` di folder kerja. |
| `--mode auto\|embedded\|overlay` | Membatasi ke satu mode; tanpa argumen menjalankan ketiganya. |
| `--monitor primary\|all` | Membatasi pilihan layar; tanpa argumen menjalankan `primary`, lalu `all` bila ada lebih dari satu taskbar. |
| `--include-explorer-restart` | Menambah skenario restart Explorer setelah konfirmasi. Default dilewati. |
| `--no-open` | Tidak membuka laporan di browser setelah selesai. |
| `--no-pause` | Untuk pemanggilan dari script lain. |

### Skenario dan pemeriksaan otomatis

Setiap skenario membuat panel baru, menunggu sampai stabil (maksimal 10 detik),
lalu memeriksa:

- host `Shell_TrayWnd`/`Shell_SecondaryTrayWnd` ditemukan dan dimiliki
  `explorer.exe`;
- mode yang diminta menghasilkan renderer sesuai kebijakan: `embedded`,
  `overlay`, atau `embedded` yang ditolak lalu `overlay` pada mode `auto`;
- jendela panel ditemukan di proses harness, lalu diperiksa:
  - embedded: `GetParent` sama dengan host, ada `WS_CHILD`, terlihat, bounds dan
    region berada di dalam taskbar, monitor dan DPI cocok;
  - overlay: jendela popup dimiliki host atau owner-nya dikosongkan shell,
    bukan child host, memakai style popup dan extended style no-activate,
    terlihat, bounds berada di dalam taskbar, monitor dan DPI cocok;
- teks status dari callback `publishStatus` sesuai keadaan (normal, fallback,
  atau embedded tidak tersedia);
- untuk `primary`, hanya taskbar layar utama yang mendapat panel; untuk `all`,
  setiap taskbar yang lolos pemeriksaan mendapat panel;
- metadata lingkungan dicatat: versi dan build Windows, arsitektur proses, mode
  DPI, daftar monitor dan DPI-nya, posisi serta ukuran tiap taskbar.

Urutan skenario default: `auto/primary`, `embedded/primary`, `overlay/primary`,
lalu `auto/all` bila ada taskbar sekunder. Setiap skenario melewati pemeriksaan
interaksi berikut:

1. **Shortcut taskbar.** Kirim Win+D buka dan tutup, Win+S lalu Esc, Win+Tab
   lalu Esc, tombol Start lalu Esc, dan Win+, tahan lalu lepas. Setelah tiap
   aksi, panel harus kembali terlihat dan masih menjadi bagian host yang benar
   dalam 2 detik. Screenshot diambil sebelum, saat, dan sesudah aksi.
2. **Klik panel.** Klik tengah area panel dengan `SendInput`. Callback
   `openDetail` harus terpanggil tepat satu kali, dan panel tidak boleh merebut
   fokus jendela depan. Posisi kursor dikembalikan setelah uji.
3. **Restart Explorer (opsional).** Hanya dengan argumen dan konfirmasi
   interaktif. Catat handle host lama, hentikan `explorer.exe`, jalankan lagi,
   tunggu handle host baru, lalu pastikan panel terpasang ulang dan tidak
   memakai handle lama. Screenshot diambil sebelum dan sesudah.

Harness menampilkan peringatan bahwa keyboard dan mouse akan dipakai simulasi,
memberi hitung mundur 3 detik, dan memulihkan desktop (Win+D ditutup, Start,
Search, dan Task View ditutup) walaupun pemeriksaan gagal.

### Laporan dan status

- `laporan.html`: ringkasan lingkungan, tabel pemeriksaan, dan screenshot
  tertanam lewat path relatif. Gaya disimpan di dalam file agar bisa dibuka
  tanpa jaringan.
- `laporan.json`: data yang sama untuk pembacaan ulang atau lampiran.
- Screenshot: `screenshot/NN-nama.png`, menangkap area taskbar penuh atau layar
  penuh sesuai langkah.
- Status tiap pemeriksaan: **Lulus**, **Gagal**, **Perlu dilihat**, **Dilewati**.
  Pemeriksaan otomatis memakai Lulus/Gagal; screenshot yang butuh penilaian
  manusia ditandai Perlu dilihat; langkah yang tidak tersedia di komputer itu
  (misalnya monitor sekunder atau restart Explorer) ditandai Dilewati beserta
  alasannya.
- Kode keluar: `0` bila tidak ada Gagal (boleh masih ada Perlu dilihat), `2`
  bila ada Gagal, `3` bila lingkungan tidak didukung (tidak ada taskbar
  Explorer).

### Keamanan dan batas

- Tidak menulis pengaturan, tidak menyalin profil, dan tidak membaca
  `config.json`. Log aplikasi tetap bisa bertambah hanya bila panel mencatat
  error, sama seperti saat aplikasi dipakai.
- Input simulasi hanya berjalan setelah peringatan dan hanya di sesi desktop
  aktif. Harness tidak boleh dijalankan saat layar dibagikan atau sedang ada
  pekerjaan penting.
- Screenshot dapat memuat isi desktop. Pengguna perlu menutup jendela sensitif
  sebelum menjalankan harness dan memeriksa screenshot sebelum membagikannya.
- Bila proses tidak bisa membuat jendela (misalnya dijalankan di sesi service),
  harness berhenti dengan kode 3 dan pesan yang jelas.

## File yang akan ditambah atau diubah

- `tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj` dan file `.cs` harness.
- `tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd`.
- `.github/workflows/ci.yml`: job publish artefak `TaskbarVisualSmoke` win-x64
  self-contained; tidak menjalankan skenario.
- `docs/UI_ACCEPTANCE_ID.md` bagian F dan `docs/TASKBAR_COMPATIBILITY_ID.md`:
  langkah menjalankan harness dan melampirkan laporan; status tetap
  `visual=unverified` sampai laporan PC nyata diperiksa.

## Verifikasi

- Di Termux: build compile-only proyek smoke dengan `EnableWindowsTargeting`
  dan `SkipRustBuild=true`, pemeriksaan `git diff --check`, serta smoke
  `TaskbarPolicySmoke` dan `AdditionalReminderSmoke` tetap lulus.
- Di CI: build Windows harness dan publish artefak harus sukses.
- Di PC Windows: jalankan harness pada Windows 10 dan Windows 11, simpan folder
  laporan, lalu periksa screenshot. Hasilnya yang menentukan status matriks
  T01–T12; sebelum itu tetap belum terverifikasi.
