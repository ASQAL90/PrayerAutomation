# Batas pemulihan gambar lock screen

## Perubahan default pada 2.8.4

Fitur gambar lock screen kini selalu mencakup perbaikan turunan cache ketika pengguna memberi persetujuan;
checkbox terpisah dihapus. Aktivasi helper dilakukan pada startup bila fitur sudah aktif atau ketika Simpan,
bukan dari menu satu menit. Helper elevated per sesi dapat disetujui sekali, dipakai ulang melalui named pipe
ber-ACL untuk SID pengguna, dan berhenti ketika parent keluar. Tidak ada Scheduled Task atau service.

Jika persetujuan/setup gagal, `LockScreenEnabled` dinonaktifkan tanpa mematikan `LockScreenOptIn`, sehingga
pengguna dapat mencoba lagi. Pengingat dan fungsi lain tetap berjalan. Cache masih tidak menjamin repaint
pada sesi LockApp yang sama; hasil tersebut harus diuji terpisah dari keberhasilan ACL dan restore byte.

## Perbaikan lifecycle helper pada 2.9.0

Helper 2.8.4 memakai satu pipe instance yang dibuat ulang setiap selesai melayani koneksi. Pemeriksaan
kesehatan lama hanya membuka lalu menutup koneksi; helper membaca permintaan kosong, menganggapnya tidak
didukung, lalu berhenti. Akibatnya refresh berikutnya tidak menemukan helper dan dapat memunculkan prompt
UAC baru atau pesan `Izin cache belum diberikan`.

Build 2.9.0 mempertahankan satu instance named pipe selama helper hidup, menjawab permintaan `ping` sebagai
pemeriksaan kesehatan, dan tidak menghentikan server ketika klien terputus di tengah permintaan. Setelah
persetujuan berhasil, refresh atau pemulihan hanya melakukan `ping` tanpa elevasi; kegagalan `ping` dicatat
dan fitur tetap aktif sampai percobaan apply berikutnya. Prompt UAC tetap terjadi pada startup atau saat
persetujuan disimpan bila helper belum pernah disetujui. Perilaku ini masih harus diuji pada Windows nyata;
keberhasilan `ping` bukan bukti visual LockApp.

## Hasil uji PC 9 Desember 2026: pemulihan per mode

Uji pada PC dengan build 2.9.0 menunjukkan dua hasil yang berbeda.

- **Picture:** gambar lock screen sebelumnya kembali pada sesi terkunci yang sama. Pengguna tidak perlu unlock lalu lock ulang.
- **Spotlight dan Slideshow:** pengaturan mode sudah kembali dan jurnal ditutup, tetapi layar yang sedang terkunci masih menampilkan gambar sholat. Tampilan asal baru terlihat setelah pengguna unlock lalu lock lagi, atau memakai Switch user di layar masuk.

Penyebabnya: Picture diganti lewat pengatur gambar Windows, sehingga layar terkunci memuat gambar baru saat itu juga. Spotlight dan Slideshow hanya diatur lewat nilai mode di pengaturan Windows. Windows membaca nilai itu ketika layar kunci dibuka, bukan saat nilainya berubah. Tidak ada API resmi untuk memaksa layar terkunci yang sedang aktif memuat ulang mode Spotlight atau Slideshow.

Transaksi gambar sholat tidak akan restart LockApp, menghapus gambar aktif, atau mengunci layar ulang secara otomatis untuk memaksa tampilan berubah. Tindakan itu berisiko dan tidak didukung. Status aplikasi sekarang membedakan kedua hasil ini agar pengguna tahu kapan perlu mengunci layar sekali lagi. Sejak 2.9.8, restart satu `LockApp.exe` hanya tersedia sebagai langkah manual di jendela **Perbaiki mode layar kunci…** setelah pengguna mengonfirmasi dan identitas prosesnya diperiksa.

## Kandidat invalidasi dengan nama file baru pada 2.9.0

Dokumentasi `UserProfilePersonalizationSettings.TrySetLockScreenImageAsync` menyebut bahwa penggantian
gambar berulang membutuhkan nama file yang berbeda. Pemulihan sekarang membuat salinan managed dengan
nama baru, mencatatnya di jurnal, lalu memakai `TrySetLockScreenImageAsync`. Guard memakai identitas lama
sebelum setter dan identitas baru setelahnya, sehingga kegagalan tetap dapat dipulihkan. Ini adalah kandidat
untuk LockApp yang sudah aktif, bukan jaminan repaint. Pengujian harus tetap pada permukaan terkunci yang
sama sampai deadline; `Restored` dan hash yang cocok bukan bukti piksel.

**Hasil uji PC 2.9.0 (sebelum perbaikan prefiks):** setter dengan nama file baru selesai tanpa error dan
jurnal mencatat identitas baru, tetapi pengguna masih melihat gambar sholat pada sesi terkunci yang sama.
Setelah prefiks salinan diperbaiki, mode Picture kembali seperti dijelaskan pada bagian hasil uji
9 Desember 2026. Untuk Spotlight dan Slideshow, unlock lalu lock tetap diperlukan.

Pembuatan embedded projection CsWinRT untuk mengecilkan payload tidak dapat dilakukan di proot Linux karena
`cswinrt.exe` adalah executable Windows (`Exec format error`). Konfigurasi embedded harus dibangun dan diuji
di Windows/CI, bukan diklaim dari build lokal.

## Koreksi open-mode pipe pada 2.9.0

Uji PC menunjukkan helper mengulang `IOException: The parameter is incorrect` dari `CreateNamedPipe`.
Penyebabnya adalah `PipeAccessRights.ReadWrite` yang dioper sebagai `additionalAccessRights`; .NET meng-OR
nilai itu ke `dwOpenMode`, termasuk bit atribut/extended-attribute yang tidak valid untuk pembuatan pipe.
Helper akhirnya tidak pernah mendengarkan permintaan, klien menunggu sampai timeout, UAC dapat muncul lagi,
dan proses helper dapat menumpuk. Pembuatan pipe sekarang memakai `additionalAccessRights` default melalui
`CreateServerPipe`. Retry listen dibatasi tiga kali, klien memantau keluarnya proses helper, dan helper kedua
tidak dimulai selama proses sebelumnya masih hidup. `grant` setelah persetujuan tidak membuka elevasi baru.
Perbaikan cache juga dipindahkan dari thread UI ke `Task.Run` agar tombol uji, pemulihan, dan Keluar tetap
responsif. `LockScreenPermissionPipeSmoke` membuat pipe produksi dan menghubungkan klien nyata di Windows;
hasil eksekusinya tetap harus dicatat setelah dijalankan di PC.

## Koreksi permission pada 2.8.1

Uji 2.8.0 menunjukkan `SetSecurityInfo` gagal dengan Win32 error 5 pada root sebelum turunan cache
ditulis. Run as administrator tidak mengubah hasil karena elevasi tidak otomatis memberi `WRITE_DAC`.
Build 2.8.1 mengaktifkan `SeRestorePrivilege` **sebelum** `CreateFile`; privilege tersebut memberi
`WRITE_DAC` pada objek terlindungi. Handle tetap memakai `MAXIMUM_ALLOWED` + `OPEN_REPARSE_POINT` dan
status privilege sebelumnya dipulihkan dalam `finally`. Tidak ada pengambilan ownership sementara atau
permanen. Hasil ACL dan visualnya masih harus diuji pada Windows.

## Opsi perbaikan cache lanjutan pada 2.8.0 (lokal, belum acceptance Windows)

Bagian di bawah dokumen ini mempertahankan bukti dan keputusan historis. Build lokal 2.8.0 menambahkan
opsi **Perbaiki cache gambar Windows (lanjutan)**, nonaktif secara default. Mode standar tetap memakai
`SetImageFileAsync`, path GUID, jurnal sumber, dan tanpa elevasi.

Jika opsi dipilih, backend menjalankan WinRT setter terlebih dahulu, lalu mencadangkan dan mengganti
`LockScreen.jpg` serta setiap `*_notdimmed.jpg` yang sudah ada di subtree `SystemData` milik SID pengguna.
Setiap backup dan hash diteruskan ke jurnal **sebelum** replace. Restore hanya menimpa generasi yang masih
cocok dengan hash aplikasi; generasi eksternal yang lebih baru dipertahankan. Resume memicu rekonsiliasi
tanpa mengubah deadline. Ini verifikasi byte, bukan verifikasi piksel LockApp.

Akses ditolak memicu helper executable yang sama melalui UAC. Aplikasi utama tetap `asInvoker`. Helper
menambahkan Modify bagi SID pengguna pada subtree `ReadOnly` tersebut melalui `SetSecurityInfo`
pada handle yang dipin, tanpa `takeown`, tanpa `Everyone`, dan tanpa menulis akar `SystemData`/SID lain.
Setiap objek dibuka dengan `MAXIMUM_ALLOWED` untuk menekan propagasi DACL ke descendant, dengan
`OPEN_REPARSE_POINT`, tanpa share-delete, serta pemeriksaan tipe dan hardlink. ACE inheritance hanya
memberi hak pada staging file baru. Tidak ada recursive `icacls` yang dapat mengikuti pergantian junction.
ACL tambahan dapat bertahan dan tidak dihapus ketika opsi dimatikan.
Helper tidak dipasang sebagai service dan tidak berjalan terus-menerus.

**Belum dibuktikan pada Windows nyata:** keberhasilan ACL berbasis handle pada semua konfigurasi default, tampilan
yang benar setelah uptime panjang/sleep/hibernasi, restore visual semua mode, dan perilaku ketika LockApp
menyimpan gambar hanya di memori. Hash sumber/cache yang benar tetap tidak boleh diklaim sebagai bukti visual.

## Keputusan historis untuk kebutuhan yang dilaporkan: SKIP

Pemulihan **gambar Spotlight yang sedang terlihat ketika sesi tetap terkunci**, tanpa unlock→lock, di-skip untuk finalisasi ini. Belum ada rute lengkap yang dapat dibuktikan dalam batas tanpa admin, tanpa private API/manipulasi sesi, dan tanpa mengganti Spotlight menjadi Picture permanen. Ini keputusan kelayakan dalam batas tersebut, bukan klaim bahwa semua versi Windows mustahil melakukannya.

Build 2.9.5 menambahkan bridge best-effort: gambar yang dikembalikan `GetImageStream()` dipasang lagi sebelum mode asli dipulihkan. Sejak 2.9.6 bridge hanya dipakai bila stream terbukti berasal dari sumber yang sama dengan gambar yang tampil; bila tidak, transaksi dilewati. Bridge tidak mengubah keputusan historis di atas dan tidak membuktikan repaint pada sesi yang sama; hasilnya tetap `visual=unverified`.

## Bukti pengguna, bukan hasil simulasi

Pada uji R2: trigger 11:35:55.792, deadline 12:35:55.792, hasil restore 12:35:57.088. Pada 12.37 pengguna masih melihat gambar sholat hingga unlock→lock. **Penerimaan visual tetap GAGAL.** Durasi transaksi tersebut 60 menit; konfigurasi 10 menit dari transaksi selanjutnya tidak dipakai untuk menafsirkan kasus itu.

Source memulihkan mode/flags Spotlight dan mencatat `verification=config-only visual=unverified`. Matching flags, jurnal yang telah dibersihkan, `Restored`, dan technical GREEN tidak membuktikan bahwa pixels pada LockApp sudah berubah. Tidak ada eksperimen native baru yang dijalankan dalam riset finalisasi ini.

## Mengapa tidak menambah patch timer lagi

`GetImageStream()` didokumentasikan mengambil gambar lock screen saat ini sebagai stream, dengan pembatasan capability atau kepemilikan aplikasi yang memasang gambar.[12]

Itu tetap hipotesis akuisisi: belum dibuktikan bahwa akses aplikasi ini menghasilkan latar Spotlight yang sedang terlihat, atau bahwa bytes tersebut dapat dipulihkan pada permukaan locked yang sama sambil mempertahankan Spotlight.

`SetImageStreamAsync` mempunyai kontrak mengatur gambar dari stream.[13]

Kontrak tersebut belum membuktikan kebutuhan pemulihan pixels Spotlight pada lock screen yang sedang aktif. Capture yang berhasil sekalipun tidak otomatis menyelesaikan pemulihan mode/provider dan repaint.

`TrySetLockScreenImageAsync` mencoba memasang gambar dari file dan mengembalikan hasil operasi tersebut.[15]

`SetImageFileAsync` mengatur gambar lock screen dari file.[17]

Keberhasilan setter/configuration berbeda dari bukti visual pada sesi locked yang terus sama. Tidak ada dasar untuk menyebut kegagalan ini pasti cache, menambah durasi sebagai solusi, atau memaksa LockApp restart.

## Perilaku historis yang dipertahankan pada mode standar

- Opt-in penggantian gambar, auto-lock, konfigurasi, Startup, journal recovery, dan mitigasi deadline yang sudah ada tidak dihapus atau diaktifkan ulang oleh keputusan SKIP.
- Pengaturan mode asal tetap dicoba dipulihkan oleh alur yang ada; untuk Spotlight/Slideshow jangan menganggap status mode sebagai jaminan gambar aktif pulih tepat setelah durasi.
- Bila mode Picture menunjuk ke berkas yang sudah tidak dapat diakses (misalnya sisa gambar sementara dari sesi sebelumnya), transaksi 2.9.6 dilewati karena gambar sebelumnya tidak dapat diverifikasi. Versi 2.9.0 mencatat **Spotlight** sebagai mode pemulihan pengganti; fallback itu dihapus agar aplikasi tidak meninggalkan gambar sholat di layar tanpa bukti pemulihan.
- Mode standar tidak memakai desktop-wallpaper fallback, elevasi, unlock→lock otomatis, perubahan power plan global, atau force-kill LockApp. Opsi lanjutan 2.8.0 hanya menambahkan helper UAC dan replace cache terjurnal seperti dijelaskan di atas; force-kill dan unlock→lock otomatis tetap tidak dipakai.
- Fitur Taskbar Window native merupakan opsi terpisah; keberhasilannya tidak mengubah penerimaan lock screen ini.

## Riwayat gambar di Windows (Recent pictures)

Gambar sholat dan cadangan Picture asal memakai **nama GUID baru per transaksi** di `%LOCALAPPDATA%\PrayerAutomation\LockScreen`, dengan prefix terkelola yang sama seperti sebelumnya. Pemeriksaan kepemilikan, pembersihan orphan, dan perlindungan terhadap penimpaan berkas yang sedang ditampilkan Windows tetap berlaku.

Path + SHA256 tetap diverifikasi seperti sebelumnya. Berkas yang masih ditampilkan Windows dengan isi berbeda **tidak ditimpa**; transaksi gagal dengan aman daripada melemahkan restore. `SetImageFileAsync` dipertahankan karena `SetImageStreamAsync` dapat membuat `OriginalImageFile` tidak menyediakan path yang sama untuk verifikasi.

Windows mengikat turunan gambar lock screen ke **path sumber**, bukan ke isi berkas. Memakai ulang satu path membuat Windows membuka slot cache lama yang bisa berisi turunan gambar lama atau kosong. Bukti pengguna pada satu mesin yang sama: setelah isi `SystemData` dikosongkan, mode Picture/Spotlight/Slideshow normal, tetapi uji 2.4.0 dengan path stabil hanya menghasilkan hitam pekat; 2.3.1 dengan path GUID menghasilkan slot `LockScreen_D`/`LockScreen_E` dan gambar sholat yang benar. Path GUID memaksa Windows mengalokasikan slot baru tanpa UAC dan tanpa menyentuh cache sistem.

Perubahan 2.9.1: slot yang berisi gambar sholat tidak dicadangkan sebagai gambar asli, sehingga slot itu tidak dikembalikan ke gambar sholat pada setiap pemulihan. Pemulihan Spotlight/Slideshow tidak lagi memilih gambar sholat sebagai gambar Picture terakhir; mode asal ditulis tanpa memasang gambar baru. Setelah pemulihan Picture berhasil, slot gambar sholat milik aplikasi dihapus.

Perubahan 2.9.2: pemulihan memakai setter alternatif jika Windows menolak salinan restore, dan pembersihan dilakukan setelah semua jalur restore yang berhasil. Untuk Spotlight/Slideshow, hash gambar transaksi masuk antrean pembersihan yang diproses saat unlock/lock berikutnya. Dialog pembersihan menampilkan thumbnail sehingga pengguna memilih slot sendiri; tidak ada penghapusan seluruh riwayat secara default.

Perubahan 2.9.3: dialog pembersihan memakai grid 8 kolom (tujuh slot ditambah satu sel kosong, slot kedelapan mengisi baris, sisanya turun baris) tanpa scroll horizontal; thumbnail dan pilihan kartu diperbaiki. Paket uji menyertakan probe read-only `LockScreen.GetImageStream()` sebagai aplikasi unpackaged. Probe itu belum membuktikan bahwa gambar Spotlight/Slideshow yang sedang terlihat dapat diambil atau dipasang kembali; kode bridge belum dimasukkan. Hasil probe di PC menentukan langkah berikutnya.

Perubahan 2.9.4: indikator pilihan di dialog dipindah ke samping label Slot agar tidak menutupi thumbnail; klik di mana saja pada kartu tetap memilih. Panel riwayat gambar memakai latar turunan tema yang lebih tegas pada tema gelap, dan judul kartu Windows Classic memakai header bergaya shell. Probe v2 melaporkan objek stream terpisah dari byte yang benar-benar terbaca, mencoba cast `IRandomAccessStream`, `AsStreamForRead`, `IInputStream`, dan `DataReader`, serta membaca folder Slideshow dari registry. Probe tetap hanya membaca. Kode bridge, gambar bundle, dan transaksi backup/restore cache belum dimasukkan; semuanya disiapkan untuk 2.9.5 setelah hasil probe Picture, Spotlight, dan Slideshow dinilai.

Perubahan 2.9.5: mode Spotlight/Slideshow sekarang menyalin stream gambar yang sedang tampil ke berkas terkelola dan memakai salah satu dari delapan foto masjid bawaan sebagai cadangan bila stream tidak dapat dibaca, kosong, terlalu besar, sama dengan gambar sholat, atau menunjuk berkas milik aplikasi. Restore memilih salinan bridge baru sebelum menulis flag mode; jurnal v2 menyimpan path, hash, dan sumber bridge, sedangkan jurnal v1 tetap dipulihkan dengan mode saja. URI gambar dinamis yang tidak lagi diekspos Windows hanya diterima sebagai bukti pulih setelah restore diminta; sebelum itu jurnal dipertahankan. Pemulihan cache mengembalikan master tiap slot lebih dulu, lalu varian; varian hanya dihapus bila hash-nya terbukti milik transaksi, master sudah kembali ke versi asli, dan stempel waktu master lebih baru. Stempel waktu yang sama dianggap tidak pasti dan varian dipulihkan. Ini tetap bukan bukti piksel: stream dapat berisi gambar yang berbeda dari yang terlihat, dan LockApp dapat mempertahankan permukaan lama pada sesi terkunci.

Probe v3 menambahkan `stream_matches_original_image=ya/tidak/tidak diketahui`. Probe tetap hanya membaca. Hasil Picture, Spotlight, dan Slideshow di PC tetap menentukan apakah bridge memadai; jangan menyebut visual lulus sebelum ada bukti pada layar kunci nyata.

Slot lama dari versi sebelumnya bisa dibersihkan lewat **Pengaturan → Penyimpanan & diagnostik → Bersihkan riwayat gambar lock screen**. Pembersihan menyentuh data sistem Windows yang tidak didokumentasikan untuk diedit, jadi statusnya adalah tindakan lanjutan di luar dukungan resmi Microsoft. Slot dicadangkan sebelum dihapus, hanya SID pengguna saat ini yang disentuh, dan slot yang cocok dengan gambar aktif dipertahankan. Jika helper izin gagal, pembersihan dibatalkan dan riwayat dibiarkan.

Bagian ini tidak mengubah batas verifikasi: status tetap `verification=config-only visual=unverified` sampai penerimaan visual dilakukan pada Windows nyata.

## Perubahan perilaku pada 2.9.6

Apply hanya berjalan bila gambar sebelumnya bisa dibuktikan. Bila tidak, aplikasi tidak mengganti apa pun: tidak ada setter, tidak ada jurnal, dan mode lock screen dibiarkan apa adanya. Ini menggantikan pendekatan 2.9.5 yang memakai foto masjid bawaan sebagai bridge ketika stream tidak terbaca.

- **Spotlight** memerlukan SHA-256 stream `LockScreen.GetImageStream()` yang sama dengan berkas di folder `Assets` provider Spotlight yang dirujuk registry `...\CurrentVersion\LockScreen\Creative` (`LandscapeAssetPath` atau `PortraitAssetPath`). Path harus absolut, tepat di folder itu, bukan reparse point, dan hash harus cocok.
- **Slideshow dan Picture** memerlukan kecocokan dengan berkas lokal yang dilaporkan Windows dan berkas itu bukan berkas terkelola aplikasi.
- Bila verifikasi gagal, status menjelaskan bahwa gambar tidak diubah karena gambar sebelumnya belum dapat diverifikasi. Jadwal dan pengingat tetap berjalan.
- Fallback ke delapan foto masjid bawaan sudah tidak dipakai. `EmbeddedBundle` hanya dipertahankan untuk kompatibilitas jurnal lama. Foto masjid tetap tertanam dan kreditnya tetap ada.
- Antrean hash `history-cleanup-hashes.json` tidak lagi diproses. Slot cache tidak dihapus otomatis saat startup atau unlock; berkas antrean lama dibiarkan utuh.
- Penghapusan manual di dialog riwayat hanya berjalan untuk slot terpilih yang tidak aktif, berada di mode Picture, dan identitas berkasnya tidak berubah antara inspeksi, karantina, dan hapus. Di Spotlight/Slideshow slot dilaporkan dilewati, bukan dihapus.
- `LockScreen_Z` tidak pernah dihapus oleh pembersihan otomatis. Dialog tetap menampilkannya dengan label “Layar PIN (Z)” dan keterangan bahwa Windows membuatnya ulang; pengguna masih bisa menghapusnya sendiri secara eksplisit setelah memilih kartu itu.
- Helper izin memberi akses ke semua berkas yang didukung di slot, termasuk varian bernomor. Ini memperbaiki regresi 2.9.6 ketika master sudah hilang tetapi varian bernomor gagal dihapus karena akses ditolak.
- Folder karantina dipangkas setelah 7 hari. Pemangkasan mendukung struktur datar dan satu tingkat `LockScreen_*`, memeriksa seluruh isi sebelum menghapus, memakai handle terpin, dan tidak rekursif. Junction dihapus sebagai link tanpa menyentuh target; root junction dan subfolder tak terduga dibiarkan.

## Perubahan perilaku pada 2.9.7

- Gambar sholat tetap dipasang bila mode asal diketahui tetapi gambarnya tidak dapat dicadangkan. Jurnal v3 menyimpan mode, bukti sumber yang tersedia, dan tahapan pemulihan. Jurnal v1/v2 tetap dibaca dengan aturan lama.
- Picture memulihkan gambar semula, lalu mencoba salinan `LockScreen_Z` atau entri riwayat Windows yang lolos verifikasi, lalu foto masjid bawaan. Pilihan foto masjid diacak per uji atau pemicu sholat, menghindari pengulangan langsung, dan disimpan di jurnal untuk pemulihan setelah restart.
- Bila masih terkunci saat durasi habis, aplikasi beralih ke foto masjid dan memeriksa sumber serta gambar yang dikirim Windows. Pemeriksaan menerima foto yang sama meski Windows menyimpan ulang JPEG-nya. Setelah itu, aplikasi membersihkan slot baru untuk gambar sholat; salinan lama yang asalnya belum diketahui tetap ada. Aplikasi mencoba mengganti foto setiap 30 detik dalam mode Picture. Jika pergantian berikutnya tidak dapat dikonfirmasi, rotasi berhenti sampai unlock.
- Setelah unlock, aplikasi memulihkan mode awal. Cache masjid baru dibersihkan setelah Windows mengirim gambar lain. Jika Windows belum berganti gambar, aplikasi mencoba lagi pada pemeriksaan berikutnya. Bila sesi sudah terbuka saat durasi habis, pemulihan berjalan langsung. Foto sumber dan folder Slideshow tetap utuh.
- Pembersihan manual menghapus cache slot yang dipilih pengguna di semua mode, termasuk slot aktif, slot terkait pemulihan, dan `LockScreen_Z`. Aturan 2.9.6 yang hanya mengizinkan slot tidak aktif di mode Picture tidak berlaku lagi untuk pembersihan manual. Jika Slot Z dipilih, dialog meminta konfirmasi dan menjelaskan bahwa gambar di layar masuk bisa berubah. Foto sumber, folder Slideshow, dan jurnal tetap utuh. Pembersihan otomatis tetap memakai bukti stream aktif dan generasi slot, serta melindungi `LockScreen_Z`. File `history-cleanup-hashes.json` lama tidak ditulis atau dipakai untuk menghapus.
- Verifikasi WinRT dan cache belum membuktikan gambar yang tampil pada layar jam atau layar PIN. Keduanya perlu diuji terpisah pada Windows 10/11.
- Menghapus berkas slot tidak membuat layar kunci kosong. Layar yang sedang terkunci mempertahankan frame terakhir; tampilan Spotlight/Slideshow muncul setelah unlock lalu lock lagi.

## Perubahan perilaku pada 2.9.8

- Karantina memakai satu folder tetap `HistoryQuarantine`, bukan folder baru `HistoryQuarantine-<GUID>` untuk setiap proses. Isinya dipangkas 48 jam setelah dipindahkan, dan totalnya dijaga di bawah 200 MB dengan berkas terlama dihapus lebih dulu. Folder lama berpola `HistoryQuarantine-*` tetap dipangkas dengan aturan lamanya supaya sisa versi sebelumnya ikut hilang.
- Berkas yang dihapus dari slot dipindahkan ke karantina, bukan disalin. Pemindahan dilakukan per berkas setelah generasi slot dan gambar aktif diperiksa ulang; bila salah satu berkas berubah di tengah jalan, berkas yang sudah dipindah dikembalikan. Master dipindah paling akhir agar percobaan ulang masih mengenali generasinya.
- Dialog riwayat memakai sepuluh sel tetap: A sampai G pada satu baris, lalu O, P, dan Z pada satu baris kartu tersendiri. Sel yang belum berisi gambar tetap tampil sebagai kosong. Jendela tidak bisa diubah ukurannya dan tidak memakai scrollbar; bila layar lebih kecil, seluruh isi jendela diperkecil agar tetap terlihat.
- Slot P dibaca dari pohon cache Local System dan hanya ditampilkan. Slot itu berisi gambar kebijakan organisasi (Group Policy "Force a specific default lock screen and logon image" atau MDM DeviceLock), jadi aplikasi tidak membuat, membersihkan, atau menghapusnya. Bila pohon itu tidak terbaca, sel P menuliskan alasannya.
- Bila kebijakan organisasi terdeteksi, dialog menampilkan keterangan bahwa pembersihan tidak mengubah kebijakan. Slot lain yang terdeteksi tetapi belum dikenal (`LockScreen_Q` dan seterusnya) hanya disebut namanya, tanpa tombol hapus.
- Keterangan di dialog menyebut bahwa susunan slot tidak dijelaskan di dokumentasi Microsoft dan disusun dari pengujian langsung serta pemeriksaan berkas Windows.
- Slot A–G yang gambarnya sedang dipakai Windows diberi penanda **Aktif**. Bila Windows tidak memberi gambar itu, dialog menuliskan bahwa gambar yang tampil belum bisa dipastikan. Dua slot dengan berkas identik diselesaikan dengan waktu tulis terbaru.
- Tombol **Muat ulang** membaca ulang isi slot tanpa menutup dialog dan mempertahankan pilihan yang masih ada. Tombol **Batal**, Esc, dan Alt+F4 menutup dialog. Selama dialog terbuka, daftar slot juga membaca ulang sendiri tiap tiga detik; tanda **Aktif** dan pratinjau ikut berpindah saat Windows mengganti gambar. Kartu yang isinya tidak berubah dipakai ulang supaya pratinjau tidak berkedip.
- Folder induk karantina tetap satu, `HistoryQuarantine`. Bila entri dengan nama slot yang sama sudah ada, akhiran memakai jam komputer (waktu lokal), bukan UTC.
- Rotasi foto masjid mencatat slot cache yang repaint untuk foto yang baru dipilih, lalu menulis ulang varian ukuran layar di slot itu dari foto masjid sebelum foto berikutnya. Bila tidak ada slot yang bisa dibuktikan, rotasi berhenti dan foto masjid terakhir dipertahankan. Cache yang sama sekali tidak terbaca tidak dianggap bukti negatif.
- Setelah pemulihan gambar asli terkonfirmasi, varian ukuran layar yang lebih tua di slot yang master-nya sama dengan gambar yang dipulihkan di-encode ulang dari master slot itu. Slot tanpa master tersebut tidak disentuh dan tidak ada berkas dihapus.
- Pohon cache mesin `%ProgramData%\Microsoft\Windows\LockScreen_*` dibaca bila sudah ada, termasuk untuk hitungan diagnostik. Aplikasi tidak membuat atau menulis pohon itu dan tidak meminta izin tambahan untuk mengubahnya.
- Tombol **Perbaiki mode layar kunci…** menjalankan langkah manual yang memakai jalur aplikasi yang sama: memasang ulang foto Picture lewat penyetel gambar Windows dengan salinan ber-hash, menghentikan satu `LockApp.exe` di sesi konsol setelah identitas proses diperiksa, dan memindahkan state lokal Content Delivery Manager ke cadangan ber-hash untuk reset Spotlight bertahap. Perpindahan mode selalu meminta konfirmasi, membaca ulang flag Windows, dan memakai Pengaturan Windows sebagai cadangan bila Windows menolaknya. Tidak ada penghapusan seluruh cache. Transaksi pemulihan yang masih aktif memblokir semua tindakan. Jurnal `no-verified-source` pada mode Picture hanya dapat diselesaikan melalui Picture dengan memasang foto milik pengguna yang hash dan asalnya sudah terverifikasi. Jurnal `no-verified-source` pada Spotlight atau Slideshow tidak lagi diselesaikan lewat Picture: aplikasi mengembalikan flag mode ke keadaan semula, sehingga Windows memakai gambar bawaannya lagi, tanpa memasang gambar milik aplikasi.
- Pemulihan hanya boleh memasang gambar asli Picture yang hash-nya cocok atau bridge dari stream native Windows yang sumbernya terbukti. Sumber tersebut dipasang **sebelum** flag mode ditulis. Render sholat, foto masjid bawaan, salinan perbaikan, serta cache atau riwayat Windows tanpa asal yang terbukti tidak pernah menjadi sumber pemulihan. Aturan ini ditegakkan di satu tempat (`LockScreenRestoreSourcePolicy`) dan diuji smoke otomatis.
- Bila tidak ada gambar milik pengguna yang bisa dibuktikan, pemulihan berhenti fail-closed: jurnal tetap ada dengan alasan `no-verified-source`, percobaan otomatis berhenti mengulang, dan status mengarahkan pengguna ke jendela Perbaiki mode. Jurnal itu bertahan setelah update, restart, dan pemicu sholat berikutnya. Galat I/O sementara tetap berstatus `PendingVerification` dan dapat diulang; `no-verified-source` hanya dipakai bila tidak ada sumber yang bisa dibuktikan.
- Pemindahan mode dari dalam jendela Perbaiki mode memakai dua flag mode Windows yang sama dengan transaksi gambar, dengan dialog konfirmasi dan pemeriksaan ulang flag. Bila Windows tidak menerima perubahan itu, aplikasi melaporkannya lewat status dan tautan ke Pengaturan Windows; tidak ada perpindahan diam-diam. Mode yang dikelola organisasi tidak disentuh. Saat jurnal masih terblokir, perpindahan mode dan cadangan state Spotlight tahap 1 tetap bisa dijalankan karena keduanya tidak menutup atau menghapus jurnal; panel selesai tetap menunggu jurnal selesai. Transaksi yang masih aktif memblokir semuanya.
- Status kebijakan dibedakan menjadi tiga: tidak ada kebijakan, kebijakan aktif, dan status tidak terbaca. Status tidak terbaca tidak disebut “dikelola organisasi” dan tetap diblokir; aplikasi berhenti sebelum mengubah gambar atau mode. Pemicu sholat terjadwal tidak membuat snapshot, tidak apply, dan tidak menulis jurnal baru; catatan lama yang sudah tidak cocok dibersihkan lebih dulu, lalu hasilnya `PendingVerification` dan dicoba lagi pada pemicu berikutnya.
- Pemeriksaan dan penghapusan jurnal terblokir dilakukan sebagai satu operasi terlindungi, sehingga jurnal transaksi yang lebih baru tidak ikut terhapus.
- Panel selesai memakai bukti per kategori. Picture memerlukan foto pengguna dari luar folder aplikasi; path, hash, dan asal gambarnya harus tersimpan dan cocok. Slideshow memerlukan gambar aktif yang cocok dengan salah satu slot A–G; tombol Muat ulang LockApp hanya dorongan, dan proses LockApp tidak perlu berjalan saat jendela diperiksa. Spotlight memerlukan mode Spotlight serta gambar aktif yang cocok dengan berkas sah di slot O, creative yang terdaftar di Windows, atau gambar yang dirender Windows. Komputer yang dikelola organisasi tidak dimutasi dan tidak mendapat panel selesai.
- Panel selesai hanya bertahan selama bukti kategori terakhir masih terbaca. Pemeriksaan status yang gagal mencabut panel dan semua tanda selesai sampai pemeriksaan berikutnya lolos lagi.
- Jendela Perbaiki mode menampilkan pratinjau gambar aktif yang dibaca dari sumber gambar yang sama dengan pemeriksaan status. Penanda kepemilikan membedakan *Gambar aplikasi*, *Gambar pengguna*, *Gambar kebijakan*, dan *belum dapat dipastikan*. Penanda itu berasal dari lokasi berkas, jurnal, dan bukti asal yang tersimpan. Pada Windows yang tidak memberi path gambar aktif, pratinjau tetap kosong dan tidak dikarang.
- Penulisan cache masjid memerlukan bukti isi master yang positif, baik saat slot dicatat maupun tepat sebelum varian diganti. Jurnal dan timestamp hanya mempersempit kandidat. Folder karantina, target pemindahan, dan seluruh folder yang ada pada rantai target diperiksa; reparse point atau junction ditolak.
- Apply, pemulihan, perawatan cache, tindakan perbaikan terpandu, pembatalan eksplisit, dan pemulihan paksa saat update berbagi satu kunci eksekusi di dalam proses. Aksi baru menunggu transaksi sebelumnya selesai. Pembatalan eksplisit dan pemulihan paksa saat update masuk ke mode pemulihan saja, menghentikan timer, lalu menunggu tick atau apply uji satu menit yang sedang berjalan. Jurnal baru diselesaikan atau dipindahkan ke karantina update setelah operasi yang sedang berjalan selesai; tick yang baru datang setelah mode pemulihan saja aktif diabaikan.
- Ukuran penyimpanan dan ringkasan diagnostik diukur ulang saat jendela dibuka dari systray. Selama tab **Pengaturan** terbuka, angka itu ikut diperbarui bersama teks mode layar kunci, paling sering tiap lima detik.

## Perbaikan 2.9.8 setelah uji 14 Desember 2026

Uji pada PC menemukan tiga penyebab gambar sholat tertinggal dan jendela Perbaiki mode tidak bisa dipakai. Perubahannya:

- Apply sekarang benar-benar fail-closed. Bila Windows tidak memberi gambar sebelumnya yang bisa dibuktikan, aplikasi berhenti sebelum memasang apa pun: tidak ada setter, tidak ada jurnal, dan mode tidak disentuh. Sebelumnya aplikasi tetap memasang gambar sholat walau bukti gambar sebelumnya tidak ada, dan pemulihan sesudahnya tidak punya sumber untuk dipasang kembali.
- Pada Windows 11 23H2, `LandscapeAssetPath` dan `PortraitAssetPath` di registry Creative kosong. Aplikasi sekarang mencocokkan stream dengan berkas di folder `Assets` Content Delivery Manager. Bila tidak ada berkas yang cocok, stream tetap dipakai sebagai bridge selama isinya bukan gambar milik aplikasi (render sholat, foto masjid bawaan, atau salinan perbaikan). Batasnya: byte stream bisa berbeda dari yang tampil di layar, jadi statusnya tetap `visual=unverified`.
- Jurnal `no-verified-source` yang sudah ada pada mode Spotlight atau Slideshow diselesaikan dengan mengembalikan dua flag mode Windows ke nilai semula. Aplikasi tidak memasang gambar apa pun; Windows memakai gambar bawaannya lagi. Kejadian ini dicatat di log sebagai `restore-mode-only`. Jurnal Picture tetap terblokir dan hanya bisa diselesaikan lewat Picture.
- Mode "pemulihan saja" (setelah pembatalan eksplisit atau update yang dibatalkan) tidak lagi mematikan tombol **Coba gambar sholat**. Menekan tombol itu mengaktifkan penjadwalan kembali selama fitur masih diizinkan.
- Tombol di jendela Perbaiki mode tidak lagi lahir nonaktif. Jendela merender ulang setelah status selesai diperiksa, bukan saat pemeriksaan masih berjalan.
- Jendela Perbaiki mode memakai gaya tombol, kotak centang, dan latar jendela yang sama dengan form utama, jadi warnanya ikut tema terang dan gelap.
- Form jendela Perbaiki mode tidak lagi berkedip: daftar langkah hanya digambar ulang bila isi atau status tombolnya berubah, sedangkan baris status dan catatan langkah diperbarui di tempat.
- Saat jurnal terblokir, tombol perpindahan mode dan **Cadangkan & reset** tetap hidup supaya panduan Spotlight dua tahap tidak macet. Panel selesai tetap menunggu jurnal selesai, dan transaksi aktif tetap memblokir semua tindakan.
- Setelah **Cadangkan & reset** berhasil, panduan langsung pindah ke tahap 2 tanpa menunggu status berubah.
- Kotak **Layar kunci tidak sesuai mode?** memuat penjelasan singkat untuk Picture, Slideshow, dan Spotlight yang tidak berjalan normal. Tombol **Perbaiki mode layar kunci…** ada di dalam kotak itu. Di kolom kiri, **Coba gambar sholat (1 menit)** dan **Kembalikan gambar semula** tersusun atas-bawah, dan tepi bawah tombol kedua sejajar dengan tepi bawah kotak itu. Tombol **Hentikan pemulihan otomatis** dan **Matikan fitur ini di PC ini** sudah dihapus; untuk mematikan fitur, kosongkan centang izin lalu simpan pengaturan.
- Label **gambar sholat aktif** hanya muncul bila catatan pemulihan yang masih aktif menunjuk berkas yang sama. Sisa path Picture dari mode Spotlight atau Slideshow tidak lagi memunculkan label itu.
- Uji **Coba gambar sholat (1 menit)** menerima salinan perbaikan sebagai gambar sebelumnya hanya bila catatan asalnya menyebut sumber pengguna, path yang sama, dan hash yang sama. Tanpa catatan itu, uji tetap berhenti dengan pesan gambar sebelumnya tidak terbukti.
- **Muat ulang LockApp** pada jendela perbaikan menjawab dengan panduan Win+L bila LockApp belum berjalan. Itu hasil normal, bukan kegagalan, dan tidak ada proses yang dihentikan.
- **Cadangkan & reset** tidak berhenti bila folder pengaturan lokal Spotlight belum ada. Pesannya menyebut bahwa tidak ada state lokal yang perlu dicadangkan dan alur lanjut ke Tahap 2.
- Bukti Spotlight tidak lagi bergantung pada folder aset Content Delivery Manager. Pada PC uji, folder `Assets` dan nilai registry `LandscapeAssetPath`/`PortraitAssetPath` kosong padahal Spotlight berjalan; Windows menyimpan gambar yang tampil di slot `LockScreen_O`. Verifikasi penyelesaian kini memakai gambar aktif: hash-nya harus sama dengan berkas sah di slot O atau dengan creative yang terdaftar. Slot O yang terisi tanpa gambar aktif yang cocok tidak dihitung, karena slot itu tetap terisi setelah Windows beralih dari Spotlight. Bila belum ada bukti, catatan langkah berbunyi **Menunggu**, bukan **Belum berhasil**, dengan panduan koneksi internet dan kunci layar sekali; panel selesai tidak muncul dan aplikasi tidak menulis mode atau gambar.
- Blok **Mode Windows saat ini** di jendela perbaikan memakai nama pendek di kotak berukuran tetap, sehingga lebarnya tidak berubah mengikuti teks. Label pemandu di panel kiri rata dengan daftar kategori.
- Kategori panduan tidak lagi berpindah sendiri. Sebelumnya, menekan **Jadikan Picture sekarang** di alur Spotlight membuat penyegaran tiga detik berikutnya memindahkan seluruh panduan ke kategori Picture. Sekarang kategori diambil sekali dari mode Windows yang pertama terbaca, dan pilihan di panel kiri mengunci kategori itu sampai jendela ditutup.
- Tombol **Periksa status sekarang** tidak lagi dinyalakan dan dimatikan oleh penyegaran tiga detik. Perubahan status tombol itulah yang membuat kursor berkedip di sekitar tombol selama jendela terbuka.
- Gambar yang dirender Windows ikut dipakai sebagai bukti Spotlight. Selain path gambar aktif, hash stream Windows dicocokkan dengan berkas sah di slot O dan dengan creative terdaftar. Pada PC uji yang melaporkan gambar bawaan Windows, catatan langkah tidak lagi menyebut tidak ada bukti bila slot O sebenarnya berisi gambar Spotlight.
- Layar biru sesaat setelah uji satu menit tidak lagi berasal dari gambar bawaan Windows. Saat gambar asli tidak terbaca, aplikasi dulu menangkap stream yang ternyata berisi `%WINDIR%\Web\Screen\img100.jpg` lalu memasangnya kembali sebagai gambar Picture sebelum menyalakan flag Spotlight. Stream berisi gambar bawaan Windows sekarang ditolak, lalu gambar diambil dari slot cache sesuai urutan Windows: Spotlight memakai slot O, Z, lalu A–G; Slideshow memakai Z lalu A–G. Salinan dibaca tanpa hak tulis dan tanpa UAC, disimpan sebagai berkas ber-hash, dan hanya dipakai bila bukan artwork aplikasi. Batasnya: byte stream dan isi slot tetap tidak membuktikan piksel LockApp, jadi status tetap `visual=unverified`.
- **Coba gambar sholat (1 menit)** hanya berjalan bila izin gambar sementara sudah tersimpan. Bila kotak izin baru dicentang dan belum disimpan, uji tidak dijalankan; dialog menjelaskan sebabnya dan menyediakan **Simpan pengaturan** atau **Batalkan perubahan**. Sebelumnya uji tampak berjalan padahal penjadwal menolak menulis gambar.
- Tombol **Bersihkan riwayat gambar layar kunci** selalu aktif dan hanya nonaktif selama pembersihan berjalan. Tombol ini tidak lagi ikut mati setelah **Reset pengaturan awal** atau karena izin gambar sementara belum disimpan.
- Ekspor diagnostik menambah path gambar aktif, hash berkas, hash stream, jumlah berkas di slot O, dan teks bukti Spotlight, sehingga laporan dari PC bisa membedakan “slot O berisi gambar tetapi gambar aktif bukan dari slot O” dari “tidak ada bukti sama sekali”.
- Path gambar aktif ada di tooltip kotak pratinjau, bukan di bawahnya. Daftar kategori dan catatan langkah bisa digulir, jadi tombol **Periksa status sekarang** dan catatan tetap terlihat.
- Dialog riwayat memuat ulang sendiri tiap tiga detik dan memakai ulang kartu yang isinya tidak berubah.

## Updater menunggu pemulihan

Updater 2.4.0 memanggil pemulihan paksa sebelum memasang. Ia menahan hingga **60 detik**, mencoba ulang tiap **5 detik**, dan membatalkan pembaruan bila jurnal masih ada; jurnal tidak dihapus. Opsi **Nanti saja** menutup jendela, menghitung mundur di tray sampai pemulihan lock screen selesai (fallback 15 menit bila tidak ada pemulihan aktif), lalu popup aplikasi menanyakan lagi apakah pembaruan mau dipasang. Menutup jendela saat menunggu juga membatalkan pembaruan dan mengembalikan penjadwalan normal tanpa menghapus jurnal. Ini hanya gerbang keselamatan berbasis jurnal dan verifikasi konfigurasi, bukan bukti visual; status tetap `visual=unverified`.

## Korelasi dengan pemulihan cache manual (kasus pengguna)

Pengguna melaporkan: setelah gambar diganti ke Picture mana pun atau slideshow folder mana pun, layar yang dikunci tetap menampilkan gambar sholat. Pemulihan yang berhasil dijalankan bukan mengubah sumber, melainkan **merename cache turunan Windows** di `%ProgramData%\Microsoft\Windows\SystemData\<SID>\ReadOnly\LockScreen_A…G\LockScreen___<lebar>_<tinggi>_notdimmed.jpg` supaya Windows membuatnya ulang. Sumber `LockScreen.jpg` saat itu sudah benar. Ini bukti pengguna, bukan hasil uji aplikasi.

Kasus ini masuk batas `visual=unverified`: path + SHA256 dan mode flag yang benar tidak membuktikan pixels LockApp berubah. Gejala serupa juga bisa muncul bila mode Picture masih mengarah ke berkas aplikasi setelah restore visual gagal; pada kasus ini bukti yang ada menunjukkan jalur cache turunan yang lama.

Korelasinya dengan regresi awal 2.4.0: versi itu sempat mengganti path GUID dengan satu nama stabil per peran. Panduan paket pemulihan manual mencatat bahwa reset satu slot hanya sementara karena pemilihan gambar lain dapat memakai slot riwayat lain yang masih berisi cache lama. Uji A/B setelah cache dikosongkan mengonfirmasi bahwa path stabil menghasilkan hitam, sedangkan path GUID menghasilkan slot baru dan gambar yang benar. Kini perilaku GUID dikembalikan, dengan seluruh jaminan safety 2.4.0 dipertahankan.

Paket pemulihan manual itu tetap bukan bukti bahwa semua operasi cache aman untuk dijalankan otomatis. Aplikasi 2.9.1 memakai helper izin yang sudah ada untuk operasi terbatas: melewati slot gambar sholat saat cache repair, menghapus slot milik transaksi setelah pemulihan Picture, dan membersihkan riwayat lewat tombol diagnostik dengan cadangan. Transaksi gambar sholat tidak pernah me-restart LockApp dan tidak mengambil alih ownership folder sistem. Sejak 2.9.8, jendela **Perbaiki mode layar kunci** boleh menghentikan tepat satu `LockApp.exe` di sesi konsol setelah pengguna mengonfirmasi dan path, sesi, serta identitas prosesnya diperiksa; itu tindakan manual, bukan bagian transaksi otomatis. Jika ada slot yang tidak dapat diverifikasi, aplikasi membiarkannya dan mencatatnya di log.

Riset lengkap, 10 sumber primer/14 kutipan literal, dan bukti transaksi disimpan dalam arsip finalisasi di luar repo. Dokumen ini tidak menyatakan uji visible lock screen baru telah dilakukan.

## Sources

[12] https://learn.microsoft.com/en-us/uwp/api/windows.system.userprofile.lockscreen.getimagestream?view=winrt-26100 — LockScreen.GetImageStream Method
[13] https://learn.microsoft.com/en-us/uwp/api/windows.system.userprofile.lockscreen.setimagestreamasync?view=winrt-26100 — LockScreen.SetImageStreamAsync(IRandomAccessStream) Method
[15] https://learn.microsoft.com/en-us/uwp/api/windows.system.userprofile.userprofilepersonalizationsettings.trysetlockscreenimageasync?view=winrt-26100 — UserProfilePersonalizationSettings.TrySetLockScreenImageAsync Method (Windows.System.UserProfile) - Windows apps | Microsoft Learn
[17] https://learn.microsoft.com/en-us/uwp/api/windows.system.userprofile.lockscreen.setimagefileasync?view=winrt-26100 — LockScreen.SetImageFileAsync(IStorageFile) Method (Windows.System.UserProfile) - Windows apps | Microsoft Learn
