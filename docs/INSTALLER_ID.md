# Installer Ayo Jama'ah! 2.9.7

> **Rilis 2.9.7:** installer universal, x64, dan x86 dibangun oleh workflow `Release` dari tag `v2.9.7`. Bagian 2.4.2 dan 2.2.1 di bawah adalah riwayat, bukan status unduhan aktif.

> **Pengecekan versi terpasang:** pada instalasi manual, `DisplayVersion` di registry uninstall (fallback: versi file `AyoJamaah.exe`) dibandingkan dengan versi pemasang. Versi sama atau lebih baru memunculkan konfirmasi Ya/Tidak dengan default Tidak; pilihan Ya menimpa. Pembaruan otomatis `/UPDATEMODE` melewati konfirmasi ini dan tetap lanjut tanpa dialog.

> **Status 2.2.1:** jalur installer utama sekarang **NSIS** (`installer/nsis/AyoJamaah.nsi`) supaya paket bisa dibangun langsung dari perangkat ini tanpa Windows. Inno Setup sudah dihapus; NSIS satu-satunya jalur installer. Payload dual x86+x64 digenerate eksplisit dari receipt portable 2.2.1 (482 file x64, 481 file x86, 484 file unik, 9 file dipin sekali). Uji install/upgrade/uninstall dan verifikasi visual UI tetap wajib di Windows.

## Jalur build NSIS

Build divalidasi dan dikompilasi oleh satu entry point:

```bash
# dari root repo
python3 installer/build_installer_nsis.py

# hanya validasi receipt + regenerate include, tanpa compile
python3 installer/build_installer_nsis.py --check-only

# lewat wrapper Termux
ayojamaah-build installer
ayojamaah-build installer --check-only
```

Alur yang dijalankan:

1. `<Version>` di `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj` dibaca; nilai itu dipakai untuk nama output, `-DAPP_VERSION`/`-DAPP_VERSION_QUAD`, dan metadata versi `.exe`. `AyoJamaah.nsi` tidak menyimpan nomor versi sendiri.
2. `receipt-x64.json`/`receipt-x86.json` dibaca dan arsitekturnya dicocokkan.
3. Setiap file di receipt di-hash ulang terhadap `portable-x64`/`portable-x86`. Perbedaan satu byte menghentikan proses.
4. `installer/generate_nsis_payload.py` menulis ulang `installer/nsis/AyoJamaahPayload-dual.nsh`: section payload, manifest install, dan daftar hapus uninstall. Tidak ada wildcard.
5. `makensis` dijalankan. Di Termux ini memakai proot Debian (NSIS 3.11); di Windows memakai `makensis` native atau `--makensis <path>`.
6. Output default: `<AYOJAMAAH_OUT>/installer/AyoJamaah.Setup-<versi-csproj>.exe` (default `AYOJAMAAH_OUT` adalah `../AyoJamaah-build`).

Payload tidak dibangun ulang oleh installer. Kalau payload sengaja dibangun ulang, receipt harus dibuat ulang dengan `--force` dan include NSIS direview sebelum build berikutnya. Jangan mengganti file payload secara manual.

## Isi paket

- Shared: 9 file yang byte-identik di kedua arsitektur, dipasang sekali.
- x64-only dan x86-only: dipilih saat `.onInit` dengan `RunningX64`.
- Manifest install ditulis ke `%LOCALAPPDATA%\PrayerAutomation\install-manifest.txt`; uninstaller memakai gabungan daftar path kedua arsitektur.
- Tidak ada file produk di repo dan tidak ada artefak build yang dipindahkan ke repo.

## Alur pemasangan

1. Halaman info: pemasangan per-user, pengaturan lama dipertahankan, dan pengingat untuk memilih **Keluar** dari aplikasi/tray. Pilihan pintasan desktop tidak dicentang.
2. Jika ada pengaturan lama, pemasang menawarkan **Mulai dari awal**. Pilihan ini menghapus folder pengaturan dan entri yang menjalankan aplikasi saat masuk Windows. Catatan pemulihan layar kunci tetap disimpan.
3. Pada pemasangan baru atau setelah memilih **Mulai dari awal**, halaman **Penyiapan awal** menawarkan izin mengganti gambar layar kunci sementara. Kotaknya kosong. Jika dicentang, pilihan disimpan untuk peluncuran pertama aplikasi yang terpasang. Windows mungkin meminta izin administrator secara terpisah. Pembaruan yang memakai pengaturan lama mempertahankan izin yang sudah tersimpan. Pengguna portable dengan profil baru bisa memberi izin lewat **Pengaturan → Simpan pengaturan**.
4. Sebelum menulis, pemasang memeriksa target, proses aplikasi, mutex, dan catatan pemulihan layar kunci. Jika ada masalah, pengguna dapat menutup aplikasi lalu memilih **Coba Lagi**, atau memilih penutupan paksa setelah konfirmasi terpisah.
5. Pemasang menulis berkas aplikasi, pintasan Start Menu, program penghapus, dan entri HKCU. AppId lama `{8B76B6D5-1B3C-4E13-9A39-000000000001}` tetap dipakai.
6. **Jalankan Ayo Jama'ah! sekarang** sudah dicentang pada halaman akhir. Hapus centangnya jika ingin membuka aplikasi nanti.

## Alur uninstall

1. Halaman konfirmasi MUI.
2. Halaman **Pengaturan dan data** menanyakan apakah pengaturan dan data pengguna disimpan (default) atau dihapus semuanya. Halaman ini dilewati bila folder profil sudah tidak ada.
3. Halaman progres menghapus union path payload, shortcut, manifest, uninstaller, dan registry HKCU. Pilihan **Hapus semua** juga menghapus `%APPDATA%\PrayerAutomation`, `%LOCALAPPDATA%\PrayerAutomation` (log, unduhan pembaruan, folder lock screen yang sudah kosong), dan `%LOCALAPPDATA%\AyoJamaah` (paket akurasi offline).
4. Jurnal pemulihan lock screen tidak pernah dihapus. Guard di `un.onInit` sudah membatalkan uninstall selama jurnal masih ada, jadi pilihan hapus data tidak bisa menghilangkan pemulihan yang belum selesai.
5. Uninstall tetap menolak mode senyap dan memakai boundary check yang sama dengan instalasi.

Tidak ada silent install/uninstall, `/ALLUSERS`, impor opsi, restart otomatis, atau pemasangan ke direktori lain. Argumen `/S`, `/LOADINF`, `/CLOSEAPPLICATIONS`, `/FORCECLOSEAPPLICATIONS`, `/RESTARTAPPLICATIONS`, `/ALLUSERS`, `/NOCANCEL`, `/NCRC`, dan `/D=` ditolak. `/UPDATEMODE` hanya dikenali bila berdiri sendiri sebagai satu argumen, bukan sebagai potongan path atau opsi lain.

## Pengaman dan batasannya

Perilaku pengaman (yang diport dari desain pengaman Inno yang kini dihapus):

- Lokasi wajib `%LOCALAPPDATA%\Programs\PrayerAutomation`; ancestor junction/symlink/reparse dan folder instalasi Python lama ditolak.
- Jurnal `%LOCALAPPDATA%\PrayerAutomation\LockScreen\lock-screen-restore.json` (dan variannya) memblokir install/uninstall. Jurnal tidak dihapus atau diperbaiki oleh installer. Bila lock screen masih menampilkan gambar sholat, pengguna membuka **Pengaturan tambahan** di aplikasi lalu klik **Kembalikan gambar semula**; bila gambar sudah sesuai dan verifikasi tidak mungkin, klik **Hentikan pemulihan otomatis**. Pesan galat installer mengarahkan ke dua tombol tersebut.
- Updater internal aplikasi sekarang menahan pembaruan sampai **60 detik**, mencoba ulang pemulihan tiap **5 detik**, lalu membatalkan pembaruan bila jurnal belum terverifikasi. Jendela pembaruan menampilkan tombol **Pulihkan sekarang** dan **Batal**; keduanya tidak menghapus jurnal. Opsi **Nanti saja** menutup jendela, menghitung mundur di tray sampai pemulihan selesai (fallback 15 menit bila tidak ada pemulihan), lalu menampilkan popup aplikasi untuk bertanya lagi. Installer manual tetap memakai guard jurnal yang sama dan tidak ikut menunggu atau memaksa pemulihan.
- Tidak ada prompt "instalasi sebelumnya ditemukan". Upgrade dari versi lama langsung berjalan; pemeriksaan target, proses, mutex, dan jurnal tetap berlaku.
- Proses produk (`AyoJamaah.exe`, `PrayerAutomation.UI.exe`, `PrayerAutomation.exe`, `prayer_automation.exe`) dan interpreter `python.exe`/`pythonw.exe`/`dotnet.exe` yang image-nya berada di folder produk dideteksi.
- Mutex global `Global\PrayerAutomation.Desktop.SingleInstance` diperiksa, lalu installer menahan mutex itu selama tahap tulis/hapus dan memeriksa ulang boundary.
- Setiap file target diperiksa dengan `CreateFileW` read+write tanpa share; file yang terkunci, reparse point, atau tidak terbaca memblokir operasi.
- Sebelum menulis payload NSIS baru, entri manifest lama dihapus agar file stale tidak tertinggal — kecuali berkas yang juga ada di payload baru (akan ditimpa di tempat; daftar payload per arsitektur dibundel sebagai `AyoJamaahPayloadFiles-x64.txt`/`-x86.txt`). Penghapusan berkas stale memakai `DeleteFileW` dengan percobaan ulang (4×, 250 ms) dan melaporkan kode galat Windows. Untuk instalasi Inno lama tanpa manifest NSIS, `$INSTDIR` dibersihkan setelah boundary check.
- Uninstall menghapus union path payload. Folder profil hanya dihapus bila pengguna memilih **Hapus semua** pada halaman data; defaultnya dipertahankan.

Batasan:

- Deteksi proses memakai nama image, image path, dan session ID. Tidak ada pembacaan owner SID atau command line seperti di Inno/WMI. Proses legacy yang dijalankan dari interpreter sistem di luar folder produk belum tentu terdeteksi.
- Mutex global yang tidak dapat dipastikan pemiliknya tetap memblokir operasi, termasuk kemungkinan dari sesi lain.
- Preflight memeriksa file target sebelum penulisan; tanpa recheck per-file. Proteksi sharing Windows tetap berlaku saat file ditulis.
- Tidak ada IPC shutdown; installer tidak mengirim `WM_CLOSE`. Penutupan paksa hanya lewat `TerminateProcess` setelah konfirmasi eksplisit.

## Pengaturan dan upgrade

- `%APPDATA%\PrayerAutomation\config.json` dan data pemulihan tidak dihapus, di-reset, atau dimigrasikan. Skema Python lama yang tidak dikenal tidak dijamin kompatibel.
- Instalasi Python, folder, dan startup lama tidak dibersihkan otomatis. Jika folder tujuan masih berisi Python lama, pemasangan diblokir.
- Identitas installer tetap AppId lama. Metadata uninstall HKCU dengan ID sama diperbarui tanpa prompt terpisah; jangan menjalankan uninstaller Python lama pada folder versi baru.
- Startup tidak dibuat/dipindahkan oleh installer. Setelah pengguna menjalankan aplikasi, perilaku startup tersimpan ditangani aplikasi.
- Uninstall memakai boundary check yang sama. Profil pengguna hanya dihapus lewat pilihan eksplisit **Hapus semua**; value Run `PrayerAutomation` dihapus hanya jika masih menunjuk instalasi ini.

## Yang masih harus diuji di Windows

- Compile final dan pemeriksaan ukuran/header `MZ` sudah bisa dilakukan di perangkat ini; eksekusi installer tidak.
- Install bersih, upgrade dari Inno 2.1.0, dan uninstall pada VM/profil sintetis.
- Penolakan saat aplikasi berjalan, saat jurnal recovery tertunda, saat file terkunci, dan saat target berupa junction.
- Alur Coba Lagi/Batal serta penutupan paksa setelah konfirmasi.
- Verifikasi visual halaman kustom, shortcut, entri registry, dan hasil uninstall.
- Pemeriksaan tanda tangan/SmartScreen: installer belum ditandatangani.

