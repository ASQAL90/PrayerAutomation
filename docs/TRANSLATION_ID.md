# Panduan Terjemahan Ayo Jama'ah! (v3.0.0)

Terima kasih sudah ingin membantu menerjemahkan Ayo Jama'ah! ke bahasa Anda. Aplikasi memakai bahasa Indonesia sebagai teks sumber. Bahasa Indonesia dan Inggris sudah tersimpan di dalam aplikasi dan installer; bahasa lain diterbitkan sebagai **paket bahasa** untuk aplikasi dan dapat sekaligus membawa terjemahan installer.

## Alur singkat

1. Salin folder `docs/translations/template/` menjadi folder kerja baru.
2. Terjemahkan `strings.json` (semua kunci wajib lengkap).
3. Terjemahkan arti doa/dzikir di `dzikir-doa.json`. **Teks Arab dan tulisan latin tidak boleh diubah**; hanya `meaning`, `note`, `entry_title`, dan `source_title` yang diterjemahkan.
4. Ganti `flag.png` dengan bendera bulat datar 64×64 piksel (persegi, PNG).
5. Isi `pack.json` (kode bahasa, nama asli, nama Inggris, culture, versi, kredit penerjemah).
6. Terjemahkan `installer.json` bila bahasa Anda juga ingin tersedia di installer. Berkas ini berisi 33 kunci teks installer. Jika hanya menerjemahkan aplikasi, hapus `installer.json` dari folder kerja. Isi `nsis_language` dengan nama berkas bahasa NSIS standar (misalnya `French`, `German`, `Spanish`).
7. Jalankan pemeriksa paket aplikasi:
   ```powershell
   dotnet run --project tests/LocalizationSmoke -c Release -- --check-pack docs/translations/isi-bahasa-anda
   ```
   Pemeriksa melaporkan kunci yang hilang, placeholder `{0}` yang tidak cocok, arti doa yang belum terisi, dan masalah bendera/format. Paket yang menyertakan `installer.json` tetap diterima; isi `installer.json` diperiksa oleh pengembang saat pendaftaran.
8. Kirim seluruh folder (atau zip-nya) ke **madinalani@gmail.com** dengan subjek `Kontribusi terjemahan Ayo Jama'ah! — <nama bahasa>`. Sertakan nama/handle yang ingin dicantumkan sebagai penerjemah. Jangan mengirim data pribadi yang tidak perlu.
9. Pengembang memverifikasi kualitas terjemahan, menjalankan pemeriksa, lalu menerbitkan paket ke GitHub. Jika paket menyertakan `installer.json`, pengembang mendaftarkannya ke build installer dan membangun ulang installer. Setelah paket diterbitkan, bahasa aplikasi muncul di menu bendera → **Unduh bahasa baru…**. Bahasa installer tersedia setelah installer hasil build baru dipakai.

Dengan mengirim terjemahan, Anda menyatakan karya tersebut milik Anda dan boleh diterbitkan dengan lisensi yang sama seperti repositori ini (MIT). Kredit penerjemah ditampilkan di pengelola paket bahasa.

## Format berkas

- `pack.json`: `{"schema":1,"code":"xx","native_name":"Nama Asli","english_name":"English Name","culture":"xx-XX","version":"1.0.0","translator":"Nama Anda","flag":"flag.png"}`. Kode `code` harus 2–3 huruf kecil (boleh dengan akhiran seperti `xx-YY`).
- `strings.json`: objek JSON `"teks Indonesia": "terjemahan"`. Kunci yang sama dengan `src/PrayerAutomation.UI/Localization/strings.id.json` wajib ada. Placeholder seperti `{0}` harus dipertahankan.
- `dzikir-doa.json`: `{"schema":1,"entries":{"id-entri":{"meaning":"...","note":"...","entry_title":"...","source_title":"..."}}}`. Semua 45 id entri dari `src/PrayerAutomation.UI/Data/dzikir-doa.json` wajib punya `meaning`; `note`, `entry_title`, dan `source_title` diterjemahkan bila ada di sumber. Teks `arabic` dan `latin` sengaja tidak ada di paket agar tidak berubah.
- `flag.png`: PNG persegi 1–512 piksel, disarankan 64×64 atau 128×128 dengan desain bulat datar minimalis.

### Teks installer (`installer.json`, opsional)

- `installer.json` sudah ada di folder template. Jika bahasa Anda tidak dipakai di installer, hapus berkas ini dari folder paket.
- Bentuk: `{"schema":1,"nsis_language":"French","native_name":"Français","strings":{"STR_...":"..."}}`.
- `nsis_language` harus nama berkas bahasa NSIS standar tanpa akhiran (lihat folder `Contrib/Language files` pada NSIS, misalnya `French`, `German`, `Spanish`). Nama ini tidak harus sama dengan `code` di `pack.json`.
- Semua 33 kunci dari `installer/i18n/strings.id.json` wajib ada dan tidak boleh ada kunci lain.
- Placeholder NSIS seperti `${APP_NAME}`, `${APP_VERSION}`, `$\r$\n`, `$InstalledVersion`, `$1`, dan `$INSTDIR` harus sama persis dengan teks sumber. Jangan menambah variabel `$` lain.
- Teks terjemahan tidak boleh berisi baris baru mentah atau karakter kontrol; tanda kutip ganda di-escape otomatis. `native_name` tidak boleh berisi `"`, `$`, atau baris baru.

## Yang tidak perlu diubah

- Kode C#/XAML tidak perlu disentuh untuk menambah bahasa aplikasi.
- Installer memakai NSIS. Kontributor tidak perlu mengedit `installer/nsis/AyoJamaah.nsi`; cukup lengkapi `installer.json` dan pengembang yang mendaftarkan serta membangun ulang installer.
- Jangan mengubah teks Arab, transliterasi latin, atau tautan sumber doa.

## Untuk pengembang (penerbitan setelah verifikasi)

1. Verifikasi folder paket dengan perintah di atas; periksa kualitas terjemahan dan pastikan tidak ada data pribadi berlebih.
2. Jika paket memiliki `installer.json`, validasi dan daftarkan:
   ```powershell
   python installer/apply_installer_language.py --pack docs/translations/isi-bahasa-anda --nsis-language-dir "<folder Contrib/Language files NSIS>"
   ```
   Perintah ini memeriksa 33 kunci/placeholder, menulis `installer/translations/<kode>.json`, lalu meregenerasi include bahasa NSIS. `--nsis-language-dir` boleh dilewati untuk validasi awal; nama bahasa NSIS tetap diperiksa saat build.
3. Ubah isi folder menjadi zip `site/language-packs/<kode>.zip` dengan berkas di akar zip: `pack.json`, `strings.json`, dan `flag.png` wajib; `dzikir-doa.json` dan `installer.json` opsional.
4. Tambahkan entri di `site/language-packs/index.json` (`code`, `native_name`, `english_name`, `culture`, `version`, `min_app_version`, `translator`, `file`, `size`, `sha256`).
5. Push ke branch `master`; workflow GitHub Pages menerbitkan `site/` otomatis. Aplikasi membaca katalog `https://asqal90.github.io/PrayerAutomation/language-packs/index.json` dan memverifikasi ukuran serta SHA-256 sebelum memasang.
6. Bangun ulang installer dengan `python installer/build_installer_nsis.py` (beserta varian yang dipakai). Skrip ini memvalidasi folder `installer/translations/`, meregenerasi include bahasa, lalu menjalankan `makensis` dengan `/INPUTCHARSET UTF8`.

Paket hanya berisi data teks, JSON, dan gambar PNG; berkas eksekusi dan entri arsip lain ditolak. `installer.json` hanya dibaca oleh alat build installer; aplikasi tidak membacanya saat runtime.
