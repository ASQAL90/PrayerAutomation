# Penghargaan dan asal source — Ayo Jama'ah!

Aplikasi memakai beberapa referensi teknis dan dependency yang perlu disebut. Daftar ini sengaja ringkas: hanya yang relevan dengan source sekarang. Atribusi bersifat penghargaan dan tidak mengubah lisensi source aplikasi (MIT) maupun hak pihak lain atas datanya.

## Howard Hinnant — algoritma civil-date

- [Artikel algoritma kalender](https://howardhinnant.github.io/date_algorithms.html), pin halaman `c4852d230081ba5504e60db12f5f55c57990ed0b`; [library date v3.0.1](https://github.com/HowardHinnant/date/tree/6e921e1b1d21e84a5c82416ba7ecd98e33a436d0).
- Helper Rust `days_from_civil` di `prayer.rs`/`calendar.rs` dan inverse `civil_from_days` mengikuti keluarga algoritma tersebut, walaupun ditulis ulang dalam bahasa yang berbeda.
- Artikel menyatakan algoritmanya **"Consider these donated to the public domain."** Asal port/intermediate belum dikonfirmasi satu-satu; atribusi ini penghargaan, bukan klaim rantai donor yang pasti.

## GeoTimeZone — Geohash-net / Geohash-js

LICENSE GeoTimeZone 7.0.0 masih memuat kredit Geohash-net (Sharon Lourduraj) dan port Geohash-js (David Troy), walaupun lookup versi ini memakai geometri polygon TBB, bukan database geohash. Kredit ada pada [LICENSE GeoTimeZone](third-party/licenses/GeoTimeZone-7.0.0-LICENSE.txt); keduanya source di dalam dependency, bukan bukti tiga salinan langsung ke source aplikasi. Data timezone ODbL tetap terpisah; lihat [third-party notices](THIRD_PARTY_NOTICES.md).

## GeoNames, Kemendagri, dan Copernicus DEM

- Dataset lokasi offline 2.5.1 memakai [GeoNames](https://www.geonames.org/) **CC BY 4.0** untuk koordinat, `dem`, kode fitur, populasi, dan nama alternatif. Nama alternatif hanya dipakai sebagai kunci pencarian; `Cibarusa`/`Cibarusah` serta `Cileungsi`/`Cileungsir` tidak digabungkan.
- Nama kabupaten/kota dan provinsi Indonesia mengikuti hierarki [cahyadsn/wilayah](https://github.com/cahyadsn/wilayah) berdasarkan Kepmendagri No. 300.2.2-2430 Tahun 2025. Tooling repositori berlisensi MIT; data resmi tetap berada di bawah ketentuan instansi asal.
- Sampel mdpl berasal dari [Copernicus DEM GLO-90](https://registry.opendata.aws/copernicus-dem/) melalui [Open-Meteo Elevation API](https://open-meteo.com/en/docs/elevation-api). Pengambilan terjadi saat build dengan median `3×3`; aplikasi tidak mengirim permintaan lokasi atau ketinggian saat memakai data offline.
- Atribusi lengkap, snapshot, dan daftar berkas ada pada [NOTICE data geonames](../src/PrayerAutomation.UI/Data/geonames/NOTICE.txt) dan [third-party notices](THIRD_PARTY_NOTICES.md).

## Konten dzikir dan doa — Rumaysho.Com

- Teks dzikir pagi, dzikir petang, dan kumpulan doa di `src/PrayerAutomation.UI/Data/dzikir-doa.json` diekstrak otomatis dari halaman publik [Rumaysho.Com](https://rumaysho.com/) memakai `tools/extract_rumaysho.py`; hasil ekstraksi divalidasi terhadap teks Arab, transliterasi Latin, arti, dan URL sumber.
- Kredit tampil di bagian atas tiap tab: **Rumaysho.Com — Muhammad Abduh Tuasikal**. Setiap entri menautkan halaman asal, dan teks Arab, transliterasi Latin, arti, serta URL tidak diubah. Hak atas konten tetap milik sumber; aplikasi menampilkan kutipan dengan kredit.
- Snapshot ekstraksi tercatat pada `generated_at` di berkas data (25 November 2026 UTC).

## Foto masjid lock screen — Wikimedia Commons

- Delapan foto masjid ditanam di `AyoJamaah.dll` sebagai gambar cadangan bridge. Empat berlisensi CC0 atau public domain, dua CC BY 2.0, dan dua CC BY 4.0.
- Lokasi, fotografer, halaman sumber, lisensi, ukuran asli, dan perubahan per foto tercantum di [IMAGE_CREDITS_ID.md](IMAGE_CREDITS_ID.md).
- Foto diperkecil ke maksimal 2400 piksel, disimpan ulang sebagai JPEG kualitas 80, dan metadata EXIF dihapus. Tidak ada pemotongan atau perubahan warna; foto Al-Aqsa tetap hitam-putih seperti aslinya.

## Algoritma internal

- Perhitungan jadwal sholat (`prayer-core`) memakai algoritma standar yang umum dipakai (posisi matahari/kalender hijriah); implementasinya ditulis sendiri di Rust.
- Konversi Hijriah diport dari source Python internal lama proyek ini.
