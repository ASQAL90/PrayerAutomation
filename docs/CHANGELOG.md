# Riwayat perubahan

## v2.9.0 (build lokal, belum dirilis)
- Dataset lokasi menerima kolom `timezone_id` opsional; baris lama tetap kompatibel.
- Pilihan kota memakai zona waktu dari baris dataset, sehingga kota utama tidak bergantung pada paket poligon opsional.
- Pipeline rilis menghitung ulang `timezone_id` dengan GeoTimeZone 7 sebelum publish.
- Resolusi koordinat memakai zona dataset sebagai cadangan hanya ketika pencarian poligon gagal.
- Label paket opsional menjadi **Paket akurasi lokasi & zona waktu global**; klaim ukuran tetap dihapus dari UI.
- Deteksi jaringan dan GPS memakai zona poligon, lalu zona provider atau kota terdekat sebagai cadangan; zona lokasi sebelumnya tidak dipakai ulang.
- Peringatan validasi numerik kini tampil sebagai overlay/popup di bawah field, sehingga field dan tombol lain tidak bergeser atau terpotong saat pesan muncul.
- Pilihan **Menit sebelum waktu sholat**, **Lama tampil gambar**, dan **Maksimal ulang** melebar sesuai isi sehingga teks tidak terpotong sebelum dropdown dibuka.
- Helper izin cache lock screen memakai satu instance named pipe yang tetap hidup dan menjawab pemeriksaan `ping`; refresh atau pemulihan setelah persetujuan tidak lagi memicu prompt UAC baru atau menonaktifkan fitur.
- Pembuatan pipe helper tidak lagi mengoper `PipeAccessRights.ReadWrite` sebagai `additionalAccessRights`. Nilai itu ikut masuk `dwOpenMode` `CreateNamedPipe` dan menyebabkan `ERROR_INVALID_PARAMETER` berulang, helper tidak pernah siap, UAC berulang, dan proses menumpuk.
- Klien helper memantau proses elevated, gagal cepat bila helper keluar, dan tidak memulai helper kedua selama proses sebelumnya masih hidup. Permintaan `grant` setelah persetujuan tidak lagi membuka elevasi baru.
- Klien tidak lagi memasang `ReadTimeout`/`WriteTimeout` pada `PipeStream`. Properti tersebut tidak didukung dan menyebabkan `InvalidOperationException` setelah koneksi berhasil, sehingga persetujuan tampak gagal dan checkbox lock screen kembali nonaktif.
- Perbaikan cache berjalan di luar thread UI, sehingga tombol uji, pemulihan, dan Keluar tetap responsif ketika helper lambat atau gagal.
- Overlay validasi numerik menutup saat fokus keluar atau klik di luar popup. Saat ScrollViewer bergerak, overlay diposisikan ulang agar tetap di field yang sama dan ditutup bila field keluar viewport; overlay muncul kembali saat field invalid difokuskan. Border merah dan tooltip tetap menandai nilai invalid.
- Uji **Coba gambar sholat (1 menit)** mencoba mengunci layar beberapa kali setelah UAC ditutup, dan status izin cache tidak lagi muncul bila persetujuan sudah diberikan.
- Pemulihan kini menjalankan restore turunan cache sebelum operasi gambar/mode native terakhir, sementara jurnal tetap disimpan sampai verifikasi selesai. Setelah itu ada satu pemilihan ulang terjaga sebagai kandidat invalidasi LockApp, lalu mode asal ditulis kembali. Keberhasilan visual repaint pada sesi terkunci yang sama masih harus diamati di Windows.
- Pemilihan titik peta, koordinat manual, GPS, jaringan, dan first-run memakai `FindBundledTimeZoneId` dari dataset bawaan yang sudah diperkaya, bukan cache v2 lama tanpa `timezone_id`. Nama, koordinat, mdpl, dan zona waktu tetap terisi tanpa paket.
- Status cache dibedakan antara data lokasi saja dan paket akurasi lengkap dengan poligon. Cache lama tetap terbaca; statusnya tidak lagi menyiratkan poligon sudah terpasang.
- Pemulihan menyiapkan salinan gambar dengan nama file baru dan memakai `TrySetLockScreenImageAsync`, sesuai catatan Microsoft bahwa penggantian berulang membutuhkan nama berbeda. Identitas file baru dicatat di jurnal agar kegagalan tetap dapat dipulihkan. Uji PC menunjukkan setter berhasil tanpa repaint pada sesi terkunci yang sama.
- Salinan repaint untuk mode asal Spotlight/Slideshow kini memakai prefiks gambar sementara, sesuai skema jurnal. Sebelumnya file bernama prefiks restore ditolak validasi sehingga pemulihan berhenti sebelum setter dipanggil.
- Jika gambar Picture sebelumnya hilang atau tidak dapat diakses (misalnya sisa gambar sementara dari sesi lama), aplikasi mencatat Spotlight sebagai target pemulihan dan tetap memasang gambar sholat. Pemulihan mengembalikan mode Spotlight yang berfungsi, bukan Picture tanpa berkas.
- Uji PC 9 Desember 2026: pemulihan mode Picture langsung terlihat pada sesi terkunci yang sama. Untuk Spotlight dan Slideshow, pengaturan mode sudah kembali tetapi tampilan aslinya baru muncul pada kunci layar berikutnya. Status aplikasi sekarang menjelaskan bahwa mode sudah kembali dan kapan perlu mengunci layar sekali lagi.
- Paket offline mendukung manifest v2 dan v3. `data-v3` diterbitkan sebagai prerelease terpisah dengan aset poligon resmi; release aplikasi dan `data-v2` tetap tidak berubah.
- Unduhan baru disimpan di folder netral `offline-data\pack`, dan `installed.json` mencatat `dataset_version` dari manifest. Cache v3 lama yang masih berada di `offline-data\v2` dimigrasikan otomatis saat aplikasi mulai.
- Setelah paket akurasi lengkap terpasang, checkbox dan tombol unduh dinonaktifkan. Keduanya aktif lagi hanya bila manifest GitHub menawarkan versi dataset atau snapshot yang lebih baru. Status kontrol dihitung ulang saat form dimuat; nilai checkbox tersimpan tidak lagi mengaktifkan tombol.
- Status paket lengkap hanya menampilkan versi dataset (`v3`) beserta lokasi, batas wilayah, dan zona waktu; tanggal snapshot tetap disimpan di metadata dan log. Cache yang tidak lengkap atau rusak menampilkan pesan unduh ulang dan aplikasi tetap memakai data bawaan.
- Unduhan memakai batas waktu 30 menit untuk arsip poligon 26 MB. Checkbox izin tetap terkunci selama unduhan meskipun pemeriksaan manifest startup selesai belakangan; folder sementara dibersihkan saat verifikasi integritas atau validasi poligon gagal.
- Uninstaller dengan pilihan **Hapus semua pengaturan dan data** kini juga menghapus `%LOCALAPPDATA%\AyoJamaah`, tempat paket akurasi offline disimpan. Sebelumnya folder itu tertinggal karena uninstaller hanya menghapus folder `PrayerAutomation`. Pilihan default tetap menyimpan data.
- Payload default kini memakai GeoTimeZone 7 code-only dari source pin yang sama. Arsip poligon resmi dipindahkan ke paket akurasi `data-v3` dan dimuat setelah verifikasi ukuran/SHA-256; kota utama tetap offline melalui `timezone_id`. Proyeksi WinRT embedded diparkir untuk rilis ini; payload tetap memakai proyeksi SDK.

## v2.8.4 (build lokal, belum dirilis)
- Gambar dan turunan cache lock screen kini berada dalam satu persetujuan; checkbox cache tambahan dihapus.
- Helper elevated per sesi disiapkan saat startup atau Simpan, dapat dipakai ulang, dan berhenti bersama aplikasi. Tidak ada Scheduled Task/service.
- Named pipe dibatasi ACL untuk SID pengguna dan hanya menerima grant terbatas dengan pengawasan PID induk.
- Menit pengingat, durasi gambar, dan maksimal ulang menjadi pilihan terbatas dengan nilai lama valid tetap dipertahankan.
- Koordinat, mdpl, dan jeda mendapat validasi karakter/paste/rentang, border merah, pesan inline, dan tombol Simpan yang mengikuti validitas.

## v2.8.1 (build lokal, belum dirilis)
- Memperbaiki Win32 error 5 pada helper cache dengan mengaktifkan `SeRestorePrivilege` sebelum `CreateFile`.
- `WRITE_DAC` kini diperoleh melalui privilege yang didokumentasikan, tanpa perubahan ownership sementara maupun permanen.
- Status privilege sebelumnya dipulihkan setelah operasi ACL, dan tahap privilege dicatat pada log.

## v2.8.0 (build lokal, belum dirilis)
- Lock screen dievaluasi ulang setelah sleep/hibernasi tanpa mengubah deadline transaksi aktif.
- Opsi lanjutan baru dapat memperbaiki turunan cache lock screen Windows yang lama; defaultnya nonaktif.
- Setiap file turunan yang diubah dicadangkan dan dijurnal sebelum replace atomik, lalu dipulihkan dengan pemeriksaan hash.
- Perubahan cache eksternal yang lebih baru dipertahankan. Restore yang gagal mempertahankan jurnal untuk dicoba kembali.
- Helper UAC opsional memberi Modify hanya kepada SID pengguna pada subtree cache akun tersebut, tanpa `takeown`, akses `Everyone`, service, atau aplikasi utama elevated.
- ACL tambahan dapat bertahan setelah transaksi; menonaktifkan opsi tidak menghapus ACL tersebut.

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
