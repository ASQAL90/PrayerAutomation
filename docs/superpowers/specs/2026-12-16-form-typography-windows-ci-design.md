# FormTypographySmoke deterministik di GitHub Actions untuk Ayo Jama'ah 2.9.8

Status: disetujui pada 16 Desember 2026

Baseline source: `f293298ee9c630d2d95b802ee09f25563d640904`

Target rilis: 2.9.8 Fix8

## Tujuan

Redesign callout 2.9.8 membutuhkan dua bukti runtime WPF:

1. RED pada source produksi lama;
2. GREEN setelah style bersama dan mode pill diperbaiki.

Smoke test harus menghasilkan bukti yang sama di Windows CI dan PC penguji. Hasil PC pada 16 Desember 2026 sudah membuktikan 31 kegagalan callout, tetapi smoke penuh juga melaporkan 21 kegagalan lama. Kegagalan lama berasal dari assertion yang tidak lagi mengikuti perilaku produksi, pemindaian visual yang terlalu luas, dan fixture yang bergantung pada registry Windows lokal.

Perubahan ini membuat `FormTypographySmoke` deterministik dan menjalankan seluruh suite di GitHub Actions Windows. Source produksi callout belum boleh diubah sebelum CI menghasilkan RED yang bersih.

## Bukti yang sudah tersedia

Paket self-contained `FormTypographySmoke` dijalankan pada Windows x64. Hasilnya:

- `complete=false`;
- `isolated_startup=true`;
- `main_app_run=false`;
- 52 kegagalan total;
- 31 kegagalan berasal dari kontrak callout baru;
- 21 kegagalan berasal dari assertion legacy;
- tidak ada exception, reflection error, atau setup failure.

Source produksi pada `f293298` identik dengan kandidat Fix8 pagi ini. Embedded resource, 11 BAML XAML, 4.332 method body IL, dan `prayer_core.dll` juga identik. Paket RED sengaja memakai visual lama untuk membuktikan kontrak baru belum terpenuhi.

## Tujuan dan batas

### Tujuan

1. Menghilangkan ketergantungan smoke test pada registry Windows dan inspeksi lockscreen native.
2. Menyamakan assertion legacy dengan perilaku produksi yang disetujui setelah 12 sampai 15 Desember 2026.
3. Menjalankan seluruh `FormTypographySmoke` di runner Windows GitHub Actions.
4. Menyimpan `results.json` dan screenshot sebagai artefak CI.
5. Menghapus salinan loose `sedang_sholat.png` dari output smoke tanpa mengubah asset embedded dalam `AyoJamaah.dll`.

### Di luar lingkup

- Tidak ada perubahan perilaku lockscreen, consent, recovery, pengingat, installer, atau updater.
- Tidak ada mode `callout-only` pada smoke suite.
- `SingleInstanceSmoke` tidak dibangun atau dijalankan.
- GitHub Actions tidak menggantikan acceptance lockscreen, mixed-DPI, File Explorer, atau installer pada PC pengguna.
- Tidak ada push, tag, release, atau PR sebelum audit GitHub dan izin eksplisit pengguna.

## Pendekatan yang dipertimbangkan

### Mode callout-only

Mode ini akan mengisolasi 31 kegagalan baru dan menghindari 21 kegagalan legacy. Kekurangannya, CI tidak lagi menjalankan seluruh smoke suite yang diminta pengguna. Pendekatan ini tidak dipilih.

### Memperbaiki assertion legacy lalu menjalankan seluruh suite di CI

Assertion legacy diperbarui satu per satu berdasarkan kontrak produksi saat ini. Smoke memakai fixture sintetis untuk keamanan lockscreen, lalu seluruh suite dijalankan di runner Windows. Pendekatan ini dipilih karena mempertahankan seluruh cakupan smoke tanpa mengubah aplikasi.

### Tetap memakai PC saja

Pendekatan ini memerlukan paket RED dan GREEN terpisah di PC. Pemeriksaan WPF tetap memerlukan Windows, tetapi bukti tidak dapat direproduksi otomatis oleh repository. Pendekatan ini tidak dipilih.

## Desain harness

### Fixture keamanan sintetis

`MainWindow` sudah memiliki constructor lima argumen yang menerima `Func<LockScreenSafetyInfo>`. `FormTypographySmoke` memakai constructor tersebut dengan delegate sintetis. Fixture membuat `LockScreenSafetyInfo` dengan sebelas argumen, termasuk `ManagedByPolicy` pada argumen ketujuh dan `BackgroundMode.Picture` yang di-resolve dengan `Enum.Parse`.

Delegate ini dipakai untuk seluruh pemeriksaan konsent, status, dan mode pill. Smoke tidak lagi memanggil `LockScreenSafetyProbe.Inspect` pada registry PC atau runner CI. Pemeriksaan tetap memakai `Application`, visual tree, layout, resource, dan tema WPF sebenarnya.

### Assertion perilaku lockscreen

Assertion lama ditulis sebelum perilaku tombol dan info keamanan berubah. Assertion baru mengikuti keputusan produksi saat ini:

- tombol uji tetap dapat diklik pada profil yang didukung agar handler dapat menjelaskan consent yang belum disimpan;
- pembersihan riwayat tetap diagnostic dan tidak bergantung pada consent;
- durasi aktif setelah centang izin, sedangkan eksekusi uji tetap memerlukan consent yang sudah disimpan;
- tombol kembalikan tetap tersedia;
- mode dan detail keamanan berasal dari fixture sintetis;
- status scheduler tidak menghapus detail keamanan;
- status uji tetap berada di dalam callout dengan aksen kiri.

Pemeriksaan callout status mencari `Border` leluhur, bukan hanya struktur parent langsung. Pendekatan ini sesuai dengan `ScrollViewer` yang saat ini menyelip di antara `TextBlock` status dan `Border` callout.

### Pemeriksaan tipografi dan margin

Pemeriksaan paragraf umum hanya memilih `TextBlock` yang memakai resource `FormHelpText`. Dengan demikian, teks dinamis, heading, mode pill, dan status tidak lagi salah dibaca sebagai paragraf settings.

Daftar margin tetap eksplisit. Margin produksi yang dipakai pada 2.9.8 ditambahkan satu per satu, termasuk margin untuk:

- ringkasan lokasi;
- penjelasan pengingat tambahan;
- heading gambar layar kunci;
- pratinjau 16:9;
- penjelasan mode lama;
- riwayat gambar;
- status riwayat.

Pemeriksaan jarak field hanya mengabaikan separator seperti `:`. Label lain tetap harus mempunyai jarak minimum ke input.

### Pemeriksaan copy

Assertion copy memakai kalimat yang masih ada di produksi 2.9.8. Pemeriksaan tetap membedakan dua fitur:

- pengingat mengunci sesi Windows dan tidak mengubah gambar layar kunci;
- gambar layar kunci memakai pratinjau 16:9, durasi terbatas, dan tidak berjalan tanpa consent tersimpan.

Prasyarat fail-closed diperiksa dari fixture yang menyatakan perubahan tidak diizinkan, bukan dari registry runner.

### Asset gambar

`tests/FormTypographySmoke/FormTypographySmoke.csproj` tidak lagi menyalin `../../sedang_sholat.png` ke output smoke. `Program.cs` tidak pernah membaca file loose tersebut.

Asset prayer artwork tetap embedded dalam `AyoJamaah.dll` sebagai `PrayerAutomation.UI.Assets.sedang_sholat.png`. Portable dan installer produksi tetap mengikuti aturan yang sama: tidak ada PNG loose di payload.

## Desain CI Windows

Pekerjaan WPF smoke ditambahkan ke `.github/workflows/ci.yml` sebagai job `form-typography-windows`:

1. memakai `windows-latest`;
2. memasang .NET SDK `10.0.x`;
3. memasang Rust stable dengan target `x86_64-pc-windows-msvc`;
4. membangun `prayer_core.dll` dan project smoke;
5. menjalankan seluruh `FormTypographySmoke` dengan `SMOKE_SCRATCH` di runner temp;
6. mengunggah `results.json` dan screenshot dengan `if: always()`.

Target Rust pada `FormTypographySmoke.csproj` mengikuti properti `RustTarget`, dengan default lokal `x86_64-pc-windows-gnu`. CI meneruskan `x86_64-pc-windows-msvc` agar artifact Rust dan build WPF memakai toolchain yang sama.

## Gerbang RED dan GREEN

Sebelum Task 2:

- job CI harus gagal;
- `results.json` harus menunjukkan `complete=false`;
- kegagalan harus tepat 31 assertion callout baru;
- tidak boleh ada kegagalan legacy, exception, atau setup error;
- screenshot harus tersedia sebagai artefak saat job gagal.

Setelah Task 2:

- job CI harus exit `0`;
- `results.json` harus menunjukkan `complete=true`;
- `failures` harus kosong;
- seluruh smoke suite, bukan hanya callout, harus tetap dijalankan.

## Acceptance PC

CI membuktikan rendering WPF, resource, layout, aksesibilitas, dan determinisme fixture. PC pengguna tetap diperlukan untuk acceptance berikut:

- callout pada DPI 100%, 125%, dan 150% serta monitor dengan DPI berbeda;
- mode Picture, Slideshow, dan Spotlight di Windows nyata;
- installer upgrade dan uninstall;
- launcher dan preview melalui File Explorer;
- bukti visual akhir yang dapat dilihat pengguna.

## Kriteria penerimaan

Perubahan harness dan CI dianggap memenuhi desain bila:

1. Smoke tidak memanggil probe lockscreen native.
2. Seluruh `FormTypographySmoke` berjalan di runner Windows tanpa fixture yang spesifik.
3. Output smoke tidak lagi membawa `sedang_sholat.png` loose.
4. Commit test-only menghasilkan tepat 31 kegagalan callout di CI.
5. Setelah Task 2, job CI exit `0` dengan `failures=[]`.
6. Bukti CI memuat `results.json` dan screenshot.
7. Tidak ada perubahan source callout di produksi sebelum RED CI diterima.
8. Tidak ada aksi remote sebelum audit GitHub dan izin eksplisit pengguna.

## Batas release

CI hanya menjadi gerbang RED/GREEN untuk redesign callout 2.9.8. rediseign ini tetap bagian Fix8 dan versi produk tetap `2.9.8`.

Setelah bukti GREEN dan acceptance PC tersedia:

1. branch Fix8 dikirim melalui PR dan di-merge ke `master`;
2. tag dan release 2.9.8 dibuat dari merge commit;
3. branch Fix9 diperbarui di atas baseline Fix8 final;
4. Fix9 memakai versi 2.9.9 dan tidak membawa artefak rilis 2.9.8.
