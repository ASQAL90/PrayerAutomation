# Panduan Uji UI/UX Portable — Pengguna Biasa

Panduan ini untuk acceptance manual build C# WPF + Rust. Hasil tes otomatis tersedia di [VERIFICATION_ID.md](VERIFICATION_ID.md); checklist di bawah **belum berarti sudah lulus**. Panduan program aktif ada di [dokumentasi utama](prompts/PROGRAM_DOCUMENTATION_ID.md).

## Sebelum membuka aplikasi

- Gunakan satu PC uji dahulu, bukan komputer yang sedang mengendalikan proses/equipment.
- Pakai akun Windows biasa. Pemasang juga bisa dijalankan sebagai administrator (mis. komputer satu akun administrator); pemasangan tetap untuk pengguna saat ini, tetapi akan muncul peringatan singkat dengan pilihan **Lanjut** atau **Batal**. Jangan memasukkan kredensial ke chat.
- Pertahankan seluruh folder portable; jangan hanya menyalin EXE.
- Build membaca profil lama di `%APPDATA%\PrayerAutomation\config.json`. Pada pemeriksaan build ini, auto-lock tersimpan aktif. Folder portable baru **tidak** membuat profil kosong.
- Buka jauh dari waktu sholat berikutnya. Jika tidak menerima risiko sesi terkunci, jangan buka dahulu; minta peninjauan profil secara terpisah. Verifikasi build tidak mengubah profil Anda.

## A. Buka dan matikan auto-lock untuk uji tampilan

1. Klik dua kali `AyoJamaah.exe` dalam folder portable.
2. Buka tab **Pengaturan**.
3. Pada **Windows dan batas keselamatan**, hilangkan centang **Kunci Windows saat lima waktu sholat**.
4. Untuk uji UI awal, biarkan checkbox **Saya setuju mengubah gambar lock screen sementara** tidak dicentang.
5. Klik **Simpan pengaturan**.
6. Buka kembali Pengaturan dan pastikan dua opsi itu tetap nonaktif. Ini perubahan profil yang Anda lakukan sendiri; bukan sesuatu yang dilakukan oleh suite otomatis.

**Hasil yang diharapkan:** tidak ada prompt UAC/admin, app bisa dinavigasi, dan uji tampilan tidak sengaja mengaktifkan penggantian gambar atau auto-lock. Jika muncul permintaan elevation, hentikan pengujian dan laporkan.

## B. Checklist tampilan dan pengaturan

| ID | Tindakan | Hasil yang diharapkan | Hasil Anda |
|---|---|---|---|
| U01 | Buka Ringkasan, kalender Masehi/Gregorian, Hijriyah, lalu Pengaturan. | Tab mempertahankan bentuk default; isi terlihat dan dapat discroll. | Belum diuji |
| U02 | Coba delapan tema satu per satu; buka dropdown, sorot/pilih item, fokus textbox, klik button, dan centang checkbox. | Teks, background, glyph, item selected/disabled tetap terbaca. Tidak ada tab rounded baru. | Belum diuji |
| U03 | Ubah tema tanpa Simpan, lalu Batalkan perubahan; hide ke tray dan buka kembali. | Tema/form kembali ke nilai tersimpan, bukan preview yang ditinggalkan. | Belum diuji |
| U04 | Bandingkan tombol −/+ koreksi penanggalan Hijriyah dengan helper koreksi waktu; tekan masing-masing. | Label "Koreksi penanggalan hijriyah" tampil di kiri input; ukuran, bentuk, font dan warna helper seragam; perubahan satu hari, rentang maksimum ±7; jadwal harian tidak digeser oleh koreksi tampilan. | Belum diuji |
| U05 | Ubah satu koreksi waktu sholat dengan −/+; amati estimasi sebelum Save. | Hanya waktu terkait berubah sesuai menit. Save menerapkan; Cancel tidak menyimpan preview. | Belum diuji |
| U06 | Aktifkan widget Essential lalu pilih Marquee sebelum Simpan; amati widget aktual, kemudian Simpan. | Perubahan langsung pada widget aktual, bukan panel tiruan. Satu baris bergerak; tidak membeku/melompat setiap refresh jam. Simpan tetap di tab Pengaturan. | Belum diuji |
| U07 | Tunggu isi marquee lewat satu putaran penuh, termasuk sebelum/saat/sesudah wrap. | Tidak ada interval seluruh viewport kosong; teks berikutnya masuk dari sisi kanan. Tanggal Masehi/Hijriyah, jam/timezone, jadwal/countdown, kalender, dan hadis bersumber terbaca; hadis berganti sesudah putaran selesai. | Belum diuji |
| U08 | Coba Essential Statis, Minimalist, dan Medium detail. | Essential mengisi lebar; Minimalist ringkas; Medium detail tidak terpotong. | Belum diuji |
| U09 | Buka/tutup widget dari tray; buka Pengaturan berulang kali. | Tidak ada duplikasi jendela atau hang; menutup widget tidak menghentikan reminder. | Belum diuji |
| U10 | Tunggu pengingat pada jadwal yang memang Anda pilih untuk uji. | Popup hanya teks, tanpa suara/adzan. Terbit dan Duha tidak memicu reminder lima waktu. | Belum diuji |
| U11 | Gunakan tombol nama lokasi offline dengan koordinat form yang telah disetujui. | Label permukiman perkiraan muncul tanpa request jaringan; tidak dianggap alamat persis. | Belum diuji |
| U12 | Buka form reverse geocoding online tanpa consent. | Tidak ada koordinat dikirim; consent diperlukan dan harus diberikan lagi setelah form dibuka ulang. Tidak perlu mengirim lokasi nyata untuk menguji UI ini. | Belum diuji |
| U13 | Ubah Medium detail/posisi/tema/visibilitas tanpa Simpan; Batalkan, lalu ulangi dan tutup ke tray. | Actual widget/form/tema kembali ke baseline; widget yang tadinya disembunyikan manual tetap tersembunyi. Tidak ada draft disimpan. | Belum diuji |
| U14 | Simpan pilihan widget baru dari Pengaturan, ubah lagi tanpa Simpan, lalu Batalkan/reopen tray. | Tetap di tab aktif setelah Simpan; Cancel/reopen kembali ke baseline baru. Hanya pilihan tab atau perintah tray bertarget yang menavigasi. | Belum diuji |
| U15 | Baca penjelasan lokasi, izin online, widget, tema dan opsi Windows; ubah ukuran jendela lalu scroll sampai bawah. | Paragraf rata kiri, jarak baris/indentasi konsisten, checkbox dapat dibaca, peringatan/error tidak hilang. Tidak ada kontrol wajib yang tak terjangkau. | Belum diuji |

Delapan tema: Light, Dark, Windows Classic, Windows XP Luna, macOS, Linux Adwaita, Nord, Dracula. Periksa pada DPI/resolusi yang Anda gunakan. Ukuran atau kontras yang lulus di harness belum menggantikan hasil mata pengguna.

Harness terbaru lulus 14/14 langkah, dua ukuran form dan 16 kasus lifecycle widget tanpa membuka aplikasi utama. Ini tidak mengisi kolom **Hasil Anda**. Nama metode pada ComboBox tertutup masih dapat terpotong di lebar 940 DIP; tepi helper `+` dan DPI monitor perlu pengamatan pengguna.

## C. Uji gambar lock screen — tiga mode, tanpa auto-lock

Ini **mengubah pengaturan lock screen pengguna**. Lakukan hanya ketika Anda menerima efek tersebut dan siap memulihkannya. **Auto-lock tetap nonaktif.** Jangan mengubah jam Windows, membuat waktu sholat buatan, atau mengubah Registry untuk mempercepat tes.

### Persiapan tiap mode

1. Buka Windows **Settings > Personalization > Lock screen**.
2. Pilih satu mode awal untuk diuji: Windows Spotlight, Picture, atau Slideshow.
3. Untuk Picture, pilih file yang masih ada dan mudah dikenali. Untuk Slideshow, catat folder/options agar dapat dibandingkan setelah restore.
4. Periksa wallpaper desktop secara terpisah dan ingat tampilannya; fitur ini tidak boleh mengubahnya.
5. Buka Pengaturan aplikasi dan baca status lock screen. Jika checkbox disabled atau ada status pending/error, jangan memaksa enable/elevate.
6. Jika setuju, centang **Saya setuju mengubah gambar lock screen sementara**, lalu **Simpan pengaturan**.
7. Biarkan aplikasi berjalan sampai salah satu dari lima waktu wajib berikutnya. Build ini tidak menyediakan tombol trigger segera dalam panduan ini.

### Pengamatan dan restore

- Setelah event, periksa status aplikasi. **Status accepted/readback bukan bukti gambar terlihat.**
- Jika Anda setuju mengunci sesi secara manual, tekan **Win+L** dan periksa gambar sementara. Win+L adalah tindakan Anda, bukan bukti scheduler auto-lock.
- Unlock sendiri menggunakan metode login biasa; jangan mengirim PIN/password/kode ke chat.
- Tunggu **60 menit** dari event, dengan app tetap berjalan. Timer ini bukan deteksi selesai sholat.
- Buka Settings Windows untuk memeriksa mode, lalu periksa lock screen lagi secara manual bila Anda setuju. Bandingkan wallpaper desktop secara terpisah.

| ID | Mode awal | Hasil restore yang harus diterima | Hasil Anda |
|---|---|---|---|
| L01 | Spotlight | Kembali ke **mode Windows Spotlight**. Tidak harus kembali ke gambar Spotlight yang sama; URI/gambar awal bukan syarat. | Belum diuji |
| L02 | Picture | Kembali ke **mode Picture dan gambar asal** yang dipilih sebelum tes. Jika backup tidak valid, app harus menahan apply baru. | Belum diuji |
| L03 | Slideshow | Kembali ke **mode Slideshow**; bandingkan folder/options dan slideshow berjalan. Build hanya menyimpan flags mode, bukan backup konfigurasi lengkap. | Belum diuji |
| L04 | Semua mode | Wallpaper desktop tetap sama. Hasil ini dicatat terpisah dari hasil lock screen. | Belum diuji |

Ulangi satu mode per siklus; jangan mengganti mode di tengah restore normal. Jika Anda memang mengubah mode/gambar sendiri saat transaksi aktif, aplikasi seharusnya menghormati override; itu kasus uji terpisah, bukan restore normal yang gagal.

### C2. Gambar dan cache lock screen — build lokal 2.9.0

Lakukan setelah pencadangan pengguna siap. Fitur ini meminta UAC dan mengubah ACL cache Windows.

1. Aktifkan **Saya setuju mengubah gambar dan turunan cache lock screen sementara**, lalu Simpan. Baca dan setujui UAC untuk menyiapkan helper per sesi.
2. Restart aplikasi dan berikan persetujuan sekali lagi bila diminta. Setelah helper disetujui, refresh Pengaturan atau pemulihan setelah tes tidak boleh memunculkan prompt UAC baru maupun pesan `Izin cache belum diberikan` pada sesi yang sama.
3. Jalankan **Coba gambar sholat (1 menit)** hanya sebagai pengujian visual, bukan aktivasi. Setelah UAC ditutup, layar harus terkunci otomatis; bila tidak, catat pesan dan waktunya. Selama pemasangan/pemulihan, tombol lain dan **Keluar** harus tetap responsif. Periksa gambar aktual setelah `Win+L`, bukan hanya status `Applied`. Untuk kandidat repaint, tetaplah pada permukaan terkunci yang sama sampai deadline lewat dan catat apakah gambar/mode asal tampil kembali **tanpa unlock→lock tambahan**. Ulangi pada Picture, Spotlight, dan Slideshow.
4. Saat gambar aktif, lakukan sleep/hibernasi lalu bangunkan. Periksa gambar kembali dan pastikan deadline tidak berubah.
5. Setelah satu menit atau **Kembalikan gambar semula**, periksa gambar/mode aktual dan pastikan jurnal serta backup terkelola dibersihkan. Status tidak boleh berubah menjadi izin cache belum diberikan bila persetujuan sudah diberikan.
6. Uji perubahan gambar manual dari Settings saat transaksi aktif; perubahan pengguna tidak boleh ditimpa.
7. Jika restore gagal, jangan gunakan **Hentikan pemulihan otomatis** kecuali tampilan sudah benar dan Anda menerima penghapusan catatan pemulihan.
8. Tutup aplikasi dan pastikan helper per sesi ikut berhenti. Selama satu sesi hanya boleh ada satu proses aplikasi dan satu helper elevated; tidak boleh ada helper baru pada setiap apply/restore. Tidak boleh ada Scheduled Task/service baru. Proses yatim dari build gagal sebelumnya dapat dibersihkan sekali lewat Task Manager setelah aplikasi ditutup.
9. ACL Modify tambahan dapat bertahan setelah pengujian; uninstall aplikasi tidak menghapusnya. Jangan mencoba memperbaiki ACL manual dengan rekursi dari akar `SystemData`.

Catat versi Windows, hasil UAC, gambar sebelum/sesudah, dan entry `lock-screen.cache.*` dari log. Hash cache yang benar tetap bukan bukti visual.

### C3. Validasi pengaturan numerik — build lokal 2.9.0

1. Pada **Menit sebelum waktu sholat**, **Lama tampil gambar**, dan **Maksimal ulang**, pastikan pilihan menampilkan isi penuh tanpa terpotong sebelum dropdown dibuka. Nilai kustom lama yang valid harus tetap muncul sebagai opsi tambahan.
2. Pada Lintang/Bujur, coba nilai desimal negatif dengan titik dan koma. Keduanya harus diterima selama masih dalam rentang.
3. Pada Lintang/Bujur/Ketinggian/Jeda, coba huruf dan simbol yang tidak valid melalui ketik dan paste. Field harus menunjukkan border merah dan pesan overlay/popup di bawah field; field, label, dan tombol lain tidak boleh bergeser, mengecil, atau terpotong.
4. Menolak karakter tidak boleh menggeser field ke kanan; border dan pesan peringatan harus tetap terlihat sampai nilai diperbaiki.
5. Klik di luar field/popup dan pindahkan fokus ke kontrol lain. Overlay harus tertutup; border merah dan tooltip tetap menandai nilai invalid. Fokuskan kembali field invalid untuk menampilkan overlay lagi.
6. Scroll halaman Pengaturan saat overlay terbuka. Overlay harus tetap menempel di bawah field yang sama, bukan berpindah ke area lain. Bila field keluar viewport, overlay harus tertutup dan tidak menutupi konten lain.
7. Selama ada nilai invalid, **Simpan pengaturan** harus nonaktif. Jika penyimpanan dipanggil lewat aksi lain, nilai tidak boleh ditulis dan fokus harus menuju field bermasalah.
8. Perbaiki nilai; error harus hilang, overlay tertutup, dan Simpan aktif kembali. Pastikan Batalkan tetap membuang draft dan nilai valid tersimpan setelah reopen.

## D. Recovery dan Exit — uji lanjutan, bukan syarat membuka UI

| ID | Kasus | Yang perlu diamati pada Windows nyata | Hasil Anda |
|---|---|---|---|
| R01 | Matikan consent gambar saat transaksi aktif, lalu Save. | App meminta pemulihan tanpa apply baru; bila gagal/pending, status jelas dan recovery tetap tersedia. | Belum diuji |
| R02 | Pilih Keluar dari tray saat gambar sementara aktif. | App menunggu operasi berjalan dan meminta restore. Bila belum terverifikasi, app boleh tetap hidup untuk retry; jangan anggap hide sebagai exit. | Belum diuji |
| R03 | Anda memilih mode/gambar lain selama transaksi aktif. | App tidak menimpa pilihan baru pengguna. Catat hasil terpisah dari restore normal. | Belum diuji |
| R04 | Recovery sesudah force-close/restart. | Hanya lakukan pada PC uji setelah menerima risiko gambar tertinggal. App yang mati tidak bisa restore sampai dijalankan kembali. Jangan hapus jurnal/backup. | Belum diuji |

Failure scheduler dan interruption sudah diuji memakai backend/native platform terisolasi. Itu tidak berarti fault injection/force-close pada lock screen pengguna sudah diuji. Jangan menyimulasikan failure dengan memblokir file, merusak Registry, atau menghapus gambar asal pada PC harian.

## E. Uji data lokasi 2.5.1 — belum dijalankan

Bagian ini dimulai untuk build `2.5.1`; F01–F03 dan F08–F10 diperbarui untuk build `2.9.0`, F01–F03 diperbarui lagi untuk `2.9.7` (label data tambahan), F11 ditambahkan untuk build `2.9.1` dan diperbarui untuk `2.9.3` (grid 8 kolom, thumbnail, tanpa scroll horizontal) serta `2.9.4` (checkbox di samping label), lalu `2.9.8` (sepuluh sel tetap A–G/O/P/Z dan karantina 48 jam), F12 ditambahkan untuk `2.9.4` (kontras tema gelap dan header Windows Classic), F13 ditambahkan untuk `2.9.5` (bridge serta foto masjid bawaan), diperbarui untuk `2.9.6` (pembersihan bridge, varian bernomor, Slot Z) dan `2.9.7` (rotasi foto masjid), lalu F14 ditambahkan untuk `2.9.7` (izin gambar layar kunci di installer), F15–F17 untuk `2.9.8` (jendela perbaikan mode, susunan Pengaturan tambahan, dan pemulihan fail-closed). Kolom **Hasil Anda** belum diisi; menjalankan checklist ini tidak berarti rilis atau uji pembaruan `2.4.3` sudah diperintahkan.

| ID | Tindakan | Hasil yang diharapkan | Hasil Anda |
|---|---|---|---|
| F01 | Buka Pengaturan tanpa menyentuh opsi paket akurasi. | Checkbox **Data lokasi dan zona waktu tambahan (opsional)** tidak dicentang dan tombol **Unduh data tambahan** nonaktif. Tidak ada unduhan otomatis; data bawaan tetap dipakai. | Belum diuji |
| F02 | Centang izin, klik unduh, lalu amati progres; klik **Batalkan unduhan** sebelum selesai. | Progres/status bergerak tanpa UI membeku; checkbox izin dinonaktifkan selama unduhan dan tombol berubah menjadi batal serta tetap aktif. Pembatalan menghentikan unduhan, membereskan berkas sementara, dan data bawaan tetap dipakai. | Belum diuji |
| F03 | Centang lagi, unduh sampai selesai, tutup aplikasi, putuskan internet, lalu buka kembali. | Status menyebut **Data tambahan v3 terpasang** tanpa tanggal snapshot; checkbox tetap tercentang dan tombol unduh nonaktif setelah restart. Centang itu tidak membuka unduhan versi baru. Pencarian tetap memakai data terverifikasi tanpa internet. Bila hash tidak cocok, aplikasi kembali ke data bawaan dan status menjelaskannya. | Belum diuji |
| F04 | Cari `Cibarusa`, `Cibarusah`, `Cileungsi`, `Cileungsir`, dan `Cicendo` satu per satu; pilih hasil yang sesuai. | Kelima nama tetap merupakan tempat berbeda, kabupaten/kota sesuai, dan tidak ada alias yang menimpa nama resmi. | Belum diuji |
| F05 | Isi lokasi lewat koordinat manual, pilihan nama lokal, perkiraan jaringan, dan GPS. | Enam kolom — nama, mdpl, zona waktu, lintang, bujur, dan metode — terisi di semua jalur. Pilihan Muhammadiyah 99 di Indonesia tidak ditimpa. GPS dan jaringan tidak mewarisi zona lokasi sebelumnya; bila poligon tidak tersedia, zona diambil dari provider atau kota terdekat. | Belum diuji |
| F06 | Gunakan titik `-6.4106170,107.0961768` dan `-6.23489335,106.98961635`. | GPS menghasilkan permukiman terdekat yang benar-benar dekat, bukan dipaksa menjadi `Cibarusa`; jaringan menghasilkan `Bekasi, Kota Bekasi`. Nilai mdpl tidak kosong dan sumber ketinggian tercatat pada data. | Belum diuji |
| F07 | Pilih kota dari daftar lokasi pada build yang datasetnya sudah memuat `timezone_id`, lalu bandingkan dengan koordinat manual di titik yang sama. | Pilihan kota mengisi zona dari baris dataset; koordinat manual tetap memakai hasil poligon. Keduanya sama untuk kota besar, dan tidak ada pengecualian yang menghentikan pengisian form. | Belum diuji |
| F08 | Setelah paket lengkap terpasang, hapus `global.tsv.gz` (atau rusakkan isinya) di `%LOCALAPPDATA%\AyoJamaah\offline-data\pack`, lalu buka aplikasi. | Aplikasi tidak crash. Status menjelaskan data **tidak lengkap atau rusak** dan meminta unduh ulang; pencarian tetap memakai data bawaan, dan checkbox/tombol unduh tersedia lagi. | Belum diuji |
| F09 | Pada profil bersih dengan mode lock screen **Picture**, jalankan **Coba gambar sholat (1 menit)** tanpa gambar aplikasi sebelumnya, lalu **Kembalikan gambar semula**. | Apply tetap berjalan meski gambar Picture lama tidak dapat dibaca. Saat pemulihan, aplikasi hanya boleh memasang gambar asli Picture yang hash-nya cocok atau bridge dari stream native Windows yang sumbernya terbukti. Salinan riwayat/cache Windows tanpa asal yang terbukti tidak boleh dipasang. Bila sumbernya terverifikasi, gambar itu dipasang **sebelum** flag mode ditulis. Bila tidak ada sumber yang bisa dibuktikan, pemulihan berhenti fail-closed: status berbunyi “belum bisa diverifikasi”, jurnal tetap ada dengan alasan `no-verified-source`, dan tidak ada foto masjid yang dipasang. Tidak ada perpindahan otomatis ke Spotlight. | Belum diuji |
| F10 | Pada profil dengan mode awal **Spotlight**, jalankan **Coba gambar sholat (1 menit)**, lalu **Kembalikan gambar semula**; ulangi untuk **Slideshow**. | Bila sumber pengguna berhasil diverifikasi, aplikasi pemasangnya ke Picture **sebelum** flag mode asli ditulis, sehingga gambar sholat tidak lagi tertinggal dan muncul lagi saat Picture atau Slideshow dibuka. Bridge dari stream native Windows disimpan hanya bila hash stream cocok dengan sumber Windows yang sedang dipakai. Bila bridge tidak dapat dibuktikan, transaksi tetap berjalan, tetapi pemulihan tidak memasang sumber lain dan jurnal tetap terbuka sampai pengguna menyelesaikannya lewat Picture. Setelah unlock lalu lock lagi (atau Switch user), mode asal tampil bila pemulihan mode berhasil. Jurnal lama v1/v2 tetap dibaca. | Belum diuji |
| F11 | Setelah beberapa transaksi lock screen, buka **Pengaturan → Penyimpanan & diagnostik → Bersihkan riwayat gambar layar kunci**. | Dialog menampilkan sepuluh sel tetap dalam satu jendela yang tidak bisa diubah ukurannya dan tidak memakai scrollbar: A sampai G pada satu baris, lalu O, P, dan Z pada satu baris kartu tersendiri yang sejajar. Sel yang belum berisi gambar tetap tampil dengan tulisan “Kosong”. Thumbnail muncul tanpa tertutup kotak pilihan; huruf slot dan ringkasan berkas ada di bawah gambar. Slot yang hanya berisi `LockScreen___<lebar>_<tinggi>.jpg` juga tampil. Slot P hanya ditampilkan tanpa tombol hapus; bila komputer memakai kebijakan organisasi, banner menjelaskan bahwa pembersihan tidak mengubah kebijakan. Slot Z tampil dengan peringatan layar PIN, dan slot tak dikenal seperti `LockScreen_Q` hanya disebut namanya. Slot A–G yang gambarnya sedang dipakai Windows bertanda **Aktif**; bila gambar itu tidak terbaca, dialog menyebutkannya. Tombol **Muat ulang** membaca ulang isi slot tanpa menutup dialog, dan **Batal** menutup dialog. Klik di mana saja pada kartu untuk memilih; tombol hapus menampilkan jumlah pilihan. Pembersihan manual mengikuti slot yang dipilih di semua mode, termasuk slot aktif. Slot terpilih dipindahkan ke karantina `HistoryQuarantine` lalu dilepas dari cache; foto sumber, folder Slideshow, dan jurnal tetap ada. Slot yang berubah saat diperiksa dilaporkan dilewati. | Belum diuji |
| F12 | Buka **Pengaturan** pada tema **Dark**, lalu **Windows Classic**; bandingkan dengan **Light**. | Dark: panel “Riwayat gambar lock screen” terlihat sebagai blok yang berbeda dari kartu, teks tetap terbaca. Light: panel tidak berubah dari 2.9.3. Classic: judul setiap kartu pengaturan duduk di header abu-abu bergaya shell klasik dan tidak menyatu dengan latar jendela; kartu tetap putih dan isinya tidak terpotong. Tema lain tidak berubah. | Belum diuji |
| F13 | Ekstrak ZIP 2.9.8 ke folder baru, lalu periksa isi folder sebelum menjalankan aplikasi. Buka **Tentang**, jalankan satu transaksi **Picture**, dan biarkan sesi terkunci melewati durasi gambar sholat. | Folder portable tidak memuat `sedang_sholat.png`, `AyoJamaah-logo-white.png`, atau berkas `masjid-*.jpg` lepas; semua gambar ada di dalam `AyoJamaah.dll`. Jendela Tentang menampilkan delapan baris kredit masjid. Saat durasi habis dalam keadaan terkunci, foto masjid berganti tiap 30 detik tanpa mengulang foto yang sama dalam satu putaran; gambar sholat tidak ikut. Aplikasi berhenti mengganti bila pergantian tidak terkonfirmasi, dan juga berhenti bila slot cache terbaca tetapi tidak ada slot yang terbukti diisi Windows untuk foto masjid itu; foto terakhir dipertahankan. Setelah unlock, mode asal dipulihkan dan status tidak mengklaim piksel sudah berubah. | Belum diuji |
| F14 | Pasang installer 2.9.7 pada profil Windows tanpa `config.json`, pertama dengan centang lalu tanpa centang **Izinkan Ayo Jama'ah! mengganti sementara gambar layar kunci**. Ulangi sebagai upgrade di atas instalasi yang sudah punya pengaturan. | Halaman **Penyiapan awal** muncul untuk pemasangan baru dan setelah **Mulai dari awal**, dengan kotak kosong. Bila dicentang, aplikasi memakai izin itu saat pertama dibuka; bila tidak, gambar layar kunci tetap nonaktif sampai pengguna memberi izin di **Pengaturan → Simpan pengaturan**. Upgrade memakai izin tersimpan dan tidak menampilkan halaman itu. Izin administrator Windows tetap diminta terpisah. | Belum diuji |
| F15 | Buka **Pengaturan → Penyimpanan & diagnostik → Perbaiki mode layar kunci…** pada mode Picture, lalu ulangi pada Slideshow (layar tidak terkunci) dan Spotlight. | Jendela mengikuti tata letak yang disetujui: pratinjau gambar aktif dan daftar kategori di kolom kiri, panduan langkah di tengah, status dan catatan langkah di kanan; header bisa digeret dengan tombol **Tutup** di kanan atas; tidak ada scrollbar. Status diperbarui otomatis tiap tiga detik. Pratinjau memakai berkas gambar aktif yang sama dengan pemeriksaan status dan memberi penanda **Gambar aplikasi**, **Gambar pengguna**, **Gambar kebijakan**, atau **belum dapat dipastikan**. Mode bisa dipindah dari dalam jendela lewat flag Windows dengan dialog konfirmasi dan pemeriksaan ulang flag; Settings hanya jalan cadangan saat ditolak. Memperbaiki satu kategori tidak menandai kategori lain selesai. Panel hijau **✓ Perbaikan selesai** hanya muncul setelah bukti khusus kategori itu lolos: Picture memakai foto pengguna dari luar folder aplikasi yang path, hash, dan asal gambarnya sudah tersimpan dan cocok, Slideshow memakai reload eksplisit dan satu proses LockApp yang terverifikasi, Spotlight memakai mode Spotlight, aset yang bisa dipakai, serta hash gambar aktif yang cocok dengan gambar creative yang terdaftar di Windows. Semua langkah kategori itu berubah menjadi ✓ dan tombol Tutup disorot. Komputer yang dikelola organisasi tidak mendapat panel selesai. Pemasangan ulang Picture memakai salinan baru ber-hash dan berkas asli tidak berubah. Muat ulang LockApp menolak saat layar terkunci dan hanya menghentikan satu proses di sesi konsol. Reset Spotlight menolak bila mode bukan Picture atau ada kebijakan organisasi, memindahkan hanya `settings.dat`, `settings.dat.LOG1`, `settings.dat.LOG2`, dan `roaming.lock` ke cadangan ber-hash, dan meninggalkan aset serta album. Pada komputer yang dikendalikan kebijakan organisasi, tombol yang mengubah gambar atau mode dinonaktifkan. Bila status kebijakan tidak terbaca, jendela menulis **belum dapat dipastikan**, tombol perubahan tidak berjalan, dan panel selesai tidak tampil; panel yang sudah muncul dicabut pada pemeriksaan yang gagal. Selama transaksi pemulihan masih aktif, semua langkah yang mengubah gambar atau mode diblokir dengan penjelasan. Jurnal `no-verified-source` hanya boleh diselesaikan lewat Picture: pilih foto asli, pasang salinan yang hash-nya cocok, lalu tutup catatan itu. Slideshow, Spotlight, reset, dan reload LockApp tetap diblokir selama jurnal ada. Jurnal transaksi aktif tidak boleh ditutup. | Belum diuji |
| F16 | Buka **Pengaturan → Pengaturan tambahan** pada mode Picture, Slideshow, dan Spotlight; jalankan **Coba gambar sholat (1 menit)** lalu lihat lagi. | Area gambar layar kunci memakai dua kolom dan dua baris: pratinjau di kiri, pengaturan di kanan; tombol uji di kiri bawah, blok perbaikan “Gambar lama masih tampil?” di kanan bawah sejajar dengan kelompok tombol. Blok perbaikan tidak bergeser ketika teks status berubah panjang. Pil status menampilkan **Mode Windows saat ini: Picture (gambar)** atau nama mode lain, memakai satu nama yang sama di Pengaturan, jendela perbaikan, dan ekspor diagnostik. Saat gambar sholat sedang aktif, pil itu memakai penanda **gambar sholat aktif**. Ringkasan mode tetap terbaca sebagai teks pendek di bawah pil. | Belum diuji |
| F17 | Setelah **Kembalikan gambar semula** gagal memverifikasi gambar semula, buka **Pengaturan** lalu **Perbaiki mode layar kunci…**. | Status Pengaturan berbunyi “Gambar semula belum bisa diverifikasi, jadi aplikasi tidak memasang gambar pengganti” dan catatan pemulihan masih ada. Jendela perbaikan memberi langkah Picture yang bisa dipakai: pilih foto asli untuk memasang gambar milik pengguna, lalu menutup catatan pemulihan yang terblokir. Status sumber gambar harus membedakan **milik aplikasi**, **milik pengguna**, dan **belum dapat dipastikan**; jangan menganggap satu label sebagai bukti jika sumber tidak terbaca. Jurnal diperiksa dan dihapus sebagai satu operasi terlindungi, sehingga jurnal transaksi yang lebih baru tidak ikut terhapus. Jurnal tidak pernah ditutup diam-diam tanpa pesan. | Belum diuji |

Uji F02–F03 memakai jaringan yang tersedia di PC uji; jangan mengirim kredensial atau data pribadi. F05–F06 memakai koordinat contoh di atas, bukan lokasi nyata bila tidak diperlukan. F08 menghapus/mengubah berkas cache secara sengaja; catat bahwa unduhan ulang diperlukan. F09 memakai profil uji bersih agar gambar Picture lama tidak menjadi variabel tambahan. F10 memerlukan unlock lalu lock lagi untuk melihat hasil mode Spotlight atau Slideshow; itu perilaku Windows, bukan kegagalan pemulihan. F11 memakai akun uji. Pembersihan manual menghapus slot yang Anda pilih, termasuk slot aktif atau Slot Z, jadi periksa karantina sebelum melanjutkan; menghapus Slot Z ikut menghapus salinan cache Windows dan bisa mengubah gambar di layar PIN. F12 tidak mengubah gambar lock screen; cukup buka Pengaturan dan ganti tema. F13 tidak membuktikan piksel LockApp berubah; ia memeriksa kemasan, kredit, jejak jurnal, dan rotasi foto masjid. F14 memakai profil uji bersih; jangan mencentang izin pada akun yang tidak boleh mengubah gambar layar kunci. F15 menghentikan satu LockApp milik sesi Anda dan memindahkan state lokal Spotlight; jalankan hanya saat tidak ada transaksi gambar sholat yang belum selesai, dan catat mode sebelum/sesudah karena hasil visualnya belum terbukti tanpa tangkapan layar. F16 hanya mengubah tata letak dan teks status; tidak mengubah gambar layar kunci. F17 memakai kasus gagal yang disengaja: jurnal pemulihan harus tetap ada, dan memilih foto asli Picture boleh menutup catatan itu.

**Probe 2.9.5:** ekstrak ZIP, buka folder `diagnostik`, lalu jalankan `Cek-GambarLockScreen.cmd` pada mode **Picture**, **Spotlight**, dan **Slideshow** (satu folder hasil per mode). Probe v3 mencoba beberapa jalur baca dan melaporkan objek stream terpisah dari byte yang benar-benar terbaca, ukuran/hash/dimensi, folder Slideshow, serta `stream_matches_original_image=ya/tidak/tidak diketahui`. Probe tidak menulis `SetImageStreamAsync`, tidak mengubah registry, dan tidak menghapus riwayat. Kirim folder `lockscreen-probe-*` beserta `hasil.txt`; gambar `gambar-lock-screen.*` hanya perlu dikirim bila Anda bersedia. Hasil ketiga mode menentukan apakah bridge memakai gambar stream, gambar bawaan, atau perlu ditinjau ulang.

## F. Jika hasil tidak sesuai

1. Catat ID checklist, versi/folder portable, mode awal, waktu event, tindakan, dan teks status.
2. Jangan mengaktifkan administrator, menghapus jurnal, atau menambahkan helper EXE sebagai workaround.
3. Jika gambar/mode tertinggal, pilih background melalui Settings Windows secara manual sesuai mode semula dan laporkan. Jangan mengedit Registry sendiri.
4. Jika meminta peninjauan log, gunakan `%LOCALAPPDATA%\PrayerAutomation\prayer_automation.log` dan redaksi data pribadi. Screenshot lock screen dapat memuat nama/notifikasi; potong/redaksi sebelum berbagi.
5. Tandai hasil **Lulus / Gagal / Belum diuji**. Persetujuan build installer hanya setelah acceptance Anda dan instruksi eksplisit.

**Batas klaim:** build, metadata, DLL load, dan harness WPF sudah diperiksa. Uji visual lock screen, recovery real Windows, PC bersih, dan kebijakan organisasi masih menunggu acceptance; tidak boleh dinyatakan lulus hanya dari compile.
