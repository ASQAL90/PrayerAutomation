# GeoTimeZone 7 code-only

Source: `mattjohnsonpint/GeoTimeZone` commit `4d6c52d7bc9e4e3bcf3ee1cb698ce1de372981c3` (7.0.0).

- `Library/`: salinan `src/GeoTimeZone/*.cs` pada pin tersebut.
- `Shared/`: salinan `src/Shared/*.cs` pada pin tersebut.
- `LICENSE.txt`: lisensi MIT upstream, tidak diringkas.
- `UPSTREAM-README.md`: dokumentasi upstream pada pin tersebut.

Perubahan satu-satunya adalah **tidak menyertakan `GeoTimeZoneData.zip` sebagai `EmbeddedResource`**.
Jangan menambahkan data kembali ke project ini. Aplikasi memuat arsip yang sudah diverifikasi melalui
`TimeZoneLookup.Initialize(Stream)` dari `GeoTimeZoneDataService`.

`tools/geonames/TimezoneEnricher` tetap memakai paket NuGet GeoTimeZone 7.0.0 resmi dengan data embedded
untuk menghitung `timezone_id` pada saat dataset dibangun.
