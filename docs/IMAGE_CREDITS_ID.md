# Kredit gambar masjid — Ayo Jama'ah! 2.9.7

Delapan foto masjid pernah dipakai sebagai gambar cadangan (bridge) ketika aplikasi
tidak bisa membaca gambar lock screen Windows yang sedang tampil. Fallback itu
dihapus pada 2.9.6. Sejak 2.9.7 foto dipakai lagi setelah durasi gambar sholat habis
selama sesi masih terkunci, bukan sebagai pengganti gambar yang gagal diverifikasi.
Gambar tetap ditanam di dalam `AyoJamaah.dll` dan kreditnya dipertahankan. Tidak ada
berkas gambar lepas di folder aplikasi.

Sumber semua foto adalah Wikimedia Commons. Foto CC0 dan public domain tetap
dicantumkan sebagai penghargaan. Foto CC BY 2.0 dan CC BY 4.0 memerlukan atribusi,
tautan lisensi, dan keterangan perubahan; ketiganya tersedia di bawah ini.

## Daftar gambar

| Berkas di aplikasi | Lokasi | Fotografer | Sumber | Lisensi | Ukuran asli | Ukuran tertanam |
| --- | --- | --- | --- | --- | --- | --- |
| `masjid-al-haram.jpg` | Masjid al-Haram, Mekkah | Wurzelgnohm | [Masjidul-HaramAerialView (cropped).jpg](https://commons.wikimedia.org/wiki/File:Masjidul-HaramAerialView_(cropped).jpg) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 2213×1660 | 2213×1660 |
| `masjid-nabawi.jpg` | Masjid Nabawi, Madinah | Wurzelgnohm | [MasjidNabawi.jpg](https://commons.wikimedia.org/wiki/File:MasjidNabawi.jpg) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 4320×3240 | 2400×1800 |
| `masjid-al-aqsa.jpg` | Masjid Al-Aqsa, Yerusalem | Berthold Werner | [Jerusalem Al-Aqsa Mosque BW 1.JPG](https://commons.wikimedia.org/wiki/File:Jerusalem_Al-Aqsa_Mosque_BW_1.JPG) | Public domain | 3872×2592 | 2400×1607 |
| `masjid-sultan-ahmed.jpg` | Masjid Sultan Ahmed, Istanbul | Constantin Barbu | [The Blue Mosque at sunset.jpg](https://commons.wikimedia.org/wiki/File:The_Blue_Mosque_at_sunset.jpg) | [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/) | 2342×1756 | 2342×1756 |
| `masjid-hassan-ii.jpg` | Masjid Hassan II, Casablanca | Milamber's portfolio | [Sunshine on mosque Hassan II in Casablanca, Morocco](https://commons.wikimedia.org/wiki/File:Sunshine_on_mosque_Hassan_II_in_Casablanca,_Morocco_-_Flickr_-_Milamber%27s_portfolio.jpg) | [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/) | 3008×2000 | 2400×1596 |
| `masjid-raya-bayur.jpg` | Masjid Raya Bayur, Maninjau, Sumatera Barat | Arif Zanielgo | [Masjid Raya Bayur.jpg](https://commons.wikimedia.org/wiki/File:Masjid_Raya_Bayur.jpg) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 4000×2250 | 2400×1350 |
| `masjid-islamic-center-samarinda.jpg` | Masjid Islamic Center, Samarinda | Edelweiss blogger | [Masjid Islamic Center view di malam hari.jpg](https://commons.wikimedia.org/wiki/File:Masjid_Islamic_Center_view_di_malam_hari.jpg) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 5456×3632 | 2400×1598 |
| `masjid-selimiye.jpg` | Masjid Selimiye, Edirne | Hamdigumus | [Selimiye Cami, Mimar Sinan'ın Ustalık Eseri 2015.jpg](https://commons.wikimedia.org/wiki/File:Selimiye_Cami,_Mimar_Sinan%27%C4%B1n_Ustal%C4%B1k_Eseri_2015.jpg) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 5184×3456 | 2400×1600 |

Total berkas tertanam: **4.217.718 byte** (4,02 MiB).

## Hash SHA-256 berkas tertanam

| Berkas | SHA-256 |
| --- | --- |
| `masjid-al-haram.jpg` | `4a01f62e3d6faa6abc1f0821b5801445c45afd6eaac0441f43b783f943171a70` |
| `masjid-nabawi.jpg` | `c3c7c87c5676250ed6dbf6e78f88b5dbe278941b2c49aabd891bb84c166498a1` |
| `masjid-al-aqsa.jpg` | `3ccb8c0770194e2cca7ea2ec9e0c3001dbec8251e1025a439e9247be11b519ec` |
| `masjid-sultan-ahmed.jpg` | `182c282b074fb411de0ae03e962389e7e2db3aa2360ab00b8b330a9afcd513bd` |
| `masjid-hassan-ii.jpg` | `6f15f062d122906f71efe17f20cc637595e58d6b69fc3d58f433992ffd09e33e` |
| `masjid-raya-bayur.jpg` | `d496be7d5c09a06b35cbfbc44b4473d1c2cf583988c72a10a1e826edd9132d57` |
| `masjid-islamic-center-samarinda.jpg` | `6d77ff67dc3e7bb181f97be315f78507289d5dcbb54be1f94adc25db1b890779` |
| `masjid-selimiye.jpg` | `9434808732f8c72b579836c718ee3d2bba5fa856bfa240b6919d0960d1f51bf2` |

## Perubahan yang dilakukan

- Foto diperkecil agar sisi terpanjang tidak melebihi 2400 piksel; foto yang lebih
  kecil dari batas itu tidak diperbesar.
- Semua foto disimpan ulang sebagai JPEG progresif kualitas 80 dengan metadata
  EXIF dihapus. Tidak ada pemotongan, perubahan warna, atau penambahan objek.
- Foto Al-Aqsa tetap hitam-putih seperti aslinya.
- Nama berkas di aplikasi dibuat dari lokasi masjid agar stabil dan mudah diaudit.

## Pemilihan foto

- Masjid al-Haram memakai pandangan dari udara pada malam hari agar seluruh
  kompleks dan Ka'bah terlihat. Foto siang yang lebih tajam tidak dipakai karena
  menampilkan crane konstruksi.
- Masjid Nabawi memakai pandangan lebar dari seberang pelataran.
- Masjid Al-Aqsa memakai pandangan dari Bukit Zaitun. Foto udara Al-Aqsa yang
  tersedia saat pemilihan berlisensi CC BY-SA, sehingga tidak dipakai karena
  aplikasi mengutamakan CC0, public domain, atau CC BY.

## Tampilan di aplikasi

Jendela **Tentang** menampilkan delapan baris ringkas berisi lokasi, fotografer,
dan lisensi. Dokumen ini adalah rujukan lengkap untuk sumber, lisensi, dan
perubahan. Berkas gambar tidak disalin ke folder portable; semuanya berada di
dalam assembly.
