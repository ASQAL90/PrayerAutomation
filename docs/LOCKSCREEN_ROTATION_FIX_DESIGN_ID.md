# Desain Perbaikan Rotasi Foto Masjid 2.9.7 Berbasis Model Windows Terbukti

Status: **Fase 1 dan Fase 2 sudah ada di kode 2.9.8, kecuali rekonsiliasi registry `Creative`; verifikasi visual belum.**
Butir "terbukti" di bawah berasal dari analisis binary resmi `Windows.UI.Immersive.dll`
10.0.22621.1 (sumber `shell\windowsuiimmersive\userinfo\lockscreen.cpp`) dan probe v5
di PC 22631.5984, bukan dari forum. Status keseluruhan tetap
`verification=build-only visual=unverified` sampai ada uji Windows.

## 1. Model Windows yang terbukti dari binary

| Fakta | Bukti |
| --- | --- |
| Pengelola cache = `Windows.UI.Immersive.dll` (API `Windows.System.UserProfile.LockScreen`), bukan LockApp.exe | string namespace + `SetImageFileAsync`/`SetImageStreamAsync`/`GetImageStream` di DLL |
| Slot history ring berhuruf A–G | tabel UTF-16 `L"ABCDEFG"` + loop 7× (validator `fcn.1800da898`) |
| Slot khusus 'O' dan 'P' | validator `letter-0x4F <= 1`; 'O' hardcoded di cabal baca gambar aktif |
| Slot 'O' untuk Spotlight, 'P' untuk gambar kebijakan, 'Z' untuk halaman PIN | 'O' hardcoded di cabal baca gambar aktif; 'P' di `_GetImageForUser` indeks 0x50; 'Z' `mov edx, 0x5a` (`fcn.1800046dc`) |
| Pemilih slot berikutnya: huruf pertama A–G yang belum terpakai | `fcn.1800d9d10` (wcschr terhadap string status) |
| Dua pohon cache: (1) `SystemData\<SID>\ReadOnly\LockScreen_<L>` (SDDL SYSTEM+Admin), (2) `<ProgramData>\Microsoft\Windows\LockScreen_<L>` | `fcn.1800f7670` + tabel NoAccess/ReadOnly; `fcn.1800d9fd4` (`CreateDirectoryW`) |
| Nama varian: `LockScreen___%04u_%04u[_notdimmed][_flipped].jpg` | format string di reader (0x1801294a0) dan penulis `___%4.4u_%4.4u[_flipped].jpg` (`fcn.1800d9ebc`) |
| `_notdimmed` dibuat lazy oleh pembaca (bukan saat Settings membuka) | string `_notdimmed` hanya ada di jalur baca; penulis literal tidak ditemukan |
| Status per-slot di registry `HKLM\...\Authentication\LogonUI\Creative\<SID>` | nilai `OriginalFile`, `ImageId`, `SizeX`, `SizeY`, `CacheFormat`, `GPImagePath` dibangun per huruf (`fcn.1800d69e4`) |
| Alur Spotlight: CDM `IProcessLockScreenEvent` (landscapeImage/portraitImage) → Set-path yang sama | `SetLockScreenCreativeActivity`, `CreativeInMemoryStream`, `UseSpotlightContentId/ImagePath` di Immersive.dll |

## 2. Pemetaan ke bug kontaminasi rotasi 2.9.7

Observasi: 2 dari 8 gambar rotasi menampilkan cache lock screen mode Picture/Spotlight.

Hipotesis yang kini punya mekanisme konkret (urutan kecurigaan):

1. **Pohon cache kedua tidak pernah disentuh.** Aplikasi (dan seluruh pembersihan
   2.9.6) hanya melihat `SystemData\<SID>\ReadOnly`. Jika Windows/LockApp merender
   slot dari `%ProgramData%\Microsoft\Windows\LockScreen_<L>` yang masih berisi
   gambar lama, stream aplikasi cocok masjid tetapi layar menampilkan varian lama.
2. **Registry per-slot menunjuk gambar lama.** `LockScreenImagePath`/`OriginalFile`
   yang belum diperbarui membuat LockApp membaca sumber lama meski stream baru
   tertulis. Cocok dengan kasus "hash stream benar, visual salah".
3. **Varian bernomor basi di slot aktif.** Windows membuat ulang varian per
   resolusi; varian lama yang tidak tertimpa tetap terbaca (temuan hash-vs-re-encode
   2.9.6).

Hipotesis yang **dilemahkan**: "salah pilih resource masjid" — rotasi hanya menulis
resource tertanam; bukti hash URI/stream 2.9.7 tidak menunjuk gambar non-masjid.

## 3. Desain perbaikan (urutan alur Windows)

Setiap langkah **fail-closed** sesuai kebijakan apply 2.9.6: tanpa bukti, transaksi
dilewati dengan alasan spesifik; tidak ada fallback senyap.

### 3.1 Identifikasi kepemilikan slot via registry (pengganti hash JPEG)

- Saat apply gambar sholat/masjid, setelah `SetImageStreamAsync` sukses, baca
  `LogonUI\Creative\<SID>` dan catat (jurnal) nilai `ImageId`/`SizeX`/`SizeY`/mtime
  slot yang baru ditulis. Butuh hak admin untuk baca HKLM — pakai helper elevated
  yang sudah ada (`LockScreenCachePermissionHelper`), bukan proses baru.
- Rotasi hanya lanjut ke foto berikutnya bila identitas slot terkonfirmasi
  berubah sesuai ekspektasi. Bila tidak: **hentikan rotasi** (sesuai rencana lama
  poin 3), pertahankan satu foto masjid statis, laporkan `rotation-stalled reason=...`.

### 3.2 Rekonsiliasi dua pohon saat rotasi

- Perluas enumerasi cache (`LockScreenCacheAccess`) agar mengenali pohon 2
  `%ProgramData%\Microsoft\Windows\LockScreen_*` **hanya untuk pembacaan
  diagnostik** dulu. Jangan menulis ke pohon 2 sebelum probe v5 membuktikan
  perannya.
- Slot A–G **tidak dibersihkan** selama rotasi: itu ring yang ditimpa Windows
  sendiri; menghapusnya hanya memicu pembuatan ulang.

### 3.3 Pembersihan pasca-transaksi (setelah probe v5)

- Hapus varian basi hanya di slot yang identitasnya terbukti milik transaksi
  aplikasi (cocok jurnal 3.1), pada kedua pohon bila keduanya terbukti dipakai.
- Tetap larang menyentuh slot tanpa bukti (foto pengguna bisa berada di sana).
- `_notdimmed` diperlakukan sebagai turunan lazy: jangan dianggap sumber kebenaran;
  boleh dihapus hanya bila slot induknya terbukti.

### 3.4 Tombol darurat "Perbaiki mode layar kunci…" (setelah rotasi stabil)

- Peta langkah `Perbaiki-LockScreen.cmd` ke API terbukti: reset Spotlight lokal =
  perbaiki `LogonUI\Creative\<SID>` + biarkan Windows membangun ulang slot; muat
  ulang LockApp = konsumen, bukan pengelola cache (jangan jadikan langkah utama);
  salin ulang foto Picture = tulis ulang sumber + biarkan ring A–G diperbarui
  Windows.
- Semua langkah tampil per-langkah dengan status sebelum/sesudah dan jalur
  cadangan ber-hash; tidak ada penghapusan seluruh cache.

## 4. Gerbang verifikasi — HASIL EVALUASI (probe v5, 2026-12-13)

Hasil probe v5 tiga mode di PC 22631.5984 (`D:\temp\uji v4\probe-v5\01-picture`,
`02-spotlight`, `03-slideshow`, semua ELEVATED=True, enumerasi active-sid-direct):

| Butir desain | Hasil gerbang | Bukti |
| --- | --- | --- |
| 3.1 identitas via registry `OriginalFile`/`ImageId` | **GAGAL — jalur diubah** | Nama nilai ada di binary tetapi TIDAK dipersist di runtime: `Creative\<SID>` hanya berisi `LockImageFlags`, `LockScreenOptions`, `CreativeId` (kosong), `LandscapeAssetPath`/`PortraitAssetPath` (kosong), `RotatingLockScreen*`; subkey numerik = history creative (`contentId` + `showImageOnSecureLock`), bertambah ±3 per pergantian mode |
| 3.2 rekonsiliasi pohon 2 | **LULUS — disederhanakan** | `machine_tree.slots=0` di ketiga run: pohon `%ProgramData%\Microsoft\Windows\LockScreen_*` tidak terisi; kemungkinan jalur Group Policy (`GPImagePath`). Pembersihan PC ini cukup pohon 1; dukungan pohon 2 tetap sebagai no-op |
| 3.3 pembersihan dua pohon | **LULUS parsial** | `dikenal=-` di semua berkas: residu masjid tidak ada di slot saat ini. Slot terisi aset pengguna/Spotlight (B master 1920x1200; F master 5120x2880; O,Z `_notdimmed` 1920x1200). Prinsip fail-closed tetap |
| 3.4 tombol darurat | **MENUNGGU** | Flag mode terbaca benar per run (`mode_tebakan` cocok dengan mode yang diset); penulisan slot terjadi hanya pada event tertentu — pergantian mode SAJA tidak menulis ulang slot |

**Penyesuaian desain akibat gerbang 3.1**: identitas kepemilikan slot tidak bisa
mengandalkan `OriginalFile`/`ImageId` di build ini. Strategi pengganti (tetap
fail-closed): (a) jurnal mtime + hash pada saat transaksi (sudah ada di aplikasi),
(b) korelasi `contentId` history creative untuk aset Spotlight, (c) hash untuk
berkas byte-identik. Thumbnail persegi (`___0108_0108.jpg` dst.) dan
`_notdimmed` dikenali sebagai varian wajar.

**Slot runtime terkonfirmasi**: A,B,C,D,E,F,G,O,Z (tanpa P); B dan F berisi
varian identik (perilaku ring); enumerasi `ReadOnly` berhasil tanpa admin via
path SID aktif.

Tanpa bukti tersebut, implementasi ditunda dan status tetap
`verification=file-only visual=unverified` seperti catatan QC 2.9.7.

## 5. Catatan implementasi 2.9.8 — Fase 1 (karantina dan dialog)

Fase 1 tidak mengubah jalur rotasi. Perubahan yang sudah masuk kode:

| Butir | Keadaan |
| --- | --- |
| Karantina satu folder `HistoryQuarantine` | Ditulis; kompatibel membaca folder lama `HistoryQuarantine-*` |
| Pemindahan berkas, bukan salinan | Ditulis; tiap berkas diverifikasi ulang tepat sebelum dipindah, master terakhir, rollback bila gagal |
| Batas 48 jam + 200 MB, terlama dulu | Ditulis; dijalankan di akhir setiap pembersihan dan saat startup |
| Nama entri karantina | Akhiran `DateTime.Now` hanya untuk entri yang namanya sudah ada; folder induk tetap `HistoryQuarantine` |
| Dialog 10 sel tetap A–G, O, P, Z | Ditulis; sel kosong tetap tampil, tanpa resize, tanpa scrollbar, isi diperkecil bila layar sempit |
| Slot P read-only dari pohon Local System | Ditulis; hanya baca, alasan ditampilkan bila pohon tak terbaca |
| Banner kebijakan + slot tak dikenal | Ditulis; `LockScreen_Q` dan seterusnya hanya disebut namanya |
| Penanda slot aktif | Ditulis; slot A–G dicocokkan dengan hash `RenderedHash`/`SourceHash` gambar yang dipakai Windows, duplikat diselesaikan dengan mtime terbaru, dan selisihnya dilaporkan apa adanya |
| Tombol Muat ulang dan Batal | Ditulis; muat ulang membaca ulang slot tanpa menutup dialog dan mempertahankan pilihan; Batal, Esc, Alt+F4 menutup dialog |
| Penyegaran jendela | Ukuran penyimpanan dan ringkasan diagnostik diukur ulang saat jendela dibuka dari systray |

## 6. Catatan implementasi 2.9.8 — Fase 2 awal (lease rotasi)

Bagian ini hanya menutup sumber kontaminasi yang bisa dibuktikan dari kode: varian
lama di slot yang dipakai ulang Windows.

- `ShowExpiryMosqueAsync` mencatat mtime master tiap slot sebelum setter dijalankan.
- Setelah stream terverifikasi, `DetectMosqueCacheSlots` menentukan slot yang
  repaint: master berubah setelah berkas masjid dibuat, atau isinya byte-identik
  dengan masjid, atau lolos `MatchesReencodedImage`. Daftar slot disimpan di jurnal
  (`MosqueCacheSlots`).
- `RefreshMosqueVariants` menulis ulang varian ukuran layar di slot yang terbukti
  dengan hasil encode foto masjid. Slot tanpa bukti tidak disentuh.
- Bila cache bisa dibaca tetapi tidak ada slot yang terbukti repaint, rotasi berhenti
  (`mosque-rotation-stopped reason=cache-unproven`) dan foto masjid terakhir
  dipertahankan. Cache yang sama sekali tidak terbaca (`null`) tidak dianggap bukti
  negatif, jadi build uji terisolasi tetap berjalan seperti sebelumnya.

Belum ditutup di Fase 2 dan masih menunggu bukti Windows: rekonsiliasi registry
`Creative` untuk aset Spotlight. Nilainya tidak dipersist pada build 22631.5984
(`OriginalFile`/`ImageId` kosong di probe v5), jadi tidak ada yang bisa direkonsiliasi
tanpa mengarang data.

## 7. Catatan implementasi 2.9.8 — Fase 2 lanjutan

| Butir | Keadaan |
| --- | --- |
| Pembersihan pasca-restore lintas slot | Ditulis; `ReconcileVariantsForMaster` hanya menyentuh slot yang master-nya cocok hash gambar yang dipulihkan, lalu meng-encode ulang varian yang lebih tua dari master slot itu. Tidak ada penghapusan berkas |
| Pohon cache kedua | Baca dan hitungan diagnostik ditulis; aplikasi tidak menulis ke pohon mesin dan tidak meminta izin tambahan |
| Rekonsiliasi registry `Creative` | Tidak diimplementasikan; nilai `OriginalFile`/`ImageId` tidak dipersist pada build yang diuji |
| Tombol darurat "Perbaiki mode layar kunci…" | Ditulis sebagai `LockScreenModeRepair` + `LockScreenModeRepairWindow`; langkah per mode mengikuti jalur transaksi yang sudah dipakai |
| Picture | Salinan baru ber-hash lewat `SetImageAsync`, lalu path dan hash gambar aktif diverifikasi. Berkas asli tidak diubah |
| Slideshow | `LockAppProcessGuard` memeriksa sesi konsol, desktop `Default`, path `SystemApps\Microsoft.LockApp_cw5n1h2txyewy\LockApp.exe`, jumlah proses, dan identitas proses sebelum `TerminateProcess`. Satu proses saja |
| Spotlight | `SpotlightSettingsReset` memindahkan hanya `settings.dat`, `settings.dat.LOG1`, `settings.dat.LOG2`, `roaming.lock`, dengan manifest SHA-256, rollback, dan guard mode sebelum setiap pemindahan |
| Gerbang keselamatan | Status dibaca lebih dulu; langkah mutasi diblokir saat jurnal pemulihan belum selesai; tindakan ditolak bila kebijakan organisasi terdeteksi atau mode tidak sesuai |

Smoke test yang bisa dijalankan tanpa Windows: reset state Spotlight (berhasil,
rollback saat guard berubah, menolak berkas asing), rekonsiliasi varian pasca-restore,
dan penghentian rotasi saat cache terbaca tetapi tidak ada slot yang terbukti
(`cache-unproven`). `sandbox` tidak dapat menjalankan WPF, WinRT, atau P/Invoke, jadi
status keseluruhan tetap `verification=build-only visual=unverified`.
