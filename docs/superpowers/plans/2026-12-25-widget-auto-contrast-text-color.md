# Auto-Contrast Widget Text Color Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Widget desktop dan taskbar memilih warna teks/ikon yang kontras terhadap latar belakang nyata secara otomatis, dengan opsi `Ikuti tema` dan warna kustom manual.

**Architecture:** Mode warna per widget disimpan di `AppSettings` (`auto`, `theme`, atau `custom` + hex). `WidgetContrastLogic` menghitung luminans/kontras dan memilih gelap/terang; `WidgetBackgroundSampler` mengambil sampel layar kecil di belakang widget dengan fallback heuristik. `ScheduleWidgetWindow` dan `TaskbarPanelContentVisual` memakai brush teks yang sudah diresolusi, sehingga pratinjau langsung dan perubahan tema/kepekatan tetap konsisten.

**Tech Stack:** .NET 10 WPF, Win32 GDI screen sampling (P/Invoke), `System.Text.RegularExpressions`, existing `LocalizationSmoke`/`TaskbarPanelLayoutSmoke` style console tests.

**Spec:** design disetujui di percakapan 25 Desember 2026: warna terpisah desktop/taskbar, mode `Otomatis (kontras)` bawaan, `Ikuti tema`, `Kustom` preset/hex, fallback heuristik, teks galat tetap merah, live preview.

## Global Constraints

- Jangan menambah dependency NuGet/eksternal.
- Sampling hanya area kecil widget yang terlihat, lokal di memori; jangan menyimpan/mengirim piksel.
- Nilai warna harus memakai format `#RRGGBB`; input tidak valid ditolak dan tidak disimpan.
- Error text tetap memakai `ErrorText` tema.
- Config lama tanpa key baru tetap valid dan memakai mode `auto`.

## Review Focus

- Sampling gagal/ditolak (RDP, protected content, DPI/multi-monitor): widget tetap memilih teks kontras lewat fallback tanpa exception.
- Widget tersembunyi/auto-hide atau taskbar embedded: sampler tidak boleh menampilkan/mengubah posisi window.
- Background di belakang berubah saat widget terlihat: warna teks diperbarui tanpa flicker dan tanpa mengubah pengaturan tersimpan.
- Paket bahasa yang tidak mendukung teks installer: tidak relevan di fitur ini; batasan utama adalah register/startup.

---

### Task 1: Spike sampling latar

- [ ] Verifikasi `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` + GDI capture pada window solid dan WPF transparan di Windows 11.
- [ ] Verifikasi capture latar di belakang Acrylic/DWM dan area taskbar.
- [ ] Catat hasil; jika WDA tidak andal, pilih fallback: sampling area sekitar widget + heuristik tema.

### Task 2: Logika warna dan setting

- [ ] `WidgetColorSettings`/`WidgetContrastLogic`: normalisasi mode (`auto`/`theme`/`custom`), validasi `#RRGGBB`, pilih hitam/putih berdasarkan luminans dan alpha blend warna latar widget.
- [ ] `AppSettings`: key `widget_text_mode`, `widget_text_color`, `taskbar_widget_text_mode`, `taskbar_widget_text_color`; normalisasi dan default `auto`.
- [ ] Tes unit untuk format hex, mode, pemilihan warna gelap/terang, alpha 30%/100%, fallback.

### Task 3: Sampler dan integrasi widget desktop

- [ ] `WidgetBackgroundSampler`: sampling region layar dengan cache/interval pendek, fallback heuristik, aman terhadap kegagalan capture.
- [ ] `ScheduleWidgetWindow`: terapkan warna teks/ikon berdasarkan mode, update saat opacity/theme/preview, pertahankan error text.
- [ ] `App.xaml.cs`: teruskan opsi warna pada preview desktop/taskbar dan refresh setelah simpan.

### Task 4: Integrasi panel taskbar

- [ ] `TaskbarPanelContentVisual`: gunakan brush teks hasil resolusi mode taskbar, termasuk ikon dan mini/compact/vertical.
- [ ] `TaskbarCountdownPanel`/renderer menerima pengaturan warna taskbar dan memperbarui tanpa recreate host.
- [ ] Dashboard yang dibuka dari taskbar memakai warna taskbar.

### Task 5: UI pengaturan dan lokalisasi

- [ ] Tambah kontrol `Warna teks widget desktop` dan `Warna teks widget taskbar` di kartu Tema dan widget: ComboBox mode, preset/kustom hex, swatch, status validasi.
- [ ] Simpan/muat/batalkan nilai; input tidak valid tidak mengubah settings; live preview.
- [ ] Tambah key ID/EN yang diperlukan dan pastikan `LocalizationSmoke` check-pack tetap pass.

### Task 6: Verifikasi dan rilis

- [ ] Tes unit + `LocalizationSmoke` + `TaskbarPanelLayoutSmoke` + build.
- [ ] Uji visual nyata pada kepekatan 30% dengan latar terang/gelap, widget desktop dan taskbar; screenshot/log.
- [ ] Publish portable, receipt, build installer, update docs/CHANGELOG/VERIFICATION.
