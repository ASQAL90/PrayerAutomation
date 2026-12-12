# Ayo Jama'ah!

[![Rilis terbaru](https://img.shields.io/github/v/release/asqal90/PrayerAutomation?label=rilis%20terbaru)](https://github.com/asqal90/PrayerAutomation/releases/latest)
[![Unduh](https://img.shields.io/badge/unduh-Windows%2010%2F11-0078D6?logo=windows&logoColor=white)](https://github.com/asqal90/PrayerAutomation/releases/latest/download/AyoJamaah-win-x64.zip)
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

Tangkapan layar dari build 2.6.0; pemilih peta 2.7.0 belum termasuk:

| | |
|---|---|
| ![Halaman utama Ayo Jama'ah!](site/screenshot.webp) | ![Pengaturan ringkasan, standar perhitungan, dan lokasi](site/screenshot-main.png) |
| Halaman utama | Ringkasan, standar perhitungan, dan lokasi |
| ![Tema, pengingat, dan widget](site/screenshot-settings.webp) | ![Pengaturan tambahan](site/screenshot-advanced.webp) |
| Tema, pengingat, dan widget | Pengaturan tambahan |
| ![Kalender Masehi](site/screenshot-calendar-masehi.webp) | ![Kalender Hijriyah](site/screenshot-calendar-hijriyah.webp) |
| Kalender Masehi | Kalender Hijriyah |
| ![Berbagai widget di desktop](site/screenshot-desktop.webp) | ![Pengingat sebelum waktu sholat](site/screenshot-reminder.webp) |
| Berbagai widget di desktop | Pengingat sebelum waktu sholat |

Beberapa menit sebelum waktu sholat, pengingat muncul di pojok kanan bawah layar. Teks saja, tanpa suara, dan hilang sendiri setelah 12 detik. Jumlah menit serta isi pesannya bisa diatur sendiri.

## Unduh

### v2.9.7 (stable terbaru)

Installer kini menanyakan izin gambar layar kunci saat penyiapan awal, jadi instalasi baru tidak lagi mengaktifkannya diam-diam. Saat sesi masih terkunci setelah durasi gambar sholat, delapan foto masjid berganti tiap 30 detik. Pemulihan memakai gambar asli lebih dulu, lalu salinan `LockScreen_Z` yang lolos verifikasi, lalu riwayat Windows yang memenuhi syarat; tanpa pilihan aman, foto masjid aktif dipertahankan. Pembersihan riwayat mengikuti pilihan pengguna dan melaporkan slot yang dilewati. Rilis `v2.9.7` dibangun oleh workflow `Release`; catatan lengkap ada di [`docs/release-notes/2.9.7.md`](docs/release-notes/2.9.7.md).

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
| [AyoJamaah.Setup-2.9.7.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/AyoJamaah.Setup-2.9.7.exe) | Installer universal (x64+x86) |
| [AyoJamaah.Setup-2.9.7-x64.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/AyoJamaah.Setup-2.9.7-x64.exe) | Installer x64 |
| [AyoJamaah.Setup-2.9.7-x86.exe](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/AyoJamaah.Setup-2.9.7-x86.exe) | Installer x86 (32-bit) |
| [AyoJamaah-win-x64.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/AyoJamaah-win-x64.zip) | Portable x64 |
| [AyoJamaah-win-x86.zip](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/AyoJamaah-win-x86.zip) | Portable x86 (32-bit) |
| [SHA256SUMS.txt](https://github.com/ASQAL90/PrayerAutomation/releases/download/v2.9.7/SHA256SUMS.txt) | Checksum SHA-256 semua berkas |

Aset pembaruan delta (`AyoJamaah-update-2.9.7-*.json`, `.sig`, dan `AyoJamaah-delta-2.9.7-*.zip`) juga tersedia di [rilis v2.9.7](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.7) untuk updater aplikasi. Versi lama tetap ada di [daftar rilis](https://github.com/ASQAL90/PrayerAutomation/releases).

Installer dan portable belum ditandatangani, jadi SmartScreen akan memberi peringatan pertama kali jalan.

## Lisensi

MIT, lihat [LICENSE](LICENSE). Komponen pihak ketiga mengikuti lisensinya masing-masing (GeoTimeZone, ODbL untuk data boundary, TimeZoneConverter, GeoNames CC BY 4.0, runtime .NET 10).
