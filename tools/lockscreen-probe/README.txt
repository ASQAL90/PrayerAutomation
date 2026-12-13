PROBE GAMBAR LOCK SCREEN V5 (HANYA BACA)

Cara menjalankan:
1. Ekstrak seluruh ZIP ke folder biasa, jangan jalankan dari dalam ZIP.
2. Buka folder diagnostik.
3. Klik kanan Cek-GambarLockScreen-v5.cmd, pilih "Run as administrator".
   Tanpa hak administrator, bagian slot cache dan registry akan dilaporkan
   access denied; bagian lain tetap terbaca.
4. Tunggu sampai muncul "Laporan disimpan".
5. Kirim folder lockscreen-probe-... yang berisi hasil.txt dan gambar-lock-screen.*.

Jalankan sekali pada setiap mode lock screen yang ingin diperiksa:
Picture, Spotlight, dan Slideshow. Setiap kali, simpan folder hasilnya
dengan nama berbeda agar tidak tertukar.

Probe ini:
- hanya membaca gambar lock screen yang sedang dipakai dan slot cache-nya;
- tidak mengubah gambar, mode, atau riwayat lock screen;
- tidak menghapus atau memindahkan berkas apa pun;
- memakai Windows PowerShell 5.1 bawaan Windows, bukan PowerShell 7;
- berjalan sebagai aplikasi unpackaged, sama seperti Ayo Jama'ah.

Yang dilaporkan (V5):
- mode yang terbaca dari registry dan tebakannya;
- folder Slideshow beserta jumlah gambar, bila ada;
- path dan hash OriginalImageFile, bila tersedia;
- objek GetImageStream terpisah dari hasil pembacaan byte;
- hash, dimensi, dan salinan gambar hanya bila byte benar-benar terbaca;
- POHON 1: slot LockScreen_* di
  %ProgramData%\Microsoft\Windows\SystemData\<SID>\ReadOnly\
  (daftar berkas, ukuran, timestamp, SHA-256 penuh, dimensi JPEG,
  ada/tidaknya master, varian bernomor, dan varian _notdimmed);
- POHON 2 (baru di V5): slot LockScreen_* di
  %ProgramData%\Microsoft\Windows\LockScreen_* - pohon cache tulis
  yang ditemukan dari analisis binary Windows.UI.Immersive.dll dan
  tidak pernah diperiksa probe sebelumnya;
- REGISTRY (baru di V5): status per slot di
  HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\Creative\<SID>
  beserta SessionData dan Lock Screen\Creative - termasuk nilai
  OriginalFile, ImageId, SizeX, SizeY, CacheFormat, GPImagePath per slot;
- apakah hash berkas slot cocok dengan salah satu dari delapan foto masjid
  bawaan atau foto El Capitan Spotlight (kolom dikenal=);
- antrean pembersihan aplikasi (history-cleanup-hashes.json), berkas
  sementara/bridge yang tersisa, dan folder HistoryQuarantine-*.

Catatan privasi:
gambar-lock-screen.* adalah gambar lock screen Anda sendiri. Kirimkan hanya
jika Anda bersedia. hasil.txt memuat path gambar asli, nama berkas cache,
dan hash, bukan isi dokumen pribadi.

Kalau muncul error, kirimkan hasil.txt apa adanya. Jangan mengubah isinya.
