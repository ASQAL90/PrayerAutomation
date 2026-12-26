# Screen Eyedropper and Overlay Responsiveness Plan

> **For agentic workers:** Use checkbox (`- [x]`) tracking and verify each step before claiming completion.

**Goal:** Menambahkan pipet warna layar penuh untuk warna teks dan latar widget desktop/taskbar pada overlay pengaturan warna gabungan, sekaligus menghilangkan duplikasi refresh preview yang membuat respons overlay lambat.

**Architecture:** Snapshot desktop utuh diambil sekali ke memori dengan GDI (`BitBlt` seluruh virtual screen), lalu jendela pemilih borderless per monitor menampilkan salinan beku tersebut dengan crosshair, kaca pembesar, dan kode hex. `MainWindow` menyembunyikan sementara jendela Pengaturan/overlay sebelum capture, memulihkannya setelah pemilihan, dan menerapkan hasil sebagai transaksi draft warna yang sudah ada. Pengujian memakai helper geometri/hex murni dan seam pemilih yang dapat diganti di fixture WPF.

**Tech Stack:** .NET 10 WPF, Win32 GDI/User32 P/Invoke, `DesktopWidgetMonitors`, `LocalizationService`/`LocalizationUi`, smoke test `WidgetLayoutSmoke`.

## Global Constraints

- Tidak menambah dependency NuGet atau polling `LocalizationUi` berkala.
- Snapshot piksel hanya berada di memori proses dan tidak ditulis ke disk.
- Semua nilai warna hasil pipet memakai format `#RRGGBB`; kecerahan kembali 100%.
- Pemilihan sukses pada mode `Otomatis`/`Ikuti tema` otomatis mengubah target terkait ke `Kustom` tanpa mengubah target lain.
- `Pakai warna` memindahkan draft ke form; `Batal`/`X`/`Esc` mengembalikan warna, kepekatan, dan efek ke kondisi sebelum overlay dibuka.
- Kegagalan capture tidak mengubah draft dan menampilkan pesan galat terlokalisasi.
- Semua label, tooltip, petunjuk pemilih, dan galat tersedia dalam bahasa Indonesia dan Inggris; teks doa tidak disentuh.
- Overlay tetap menjadi lapisan sticky di root `MainWindow`, di luar `SettingsScrollViewer`.

---

### Task 1: Logika geometri, piksel, dan hasil pipet

- [x] Tambah `EyedropperLogic` untuk pemetaan titik DIP monitor ke piksel fisik, offset piksel snapshot, format `#RRGGBB` dari byte BGR, dan hasil `Picked`/`Cancelled`/`CaptureFailed`.
- [x] Tambah tes unit pemetaan multi-monitor (koordinat negatif, DPI 125%, batas) dan format hex.
- [x] Daftarkan file logika ke proyek `WidgetLayoutSmoke` untuk pengujian.

### Task 2: Capture desktop dan pemilih layar penuh

- [x] Tambah `DesktopEyedropper` untuk enumerate monitor, capture virtual desktop utuh via GDI ke `BitmapSource` beku di memori, dan fallback monitor tunggal.
- [x] Buat jendela pemilih borderless per monitor dengan snapshot beku, crosshair, kaca pembesar 21x21 piksel, kode hex, petunjuk, klik kiri memilih, `Esc`/klik kanan membatalkan.
- [x] Tangani kegagalan capture tanpa exception yang bocor ke UI dan tanpa mengubah warna.

### Task 3: Integrasi overlay dan transaksi

- [x] Tambah tombol ikon pipet di samping kotak contoh warna (swatch) untuk teks dan latar; tombol tetap aktif pada semua mode warna.
- [x] Sembunyikan sementara `MainWindow`, ambil snapshot, tampilkan pemilih, lalu pulihkan jendela dan overlay; cegah klik ganda selama proses.
- [x] Terapkan hasil pipet ke target yang benar: mode `Kustom`, hex `#RRGGBB`, kecerahan 100%, pembaruan pratinjau dan widget langsung.
- [x] Tampilkan galat capture terlokalisasi di overlay tanpa mengubah draft; pastikan `Batal`/`X` tetap rollback.

### Task 4: Audit dan perbaikan responsivitas overlay

- [x] Ukur baseline biaya edit warna/kepekatan overlay (jumlah rebuild/refresh widget dan waktu UI) sebelum perubahan.
- [x] Hilangkan refresh/rebuild widget berulang per perubahan: gabungkan state preview sebelum apply, deduplikasi update kontrol validasi/warna, cache brush latar uji, dan hindari sampling GDI berulang saat hanya kepekatan berubah bila memungkinkan.
- [x] Tambah/ulang ukur tes yang sama setelah perbaikan dan pastikan UI tetap responsif tanpa polling berkala.

### Task 5: Lokalisasi, tes, dan verifikasi rilis

- [x] Tambah string Indonesia/Inggris dan template bahasa untuk pipet, petunjuk, dan galat.
- [x] Tambah tes interaksi: isolasi target teks/latar, transisi ke `Kustom`, live preview, rollback `Batal`, cancel pemilih, dan kegagalan capture.
- [x] Jalankan `WidgetLayoutSmoke --widget-settings-only`, smoke terkait, pemeriksaan terjemahan, lalu probe UI/tangkapan layar nyata termasuk pipet.
- [x] Build/publish portable x64 final, prune, receipt, installer, pembaruan dokumen/hash, dan pemulihan config/registry/proses pengguna.
