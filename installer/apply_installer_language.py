"""Register a verified contributor installer translation for future NSIS builds.

Usage (maintainer, after checking the language pack and email submission):

    python installer/apply_installer_language.py --pack path/to/pack-folder

Reads <pack>/pack.json (language code) and <pack>/installer.json, validates the
canonical keys and placeholders, writes installer/translations/<code>.json, and
regenerates the NSIS language includes. The installer is not compiled here; run
installer/build_installer_nsis.py afterwards to rebuild it.
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_installer_languages import (  # noqa: E402
    CODE_RE,
    LANG_NAME_RE,
    ROOT,
    generate,
    validate_native_name,
    validate_strings,
)


def read_json_object(path: Path, label: str) -> dict:
    try:
        value = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, UnicodeError, json.JSONDecodeError) as error:
        raise ValueError(f"{label} tidak dapat dibaca: {error}") from error
    if not isinstance(value, dict):
        raise ValueError(f"{label} harus berupa objek JSON")
    return value


def apply_pack(pack: Path, root: Path = ROOT, nsis_language_dir: Path | None = None) -> dict:
    pack = Path(pack).resolve()
    root = Path(root).resolve()
    meta_path = pack / "pack.json"
    installer_path = pack / "installer.json"
    if not meta_path.is_file() or not installer_path.is_file():
        raise ValueError("pack.json dan installer.json harus ada di folder paket.")
    pack_meta = read_json_object(meta_path, "pack.json")
    installer = read_json_object(installer_path, "installer.json")
    canonical = json.loads((root / "installer" / "i18n" / "strings.id.json").read_text(encoding="utf-8"))

    errors: list[str] = []
    raw_code = pack_meta.get("code")
    code = raw_code.strip() if isinstance(raw_code, str) else ""
    if not CODE_RE.fullmatch(code):
        errors.append("Kode bahasa pada pack.json tidak valid.")
    elif code in ("id", "en"):
        errors.append(f"Kode bahasa {code} adalah bahasa bawaan installer.")
    if installer.get("schema") != 1:
        errors.append("installer.json schema harus 1.")
    nsis_language = installer.get("nsis_language")
    if not isinstance(nsis_language, str) or not LANG_NAME_RE.match(nsis_language):
        errors.append("installer.json nsis_language tidak valid.")
    elif nsis_language in ("Indonesian", "English"):
        errors.append("Bahasa Indonesia/English sudah bawaan installer.")
    errors += [f"installer.json: {error}" for error in validate_native_name(installer.get("native_name"))]
    errors += validate_strings("installer.json", installer.get("strings"), canonical)
    available_nsis: set[str] | None = None
    if nsis_language_dir and Path(nsis_language_dir).is_dir():
        available_nsis = {path.stem for path in Path(nsis_language_dir).glob("*.nlf")}
        if isinstance(nsis_language, str) and nsis_language not in available_nsis:
            errors.append(f"Bahasa NSIS tidak tersedia: {nsis_language}")
    if errors:
        raise ValueError("\n".join(errors))

    translations_dir = root / "installer" / "translations"
    output = (translations_dir / f"{code}.json").resolve()
    if output.parent != translations_dir.resolve():
        raise ValueError("Kode bahasa keluar dari folder translations.")
    record = {
        "schema": 1,
        "code": code,
        "nsis_language": nsis_language,
        "native_name": installer["native_name"].strip(),
        "translator": str(pack_meta.get("translator", "")).strip(),
        "version": str(pack_meta.get("version", "1.0.0")).strip(),
        "strings": installer["strings"],
    }
    previous = output.read_bytes() if output.is_file() else None
    translations_dir.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(record, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    try:
        result = generate(root=root, nsis_language_dir=nsis_language_dir)
    except Exception:
        if previous is None:
            output.unlink(missing_ok=True)
        else:
            output.write_bytes(previous)
        try:
            generate(root=root, nsis_language_dir=nsis_language_dir)
        except ValueError:
            pass
        raise
    return {"status": "PASS", "saved": str(output), **result}


def main() -> None:
    parser = argparse.ArgumentParser(description="Add a verified installer language pack")
    parser.add_argument("--pack", type=Path, required=True, help="Folder containing pack.json and installer.json")
    parser.add_argument("--nsis-language-dir", type=Path, help="Folder berisi berkas .nlf NSIS untuk validasi bahasa")
    args = parser.parse_args()
    try:
        result = apply_pack(args.pack, nsis_language_dir=args.nsis_language_dir)
    except ValueError as error:
        print("ERROR:\n" + str(error), file=sys.stderr)
        raise SystemExit(1)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    print("Jalankan ulang installer/build_installer_nsis.py untuk membangun installer dengan bahasa ini.")


if __name__ == "__main__":
    main()
