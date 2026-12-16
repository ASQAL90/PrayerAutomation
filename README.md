# Ayo Jama'ah!

[![Rilis terbaru](https://img.shields.io/github/v/release/asqal90/PrayerAutomation?label=rilis%20terbaru)](https://github.com/asqal90/PrayerAutomation/releases/latest)
[![Unduh](https://img.shields.io/badge/unduh-Windows%2010%2F11-0078D6?logo=windows&logoColor=white)](https://github.com/asqal90/PrayerAutomation/releases/latest/download/AyoJamaah.Setup-2.9.8.exe)
[![Unduhan rilis](https://img.shields.io/github/downloads/asqal90/PrayerAutomation/latest/total?label=unduhan%20rilis%20terbaru&logo=github)](https://github.com/asqal90/PrayerAutomation/releases)
[![Situs](https://img.shields.io/badge/situs-asqal90.github.io%2FPrayerAutomation-0e9f6e)](https://asqal90.github.io/PrayerAutomation/)
[![Lisensi](https://img.shields.io/badge/lisensi-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows&logoColor=white)](https://github.com/asqal90/PrayerAutomation/releases)

Aplikasi pengingat sholat untuk Windows yang tujuannya satu: membuat kita **berhenti kerja** waktu sholat tiba. Notifikasi sebelum waktu sholat, lalu PC/laptop dikunci sementara, supaya kita bersegera ke masjid, bukan menunda-nunda.

## Ceritanya kenapa saya bikin ini

Berawal dari keresahan saya di kantor. Di HP saya sudah ada aplikasi pengingat sholat, tapi saya sering mengabaikan alarm-nya, menunda-nunda, ujung-ujungnya kelewatan jamaah di masjid/mushola kantor.

Saya coba cari aplikasi pengingat sholat di internet — semuanya cuma membunyikan adzan dan tidak benar-benar memutus pekerjaan. Padahal yang saya butuhkan bukan suara adzan, saya butuh dipaksa berhenti.

Akhirnya saya buat sendiri: cukup notifikasi sebelum waktu sholat, lalu layar Windows dikunci sementara. Tinggalkan urusan dunia, bersegera ke masjid.

## Cara kerjanya

- Muncul pengingat sebelum waktu sholat (teks saja, tanpa suara/adzan).
- Setelah itu Windows dikunci sementara; kamu harus benar-benar berhenti kerja.
- Jadwal dihitung di komputer, tidak perlu internet; ada beberapa pilihan metode perhitungan, termasuk Muhammadiyah dengan sudut Subuh/Isya 18°, ihtiyat 1–2 menit, dan ketinggian tempat (mdpl).
- Ada kalender Masehi & Hijriyah, widget desktop, panel taskbar, dan pengingat.
- Lokasi bisa diisi manual, dipilih dari data offline, diperkirakan dari jaringan, atau dideteksi dari Windows Location Services. Saat instalasi baru, lokasi dicoba dideteksi otomatis.
- Pencarian nama tempat berjalan offline (GeoNames + hierarki wilayah Kemendagri). Paket data global lengkap bisa diunduh opsional; Nominatim online juga opsional (default mati) dengan fallback offline.
- Mulai 2.7.0, ikon peta di ujung kanan **Nama Lokasi** membuka pemilih titik dengan pin merah, zoom di posisi kursor, geser peta, pencarian lokal, dan tombol lokasi saat ini. Tile OpenStreetMap langsung dimuat saat peta dibuka dan bisa dimatikan lewat centang; tanpa tile, pemilih tetap memakai grid dan data lokal.
- Pembaruan bisa diperiksa sendiri dari GitHub: tombol "Periksa sekarang" di Pengaturan tambahan atau menu ikon tray.
- Jadwal yang muncul adalah hasil hitung aplikasi, bukan pengumuman resmi.

## Cara pakai

1. Unduh installer atau portable di bawah, lalu jalankan/pasang.
2. Buka pengaturan, cek lokasi, zona waktu, dan metode perhitungan.
3. Atur kapan notifikasi muncul, simpan, selesai.
4. Kalau waktu sholat tiba, tinggalkan layar dan bersegera ke masjid.

## Tangkapan layar

Tangkapan layar Ayo Jama'ah! 2.9.8 di Windows 11:

| | |
|---|---|
| ![Halaman depan dengan jadwal sholat hari ini](site/screenshot-2.9.8-halaman-depan.webp) | ![Kalender Masehi 2026 dengan tanggal Hijriyah](site/screenshot-2.9.8-kalender-masehi.webp) |
| **Halaman depan.** Jadwal sholat hari ini, tanggal Hijriyah, dan status pengingat. | **Kalender Masehi.** Kalender 2026 dengan tanggal Hijriyah dan penanda hari ini. |
| ![Kalender Hijriyah 1448 H](site/screenshot-2.9.8-kalender-hijriah.webp) | ![Dzikir dan doa dengan teks Arab](site/screenshot-2.9.8-dzikir-doa.webp) |
| **Kalender Hijriyah.** Kalender 1448 H dengan penanda hari ini dan pilihan bulan. | **Dzikir dan doa.** Dzikir pagi, dzikir petang, dan doa dengan teks Arab, transliterasi, dan arti. |
| ![Pengaturan lokasi dan metode perhitungan](site/screenshot-2.9.8-pengaturan-lokasi.webp) | ![Pemilih titik lewat peta](site/screenshot-2.9.8-peta.webp) |
| **Pengaturan lokasi.** Nama lokasi, koordinat, ketinggian, zona waktu, dan metode perhitungan. | **Memilih lokasi lewat peta.** Pin merah, pencarian lokal, dan tile OpenStreetMap yang bisa dimatikan. |
| ![Pengaturan pengingat waktu sholat](site/screenshot-2.9.8-pengingat.webp) | ![Pratinjau gambar sholat di layar kunci](site/screenshot-2.9.8-gambar-sholat.webp) |
| **Pengingat waktu sholat.** Pengingat teks tanpa suara, pengingat tambahan, dan contoh popup. | **Gambar sholat di layar kunci.** Pratinjau gambar sementara dan durasi tampil. |
| ![Jendela Perbaiki mode layar kunci](site/screenshot-2.9.8-perbaiki-mode.webp) | ![Dialog riwayat gambar layar kunci](site/screenshot-2.9.8-riwayat-layar-kunci.webp) |
| **Perbaiki mode layar kunci.** Panduan Picture, Slideshow, dan Spotlight dengan status per langkah. | **Riwayat gambar layar kunci.** Sepuluh slot A sampai G, O, P, dan Z; slot P dari kebijakan hanya dibaca. |
| ![Diagnostik penyimpanan dan log](site/screenshot-2.9.8-diagnostik.webp) | ![Pilihan mode widget desktop](site/screenshot-2.9.8-mode-widget.webp) |
| **Diagnostik penyimpanan.** Ukuran cache dan log, ekspor diagnostik, dan pembersihan riwayat. | **Mode widget.** Pilihan widget lengkap, satu baris, atau ringkas, plus opsi tampil di taskbar. |
| ![Pilihan tema warna aplikasi](site/screenshot-2.9.8-tema-warna.webp) | ![Pengaturan gerakan dan posisi widget](site/screenshot-2.9.8-tema-widget.webp) |
| **Tema warna.** Delapan pilihan tema, dari Light sampai Dracula. | **Gerakan dan posisi widget.** Widget bisa diam atau berjalan, dengan posisi tetap untuk semua tampilan. |
| ![Pilihan posisi widget](site/screenshot-2.9.8-widget-posisi.webp) | ![Widget lengkap lima waktu dalam satu baris](site/screenshot-2.9.8-widget-satu-baris.webp) |
| **Posisi widget.** Pilihan tengah atas, sudut, atau bawah. | **Widget satu baris.** Tampilan lengkap lima waktu dalam satu baris. |
| ![Widget jadwal sholat di desktop](site/screenshot-2.9.8-widget-desktop.webp) | ![Ringkasan jadwal sholat di taskbar Windows 11](site/screenshot-2.9.8-taskbar-widget.webp) |
| **Widget di desktop.** Widget jadwal sholat dengan latar transparan di atas wallpaper. | **Jadwal di taskbar.** Ringkasan waktu sholat berikutnya di taskbar Windows 11. |

Beberapa menit sebelum waktu sholat, pengingat muncul di pojok kanan bawah layar. Teks saja, tanpa suara, dan hilang sendiri setelah 12 detik. Jumlah menit serta isi pesannya bisa diatur sendiri.

## Unduh

### v2.9.8 (stable terbaru)

Pemulihan gambar layar kunci sekarang berhenti bila gambar semula tidak bisa dibuktikan, jadi aplikasi tidak memasang gambar pengganti yang tidak bisa dikembalikan. Dialog riwayat memakai sepuluh sel tetap (A–G, O, P, Z); slot P yang berasal dari kebijakan organisasi hanya ditampilkan, dan slot yang sedang tampil ditandai. Jendela **Perbaiki mode layar kunci…** menangani Picture, Slideshow, dan Spotlight dari dalam aplikasi. Karantina riwayat memakai satu folder `HistoryQuarantine` yang dipangkas 48 jam dan dijaga di bawah 200 MB. Pengaturan dirapikan, pengingat yang jatuh tempo saat terkunci ditampilkan setelah buka kunci, dan draft yang belum disimpan ditanyakan lebih dulu saat jendela ditutup atau diminimalkan. Rilis `v2.9.8` dibangun oleh workflow `Release`; catatan lengkap ada di [`docs/release-notes/2.9.8.md`](docs/release-notes/2.9.8.md).

### v2.9.0

Data lokasi kini menyimpan zona waktu setiap kota, dan paket akurasi opsional menambah batas wilayah untuk koordinat yang tidak ada di daftar kota. Persetujuan lock screen cukup sekali per sesi, pemulihan gambar lebih aman, dan paket offline punya status serta penguncian unduhan yang lebih jelas. Rilis [`v2.9.0`](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.0) dibangun oleh workflow `Release`; catatan lengkap ada di [`docs/release-notes/2.9.0.md`](docs/release-notes/2.9.0.md).

### v2.7.1

Pin di peta sekarang tampil dengan proporsi aslinya dan titik putihnya sama besar dengan pin pada kursor. Teks berjalan di widget juga bergerak lebih cepat dan tetap halus, dengan label gerakan yang diperbarui. Rilis [`v2.7.1`](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.7.1) dibangun oleh workflow `Release`.

### v2.7.0

Ikon peta di ujung kanan **Nama Lokasi** membuka pemilih titik dengan pin merah, zoom di posisi kursor, geser peta, pencarian lokal, dan tombol lokasi saat ini (perangkat/GPS lebih dulu, lalu perkiraan jaringan). Saat dibuka, pin langsung berada di koordinat form pada zoom 15 dan nama lokasi tampil di kotak pencarian. Tile OpenStreetMap langsung dimuat dan bisa dimatikan lewat centang; tanpa tile, grid dan pencarian lokal tetap bekerja. Rilis [`v2.7.0`](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.7.0) dibangun oleh workflow `Release`.

### v2.6.0

Tab **Dzikir & Doa** memuat dzikir pagi, dzikir petang, dan kumpulan doa dari Rumaysho.Com: Arab, transliterasi Latin, dan arti, dengan kredit di atas serta tautan sumber tiap entri; judul doa tampil sebagai header. Pengingat tambahan mencakup libur nasional & Id, puasa sunnah (keesokan hari pukul `16.00`), larangan puasa/Tasyrik (keesokan hari), peringatan Islam, dzikir pagi, dan dzikir petang; jamnya bisa diatur lewat pilihan jam `00`–`23` dan menit `00`–`59`. Jadwal bersamaan digabung jadi satu popup, sedangkan jadwal beda tetap terpisah. Popup tambahan terpisah dari popup sholat, maksimal 3 popup per layar, dan popup baru menunggu antrean bila ruang layar tidak cukup. Kalender Hijriyah menyorot tanggal hari ini saat pertama dibuka dan mewarnai cell terpilih seperti kalender Masehi; legenda kedua kalender memakai istilah yang sama. Tab terakhir dipulihkan saat aplikasi dibuka lagi. Checkbox paket data lengkap kini tersimpan langsung dan statusnya menampilkan tanggal snapshot. Rilis ini tetap membawa seluruh pengerasan pembaruan serta resolver `prayer_core` dari 2.5.2/2.5.3 dan perbaikan tampilan riwayat perubahan 2.5.4. Aplikasi tetap self-contained tanpa .NET Runtime terpisah. Rilis [`v2.6.0`](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.6.0) dibangun oleh workflow `Release`.

| Berkas | Keterangan |
|---|---|
| [AyoJamaah.Setup-2.9.8.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/AyoJamaah.Setup-2.9.8.exe) | Installer universal (x64+x86) |
| [AyoJamaah.Setup-2.9.8-x64.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/AyoJamaah.Setup-2.9.8-x64.exe) | Installer x64 |
| [AyoJamaah.Setup-2.9.8-x86.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/AyoJamaah.Setup-2.9.8-x86.exe) | Installer x86 (32-bit) |
| [AyoJamaah-win-x64.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/AyoJamaah-win-x64.zip) | Portable x64 |
| [AyoJamaah-win-x86.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/AyoJamaah-win-x86.zip) | Portable x86 (32-bit) |
| [SHA256SUMS.txt](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.8/SHA256SUMS.txt) | Checksum SHA-256 semua berkas |

Aset pembaruan delta (`AyoJamaah-update-2.9.8-*.json`, `.sig`, dan `AyoJamaah-delta-2.9.8-*.zip`) juga tersedia di [rilis v2.9.8](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.8) untuk updater aplikasi. Versi lama tetap ada di [daftar rilis](https://github.com/ASQAL90/PrayerAutomation/releases).

Installer dan portable belum ditandatangani, jadi SmartScreen akan memberi peringatan pertama kali jalan.

## Lisensi

MIT, lihat [LICENSE](LICENSE). Komponen pihak ketiga mengikuti lisensinya masing-masing (GeoTimeZone, ODbL untuk data boundary, TimeZoneConverter, GeoNames CC BY 4.0, runtime .NET 10).
