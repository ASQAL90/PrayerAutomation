# Proyeksi WinRT tertanam — 2.9.7

Build uji memakai CsWinRT 2.3.1 untuk mengompilasi proyeksi Windows yang diperlukan ke
`AyoJamaah.dll`. WinMD dipulihkan melalui targeting pack SDK 10.0.26100.57; DLL
proyeksi dari pack dan paket CsWinRT tidak menjadi referensi kompilasi atau runtime.
Daftar `CsWinRTIncludes` memuat dependensi tipe geolokasi, lock screen, dan Storage
yang dibutuhkan generator. .NET dan WPF tetap disertakan dalam paket.

## Build di Windows

```powershell
dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release `
  -p:Arch=x64 --self-contained true -p:CsWinRTEmbedded=true `
  --artifacts-path out/build-x64 -o out/portable-x64
python installer/prune_publish.py --source out/portable-x64 --arch x64 --embedded
```

Untuk x86, gunakan `Arch=x86`, direktori terpisah, dan toolchain Rust yang sesuai.
Workflow manual [Embedded build test](../.github/workflows/embedded-build.yml)
memakai target Rust MSVC untuk kedua arsitektur. Generator memerlukan Windows.
Workflow ini menghasilkan artefak uji tanpa membuat tag atau rilis.
Build standar berjalan tanpa `CsWinRTEmbedded`; gunakan direktori build terpisah.
Di Linux, `cswinrt.exe` tidak dapat dijalankan sehingga build embedded hanya
diperiksa di Windows.

## Syarat sebelum dipakai pada rilis

- Payload x64/x86 self-contained: tidak ada `Microsoft.Windows.SDK.NET.dll`,
  `WinRT.Runtime.dll`, atau entri keduanya di `AyoJamaah.deps.json`.
- Di Windows 10 (19041+) dan Windows 11: uji izin dan perolehan lokasi; apply,
  **Pulihkan**, dan pemulihan setelah restart; jurnal lama dan apply ulang ketika
  siklus aktif. Amati layar jam dan layar PIN secara terpisah.
- Saat gambar asal tidak tersedia, uji bahwa pemasangan gambar sholat tetap berjalan.
  Bila masih terkunci saat durasi habis, amati kedelapan foto masjid dalam satu
  putaran, dengan pergantian setiap 30 detik (mode Windows tetap Picture). Pastikan
  cache gambar sholat dan foto masjid sebelumnya hanya dihapus setelah URI,
  stream, dan generasi cache mengonfirmasi bahwa foto tersebut sudah tidak aktif.
  Setelah unlock, periksa pemulihan mode awal dan penghapusan cache masjid yang
  sudah tidak aktif. Untuk Spotlight/Slideshow, periksa juga rotasi mode asal.
- Setelah fase masjid, uji urutan gambar asal, salinan `LockScreen_Z` yang valid,
  lalu gambar riwayat Windows lain yang lolos verifikasi. Jika tidak ada pilihan
  yang aman, foto masjid aktif dapat tetap tampil sampai Windows menggantinya.
  Uji penghapusan manual slot terpilih di ketiga mode, termasuk slot aktif,
  slot pemulihan, dan `LockScreen_Z`.
  Folder Slideshow, foto sumber, dan jurnal harus tetap ada.

## Hasil uji Windows 2.9.7

- Windows 11 23H2 (22631): layanan lokasi produksi memperoleh posisi pada
  build embedded x64 dan x86. Pembacaan stream dan status sesi WTS berhasil;
  dua setter WinRT mencapai guard dan tidak menulis gambar selama probe.
- Saat profil diuji dalam mode Spotlight, hash stream cocok dengan
  `C:\Windows\Web\Screen\img100.jpg`, sehingga foto Spotlight native dan
  rotasi otomatis belum terverifikasi pada profil ini.
- Perbaikan 2.9.7 mengenali JPEG yang dikompres ulang oleh Windows pada
  sesi terkunci (stream WinRT x64; salinan cache yang sama pada x86). Probe
  tidak mengubah gambar aktif. Uji terisolasi di Picture, Slideshow, dan
  Spotlight memverifikasi rotasi dan pembersihan slot baru.
- Probe x86 pada sesi yang sama menerima gambar bawaan Windows dari WinRT,
  baik dengan proyeksi embedded maupun standar. Rotasi x86 belum diverifikasi
  langsung melalui WinRT pada profil uji yang menjalankan aplikasi x86.
- **Layar jam:** belum diamati secara visual dengan build 2.9.7.
  **Layar PIN:** belum diamati secara visual dengan build 2.9.7.
  Install/upgrade dan pemulihan interaktif di Windows masih perlu diuji.

## Hasil 3.0.0 - 25 Desember 2026

- Build x64 `-p:CsWinRTEmbedded=true` di Windows berhasil. `prune_publish.py --arch x64 --embedded` menghapus 16 berkas: payload 152,65 menjadi 133,42 MiB (239 berkas), tanpa `Microsoft.Windows.SDK.NET.dll` maupun `WinRT.Runtime.dll` dan tanpa entri keduanya di `AyoJamaah.deps.json`.
- Aplikasi hasil prune dijalankan dari folder portable dan uji warna teks/widget otomatis serta latar kustom memberikan hasil yang sama dengan build pengembangan. Installer x64 final 54.754.073 byte (SHA-256 `797a15e55988f0a7b62dcc048a05aabee6d6d15f18344ad14582496874bdddc8`).
- Rebuild 26 Desember 2026 (overlay warna dan efek kaca): `prune_publish.py --arch x64 --embedded` PASS, 16 berkas dihapus, payload final **239 berkas, 139.940.741 byte (133,46 MiB)**; `AyoJamaah.dll` 8.042.496 byte SHA-256 `3c26bdb1e43364781751cf1dfc18a2ae21cd6f5aa7ebca4246737b1dace8d9ba`; receipt `D:\AyoJamaah-work\receipt-x64.json` PASS; installer x64 54.752.463 byte SHA-256 `4987f9d8f635bbb4557f3192962d2f61de354ee2a552cb96e5a9136a7d4fc337`, 2 language tables. Payload tetap tanpa `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`, dan entri keduanya di `AyoJamaah.deps.json`.
- Build embedded x86 belum dijalankan ulang di PC ini; workflow rilis memakai langkah embedded untuk kedua arsitektur.
