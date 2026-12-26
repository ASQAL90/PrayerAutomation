# Efek Kaca Widget Implementation Plan

> **For agentic workers:** Ikuti langkah dengan urutan kotak centang. Tes merah ditulis lebih dulu, lalu implementasi, lalu verifikasi.

**Goal:** Menambahkan latar Acrylic yang buram pada widget desktop dan panel taskbar, membuat Dashboard jadwal mengikuti slider kepekatan, dan mengikat `Window.Opacity` widget desktop ke slider.

**Architecture:** Logika murni Acrylic dipisah di `WidgetGlassLogic.cs`, pembungkus P/Invoke di `WidgetGlassBackdrop.cs`. `ScheduleWidgetWindow` dan renderer taskbar memanggil pembungkus itu; bila gagal, kuas latar transparan biasa dipakai lagi. Nilai kepekatan Dashboard taskbar diteruskan dari `App` sebagai preview opacity.

**Tech Stack:** C# 12, WPF, Win32 `SetWindowCompositionAttribute`, Registry Windows.

**Spec:** `docs/superpowers/specs/2026-12-23-widget-glass-backdrop-design.md`

## Global Constraints

- Verifikasi runtime Windows tetap `build-only visual=unverified` sampai diuji pengguna.
- Jangan ubah logika penempatan taskbar, guard, histeresis, fix12–fix36.
- Build memakai `SkipRustBuild=true`; output di luar repo.
- Jangan jalankan `tests/SingleInstanceSmoke`.
- Bahasa UI mengikuti teks bantuan yang sudah disetujui.

## Review Focus

- Efek transparansi Windows dimatikan atau build lama: widget harus tetap tembus pandang tanpa blur dan tanpa error.
- Efek kaca aktif bersamaan dengan auto-hide: saat auto-hide opacity jendela 0, saat tampil kembali sesuai slider.
- Slider taskbar digeser saat Dashboard taskbar terbuka: Dashboard ikut berubah tanpa memuat ulang jadwal.
- Panel taskbar tertanam menolak Acrylic: latar kembali memakai kuas alpha biasa, panel tetap tampil.
- Tema diganti saat efek kaca aktif: warna tint mengikuti latar tema baru.

## Tasks

### Task 1: Logika Acrylic murni

**Files:**
- Create: `src/PrayerAutomation.UI/WidgetGlassLogic.cs`
- Test: `tests/PrayerUiLogicSmoke/Program.cs`, `tests/PrayerUiLogicSmoke/PrayerUiLogicSmoke.csproj`

- [ ] Tambahkan tautan `WidgetGlassLogic.cs` ke proyek tes dan assertion `SupportsAcrylic(10, 0, 17133) == false`, `SupportsAcrylic(10, 0, 17134) == true`, `SupportsAcrylic(10, 0, 22621) == true`.
- [ ] Tambahkan assertion `TintOpacityFromPercent(100) == 0.82`, `TintOpacityFromPercent(30) == 0.246`, dan `BuildGradientColor(0x12, 0x34, 0x56, 0.5) == unchecked((int)0xFF563412)`.
- [ ] Jalankan `PrayerUiLogicSmoke`; pastikan gagal karena tipe belum ada.
- [ ] Implementasikan `WidgetGlassLogic` dengan batas build 17134, batas tint 82%, dan format warna ABGR.
- [ ] Jalankan ulang; assertion non-native lulus.

### Task 2: Pembungkus efek kaca Windows

**Files:**
- Create: `src/PrayerAutomation.UI/WidgetGlassBackdrop.cs`
- Modify: `tests/WidgetLayoutSmoke/WidgetLayoutSmoke.csproj` (tautkan file baru)
- Test: assertion sumber di `tests/PrayerUiLogicSmoke/Program.cs`

- [ ] Tambahkan assertion sumber bahwa `WidgetGlassBackdrop` memakai `SetWindowCompositionAttribute`, mode `4`, memeriksa `EnableTransparency`, dan punya jalur `Clear`.
- [ ] Implementasikan `TryApply`, `Clear`, `IsAvailable`, `IsTransparencyEnabled`, `ThemeBackgroundColor`.
- [ ] Pastikan proyek UI dan tes terkait terkompilasi.

### Task 3: Widget desktop dan Dashboard

**Files:**
- Modify: `src/PrayerAutomation.UI/ScheduleWidgetWindow.cs`
- Modify: `src/PrayerAutomation.UI/App.xaml.cs`
- Test: assertion sumber `ScheduleWidgetWindow` dan `App.xaml.cs` di `tests/PrayerUiLogicSmoke/Program.cs`

- [ ] Tambahkan assertion sumber: `WidgetOpacityPercent` memakai `TaskbarWidgetOpacityPercent` untuk Dashboard; `ApplyAutoHideVisualState` memakai `OpacityFromPercent`; ada `ApplyTaskbarOpacityPreview`; App memanggilnya pada preview slider dan `ShowTaskbarDetail`.
- [ ] Implementasikan latar Acrylic, fallback kuas alpha, opacity jendela desktop, dan preview opacity Dashboard taskbar.
- [ ] Pastikan teks bantuan di `MainWindow.xaml` sudah diganti sesuai spesifikasi dan tesnya lulus.

### Task 4: Panel taskbar tertanam dan hamparan

**Files:**
- Modify: `src/PrayerAutomation.UI/TaskbarPanelContentVisual.cs`
- Modify: `src/PrayerAutomation.UI/TaskbarEmbeddedHostRenderer.cs`
- Modify: `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- Test: assertion sumber di `tests/PrayerUiLogicSmoke/Program.cs`

- [ ] Tambahkan assertion sumber: visual punya `SetBackdropActive` dan memakai `Brushes.Transparent` saat aktif; kedua renderer memanggil `WidgetGlassBackdrop.TryApply`.
- [ ] Implementasikan `SetBackdropActive`, properti `OpacityPercent`, dan penerapan/pelepasan efek pada kedua renderer.
- [ ] Pastikan perubahan opacity dan tema memanggil penerapan ulang tint.

### Task 5: Verifikasi

- [ ] Build semua proyek tes terkait dan proyek UI (`SkipRustBuild=true`).
- [ ] Jalankan `PrayerUiLogicSmoke`; verifikasi semua assertion non-native lulus dan kegagalan hanya pada native `prayer_core` seperti sebelumnya.
- [ ] Jalankan `TaskbarPanelLayoutSmoke` dan `TaskbarPolicySmoke` bila runtime memungkinkan.
- [ ] Perbarui `docs/VERIFICATION_ID.md` dan `docs/CHANGELOG.md` dengan status build-only dan visual belum diuji.
- [ ] Build x86/publish x64 portable sesuai pola fix36 bila perlu paket uji.
