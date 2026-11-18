#!/usr/bin/env python3
"""Watch for the Damage Stats dialog and record it automatically.

Runs in the background while the operator plays: every poll it captures the standalone client's window, OCRs a thin
strip where the dialog's title sits, and when the title appears it OCRs the full dialog, pairs it with the newest
unclaimed `battle` record, and appends the row to `data/samples.jsonl`.

Detection is a *title-strip* OCR rather than a full-frame one: measured, it returns "Damage Stats" on the dialog and an
empty string on every other screen, at a fraction of the cost.

Nothing is written twice: the parsed content is hashed, and a repeat of the same screen is skipped, so leaving the
dialog open for ten minutes produces one row.

Usage:
    python MakiDamageMeter/src/autowatch.py --hours 8 --log autowatch.log
    python MakiDamageMeter/src/autowatch.py --once      # single pass, for testing
"""

from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import sys
import tempfile
import time
from pathlib import Path

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ocr_stats  # noqa: E402
import wincap  # noqa: E402

DATASET = Path(__file__).resolve().parents[1] / "data" / "samples.jsonl"
ARCHIVE = Path(__file__).resolve().parents[1] / "data" / "damage-stats"
BATTLE_LOGS = [Path("ElmoSimulator/bin/Debug/net8.0/artifacts/battles/battles.jsonl"),
               Path("artifacts/battles/battles.jsonl")]
TITLE_STRIP = (0.35, 0.16, 0.65, 0.245)      # measured: "Damage Stats" lands inside this band
DIALOG = (0.16, 0.14, 0.84, 0.86)


def log(message: str) -> None:
    stamp = time.strftime("%H:%M:%S")
    print(f"{stamp}  {message}", flush=True)


def battle_log() -> Path | None:
    for candidate in BATTLE_LOGS:
        if candidate.exists():
            return candidate
    return None


def load_battles() -> list[dict]:
    path = battle_log()
    if path is None:
        return []
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
    return [r for r in rows if r.get("kind") == "battle"]


def claimed_ids() -> set[str]:
    if not DATASET.exists():
        return set()
    return {json.loads(line).get("battle_id") for line in DATASET.read_text(encoding="utf-8").splitlines() if line.strip()}


def append_row(record: dict) -> None:
    DATASET.parent.mkdir(parents=True, exist_ok=True)
    rows = []
    if DATASET.exists():
        rows = [json.loads(line) for line in DATASET.read_text(encoding="utf-8").splitlines() if line.strip()]
    rows = [r for r in rows if r.get("battle_id") != record["battle_id"]]
    rows.append(record)
    with DATASET.open("w", encoding="utf-8", newline="\n") as sink:
        for row in rows:
            sink.write(json.dumps(row, ensure_ascii=False) + "\n")


def strip_text(image: Image.Image) -> str:
    width, height = image.size
    box = (int(width * TITLE_STRIP[0]), int(height * TITLE_STRIP[1]),
           int(width * TITLE_STRIP[2]), int(height * TITLE_STRIP[3]))
    tmp = Path(tempfile.gettempdir()) / "maki_title_strip.png"
    image.crop(box).save(tmp)
    result = subprocess.run([str(ocr_stats.TESSERACT), str(tmp), "stdout", "--psm", "7"],
                            capture_output=True, text=True, timeout=60)
    return result.stdout.strip()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--hours", type=float, default=8)
    parser.add_argument("--interval", type=float, default=1.0)
    parser.add_argument("--once", action="store_true", help="single pass (testing)")
    parser.add_argument("--log", type=Path, help="append a log file as well as stdout")
    args = parser.parse_args()

    sink = args.log.open("a", encoding="utf-8") if args.log else None
    seen_signature: str | None = None
    deadline = time.time() + args.hours * 3600
    captures = 0

    def emit(line: str) -> None:
        log(line)
        if sink:
            sink.write(f"{time.strftime('%Y-%m-%d %H:%M:%S')}  {line}\n")
            sink.flush()

    emit(f"watching for the Damage Stats dialog ({args.hours:g}h, {args.interval:g}s poll)")

    while time.time() < deadline or args.once:
        try:
            hwnd, rect = wincap.game_window()
        except SystemExit:
            if args.once:
                emit("game not running")
                break
            time.sleep(5)
            continue

        image = wincap.grab(hwnd, rect)
        title = strip_text(image).lower()

        if "damage" in title:
            width, height = image.size
            box = (int(width * DIALOG[0]), int(height * DIALOG[1]), int(width * DIALOG[2]), int(height * DIALOG[3]))
            crop = image.crop(box)

            ARCHIVE.mkdir(parents=True, exist_ok=True)
            parsed = ocr_stats.parse(ocr_stats.ocr_image(crop))

            signature = hashlib.sha1(json.dumps(parsed, sort_keys=True).encode()).hexdigest()
            if signature == seen_signature:
                if args.once:
                    break
                time.sleep(args.interval)
                continue
            seen_signature = signature

            if not parsed.get("units"):
                emit(f"dialog seen but no unit row parsed: {parsed}")
            else:
                battles = [b for b in load_battles() if b["battle_id"] not in claimed_ids()]
                battle = battles[-1] if battles else None
                if battle is None:
                    emit(f"dialog parsed but no unclaimed battle record — {parsed['units']}")
                else:
                    png = ARCHIVE / f"{battle['battle_id']}.png"
                    crop.save(png)
                    record = {
                        "kind": "battle_stats", "schema": 1,
                        "battle_id": battle["battle_id"],
                        "captured_at": battle["captured_at"],
                        "stage_id": battle["stage_id"],
                        "seed": battle["seed"],
                        "png": png.name,
                        "source": "ocr:tesseract",
                        **parsed,
                        "lineup": [{"gun_id": e["gun_id"], "level": e["level"],
                                    "stats": e.get("stats"), "skills": e.get("skills")}
                                   for e in battle["lineup"]],
                    }
                    append_row(record)
                    captures += 1
                    units = ", ".join(f"{u['name']} {u['damage_dealt']}" for u in parsed["units"])
                    emit(f"captured {battle['battle_id']}  dealt={parsed['damage_dealt_total']} "
                         f"taken={parsed['damage_taken_total']} turns={parsed['combat_turns']}  [{units}]")

        if args.once:
            break
        time.sleep(args.interval)

    emit(f"stopped after {captures} capture(s)")
    if sink:
        sink.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
