# Riwayat perubahan

## v2.9.6
- Foto masjid bawaan yang dipakai sebagai bridge kini dibersihkan dari slot cache lock screen pada unlock berikutnya, sama seperti gambar sholat. `Cleanup` mengantrekan hash gambar sholat dan, bila bridge berasal dari bundel, hash bridge; antrean yang sama diproses saat startup dan unlock. Hash bridge hasil tangkapan stream sengaja tidak diantrekan: byte-nya adalah gambar pengguna sendiri, sehingga menghapusnya berarti menghapus cache pengguna yang sah.
- Slot cache yang hanya berisi `LockScreen___<lebar>_<tinggi>.jpg` (tanpa `LockScreen.jpg` atau `_notdimmed`) sekarang dikenali, ditampilkan di dialog riwayat, dan bisa dihapus berdasarkan hash. `LockScreen_Z` ikut diperlakukan sama dan diberi label “cadangan Windows” di dialog.
- Penghapusan berbasis hash mencocokkan semua berkas yang didukung di satu slot, bukan hanya berkas utamanya. Berkas yang tidak dikenal tetap tidak disentuh.
- Folder karantina `HistoryQuarantine-*` dipangkas otomatis setelah 7 hari, saat startup dan saat tombol bersih-bersih dipakai; pemangkasan tetap berjalan walau ada jurnal pemulihan tertunda.
- Tidak berubah: apply/restore hanya mencadangkan `LockScreen.jpg` dan `*_notdimmed.jpg`, status tetap `verification=file-only visual=unverified`, dan layar yang sedang terkunci masih menampilkan frame terakhir sampai unlock. Hanya portable x64; installer, x86, dan rilis GitHub belum dibuat.

## v2.9.5
- Sebelum mengganti gambar lock screen pada mode Spotlight/Slideshow, aplikasi menyalin gambar yang sedang tampil lewat `LockScreen.GetImageStream()` ke berkas terkelola. Saat durasi selesai, gambar itu dipasang kembali lebih dulu, baru mode asli dipulihkan. Jurnal v2 menyimpan path, hash, dan sumber gambar bridge; jurnal v1 lama tetap dipulihkan dengan mode saja.
- Bila stream tidak dapat dibaca, kosong, terlalu besar, sama dengan gambar sholat, atau menunjuk berkas milik aplikasi, bridge memakai salah satu dari delapan foto masjid yang ditanam di `AyoJamaah.dll`. Tidak ada berkas gambar lepas di folder portable.
- Perbaikan cache turunan sekarang memulihkan gambar utama tiap slot lebih dulu, lalu varian resolusinya. Varian lama hanya dihapus bila hash-nya terbukti milik transaksi dan gambar utama sudah dipulihkan serta lebih baru; stempel waktu yang sama dianggap tidak pasti dan varian dipulihkan, bukan dihapus. Gambar pengguna tidak pernah dihapus.
- Gambar sholat dan logo ikut ditanam di `AyoJamaah.dll`; renderer membacanya dari resource, bukan dari berkas di folder aplikasi.
- Probe read-only v3 menambahkan perbandingan hash stream dengan `OriginalImageFile`, sehingga hasil Picture, Spotlight, dan Slideshow bisa dinilai tanpa menebak apakah stream mewakili gambar yang terlihat.
- Delapan foto masjid memakai CC0, public domain, atau CC BY. Kredit lengkap beserta tautan sumber ada di `docs/IMAGE_CREDITS_ID.md`; jendela Tentang menampilkan ringkasan lokasi, fotografer, dan lisensi. Semua foto diperkecil ke maksimal 2400 piksel, JPEG kualitas 80, metadata EXIF dihapus, tanpa pemotongan.
- Batas verifikasi tidak berubah: status tetap `verification=config-only visual=unverified`. Keberhasilan API, hash, dan flag tidak membuktikan piksel LockApp sudah berubah. Hanya portable x64; installer, x86, dan rilis GitHub belum dibuat.

## v2.9.4
- Indikator pilihan di dialog riwayat lock screen dipindah ke samping label Slot, sehingga tidak lagi menutupi thumbnail. Klik di mana saja pada kartu tetap memilih.
- Panel “Riwayat gambar lock screen” memakai latar yang lebih tegas pada tema gelap; tema terang dan Windows Classic tidak berubah.
- Judul kartu pengaturan di Windows Classic memakai header bergaya shell klasik agar tidak menyatu dengan latar abu-abu jendela. Tema lain tetap memakai tampilan sekarang.
- Probe read-only diperbarui: melaporkan objek stream dan hasil pembacaan secara terpisah, mencoba beberapa jalur baca, dan mendeteksi folder Slideshow. Tidak ada penulisan ke lock screen.

## v2.9.3
- Dialog pembersihan riwayat memakai grid 8 kolom: tujuh slot ditambah satu sel kosong, slot kedelapan mengisi baris, dan slot berikutnya turun ke baris baru. Tidak ada scroll horizontal.
- Thumbnail dan pilihan kartu diperbaiki; klik di mana saja pada kartu untuk memilih, tombol hapus menampilkan jumlah pilihan, dan sel kosong tidak ikut terhapus.
- Paket uji menyertakan probe read-only `GetImageStream` untuk memeriksa apakah gambar lock screen yang sedang tampil dapat dibaca sebelum mode Spotlight/Slideshow dipulihkan.

## v2.9.2
- Pemulihan gambar lock screen memakai setter alternatif bila Windows menolak penggantian gambar; jurnal ditutup hanya setelah verifikasi berhasil.
- Slot gambar sholat dibersihkan setelah semua jalur pemulihan yang berhasil. Untuk Spotlight/Slideshow, pembersihan ditunda sampai unlock/lock berikutnya agar layar kunci tidak kosong.
- Dialog pembersihan riwayat kini menampilkan thumbnail sehingga pengguna memilih gambar sholat yang ingin dihapus; gambar pengguna tidak ikut dihapus. Cadangan slot disimpan lebih dulu.

## v2.9.1
- Slot gambar sholat tidak lagi dicadangkan sebagai gambar asli, sehingga riwayat lock screen tidak terus terisi gambar sholat setelah setiap transaksi.
- Pemulihan Spotlight dan Slideshow tidak lagi memilih gambar sholat sebagai gambar Picture terakhir; mode asal dikembalikan tanpa menambah slot baru.
- Setelah pemulihan Picture berhasil, slot gambar sholat milik aplikasi dibersihkan.
- Pengaturan → Penyimpanan & diagnostik memiliki tombol **Bersihkan riwayat gambar lock screen** untuk membersihkan slot lama dengan cadangan; gambar aktif dan berkas asli tidak dihapus. Tindakan ini di luar dukungan resmi Microsoft.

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
