#!/usr/bin/env python3
"""Add a doll to a gacha banner's rate-up list (GachaData f27) in a table .bytes file.

The client/serverside table format is:
    [4-byte LE header size][header protobuf][wrapper: repeated field-1 length-delimited rows]

The server skips the header, so a row whose length changes can be spliced in place: only the
row's own length prefix is rewritten. Fields are re-encoded canonically (varints, length-
delimited, fixed32/64), which is byte-compatible for everything read here.

    python patch-gacha-rateups.py <file.bytes> <banner-id> <add-doll-id> [--dry-run]
    python patch-gacha-rateups.py <file.bytes> --same-length "<old>" "<new>"

The second form exists because the CLIENT's copy of this table is length-sensitive: growing a row
made the client reject it and the banner disappeared. Same-length substitutions keep every row at
its original size and are the only safe edit for that copy.
"""
import struct
import sys


def read_varint(buf, i):
    shift = value = 0
    while True:
        byte = buf[i]
        i += 1
        value |= (byte & 0x7F) << shift
        if not byte & 0x80:
            return value, i
        shift += 7


def write_varint(value):
    out = bytearray()
    while True:
        byte = value & 0x7F
        value >>= 7
        if value:
            out.append(byte | 0x80)
        else:
            out.append(byte)
            return bytes(out)


def parse(buf):
    """[(field, wire, raw_value_bytes)] — raw_value is the encoded payload without key/length."""
    i, out = 0, []
    while i < len(buf):
        key, i = read_varint(buf, i)
        field, wire = key >> 3, key & 7
        if wire == 0:
            start = i
            _, i = read_varint(buf, i)
            value = buf[start:i]
        elif wire == 2:
            length, i = read_varint(buf, i)
            value = buf[i:i + length]
            i += length
        elif wire == 5:
            value = buf[i:i + 4]
            i += 4
        elif wire == 1:
            value = buf[i:i + 8]
            i += 8
        else:
            raise ValueError(f"unsupported wire type {wire} for field {field}")
        out.append((field, wire, value))
    return out


def encode(field, wire, value):
    key = write_varint((field << 3) | wire)
    if wire == 0:
        return key + value
    if wire == 2:
        return key + write_varint(len(value)) + value
    return key + value


def same_length(path, old, new):
    data = open(path, "rb").read()
    if len(old) != len(new):
        raise SystemExit(f"lengths differ: {len(old)} vs {len(new)}")
    if data.count(old) != 1:
        raise SystemExit(f"anchor occurs {data.count(old)} times, refusing")
    open(path + ".bak-rateup", "wb").write(data)
    open(path, "wb").write(data.replace(old, new))
    print(f"replaced {old.decode()} -> {new.decode()} in place ({len(data)} bytes unchanged)")


def main():
    if sys.argv[2] == "--same-length":
        same_length(sys.argv[1], sys.argv[3].encode(), sys.argv[4].encode())
        return

    path, banner_id, doll_id = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
    dry = "--dry-run" in sys.argv

    data = open(path, "rb").read()
    header_len = struct.unpack("<I", data[:4])[0]
    body_start = 4 + header_len

    offset = body_start
    changed = 0
    out = bytearray(data[:body_start])

    while offset < len(data):
        key, after_key = read_varint(data, offset)
        assert key >> 3 == 1 and key & 7 == 2, f"unexpected wrapper field at {offset}"
        length, value_start = read_varint(data, after_key)
        row = data[value_start:value_start + length]

        fields = parse(row)
        row_id = next((read_varint(v, 0)[0] for f, w, v in fields if f == 1 and w == 0), 0)

        if row_id == banner_id:
            rebuilt = []
            for field, wire, value in fields:
                if field == 27 and wire == 2:
                    text = value.decode("utf-8")
                    five, _, four = text.partition(",")
                    ids = [int(x) for x in five.split(":")[1:] if x]
                    if doll_id in ids:
                        print(f"banner {banner_id}: already lists {doll_id} (f27={text})")
                    else:
                        ids.append(doll_id)
                        value = ("5:" + ":".join(str(x) for x in ids) + ("," + four if four else "")).encode()
                        changed += 1
                        print(f"banner {banner_id}: f27 {text} -> {value.decode()}")
                rebuilt.append(encode(field, wire, value))

            new_row = b"".join(rebuilt)
            out += encode(1, 2, new_row)
        else:
            out += data[offset:value_start + length]

        offset = value_start + length

    if not changed:
        print("nothing to change")
        return

    if dry:
        print(f"dry run: would rewrite {path} ({len(data)} -> {len(out)} bytes)")
        return

    open(path + ".bak-rateup", "wb").write(data)
    open(path, "wb").write(bytes(out))
    print(f"wrote {path}: {len(data)} -> {len(out)} bytes")


if __name__ == "__main__":
    main()
