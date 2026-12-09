# Proyeksi WinRT tertanam — status dan batas

Dokumen ini mencatat percobaan mengganti `Microsoft.Windows.SDK.NET.dll` dengan
proyeksi WinRT yang digenerate di dalam aplikasi. Percobaan **diparkir** untuk 2.9.0:
payload rilis tetap memakai proyeksi SDK dan berukuran ±77 MB (installer terkompresi).

## Tujuan

- Menghapus `Microsoft.Windows.SDK.NET.dll` dan `WinRT.Runtime.dll` dari payload portable.
- Menjaga API Windows yang dipakai aplikasi: geolokasi, `LockScreen`, `StorageFile`,
  `ApplicationData`, dan `Windows.System.UserProfile`.
- Tidak memakai `PublishTrimmed` atau `PublishSingleFile`.

## Cara mengaktifkan (eksperimental)

Semua jalur di bawah hanya aktif bila `CsWinRTEmbedded=true`; build normal tidak
menyertakan paket CsWinRT maupun targetnya.

```powershell
dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release `
  -p:Arch=x64 -r win-x64 -p:SelfContained=true `
  -p:CsWinRTEmbedded=true -p:CsWinRTWindowsMetadata=10.0.26100.0 `
  -o out/portable-x64
```

Workflow manual: `.github/workflows/embedded-build.yml`. Workflow ini tidak membuat
tag atau release.

## Bukti kegagalan

- `cswinrt.exe` 2.3.1 adalah executable Windows; di proot Linux berhenti dengan
  `Exec format error`. Kompilasi harus dijalankan di Windows/CI.
- Run `48234186578` (include sudah dipangkas) melewati error tipe yang hilang, tetapi
  gagal dengan `CS0029`/`CS0121` karena `WinRT.Runtime` didefinisikan dua kali.
  Penyebabnya: .NET SDK menambahkan targeting pack `Microsoft.Windows.SDK.NET.Ref`
  lewat `ResolveTargetingPackAssets` setelah pembersihan bawaan paket CsWinRT.
- Target `CsWinRTEmbeddedDropSdkProjection` ditambahkan untuk menghapus
  `WinRT.Runtime` dan `Microsoft.Windows.SDK.NET` dari `@(Reference)` sebelum
  `ResolveAssemblyReferences`. Target ini belum diuji di CI.
- Simulasi lokal tanpa referensi SDK (proot Debian, .NET SDK 10.0.404) mengompilasi
  sumber proyeksi hasil run tersebut. Hasilnya: proyeksi yang digenerate tidak
  lengkap, bahkan dengan daftar include pra-pemangkasan.

Tipe yang dirujuk tetapi tidak dideklarasikan oleh proyeksi hasil generate:

| Berkas yang mereferensikan | Tipe yang hilang |
| --- | --- |
| `Windows.Storage.cs` | `IStorageFolder`, `StorageFolder`, `StorageProvider`, `IStreamedFileDataRequest`, `StreamedFileFailureMode`, `Windows.System.User` |
| `Windows.Storage.cs`, `Windows.System.UserProfile.cs` | `Windows.Globalization` (namespace) |
| `Windows.Foundation.Diagnostics.cs` | `Windows.Storage.IStorageFolder` |
| `Windows.Foundation.Metadata.cs` | `Windows.Foundation.FoundationContract` |
| `Windows.UI.cs` | `Color`, `IColors`, `IColorHelper` |

Daftar include pra-pemangkasan sudah memuat `Windows.Storage.StorageFolder`,
`Windows.System.User`, dan `Windows.Globalization`, tetapi `Windows.System.cs` tidak
dihasilkan dan `Windows.UI.cs` hanya memuat `ColorHelper`/`Colors` tanpa `Color`.
Artinya `CsWinRTIncludes` bukan closure transitif: tipe di luar daftar dianggap
disuplai proyeksi SDK, sedangkan beberapa tipe yang diminta tetap tidak muncul.
Menambah satu per satu hanya memindahkan lubang ke tipe berikutnya.

## Keputusan 2.9.0

- Eksperimen diparkir; rilis memakai payload yang sudah teruji (installer terkompresi
  sekitar 77 MB). Tidak ada klaim pengurangan ukuran pada catatan rilis.
- Target MSBuild, filter generic instantiation, dan opsi `prune_publish.py --embedded`
  tetap disimpan agar pekerjaan bisa dilanjutkan, tetapi inert untuk build normal.
- `PackageReference Microsoft.Windows.CsWinRT` hanya direstore saat
  `CsWinRTEmbedded=true`.
- `installer/prune_publish.py --embedded` menolak payload yang masih membawa
  `Microsoft.Windows.SDK.NET.dll` atau `WinRT.Runtime.dll`, sehingga kegagalan tidak
  lolos diam-diam menjadi rilis.

## Prasyarat untuk melanjutkan

1. Ledakan closure tipe: setiap referensi `global::Windows.*` di proyeksi hasil generate
   harus punya deklarasi, atau dibuktikan bahwa cswinrt versi itu memang tidak
   menghasilkan tipe tersebut.
2. Klarifikasi dukungan resmi: .NET 10 dengan TFM revisi `.1` mengaktifkan `cswinrtgen`
   dan CsWinRT 3 (menghasilkan `WinRT.Interop.dll`, bukan pengganti proyeksi SDK).
   Jalur embedded 2.3.1 kemungkinan bukan jalur yang didukung.
3. CI Windows harus membuktikan: publish x64/x86 tanpa kedua assembly SDK, tidak ada entri
   `Microsoft.Windows.SDK.NET`/`WinRT.Runtime` di `AyoJamaah.deps.json`, proyeksi
   internal tidak dipakai di signature publik/XAML, dan aplikasi berjalan di Windows 10
   build 19041+ serta Windows 11.

## Reproduksi simulasi lokal

```bash
# Salin folder "Generated Files/CsWinRT" dari artifact CI ke $SIM/art
# lalu kompilasi tanpa referensi SDK Windows:
cat > "$SIM/Sim.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <IncludeWindowsSDKRefFrameworkReferences>false</IncludeWindowsSDKRefFrameworkReferences>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <NoWarn>CS0618;CS1591;CS0108;CS0114</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="art/**/*.cs" />
  </ItemGroup>
</Project>
EOF
dotnet build "$SIM/Sim.csproj" -c Release -p:UseSharedCompilation=false
```

Kegagalan yang sama (tipe hilang di tabel atas) menandakan jalur embedded belum siap.
