"""Tests for contributed installer languages (generator + maintainer apply step)."""
from __future__ import annotations

import json
import re
import shutil
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
INSTALLER = ROOT / "installer"
sys.path.insert(0, str(INSTALLER))

import apply_installer_language as apply_language  # noqa: E402
import build_installer_nsis as build_installer  # noqa: E402
import generate_installer_languages as generator  # noqa: E402
from argparse import Namespace  # noqa: E402

NSI = INSTALLER / "nsis" / "AyoJamaah.nsi"
TEMPLATE_INSTALLER = ROOT / "docs" / "translations" / "template" / "installer.json"


def read_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path: Path, value: object) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


def canonical_strings() -> dict[str, str]:
    return read_json(INSTALLER / "i18n" / "strings.id.json")


def translated_record(code: str = "fr", nsis_language: str = "French", native_name: str = "Français") -> dict:
    canonical = canonical_strings()
    english = read_json(INSTALLER / "i18n" / "strings.en.json")
    return {
        "schema": 1,
        "code": code,
        "nsis_language": nsis_language,
        "native_name": native_name,
        "translator": "Test Translator",
        "version": "1.0.0",
        "strings": {key: english[key] for key in canonical},
    }


def macro_body(text: str, name: str) -> str:
    match = re.search(rf"^!macro {re.escape(name)}\b.*?$.*?^!macroend\s*$", text, re.M | re.S)
    if not match:
        raise AssertionError(f"macro {name} not found")
    return match.group(0)


def make_root(base: Path) -> Path:
    root = base / "repo-root"
    i18n = root / "installer" / "i18n"
    i18n.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(INSTALLER / "i18n" / "strings.id.json", i18n / "strings.id.json")
    (root / "installer" / "translations").mkdir(parents=True, exist_ok=True)
    (root / "installer" / "nsis").mkdir(parents=True, exist_ok=True)
    return root


def make_language_dir(base: Path, names: tuple[str, ...] = ("French", "German")) -> Path:
    path = base / "language-files"
    path.mkdir(parents=True, exist_ok=True)
    for name in names:
        (path / f"{name}.nlf").write_text("; test language file\n", encoding="utf-8")
    return path


def make_pack(base: Path, code: str = "fr", nsis_language: str = "French", native_name: str = "Français") -> Path:
    pack = base / "pack"
    canonical = canonical_strings()
    english = read_json(INSTALLER / "i18n" / "strings.en.json")
    write_json(pack / "pack.json", {
        "schema": 1,
        "code": code,
        "native_name": native_name,
        "english_name": "French",
        "culture": "fr-FR",
        "version": "1.0.0",
        "min_app_version": "3.0.0",
        "translator": "Test Translator",
        "flag": "flag.png",
    })
    write_json(pack / "installer.json", {
        "schema": 1,
        "nsis_language": nsis_language,
        "native_name": native_name,
        "strings": {key: english[key] for key in canonical},
    })
    return pack


class CanonicalInstallerStringsTests(unittest.TestCase):
    def test_canonical_json_matches_base_langstrings_in_nsis(self) -> None:
        parsed: dict[str, dict[str, str]] = {"INDONESIAN": {}, "ENGLISH": {}}
        pattern = re.compile(r'^LangString\s+(\S+)\s+\$\{LANG_(INDONESIAN|ENGLISH)\}\s+"(.*)"\s*$')
        for line in NSI.read_text(encoding="utf-8").splitlines():
            match = pattern.match(line.strip())
            if match:
                key, language, value = match.groups()
                parsed[language][key] = value
        self.assertEqual(canonical_strings(), parsed["INDONESIAN"])
        self.assertEqual(read_json(INSTALLER / "i18n" / "strings.en.json"), parsed["ENGLISH"])
        self.assertIn("STR_INFO_DESKTOP", parsed["INDONESIAN"])
        self.assertEqual(set(parsed["INDONESIAN"]), set(parsed["ENGLISH"]))
        self.assertNotIn("STR_LANG_PROMPT", parsed["INDONESIAN"])

    def test_template_installer_json_covers_every_canonical_key(self) -> None:
        template = read_json(TEMPLATE_INSTALLER)
        self.assertEqual(template.get("schema"), 1)
        self.assertEqual(set(template.get("strings", {})), set(canonical_strings()))


class RenderTests(unittest.TestCase):
    def test_base_language_mapping_macros_are_balanced_and_map_both_languages(self) -> None:
        _, choices = generator.render([], canonical_strings())
        self.assertIn("!define AYOJAMAAH_INSTALLER_LANGUAGES \"id,en\"", choices)
        by_id = macro_body(choices, "AYOJAMAAH_LANGUAGE_CODE_FROM_ID")
        self.assertEqual(len(re.findall(r"^\s*\$\{If\}", by_id, re.M)),
                         len(re.findall(r"^\s*\$\{EndIf\}", by_id, re.M)))
        self.assertRegex(by_id, r"\$\{If\} \$LANGUAGE == \$\{LANG_INDONESIAN\}\n\s+StrCpy \$InstallerLanguage \"id\"")
        self.assertRegex(by_id, r"\$\{ElseIf\} \$LANGUAGE == \$\{LANG_ENGLISH\}\n\s+StrCpy \$InstallerLanguage \"en\"")
        from_code = macro_body(choices, "AYOJAMAAH_LANGUAGE_FROM_CODE")
        self.assertEqual(len(re.findall(r"^\s*\$\{If\}", from_code, re.M)),
                         len(re.findall(r"^\s*\$\{EndIf\}", from_code, re.M)))
        self.assertRegex(from_code, r"\$\{If\} \$InstallerLanguage == \"en\"\n\s+StrCpy \$LANGUAGE \$\{LANG_ENGLISH\}")

    def test_extra_language_renders_langstrings_and_both_mappings(self) -> None:
        canonical = canonical_strings()
        extra, choices = generator.render([translated_record()], canonical)
        self.assertIn('!insertmacro MUI_LANGUAGE "French"', extra)
        self.assertIn('!define AYOJAMAAH_INSTALLER_LANGUAGES "id,en,fr"', choices)
        self.assertEqual(extra.count("LangString "), len(canonical))
        self.assertIn("LangString STR_INFO_DESKTOP ${LANG_FRENCH} ", extra)
        by_id = macro_body(choices, "AYOJAMAAH_LANGUAGE_CODE_FROM_ID")
        self.assertRegex(by_id, r"\$\{ElseIf\} \$LANGUAGE == \$\{LANG_FRENCH\}\n\s+StrCpy \$InstallerLanguage \"fr\"")
        from_code = macro_body(choices, "AYOJAMAAH_LANGUAGE_FROM_CODE")
        self.assertRegex(from_code, r"\$\{ElseIf\} \$InstallerLanguage == \"fr\"\n\s+StrCpy \$LANGUAGE \$\{LANG_FRENCH\}")
        self.assertNotIn("NSD_CB_", choices)

    def test_multiple_extra_languages_map_ids_and_codes(self) -> None:
        records = [
            translated_record("de", "German", "Deutsch"),
            translated_record("fr", "French", "Français"),
        ]
        extra, choices = generator.render(records, canonical_strings())
        self.assertIn('!insertmacro MUI_LANGUAGE "German"', extra)
        self.assertIn('!insertmacro MUI_LANGUAGE "French"', extra)
        self.assertIn('!define AYOJAMAAH_INSTALLER_LANGUAGES "id,en,de,fr"', choices)
        by_id = macro_body(choices, "AYOJAMAAH_LANGUAGE_CODE_FROM_ID")
        self.assertIn('${ElseIf} $LANGUAGE == ${LANG_GERMAN}\n    StrCpy $InstallerLanguage "de"', by_id)
        self.assertIn('${ElseIf} $LANGUAGE == ${LANG_FRENCH}\n    StrCpy $InstallerLanguage "fr"', by_id)
        from_code = macro_body(choices, "AYOJAMAAH_LANGUAGE_FROM_CODE")
        self.assertIn('${ElseIf} $InstallerLanguage == "de"\n    StrCpy $LANGUAGE ${LANG_GERMAN}', from_code)
        self.assertIn('${ElseIf} $InstallerLanguage == "fr"\n    StrCpy $LANGUAGE ${LANG_FRENCH}', from_code)
        self.assertEqual(len(re.findall(r"^\s*\$\{If\}", by_id, re.M)),
                         len(re.findall(r"^\s*\$\{EndIf\}", by_id, re.M)))


class ValidationTests(unittest.TestCase):
    def test_validate_strings_reports_missing_key(self) -> None:
        strings = dict(translated_record()["strings"])
        del strings["STR_INFO_DESKTOP"]
        errors = generator.validate_strings("fr", strings, canonical_strings())
        self.assertTrue(any("STR_INFO_DESKTOP" in error and "hilang" in error for error in errors), errors)

    def test_validate_strings_reports_unknown_key(self) -> None:
        strings = dict(translated_record()["strings"])
        strings["STR_EXTRA_UNKNOWN"] = "Halo"
        errors = generator.validate_strings("fr", strings, canonical_strings())
        self.assertTrue(any("STR_EXTRA_UNKNOWN" in error for error in errors), errors)

    def test_validate_strings_requires_identical_nsis_tokens(self) -> None:
        strings = dict(translated_record()["strings"])
        strings["STR_INIT_CHECK"] = "Allow the app to replace the lock screen image"
        errors = generator.validate_strings("fr", strings, canonical_strings())
        self.assertTrue(any("STR_INIT_CHECK" in error and "token" in error for error in errors), errors)

    def test_validate_strings_rejects_raw_newlines(self) -> None:
        strings = dict(translated_record()["strings"])
        strings["STR_INFO_DESKTOP"] = "Créer un raccourci\n!define EVIL"
        errors = generator.validate_strings("fr", strings, canonical_strings())
        self.assertTrue(any("STR_INFO_DESKTOP" in error and "baris baru" in error for error in errors), errors)

    def test_validate_strings_rejects_unexpected_dollar_expansion(self) -> None:
        strings = dict(translated_record()["strings"])
        strings["STR_INFO_DESKTOP"] = "Créer un raccourci $INSTDIR"
        errors = generator.validate_strings("fr", strings, canonical_strings())
        self.assertTrue(any("STR_INFO_DESKTOP" in error and "$" in error for error in errors), errors)

    def test_native_name_rejects_nsis_metacharacters(self) -> None:
        self.assertEqual(generator.validate_native_name("Français (France)"), [])
        for bad in ('Fran"ais', "Fran$ais", "Français\n!define X", "Français\r"):
            with self.subTest(native_name=bad):
                self.assertTrue(generator.validate_native_name(bad))

    def test_load_translation_rejects_quoted_native_name(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "fr.json"
            record = translated_record(native_name='Fran"ais')
            write_json(path, record)
            loaded, errors = generator.load_translation(path, canonical_strings())
            self.assertIsNone(loaded)
            self.assertTrue(any("native_name" in error for error in errors), errors)

    def test_generate_rejects_unavailable_nsis_language(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            lang_dir = make_language_dir(base, ("German",))
            write_json(root / "installer" / "translations" / "fr.json", translated_record())
            with self.assertRaisesRegex(ValueError, "French"):
                generator.generate(root=root, nsis_language_dir=lang_dir)

    def test_generate_rejects_duplicate_codes(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            lang_dir = make_language_dir(base)
            write_json(root / "installer" / "translations" / "fr.json", translated_record())
            write_json(root / "installer" / "translations" / "de.json", translated_record())
            with self.assertRaisesRegex(ValueError, "ganda"):
                generator.generate(root=root, nsis_language_dir=lang_dir)

    def test_generate_writes_includes_in_temporary_root(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            lang_dir = make_language_dir(base)
            write_json(root / "installer" / "translations" / "fr.json", translated_record())
            result = generator.generate(root=root, nsis_language_dir=lang_dir)
            self.assertEqual(result["status"], "PASS")
            self.assertEqual(result["extra_languages"], ["fr"])
            extra = (root / "installer" / "nsis" / "AyoJamaahExtraLanguages.nsh").read_text(encoding="utf-8")
            choices = (root / "installer" / "nsis" / "AyoJamaahLanguageChoices.nsh").read_text(encoding="utf-8")
            self.assertIn('!insertmacro MUI_LANGUAGE "French"', extra)
            self.assertIn('StrCpy $InstallerLanguage "fr"', choices)
            self.assertIn("StrCpy $LANGUAGE ${LANG_FRENCH}", choices)


class BuildCommandTests(unittest.TestCase):
    def test_installer_records_supported_language_codes_for_app_sync(self) -> None:
        nsi = NSI.read_text(encoding="utf-8")
        self.assertIn('WriteRegStr HKCU "Software\\AyoJamaah" "InstallerLanguages" "${AYOJAMAAH_INSTALLER_LANGUAGES}"', nsi)
        self.assertIn('WriteRegStr HKCU "Software\\AyoJamaah" "InstallerLanguage" "$InstallerLanguage"', nsi)

    def test_installer_selects_language_inside_oninit_with_mui_dialog(self) -> None:
        text = NSI.read_text(encoding="utf-8")
        self.assertIn('!define MUI_LANGDLL_ALLLANGUAGES', text)
        self.assertNotIn("Page custom LanguagePage", text)
        match = re.search(r"^Function \.onInit\b.*?^FunctionEnd\s*$", text, re.M | re.S)
        self.assertIsNotNone(match)
        oninit = match.group(0)
        self.assertIn("!insertmacro MUI_LANGDLL_DISPLAY", oninit)
        self.assertIn("!insertmacro AYOJAMAAH_LANGUAGE_CODE_FROM_ID", oninit)
        self.assertIn('ReadRegStr $InstallerLanguage HKCU "Software\\AyoJamaah" "InstallerLanguage"', oninit)
        self.assertIn("!insertmacro AYOJAMAAH_LANGUAGE_FROM_CODE", oninit)
        # Update-mode detection precedes the dialog, and localized prompts follow it.
        self.assertLess(oninit.index("${GetParameters}"), oninit.index("MUI_LANGDLL_DISPLAY"))
        self.assertLess(oninit.index("MUI_LANGDLL_DISPLAY"), oninit.index("Call IsProcessElevated"))
        self.assertEqual(len(re.findall(r"^\s*\$\{(?:If|IfNot|Unless)\}", oninit, re.M)),
                         len(re.findall(r"^\s*\$\{EndIf\}", oninit, re.M)))

    def test_makensis_command_reads_generated_includes_as_utf8(self) -> None:
        args = Namespace(
            portable_x64=Path("portable-x64"),
            portable_x86=Path("portable-x86"),
            variant="x64",
            makensis="makensis.exe",
        )
        command = build_installer.nsis_command(args, Path("AyoJamaah.nsi"), Path("out.exe"), "3.0.0")
        self.assertIn("/INPUTCHARSET", command)
        index = command.index("/INPUTCHARSET")
        self.assertEqual(command[index + 1], "UTF8")


class ApplyLanguageTests(unittest.TestCase):
    def test_apply_pack_saves_verified_record_and_regenerates_includes(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            lang_dir = make_language_dir(base)
            pack = make_pack(base)
            result = apply_language.apply_pack(pack, root=root, nsis_language_dir=lang_dir)
            self.assertEqual(result["status"], "PASS")
            self.assertEqual(result["extra_languages"], ["fr"])
            saved_path = root / "installer" / "translations" / "fr.json"
            self.assertTrue(saved_path.is_file())
            saved = read_json(saved_path)
            self.assertEqual(saved["schema"], 1)
            self.assertEqual(saved["code"], "fr")
            self.assertEqual(saved["translator"], "Test Translator")
            self.assertEqual(set(saved["strings"]), set(canonical_strings()))
            choices = (root / "installer" / "nsis" / "AyoJamaahLanguageChoices.nsh").read_text(encoding="utf-8")
            self.assertIn('StrCpy $InstallerLanguage "fr"', choices)
            self.assertIn("StrCpy $LANGUAGE ${LANG_FRENCH}", choices)
            extra = (root / "installer" / "nsis" / "AyoJamaahExtraLanguages.nsh").read_text(encoding="utf-8")
            self.assertIn('!insertmacro MUI_LANGUAGE "French"', extra)

    def test_apply_pack_rejects_path_traversal_code_before_writing(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            lang_dir = make_language_dir(base)
            pack = make_pack(base, code="../../escape")
            with self.assertRaises(ValueError):
                apply_language.apply_pack(pack, root=root, nsis_language_dir=lang_dir)
            self.assertEqual(list((root / "installer" / "translations").glob("*")), [])
            self.assertEqual(list(base.rglob("escape*")), [])
            self.assertFalse((base.parent / "escape.json").exists())

    def test_apply_pack_rejects_invalid_json_with_value_error(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            pack = make_pack(base)
            (pack / "installer.json").write_text("{not json", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "installer.json"):
                apply_language.apply_pack(pack, root=root, nsis_language_dir=make_language_dir(base))

    def test_apply_pack_rejects_base_language_code(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = make_root(base)
            pack = make_pack(base, code="en")
            with self.assertRaisesRegex(ValueError, "bawaan"):
                apply_language.apply_pack(pack, root=root, nsis_language_dir=make_language_dir(base))


if __name__ == "__main__":
    unittest.main(verbosity=2)
