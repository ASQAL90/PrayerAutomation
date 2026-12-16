# Verifikasi Portable C# WPF + Rust

### Build lokal 2.9.0 — 7–8 Desember 2026

- Basis: worktree `lockscreen-accuracy-290`, branch `feat/offline-accuracy-290`, commit `faed53fc711dc03758e50fa21b9dd83598a20621` dengan perubahan 2.8.4 yang belum di-commit. Versi dinaikkan dari 2.8.4 ke 2.9.0.
- Skema dataset global menerima 14 kolom dan Indonesia 16 kolom; kolom terakhir adalah `timezone_id` opsional. Baris 6/7, 13, dan 15 kolom tetap dibaca.
- `LocationDefaults` memakai `timezone_id` dataset sebagai cadangan hanya ketika pencarian poligon GeoTimeZone gagal. Pilihan kota memakai zona baris dataset lebih dulu karena zona itu dihitung dengan lookup poligon yang sama saat dataset dibangun, sehingga kota utama tetap akurat tanpa paket opsional.
- `tools/geonames/TimezoneEnricher` ditambahkan dan dipanggil pada workflow Release sebelum publish. Alat ini memakai GeoTimeZone 7 untuk menghitung ulang zona kota; app masih membawa GeoTimeZone 7 sebagai dependensi runtime.
- Label UI menjadi **Paket akurasi lokasi & zona waktu global (opsional)** dan **Unduh paket akurasi global**; klaim `±20 MB` dihapus.
- Diverifikasi statis pada tahap awal: `python3 -m py_compile` untuk builder dataset, JSON manifest, `xmllint --noout` untuk csproj/XAML, dan parse YAML untuk workflow CI/Release. Build lokal kemudian dijalankan lewat proot Debian (lihat bagian **Build lokal 2.9.0 di proot Debian** di bawah).
- CI hanya membangun `TimezoneEnricher`; pengayaan sebenarnya dijalankan pada workflow Release, dan `--check` dipakai manual pada dataset yang sudah diperkaya sebelum rilis. Dataset 13/15 kolom yang di-commit sengaja tidak di-`--check` di CI agar CI tetap cepat dan tidak menggandakan pekerjaan Release.
- Build lokal x64/x86, enrichment dataset, installer, dan smoke test non-WPF yang dapat dijalankan di Linux tercatat di bagian proot Debian di bawah. Uji WPF, UAC/pipe nyata, dan uji visual LockApp tetap belum dijalankan.
- Catatan ukuran: GeoTimeZone beserta resource `GeoTimeZoneData.zip` masih dibundel. Installer universal 2.9.0 hasil build lokal berukuran 103.531.124 byte; pemisahan data dan proyeksi WinRT tertanam belum diimplementasikan.

### Perbaikan UI/lock screen 2.9.0 — 8 Desember 2026

- Pesan validasi numerik dipindahkan ke `Popup` overlay di `MainWindow.xaml`; `NumericInputBehavior` sekarang menerima `Popup` opsional dan membuka/menutupnya tanpa mengubah layout. Karakter/paste yang ditolak menampilkan peringatan tanpa menandai nilai yang sudah ada sebagai invalid.
- `ReminderMinutesBox`, `LockScreenDurationBox`, dan `ReminderRepeatCountBox` memakai `MinWidth`/kolom `Auto` sehingga isi tidak terpotong sebelum dropdown dibuka.
- Helper izin cache kini memakai satu instance `NamedPipeServerStream` yang tetap hidup antar-permintaan dan menjawab `ping`. Ini menghilangkan penyebab helper berhenti setelah pemeriksaan koneksi singkat pada 2.8.4.
- `PrepareLockScreenPermissionAsync` hanya meminta elevasi saat helper belum pernah disetujui. Setelah persetujuan, refresh/restore hanya melakukan `ping` tanpa elevasi; kegagalan `ping` tidak menonaktifkan `LockScreenEnabled` atau menampilkan pesan izin hilang.
- `LockScreenTestNow_Click` mencoba `LockWorkStation` beberapa kali setelah UAC ditutup.
- Diverifikasi statis: `xmllint --noout` untuk `MainWindow.xaml`, keseimbangan brace/paren untuk file C# yang diubah, dan `git diff --check`. Belum dijalankan: build WPF, `WidgetLayoutSmoke`/`NumericInputSmoke`, UAC/pipe nyata, dan uji visual lock screen.

Perintah verifikasi yang harus dijalankan di Windows/CI:

```powershell
# 1. Isi/validasi timezone_id pada dataset rilis (--check tidak menulis berkas).
dotnet run --project tools/geonames/TimezoneEnricher/TimezoneEnricher.csproj -c Release -- `
  src/PrayerAutomation.UI/Data/geonames/cities500.tsv.gz `
  src/PrayerAutomation.UI/Data/geonames/indonesia.tsv.gz --check

# 2. Build aplikasi dan smoke test yang menyentuh perubahan ini.
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64 -p:RustTarget=x86_64-pc-windows-msvc
dotnet run --project tests/OfflineGeocoderSmoke/OfflineGeocoderSmoke.csproj -c Release
dotnet run --project tests/LocationDefaultsSmoke/LocationDefaultsSmoke.csproj -c Release
dotnet run --project tests/WidgetLayoutSmoke/WidgetLayoutSmoke.csproj -c Release
```

Setelah build, ulangi pemeriksaan visual pada Windows: pilih kota tanpa jaringan, bandingkan dengan koordinat manual, lalu uji unduh/batal paket serta tampilan LockApp. Jangan menyebut hasil itu lulus sebelum dijalankan.

### Build lokal 2.9.0 di proot Debian — 8 Desember 2026

- Toolchain: proot Debian dengan .NET SDK 10.0.404 (`/opt/dotnet`), Rust 1.100 (`/opt/cargo`), target `x86_64-pc-windows-gnu` dan `i686-pc-windows-gnu`, MinGW, dan NSIS 3.11. Output build di `~/AyoJamaah-build-accuracy-290`; tidak ada artefak yang ditulis ke repo.
- Build pertama menemukan galat kode nyata: `LocationDefaults.cs` memakai `IOException` tanpa `using System.IO;`, sehingga proyek `_wpftmp` WPF gagal dengan `CS0103`. `using System.IO;` ditambahkan; publish x64 dan x86 kemudian selesai tanpa error.
- Publish self-contained Release x64/x86 memakai `EnableWindowsTargeting=true`, `-m:1`, `BuildInParallel=false`, `UseSharedCompilation=false`, dan server MSBuild dimatikan. `AyoJamaah.dll` ber-versi `2.9.0.0`; `GeoTimeZone` tetap `7.0.0`; PE `AyoJamaah.exe`/`prayer_core.dll` terverifikasi x64 (`0x8664`) dan x86 (`0x14c`).
- Enrichment dijalankan pada **salinan** dataset, bukan file yang di-commit: 237.330 baris global (14 kolom) dan 257.738 baris Indonesia (16 kolom), `timezoneFailed=0`. Salinan diperkaya ditempatkan di kedua payload; dataset repo tetap 13/15 kolom.
- `prune_publish.py` menghapus 15 file per arsitektur (PDB, debugger, assembly desainer): x64 196,2 → 177,69 MiB, x86 187,52 → 169,95 MiB. Receipt pasca-prune: x64 241 file, x86 240 file, keduanya `PASS`.
- Installer universal: `AyoJamaah.Setup-2.9.0.exe`, 103.531.124 byte, SHA256 `ad64ff2a9e7cafdc6af192144cf84ac5170a8f00473cfd156b50364d089c9819`; `--check-only` PASS (241/240 file, 12 shared). Hash `AyoJamaah.dll`: x64 `8bbe47bf48ec7bee749a14162025b928687ccd74b5038f504ecb5ed8c0be40a8`, x86 `3e878d499489e278d331bbcbdea935686b73a326330554434abc30798a8f051f` (sama dengan receipt).
- ZIP portable: x64 97.562.907 byte/241 file, SHA256 `c8c2b962f52da16b86e75722536db58f7b7ffd9198e7704da42c03a79d677422`; x86 93.807.862 byte/240 file, SHA256 `31f4d3d6c22ef9c8a5b199113c954f4b03e563a12ca26b786df6a9ec010d2d1d`. Keduanya lolos `unzip -t`.
- `cargo test --workspace --release --locked`: 14 passed, 0 failed; `cargo fmt --all --check` bersih. Rust core tidak berubah pada 2.9.0.
- Smoke test non-WPF di Linux: `OfflineGeocoderSmoke` PASS (termasuk `timezone_id` 14/16 kolom), `LocationDefaultsSmoke` PASS, `CalendarSmoke` PASS memakai `libprayer_core.so` hasil build host, `LockScreenPolicySmoke` PASS, `LocationDetectionSmoke` PASS, `MapPickerSmoke` PASS, dan `UpdateLogicSmoke` PASS.
- `UpdateLogicSmoke` sebelumnya mengunci `<Version>2.6.0</Version>`; assertion diubah agar membaca versi dari csproj, sesuai aturan satu sumber versi.
- Belum dijalankan: smoke WPF (`WidgetLayoutSmoke`, `NumericInputSmoke`, `LockScreenBackendSmoke`, `LockScreenDeadlineSmoke`, `UnsavedChangesSmoke`), UAC/pipe nyata, kunci layar otomatis setelah persetujuan, repaint LockApp, mixed-DPI, serta install/upgrade/uninstall di Windows.

### Perbaikan hasil uji PC 2.9.0 — 8 Desember 2026

- Log pengguna `/storage/emulated/0/Develop/prayer_automation.log` memuat 1.227 kegagalan `lock-screen.cache-permission-server-listen` berupa `IOException: The parameter is incorrect`, lalu `lock-screen.permission-startup` karena helper tidak siap. Gejala yang menyertainya: uji satu menit tidak mengunci layar, restore/exit membeku, UAC berulang, dan tiga PID `AyoJamaah.exe`.
- Akar masalah: `NamedPipeServerStreamAcl.Create` menerima `PipeAccessRights.ReadWrite` sebagai `additionalAccessRights`. .NET meng-OR nilai itu ke `dwOpenMode` `CreateNamedPipe`; bit atribut/extended-attribute yang ikut terbawa membuat Windows mengembalikan `ERROR_INVALID_PARAMETER`. Pembuatan pipe sekarang memakai parameter default lewat `CreateServerPipe`.
- Retry listen dibatasi tiga kali. Klien memantau proses helper, gagal cepat bila proses keluar, tidak memulai helper kedua selama proses sebelumnya hidup, dan tidak membuka elevasi baru untuk `grant` setelah persetujuan.
- `RepairDerivedCache` di backend dijalankan dengan `Task.Run` agar tungguan ACL/pipe tidak membekukan dispatcher. Ini menangani tombol uji/pemulihan/Keluar yang tidak responsif.
- Overlay validasi memakai `StaysOpen=False` dan menutup pada `LostFocus`. Perbaikan lanjutan memasang handler pada `ScrollViewer` yang sebenarnya, memakai perubahan `HorizontalOffset` untuk memposisikan ulang overlay agar tetap di field, dan menutupnya bila field keluar viewport. Border/tooltip tetap menunjukkan invalid; nilai tidak diubah.
- Regression test: `LockScreenPermissionPipeSmoke` membuat pipe produksi dan menghubungkan klien nyata (Windows); `NumericInputSmoke` memeriksa tutup pada LostFocus, buka kembali pada GotFocus, dan jalur dismiss untuk scroll. `AppLoggerShim` ditambah `WriteInfo` agar helper ikut terkompilasi di smoke backend.
- Build ulang x64/x86 selesai tanpa error. `LockScreenBackendSmoke`, `LockScreenDeadlineSmoke`, `LockScreenWorkflowSmoke`, `WidgetLayoutSmoke`, dan `UnsavedChangesSmoke` berhasil **dikompilasi**; binary WPF/pipe belum dijalankan di Linux.
- Payload diprune dan receipt PASS (x64 241 file, x86 240 file). Hash `AyoJamaah.dll`: x64 `c26870d98a4dbf193719644914a24767bb4c6c631a953d924b48124ea4986510`, x86 `a764c21e8c20ae724140b2548b6b2bb6df0c1b8d120c2bf7f1b34e42efa167c7`.
- Installer pengganti: `AyoJamaah.Setup-2.9.0.exe`, 103.535.641 byte, SHA256 `8a0f108a7d9b1e53da75f22042cddacfac73e1b73f263bf96fe436533cebec31`; `--check-only` PASS.
- ZIP portable pengganti: x64 97.563.647 byte, SHA256 `1afd02d06931aef5c12ed4f1b2aee05f4107287a52a434ae2082e9248b4b1acb`; x86 93.808.660 byte, SHA256 `b985244ca65c4931c32d408655d414f07082a254f56b7034a730bc7ec345695a`. Keduanya lolos `unzip -t` dan hash salinan di `/storage/emulated/0/Develop/AyoJamaah-build-accuracy-290` cocok.
- Yang masih harus dibuktikan di PC: satu kali UAC, layar benar-benar terkunci setelah uji, restore tanpa pesan izin palsu, satu helper per sesi, tombol Keluar responsif, dan overlay yang menutup saat klik luar/scroll. Jangan menyebut gejala PC selesai sebelum langkah tersebut dijalankan.

### Kandidat repaint dan payload code-only — 8 Desember 2026

- Setelah commit `33c37cd`, pekerjaan dilanjutkan pada branch `feat/lockscreen-repaint-payload-291`. Pemulihan lock screen menjalankan `CompleteRecovery` sebelum `RestoreAsync` native, lalu membuat salinan dengan nama file baru untuk `TrySetLockScreenImageAsync`, dan mode asal ditulis kembali. Dokumentasi Microsoft memang menyebut penggantian berulang membutuhkan nama berbeda. Jurnal menyimpan identitas file baru agar kegagalan tetap retryable. Ini masih kandidat repaint, bukan bukti visual.
- `OfflineReverseGeocoder.FindBundledTimeZoneId` dipakai pada peta, koordinat manual, GPS, jaringan, first-run, dan saran kota. Fallback tidak lagi bergantung pada cache v2 lama yang tidak memiliki `timezone_id`. Status cache membedakan data lokasi saja dan paket akurasi lengkap dengan poligon.
- `OfflineDataDownloadService` menerima manifest v2 dan v3; v3 mewajibkan arsip poligon, sedangkan v2 tetap memakai data lokasi tanpa poligon. Manifest dibaca dari URL release `data-v3`. Release itu sudah dibuat sebagai **prerelease** dengan lima aset; `data-v2` tetap ada dan **Latest kembali ke `v2.7.1`**.
- `LockScreenWorkflowSmoke` mencatat urutan `cache-restore → restore → cleanup` untuk Picture/Spotlight/Slideshow dan menguji kegagalan cache yang menahan jurnal sebelum native restore, lalu retry berhasil. Build UI dan `LockScreenWorkflowSmoke` berhasil; `LockScreenPolicySmoke` PASS.
- `src/GeoTimeZone` adalah project code-only dari source 7.0.0 pada pin `4d6c52d7…`, hanya tanpa `EmbeddedResource`. `GeoTimeZoneDataService` memverifikasi resource resmi dan memanggil `Initialize(Stream)` sebelum lookup. `OfflineDataDownloadService` berpindah ke `data-v3` dan mewajibkan arsip poligon.
- `TimezoneEnricher --export-data` mengekspor resource resmi (26.348.089 byte, hash `ff2d8a18…`). `tools/geonames/build_offline_accuracy_pack.py` membentuk empat aset data-v3 (38.502.895 byte); manifest hasilnya identik dengan `data/offline-data-manifest-v3.json`.
- `LocationDefaultsSmoke` PASS tanpa paket (fallback dataset, tidak ada inisialisasi embedded) dan dengan `GEOTIMEZONE_TEST_DATA` (inisialisasi arsip eksternal serta hasil batas `America/Phoenix`). `UpdateLogicSmoke`, `OfflineGeocoderSmoke`, `CalendarSmoke`, `LockScreenPolicySmoke`, `LocationDetectionSmoke`, dan `MapPickerSmoke` PASS; `LockScreenWorkflowSmoke` dan `WidgetLayoutSmoke` berhasil dikompilasi.
- `GeoTimeZone.dll` turun dari 26.388.480 byte menjadi **39.424 byte**. Payload pasca-prune: x64 **152,57 MiB** (sebelumnya 177,69 MiB), x86 **144,83 MiB** (sebelumnya 169,95 MiB). `prune_publish.py` juga menolak `GeoTimeZoneData.zip` di payload default.
- Artefak lokal terbaru: installer 77.007.043 byte, SHA256 `98b45120510e6f20c27b4c4d3dd07c012df5edd8ef08a6ddedbee3ea5848ad44`; ZIP x64 71.241.727 byte, SHA256 `4aaed045efd5047e726f3160d95b5630295ef9c83655f569da6135d10837f514`; ZIP x86 67.486.792 byte, SHA256 `96394f8f247106711281820fbafd81b8188c39d0d72ccebe6ce4375f73d574fe`. Receipt dan `--check-only` PASS (241/240 file); ZIP lolos CRC dan hash salinan folder bersama cocok. Hash `AyoJamaah.dll`: x64 `1733d63a8dd449c60820f2b4d9d625d618e545922a42d39e90c4b489a3f08272`, x86 `1f7bfb7ff4c185c924cdf15a57b2faa7a00c8e39cc58d9229ff9c20a210abcdd`.
- Percobaan `CsWinRTEmbedded` berhenti dengan `Exec format error` karena `cswinrt.exe` adalah executable Windows. Konfigurasi dikembalikan agar build lokal tetap berjalan; embedded projection harus dibangun dan diuji di Windows/CI. Lihat bagian **Eksperimen proyeksi embedded** di bawah.
- Yang belum dibuktikan: repaint LockApp pada sesi terkunci yang sama, biaya validasi poligon saat startup, dan embedded projection WinRT. `data-v3` sudah diterbitkan sebagai prerelease terpisah.

### Perbaikan lanjutan uji PC 2.9.0 — 8 Desember 2026 (log kedua)

- Log kedua memuat 11 kegagalan `InvalidOperationException: Timeouts are not supported on this stream.` pada `LockScreenCachePermissionClient.PingServer`. Pipe sudah berhasil dibuat dan klien sudah terhubung, tetapi setter `ReadTimeout`/`WriteTimeout` selalu gagal karena `PipeStream` tidak mengimplementasikan properti timeout. Setter tersebut dihapus; pertukaran `ping` dipisahkan ke `ExchangePing` agar dapat diuji.
- `LockScreenPermissionPipeSmoke` sekarang menjalankan `ExchangePing` produksi melawan jawaban server nyata, bukan hanya membuka koneksi. Test ini gagal pada kode yang masih memasang timeout stream.
- Keluhan overlay yang masih bergerak menunjukkan handler lama terpasang pada `TextBox`. `ScrollViewer.ScrollChanged` menggelembung ke atas, sehingga handler pada anak tidak pernah dipanggil. Handler kini dipasang pada `ScrollViewer` ancestor saat `Loaded`; overlay diposisikan ulang dengan perubahan `HorizontalOffset` yang dikembalikan ke nilai semula dan ditutup bila field keluar viewport.
- `RefreshLockScreenSchedulerAsync` dan `PrepareLockScreenPermissionAsync` memeriksa `_isShuttingDown` untuk mencegah `ObjectDisposedException` saat aplikasi keluar.
- Build lanjutan x64/x86 selesai tanpa error; `LockScreenBackendSmoke` dan `WidgetLayoutSmoke` berhasil dikompilasi. Hash `AyoJamaah.dll`: x64 `56cc2f4c9be0c02fa05553756d022f22e682f9cfbc154624cdc8aad821a16182`, x86 `b1e654b610c21ca4358f057ba1459566ed0c52742483447d78e36f78a07736da`.
- Artefak lanjutan: installer 103.513.671 byte, SHA256 `ddb4c7441e41c19ee17158aba931b0a4c2c1151a4edfce37d01feb181d5958ae`; ZIP x64 97.564.057 byte, SHA256 `98e89f31b38146a8de9f83da83b186af58388d16cedfc4659fe8da26a8094eed`; ZIP x86 93.809.039 byte, SHA256 `ce98146419fe4b7c16ad60e0750c90983ded3c11676d854380f17bcb805ae216`. Receipt/`--check-only` PASS (241/240 file), ZIP lolos CRC, dan salinan di `/storage/emulated/0/Develop/AyoJamaah-build-accuracy-290` cocok.
- Konfirmasi pengguna pada build tersebut: **UAC hanya muncul sekali** saat persetujuan pertama atau saat aplikasi dibuka kembali setelah close/reboot; **overlay validasi tetap di lokasi field** dan tidak ikut bergulir saat scroll. Ini adalah hasil uji PC pengguna, bukan eksekusi smoke otomatis di Termux.
- Sisa pekerjaan yang disepakati: repaint LockApp saat pemulihan dan pengurangan ukuran payload sesuai rencana. Keduanya dikerjakan sebagai fase berikutnya dan belum diklaim selesai.

### Eksperimen proyeksi embedded — 9 Desember 2026

- Workflow manual `.github/workflows/embedded-build.yml` sudah berjalan di Windows. Enam percobaan terakhir: `48226943355`, `48228408945`, `48229274179`, `48232803055`, `48233485181`, `48234186578`. Tidak ada yang mencapai publish penuh.
- `48233485181` gagal di proyek `_wpftmp` dengan `CS0122` untuk `IUser`, `IUserWatcher`, `IStorageLibraryChangeTracker`, dan sejenisnya, lalu `CS0246 IUserAgeRange`.
- `5284615` memangkas `CsWinRTIncludes` ke closure yang dipakai aplikasi. `48234186578` lolos error tipe hilang, tetapi gagal dengan `CS0029`/`CS0121` karena `WinRT.Runtime` ganda: targeting pack `Microsoft.Windows.SDK.NET.Ref` ditambahkan `ResolveTargetingPackAssets` setelah pembersihan paket CsWinRT.
- Target `CsWinRTEmbeddedDropSdkProjection` menghapus kedua assembly SDK dari `@(Reference)` sebelum `ResolveAssemblyReferences`; semantik penghapusan item sudah diuji dengan proyek MSBuild kecil, tetapi target belum dijalankan di CI.
- Simulasi lokal di proot Debian memakai sumber proyeksi hasil generate dari artifact CI dan `IncludeWindowsSDKRefFrameworkReferences=false`. Proyeksi hasil generate tidak dapat dikompilasi sendiri: `Windows.Storage.cs` merujuk `IStorageFolder`, `StorageFolder`, `StorageProvider`, `IStreamedFileDataRequest`, `StreamedFileFailureMode`, dan `Windows.System.User`; `Windows.System.UserProfile.cs` merujuk `Windows.System.User` dan `Windows.Globalization`; `Windows.Foundation.Metadata.cs` merujuk `Windows.Foundation.FoundationContract`; `Windows.UI.cs` merujuk `Color`, `IColors`, dan `IColorHelper`. Daftar include pra-pemangkasan pun tidak menutup tipe-tipe ini.
- Keputusan: eksperimen **diparkir** untuk 2.9.0. Payload rilis tetap memakai proyeksi SDK (installer terkompresi sekitar 77 MB). Target MSBuild, filter generic instantiation, dan `prune_publish.py --embedded` tetap disimpan tetapi inert kecuali `CsWinRTEmbedded=true`. Rincian dan prasyarat lanjutan ada di `docs/EMBEDDED_PROJECTION_ID.md`.

### Audit alur unduhan paket offline — 9 Desember 2026

- Audit statis menemukan tiga masalah pada alur checkbox/tombol: `UpdateOfflineDataControls()` tidak memeriksa unduhan yang sedang berjalan sehingga pemeriksaan manifest startup yang selesai belakangan bisa mengaktifkan kembali checkbox; `HttpClient` default memakai batas waktu 100 detik untuk arsip poligon 26 MB; dan beberapa jalur gagal (hash salah, validasi poligon, nama berkas tidak aman) meninggalkan folder `.stage`/`.partial`.
- Perbaikan: `UpdateOfflineDataControls()` mengunci checkbox dan mempertahankan tombol batal selama `_offlineDataDownloadCancellation` aktif; klien unduhan memakai batas waktu 30 menit; setiap kegagalan verifikasi membersihkan folder sementara. Perubahan ada di commit `2fcdb7a`.
- Harness di luar repo (net10.0, proot Debian) menautkan sumber produksi `OfflineDataDownloadService`, `GeoTimeZoneDataService`, `OfflineReverseGeocoder`, `IndonesiaBoundary`, `UpdateManifest`, `UpdateVersion`, dan `AppDateTimeFormat`, lalu memakai handler HTTP palsu serta `GeoTimeZoneData.zip` resmi (26.348.089 byte, hash `ff2d8a18…`). **29 assertion PASS**:
  - unduhan lengkap menghasilkan `installed.json` `dataset_version: 3`, snapshot `2026-11-22`, pesan status lengkap, dan cache terbaca ulang dengan poligon aktif;
  - hash salah ditolak, tidak ada metadata terpasang, dan `.stage`/`.partial` dibersihkan;
  - tanpa paket unduhan langsung ditawarkan tanpa memanggil jaringan; paket lengkap dengan snapshot sama tidak menawarkan unduhan; snapshot lebih baru dan dataset versi 2 menawarkannya;
  - cache v3 di folder `v2` dimigrasikan ke `pack`, lalu `v2` dihapus setelah aktivasi unduhan berikutnya;
  - manifest dengan nama traversal ditolak sebelum ada unduhan; pembatalan diteruskan sebagai `OperationCanceledException` tanpa sisa folder.
- Batas uji ini: harness menjalankan logika layanan, bukan event click WPF, status visual checkbox, atau tampilan progres. Uji klik nyata tetap harus dilakukan di Windows. Assertion sumber di `AdditionalReminderSmoke` tetap hanya memeriksa keberadaan literal gating dan sudah berhasil dikompilasi.
- Catatan pembaruan: bila proses sudah menginisialisasi GeoTimeZone dari paket lama, lookup poligon memakai arsip lama sampai aplikasi dimulai ulang; data lokasi dan nama kota langsung dimuat. Instalasi pertama tidak terkena karena inisialisasi dilakukan dari paket baru. Ini perlu diamati pada uji PC jalur pembaruan.

### Build final 2.9.0 — 9 Desember 2026

- Basis source: commit `2fcdb7a` pada branch `feat/lockscreen-repaint-payload-291` (payload binary tidak terpengaruh perubahan dokumentasi yang belum di-commit). Build di proot Debian dengan .NET SDK 10.0.404, NSIS 3.11, dan flag `SelfContained=true`, `EnableWindowsTargeting=true`, `CsWinRTGenerateProjection=false`, `-m:1`, `UseSharedCompilation=false`.
- Percobaan pertama rebuild gagal dengan `ThreadStateException: Unable to set thread priority` di MSBuild proot. Build berhasil setelah proses build dibersihkan dan `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `MSBUILDDISABLENODEREUSE=1`, serta `DOTNET_gcServer=0` ditambahkan; tidak ada perubahan kode yang diperlukan.
- Enrichment dijalankan pada salinan dataset di payload, bukan file repo: global **237.330** baris (14 kolom) dan Indonesia **257.738** baris (16 kolom); total 495.068 baris `timezoneUpdated`, `timezoneFailed=0`.
- `prune_publish.py` PASS: x64 171,11 → **152,58 MiB** (16 file dihapus), x86 162,43 → **144,83 MiB** (16 file). `GeoTimeZoneData.zip` dan `Microsoft.Windows.SDK.NET.dll` tetap ada di payload SDK ini (embedded diparkir), tetapi arsip poligon bukan bagian payload default.
- Receipt PASS: x64 **241** file, x86 **240** file, 12 shared. Hash `AyoJamaah.dll`: x64 `d7a2e68e6b765ce51672acdb57cd23f6cc6a99b4f61d242eecaabb8870742eb8`, x86 `5a7a6a9392a77d77928443cb9098885e6fce779a267b6a742a230811fe86f632`.
- Installer universal: `AyoJamaah.Setup-2.9.0.exe`, **76.982.941 byte**, SHA256 `e7a9c625a8ca377709623491e911412aff3e4277a1f9c7b591d445a755b900f7`. `--check-only` PASS (241/240 file, 12 shared, versi 2.9.0).
- ZIP portable: x64 **71.057.641 byte**, SHA256 `5b9aab6c57a96f7ef10f0954e9dc284aedc1aa375f0f7bb89514e0145489c6fe`; x86 **67.345.945 byte**, SHA256 `0ebf567edab6fdc3468aae39a0d38e74ac6c23ba0273f8ba1bc24ef6cc885005`. Keduanya lolos `unzip -t` (CRC bersih).
- PE payload terverifikasi: `AyoJamaah.exe` dan `prayer_core.dll` x64 `0x8664`, x86 `0x14c`. `AyoJamaah.dll` ber-versi `2.9.0.0`.
- `tests/AdditionalReminderSmoke` (termasuk dua assertion baru untuk penguncian checkbox selama unduhan) berhasil **dikompilasi** di proot; eksekusinya tetap memerlukan Windows karena target `net10.0-windows`.
- Yang masih harus dibuktikan di PC pengguna: unduhan paket v3 mendarat di `offline-data\pack` dengan `installed.json` `dataset_version: 3`, `v2` lama dihapus, status menyebut paket lengkap, checkbox/tombol terkunci setelah restart, dropdown lokasi tidak terbuka lagi setelah pin peta, dan UAC hanya sekali. Repaint LockApp pada sesi terkunci yang sama tetap tidak terbukti.

### Perbaikan akhir uji PC 2.9.0 — 9 Desember 2026

- Basis source: branch `feat/lockscreen-repaint-payload-291` pada commit `6c89d71`, ditambah perbaikan yang belum di-commit: status paket versi-only, gating checkbox/tombol unduh, guard hasil pemeriksaan manifest startup yang selesai belakangan, prefiks gambar sementara untuk salinan repaint, fallback Picture→Spotlight, dan uninstaller yang menghapus folder paket offline.
- Harness Linux (proot Debian, net10.0) menautkan sumber produksi `WindowsLockScreenImageBackend`, `LockScreenRestoreStore`, `LockScreenImageWorkflow`, dan `OfflineDataDownloadService`. **Lock-screen harness: 5 PASS** — capture/recovery Spotlight hanya butuh mode tersimpan; salinan repaint Spotlight memakai prefiks sementara dan lolos validasi store produksi; gambar Picture yang hilang jatuh ke Spotlight lalu apply+restore berhasil; capture/restore Picture menyalin dan memverifikasi gambar asli; backend memeriksa ulang kepemilikan di batas setter native dan mempertahankan gambar pengguna yang berubah.
- **Offline-pack harness: 33 assertion PASS** — unduhan v3 menghasilkan metadata `dataset_version: 3` dan snapshot `2026-11-22`; folder staging/partial dibersihkan pada sukses, hash salah, dan pembatalan; cache lengkap terbaca ulang dengan poligon aktif; manifest dengan snapshot sama tidak menawarkan unduhan, snapshot lebih baru atau dataset v2 menawarkannya; cache v3 di folder `v2` dimigrasikan; `global.tsv.gz` yang rusak atau dihapus tidak membuat aplikasi gagal dan tetap dikenali sebagai cache tidak lengkap; nama traversal ditolak; status lengkap hanya menyebut versi.
- `AdditionalReminderSmoke` (net10.0) PASS untuk assertion gating/status, termasuk guard `checkedSnapshot`/`checkedVersion`/`checkedComplete` agar hasil pemeriksaan startup yang selesai setelah unduhan tidak mengaktifkan ulang tombol. `LockScreenPolicySmoke` PASS. Build WPF x64 selesai dengan `0 Warning(s)`/`0 Error(s)`.
- Publish self-contained Release x64/x86 selesai. Enrichment pada salinan dataset payload: global 237.330 baris dan Indonesia 257.738 baris, total **495.068** `timezoneUpdated`, `timezoneFailed=0`. Prune x64 171,12 → **152,58 MiB** dan x86 162,44 → **144,84 MiB** (16 file per arsitektur). Receipt PASS (x64 241 file, x86 240 file, 12 shared).
- Installer universal: `AyoJamaah.Setup-2.9.0.exe`, **76.956.971 byte**, SHA256 `81864662f2663f254659f1a7ece92992ca9f2472e51ae2271b4608f40b1ed9ed`; `--check-only` PASS. ZIP portable: x64 **71.058.425 byte**, SHA256 `1c5ccc800c5cf2b9aa26c13b0b6c94022cc4725f6edfae7d69be6eed70de88fe`; x86 **67.346.805 byte**, SHA256 `b830ba28307c04507efdfacd221156d84b671ff25a7158f230f8e4ec332421a5`; keduanya lolos `unzip -t`.
- Hash `AyoJamaah.dll`: x64 `3618ef8e5338e4498580707ec553d6ac5644b0107d0ff8ab37fcd241a8950485`, x86 `cd760bf8a0d5f42b1237a60edb7c8494e5dc7010bf3ce435265f485d934ab8a8`. PE `AyoJamaah.exe`/`prayer_core.dll` terverifikasi x64 (`0x8664`) dan x86 (`0x14c`); assembly `2.9.0.0`.
- Uninstaller: pilihan **Hapus semua pengaturan dan data** kini menjalankan `RMDir /r "$LOCALAPPDATA\AyoJamaah"` dan halaman data juga mendeteksi folder itu. Edit `.nsi` (15:52) selesai sebelum kompilasi NSIS (16:08), jadi installer ini memuat perubahan tersebut. Default **Simpan data** tidak berubah.
- Build sempat gagal sekali pada publish x64 karena `ThreadStateException: Unable to set thread priority` di proot; percobaan kedua berhasil tanpa perubahan kode.
- Yang masih harus dibuktikan di PC: klik nyata checkbox/tombol (terkunci setelah paket lengkap, aktif hanya bila manifest menawarkan versi/snapshot lebih baru), hapus berkas cache lalu buka ulang, apply/restore lock screen pada profil Picture bersih, opsi hapus data uninstaller benar-benar menghapus `%LOCALAPPDATA%\AyoJamaah`, serta install/upgrade/uninstall dan mixed-DPI.

### Hasil uji PC pengguna — 9 Desember 2026

- Build yang diuji: installer `AyoJamaah.Setup-2.9.0.exe` SHA256 `81864662f2663f254659f1a7ece92992ca9f2472e51ae2271b4608f40b1ed9ed`. Hasil ini laporan pengguna di PC, bukan eksekusi otomatis di Termux.
- Checkbox dan tombol unduh paket akurasi lengkap berperilaku sesuai harapan setelah paket terpasang.
- Uninstaller dengan pilihan **Hapus semua pengaturan dan data** menghapus `%LOCALAPPDATA%\AyoJamaah`, termasuk paket offline.
- Lock screen: mode **Picture** mengembalikan gambar sebelumnya pada sesi terkunci yang sama tanpa unlock lalu lock. Mode **Spotlight** dan **Slideshow** mengembalikan pengaturan mode, tetapi tampilan aslinya baru terlihat setelah unlock lalu lock lagi atau Switch user. Status aplikasi dan dokumentasi diperbarui untuk menjelaskan perbedaan ini.
- Sisa pekerjaan: build rilis 2.9.0 dilanjutkan setelah pengguna mengonfirmasi seluruh uji PC pada 9 Desember 2026, termasuk F08, F09, F10, dan hapus data uninstaller.

### Build uji riwayat lock screen 2.9.3 — 10 Desember 2026

- Perubahan: dialog pembersihan riwayat memakai `UniformGrid` 8 kolom dengan sel kosong non-selektif; slot dibaca dari `ListBox.SelectedItems` dengan `SelectionMode="Multiple"`, bukan lagi binding dua arah ke properti `internal`. Properti tampilan (`Preview`, `SlotLabel`, `IsPlaceholder`) kini publik agar binding WPF berjalan. Pratinjau memakai `FileShare.ReadWrite | FileShare.Delete` dan menampilkan “Pratinjau tidak tersedia” bila berkas tidak bisa dibaca; kartu tetap bisa dipilih. Lebar dialog tetap 8 kolom dan tinggi mengikuti jumlah baris; scroll horizontal dimatikan.
- Regression test: `AdditionalReminderSmoke` PASS untuk padding 7/8/9 slot dan jumlah baris (8/8/16/17 sel). `LockScreenHistoryDialogSmoke` baru (WPF, Windows-only) memeriksa 8 kolom, baris sesuai jumlah sel, sel kosong tidak bisa dipilih, gambar/label benar-benar terpasang lewat binding, teks pratinjau gagal, checkbox indikator, pilihan ganda, label “Hapus (n)”, dan tidak ada scroll horizontal; proyek ini berhasil **dikompilasi** di proot, belum dijalankan.
- Build WPF x64 selesai dengan `0 Error(s)`; warning hanya NU1900 karena pemeriksaan vulnerability NuGet tidak dapat diakses. Publish self-contained x64: enrichment **495.068** baris `timezoneUpdated`, `timezoneFailed=0`; prune 171,15 → **152,61 MiB** (16 file).
- ZIP **71.070.596 byte**, SHA256 `7dde3479fbd37e6dbd0b5c2b8cb1b37d15143b35dec9cb751dfc13682b266df3`. `AyoJamaah.dll` SHA256 `4681df8d5097cd6f9acc235b1543aa3363411e6b0cd89e11803d8af756505771`, assembly `2.9.3.0`, PE `AyoJamaah.exe` dan `prayer_core.dll` `0x8664`. ZIP lolos `unzip -t` dan memuat `diagnostik/Cek-GambarLockScreen.ps1` versi terbaru.
- Artefak: `/storage/emulated/0/Develop/AyoJamaah-build-2.9.3-history/AyoJamaah-2.9.3-history-test-win-x64.zip`. Hanya portable x64; tidak ada installer, x86, atau rilis.
- Belum diuji di Windows: rendering dialog, klik kartu, status checkbox, scrollbar, UAC, dan probe `GetImageStream` sebagai aplikasi unpackaged. Uji PC harus memastikan dialog menampilkan 7 kartu + 1 sel kosong untuk 7 slot, pilihan terdaftar, dan hanya slot terpilih yang terhapus. Hasil probe menentukan langkah berikutnya; kode bridge belum ada di versi ini.

### Build uji UI dan probe 2.9.4 — 10 Desember 2026

- Perubahan: indikator pilihan di dialog riwayat dipindah dari atas thumbnail ke kiri label Slot; label tetap di tengah dan seluruh kartu tetap menjadi target klik. Callout “Riwayat gambar lock screen” memakai warna turunan `SurfaceAlt` + `Border` (40%) khusus tema `dark`, `nord`, dan `dracula`; tema terang dan Classic tetap memakai `SurfaceAlt`. Kartu pengaturan memakai `HeaderTemplate` dengan header box `Canvas` + border tema hanya pada Classic; tema lain memakai border transparan tanpa padding. Probe v2 memisahkan objek stream dari byte yang benar-benar terbaca, mencoba `IRandomAccessStream`, `AsStreamForRead`, `IInputStream`, dan `DataReader`, serta membaca folder Slideshow dari registry.
- Regression test: `AdditionalReminderSmoke` PASS untuk seluruh delapan tema (callout gelap minimal 1,25:1 dan berbeda dari `SurfaceAlt`, tema lain tetap `SurfaceAlt`, header Classic memakai `Canvas`/border 1 px, tema lain transparan/tanpa border) tanpa merusak pemeriksaan grid 7/8/9 slot. `FormTypographySmoke` dan `LockScreenHistoryDialogSmoke` berhasil **dikompilasi** di proot dengan 0 error; keduanya WPF/Windows-only dan belum dijalankan.
- Build WPF x64 selesai dengan `0 Error(s)`; warning hanya NU1900 karena pemeriksaan vulnerability NuGet tidak dapat diakses. Publish self-contained x64: enrichment **495.068** baris `timezoneUpdated`, `timezoneFailed=0`; prune 171,15 → **152,61 MiB** (16 file).
- ZIP **71.073.262 byte**, SHA256 `3c5d16efa92255c6d3a8c7b84a0ed2b24c1bf7cf8fe4717eebb76bdf8bdce6d3`. `AyoJamaah.dll` SHA256 `09c1e6a11865290b1f09b1beaaa63a544ae730255318ae7a1650566f287eaf50`, assembly `2.9.4.0`, PE `AyoJamaah.exe` dan `prayer_core.dll` `0x8664`. ZIP lolos `unzip -t`, memuat changelog 2.9.4 di DLL, dan `diagnostik/Cek-GambarLockScreen.ps1` di dalam ZIP sama persis dengan sumber repo (SHA256 `c58a5d021cbe9c052fbd1dd570cd1ddf575908507ee20ee35e3b95a3977be87e`).
- Artefak: `/storage/emulated/0/Develop/AyoJamaah-build-2.9.4-ui-probe/AyoJamaah-2.9.4-ui-probe-test-win-x64.zip`. Hanya portable x64; tidak ada installer, x86, atau rilis.
- Belum diuji di Windows: rendering checkbox dan header Classic, kontras callout pada monitor nyata, klik kartu, serta probe v2 pada mode Picture, Spotlight, dan Slideshow. Uji PC memakai F11/F12 dan menjalankan probe sekali per mode; hasil ketiga mode menentukan desain bridge 2.9.5. Jangan menyebut lulus sebelum hasil PC diperiksa.

### Kandidat 2.9.5 — verifikasi statis 11 Desember 2026

- Perubahan source: bridge `LockScreen.GetImageStream()` untuk Spotlight/Slideshow dengan cadangan delapan foto masjid yang ditanam di `AyoJamaah.dll`; jurnal v2 menyimpan path/hash/sumber bridge dan jurnal v1 tetap mode-only; restore memilih salinan bridge baru sebelum menulis flag; cache turunan dipulihkan master-dulu lalu varian, dengan penghapusan varian hanya bila hash milik transaksi, master asli sudah pulih, dan stempel waktu master lebih baru; gambar sholat dan logo juga menjadi embedded resource.
- Verifikasi yang benar-benar dijalankan di Termux: `git diff --check` bersih; XML `PrayerAutomation.UI.csproj`, `AboutWindow.xaml`, dan dua csproj smoke dapat diparse; delapan JPEG memiliki signature `FF D8 FF`, EOI `FF D9`, orientasi progresif, sisi terpanjang ≤2400 px, tidak mengandung blok EXIF, total **4.217.718 byte** (4,02 MiB), dan hash SHA-256 sesuai catatan di `docs/IMAGE_CREDITS_ID.md`; nama resource yang dihasilkan cocok dengan `LogicalName` `PrayerAutomation.UI.Assets.Mosques.*`; tidak ada lagi `Content` untuk `sedang_sholat.png`, logo, atau foto masjid; versi hanya ada di `<Version>2.9.5</Version>`; assertion mode-write tetap 7 panggilan dengan 6 guard; probe PowerShell sudah memuat `probe_version=3` dan `stream_matches_original_image`.
- **Tidak dijalankan di Termux:** build WPF/Rust, semua smoke test, probe PowerShell, publish, dan installer. Tidak ada `dotnet`, `cargo`, atau `makensis` di environment ini. Karena itu tidak ada artefak 2.9.5, hash ZIP/DLL, atau klaim RED→GREEN pada entri ini.
- Perintah yang harus dijalankan di Windows/CI sebelum artefak 2.9.5 dicatat:
  - `cargo test --workspace --release --locked --target x86_64-pc-windows-gnu`
  - `cargo fmt --check` dan `cargo clippy --workspace --all-targets -- -D warnings`
  - `dotnet build tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release` lalu jalankan smoke itu; ulangi untuk `LockScreenDeadlineSmoke`, `LockScreenWorkflowSmoke`, dan `PrayerUiLogicSmoke`
  - `dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64 --self-contained true -o ../AyoJamaah-build/portable-x64` dari direktori kosong
  - periksa `AyoJamaah.dll` memuat delapan resource `PrayerAutomation.UI.Assets.Mosques.*`, tidak ada `sedang_sholat.png`/logo/`masjid-*.jpg` lepas di folder publish, lalu catat hash DLL, ZIP, dan ukuran
- Risiko yang belum diuji: proyeksi CsWinRT untuk `DataReader`/`DataReaderLoadOperation`; perilaku `GetImageStream()` sebagai aplikasi unpackaged pada Picture, Spotlight, dan Slideshow; apakah stream mewakili piksel yang terlihat; repaint LockApp pada sesi terkunci yang sama; renderer WPF dari resource assembly; ACL/UAC cache; dan upgrade/uninstall. Status tetap `verification=config-only visual=unverified`.
- Batas smoke: `LockScreenDeadlineSmoke` menautkan `LockScreenBundledAssets.cs` tanpa menanam resource gambar, sehingga tidak menguji fallback bundle assembly. Jalur fallback di `LockScreenBackendSmoke` memakai provider terisolasi; keberadaan delapan resource di `AyoJamaah.dll` tetap harus diperiksa setelah publish.
- Include payload NSIS yang ada masih menyebut berkas PNG lepas. Include itu tidak boleh dipakai untuk 2.9.5; installer berikutnya harus membuat receipt/payload dari publish bersih yang tidak memuat berkas tersebut.

### Kandidat 2.9.6 — verifikasi 12 Desember 2026

- Perubahan source dari sesi perbaikan di PC: apply fail-closed dengan verifikasi provenance. `WindowsLockScreenImageBackend` hanya mengganti gambar bila hash stream sama dengan berkas `Creative\LandscapeAssetPath`/`PortraitAssetPath` di folder `Assets` provider Spotlight (tanpa reparse point), atau dengan sumber lokal yang dilaporkan Windows untuk Slideshow/Picture. `LockScreenImageWorkflow`/`LockScreenImageScheduler` mengembalikan `PreviousImageUnverified`; `LockScreenRestoreStatus` menjelaskan status itu.
- Fallback bridge ke delapan foto masjid dihapus dari `WindowsLockScreenImageBackend`/`LockScreenBundledAssets`; `EmbeddedBundle` hanya dipertahankan untuk jurnal lama. `LockScreenHistoryCleanupQueue` dan pemrosesan antrean hash di startup/unlock dihapus; berkas antrean lama dibiarkan utuh.
- `WindowsLockScreenHistoryCleanup` mengarantina dan menghapus hanya slot terpilih yang tidak aktif di mode Picture, dengan pemeriksaan hash + timestamp sebelum dan sesudah karantina; `LockScreen_Z` selalu ditolak. `LockScreenCachePermissionHelper.GrantSlotAccess` memberi akses ke semua berkas yang didukung, termasuk varian bernomor. `LockScreenCacheRepair` membatasi target mode dinamis ke target transaksi dan melewati slot Z; restore Picture menerbitkan master dengan timestamp baru.
- Versi tetap `<Version>2.9.6</Version>` (assembly 2.9.6.0).
- Bukti dari sesi PC (dari `HANDOVER-AyoJamaah-2.9.6-spotlight.md`, bukan dijalankan ulang di Termux): publish self-contained x64 dari ekstraksi ZIP source; backend/workflow smoke; Rust 14/14; `cargo fmt --check`; Clippy `-D warnings`; kedua ZIP lulus pemeriksaan integritas; EXE dan DLL Rust terverifikasi x64; entry point portable berjalan dalam mode verifikasi tanpa membuka UI. Uji pada laptop: stream berisi `img100.jpg` bawaan dan sumber Spotlight tidak terverifikasi, sehingga backend melewati penggantian tanpa setter atau jurnal tertunda; smoke jadwal sholat dan pengingat tambahan lulus pada build patch.
- Verifikasi yang benar-benar dijalankan ulang di Termux/proot pada source yang diintegrasikan:
  - `dotnet build tests/LockScreenBackendSmoke -c Release -p:EnableWindowsTargeting=true` → **Build succeeded, 0 Warning(s), 0 Error(s)**
  - `dotnet build src/PrayerAutomation.UI -c Release -p:Arch=x64 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true` → **0 Error(s)**, 2 warning NU1900 karena indeks NuGet tidak dapat diakses
  - `LockScreenDeadlineSmoke`, `LockScreenHistoryDialogSmoke`, `LockScreenWorkflowSmoke`, `LockScreenApiSmoke`, dan `LockScreenPolicySmoke` → **0 Error(s)**
  - `cargo fmt --all --check` → **exit 0**
  - `cargo clippy --workspace --all-targets --target x86_64-pc-windows-gnu -- -D warnings` → **exit 0**
  - `cargo test --workspace --release --locked` (host Linux) → **14 passed, 0 failed**
  - `cargo test --workspace --release --locked --target x86_64-pc-windows-gnu` → binary Windows terkompilasi tetapi tidak dapat dieksekusi di Android (`Exec format error`); assertion-nya belum dijalankan.
- Ini hanya kompilasi dan unit test host. Tidak ada assertion smoke WPF/Windows, publish, installer, atau uji Windows yang dijalankan di Termux.
- **Tidak dijalankan di Termux:** semua smoke test WPF/Windows-only, `dotnet run` smoke, publish, installer, dan uji visual Windows. Karena itu entri ini tidak memuat klaim RED→GREEN, hash ZIP/DLL final, atau hasil visual.
- Perintah yang harus dijalankan di Windows/CI sebelum artefak 2.9.6 dicatat:
  - `cargo test --workspace --release --locked --target x86_64-pc-windows-gnu`, `cargo fmt --check`, `cargo clippy --workspace --all-targets -- -D warnings`
  - `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release` — harus lulus antara lain `VerifySpotlightAssetProof`, `VerifyMissingPictureImageBlocksRestoreAsync`, `VerifyMissingBridgeBlocksDynamicRestoreAsync`, `VerifyCreativeChangeAtApplySkipsAsync`, `VerifyMissingPictureImageSkipsAsync`, `VerifyDynamicCacheDoesNotClaimSlots`, `VerifyPictureRestoreMasterGenerationAsync`, `VerifyIdenticalHistoryIsNotDeleted`, `VerifyActiveAndReusedSlotsArePreserved`, `VerifyFallbackSlotProtected`, `VerifyQuarantinePrune`, `VerifyNestedQuarantinePrune`, `VerifyNestedQuarantineSafety`, `VerifySupportedImagesGranted`, dan `VerifyRejectedTargets`
  - `dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64 --self-contained true -o ../AyoJamaah-build/portable-x64` dari direktori kosong, lalu catat hash DLL/ZIP
- Uji penerimaan Windows: Picture — apply, lock/unlock, **Pulihkan**, lalu buka dialog riwayat dan hapus satu slot yang tidak aktif; harus muncul `history-cleanup-remove` dan berkas ada di karantina. Spotlight — hanya pada Windows yang benar-benar menampilkan foto native di layar jam dan PIN serta mengganti foto otomatis; bila verifikasi gagal, log harus memuat `snapshot-skipped reason=stream-source-unverified` dan tidak ada perubahan mode. Slideshow — apply/restore dan pemasangan ulang di tengah siklus. Slot `LockScreen_Z` harus tetap ada dan dilaporkan dilewati bila dipilih.
- Risiko yang belum diuji: apakah stream Spotlight pada mesin pengguna benar-benar cocok dengan berkas Creative (di laptop uji tidak, sehingga apply dilewati); apakah `GetCurrentLocalImagePath()` tersedia di Slideshow pada mesin lain; perilaku LockApp setelah slot dihapus; ACL/UAC; serta apakah pemangkasan karantina bertingkat aman pada junction nyata.

### Publikasi 2.9.6 — 12 Desember 2026

- PR [#40](https://github.com/ASQAL90/PrayerAutomation/pull/40) di-merge ke `master` sebagai `ab933136be2822c5594c95f58fea07214ec559db`. Tag annotated `v2.9.6` (`1ac752e6ae1a3629184b78d1d7f0e7ca3542ac6d`) menunjuk ke commit merge tersebut.
- CI pada PR: `rust-core` pass, `Build aplikasi (Release, x64)` pass (run [`48923458001`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48923458001)); CodeQL `Analyze C#`/`Analyze Actions` pass (run [`48923460438`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48923460438)).
- Workflow `Release` run [`48923890980`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48923890980) selesai `success` dalam `10m2s`; environment `release` disetujui. Rilis [v2.9.6](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.6) terbit `2026-12-12T03:25:04Z` sebagai `draft=false`, `prerelease=false`, dan menjadi `/releases/latest`.
- Rilis memuat 15 aset: installer universal/x64/x86 dalam EXE dan ZIP, portable x64/x86, manifest, `.sig`, dan delta pembaruan x64/x86, serta `SHA256SUMS.txt`. Body rilis berasal dari `docs/release-notes/2.9.6.md`; isinya identik kecuali satu newline akhir yang ditambahkan GitHub.
- Hash utama: installer universal **80.743.609 byte** `6f960c0c26c59afea44e0bf0e97baea756d5fa35f5015aba1fd511f1a80c34b8`; installer x64 **58.207.236 byte** `96b953cccf4a100bbecaef740621c4f8f3564b7e11b119a5872e554c7c117092`; installer x86 **54.765.743 byte** `ec0a3b57eb1198a222885b7a3ab1af3572d968636610aad8d768b90a0d9ffa41`; portable x64 **72.672.689 byte** `8ddea81953dacfa22f2b851cb14c04753e3eed07244509da2c9c352c8420f05d`; portable x86 **68.906.870 byte** `87266eb8b2994e988511c974b1fd844568a91d26fc4a3df0639cb521b6bf233e`. Semua cocok dengan `SHA256SUMS.txt` (SHA256 berkas itu `4f29b37019129331653cc41e3415e07416f408c82c35dceca43cd4125df142a5`) dan digest aset GitHub.
- Delta pembaruan: x64 **23.899.192 byte** `f55be03f7331162ebdfd5a236e45d5b79b799c08e5948a6a0c9b432d2741246a`; x86 **23.885.821 byte** `40bc3978e363c0c015e239b3ed9f1e8a1473f20449d56de38cf1c5321ecb3663`.
- Workflow Pages run [`48923861557`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48923861557) selesai `success` setelah merge, sehingga situs memakai versi 2.9.6.
- Aset rilis dibangun CI Windows dengan Rust MSVC. Verifikasi lokal sebelumnya memakai Rust host/GNU; kombinasi toolchain CI tidak dijalankan ulang di PC. Uji install/upgrade/uninstall dan uji visual lock screen pada build rilis ini **belum** dilakukan.

### Kandidat 2.9.7 — verifikasi 12 Desember 2026

- Source berasal dari handover sesi PC: `AyoJamaah-source-2.9.7-consent.zip` (SHA-256 `bb6124d8cf2d1fb993a3f8f2a4269ef871f1448011f1cb6a3a10ae9dd52586cf`, 350 berkas) dan `HANDOVER-2.9.7.md` (SHA-256 `a5ecd215…`). ZIP tidak memuat `.git`, hasil build, `docs/evidence`, atau include payload NSIS hasil generate; berkas repo itu dipertahankan. Data geonames yang diperkaya `timezone_id` di ZIP sengaja tidak diambil karena workflow `Release` menjalankan `TimezoneEnricher` sendiri.
- Perubahan 2.9.7 yang masuk: izin gambar layar kunci kosong pada halaman **Penyiapan awal** installer dengan nilai registry `InitialLockScreenConsent`; **Jalankan Ayo Jama'ah! sekarang** tercentang; rotasi delapan foto masjid tiap 30 detik tanpa pengulangan dalam satu putaran setelah durasi gambar sholat habis; jurnal pemulihan v3 yang menyimpan mode, bukti sumber, dan tahap pemulihan; rantai pemulihan gambar asli → `LockScreen_Z` terverifikasi → entri riwayat lain; pembersihan otomatis hanya untuk salinan milik aplikasi yang tidak aktif; pembersihan manual mengikuti semua slot pilihan termasuk Slot Z dengan konfirmasi layar PIN; teks UI, dokumen, dan situs disesuaikan.
- Verifikasi yang benar-benar dijalankan ulang di Termux/proot pada source gabungan (`release/2.9.7`, basis `d02e2c7`), bukan hasil salinan handover:
  - `dotnet build src/PrayerAutomation.UI -c Release -p:Arch=x64 -p:SkipRustBuild=true -p:EnableWindowsTargeting=true` → **0 Error(s)**, 2 warning NU1900 karena indeks NuGet tidak dapat diakses.
  - Sembilan belas project uji dikompilasi dengan `-p:EnableWindowsTargeting=true`: `LockScreenBackendSmoke`, `LockScreenDeadlineSmoke`, `LockScreenHistoryDialogSmoke`, `LockScreenWorkflowSmoke`, `LockScreenApiSmoke`, `LockScreenPolicySmoke`, `PrayerUiLogicSmoke`, `AboutWindowSmoke`, `FormTypographySmoke`, `AdditionalReminderSmoke`, `CalendarSmoke`, `LocationDefaultsSmoke`, `LocationDetectionSmoke`, `MapPickerSmoke`, `OfflineGeocoderSmoke`, `PrayerScheduleSmoke`, `UnsavedChangesSmoke`, `UpdateLogicSmoke`, `WidgetLayoutSmoke` → semua **0 Error(s)**. `SingleInstanceSmoke` sengaja tidak dibangun atau dijalankan karena memakai profil nyata.
  - Build proyeksi WinRT tertanam (`-p:CsWinRTEmbedded=true`) gagal di Linux pada `cswinrt.exe ... exited with code 126` karena generator itu hanya berjalan di Windows. Ini bukan regresi source; build embedded harus diulang di Windows.
  - `cargo fmt --all --check` → **exit 0**; `cargo clippy --workspace --all-targets --target x86_64-pc-windows-gnu -- -D warnings` → **exit 0**; `cargo test --workspace --release --locked` (host Linux) → **14 passed, 0 failed**.
  - `cargo test --target x86_64-pc-windows-gnu` tidak dapat dieksekusi di Android (`Exec format error`); assertion Windows-nya belum berjalan.
- Bukti dari mesin Windows pengguna (dari handover, tidak dijalankan ulang di sini): build self-contained x64/x86 dengan proyeksi SDK standar lulus; dua installer NSIS dan dua ZIP portable cocok dengan receipt dan SHA-256 diverifikasi ulang; smoke logika UI/izin, backend, workflow, tenggat, kebijakan, dialog riwayat/Slot Z, jadwal, geocoder offline, pengingat tambahan, pembaruan, dan jendela Tentang lulus. Pemeriksaan tipografi masih mencatat 14 temuan baseline, jadi bukan lulus penuh.
- **Tidak dijalankan di lingkungan ini:** semua smoke test WPF/Windows (hanya kompilasi), publish, receipt, installer, dan uji visual. Karena itu tidak ada hash ZIP/DLL atau klaim RED→GREEN pada entri ini.
- Uji interaktif profil bersih yang masih harus dijalankan di Windows: izin installer diterima dan ditolak, izin administrator, portable pada profil baru, upgrade, uninstall dengan data dipertahankan, reset, restart saat siklus rotasi masih aktif, Windows 10, tampilan x86, layar jam dan layar PIN diamati terpisah, Slideshow dengan JPEG lokal, serta Spotlight dengan aplikasi ditutup. Pemulihan visual Spotlight belum terkonfirmasi; pengaturan mode yang benar tidak membuktikan piksel LockApp berubah.
- Perintah Windows/CI yang harus dijalankan sebelum artefak 2.9.7 dicatat:
  - `cargo test --workspace --release --locked --target x86_64-pc-windows-gnu`
  - `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`, lalu ulangi untuk `LockScreenDeadlineSmoke`, `LockScreenWorkflowSmoke`, `LockScreenPolicySmoke`, `LockScreenApiSmoke`, `LockScreenHistoryDialogSmoke`, `PrayerUiLogicSmoke`, `FormTypographySmoke`, `AdditionalReminderSmoke`, dan `UpdateLogicSmoke`
  - `dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64 --self-contained true -o ../AyoJamaah-build/portable-x64` dan `-p:Arch=x86` dari direktori kosong, lalu catat hash DLL/ZIP dan periksa delapan resource `PrayerAutomation.UI.Assets.Mosques.*` tanpa berkas `masjid-*.jpg` lepas
- Status: `verification=file-only visual=unverified`.

### Publikasi 2.9.7 — 12 Desember 2026

- PR [#42](https://github.com/ASQAL90/PrayerAutomation/pull/42) di-merge ke `master` sebagai `cc64c88372d14df9548b624ccbf87f4160a51653`. Tag annotated `v2.9.7` (`c2b3b8292018a2d84c60b7d50e2443914e6eaac6`) menunjuk ke commit merge tersebut.
- CI pada PR: `rust-core` dan `Build aplikasi (Release, x64)` pass (run [`48978933771`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48978933771)); CodeQL `Analyze C#` dan `Analyze Actions` pass (run [`48978963438`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48978963438)).
- Workflow `Release` run [`48979446342`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48979446342) selesai `success` setelah environment `release` disetujui. Rilis [v2.9.7](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.7) terbit `2026-12-12T13:33:43Z` sebagai `draft=false`, `prerelease=false`, dan menjadi `/releases/latest`.
- Rilis memuat 15 aset: installer universal/x64/x86 dalam EXE dan ZIP, portable x64/x86, manifest dan `.sig` pembaruan, delta pembaruan x64/x86, serta `SHA256SUMS.txt`. Body rilis berasal dari `docs/release-notes/2.9.7.md`.
- Hash utama: installer universal **80.705.627 byte** `39f56855917ae1d2362f779ec23e85b82a8f75d53592815d9d58013da91abfbb`; installer x64 **58.220.703 byte** `57c431df9e16cf4afbb6b05312baac7570d6a503600cb0bd36ddd52a16f42dfd`; installer x86 **54.785.356 byte** `fdb2e187eaef3b057db393dfc44e4e3d4fd59f5a5d3630523c66a91c0ca1f71b`; portable x64 **72.695.359 byte** `a0f9605dfbd50852bd8866f7dd2cb288cec00568aad080046b4ca652d6cd3b14`; portable x86 **68.929.571 byte** `c7d81d5522f3286bfd805d9cd77a98baa99e7104f8ea7db0729819aade64ff77`. Semua cocok dengan `SHA256SUMS.txt` (SHA256 berkas itu `3523520b5d5f50089b3259b2b9c1fd46416f00e2b17bbdf36a2a06a8d3147426`) dan digest aset GitHub.
- Delta pembaruan: x64 **23.923.002 byte** `582a42fb82d189399dfb094eae0f4b70d9d1ab778b9e6c1526b70e0528eb45af`; x86 **23.909.621 byte** `882fa207085b959f7e56fa1ed384410961a417913d4171664fd25dd309002434`.
- Workflow Pages run [`48979389460`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48979389460) selesai `success` setelah merge; situs live menampilkan versi 2.9.7 dan tautan unduhan `releases/download/v2.9.7/*` merespons.
- Aset rilis dibangun CI Windows dengan Rust MSVC dan proyeksi SDK standar. Uji install/upgrade/uninstall dan uji visual lock screen pada build rilis ini **belum** dilakukan; status tetap `verification=file-only visual=unverified`.

### Publikasi 2.9.8 — 16 Desember 2026

- PR [#44](https://github.com/ASQAL90/PrayerAutomation/pull/44) di-merge ke `master` sebagai `c09a44cb95643d8340bbfca9d76fc7deb0ee300d`. Tag annotated `v2.9.8` (`71c8564f5c0702cf23a233843de5f40b9cb8ef68`) menunjuk ke commit merge tersebut.
- CI pada PR: `rust-core`, `Build aplikasi (Release, x64)`, `FormTypographySmoke penuh (Windows)`, CodeQL `Analyze C#`, dan `Analyze Actions` pass (run [`49829428296`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/49829428296) dan [`49829485911`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/49829485911)).
- Workflow `Release` run [`49830405480`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/49830405480) selesai `success` setelah environment `release` disetujui. Rilis [v2.9.8](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.8) terbit `2026-12-16T15:27:02Z` sebagai `draft=false`, `prerelease=false`, dan menjadi `/releases/latest`.
- Rilis memuat 15 aset: installer universal/x64/x86 dalam EXE dan ZIP, portable x64/x86, manifest dan `.sig` pembaruan, delta pembaruan x64/x86, serta `SHA256SUMS.txt`. Body rilis berasal dari `docs/release-notes/2.9.8.md`.
- Hash utama: installer universal **80.797.166 byte** `67908734d020e4666687996fa0fbf00ea16327c2fd4d349bd250a28cfb559f63`; installer x64 **58.242.870 byte** `994ba0bf779dd0c43d2841bd49ae19e274ecddc8dcb7ff8bc038e95f436d25f6`; installer x86 **54.859.318 byte** `a70e8ca055b221867396c58b936fb9b0a3dccd1251d3d189d9ecbc74bdf3106c`; portable x64 **72.768.132 byte** `b712f6fb4cd101af7d214363b615adc35a67ed5670230dc49ddca298065d22a0`; portable x86 **69.002.305 byte** `5747b8dc8731454cdad35fc7c92fcbbdd836a39ac0a1b58e085578702bd143f1`. Semua cocok dengan `SHA256SUMS.txt` (SHA256 berkas itu `b4898822e26c028165b8c70785b953f4062b3cf28b806ac5446677114087a9e0`) dan digest aset GitHub.
- Delta pembaruan: x64 **24.000.228 byte** `70fe9de065dc780dbe5cf9dca385bed552a4b398ef377abc394bcb3f4a0db3ff`; x86 **23.986.841 byte** `0a9172e734fa7379abd2d18e7790322f2852ea6a581e4513867369fadbe906cb`.
- Workflow Pages run [`49830375756`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/49830375756) selesai `success`; situs live menampilkan versi 2.9.8 dan tombol **Unduh versi terbaru** mengarah ke `releases/latest/download/AyoJamaah.Setup-2.9.8.exe` (HTTP 200).
- Aset rilis dibangun CI Windows dengan Rust MSVC dan proyeksi SDK standar, sehingga `Microsoft.Windows.SDK.NET.dll` dan `WinRT.Runtime.dll` ikut sebagai berkas terpisah. Kode aplikasi sama dengan kandidat yang diuji manual di PC Windows; uji visual Windows tidak dijalankan ulang oleh agen pada aset CI.

### Build uji riwayat lock screen 2.9.2 — 10 Desember 2026

- Perubahan: restore memakai fallback `SetImageFileAsync` jika `TrySetLockScreenImageAsync` menolak gambar; pembersihan slot dipanggil setelah semua jalur restore yang sukses; restore Spotlight/Slideshow menambahkan hash ke antrean pembersihan yang diproses saat startup/unlock. Dialog pembersihan memakai thumbnail dan hanya menghapus slot yang dipilih pengguna, dengan karantina. Hash dinamis tidak dipakai untuk menjaga slot yang masih aktif.
- Harness Linux: **10 lock-screen check PASS** (slot aplikasi tidak dicadangkan, slot transaksi dibersihkan, seleksi slot, hash dengan slot aktif, hash dinamis, capture/restore Spotlight, restore tanpa gambar sholat, fallback Picture hilang, capture/restore Picture, fallback setter) ditambah assertion status per mode. `AdditionalReminderSmoke` PASS. Build WPF x64 `0 Warning(s)`/`0 Error(s)`.
- Publish portable x64 self-contained: enrichment **495.068** baris `timezoneUpdated`, `timezoneFailed=0`; prune 171,15 → **152,60 MiB** (16 file). ZIP **71.066.053 byte**, SHA256 `63b7d3b02aa79893eb67652ee06de39a838b3c263df3529b63c627804a1c1496`. `AyoJamaah.dll` SHA256 `306e695242e3ead3694a2abedf5b7d7ce1979634b3e33879425334d29381167d`, assembly `2.9.2.0`, PE `0x8664`. ZIP lolos `unzip -t`.
- Artefak: `/storage/emulated/0/Develop/AyoJamaah-build-2.9.2-history/AyoJamaah-2.9.2-history-test-win-x64.zip`. Hanya portable x64; tidak ada installer, x86, atau rilis.
- Belum diuji di Windows: restore yang sebelumnya ditolak Windows, antrean unlock/lock, dan dialog thumbnail. Uji PC harus memastikan slot sholat hilang setelah restore dan slot gambar pengguna tidak ikut terhapus. Pembersihan riwayat tetap tindakan lanjutan di luar dukungan resmi Microsoft.

### Build uji riwayat lock screen 2.9.1 — 9 Desember 2026

- Perubahan: cache repair melewati slot gambar sholat agar slot itu tidak dicadangkan sebagai gambar asli; restore Spotlight/Slideshow tidak lagi memilih gambar sholat sebagai gambar Picture terakhir; restore Picture menghapus slot milik transaksi setelah verifikasi. Diagnostik memiliki blok terpisah untuk membersihkan riwayat lama dengan karantina dan hanya mempertahankan slot gambar aktif.
- Harness Linux: **8 lock-screen check PASS** (slot aplikasi tidak dicadangkan, slot transaksi dibersihkan, karantina riwayat, capture/restore Spotlight, restore tanpa gambar sholat, fallback Picture hilang, capture/restore Picture, recheck setter) ditambah assertion status per mode. Build WPF x64 `0 Warning(s)`/`0 Error(s)`.
- Publish portable x64 self-contained: enrichment **495.068** baris `timezoneUpdated`, `timezoneFailed=0`; prune 171,13 → **152,59 MiB** (16 file). ZIP **71.061.874 byte**, SHA256 `f33a903c5200ed228ca5a37035f732af36b9a91749adcc300cede17043d45793`. `AyoJamaah.dll` SHA256 `b29ee3070681e8c84a838d07ad31b0e41cb42d1d599edf56fbbccd78d4dd9680`, assembly `2.9.1.0`, PE `0x8664`. ZIP lolos `unzip -t`.
- Artefak: `/storage/emulated/0/Develop/AyoJamaah-build-2.9.1-history/AyoJamaah-2.9.1-history-test-win-x64.zip`. Hanya portable x64; tidak ada installer, x86, atau rilis.
- Belum diuji di Windows: jumlah slot sebelum/sesudah transaksi, tombol diagnostik, UAC, dan tampilan LockApp. Uji PC harus mencakup F09/F10 dan pembersihan riwayat lama. Pembersihan slot adalah tindakan lanjutan di luar dukungan resmi Microsoft; slot dicadangkan sebelum dihapus.

### Build lokal dengan pesan status per mode — 9 Desember 2026

- Perubahan source: status pemulihan memakai pesan berbeda untuk Picture, Spotlight, dan Slideshow. `LockScreenBackgroundMode` dipindah ke file sendiri. Tombol **Kembalikan gambar semula** mempertahankan pesan yang dipublikasikan scheduler dan menampilkan "Tidak ada gambar sholat sementara yang perlu dikembalikan." bila tidak ada transaksi.
- Verifikasi lokal: `git diff --check` bersih; `AdditionalReminderSmoke` PASS termasuk assertion pesan per mode dan larangan istilah "basi"/"cache"; `LockScreenPolicySmoke` PASS; lock-screen harness **5 PASS** (Spotlight tanpa gambar asli, salinan repaint, fallback Picture hilang, capture/restore Picture, recheck setter); build WPF x64 `0 Warning(s)`/`0 Error(s)`.
- Publish self-contained x64/x86; enrichment **495.068** baris `timezoneUpdated`, `timezoneFailed=0`; prune x64 **152,58 MiB** dan x86 **144,84 MiB**; receipt PASS (x64 241 file, x86 240 file, 12 shared); installer `--check-only` PASS versi 2.9.0; kedua ZIP lolos `unzip -t`.
- Pemeriksaan string DLL x64 dan x86: ketiga pesan baru ditemukan; pesan lama "Lock screen kembali seperti semula" tidak ada.
- Artefak di `/storage/emulated/0/Develop/AyoJamaah-build-2.9.0-status/`: installer **76.988.103 byte**, SHA256 `354317665a7b28715a2753a36fa2c4ce315983a2114647523c6c429298ff0bd6`; ZIP x64 **71.058.703 byte**, SHA256 `ef2fd8b08d040192bf6dcf8f44f836fc1b88f517a8a9ec4c46fb6250950401f2`; ZIP x86 **67.347.169 byte**, SHA256 `8fd1ea6a14201a321d59d07da5f063325f3e9db6cab749a3518b1eda0593403b`.
- Hash `AyoJamaah.dll`: x64 `79bdb4c54f9f599cb82c78ff6f461c147c63a556cbd80d4dc7b281ae7f8e731f`, x86 `7ef0d5b91071922866a34213eedc2fe515eb39662668ade17a2ffb38e4993288`. PE `AyoJamaah.exe`/`prayer_core.dll` terverifikasi x64 (`0x8664`) dan x86 (`0x14c`); assembly `2.9.0.0`.
- Setelah build kandidat ini, `docs/CHANGELOG.md` dan `docs/release-notes/2.9.0.md` diringkas menjadi perbedaan neto 2.7.1→2.9.0. Entri build lokal 2.8.x yang tidak pernah dirilis dihapus dari changelog publik; detailnya tetap ada di dokumen ini dan riwayat git. Karena `CHANGELOG.md` ditanam di DLL, build rilis final harus dibuat ulang setelah dokumen ini final. Installer kandidat di folder `...-status` masih memuat changelog lama dan tetap sah untuk uji perilaku.
- Belum diuji di sini: tampilan dan klik nyata, perilaku lock screen setelah restore, mixed-DPI, serta install/upgrade/uninstall. F08 (cache rusak), F09 (Picture), F10 (Spotlight/Slideshow), dan hapus data uninstaller perlu dijalankan pada build ini di PC.

### Publikasi 2.9.0 — 9 Desember 2026

- PR [#37](https://github.com/ASQAL90/PrayerAutomation/pull/37) di-merge ke `master` sebagai `e6aeeee1e060d9ca7f8ae099548cb1e84e0bff0b`. Tag annotated `v2.9.0` (`b1a9861f356b716578ab8e5592c34e37d799a29f`) menunjuk ke commit merge tersebut.
- Workflow `Release` run [`48292763307`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48292763307) selesai `success` dalam `10m44s`; environment `release` disetujui. Rilis [v2.9.0](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.9.0) terbit `2026-12-09T11:45:57Z` sebagai `draft=false`, `prerelease=false`, dan menjadi `/releases/latest`.
- Rilis memuat 15 aset: installer universal/x64/x86 dalam EXE dan ZIP, portable x64/x86, manifest, `.sig`, dan delta pembaruan x64/x86, serta `SHA256SUMS.txt`. Body rilis berasal dari `docs/release-notes/2.9.0.md`; isinya identik kecuali newline akhir yang ditambahkan GitHub.
- Hash utama: installer universal **76.453.405 byte** `9695400dbb6e292a4634fb7882c6ea137df51fc7f9e9c9e8176c727f57ef9b82`; installer x64 **53.952.680 byte** `4d038d61bba9fb7ff7a83093bb357d30823eba520ef0c0e554b5576e7ac39d2b`; installer x86 **50.542.207 byte** `7aeee07f1309c404c45051c1a9970103c23132f2bc689e1b388729532639e761`; portable x64 **68.461.602 byte** `2918d558ab548083f02b13dd2f2415eb3201ef5b8fd44a278f4335590290eae8`; portable x86 **64.695.773 byte** `442c4c47b5049e991749795c9498d717aa2d83cfcd5c81eed631c78dbfff2653`. Semua cocok dengan `SHA256SUMS.txt` dan digest aset GitHub.
- Workflow Pages run [`48292555100`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/48292555100) selesai `success` setelah merge, sehingga situs memakai versi 2.9.0.
- Aset rilis dibangun CI Windows dengan Rust MSVC. Kandidat yang diuji pengguna dibangun lokal dengan Rust GNU; kode dan data sama, tetapi kombinasi toolchain CI tidak dijalankan ulang di PC.
- Paket data `data-v3` dipromosikan dari prerelease menjadi rilis penuh pada 9 Desember 2026 dengan `make_latest=false`. Lima aset dan hash tidak berubah; `/releases/latest` tetap `v2.9.0`. Manifest `offline-data-manifest-v3.json` di rilis identik dengan `data/offline-data-manifest-v3.json` di repo.

### Build lokal 2.8.4 — 7 Desember 2026

- Basis tetap branch `feat/lockscreen-cache-reliability`; versi dinaikkan dari 2.8.1 ke 2.8.4. Worktree eksperimen `TrySet`/`SetImageStream` tidak digabung.
- Checkbox cache tambahan dihapus. Fitur gambar kini mencakup cache secara default ketika disetujui, dengan helper elevated per sesi dan named pipe ber-ACL untuk SID pengguna. Tidak ada Scheduled Task/service.
- Helper disiapkan pada startup atau Simpan sebelum scheduler apply, berhenti bersama parent, dan hanya menerima `grant` dengan PID induk yang diawasi.
- Menit pengingat/durasi gambar/maksimal ulang menjadi pilihan terbatas dengan nilai kustom lama dipertahankan. Koordinat/mdpl/jeda memakai validasi numerik dan inline error.
- Build WPF Release x64, `WidgetLayoutSmoke`, dan `UnsavedChangesSmoke` berhasil dengan `0 Warning(s)`/`0 Error(s)`. Smoke durasi diperbarui untuk ComboBox dan regresi numerik ditambahkan. Runtime Windows/UAC/ACL/pipe belum diuji.
- Build WPF x86 selesai dengan `0 Error(s)` dan warning NU1900 karena pemeriksaan vulnerability NuGet tidak dapat diakses, bukan galat kode. `LockScreenBackendSmoke` dan `LockScreenDeadlineSmoke` juga berhasil dikompilasi.
- Artefak final lokal: `AyoJamaah.Setup-2.8.4-local-test.exe`, 120.330.152 byte, SHA256 `f56d8111b23c681d4e48e4537179abb30e9aaaad4e7dc61b7d6363bb29b5f95a`; dan `AyoJamaah-2.8.4-local-test-win-x64.zip`, 105.645.877 byte/256 file, SHA256 `f27591aa288e708b129da0c7e8cd9784ddf8bcd54ffe575e6b7974d1ac017c09`. ZIP lolos CRC; hash DLL cocok dengan receipt `5aaa41b1c1ad4768d389a9cdc801c3f650dbbd55f81cbcb31abdbbae0495985e`.

### Build lokal 2.8.1 — 7 Desember 2026

- Uji pengguna pada 2.8.0 membuktikan dua hal: mode standar mencatat `Restored` tetapi gambar baru berubah setelah unlock→lock; mode lanjutan gagal sebelum replace cache karena `SetSecurityInfo` pada root menghasilkan Win32 error 5.
- Stack helper menunjukkan kegagalan di `GrantModify`, bukan renderer, jurnal, atau `SetImageFileAsync`. Run as administrator tetap gagal karena elevasi tidak otomatis memberi `WRITE_DAC` pada objek milik SYSTEM.
- Perbaikan 2.8.1 mengaktifkan `SeRestorePrivilege` sebelum `CreateFile` agar handle memperoleh `WRITE_DAC` sesuai dokumentasi Win32, lalu memulihkan status privilege sebelumnya. Tidak ada operasi ownership sementara/permanen.
- Build WPF Release x64 dan x86 berhasil dengan `0 Warning(s)`/`0 Error(s)`. Hasil ACL dan visual Windows masih menunggu pengujian pengguna; build tidak dianggap sebagai acceptance.
- Artefak final lokal: `AyoJamaah.Setup-2.8.1-local-test.exe`, 120.305.646 byte, SHA256 `4a934b8dc20e30467470d57fde8e839f175f9d8f165e27244f93aaa704e51119`; dan `AyoJamaah-2.8.1-local-test-win-x64.zip`, 105.637.985 byte/256 file, SHA256 `95d523fff3485c74ca2bbb932058bfc34c5d7e1df390571e1d00156f59442fc6`. ZIP lolos CRC; hash DLL cocok dengan receipt `e14524630c0e1d86a754d50a8e13fd4afadc1c4a1a378622a839822c615f34f7`.

### Build lokal 2.8.0 — 6 Desember 2026

- Basis: `master`/`origin/master` `faed53fc711dc03758e50fa21b9dd83598a20621`; pekerjaan dilakukan pada branch `feat/lockscreen-cache-reliability`. Versi aplikasi dinaikkan dari 2.7.1 ke 2.8.0.
- .NET SDK lokal 10.0.404 pada Debian proot berhasil membangun WPF Release x64 dan x86 dengan `0 Warning(s)`/`0 Error(s)`. Rust GNU x64/x86 berhasil dibangun dengan linker MinGW.
- `LockScreenBackendSmoke`, `LockScreenWorkflowSmoke`, `LockScreenDeadlineSmoke`, `LockScreenPolicySmoke`, `UpdateLogicSmoke`, `UnsavedChangesSmoke`, `PrayerUiLogicSmoke`, dan `WidgetLayoutSmoke` berhasil **dikompilasi** dengan `0 Warning(s)`/`0 Error(s)`. Binary WPF smoke belum dijalankan karena host build adalah Linux; jangan menyebut assertion Windows sebagai PASS sebelum dijalankan di PC.
- `cargo test --workspace --release --locked` pada host: **14 passed, 0 failed**; `cargo fmt --all --check` dan `cargo clippy --all-targets -- -D warnings` selesai tanpa error. Percobaan menjalankan test binary target Windows di Linux berhenti dengan `Exec format error` dan tidak dihitung sebagai test yang lulus/gagal.
- Review independen menemukan dan memicu perbaikan untuk generasi committed/pending saat crash, fixture test, jurnal forced-update, race replace eksternal, recursive ACL TOCTOU, propagasi DACL container, hak `SYNCHRONIZE`/staging, tipe objek aktual, timeout helper, dan artefak rollback lintas generasi/transaksi. Helper memakai handle `MAXIMUM_ALLOWED` + `OPEN_REPARSE_POINT` tanpa share-delete untuk menekan propagasi DACL; inheritance hanya untuk staging file baru dan tidak ada recursive `icacls`. Artefak replace membawa `OwnerToken` dan hash aplikasi/original tidak dipakai sebagai generasi eksternal.
- Penerimaan visual, UAC/ACL nyata, sleep/hibernasi, mixed-DPI, install/upgrade/uninstall, dan semua smoke Windows masih **belum diverifikasi**.
- Artefak final lokal: `AyoJamaah.Setup-2.8.0-local-test.exe`, 120.296.521 byte, SHA256 `f860fa816d82a0b99bd413a9354d19f75fcf8062d828b1ac07ddd7e0174636ba`; dan `AyoJamaah-2.8.0-local-test-win-x64.zip`, 105.636.684 byte/256 file, SHA256 `d8a7a574a98d0c37bccc5c84bab874bdd07f5b675294a28eb1e162441fb7b85b`. ZIP lolos CRC; hash `AyoJamaah.dll` di ZIP cocok dengan receipt final `1af4d30bfc279c5f381e591b53102bdc676c44d69cfe615b36d4803ccfd26c28`.

## Status dan arti hasil

**Regresi terkini:** 23 Oktober 2026, `12:24:17–12:25:42 +07:00`; seluruh **14 langkah** tercatat exit code `0`, termasuk **9 suite C# dengan assertion**. Portable kemudian diperiksa: metadata dan SHA256 cocok dengan hasil build. Bukti diturunkan dari JSON/log, bukan keberadaan EXE: [evidence portable terkini](evidence/portable-20261023-122417.json).

**Lifecycle dan typography:** reproduksi RED tersimpan, patch minimal, GREEN, dan rerun parent sudah direkonsiliasi. Lifecycle berubah dari 8 gagal menjadi 16/16 lulus; form diuji pada dua ukuran. **Dua review SPEC serta review kualitas/integrasi independen lulus**, pada snapshot yang cocok SHA256. Tidak ada blocking gap, temuan keamanan, atau kesalahan logika dalam lingkup review tersebut. GREEN dan review statis bukan acceptance pengguna atau persetujuan installer. [Rincian RED/GREEN](evidence/lifecycle-typography-20261023-122417.json) · [Verdict SPEC](evidence/independent-spec-20261023-122627.json) · [Verdict kualitas/integrasi](evidence/independent-quality-20261023-122627.json).

Baseline `08:50:30` tetap disimpan sebagai [bukti historis](evidence/portable-20261023-085030.json), bukan identitas payload terbaru. HEAD Git saat verifikasi: `9d364a9e6ad9e42098f2bc6a340f9c27357a5e17`; perubahan belum di-commit. SHA256 source yang benar-benar diuji tercatat di evidence terkini.

Target portable: `../dist/PrayerAutomation.WPF-lockscreen-test/PrayerAutomation.UI.exe`. Pertahankan seluruh folder; file EXE saja bukan paket lengkap. Source canonical berada di D:, C: hanya backup.

## Batas keselamatan suite

- Dijalankan sebagai **standard user**, bukan elevated.
- Tidak menjalankan aplikasi utama atau `SingleInstanceSmoke` karena profil lama memiliki auto-lock aktif.
- WPF diuji pada STA/Dispatcher terisolasi dengan pengaturan sintetis; tidak memanggil `Application.Run`/startup asli, scheduler native nyata, penguncian sesi atau setter personalisasi Windows.
- Pengujian backend/workflow memakai native-platform/store/scheduler boundaries terisolasi; file uji memakai folder scratch, bukan jurnal produksi.
- API probe hanya memeriksa dukungan dan indikator mode secara read-only. `supported=true` bukan bukti izin setter atau keberhasilan visual.
- Hash konfigurasi asli, isi dua lokasi jurnal, startup per-user dan indikator mode dibandingkan sebelum/sesudah safe suite: **tidak berubah** pada run terkini. Pengujian ini tidak mematikan opsi pengguna secara diam-diam.
- Lima flag tindakan pada fixture widget dibuat `false` dan diperiksa sebelum Window dibuat. Fixture form juga mematikan widget. Default produk tidak diubah untuk membuat tes terlihat aman.
- Tes geocoding memakai fixture/HTTP mock; tidak mengirim koordinat perangkat nyata.

Portable tetap membaca profil asli `%APPDATA%\PrayerAutomation\config.json` saat pengguna menjalankannya. Folder build baru **bukan profil kosong**. Jangan membuka EXE hanya untuk membaca versi atau memeriksa tema bila risiko auto-lock belum diterima.

**Batas riwayat isolasi:** harness terdahulu sempat memompa Dispatcher sebelum callback startup implisit dari constructor `Application` dibatalkan. Guard menemukan objek single-instance sudah terbentuk dan menghentikan replay; hash profil, jurnal, startup dan indikator mode yang dipantau tetap sama. Harness terkoreksi membatalkan callback yang tepat sebelum pump dan memeriksa objek startup tetap null. Bukti “tanpa startup prefix” hanya berlaku pada RED tervalidasi, GREEN, dan run final yang disebut, **bukan seluruh percobaan terdahulu**. Dampak sesi/native dari percobaan lama tidak dibuktikan hanya oleh hash. Insiden dan batasnya tercatat pada evidence lifecycle.

## Hasil terkini yang benar-benar dijalankan

| Langkah | Exit | Lingkup bukti |
|---|---:|---|
| Rust release tests | 0 | 8 tes, target GNU Windows x64, dependency locked/offline |
| CalendarSmoke | 0 | Round-trip Masehi/Hijriyah, panjang bulan, marker dan koreksi tampilan |
| LocationDetectionSmoke | 0 | Dua provider mock, normalisasi koordinat/timezone, disagreement dan minimisasi IP |
| OfflineGeocoderSmoke | 0 | Lookup GeoNames bundled; online consent/HTTPS/source gate dan HTTP mock |
| PrayerScheduleSmoke | 0 | Delapan metode, waktu turunan, offset manual dan filter reminder |
| PrayerUiLogicSmoke | 0 | Lima ringkasan hadis offline, determinisme, lifecycle logic dan safety gates |
| LockScreenBackendSmoke | 0 | Backend produksi dengan native boundary injected; Spotlight mode-only, Picture path/hash dan ownership |
| LockScreenWorkflowSmoke | 0 | Jurnal, fail-closed, backoff, in-flight Exit, deadline 60 menit, extension dan override sintetis |
| WidgetLayoutSmoke | 0 | Actual WPF layout, preview/Cancel/Save/tab, helper, bitmap marquee, control/text contrast |
| FormTypographySmoke | 0 | Actual WPF paragraf/copy, checkbox/accessible name, safety dinamis, error-text builder dan konten scroll |
| LockScreenApiSmoke read-only | 0 | Dukungan API dan indikator mode; tidak melakukan setter |
| WPF Release build | 0 | `0 Warning(s)`, `0 Error(s)` |
| Self-contained win-x64 publish | 0 | Portable di folder test, bukan installer |
| Git whitespace | 0 | `git diff --check`; bukan klaim working tree clean |

Jumlah suite C# dengan assertion: **9**. API probe read-only dilaporkan terpisah; jangan menghitungnya sebagai tes native write. `SingleInstanceSmoke` sengaja tidak dijalankan.

### Smoke 2.4.0 pada lingkungan build Termux

| Smoke | Exit | Lingkup bukti |
|---|---:|---|
| OfflineGeocoderSmoke | 0 | Lapisan Indonesia 258 rb titik + poligon, format nama provinsi Indonesia, perbatasan, negara terjemahan, consent/HTTPS/mock |
| LockScreenPolicySmoke | 0 | Penolakan `ManagedByPolicy` sebelum snapshot/journal, transaksi aktif tetap dipulihkan, kontrak nama GUID unik per transaksi dan kepemilikan managed tetap teruji |
| LocationDetectionSmoke | 0 | Dua provider jaringan, normalisasi koordinat/zona waktu, penanganan beda hasil, dan minimalisasi IP |
| UpdateLogicSmoke | 0 | Logika versi/manifest/planner/job, batas tunggu pemulihan 60 detik dengan retry 5 detik, timeout tidak menghapus jurnal, dan hitungan mundur pengingat tray |
| CalendarSmoke | 0 | Round-trip Masehi/Hijriyah, panjang bulan, observance/no-fast, koreksi, accessible name; dijalankan dari `/root` dengan `libprayer_core.so` Linux |
| PrayerUiLogicSmoke | 0 | Grouping Pengaturan, label "geser tanggal Hijriyah", gate lock screen, lifecycle, widget, kontras weekend turunan tema, grid empat tombol lock screen, tombol reset pabrik, dan pemulihan preview tema setelah ganti sumber kalender; dijalankan dari `/root` dengan `libprayer_core.so` Linux |
| WPF Release build x64 | 0 | `0 Warning(s)`, `0 Error(s)` setelah versi 2.4.0, pemulihan path GUID, alur updater hold/wait + Nanti saja, tombol lock screen sejajar, reset pabrik, dan perbaikan preview tema saat ganti sumber kalender; [log build](evidence/build-2.4.0-x64.txt) |
| Self-contained win-x64 publish | 0 | Portable di `/storage/emulated/0/Develop/AyoJamaah-build/portable-x64`; 485 file, 210 MB, metadata assembly `2.4.0.0`, `cmp` aset/DLL cocok dengan build output; [log publish](evidence/publish-2.4.0-x64.txt) |

Build/publish dijalankan lewat `proot-distro login debian` berisi .NET 10 SDK + Rust mingw; **bukan** `dotnet`/`cargo` native Termux. Wrapper `ayojamaah-build` sempat kena `MSBuild ThreadStateException: Unable to set thread priority`, sehingga log final memakai `dotnet build`/`publish` dengan `-m:1`, `-p:BuildInParallel=false`, `-p:UseSharedCompilation=false`, `MSBUILDDISABLENODEREUSE=1`, `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, dan `-p:EnableWindowsTargeting=true` (tanpa flag itu Linux SDK menolak target Windows dengan `NETSDK1100`); klaim ini bersandar pada log perintah dan artefak yang dihasilkan, bukan pada asumsi lingkungan.

Smoke .NET dijalankan lewat `dotnet <dll>`, bukan apphost, karena bind mount repo tidak mengizinkan eksekusi apphost. `CalendarSmoke` dan `PrayerUiLogicSmoke` awalnya berhenti pada assertion narasi/struktur yang sudah kedaluwarsa terhadap XAML 2.4.0; ekspektasi smoke diperbarui, lalu keduanya exit `0`. Keduanya memerlukan `libprayer_core.so` Linux di folder eksekusi `/root`; menjalankannya langsung dari bind mount gagal memetakan shared object. Ini **bukan** runtime WindowsDesktop: smoke WPF nyata (`WidgetLayoutSmoke`, `FormTypographySmoke`, smoke lock screen lama, dll.) masih tidak dijalankan di Termux dan statusnya tetap seperti tabel lama, bukan bukti 2.4.0.

**Pemulihan path GUID terkini** tidak mengganti verifikasi: seluruh langkah pada tabel di atas dijalankan ulang setelah perubahan dan exit `0`. Build dan publish x64 juga dijalankan ulang; portable akhir berisi 485 file/210 MB, metadata assembly `2.4.0.0`, dan `cmp` cocok untuk `AyoJamaah.dll`, `prayer_core.dll`, `sedang_sholat.png`, serta tiga berkas GeoNames terhadap sumber/build output. Build final 20 November 2026 pukul `13:03:29 UTC` dan publish final pukul `13:04:28 UTC`, dengan flag MSBuild di atas. Nama berkas kini dibuat dengan `NewTemporaryImageName`/`NewRestoreImageName` memakai prefix managed yang sama, sehingga `IsManagedFile`, cleanup orphan, dan penolakan penimpaan berkas yang sedang aktif tetap berlaku. Path unik memaksa Windows mengalokasikan slot cache baru; entri `Recent pictures` dapat bertambah dan tetap memerlukan penghapusan manual lewat Settings Windows seperti di [batas lock screen](LOCKSCREEN_LIMITATIONS_ID.md). Tidak ada klaim `visual=verified` dari log.

**Updater hold/wait dan “Nanti saja”:** `UpdateLogicSmoke` dijalankan ulang setelah penyesuaian terakhir dan menuruti batas 60 detik, retry 5 detik, timeout yang tidak menghapus jurnal, serta hitungan mundur pengingat yang mengikuti deadline atau status pemulihan. Menutup jendela saat menunggu membatalkan pembaruan dan mengembalikan penjadwalan normal tanpa menghapus jurnal. Tray tooltip, popup `ConfirmDialog`, dan tombol `Nanti saja` tidak dijalankan di Termux; yang terbukti adalah kebijakan waktu dan gerbang jurnal, bukan tampilan tray atau hasil visual Windows.

**Tombol dan tema di Pengaturan:** empat aksi lock screen kini berbagi satu grid dua kolom dua baris yang sejajar (`Coba gambar sholat`, `Kembalikan gambar semula`, `Hentikan pemulihan otomatis`, `Matikan fitur ini di PC ini`). Tombol lama **Pulihkan pengaturan dari cadangan** diganti **Reset pengaturan awal**: `SettingsStore.Reset()` menghapus `config.json`, `config.json.bak`, dan file `.tmp`-nya, lalu memakai default instal baru (KHGT) untuk sesi berjalan; log, unduhan, dan jurnal lock screen tetap. Anomali tema saat pindah sumber kalender tanpa menyimpan terjadi karena `ApplyCalendarSource` memanggil `_refreshDependentViews()`, yang memakai `ThemeId` tersimpan, bukan pilihan yang baru dipreview. Penambahan `_applyThemePreview(SelectedThemeId)` setelah refresh mempertahankan preview tema; `PrayerUiLogicSmoke` memeriksa urutan ini. `config.json.bak` tetap dibuat saat **Simpan**, tetapi tidak lagi dipulihkan lewat tombol di Pengaturan.

**Publikasi 2.4.0:** commit `4d6ab67` dan tag beranotasi `v2.4.0` sudah di-push ke `github` dan mirror `origin`. Workflow `Release` dari tag tersebut selesai sukses (run `44747832207`, 6m32s, semua langkah hijau) dan [GitHub Release v2.4.0](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.4.0) memuat 11 aset: installer EXE/ZIP, portable x64/x86, `SHA256SUMS.txt`, serta manifest JSON, tanda tangan `.sig`, dan delta ZIP untuk kedua arsitektur. Aset dibangun CI di Windows; ini bukan bukti instalasi, updater, atau tampilan visual di PC pengguna, dan tidak mengubah status `visual=unverified`.

### Hotfix 2.4.1 — kegagalan update dan jendela tertutup

Dua kegagalan 2.4.0 diperbaiki tanpa memindahkan tag `v2.4.0`: (1) `Dispatcher` dibaca dari thread latar setelah `ConfigureAwait(false)` pada progress pemulihan, auto-check, status `MainWindow`, dan aksi tray; (2) `ShowMainWindow()` memanggil `Show()` pada jendela yang sudah ditutup setelah `ReleaseAndShutdown()` gagal di tengah jalan. Perbaikannya: dispatcher ditangkap di thread UI, `InstallDeltaAsync`/`AbortUpdatePreparationAsync` tetap di thread UI sampai shutdown, cleanup shutdown dibungkus `try/finally` agar `Shutdown()` selalu dijalankan, jendela utama dibuat ulang lewat `CreateMainWindow()` bila tray membukanya setelah tertutup, dan tombol **Periksa lagi** aktif kembali setelah gagal. Assertion regresi ditambahkan ke `UpdateLogicSmoke`.

Pada sumber 2.4.1: WPF Release build x64 `0 Warning(s)`, `0 Error(s)`; `UpdateLogicSmoke`, `CalendarSmoke`, `PrayerUiLogicSmoke`, `LockScreenPolicySmoke`, `LocationDetectionSmoke`, dan `OfflineGeocoderSmoke` exit `0` (dua smoke terakhir dijalankan dari `/tmp` dengan `libprayer_core.so` Linux). `cargo fmt --all --check` exit `0`. Commit format `27600a7` membuat CI Rust kembali hijau (run `44806295719` sukses).

**Publikasi 2.4.1:** commit `21670ed` dan tag beranotasi `v2.4.1` sudah di-push ke `github` dan mirror `origin`; tag `v2.4.0` tidak dipindahkan. Workflow `Release` dari tag `v2.4.1` sukses (run `44806836665`, 6m22s) dan [GitHub Release v2.4.1](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.4.1) memuat 11 aset dengan pola sama seperti 2.4.0: installer EXE/ZIP, portable x64/x86, `SHA256SUMS.txt`, serta manifest JSON, `.sig`, dan delta ZIP kedua arsitektur. Ini tetap bukti build/smoke di Termux dan CI, bukan uji update 2.4.0 → 2.4.1 di Windows; status `visual=unverified` dan `update=unverified` pada PC pengguna tetap berlaku sampai log serta hasil uji dikirim.

### Rilis 2.4.2 — catatan rilis, changelog, dan preflight

Popup pembaruan kini menampilkan ringkasan dari `body` rilis terbaru saja, dengan `ScrollViewer` vertikal dan style global `App.xaml` (tanpa style scrollbar baru). Tombol **Riwayat perubahan** di halaman Tentang membuka `docs/CHANGELOG.md` dari resource tertanam, berisi semua versi dari 2.1.2 sampai 2.4.2. Preflight update mencoba pemulihan normal sekali, lalu memaksa jurnal lock screen ditutup dan tetap melanjutkan pembaruan bila verifikasi gagal; tidak ada tunggu 60 detik lagi. Pemasang NSIS menanyakan konfirmasi Ya/Tidak dengan default Tidak bila versi terpasang sama atau lebih baru pada instalasi manual; `/UPDATEMODE` dan silent mode melewati dialog agar updater otomatis tidak menggantung. Workflow `Release` mewajibkan `docs/release-notes/<versi>.md` dan memakainya sebagai `body_path`.

Pada sumber 2.4.2: WPF Release build x64 `0 Warning(s)`, `0 Error(s)` lewat proot Debian dengan `-m:1`, `-p:BuildInParallel=false`, `-p:UseSharedCompilation=false`, `-p:EnableWindowsTargeting=true`, dan toolchain Rust `/opt/cargo` + `/opt/rustup`. `UpdateLogicSmoke`, `CalendarSmoke`, `PrayerUiLogicSmoke`, `LockScreenPolicySmoke`, `LocationDetectionSmoke`, dan `OfflineGeocoderSmoke` exit `0`; smoke dengan native dijalankan dari `/root` memakai `libprayer_core.so` Linux dan `LD_LIBRARY_PATH`. `cargo fmt --all --check` exit `0`. `git diff --check` bersih. Makro `${AyoVersionCompare}` ditinjau statis (termasuk perbaikan pemulihan register stack dan kanonisasi segmen nol); `makensis` tidak dijalankan lokal agar tidak menghasilkan installer.

Uji workflow `Release` dari branch `master`: run `44834408908` gagal di `Build NSIS installer` karena penjaga `IfErrors` ditulis sebagai makro LogicLib (`${IfErrors}`); diperbaiki di commit `0f7c4f8` memakai perintah inti `IfErrors`. Uji ulang run `44834722704` sukses `5m53s`: validasi catatan rilis, publish portable x64/x86, receipt, installer NSIS, ZIP, delta bertanda tangan, dan upload artifact semuanya hijau. Langkah **Publish GitHub release** sengaja terlewat karena ref bukan `refs/tags/v*`, jadi rilis dan aset yang sudah ada tidak disentuh.

**Publikasi 2.4.2:** commit `cdc0bc6` dan tag beranotasi `v2.4.2` sudah di-push ke `github` dan mirror `origin`; tag `v2.4.0` dan `v2.4.1` tidak dipindahkan. Workflow `Release` dari tag `v2.4.2` sukses (run `44835744434`, `5m37s`) dan [GitHub Release v2.4.2](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.4.2) memuat 11 aset: installer EXE/ZIP, portable x64/x86, `SHA256SUMS.txt`, serta manifest JSON, `.sig`, dan delta ZIP kedua arsitektur. Body rilis berasal dari `docs/release-notes/2.4.2.md`, bukan `generate_release_notes`. Ini bukti build/smoke dan CI, bukan uji pembaruan 2.4.1 → 2.4.2 di Windows; status tersebut ditutup oleh acceptance PC pada 21 November 2026 di bawah.

**Status draft dan kanal internal:** rilis `v2.4.2` sudah diubah menjadi draft tanpa menghapus tag atau 11 aset; `GET /releases/latest` kini mengembalikan `v2.4.1`. Build uji dapat mengarahkan updater ke draft lewat `AYOJAMAAH_UPDATE_URL` dan `AYOJAMAAH_UPDATE_TOKEN`, tetapi keduanya hanya dibaca bila assembly dibangun dengan symbol `AYOJAMAAH_INTERNAL_UPDATE`. Token dikirim hanya ke `api.github.com`; redirect ke CDN diikuti tanpa `Authorization`, dan aset draft memakai URL API, bukan `browser_download_url`. Build stable tidak membaca ENV kanal ini dan tetap memakai `releases/latest`. Panduan lengkap ada di [kanal pembaruan internal](INTERNAL_UPDATE_CHANNEL.md). `UpdateLogicSmoke` exit `0` dengan assertion override, batas host, redirect, dan URL API aset. WPF Release build x64 tanpa symbol `0 Warning(s)`, `0 Error(s)`; build uji ber-symbol `AYOJAMAAH_INTERNAL_UPDATE` juga `0 Warning(s)`, `0 Error(s)`. Pemeriksaan biner: `GetEnvironmentVariable` tidak ada di DLL stable dan ada di DLL uji; nama variabel memang tetap tercantum sebagai konstanta, tetapi tidak dipanggil pada stable. Kanal ini sudah dibuktikan di Windows pada 21 November 2026; lihat acceptance di bawah.

### Acceptance Windows 2.4.2 — 21 November 2026

**Status akhir: `visual=verified`, `update=verified`** untuk kanal internal dan draft `v2.4.2`. Bukti berasal dari PC pengguna, bukan dari build Termux atau CI.

- **Draft dipulihkan:** release draft sempat terdiscard, lalu dibuat ulang dari tag `cdc0bc6` memakai 11 aset artifact workflow run `44835744434` (release ID `453384124`). Digest aset identik dengan aset lama; `GET /releases/latest` tetap `v2.4.1`.
- **Visual:** konfirmasi manual 5/5 lolos — changelog 2.1.2–2.4.2 terbuka, scrollbar ringkasan vertikal saja, kotak detail tanpa scrollbar, label “geser tanggal Hijriyah”, dan grid 2×2 empat tombol lock screen sejajar. Screenshot dan UIA ada di `visual-output\screenshots\` dan `visual-result.json`. Tiga smoke lolos: `UpdateLogicSmoke`, `PrayerUiLogicSmoke`, `LockScreenPolicySmoke`.
- **Tiga smoke visual gagal karena harness lama, bukan regresi aplikasi:** `AboutWindowSmoke` menuliskan `assembly=PrayerAutomation.UI` padahal `AssemblyName` produk adalah `AyoJamaah`; `WidgetLayoutSmoke` masih menuntut tinggi 40 DIP sementara `RequestedHeight` memakai 34; `FormTypographySmoke` masih mencari elemen geocoding online yang sudah dihapus dan margin lama. Kode produksi tidak diubah untuk mengatasi ini.
- **Patch kit 2,4 MB** diterapkan di PC ke `C:\qc-kit-2.4.2\smoke\`: DLL runtime WPF yang benar, `PrayerUiLogicSmoke.dll`, dan `UpdateLogicSmoke.dll` beserta sumber pendukung. Kit 420 MB tidak disalin ulang.
- **Update:** `update-check.ps1` melaporkan `accepted=true`, `before=2.4.1+dcc7f01…`, `after=2.4.2+cdc0bc6…`, `filesChecked=485`, `mismatches=0`, `timedOut=false`, `tokenPersisted=false`. Popup muncul dan tombol “Unduh dan pasang” diklik; aset diambil lewat URL API draft dengan token, redirect CDN tanpa `Authorization`. Skrip lokal perlu membuang metadata SemVer sebelum cast `[version]` di PowerShell 5.1; skrip di kit tidak diubah.
- **Installer manual:** pengguna mengonfirmasi `/UPDATEMODE` lanjut tanpa dialog dan konfirmasi versi sama/lebih baru pada instalasi manual berjalan OK di PC. Bersama bukti visual dan update di atas, cakupan uji 2.4.2 lengkap.
- **Batas:** ini membuktikan jalur draft/kanal internal, helper, dan installer. Sinkronisasi `DisplayVersion` (commit lokal `552804d`, disiapkan pada `v2.4.3`) belum diuji di PC. Tidak ada push, tag, workflow, atau publish baru dari sesi QC ini.
- **Persiapan 2.4.3:** nomor versi dinaikkan pada csproj dan NSIS, catatan rilis serta changelog ditambah, dan assertion harness visual diselaraskan dengan produk saat ini. Build WPF Release stable/ber-symbol serta smoke lokal lolos; aset, tag, rilis, dan uji PC untuk 2.4.3 belum dibuat.
- **Tindak lanjut harness 2.4.3:** putaran pertama `HANDOFF-PC.md` melaporkan 3 smoke gagal karena paket biner, bukan regresi: DLL produk di `smoke\` masih 2.4.2 dan `*.deps.json` masih mengunci 2.4.2 sementara harness sudah menaut ke 2.4.3, sedangkan `AboutWindowSmoke` kehilangan deklarasi `xmlns:sys`. Paket `handoff-fix/` berisi DLL produk 2.4.3 dan deps.json berhasil membetulkan `appVersion` serta `FileNotFoundException`. Putaran kedua menyisakan 3 FAIL baru: prefix `local` tanpa `;assembly=AyoJamaah`, batas tepi kiri teks widget yang mengabaikan ikon, dan assertion tipografi/form yang belum mengikuti margin produksi. Paket `handoff-fix2/` memulihkan `AboutWindowSmoke` dan assertion ikon widget, sehingga putaran ketiga menjadi 4 PASS / 2 FAIL. Dua FAIL terakhir murni assertion lama: `WidgetLayoutSmoke` perlu Pump setelah Cancel dan memeriksa tag tema tersimpan, sedangkan `FormTypographySmoke` memakai teks bantuan/margin produksi saat ini, menghitung grup koreksi `>= 7` karena ada editor Duha tambahan, serta melewati tangkapan layer tak terlihat yang memicu `RenderTargetBitmap(pixelWidth=0)`. Patch `handoff-fix3/` menyesuaikan harness saja; kode produksi tidak diubah. Hasil PC berikutnya tetap 4 PASS / 2 FAIL: assertion Cancel sudah lolos, tetapi `WidgetLayoutSmoke` berhenti karena `SMOKE_SCRATCH` belum disiapkan dan dialog “Batalkan perubahan” masih perlu diklik manual, sedangkan `FormTypographySmoke` menyisakan 2 FAIL karena `CorrectionsRow` masih `Collapsed` saat children diukur. Paket `handoff-fix4/` menyiapkan scratch di bawah `%LOCALAPPDATA%\PrayerAutomationSmoke\scratch`, men-*stub* `_promptUnsavedChanges` menjadi `Discard`, dan merealisasikan `CorrectionsRow` sebelum pengukuran. Kode produksi tetap tidak diubah pada putaran itu; hasil ulang PC masih ditunggu. Setelah itu, atas permintaan pemilik, jalur lokasi diselaraskan lagi: koordinat manual, pilihan nama lokal, perkiraan jaringan, dan GPS kini sama-sama mengisi nama, mdpl, zona waktu, lintang, bujur, dan metode hitung. Metode dipilih dari negara/zona dengan Muhammadiyah 99 dipertahankan bila sedang aktif di Indonesia. Handoff-fix5 lalu menguji perubahan itu di PC: semua jalur (manual, pencarian lima negara, jaringan, GPS) **PASS**, dan empat smoke tetap PASS. Dua FAIL tersisa murni harness: `WidgetLayoutSmoke` gagal pada pemeriksaan fail-closed karena `OutputDirectory()` menyamakan root scratch tanpa trailing separator, sedangkan `FormTypographySmoke` gagal pada assertion cakupan spacing. Paket `handoff-fix6/` menyamakan pemeriksaan root scratch dengan `Program.Main`, merealisasikan ulang `CorrectionsRow` pada setiap lebar layout, dan menambahkan angka aktual ke pesan gagal spacing. Hasil PC tetap 4 PASS / 2 FAIL, tetapi angka aktual menunjukkan hanya `groups=1` yang kurang (`containment=31`, `gaps=31`; `OutputDirectory` sudah lolos), dan assertion gabungan di fixture copy baru terbuka. Paket `handoff-fix7/` mengukur grup koreksi dari root konten yang sama dengan pengukuran spacing lain, memisahkan assertion duration/offline notice serta mencetak nilai aktualnya. Hasil PC naik jadi 5 PASS / 1 FAIL: `FormTypographySmoke` sudah PASS, sedangkan `WidgetLayoutSmoke` masih memanggil tombol `OfflineReverseGeocodeButton` yang sudah tidak ada di produksi. Paket `handoff-fix8/` menyelaraskan dua assertion geocoding dengan UI auto-fill lokasi; `GEOCODING PASS` tercapai, tetapi hasil masih 5 PASS / 1 FAIL karena `UiMinorSmoke.RunTop` menghitung posisi tengah dari `Width` (470) sementara WPF memakai `ActualWidth` (470.4), menghasilkan selisih 0,2 px yang melebihi toleransi 0,1 px. Paket `handoff-fix9/` memakai `ActualWidth`/`ActualHeight` untuk `expectedLeft`/`expectedTop` agar pembulatan DIP tidak dianggap regresi. Hasil PC: posisi `tc` lolos, tetapi FAIL bergeser ke `minimalist/tl` karena harness masih mengharapkan margin 12, sedangkan `ScheduleWidgetWindow.ApplyPlacement` memanggil `PlaceWidget(..., margin: 4)` dan `expected.Left` produksi adalah 4. Paket `handoff-fix10/` menyamakan konstanta margin harness menjadi 4 dan clamp menjadi `2 * margin` (8), serta memakai `ActualWidth`/`ActualHeight` pada clamp. Assertion `VerifyPurePlacement` tetap memakai margin eksplisit 12/0/-3 karena menguji fungsi murni. Hasil PC: `tc` dan `tl` lolos, tetapi FAIL bergeser ke `minimalist/tr` — `actual.Left=1062.4` dihitung produksi dari `Width` sebelum layout (469,6), sedangkan harness memakai `ActualWidth` (470,4) sehingga mengharapkan 1061,6. Paket `handoff-fix11/` membedakan basisnya: `tc` tetap memakai `ActualWidth` (WPF me-recenter setelah layout), sementara `tr`/`br` memakai `Width` dan `bl`/`br` memakai `Height` sebelum layout. Hasil PC: expected `tr` membaik dari 1061,6 menjadi 1062, tetapi masih FAIL karena `actual.Left=1062,4`; layar 1920×1200 memakai DPI 125%, sehingga WPF membulatkan 1062 DIP × 1,25 = 1327,5 menjadi 1328 px = 1062,4 DIP. Paket `handoff-fix12/` membulatkan expected ke piksel fisik memakai `VisualTreeHelper.GetDpi(actual)` sebelum membandingkan; toleransi 0,1 DIP tidak dilonggarkan. Hasil PC justru `tc` regresi (`actual=532,8`, `expected=537,6`) karena `DpiScaleX` sudah berupa faktor 1,25 tetapi dibagi 96 lagi menjadi 0,01302. Paket `handoff-fix13/` menghapus pembagian tersebut: regresi `tc` hilang dan kelima posisi `minimalist` lolos, tetapi `essential/tc` gagal (`actual=418,4`, `expected=417,6`) karena `Math.Round` default membulatkan `522,5` px ke 522 (ToEven), sedangkan WPF ke 523. Paket `handoff-fix14/` memakai `MidpointRounding.AwayFromZero` dan memberi toleransi Top sebesar setengah piksel fisik (`0,5 / physicalScale`) untuk menampung `minimalist/br` yang `Top`-nya 0,4 DIP dari nilai snap. Toleransi horizontal tetap 0,1 DIP. Kode produksi tidak diubah.

- **QC visual 2.4.3 ditutup 6/6 PASS:** PC menyelesaikan enam asumsi harness yang tersisa setelah fix14 lewat perbaikan lokal hanya pada `tests/WidgetLayoutSmoke/` (`UiMinorSmoke.cs`, `VisualAcceptanceSmoke.cs`, `WidgetSettingsInteractionSmoke.cs`): urutan combo posisi saat preview, editor Dhuha yang sengaja disembunyikan produksi, pembulatan tombol 25 DIP → 24,8 DIP, margin widget 12 → 4, opacity fixture inert, serta dua asumsi lama label preview/StartHidden. `visual-check.ps1` keluar dengan exit 0, `accepted=true`, `smokeOk=true`; `WidgetLayoutSmoke` PASS dengan `PASS: actual WPF layout distributes Essential static/marquee and aligns Minimalist content.` Patch PC `pc-harness-fixes.patch` (SHA-256 `d5dece04c534fb8e3f7d3ae4896cc716f0e9ebe666bc6e11322756e1efa87ff4`) sudah diverifikasi hash-nya, `git apply --check` bersih, diport ke repo Termux, dan build win-x64 **0 Warning(s) / 0 Error(s)**. Kode produksi WPF tetap tidak diubah. Uji manual fix5 (5 kota, jaringan, GPS) tetap PASS dan tidak diulang; `-CaptureApp` tidak dipakai. Pada saat QC ditutup belum ada push, tag, workflow `Release`, edit rilis, uji update `2.4.3`, atau publish.

- **Eksekusi rilis 2.4.3:** setelah perintah eksplisit, `master` dan tag annotated `v2.4.3` di-push ke `github`, lalu workflow `Release` di-dispatch dari ref tag tersebut. Run [`44950529529`](https://github.com/ASQAL90/PrayerAutomation/actions/runs/44950529529) selesai `success` (`head_branch=v2.4.3`, `workflow_dispatch`). Rilis [`v2.4.3`](https://github.com/ASQAL90/PrayerAutomation/releases/tag/v2.4.3) terbit `2026-11-21T21:20:24Z` sebagai `draft=false`, `prerelease=false`, dan menjadi `/releases/latest`; 11 aset diunggah (portable x64/x86, installer exe/zip, manifest+signature+delta x64/x86, dan `SHA256SUMS.txt`). Catatan rilis memakai `docs/release-notes/2.4.3.md` lewat `body_path`. Draft `v2.4.2` tetap `draft=true` dengan 11 aset dan tidak diubah. Belum ada uji update `2.4.3` yang dijalankan.

### Persiapan 2.5.1 — lokal, belum dirilis

Perubahan berikut disiapkan pada branch lokal dan belum di-push.

- Dataset v2 dibangun dari GeoNames `cities500`/`ID`/`alternateNamesV2` dan Kemendagri lewat `cahyadsn/wilayah`: global `237330` baris, Indonesia `257738` baris, dan `246211` kecocokan kabupaten/kota resmi. Sampel mdpl Copernicus GLO-90 memakai median jendela `3×3` untuk `303` baris global dan `305` baris Indonesia (300 terbesar tiap dataset plus delapan titik fokus); baris lain memakai `dem` GeoNames dengan `elevation_source`/`elevation_quality` yang sesuai. Aplikasi tidak memanggil layanan ketinggian saat berjalan.
- Pemeriksaan Python pada delapan titik contoh lolos: `Cibarusa`, `Cibarusah`, `Cileungsi`, `Cileungsir`, `Cicendo`, Jakarta, titik jaringan, dan titik GPS. Nama mirip tetap berdiri sendiri; GPS tetap memilih permukiman terdekat, bukan dipaksa menjadi `Cibarusa`.
- Aset final disalin ke `src/PrayerAutomation.UI/Data/geonames/` (`cities500.tsv.gz`, `indonesia.tsv.gz`, `indonesia.boundary.bin`, `NOTICE.txt`). Manifest paket opsional ada di `data/offline-data-manifest.json` dengan `schema=1`, `dataset_version=2`, snapshot `2026-11-22`, serta SHA-256 untuk `global.tsv.gz`, `indonesia.tsv.gz`, dan `indonesia.boundary.bin`.
- Kode baru/ubah: parser skema v2 dan peringkat nama pada `OfflineReverseGeocoder`, katalog `LocationDefaults`, unduhan terverifikasi `OfflineDataDownloadService`, checkbox izin/progres/pembatalan di Pengaturan, serta versi aplikasi/installer `2.5.1`. Daftar payload NSIS mengikuti nama `cities500.tsv.gz`.
- Optimasi ukuran: Tier 1 prune payload publish + scrub/remap `deps.json`; Tier 2 tray native `Shell_NotifyIconW` tanpa WinForms; installer NSIS tiga varian (universal/x64/x86).
- Verifikasi lokal memakai `proot-distro login debian` dengan `/opt/dotnet`: build WPF Release `win-x64` dan `win-x86` masing-masing `0 Warning(s)` / `0 Error(s)`; `OfflineGeocoderSmoke`, `LocationDefaultsSmoke`, dan `UpdateLogicSmoke` exit `0`. MSBuild sesekali memunculkan `ThreadStateException: Unable to set thread priority` pada proot; percobaan ulang dengan flag `-m:1`, `-p:BuildInParallel=false`, `-p:UseSharedCompilation=false`, `-p:EnableWindowsTargeting=true`, `MSBUILDDISABLENODEREUSE=1`, dan `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1` berhasil. Ini bukan build installer dan bukan uji Windows nyata.
- Belum dijalankan: enam smoke visual/PC, uji manual lima kota plus jaringan/GPS, uji unduh/batal/cache di Windows, dan uji pembaruan `2.4.3`. Tag data `data-v2`, tag `v2.5.1`, push, workflow `Release`, edit rilis, dan publish juga belum dilakukan.

Perintah PC untuk mengulang bagian lokal sebelum menerima handoff:

```bash
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64 -p:EnableWindowsTargeting=true
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x86 -p:EnableWindowsTargeting=true
dotnet tests/OfflineGeocoderSmoke/bin/Release/net10.0/OfflineGeocoderSmoke.dll
dotnet tests/LocationDefaultsSmoke/bin/Release/net10.0/LocationDefaultsSmoke.dll
dotnet tests/UpdateLogicSmoke/bin/Release/net10.0/UpdateLogicSmoke.dll
```


### PA-05 — resolver pustaka native

- `NativeLibraryPath` hanya menerima `prayer_core.dll`/`libprayer_core.so`/`libprayer_core.dylib` tepat di `AppContext.BaseDirectory`, menolak berkas kosong, symlink/junction, dan path di luar folder aplikasi.
- `NativePrayerCore` memasang `NativeLibrary.SetDllImportResolver` di static constructor sebelum `GetAbiVersion`; resolver mengembalikan `IntPtr.Zero` untuk pustaka selain `prayer_core` dan melempar `DllNotFoundException` bila berkas valid tidak ada (tidak ada fallback ke pencarian bawaan).
- Verifikasi lokal: build WPF Release x64 `0 Warning(s)`, `0 Error(s)` lewat proot Debian dengan toolchain Rust `/opt/cargo`; `UpdateLogicSmoke` PASS, termasuk uji folder kosong, berkas kosong, berkas di luar folder, dan assertion resolver terpasang. Build `CalendarSmoke` lokal menemui kegagalan bawaan (`LocationDefaults` tidak tersedia di csproj smoke itu), bukan regresi resolver.
- Belum dijalankan: uji runtime Windows untuk memastikan ABI dan resolusi path pada instalasi nyata.

### Pengerasan lanjutan — batas respons dan parser ringkasan
- `UpdateService` membatasi byte yang disimpan di memori: JSON rilis `MaxReleaseJsonBytes` (1 MiB), manifest `MaxManifestBytes` (512 KiB), tanda tangan `MaxSignatureBytes` (16 KiB). `ReadBoundedBytesAsync` memeriksa `Content-Length` lalu menghitung byte saat streaming; kelebihan mengembalikan `null`/array kosong sehingga pembaruan dibatalkan (fail-closed).
- `ReleaseNotesParser` memakai `RegexOptions.NonBacktracking` untuk kelima regex dan memotong body ke 64 KiB sebelum diurai.
- Verifikasi lokal: `UpdateService.cs` + dependensi dikompilasi terpisah di proot Debian (`0 Warning(s)`, `0 Error(s)`); `UpdateLogicSmoke` dibangun ulang dan PASS, termasuk assertion sumber untuk ketiga batas dan uji input berulang/200 KB pada parser.
- Belum dijalankan: build WPF/Rust penuh dan uji pembaruan nyata di Windows.


### Pengembangan 2.7.0 — pemilih lokasi via peta (rilis 26 November 2026)

- Rilis `v2.7.0` diterbitkan lewat workflow `Release` setelah PR #17 di-merge ke `master`; aset installer universal/x64/x86, portable x64/x86, delta pembaruan, dan `SHA256SUMS.txt` tersedia di halaman rilis.

- Branch `feature/2.7.0-map-picker` berangkat dari commit rilis `81f12c4` dan menaikkan versi ke `2.7.0`. Tombol peta inset ditambahkan di kolom **Nama Lokasi** tanpa menggabungkan tombol jaringan/GPS.
- Pemilih memakai WPF + marker/grid offline; tile OSM langsung dimuat saat dialog dibuka karena kotak **Tampilkan tile peta online** aktif secara default. Menghapus centang menghentikan dan membersihkan tile; tombol **Muat peta online** dihapus. Tidak ada WebView2, package peta baru, atau perubahan payload installer.
- Verifikasi statis di Termux: `git diff --check`, parse XML untuk seluruh XAML, pemeriksaan handler, serta uji round-trip Mercator dan pembungkusan tile dengan Python.
- Verifikasi via `dotnet` di container proot Debian (`/opt/dotnet`, MSBuild `-m:1 -nodeReuse:false`): `MapPickerSmoke` **PASS**; `PrayerUiLogicSmoke` **PASS** (dua suite, dengan `SkipRustBuild=true` dan `prayer_core.dll` yang sudah dibangun); build WPF Release x64 dengan `-p:Arch=x64 -p:RustTarget=x86_64-pc-windows-gnu -p:EnableWindowsTargeting=true` **0 error**. Satu-satunya warning ialah `NU1900` karena metadata kerentanan NuGet tidak dapat diunduh (jaringan terbatas), bukan masalah kode.
- **Perbaikan popup pasca-uji lokal:** wheel zoom berpusat di kursor, drag-pan dengan ambang 3 px dan pergeseran tile yang sudah dimuat, daftar hasil pencarian ditutup setelah seleksi, textbox/checkbox izin mengikuti style form Pengaturan, serta badge zoom persentase (zoom 15 = `100%` pada tampilan awal) dengan latar `SurfaceBrush` dan border tema. Assertion baru untuk kelima perilaku ditambahkan ke `PrayerUiLogicSmoke`.
- **Kursor dinamis:** `MapCursorFactory` membuat kursor 32×32 saat runtime (pin merah untuk siap menaruh titik, kaca pembesar `+` hijau untuk zoom in, `−` merah untuk zoom out) memakai `CreateIconIndirect`; pan memakai `Cursors.SizeAll`. Kursor zoom kembali ke pin setelah ±450 ms. Tidak ada aset biner atau package baru, dan kegagalan pembuatan kursor jatuh ke `Cursors.Cross`.
- **Tombol lokasi saat ini:** tombol ikon crosshair 32×32 di sudut kanan atas peta memanggil `DeviceLocationService.DetectAsync()` lebih dulu; bila perangkat tidak tersedia, ia memakai `LocationDetectionService.DetectNetworkLocationAsync()` dan `Midpoint`. Izin yang ditolak tidak di-fallback diam-diam: status menjelaskan penolakan dan pengguna dapat mengklik peta. Titik yang ditemukan langsung menjadi titik sementara yang bisa ditetapkan.
- **Tampilan awal dan zoom:** dialog menempatkan pin pada koordinat form saat dibuka, memakai nama form bila ada dan menampilkannya di kotak pencarian serta status, lalu membuka di zoom 15. Bila nama form kosong, `DescribeInitialPoint` mencari permukiman terdekat dari dataset offline. Baseline badge persentase kini zoom 15 = `100%`; tombol `−`/`+` dan badge sama tinggi 30 px, dengan glyph zoom diperbesar.
- **Pin penanda:** titik yang dipilih digambar sebagai pin merah dengan ujung pin tepat di koordinat klik (bukan titik biru), memakai geometri yang sama dengan kursor pin.
- **Izin tile:** tombol **Muat peta online** dihapus. Kotak **Tampilkan tile peta online** aktif secara default sehingga peta langsung tampil; menghapus centang menghentikan permintaan dan membersihkan layer tile tanpa menutup peta offline.
- Verifikasi ulang setelah perbaikan pada 26 November 2026: build WPF Release x64 `0 Warning(s)`/`0 Error(s)`; `PrayerUiLogicSmoke` **PASS** dan `MapPickerSmoke` **PASS** dari salinan di `/root`; `git diff --check` bersih; XAML `LocationMapDialog.xaml` lolos parse XML. Assertion kursor memeriksa pemakaian `MapCursorFactory.Pin/ZoomIn/ZoomOut`, `Cursors.SizeAll`, timer reset, dan generasi `CreateIconIndirect`; assertion lokasi memeriksa tombol, `DetectAsync`, fallback `DetectNetworkLocationAsync`, dan `Midpoint`; assertion tampilan awal memeriksa `InitialZoom = 15`, `ApplyInitialSelection`, pin dari `_centerLatitude`, dan nama form `LocationNameBox.Text.Trim()`; assertion izin memastikan `LoadOnlineTilesButton` sudah tidak ada, kotak tile aktif secara default di konstruktor, dan hapus centang menghentikan tile; assertion penanda memastikan pin merah dan ujung pin di koordinat klik; assertion nama awal memastikan `MapSearchBox.Text = initialName` dan fallback `DescribeInitialPoint`.
- Paket uji lokal self-contained win-x64 dibangun ulang **setelah** perbaikan, kursor, tombol lokasi saat ini, pin awal, badge zoom, tile online default, pin merah, dan nama awal: `/storage/emulated/0/Download/AyoJamaah-2.7.0-local-test-x64.zip`, 98 MB, 241 file, SHA256 `2d0a271917466b4cc7858e63443f92aa9e9bd273fcd5fcf933040eedbdfb58f9`. Paket lama (`c9d767b1…`, `7ec8af67…`, `341d8c48…`, `41a489d2…`, `b4da8db3…`, `51cae5a3…`) sudah diganti. Ini build Rust target GNU, bukan MSVC seperti CI.
- Mock desain kursor tersedia di `/storage/emulated/0/Download/mock-kursor-peta.png` (render lokal, bukan aset aplikasi).
- Belum dijalankan: uji visual/manual pada DPI 96/144 dan verifikasi installer/portable di mesin Windows. CI Windows (`Build aplikasi (Release, x64)`, `Analyze C#`, `Analyze Actions`, `CodeQL`, `rust-core`) lulus pada commit rilis; PR #17 sudah di-merge ke `master`, tag `v2.7.0` dibuat, dan workflow `Release` menerbitkan installer, portable, delta, serta `SHA256SUMS.txt` pada 26 November 2026.

### Rilis 2.7.1 — 27 November 2026

- Branch `release/2.7.1` berangkat dari `master` `88c2437` dan menaikkan versi ke `2.7.1`. Pin peta kini memakai kotak `26 x 28.5` sesuai geometri kursor dengan titik putih `7.2`, dan timer teks berjalan widget berubah dari `80 ms` ke `40 ms`; label gerakan menjadi **Berjalan — bergerak halus**.
- `docs/release-notes/2.7.1.md` dan entri `docs/CHANGELOG.md` ditambahkan; tautan unduhan di `README.md`, `docs/README.md`, dan `site/index.html` diperbarui ke `2.7.1`. Rilis `v2.7.0` beserta asetnya tidak diubah.
- Assertion smoke ditambahkan: `PrayerUiLogicSmoke` memeriksa `MapMarker` `26 x 28.5` dan titik `7.2`; `WidgetLayoutSmoke` memeriksa interval timer `40 ms`.
- CI di PR #22 lulus: `rust-core` (19 dtk), `Build aplikasi (Release, x64)` (55 dtk), `Analyze Actions` (38 dtk), dan `Analyze C#` pada run `45948566954`. PR #22 di-merge ke `master` sebagai `27310b6`.
- Smoke WPF tidak dijalankan ulang di Termux karena tidak ada runtime Windows/proot pada sesi ini; assertion baru akan dieksekusi bersama smoke lain pada pemeriksaan Windows berikutnya.
- Tag `v2.7.1` dibuat dan workflow `Release` (`45948920019`, environment `release` disetujui) menerbitkan installer universal/x64/x86, portable x64/x86, delta pembaruan, dan `SHA256SUMS.txt` pada 27 November 2026. `v2.7.1` tercatat sebagai **Latest**; unduhan `AyoJamaah-win-x64.zip` lolos `sha256sum -c` terhadap `SHA256SUMS.txt`.
- Dokumentasi third-party diselaraskan ke GeoTimeZone 7.0.0 dan TimeZoneConverter 8.0.1: lisensi versi baru ditambahkan, hash DLL/resource dan isi `GeoTimeZoneData.zip` dicatat, input TBB diperbarui ke `2026f`, dan penjelasan lookup diganti dari geohash ke geometri polygon. Kenaikan ukuran `GeoTimeZone.dll` 3,5 MB → 26,4 MB didokumentasikan sebagai konsekuensi data boundary yang lebih presisi.

### Rilis 2.5.4 — 24 November 2026

- Tag `v2.5.3` dibuat sebelum perbaikan tampilan riwayat perubahan (PR #14) masuk, jadi versi dinaikkan ke `2.5.4` dengan `docs/release-notes/2.5.4.md` sebagai body rilis.
- `ReleaseNotesWindow` tidak lagi memotong bullet pada 220 karakter dan membersihkan tanda Markdown; `ReleaseNotesParser` memakai batas item 1200 karakter. Catatan rilis 2.5.2/2.5.3 dipecah menjadi baris pendek.
- Verifikasi lokal: build WPF Release x64 berhasil, `UpdateLogicSmoke` build + run PASS, semua baris pada `docs/release-notes/2.5.2.md` dan `2.5.3.md` ≤ 220 karakter.
- Run Release `v2.5.3` (`45331805259`) dibatalkan agar hanya satu rilis baru yang menunggu approval.

### Rilis 2.5.3 — 24 November 2026

- Tag `v2.5.2` dibuat di `24cc63a` sebelum PR #11 (batas respons + `NonBacktracking`) dan PR #12 (PA-05 resolver native) masuk ke `master`. Keduanya sudah merged di `72f12b8`, jadi nomor versi dinaikkan ke `2.5.3` agar paket rilis memuat seluruh perbaikan; `docs/release-notes/2.5.3.md` menjadi body rilis.
- Verifikasi lokal untuk 2.5.3: `app_version()` = `2.5.3`, build WPF Release x64 `0 Warning(s)`/`0 Error(s)`, build + run `UpdateLogicSmoke` PASS dengan assertion versi, catatan rilis 2.5.3, batas respons, parser waktu-linear, dan resolver native. `makensis` 3.11 dengan payload dummy sudah lolos untuk NSIS; kompilasi tanpa `-DAPP_VERSION` tetap gagal sesuai rancangan.
- Belum dijalankan pada PC Windows: smoke install/upgrade/uninstall, halaman data uninstall NS-04, `/UPDATEMODE` versus `/D=`/`/NCRC`, dan uji runtime `prayer_core` pada instalasi nyata.
- Status rilis: lihat catatan status di `security-tier0-patches/README.md` untuk approval environment `release` dan hasil unggah aset.

### Persiapan 2.5.2 — lokal, belum dirilis

- NS-07: `installer/build_installer_nsis.py` membaca `<Version>` dari `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj` lalu meneruskannya sebagai `-DAPP_VERSION`/`-DAPP_VERSION_QUAD`; `AyoJamaah.nsi` tidak lagi menyimpan nomor versi dan berhenti dengan pesan jelas bila `makensis` dijalankan tanpa define tersebut.
- NS-02: `/UPDATEMODE` dicocokkan sebagai satu argumen utuh dengan pembatas spasi, dan `/D=` ditolak di `CheckUnsafeCommandLine` sebelum halaman pertama.
- NS-04: halaman `un.UninstallDataPageCreate` menawarkan simpan pengaturan dan data (default) atau hapus semuanya. Penghapusan hanya berjalan pada pilihan kedua dan tidak menyentuh jurnal lock screen karena guard `un.onInit` sudah menolak uninstall selama pemulihan tertunda.
- Verifikasi lokal: `python3 -m py_compile installer/build_installer_nsis.py` lolos; `app_version()` mengembalikan `2.5.2`; `makensis` 3.11 (include Debian lewat `NSISDIR`) mengompilasi `AyoJamaah.nsi` dengan payload dummy dari daftar berkas receipt, dan kompilasi tanpa `-DAPP_VERSION` berhenti pada pesan yang disengaja.
- Verifikasi lanjutan sudah dicatat di bagian 2.5.3: build WPF/Rust dan `UpdateLogicSmoke` lokal lulus, tag `v2.5.2` sudah di-push, dan workflow `Release` sudah dijalankan. Masih belum dijalankan di Windows: install/upgrade/uninstall nyata dan verifikasi visual halaman uninstall.

### Instrumentasi first-open kalender (2.4.0)

- Titik ukur ada di `MainWindow.RefreshCalendarViews()` saat pemanggilan pertama dari `EnsureCalendarViewsLoaded()`. Stopwatch terpisah untuk `RenderGregorianYear` dan `RenderHijriYear`, lalu satu baris `AppLogger.WriteInfo("calendar.first-open", "gregorianMs=… hijriMs=… totalMs=… source=civil|khgt")` per proses. Tidak ada perubahan layout atau area kalender 12 bulan.
- Cara ukur yang disyaratkan: proses aplikasi baru, profil/config sama, buka tab Kalender lewat tray (`App.OpenCalendar()`), baca satu baris tersebut; ulang untuk sumber `civil` dan `khgt` pada data yang sama. `CalendarSmoke` hanya menguji logika domain dan inspeksi sumber, jangan memakai angkanya sebagai first-open UI.
- **Status:** instrumen terpasang dan build Release lolos, tetapi angka belum diukur karena WPF tidak bisa dijalankan di lingkungan build ini. Ambang performa belum ditetapkan; akan diajukan setelah angka dari PC target tersedia.

### Bukti tampilan, bukan acceptance seluruh monitor

- Delapan tema: pemeriksaan control/state `368`, rasio minimum `5.095:1`, kegagalan `0`.
- Teks ter-render: pemeriksaan `10.920`, rasio minimum `4.673:1`, kegagalan `0`.
- Helper koreksi: `64` pemeriksaan style/ukuran/font/warna normal dan disabled.
- Marquee bitmap: `64` frame, string pendek/produksi, viewport full/narrow, raster DPI `96/144`; frame kosong `0`, entry sisi kanan diperiksa.
- Timer, perubahan jam/countdown, offset preservation dan rotasi putaran diperiksa dalam harness. Lima transisi putaran runtime dipicu dekat batas dan dicatat; ini bukan rekaman seluruh tick.

**Batas marquee:** render DPI bitmap bukan perubahan DPI layout window pada monitor nyata. Sampling offset/transform bukan bukti seluruh tick `AdvanceMarquee` saat wrap dan penggantian konten. Hidden-text baseline/reference ROI serta actual per-monitor DPI belum diperiksa. Jangan mengubah bukti `64/64` menjadi klaim semua kombinasi font/monitor/wrap sudah diterima.

### Notifikasi proses lama

Log lama `prayerautomation-all-text-contrast-green.log` berakhir exit `1`: control brushes lulus tetapi teks ter-render memiliki `120` kegagalan, termasuk putih di atas putih. Nama file “green” tidak berarti hasil lulus. Log run terkini mencatat nol kegagalan. Ini perbandingan hasil tersimpan, bukan tes ulang proses lama.

### Perapian form: RED lalu GREEN

- Paragraf memakai font `14 DIP`, line step `20 DIP`, `BlockLineHeight`, wrapping, dan rata kiri. Petunjuk memakai margin kiri/kanan `3`, atas `4`, bawah `8 DIP`; label field mempertahankan tata letak field.
- Keterangan lokasi, consent online, widget, tema, startup dan opsi Windows diringkas. Tujuh label checkbox memakai paragraf wrap dengan jarak dari glyph; nama aksesibilitas diperiksa pada kontrol aktual.
- Alasan keselamatan Windows tetap berasal dari `safety.Message`. Status scheduler non-null tetap tampil terpisah; pesan default tidak ditampilkan dua kali. Tes tidak menghapus alasan keselamatan demi teks pendek.
- Petunjuk koreksi dan dua jalur error jadwal kini memakai style yang sama; warna error tema dipertahankan. Builder error diuji memakai pesan sintetis, tanpa memaksa native failure atau menulis log produksi.
- RED awal mencatat `87` assertion gagal. RED khusus dua gap reviewer mencatat petunjuk koreksi/error belum seragam; GREEN terkini memiliki nol kegagalan.
- Layout aktual `940×650` dan `1180×820 DIP`, DPI layout `96`: masing-masing `33` paragraf dan `12` label field diperiksa; bagian bawah dapat dicapai dengan scroll.

**Batas visual form:** screenshot konten panjang tidak berarti semua kontrol muat sekaligus dalam viewport. Pada lebar 940 DIP, nama metode di ComboBox tertutup tampak terpotong; bentuk/lebar kontrol lama dipertahankan. Tepi sebagian tombol `+` perlu acceptance visual pengguna. Screenshot 1180 DIP adalah composite dengan keterbatasan capture, bukan bukti seluruh form bebas clipping atau semua DPI diterima.

## Metadata dan isi payload terkini

- Apphost EXE dan native DLL: AMD64, PE32+.
- Manifest: `requestedExecutionLevel=asInvoker`, `uiAccess=false`.
- Runtime bundled: `Microsoft.NETCore.App 10.0.9` dan `Microsoft.WindowsDesktop.App 10.0.9`.
- `480` berkas; verifier tidak menemukan helper/admin/script yang dilarang dalam payload.
- EXE/DLL/PDB managed cocok SHA256 dengan build output pada pemeriksaan tersebut.
- Rust DLL, ikon, PNG dan GeoNames cocok dengan sumber aset. PNG `1920×1080`; data GeoNames `171.572` baris.
- Tujuh fungsi native C ABI **murni** benar-benar dimuat/dipanggil dengan fixture sintetis. Tidak memanggil Windows lock-screen/session API.

Hash penting ada pada [JSON evidence terkini](evidence/portable-20261023-122417.json). Hash itu mengidentifikasi payload run `12:24:17`; publish berikutnya perlu verifier baru. Load DLL dan manifest tidak membuktikan PC bersih atau kebijakan organisasi mengizinkan tindakan.

## Rekonsiliasi temuan reviewer

| Temuan | Bukti saat dicatat | Hasil verifikasi terkini |
|---|---|---|
| Startup completion menimpa draft/visibility; baseline awal null hilang | RED tervalidasi: 8/16 kasus gagal pada continuation produksi | `CompleteWidgetStartup` menjaga draft, baseline saved-enabled, manual-hide dan shutdown. GREEN tersimpan dan parent rerun masing-masing 16/16; startup prefix tidak dijalankan |
| JSON fixture memakai `reminders_enabled`, bukan mapping `enabled` | Default reminder true; unknown key masuk extension data | Key sekarang `enabled=false`; guard lima flag tindakan sebelum constructor. Fixture utama juga set lima flag eksplisit; guard RED exit 1 kemudian GREEN |
| Motion aktual dan initial-null rollback belum dicakup | Coverage interaksi sebelumnya | Checkbox/motion/Cancel/Save/tray, initial-null, saved-disabled, manual-hidden dan shutdown dicakup 16 kasus aktual |
| Petunjuk koreksi dan dua error paragraphs tidak seragam | Dua assertion RED typography reviewer | Shared help style/error builder, warna error tetap; current FormTypographySmoke exit 0 |
| Actual wrap/per-monitor DPI/reference bitmap belum lengkap | Coverage marquee | Sample bitmap dan lima forced runtime wraps lulus; hidden-text/reference ROI, seluruh tick dan layout DPI monitor nyata tetap belum diterima |

Source produk lifecycle cocok dengan hash GREEN tersimpan; harness bertambah guard/diagnostik dan sudah dijalankan ulang oleh parent. Snapshot post-fix berisi 12 file dengan SHA256 yang cocok. Scan statis terarah tidak menemukan pola secret/injection pada file/diff yang diperiksa; itu bukan audit keamanan penuh. Dua reviewer SPEC lulus terpisah: form dan lifecycle/guard. Reviewer kualitas/integrasi juga lulus tanpa temuan keamanan atau kesalahan logika. Saran nonblocking: timer/offset dapat diperiksa langsung di fixture startup yang sama; replay saat ini menguji penyelesaian sukses, bukan cabang exception. Batas ComboBox 940 DIP tetap catatan visual yang belum diterima pengguna, bukan bukti acceptance.

## Reproduksi pengembang: hanya suite terisolasi

Dari root source dengan .NET SDK/Rust/linker yang cocok:

```bash
cargo test --workspace --release --locked --offline --target x86_64-pc-windows-gnu
dotnet run --project tests/WidgetLayoutSmoke/WidgetLayoutSmoke.csproj --configuration Release
dotnet run --project tests/FormTypographySmoke/FormTypographySmoke.csproj --configuration Release
dotnet run --project tests/PrayerUiLogicSmoke/PrayerUiLogicSmoke.csproj --configuration Release
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj --configuration Release
dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -r win-x64 --self-contained true -o dist/PrayerAutomation.WPF-lockscreen-test
git diff --check
```

Periksa keselamatan harness sebelum menjalankannya bila source berubah. Jangan mengganti command dengan `dotnet run` project UI atau `SingleInstanceSmoke`. Build/publish harus setelah perubahan source; installer hanya setelah instruksi eksplisit pengguna.

## Verifikasi dokumentasi

Panduan dan diagram aktif diperiksa terpisah dari aplikasi. Review screenshot panjang menemukan URL Sources yang melebar akibat CSS terpotong. Check yang diperketat berhasil RED (exit `1`), CSS dipulihkan dari template lokal lengkap, lalu struktur dan browser lulus ulang (exit `0`).

- `9` dokumen, `60` tautan lokal, dan struktur `4` HTML diperiksa: tidak ada link/fragment/ID rusak pada versi guide ini.
- Sitasi panduan: strict + verbatim evidence lulus; ledger dokumentasi memakai ID yang sama, tanpa kandidat riset yang tidak dikutip.
- Browser Edge headless dengan profil scratch terpisah: `4` layout untuk dua diagram pada lebar `1280/520` px; tidak ada overlap kolom/teks atau URL yang melewati content box, navigasi fragment bekerja, tanpa dependency web.
- Screenshot first-fold terbaru diperiksa pada flow aplikasi 520 px dan flow lock-screen 1280 px: tidak tampak overlap atau clipping horizontal; peringatan tetap terbaca. Screenshot penuh lock-screen 520 px dari koreksi CSS terdahulu tetap bukti historis. Section lain diperiksa secara DOM, bukan review screenshot menyeluruh.

Ringkasan mesin: [document-verification.json](evidence/document-verification.json). Struktur/sitasi dan empat layout browser diperiksa ulang setelah pembaruan guide; evidence mengikat hasil ke hash dokumen dan membedakannya dari pemeriksaan lama. Ini bukti dokumentasi, bukan pengujian aplikasi utama atau native setter.

## Verifikasi paket offline 2.9.0

- `OfflineDataDownloadService` menulis unduhan baru ke `%LOCALAPPDATA%\AyoJamaah\offline-data\pack` dan menyalin `dataset_version` manifest ke `installed.json`. Cache v3 lama di `offline-data\v2` dipindahkan saat cache pertama kali dibaca; folder lama dibersihkan setelah unduhan baru aktif.
- `IsUpdateAvailableAsync` membandingkan `dataset_version` lalu snapshot manifest. Kontrol unduh hanya aktif bila paket belum lengkap atau manifest lebih baru; kegagalan jaringan tidak membuka kontrol.
- Status paket lengkap menyebut lokasi, batas wilayah, dan zona waktu. Label lama yang hanya menyebut “paket akurasi global (tanggal)” dihapus.
- Assertion statis ditambahkan di `AdditionalReminderSmoke` untuk folder netral, migrasi, dan gating versi. Assertion juga memeriksa bahwa `DownloadFullDataCheckBox_Changed` hanya memanggil `UpdateOfflineDataControls()` saat `_offlineDataDownloadCancellation` kosong, dan bahwa `DownloadFullData_Click` menonaktifkan `DownloadFullDataCheckBox` serta membiarkan tombol unduh aktif (`DownloadFullDataButton.IsEnabled = true`) sebagai tombol batal. Build UI proot dan smoke test Windows belum dijalankan; unduhan nyata, migrasi cache pada mesin pengguna, dan tampilan kontrol nonaktif masih harus diuji di Windows.

## Build 2.9.8 — 13 Desember 2026 (proot Debian, build-only)

- Cakupan kode: dialog riwayat sepuluh sel + karantina 48 jam/200 MB, penghentian rotasi `cache-unproven`, rekonsiliasi varian pasca-restore, pembacaan pohon cache mesin, dan jendela **Perbaiki mode layar kunci…**.
- Build WPF: `dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64` → **0 error**, 2 warning `NU1900` (indeks NuGet tidak terjangkau, bukan kode).
- Build smoke yang menyentuh perubahan: `LockScreenBackendSmoke` **0 error, 0 warning**; `LockScreenHistoryDialogSmoke` **0 error**, 2 warning `NU1900`; `LockScreenDeadlineSmoke` **0 error**. Seluruh smoke lain juga dikompilasi ulang pada 13 Desember (compile-only): `AdditionalReminderSmoke`, `LockScreenWorkflowSmoke`, `LockScreenPolicySmoke`, `UpdateLogicSmoke`, `FormTypographySmoke`, `WidgetLayoutSmoke`, `AboutWindowSmoke`, `LockScreenApiSmoke` — semuanya **0 error**; warning yang muncul hanya `NU1900` atau baseline tipografi.
- Pemeriksaan ulang menutup dua sisa kode: `LockScreenHistoryGrid` (grid 8 kolom yang sudah digantikan sepuluh sel tetap) dihapus beserta assertion lamanya, dan pohon cache mesin kini benar-benar hanya dibaca — jalur tulis `RefreshMosqueVariants`/`ReconcileVariantsForMaster` hanya menyentuh pohon pengguna.
- Publish portable x64 self-contained: pratinjau 239 berkas, `prune_publish.py --arch x64` PASS (16 berkas dihapus, 176,12 → 157,54 MiB). `AyoJamaah.exe` FileVersion **2.9.8.0**.
- ZIP uji: `AyoJamaah-2.9.8-mode-repair-test-win-x64.zip`, **75.584.142 byte**, 239 berkas, `unzip -t` bersih, SHA-256 `88ac09d0299f2d4478de270997d800c016128cf3472c3f9543c6687243906c38`.
- **Tidak dijalankan:** seluruh smoke test (butuh Windows/WPF), P/Invoke perbaikan LockApp, WinRT `LockScreen` setter, UAC/helper izin, installer, dan uji visual tiga mode. Status tetap `verification=build-only visual=unverified`.

### Build 2.9.8 tahap 2 — 13 Desember 2026 (perbaikan pemulihan + jendela ditulis ulang)

- Cakupan kode: A1–A12 dan B1–B3 dari rencana perbaikan 2.9.8 — pemulihan memasang gambar milik pengguna sebelum flag mode, artwork aplikasi tidak pernah jadi sumber pemulihan, jurnal terblokir tidak ditutup diam-diam, jendela Perbaiki mode ditulis ulang sesuai mock yang disetujui, blok perbaikan dipindah ke Pengaturan tambahan, dan log enumerasi diringkas.
- Aturan pemilihan sumber pemulihan dipisah ke `LockScreenRestoreSourcePolicy.cs` dan dipakai backend. Smoke baru `tests/LockScreenRestorePolicySmoke` (target `net10.0`, tanpa WPF) **dijalankan di proot Debian** → `PASS: restore source policy installs only proven user-owned images and blocks everything else.` Smoke `LockScreenPolicySmoke` (juga `net10.0`) dijalankan ulang → **PASS**.
- Build WPF: **0 error** (hanya 2 warning `NU1900`). Smoke Windows-target dikompilasi ulang: `LockScreenBackendSmoke`, `LockScreenHistoryDialogSmoke`, `LockScreenDeadlineSmoke`, `LockScreenPolicySmoke`, `LockScreenWorkflowSmoke`, `AdditionalReminderSmoke`, `UpdateLogicSmoke`, `FormTypographySmoke`, `WidgetLayoutSmoke`, `AboutWindowSmoke`, `LockScreenApiSmoke` — semuanya **0 error**.
- Publish portable x64 self-contained → `prune_publish.py --arch x64` **PASS** (16 berkas dihapus, 176,17 → 157,58 MiB), 239 berkas setelah prune, `AyoJamaah.exe` FileVersion **2.9.8.0** (penanda UTF-16LE `2.9.8.0` ditemukan).
- ZIP uji: `AyoJamaah-2.9.8-restore-fix-test-win-x64.zip`, **75.599.025 byte**, 239 berkas, `unzip -t` bersih, SHA-256 `065c56948d11b61e4d1c8744f8e5ba612a694d87e81409f65019e266f8181689` (sidecar `.sha256` disertakan).
- **Tidak dijalankan:** smoke yang butuh Windows/WPF, P/Invoke perbaikan LockApp, WinRT `LockScreen` setter, UAC, installer, dan seluruh uji visual. Status tetap `verification=build-only visual=unverified`.

### Build 2.9.8 tahap 3 — 14 Desember 2026 (status kebijakan dan kegagalan perbaikan)

- Cakupan kode: status kebijakan tidak terbaca dipisahkan dari “tidak dikelola”; apply terjadwal berhenti dengan `PendingVerification` sebelum snapshot, apply, atau jurnal baru; panel selesai dicabut setelah pemeriksaan gagal; kegagalan `SecurityException`, `ArgumentException`, `NotSupportedException`, `Win32Exception`, dan kegagalan I/O dari tindakan perbaikan dilaporkan tanpa menutup aplikasi; ekspor diagnostik dan log menulis `tidak dapat dipastikan`/`state=unreadable`; predicate penyelesaian meminta argumen kebijakan eksplisit.
- Smoke host: `LockScreenPolicySmoke` dan `LockScreenRestorePolicySmoke` PASS. Regresi baru mencakup kelima gerbang layanan dengan status kebijakan tidak terbaca, predicate kegagalan yang dapat dipulihkan, dan teks ekspor/log.
- Matriks serial: WPF Release x64 dan x86, ditambah 20 proyek smoke selain `SingleInstanceSmoke`, **0 error**. Dua puluh satu build **0 warning**; satu build (`LockScreenRestorePolicySmoke`) memuat warning lama `CS0067` pada shim `DispatcherTimer.Tick`.
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt --all --check` PASS, clippy `-D warnings` PASS, `cargo test --workspace --release --locked` 14/14 PASS.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`. Kegagalan awal pada skrip matriks berasal dari `LD_PRELOAD` proot yang tidak dapat dipakai `git` Termux, bukan whitespace.
- Publish x64 self-contained: 239 berkas setelah prune (175,51 MiB menjadi 156,91 MiB; 16 berkas dihapus: PDB, assembly tak terpakai, dan simbol native). PE machine `0x8664`, FileVersion `2.9.8.0`.
- Enrichment timezone pada salinan publish: `cities500.tsv.gz` 237.330 baris, `indonesia.tsv.gz` 257.738 baris, total 495.068 baris diperbarui, 0 gagal.
- Receipt payload x64: 239 berkas, `ui_dll_sha256=3625b8fdf609a80a1ef4fa0116a15990ac9cb28122fd91cd3ee1721f9e7b9653`. Receipt divalidasi dua kali: pada folder publish dan pada hasil ekstrak ZIP.
- ZIP uji: `AyoJamaah-2.9.8-restore-final-test-win-x64.zip`, 75.417.029 byte, 239 berkas, SHA-256 `1ecd7681fb700cea21783367b5b3d9e8b45f7185bd4f06a14ef43cb568ec99f4`. `unzip -t` melaporkan tidak ada error, dan sidecar cocok dengan hash ZIP.
- Berkas pendamping di folder unduhan: `AyoJamaah-2.9.8-restore-final-TEST-NOTES.txt`, `...-receipt-x64.json`, `...-prune-x64.json`, dan `...-evidence.json`.
- **Tidak dijalankan:** paket ZIP belum dijalankan di Windows. Seluruh isi bagian ini adalah bukti build dan pemeriksaan arsip di host Debian.
- **Tidak dijalankan:** smoke WPF/Windows yang membutuhkan runtime, WinRT, P/Invoke, UAC, LockApp, installer, dan seluruh uji visual. Status tetap `verification=build-only visual=unverified`.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenPolicySmoke/LockScreenPolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
dotnet run --project tests/LockScreenHistoryDialogSmoke/LockScreenHistoryDialogSmoke.csproj -c Release
```

`tests/SingleInstanceSmoke` menjalankan produk dengan profil nyata; tinjau dulu sebelum dijalankan.

### Build 2.9.8 tahap 4 — 14 Desember 2026 (perbaikan dari uji PC)

- Cakupan kode: apply berhenti sebelum mengubah apa pun bila Windows tidak memberi gambar sebelumnya yang bisa dibuktikan; stream native yang tidak bisa dicocokkan ke registry Creative tetap dipakai sebagai bridge selama isinya bukan artwork aplikasi; jurnal `no-verified-source` pada Spotlight atau Slideshow ditutup dengan mengembalikan flag mode saja; tombol uji bisa dipakai lagi setelah pembatalan eksplisit; tombol jendela Perbaiki mode digambar setelah pemeriksaan selesai; penyegaran tiga detik berhenti membangun ulang daftar langkah; warna baris mengikuti tema; label **gambar sholat aktif** hanya untuk mode Picture; tata letak Pengaturan tambahan memakai kolom tombol dan callout.
- Regresi baru di `LockScreenRestorePolicySmoke`: `VerifyUnverifiedCaptureSkipsApplyAsync` (apply berhenti tanpa jurnal), `VerifyBlockedDynamicJournalReleasesModeAsync` (Spotlight dan Slideshow dilepas lewat flag; kebijakan terkelola dan tidak terbaca tetap ditolak), `VerifyBlockedPictureJournalStaysBlockedAsync` (jurnal Picture tetap terblokir). `Task3PolicySmoke.VerifyTestApplyResumesAfterCancellationAsync` memeriksa uji satu menit setelah pembatalan eksplisit.
- Smoke host: `LockScreenPolicySmoke` dan `LockScreenRestorePolicySmoke` PASS.
- Matriks serial: WPF Release x64 dan x86, ditambah 20 proyek smoke selain `SingleInstanceSmoke`, **0 error** dan **0 warning** pada 22 build.
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt` PASS, clippy `-D warnings` PASS, `cargo test --workspace --release --locked` 14/14 PASS.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- Publish x64 self-contained: 239 berkas setelah prune (175,52 MiB menjadi 156,92 MiB; 16 berkas dihapus). PE machine `0x8664`, FileVersion `2.9.8.0`.
- Enrichment timezone pada salinan publish: 495.068 baris diperbarui, 0 gagal.
- Receipt payload x64: 239 berkas, `ui_dll_sha256=9cf6cb487801ae861b0b55ac09eeb4c23d56ad1155d5cc9c60bd5cf984eef358`. Receipt divalidasi pada folder publish dan pada hasil ekstrak ZIP.
- ZIP uji: `AyoJamaah-2.9.8-uiux-fix-test-win-x64.zip`, 75.419.136 byte, 239 berkas, SHA-256 `bb60a022be25d36d54e00c9acc2e5d2613fe7dbb145592893e63a353af557e2d`. `unzip -t` tidak menemukan error, dan sidecar cocok dengan hash ZIP.
- Berkas pendamping di folder unduhan: `AyoJamaah-2.9.8-uiux-fix-TEST-NOTES.txt`, `...-receipt-x64.json`, `...-prune-x64.json`, dan `...-evidence.json`.
- **Tidak dijalankan:** paket ZIP belum dijalankan di Windows. `MatchesSpotlightAssetFolder`, `IsDynamicApplySourceUnchanged`, dan `TryRestoreDynamicModeAsync` berada di backend khusus Windows, jadi hanya terverifikasi kompilasi.
- **Tidak dijalankan:** smoke WPF/Windows yang membutuhkan runtime, WinRT, P/Invoke, UAC, LockApp, installer, dan seluruh uji visual. Status tetap `verification=build-only visual=unverified`.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenPolicySmoke/LockScreenPolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
dotnet run --project tests/PrayerUiLogicSmoke/PrayerUiLogicSmoke.csproj -c Release
```

### Build 2.9.8 tahap 5 — 14 Desember 2026 (keluhan UI dan perpindahan mode dari uji PC)

- Cakupan kode: tombol langkah tidak lagi menelan klik saat pemeriksaan status berjalan; perpindahan mode dan cadangan state Spotlight tahap 1 tetap bisa dijalankan saat jurnal terblokir; panduan langsung pindah ke tahap 2 setelah **Cadangkan & reset**; tombol kategori, tombol langkah, dan kotak centang memakai gaya kontrol aplikasi; daftar langkah, baris status, dan catatan langkah diperbarui di tempat; callout **Gambar lama masih tampil?** menjadi satu baris; dialog riwayat menyegarkan sendiri tiap tiga detik.
- Regresi baru di `LockScreenRestorePolicySmoke`: `VerifyRecoveryActionScope` sekarang memeriksa `AllowsModeSwitch` untuk Picture/Slideshow/Spotlight saat jurnal terblokir dan `AllowsStageOnePrep`; `VerifyGuidedRepairXamlConstraints` memeriksa callout satu baris, `BasedOn` gaya tombol, latar jendela, dan `VerifyHistoryDialogRefreshesItself` memeriksa timer serta pemakaian ulang kartu.
- Matriks serial (`matrix-298.sh`): WPF Release x64 dan x86 PASS, 20 proyek smoke selain `SingleInstanceSmoke` PASS.
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt` PASS, clippy `-D warnings` PASS, `cargo test --workspace --release --locked` PASS.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** tampilan jendela, perpindahan mode nyata, WinRT, LockApp, UAC, dan DPI campuran. Status tetap `verification=build-only visual=unverified`.
- Bukti yang masih diminta dari PC: ekspor diagnostik setelah perpindahan mode dan restore, screenshot jendela Perbaiki mode pada tema terang dan gelap, serta cuplikan dialog riwayat sebelum dan sesudah gambar aktif berganti.

### Build 2.9.8 tahap 6 — 15 Desember 2026 (keluhan UI dan uji gambar sholat)

- Cakupan kode: empat tombol lock screen menjadi grid dua baris dua tombol; callout **Layar kunci tidak sesuai mode?** memuat tombol **Perbaiki mode layar kunci…**; label **gambar sholat aktif** hanya muncul bila jurnal pemulihan aktif menunjuk berkas yang sama; salinan perbaikan Picture dengan provenance pengguna (sumber pengguna, path dan hash cocok) diterima sebagai gambar sebelumnya; path gambar aktif pindah ke tooltip kotak pratinjau; daftar kategori dan panel **Catatan langkah** bisa digulir; tombol **Tutup** kembali memakai gaya tombol aplikasi; **Muat ulang LockApp** tanpa proses berjalan menjawab dengan panduan Win+L; **Cadangkan & reset** tanpa state lokal Spotlight melanjutkan ke Tahap 2.
- Regresi baru di `LockScreenRestorePolicySmoke`: `VerifyAppliedImageTagRequiresJournal`, `VerifyRepairCopyRequiresUserProvenance`, `VerifyLockAppReloadWithoutProcessIsNotAFailure`, dan `VerifySpotlightResetWithoutLocalStateIsNotAFailure`. `VerifyGuidedRepairXamlConstraints` memeriksa callout, jarak label kotak centang, tooltip pratinjau, scrollbar catatan, dan gaya tombol Tutup. `PrayerUiLogicSmoke` memeriksa grid dua baris dan tombol perbaikan di dalam callout. `LockScreenBridgeSmoke` memeriksa salinan perbaikan berprovenance dan menolak salinan tanpa provenance, hash berubah, atau artwork aplikasi.
- `LockScreenDeadlineSmoke` sekarang ikut mengompilasi `LockScreenRepairEvidencePolicy.cs`, `LockScreenRepairProvenanceStore.cs`, `LockScreenRepairCopyPolicy.cs`, dan `LockScreenRepairRecoveryPolicy.cs` karena backend memakai aturan provenance salinan perbaikan.
- Matriks serial (`matrix-fix3c.sh`): WPF Release x64 dan x86 PASS, 20 proyek smoke selain `SingleInstanceSmoke` PASS (22 build).
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt --check` PASS, `cargo clippy -- -D warnings` PASS, `cargo test --workspace --release --locked` PASS pada target host (14 test). Binary test target `x86_64-pc-windows-gnu` tidak dapat dieksekusi di Linux (`Exec format error`), jadi yang dijalankan adalah test host.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** tampilan jendela, WinRT, LockApp, UAC, installer, dan DPI campuran. Status tetap `verification=build-only visual=unverified`.
- Bukti yang masih diminta dari PC: screenshot tata letak Pengaturan tambahan dan jendela Perbaiki mode pada tema terang dan gelap, hasil **Coba gambar sholat (1 menit)** setelah perbaikan Picture, hasil **Muat ulang LockApp** tanpa proses berjalan, hasil **Cadangkan & reset** tanpa state lokal Spotlight, serta ekspor diagnostik bila ada yang gagal.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenHistoryDialogSmoke/LockScreenHistoryDialogSmoke.csproj -c Release
dotnet run --project tests/PrayerUiLogicSmoke/PrayerUiLogicSmoke.csproj -c Release
```

### Build 2.9.8 tahap 7 — 15 Desember 2026 (perataan blok layar kunci dan catatan Menunggu Spotlight)

- Cakupan kode: area gambar layar kunci tetap dua kolom, tetapi kedua kolom kini duduk di satu baris grid induk tanpa `RowSpan`. Kolom kanan memakai baris terakhir bertinggi `*` untuk kotak **Layar kunci tidak sesuai mode?**, jadi tepi bawah kotak itu mengikuti tepi bawah deretan tombol di kolom kiri. Pratinjau di kolom kiri memakai baris `*` supaya tingginya menyesuaikan sisa ruang. Tinggi tombol tidak diubah.
- Jendela perbaikan: label **Pilih mode yang bermasalah…** memakai `HorizontalAlignment="Left"`, blok **Mode Windows saat ini** menjadi kotak 258×44 dengan dua baris rata kiri tanpa wrapping, dan nama mode memakai `LockScreenModeNames.Short` (Picture, Slideshow, Spotlight, atau “tidak dapat dipastikan”). `Describe` tetap dipakai di daftar kategori dan teks status.
- Spotlight tanpa aset: `VerifySpotlightRestored` mengembalikan alasan baru `PendingSpotlightAssets` bila `Assets` dan `StagedAssets` sama-sama kosong. Pemeriksaan itu berjalan setelah jurnal, mode, gambar aktif, dan status kebijakan dibaca, tetapi sebelum pencocokan creative. `LockScreenRepairLogText.For` menulis awalan **Menunggu:** untuk keadaan itu, **OK:** untuk hasil benar, dan **Belum berhasil:** untuk kegagalan lain. Tidak ada penulisan mode atau gambar, dan panel **✓ Perbaikan selesai** tetap butuh bukti aset.
- Seam uji: konstruktor `LockScreenModeRepair` menerima `spotlightAssetCounter` opsional, dipakai baik oleh `Inspect()` maupun `VerifySpotlightRestored()`. Regresi baru: `VerifyLockScreenColumnsShareTheBottomLine` dan `VerifySpotlightPendingAssetsMessage` di `LockScreenRestorePolicySmoke`, serta `VerifySpotlightPendingAssetsAsync` di `LockScreenBackendSmoke`.
- Matriks serial (`matrix-fix4.sh`): WPF Release x64 dan x86 PASS, 20 proyek smoke selain `SingleInstanceSmoke` PASS (22 build). Setelah penyederhanaan XAML terakhir, x64 dan x86 dibangun ulang dan keduanya PASS.
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt --check` PASS, `cargo clippy -- -D warnings` PASS, `cargo test --workspace --release --locked` PASS pada target host (14 test).
- `LockScreenBackendSmoke` hanya dikompilasi; target `net10.0-windows10.0.26100.0` tidak bisa dieksekusi di Linux.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** tampilan jendela, WinRT, LockApp, UAC, installer, dan DPI campuran. Status tetap `verification=build-only visual=unverified`.
- Bukti yang masih diminta dari PC: screenshot tata letak Pengaturan tambahan sesudah callout digeser, screenshot jendela perbaikan pada tema terang dan gelap, hasil perintah PowerShell pemeriksa aset Spotlight, serta ekspor diagnostik bila catatan langkah masih tidak sesuai.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
dotnet run --project tests/PrayerUiLogicSmoke/PrayerUiLogicSmoke.csproj -c Release
```

### Build 2.9.8 tahap 8 — 15 Desember 2026 (bukti per mode dan perataan callout)

- Cakupan kode: panel selesai tidak lagi memakai hitungan aset Content Delivery Manager. Spotlight dinilai dari gambar aktif yang cocok dengan berkas sah di `LockScreen_O` atau creative terdaftar; Slideshow dari gambar aktif yang cocok dengan salah satu slot A–G. Tombol **Muat ulang LockApp** hanya dorongan, jadi proses LockApp tidak perlu berjalan saat jendela diperiksa. Picture memakai provenance persisten dan hash isi, bukan penanda sesi, sehingga bukti tidak hilang saat jendela dibuka ulang. `LockScreenRepairFailureReason.PendingSpotlightAssets` berganti nama menjadi `PendingSpotlightEvidence`, dan pesan **Menunggu** menjelaskan bukti yang belum ditemukan.
- Panel status jendela perbaikan mendapat baris **Bukti mode** yang menyebut berkas slot yang cocok. Baris itu tetap ada di daftar dan hanya disembunyikan saat kosong, sehingga jumlah baris tidak berubah ketika mode berganti. Di Pengaturan, callout **Layar kunci tidak sesuai mode?** dipindah ke baris terakhir setinggi isinya dengan `VerticalAlignment="Bottom"`; sisa ruang diletakkan di atasnya sehingga tidak ada rongga di dalam kotak. Kotak **Mode Windows saat ini** di jendela perbaikan menjadi 258×52 agar descender “g” pada Spotlight tidak terpotong.
- Pengaturan tambahan: enam baris bantuan per pengingat dihapus, dan kalimat tentang jadwal pengingat dipindah ke kolom **Pengulangan pengingat tambahan**. Jarak bawah baris jam menjadi 4 piksel. Ini perubahan tata letak; tidak dicatat di CHANGELOG atau release notes.
- Regresi baru di `LockScreenRestorePolicySmoke`: `VerifySpotlightWithoutImageEvidenceWaits`, `VerifySpotlightSlotEvidenceCompletes`, `VerifySlotEvidenceRejectsApplicationArtwork`, `VerifySlideshowRingEvidenceCompletesWithoutLockApp`, `VerifyPictureProvenanceMatchesByContentHash`, dan `VerifySlotMatchRejectsReparsePoints`. Uji slot berjalan di direktori cache terinjeksi dan memeriksa berkas konkret yang cocok. `Task3PolicySmoke` memeriksa ulang `IsSlideshowComplete` dan `IsSpotlightComplete` tanpa parameter LockApp atau hitungan aset. `LockScreenModeRepairSmoke` menyelaraskan skenario pending, sedangkan `AdditionalReminderSmoke` mengunci penghapusan baris bantuan dan keberadaan catatan jadwal sekali saja.
- Matriks serial (`matrix-fix5.sh`): WPF Release x64 PASS, 20 proyek smoke selain `SingleInstanceSmoke` PASS (21 build). Setelah penyuntingan terakhir pada jendela perbaikan, `extra-fix5.sh` membangun ulang WPF x64, WPF x86, `LockScreenRestorePolicySmoke`, dan `LockScreenBackendSmoke`; semuanya PASS.
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic. Setelah penyuntingan terakhir, `AdditionalReminderSmoke`, `PrayerUiLogicSmoke`, dan `LockScreenRestorePolicySmoke` dibangun dan dijalankan ulang; hasilnya PASS. Uji slot membuat symbolic link dan lulus di host ini; pada Windows tanpa hak membuat link, bagian reparse itu mencatat SKIP, sedangkan pencocokan master tetap dijalankan.
- Rust: `cargo fmt --check` PASS, `cargo clippy -- -D warnings` PASS, `cargo test --workspace --release --locked` PASS pada target host (14 test).
- `LockScreenBackendSmoke` hanya dikompilasi; target `net10.0-windows10.0.26100.0` tidak bisa dieksekusi di Linux. `PrayerScheduleSmoke` juga compile-only karena memuat `prayer_core.dll` Windows.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** tampilan jendela, WinRT, LockApp, UAC, installer, dan DPI campuran. Status tetap `verification=build-only visual=unverified`. Kesetaraan byte antara `GetImageStream` dan berkas slot O belum dibuktikan; karena itu pemeriksaan juga menerima path gambar aktif yang berada di dalam slot O.
- Bukti yang masih diminta dari PC: screenshot callout Pengaturan setelah digeser, kotak mode pada mode Spotlight, tata letak Pengaturan tambahan tanpa baris bantuan, panel **Bukti mode** saat Spotlight aktif, hasil **Selesaikan reset** pada Spotlight yang berjalan, dan hasil Slideshow tanpa LockApp berjalan.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
dotnet run --project tests/AdditionalReminderSmoke/AdditionalReminderSmoke.csproj -c Release
```

### Build 2.9.8 tahap 9 — 15 Desember 2026 (alur perbaikan, izin uji, dan sumber pemulihan slot)

- Cakupan kode: kategori jendela perbaikan diambil sekali dari mode Windows pertama yang terbaca dan tidak lagi diubah oleh penyegaran tiga detik. Pilihan pengguna di panel kiri mengunci kategori itu. Tombol **Periksa status sekarang** tidak lagi dinyalakan dan dimatikan saat refresh, sehingga kursor tidak berkedip di sekitarnya.
- Bukti Spotlight menerima tiga sumber: berkas sah di slot O, creative yang terdaftar, dan hash stream yang dirender Windows. Keputusan dipisah menjadi selesai, menunggu, dan tanpa bukti. Status **Menunggu** dipakai saat Windows belum punya gambar yang bisa dicocokkan; **Belum berhasil** hanya untuk penolakan yang nyata.
- Sumber pemulihan mode dinamis tidak lagi memakai stream yang berisi gambar bawaan Windows. `img100.jpg` ditolak berdasarkan hash dan path, lalu salinan diambil dari slot cache sesuai urutan Windows: Spotlight memakai O, Z, lalu A–G; Slideshow memakai Z lalu A–G. Salinan dibaca tanpa hak tulis, disimpan sebagai berkas ber-hash, dan ditolak bila cocok dengan artwork aplikasi. Jenis jembatan baru `CacheSlot` diterima oleh `LockScreenRestoreSourcePolicy` dan `LockScreenRestoreStore.ValidateCurrentImages`.
- Tombol **Coba gambar sholat (1 menit)** hanya berjalan dengan izin yang sudah tersimpan. Bila kotak izin dicentang tetapi belum disimpan, handler menulis `lock-screen.test.gate result=skipped reason=unsaved-consent`, menampilkan dialog dengan pilihan **Simpan pengaturan** dan **Batalkan perubahan**, lalu berhenti. Tombol **Bersihkan riwayat gambar layar kunci** sekarang hanya bergantung pada pekerjaannya sendiri.
- Ekspor diagnostik menambah path gambar aktif (disanitasi), hash berkas, hash stream, jumlah berkas di slot O, dan teks bukti Spotlight.
- Regresi baru di `LockScreenRestorePolicySmoke` lewat `Fix6PolicySmoke`: kategori tidak berpindah setelah mode berganti, gerbang uji dan riwayat, urutan slot prioritas, salinan slot yang benar-benar dibaca dari disk (slot O lebih dulu, berkas slot tetap di tempat, Z dipakai bila O ditolak, Slideshow tidak memakai O), penerimaan `CacheSlot` dan penolakan artwork, tabel keputusan bukti Spotlight, serta wiring jendela dan Pengaturan.
- Matriks serial (`matrix-fix6.sh`): WPF Release x64 PASS, WPF Release x86 PASS, dan 20 proyek smoke selain `SingleInstanceSmoke` PASS (22 build, `MATRIX_RESULT=0`).
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt --check` PASS, `cargo clippy -- -D warnings` PASS, `cargo test --workspace --release --locked` PASS pada target host (14 test).
- `LockScreenBackendSmoke` dan `PrayerScheduleSmoke` hanya dikompilasi; keduanya memuat target Windows atau `prayer_core.dll` Windows sehingga tidak bisa dieksekusi di Linux.
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** tampilan jendela, WinRT, LockApp, UAC, installer, dan DPI campuran. Status tetap `verification=build-only visual=unverified`. Kesetaraan byte antara `GetImageStream` dan berkas slot O, serta apakah Windows tetap menampilkan layar biru setelah salinan slot dipakai, belum dibuktikan.
- Bukti yang masih diminta dari PC: screenshot kategori yang tetap di Spotlight setelah **Jadikan Picture sekarang**, rekaman kursor di sekitar tombol Periksa status, dialog izin belum tersimpan, tombol riwayat setelah **Reset pengaturan awal**, ekspor diagnostik berisi hash stream dan slot O, serta hasil layar kunci setelah uji satu menit di mode Spotlight.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/LockScreenRestorePolicySmoke/LockScreenRestorePolicySmoke.csproj -c Release
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
dotnet run --project tests/LockScreenDeadlineSmoke/LockScreenDeadlineSmoke.csproj -c Release
```

### Build 2.9.8 tahap 10 — 15 Desember 2026 (dialog perubahan dan pengingat saat sesi terkunci)

- Cakupan kode: handler X dan minimize memakai `ConfirmUnsavedSettingsChanges()` sebelum menyembunyikan jendela. `TrySaveSettings()` tidak lagi dipanggil diam-diam pada dua jalur itu; penyimpanan setelah konfirmasi Keluar tetap dipertahankan. Tombol **Coba pengingat** memakai templat dan menit di form tanpa menyimpan pengaturan.
- `ReminderDeliveryLogic.Decide` memisahkan pengingat yang belum jatuh tempo, dapat tampil, dan harus ditunda. Sesi yang terkunci menunda pengingat sholat; status kunci yang tidak terbaca tidak menahan popup. `SessionUnlock` memanggil `FlushDeferred()`, yang menampilkan pesan dan jam aslinya walaupun waktu sholat sudah lewat. Menonaktifkan pengingat membersihkan antrean. Antrean tidak dipersistenkan.
- `ReminderPopup` menerima callback `onShown` yang dipanggil dari `Place()` setelah `Opacity = 1`. Log `reminder.show` dan `reminder.additional.show` karena itu baru ditulis saat popup benar-benar terlihat, bukan saat masih dalam antrean. `reminder.deferred` dicatat saat penundaan, sedangkan status nonaktif hanya dicatat ketika berubah.
- Regresi baru: `UnsavedChangesSmoke` menambah `minimize-prompt` untuk draft valid dan memastikan Cancel tidak menulis pengaturan. `AdditionalReminderSmoke` menguji batas jendela waktu, sesi terkunci/tidak diketahui, format templat bersama, callback setelah popup terlihat, wiring buka kunci, tombol Coba pengingat, dan isi diagnostik. Uji `minimize-prompt` hanya dikompilasi karena memerlukan WPF Windows.
- Matriks serial final (`matrix-fix7.sh`): WPF Release x64 PASS, WPF Release x86 PASS, dan 20 proyek smoke selain `SingleInstanceSmoke` PASS (22 build, `MATRIX_RESULT=0`).
- Sepuluh smoke executable host PASS: AdditionalReminder, Calendar, LocationDefaults, LocationDetection, LockScreenPolicy, LockScreenRestorePolicy, MapPicker, OfflineGeocoder, UpdateLogic, dan PrayerUiLogic.
- Rust: `cargo fmt --check` PASS, `cargo clippy -- -D warnings` PASS, `cargo test --workspace --release --locked` PASS pada target host (14 test).
- `git diff --check` bersih dengan `env -u LD_PRELOAD`.
- **Tidak dijalankan:** dialog WPF, popup pada desktop dan setelah buka kunci, WinRT, LockApp, UAC, installer, dan DPI campuran. Status tetap `verification=build-only visual=unverified`.
- Bukti yang masih diminta dari PC: dialog Simpan/Buang/Kembali pada X dan minimize, skenario tema bersama sumber kalender, popup dari **Coba pengingat**, popup tertunda setelah Win+L beserta log `reminder.deferred`/`reminder.show`, dan pengingat tambahan beserta `reminder.additional.show`.

Perintah yang harus dijalankan di Windows/CI:

```powershell
dotnet build src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release -p:Arch=x64
dotnet run --project tests/UnsavedChangesSmoke/UnsavedChangesSmoke.csproj -c Release -- all "$env:LOCALAPPDATA\PrayerAutomationSmoke\scratch\unsaved"
dotnet run --project tests/AdditionalReminderSmoke/AdditionalReminderSmoke.csproj -c Release
```

### Build 2.9.8 tahap 11 — 16 Desember 2026 (redesign Pengaturan)

- Cakupan kode: commit `26c6319` mengganti susunan Pengaturan menjadi bagian **Tema dan widget** dengan tiga kolom, memisahkan **Pengingat waktu sholat** ke bagian tersendiri, serta mengganti tombol contoh menjadi **Tampilkan contoh popup**. Kotak **Diagnostik popup pengingat** hanya berisi penjelasan statis dan tombol contoh.
- Regresi baru: `WidgetLayoutSmoke` memeriksa nama container, lebar tiga kolom, penempatan kontrol, isi callout, dan klik preview yang tidak menyimpan pengaturan atau mengubah jadwal. `AdditionalReminderSmoke` memeriksa label tombol baru dan perilaku preview.
- Build WPF Release x64 PASS dan x86 PASS. Lima proyek smoke yang relevan, yaitu `AdditionalReminderSmoke`, `PrayerUiLogicSmoke`, `WidgetLayoutSmoke`, `FormTypographySmoke`, dan `UnsavedChangesSmoke`, berhasil dikompilasi. `AdditionalReminderSmoke` dan `PrayerUiLogicSmoke` juga berhasil dijalankan sebagai smoke host.
- Pemeriksaan XML `MainWindow.xaml`, pemeriksaan statis hierarki Pengaturan, pemeriksaan tautan lokal pada delapan berkas dokumentasi yang berubah, parse HTML, dan `git diff --check` PASS.
- **Tidak dijalankan:** runtime WPF, visual pada Windows, berbagai DPI dan lebar layar, serta pengujian langsung popup di desktop. Status tetap `verification=build-only visual=unverified`.
- Bukti yang masih diminta dari PC: buka kedua bagian Pengaturan pada DPI dan ukuran layar yang dipakai, periksa ketiga kolom dan callout, tekan **Tampilkan contoh popup**, lalu pastikan pengaturan dan jadwal tidak berubah.

### Build 2.9.8 tahap 12 — 16 Desember 2026 (kotak status tanpa scrollbar internal)

- Cakupan kode: `LockScreenStatusCallout` di `MainWindow.xaml` memakai `MinHeight="120"` tanpa `Height` atau `MaxHeight`, dan `ScrollViewer` internalnya dihapus sehingga `StackPanel` menjadi anak langsung `Border`. Radius `4`, padding `10,8`, margin `0,8,0,0`, teks, dan perilaku pemulihan tidak berubah.
- Alasan perubahan: tinggi tetap 96 DIP dengan `ScrollViewer` internal memotong pesan status tiga sampai empat baris dan menangkap roda mouse saat kursor di atas kotak. Pengukuran dengan metrik Selawik 14 px pada lebar dalam 514 DIP memperkirakan 3 baris butuh sekitar 96,6 DIP, 4 baris sekitar 116,6 DIP, dan 5 baris berisi path sekitar 136,6 DIP. Tinggi minimum 120 DIP memuat pesan normal terpanjang, sedangkan pesan sangat panjang membuat kotak memanjang.
- Regression test: `FormTypographySmoke` memeriksa `MinHeight` 120, tidak adanya `Height`/`MaxHeight`, tidak adanya `ScrollViewer` turunan, dan mengukur tiga pesan status nyata melalui layout WPF. Setiap sampel mencetak baris `FORM_STATUS_CALLOUT_HEIGHT`; dua pesan normal terpanjang harus muat dalam tinggi minimum, sedangkan pesan path tidak boleh terpotong. `LockScreenRestorePolicySmoke` dan `LockScreenHistoryDialogSmoke` memeriksa kontrak XAML yang sama.
- Verifikasi lokal: WPF Release x64 dan x86 selesai dengan 0 warning dan 0 error; 20 proyek smoke selain `SingleInstanceSmoke` berhasil dikompilasi dengan 0 error (satu peringatan CS0067 lama pada shim `LockScreenRestorePolicySmoke`); 10 smoke host lulus dengan exit code 0; `git diff --check` bersih. Log build: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout/logs/fix-scrollbar/build-targeted.log` dan `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-callout2/logs/final/`.
- Dokumen yang diperbarui: `docs/release-notes/2.9.8.md`, `docs/CHANGELOG.md`, `docs/UI_ACCEPTANCE_ID.md` (U20), serta catatan pembaruan di dokumen desain dan rencana callout.
- **Tidak dijalankan:** runtime WPF, pengukuran `FORM_STATUS_CALLOUT_HEIGHT`, roda mouse di atas kotak status, DPI campuran, dan tampilan tema di Windows. Status tetap `verification=build-only visual=unverified` sampai hasil Windows atau GitHub Actions tersedia.

## Masih belum terverifikasi pada Windows nyata

1. Startup utama, single-instance dan profil asli — sengaja tidak dijalankan.
2. Gambar sementara benar-benar terlihat; restore Spotlight, Slideshow dan Picture+gambar asal.
3. Folder/options Slideshow tetap berfungsi, force-close/restart recovery dan override Windows yang serentak.
4. Kebijakan organisasi, PC bersih, monitor/font/per-monitor DPI pengguna. Deteksi 2.4.0 membaca cermin registry `PolicyManager\current\device`, GPO/CSP, dan kunci lock screen machine-wide, tetapi hanya menganggap terkelola bila **data value** benar-benar aktif (`NoChangingLockScreen=1`, path gambar non-kosong, dll.); flag `0` dan nilai default tidak memicu penolakan. Query WMI `root\cimv2\mdm\dmmap` belum ditambahkan karena memerlukan dependency baru, jangan menganggap semua sumber MDM/Intune tercakup.
5. Kesesuaian jadwal resmi sepanjang tahun dan bahwa durasi 60 menit sama dengan selesai sholat — **tidak diklaim**.
6. Acceptance pengguna dan build installer — **belum dilakukan**.
7. Jendela **Perbaiki mode layar kunci**: P/Invoke sesi/desktop, penghentian satu LockApp yang terverifikasi, reset Spotlight bertahap dengan cadangan ber-hash, pemasangan ulang Picture, serta penolakan saat kebijakan organisasi aktif — **belum dijalankan di Windows**.

Gunakan [checklist UI/UX dan tiga mode](UI_ACCEPTANCE_ID.md) setelah menerima risiko profil. Diagram aktif [alur aplikasi](program_full_flowchart.html) dan [alur lock screen](lockscreen_restore_flow.html) merupakan ilustrasi source, bukan screenshot atau hasil setter.
