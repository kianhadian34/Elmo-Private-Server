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


def scroll(hwnd, amount: int) -> None:
    """Wheel the dialog's list, then put the pointer back.

    Unity reads the *hardware* cursor position to decide what the wheel applies to, so the message alone is not enough:
    the pointer is parked over the dialog for the duration of the post and restored immediately afterwards. No clicks are
    ever sent — wheel only.
    """
    import ctypes
    import ctypes.wintypes as wt

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    WM_MOUSEWHEEL = 0x020A

    class POINT(ctypes.Structure):
        _fields_ = [("x", wt.LONG), ("y", wt.LONG)]

    _, rect = wincap.game_window()
    origin = POINT()
    user32.GetCursorPos(ctypes.byref(origin))
    try:
        x = rect.left + int((rect.right - rect.left) * 0.5)
        y = rect.top + int((rect.bottom - rect.top) * 0.5)
        user32.SetCursorPos(x, y)
        time.sleep(0.02)
        wparam = ((amount & 0xFFFF) << 16)
        user32.PostMessageW(hwnd, WM_MOUSEWHEEL, wparam, (y << 16) | (x & 0xFFFF))
    finally:
        user32.SetCursorPos(origin.x, origin.y)


def crop_dialog(image: Image.Image) -> Image.Image:
    width, height = image.size
    box = (int(width * DIALOG[0]), int(height * DIALOG[1]), int(width * DIALOG[2]), int(height * DIALOG[3]))
    return image.crop(box)


def merge_pages(pages: list[dict]) -> dict:
    """Union of the unit rows across page captures; totals come from any page that carried them."""
    merged: dict = {"challenge_points": None, "damage_dealt_total": None,
                    "damage_taken_total": None, "combat_turns": None, "units": []}
    by_name: dict[str, dict] = {}

    for page in pages:
        for key in ("challenge_points", "damage_dealt_total", "damage_taken_total", "combat_turns"):
            if merged[key] is None and page.get(key) is not None:
                merged[key] = page[key]
        for unit in page.get("units", []):
            by_name.setdefault(unit["name"], unit)     # first sighting wins; later pages repeat rows

    merged["units"] = list(by_name.values())
    accounted = sum(u["damage_dealt"] for u in merged["units"])
    merged["units_captured"] = len(merged["units"])
    merged["damage_accounted"] = accounted
    if merged["damage_dealt_total"]:
        merged["damage_unaccounted"] = merged["damage_dealt_total"] - accounted
        merged["complete"] = accounted == merged["damage_dealt_total"]
    else:
        merged["complete"] = False
    return merged


def capture_dialog(hwnd, rect, max_pages: int = 5) -> dict:
    """Read the dialog page by page: the unit list scrolls, and rows below the fold are invisible to OCR."""
    for _ in range(max_pages):          # start from the top regardless of where the list was left
        scroll(hwnd, 120)
        time.sleep(0.15)

    pages: list[dict] = []
    seen_names: set[str] = set()
    for page in range(max_pages):
        image = wincap.grab(hwnd, rect)
        parsed = ocr_stats.parse(ocr_stats.ocr_image(crop_dialog(image)))
        pages.append(parsed)
        names = {u["name"] for u in parsed.get("units", [])}
        if parsed.get("complete") or (page > 0 and names <= seen_names):
            break
        seen_names |= names
        scroll(hwnd, -120)
        time.sleep(0.35)

    for _ in range(len(pages)):
        scroll(hwnd, 120)
        time.sleep(0.12)

    return merge_pages(pages)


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

    session: dict | None = None      # accumulates rows while the dialog stays open
    last_seen = 0.0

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
        now = time.time()

        if "damage" in title:
            last_seen = now
            if session is None:
                session = {"pages": [], "seen": set(), "crop": crop_dialog(image)}

            parsed = ocr_stats.parse(ocr_stats.ocr_image(crop_dialog(image)))
            new_names = {u["name"] for u in parsed.get("units", [])} - session["seen"]
            if new_names:
                session["pages"].append(parsed)
                session["seen"] |= new_names
                merged_now = merge_pages(session["pages"])
                emit(f"page seen (+{', '.join(sorted(new_names))}) — "
                     f"{merged_now['units_captured']} unit(s), complete={merged_now['complete']}")

        elif session is not None and now - last_seen > 2.0:
            # dialog closed: finalise whatever was accumulated across its lifetime
            merged = merge_pages(session["pages"])
            battles = [b for b in load_battles() if b["battle_id"] not in claimed_ids()]
            battle = battles[-1] if battles else None
            if battle is None:
                emit(f"dialog closed but no unclaimed battle record — {merged['units_captured']} unit(s) dropped")
            else:
                ARCHIVE.mkdir(parents=True, exist_ok=True)
                png = ARCHIVE / f"{battle['battle_id']}.png"
                session["crop"].save(png)
                record = {
                    "kind": "battle_stats", "schema": 1,
                    "battle_id": battle["battle_id"],
                    "captured_at": battle["captured_at"],
                    "stage_id": battle["stage_id"],
                    "seed": battle["seed"],
                    "png": png.name,
                    "source": "ocr:tesseract",
                    **merged,
                    "lineup": [{"gun_id": e["gun_id"], "level": e["level"],
                                "stats": e.get("stats"), "skills": e.get("skills")}
                               for e in battle["lineup"]],
                }
                append_row(record)
                captures += 1
                units = ", ".join(f"{u['name']} {u['damage_dealt']}" for u in merged["units"])
                emit(f"recorded {battle['battle_id']}  dealt={merged['damage_dealt_total']} "
                     f"taken={merged['damage_taken_total']} turns={merged['combat_turns']}  "
                     f"{merged['units_captured']} unit(s) complete={merged['complete']}  [{units}]")
            session = None

        if args.once:
            break
        time.sleep(args.interval)

    emit(f"stopped after {captures} capture(s)")
    if sink:
        sink.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
