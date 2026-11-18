#!/usr/bin/env python3
"""Sample the HUD's HP readouts by sweeping memory for rendered text.

The client keeps UI text in memory as plain UTF-16 with rich-text markup intact, e.g.

    "<color=#efefef>1956K</color>/1956K"

A full sweep finds those strings in ~6 s, which is too slow for frame-accurate DPS but comfortably fast enough for a
**turn-based** game: one sample per action, and a change between samples is that action's damage.

This tool exists because the per-doll unit records do not update during combat (measured over several fights), while
the HUD is by definition what the player sees. It logs every distinct (address, text) it sees and every change.

Usage:
    python MakiDamageMeter/src/hud.py --minutes 30 --out hud.jsonl
    python MakiDamageMeter/src/hud.py --pattern "1956K" --minutes 5
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import winmem  # noqa: E402

PAIR = re.compile(r"([\d][\d.,]*[KM]?)(?:</color>)?/([\d][\d.,]*[KM]?)")


def parse_number(token: str) -> float | None:
    token = token.replace(",", "")
    scale = 1.0
    if token.endswith("K"):
        scale, token = 1_000.0, token[:-1]
    elif token.endswith("M"):
        scale, token = 1_000_000.0, token[:-1]
    try:
        return float(token) * scale
    except ValueError:
        return None


def sweep(process: winmem.Process, needle: str) -> list[dict]:
    """One full pass: every rendered string containing the needle, with any cur/max pair parsed out."""
    pattern = needle.encode("utf-16-le")
    out: list[dict] = []

    for hit in process.scan_bytes(pattern, limit=200):
        # walk back to the start of the string (length prefix gives the exact length)
        for back in range(4, 120, 2):
            header = process.read(hit - back, 4)
            if not header:
                continue
            length = int.from_bytes(header, "little")
            if 0 < length < 200:
                raw = process.read(hit - back, 4 + length * 2)
                if not raw:
                    continue
                text = raw[4:4 + length * 2].decode("utf-16-le", "ignore")
                if needle not in text:
                    continue
                match = PAIR.search(text)
                out.append({
                    "addr": f"0x{hit - back:012X}",
                    "text": text,
                    "cur": parse_number(match.group(1)) if match else None,
                    "max": parse_number(match.group(2)) if match else None,
                })
                break

    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--pattern", default="</color>/",
                        help="UTF-16 text to sweep for (default: the markup between current and max HP)")
    parser.add_argument("--minutes", type=float, default=30)
    parser.add_argument("--interval", type=float, default=0,
                        help="seconds between sweeps (default: as fast as a sweep finishes, ~6 s)")
    parser.add_argument("--out", type=Path, default=Path("hud.jsonl"))
    args = parser.parse_args()

    process = winmem.Process(winmem.standalone_pid())
    args.out.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.time() + args.minutes * 60

    # addr -> last (cur, max) seen, so only real changes are written
    last: dict[str, tuple[float | None, float | None]] = {}
    samples = 0
    changes = 0

    with args.out.open("w", encoding="utf-8") as sink:
        while time.time() < deadline:
            started = time.time()
            entries = sweep(process, args.pattern)
            samples += 1

            for entry in entries:
                key = entry["addr"]
                pair = (entry["cur"], entry["max"])
                previous = last.get(key)

                if previous == pair:
                    continue

                last[key] = pair
                sink.write(json.dumps({
                    "schema": 1,
                    "kind": "hud",
                    "t_ms": int(time.time() * 1000),
                    "addr": key,
                    "text": entry["text"],
                    "cur": entry["cur"],
                    "max": entry["max"],
                    "delta": (previous[0] - pair[0]) if previous and previous[0] is not None and pair[0] is not None else None,
                }) + "\n")
                sink.flush()

                if previous is not None:
                    changes += 1
                    print(f"{time.strftime('%H:%M:%S')}  {entry['text']!r}  (was {previous[0]} -> {pair[0]})", flush=True)

            elapsed = time.time() - started
            print(f"  sweep {samples}: {len(entries)} readout(s) in {elapsed:.1f}s", file=sys.stderr, flush=True)
            time.sleep(max(0.0, args.interval))

    print(f"done: {samples} sweeps, {changes} change(s) -> {args.out}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
