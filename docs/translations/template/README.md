# Template paket bahasa

Salin folder ini, lalu ikuti `docs/TRANSLATION_ID.md` (atau `docs/TRANSLATION_EN.md`).

- Ganti `code`, `native_name`, `english_name`, `culture`, dan `translator` di `pack.json`.
- Terjemahkan semua nilai di `strings.json`; jangan ubah kunci atau placeholder `{0}`.
- Terjemahkan `meaning`, `note`, dan `entry_title` di `dzikir-doa.json`; jangan menambah/mengubah teks Arab atau latin.
- Ganti `flag.png` dengan bendera bulat datar persegi (64x64 atau 128x128 piksel).
- Terjemahkan 33 kunci di `installer.json` dan isi `nsis_language`/`native_name` bila bahasa ini juga dipakai installer. Hapus `installer.json` jika hanya menerjemahkan aplikasi. Jangan ubah kunci atau placeholder NSIS.
- Validasi paket aplikasi: `dotnet run --project tests/LocalizationSmoke -c Release -- --check-pack docs/translations/template`
- Validasi dan pendaftaran teks installer (pengembang): `python installer/apply_installer_language.py --pack <folder-paket> --nsis-language-dir "<folder Contrib/Language files NSIS>"`
- Kirim ke madinalani@gmail.com.
