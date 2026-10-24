#!/usr/bin/env python3
"""Widen (or move) a banner window in the client's per-region GachaData table.

Why this file exists: the "Ends in D days H hours" line on a Procurement card is
`GachaData.end_time - SC_Sync.timestamp`, read from the client's own table copy. No server
message changes it (docs/global-compatibility-audit.md, Phase 147). The table is

    <client>/GF2_Exilium_Data/LocalCache/Data/Table/<region>/GachaData.bytes

and `<region>` is the region the client runs as (`us` for the standalone Global build).

Container layout (same one the server's TableService parses):

    [u32 LE headerSize][header protobuf][row blob]

    header = { f1: 10, f2: 1, f3: [ { f1: <key>, f2: { f1: <record offset>, f2: <record length> } } ] }

The row blob is a run of length-delimited records `0x0A <varint len> <row protobuf>`; the header's
record length covers the `0x0A` prefix and its varint, and `key` is `(rowId - 1) / 10`.

GachaData row fields used here:
    f1 id, f4 type, f7 start_time (int64, unix seconds), f8 end_time (int64, unix seconds),
    f11 ssr_times (the table's own pity limit), f14 ssr_up_list (rate-up dolls).

Only f8 is rewritten. Re-encoding can change the row's length, so every later record shifts and the
header's offsets/lengths are rebuilt from scratch, then the written file is re-parsed and checked
before it is installed.

Usage:
    patch_gacha_duration.py <bannerId> <newEndUnix> [--file <path>] [--apply]

    # dry run: writes <table>.patched next to the original and prints before/after
    patch_gacha_duration.py 248001 1810132380

    # install (backs up to <table>.bak once)
    patch_gacha_duration.py 248001 1810132380 --apply

    # every banner of the given GachaData types, end = now + days (2 years by default)
    patch_gacha_duration.py --types 3,4 --days 730
    patch_gacha_duration.py --types 3,4 --days 730 --apply

    # keep one card per character/weapon: close every earlier re-run of the same featured id
    patch_gacha_duration.py --dedupe --types 3,4
    patch_gacha_duration.py --dedupe --types 3,4 --apply

Close the client before applying: it holds the table open, and it only re-reads it at startup.
"""
import os
import struct
import sys
import time

DEFAULT_TABLE = (r"F:/Exilium Standalone Global/GF2Exilium/GF2 Game/GF2_Exilium_Data"
                 r"/LocalCache/Data/Table/us/GachaData.bytes")


def rv(buf, i):
    shift = val = 0
    while True:
        b = buf[i]
        i += 1
        val |= (b & 0x7F) << shift
        if not b & 0x80:
            return val, i
        shift += 7


def wv(n):
    out = bytearray()
    while True:
        b = n & 0x7F
        n >>= 7
        if n:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def parse(buf):
    out, i = [], 0
    while i < len(buf):
        k, i = rv(buf, i)
        f, w = k >> 3, k & 7
        if w == 0:
            v, i = rv(buf, i)
            out.append((f, 'v', v))
        elif w == 2:
            ln, i = rv(buf, i)
            out.append((f, 'b', buf[i:i + ln]))
            i += ln
        else:
            raise SystemExit(f'unexpected wire type {w} (field {f})')
    return out


def enc_v(field, value):
    return wv((field << 3) | 0) + wv(value)


def enc_b(field, payload):
    return wv((field << 3) | 2) + wv(len(payload)) + payload


def parse_packed(payload):
    out, i = [], 0
    while i < len(payload):
        v, i = rv(payload, i)
        out.append(v)
    return out


def unrecord(rec):
    if rec[0] != 0x0A:
        raise SystemExit(f'record does not start with 0x0A: {rec[:4].hex()}')
    ln, i = rv(rec, 1)
    if i + ln != len(rec):
        raise SystemExit(f'record declares {ln} bytes, has {len(rec) - i}')
    return rec[i:], ln


def record(row):
    return b'\x0a' + wv(len(row)) + row


def row_id(row):
    return next(v for f, w, v in parse(row) if f == 1 and w == 'v')


def dump(row, label):
    print(f'  {label}')
    for f, w, v in parse(row):
        if f in (7, 8) and w == 'v':
            print(f'    f{f} = {v}  {time.strftime("%Y-%m-%d %H:%M:%S", time.gmtime(v))} UTC')
        elif w == 'v':
            print(f'    f{f} = {v}')
        elif f in (14, 15):
            print(f'    f{f} = {parse_packed(v)}')
        else:
            print(f'    f{f} = <{len(v)} bytes> {v[:24].hex()}')


def load(path):
    src = open(path, 'rb').read()
    hs = struct.unpack_from('<I', src, 0)[0]
    header_raw, blob = src[4:4 + hs], src[4 + hs:]
    version, chunk, entries = None, None, []
    for f, w, v in parse(header_raw):
        if f == 1 and w == 'v':
            version = v
        elif f == 2 and w == 'v':
            chunk = v
        elif f == 3 and w == 'b':
            inner = parse(v)
            key = next(x for ff, ww, x in inner if ff == 1)
            ol = parse(next(x for ff, ww, x in inner if ff == 2))
            off = next((x for ff, ww, x in ol if ff == 1), 0)
            ln = next((x for ff, ww, x in ol if ff == 2), 0)
            entries.append([key, off, ln])
        else:
            raise SystemExit(f'unexpected header field {f}/{w}')

    order = sorted(range(len(entries)), key=lambda i: entries[i][1])
    records, cursor = [], 0
    for i in order:
        key, off, ln = entries[i]
        if off != cursor:
            raise SystemExit(f'row {key}: offset {off} but cursor {cursor}')
        records.append(blob[off:off + ln])
        cursor = off + ln
    if cursor != len(blob):
        raise SystemExit(f'{len(blob) - cursor} trailing bytes not indexed')
    return src, hs, version, chunk, entries, order, records


def build(version, chunk, entries, order, records):
    blob = bytearray()
    where = {}
    for idx, rec in enumerate(records):
        where[idx] = (len(blob), len(rec))
        blob += rec
    per_entry = {i: where[pos] for pos, i in enumerate(order)}
    fields = []
    if version is not None:
        fields.append(enc_v(1, version))
    if chunk is not None:
        fields.append(enc_v(2, chunk))
    for i, (key, _off, _ln) in enumerate(entries):
        off, ln = per_entry[i]
        fields.append(enc_b(3, enc_v(1, key) + enc_b(2, enc_v(1, off) + enc_v(2, ln))))
    header = b''.join(fields)
    return struct.pack('<I', len(header)) + header + bytes(blob)


def set_end_time(row, new_end):
    """Rewrite f8 (end_time) only. Returns (row bytes, whether the field existed)."""
    out, replaced = [], False
    for f, w, v in parse(row):
        if f == 8 and w == 'v':
            out.append(enc_v(8, new_end))
            replaced = True
        else:
            out.append(enc_v(f, v) if w == 'v' else enc_b(f, v))
    return b''.join(out), replaced


def int_fields(row):
    """varint fields (the tool's parse() labels the wire as 'v' / 'b')."""
    return {f: v for f, w, v in parse(row) if w == 'v'}


def text_fields(row):
    """byte fields that decode as printable text (f30 is a decimal string, f22/f23/f29 are pools)."""
    out = {}
    for f, w, v in parse(row):
        if w != 'b':
            continue
        try:
            s = v.decode('utf-8')
        except UnicodeDecodeError:
            continue
        if s and s.isprintable():
            out[f] = s
    return out


def featured_of(ints, texts):
    """The id a banner is a re-run of: the doll for a character banner, the weapon for a weapon banner."""
    kind = ints.get(4)

    if kind == 3:
        if texts.get(30, '').isdigit():
            return int(texts[30])
        head = texts.get(22, '').split(',')[0].split(':')
        return int(head[1]) if len(head) > 1 and head[1].isdigit() else 0

    if kind == 4:
        head = texts.get(29, '').split(',')[0].split(':')
        if len(head) > 1 and head[1].isdigit():
            return int(head[1])
        head = texts.get(23, '').split(',')[0].split(':')
        return int(head[1]) if len(head) > 1 and head[1].isdigit() else 0

    return 0


def main():
    argv = sys.argv[1:]
    apply_changes = '--apply' in argv
    path = DEFAULT_TABLE
    if '--file' in argv:
        path = argv[argv.index('--file') + 1]
    args = [a for a in argv if not a.startswith('--') and a != path]

    src, hs, version, chunk, entries, order, records = load(path)
    print(f'{os.path.basename(path)}: {len(records)} records, header {hs} B, blob {len(src) - 4 - hs} B')

    # Three modes:
    #   <bannerId> <endUnix>                 one banner, explicit end
    #   --types 3,4 [--days 730]             every row of those types, end = now + days
    #   --dedupe [--types 3,4]               keep only the newest banner per featured id
    dedupe = '--dedupe' in argv
    bulk = '--types' in argv and not dedupe
    if dedupe:
        types = {int(t) for t in argv[argv.index('--types') + 1].split(',')} if '--types' in argv else {3, 4}

        groups = {}
        for idx, rec in enumerate(records):
            row, _ = unrecord(rec)
            ints, texts = int_fields(row), text_fields(row)
            if ints.get(4) not in types:
                continue
            key = featured_of(ints, texts)
            if key == 0:
                continue
            groups.setdefault(key, []).append((ints.get(7) or 0, ints.get(1) or 0, idx))

        expired, kept = 0, []
        for featured, runs in sorted(groups.items()):
            # Newest run wins: runs sort ascending by (start_time, id), so the last one is the most
            # recent banner for that character and carries the current pool.
            runs.sort()
            kept.append(runs[-1][1])
            for start, rid, idx in runs[:-1]:
                row, _ = unrecord(records[idx])
                closed_at = max(1, (start - 1) if start else 1)
                new_row, replaced = set_end_time(row, closed_at)
                if not replaced:
                    raise SystemExit(f'banner {rid} has no end_time')
                records[idx] = record(new_row)
                expired += 1

        print(f'  dedupe: {len(groups)} distinct featured in type {sorted(types)}; '
              f'{expired} re-run(s) closed, {len(kept)} kept')
        new_end = 0
    elif bulk:
        types = {int(t) for t in argv[argv.index('--types') + 1].split(',')}
        days = int(argv[argv.index('--days') + 1]) if '--days' in argv else 730
        new_end = int(time.time()) + days * 86400

        targets, no_window = [], 0
        for idx, rec in enumerate(records):
            row, _ = unrecord(rec)
            fields = {f: v for f, w, v in parse(row) if w == 'v'}
            if fields.get(4) not in types:
                continue
            if 8 in fields:
                targets.append((idx, fields.get(1)))
            else:
                no_window += 1
        if not targets:
            raise SystemExit(f'no type-{sorted(types)} row carries an end_time')

        print(f'  bulk: {len(targets)} rows of type {sorted(types)} '
              f'-> end {new_end} ({time.strftime("%Y-%m-%d", time.gmtime(new_end))} UTC), '
              f'{no_window} without a window left alone')
        for idx, rid in targets:
            row, _ = unrecord(records[idx])
            new_row, replaced = set_end_time(row, new_end)
            if not replaced:
                raise SystemExit(f'banner {rid} has no end_time field')
            records[idx] = record(new_row)
    else:
        if len(args) < 2:
            raise SystemExit(__doc__)
        banner, new_end = int(args[0]), int(args[1])

        target = None
        for idx, rec in enumerate(records):
            row, _ = unrecord(rec)
            if row_id(row) == banner:
                target = idx
                break
        if target is None:
            raise SystemExit(f'banner {banner} not found')

        row, _ = unrecord(records[target])
        dump(row, f'banner {banner} BEFORE:')
        new_row, replaced = set_end_time(row, new_end)
        if not replaced:
            raise SystemExit('row has no end_time field; refusing to guess where the window lives')
        records[target] = record(new_row)
        dump(new_row, f'banner {banner} AFTER:')

    data = build(version, chunk, entries, order, records)
    print(f'  file {len(src)} -> {len(data)} B')

    open(path + '.patched', 'wb').write(data)
    _s, _h, _v, _c, _e, _o, recs = load(path + '.patched')

    if dedupe:
        now = int(time.time())
        open_per_featured = {}
        for rec in recs:
            row, _ = unrecord(rec)
            ints, texts = int_fields(row), text_fields(row)
            if ints.get(4) not in types:
                continue
            key = featured_of(ints, texts)
            if key == 0 or (ints.get(8) or 0) < now:
                continue
            open_per_featured[key] = open_per_featured.get(key, 0) + 1

        dupes = [k for k, n in open_per_featured.items() if n > 1]
        print(f'  VERIFY: {len(open_per_featured)} featured ids still on the rail, {len(dupes)} with >1 card')
        ok = len(open_per_featured) > 0 and not dupes
    elif bulk:
        seen = bad = 0
        for rec in recs:
            r, _ = unrecord(rec)
            fields = {f: v for f, w, v in parse(r) if w == 'v'}
            if fields.get(4) in types and 8 in fields:
                seen += 1
                if fields[8] != new_end:
                    bad += 1
        print(f'  VERIFY: {seen} rows re-read, {bad} mismatch, end {new_end} '
              f'({time.strftime("%Y-%m-%d %H:%M", time.gmtime(new_end))} UTC)')
        ok = seen > 0 and bad == 0
    else:
        ok = False
        for rec in recs:
            r, _ = unrecord(rec)
            if row_id(r) == banner:
                fields = {f: v for f, w, v in parse(r) if w == 'v'}
                print('  VERIFY: banner %d start %d (%s) end %d (%s)' % (
                    banner, fields[7], time.strftime('%Y-%m-%d %H:%M', time.gmtime(fields[7])),
                    fields[8], time.strftime('%Y-%m-%d %H:%M', time.gmtime(fields[8]))))
                ok = fields[8] == new_end
    if not ok:
        raise SystemExit('verification failed')

    if apply_changes:
        if not os.path.exists(path + '.bak'):
            open(path + '.bak', 'wb').write(src)
            print(f'  backed up to {path}.bak')
        open(path, 'wb').write(data)
        print(f'  INSTALLED into {path}')


if __name__ == '__main__':
    main()
