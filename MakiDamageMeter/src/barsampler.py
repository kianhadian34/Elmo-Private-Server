#!/usr/bin/env python3
"""Watch the enemy's HP bar during a battle, from pixels (read-only).

The bar is the only representation of enemy HP that is live: the challenge screen's "1956K/1956K" is a static preview,
the unit records do not update, and the text copies are cached. A bar's filled width *is* the HP fraction, so damage
between two frames is a subtraction.

Method: capture the window with PrintWindow (works while the game is behind other windows), find the longest
horizontal run of bar-red pixels, and log its geometry. A decreasing run length at the enemy's bar row is damage.

Usage:
    python MakiDamageMeter/src/barsampler.py --minutes 20 --out bars.jsonl --frames frame
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import json
import sys
import time
from pathlib import Path

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parent))
import wincap as cap  # noqa: E402


def longest_red_run(image, min_length: int):
    """The longest horizontal red run in the upper 60 % of the frame — where the target bar lives."""
    width, height = image.size
    pixels = image.load()
    limit = int(height * 0.6)
    best = (0, 0, 0, 0)   # length, y, x0, x1

    for y in range(0, limit, 2):          # every other row is enough and twice as fast
        start = None
        for x in range(width):
            r, g, b = pixels[x, y]
            red = r > 120 and r > g * 1.6 and r > b * 1.4
            if red:
                if start is None:
                    start = x
            else:
                if start is not None:
                    length = x - start
                    if length > best[0]:
                        best = (length, y, start, x - 1)
                    start = None
        if start is not None and width - start > best[0]:
            best = (width - start, y, start, width - 1)

    return best if best[0] >= min_length else None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--minutes", type=float, default=20)
    parser.add_argument("--hz", type=float, default=2)
    parser.add_argument("--min-length", type=int, default=200)
    parser.add_argument("--out", type=Path, default=Path("bars.jsonl"))
    parser.add_argument("--frames", type=Path, help="save a PNG every ~10 s here (probes the layout)")
    args = parser.parse_args()

    hwnd, rect = cap.game_window()
    print(f"window 0x{hwnd:X} {rect.right - rect.left}x{rect.bottom - rect.top}", file=sys.stderr)

    args.out.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.time() + args.minutes * 60
    last = None
    samples = 0
    saved = 0

    with args.out.open("w", encoding="utf-8") as sink:
        while time.time() < deadline:
            started = time.time()
            image = cap.grab(hwnd, rect)
            run = longest_red_run(image, args.min_length)
            samples += 1

            if run:
                length, y, x0, x1 = run
                entry = {"schema": 1, "kind": "bar", "t_ms": int(time.time() * 1000),
                         "length": length, "y": y, "x0": x0, "x1": x1}
                key = (length, y, x0, x1)
                if key != last:
                    sink.write(json.dumps(entry) + "\n")
                    sink.flush()
                    if last is not None:
                        print(f"{time.strftime('%H:%M:%S')}  bar {last[0]:4d} -> {length:4d} px  "
                              f"(y={y} x={x0}..{x1})", flush=True)
                    last = key

            if args.frames and samples % 20 == 0:
                args.frames.mkdir(parents=True, exist_ok=True)
                image.save(args.frames / f"frame_{saved:03d}.png")
                saved += 1

            time.sleep(max(0.0, 1.0 / max(0.1, args.hz) - (time.time() - started)))

    print(f"done: {samples} samples, {saved} frame(s) saved -> {args.out}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
