# Third-party notices — Ayo Jama'ah! 2.9.8

Inventaris komponen pihak ketiga yang dipakai source dan build lokal 2.9.8. **Ini bukan LICENSE utama aplikasi.** Source aplikasi dilisensikan MIT (lihat [`../LICENSE`](../LICENSE), Copyright (c) 2026 Muhammad Nashiruddin Al-Asqalani). Setiap komponen di bawah tunduk pada lisensi/terms pemiliknya; lisensi MIT source aplikasi tidak menggantikan terms binary atau data pihak ketiga.

Riwayat backend taskbar WinUI dihapus dari source pada 2.2.1 beserta NOTICE/lisensinya dan tidak dicantumkan lagi di repository.

## Paket dan komponen

| Komponen | Versi terbukti | Peran | Lisensi/terms yang dibaca |
|---|---|---|---|
| GeoTimeZone | 7.0.0 | Direct; `GeoTimeZone.dll` dengan resource `GeoTimeZoneData.zip` | MIT untuk kode; ODbL untuk data boundary; atribusi Geohash-net/Geohash-js tetap ada di LICENSE |
| TimeZoneConverter | 8.0.1 | Direct; `TimeZoneConverter.dll` | MIT untuk library |
| Data GeoNames (`cities500`, `indonesia`) | snapshot 22 November 2026 UTC | Dataset lokal permukiman dan lapisan Indonesia di `src/PrayerAutomation.UI/Data/geonames/` | CC BY 4.0 |
| Data Kemendagri lewat `cahyadsn/wilayah` | Kepmendagri No. 300.2.2-2430 Tahun 2025 | Hierarki dan nama resmi kabupaten/kota pada `indonesia.tsv.gz` | MIT untuk tooling; data tunduk pada sumber resmi |
| Sampel Copernicus DEM GLO-90 lewat Open-Meteo | GLO-90, snapshot 22 November 2026 | Kolom `sampled_elevation`, `elevation_source`, dan `elevation_quality` | CC BY 4.0; atribusi Copernicus/Open-Meteo wajib |
| Natural Earth 1:10m Admin 0 Countries | snapshot 20 November 2026 | Poligon batas Indonesia (`indonesia.boundary.bin`) | Public domain |
| Konten dzikir dan doa Rumaysho.Com | snapshot 25 November 2026 UTC | Teks Arab, transliterasi Latin, dan arti pada `Data/dzikir-doa.json` | Kredit **Rumaysho.Com — Muhammad Abduh Tuasikal**; setiap entri menautkan halaman asal; ketentuan konten mengikuti pemilik sumber |
| Foto masjid lock screen | delapan foto, snapshot 11 Desember 2026 | Gambar cadangan bridge di `src/PrayerAutomation.UI/Assets/Mosques/`, ditanam di `AyoJamaah.dll` | 4 CC0/public domain, 2 CC BY 2.0, 2 CC BY 4.0; kredit per foto di [IMAGE_CREDITS_ID.md](IMAGE_CREDITS_ID.md) |
| Runtime .NET 10 (self-contained, WPF) | 10.0.9 | `AyoJamaah.exe`, `PresentationFramework*.dll`, `System.Windows.*.dll` | MIT; terms runtime Microsoft berlaku saat redistribusi |
| Proyeksi Microsoft.Windows.SDK.NET.Ref | 10.0.26100.57 | Hanya metadata WinMD saat build; `Microsoft.Windows.SDK.NET.dll` dan `WinRT.Runtime.dll` tidak disertakan sebagai DLL terpisah sejak build embedded 3.0.0 | Windows SDK terms |
| Microsoft.Windows.CsWinRT | 2.3.1 | Runtime dan proyeksi WinRT tertanam di `AyoJamaah.dll`; WinMD berasal dari SDK 10.0.26100.57 | MIT; `CsWinRT-LICENSE.txt` dan `CsWinRT-NOTICE.txt` disertakan di payload |
| `prayer_core.dll` | 0.1.0 | Internal; perhitungan jadwal/kalender | Source asli aplikasi |

### GeoTimeZone: kode MIT, data ODbL

- Pemilik kode: Matt Johnson-Pint dan Simon Bartlett. LICENSE juga mengakui Geohash-net oleh Sharon Lourduraj dan Geohash-js oleh David Troy, walaupun lookup 7.0.0 memakai geometri polygon, bukan geohash.
- Boundary berasal dari OpenStreetMap melalui [Timezone Boundary Builder](https://github.com/evansiroky/timezone-boundary-builder) oleh Evan Siroky. DataBuilder 7.0.0 meminta TBB `2026f`.
- DLL 7.0.0 membawa resource `GeoTimeZoneData.zip` sekitar 26,35 MB (`TZIndex.dat` dan `TZGeometry.dat`). Data inilah yang membuat `GeoTimeZone.dll` naik dari 3,5 MB di 6.1.0 menjadi 26,4 MB.
- Pada fase payload baru, aplikasi memakai project code-only dari source 7.0.0 yang sama (`src/GeoTimeZone`) tanpa embedded resource. Arsip resmi dengan hash yang sama disediakan sebagai bagian paket akurasi `data-v3` dan dimuat lewat `TimeZoneLookup.Initialize(Stream)`. Enricher tetap memakai NuGet resmi.
- [LICENSE lengkap](third-party/licenses/GeoTimeZone-7.0.0-LICENSE.txt), [teks ODbL 1.0](third-party/licenses/ODbL-1.0.txt), dan [penjelasan ODbL](GEOTIMEZONE_LICENSE_ID.md), termasuk hash resource dan batas provenance.
- Sejak 2.9.0, `tools/geonames/TimezoneEnricher` memakai paket GeoTimeZone yang sama saat build untuk mengisi `timezone_id` kota. Alat itu tidak menambah data pihak ketiga baru ke paket aplikasi; data poligon tetap berasal dari resource GeoTimeZone yang sudah tercatat di atas. Kolom `timezone_id` yang dihasilkan adalah nilai zona dari data yang sama, dan notice ODbL juga dicantumkan pada `Data/geonames/NOTICE.txt`.
- Exact input TBB `2026f/timezones.shapefile.zip` dan tanggal snapshot OSM belum dibuktikan; review kewajiban ODbL sebelum publikasi tetap diperlukan.

### TimeZoneConverter dan data mapping

Source pin: `df18ec0b98614eef04daaa1cfdd6586340c00fb8`. Copyright library: Matt Johnson-Pint.

- [LICENSE lengkap](third-party/licenses/TimeZoneConverter-8.0.1-LICENSE.txt).
- Data mapping embedded tidak memerlukan unduhan ketika dipakai; resolusi `TimeZoneInfo` tetap bergantung pada data timezone Windows.
- Versi/snapshot dan lisensi sumber mapping individual belum dipetakan.

### GeoNames

Derived `cities500` dan `indonesia`, snapshot 22 November 2026 UTC, **CC BY 4.0**. Source: `cities500.zip`, `ID.zip`, `admin1CodesASCII.txt`, `admin2Codes.txt`, `countryInfo.txt`, dan `alternateNamesV2.zip`. Rekaman feature-class `P` disaring; kolom yang dipilih mencakup koordinat WGS84, `dem` asli, kode fitur, populasi, dan nama alternatif. Nama alternatif hanya menjadi kunci pencarian, bukan pengganti nama resmi tempat. Normalisasi whitespace dan kompresi gzip diterapkan oleh pipeline proyek. [NOTICE lengkap](../src/PrayerAutomation.UI/Data/geonames/NOTICE.txt) disertakan di source dan paket portable; attribution, snapshot, dan perubahan tercantum di sana.

### Kemendagri dan `cahyadsn/wilayah`

Hierarki administrasi Indonesia berasal dari [cahyadsn/wilayah](https://github.com/cahyadsn/wilayah), yang mengikuti Kepmendagri No. 300.2.2-2430 Tahun 2025. Skrip tooling tersebut berlisensi MIT. `wilayah.sql` dan `wilayah_level_1_2.sql` dipakai pada saat build untuk memetakan nama kabupaten/kota resmi dan kode wilayah. Sekitar 95,5% baris Indonesia memperoleh kecocokan resmi; baris tanpa kecocokan mempertahankan nama dari GeoNames. Data resmi tetap tunduk pada ketentuan instansi asal, bukan pada lisensi MIT tooling-nya.

### Copernicus DEM GLO-90 lewat Open-Meteo

Sampel ketinggian diambil saat penyusunan data melalui [Open-Meteo Elevation API](https://open-meteo.com/en/docs/elevation-api) dari Copernicus DEM GLO-90. Median jendela `3×3` dipakai untuk menekan puncak DSM dari atap atau kanopi. Sumber dan kualitas ketinggian ditulis pada kolom `elevation_source` dan `elevation_quality`; baris tanpa sampel memakai `dem` GeoNames sebagai fallback. Aplikasi tidak memanggil API ini saat berjalan dan tetap bekerja offline. Atribusi: Copernicus DEM GLO-90 via Open-Meteo; data disediakan "as is" tanpa jaminan akurasi atau kelengkapan.

### Foto masjid lock screen (2.9.5–2.9.8)

Delapan foto masjid ditanam di `AyoJamaah.dll`. Pada 2.9.5 foto itu dipakai sebagai gambar cadangan ketika stream lock screen Windows tidak dapat dibaca; fallback tersebut dihapus pada 2.9.6. Sejak 2.9.7 foto dipakai lagi untuk rotasi setelah durasi gambar sholat habis, bukan sebagai bridge. Foto tetap tertanam beserta kreditnya. Empat foto CC0/public domain, dua CC BY 2.0, dan dua CC BY 4.0. Lokasi, fotografer, tautan halaman sumber, lisensi, ukuran, serta perubahan (diperkecil ke maksimal 2400 piksel, JPEG kualitas 80, metadata dihapus) tercantum lengkap di [IMAGE_CREDITS_ID.md](IMAGE_CREDITS_ID.md). Berkas gambar tidak disalin sebagai berkas lepas ke folder aplikasi.

### Tile peta OpenStreetMap (opsional, 2.7.0)

Pemilih lokasi memuat tile raster dari `https://tile.openstreetmap.org/{z}/{x}/{y}.png` secara otomatis saat jendela peta dibuka; kotak **Tampilkan tile peta online** aktif secara default, dan menghapus centang menghentikannya. Tidak ada tile yang dibundel atau dimuat otomatis, dan tidak ada WebView2/package peta baru. Permintaan memakai HTTPS, User-Agent aplikasi, pembatasan laju, cache memori 24 jam, serta batas ukuran respons.

Atribusi wajib di jendela peta: **© OpenStreetMap contributors**. Data peta tersebut tersedia di bawah [Open Database License (ODbL) 1.0](https://www.openstreetmap.org/copyright); pengguna juga harus mematuhi [Tile Usage Policy](https://operations.osmfoundation.org/policies/tiles/) OpenStreetMap Foundation. Koordinat yang diklik dipakai lokal untuk perhitungan jadwal, bukan untuk mengirim nama lokasi ke server tile.

### Natural Earth

`indonesia.boundary.bin` diturunkan dari Natural Earth 1:10m Admin 0 Countries (Indonesia), **public domain**. Hanya ring luar yang disimpan; dipakai untuk memilih lapisan nama Indonesia, bukan batas hukum atau navigasi. Sumber: <https://www.naturalearthdata.com/>.

### Runtime .NET dan proyeksi Windows SDK

Aplikasi diterbitkan self-contained (`net10.0-windows10.0.26100.0`); runtime dibundel, bukan dibagikan dari NuGet pada mesin pengguna. Lisensi MIT .NET dan terms Windows SDK tetap berlaku pada distribusi; teks lisensinya tidak diduplikasi di repository ini. Notice/REDIST untuk proyeksi exact belum ditutup secara formal.

### Rust

`Cargo.lock` hanya memuat `prayer-core 0.1.0`; `[dependencies]` kosong dan tidak ada crate third-party. Runtime statis GCC/MinGW dan attribution-nya belum diaudit.

## Syarat yang belum ditutup sebelum publikasi

1. Review kewajiban ODbL (data boundary GeoTimeZone) dan mapping data TimeZoneConverter.
2. Tutup notice/REDIST proyeksi Windows SDK exact.
3. Audit toolchain native/statis dan final license source utama.
4. Tag data `data-v3` sudah diterbitkan sebagai rilis penuh dengan aset dan manifest SHA-256; berkas data rilis bukan dibuat oleh workflow `Release` aplikasi. `/releases/latest` tetap menunjuk ke rilis aplikasi `v2.9.0`, bukan paket data. `tools/geonames/build_offline_accuracy_pack.py` membentuk aset dan manifest dari dataset yang sudah diperkaya serta resource resmi yang diekspor oleh `TimezoneEnricher --export-data`. Aplikasi baru membaca manifest dari URL release `data-v3`; manifest dan aset `data-v2` tetap tidak diubah.

## Penghalusan status

- Baris di atas adalah inventaris berbasis paket yang benar-benar terpasang; bukan clearance hukum menyeluruh.
- Keputusan atribusi untuk konten referensi aplikasi, mis. teks ringkas hadis di `WidgetMarqueeContent.cs`, masih menunggu konfirmasi pemilik. Teks dzikir dan doa sudah memakai kredit serta tautan sumber per entri.
