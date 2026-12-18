# Kompatibilitas panel taskbar

Berlaku untuk Ayo Jama'ah 2.9.9.

Status verifikasi: **`visual=unverified`**. Pemeriksaan otomatis menjalankan aturan pemilihan mode, fallback per taskbar, dan validasi penempatan. Build WPF x64 dan x86 diperiksa sampai kompilasi. Pengujian panel di Windows nyata belum dijalankan, jadi hasil visual di Windows 11 maupun Windows 10 belum bisa dinyatakan lulus. Langkah pengujian ada di [UI_ACCEPTANCE_ID.md](UI_ACCEPTANCE_ID.md) bagian F.

## Cara kerja

Panel jadwal di taskbar dibuat sebagai jendela anak (child window) milik taskbar Explorer, yaitu `Shell_TrayWnd` untuk layar utama dan `Shell_SecondaryTrayWnd` untuk layar lain. Posisi, ukuran, dan area yang terlihat mengikuti ruang kosong di taskbar. Explorer tidak diubah, tidak ada DLL yang disisipkan ke Explorer, dan mode normal tidak meminta hak administrator.

Bila jendela anak tidak bisa dipasang, panel dapat memakai hamparan sementara (overlay) di atas taskbar. Hamparan hanya dipakai bila posisi taskbar masih bisa diverifikasi. Bila posisi tidak bisa dipastikan, panel disembunyikan dan widget desktop tetap tersedia. Pembacaan taskbar yang melewati batas waktu atau gagal diulang pada pemeriksaan berikutnya.

## Mode panel taskbar

Pengaturan **Mode panel taskbar** ada di bagian **Opsi widget**, di bawah **Tampilkan di**. Nilainya disimpan sebagai `taskbar_widget_host_mode`:

| Pilihan di layar | Nilai | Perilaku |
| --- | --- | --- |
| Otomatis | `auto` | Coba jendela anak untuk setiap taskbar yang lolos pemeriksaan. Bila gagal, coba hamparan sementara pada taskbar yang sama. Bila hamparan tidak terverifikasi, panel disembunyikan dan status menjelaskan sebabnya. |
| Di dalam taskbar | `embedded` | Wajib memakai jendela anak. Bila gagal, panel tidak dipindah ke hamparan. Status memberi tahu bahwa panel di dalam taskbar tidak tersedia untuk taskbar itu. |
| Hamparan sementara | `overlay` | Memakai hamparan di atas taskbar. Bila posisi tidak terverifikasi, panel tidak ditampilkan. |

Setting lama `taskbar_widget_mode` tidak lagi dipakai. Nilai lama atau tidak dikenal, termasuk `popup` dan `native`, dinormalisasi ke `auto`, lalu kunci lama itu dibuang saat pengaturan disimpan. Berkas pengaturan pengguna tetap terbaca.

## Cakupan dukungan

| Lingkungan | Status |
| --- | --- |
| Windows 11 dengan taskbar Explorer | Target utama. Perilaku visual masih `visual=unverified` sampai matriks manual lulus. |
| Windows 10 build 19041 atau lebih baru dengan taskbar Explorer | Target dukungan. Belum diuji visual; klaim dukungan penuh ditunda sampai matriks Windows 10 lulus. |
| Alat pihak ketiga yang mempertahankan taskbar Explorer | Diperlakukan seperti Explorer selama host tetap `Shell_TrayWnd` atau `Shell_SecondaryTrayWnd` milik `explorer.exe`. Bukan daftar merek. |
| Shell replacement penuh | Tidak diklaim didukung. Mode Otomatis mencoba hamparan bila posisi taskbar masih bisa diverifikasi; bila tidak, panel disembunyikan dengan status. |
| Windows sebelum build 19041 | Panel taskbar tidak diaktifkan. Widget desktop tetap dapat dipakai. |

Pemeriksaan host memeriksa kelas jendela, status top-level dan terlihat, pemilik proses Explorer, serta kecocokan bounds, monitor, dan DPI. Pemeriksaan yang sama dipakai untuk mode jendela anak dan hamparan.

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

Harness memasang panel produksi ke taskbar Explorer asli, memeriksa host, parent, style, region, bounds, monitor, DPI, pesan status, shortcut Win+D, Win+S, Win+Tab, tombol Start, flyout systray melalui tombol ikon tersembunyi, Peek, serta klik panel untuk membuka Detail. Setiap skenario menghasilkan `laporan.html`, `laporan.json`, dan screenshot. Harness tidak membaca atau mengubah `config.json` pengguna dan tidak menulis pengaturan taskbar maupun registry; nilai `TaskbarAl` hanya dibaca untuk diagnostik. Bila panel tidak muncul, diringkas, atau status menyebut taskbar penuh, laporan menambahkan `Diagnostik occupancy` berisi area terpakai dari jendela anak native dan UI Automation, nilai `TaskbarAl`, serta hasil perhitungan penempatan. Bila Peek tidak berakhir setelah Win+, dilepas, laporan mencatat sifat jendela `LivePreview`, status tombol setelah dilepas, urutan input, dan screenshot setelah Peek dilepas. Status `visual=unverified` tetap berlaku sampai laporan dari PC Windows 10 dan Windows 11 diperiksa; pemeriksaan otomatis tidak menilai kerapian tampilan, kontras, atau animasi Peek.

## Batas klaim

Build 2.9.9 belum diuji di PC Windows. Perilaku Show Desktop, Search, Task View, Start, Peek, DPI campuran, posisi taskbar kiri/kanan/atas/bawah, monitor sekunder, restart Explorer, alat pihak ketiga, shell replacement, dan klik ke Detail tetap menunggu hasil harness pada PC Windows. Jangan menganggap dukungan Windows 10 atau Windows 11 sudah terbukti dari hasil kompilasi.
