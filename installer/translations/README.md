# Terjemahan installer terverifikasi

Folder ini menyimpan terjemahan installer yang sudah ditinjau pengembang, satu berkas JSON per bahasa (`<kode>.json`). Berkas di sini dibuat oleh:

```powershell
python installer/apply_installer_language.py --pack <folder-paket> --nsis-language-dir "<folder Contrib/Language files NSIS>"
```

`installer/build_installer_nsis.py` memvalidasi folder ini dan meregenerasi `AyoJamaahExtraLanguages.nsh` serta `AyoJamaahLanguageChoices.nsh` sebelum kompilasi. Jangan menambah bahasa di sini tanpa memverifikasi paketnya lebih dulu. Bahasa bawaan (Indonesia dan English) tetap berada di `installer/nsis/AyoJamaah.nsi`.
