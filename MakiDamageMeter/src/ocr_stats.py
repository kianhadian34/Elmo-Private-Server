#!/usr/bin/env python3
"""Read the Damage Stats dialog with OCR (Tesseract) and emit a `battle_stats` record.

Tesseract is installed at `C:\\Program Files\\Tesseract-OCR\\tesseract.exe` (winget, UB-Mannheim 5.4.0). It reads this
dialog well: the summary line and the per-unit row both come out with the numbers intact, though the unit row often
carries leading noise from the portrait ("pty, Makiatto 5721 14 28 0").

Parsing rules, all derived from the OCR output rather than from assumptions:

    summary : "Damage dealt 29462 / Damage taken 28 / Combatturns 7"   (the space in "Combat turns" is unreliable)
    points  : "Challenge Points LY 686"                                 (junk glyphs before the digits)
    units   : a line ending in four integers, preceded by the unit's name

Usage:
    python MakiDamageMeter/src/ocr_stats.py --png <crop.png> [--battle <id>]
    python MakiDamageMeter/src/ocr_stats.py --selftest        # run against the archived dialogs
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

TESSERACT = Path(r"C:\Program Files\Tesseract-OCR\tesseract.exe")

SUMMARY_DEALT = re.compile(r"Damage\s*dealt\s+([\d,]+)", re.I)
SUMMARY_TAKEN = re.compile(r"Damage\s*taken\s+([\d,]+)", re.I)
SUMMARY_TURNS = re.compile(r"Combat\s*turns\s*([\d,]+)", re.I)
POINTS = re.compile(r"Challenge\s*Points.*?([\d,]+)", re.I)
UNIT_ROW = re.compile(r"([A-Za-z][A-Za-z'’\-]{1,20})\s+(\d[\d,]*)\s+(\d[\d,]*)\s+(\d[\d,]*)\s+(\d[\d,]*)\s*$")

# Known-good values from the four archived dialogs (operator screenshots), used by --selftest.
FIXTURES = {
    "b1794996045918.png": {"points": 686, "dealt": 29462, "taken": 28, "turns": 7,
                           "unit": ("Qiongjiu", 29462, 17, 28, 4)},
    "b1794996407247.png": {"points": 161, "dealt": 1630, "taken": 28, "turns": 7,
                           "unit": ("Makiatto", 1630, 22, 28, 2628)},
    "b1794996979340.png": {"points": 302, "dealt": 5721, "taken": 28, "turns": 7,
                           "unit": ("Makiatto", 5721, 14, 28, 0)},
}


def ocr(png: Path) -> str:
    if not TESSERACT.exists():
        raise SystemExit(f"tesseract not found at {TESSERACT} — install with: winget install UB-Mannheim.TesseractOCR")
    result = subprocess.run([str(TESSERACT), str(png), "stdout", "--psm", "6"],
                            capture_output=True, text=True, timeout=120)
    return result.stdout


def ocr_image(image) -> str:
    """OCR a PIL image (used by the watcher, which already holds the frame)."""
    tmp = Path(tempfile.mkdtemp(prefix="maki_ocr_")) / "crop.png"
    image.save(tmp)
    return ocr(tmp)


def parse_number(token: str) -> int:
    return int(token.replace(",", ""))


def parse(text: str) -> dict:
    record: dict = {"challenge_points": None, "damage_dealt_total": None,
                    "damage_taken_total": None, "combat_turns": None, "units": []}

    if m := POINTS.search(text):
        record["challenge_points"] = parse_number(m.group(1))
    if m := SUMMARY_DEALT.search(text):
        record["damage_dealt_total"] = parse_number(m.group(1))
    if m := SUMMARY_TAKEN.search(text):
        record["damage_taken_total"] = parse_number(m.group(1))
    if m := SUMMARY_TURNS.search(text):
        record["combat_turns"] = parse_number(m.group(1))

    for line in text.splitlines():
        m = UNIT_ROW.search(line.strip())
        if not m:
            continue
        name, dealt, stability, taken, healed = m.groups()
        if name.lower() in {"damage", "dealt", "units", "stats", "level", "broken"}:
            continue
        record["units"].append({
            "name": name,
            "damage_dealt": parse_number(dealt),
            "stability_broken": parse_number(stability),
            "damage_taken": parse_number(taken),
            "damage_healed": parse_number(healed),
        })

    # Completeness: the screen prints a grand total *and* per-unit rows, and the list scrolls. Rows below the fold are
    # invisible to OCR, so the only way a partial read can be caught is by reconciling the two.
    if record["damage_dealt_total"] and record["units"]:
        accounted = sum(u["damage_dealt"] for u in record["units"])
        record["units_captured"] = len(record["units"])
        record["damage_accounted"] = accounted
        record["damage_unaccounted"] = record["damage_dealt_total"] - accounted
        record["complete"] = accounted == record["damage_dealt_total"]
    else:
        record["units_captured"] = len(record["units"])
        record["complete"] = False

    return record


def selftest(directory: Path) -> int:
    failures = 0
    for name, expected in FIXTURES.items():
        png = directory / name
        if not png.exists():
            print(f"SKIP {name} (not found)")
            continue
        got = parse(ocr(png))
        problems = []
        field_map = {"challenge_points": "points", "damage_dealt_total": "dealt",
                     "damage_taken_total": "taken", "combat_turns": "turns"}
        for key, expected_key in field_map.items():
            if got[key] != expected[expected_key]:
                problems.append(f"{key}: {got[key]} != {expected[expected_key]}")
        if not got["units"]:
            problems.append("no unit row parsed")
        else:
            unit = got["units"][0]
            exp_name, exp_dealt, exp_stab, exp_taken, exp_healed = expected["unit"]
            for label, value, want in (("name", unit["name"], exp_name), ("dealt", unit["damage_dealt"], exp_dealt),
                                       ("stability", unit["stability_broken"], exp_stab),
                                       ("taken", unit["damage_taken"], exp_taken),
                                       ("healed", unit["damage_healed"], exp_healed)):
                if value != want:
                    problems.append(f"unit {label}: {value} != {want}")
        status = "OK  " if not problems else "FAIL"
        print(f"{status} {name}: {json.dumps(got, ensure_ascii=False)}")
        if problems:
            failures += 1
            for p in problems:
                print(f"     - {p}")
    print(f"\n{'all fixtures pass' if failures == 0 else f'{failures} fixture(s) failed'}")
    return 0 if failures == 0 else 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--png", type=Path, help="the archived dialog crop")
    parser.add_argument("--battle", help="battle id to stamp on the record")
    parser.add_argument("--selftest", action="store_true")
    parser.add_argument("--dir", type=Path,
                        default=Path("C:/Users/IMMorTal34/AppData/Local/hermes/cache/scratch/p502/damage-stats"))
    args = parser.parse_args()

    if args.selftest:
        return selftest(args.dir)
    if not args.png:
        parser.error("--png or --selftest required")

    record = parse(ocr(args.png))
    record["kind"] = "battle_stats"
    record["schema"] = 1
    record["battle_id"] = args.battle or args.png.stem
    record["source"] = "ocr:tesseract"
    record["png"] = args.png.name
    print(json.dumps(record, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
