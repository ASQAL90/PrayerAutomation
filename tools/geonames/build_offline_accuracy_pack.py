#!/usr/bin/env python3
"""Build the data-v3 optional accuracy pack and its SHA-256 manifest.

Inputs are already enriched datasets plus the exact GeoTimeZoneData.zip exported
from the official GeoTimeZone 7 NuGet package. Stdlib only; no network access.

    python3 tools/geonames/build_offline_accuracy_pack.py \
      --global-tsv out/enrich/cities500.tsv.gz \
      --indonesia-tsv out/enrich/indonesia.tsv.gz \
      --boundary src/PrayerAutomation.UI/Data/geonames/indonesia.boundary.bin \
      --geotimezone-data out/pack/GeoTimeZoneData.zip \
      --output-dir out/data-v3 \
      --snapshot 2026-11-22
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
from pathlib import Path

EXPECTED_GEOTIMEZONE_SIZE = 26348089
EXPECTED_GEOTIMEZONE_SHA256 = "ff2d8a18ecc872656ce853c1499e3cdcdeb671c02ca4f0b5997f3778bf77d88b"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--global-tsv", type=Path, required=True)
    parser.add_argument("--indonesia-tsv", type=Path, required=True)
    parser.add_argument("--boundary", type=Path, required=True)
    parser.add_argument("--geotimezone-data", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--snapshot", required=True, help="Dataset source snapshot, YYYY-MM-DD")
    args = parser.parse_args()

    geotimezone = args.geotimezone_data
    if geotimezone.stat().st_size != EXPECTED_GEOTIMEZONE_SIZE:
        raise SystemExit("Ukuran GeoTimeZoneData.zip tidak sesuai resource resmi.")
    if sha256(geotimezone) != EXPECTED_GEOTIMEZONE_SHA256:
        raise SystemExit("SHA-256 GeoTimeZoneData.zip tidak sesuai resource resmi.")

    args.output_dir.mkdir(parents=True, exist_ok=True)
    mapping = {
        args.global_tsv: "global.tsv.gz",
        args.indonesia_tsv: "indonesia.tsv.gz",
        args.boundary: "indonesia.boundary.bin",
        geotimezone: "GeoTimeZoneData.zip",
    }
    files = []
    for source, name in mapping.items():
        if not source.is_file():
            raise SystemExit(f"Input tidak ditemukan: {source}")
        destination = args.output_dir / name
        shutil.copyfile(source, destination)
        files.append({"name": name, "size": destination.stat().st_size, "sha256": sha256(destination)})

    manifest = {
        "schema": 1,
        "dataset_version": 3,
        "snapshot": args.snapshot,
        "files": files,
    }
    manifest_path = args.output_dir / "offline-data-manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({
        "status": "PASS",
        "output": str(args.output_dir),
        "files": len(files),
        "total_bytes": sum(item["size"] for item in files),
        "manifest": str(manifest_path),
    }, indent=2))


if __name__ == "__main__":
    main()
