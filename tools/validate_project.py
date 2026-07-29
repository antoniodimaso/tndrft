#!/usr/bin/env python3
from __future__ import annotations

import json
import re
import sys
import zipfile
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def fail(message: str) -> None:
    print(f"ERROR: {message}", file=sys.stderr)
    raise SystemExit(1)


def validate_csharp(path: Path) -> None:
    text = path.read_text(encoding="utf-8")
    stack: list[tuple[str, int]] = []
    pairs = {')': '(', ']': '[', '}': '{'}
    opening = set(pairs.values())
    i = 0
    state = "code"
    while i < len(text):
        c = text[i]
        n = text[i + 1] if i + 1 < len(text) else ""
        if state == "code":
            if c == '/' and n == '/':
                state = "line_comment"; i += 2; continue
            if c == '/' and n == '*':
                state = "block_comment"; i += 2; continue
            if c == '"':
                if i > 0 and text[i - 1] == '@':
                    state = "verbatim"
                else:
                    state = "string"
                i += 1; continue
            if c == "'":
                state = "char"; i += 1; continue
            if c in opening:
                stack.append((c, i))
            elif c in pairs:
                if not stack or stack[-1][0] != pairs[c]:
                    fail(f"{path}: delimiter '{c}' non bilanciato alla posizione {i}")
                stack.pop()
        elif state == "line_comment":
            if c == '\n': state = "code"
        elif state == "block_comment":
            if c == '*' and n == '/': state = "code"; i += 2; continue
        elif state == "string":
            if c == '\\': i += 2; continue
            if c == '"': state = "code"
        elif state == "verbatim":
            if c == '"' and n == '"': i += 2; continue
            if c == '"': state = "code"
        elif state == "char":
            if c == '\\': i += 2; continue
            if c == "'": state = "code"
        i += 1

    if state in {"block_comment", "string", "verbatim", "char"}:
        fail(f"{path}: stato lessicale C# non chiuso ({state})")
    if stack:
        fail(f"{path}: delimitatore '{stack[-1][0]}' non chiuso")


def validate_xml(path: Path) -> None:
    try:
        ET.parse(path)
    except ET.ParseError as exc:
        fail(f"{path}: XML non valido: {exc}")


def validate_references() -> None:
    for project in ROOT.rglob("*.csproj"):
        tree = ET.parse(project)
        for ref in tree.findall(".//ProjectReference"):
            include = ref.attrib.get("Include")
            if not include:
                fail(f"{project}: ProjectReference senza Include")
            target = (project.parent / include.replace('\\', '/')).resolve()
            if not target.exists():
                fail(f"{project}: riferimento mancante {include}")


def validate_solution() -> None:
    solution = ROOT / "MERD.sln"
    if not solution.exists():
        fail("MERD.sln mancante")
    content = solution.read_text(encoding="utf-8")
    listed = re.findall(r'Project\("\{[^}]+\}"\) = "[^"]+", "([^"]+\.csproj)"', content)
    actual = {str(path.relative_to(ROOT)).replace('/', '\\') for path in ROOT.rglob("*.csproj")}
    if set(listed) != actual:
        fail(f"MERD.sln non corrisponde ai progetti: listed={set(listed)}, actual={actual}")


def validate_sample() -> None:
    sample = ROOT / "samples" / "Benvenuto.merd"
    if not sample.exists():
        fail("samples/Benvenuto.merd mancante")
    if not zipfile.is_zipfile(sample):
        fail("Benvenuto.merd non è un archivio ZIP valido")
    with zipfile.ZipFile(sample) as archive:
        names = set(archive.namelist())
        if {"manifest.json", "document.json"} - names:
            fail("Benvenuto.merd non contiene manifest.json e document.json")
        manifest = json.loads(archive.read("manifest.json"))
        document = json.loads(archive.read("document.json"))
        if manifest.get("format") != "merd-document" or manifest.get("version") != 1:
            fail("manifest del sample non valido")
        if manifest.get("documentId") != document.get("id"):
            fail("documentId del sample non coerente")


def main() -> None:
    required = [
        ROOT / "MERD.sln",
        ROOT / "README.md",
        ROOT / "ARCHITECTURE.md",
        ROOT / "src" / "MERD.Wpf" / "MainWindow.xaml",
    ]
    for path in required:
        if not path.exists():
            fail(f"file richiesto mancante: {path}")

    cs_files = list(ROOT.rglob("*.cs"))
    xml_files = [*ROOT.rglob("*.xaml"), *ROOT.rglob("*.csproj"), *ROOT.rglob("*.props"), ROOT / "src" / "MERD.Wpf" / "app.manifest"]
    for path in cs_files:
        validate_csharp(path)
    for path in xml_files:
        validate_xml(path)
    for path in ROOT.rglob("*.json"):
        json.loads(path.read_text(encoding="utf-8"))

    validate_references()
    validate_solution()
    validate_sample()
    print(f"STATIC STRUCTURE CHECK: OK ({len(cs_files)} C# files, {len(xml_files)} XML files)")


if __name__ == "__main__":
    main()
