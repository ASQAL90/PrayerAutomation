# Embedded taskbar panel dan fallback overlay

## Tujuan

Widget jadwal Ayo Jama'ah harus terasa seperti bagian dari taskbar, bukan jendela yang sekadar ditempel di atasnya. Widget harus tetap stabil saat pengguna membuka Show Desktop, Search, Task View, Start menu, dan saat sistem sedang sibuk.

Target utama ialah taskbar Windows Explorer asli pada Windows 10 dan Windows 11, termasuk alat pihak ketiga populer yang **mempertahankan taskbar Explorer** dengan `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`. Shell replacement penuh tidak dipaksakan tampil; aplikasi harus turun ke mode yang aman atau tidak menampilkan panel taskbar.

## Masalah yang diselesaikan

Implementasi saat ini memakai jendela WPF top-level yang diposisikan di atas taskbar. Pada beberapa kondisi Windows, ia dapat disembunyikan atau ditahan terlalu lama oleh transisi taskbar, input/UI Automation yang lambat, atau beban sistem. Pengguna melihat panel hilang hampir satu menit. Menambah retry saja tidak mengubah sifat dasarnya: jendela overlay tetap bukan bagian dari taskbar.

## Keputusan produk

### Pengaturan lama

`taskbar_widget_mode` lama tidak lagi menjadi jalur konfigurasi publik. Setting baru `taskbar_widget_host_mode` menjadi satu-satunya sumber kebenaran:

- nilai lama/tidak dikenal dinormalisasi ke `auto`;
- `popup` lama dipetakan ke perilaku `auto` yang aman, bukan dipertahankan sebagai mode terpisah;
- nilai `native` yang sudah tidak dipakai dihapus dari alur efektif dan UI;
- file settings pengguna tidak rusak ketika setting lama ditemui.

### Pengaturan baru

Tambahkan **Mode panel taskbar** di bagian **Opsi widget**, di bawah **Tampilkan di**:

- **Otomatis** *(default)* — coba mode embedded untuk taskbar yang lolos pemeriksaan. Jika embedded tidak didukung atau gagal dipasang, gunakan overlay sementara. Jika overlay juga tidak dapat diverifikasi aman, panel tidak ditampilkan dan status menjelaskan alasannya.
- **Di dalam taskbar** — wajib memakai embedded. Jika gagal, jangan diam-diam berpindah ke overlay; tampilkan status असमर्थित yang ringkas dan biarkan widget desktop tersedia.
- **Hamparan sementara** — pakai perilaku overlay saat ini. Berguna bila alat pihak ketiga tidak cocok dengan embedded tetapi masih dapat dibaca sebagai taskbar.

Persistensi setting baru: `taskbar_widget_host_mode = auto | embedded | overlay`. Nilai lama/tidak dikenal dinormalisasi ke `auto`.

### Tool pihak ketiga

Tool yang mempertahankan taskbar Explorer diperlakukan sebagai Explorer karena pemeriksaan struktural, bukan daftar merek. Yang diperiksa:

- kelas host `Shell_TrayWnd` atau `Shell_SecondaryTrayWnd`;
- host top-level dan visible;
- pemilik proses `explorer.exe`;
- bounds, monitor, dan DPI valid;
- host menerima child window dengan benar.

Tool replacement penuh yang tidak memiliki host Explorer yang valid dianggap tidak didukung untuk embedded. Pada mode Otomatis, aplikasi mencoba overlay hanya bila posisi taskbar masih dapat diverifikasi. Jika tidak, panel disembunyikan dan widget desktop tetap tersedia.

## Pendekatan yang dipilih

### Opsi A — embedded child window sendiri (dipilih)

Panel dibuat sebagai child window nyata milik taskbar Explorer. Ini mendekati perilaku widget taskbar pihak ketiga yang sudah mapan, tanpa bergantung pada library eksternal dan tanpa mengganti shell.

Kelebihan:
- Mengikuti visibilitas dan siklus hidup taskbar.
- Tidak tertutup jendela Search, Start, Task View, atau Show Desktop hanya karena z-order overlay.
- Mendukung Win10 dan Win11 dengan satu pendekatan.
- Tidak perlu daftar merek pihak ketiga yang rapuh.

Kekurangan:
- Perlu interop Win32 dan pengujian Windows yang lebih mendalam.
- Explorer dapat menghancurkan child window saat restart; aplikasi harus mendeteksi dan membuat ulang.
- Layout taskbar presisi tetap bergantung pada pembacaan tombol taskbar dan notifikasi.

### Opsi B — Deskband 11Lib

Paket MIT dengan API WPF siap pakai dan penanganan banyak edge case. Kekurangannya, target dukungan resminya Windows 11, proyeknya masih relatif baru, menambah dependensi eksternal, dan tetap memerlukan fallback untuk Windows 10 atau lingkungan yang menolak embedded.

### Opsi C — overlay yang distabilkan

Debounce dibatasi dan status diperbaiki, tetapi window tetap bukan bagian dari taskbar. Karena itu jalur ini dipertahankan sebagai fallback, bukan solusi utama.

## Arsitektur yang diusulkan

### 1. Dua renderer di balik satu manager

`TaskbarCountdownPanel` tetap menjadi manager bersama untuk jadwal, timer 500 ms, registry host, dan refresh isi. Renderer dipilih oleh policy per host:

- `TaskbarEmbeddedHostRenderer`
  - membuat satu `HwndSource` child per taskbar;
  - memakai content WPF yang sama dengan panel sekarang;
  - mengubah style menjadi `WS_CHILD`, menghilangkan `WS_POPUP`/`WS_POPUPWINDOW`, lalu `SetParent` ke `Shell_TrayWnd` atau `Shell_SecondaryTrayWnd`;
  - `WS_EX_NOACTIVATE` agar klik tidak memindahkan fokus aktif secara tidak sengaja;
  - `SetWindowRgn` membatasi area yang terlihat dan menerima input hanya pada area widget, sehingga sisa taskbar tetap normal;
  - bila child ditolak atau host tidak dapat dipakai, pembuatan dianggap gagal dan diteruskan ke fallback policy.

- `TaskbarOverlayHostRenderer`
  - mempertahankan implementasi WPF topmost/no-activate saat ini;
  - hanya digunakan untuk mode overlay, atau fallback mode otomatis;
  - tetap fail-closed bila host dan penempatan tidak dapat diverifikasi.

Kode UI countdown/grid yang sama dipakai kedua renderer agar tampilan dan klik ke Detail tidak berbeda.

### 2. Pengukuran dan penempatan

Child window memakai host geometry dan occupancy calculation yang sudah ada:

1. baca bounds host, DPI, monitor, dan client rect;
2. baca occupancy native child windows;
3. baca UI Automation hanya bila native data belum cukup, dengan timeout dan koordinator;
4. cari slot kosong yang sama seperti implementasi saat ini;
5. set posisi/clip child pada slot;
6. jangan ubah tombol, urutan ikon, atau posisi Explorer.

Task Manager/Explorer yang sibuk tidak boleh membuat panel hilang permanen. Layout dianggap pending sampai capture selesai, tetapi ada batas tunggu maksimum; capture tidak boleh tertunda tanpa batas oleh event beruntun.

### 3. Deteksi kegagalan embedded dan fallback

`TaskbarHostPolicy` atau policy setara mengevaluasi host dan mode **per taskbar**, bukan sekali global per aplikasi:

1. `auto`:
   - coba embedded lebih dahulu untuk setiap primary/secondary taskbar yang lolos pemeriksaan;
   - jika pembuatan child gagal atau host berubah menjadi tidak valid setelah grace period singkat, coba overlay untuk host yang sama;
   - jika overlay tidak punya placement terverifikasi, sembunyikan panel dan tampilkan status;
   - keputusan fallback bersifat per host. Primary dapat embedded sementara secondary memakai overlay atau tidak tampil.
   - kegagalan transien tetap dicoba ulang untuk renderer itu; embedded dipin ke overlay hanya setelah beberapa kegagalan nyata. Explorer restart atau host handle berubah mereset status host; keputusan tidak disimpan selamanya di disk.
2. `embedded`:
   - tidak pernah jatuh diam-diam ke overlay;
   - tampilkan status bahwa panel embedded tidak tersedia dan host tidak didukung;
   - desktop widget tetap tersedia.
3. `overlay`:
   - perilaku overlay yang ada;
   - fail-closed bila slot tidak dapat diverifikasi.

Embedded dihitung berhasil hanya jika semua syarat berikut terpenuhi:

- child window dibuat dan terlihat;
- host dan child masih valid setelah attach;
- bounds, monitor, DPI, dan region panel valid;
- area panel tidak berada di luar host;
- klik panel dapat mencapai aplikasi dan membuka Detail (diverifikasi manual pada Windows);
- tidak ada indikasi Explorer mengabaikan child.

Jika salah satu gagal, auto menandai percobaan itu gagal dan boleh mencoba overlay. Status harus menyebut embedded gagal atau overlay dipakai karena host tidak didukung, bukan hanya "taskbar tidak ditemukan".

Cara membedakan kegagalan sementara dan tidak didukung:

- kegagalan transien: host hilang sementara, `OpenProcess`/UIA timeout, capture tertunda, Explorer sedang restart;
- tidak didukung: tidak ada host valid, style/parent ditolak, atau host tidak menerima child setelah beberapa percobaan.

Kegagalan transien tidak langsung mengunci mode fallback. Kegagalan berulang atau penolakan tegas memindahkan sesi ke overlay sampai environment berubah.

`TaskbarWidgetSupport.Inspect()` tetap menjadi gate OS minimum 19041. Mode embedded hanya tersedia jika gate lolos. Mode `auto` mencoba embedded setelah gate lolos, lalu overlay fallback; mode `overlay` tunduk pada gate yang sama.

### 4. Perilaku pada kondisi yang dilaporkan

- **Show Desktop / Win+D:** child tetap mengikuti taskbar; tidak ada popup yang kehilangan Z-order sehingga disembunyikan terus-menerus.
- **Search / Task View / Start:** taskbar tetap menjadi parent logical; child tidak diperlakukan sebagai jendela desktop terpisah.
- **Beban sistem tinggi:** capture terjadwal dengan debounce ber-batas; UI Automation yang lambat tidak memblokir pembaruan native selamanya.
- **Explorer restart:** child lama hilang bersama host; host discovery membuat renderer baru setelah Explorer kembali.
- **Taskbar penuh:** panel menyempit/ringkas atau disembunyikan; ikon/taskbar tidak diganti atau digeser.
- **Shell replacement:** `auto` mencoba overlay; jika tidak ada host Explorer valid, panel tidak tampil dan status menjelaskan alasannya.

## Kompatibilitas

- Windows 10 dan Windows 11.
- Taskbar Explorer asli.
- Explorer-preserving third-party tools didukung berdasarkan sifat struktural host, bukan whitelist merek.
- Full shell replacement tidak diklaim didukung. Mereka memakai overlay bila masih bisa diverifikasi, atau tidak menampilkan panel sama sekali.
- Widget desktop tidak terdampak oleh kegagalan panel taskbar.

## Logging dan diagnostik

Tambahkan log privat, rate-limited, tanpa path/user/handle:

- `taskbar.host-selection`: mode, jenis host, hasil pemilihan;
- `taskbar.host-attach`: embedded/overlay, keberhasilan/kegagalan;
- `taskbar.capture`: durasi dan hasil;
- `taskbar.layout`: keputusan layout/clip;
- `taskbar.hide`: alasan host hilang/tidak didukung/fallback;
- `taskbar.recovery`: Explorer restart atau fallback yang pulih.

Status UI tidak menampilkan nama proses teknis; detail hanya di log.

## Pengujian

### Otomatis

- policy untuk mode `auto`, `embedded`, `overlay`;
- mode normalisasi setting lama;
- keputusan fallback (embedded gagal → overlay, overlay gagal → fail-closed);
- bounded debounce/capture saat event terus-menerus;
- host hilang sementara vs host tidak valid;
- registry renderer per host;
- clip region dan layout calculation;
- kompatibilitas setting lama/reset/preview.

### Manual pada PC Windows

1. Show Desktop / Win+D beberapa kali.
2. Search, Task View, Start menu, hover Peek.
3. Beberapa aplikasi dan taskbar penuh.
4. Klik panel embedded dan pastikan jendela Detail terbuka.
5. Taskbar kiri/kanan/atas/bawah, alignment kiri/tengah.
6. DPI berbeda per monitor.
7. Monitor sekunder dan taskbar sekunder.
8. Explorer restart.
9. ExplorerPatcher/StartAllBack/Start11 atau tool lain yang mempertahankan taskbar.
10. Shell replacement penuh: harus fallback atau tidak tampil, tanpa panel mengambang basi.
11. Mode embedded, auto, dan overlay dipilih eksplisit.

### Klaim Windows 10 dan 11

- Windows 11 menjadi platform pengujian utama yang tersedia di mesin pengembangan utama.
- Dukungan Windows 10 tetap menjadi target, tetapi klaim penuh dan default rilis harus disesuaikan dengan bukti: jika Win10 belum lulus matriks manual, TASKBAR docs dan catatan rilis harus menyatakannya `visual=unverified` atau dukungan terbatas.
- Kegagalan Win10 tidak boleh disembunyikan oleh hasil Win11.
- Bila Win10 memerlukan fallback atau perbaikan host khusus, gunakan keputusan itu di rilis; jangan menganggap embedded berhasil hanya karena compile x86/x64.

## Non-goal

- Tidak mengganti shell, Explorer, atau ikon taskbar.
- Tidak menginjeksi DLL ke Explorer.
- Tidak membutuhkan administrator khusus untuk mode normal.
- Tidak menambah shell replacement atau menginstal tool pihak ketiga.
- Tidak menjanjikan kompatibilitas universal untuk semua shell replacement.
- Tidak mengubah perilaku desktop widget.

## Risiko

- Child window dapat dibersihkan oleh Explorer saat restart; renderer harus idempotent dan mampu dibuat ulang.
- SetWindowRgn yang salah dapat membuat area taskbar tidak bisa diklik; region harus dibatasi tepat ke panel.
- Taskbar Explorer berbeda antar build Windows; pengujian Windows 10 dan 11 wajib.
- Auto fallback dapat menutupi kegagalan embedded bila tidak dilog dengan jelas; karena itu status dan diagnostik harus jelas.
- Pengujian penuh tidak bisa diselesaikan di Linux/Termux; klaim runtime tetap `visual=unverified` sampai pengujian Windows.

## Urutan implementasi

1. Tambahkan setting `taskbar_widget_host_mode` dan normalisasi/migrasi.
2. Tambahkan policy embedded/overlay/fallback dan test.
3. Refactor content panel menjadi reusable tanpa mengubah tampilan.
4. Implementasikan embedded renderer dengan parent/clip/relayout.
5. Pertahankan overlay sebagai fallback.
6. Tambahkan diagnostik dan status UI.
7. Dokumentasi, build, smoke, dan pengujian Windows.
