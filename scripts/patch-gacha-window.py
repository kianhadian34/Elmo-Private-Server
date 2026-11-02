#!/usr/bin/env python3
"""Extend every Growth-Data gacha banner's window so old banners stay on the rail.

Why this exists
---------------
The Procurement rail is driven by the **client's own** `us/GachaData.bytes`, not by the server: each
banner row carries `start` (field 7) and `end` (field 8) as unix seconds, and a banner whose window
does not contain the client's clock is simply not drawn. `SC_GachaList` names banners, but naming one
whose own window has closed does nothing.

P147 established the fix: rewrite the `end` field in place — one int64 per banner. This script does
that for every banner, and additionally pulls any *future* `start` back to just before now, so a
banner scheduled for later in the table is live too. Nothing else in the row is touched.

Why in place: the table is `[int32 headerSize][header index][records]`, and the index stores each
record's (offset, length). Rewriting a varint **without changing its length** leaves every offset
valid, so the file needs no rebuild and a diff shows only the timestamps that moved.

Usage
-----
    python scripts/patch-gacha-window.py --dry-run
    python scripts/patch-gacha-window.py --years 2
    python scripts/patch-gacha-window.py --table <path> --restore <backup>
"""
from __future__ import annotations

import argparse
import datetime
import os
import re
import shutil
import struct
import sys
import time

DEFAULT_TABLE = (
    r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium_Data\LocalCache\Data\Table\us\GachaData.bytes"
)

MODELLED_TYPES = {1, 2, 3, 4, 5}
SECONDS_PER_YEAR = 365 * 24 * 60 * 60


def read_varint(buf: bytes, pos: int) -> tuple[int, int]:
    value = shift = 0
    while True:
        byte = buf[pos]
        pos += 1
        value |= (byte & 0x7F) << shift
        shift += 7
        if not byte & 0x80:
            return value, pos


def encode_varint_padded(value: int, width: int) -> bytes:
    """Encode `value` in exactly `width` bytes.

    The table writer pads every timestamp to a fixed width — all 215 `end` fields are **6-byte** varints
    whose minimal encoding is 5. Writing the minimal form shrinks the file by one byte per row and every
    offset after it shifts, which is exactly how the first patch attempt corrupted the table. Padding keeps
    the record length identical: set the continuation bit on the last minimal byte and append zero groups.
    """
    body = bytearray(encode_varint(value))
    if len(body) > width:
        raise ValueError(f"{value} needs {len(body)} bytes, field is {width}")
    while len(body) < width:
        body[-1] |= 0x80
        body.append(0x00)
    return bytes(body)


def encode_varint(value: int) -> bytes:
    out = bytearray()
    while True:
        byte = value & 0x7F
        value >>= 7
        if value:
            out.append(byte | 0x80)
        else:
            out.append(byte)
            return bytes(out)


def walk(body: bytes, base: int = 0):
    """Yield (field, wire, value, abs_start, abs_end) for a protobuf message."""
    pos = 0
    while pos < len(body):
        start = pos
        tag, pos = read_varint(body, pos)
        field, wire = tag >> 3, tag & 7
        if wire == 0:
            value, pos = read_varint(body, pos)
            yield field, wire, value, base + start, base + pos
        elif wire == 2:
            length, pos = read_varint(body, pos)
            value = body[pos:pos + length]
            pos += length
            yield field, wire, value, base + start, base + pos
        else:
            return


def records(data: bytes):
    """Yield (offset, length) for every record, read from the header index.

    The index entry is `f1 = record ordinal` and `f2 = { f1: offset, f2: length }` — one nesting level
    deeper than it looks; `GachaBannerTable.Parse` walks it the same way.
    """
    header_size = struct.unpack_from("<i", data, 0)[0]
    header = data[4:4 + header_size]
    for field, wire, entry, _, _ in walk(header):
        if field != 3 or wire != 2:
            continue
        for f2, w2, nested, _, _ in walk(entry):
            if f2 != 2 or w2 != 2:
                continue
            offset = length = 0
            for f3, w3, v3, _, _ in walk(nested):
                if w3 != 0:
                    continue
                if f3 == 1:
                    offset = v3
                elif f3 == 2:
                    length = v3
            if length > 0:
                yield offset, length


def parse_rows(data: bytes):
    """Yield one dict per table row, with the byte span of its `end` field.

    Keys used for duplicate detection:
      * character banners (type 3) — `f30`, the featured doll as a decimal string;
      * weapon banners (type 4)   — `f17`, the rate-up weapon as a decimal string.
    """
    header_size = struct.unpack_from("<i", data, 0)[0]
    body_start = 4 + header_size

    for offset, length in records(data):
        record_at = body_start + offset
        record = data[record_at:record_at + length]
        if len(record) < 2 or record[0] != 0x0A:
            continue
        _, pos = 1, 1
        row_len, pos = read_varint(record, pos)
        row = record[pos:pos + row_len]
        if not row:
            continue

        fields = {f: (w, v, s, e) for f, w, v, s, e in walk(row)}
        if 1 not in fields or 4 not in fields or fields[4][0] != 0:
            continue

        row_at = record_at + pos

        def text(number: int) -> str:
            if number not in fields:
                return ""
            wire, value, _, _ = fields[number]
            if wire == 2:
                return bytes(value).decode("utf-8", "replace")
            return str(value)

        yield {
            "id": fields[1][1],
            "type": fields[4][1],
            "start": fields[7][1] if 7 in fields and fields[7][0] == 0 else 0,
            "end": fields[8][1] if 8 in fields and fields[8][0] == 0 else 0,
            "end_at": row_at + fields[8][2] + len(encode_varint(8 << 3)) if 8 in fields else 0,
            "end_width": (fields[8][3] - fields[8][2] - len(encode_varint(8 << 3))) if 8 in fields else 0,
            "doll": text(30),
            "rate_up": text(29),
        }


def dedupe(data: bytearray, dry_run: bool) -> int:
    """Close every rerun: one character banner and one weapon banner per doll/weapon.

    The rail draws a card per live banner, so a doll with a first run and a rerun shows twice — the operator's
    "Rind" screenshot had her twice plus her weapon twice. The earliest window is kept (the original run); every
    later banner with the same key gets an `end` before its own start, which makes it permanently not-live
    without touching the rows that own the data.

    Runs **after** the window extension: the survivors keep their extended end, the reruns go dark.
    """
    now = int(time.time())
    groups: dict[tuple[int, str], list[dict]] = {}

    for row in parse_rows(bytes(data)):
        if row["type"] not in MODELLED_TYPES:
            continue
        if row["type"] == 3:
            key = row["doll"]
        elif row["type"] == 4:
            # f29 is the weapon disclosure, e.g. "5:10453,4:10452:11015:11023" — the elite weapon is the
            # banner's identity. f17/f18 look like ids but carry two values across all 97 rows, so keying on
            # them collapses every weapon banner into two groups and closes ~95 of them.
            match = re.search(r"5:(\d+)", row["rate_up"])
            key = match.group(1) if match else ""
        else:
            key = ""
        if not key:
            continue
        groups.setdefault((row["type"], key), []).append(row)

    closed = kept = 0
    report: list[str] = []

    for (banner_type, key), rows in sorted(groups.items()):
        rows.sort(key=lambda r: r["start"])
        keep = rows[0]
        kept += 1
        for rerun in rows[1:]:
            if rerun["end"] <= rerun["start"]:
                continue
            dead = rerun["start"] - 1
            try:
                new_bytes = encode_varint_padded(dead, rerun["end_width"])
            except ValueError:
                report.append(f"row {rerun['id']}: cannot encode {dead} in {rerun['end_width']} bytes")
                continue
            if not dry_run:
                data[rerun["end_at"]:rerun["end_at"] + rerun["end_width"]] = new_bytes
            closed += 1
        if len(rows) > 1:
            report.append(
                f"  type {banner_type} {key}: keep {keep['id']}, close "
                + ", ".join(str(r['id']) for r in rows[1:]))

    verb = "would close" if dry_run else "closed"
    print(f"dedupe: {kept} banner(s) kept, {closed} rerun(s) {verb}")
    for line in report[:12]:
        print(line)
    if len(report) > 12:
        print(f"  … {len(report) - 12} more group(s)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--table", default=DEFAULT_TABLE)
    parser.add_argument("--years", type=float, default=2.0)
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--restore", metavar="BACKUP", help="copy this backup over --table and exit")
    parser.add_argument("--no-start-clamp", action="store_true", help="leave future start times alone")
    parser.add_argument("--dedupe", action="store_true",
                        help="close reruns: keep one character banner per doll and one weapon banner per weapon")
    args = parser.parse_args()

    table = args.table
    if not os.path.exists(table):
        print(f"REFUSED: no table at {table}")
        return 2

    if args.restore:
        if not os.path.exists(args.restore):
            print(f"REFUSED: no backup at {args.restore}")
            return 2
        shutil.copy2(args.restore, table)
        print(f"restored {args.restore} -> {table}")
        return 0

    data = bytearray(open(table, "rb").read())

    if args.dedupe:
        if args.dry_run:
            return dedupe(data, dry_run=True)
        backup = f"{table}.pre-dedupe-{time.strftime('%Y%m%d-%H%M%S')}.bak"
        shutil.copy2(table, backup)
        result = dedupe(data, dry_run=False)
        with open(table, "wb") as handle:
            handle.write(data)
        print(f"  backup {backup}")
        return result
    header_size = struct.unpack_from("<i", data, 0)[0]
    body_start = 4 + header_size
    now = int(time.time())
    extend = int(args.years * SECONDS_PER_YEAR)

    stamped = clamped = untouched = permanent = 0
    problems: list[str] = []
    rows = 0

    for offset, length in records(bytes(data)):
        rows += 1
        record_at = body_start + offset
        record = bytes(data[record_at:record_at + length])
        if len(record) < 2 or record[0] != 0x0A:
            continue
        _, pos = 1, 1
        row_len, pos = read_varint(record, pos)
        row = record[pos:pos + row_len]
        if not row:
            continue

        fields = {f: (w, v, s, e) for f, w, v, s, e in walk(row)}

        if 1 not in fields or 4 not in fields or fields[4][0] != 0:
            continue
        if fields[4][1] not in MODELLED_TYPES:
            continue

        end = fields[8][1] if 8 in fields and fields[8][0] == 0 else 0
        if end == 0:
            permanent += 1
            continue

        row_at = record_at + pos
        # "Extend by N years" is applied as *at least* N years from now. A blind `end + 2y` resurrects
        # 176 of retail's 194 windowed banners; the 18 that closed in early 2024 land back in mid-2026 and
        # stay dead. The intent — the ride never empties — needs a floor, not an offset.
        new_end = max(end + extend, now + extend)
        # `start` points at the TAG byte, so the value begins after it. Writing from `start` overwrote the
        # 0x40 tag itself and turned field 8 into a stray field-18 blob — the table still parsed, it just
        # silently had no `end` at all.
        tag_len = len(encode_varint(8 << 3))
        width = fields[8][3] - fields[8][2] - tag_len
        try:
            new_bytes = encode_varint_padded(new_end, width)
        except ValueError as error:
            problems.append(f"row {fields[1][1]}: {error}")
            continue

        if not args.dry_run:
            value_at = row_at + fields[8][2] + tag_len
            data[value_at:value_at + width] = new_bytes
        stamped += 1

        # A banner scheduled to open later is still hidden: pull the start back to one minute ago.
        if not args.no_start_clamp and 7 in fields and fields[7][0] == 0:
            start = fields[7][1]
            if start > now:
                pulled = now - 60
                start_tag = len(encode_varint(7 << 3))
                start_width = fields[7][3] - fields[7][2] - start_tag
                try:
                    new_s = encode_varint_padded(pulled, start_width)
                except ValueError as error:
                    problems.append(f"row {fields[1][1]}: start {error}")
                else:
                    if not args.dry_run:
                        at = row_at + fields[7][2] + start_tag
                        data[at:at + start_width] = new_s
                    clamped += 1
        else:
            untouched += 1

    if args.dry_run:
        print(f"dry run: {rows} rows, {stamped} banners would get end +{args.years:g}y, "
              f"{clamped} future starts would be pulled to now, {permanent} permanent, {untouched} start untouched")
        return 0 if not problems else 1

    backup = f"{table}.pre-window-patch-{time.strftime('%Y%m%d-%H%M%S')}.bak"
    shutil.copy2(table, backup)
    with open(table, "wb") as handle:
        handle.write(data)

    print(f"patched {table}")
    print(f"  backup     {backup}")
    print(f"  rows       {rows}")
    print(f"  end += {args.years:g}y  {stamped} banner(s)")
    print(f"  start clamp {clamped} future start(s)")
    print(f"  permanent  {permanent}")
    for problem in problems:
        print(f"  PROBLEM    {problem}")
    return 0 if not problems else 1


if __name__ == "__main__":
    sys.exit(main())
