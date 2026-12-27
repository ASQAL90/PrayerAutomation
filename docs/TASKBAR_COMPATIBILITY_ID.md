# Kompatibilitas panel taskbar

Berlaku untuk Ayo Jama'ah 2.9.9.

Status verifikasi: **`visual=unverified`**. Pemeriksaan otomatis menjalankan aturan pemilihan mode, fallback per taskbar, dan penempatan berbasis geometri semantik. Build WPF x64 dan x86 diperiksa sampai kompilasi. Pengujian panel di Windows nyata belum dijalankan, jadi hasil visual di Windows 11 maupun Windows 10 belum bisa dinyatakan lulus. Langkah pengujian ada di [UI_ACCEPTANCE_ID.md](UI_ACCEPTANCE_ID.md) bagian F.

## Cara kerja

Panel jadwal di taskbar dibuat sebagai jendela anak (child window) milik taskbar Explorer, yaitu `Shell_TrayWnd` untuk layar utama dan `Shell_SecondaryTrayWnd` untuk layar lain. Posisi, ukuran, dan area yang terlihat mengikuti ruang kosong di taskbar. Explorer tidak diubah, tidak ada DLL yang disisipkan ke Explorer, dan mode normal tidak meminta hak administrator.

Tebal panel pada arah melintang taskbar mengikuti tebal area efektif taskbar dengan jarak `ceil(4 × skala)` di tiap sisi. Ukurannya dibatasi minimal 32 DIP untuk tampilan ringkas, minimal 40 DIP untuk tampilan normal, dan maksimal 80 DIP. Batas bawah menjaga tinggi isi panel saat taskbar tipis; batas atas mencegah panel membesar tanpa batas bila ukuran host tidak wajar. Panjang panel dan ukuran huruf tidak ikut berubah. Pada taskbar Explorer setinggi 48 px di skala 100%, panel normal tetap 40 px dengan jarak 4 px di tiap sisi.

Panel ringkas mendatar tetap menampilkan nama sholat dan jam sholat di samping ikon. Ukuran isinya sama dengan panel normal: ikon 24 DIP, nama sholat 11 DIP, dan hitungan 16 DIP. Padding horizontal dan vertikalnya dirapatkan menjadi 1,5 DIP dan 1 DIP, dengan margin ikon 3 DIP.

Pada taskbar vertikal, panel normal menaruh nama sholat dan jam sholat pada dua baris, lalu menampilkan hitungan mundur lengkap `HH:MM:SS` dalam satu baris. Panel ini memakai ikon 36 DIP, nama sholat 12 DIP, hitungan 10 DIP, padding horizontal 1 DIP, dan margin ikon 3 DIP. Panel ringkas vertikal menyembunyikan nama sholat karena lebar 32 DIP tidak cukup, dan memecah detik ke baris kedua; ukurannya tetap ikon 16 DIP, hitungan 8 DIP, dan padding 2 DIP. Bila tidak ada ruang kosong yang cukup, panel disembunyikan dengan status taskbar penuh.

Ukuran isi panel menyesuaikan slot. Bila ruang slot lebih kecil dari ukuran normal, ikon, huruf, padding, dan margin dikecilkan bertahap sampai paling kecil separuh ukuran normal (ikon minimal 8 DIP, huruf minimal 6 DIP, padding dan margin minimal 1 DIP) agar isi tidak menabrak border panel. Nama sholat yang terlalu panjang dipangkas dengan elipsis tanpa mengecilkan huruf hitungan mundur. Pengukuran diulang setiap ukuran slot atau isi panel berubah.

Pada taskbar vertikal, slot lama dipertahankan hanya bila perataan tidak berubah. Mengubah perataan ikon taskbar (kiri atau tengah) memindahkan panel vertikal ke celah yang sesuai perataan baru.

Di Windows 11, taskbar sekunder dapat memiliki jendela anak `WorkerW` yang menutupi hampir seluruh lebar taskbar. Pembungkus `MSTaskListWClass` di bawah `Shell_SecondaryTrayWnd`, baik anak langsung maupun lewat rantai `WorkerW`, diterima sebagai container hanya bila kelas, proses Explorer, dan geometrinya cocok. Geometri yang diterima bisa mendatar atau vertikal: pembungkus harus mencapai tepi ujung taskbar (kanan atau bawah), menutupi tebal pita dalam toleransi, dan panjangnya sedikitnya 65% panjang taskbar. Kotak kecil atau milik kelas/proses lain tetap dihitung area terpakai. Tombol di dalam container dibaca lewat UI Automation atau MSAA; container baru dilepas setelah tombolnya terbaca di dalam container. Bila taskbar sekunder tidak punya `TrayNotifyWnd`, batas tray diambil dari elemen tray UI Automation seperti `SystemTrayIcon`, `SystemTray.OmniButton`, `SystemTray.ShowDesktopButton`, `SystemTray.AccentButton`, `SystemTray.NormalButton`, `ClockButton`, `ShowDesktopButton`, `NotifyItemIcon`, `TrayClockWClass`, `TrayShowDesktopButtonWClass`, `TrayNotifyWnd`, dan `SIBTrayButton`. Urutan bukti tetap: `TrayNotifyWnd` segar, anak tray native, lalu elemen tray UI Automation, terakhir hint DPI yang sama.

Pada taskbar utama dengan tampilan klasik, termasuk StartAllBack di Windows 11, jendela `ReBarWindow32`, `MSTaskSwWClass`, dan `MSTaskListWClass` milik Explorer dapat membentang di ruang kosong antara tombol. UI Automation sering hanya menemukan tombol Start, Search, Task view, dan area tray, sedangkan tombol aplikasi berada di dalam `MSTaskListWClass` dan hanya terbaca lewat MSAA (Microsoft Active Accessibility). Ketiga jendela pembungkus diabaikan hanya setelah tombol di dalamnya terukur: UI Automation menemukan tombol tugas, atau pembacaan MSAA seluruh anak `MSTaskListWClass` selesai tanpa galat, termasuk bila hasilnya nol tombol. Bila pembacaan gagal atau melewati batas waktu, ketiga jendela itu tetap dihitung sebagai area terpakai. Bila jumlah anak melewati batas 64, pembacaan dianggap belum selesai dan jendela pembungkus juga tetap dihitung. Tombol tugas yang terbaca lewat MSAA ikut dihitung sebagai area terpakai bila berupa tombol tekan (role 43) yang terlihat, tidak offscreen, dan berukuran positif.

Sejak fix32, area kosong taskbar dihitung dari geometri semantik tanpa membaca piksel, warna, tekstur, atau wallpaper. Rintangan diambil dari jendela native Explorer, tombol toolbar (`TB_BUTTONCOUNT`/`TB_GETITEMRECT`), MSAA untuk tombol klasik, UI Automation, elemen Weather/Widgets, dan batas tray dari `TrayNotifyWnd`, anak tray native, atau elemen tray UI Automation. Latar transparan, akrilik, gradasi, dan celah wallpaper Segments tidak pernah menjadi rintangan. Modul pembaca piksel lama sudah dihapus dari produksi dan tidak ada fallback ke piksel.

Penempatan panel mengikuti dua anchor: bila rect tombol Start menunjukkan Start di tengah, panel dipasang di pojok leading (kiri pada taskbar bawah) atau di celah bebas sebelum Start bila pojok itu terisi cuaca. Bila Start di kiri, panel dipasang tepat di kiri tombol widget/cuaca bawaan Windows bila tombol itu terdeteksi; tanpa widget, panel dipasang sebelum tray. Tombol widget dipakai sebagai patokan tetap, jadi pil cuaca yang lebar dan tidak menyentuh tray tidak membuat panel bersembunyi atau bergeser ke tengah. Perataan Start diukur dari rect tombol Start, lalu nilai registry `TaskbarAl` sebagai cadangan bila rect tidak tersedia. Di anchor itu panel memakai ukuran normal bila muat, ringkas bila hanya ringkas yang muat, dan disembunyikan bila tidak ada celah yang muat tanpa menimpa konten.

Okupansi taskbar bisa berubah tanpa pemberitahuan dari sistem. StartAllBack dan beberapa taskbar klasik menggambar ulang tombol tanpa mengirim event layout, sehingga pembacaan pertama bisa basi. Aplikasi memindai daftar tombol semantik secara ringan tiap tick ketiga dan memaksa pembacaan ulang penuh bila posisi tombol atau batas tray berubah, ditambah pembacaan penuh berkala. Bila bukti semantik belum lengkap, posisi terverifikasi terakhir dipertahankan selama geometri host dan sidik jari okupansi tetap sama. Bila keduanya berubah, panel menunggu pembacaan ulang atau bersembunyi. Slot lama hanya dipertahankan bila sidik jari okupansi sama, sehingga perpindahan tombol akibat perataan atau perubahan isi taskbar selalu dihitung ulang.

Pada taskbar terpusat dan taskbar vertikal, posisi awal panel diperiksa terhadap jendela pembungkus taskbar utama itu. Pembungkus bisa saja masih menyimpan tombol tugas yang tidak terbaca. Bila posisi awal menimpa pembungkus dan celahnya didahului konten taskbar, panel dipindah ke ujung celah yang sama di sisi tray. Posisi di tepi layar yang tidak didahului konten, dan celah yang tidak bersinggungan dengan pembungkus, tetap memakai posisi awal.

Bila jendela anak tidak bisa dipasang, panel dapat memakai hamparan sementara (overlay) di atas taskbar. Hamparan hanya dipakai bila posisi taskbar masih bisa diverifikasi. Bila posisi tidak bisa dipastikan, panel disembunyikan dan widget desktop tetap tersedia. Pembacaan taskbar yang melewati batas waktu atau gagal diulang pada pemeriksaan berikutnya.

## Mode panel taskbar

Pengaturan **Mode panel taskbar** ada di bagian **Opsi widget**, di bawah **Tampilkan di**. Nilainya disimpan sebagai `taskbar_widget_host_mode`:

| Pilihan di layar | Nilai | Perilaku |
| --- | --- | --- |
| Otomatis | `auto` | Saat efek Acrylic aktif dan didukung Windows, memakai hamparan top-level agar blur dapat dirender; untuk `Transparan biasa` atau bila Acrylic tidak didukung, mencoba jendela anak untuk setiap taskbar yang lolos pemeriksaan dan memakai hamparan bila gagal. Bila hamparan tidak terverifikasi, panel disembunyikan dan status menjelaskan sebabnya. |
| Di dalam taskbar | `embedded` | Wajib memakai jendela anak. Bila gagal, panel tidak dipindah ke hamparan. Status memberi tahu bahwa panel di dalam taskbar tidak tersedia untuk taskbar itu. Efek Acrylic tidak dapat dirender Windows pada child window sehingga memakai fallback transparan biasa tanpa blur. |
| Hamparan sementara | `overlay` | Memakai hamparan di atas taskbar. Bila posisi tidak terverifikasi, panel tidak ditampilkan. |

Setting lama `taskbar_widget_mode` tidak lagi dipakai. Nilai lama atau tidak dikenal, termasuk `popup` dan `native`, dinormalisasi ke `auto`, lalu kunci lama itu dibuang saat pengaturan disimpan. Berkas pengaturan pengguna tetap terbaca.

## Cara alat taskbar bekerja

Windows 10 menggambar taskbar dengan jendela Win32 biasa. `Shell_TrayWnd` (dan `Shell_SecondaryTrayWnd` untuk monitor lain) membungkus `ReBarWindow32`, `MSTaskSwWClass`, dan `MSTaskListWClass`; tombol aplikasi punya jendela sendiri. Windows 11 tetap memakai `Shell_TrayWnd` milik `explorer.exe`, tetapi isinya digambar dengan XAML lewat `Taskbar.dll` dan jembatan konten. Tombol aplikasi tidak lagi berupa jendela terpisah, jadi posisinya dibaca lewat UI Automation dan `TrayNotifyWnd` tetap menjadi penanda area tray.

Alat pihak ketiga bekerja dengan cara berbeda:

| Alat | Cara kerja | Pengaruh ke panel |
| --- | --- | --- |
| TranslucentTB | Menempel pada taskbar Explorer. Di taskbar klasik ia memakai atribut komposisi dan hook Explorer; di Windows 11 22H2 ke atas ia menyuntikkan `ExplorerTAP.dll` lalu mengganti kuas latar XAML lewat XAML Diagnostics. Tombol dan tata letak tetap milik Windows. | Host tetap taskbar native. Latar tembus dan wallpaper tidak memengaruhi penempatan karena aplikasi tidak membaca piksel. |
| ExplorerPatcher | Menyuntikkan `dxgi.dll` ke Explorer dan proses shell lain, lalu mengaitkan fungsi memakai simbol dan PDB. Sampai 23H2 ia menghidupkan taskbar Windows 10 yang tersembunyi; di 24H2 ke atas ia memakai implementasi `ep_taskbar` sendiri di dalam Explorer. | Host tetap `Shell_TrayWnd` dengan susunan klasik seperti Windows 10. |
| Windhawk | Mesin suntik global dengan MinHook. Mod C++ berjalan di `explorer.exe` dan mengaitkan fungsi atau mengubah XAML taskbar. | Tergantung mod yang dipakai; host umumnya tetap taskbar Explorer. Mod yang sudah diuji pengguna masuk cakupan. |
| StartAllBack | DLL dimuat ke Explorer. Hierarki klasik di dalam `Shell_TrayWnd` tetap ada, tetapi StartAllBack menggambar tombol, label, dan gaya sendiri, termasuk Segments dan efek transparan. | Host valid, tetapi UI Automation sering tidak lengkap dan geometri ditentukan StartAllBack. Panel memakai rect semantik dari toolbar, MSAA, jendela native, dan UI Automation. Tombol yang digambar di luar rect itu bisa terlewat; panel menunggu atau bersembunyi bila bukti belum lengkap. |
| Start11 | `Start10_64.dll` dimuat ke Explorer. Opsi *Let Start11 enhance the taskbar* menggambar tombol di jendela sendiri di atas taskbar; pada laporan pengguna, `Shell_TrayWnd` tetap ada dengan `TrayNotifyWnd` yang bisa kosong. | Root host masih ada, tetapi lapisan Start11 bisa menutup panel atau mengosongkan jangkar tray. Statusnya best effort dan perlu uji visual per versi. |
| TaskbarX | Proses luar yang mencari `MSTaskListWClass` lalu menggeser dan menganimasikannya dengan `SetWindowPos`; transparansi memakai atribut komposisi. Di Windows 11 baru berjalan dengan taskbar klasik. | Host native klasik. Animasi bisa memicu pembacaan ulang berulang. |
| RoundedTB | Proses luar yang memotong bentuk atau region `Shell_TrayWnd` menjadi sudut membulat atau segmen. | Host tetap native, tetapi region yang terpotong bisa ikut memotong area panel. Status best effort. |
| RetroBar, Winzoo, GroDock | Aplikasi taskbar atau dock terpisah dengan jendela sendiri, bukan `Shell_TrayWnd`; taskbar Explorer biasanya disembunyikan. | Di luar cakupan. Panel hanya mencoba hamparan bila posisi taskbar masih bisa diverifikasi. |

## Cakupan dukungan

| Lingkungan | Status |
| --- | --- |
| Windows 11 dengan taskbar Explorer | Target utama. Perilaku visual masih `visual=unverified` sampai matriks manual lulus. |
| Windows 10 build 19041 atau lebih baru dengan taskbar Explorer | Target dukungan. Belum diuji visual; klaim dukungan penuh ditunda sampai matriks Windows 10 lulus. |
| Alat pihak ketiga yang mempertahankan taskbar Explorer | Diperlakukan seperti Explorer selama host tetap `Shell_TrayWnd` atau `Shell_SecondaryTrayWnd` milik `explorer.exe`. Bukan daftar merek. |
| Shell replacement penuh | Tidak diklaim didukung. Mode Otomatis mencoba hamparan bila posisi taskbar masih bisa diverifikasi; bila tidak, panel disembunyikan dengan status. |
| Windows sebelum build 19041 | Panel taskbar tidak diaktifkan. Widget desktop tetap dapat dipakai. |

Pemeriksaan host memeriksa kelas jendela, status top-level dan terlihat, pemilik proses Explorer, serta kecocokan bounds, monitor, dan DPI. Pemeriksaan yang sama dipakai untuk mode jendela anak dan hamparan.

## Keterbatasan

Panel berjalan sebagai jendela anak atau hamparan dari luar Explorer, tanpa menyuntikkan DLL atau mengubah biner Explorer. Karena itu letak tombol bergantung pada apa yang diekspos jendela native, toolbar, MSAA, dan UI Automation. Alat taskbar yang menggambar tombol sendiri di luar objek semantik tersebut bisa tidak terbaca seluruhnya. Taskbar auto-hide, DPI campuran, monitor dengan taskbar sekunder, dan perubahan Windows terbaru juga masih memerlukan uji visual. Panel sengaja menunggu atau bersembunyi saat bukti tidak lengkap, sehingga target cakupan mendekati semua kombinasi tidak berarti jaminan tanpa pengujian di Windows.

## Syarat jendela anak dianggap berhasil

Panel embedded hanya dianggap terpasang bila seluruh syarat ini terpenuhi:

- jendela anak dibuat dan terlihat;
- host dan jendela anak masih valid setelah dipasang;
- parent, style anak, proses, bounds, monitor, DPI, dan region panel valid;
- area panel berada di dalam host;
- klik panel membuka jendela Detail (diperiksa manual di Windows);
- tidak ada tanda Explorer mengabaikan jendela anak.

Bila salah satu syarat gagal, mode Otomatis mencatat kegagalan lalu mencoba hamparan untuk taskbar yang sama. Kegagalan sementara seperti host yang hilang sesaat dicoba ulang lebih dulu. Penolakan host atau kegagalan berulang membuat taskbar itu memakai hamparan selama host yang sama masih ada. Keputusan ini berlaku per taskbar, tidak disimpan ke disk, dan direset saat Explorer mulai ulang atau handle host berubah.

## Diagnostik

Log mencatat keputusan panel dengan nama peristiwa yang tetap dan tanpa path, nama pengguna, atau handle jendela:

- `taskbar.host-selection`: mode layar, jenis host, dan hasil pemilihan;
- `taskbar.host-attach`: jenis renderer, berhasil atau gagal, dan alasan singkat;
- `taskbar.capture`: durasi dan hasil pembacaan taskbar;
- `taskbar.layout`: keputusan posisi atau tampil;
- `taskbar.hide`: alasan panel disembunyikan;
- `taskbar.recovery`: host berganti setelah Explorer mulai ulang atau panel pindah ke hamparan.

Tulisan yang sama dibatasi agar tidak memenuhi log saat taskbar terus berubah.

## Alat uji

Harness uji visual tersedia sebagai proyek `tests/TaskbarVisualSmoke` dengan peluncur `tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd`. Artefak siap pakai `TaskbarVisualSmoke-win-x64.zip` dibuat oleh job CI `dotnet-build`.

Harness memasang panel produksi ke taskbar Explorer asli, memeriksa host, parent, style, region, bounds, monitor, DPI, pesan status, shortcut Win+D, Win+S, Win+Tab, tombol Start, flyout systray melalui tombol ikon tersembunyi, Peek, serta klik panel untuk membuka Detail. Setiap skenario menghasilkan `laporan.html`, `laporan.json`, dan screenshot. Harness tidak mengubah `config.json` pengguna dan tidak menulis pengaturan taskbar maupun registry; nilai `TaskbarAl` hanya dibaca untuk diagnostik. Bila panel tidak muncul, diringkas, atau status menyebut taskbar penuh, laporan menambahkan `Diagnostik occupancy` berisi area terpakai dari jendela anak native dan UI Automation, nilai `TaskbarAl`, serta hasil perhitungan penempatan.

Untuk menyelidiki widget yang tidak muncul saat sembunyi otomatis aktif, tersedia mode `--occupancy` (misalnya `TaskbarVisualSmoke.exe --occupancy --seconds 60`). Mode ini tidak mengirim input, termasuk saat keluar, tidak memasang panel, tidak mengambil screenshot, dan tidak membuka browser. Setiap 500 ms ia membaca keadaan `Shell_TrayWnd` dan `Shell_SecondaryTrayWnd` (posisi, DPI, irisan dengan monitor); saat taskbar tampil penuh, ia menjalankan diagnostik occupancy dan menulis laporan lokal. Tampilkan taskbar utama sekitar 3 detik, lalu jauhkan kursor dan ulangi untuk taskbar sekunder. Peluncur `tools/taskbar-smoke/Pantau-Occupancy.cmd` menjalankan mode ini. Buka `laporan.html` atau `laporan.json` secara manual setelah selesai. Sensor label UI Automation, misalnya judul jendela, sebelum membagikan laporan.

Untuk mengukur pengaruh StartAllBack pada taskbar atas, kiri, kanan, atau bawah, tersedia mode `--startallback` (misalnya `TaskbarVisualSmoke.exe --startallback --seconds 120`). Mode ini hanya membaca keadaan taskbar dan widget: tidak mengirim tombol, tidak memasang panel, tidak mengubah pengaturan, registry, atau `config.json`, tidak membuka browser, dan hanya menulis laporan serta crop panel baru ke folder hasil. Setiap 500 ms mode ini membaca rect jendela dan area klien host taskbar Explorer, asal area klien di layar, region dan band efektif, okupansi jendela native dan UI Automation, serta hasil perhitungan penempatan. Bila widget Ayo Jama'ah terlihat, laporan mencatat HWND, proses, pemilik, posisi di area klien host, containment region host untuk slot, ukuran jendela, dan ukuran piksel crop dalam entri terpisah. Host yang tidak tampil penuh atau UI Automation yang tidak lengkap ditandai `needs-review`; slot tidak dianggap aman. Peluncur `tools/taskbar-smoke/Pantau-StartAllBack.cmd` menjalankan mode ini selama 120 detik. Tampilkan taskbar pada posisi penuh, tahan sekitar 3 detik, klik Detail widget secara manual bila tampil, lalu ulangi untuk posisi atau mode taskbar lain. Bila memungkinkan, uji juga widget desktop sebagai pembanding di luar taskbar.

Regresi jalur masuk/keluar mode `--occupancy` dan `--startallback` dapat diperiksa dengan `dotnet run --project tests/TaskbarOccupancyModeSmoke/TaskbarOccupancyModeSmoke.csproj -c Release`. Fixture ini menjalankan entry point harness dengan pengganti WPF, Explorer, input, dan browser; hasilnya bukan pengganti uji visual di Explorer nyata.

Perhitungan tebal panel melintang dan penempatan pada tepi atas, bawah, kiri, dan kanan dapat diperiksa dengan `dotnet run --project tests/TaskbarPanelLayoutSmoke/TaskbarPanelLayoutSmoke.csproj -c Release`. Fixture memakai kode perhitungan penempatan yang sama tanpa membuat jendela.

Bila Peek tidak berakhir setelah Win+, dilepas, laporan mencatat keadaan sebelum Win+, dikirim, sifat jendela `LivePreview`, status tombol setelah dilepas, urutan input, langkah pemulihan, dan screenshot setelah Peek dilepas. Bila Peek hanya berakhir lewat pemulihan paksa, termasuk permintaan tutup ke jendela `LivePreview`, hasil Peek dicatat `needs-review` (bukan lulus) agar desktop pulih dan pemeriksaan berikutnya tetap berjalan. Status `visual=unverified` tetap berlaku sampai laporan dari PC Windows 10 dan Windows 11 diperiksa; pemeriksaan otomatis tidak menilai kerapian tampilan, kontras, atau animasi Peek.

## Geometri semantik fix32

Penempatan tidak lagi membaca piksel. Daftar rintangan dibangun dari rectangle UI Automation, MSAA, tombol toolbar, jendela anak native, elemen cuaca dan widgets, serta batas tray native. Wallpaper, akrilik, TranslucentTB Clear, dan celah Segments StartAllBack tidak bisa menjadi rintangan palsu.

Perataan Start diukur dari rect tombol Start. Registry `TaskbarAl` hanya dipakai bila rect tidak tersedia. Untuk Start di tengah, panel memakai pojok kiri bila bebas, atau celah bebas sebelum Start bila pojok kiri terisi widget lain. Untuk Start di kiri, panel memakai celah tepat di kiri tombol widget/cuaca bawaan Windows; bila tombol itu tidak terdeteksi, panel memakai celah sebelum tray. Panel mencoba ukuran normal, lalu ringkas, dan bersembunyi bila tidak ada celah yang muat. Histeresis tetap berlaku: panel yang sedang tampil memakai jarak lebih longgar daripada saat muncul kembali.

Saat panel tampil dan widget Windows aktif, tombol cuaca dipantau tiap sekitar 1,5 detik sehingga area yang ditinggalkan widget segera dipakai. Bila UI Automation melewati batas waktu tetapi jendela taskbar native tidak berubah, slot terpasang dipertahankan dan pembacaan diulang sekitar 1 detik kemudian.

StartAllBack menyediakan window property `TaskListRect` berisi pita tombol aplikasi dan `CenterShift`. Panel mencatat keduanya pada token `sab=` di log. Bila rect hasil decode berada di dalam pita taskbar, rect itu dipakai sebagai rintangan semantik, sehingga panel tidak duduk di atas tombol aplikasi pada taskbar penuh. Bila wrapper task list dilepas tetapi tombol aplikasi tidak terbaca, aturan konservatif tetap berlaku: panel bersembunyi bila tidak ada celah yang terbukti bebas.

Menu klik kanan taskbar Windows adalah jendela popup terpisah yang juga muncul sebagai turunan UI Automation dari taskbar. Panel mengabaikan kontrol yang berada di luar pita taskbar. Saat menu terbuka, pengait event menu Explorer dan pemeriksaan `GetGUIThreadInfo` atau popup `#32768` membuat panel dibekukan: pembacaan taskbar ditunda, panel tetap tampil bila geometri host dan sidik jari tata letak native tidak berubah, dan panel disembunyikan bila geometri host berubah. Setelah menu ditutup, pembacaan ulang dijalankan sekali. Bila event penutup menu tidak datang, batas waktu 15 detik mengakhiri keadaan beku.

Saat keluar, pembersihan sumber daya UI Automation dijalankan di thread latar dengan batas waktu 250 ms per operasi. Langkah pembersihan dicatat dengan awalan `app.shutdown-`, dan pengaman 4 detik memaksa proses berakhir bila thread UI tertahan oleh Explorer. `UnhookWinEvent` dan penghancuran jendela anak tetap berjalan di thread UI.

Bila bukti semantik belum lengkap, panel mempertahankan posisi terverifikasi terakhir hanya jika geometri host dan sidik jari okupansi tidak berubah. Bila salah satunya berubah, panel menunggu pembacaan ulang atau bersembunyi. Taskbar utama juga harus membuktikan tombol Start pada pembacaan yang sama; pembacaan singkat saat shell membangun ulang tidak dipakai. Fixture `TaskbarPanelLayoutSmoke` menguji aturan ini beserta matriks Start kiri/tengah, keempat sisi taskbar, cuaca native, StartAllBack Segments, dan TranslucentTB Clear. Hasil fix33: **212/212** pemeriksaan lulus tanpa membuat jendela; `TaskbarPolicySmoke` lulus. Hasil fix38: **271/271** pemeriksaan lulus, termasuk container sekunder mendatar/vertikal, rantai `WorkerW`, bukti tombol MSAA, identitas elemen tray UI Automation, dan batas tray `uia-tray`. Hasil fix39: **274/274** pemeriksaan lulus, termasuk celah leading StartAllBack mode ikon tengah terpisah dan celah kanan sebelum tray yang tetap dipakai lebih dulu. Hasil fix40: **276/276** pemeriksaan lulus, termasuk tombol Widgets StartAllBack yang berada di dalam kelompok aplikasi tidak dianggap widget cuaca, sedangkan widget cuaca di ujung tetap menjadi jangkar. Panel taskbar masih `verification=build-only visual=unverified` sampai diuji di PC Windows.

Untuk kepekatan widget, slider hanya memudarkan satu lapisan latar. Widget desktop dengan efek `plain`/tanpa Acrylic memakai permukaan layered WPF dan auto-hide melalui `Window.Opacity` 1 saat tampil dan 0 saat tersembunyi, tanpa menyembunyikan HWND native. Widget Acrylic Windows 11 memakai `Window.Opacity = 1` dan menyembunyikan/menampilkan jendela native saat auto-hide; efek Acrylic tidak dilepas agar tidak ada kedipan, dan setelah perubahan kuas/komposisi `DwmFlush` dipanggil agar hasilnya langsung tampil. Tidak ada lapisan latar kedua di belakang teks yang bisa tampak sebagai kotak atau duplikat. Panel taskbar juga memakai satu lapisan latar di atas latar transparan atau tint Acrylic, dan renderer embedded/overlay memanggil `DwmFlush` setelah perubahan efek atau kepekatan. Karena Windows menolak accent/backdrop pada child window taskbar, efek Acrylic pada mode **Otomatis** memakai hamparan top-level dengan sudut mengikuti radius tema; tema membulat memakai sudut membulat DWM dengan radius border WPF yang disamakan (`EffectiveCornerRadiusDip`) agar ketebalan border seragam di sudut, sedangkan tema Windows Classic memakai `DWMWCP_DONOTROUND` sehingga keempat sudut tetap siku, dan renderer embedded tetap dipakai untuk `Transparan biasa`. Saat efek berganti, snapshot posisi terakhir dipakai ulang setelah event pemilihan selesai. Pengamat pohon UI Automation taskbar dinonaktifkan karena thread klien UIA-nya dapat deadlock dengan event automation WPF saat panel baru di-layout; perubahan taskbar tetap dideteksi melalui WinEvent dan polling freshness. Latar overlay Acrylic memakai kuas transparan beralfa 1 agar klik pada area latar tetap mengenai panel layered dan membuka Dashboard.

Pada StartAllBack mode `TaskbarCenterIcons=1` (ikon tengah terpisah dari Start kiri), pita aplikasi yang memenuhi ruang sebelum tray tidak membuat panel hilang. Panel memakai celah bebas antara Start dan pita aplikasi. Bila celah dekat tray masih muat, celah itu tetap dipakai lebih dulu, dan celah internal di dalam pita tetap ditolak.

Saat `TaskbarCenterIcons=0` (ikon tidak dipusatkan), tombol Widgets StartAllBack di dalam deretan ikon aplikasi tidak dianggap widget cuaca karena masih ada tombol aplikasi sesudahnya; panel memakai celah bebas sebelum tray. Tombol Widgets atau cuaca di ujung deretan tetap menjadi jangkar sebelum tray.

Sejak fix41, nama window property StartAllBack dibaca dengan marshaling Unicode. Sebelumnya `GetPropW` memakai charset bawaan ANSI sehingga `TaskListRect`, `CenterShift`, dan `TaskbandHWND` selalu terbaca nol dan mode legacy StartAllBack tidak pernah aktif. Pita legacy hanya ditambahkan sebagai rintangan bila tombol aplikasi belum lengkap; bila tombol sudah terpetakan dan konsisten, awalan atau celah pita yang belum terpetakan tetap dihitung sebagai rintangan, sedangkan ruang bebas setelah tombol terakhir tetap dipakai. Pembacaan MSAA yang lengkap juga melewati hit-test pembungkus task-list yang tidak mengimplementasikan `accHitTest`. Container taskbar sekunder yang berakhir di batas `TrayNotifyWnd` dikenali sebagai container task-list, sehingga panel primer dan sekunder dievaluasi serta tampil independen. Fixture `TaskbarPanelLayoutSmoke` fix41 lulus **283/283**; uji visual Windows 11 dengan dua monitor (fisik 1920×1200 @125% dan monitor virtual 1920×1080 @100%) memastikan panel tampil pada `TaskbarCenterIcons` 0, 1, dan 2, pada `TaskbarAl` 0 dan 1, panel sekunder tetap tampil saat taskbar primer penuh, dan panel tidak muncul kembali saat taskbar overloaded (42 jendela uji, panah overflow StartAllBack terlihat).

## Sejak fix42, taskbar native Windows 11 dengan `TaskbarSize=Small` (32 px @100%, 40 px @125%) memakai mode mini responsif bila tebal taskbar lebih kecil daripada syarat panel ringkas. Mode ini tidak mengubah aturan celah sempit pada taskbar normal. Widget mini horizontal satu baris menampilkan ikon waktu sholat dan teks yang bergantian tiap 5 detik antara jam sholat berikutnya (`HH:mm`) dan hitung mundur (`HH:MM:SS`); versi vertikal menampilkan ikon di atas `HH`/`··`/`MM`/`··`/`SS` atau `HH:`/`MM`. Fase dan format dihitung oleh `TaskbarSmallWidgetLogic`; nama aksesibilitas tetap memuat label sholat, jam, dan hitung mundur. Taskbar native juga tidak lagi dianggap StartAllBack legacy hanya karena memiliki `TaskbandHWND`. Sejak fix43, pita legacy StartAllBack vertikal memakai `MSTaskListWClass.Top` sampai `MSTaskSwWClass.Bottom`, sehingga panel tetap muncul pada `TaskbarCenterIcons=1` vertikal. Fixture `TaskbarPanelLayoutSmoke` fix42–fix43 lulus **288/288**. Uji Windows 11 build 26200.10253: 16 kombinasi taskbar native (4 posisi × Default/Small × alignment kiri/tengah) ditempatkan, minim vertikal diuji lewat harness visual karena OS ini tidak mendukung Small untuk posisi vertikal; StartAllBack diuji pada empat posisi, plumpness, ikon besar/kecil, Segments+transparansi dinamis, mode ikon tengah 0/1/2, auto-hide, restart Explorer, menu taskbar, klik Detail, Start/Search/Task View, dan 42 jendela overloaded tanpa panel muncul kembali.

Batas klaim

Build 2.9.9 belum diuji di PC Windows. Perilaku Show Desktop, Search, Task View, Start, Peek, DPI campuran, posisi taskbar kiri/kanan/atas/bawah, monitor sekunder, restart Explorer, alat pihak ketiga, shell replacement, dan klik ke Detail tetap menunggu hasil harness pada PC Windows. Jangan menganggap dukungan Windows 10 atau Windows 11 sudah terbukti dari hasil kompilasi.
