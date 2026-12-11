#!/usr/bin/env python3
"""make-gacha-overlay - apply the server's custom rate-up row to a staged GachaData.

The server's banner rows come from the client's table set, but one row carries a deliberate edit: a second doll
inside the featured class of a banner, which retail does not ship. Keeping that edit as a *prebuilt table file*
(`artifacts/GachaData.*.bytes`) silently rots: when the client's table set moves, the old artifact is a different
version and overlaying it downgrades the whole table. This tool rebuilds the artifact from **the staged table
itself**, so the edit is always applied to the version actually being served.

P543's edit, and the reason the old artifact was retired:

  * banner `257001` -> `5:1063:1082,4:1017:1009` — Cecilia `1082` beside Welrod `1063` (kept);
  * banner `246001` -> no edit — Asteria `1080` now has her own banner (`255001`), so her custom entry is retired.

Mechanics: a `.bytes` table is `[4-byte LE header size][header protobuf][wrapper: 0A len row ...]`. This rewrites
**one row** and keeps everything else byte-identical. The row's length may change; that is safe for the server,
which walks the wrapper and ignores the header index (`TableService.LoadTable`), and for `tools/ntrtables`, which
walks it too. **Never** point this at the client's copy - the client is length-sensitive.

Usage:

    python scripts/make-gacha-overlay.py --src <staged us/GachaData.bytes> --out artifacts/GachaData.1229935-cecilia.bytes \
        --banner 257001 --rate-up "5:1063:1082,4:1017:1009"

Exit: 0 the artifact was written - 2 cannot run (missing file, row or field).
"""
from __future__ import annotations

import argparse
import sys


def read_varint(buf: bytes, i: int) -> tuple[int, int]:
    value = shift = 0
    while True:
        b = buf[i]
        i += 1
        value |= (b & 0x7F) << shift
        if not b & 0x80:
            return value, i
        shift += 7


def write_varint(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        if value:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def parse_fields(payload: bytes) -> list[tuple[int, int, bytes]]:
    fields, i = [], 0
    while i < len(payload):
        tag, i = read_varint(payload, i)
        fn, wire = tag >> 3, tag & 7
        start = i
        if wire == 0:
            _, i = read_varint(payload, i)
        elif wire == 2:
            length, i = read_varint(payload, i)
            i += length
        elif wire == 5:
            i += 4
        elif wire == 1:
            i += 8
        else:
            raise ValueError(f"wire type {wire} on field {fn} is not supported")
        fields.append((fn, wire, payload[start:i]))
    return fields


def encode_fields(fields: list[tuple[int, int, bytes]]) -> bytes:
    out = bytearray()
    for fn, wire, raw in fields:
        out += write_varint((fn << 3) | wire)
        out += raw
    return bytes(out)


def row_id(payload: bytes) -> int | None:
    for fn, wire, raw in parse_fields(payload):
        if fn == 1 and wire == 0:
            return read_varint(raw, 0)[0]
    return None


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="apply one rate-up edit to a staged GachaData")
    parser.add_argument("--src", required=True, help="the staged us/GachaData.bytes (1229935 and later)")
    parser.add_argument("--out", required=True, help="where to write the overlay artifact")
    parser.add_argument("--banner", type=int, required=True, help="banner row id, e.g. 257001")
    parser.add_argument("--rate-up", required=True, help="the new f27 string, e.g. \"5:1063:1082,4:1017:1009\"")
    args = parser.parse_args(argv)

    try:
        data = open(args.src, "rb").read()
    except OSError as ex:
        print(f"cannot read {args.src}: {ex}", file=sys.stderr)
        return 2

    wanted = args.rate_up.encode()
    header_size = int.from_bytes(data[:4], "little")
    head_end = 4 + header_size

    out = bytearray(data[:head_end])
    i, rewritten = head_end, False

    while i < len(data):
        if data[i] != 0x0A:
            print(f"unexpected tag 0x{data[i]:02x} at offset {i}", file=sys.stderr)
            return 2

        length, j = read_varint(data, i + 1)
        payload = data[j:j + length]

        if row_id(payload) == args.banner:
            fields = parse_fields(payload)
            replaced = False
            for index, (fn, wire, raw) in enumerate(fields):
                if fn == 27 and wire == 2:
                    old_len, _ = read_varint(raw, 0)
                    fields[index] = (27, 2, write_varint(len(wanted)) + wanted)
                    replaced = True
                    print(f"banner {args.banner}: f27 {old_len} B -> {len(wanted)} B")
            if not replaced:
                print(f"banner {args.banner} has no f27 field", file=sys.stderr)
                return 2
            payload = encode_fields(fields)
            rewritten = True

        out += b"\x0A" + write_varint(len(payload)) + payload
        i = j + length

    if not rewritten:
        print(f"banner {args.banner} not found", file=sys.stderr)
        return 2

    open(args.out, "wb").write(out)
    print(f"wrote {args.out} ({len(out)} bytes, source {len(data)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
