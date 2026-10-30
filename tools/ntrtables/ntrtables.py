#!/usr/bin/env python3
"""ntrtables - reader/writer/inspector for GF2 `.bytes` table files.

Design contract (see docs/tools/ntrtables.md):

  * repeated fields are PRESERVED (never collapsed into a dict),
  * a length-delimited payload is classified (string / nested / packed varint / bytes)
    instead of being guessed at,
  * patching is IN PLACE and refuses when the new value does not fit the existing
    varint width, because changing a width means rebuilding the row and the table,
    which this tool does not do,
  * nothing is written without `--apply`, and `--apply` always writes a backup first.

Container format (measured on the shipped tables):

    u32 LE header_len | header bytes | repeated { 0x0A, varint len, row bytes }

Each row is a protobuf message: varint key = (field << 3) | wire; wire 0 = varint,
wire 2 = length-delimited.

Exit codes: 0 success · 1 usable but degraded (e.g. rows skipped) · 2 refused / failed.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import struct
import sys
from dataclasses import dataclass, field
from typing import Any

WIRE_VARINT = 0
WIRE_FIXED64 = 1
WIRE_LEN = 2
WIRE_FIXED32 = 5

ROW_TAG = 0x0A  # every table row is field 1, wire 2


class TableError(Exception):
    """Structural problem: the file is not a table this tool understands."""


class Refused(Exception):
    """The operation is possible in principle but this tool will not perform it."""


# --------------------------------------------------------------------------- varints


def read_varint(buf: bytes, i: int) -> tuple[int, int]:
    value = 0
    shift = 0
    start = i
    while True:
        if i >= len(buf):
            raise TableError(f"truncated varint at {start}")
        b = buf[i]
        i += 1
        value |= (b & 0x7F) << shift
        shift += 7
        if not b & 0x80:
            return value, i
        if shift > 70:
            raise TableError(f"varint longer than 10 bytes at {start}")


def varint_width(value: int) -> int:
    if value < 0:
        raise ValueError("varints are unsigned")
    width = 1
    while value >= 1 << (7 * width):
        width += 1
    return width


def encode_varint(value: int, width: int | None = None) -> bytes:
    """Encode `value`, optionally padded to `width` bytes. Raises if it does not fit."""
    need = varint_width(value)
    if width is not None and width < need:
        raise Refused(f"value {value} needs {need} bytes, field is {width}")
    width = width or need
    out = bytearray()
    for i in range(width):
        b = (value >> (7 * i)) & 0x7F
        if i + 1 < width:
            b |= 0x80
        out.append(b)
    return bytes(out)


# --------------------------------------------------------------------------- payloads


def printable(blob: bytes) -> bool:
    if not blob:
        return False
    return all(32 <= b < 127 for b in blob)


def parse_fields(blob: bytes, limit: int = 4096) -> list["Field"]:
    """Parse a protobuf message. Repeated fields stay repeated. Raises TableError."""
    fields: list[Field] = []
    i = 0
    n = len(blob)
    while i < n:
        key, i = read_varint(blob, i)
        field_no, wire = key >> 3, key & 7
        if field_no < 1 or field_no > limit:
            raise TableError(f"implausible field number {field_no}")
        if wire == WIRE_VARINT:
            value, next_i = read_varint(blob, i)
            fields.append(Field(field_no, wire, value, blob[i:next_i], i))
            i = next_i
        elif wire == WIRE_LEN:
            length, next_i = read_varint(blob, i)
            if next_i + length > n:
                raise TableError(f"field {field_no} claims {length} bytes past end")
            payload = blob[next_i:next_i + length]
            fields.append(Field(field_no, wire, payload, payload, next_i))
            i = next_i + length
        elif wire in (WIRE_FIXED64, WIRE_FIXED32):
            width = 8 if wire == WIRE_FIXED64 else 4
            if i + width > n:
                raise TableError(f"field {field_no}: fixed{width * 8} truncated")
            fields.append(Field(field_no, wire, blob[i:i + width], blob[i:i + width], i))
            i += width
        else:
            raise TableError(f"field {field_no}: unsupported wire type {wire}")
    return fields


def packed_varints(blob: bytes) -> list[int] | None:
    """Decode `blob` as packed varints, or None if it is not a clean run."""
    out: list[int] = []
    i = 0
    try:
        while i < len(blob):
            v, i = read_varint(blob, i)
            out.append(v)
    except TableError:
        return None
    return out if out else None


def classify(blob: bytes) -> tuple[str, Any]:
    """Decide what a length-delimited payload is. Never collapses anything."""
    if printable(blob):
        return "string", blob.decode("ascii")
    try:
        nested = parse_fields(blob)
        if nested:
            return "nested", nested
    except TableError:
        pass
    packed = packed_varints(blob)
    if packed is not None and not printable(blob):
        return "packed_varint", packed
    return "bytes", blob


@dataclass
class Field:
    number: int
    wire: int
    value: Any          # int for varint, bytes for length-delimited/fixed
    raw: bytes          # the payload bytes exactly as stored
    offset: int         # offset of the payload within its row/parent message
    kind: str = ""      # filled lazily for wire == 2
    decoded: Any = None

    def describe(self) -> str:
        if self.wire == WIRE_VARINT:
            return f"f{self.number} varint = {self.value}"
        self.kind, self.decoded = classify(self.value)
        if self.kind == "string":
            return f"f{self.number} string  = {self.decoded!r}"
        if self.kind == "packed_varint":
            vals = self.decoded
            head = ", ".join(str(v) for v in vals[:6])
            more = f", … ({len(vals)} values)" if len(vals) > 6 else ""
            return f"f{self.number} packed  = [{head}{more}]"
        if self.kind == "nested":
            return f"f{self.number} message = {len(self.decoded)} field(s)"
        return f"f{self.number} bytes   = {len(self.value)} B"


# --------------------------------------------------------------------------- table


@dataclass
class Row:
    index: int
    offset: int          # offset of the row payload in the file
    length: int
    fields: list[Field] = field(default_factory=list)
    error: str = ""

    def first(self, number: int, default: Any = None) -> Any:
        for f in self.fields:
            if f.number == number:
                return f.value
        return default

    def all(self, number: int) -> list[Field]:
        return [f for f in self.fields if f.number == number]

    @property
    def id(self) -> int | None:
        v = self.first(1)
        return v if isinstance(v, int) else None

    def as_dict(self) -> dict[str, Any]:
        """Diagnostic view. Repeated fields are LISTS, never collapsed."""
        out: dict[str, Any] = {}
        for f in self.fields:
            key = f"f{f.number}"
            if f.wire == WIRE_VARINT:
                val: Any = f.value
            else:
                kind, dec = classify(f.value)
                if kind == "nested":
                    val = {f"f{g.number}": (g.value if g.wire == 0 else f"<{len(g.value)}B>")
                           for g in dec}
                elif kind == "packed_varint":
                    val = list(dec)
                elif kind == "string":
                    val = dec
                else:
                    val = f"<{len(f.value)}B>"
            if key in out:
                if not isinstance(out[key], list) or isinstance(val, list) and out[key] == val:
                    out[key] = [out[key]]
                out[key].append(val)
            else:
                out[key] = val
        return out


@dataclass
class Table:
    path: str
    data: bytes
    header: bytes
    rows: list[Row]
    skipped: int = 0

    @property
    def size(self) -> int:
        return len(self.data)

    def md5(self) -> str:
        return hashlib.md5(self.data).hexdigest()


def load(path: str) -> Table:
    try:
        with open(path, "rb") as fh:
            data = fh.read()
    except FileNotFoundError:
        raise TableError(f"no such table: {path}")
    except PermissionError:
        raise Refused(f"{path} is locked — stop the client/game before reading or patching")
    if len(data) < 8:
        raise TableError("file too small to be a table")
    header_len = struct.unpack_from("<I", data, 0)[0]
    if header_len <= 0 or 4 + header_len > len(data):
        raise TableError(f"implausible header length {header_len}")
    header = data[4:4 + header_len]
    off = 4 + header_len
    rows: list[Row] = []
    skipped = 0
    index = 0
    while off < len(data):
        tag = data[off]
        if tag != ROW_TAG:
            skipped += 1
            break
        try:
            length, payload_off = read_varint(data, off + 1)
        except TableError:
            skipped += 1
            break
        end = payload_off + length
        if end > len(data):
            skipped += 1
            break
        row = Row(index=index, offset=payload_off, length=length)
        try:
            row.fields = parse_fields(data[payload_off:end])
        except TableError as exc:
            row.error = str(exc)
        rows.append(row)
        index += 1
        off = end
    return Table(path, data, header, rows, skipped)


# --------------------------------------------------------------------------- commands


def cmd_info(args) -> int:
    t = load(args.table)
    print(f"file      {t.path}")
    print(f"size      {t.size:,} bytes   md5 {t.md5()}")
    print(f"header    {len(t.header)} B  {t.header[:80]!r}")
    print(f"rows      {len(t.rows)}   skipped bytes at tail: {t.skipped}")
    bad = [r for r in t.rows if r.error]
    if bad:
        print(f"unparsed  {len(bad)} row(s): " + ", ".join(str(r.index) for r in bad[:8]))
    stats: dict[int, dict[str, Any]] = {}
    for r in t.rows:
        for f in r.fields:
            s = stats.setdefault(f.number, {"rows": 0, "wires": set(), "min": None, "max": None,
                                            "rep": 0, "kinds": set()})
            s["rows"] += 1
            s["wires"].add(f.wire)
            if f.wire == WIRE_VARINT:
                s["min"] = f.value if s["min"] is None else min(s["min"], f.value)
                s["max"] = f.value if s["max"] is None else max(s["max"], f.value)
            else:
                s["kinds"].add(classify(f.value)[0])
            if len(r.all(f.number)) > 1:
                s["rep"] += 1
    print("\nfield  rows  wire   min .. max                              notes")
    for num in sorted(stats):
        s = stats[num]
        wires = ",".join(str(w) for w in sorted(s["wires"]))
        rng = f"{s['min']} .. {s['max']}" if s["min"] is not None else "-"
        notes = []
        if s["rep"]:
            notes.append(f"repeated in {s['rep']} row(s)")
        if s["kinds"]:
            notes.append("/".join(sorted(s["kinds"])))
        print(f"f{num:<5} {s['rows']:>4}  {wires:<5}  {rng:<37} {', '.join(notes)}")
    return 0


def cmd_rows(args) -> int:
    t = load(args.table)
    shown = 0
    for r in t.rows:
        if args.id is not None and r.id != args.id:
            continue
        fields = len(r.fields)
        flag = f"  !! {r.error}" if r.error else ""
        print(f"[{r.index:>3}] id={r.id!s:<9} len={r.length:>4} fields={fields:>3} off={r.offset}{flag}")
        shown += 1
        if args.limit and shown >= args.limit:
            break
    print(f"\n{shown} row(s) shown of {len(t.rows)}")
    return 0 if not any(r.error for r in t.rows) else 1


def cmd_show(args) -> int:
    t = load(args.table)
    row = next((r for r in t.rows if (r.index == args.row if args.row is not None else r.id == args.id)), None)
    if row is None:
        raise TableError(f"no row matching {'index ' + str(args.row) if args.row is not None else 'id ' + str(args.id)}")
    print(f"row {row.index}  id={row.id}  len={row.length}  offset={row.offset}")
    if row.error:
        print(f"  !! {row.error}")
    for f in row.fields:
        print(f"  @{f.offset:<5} {f.describe()}")
        if args.deep and f.wire == WIRE_LEN:
            kind, dec = classify(f.value)
            if kind == "nested":
                for g in dec:
                    print(f"      @{g.offset:<5} {g.describe()}")
    if args.json:
        print(json.dumps(row.as_dict(), indent=2, default=str))
    return 0


def cmd_diff(args) -> int:
    a, b = load(args.a), load(args.b)
    print(f"a {args.a}  rows={len(a.rows)} size={a.size:,} md5={a.md5()[:12]}")
    print(f"b {args.b}  rows={len(b.rows)} size={b.size:,} md5={b.md5()[:12]}")
    print(f"header same: {a.header == b.header}")
    fa = {f.number for r in a.rows for f in r.fields}
    fb = {f.number for r in b.rows for f in r.fields}
    only_a, only_b = sorted(fa - fb), sorted(fb - fa)
    if only_a:
        print(f"fields only in a: {only_a}")
    if only_b:
        print(f"fields only in b: {only_b}")

    def shape(t, num):
        wires, kinds, widths = set(), set(), set()
        for r in t.rows:
            for f in r.all(num):
                wires.add(f.wire)
                widths.add(len(f.raw))
                if f.wire == WIRE_LEN:
                    kinds.add(classify(f.value)[0])
        return wires, kinds, widths

    drift = 0
    for num in sorted(fa & fb):
        wa, ka, xa = shape(a, num)
        wb, kb, xb = shape(b, num)
        if wa != wb or ka != kb:
            drift += 1
            print(f"  f{num}: wire {sorted(wa)}->{sorted(wb)} kind {sorted(ka)}->{sorted(kb)}")
        elif xa and xb and (min(xa) != min(xb) or max(xa) != max(xb)):
            print(f"  f{num}: payload width {min(xa)}..{max(xa)} -> {min(xb)}..{max(xb)}")
    print(f"\nrows {'same' if len(a.rows) == len(b.rows) else f'{len(a.rows)} -> {len(b.rows)}'}"
          f" | type drift in {drift} field(s)")

    if args.values:
        ra = {r.id: r for r in a.rows if r.id is not None}
        rb = {r.id: r for r in b.rows if r.id is not None}
        changed = 0
        for rid in sorted(set(ra) & set(rb)):
            diffs = []
            nums = {f.number for f in ra[rid].fields} | {f.number for f in rb[rid].fields}
            for num in sorted(nums):
                va, vb = ra[rid].first(num), rb[rid].first(num)
                if va != vb:
                    diffs.append(f"f{num}: {va!r} -> {vb!r}")
            if diffs:
                changed += 1
                if changed <= 25:
                    print(f"  id {rid}: " + "; ".join(diffs)[:160])
        print(f"rows with changed values: {changed}")

    return 0 if not (only_a or only_b or drift or len(a.rows) != len(b.rows)) else 1


def cmd_patch(args) -> int:
    t = load(args.table)
    case = args.case or "first"
    target: Row | None = None
    chosen: Field | None = None
    for r in t.rows:
        if args.row is not None and r.index != args.row:
            continue
        if args.id is not None and r.id != args.id:
            continue
        hits = r.all(args.field)
        if not hits:
            continue
        want = hits[0] if case == "first" else hits[-1]
        if want.wire != WIRE_VARINT:
            raise Refused(f"f{args.field} is wire {want.wire}; only varint patches are supported")
        target, chosen = r, want
        break
    if target is None or chosen is None:
        raise TableError(f"no row with a field f{args.field} matching the selector")

    new_bytes = encode_varint(args.set, len(chosen.raw))  # equal width only
    absolute = target.offset + chosen.offset
    before = t.data[absolute:absolute + len(new_bytes)]
    print(f"row {target.index} id={target.id}  f{args.field}  offset {absolute}")
    print(f"  {chosen.value} -> {args.set}   bytes {before.hex()} -> {new_bytes.hex()}")
    if chosen.value == args.set:
        print("  already set, nothing to do")
        return 0
    if not args.apply:
        print("\nread-only: re-run with --apply to write")
        return 0

    backup = t.path + ".ntrtables-backup"
    if not os.path.exists(backup):
        shutil.copyfile(t.path, backup)
        print(f"backup    {backup}")
    else:
        print(f"backup    {backup} (kept, not overwritten)")
    data = bytearray(t.data)
    data[absolute:absolute + len(new_bytes)] = new_bytes
    if len(data) != len(t.data):
        raise Refused("patch changed the file size — refusing (row rebuild is out of scope)")
    try:
        with open(t.path, "wb") as fh:
            fh.write(data)
    except PermissionError:
        raise Refused(f"{t.path} is locked — stop the client/game first")
    after = load(t.path)
    if len(after.rows) != len(t.rows):
        print(f"!! row count changed {len(t.rows)} -> {len(after.rows)} — restore from backup")
        return 2
    print(f"written   size {len(data):,} (unchanged), rows {len(after.rows)} (unchanged), md5 {after.md5()}")
    return 0


# --------------------------------------------------------------------------- self-test


def _table_from_rows(rows: list[bytes], header: bytes = b"ntrtables-test") -> bytes:
    out = bytearray(struct.pack("<I", len(header)) + header)
    for r in rows:
        out.append(ROW_TAG)
        out += encode_varint(len(r))
        out += r
    return bytes(out)


def _msg(*pairs: tuple[int, int | bytes]) -> bytes:
    out = bytearray()
    for num, val in pairs:
        if isinstance(val, int):
            out += encode_varint((num << 3) | WIRE_VARINT) + encode_varint(val)
        else:
            out += encode_varint((num << 3) | WIRE_LEN) + encode_varint(len(val)) + val
    return bytes(out)


def verify(verbose: bool = True) -> int:
    """Known-answer tests. Every case below is a failure this project actually hit."""
    cases: list[tuple[str, bool, str]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        cases.append((name, ok, detail))
        if verbose:
            print(f"  {'PASS' if ok else 'FAIL'}  {name}{'  — ' + detail if detail else ''}")

    # 1. repeated fields survive (dict() collapse produced a fake id in P197/P238)
    global_tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_selftest.bytes")
    row = _msg((1, 250001), (25, b"\x08\x99\x43\x10\x01"), (25, b"\x08\x02\x10\xb8\x17"))
    with open(global_tmp, "wb") as fh:
        fh.write(_table_from_rows([row]))
    try:
        t = load(global_tmp)
        hits = t.rows[0].all(25)
        check("repeated field preserved", len(hits) == 2, f"{len(hits)} occurrence(s)")
        d = t.rows[0].as_dict()
        check("as_dict keeps repeats as a list", isinstance(d.get("f25"), list), str(type(d.get("f25"))))

        # 2. nested message carrying a string is decoded without eating its length byte
        art = _msg((3, b"VoymastinaSSR01_GunGetShow"))
        row2 = _msg((1, 142001), (32, art))
        with open(global_tmp, "wb") as fh:
            fh.write(_table_from_rows([row2]))
        t = load(global_tmp)
        f32 = t.rows[0].all(32)[0]
        kind, dec = classify(f32.value)
        check("nested art message classified", kind == "nested", kind)
        inner = dec[0]
        k2, v2 = classify(inner.value)
        check("art name not truncated", k2 == "string" and v2 == "VoymastinaSSR01_GunGetShow", str(v2))

        # 3. packed varints expand
        with open(global_tmp, "wb") as fh:
            fh.write(_table_from_rows([_msg((1, 1008), (7, b"\x01\x02\x03"))]))
        t = load(global_tmp)
        kind, dec = classify(t.rows[0].all(7)[0].value)
        check("packed varints expand", kind == "packed_varint" and dec == [1, 2, 3], f"{kind} {dec}")

        # 4. equal-width patch round-trips and leaves size/rows identical
        with open(global_tmp, "wb") as fh:
            fh.write(_table_from_rows([_msg((1, 207001), (8, 1858114799))]))
        before_size = os.path.getsize(global_tmp)
        rc = cmd_patch(argparse.Namespace(table=global_tmp, row=0, id=None, field=8,
                                         set=1750000000, case="first", apply=True))
        t = load(global_tmp)
        check("patch applied in place", rc == 0 and t.rows[0].first(8) == 1750000000,
              f"rc={rc} value={t.rows[0].first(8)}")
        check("patch kept size", os.path.getsize(global_tmp) == before_size, f"{before_size} B")

        # 5. width overflow is refused, not silently widened
        try:
            encode_varint(1 << 40, 3)
            check("width overflow refused", False, "encode_varint did not raise")
        except Refused as exc:
            check("width overflow refused", True, str(exc))

        # 6. header-length sanity: a truncated file is rejected
        with open(global_tmp, "wb") as fh:
            fh.write(struct.pack("<I", 999) + b"x")
        try:
            load(global_tmp)
            check("truncated file rejected", False, "load() accepted it")
        except TableError:
            check("truncated file rejected", True)
    finally:
        for suffix in ("", ".ntrtables-backup"):
            p = global_tmp + suffix
            if os.path.exists(p):
                os.remove(p)

    # 7. known answer on the shipped client table (skipped when absent)
    client = os.environ.get("NTRTABLES_CLIENT_TABLE")
    if client and os.path.exists(client):
        t = load(client)
        check("client table row count", len(t.rows) == 219, str(len(t.rows)))
        check("client table size", t.size == 111602, str(t.size))
        row207 = next((r for r in t.rows if r.id == 207001), None)
        check("207001 is a character banner (f4==3)", row207 is not None and row207.first(4) == 3)
        row208 = next((r for r in t.rows if r.id == 208001), None)
        check("208001 is a weapon banner (f4==4)", row208 is not None and row208.first(4) == 4)

    failed = [c for c in cases if not c[1]]
    print(f"\n{len(cases) - len(failed)}/{len(cases)} checks passed")
    return 0 if not failed else 2


# --------------------------------------------------------------------------- cli


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="ntrtables", description="GF2 .bytes reader/writer")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("info", help="header, row count, per-field histogram")
    p.add_argument("table")
    p.set_defaults(func=cmd_info)

    p = sub.add_parser("rows", help="list rows")
    p.add_argument("table")
    p.add_argument("--id", type=int, help="only this f1 value")
    p.add_argument("--limit", type=int, default=0)
    p.set_defaults(func=cmd_rows)

    p = sub.add_parser("show", help="field tree for one row")
    p.add_argument("table")
    p.add_argument("--row", type=int)
    p.add_argument("--id", type=int)
    p.add_argument("--deep", action="store_true", help="descend one nesting level")
    p.add_argument("--json", action="store_true")
    p.set_defaults(func=cmd_show)

    p = sub.add_parser("diff", help="schema drift between two builds")
    p.add_argument("a")
    p.add_argument("b")
    p.add_argument("--values", action="store_true", help="also list rows whose field values differ")
    p.set_defaults(func=cmd_diff)

    p = sub.add_parser("patch", help="in-place varint patch (equal width only)")
    p.add_argument("table")
    p.add_argument("--field", type=int, required=True)
    p.add_argument("--set", type=int, required=True)
    p.add_argument("--row", type=int)
    p.add_argument("--id", type=int)
    p.add_argument("--case", choices=["first", "last"], default="first")
    p.add_argument("--apply", action="store_true")
    p.set_defaults(func=cmd_patch)

    p = sub.add_parser("verify", help="known-answer self-test")
    p.set_defaults(func=lambda a: verify())

    args = ap.parse_args(argv)
    try:
        return args.func(args)
    except Refused as exc:
        print(f"refused: {exc}", file=sys.stderr)
        return 2
    except TableError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
