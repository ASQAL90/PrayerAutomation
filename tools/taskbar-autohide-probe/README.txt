PROBE TASKBAR AUTO-HIDE (HANYA BACA)

Cara menjalankan:
1. Ekstrak folder ini ke folder biasa di PC, jangan jalankan dari dalam ZIP.
2. Pastikan Ayo Jama'ah sedang berjalan dengan widget taskbar aktif di
   "Semua layar" dan taskbar Windows memakai sembunyi otomatis (auto-hide).
   Letakkan kursor agak jauh dari tepi taskbar sebelum mulai.
3. Klik dua kali Pantau-Taskbar-Autohide.cmd. Hak administrator tidak
   diperlukan.
4. Selama sekitar 90 detik, ulangi urutan ini:
   - diamkan kursor di tengah layar sampai taskbar utama dan sekunder
     tersembunyi;
   - tampilkan taskbar Layar utama saja, tahan sekitar 3 detik, lalu
     jauhkan kursor dan tunggu taskbar tersembunyi;
   - tampilkan taskbar layar sekunder saja, tahan sekitar 3 detik, lalu
     jauhkan kursor dan tunggu taskbar tersembunyi;
   - ulangi "Layar utama saja lalu tersembunyi" dan "layar sekunder saja
     lalu tersembunyi" beberapa kali sampai jendela hitung mundur selesai.
   Pada sembunyi otomatis, kedua taskbar tidak bisa tampil bersamaan;
   menampilkan satu taskbar membuat taskbar lainnya tersembunyi. Itu wajar
   dan tidak perlu dipaksakan.
5. Tunggu sampai muncul tulisan "Laporan disimpan". Jendela bisa ditutup
   setelah itu.
6. Kirim berkas hasil-taskbar-autohide-YYYYMMDD-HHMMSS.txt dari folder ini.

Yang direkam probe:
- setiap perubahan keadaan Shell_TrayWnd dan Shell_SecondaryTrayWnd:
  terlihat atau tidak, gaya jendela, kotak jendela dan client, DPI,
  monitor, area yang berada di dalam monitor, dan status cloaked DWM;
- setiap jendela anak milik proses lain di dalam taskbar, termasuk panel
  Ayo Jama'ah: terlihat atau tidak, gaya, posisi, ukuran, parent, dan
  region;
- jendela tingkat atas milik proses AyoJamaah atau TaskbarVisualSmoke bila
  ada, untuk melihat apakah mode hamparan (overlay) terpakai;
- proses AyoJamaah yang berjalan beserta versinya;
- tiga kunci konfigurasi widget: taskbar_widget,
  taskbar_widget_host_mode, dan taskbar_widget_monitor_mode;
- baris log aplikasi berlabel INFO [taskbar.*] yang sudah ada dan yang
  muncul selama pengamatan, untuk melihat alasan panel dipilih,
  dipasang, ditahan, atau disembunyikan.

Probe ini:
- hanya membaca keadaan jendela, konfigurasi widget, dan log taskbar;
- tidak mengubah pengaturan taskbar, registry, konfigurasi, atau berkas yang
  sudah ada; yang ditulis hanya berkas laporan baru di folder ini;
- tidak menggerakkan, menampilkan, menyembunyikan, atau menutup jendela;
- tidak mengambil screenshot dan tidak membaca isi jadwal atau lokasi;
- memakai Windows PowerShell 5.1, bukan PowerShell 7.

Bila muncul error, kirimkan berkas hasil-taskbar-autohide-*.txt apa adanya,
beserta pesan error yang terlihat di jendela hitam.
