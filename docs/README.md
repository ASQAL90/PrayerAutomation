# Indeks dokumentasi Ayo Jama'ah!

## Mulai di sini — ringkasan 2.9.7

> **Rilis 2.9.7:** stable terbaru adalah `v2.9.7`. Installer menanyakan izin gambar layar kunci saat penyiapan awal; setelah durasi gambar sholat habis dan sesi masih terkunci, delapan foto masjid berganti tiap 30 detik. Pemulihan memakai gambar asli, lalu salinan `LockScreen_Z` yang lolos verifikasi, lalu riwayat Windows yang memenuhi syarat. Pembersihan riwayat mengikuti pilihan pengguna dan melaporkan slot yang dilewati. Catatan lengkap ada di [`release-notes/2.9.7.md`](release-notes/2.9.7.md).
>
> **Rilis 2.9.6:** apply fail-closed dengan verifikasi sumber gambar, `LockScreen_Z` dilindungi, dan fallback foto masjid sebagai bridge dihapus. Catatan lengkap ada di [`release-notes/2.9.6.md`](release-notes/2.9.6.md).
>
> **Catatan 2.9.0:** zona waktu kota tersedia dari data bawaan, paket akurasi opsional menambah batas wilayah, persetujuan lock screen cukup sekali per sesi, dan pemulihan gambar serta paket offline diperbaiki. Catatan lengkap ada di [`release-notes/2.9.0.md`](release-notes/2.9.0.md).
>
> **Catatan 2.7.1:** Pin di peta kini tampil dengan proporsi aslinya, titik putihnya sama besar dengan pin pada kursor, dan teks berjalan di widget bergerak lebih cepat serta tetap halus. Catatan lengkap ada di [`release-notes/2.7.1.md`](release-notes/2.7.1.md).
>
> **Catatan 2.7.0:** Rilis 2.7.0 menambah pemilih titik via peta dengan ikon inset di **Nama Lokasi**: pin merah, zoom di posisi kursor, geser peta, pencarian lokal, tombol lokasi saat ini, serta nama dan koordinat form yang langsung tampil. Tile OpenStreetMap dimuat otomatis saat peta dibuka dan bisa dimatikan lewat centang. Catatan lengkap ada di [`release-notes/2.7.0.md`](release-notes/2.7.0.md).
>

> **Catatan 2.6.0:** Rilis 2.6.0 menambah tab Dzikir & Doa dari Rumaysho.Com dan pengingat libur nasional & Id, puasa sunnah (keesokan hari pukul `16.00`), larangan puasa/Tasyrik (keesokan hari), peringatan Islam, dzikir pagi, serta dzikir petang. Popup pengingat tambahan terpisah dari popup sholat dengan maksimal 3 popup per layar; popup baru antre bila ruang layar tidak cukup. Kalender Hijriyah kini menyorot tanggal hari ini saat pertama dibuka, mewarnai cell terpilih, dan legenda kedua kalender disamakan. Checkbox paket data lengkap kini tersimpan langsung dan statusnya memuat tanggal snapshot. Rilis ini tetap membawa seluruh pengerasan 2.5.2/2.5.3 dan perbaikan tampilan riwayat perubahan 2.5.4. Angka versi sebelumnya di dokumen lain adalah riwayat.
>
> **Catatan 2.5.4:** Rilis 2.5.4 merapikan tampilan riwayat perubahan yang sebelumnya terpotong dan tetap membawa seluruh pengerasan dari 2.5.2/2.5.3. Catatan versi lama di bawah tetap berlaku sebagai riwayat.
>
> **Catatan 2.5.1:** Rilis 2.5.1 memfokuskan optimasi ukuran paket self-contained (Tier 1 prune payload, Tier 2 tray native `Shell_NotifyIconW` tanpa WinForms) dan menyediakan tiga varian installer (universal/x64/x86). Angka versi sebelumnya di dokumen lain adalah riwayat.

- [README aplikasi](../README.md): fitur, penggunaan, build, dan batas pengujian saat ini.
- [Catatan rilis 2.9.7](release-notes/2.9.7.md): izin gambar layar kunci di installer, rotasi delapan foto masjid, rantai pemulihan, dan pembersihan riwayat yang lebih luas.
- [Catatan rilis 2.9.6](release-notes/2.9.6.md): apply fail-closed dengan verifikasi sumber gambar, bridge bundel dihapus, Slot Z dilindungi, dan pembersihan riwayat manual yang lebih ketat.
- [Inventaris third-party](THIRD_PARTY_NOTICES.md): komponen yang dipakai source/paket sekarang dan kewajiban atribusinya.
- [Kredit gambar masjid](IMAGE_CREDITS_ID.md): sumber, fotografer, lisensi, ukuran, perubahan, dan hash delapan foto yang tertanam di `AyoJamaah.dll`; sejak 2.9.7 dipakai lagi untuk rotasi setelah gambar sholat, bukan sebagai bridge.
- [Penghargaan dan asal source](SOURCE_ORIGINS_ID.md): referensi teknis dan algoritma lintas bahasa yang dipakai source sekarang.
- [Paket distribusi lokal](DISTRIBUTION_ID.md): riwayat paket lokal dan status unsigned; stable terbaru `v2.9.7`, unduhan aktif memakai aset rilis terbaru.
- [GeoTimeZone](GEOTIMEZONE_LICENSE_ID.md): snapshot logical terikat, input TBB yang dinyatakan, batas lookup dan kewajiban ODbL.
- [Proyeksi WinRT tertanam](EMBEDDED_PROJECTION_ID.md): status build uji 2.9.7, syarat payload, dan hasil uji Windows yang masih terbuka.
- [Metadata publisher](PUBLISHER_METADATA_ID.md): hasil PE, identitas upgrade yang dipertahankan, dan perbedaan metadata/signing.
- [Penandatanganan pembaruan](UPDATE_SIGNING_ID.md): kunci manifest delta, secret CI, dan aset pembaruan rilis 2.4.2.
- [Audit repository lokal](REPOSITORY_AUDIT_ID.md): source/history, output build, catatan internal, dan batas pemeriksaan.
- [Batas pemulihan lock screen](LOCKSCREEN_LIMITATIONS_ID.md): keterbatasan yang belum diselesaikan; bukan panduan bypass keamanan Windows.
- [Desain perbaikan rotasi foto masjid](LOCKSCREEN_ROTATION_FIX_DESIGN_ID.md): model slot Windows dari binary resmi, keputusan Fase 1/2 di 2.9.8, dan sisa yang menunggu verifikasi visual.

## Panduan rinci — sebagian masih perlu sinkronisasi

Dokumen berikut dipertahankan untuk referensi, **bukan seluruhnya instruksi rilis 2.2.1**. Beberapa mencampurkan status lama dengan tambahan branding baru. Gunakan README saat ini untuk nama paket dan alur aktif.

- [Panduan program](prompts/PROGRAM_DOCUMENTATION_ID.md): masih memuat lookup nama online lama, alur tutup/preview sebelum konfirmasi baru, dan referensi paket 2.0.0.
- [Installer](INSTALLER_ID.md): jalur NSIS; snapshot lokal 2.2.1 dan rilis draft 2.4.2 adalah riwayat, paket aktif dibangun workflow `Release`.
- [Persiapan UI/UX](UI_ACCEPTANCE_ID.md): bahan perencanaan uji, bukan hasil acceptance baru.
- [Panduan build/fixture installer](../installer/README_ID.md): banyak path/receipt lama bersifat lokal; jangan langsung menjalankan semua perintahnya.
- [UnsavedChangesSmoke](../tests/UnsavedChangesSmoke/README.md): rincian fixture dan bukti slice; path lokal serta status commit di akhir adalah snapshot historis.

## Riwayat pengembangan — bukan rilis atau acceptance baru

Dokumen riwayat dikelompokkan: spesifikasi/prompt di [`prompts/`](prompts/), catatan progres di [`progress/`](progress/). Isi dan tanggalnya tidak diubah.

- [PRD awal](prompts/PRD.md)
- [Progress 23 Oktober](progress/PROGRESS_2026-10-23_ID.md)
- [Verifikasi 23 Oktober](VERIFICATION_ID.md)
- [Milestone 30 Oktober](progress/MILESTONE_2026-10-30_ID.md)
- [Progress 2 November](progress/PROGRESS_2026-11-02_ID.md)
- [Arsip Python](LEGACY_PYTHON_ID.md)
- [Flowchart program lama](program_full_flowchart.html)
- [Flowchart lock screen lama](lockscreen_restore_flow.html)

Tanggal, hitungan test, hash, dan status di dokumen historis hanya berlaku pada artefak/versi yang disebut. Hasil lama tidak membuktikan bahwa rilis sekarang lolos UI/UX, instalasi, atau pemulihan visual Windows.
