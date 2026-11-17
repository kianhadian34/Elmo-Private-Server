#!/usr/bin/env python3
"""gf2cap — GF2 capture decoder with a coverage verdict.

The seventh decoder this project has written, and the first one allowed to be tracked. It replaces six
scratch decoders (`p153/gf2cap.py`, `decode_capture.py`, `final_decode.py`, `decode_retail.py`,
`decode_xor.py`, `resync.py`) and keeps the good part of each: raw IP/TCP extraction, the XOR unmask,
the epoch split, hole tolerance.

The rule that shapes the whole design: **a decoder must publish how much of the stream it decoded**,
because its failure mode is not an exception — it is a smaller, plausible output. Generation 3 read the
body length without the XOR unmask, so every message of 256 B or more (SC_Guns included) was silently
dropped, and that hid a field for four phases.

Interface and wire rules are specified in docs/tools/gf2cap.md. Expectations live in that page and in
EXPECT below — never in the decoder itself.
"""
from __future__ import annotations

import argparse
import collections
import gzip
import json
import os
import re
import struct
import sys

EXIT_OK, EXIT_HOLEY, EXIT_REFUSED = 0, 1, 2
GAME_BAND = range(7000, 8000)
TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))   # tools/
REPO = os.path.dirname(TOOLS)                                          # repo root
GOLDEN_DIR = os.path.join(TOOLS, "captures", "golden")


# --------------------------------------------------------------------------- pcap / pcapng

def frames(path: str):
    """Yield (ts, linktype, frame) streaming, from pcap or pcapng, sniffed by magic.

    The extension lies — pktmon writes pcapng into `.pcap` — and a TUN capture reaches gigabytes, so
    nothing here may load the file whole.
    """
    with open(path, "rb") as fh:
        magic = fh.read(4)
        if magic == b"\x0a\x0d\x0d\x0a":  # pcapng
            fh.seek(0)
            linktypes: dict[int, int] = {}
            while True:
                head = fh.read(8)
                if len(head) < 8:
                    return
                btype, blen = struct.unpack("<II", head)
                if blen < 12:
                    return
                body = fh.read(blen - 12)
                if len(body) < blen - 12:
                    return
                fh.read(4)
                if btype == 1:
                    linktypes[len(linktypes)] = struct.unpack_from("<H", body, 0)[0]
                elif btype == 6:
                    iface, ts_hi, ts_lo, caplen, _ = struct.unpack_from("<IIIII", body, 0)
                    yield (((ts_hi << 32) | ts_lo) / 1_000_000,
                           linktypes.get(iface, 1), body[20:20 + caplen])
                elif btype == 3:
                    origlen = struct.unpack_from("<I", body, 0)[0]
                    yield 0.0, linktypes.get(0, 1), body[4:4 + origlen]
            return
        if magic in (b"\xd4\xc3\xb2\xa1", b"\x4d\x3c\xb2\xa1"):
            endian = "<"
        elif magic in (b"\xa1\xb2\xc3\xd4", b"\xa1\xb2\x3c\x4d"):
            endian = ">"
        else:
            raise SystemExit(f"REFUSED: {path} is neither pcap nor pcapng (magic {magic.hex()})")
        rest = fh.read(20)
        if len(rest) < 20:
            return
        linktype = struct.unpack_from(endian + "I", rest, 16)[0]
        while True:
            hdr = fh.read(16)
            if len(hdr) < 16:
                return
            ts_s, ts_us, caplen, _ = struct.unpack(endian + "IIII", hdr)
            data = fh.read(caplen)
            if len(data) < caplen:
                return
            yield ts_s + ts_us / 1_000_000, linktype, data


def extract(frame: bytes, linktype: int):
    """→ (packet_bytes, encapsulation) or None.

    The TUN adapter emits **bare IPv4** while the pcapng interface claims linktype 1 (Ethernet). The
    IP-version nibble is the only trustworthy test; the linktype has been wrong three times (P227).
    """
    if not frame:
        return None
    if (frame[0] >> 4) == 4:
        return frame, "ipv4"
    if len(frame) > 14 and frame[12:14] in (b"\x08\x00", b"\x86\xdd"):
        return frame[14:], "ethernet"
    if linktype == 113 and len(frame) > 16:  # linux cooked capture
        return frame[16:], "sll"
    return None


def tcp_segment(ip: bytes):
    """Parse IPv4+TCP → dict, or None. Rejects fragments (they cannot be reassembled here)."""
    if len(ip) < 20 or (ip[0] >> 4) != 4:
        return None
    ihl = (ip[0] & 0x0F) * 4
    if ihl < 20 or len(ip) < ihl + 20 or ip[9] != 6:
        return None
    if struct.unpack_from(">H", ip, 6)[0] & 0x3FFF:
        return None  # fragmented — a partial payload would look like a hole later
    total = struct.unpack_from(">H", ip, 2)[0]
    ip = ip[:total] if 0 < total <= len(ip) else ip
    tcp = ip[ihl:]
    sport, dport = struct.unpack_from(">HH", tcp, 0)
    seq, ack = struct.unpack_from(">II", tcp, 4)
    doff = (tcp[12] >> 4) * 4
    if doff < 20 or len(tcp) < doff:
        return None
    flags = tcp[13]
    return {
        "sport": sport, "dport": dport, "seq": seq, "ack": ack, "flags": flags,
        "payload": tcp[doff:],
        "src": ".".join(str(b) for b in ip[12:16]),
        "dst": ".".join(str(b) for b in ip[16:20]),
    }


# --------------------------------------------------------------------------- streams

def collect(path: str):
    """→ (flows, stats). flows keyed by 4-tuple; each holds epochs split on a sequence restart."""
    flows: dict[tuple, dict] = {}
    stats = {"frames": 0, "pkts": 0, "segments": 0, "encaps": collections.Counter(),
             "ports": collections.Counter()}
    for ts, linktype, frame in frames(path):
        stats["frames"] += 1
        got = extract(frame, linktype)
        if not got:
            continue
        seg = tcp_segment(got[0])
        if not seg:
            continue
        stats["encaps"][got[1]] += 1
        stats["pkts"] += 1
        stats["ports"][seg["sport"]] += 1
        stats["ports"][seg["dport"]] += 1
        key = (seg["src"], seg["sport"], seg["dst"], seg["dport"])
        flow = flows.setdefault(key, {"epochs": [], "segments": 0, "last_ts": 0.0})
        flow["segments"] += 1
        flow["last_ts"] = max(flow["last_ts"], ts)
        if not seg["payload"]:
            continue
        stats["segments"] += 1
        # A 4-tuple is reused across sessions; a sequence far below the running maximum is a restart.
        epoch = flow["epochs"][-1] if flow["epochs"] else None
        if epoch is None or seg["seq"] < epoch["max_seq"] - 1_000_000:
            epoch = {"segs": {}, "max_seq": 0, "first_ts": ts}
            flow["epochs"].append(epoch)
        epoch["max_seq"] = max(epoch["max_seq"], seg["seq"])
        epoch["segs"].setdefault(seg["seq"], (ts, seg["payload"]))
    return flows, stats


def stream_bytes(flow: dict, epoch: dict):
    """Assemble one epoch in sequence order → (buffer, holes, times).

    Holes come from **TCP sequence continuity**, not from parse failures. A missing segment is
    authoritative: the gap between one segment's end and the next one's start is exactly how many
    bytes the network dropped, and it lands at exactly the right offset. Inferring holes from a walk
    that fails is guesswork in comparison — with a 1,424 B segment removed at byte 172,195, the
    parse-failure detector only noticed at byte 183,278 and had meanwhile accepted ~11 kB of garbage
    as valid messages (P272).

    The buffer keeps stream coordinates: holes are zero-filled so an offset in the report is an
    offset in the stream, and `holes` says which spans must not be walked.
    """
    seqs = sorted(epoch["segs"])
    buf = bytearray()
    holes: list[tuple[int, int]] = []
    times: list[tuple[int, float]] = []
    cursor = seqs[0] if seqs else 0
    for s in seqs:
        ts, payload = epoch["segs"][s]
        if s > cursor:                       # the network dropped [cursor, s)
            holes.append((len(buf), s - cursor))
            buf += b"\x00" * (s - cursor)
        elif s < cursor:                     # retransmission overlapping bytes we already have
            skip = cursor - s
            if skip >= len(payload):
                continue
            payload = payload[skip:]
        times.append((len(buf), ts))
        buf += payload
        cursor = max(cursor, s + len(payload))
    return bytes(buf), holes, times


# --------------------------------------------------------------------------- message walk

def parse_message(buf: bytes, off: int, limit: int):
    """Parse one main message at `off`; None unless the header AND the packet tiling both hold.

    Requiring the packets to tile the body exactly is what makes resynchronisation trustworthy: a
    one-byte-offset false positive almost never tiles.
    """
    if off + 5 > limit:
        return None
    seq = struct.unpack_from("<H", buf, off)[0]
    hi, lo, enc = buf[off + 2], buf[off + 3], buf[off + 4]
    if enc:
        hi ^= enc
    blen = (hi << 8) | lo
    end = off + 5 + blen
    if end > limit:
        return None
    packets = []
    j = off + 5
    while j < end:
        if j + 4 > end:
            return None
        mid, plen = struct.unpack_from("<HH", buf, j)
        if j + 4 + plen > end:
            return None
        packets.append((mid, buf[j + 4:j + 4 + plen]))
        j += 4 + plen
    if j != end:
        return None
    return {
        "offset": off, "seq": seq, "enc": enc, "bodyLen": blen, "end": end,
        "packets": packets,
        "enc_consistent": enc == (blen >> 8),
    }


def walk(buf: bytes):
    """→ (messages, holes). Hole-tolerant: never abandon the rest of the stream after one bad byte."""
    msgs, holes = [], []
    n = len(buf)
    i = 0
    while i + 5 <= n:
        msg = parse_message(buf, i, n)
        if msg:
            msgs.append(msg)
            i = msg["end"]
            continue
        # Resynchronise: the next candidate must parse and either run to the end or be followed by
        # another message, so a lucky single header cannot be mistaken for a boundary.
        found = None
        probe = i + 1
        while probe + 5 <= n:
            cand = parse_message(buf, probe, n)
            if cand and (cand["end"] == n or parse_message(buf, cand["end"], n)):
                found = probe
                break
            probe += 1
        stop = found if found is not None else n
        if stop > i:
            holes.append((i, stop - i))
        i = stop
    if i < n:
        holes.append((i, n - i))
    return msgs, holes


def walk_ranges(buf: bytes, net_holes: list[tuple[int, int]]):
    """Walk each contiguous range separately → (messages, parse_holes).

    `net_holes` are authoritative byte spans that are simply not in the capture. Walking across one
    is how a decoder invents messages out of a message's tail, so they are excluded and reported as
    themselves. Anything unparseable *inside* a range is a separate finding (`parse_holes`) — that is
    framing or decoder trouble, not packet loss, and the two must never be conflated.
    """
    msgs: list[dict] = []
    parse_holes: list[tuple[int, int]] = []
    bounds, prev = [], 0
    for off, length in sorted(net_holes):
        if off > prev:
            bounds.append((prev, off))
        prev = max(prev, off + length)
    if prev < len(buf):
        bounds.append((prev, len(buf)))
    for start, end in bounds:
        found, holes = walk(buf[start:end])
        for msg in found:
            msg["offset"] += start
            msg["end"] += start
            msgs.append(msg)
        for off, length in holes:
            parse_holes.append((start + off, length))
    return msgs, parse_holes


def stamp(times: list[tuple[int, float]], offset: int) -> float | None:
    """Timestamp of the segment carrying a given buffer offset (binary search, no interpolation)."""
    lo, hi, best = 0, len(times) - 1, None
    while lo <= hi:
        mid = (lo + hi) // 2
        if times[mid][0] <= offset:
            best = times[mid][1]
            lo = mid + 1
        else:
            hi = mid - 1
    return best


# --------------------------------------------------------------------------- ids / names

def load_names() -> dict[int, str]:
    """id → message name, from the generated protobuf enum plus MsgId.cs. Metadata only."""
    names: dict[int, str] = {}
    patterns = [
        os.path.join(REPO, "ElmoSimulator.Common.Proto", "**", "GF2Deobfuscated.cs"),
        os.path.join(REPO, "ElmoSimulator.Common", "Protocol", "MsgId.cs"),
    ]
    import glob
    for pattern in patterns:
        for path in sorted(glob.glob(pattern, recursive=True)):
            try:
                text = open(path, encoding="utf-8", errors="replace").read()
            except OSError:
                continue
            for m in re.finditer(r"(\w+)\s*=\s*(\d+)\s*[,}]", text):
                names.setdefault(int(m.group(2)), m.group(1))
    return names


def _varint(buf: bytes, i: int) -> tuple[int, int]:
    val = shift = 0
    while i < len(buf):
        b = buf[i]
        i += 1
        val |= (b & 0x7F) << shift
        shift += 7
        if not b & 0x80:
            break
    return val, i


def compressed_blob(payload: bytes) -> bytes | None:
    """The compressed stream a payload carries, if any.

    Compression is real (P269) and it is NOT at the payload start: `CS_StageResultNext` opens with
    `12 dd 34 | 1f 8b 08 00 …` — tag 0x12 (field 2, wire type 2), a varint length, then a gzip stream.
    Checking only `payload[:2]` misses every case that actually occurs.
    """
    if payload[:2] == b"\x1f\x8b":
        return payload
    i = 0
    while i < len(payload):
        tag = payload[i]
        i += 1
        wire = tag & 7
        if wire == 2:
            length, i = _varint(payload, i)
            blob = payload[i:i + length]
            if blob[:2] == b"\x1f\x8b":
                return blob
            i += length
        elif wire == 0:
            _, i = _varint(payload, i)
        else:
            return None
    return None


def payload_note(payload: bytes) -> str:
    """Flag payloads that are not plain protobuf."""
    blob = compressed_blob(payload)
    if blob:
        try:
            return f"gzip → {len(gzip.decompress(blob)):,} B"
        except OSError:
            return "gzip (does not inflate)"
    if payload[:2] in (b"\x78\x9c", b"\x78\x01"):
        return "zlib"
    return ""


# --------------------------------------------------------------------------- analysis

def analyse(path: str, game_port: int | None = None):
    flows, stats = collect(path)
    # Direction rule: the server stream is the one whose SOURCE port is the game port. Mixing
    # directions yields plausible-but-wrong ids, so the port is chosen explicitly and printed.
    if game_port is None:
        candidates = collections.Counter()
        for (sip, sport, dip, dport), flow in flows.items():
            total = sum(len(p) for ep in flow["epochs"] for _, p in ep["segs"].values())
            if sport in GAME_BAND:
                candidates[sport] += total
        if not candidates:
            for (sip, sport, dip, dport), flow in flows.items():
                total = sum(len(p) for ep in flow["epochs"] for _, p in ep["segs"].values())
                candidates[max(sport, dport)] += total
        game_port = sorted(candidates.items(), key=lambda kv: (-kv[1], kv[0]))[0][0] if candidates else None

    streams = []
    for (sip, sport, dip, dport), flow in sorted(flows.items()):
        if game_port is None or game_port not in (sport, dport):
            continue
        direction = "server→client" if sport == game_port else "client→server"
        for idx, epoch in enumerate(flow["epochs"]):
            buf, net_holes, times = stream_bytes(flow, epoch)
            if not buf:
                continue
            msgs, parse_holes = walk_ranges(buf, net_holes)
            decoded = sum(m["end"] - m["offset"] for m in msgs)
            ids = collections.Counter()
            sizes = []
            gz = 0
            for m in msgs:
                for mid, payload in m["packets"]:
                    ids[mid] += 1
                    sizes.append(len(payload))
                    if compressed_blob(payload):
                        gz += 1
            streams.append({
                "flow": f"{sip}:{sport} → {dip}:{dport}",
                "direction": direction,
                "epoch": idx + 1,
                "bytes": len(buf),
                "decoded": decoded,
                "coverage": (decoded / len(buf) * 100) if buf else 0.0,
                "messages": msgs,
                "holes": net_holes,          # authoritative: bytes the network dropped
                "parse_holes": parse_holes,  # unparseable bytes inside contiguous data
                "ids": ids,
                "sizes": sizes,
                "gzip_payloads": gz,
                "times": times,
                "first_ts": times[0][1] if times else 0.0,
                "last_ts": times[-1][1] if times else 0.0,
            })
    return {"path": path, "stats": stats, "game_port": game_port, "streams": streams}


def merged(analysis: dict, direction: str | None = None) -> dict:
    total_b = total_d = total_m = total_p = total_e = 0
    ids = collections.Counter()
    sizes, holes, parse_holes = [], [], []
    for s in analysis["streams"]:
        if direction and s["direction"] != direction:
            continue
        total_b += s["bytes"]
        total_d += s["decoded"]
        total_m += len(s["messages"])
        total_p += sum(len(m["packets"]) for m in s["messages"])
        total_e += sum(1 for m in s["messages"] if m["enc"])
        ids.update(s["ids"])
        sizes += s["sizes"]
        holes += [(s["flow"], o, n) for o, n in s["holes"]]
        parse_holes += [(s["flow"], o, n) for o, n in s["parse_holes"]]
    return {"bytes": total_b, "decoded": total_d, "messages": total_m, "packets": total_p,
            "encrypted": total_e, "ids": ids,
            "sizes": sorted(sizes), "holes": holes, "parse_holes": parse_holes,
            "gaps": len(holes) + len(parse_holes),
            "coverage": (total_d / total_b * 100) if total_b else 0.0}


def exit_for(coverage: float) -> int:
    if coverage >= 99.0:
        return EXIT_OK
    if coverage >= 50.0:
        return EXIT_HOLEY
    return EXIT_REFUSED


# --------------------------------------------------------------------------- proto schema

def proto_schema() -> dict[str, dict[int, tuple[str, str, str]]]:
    """message → {field number: (name, kind, type)} from the generated .proto.

    One pass over the file, with a brace stack. The first version rescanned to the end of the text for
    every `message` match and took minutes on an 858 KB schema — and nested blocks matter: `StageBattle`
    declares `SLGAddtionalEvent` inside itself, so reading a whole block lets a nested field number
    overwrite the parent's (f2 became `trigger_stage_side` instead of `stc_stage_id`, P273). A field is
    kept only when its line sits directly inside the message that is currently open.
    """
    import glob
    paths = [p for p in glob.glob(os.path.join(REPO, "ElmoSimulator.Common.Proto", "protos", "*.proto"))
             if os.path.isfile(p)]
    if not paths:
        return {}
    text = open(sorted(paths)[0], encoding="utf-8", errors="replace").read()

    schema: dict[str, dict[int, tuple[str, str, str]]] = {}
    stack: list[list] = []          # [kind, name, depth, fields]
    depth = 0
    opening = re.compile(r"^(message|enum|oneof|extend|service)\s+(\w+)?\s*\{")
    # `map<uint64, FMMHAOHCKFN> user_sides = 8;` — the map<…> IS the type. Treating it as a prefix
    # made the whole line fail to match, so `user_sides` came out unnamed (P273).
    field = re.compile(r"^(?:(repeated|required|optional)\s+)?"
                       r"((?:map<[^>]+>)|[A-Za-z_][\w.]*)\s+(\w+)\s*=\s*(\d+)")
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith("//"):
            continue
        if line.endswith("{"):
            m = opening.match(line)
            stack.append([m.group(1) if m else "block",
                          m.group(2) if m else None, depth + 1, {}])
            depth += 1
            continue
        if line.startswith("}"):
            if stack:
                kind, name, _d, fields = stack.pop()
                if kind == "message" and name and fields:
                    schema[name] = fields
            depth -= 1
            continue
        fm = field.match(line)
        if fm and stack and stack[-1][0] == "message" and stack[-1][2] == depth:
            rep, typ, fname, num = fm.groups()
            kind = "map" if typ.startswith("map<") else ("repeat" if rep else "single")
            stack[-1][3][int(num)] = (fname, kind, typ)
    return schema


def _map_entry(blob: bytes) -> tuple[object, bytes | None]:
    """Split one map entry (`message { 1: key; 2: value }`) into its key and value blob.

    Map fields carry no usable type on their own — `map<uint32, DLNCFFHEHIJ>` names the value message but the wire
    only has key/value pairs — so the tree walker needs this to descend. Returns (key, value_bytes).
    """
    key: object = None
    value: bytes | None = None
    i = 0
    while i < len(blob):
        tag, i = _varint(blob, i)
        fno, wire = tag >> 3, tag & 7
        if wire == 0:
            v, i = _varint(blob, i)
            if fno == 1:
                key = v
        elif wire == 2:
            ln, i = _varint(blob, i)
            sub = blob[i:i + ln]
            i += ln
            if fno == 2:
                value = sub
            elif fno == 1:
                key = sub.decode("utf-8", "replace")
        else:
            break
    return key, value


def looks_like_message(buf: bytes) -> bool:
    """True when `buf` parses as a protobuf field sequence that consumes it exactly.

    Used by `dump --raw` to descend into a len-delimited blob whose *type* declares no fields in the
    proto — the camp unit (`LECCHKLIOOK`) is the case that forced this: 3.0's battle record lives
    inside it and the schema cannot express a single field of it (P273-P278).
    """
    if len(buf) < 2:
        return False
    try:
        buf.decode("utf-8")
        return False          # printable text is a string field, not a message
    except UnicodeDecodeError:
        pass
    i = fields = 0
    while i < len(buf):
        tag, i = _varint(buf, i)
        if i > len(buf):
            return False
        fno, wire = tag >> 3, tag & 7
        if not 1 <= fno <= 536_870_911:
            return False
        if wire == 0:
            _, i = _varint(buf, i)
            if i > len(buf):
                return False
        elif wire == 2:
            ln, i = _varint(buf, i)
            if i + ln > len(buf):
                return False
            i += ln
        elif wire == 5:
            i += 4
        elif wire == 1:
            i += 8
        else:
            return False
        if i > len(buf):
            return False
        fields += 1
    return i == len(buf) and fields >= 1


def wire_tree(buf: bytes, schema, mname: str | None = None, depth: int = 0, maxdepth: int = 6,
              indent: int = 0, raw: bool = False):
    """Schema-aware field tree. Unknown numbers print as `?N`, never invented as a name.

    `raw=True` descends into len-delimited blobs the schema cannot name (see `looks_like_message`);
    the descent is heuristic, so a `?N` produced that way is structural evidence, not a field name.
    """
    rows, i = [], 0
    fields = schema.get(mname or "", {})
    while i < len(buf):
        tag, i = _varint(buf, i)
        fno, wire = tag >> 3, tag & 7
        fname, kind, typ = fields.get(fno, (f"?{fno}", "?", "?"))
        if wire == 0:
            val, i = _varint(buf, i)
            rows.append((" " * indent) + f"f{fno} {fname} = {val}")
        elif wire == 2:
            ln, i = _varint(buf, i)
            blob = buf[i:i + ln]
            i += ln
            head = (blob[:16].hex(" ") + (" …" if ln > 16 else "")) if ln <= 40 else f"{blob[:8].hex(' ')} …"
            note = ""
            if typ[:1].isupper() and typ not in schema:
                note = f"  ← {typ} declares no fields in the proto"
            rows.append((" " * indent) + f"f{fno} {fname} <{typ}> len {ln:,}  [{head}]{note}")
            if kind == "map" and depth < maxdepth:
                # P323: a map's value message is named in the type, so the walker can descend into it. Without this
                # every `map<uint32, X>` printed as truncated hex and its contents were unreadable.
                valtyp = typ[typ.index(",") + 1:].rstrip(">").strip() if "," in typ else "?"
                key, value = _map_entry(blob)
                if key is not None:
                    rows.append((" " * (indent + 1)) + f"key {key}")
                if value is not None and valtyp in schema:
                    rows += wire_tree(value, schema, valtyp, depth + 1, maxdepth, indent + 2)
            elif typ in schema and depth < maxdepth:
                rows += wire_tree(blob, schema, typ, depth + 1, maxdepth, indent + 2, raw)
            elif raw and depth < maxdepth and looks_like_message(blob):
                rows.append((" " * (indent + 1)) + "raw descent (type unreadable) ↓")
                rows += wire_tree(blob, schema, None, depth + 1, maxdepth, indent + 2, raw)
        elif wire == 5:
            i += 4
            rows.append((" " * indent) + f"f{fno} {fname} <fixed32>")
        elif wire == 1:
            i += 8
            rows.append((" " * indent) + f"f{fno} {fname} <fixed64>")
        else:
            rows.append((" " * indent) + f"f{fno} <wire {wire}?> — stopped")
            break
    return rows


def cmd_dump(args) -> int:
    analysis = analyse(args.capture, args.port)
    schema = proto_schema()
    names = load_names()
    payloads = []
    for st in analysis["streams"]:
        for msg in st["messages"]:
            for mid, payload in msg["packets"]:
                if args.id is None or mid == args.id:
                    payloads.append((mid, st["direction"], payload))
    if not payloads:
        print(f"no packet with id {args.id} in {args.capture}", file=sys.stderr)
        return EXIT_REFUSED
    payloads.sort(key=lambda p: -len(p[2]))
    for mid, direction, payload in payloads[:args.limit]:
        label = names.get(mid, "unmapped")
        tree = message_for(mid, args.message, names, schema)
        print(f"\n=== id {mid} ({label}) → {tree or 'no schema'} {direction} {len(payload):,} B ===")
        if tree is None:
            print("  (no protobuf schema for this id — field numbers below are unnamed)")
        print("".join(f"  {row}\n" for row in wire_tree(payload, schema, tree, maxdepth=args.depth, raw=args.raw)), end="")
    return EXIT_OK


def message_for(mid: int, given: str | None, names: dict[int, str], schema) -> str | None:
    """Enum name → proto message name: `MsgScStageInto` → `SC_StageInto`, `MsgCs…` → `CS_…`."""
    if given:
        return given if given in schema else None
    name = names.get(mid, "")
    for prefix, replacement in (("MsgSc", "SC_"), ("MsgCs", "CS_"), ("Msg", "")):
        if name.startswith(prefix):
            candidate = replacement + name[len(prefix):]
            if candidate in schema:
                return candidate
    return None


# --------------------------------------------------------------------------- commands

def fmt_sizes(sizes: list[int]) -> str:
    if not sizes:
        return "none"
    ordered = sorted(sizes)
    median = ordered[len(ordered) // 2]
    return f"min {ordered[0]:,} B · median {median:,} B · max {ordered[-1]:,} B"


def report_decode(analysis: dict, direction: str | None, names: dict[int, str],
                  goldens: dict[int, str] | None = None) -> int:
    st = analysis["stats"]
    m = merged(analysis, direction)
    print(f"capture        {os.path.basename(analysis['path'])}")
    print(f"frames         {st['frames']:,} → {st['segments']:,} unique payload segments "
          f"(deduped by TCP seq) · encapsulation {dict(st['encaps'])}")
    print(f"game port      {analysis['game_port']} "
          f"({'resolved from the busiest 7000-7999 stream' if analysis['game_port'] else 'NOT FOUND'})")
    for s in analysis["streams"]:
        print(f"stream         {s['direction']:<14} epoch {s['epoch']}  {s['flow']}  "
              f"{s['bytes']:,} B  {len(s['messages'])} msgs  coverage {s['coverage']:.1f}%")
    print(f"coverage       {m['coverage']:.1f}% ({m['decoded']:,}/{m['bytes']:,} B)")
    print(f"messages       {m['messages']} main message(s) · {m.get('packets', 0)} packet(s) · "
          f"distinct ids {len(m['ids'])}")
    print(f"sizes          {fmt_sizes(m['sizes'])}")
    gz = sum(s["gzip_payloads"] for s in analysis["streams"])
    if gz:
        print(f"compressed     {gz} payload(s) start with a compression magic — they are not plain "
              f"protobuf (P269)")
    if m["ids"]:
        top = sorted(m["ids"].items(), key=lambda kv: (-kv[1], kv[0]))[:5]
        print("largest id     " + ", ".join(
            f"msg {mid} ×{n} ({names.get(mid, 'unmapped')})" for mid, n in top))
    print(f"gaps           {m['gaps']} ({len(m['holes'])} lost to the network · "
          f"{len(m['parse_holes'])} unparseable inside contiguous data)")
    for flow, off, length in m["holes"][:10]:
        print(f"  lost         {flow} @ byte {off:,} ({length:,} B absent from the capture)")
    for flow, off, length in m["parse_holes"][:10]:
        print(f"  unparsed     {flow} @ byte {off:,} ({length:,} B present but not a message)")
    if goldens:
        ok = bad = 0
        for mid, path in sorted(goldens.items()):
            want = open(path, "rb").read() if os.path.exists(path) else None
            found = None
            for s in analysis["streams"]:
                for msg in s["messages"]:
                    for pm, payload in msg["packets"]:
                        if pm == mid and (want is None or payload == want):
                            found = payload
                            break
                    if found: break
                if found: break
            if want is None:
                print(f"golden         msg {mid}: missing {os.path.basename(path)}")
                bad += 1
            elif found == want:
                ok += 1
            else:
                print(f"golden         msg {mid}: MISMATCH against {os.path.basename(path)}")
                bad += 1
        print(f"goldens        {ok}/{ok + bad} byte-identical")
        if bad:
            return EXIT_REFUSED
    return exit_for(m["coverage"])


def cmd_decode(args) -> int:
    analysis = analyse(args.capture, args.port)
    names = load_names()
    goldens = {}
    for spec in (args.expect or []):
        mid, _, path = spec.partition(":")
        if not path:
            print(f"REFUSED: --expect wants id:path, got {spec!r}", file=sys.stderr)
            return EXIT_REFUSED
        goldens[int(mid)] = path
    if args.json:
        m = merged(analysis, None if args.stream == "both" else args.stream)
        payload = {
            "capture": os.path.abspath(analysis["path"]),
            "game_port": analysis["game_port"],
            "frames": analysis["stats"]["frames"],
            "segments": analysis["stats"]["segments"],
            "encapsulation": dict(analysis["stats"]["encaps"]),
            "coverage": round(m["coverage"], 3),
            "bytes": m["bytes"], "decoded": m["decoded"],
            "messages": m["messages"], "gaps": m["gaps"],
            "sizes": m["sizes"],
            "ids": [{"id": mid, "count": n, "name": names.get(mid)} for mid, n in
                    sorted(m["ids"].items(), key=lambda kv: (-kv[1], kv[0]))],
            "streams": [{"flow": s["flow"], "direction": s["direction"], "epoch": s["epoch"],
                         "bytes": s["bytes"], "coverage": round(s["coverage"], 3),
                         "messages": len(s["messages"]), "holes": s["holes"]}
                        for s in analysis["streams"]],
        }
        print(json.dumps(payload, indent=2, sort_keys=True))
        return exit_for(m["coverage"])
    direction = None if args.stream == "both" else args.stream
    code = report_decode(analysis, direction, names, goldens)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        written = 0
        for s in analysis["streams"]:
            for i, msg in enumerate(s["messages"]):
                for j, (mid, payload) in enumerate(msg["packets"]):
                    if direction and s["direction"] != direction:
                        continue
                    name = f"{mid}_e{s['epoch']}_{i:04d}_{j}.bin"
                    with open(os.path.join(args.out, name), "wb") as fh:
                        fh.write(payload)
                    written += 1
        print(f"wrote          {written} payload(s) → {args.out}")
    return code


def cmd_ids(args) -> int:
    analysis = analyse(args.capture, args.port)
    names = load_names()
    m = merged(analysis)
    if not m["ids"]:
        print(f"0 ids — coverage {m['coverage']:.1f}% over {m['bytes']:,} B. Nothing decoded; this "
              f"is not an empty capture, it is a failed one.")
        return exit_for(m["coverage"])
    biggest: dict[int, int] = collections.Counter()
    for s in analysis["streams"]:
        for msg in s["messages"]:
            for mid, payload in msg["packets"]:
                biggest[mid] = max(biggest[mid], len(payload))
    print(f"{'id':>6}  {'count':>5}  {'max B':>7}  name")
    for mid, n in sorted(m["ids"].items(), key=lambda kv: (-kv[1], kv[0])):
        print(f"{mid:>6}  {n:>5}  {biggest[mid]:>7,}  {names.get(mid, '(unmapped)')}")
    print(f"\n{m['messages']} messages · {len(m['ids'])} ids · coverage {m['coverage']:.1f}%")
    return exit_for(m["coverage"])


def cmd_streams(args) -> int:
    analysis = analyse(args.capture, args.port)
    st = analysis["stats"]
    print(f"frames {st['frames']:,} · payload segments {st['segments']:,} · "
          f"encapsulation {dict(st['encaps'])}")
    print(f"game port {analysis['game_port']}")
    for s in analysis["streams"]:
        print(f"\n{s['flow']}  epoch {s['epoch']}  ({s['direction']})")
        print(f"  {s['bytes']:,} B · {len(s['messages'])} msgs · coverage {s['coverage']:.1f}% · "
              f"{len(s['holes'])} lost span(s) · {len(s['parse_holes'])} unparsed span(s)")
        for off, length in s["holes"][:20]:
            print(f"  lost @ {off:,} ({length:,} B)")
        for off, length in s["parse_holes"][:20]:
            print(f"  unparsed @ {off:,} ({length:,} B)")
    m = merged(analysis)
    return exit_for(m["coverage"])


# --------------------------------------------------------------------------- verify

# Documented expectations (docs/tools/gf2cap.md §7). The decoder must never know these; only verify does.
#
# Every number below was measured with THIS decoder and cross-checked against the independent walk inside
# tools/capture/capture.py before being written down (P271). Several differ from what the spec predicted:
# `steam9` and `retail6` were expected to be partial/lossy and decode at 100 %, and `steam8` was expected to
# hold no game ids but contains a full session. Those corrections carry a `note` so the change is auditable.
EXPECT: dict[str, dict] = {
    "steam6.pcap": {
        "server": {"coverage": 100.0, "messages": 241, "encrypted": 133, "ids": {11101: 1}},
        "goldens": {11101: "msg_11101_0.bin"},
        "note": "spec said 242 messages / 134 encrypted; both decoders independently give 241/133 on a "
                "345,694 B server stream that ends exactly at its last message with 0 holes",
    },
    "steam7.pcap": {
        "server": {"coverage": 100.0, "messages": 14},
        "goldens": {11117: "msg_11117_0.bin"},
    },
    "steam8.pcap": {
        "server": {"coverage": 100.0, "messages": 242, "ids": {11101: 1}},
        "note": "spec called this a keepalive-only capture ('a find here is a tool bug'); it actually holds "
                "a full 344,574 B login session with 241 distinct ids — the spec, not the decoder, was wrong",
    },
    "steam9.pcap": {
        "both": {"coverage": 100.0},
        "server": {"messages": 253},
        "note": "the open gap since P239: expected partial/exit 1, decodes 100 % with 0 holes. The failure "
                "was reassembly in the old decoders, not a framing variant",
    },
    "retail6.pcap": {
        "both": {"coverage": 100.0},
        "exact": {11627: "0a00"},
        "note": "expected 'lossy, exit 1'; the surviving SC_DormInfo still decodes to exactly 0a 00",
    },
    "mica-pull.pcapng": {"has_id": 10402, "note": "MsgScGachaAcquirement (the spec misspelled it 'Acquirment')"},
    "steam6-hole.pcapng": {
        "lost_spans": 1, "lost_bytes": 1424, "lost_at": 172195,
        "server": {"messages_min": 230}, "coverage_min": 90.0,
        "note": "steam6 with ONE 1,424 B server segment surgically removed at stream byte 172,195. "
                "The hole is read from TCP sequence continuity, so it lands exactly there; resync "
                "recovers every message after it, losing only the 26 KB message the hole cut in half",
    },
    "steam3.0-5388-lowlevel-battle.pcap": {
        "both": {"coverage": 100.0, "messages": 135},
        "ids": {10307: 1, 10305: 1, 10311: 1},
        "goldens": {10307: "msg_10307_lowlevel_3.0-5388.bin"},
        "note": "a full 3.0 battle cycle from a team of levels 6/15/20/1/1 — the low-level end of the "
                "P273 confound. Its SC_StageInto is 2,098 B against 4,326 B for the level-60 sample",
    },
    "retail-gacha.pcapng": {"both": {"coverage": 100.0, "messages": 403}, "ids": {10439: 1, 10440: 1},
                            "note": "gacha cumulative-info exchange; no SC_GachaAcquirement here — that is "
                                    "mica-pull.pcapng"},
    "steam3.0-5388-keys-equipped.pcap": {
        "both": {"coverage": 100.0, "messages": 137},
        "ids": {10307: 1},
        "goldens": {10307: "msg_10307_keys_3.0-5388.bin"},
        "note": "one level-3 doll carrying three common keys (92030/92031) — the sample that proved keys are "
                "equipment-driven and live in f30.f8 (P276)",
    },
    "steam3.0-5388-attachments-equipped.pcap": {
        "both": {"coverage": 100.0, "messages": 92},
        "ids": {10307: 1},
        "goldens": {10307: "msg_10307_attachments_3.0-5388.bin"},
        "note": "the same level-3 doll, keys removed and four weapon attachments added: f30.f9 fills 4/4 while "
                "f8 empties, and f44/47/53/55/57 stay absent (P277)",
    },
    "retail3.pcap": {"server": {"coverage": 100.0, "messages": 250, "encrypted": 137}},
    "dw.pcap": {"server": {"coverage": 100.0, "messages": 13}, "ids": {10307: 1},
                "note": "the 2.7 battle capture: one SC_StageInto, as P176 derived"},
    "steam3.0-5388-battle.pcap": {"both": {"coverage": 100.0, "messages": 65},
                                  "ids": {10307: 2, 10305: 2}},
    "steam3.0-5388-stage-result.pcap": {"both": {"coverage": 100.0, "messages": 44},
                                        "ids": {10312: 2}, "gzip_ids": {10312}},
    "steam3.0-5388-cafe-dorm.pcap": {"both": {"coverage": 100.0, "messages": 71},
                                     "ids": {12467: 8, 12468: 8},
                                     "note": "71 messages carry 73 packets; the old quick_scan reported "
                                             "the packet count as the message count"},
}

KEEPALIVE_IDS = {10105, 10106}


def cmd_verify(args) -> int:
    capture = args.capture
    if not os.path.isabs(capture) and not os.path.exists(capture):
        capture = os.path.join(os.path.dirname(GOLDEN_DIR), capture)
    if not os.path.exists(capture):
        print(f"REFUSED: no such capture: {args.capture}", file=sys.stderr)
        return EXIT_REFUSED
    name = os.path.basename(capture)
    expect = EXPECT.get(name)
    if expect is None:
        print(f"no expectations for {name} — run `decode` first, then add them here once confirmed")
        return EXIT_REFUSED

    analysis = analyse(capture, args.port)
    both = merged(analysis)
    srv_streams = [s for s in analysis["streams"] if s["direction"] == "server→client"]
    srv = {
        "coverage": (sum(s["decoded"] for s in srv_streams) / max(1, sum(s["bytes"] for s in srv_streams)) * 100)
        if srv_streams else 0.0,
        "messages": sum(len(s["messages"]) for s in srv_streams),
        "encrypted": sum(1 for s in srv_streams for m in s["messages"] if m["enc"]),
        "ids": sum((s["ids"] for s in srv_streams), collections.Counter()),
    }
    scopes = {"both": both, "server": srv}

    checks: list[tuple[str, bool, str]] = []
    for scope_name in ("both", "server"):
        for key, want in (expect.get(scope_name) or {}).items():
            base = {"coverage_min": "coverage", "messages_min": "messages"}.get(key, key)
            got = scopes[scope_name][base]
            if key == "coverage":
                ok = abs(got - want) < 0.05
                detail = f"got {got:.2f}%"
            elif key == "coverage_min":
                ok = got >= want
                detail = f"got {got:.2f}%"
            elif key == "messages_min":
                ok = got >= want
                detail = f"got {got}"
            elif key == "ids":
                ok = all(scopes[scope_name]["ids"].get(mid, 0) == n for mid, n in want.items())
                detail = ", ".join(f"{mid}×{scopes[scope_name]['ids'].get(mid, 0)}" for mid in want)
            else:
                ok = got == want
                detail = f"got {got}"
            checks.append((f"{scope_name}.{key}", ok, detail))
    if "lost_spans" in expect:
        checks.append((f"lost spans == {expect['lost_spans']}", len(both["holes"]) == expect["lost_spans"],
                       f"got {len(both['holes'])}"))
    if "lost_bytes" in expect:
        got = sum(length for _f, _o, length in both["holes"])
        checks.append((f"lost bytes == {expect['lost_bytes']}", got == expect["lost_bytes"], f"got {got}"))
    if "lost_at" in expect:
        offs = [o for _f, o, _n in both["holes"]]
        checks.append((f"lost at byte {expect['lost_at']:,}", expect["lost_at"] in offs,
                       f"got {offs}"))
    if "messages_min" in expect:
        checks.append((f"messages >= {expect['messages_min']}", both["messages"] >= expect["messages_min"],
                       f"got {both['messages']}"))
    if "coverage_min" in expect:
        checks.append((f"coverage >= {expect['coverage_min']}%", both["coverage"] >= expect["coverage_min"],
                       f"got {both['coverage']:.2f}%"))
    if "unparsed_spans" in expect:
        checks.append((f"unparsed spans == {expect['unparsed_spans']}",
                       len(both["parse_holes"]) == expect["unparsed_spans"],
                       f"got {len(both['parse_holes'])}"))
    for mid, n in (expect.get("ids") or {}).items():
        checks.append((f"id {mid} ×{n}", both["ids"].get(mid, 0) == n, f"got {both['ids'].get(mid, 0)}"))
    if "has_id" in expect:
        checks.append((f"id {expect['has_id']} present", expect["has_id"] in both["ids"],
                       f"got {both['ids'].get(expect['has_id'], 0)}"))
    for mid, want_hex in (expect.get("exact") or {}).items():
        want = bytes.fromhex(want_hex)
        found = [p for s in analysis["streams"] for msg in s["messages"]
                 for pm, p in msg["packets"] if pm == mid]
        checks.append((f"msg {mid} == {want_hex}", any(p == want for p in found),
                       f"{len(found)} payload(s), first {found[0].hex() if found else '-'}"))
    for mid, fname in (expect.get("goldens") or {}).items():
        want = open(os.path.join(GOLDEN_DIR, fname), "rb").read()
        found = [p for s in analysis["streams"] for msg in s["messages"]
                 for pm, p in msg["packets"] if pm == mid]
        checks.append((f"golden {fname}", any(p == want for p in found), f"{len(found)} candidate(s)"))
    for mid in (expect.get("gzip_ids") or set()):
        found = [p for s in analysis["streams"] for msg in s["messages"]
                 for pm, p in msg["packets"] if pm == mid]
        gz = sum(1 for p in found if compressed_blob(p))
        checks.append((f"id {mid} gzip magic", gz > 0, f"{gz}/{len(found)}"))

    print(f"verify {name} — {len(checks)} assertion(s) · coverage {both['coverage']:.2f}%")
    failed = 0
    for label, ok, detail in checks:
        print(f"[{'PASS' if ok else 'FAIL'}] {label:<34} {detail}")
        failed += 0 if ok else 1
    if not checks:
        print("no assertions ran — a bug in EXPECT, not a pass")
        return EXIT_REFUSED
    if expect.get("note"):
        print(f"note: {expect['note']}")
    print(f"{len(checks) - failed}/{len(checks)} assertions passed")
    return EXIT_OK if failed == 0 else EXIT_REFUSED


# --------------------------------------------------------------------------- main

def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="gf2cap", description="GF2 capture decoder with a coverage verdict")
    sub = ap.add_subparsers(dest="cmd", required=True)

    d = sub.add_parser("decode", help="decode a capture and print the coverage summary")
    d.add_argument("capture")
    d.add_argument("--port", type=int, help="game port (default: resolve from the capture)")
    d.add_argument("--out", help="write decoded payloads here (the only write path)")
    d.add_argument("--stream", choices=["both", "client→server", "server→client"], default="both")
    d.add_argument("--json", action="store_true")
    d.add_argument("--expect", action="append", metavar="ID:PATH",
                   help="assert a decoded payload equals a file, byte for byte")
    d.set_defaults(func=cmd_decode)

    i = sub.add_parser("ids", help="per-id message counts and largest payload")
    i.add_argument("capture")
    i.add_argument("--port", type=int)
    i.set_defaults(func=cmd_ids)

    s = sub.add_parser("streams", help="4-tuples, epochs, byte counts, holes")
    s.add_argument("capture")
    s.add_argument("--port", type=int)
    s.set_defaults(func=cmd_streams)

    du = sub.add_parser("dump", help="schema-aware field tree for one message id")
    du.add_argument("capture")
    du.add_argument("--id", type=int, help="message id to dump (default: every packet)")
    du.add_argument("--message", help="proto message name to decode against")
    du.add_argument("--depth", type=int, default=4, help="nesting depth (default 4)")
    du.add_argument("--raw", action="store_true",
                    help="descend into len-delimited blobs whose type declares no fields (heuristic; "
                         "printed as `raw descent`)")
    du.add_argument("--limit", type=int, default=3, help="how many payloads to print (default 3)")
    du.add_argument("--port", type=int)
    du.set_defaults(func=cmd_dump)

    v = sub.add_parser("verify", help="run the documented assertions for a fixture")
    v.add_argument("capture")
    v.add_argument("--port", type=int)
    v.set_defaults(func=cmd_verify)

    args = ap.parse_args(argv)
    try:
        return args.func(args)
    except SystemExit:
        raise
    except Exception as exc:  # noqa: BLE001 — a CLI must fail loudly, never silently
        # A bug of mine inside `verify` once produced an empty stdout and exit 2, which reads like
        # "no assertions ran" rather than "the tool broke". Print the traceback and name the file.
        import traceback
        traceback.print_exc()
        print(f"REFUSED: gf2cap failed on {getattr(args, 'capture', '?')} — {type(exc).__name__}: {exc}",
              file=sys.stderr)
        return EXIT_REFUSED


if __name__ == "__main__":
    sys.exit(main())
