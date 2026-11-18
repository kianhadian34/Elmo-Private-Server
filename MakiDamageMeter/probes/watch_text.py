#!/usr/bin/env python3
"""Poll the client's UI text for HP readouts (read-only).

The HUD stores its text as plain UTF-16 in memory with rich-text markup still embedded, e.g.

    31 00 39 00 35 00 36 00 4b 00 3c 00 2f 00 63 00 6f 00 6c 00 6f 00 72 00 3e 00   "1956K</color>"

which means the displayed numbers can be read without OCR and without chasing pointers: scan once for a known
string to locate the text arena, then poll a window around it for new readouts.

This is a probe, not the collector: it prints what it sees and how it changes, so the parsing rules can be settled
before anything is wired into the dataset.

Usage:
    python MakiDamageMeter/probes/watch_text.py --pattern "K</color>/" --seconds 30
    python MakiDamageMeter/probes/watch_text.py --pattern "1956K" --window-mb 16 --hz 5
"""

from __future__ import annotations

import argparse
import re
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
import winmem  # noqa: E402

# "1956K</color>/1956K", "<color=#ff0000>1956K</color>/1956K", "3157/3157", "12.3K/45.6K" ...
HP_PAIR = re.compile(r"([\d][\d.,]*[KM]?)(?:</color>)?/([\d][\d.,]*[KM]?)")


def find_anchors(process: winmem.Process, needle: str, limit: int = 40) -> list[int]:
    return process.scan_bytes(needle.encode("utf-16-le"), limit=limit)


def read_text_window(process: winmem.Process, centre: int, size: int) -> list[tuple[int, str]]:
    """All UTF-16-looking runs inside a window, with their addresses.

    Read in 64 KB chunks: `ReadProcessMemory` fails for the whole request if any page in the span is unmapped, and
    an 8 MB window centred on the text arena always contains such pages.
    """
    out: list[tuple[int, str]] = []
    chunk = 64 * 1024
    address = centre
    end = centre + size

    while address < end:
        data = process.read(address, min(chunk, end - address))
        if data:
            run_start = None
            for i in range(0, len(data) - 1, 2):
                char = data[i]
                if 32 <= char < 127 and data[i + 1] == 0:
                    if run_start is None:
                        run_start = i
                else:
                    if run_start is not None and i - run_start >= 6:
                        out.append((address + run_start, data[run_start:i].decode("utf-16-le", "ignore")))
                    run_start = None
            if run_start is not None and len(data) - run_start >= 6:
                out.append((address + run_start, data[run_start:].decode("utf-16-le", "ignore")))
        address += chunk

    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--pattern", default="K</color>/", help="UTF-16 text used to locate the UI text arena")
    parser.add_argument("--window-mb", type=int, default=8, help="how much memory around the anchor to poll")
    parser.add_argument("--seconds", type=float, default=30)
    parser.add_argument("--hz", type=float, default=5)
    args = parser.parse_args()

    process = winmem.Process(winmem.standalone_pid())
    anchors = find_anchors(process, args.pattern)
    print(f"anchor {args.pattern!r}: {len(anchors)} occurrence(s)", file=sys.stderr)
    for a in anchors[:6]:
        print(f"  0x{a:012X}", file=sys.stderr)
    if not anchors:
        print("not found — is the battle with the enemy panel on screen?", file=sys.stderr)
        return 1

    centre = anchors[0]
    size = args.window_mb * 1024 * 1024
    start = max(0, centre - size // 2)

    print(f"polling {args.window_mb} MB around 0x{start:012X} at {args.hz:g} Hz", file=sys.stderr)
    seen: dict[str, int] = {}
    deadline = time.time() + args.seconds
    while time.time() < deadline:
        for address, text in read_text_window(process, start, size):
            for match in HP_PAIR.finditer(text):
                pair = f"{match.group(1)}/{match.group(2)}"
                key = f"0x{address:012X}:{pair}"
                if key in seen:
                    seen[key] += 1
                    continue
                seen[key] = 1
                stamp = time.strftime("%H:%M:%S")
                print(f"{stamp}  0x{address:012X}  {pair}   (context: {text[:60]!r})")
        time.sleep(1.0 / max(1.0, args.hz))

    print(f"\ndistinct readouts seen: {len(seen)}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
