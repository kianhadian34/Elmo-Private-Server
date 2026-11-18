#!/usr/bin/env python3
"""Capture the post-battle "Damage Stats" dialog and file it with its battle record.

The client computes per-doll outcome numbers and shows them here:

    Damage dealt / Damage taken / Combat turns / Challenge Points
    per unit: Damage Dealt, Stability Broken, Damage Taken, Damage Healed

That is the authoritative outcome side of the dataset — the unit records do not update, the enemy's HP exists only as
text, and the bar is not isolatable by colour. So the workflow is: fight → open Damage Stats → capture the dialog →
pair it with the `battle` record the server wrote at deploy.

This tool does the capture and the pairing; reading the digits is a separate step (OCR or template matching), and the
archived PNG is the source of truth either way.

Usage:
    python MakiDamageMeter/src/damagestats.py --battle newest --out ..\\artifacts\\damage-stats
    python MakiDamageMeter/src/damagestats.py --list
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ocr_stats  # noqa: E402
import wincap  # noqa: E402

# The dialog occupies a centred box; fractions measured from the operator's screenshot of the live client
# (1774x999) and expressed relatively so any resolution works: x 0.169-0.829, y 0.155-0.841.
DIALOG = (0.16, 0.14, 0.84, 0.86)

BATTLE_LOG = Path("ElmoSimulator/bin/Debug/net8.0/artifacts/battles/battles.jsonl")
BATTLE_LOG_ALT = Path("artifacts/battles/battles.jsonl")


def battle_log() -> Path:
    for candidate in (BATTLE_LOG, BATTLE_LOG_ALT):
        if candidate.exists():
            return candidate
    raise SystemExit("no battle log — deploy a team first")


def latest_battle(battle_id: str | None) -> dict:
    path = battle_log()
    records = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
    battles = [r for r in records if r.get("kind") == "battle"]
    if not battles:
        raise SystemExit(f"no battle records in {path}")
    if battle_id in (None, "newest"):
        return battles[-1]
    for record in reversed(battles):
        if record["battle_id"] == battle_id:
            return record
    raise SystemExit(f"battle {battle_id} not found in {path}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--battle", default="newest", help="battle id, or 'newest'")
    parser.add_argument("--out", type=Path, default=Path("artifacts/damage-stats"))
    parser.add_argument("--list", action="store_true", help="list archived captures and exit")
    parser.add_argument("--from-png", type=Path,
                        help="skip capture and OCR this existing crop instead (re-processing an archive)")
    args = parser.parse_args()

    if args.list:
        for path in sorted(args.out.glob("*.png")):
            print(path.name)
        return 0

    battle = latest_battle(args.battle)

    if args.from_png:
        png = args.from_png
        box = None
    else:
        hwnd, rect = wincap.game_window()
        image = wincap.grab(hwnd, rect)
        width, height = image.size
        box = (int(width * DIALOG[0]), int(height * DIALOG[1]), int(width * DIALOG[2]), int(height * DIALOG[3]))
        crop = image.crop(box)
        args.out.mkdir(parents=True, exist_ok=True)
        png = args.out / f"{battle['battle_id']}.png"
        crop.save(png)
        full = args.out / f"{battle['battle_id']}.full.png"
        image.save(full)

    sidecar = args.out / f"{battle['battle_id']}.json"
    sidecar.parent.mkdir(parents=True, exist_ok=True)
    sidecar.write_text(json.dumps({
        "battle_id": battle["battle_id"],
        "captured_at": battle["captured_at"],
        "stage_id": battle["stage_id"],
        "seed": battle["seed"],
        "lineup": [entry["gun_id"] for entry in battle["lineup"]],
        "crop_box": box,
        "png": png.name,
        "full": full.name if not args.from_png else None,
        "note": "digits not yet extracted; the PNG is the source of truth",
    }, indent=2), encoding="utf-8")

    print(f"archived {png} for battle {battle['battle_id']}", file=sys.stderr)

    # OCR the dialog so the numbers never pass through a human. The parser is fixture-tested against every archived
    # dialog whose values are known (see ocr_stats.py --selftest).
    record = ocr_stats.parse(ocr_stats.ocr(png))
    record.update({
        "kind": "battle_stats", "schema": 1,
        "battle_id": battle["battle_id"],
        "captured_at": battle["captured_at"],
        "stage_id": battle["stage_id"],
        "seed": battle["seed"],
        "png": png.name,
        "source": "ocr:tesseract",
    })
    record["lineup"] = [{"gun_id": e["gun_id"], "level": e["level"],
                         "stats": e.get("stats"), "skills": e.get("skills")} for e in battle["lineup"]]

    dataset = Path(__file__).resolve().parents[1] / "data" / "samples.jsonl"
    dataset.parent.mkdir(parents=True, exist_ok=True)
    existing = []
    if dataset.exists():
        existing = [json.loads(line) for line in dataset.read_text(encoding="utf-8").splitlines() if line.strip()]
    existing = [row for row in existing if row.get("battle_id") != battle["battle_id"]]
    existing.append(record)
    with dataset.open("w", encoding="utf-8", newline="\n") as sink:
        for row in existing:
            sink.write(json.dumps(row, ensure_ascii=False) + "\n")

    print(json.dumps({k: record[k] for k in ("battle_id", "challenge_points", "damage_dealt_total",
                                             "damage_taken_total", "combat_turns", "units")},
                     indent=2, ensure_ascii=False))
    print(f"dataset: {dataset} ({len(existing)} row(s))", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
