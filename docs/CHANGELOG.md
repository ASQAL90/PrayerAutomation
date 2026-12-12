# Riwayat perubahan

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
- `LockScreen_Z` selalu dilindungi dan tidak pernah dihapus; dialog tetap menampilkannya dengan label “Slot Z (cadangan Windows)”.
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
