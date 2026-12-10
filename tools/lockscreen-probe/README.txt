PROBE GAMBAR LOCK SCREEN V3 (HANYA BACA)

Cara menjalankan:
1. Ekstrak seluruh ZIP ke folder biasa, jangan jalankan dari dalam ZIP.
2. Buka folder diagnostik.
3. Klik dua kali Cek-GambarLockScreen.cmd.
4. Tunggu sampai muncul "Laporan disimpan".
5. Kirim folder lockscreen-probe-... yang berisi hasil.txt dan gambar-lock-screen.*.

Jalankan sekali pada setiap mode lock screen yang ingin diperiksa:
Picture, Spotlight, dan Slideshow. Setiap kali, simpan folder hasilnya
dengan nama berbeda agar tidak tertukar.

Probe ini:
- hanya membaca gambar lock screen yang sedang dipakai;
- tidak mengubah gambar, mode, atau riwayat lock screen;
- memakai Windows PowerShell 5.1 bawaan Windows, bukan PowerShell 7;
- berjalan sebagai aplikasi unpackaged, sama seperti Ayo Jama'ah.

Yang dilaporkan:
- mode yang terbaca dari registry dan tebakannya;
- folder Slideshow beserta jumlah gambar, bila ada;
- path dan hash OriginalImageFile, bila tersedia;
- objek GetImageStream terpisah dari hasil pembacaan byte;
- tipe, ukuran, dan posisi stream;
- apakah hash stream sama dengan hash OriginalImageFile;
- percobaan cast IRandomAccessStream, AsStreamForRead, IInputStream,
  dan DataReader, lengkap dengan tipe error dan HRESULT;
- hash, dimensi, dan salinan gambar hanya bila byte benar-benar terbaca.

Catatan privasi:
gambar-lock-screen.* adalah gambar lock screen Anda sendiri. Kirimkan hanya
jika Anda bersedia. hasil.txt memuat path gambar asli dan hash, bukan isi
dokumen pribadi.

Kalau muncul error, kirimkan hasil.txt apa adanya. Jangan mengubah isinya.
