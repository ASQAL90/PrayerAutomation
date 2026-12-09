#!/usr/bin/env python3
"""Trim embedded CsWinRT generic-instantiation glue to the projected type closure.

cswinrt.exe emits WinRTGenericTypeInstantiations.cs for every generic instantiation
in the input metadata, even when CsWinRTIncludes limits the projection. An embedded
build cannot reference Microsoft.Windows.SDK.NET.dll for the excluded namespaces, so
those instantiations would either fail to compile or force the full SDK projection
back into the payload.

This script keeps every instantiation class that the rest of the generated projection
references, plus any class whose Windows/ABI type references all exist in the generated
projection. Everything else is removed. The pass is idempotent and only touches the
generated file, never source.
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

CLASS_RE = re.compile(r"^    internal static class ([A-Za-z0-9_]+)\s*$", re.MULTILINE)
REF_RE = re.compile(r"global::((?:ABI\.)?Windows\.[A-Za-z0-9_.]+)")
TYPE_DECL_RE = re.compile(r"\b(?:class|interface|struct|enum|delegate)\s+([A-Za-z0-9_]+)")
GENERIC_REF_RE = re.compile(r"GenericTypeInstantiations\.([A-Za-z0-9_]+)")
NAMESPACE_RE = re.compile(r"^namespace\s+([A-Za-z0-9_.]+)\s*$", re.MULTILINE)
NAMESPACE = "namespace WinRT.GenericTypeInstantiations"


def generated_types(directory: Path) -> set[str]:
    """Collect fully qualified Windows/ABI types declared by the generated projection."""
    types: set[str] = set()
    for path in directory.glob("Windows*.cs"):
        if path.name == "WinRTGenericTypeInstantiations.cs":
            continue
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        # Generated projection files contain one or more top-level namespace blocks,
        # e.g. Windows.Storage followed by ABI.Windows.Storage.
        namespace = path.stem
        for line in text.splitlines():
            match = NAMESPACE_RE.match(line)
            if match:
                namespace = match.group(1)
                continue
            match = TYPE_DECL_RE.search(line)
            if match:
                types.add(f"{namespace}.{match.group(1)}")
    return types


def resolve_type(reference: str, types: set[str]) -> bool:
    """Return true when a generated Windows/ABI type (or nested type) exists."""
    parts = reference.split(".")
    for end in range(len(parts), 0, -1):
        if ".".join(parts[:end]) in types:
            return True
    return False


def class_blocks(body: str) -> list[tuple[str, str]]:
    """Split the namespace body into (class name, block) pairs."""
    matches = list(CLASS_RE.finditer(body))
    blocks: list[tuple[str, str]] = []
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(body)
        blocks.append((match.group(1), body[match.start():end]))
    return blocks


def trim(path: Path) -> tuple[int, int]:
    text = path.read_text(encoding="utf-8-sig")
    namespace_at = text.index(NAMESPACE)
    brace_at = text.index("{", namespace_at)
    depth = 0
    namespace_end = -1
    for position in range(brace_at, len(text)):
        char = text[position]
        if char == "{":
            depth += 1
        elif char == "}":
            depth -= 1
            if depth == 0:
                namespace_end = position
                break
    if namespace_end < 0:
        raise SystemExit(f"{path}: namespace tidak tertutup")

    body_start = brace_at + 1
    while body_start < len(text) and text[body_start] in "\r\n":
        body_start += 1
    header = text[:body_start]
    body = text[body_start:namespace_end]
    footer = text[namespace_end:]
    types = generated_types(path.parent)
    referenced: set[str] = set()
    for candidate in path.parent.glob("*.cs"):
        if candidate == path:
            continue
        referenced.update(GENERIC_REF_RE.findall(candidate.read_text(encoding="utf-8-sig", errors="replace")))

    blocks = class_blocks(body)
    kept: list[str] = []
    for name, block in blocks:
        if name in referenced or all(
            resolve_type(reference, types) for reference in REF_RE.findall(block)
        ):
            kept.append(block)
    if len(kept) != len(blocks):
        path.write_text(header + "".join(kept) + footer, encoding="utf-8")
    return len(kept), len(blocks)


def main(argv: list[str]) -> int:
    if len(argv) != 2:
        print("pemakaian: filter_generic_instantiations.py <direktori Generated Files/CsWinRT>", file=sys.stderr)
        return 2
    target = Path(argv[1]) / "WinRTGenericTypeInstantiations.cs"
    if not target.is_file():
        print(f"tidak ada {target}", file=sys.stderr)
        return 1
    kept, total = trim(target)
    print(f"generic instantiations: {kept}/{total} dipertahankan")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
