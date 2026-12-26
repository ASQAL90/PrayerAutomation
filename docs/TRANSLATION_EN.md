# Ayo Jama'ah! Translation Guide (v3.0.0)

Thank you for helping translate Ayo Jama'ah! into your language. Indonesian is the source text. Indonesian and English are built into the app and installer; other languages are published as **language packs** for the app and may also include an installer translation.

## Quick workflow

1. Copy `docs/translations/template/` into a new working folder.
2. Translate `strings.json` (all keys are required).
3. Translate the supplication/dhikr meanings in `dzikir-doa.json`. **Arabic text and Latin transliteration must not be changed**; only `meaning`, `note`, `entry_title`, and `source_title` are translated.
4. Replace `flag.png` with a flat minimalist circular flag, 64×64 pixels (square PNG).
5. Fill in `pack.json` (language code, native name, English name, culture, version, translator credit).
6. Translate `installer.json` if you also want your language available in the installer. It contains 33 installer strings. If you only want to translate the app, delete `installer.json` from the working folder. Set `nsis_language` to a standard NSIS language file name (for example `French`, `German`, or `Spanish`).
7. Run the app language-pack validator:
   ```powershell
   dotnet run --project tests/LocalizationSmoke -c Release -- --check-pack docs/translations/your-language
   ```
   It reports missing keys, mismatched `{0}` placeholders, missing prayer meanings, and flag/format problems. Packs that include `installer.json` are accepted; the maintainer validates the installer strings during registration.
8. Email the folder (or its zip) to **madinalani@gmail.com** with the subject `Ayo Jama'ah! translation contribution — <language>`. Include the name/handle to credit. Do not send unnecessary personal data.
9. The maintainer verifies translation quality, runs the validator, and publishes the pack to GitHub. If the pack includes `installer.json`, the maintainer registers it for the installer build and rebuilds the installer. After publication, the app language appears under the flag menu → **Download new language…**. The installer language is available in a newly built installer.

By submitting a translation you confirm it is your own work and may be published under the repository's license (MIT). Your translator credit appears in the language manager.

## File format

- `pack.json`: `{"schema":1,"code":"xx","native_name":"Native Name","english_name":"English Name","culture":"xx-XX","version":"1.0.0","translator":"Your Name","flag":"flag.png"}`. `code` is 2–3 lowercase letters (optionally with a suffix such as `xx-YY`).
- `strings.json`: JSON object `"Indonesian source": "translation"`. Every key from `src/PrayerAutomation.UI/Localization/strings.id.json` is required. Preserve placeholders such as `{0}`.
- `dzikir-doa.json`: `{"schema":1,"entries":{"entry-id":{"meaning":"...","note":"...","entry_title":"...","source_title":"..."}}}`. All 45 entry ids from `src/PrayerAutomation.UI/Data/dzikir-doa.json` need a `meaning`; translate `note`, `entry_title`, and `source_title` when present in the source. `arabic` and `latin` are intentionally omitted from packs so they can never change.
- `flag.png`: square PNG 1–512 pixels, 64×64 or 128×128 recommended, flat minimalist round design.

### Installer strings (`installer.json`, optional)

- `installer.json` is included in the template folder. Delete it from the pack folder if you do not want to translate the installer.
- Shape: `{"schema":1,"nsis_language":"French","native_name":"Français","strings":{"STR_...":"..."}}`.
- `nsis_language` must be a standard NSIS language file name without its extension (see the `Contrib/Language files` folder in NSIS, for example `French`, `German`, or `Spanish`). It does not need to match `code` in `pack.json`.
- Every one of the 33 keys from `installer/i18n/strings.id.json` is required, and no other keys are allowed.
- NSIS placeholders such as `${APP_NAME}`, `${APP_VERSION}`, `$\r$\n`, `$InstalledVersion`, `$1`, and `$INSTDIR` must match the source exactly. Do not add any other `$` variables.
- Translated strings must not contain raw newlines or control characters; double quotes are escaped automatically. `native_name` must not contain `"`, `$`, or newlines.

## What not to change

- No C#/XAML code changes are needed to add an app language.
- The installer uses NSIS. Contributors do not edit `installer/nsis/AyoJamaah.nsi`; complete `installer.json` and the maintainer registers it and rebuilds the installer.
- Do not alter Arabic text, Latin transliteration, or supplication source links.

## Maintainer publishing checklist

1. Validate the pack folder with the command above; review translation quality and remove unnecessary personal data.
2. If the pack contains `installer.json`, validate and register it:
   ```powershell
   python installer/apply_installer_language.py --pack docs/translations/your-language --nsis-language-dir "<NSIS Contrib/Language files folder>"
   ```
   This checks all 33 keys/placeholders, writes `installer/translations/<code>.json`, and regenerates the NSIS language includes. `--nsis-language-dir` may be omitted for an initial check; the NSIS language name is still verified during the build.
3. Package the folder as `site/language-packs/<code>.zip` with these root files: `pack.json`, `strings.json`, and `flag.png` are required; `dzikir-doa.json` and `installer.json` are optional.
4. Add an entry to `site/language-packs/index.json` (`code`, `native_name`, `english_name`, `culture`, `version`, `min_app_version`, `translator`, `file`, `size`, `sha256`).
5. Push to `master`; the GitHub Pages workflow publishes `site/` automatically. The app reads `https://asqal90.github.io/PrayerAutomation/language-packs/index.json` and verifies size and SHA-256 before installing.
6. Rebuild the installer with `python installer/build_installer_nsis.py` (and the variants being shipped). The script validates `installer/translations/`, regenerates the language includes, and runs `makensis` with `/INPUTCHARSET UTF8`.

Packs are data only (text JSON and a PNG flag). Executable files and unexpected archive entries are rejected. `installer.json` is read only by the installer build tooling; the app does not read it at runtime.
