# Sistem visual callout Pengaturan untuk Ayo Jama'ah 2.9.8 Fix8

Status: siap dieksekusi

Dokumen desain: `docs/superpowers/specs/2026-12-16-callout-visual-system-298-design.md`

Baseline produksi: `c3e1f96d1edfdae1d8efe50426d15e72e2518e0e`

Dokumen desain sudah tercatat dalam commit `7bbba74`. Source boundary 2.9.8 berakhir pada commit implementasi Fix8 yang dibuat setelah rencana ini.

## Tujuan

Menjadikan callout Pengaturan dan jendela perbaikan mode memakai satu bahasa visual:

- callout informasi memakai latar `CalloutBackgroundBrush` dan border netral 1 px;
- callout status atau tindakan memakai latar `CalloutBackgroundBrush` dan aksen kiri 3 px;
- banner sukses dan peringatan tetap memakai warna semantik;
- mode Windows di Pengaturan dan jendela perbaikan tampil sama;
- brush mode Windows mengikuti pergantian tema tanpa probe ulang.

Perubahan ini tetap bagian Fix8 untuk versi 2.9.8. Fix9 dimulai setelah Fix8 final disetujui dan masuk ke `master`.

## Batas pekerjaan

- Tidak mengubah teks, tombol, urutan, radius, padding, margin, lebar, atau tinggi callout.
- Tidak mengubah perilaku pengingat, popup contoh, lockscreen safety, recovery, installer, atau updater.
- Tidak memasukkan taskbar kustom atau shell replacement Fix9 ke 2.9.8.
- Tidak mengubah nomor versi; versi produk tetap `2.9.8`.
- Tidak menjalankan `tests/SingleInstanceSmoke`.
- Tidak menulis build output, receipt, ZIP, installer, atau log ke repository.
- Tidak push, tag, membuat release, atau membuka PR tanpa permintaan pengguna dan audit publikasi baru.

## Lingkungan dan aturan bukti

Toolchain native Termux tidak memiliki `dotnet`. Build memakai Debian proot yang sudah menyediakan:

- .NET SDK `10.0.404` di `/opt/dotnet`;
- Rust di `/opt/cargo`;
- target Windows GNU di `/opt/rustup`;
- NSIS di Debian proot.

Proot dapat membangun WPF untuk Windows, tetapi tidak dapat menjalankan WPF runtime Windows. `FormTypographySmoke` dan smoke WPF lain harus dijalankan di Windows nyata.

Aturan TDD yang berlaku:

1. Assertion baru ditulis lebih dahulu.
2. Assertion RED harus benar-benar gagal pada Windows karena perilaku lama belum memenuhi kontrak.
3. Produksi baru hanya ditulis setelah RED terlihat.
4. Assertion GREEN dijalankan setelah perubahan produksi.
5. Kompilasi Linux/proot tidak dihitung sebagai RED atau GREEN untuk smoke WPF.

Jika PC Windows belum tersedia, implementasi berhenti setelah paket RED disiapkan. Statusnya tetap `visual=unverified` dan tidak boleh disebut GREEN.

## Task 1: Kunci kontrak visual callout dengan test RED

**Files**

- `tests/FormTypographySmoke/Program.cs`

**Test yang harus gagal pada baseline**

1. Tambahkan helper yang memeriksa elemen WPF nyata, bukan pencocokan string XAML.
2. Helper menerima `Border`, resource brush yang diharapkan, dan `BorderThickness` yang diharapkan.
3. Helper memeriksa:
   - `Background` adalah `SolidColorBrush` dengan warna yang sama dengan `CalloutBackgroundBrush`;
   - `BorderBrush` adalah `SolidColorBrush` dengan warna yang sama dengan brush netral atau aksen yang diharapkan;
   - `BorderThickness` sama persis dengan nilai yang diharapkan;
   - semua sisi border selain aksen kiri bernilai 0 untuk callout status.
4. Tambahkan dua kelompok elemen informasi:
   - `ReminderPreviewCallout`;
   - `LockScreenHistoryCallout`.
5. Tambahkan tiga elemen status di `MainWindow`:
   - `LockScreenModePill`;
   - `LockScreenStatusCallout`;
   - `LockScreenRepairCallout`.
6. Temukan dua `Border` yang belum bernama melalui anchor teks **Status uji dan pemulihan** dan **Layar kunci tidak sesuai mode?**. Test RED tidak boleh mengubah XAML produksi lebih dahulu.
7. Buat objek `LockScreenModeRepairWindow` melalui constructor production yang menerima `Func<bool>?`. Jangan menampilkan jendela itu sehingga `Loaded` tidak menjalankan inspeksi lockscreen native.
8. Ambil `ModePill` dari objek tersebut dan periksa background, border, serta `BorderThickness` yang sama dengan mode pill di Pengaturan.
9. Uji kedelapan theme dari `ThemeCatalog.All`:
   - `light`, `dark`, `classic`, `xp`, `macos`, `adwaita`, `nord`, `dracula`;
   - untuk setiap theme, terapkan theme, pump dispatcher, lalu periksa enam callout.
10. Tambahkan regression test untuk status kebijakan:
    - gunakan `LockScreenSafetyInfo` sintetis dengan `ManagedByPolicy = false`;
    - panggil production path yang menerapkan mode pill;
    - pastikan style/border memakai aksen;
    - panggil lagi dengan `ManagedByPolicy = true`;
    - pastikan style/border memakai warning brush;
    - ganti theme pada kedua kondisi;
    - pastikan brush lama tidak tertinggal.
11. Tambahkan screenshot terfokus untuk Light, Dark, Classic, dan Dracula:
    - reminder callout;
    - mode pill Pengaturan;
    - callout status;
    - callout perbaikan;
    - mode pill jendela perbaikan.
12. Pastikan assertion tidak mengubah settings sintetis, tidak menyimpan file, tidak mengubah jadwal, dan tidak menjalankan operasi lockscreen native.

**Perintah Windows untuk RED**

```powershell
dotnet run --project tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release
```

**Bukti RED yang diharapkan**

- `ReminderPreviewCallout` masih memakai `SurfaceAltBrush`, bukan `CalloutBackgroundBrush`;
- callout repair belum memakai aksen kiri 3 px;
- mode pill jendela perbaikan masih memakai border netral 1 px;
- pergantian tema pada mode pill terkelola kebijakan masih dapat menyimpan brush lama.

RED harus gagal karena kontrak visual belum diterapkan, bukan karena exception harness, reflection yang salah, atau setup yang tidak lengkap.

**Commit**

- `test(ui): lock callout visual contract`

## Task 2: Tambahkan style bersama dan terapkan ke semua callout

**Files**

- `src/PrayerAutomation.UI/App.xaml`
- `src/PrayerAutomation.UI/MainWindow.xaml`
- `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml`
- `tests/FormTypographySmoke/Program.cs`

**Langkah produksi**

1. Tambahkan style berikut ke `Application.Resources` di `src/PrayerAutomation.UI/App.xaml`:

```xml
<Style x:Key="InfoCallout" TargetType="{x:Type Border}">
    <Setter Property="Background" Value="{DynamicResource CalloutBackgroundBrush}" />
    <Setter Property="BorderBrush" Value="{DynamicResource AppBorderBrush}" />
    <Setter Property="BorderThickness" Value="1" />
</Style>

<Style x:Key="StatusCallout" TargetType="{x:Type Border}">
    <Setter Property="Background" Value="{DynamicResource CalloutBackgroundBrush}" />
    <Setter Property="BorderBrush" Value="{DynamicResource AccentBrush}" />
    <Setter Property="BorderThickness" Value="3,0,0,0" />
</Style>

<Style x:Key="WarningStatusCallout" TargetType="{x:Type Border}"
       BasedOn="{StaticResource StatusCallout}">
    <Setter Property="BorderBrush" Value="{DynamicResource WarningTextBrush}" />
</Style>
```

2. Style tidak mengatur `CornerRadius`, `Padding`, `Margin`, `Width`, atau `Height`.
3. Terapkan `InfoCallout` pada:
   - `ReminderPreviewCallout`;
   - `LockScreenHistoryCallout`.
4. Terapkan `StatusCallout` pada:
   - `LockScreenModePill`;
   - `LockScreenStatusCallout`;
   - `LockScreenRepairCallout`;
   - `ModePill` di `LockScreenModeRepairWindow`.
5. Beri nama dua border yang sebelumnya tidak bernama:
   - `LockScreenStatusCallout`;
   - `LockScreenRepairCallout`.
6. Setelah assertion visual GREEN, refactor lookup test agar memakai nama tersebut. Expectation dan helper visual tidak berubah.
7. Hapus atribut background dan border inline yang sekarang menduplikasi style, tetapi pertahankan semua atribut layout lokal.
8. Pastikan `DoneBanner` dan `WarnBox` tetap memakai warna semantik serta border 1 px.
9. Jalankan `FormTypographySmoke` di Windows.
10. Pastikan kelompok informasi dan kelompok status sudah GREEN, tetapi policy/theme regression masih RED bila Task 3 belum dikerjakan.

**Commit**

- `fix(ui): unify callout visual styles`

## Task 3: Jadikan mode pill aman terhadap kebijakan dan pergantian tema

**Files**

- `src/PrayerAutomation.UI/MainWindow.xaml.cs`
- `tests/FormTypographySmoke/Program.cs`

**Langkah produksi**

1. Hapus assignment langsung berikut dari `RefreshLockScreenSafety`:

```csharp
LockScreenModePill.BorderBrush = (Brush)FindResource(
    safety.ManagedByPolicy ? "WarningTextBrush" : "AccentBrush");
```

2. Pilih style dari resource aplikasi:

```csharp
LockScreenModePill.Style = (Style)FindResource(
    safety.ManagedByPolicy ? "WarningStatusCallout" : "StatusCallout");
```

3. Bila reflection test memerlukan jalur deterministik, pindahkan pemilihan style ke method production kecil yang menerima `ManagedByPolicy`. Method itu harus dipanggil dari `RefreshLockScreenSafety` dan tetap memiliki satu sumber kebenaran.
4. Jangan menyimpan object brush theme lama pada `Border.BorderBrush`.
5. Pastikan `DynamicResource` di style tetap aktif setelah `ThemeManager.Apply` mengganti resource brush.
6. Jalankan `FormTypographySmoke` di Windows dan pastikan seluruh assertion GREEN.
7. Jalankan smoke perilaku yang relevan:
   - `WidgetLayoutSmoke`;
   - `AdditionalReminderSmoke`;
   - `UnsavedChangesSmoke`;
   - `LockScreenRestorePolicySmoke`.
8. Pastikan smoke reminder preview tetap membuka satu popup, tidak menyimpan settings, dan tidak mengubah jadwal.
9. Pastikan smoke lockscreen tetap menjaga batas consent, policy, dan recovery.

**Commit**

- `fix(ui): keep mode pill in sync with theme`

## Task 4: Sinkronkan dokumentasi Fix8

**Files**

- `docs/CHANGELOG.md`
- `docs/release-notes/2.9.8.md`
- `docs/UI_ACCEPTANCE_ID.md`
- `docs/VERIFICATION_ID.md` setelah evidence runtime tersedia

**Langkah dokumentasi**

1. Tambahkan satu keterangan visual pada bagian 2.9.8 di changelog dan release notes:
   - callout informasi dan status memakai latar yang sama;
   - status memakai garis aksen kiri;
   - mode Windows tetap terbaca dan mengikuti tema.
2. Jangan menyebut hasil yang belum diuji.
3. Perbarui U18 di `docs/UI_ACCEPTANCE_ID.md` untuk memeriksa:
   - dua kelompok callout;
   - background yang sama;
   - border netral 1 px untuk informasi;
   - aksen kiri 3 px untuk status;
   - mode pill Pengaturan dan jendela perbaikan;
   - tema terang dan gelap;
   - DPI 100%, 125%, dan 150%.
4. Tambahkan acceptance Window untuk theme switch:
   - warning policy;
   - kondisi normal;
   - pastikan border langsung berubah dan tidak tertinggal.
5. Tambahkan entri baru di `docs/VERIFICATION_ID.md` setelah ada log build, smoke Windows, screenshot, atau hasil PC yang nyata.
6. Gunakan status yang jujur:
   - `compile-only` bila hanya build;
   - `visual=unverified` bila smoke WPF belum dijalankan;
   - `verified` hanya bila evidence PC tersedia.

**Commit**

- `docs(ui): record callout visual update`

## Task 5: Verifikasi source dan build di proot

**Files**

- Tidak mengubah source produksi.
- Log disimpan di `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/logs/`.

**Perintah Rust**

Jalankan dari root repository di Debian proot:

```bash
export PATH=/opt/dotnet:/opt/cargo/bin:$PATH
export CARGO_HOME=/opt/cargo
export RUSTUP_HOME=/opt/rustup

cargo fmt --all --check
cargo clippy --workspace --all-targets --target x86_64-pc-windows-gnu -- -D warnings
cargo test --workspace --release --locked
cargo test --workspace --release --locked --no-run --target x86_64-pc-windows-gnu
```

Target Windows Rust hanya boleh dikompilasi di proot. Jangan mencatat test Windows sebagai sudah dijalankan.

**Perintah WPF**

```bash
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x64 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false -p:BuildInParallel=false

dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x86 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false -p:BuildInParallel=false
```

**Perintah smoke**

Bangun seluruh project `tests/*Smoke/*.csproj` kecuali `SingleInstanceSmoke`. Gunakan flag yang sama:

```bash
-p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false \
-p:UseSharedCompilation=false -p:BuildInParallel=false
```

Jalankan sepuluh smoke host yang tidak memerlukan WPF Windows:

- `AdditionalReminderSmoke`;
- `CalendarSmoke`;
- `LocationDefaultsSmoke`;
- `LocationDetectionSmoke`;
- `LockScreenPolicySmoke`;
- `LockScreenRestorePolicySmoke`;
- `MapPickerSmoke`;
- `OfflineGeocoderSmoke`;
- `UpdateLogicSmoke`;
- `PrayerUiLogicSmoke`.

Perintah umum:

```bash
dotnet run --project tests/<Project>/<Project>.csproj -c Release
```

**Pemeriksaan source**

```bash
git diff --check
git status --short
```

Pastikan tidak ada `bin/`, `obj/`, `target/`, receipt, ZIP, installer, atau log di dalam status Git.

## Task 6: Bangun ulang seluruh kandidat 2.9.8

**Lokasi output**

- Build root: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout`
- Transfer package: `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-callout-test`

Jangan menimpa bukti kandidat lama.

**Langkah**

1. Pastikan branch adalah `release/2.9.8` dan worktree bersih.
2. Catat commit source final dengan `git rev-parse HEAD` dan tree dengan `git rev-parse HEAD^{tree}`.
3. Build publish self-contained portable x64 dan x86 ke luar repository.
4. Verifikasi PE header:
   - `AyoJamaah.exe` dan `prayer_core.dll` x64 memakai machine `0x8664`;
   - x86 memakai machine `0x14c`.
5. Buat payload receipt baru dengan `installer/make_payload_receipt.py` untuk x64 dan x86.
6. Validasi receipt memakai `installer/build_installer_nsis.py --check-only`.
7. Build tiga installer NSIS:
   - universal;
   - x64;
   - x86.
8. Pastikan include payload generated di `installer/nsis/` tidak bocor ke commit.
9. Buat lima ZIP:
   - installer universal;
   - installer x64;
   - installer x86;
   - portable x64;
   - portable x86.
10. Buat `SHA256SUMS.txt` berisi delapan artefak utama, sesuai pola kandidat lama.
11. Buat `SOURCE-COMMIT.txt` berisi commit, tree, versi, dan waktu build.
12. Verifikasi ulang:
    - jumlah file receipt x64 dan x86;
    - layout setiap ZIP;
    - hash semua artefak;
    - hash file di folder transfer sama dengan source.
13. Tambahkan `SUPERSEDED-BY-2.9.8-fix8-callout.txt` ke package lama di `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-test/`. Jangan hapus package lama.
14. Salin package baru ke folder transfer baru dan verifikasi checksum setelah salinan.

**Commit**

- Tidak ada commit untuk output build.

## Task 7: Acceptance Windows dan kandidat PC

**Files outside repository**

- `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-callout-test/TEST-NOTES-2.9.8.md`
- Log smoke dan screenshot yang diminta pengguna

**Urutan uji**

1. Jalankan build smoke `FormTypographySmoke` dari source Windows yang sama dengan commit kandidat.
2. Jalankan `WidgetLayoutSmoke`, `AdditionalReminderSmoke`, `UnsavedChangesSmoke`, dan `LockScreenRestorePolicySmoke`.
3. Buka Pengaturan pada tema Light dan Dark.
4. Periksa:
   - `Diagnostik popup pengingat`;
   - `Mode Windows saat ini`;
   - `Status uji dan pemulihan`;
   - `Layar kunci tidak sesuai mode?`;
   - `Riwayat gambar layar kunci`;
   - mode pill di jendela perbaikan.
5. Ganti tema tanpa menutup Pengaturan dan tanpa menunggu probe lima detik. Pastikan warna border langsung berubah.
6. Uji DPI 100%, 125%, dan 150% serta dua monitor dengan DPI berbeda bila tersedia.
7. Pastikan tidak ada teks, tombol, scrollbar, atau callout yang terpotong.
8. Tekan `Tampilkan contoh popup` dan pastikan settings serta jadwal tidak berubah.
9. Uji draft yang belum disimpan melalui minimize, X, dan Keluar.
10. Uji upgrade installer dari kandidat 2.9.8 Fix8 lama ke kandidat baru.
11. Uji uninstall dan pilihannya.
12. Uji lockscreen Picture, Slideshow, dan Spotlight sesuai checklist yang sudah ada.
13. Kirim screenshot bertema, log smoke, dan hasil pengujian installer ke sesi ini.

**Status sebelum hasil PC**

- `build=verified` bila build dan checksum benar;
- `smoke_windows=not verified` bila smoke WPF belum dijalankan;
- `visual=unverified`;
- `installer_upgrade=not verified`;
- `uninstall=not verified`.

## Task 8: Review akhir, audit publikasi, dan batas Fix9

**Files**

- `docs/VERIFICATION_ID.md`
- `docs/superpowers/specs/2026-12-16-callout-visual-system-298-design.md`
- branch `release/2.9.8`
- branch lokal `fix/settings-taskbar-298`

**Langkah**

1. Review seluruh diff dari baseline `c3e1f96` sampai HEAD.
2. Pastikan hanya scope callout, test, dan dokumentasi yang berubah.
3. Pastikan versi di `PrayerAutomation.UI.csproj` tetap `2.9.8`.
4. Pastikan tidak ada remote action:
   - tidak ada push;
   - tidak ada tag `v2.9.8`;
   - tidak ada release;
   - tidak ada PR.
5. Setelah acceptance PC diterima dan pengguna meminta penerbitan secara eksplisit, jalankan skill `github-publish-audit` dan buat laporan `object -> location -> status -> evidence`.
6. Jika audit bersih, merge `release/2.9.8` ke `master` melalui PR sesuai keputusan pengguna.
7. Tag `v2.9.8` dan GitHub Release dibuat dari merge commit 2.9.8.
8. Setelah `master` berisi Fix8 final, perbarui branch `fix/settings-taskbar-298`:
   - verifikasi branch tersebut belum dibagikan dan commit lama tercatat;
   - `git rebase --onto master c3e1f96 fix/settings-taskbar-298`;
   - pastikan empat commit Fix9 tetap berada di atas master;
   - jangan cherry-pick Fix9 ke 2.9.8.
9. Fix9 melakukan bump versi terpisah ke 2.9.9 dan memiliki PR, tag, dan release sendiri.

## Kriteria selesai

Pekerjaan hanya dianggap selesai bila:

1. Semua callout informasi memakai background callout dan border netral 1 px.
2. Semua callout status memakai background callout dan aksen kiri 3 px.
3. Mode Windows di Pengaturan dan jendela perbaikan memiliki tampilan yang sama.
4. Theme switch memperbarui border mode pill tanpa probe ulang.
5. Kondisi managed by policy memakai warning brush dan kembali ke accent brush.
6. Reminder preview dan draft settings tetap berperilaku seperti sebelumnya.
7. `FormTypographySmoke` benar-benar melihat RED sebelum produksi dan GREEN sesudahnya di Windows.
8. Build x64/x86, smoke, Rust, receipt, installer, ZIP, dan checksum terverifikasi sesuai bukti yang benar-benar tersedia.
9. Acceptance PC diterima.
10. Publikasi hanya dilakukan setelah permintaan eksplisit dan audit publikasi baru.
11. Branch Fix9 dapat diwarisi dari baseline 2.9.8 final tanpa membawa nomor versi atau release 2.9.8 ke 2.9.9.
