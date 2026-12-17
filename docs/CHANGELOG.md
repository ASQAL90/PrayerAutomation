# Riwayat perubahan

## v2.9.9

### Panel taskbar

- Panel jadwal kini dicoba sebagai jendela anak milik taskbar Explorer (`Shell_TrayWnd` dan `Shell_SecondaryTrayWnd`), lalu memakai hamparan sementara bila jendela anak tidak tersedia pada taskbar itu. Taskbar utama dan taskbar sekunder memutuskan sendiri, dan keputusannya direset saat Explorer mulai ulang atau handle taskbar berganti.
- Pengaturan **Mode panel taskbar** ditambahkan di **Opsi widget** dengan pilihan **Otomatis**, **Di dalam taskbar**, dan **Hamparan sementara**. **Di dalam taskbar** tidak berpindah diam-diam ke hamparan. **Hamparan sementara** menyembunyikan panel bila posisi taskbar tidak terverifikasi.
- Setting `taskbar_widget_mode` tidak lagi dipakai. Nilai lama seperti `popup` dan `native` dibaca sebagai `auto`, lalu kunci lama dibuang saat pengaturan disimpan tanpa merusak berkas pengaturan.
- Jendela anak diperiksa setelah dipasang: harus terlihat, memiliki parent dan style anak yang benar, berada di dalam taskbar, dan memakai region sesuai slot. Panel tidak disembunyikan hanya karena layout di sekeliling taskbar berubah selama geometri host tetap sama.
- Pembacaan taskbar dibatasi dengan jeda 250 ms dan batas tunggu 1 detik, sehingga event layout yang beruntun tidak menunda pembaruan tanpa batas. Bila pembacaan melewati batas waktu atau gagal, panel mencoba lagi pada pemeriksaan berikutnya.
- Mode **Di dalam taskbar** mencoba ulang kegagalan sementara sebelum menyatakan panel tidak tersedia untuk taskbar itu.
- Status menjelaskan panel embedded yang tidak tersedia, perpindahan ke hamparan sementara, dan hamparan yang tidak bisa diverifikasi. Log menambah `taskbar.host-attach` dan `taskbar.recovery` tanpa path, handle, atau nama pengguna.
- Status verifikasi: `visual=unverified`. Build x64 dan x86 baru diperiksa sampai kompilasi, dan aturan mode/fallback diuji otomatis. Matriks manual Windows 10/11 masih harus dijalankan; lihat [TASKBAR_COMPATIBILITY_ID.md](TASKBAR_COMPATIBILITY_ID.md) dan [UI_ACCEPTANCE_ID.md](UI_ACCEPTANCE_ID.md) bagian F.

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
