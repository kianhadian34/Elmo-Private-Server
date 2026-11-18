#!/usr/bin/env python3
"""Watch the UI-text heap for new numeric strings (damage numbers as rendered text).

Damage numbers are short digit strings the client renders per hit. They live in the same heap as every other UI string,
so polling that region and reporting *new* digit runs gives a timestamped stream of what the battle displayed — without a
debugger, without hooks, read-only.

The region is re-anchored every few seconds (the heap moves as scenes change), so the watcher follows the client from the
lobby into a battle without being restarted.

Usage:
    python MakiDamageMeter/src/arena_watch.py --minutes 20 --out arena.jsonl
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

ANCHOR = "</color>/".encode("utf-16-le")
DIGITS = re.compile(r"^\d{2,7}$")
ROI_MB = 32
CHUNK = 2 * 1024 * 1024


def find_anchor(process: winmem.Process) -> int | None:
    hits = process.scan_bytes(ANCHOR, limit=1)
    return hits[0] if hits else None


def digit_strings(process: winmem.Process, start: int, size: int) -> list[tuple[int, str]]:
    """Every UTF-16 run of 2-7 digits inside the window, with its address."""
    out: list[tuple[int, str]] = []
    address = start
    end = start + size
    while address < end:
        data = process.read(address, min(CHUNK, end - address))
        if data:
            run_start = None
            for i in range(0, len(data) - 1, 2):
                ch = data[i]
                if 48 <= ch <= 57 and data[i + 1] == 0:
                    if run_start is None:
                        run_start = i
                else:
                    if run_start is not None and 4 <= i - run_start <= 14:
                        text = data[run_start:i].decode("utf-16-le", "ignore")
                        if DIGITS.match(text):
                            out.append((address + run_start, text))
                    run_start = None
        address += CHUNK
    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--minutes", type=float, default=20)
    parser.add_argument("--out", type=Path, default=Path("arena.jsonl"))
    args = parser.parse_args()

    process = winmem.Process(winmem.standalone_pid())
    args.out.parent.mkdir(parents=True, exist_ok=True)

    seen: set[str] = set()
    primed = False
    deadline = time.time() + args.minutes * 60
    centre = find_anchor(process)
    last_anchor = 0.0
    events = 0

    with args.out.open("w", encoding="utf-8") as sink:
        while time.time() < deadline:
            if centre is None or time.time() - last_anchor > 30:
                found = find_anchor(process)
                if found:
                    centre = found
                    last_anchor = time.time()
                    print(f"anchored at 0x{centre:012X}", file=sys.stderr, flush=True)

            if centre is None:
                time.sleep(1)
                continue

            start = max(0, centre - ROI_MB * 1024 * 1024 // 2)
            for address, text in digit_strings(process, start, ROI_MB * 1024 * 1024):
                key = f"{address}:{text}"
                if key in seen:
                    continue
                seen.add(key)
                if not primed:            # first pass is the baseline, not events
                    continue
                events += 1
                sink.write(json.dumps({"t_ms": int(time.time() * 1000), "addr": f"0x{address:012X}",
                                       "text": text}) + "\n")
                sink.flush()
                print(f"{time.strftime('%H:%M:%S')}  0x{address:012X}  {text}", flush=True)

            primed = True
            time.sleep(0.08)

    print(f"done: {events} new digit string(s) -> {args.out}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
