#!/usr/bin/env python3
"""Add a gacha banner row to a `.bytes` table by cloning an existing one.

Why this exists
---------------
The client draws the Procurement rail from **its own** `us/GachaData.bytes`, and the server reads the same file to
know which banners exist (`GachaBannerTable.Path`). A doll with no banner in that file cannot be pulled, no matter
what the server sends — so adding a banner for a doll the table ships but never featured means editing the table.

`ntrtables` deliberately cannot rebuild a table (equal-width in-place patches only), because a wrong header index
black-screens the client (P147's dorm incident). This tool is the rebuild path, written the only way that is safe:

  1. parse the file into (header prefix, raw row blobs);
  2. re-serialise it unchanged and **assert the result is byte-identical to the input** — if the writer cannot
     reproduce the file it did not understand it, and nothing else is attempted;
  3. clone one row, override the fields a banner needs, insert it in id order, rebuild the header index;
  4. re-parse the produced file and print the new row as the reader sees it.

Layout (verified against `GachaBannerTable.Parse` and `patch-gacha-window.py`):

    [int32 LE header_size][header][records...]
    header  = <non-f3 fields kept verbatim> + repeated f3 { f2 { f1: offset, f2: length } }
    record  = 0x0A <varint row_len> <row>
    offsets are relative to the start of the records block

Usage
-----
    python scripts/gacha-add-banner.py --verify-only
    python scripts/gacha-add-banner.py --clone 246001 --new-id 260001 --doll 1080 \
        --icon Img_GashaponMainTab_Chr_Asteria --start 1798678800 --end 1893456000 \
        --out artifacts/GachaData.asteria.bytes
    python scripts/gacha-add-banner.py ... --apply      # writes --out over --source after backing it up
"""
from __future__ import annotations

import argparse
import os
import shutil
import struct
import sys
import time

DEFAULT_TABLE = (
    r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium_Data\LocalCache\Data\Table\us\GachaData.bytes"
)


# --------------------------------------------------------------------------------------- varints
def read_varint(buf: bytes, pos: int) -> tuple[int, int]:
    value = shift = 0
    while True:
        b = buf[pos]
        pos += 1
        value |= (b & 0x7F) << shift
        shift += 7
        if not b & 0x80:
            return value, pos


def encode_varint(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        if value:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def walk(body: bytes):
    """Yield (field, wire, value_bytes_or_int, raw_span) for one message, in file order."""
    pos = 0
    while pos < len(body):
        start = pos
        tag, pos = read_varint(body, pos)
        field, wire = tag >> 3, tag & 7
        if wire == 0:
            value, pos = read_varint(body, pos)
            yield field, wire, value, body[start:pos]
        elif wire == 2:
            length, pos = read_varint(body, pos)
            value = body[pos:pos + length]
            pos += length
            yield field, wire, value, body[start:pos]
        else:
            raise ValueError(f"unsupported wire type {wire} at {start}")


# --------------------------------------------------------------------------------------- table
def parse_table(data: bytes):
    """Return (header_prefix, entries).

    Each entry is `(ordinal, offset, length, row_bytes)` **in header-index order**. That order is not the
    physical order of the records — the first index entry points at offset 45015, not 0 — and both have to
    be preserved for a byte-identical round-trip.
    """
    header_size = struct.unpack_from("<i", data, 0)[0]
    header = data[4:4 + header_size]
    body_start = 4 + header_size

    prefix = bytearray()
    entries = []
    for field, wire, value, raw in walk(header):
        if not (field == 3 and wire == 2):
            prefix += raw
            continue

        assert isinstance(value, bytes)
        ordinal = offset = length = 0
        for f2, w2, nested, _ in walk(value):
            if f2 == 1 and w2 == 0:
                ordinal = nested
            elif f2 == 2 and w2 == 2:
                assert isinstance(nested, bytes)
                # Proto3 omits zero scalars: the record at offset 0 carries no `f1` in its nested
                # message, which means zero, not corruption — `GachaBannerTable.Parse` defaults to 0.
                for f3, w3, v3, _ in walk(nested):
                    if w3 != 0:
                        continue
                    if f3 == 1:
                        offset = v3
                    elif f3 == 2:
                        length = v3

        if length <= 0:
            continue
        at = body_start + offset
        record = data[at:at + length]
        if len(record) < 2 or record[0] != 0x0A:
            raise ValueError(f"record at {at} does not start with 0x0A")
        row_len, pos = read_varint(record, 1)
        row = record[pos:pos + row_len]
        if len(row) != row_len:
            raise ValueError(f"record at {at} declares {row_len} bytes, has {len(row)}")
        entries.append((ordinal, offset, length, row))
    return bytes(prefix), entries


def build_table(prefix: bytes, entries) -> bytes:
    """Rebuild the file: body in physical order, index entries in their original order."""
    physical = sorted(range(len(entries)), key=lambda i: entries[i][1])
    body = bytearray()
    new_offset = {}
    for i in physical:
        row = entries[i][3]
        new_offset[i] = len(body)
        body += b"\x0a" + encode_varint(len(row)) + row

    index = bytearray()
    for i, (ordinal, _offset, _length, row) in enumerate(entries):
        offset = new_offset[i]
        length = 1 + len(encode_varint(len(row))) + len(row)
        nested = (b"\x08" + encode_varint(offset) if offset else b"") + b"\x10" + encode_varint(length)
        entry = b"\x08" + encode_varint(ordinal) + b"\x12" + encode_varint(len(nested)) + nested
        index += b"\x1a" + encode_varint(len(entry)) + entry

    header = prefix + bytes(index)
    return struct.pack("<i", len(header)) + header + bytes(body)


# --------------------------------------------------------------------------------------- rows
def row_fields(row: bytes):
    return list(walk(row))


def row_id(row: bytes) -> int:
    for field, wire, value, _ in walk(row):
        if field == 1 and wire == 0 and isinstance(value, int):
            return value
    return 0


def override(row: bytes, changes: dict[int, bytes], drop: set[int] | None = None) -> bytes:
    """Rebuild a row, replacing the raw span of each field in `changes` and removing those in `drop`."""
    drop = drop or set()
    out = bytearray()
    seen = set()
    for field, wire, value, raw in walk(row):
        if field in drop:
            continue
        if field in changes:
            out += changes[field]
            seen.add(field)
        else:
            out += raw
    missing = set(changes) - seen
    if missing:
        raise ValueError(f"row has no field(s) {sorted(missing)} to override")
    return bytes(out)


def varint_field(field: int, value: int) -> bytes:
    return encode_varint((field << 3) | 0) + encode_varint(value)


def string_field(field: int, text: str) -> bytes:
    payload = text.encode()
    return encode_varint((field << 3) | 2) + encode_varint(len(payload)) + payload


def describe(row: bytes) -> str:
    """One-line summary of the fields the server's decoder reads."""
    bits = []
    for field, wire, value, _ in walk(row):
        if field == 1 and wire == 0:
            bits.append(f"id={value}")
        elif field == 4 and wire == 0:
            bits.append(f"type={value}")
        elif field in (7, 8) and wire == 0 and isinstance(value, int):
            bits.append(f"f{field}={time.strftime('%Y-%m-%d', time.gmtime(value))}")
        elif field == 30 and wire == 2 and isinstance(value, bytes):
            bits.append(f"featured={value.decode(errors='replace')}")
        elif field == 35 and wire == 2 and isinstance(value, bytes):
            bits.append(f"icon={value.decode(errors='replace')}")
    return "  ".join(bits)


# --------------------------------------------------------------------------------------- main
def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", default=DEFAULT_TABLE)
    ap.add_argument("--verify-only", action="store_true", help="parse + rebuild and compare with the input")
    ap.add_argument("--edit", type=int, help="edit this existing banner in place instead of adding one")
    ap.add_argument("--clone", type=int, help="banner id to copy")
    ap.add_argument("--new-id", type=int, help="id for the new banner")
    ap.add_argument("--doll", type=int, help="doll id to feature (written as the decimal string f30)")
    ap.add_argument("--icon", help="f35 image name, e.g. Img_GashaponMainTab_Chr_Asteria")
    ap.add_argument("--start", type=int, help="window start, unix seconds")
    ap.add_argument("--end", type=int, help="window end, unix seconds")
    ap.add_argument("--prefab", help="f32 3D show prefab, e.g. AsteriaSSR01_GunGetShow")
    ap.add_argument("--sort", type=int, help="f2 order key; must be unique or the client may collapse the card")
    ap.add_argument("--replace", action="append", default=[], metavar="OLD:NEW",
                    help="substring replacement applied to the disclosure strings f22/f27 (repeatable)")
    ap.add_argument("--drop", default="", help="comma-separated field numbers to remove, e.g. 41,42")
    ap.add_argument("--out", help="write the rebuilt table here")
    ap.add_argument("--apply", action="store_true", help="copy --out over --source (backup first)")
    args = ap.parse_args()

    data = open(args.source, "rb").read()
    prefix, entries = parse_table(data)
    print(f"source      {args.source}")
    print(f"size        {len(data):,} B   rows {len(entries)}   header prefix {len(prefix)} B")

    rebuilt = build_table(prefix, entries)
    if rebuilt != data:
        print("REFUSED: the writer cannot reproduce this file byte-for-byte; nothing was changed.")
        for i in range(min(len(rebuilt), len(data))):
            if rebuilt[i] != data[i]:
                print(f"  first difference at byte {i}: {data[i]:#04x} -> {rebuilt[i]:#04x}")
                break
        return 2
    print("round-trip  byte-identical — the writer understands this table")
    if args.verify_only:
        return 0

    if args.edit is not None:
        target = next((e for e in entries if row_id(e[3]) == args.edit), None)
        if target is None:
            print(f"REFUSED: no row with id {args.edit}")
            return 2

        changes = {}
        for pair in args.replace:
            if "|" not in pair:
                print("in --edit mode every --replace must be FIELD|OLD|NEW")
                return 2
            field_text, old, new = pair.split("|", 2)
            field = int(field_text)
            for f, w, v, _ in walk(target[3]):
                if f == field and w == 2 and isinstance(v, bytes) and old in v.decode():
                    changes[field] = string_field(field, v.decode().replace(old, new))

        if not changes:
            print("REFUSED: nothing to change (no --replace matched)")
            return 2

        edited = override(target[3], changes)
        merged = [e for e in entries if row_id(e[3]) != args.edit] + [(args.edit // 10, target[1], target[2], edited)]
        out_bytes = build_table(prefix, merged)
        prefix2, entries2 = parse_table(out_bytes)
        if build_table(prefix2, entries2) != out_bytes:
            print("REFUSED: the rebuilt file does not parse back to itself")
            return 2
        print(f"edited      {args.edit}")
        for f, w, v, _ in walk(edited):
            if w == 2 and isinstance(v, bytes) and f in changes:
                print(f"  f{f} = '{v.decode()[:110]}'")
        print(f"rebuilt     {len(out_bytes):,} B   rows {len(entries2)}   ({len(out_bytes) - len(data):+,} B)")
        open(args.out, "wb").write(out_bytes)
        print(f"written     {args.out}")
        if args.apply:
            backup = args.source + f".pre-edit-{time.strftime('%Y%m%d-%H%M%S')}.bak"
            shutil.copy2(args.source, backup)
            shutil.copy2(args.out, args.source)
            print(f"applied     {args.source}  (backup {os.path.basename(backup)})")
        return 0

    for required in ("clone", "new_id", "doll", "icon", "start", "end", "out"):
        if getattr(args, required) is None:
            print(f"missing --{required.replace('_', '-')}")
            return 2

    existing = {row_id(e[3]): e for e in entries}
    if args.new_id in existing:
        print(f"REFUSED: banner {args.new_id} already exists")
        return 2
    source_entry = existing.get(args.clone)
    if source_entry is None:
        print(f"REFUSED: no banner {args.clone} to clone")
        return 2

    source_row = source_entry[3]
    print(f"clone       {args.clone}: {describe(source_row)}")

    changes = {
        1: varint_field(1, args.new_id),
        # f3 equals the banner id divided by 1000 on every row in this table; a clone that keeps the old
        # value points at the banner it was copied from.
        3: varint_field(3, args.new_id // 1000),
        7: varint_field(7, args.start),
        8: varint_field(8, args.end),
        30: string_field(30, str(args.doll)),
        35: string_field(35, args.icon),
    }
    if args.sort is not None:
        changes[2] = varint_field(2, args.sort)
    if args.prefab:
        changes[32] = string_field(32, args.prefab)

    # The disclosure strings name the featured doll twice: f22 (the pool, `5:<doll>:...`) and f27 (the
    # rate-up line, `5:<doll>,4:...`). They are what the client renders the card from, so a clone that keeps
    # the source doll's id advertises the source banner.
    for pair in args.replace:
        # "F:OLD:NEW" scopes the replacement to one field; "OLD:NEW" applies to the two disclosure
        # strings the server reads (f22 pool, f27 rate-up line).
        # Disclosure strings are full of colons ("5:1079:1015:..."), so a scoped replacement is written
        # FIELD|OLD|NEW with pipes. "OLD:NEW" (no pipes) applies to both disclosure fields.
        if "|" in pair:
            field_text, old, new = pair.split("|", 2)
            fields = (int(field_text),)
        else:
            fields = (22, 27)
            old, new = pair.split(":", 1)
        for field in fields:
            for f, w, v, _ in walk(source_row):
                if f == field and w == 2 and isinstance(v, bytes):
                    text = v.decode()
                    if old in text:
                        changes[field] = string_field(field, text.replace(old, new))

    drop = {int(x) for x in args.drop.split(",") if x.strip()}
    new_row = override(source_row, changes, drop)
    print(f"new row     {describe(new_row)}")

    # Appended, not inserted: the index order is the file's own and carries no id ordering to respect.
    merged = list(entries) + [(args.new_id // 10, float("inf"), 0, new_row)]
    out_bytes = build_table(prefix, merged)

    # Re-parse what we are about to write, exactly as the server does.
    prefix2, entries2 = parse_table(out_bytes)
    if prefix2 != prefix or len(entries2) != len(merged) or build_table(prefix2, entries2) != out_bytes:
        print("REFUSED: the rebuilt file does not parse back to itself")
        return 2
    print(f"rebuilt     {len(out_bytes):,} B   rows {len(entries2)}   (+{len(out_bytes) - len(data):,} B)")
    print(f"verify      {describe(next(e[3] for e in entries2 if row_id(e[3]) == args.new_id))}")

    open(args.out, "wb").write(out_bytes)
    print(f"written     {args.out}")

    if args.apply:
        backup = args.source + f".pre-banner-{time.strftime('%Y%m%d-%H%M%S')}.bak"
        shutil.copy2(args.source, backup)
        shutil.copy2(args.out, args.source)
        print(f"applied     {args.source}  (backup {os.path.basename(backup)})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
