# Sistem visual callout Pengaturan untuk Ayo Jama'ah 2.9.8 Fix8 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Menyamakan callout informasi, callout status, dan mode Windows di Pengaturan serta jendela perbaikan tanpa mengubah layout, perilaku, atau arti semantik callout.

**Architecture:** Dua keluarga visual dibagi melalui tiga style `Border` bersama di `Application.Resources`. Informasi memakai border netral 1 px, sedangkan status dan tindakan memakai aksen kiri 3 px. Mode Windows memilih style berdasarkan kondisi kebijakan; brush di dalam style memakai `DynamicResource` agar pergantian tema langsung terlihat.

**Tech Stack:** C# 14, .NET 10, WPF/XAML, smoke test executable, Rust 2024, NSIS

**Spec:** `docs/superpowers/specs/2026-12-16-callout-visual-system-298-design.md`

## Global Constraints

- Versi produk tetap `2.9.8`.
- Baseline produksi awal adalah `c3e1f96d1edfdae1d8efe50426d15e72e2518e0e`.
- Teks, urutan, radius, padding, margin, lebar, tinggi, dan perilaku callout tidak berubah.
- Pembaruan 16 Desember 2026 setelah uji PC: kotak **Status uji dan pemulihan** tidak lagi memakai tinggi tetap 96 DIP dengan `ScrollViewer` internal. Kotak memakai `MinHeight="120"`, tumbuh bila pesan sangat panjang, dan tidak menangkap roda mouse.
- `ReminderPreviewCallout` dan `LockScreenHistoryCallout` memakai `InfoCallout`.
- `LockScreenModePill`, `LockScreenStatusCallout`, `LockScreenRepairCallout`, dan `ModePill` memakai `StatusCallout` atau `WarningStatusCallout`.
- `DoneBanner` dan `WarnBox` tetap memakai warna semantik serta border 1 px.
- Perilaku pengingat, popup contoh, lockscreen safety, recovery, installer, dan updater tidak berubah.
- `ReminderPreviewCallout` tetap statis; `LockScreenStatus` tetap live region `Polite`.
- `tests/SingleInstanceSmoke` tidak dibangun atau dijalankan.
- Output build, receipt, ZIP, installer, checksum, source ZIP, dan log berada di luar repository.
- Tidak push, tag, membuat release, atau membuka PR tanpa permintaan eksplisit dan audit publikasi baru.
- Taskbar custom atau shell replacement Fix9 tidak masuk ke 2.9.8.
- Fix9 dimulai setelah Fix8 final masuk ke `master` dan tetap memakai branch serta nomor versi sendiri.

## Bukti yang boleh diklaim

| Lingkungan | Bukti yang boleh diklaim |
| --- | --- |
| Debian proot | Build, kompilasi smoke, Rust host test, kompilasi target Windows, receipt, installer, ZIP, checksum |
| Windows nyata | Smoke WPF, RED/GREEN visual, DPI, pemotongan, lockscreen runtime, installer upgrade, uninstall |
| Android/Termux tanpa Windows runtime | Tidak ada klaim visual atau runtime WPF |

Proot dapat membangun WPF untuk Windows, tetapi tidak dapat menjalankan WPF runtime Windows. `FormTypographySmoke` harus melihat RED sebelum perubahan produksi dan GREEN sesudahnya di Windows nyata. Kompilasi Linux tidak dihitung sebagai RED atau GREEN.

## Review Focus

| Prioritas | Kondisi yang harus diuji | Test pemilik |
| --- | --- | --- |
| 1 | Pergantian tema saat mode pill terbuka harus langsung mengubah border tanpa probe ulang atau brush lama. | Task 1: `VerifyModePillPolicyFollowsTheme` |
| 2 | Kondisi terkelola kebijakan harus memakai brush warning, lalu kembali ke brush aksen dalam kondisi normal. | Task 1: `VerifyModePillPolicyFollowsTheme` |
| 3 | Delapan tema harus memakai latar, border, dan ketebalan yang benar. | Task 1: `VerifyThemeSurfaces` |
| 4 | Mode pill jendela perbaikan harus dapat diperiksa tanpa memicu `Loaded`, inspeksi lockscreen, atau perubahan Windows. | Task 1: `VerifyThemeSurfaces` |
| 5 | Layout, perilaku pengingat, dan status langsung harus tetap seperti sebelumnya. | Task 1: `VerifyCalloutLayoutAndAccessibility`; Task 2: smoke perilaku; Task 5: acceptance PC |

## File map

| File | Tanggung jawab |
| --- | --- |
| `src/PrayerAutomation.UI/App.xaml` | Mendefinisikan `InfoCallout`, `StatusCallout`, dan `WarningStatusCallout` |
| `src/PrayerAutomation.UI/MainWindow.xaml` | Memetakan style bersama ke callout Pengaturan |
| `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml` | Memetakan `StatusCallout` ke mode pill jendela perbaikan |
| `src/PrayerAutomation.UI/MainWindow.xaml.cs` | Memilih style mode pill berdasarkan kebijakan tanpa menyimpan brush tema |
| `tests/FormTypographySmoke/Program.cs` | Memeriksa visual tree WPF, layout, aksesibilitas, kebijakan, pergantian tema, dan screenshot |
| `docs/CHANGELOG.md` | Mencatat perubahan visual bagi pembaca rilis |
| `docs/release-notes/2.9.8.md` | Menjelaskan hasil yang dilihat pengguna pada 2.9.8 |
| `docs/UI_ACCEPTANCE_ID.md` | Mendefinisikan acceptance Windows untuk callout dan DPI |
| `docs/VERIFICATION_ID.md` | Mencatat bukti yang benar-benar tersedia tanpa klaim berlebih |

### Task 1: Kunci kontrak visual dan dapatkan RED di Windows

**Files:**
- Modify: `tests/FormTypographySmoke/Program.cs:240,448-521`
- Create outside repository: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/red/`
- Transfer outside repository: `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-red-test/`

**Interfaces:**
- Consumes: `ThemeCatalog.All`, `ThemeManager.Apply(Application, string)`, resource `CalloutBackgroundBrush`, `AppBorderBrush`, `AccentBrush`, `WarningTextBrush`, `SuccessTextBrush`, `PrimaryTextBrush`, dan `MutedTextBrush`.
- Consumes: constructor `MainWindow(AppSettings, Action<AppSettings>, Action<bool, bool>, Func<bool>, Func<LockScreenSafetyInfo>?)` dan constructor `LockScreenModeRepairWindow(Func<bool>?)`.
- Produces: helper `FindBorderContainingText`, `VerifyCalloutAppearance`, `VerifyCalloutLayoutAndAccessibility`, dan `VerifyModePillPolicyFollowsTheme`.
- Extends: `VerifyThemeSurfaces(Window, Application, Assembly, TabControl, bool, string)`.
- Produces: commit test-only dan source ZIP yang dapat dijalankan di Windows.

- [ ] **Step 1: Tambahkan helper visual yang membaca objek WPF nyata**

Tambahkan signature berikut ke `tests/FormTypographySmoke/Program.cs`:

```csharp
private static Border? FindBorderContainingText(DependencyObject root, string markerText)
private static void VerifyCalloutAppearance(Border element, Brush expectedBackground,
    Brush expectedBorder, Thickness expectedThickness, string label)
private static void VerifyCalloutLayoutAndAccessibility(Window window, Assembly assembly)
private static void VerifyModePillPolicyFollowsTheme(Application application,
    Assembly assembly, object settings)
```

`VerifyCalloutAppearance` membandingkan `Background`, `BorderBrush`, dan `BorderThickness` dari elemen WPF yang dirender. Gunakan helper `Contrast(Color, Color)` yang sudah ada. Pencocokan string XAML hanya menjadi penjaga tambahan, bukan bukti utama.

- [ ] **Step 2: Kunci callout pada kedelapan tema**

Perluas `VerifyThemeSurfaces` agar menerima `managedByPolicy` dari `LockScreenSafetyInfo` native yang sudah dibaca harness dan folder output screenshot. Untuk setiap tema di `ThemeCatalog.All`, terapkan tema, proses dispatcher, lalu periksa:

| Elemen | Latar | Border | `BorderThickness` |
| --- | --- | --- | --- |
| `ReminderPreviewCallout` | `CalloutBackgroundBrush` | `AppBorderBrush` | `1` |
| `LockScreenHistoryCallout` | `CalloutBackgroundBrush` | `AppBorderBrush` | `1` |
| `LockScreenModePill` | `CalloutBackgroundBrush` | `WarningTextBrush` saat terkelola kebijakan, selain itu `AccentBrush` | `3,0,0,0` |
| Kotak **Status uji dan pemulihan** | `CalloutBackgroundBrush` | `AccentBrush` | `3,0,0,0` |
| Kotak **Layar kunci tidak sesuai mode?** | `CalloutBackgroundBrush` | `AccentBrush` | `3,0,0,0` |
| `ModePill` di `LockScreenModeRepairWindow` | `CalloutBackgroundBrush` | `AccentBrush` | `3,0,0,0` |

Pada status RED, dua kotak status di `MainWindow` belum bernama. `FindBorderContainingText` menemukannya melalui penanda `Status uji dan pemulihan` dan `Layar kunci tidak sesuai mode?`.

Buat `LockScreenModeRepairWindow` melalui constructor dengan delegate `false`. Jangan memanggil `Show`, sehingga handler `Loaded` tidak menjalankan inspeksi lockscreen. Ambil `ModePill`, paksa layout dihitung, lalu tutup objek itu tanpa menampilkan jendela. Bandingkan warna brush aktif, bukan string hex yang ditulis langsung.

Pada loop yang sama, pastikan `PrimaryTextBrush` dan `MutedTextBrush` masing-masing mencapai kontras minimal `4.5:1` terhadap `CalloutBackgroundBrush` untuk setiap tema. Gunakan helper `Capture` yang sudah ada untuk menyimpan screenshot terfokus pada Light, Dark, Classic, dan Dracula: reminder callout, mode pill Pengaturan, callout status, callout perbaikan, dan mode pill jendela perbaikan.

- [ ] **Step 3: Kunci layout, banner semantik, kontras, dan aksesibilitas**

`VerifyCalloutLayoutAndAccessibility` memeriksa window utama dan satu `LockScreenModeRepairWindow` yang dibuat tanpa `Show`, lalu menutupnya. Helper harus mempertahankan nilai berikut:

| Elemen | Nilai yang wajib dipertahankan |
| --- | --- |
| `ReminderPreviewCallout` | Margin `8,0,0,0`, radius `4`, padding `12` |
| `LockScreenModePill` | Radius `4`, padding `9,6`, margin `0,8,0,6` |
| Kotak status uji | Tinggi minimum `120`, tanpa `MaxHeight`, tanpa `ScrollViewer` internal, radius `4`, padding `10,8`, margin `0,8,0,0` |
| Kotak perbaikan | Radius `4`, padding `10,8`, margin `0,10,0,0` |
| `LockScreenHistoryCallout` | Radius sama dengan resource `CardCornerRadius`, padding `10`, margin `0,10,0,0` |
| `ModePill` jendela perbaikan | Ukuran `258x52`, radius `6`, padding `9,5` |

Tambahkan assertion berikut:

- `DoneBanner` tetap memakai `CalloutBackgroundBrush` sebagai latar, `SuccessTextBrush` sebagai border dan foreground judul, serta border 1 px;
- `WarnBox` tetap memakai `CalloutBackgroundBrush` sebagai latar, `WarningTextBrush` sebagai border, serta border 1 px;
- `ReminderPreviewCallout` dan turunannya tidak mempunyai live region;
- `LockScreenStatus` tetap mempunyai `AutomationProperties.LiveSetting = Polite`.

- [ ] **Step 4: Tambahkan regression test kebijakan dan pergantian tema**

`VerifyModePillPolicyFollowsTheme` membuat `MainWindow` kedua melalui constructor lima argumen. Gunakan pola expression tree dari `tests/UnsavedChangesSmoke/Program.cs` agar test tetap dapat membuat delegate untuk tipe internal tanpa mengubah visibilitas produksi.

Construksi test harus:

1. membuat `Action<AppSettings>` yang tidak menulis file dan `Func<LockScreenSafetyInfo>` yang mengembalikan safety sintetis;
2. memilih constructor lima argumen secara eksplisit: `settingsType`, `Action<AppSettings>`, `Action<bool, bool>`, `Func<bool>`, dan `Func<LockScreenSafetyInfo>`;
3. membuat dua `LockScreenSafetyInfo` inert. Record ini memiliki 11 parameter; `ManagedByPolicy` adalah parameter ketujuh. Resolve `BackgroundMode.Picture` dari enum internal melalui `Enum.Parse`, gunakan pesan sintetis, dan kosongkan `PolicySource`;
4. mengganti safety yang dibaca holder mutable di belakang delegate, lalu memanggil `RefreshLockScreenSafety` melalui refleksi ke method produksi dengan argumen `null`.

Uji urutan berikut:

1. Panggil `RefreshLockScreenSafety` dalam kondisi normal.
2. Pastikan `LockScreenModePill.BorderBrush` sama dengan `AccentBrush` aktif.
3. Ganti delegate ke safety dengan `ManagedByPolicy = true`, lalu panggil `RefreshLockScreenSafety`.
4. Pastikan border sama dengan `WarningTextBrush` aktif.
5. Ganti tema ke `dark` tanpa memanggil `RefreshLockScreenSafety`.
6. Pastikan brush warning mengikuti tema `dark`.
7. Kembalikan kondisi normal dan panggil `RefreshLockScreenSafety`.
8. Ganti tema ke `nord` dan pastikan brush aksen mengikuti tema `nord`.

Assertion memeriksa hasil visual mode pill, bukan nama method internal. Setelah test, hentikan semua `DispatcherTimer` milik window kedua, panggil `AllowClose`, lalu tutup window itu.

Dari alur utama `FormTypographySmoke`, panggil `VerifyCalloutLayoutAndAccessibility` dan `VerifyModePillPolicyFollowsTheme` setelah window utama siap. Kembalikan tema ke `light` setelah helper synthetic selesai. Pastikan test tidak mengubah settings sintetis, menulis file, mengubah jadwal, atau menjalankan operasi lockscreen native.

- [ ] **Step 5: Kompilasi test di proot**

Jalankan di Debian proot dari root repository:

```bash
export PATH=/opt/dotnet:/opt/cargo/bin:$PATH
export CARGO_HOME=/opt/cargo
export RUSTUP_HOME=/opt/rustup

cargo build --release --locked --target x86_64-pc-windows-gnu --package prayer-core

dotnet build tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false \
  -p:UseSharedCompilation=false -p:BuildInParallel=false
```

Hasil yang diharapkan: `Build succeeded`, `0 Error(s)`. Ini pemeriksaan sintaks, bukan RED.

- [ ] **Step 6: Commit test-only**

```bash
git add tests/FormTypographySmoke/Program.cs
git diff --staged --check
git commit -m "test(ui): lock callout visual contract"
```

- [ ] **Step 7: Buat source ZIP RED di luar repository**

```bash
RED_OUT=/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/red
rm -rf "$RED_OUT/source"
mkdir -p "$RED_OUT/source" "$RED_OUT/source/target/x86_64-pc-windows-gnu/release"

git archive --format=tar HEAD | tar -xf - -C "$RED_OUT/source"
cp target/x86_64-pc-windows-gnu/release/prayer_core.dll \
  "$RED_OUT/source/target/x86_64-pc-windows-gnu/release/prayer_core.dll"

(
  cd "$RED_OUT/source"
  7z a -tzip -mx=9 "$RED_OUT/AyoJamaah-2.9.8-fix8-red-source.zip" ./*
)
```

Buat `RED-TEST-NOTES.md` berisi commit source, prasyarat .NET 10 SDK, perintah test, dan lokasi log. Buat `SHA256SUMS.txt` dengan satu entri untuk source ZIP. Salin ketiga berkas itu ke `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-red-test/`, lalu jalankan `sha256sum -c SHA256SUMS.txt` dari folder tersebut.

- [ ] **Step 8: Dapatkan dan periksa RED di Windows nyata**

Di PC Windows, ekstrak source ZIP lalu jalankan:

```powershell
$log = "$env:USERPROFILE\Desktop\AyoJamaah-2.9.8-fix8-red.log"
dotnet run --project tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release -p:SkipRustBuild=true *>&1 |
  Tee-Object -FilePath $log
exit $LASTEXITCODE
```

Hasil yang diharapkan: exit `1`, `results.json` menunjukkan `complete=false`, dan kegagalan visual berasal dari kontrak lama:

- `ReminderPreviewCallout` memakai `SurfaceAltBrush`, bukan `CalloutBackgroundBrush` pada tema gelap;
- `LockScreenModePill` memakai `SurfaceAltBrush`, bukan `CalloutBackgroundBrush` pada tema gelap;
- `ModePill` jendela perbaikan memakai border netral 1 px, bukan aksen kiri 3 px;
- brush mode pill tetap tertinggal setelah pergantian tema.

Kotak **Status uji dan pemulihan** dan **Layar kunci tidak sesuai mode?** sudah memakai `CalloutBackgroundBrush`, `AccentBrush`, dan `3,0,0,0` pada baseline. Test menjaganya, tetapi kegagalan RED tidak boleh diklaim dari kedua kotak itu.

Exception pada harness, refleksi yang salah, atau setup yang belum lengkap bukan RED yang diterima. Produksi tidak boleh diubah sebelum RED ini dikonfirmasi.

### Task 2: Implementasikan style bersama dan mode pill yang aman terhadap tema

**Files:**
- Modify: `src/PrayerAutomation.UI/App.xaml:5-31`
- Modify: `src/PrayerAutomation.UI/MainWindow.xaml:705-712,857-881,898-909`
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml:144-155`
- Modify: `src/PrayerAutomation.UI/MainWindow.xaml.cs:1838-1845`
- Modify: `tests/FormTypographySmoke/Program.cs`
- Create outside repository: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/green/`
- Transfer outside repository: `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-green-source-test/`

**Interfaces:**
- Consumes: resource `CalloutBackgroundBrush`, `AppBorderBrush`, `AccentBrush`, `WarningTextBrush`, `LockScreenSafetyInfo.ManagedByPolicy`, dan helper dari Task 1.
- Produces: resource style `InfoCallout`, `StatusCallout`, dan `WarningStatusCallout`.
- Produces: elemen bernama `LockScreenStatusCallout` dan `LockScreenRepairCallout`.
- Produces: `LockScreenModePill.Style` berisi `WarningStatusCallout` saat terkelola kebijakan dan `StatusCallout` dalam kondisi normal.

- [ ] **Step 1: Tambahkan tiga style di resource aplikasi**

Tambahkan ke `src/PrayerAutomation.UI/App.xaml`:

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

Style tidak mengatur `CornerRadius`, `Padding`, `Margin`, `Width`, atau `Height`.

- [ ] **Step 2: Terapkan style informasi**

Terapkan `Style="{StaticResource InfoCallout}"` pada `ReminderPreviewCallout` dan `LockScreenHistoryCallout`. Hapus hanya atribut `Background`, `BorderBrush`, dan `BorderThickness` inline yang diduplikasi style. Pertahankan seluruh atribut layout dan teks lokal.

- [ ] **Step 3: Terapkan style status dan nama elemen**

Terapkan `Style="{StaticResource StatusCallout}"` pada `LockScreenModePill`, `LockScreenStatusCallout`, `LockScreenRepairCallout`, dan `ModePill` di `LockScreenModeRepairWindow`.

Beri nama dua border status yang sebelumnya belum bernama. Hapus hanya atribut visual inline yang diduplikasi style. Jangan mengubah `DoneBanner`, `WarnBox`, `LockScreenSafetyModeTag`, atau callout lain di luar daftar.

- [ ] **Step 4: Hilangkan brush tema lama dari mode pill**

Hapus dari `RefreshLockScreenSafety`:

```csharp
LockScreenModePill.BorderBrush = (Brush)FindResource(
    safety.ManagedByPolicy ? "WarningTextBrush" : "AccentBrush");
```

Ganti dengan:

```csharp
LockScreenModePill.Style = (Style)FindResource(
    safety.ManagedByPolicy ? "WarningStatusCallout" : "StatusCallout");
```

`DynamicResource` di dalam style harus tetap aktif setelah `ThemeManager.Apply` mengganti resource brush.

- [ ] **Step 5: Gunakan nama produksi dalam lookup test**

Setelah `LockScreenStatusCallout` dan `LockScreenRepairCallout` tersedia, ubah `VerifyThemeSurfaces` agar mencari kedua elemen itu dengan `FindName`. Pertahankan nilai harapan, helper visual, dan lookup berbasis teks untuk status RED.

- [ ] **Step 6: Kompilasi source produksi di proot**

```bash
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x64 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false -p:BuildInParallel=false

dotnet build tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false \
  -p:UseSharedCompilation=false -p:BuildInParallel=false
```

Hasil yang diharapkan: dua build `Build succeeded`, `0 Error(s)`.

- [ ] **Step 7: Buat source ZIP GREEN dari working tree**

Buat snapshot dari HEAD lalu terapkan diff src dan tests ke snapshot tersebut:

```bash
GREEN_OUT=/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/green
rm -rf "$GREEN_OUT/source"
mkdir -p "$GREEN_OUT/source" "$GREEN_OUT/source/target/x86_64-pc-windows-gnu/release"

git archive --format=tar HEAD | tar -xf - -C "$GREEN_OUT/source"
git diff --binary HEAD -- src tests | git -C "$GREEN_OUT/source" apply -
cp target/x86_64-pc-windows-gnu/release/prayer_core.dll \
  "$GREEN_OUT/source/target/x86_64-pc-windows-gnu/release/prayer_core.dll"

(
  cd "$GREEN_OUT/source"
  7z a -tzip -mx=9 "$GREEN_OUT/AyoJamaah-2.9.8-fix8-green-source.zip" ./*
)
```

Buat `GREEN-TEST-NOTES.md` dan `SHA256SUMS.txt` dengan satu entri untuk source ZIP. Salin ketiga berkas itu ke `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-green-source-test/`, lalu jalankan `sha256sum -c SHA256SUMS.txt` dari folder tersebut.

- [ ] **Step 8: Dapatkan dan periksa GREEN di Windows nyata**

Di PC Windows, ekstrak source ZIP GREEN lalu jalankan perintah Task 1 Step 8, tetapi simpan log sebagai `AyoJamaah-2.9.8-fix8-green.log`.

Hasil yang diharapkan: exit `0`, `results.json` menunjukkan `complete=true`, dan `Failures` kosong. Pastikan hasil berasal dari WPF runtime Windows, bukan build proot.

- [ ] **Step 9: Jalankan smoke perilaku yang terdampak**

Jalankan di Windows:

```powershell
dotnet run --project tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release -p:SkipRustBuild=true
dotnet run --project tests/WidgetLayoutSmoke/WidgetLayoutSmoke.csproj -c Release -p:SkipRustBuild=true
dotnet run --project tests/AdditionalReminderSmoke/AdditionalReminderSmoke.csproj -c Release -p:SkipRustBuild=true
dotnet run --project tests/UnsavedChangesSmoke/UnsavedChangesSmoke.csproj -c Release -p:SkipRustBuild=true -- all "$env:LOCALAPPDATA\PrayerAutomationSmoke\scratch\unsaved"
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release -p:SkipRustBuild=true
```

Hasil yang diharapkan:

- layout callout pengingat tetap pada kolom kanan;
- popup contoh membuka satu popup dan tidak menyimpan atau mengubah jadwal;
- draft belum disimpan tetap memakai dialog Simpan/Buang/Kembali;
- persetujuan, kebijakan, dan pemulihan lockscreen tidak berubah.

- [ ] **Step 10: Commit implementasi produksi**

```bash
git add src/PrayerAutomation.UI/App.xaml \
  src/PrayerAutomation.UI/MainWindow.xaml \
  src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml \
  src/PrayerAutomation.UI/MainWindow.xaml.cs \
  tests/FormTypographySmoke/Program.cs
git diff --staged --check
git commit -m "fix(ui): unify callout visual styles"
```

### Task 3: Sinkronkan dokumentasi Fix8

**Files:**
- Modify: `docs/CHANGELOG.md:3-10`
- Modify: `docs/release-notes/2.9.8.md:60-65`
- Modify: `docs/UI_ACCEPTANCE_ID.md:43-45,140-141`

**Interfaces:**
- Consumes: keputusan visual pada `docs/superpowers/specs/2026-12-16-callout-visual-system-298-design.md`.
- Produces: acceptance checklist yang dapat dipakai pengguna PC pada Task 5.
- Produces: catatan rilis yang tidak mengklaim hasil visual Windows sebelum acceptance Task 5.

- [ ] **Step 1: Tambahkan catatan changelog**

Tambahkan satu butir pada bagian `v2.9.8`: callout informasi dan status memakai latar seragam, callout status memakai garis aksen kiri, dan mode Windows mengikuti tema aktif.

- [ ] **Step 2: Tambahkan catatan release notes**

Tambahkan butir yang sama dalam bahasa yang mudah dipahami pengguna pada bagian `Pengaturan yang lebih rapi`. Jangan menyebut hasil visual Windows sebelum acceptance Task 5.

- [ ] **Step 3: Perbarui U18**

Uji U18 meminta pengguna memeriksa callout informasi dan status, latar yang sama, border netral 1 px dan aksen kiri 3 px, mode pill Pengaturan dan jendela perbaikan, tema terang dan gelap, serta DPI 100%, 125%, dan 150%.

- [ ] **Step 4: Tambahkan acceptance pergantian tema**

Tambahkan langkah Windows: buka Pengaturan, pilih tema terang, ganti ke tema gelap tanpa menutup jendela, pastikan border mode pill berubah seketika, lalu ulangi pada kondisi terkelola kebijakan bila PC menyediakan kebijakan tersebut.

- [ ] **Step 5: Jalankan penyuntingan teks dan pemeriksaan format**

Gunakan skill `human-content`, lalu `humanizer` sebagai penyuntingan akhir. Jangan mengubah nama API, path, command, versi, angka, atau klaim. Setelah itu jalankan `git diff --check` dan periksa semua path serta anchor yang ditambahkan.

- [ ] **Step 6: Commit dokumentasi**

```bash
git add docs/CHANGELOG.md docs/release-notes/2.9.8.md docs/UI_ACCEPTANCE_ID.md
git diff --staged --check
git commit -m "docs(ui): record callout visual update"
```

### Task 4: Verifikasi dan bangun ulang kandidat 2.9.8

**Files:**
- Modify: none in repository
- Build root: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/`
- Transfer package: `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-callout-test/`

**Interfaces:**
- Consumes: source bersih setelah Task 1 sampai Task 3, receipt schema, installer script, dan alur packaging kandidat lama yang sudah terverifikasi.
- Produces: source ZIP, tiga installer NSIS, dua portable ZIP, checksum, manifest source, dan paket transfer 12 file.

- [ ] **Step 1: Pastikan worktree bersih dan catat identitas source**

```bash
git status --short --branch
git diff --check
git rev-parse HEAD
git rev-parse HEAD^{tree}
```

Hasil yang diharapkan: branch `release/2.9.8`, status bersih, serta commit dan tree tidak kosong.

- [ ] **Step 2: Jalankan pemeriksaan Rust di proot**

```bash
export PATH=/opt/dotnet:/opt/cargo/bin:$PATH
export CARGO_HOME=/opt/cargo
export RUSTUP_HOME=/opt/rustup

cargo fmt --all --check
cargo clippy --workspace --all-targets --target x86_64-pc-windows-gnu -- -D warnings
cargo test --workspace --release --locked
cargo test --workspace --release --locked --no-run --target x86_64-pc-windows-gnu
cargo build --workspace --release --locked --target x86_64-pc-windows-gnu
cargo build --workspace --release --locked --target i686-pc-windows-gnu
```

Hasil yang diharapkan: fmt dan clippy exit `0`; host test `14 passed; 0 failed`; library Windows x64 dan x86 terbentuk untuk publish. Test target Windows hanya dikompilasi, bukan dijalankan.

- [ ] **Step 3: Bangun WPF x64 dan x86**

```bash
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x64 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false -p:BuildInParallel=false

dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x86 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false -p:BuildInParallel=false
```

Hasil yang diharapkan: dua build `Build succeeded`, `0 Error(s)`.

- [ ] **Step 4: Bangun smoke satu per satu, kecuali SingleInstance**

```bash
for project in tests/*Smoke/*.csproj; do
  if [ "$project" = "tests/SingleInstanceSmoke/SingleInstanceSmoke.csproj" ]; then
    continue
  fi
  dotnet build "$project" -c Release \
    -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false \
    -p:UseSharedCompilation=false -p:BuildInParallel=false
done
```

Hasil yang diharapkan: setiap project smoke yang dibangun menghasilkan `0 Error(s)`. Jangan membangun atau menjalankan `SingleInstanceSmoke`.

- [ ] **Step 5: Jalankan sepuluh smoke host satu per satu**

Jalankan `AdditionalReminderSmoke`, `CalendarSmoke`, `LocationDefaultsSmoke`, `LocationDetectionSmoke`, `LockScreenPolicySmoke`, `LockScreenRestorePolicySmoke`, `MapPickerSmoke`, `OfflineGeocoderSmoke`, `UpdateLogicSmoke`, dan `PrayerUiLogicSmoke` dengan:

```bash
dotnet run --project tests/<Project>/<Project>.csproj -c Release
```

Hasil yang diharapkan: setiap smoke exit `0`.

- [ ] **Step 6: Publish portable self-contained x64 dan x86**

Adaptasikan `/data/data/com.termux/files/usr/tmp/opencode/release-task3-build.sh` ke `OUT=/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout`. Publish harus memakai `SkipRustBuild=true`, target Rust GNU yang sesuai, dan output di luar repository. Enrichment GeoNames hanya berjalan pada salinan staging; dataset source di repository tidak berubah.

Setelah publish, jalankan `installer/prune_publish.py` dan `installer/make_payload_receipt.py` untuk x64 dan x86. Validasi kedua receipt terhadap payload aktual. Hasil yang diharapkan: prune hanya menghapus file yang memang tidak dipakai payload dan kedua receipt valid.

- [ ] **Step 7: Build dan validasi tiga installer NSIS**

Jalankan `installer/build_installer_nsis.py --check-only` untuk variant `universal`, `x64`, dan `x86`, lalu build ketiga variant. Set `AYOJAMAAH_OUT` ke build root Task 4. Script memakai `makensis` Debian proot secara otomatis.

Setelah build, `git restore` lima file include generated di `installer/nsis/`: `AyoJamaahPayload-dual.nsh`, `AyoJamaahPayload-x64.nsh`, `AyoJamaahPayload-x86.nsh`, `AyoJamaahPayloadFiles-x64.txt`, dan `AyoJamaahPayloadFiles-x86.txt`. Pastikan worktree kembali bersih.

- [ ] **Step 8: Buat source ZIP final, checksum, manifest source, dan TEST-NOTES**

Source ZIP berasal dari `git archive HEAD`, lalu ditambahkan `target/x86_64-pc-windows-gnu/release/prayer_core.dll` agar smoke dapat dijalankan di Windows tanpa Rust GNU.

`SHA256SUMS.txt` berisi delapan artefak utama: dua portable ZIP, tiga installer ZIP, dan tiga installer EXE. `SOURCE-COMMIT.txt` berisi commit, tree, versi `2.9.8`, waktu build UTC, toolchain Rust GNU, status unsigned, dan SHA-256 source ZIP.

`TEST-NOTES-2.9.8.md` memuat identitas source, cara membuka paket melalui File Explorer, cara menjalankan smoke GREEN dari source ZIP, checklist visual, checklist lockscreen, upgrade/uninstall, folder bukti, dan kriteria lulus/gagal.

- [ ] **Step 9: Verifikasi isi paket**

Periksa `sha256sum -c SHA256SUMS.txt`, `unzip -t` untuk setiap ZIP, jumlah file receipt x64 dan x86, layout ZIP, PE machine, serta ekstraksi source ZIP. `AyoJamaah.exe` dan `prayer_core.dll` x64 harus memakai machine `0x8664`; x86 harus memakai `0x14c`.

- [ ] **Step 10: Siapkan paket transfer 12 file dan verifikasi sebelum dipindahkan**

Paket transfer berisi dua portable ZIP, tiga installer EXE, tiga installer ZIP, `SHA256SUMS.txt`, `SOURCE-COMMIT.txt`, `TEST-NOTES-2.9.8.md`, dan `AyoJamaah-2.9.8-fix8-source.zip`.

Salin ke staging di luar repository, jalankan checksum check dari staging, pastikan jumlah file tepat 12 dan tidak ada file kosong, lalu pindahkan secara atomik ke `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-callout-test/`.

- [ ] **Step 11: Tandai kandidat lama setelah paket baru terverifikasi**

Buat `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-test/SUPERSEDED-BY-2.9.8-fix8-callout.txt` yang menyebut commit kandidat baru dan tanggal paket digantikan. Jangan menghapus isi paket lama.

### Task 5: Acceptance Windows dan kandidat PC

**Files:**
- Modify outside repository: `/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-callout-test/TEST-NOTES-2.9.8.md`
- Modify after bukti: `docs/VERIFICATION_ID.md`

**Interfaces:**
- Consumes: kandidat Task 4 dan checklist Task 3.
- Produces: acceptance PC serta status bukti Windows untuk Task 6.

- [ ] **Step 1: Jalankan smoke GREEN dari source final**

Ekstrak `AyoJamaah-2.9.8-fix8-source.zip` di PC Windows lalu jalankan smoke Task 2 Step 9. Simpan stdout dan stderr. `FormTypographySmoke` harus exit `0`.

- [ ] **Step 2: Periksa callout pada tema terang dan gelap**

Buka Pengaturan dalam Light dan Dark. Periksa `Diagnostik popup pengingat`, `Mode Windows saat ini`, `Status uji dan pemulihan`, `Layar kunci tidak sesuai mode?`, `Riwayat gambar layar kunci`, dan mode pill di jendela perbaikan.

Hasil yang diharapkan: latar callout sama, informasi memakai border netral 1 px, status memakai aksen kiri 3 px, dan kedua mode pill tampil sama.

- [ ] **Step 3: Periksa pergantian tema langsung**

Ganti tema tanpa menutup Pengaturan dan tanpa menunggu lima detik.

Hasil yang diharapkan: latar dan border mode pill berubah seketika. Tidak ada brush lama yang tertinggal.

- [ ] **Step 4: Periksa DPI, pemotongan, dan matriks OS/arsitektur**

Uji DPI 100%, 125%, dan 150%. Bila tersedia, gunakan dua monitor dengan DPI berbeda. Catat Windows 10 build 19041, Windows 11, x64, dan x86 yang benar-benar diuji; platform yang tidak diuji berstatus `not verified`.

Hasil yang diharapkan: tidak ada teks, tombol, scrollbar, callout, atau baris yang terpotong.

- [ ] **Step 5: Periksa perilaku reminder dan draft**

Tekan `Tampilkan contoh popup`. Pastikan settings dan jadwal tidak berubah. Uji draft belum disimpan melalui minimize, X, dan Keluar. Pastikan dialog Simpan/Buang/Kembali tetap muncul.

- [ ] **Step 6: Periksa lockscreen pada tiga mode**

Ikuti checklist `docs/UI_ACCEPTANCE_ID.md` untuk Picture, Slideshow, dan Spotlight. Pastikan perubahan visual tidak mengubah persetujuan, pemasangan, pemulihan, riwayat, atau perilaku kebijakan lockscreen.

- [ ] **Step 7: Periksa installer upgrade dan uninstall**

Upgrade dari kandidat Fix8 lama ke kandidat baru. Periksa data pengguna, persetujuan, dan pengaturan. Lalu uninstall dan periksa pilihan/data yang tersisa.

- [ ] **Step 8: Kumpulkan bukti**

Kumpulkan screenshot Light dan Dark, screenshot kedua mode pill, screenshot DPI yang tersedia, log smoke, hasil upgrade/uninstall, dan hasil lockscreen tiga mode. Gunakan File Explorer dan installer Windows standar; jangan memakai script helper khusus untuk menghasilkan acceptance.

- [ ] **Step 9: Catat status verification**

Tambahkan entri baru ke `docs/VERIFICATION_ID.md` yang menyebut commit build, command, lokasi log, hasil, dan bagian yang belum diuji.

Gunakan status:

- `smoke_windows=verified` hanya bila Task 5 Step 1 lulus di Windows;
- `visual=verified` hanya bila screenshot dan pemeriksaan Task 5 Step 2 sampai Step 4 diterima;
- `installer_upgrade=verified` hanya bila Task 5 Step 7 lulus;
- `uninstall=verified` hanya bila Task 5 Step 7 lulus.

- [ ] **Step 10: Commit bukti verification**

```bash
git add docs/VERIFICATION_ID.md
git diff --staged --check
git commit -m "docs(verification): record callout acceptance"
```

### Task 6: Review akhir, penerbitan, dan warisan Fix9

**Files:**
- Modify: none unless review menemukan bug yang memiliki regression test
- Branch: `release/2.9.8`
- Future branch: `fix/settings-taskbar-298`

**Interfaces:**
- Consumes: seluruh commit Fix8 dan acceptance Task 5.
- Produces: release candidate 2.9.8 yang siap dipublikasikan hanya setelah izin pengguna.

- [ ] **Step 1: Review seluruh diff Fix8**

Gunakan skill `requesting-code-review`, lalu review perubahan dari `c3e1f96` sampai HEAD. Fokus pada cakupan callout, style dan resource key, pergantian tema, kebijakan terkelola, banner semantik, layout, aksesibilitas, cakupan mutasi test, serta klaim dokumentasi versus bukti.

- [ ] **Step 2: Perbaiki temuan Critical atau Important dengan RED lalu GREEN**

Setiap bug yang ditemukan harus punya regression test yang gagal sebelum perbaikan produksi. Setelah fix, test harus GREEN di Windows bila bug berada di WPF runtime.

- [ ] **Step 3: Rekonsiliasi identitas source kandidat**

Bandingkan commit build dari `SOURCE-COMMIT.txt` dengan HEAD. Selisih setelah build hanya boleh berupa `docs/VERIFICATION_ID.md`. Bila ada perubahan source, test, installer, atau aset yang memengaruhi binary, build ulang kandidat dan ulangi Task 4 serta acceptance yang relevan.

- [ ] **Step 4: Pastikan version dan remote state**

```bash
grep -n '<Version>' src/PrayerAutomation.UI/PrayerAutomation.UI.csproj
git status --short --branch
git tag --list 'v2.9.8'
git remote -v
```

Hasil yang diharapkan: versi `2.9.8`, worktree bersih, belum ada tag lokal `v2.9.8`, dan tidak ada remote action baru.

- [ ] **Step 5: Audit publikasi hanya setelah permintaan eksplisit**

Jalankan skill `github-publish-audit` setelah pengguna meminta penerbitan. Laporan memakai `object -> location -> status -> evidence` dengan status `pass`, `changed`, `failed`, `not verified`, atau `not present`.

- [ ] **Step 6: Merge dan terbitkan 2.9.8 setelah audit bersih**

Gunakan PR dari `release/2.9.8` ke `master`. Setelah merge, buat tag `v2.9.8` dan GitHub Release dari merge commit 2.9.8. Jangan mengubah release 2.9.8 setelah terbit.

- [ ] **Step 7: Warisi baseline final ke branch Fix9**

Branch `fix/settings-taskbar-298` sedang dipakai worktree `/data/data/com.termux/files/home/lockscreen-accuracy-290`. Setelah `master` berisi Fix8 final, jalankan dari worktree itu:

```bash
git -C /data/data/com.termux/files/home/lockscreen-accuracy-290 status --short --branch
git -C /data/data/com.termux/files/home/lockscreen-accuracy-290 rebase --onto master c3e1f96
git -C /data/data/com.termux/files/home/lockscreen-accuracy-290 log --oneline master..fix/settings-taskbar-298
```

Hasil yang diharapkan: empat commit Fix9 tetap berada di atas `master`, tanpa cherry-pick manual dan tanpa nomor versi 2.9.8 di commit Fix9.

- [ ] **Step 8: Mulai Fix9 sebagai versi 2.9.9 terpisah**

Naikkan versi ke `2.9.9` hanya pada taskbar Fix9. Fix9 memiliki PR, tag, dan release sendiri.

## Kriteria selesai

Pekerjaan hanya dianggap selesai bila:

1. Semua callout informasi memakai latar callout dan border netral 1 px.
2. Semua callout status memakai latar callout dan aksen kiri 3 px.
3. Mode Windows di Pengaturan dan jendela perbaikan memiliki tampilan yang sama.
4. Pergantian tema memperbarui border mode pill tanpa probe ulang.
5. Kondisi terkelola kebijakan memakai brush warning dan kembali ke brush aksen.
6. Layout, pratinjau pengingat, draft settings, dan status langsung tetap berperilaku seperti sebelumnya.
7. `FormTypographySmoke` benar-benar melihat RED sebelum produksi dan GREEN sesudahnya di Windows.
8. Build x64/x86, smoke, Rust, receipt, installer, ZIP, source ZIP, dan checksum terverifikasi sesuai bukti yang benar-benar tersedia.
9. Acceptance PC diterima.
10. Publikasi hanya dilakukan setelah permintaan eksplisit dan audit publikasi baru.
11. Branch Fix9 dapat diwarisi dari baseline 2.9.8 final tanpa membawa nomor versi atau release 2.9.8 ke 2.9.9.
