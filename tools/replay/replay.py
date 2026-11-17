#!/usr/bin/env python3
"""replay - send a captured client request to the emulator and diff the reply against retail.

The problem it answers: for a given request we know what **retail** replied (it is in the capture) and
what **we** reply (only visible by playing the game and reading a screenshot). This tool closes that
loop headlessly:

    capture CS_X ──► our server (framed, authenticated) ──► our SC_X
                          compare byte-for-byte with the captured SC_X

Three layers, each usable on its own:

  list      what exchanges a capture contains (request id, reply id, sizes)
  extract   write the retail request/response payload pairs to disk as fixtures
  compare   diff two payloads - exact bytes, first divergence, and per-field
  live      log in through the SDK, frame the request, send it, capture our reply, compare
  verify    known-answer self-test (framing, pairing, comparison, extraction, and optionally live)

Framing (measured, docs/gf2_encryption_logic.md): the body is **plain protobuf**; only the 2-byte
big-endian body length is XOR-masked with `[encryptionByte, 0]`:

    [seq u16 LE][bodyLen u16 BE ^ enc][enc u8][ (rawMsgId u16 LE)(payloadLen u16 LE)(payload) ]...

Safety: `live` refuses to send anything except `CS_Sync` (idempotent, no state change) unless
`--allow-state-change` is passed. Replaying a mutating request against the live account is a real edit.

Exit codes: 0 success / match · 1 difference found · 2 refused or failed.
"""
from __future__ import annotations

import argparse
import gzip
import importlib.util
import json
import os
import socket
import ssl
import struct
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from typing import Any, Iterable

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
CAPTURES = os.path.join(REPO, "tools", "captures")
MSGID_CS = os.path.join(REPO, "ElmoSimulator.Common", "Protocol", "MsgId.cs")

SAFE_REQUESTS = {10105: "CS_Sync"}          # idempotent; used by `verify --live`
REPLY_TIMEOUT = 8.0
MAX_FRAME = 1 << 20


# --------------------------------------------------------------------------- sibling tools


def _load(alias: str, relative: str):
    """Import a sibling tool module by path (they are scripts, not a package)."""
    path = os.path.join(REPO, relative)
    if not os.path.exists(path):
        raise Refused(f"required sibling tool missing: {path}")
    spec = importlib.util.spec_from_file_location(f"replay_{alias}", path)
    if spec is None or spec.loader is None:
        raise Refused(f"cannot load {path}")
    mod = importlib.util.module_from_spec(spec)
    sys.modules[f"replay_{alias}"] = mod      # dataclasses need the module registered
    spec.loader.exec_module(mod)
    return mod


class Refused(Exception):
    pass


PROTO_FIELDS = os.path.join(REPO, "tools", "coverage", "proto-fields.txt")


def field_kinds() -> dict[str, dict[int, tuple[str, str]]]:
    """message -> {field number: (kind, type)} from the committed proto field index."""
    out: dict[str, dict[int, tuple[str, str]]] = {}
    if not os.path.exists(PROTO_FIELDS):
        return out
    with open(PROTO_FIELDS, encoding="utf-8") as fh:
        for line in fh:
            if not line.strip() or line.startswith("#"):
                continue
            parts = line.split()
            if len(parts) < 4:
                continue
            message, number, kind, typ = parts[0], parts[1], parts[2], parts[3]
            out.setdefault(message, {})[int(number)] = (kind, typ)
    return out


def reply_name(reply_id: int) -> str | None:
    """Enum member (`MsgScGuns`) -> proto message name (`SC_Guns`), which is what the field index uses."""
    _by_name, by_id = msgid_map()
    member = by_id.get(reply_id)
    if not member:
        return None
    if member.startswith("MsgSc"):
        return "SC_" + member[len("MsgSc"):]
    if member.startswith("MsgCs"):
        return "CS_" + member[len("MsgCs"):]
    return member


def gf2cap():
    return _load("gf2cap", "tools/gf2cap/gf2cap.py")


def ntrtables():
    return _load("ntrtables", "tools/ntrtables/ntrtables.py")


def msgid_map() -> tuple[dict[str, int], dict[int, str]]:
    cov = _load("coverage", "tools/coverage/coverage.py")
    members, _explicit = cov.parse_msgid(MSGID_CS)
    by_name = {n: v for v, n in members}
    by_id = {v: n for v, n in members}
    return by_name, by_id


def reply_id_for(request_id: int) -> int | None:
    """MsgCsX id -> MsgScX id, resolved through the enum (never assume id + 1)."""
    by_name, by_id = msgid_map()
    name = by_id.get(request_id)
    if not name or not name.startswith("MsgCs"):
        return None
    return by_name.get("MsgSc" + name[len("MsgCs"):])


# --------------------------------------------------------------------------- framing


@dataclass
class Frame:
    seq: int
    enc: int
    body_len: int
    packets: list[tuple[int, bytes]]
    raw: bytes = b""

    def payload(self, mid: int) -> bytes | None:
        for m, p in self.packets:
            if m == mid:
                return p
        return None

    @property
    def ids(self) -> list[int]:
        return [m for m, _ in self.packets]


def build_frame(seq: int, packets: Iterable[tuple[int, bytes]], enc: int = 0) -> bytes:
    body = bytearray()
    for mid, payload in packets:
        if not (0 <= mid <= 0xFFFF):
            raise Refused(f"message id {mid} does not fit in u16")
        if len(payload) > 0xFFFF:
            raise Refused(f"payload for id {mid} is {len(payload)} B; the 16-bit length field holds 65535")
        body += struct.pack("<HH", mid, len(payload)) + payload
    if len(body) > 0xFFFF:
        raise Refused(f"body of {len(body)} B exceeds the 16-bit length field")
    length = len(body)
    hi, lo = (length >> 8) & 0xFF, length & 0xFF
    if enc:
        hi ^= enc
    return struct.pack("<H", seq) + bytes((hi, lo, enc)) + bytes(body)


def parse_frame(buf: bytes, off: int = 0) -> tuple[Frame | None, int]:
    """Parse one main message at `off`. Returns (frame, next_offset); frame None if incomplete."""
    if off + 5 > len(buf):
        return None, off
    seq = struct.unpack_from("<H", buf, off)[0]
    hi, lo, enc = buf[off + 2], buf[off + 3], buf[off + 4]
    if enc:
        hi ^= enc
    body_len = (hi << 8) | lo
    end = off + 5 + body_len
    if end > len(buf):
        return None, off
    packets: list[tuple[int, bytes]] = []
    j = off + 5
    while j < end:
        if j + 4 > end:
            return None, off
        mid, plen = struct.unpack_from("<HH", buf, j)
        if j + 4 + plen > end:
            return None, off
        packets.append((mid, buf[j + 4:j + 4 + plen]))
        j += 4 + plen
    if j != end:
        return None, off
    return Frame(seq=seq, enc=enc, body_len=body_len, packets=packets, raw=buf[off:end]), end


def read_frames(sock: socket.socket, deadline: float) -> list[Frame]:
    """Read whatever arrives before `deadline` and parse as many complete frames as possible."""
    buf = bytearray()
    frames: list[Frame] = []
    while time.monotonic() < deadline:
        remaining = max(0.05, min(1.0, deadline - time.monotonic()))
        sock.settimeout(remaining)
        try:
            chunk = sock.recv(65535)
        except socket.timeout:
            continue
        except OSError as exc:
            raise Refused(f"read failed: {exc}")
        if not chunk:
            break
        buf += chunk
        while True:
            frame, nxt = parse_frame(bytes(buf))
            if frame is None:
                break
            frames.append(frame)
            del buf[:nxt]
            if len(frames) > 10_000:
                return frames
    return frames


# --------------------------------------------------------------------------- capture side


@dataclass
class Exchange:
    request_id: int
    reply_id: int | None
    request: bytes
    reply: bytes | None
    request_seq: int
    reply_seq: int | None
    request_name: str = ""
    reply_name: str = ""
    times: tuple[float | None, float | None] = (None, None)


def _packet_stream(analysis: dict) -> list[dict]:
    """Flatten every stream into time-ordered records: {ts, direction, mid, payload, seq}."""
    records: list[dict] = []
    for stream in analysis["streams"]:
        times = stream.get("times") or []
        for msg in stream["messages"]:
            ts = None
            for off, t in times:
                if off >= msg["offset"]:
                    ts = t
                    break
            for mid, payload in msg["packets"]:
                records.append({"ts": ts, "direction": stream["direction"], "mid": mid,
                                "payload": payload, "seq": msg["seq"]})
    records.sort(key=lambda r: (r["ts"] if r["ts"] is not None else 0.0))
    return records


def exchanges(capture: str) -> list[Exchange]:
    cap = gf2cap()
    analysis = cap.analyse(capture)
    if not analysis["streams"]:
        raise Refused(f"{capture}: no game-port streams found")
    records = _packet_stream(analysis)
    by_name, by_id = msgid_map()

    def opposite(direction: str) -> str:
        return "server→client" if direction.startswith("client") else "client→server"

    out: list[Exchange] = []
    consumed: set[int] = set()
    for i, rec in enumerate(records):
        mid = rec["mid"]
        rid = reply_id_for(mid)
        if rid is None:
            continue                                  # SC_ or unknown: not a request
        reply = None
        reply_seq = None
        reply_ts = None
        for j, cand in enumerate(records):
            if j <= i or j in consumed:
                continue
            if cand["mid"] != rid or cand["direction"] != opposite(rec["direction"]):
                continue
            consumed.add(j)
            reply, reply_seq, reply_ts = cand["payload"], cand["seq"], cand["ts"]
            break
        out.append(Exchange(request_id=mid, reply_id=rid, request=rec["payload"], reply=reply,
                            request_seq=rec["seq"], reply_seq=reply_seq,
                            request_name=by_id.get(mid, ""), reply_name=by_id.get(rid, ""),
                            times=(rec["ts"], reply_ts)))
    return out


# --------------------------------------------------------------------------- comparison


def unwrap(payload: bytes) -> tuple[bytes, str]:
    """Decompress a gzip payload if it is one; return (bytes_for_comparison, note).

    CS_StageResultNext / SC_StageResultNext are gzip-compressed on 3.0 (P269). Comparing the compressed
    bytes would report a difference for every single gzip stream, and a field diff of one is meaningless.
    """
    if len(payload) > 2 and payload[0] == 0x1F and payload[1] == 0x8B:
        try:
            return gzip.decompress(payload), f"gzip {len(payload)} B -> {len(gzip.decompress(payload))} B"
        except OSError:
            return payload, "gzip magic but not a valid stream"
    return payload, ""


def hexdump(data: bytes, limit: int = 48) -> str:
    return " ".join(f"{b:02x}" for b in data[:limit]) + (" …" if len(data) > limit else "")


def first_divergence(a: bytes, b: bytes) -> int | None:
    for i in range(min(len(a), len(b))):
        if a[i] != b[i]:
            return i
    return None if len(a) == len(b) else min(len(a), len(b))


def field_table(payload: bytes) -> dict[int, list[Any]]:
    """Top-level protobuf fields, repeats preserved. Empty dict if the payload does not parse."""
    try:
        table = ntrtables()
        fields = table.parse_fields(payload)
    except Exception:
        return {}
    out: dict[int, list[Any]] = {}
    for f in fields:
        if f.wire == table.WIRE_VARINT:
            value: Any = f.value
        else:
            kind, decoded = table.classify(f.value)
            value = decoded if kind in ("string", "packed_varint") else f"<{len(f.value)}B>"
        out.setdefault(f.number, []).append(value)
    return out


@dataclass
class EntryDiff:
    key: int | str
    retail_fields: int
    ours_fields: int
    sub_fields: list[int] = field(default_factory=list)


@dataclass
class GroupDiff:
    number: int
    key_field: int | None
    retail_count: int
    ours_count: int
    only_retail: list[Any] = field(default_factory=list)
    only_ours: list[Any] = field(default_factory=list)
    changed: list[EntryDiff] = field(default_factory=list)


@dataclass
class Comparison:
    match: bool
    retail_len: int
    ours_len: int
    divergence: int | None
    field_diffs: list[tuple[int, Any, Any]] = field(default_factory=list)
    groups: list[GroupDiff] = field(default_factory=list)
    note: str = ""

    def render(self, retail: bytes, ours: bytes, label: str = "") -> str:
        lines = []
        head = f"{label} " if label else ""
        if self.match:
            return f"{head}MATCH   {self.retail_len} B  {hexdump(retail, 32)}"
        lines.append(f"{head}DIFF    retail {self.retail_len} B, ours {self.ours_len} B")
        if self.divergence is not None:
            d = self.divergence
            lo = max(0, d - 8)
            lines.append(f"  first divergence at byte {d}")
            lines.append(f"    retail  …{hexdump(retail[lo:lo + 24])}")
            lines.append(f"    ours    …{hexdump(ours[lo:lo + 24])}")

        for number, a, b in self.field_diffs[:8]:
            lines.append(f"  f{number} scalar: retail {a!r}  vs  ours {b!r}")
        if len(self.field_diffs) > 8:
            lines.append(f"  … {len(self.field_diffs) - 8} more scalar difference(s)")

        for g in self.groups:
            key = f", keyed by f{g.key_field}" if g.key_field else ", unkeyed"
            lines.append(f"  f{g.number} repeated: retail {g.retail_count} vs ours {g.ours_count}{key}")
            if g.only_retail:
                lines.append(f"    only in retail: {g.only_retail[:12]}{' …' if len(g.only_retail) > 12 else ''}")
            if g.only_ours:
                lines.append(f"    only in ours:   {g.only_ours[:12]}{' …' if len(g.only_ours) > 12 else ''}")
            for e in g.changed[:8]:
                sub = f", differing sub-fields {e.sub_fields}" if e.sub_fields else ""
                lines.append(f"    [{e.key}] {e.retail_fields} field(s) -> {e.ours_fields} field(s){sub}")
            if len(g.changed) > 8:
                lines.append(f"    … {len(g.changed) - 8} more changed entr(ies)")

        if self.note:
            lines.append(f"  note: {self.note}")
        return "\n".join(lines)


def _nested_groups(payload: bytes) -> dict[int, list[list[Any]]]:
    """field number -> list of entries, each entry a list of (number, wire, value)."""
    table = ntrtables()
    out: dict[int, list[list[Any]]] = {}
    try:
        fields = table.parse_fields(payload)
    except Exception:
        return out
    for f in fields:
        if f.wire != table.WIRE_LEN:
            continue
        try:
            inner = table.parse_fields(f.value)
        except Exception:
            continue
        if not inner:
            continue
        out.setdefault(f.number, []).append([(g.number, g.wire, g.value) for g in inner])
    return out


def _key_stats(entries: list[list[Any]], number: int) -> tuple[float, bool]:
    """coverage of a single varint at `number`, and whether those values are unique within these entries."""
    vals = []
    for entry in entries:
        hits = [v for (n, w, v) in entry if n == number and w == 0]
        if len(hits) == 1:
            vals.append(hits[0])
    if not vals:
        return 0.0, False
    return len(vals) / len(entries), len(set(vals)) == len(vals)


def _pick_key(entries: Iterable[list[Any]], other: Iterable[list[Any]] | None = None) -> int | None:
    """The id field: a single varint present on a clear majority of entries and unique among them.

    Insisting on *every* entry made one malformed entry unkey the whole field, which silently collapsed
    18 entries into a single comparison - the failure mode this tool exists to avoid.
    """
    entries = list(entries)
    sides = [entries] + ([list(other)] if other is not None else [])
    if not entries:
        return None
    best: tuple[int, float] | None = None
    for number in range(1, 13):
        stats = [_key_stats(side, number) for side in sides if side]
        if not stats or not all(cov >= 0.8 and uniq for cov, uniq in stats):
            continue
        coverage = min(cov for cov, _ in stats)
        if best is None or coverage > best[1]:
            best = (number, coverage)
    return best[0] if best else None


def _entry_key(entry: list[Any], key_field: int | None) -> Any:
    if key_field is None:
        return f"#{len(entry)}"
    for (n, w, v) in entry:
        if n == key_field and w == 0:
            return v
    return f"no-f{key_field}"


def _entry_sub_diff(a: list[Any], b: list[Any]) -> list[int]:
    da: dict[int, list[Any]] = {}
    db: dict[int, list[Any]] = {}
    for (n, _, v) in a:
        da.setdefault(n, []).append(v)
    for (n, _, v) in b:
        db.setdefault(n, []).append(v)
    return sorted(n for n in set(da) | set(db) if da.get(n) != db.get(n))


def compare(retail: bytes, ours: bytes) -> Comparison:
    note_parts: list[str] = []
    retail_raw, ours_raw = retail, ours
    retail, note_a = unwrap(retail)
    ours, note_b = unwrap(ours)
    if note_a:
        note_parts.append(f"retail {note_a}")
    if note_b:
        note_parts.append(f"ours {note_b}")
    div = first_divergence(retail, ours)
    fa, fb = field_table(retail), field_table(ours)
    scalars: list[tuple[int, Any, Any]] = []
    for number in sorted(set(fa) | set(fb)):
        a, b = fa.get(number), fb.get(number)
        if a != b and not (number in fa and number in fb and _is_nested_placeholder(a) and _is_nested_placeholder(b)):
            scalars.append((number, a, b))

    groups: list[GroupDiff] = []
    ga, gb = _nested_groups(retail), _nested_groups(ours)
    for number in sorted(set(ga) & set(gb)):
        ea, eb = ga[number], gb[number]
        key_field = _pick_key(ea, eb)
        ka = {_entry_key(e, key_field): e for e in ea}
        kb = {_entry_key(e, key_field): e for e in eb}
        g = GroupDiff(number=number, key_field=key_field, retail_count=len(ea), ours_count=len(eb))
        g.only_retail = [k for k in ka if k not in kb]
        g.only_ours = [k for k in kb if k not in ka]
        for k in ka:
            if k in kb and ka[k] != kb[k]:
                g.changed.append(EntryDiff(key=k, retail_fields=len(ka[k]),
                                           ours_fields=len(kb[k]),
                                           sub_fields=_entry_sub_diff(ka[k], kb[k])))
        if g.only_retail or g.only_ours or g.changed:
            groups.append(g)

    note = "; ".join(note_parts)
    if not fa and retail:
        note = (note + "; " if note else "") + "retail payload did not parse as protobuf - byte comparison only"
    return Comparison(match=(div is None and not scalars and not groups), retail_len=len(retail),
                      ours_len=len(ours), divergence=div, field_diffs=scalars, groups=groups, note=note)


# --------------------------------------------------------------------------- shape mode


@dataclass
class ShapeDiff:
    path: str
    detail: str


def signatures(payload: bytes, depth: int = 3, message: str | None = None) -> set[str]:
    """Structural signature set, proto-aware when `message` is given.

    With a message name the comparison only sees what the client can parse: fields absent from the schema
    are ignored (retail sends legacy `Gun.f9`/`Gun.f12` that the client's own `Gun` does not declare), and a
    field declared `bytes` is opaque, never recursed into (SC_ClientDataGet's `data` is arbitrary content).
    """
    kinds = field_kinds().get(message, {}) if message else {}
    return _signatures(payload, depth, message, kinds)


def _signatures(payload: bytes, depth: int, message: str | None,
                kinds: dict[int, tuple[str, str]]) -> set[str]:
    """Order-independent structural signature set for a protobuf payload.

    Each field contributes one token: `f7:i` (varint), `f7:s` (string), `f7:p` (packed varint),
    `f7:b` (opaque bytes) or `f7:m{...}` (nested message, recursively). Repeated fields contribute the
    **set** of their items' signatures, so eleven items in a different order are the same shape, and an
    item that has an extra sub-field is not.

    Values, string contents, blob contents and repeat counts are deliberately excluded: two accounts hold
    different data, which is not a protocol difference.
    """
    table = ntrtables()
    try:
        fields = table.parse_fields(payload)
    except Exception:
        return {"<unparsed>"}
    out: set[str] = set()
    for f in fields:
        declared = kinds.get(f.number) if kinds else None
        if kinds and declared is None:
            continue                                   # not in the client's schema: invisible, ignore
        if f.wire == table.WIRE_VARINT:
            out.add(f"f{f.number}:i")
            continue
        if f.wire in (1, 5):
            out.add(f"f{f.number}:x")
            continue
        if declared is not None:
            kind, typ = declared
            if kind == "b":
                out.add(f"f{f.number}:b")              # opaque by declaration
                continue
            if kind == "s":
                out.add(f"f{f.number}:s")
                continue
            if kind == "map":
                out.add(f"f{f.number}:map")
                continue
            if kind == "m" and depth > 0:
                inner = _signatures(f.value, depth - 1, typ, field_kinds().get(typ, {}))
                out.add(f"f{f.number}:m{{{','.join(sorted(inner))}}}")
                continue
            if kind == "i":
                out.add(f"f{f.number}:i")
                continue
        guess, _decoded = table.classify(f.value)
        if guess == "nested" and depth > 0:
            out.add(f"f{f.number}:m{{{','.join(sorted(_signatures(f.value, depth - 1, None, {})))}}}")
        elif guess == "packed_varint":
            out.add(f"f{f.number}:p")
        elif guess == "string":
            out.add(f"f{f.number}:s")
        else:
            out.add(f"f{f.number}:b")
    return out


def compare_shape(retail: bytes, ours: bytes, depth: int = 3,
                  message: str | None = None) -> tuple[bool, list[ShapeDiff], str, str]:
    retail, _ = unwrap(retail)
    ours, _ = unwrap(ours)
    a, b = signatures(retail, depth, message), signatures(ours, depth, message)
    diffs: list[ShapeDiff] = []
    for sig in sorted(a - b):
        diffs.append(ShapeDiff(_split_sig(sig)[0], f"only in retail: {_trim(sig)}"))
    for sig in sorted(b - a):
        diffs.append(ShapeDiff(_split_sig(sig)[0], f"only in ours:   {_trim(sig)}"))
    summary_a = f"{len(a)} signature(s): {_trim(', '.join(sorted(a)))}"
    summary_b = f"{len(b)} signature(s): {_trim(', '.join(sorted(b)))}"
    return (not diffs), diffs, summary_a, summary_b


def _split_sig(sig: str) -> tuple[str, str]:
    head, _, rest = sig.partition(":")
    return head, rest


def _trim(text: str, limit: int = 150) -> str:
    return text if len(text) <= limit else text[:limit] + " …"


def render_shape(same: bool, diffs: list[ShapeDiff], retail_summary: str, ours_summary: str) -> str:
    lines = [("SHAPE MATCH   " if same else "SHAPE DIFF    ") + f"{len(diffs)} structural difference(s)"]
    lines.append(f"  retail  {retail_summary}")
    lines.append(f"  ours    {ours_summary}")
    for d in diffs[:12]:
        lines.append(f"  {d.path}: {d.detail}")
    if len(diffs) > 12:
        lines.append(f"  … {len(diffs) - 12} more structural difference(s)")
    return "\n".join(lines)


def _is_nested_placeholder(values: list[Any] | None) -> bool:
    """True when every value is an opaque `<NNB>` blob, i.e. the field is nested and handled by groups."""
    return bool(values) and all(isinstance(v, str) and v.startswith("<") and v.endswith("B>") for v in values)


# --------------------------------------------------------------------------- live side


def sdk_login(base_url: str, timeout: float = 10.0) -> str:
    """POST /passport/mail_login (no body; the server owns the credentials) -> access_token."""
    url = base_url.rstrip("/") + "/passport/mail_login"
    ctx = ssl.create_default_context()
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE          # the emulator's cert is machine-local and self-issued
    req = urllib.request.Request(url, data=b"", method="POST")
    try:
        with urllib.request.urlopen(req, timeout=timeout, context=ctx) as resp:
            body = resp.read()
    except urllib.error.URLError as exc:
        raise Refused(f"SDK login failed ({url}): {exc}")
    try:
        doc = json.loads(body)
    except json.JSONDecodeError:
        raise Refused(f"SDK login returned non-JSON ({len(body)} B): {body[:120]!r}")
    token = (doc.get("data") or {}).get("access_token") or doc.get("access_token")
    if not token:
        raise Refused(f"SDK login returned no access_token: {json.dumps(doc)[:200]}")
    return token


def frame_packets(frames: list[Frame]) -> list[tuple[int, bytes]]:
    out: list[tuple[int, bytes]] = []
    for f in frames:
        out.extend(f.packets)
    return out


class Session:
    """One login, many requests. Framing and reads are shared with `live`."""

    def __init__(self, host: str, port: int, token: str, open_id: str = "",
                 timeout: float = REPLY_TIMEOUT, verbose: bool = False):
        self.host, self.port, self.token = host, port, token
        self.open_id, self.timeout, self.verbose = open_id, timeout, verbose
        self.seq = 0
        self.sock: socket.socket | None = None

    def __enter__(self) -> "Session":
        try:
            self.sock = socket.create_connection((self.host, self.port), timeout=self.timeout)
        except OSError as exc:
            raise Refused(f"cannot connect to the game server {self.host}:{self.port}: {exc}")
        self.login()
        return self

    def __exit__(self, *exc_info) -> None:
        if self.sock is not None:
            try:
                self.sock.close()
            except OSError:
                pass
            self.sock = None

    def _next_seq(self) -> int:
        self.seq = (self.seq % 0xFFFE) + 1
        return self.seq

    def _send(self, packets: list[tuple[int, bytes]]) -> None:
        if self.sock is None:
            raise Refused("session is not connected")
        self.sock.sendall(build_frame(self._next_seq(), packets))

    def login(self) -> bytes:
        payload = b""
        if self.open_id:
            payload += b"\x0a" + _varint_bytes(len(self.open_id)) + self.open_id.encode()
        if self.token:
            payload += b"\x12" + _varint_bytes(len(self.token)) + self.token.encode()
        self._send([(10001, payload)])
        frames = read_frames(self.sock, time.monotonic() + self.timeout)
        if self.verbose:
            print(f"  login: {len(frames)} frame(s), ids {[f.ids for f in frames][:6]}")
        for f in frames:
            got = f.payload(10002)
            if got is not None:
                return got
        raise Refused("no SC_Login (10002) after CS_Login - is the token valid and the account present?")

    def request(self, mid: int, payload: bytes) -> dict:
        reply_id = reply_id_for(mid)
        if reply_id is None:
            raise Refused(f"{mid}: not a known CS_ id (no paired SC_ in the enum)")
        self._send([(mid, payload)])
        frames = read_frames(self.sock, time.monotonic() + self.timeout)
        if self.verbose:
            print(f"  {mid} -> {len(frames)} frame(s), ids {[f.ids for f in frames][:6]}")
        for f in frames:
            got = f.payload(reply_id)
            if got is not None:
                return {"reply_id": reply_id, "payload": got, "frames": [f.ids for f in frames]}
        return {"reply_id": reply_id, "payload": None, "frames": [f.ids for f in frames]}


def live_send(host: str, port: int, token: str, open_id: str, mid: int, payload: bytes,
              timeout: float = REPLY_TIMEOUT, verbose: bool = False) -> dict:
    """Log in, send one framed request, return our reply payload for the paired id."""
    reply_id = reply_id_for(mid)
    if reply_id is None:
        raise Refused(f"{mid}: not a known CS_ id (no paired SC_ in the enum)")
    try:
        sock = socket.create_connection((host, port), timeout=timeout)
    except OSError as exc:
        raise Refused(f"cannot connect to the game server {host}:{port}: {exc}")
    with sock:
        login_payload = b"\x0a" + bytes([len(open_id)]) + open_id.encode() if open_id else b""
        if token:
            login_payload += b"\x12" + _varint_bytes(len(token)) + token.encode()
        sock.sendall(build_frame(1, [(10001, login_payload)]))
        deadline = time.monotonic() + timeout
        frames = read_frames(sock, deadline)
        if verbose:
            got = [f.ids for f in frames]
            print(f"  login: {len(frames)} frame(s), ids {got[:6]}{' …' if len(got) > 6 else ''}")
        login_reply = None
        for f in frames:
            if 10002 in f.ids:
                login_reply = f.payload(10002)
                break
        if login_reply is None:
            raise Refused("no SC_Login (10002) after CS_Login - is the token valid and the account present?")

        sock.sendall(build_frame(2, [(mid, payload)]))
        deadline = time.monotonic() + timeout
        frames = read_frames(sock, deadline)
        if verbose:
            print(f"  request {mid}: {len(frames)} frame(s), ids {[f.ids for f in frames][:6]}")
        for f in frames:
            got = f.payload(reply_id)
            if got is not None:
                return {"reply_id": reply_id, "payload": got, "frames": [f.ids for f in frames]}
    return {"reply_id": reply_id, "payload": None, "frames": [f.ids for f in frames]}


def _varint_bytes(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        out.append(b | (0x80 if value else 0))
        if not value:
            return bytes(out)


# --------------------------------------------------------------------------- commands


def cmd_list(args) -> int:
    ex = exchanges(args.capture)
    if not ex:
        print("no request/response exchanges found")
        return 1
    print(f"{len(ex)} exchange(s) in {os.path.basename(args.capture)}\n")
    print(f"{'req id':>7}  {'request':<34} {'reply':>7} {'req B':>6} {'resp B':>7}  pairs")
    grouped: dict[int, list[Exchange]] = {}
    for e in ex:
        grouped.setdefault(e.request_id, []).append(e)
    for mid in sorted(grouped):
        rows = grouped[mid]
        first = rows[0]
        answered = sum(1 for r in rows if r.reply is not None)
        req_b = max(len(r.request) for r in rows)
        resp_b = max((len(r.reply) for r in rows if r.reply is not None), default=0)
        print(f"{mid:>7}  {first.request_name or '?':<34} {first.reply_id or 0:>7} {req_b:>6} {resp_b:>7}  "
              f"{answered}/{len(rows)}")
    return 0


def cmd_extract(args) -> int:
    ex = exchanges(args.capture)
    if args.id is not None:
        ex = [e for e in ex if e.request_id == args.id]
    ex = [e for e in ex if e.reply is not None]
    if not ex:
        raise Refused("nothing to extract (no answered exchange matched)")
    os.makedirs(args.out, exist_ok=True)
    index: list[dict] = []
    for e in ex:
        stem = f"{e.request_id}-{e.request_seq:04d}"
        req_path = os.path.join(args.out, f"{stem}-req.bin")
        resp_path = os.path.join(args.out, f"{stem}-resp.bin")
        with open(req_path, "wb") as fh:
            fh.write(e.request)
        with open(resp_path, "wb") as fh:
            fh.write(e.reply or b"")
        index.append({
            "request_id": e.request_id, "request_name": e.request_name,
            "reply_id": e.reply_id, "reply_name": e.reply_name,
            "request": os.path.basename(req_path), "reply": os.path.basename(resp_path),
            "request_len": len(e.request), "reply_len": len(e.reply or b""),
            "request_seq": e.request_seq, "reply_seq": e.reply_seq,
            "ts": e.times[0],
        })
    with open(os.path.join(args.out, "pairs.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump({"capture": os.path.abspath(args.capture), "pairs": index}, fh, indent=2)
        fh.write("\n")
    print(f"wrote {len(index)} pair(s) to {args.out}")
    return 0


def render_shape(same: bool, diffs: list[ShapeDiff], retail_summary: str, ours_summary: str) -> str:
    lines = [("SHAPE MATCH   " if same else "SHAPE DIFF    ") + f"{len(diffs)} structural difference(s)"]
    lines.append(f"  retail  {retail_summary[:150]}")
    lines.append(f"  ours    {ours_summary[:150]}")
    for d in diffs[:12]:
        lines.append(f"  {d.path}: {d.detail}")
    if len(diffs) > 12:
        lines.append(f"  … {len(diffs) - 12} more structural difference(s)")
    return "\n".join(lines)


def cmd_compare(args) -> int:
    a = _read_bin(args.retail)
    b = _read_bin(args.ours)
    label = f"{os.path.basename(args.retail)} vs {os.path.basename(args.ours)}"
    same, diffs, sa, sb = compare_shape(a, b)
    if args.shape:
        print(render_shape(same, diffs, sa, sb))
        if args.json:
            print(json.dumps({"shape_match": same, "diffs": [(d.path, d.detail) for d in diffs],
                              "retail_shape": sa, "ours_shape": sb}, indent=2))
        return 0 if same else 1
    cmp = compare(a, b)
    print(cmp.render(a, b, label=label))
    print()
    print(render_shape(same, diffs, sa, sb))
    if args.json:
        print(json.dumps({"match": cmp.match, "retail_len": cmp.retail_len, "ours_len": cmp.ours_len,
                          "divergence": cmp.divergence,
                          "field_diffs": [(n, str(x), str(y)) for n, x, y in cmp.field_diffs]}, indent=2))
    return 0 if cmp.match else 1


def _read_bin(path: str) -> bytes:
    if not os.path.exists(path):
        raise Refused(f"no such payload: {path}")
    with open(path, "rb") as fh:
        return fh.read()


def cmd_script(args) -> int:
    """Replay a capture's request sequence on one connection, comparing each reply's shape."""
    ex = [e for e in exchanges(args.capture) if e.reply is not None]
    if args.ids:
        wanted = {int(x) for x in args.ids.split(",") if x.strip()}
        ex = [e for e in ex if e.request_id in wanted]
    if not ex:
        raise Refused("no answered exchanges matched")
    if args.max:
        ex = ex[: args.max]

    safe = [e for e in ex if e.request_id in SAFE_REQUESTS]
    unsafe = [e for e in ex if e.request_id not in SAFE_REQUESTS]
    send = ex if args.allow_state_change else safe
    if not send:
        print(f"nothing to send: {len(unsafe)} request(s) would change state "
              f"(re-run with --allow-state-change); only {sorted(SAFE_REQUESTS)} are sent by default")
        return 2

    token = args.token or sdk_login(args.sdk)
    print(f"replaying {len(send)} request(s)"
          + (f", skipping {len(unsafe)} state-changing" if not args.allow_state_change else "")
          + f" against {args.host}:{args.port}\n")
    print(f"{'#':>3} {'req':>6} {'name':<30} {'got':>6} {'shape':>7} {'bytes':>7}")
    rows = []
    with Session(args.host, args.port, token, args.open_id, args.timeout, args.verbose) as sess:
        for i, e in enumerate(send, 1):
            result = sess.request(e.request_id, e.request)
            ours = result["payload"]
            returned_id = result["reply_id"]
            if ours is None:
                rows.append((i, e, "no-reply", "-", "-"))
                print(f"{i:>3} {e.request_id:>6} {e.request_name:<30} {'-':>6} {'-':>7} {'-':>7}")
                continue
            shape_ok = compare_shape(e.reply, ours, message=reply_name(returned_id))[0]
            bytes_ok = compare(e.reply, ours).match
            rows.append((i, e, "ok", "match" if shape_ok else "diff",
                         "match" if bytes_ok else "diff"))
            print(f"{i:>3} {e.request_id:>6} {e.request_name:<30} {len(ours):>6} "
                  f"{('match' if shape_ok else 'diff'):>7} {('match' if bytes_ok else 'diff'):>7}")

    no_reply = [r for r in rows if r[2] == "no-reply"]
    shape_diff = [r for r in rows if r[3] == "diff"]
    print(f"\n{len(rows) - len(no_reply)}/{len(rows)} answered | "
          f"{len(rows) - len(no_reply) - len(shape_diff)} with retail's shape | "
          f"{len(shape_diff)} shape difference(s) | {len(no_reply)} unanswered")
    if no_reply:
        print("unanswered: " + ", ".join(f"{r[1].request_name or r[1].request_id}" for r in no_reply[:12]))
    return 0 if not no_reply and not shape_diff else 1


def cmd_live(args) -> int:
    if args.id not in SAFE_REQUESTS and not args.allow_state_change:
        raise Refused(f"{args.id} can change account state; re-run with --allow-state-change if that is intended "
                      f"(only {sorted(SAFE_REQUESTS)} are sent without it)")
    ex = exchanges(args.capture)
    rows = [e for e in ex if e.request_id == args.id]
    if not rows:
        raise Refused(f"id {args.id} not present in {args.capture}")
    if not (0 <= args.index < len(rows)):
        raise Refused(f"--index {args.index} out of range: {len(rows)} occurrence(s) of {args.id}")
    pick = rows[args.index]
    if pick.reply is None:
        raise Refused(f"the capture has no reply for {args.id} seq {pick.request_seq}")
    token = args.token or sdk_login(args.sdk)
    open_id = args.open_id
    if not open_id and pick.request_id == 10001:
        open_id = _login_open_id(pick.request)
    print(f"replaying {pick.request_name or pick.request_id} (id {pick.request_id}, "
          f"{len(pick.request)} B) against {args.host}:{args.port}")
    result = live_send(args.host, args.port, token, open_id, pick.request_id, pick.request,
                       timeout=args.timeout, verbose=args.verbose)
    ours = result["payload"]
    if ours is None:
        print(f"NO REPLY   our server sent no {result['reply_id']} within {args.timeout}s")
        print(f"  frames seen: {result['frames']}")
        return 1
    same_shape, shape_diffs, sa, sb = compare_shape(pick.reply, ours, message=reply_name(result["reply_id"]))
    if args.shape:
        print(render_shape(same_shape, shape_diffs, sa, sb))
        return 0 if same_shape else 1
    cmp = compare(pick.reply, ours)
    print(cmp.render(pick.reply, ours, label=f"{pick.reply_name or result['reply_id']}"))
    print()
    print(render_shape(same_shape, shape_diffs, sa, sb))
    return 0 if cmp.match else 1


def _login_open_id(payload: bytes) -> str:
    """Pull field 1 (open_id) out of a captured CS_Login."""
    try:
        table = ntrtables()
        for f in table.parse_fields(payload):
            if f.number == 1 and f.wire == table.WIRE_LEN:
                return f.value.decode("utf-8", "replace")
    except Exception:
        pass
    return ""


# --------------------------------------------------------------------------- self-test


def verify(live: bool = False, verbose: bool = True) -> int:
    cases: list[tuple[str, bool, str]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        cases.append((name, ok, detail))
        if verbose:
            print(f"  {'PASS' if ok else 'FAIL'}  {name}{'  - ' + detail if detail else ''}")

    # 1-6: framing, against the documented formula
    frame = build_frame(7, [(10105, b"")], enc=0)
    check("frame header is 5 bytes + body", len(frame) == 5 + 4, f"{len(frame)} B")
    check("seq is little-endian", frame[:2] == b"\x07\x00", frame[:2].hex())
    check("length is big-endian when enc = 0", frame[2:4] == b"\x00\x04", frame[2:4].hex())
    parsed, nxt = parse_frame(frame)
    check("parse_frame round-trips", parsed is not None and parsed.seq == 7 and parsed.ids == [10105]
          and nxt == len(frame), f"next={nxt}")
    check("empty payload survives the round-trip", parsed is not None and parsed.payload(10105) == b"")

    masked = build_frame(9, [(10105, b"")], enc=0x09)
    check("enc masks the high length byte", masked[2] == (0x00 ^ 0x09), masked[2:5].hex())
    reparsed, _ = parse_frame(masked)
    check("masked frame parses back", reparsed is not None and reparsed.body_len == 4 and reparsed.enc == 9)
    big = build_frame(1, [(10306, b"x" * 300)], enc=(300 >> 8))
    check("multi-byte body is consistent (enc == len >> 8)",
          parse_frame(big)[0] is not None and big[4] == (304 >> 8), f"enc={big[4]}")
    truncated, _ = parse_frame(frame[:-2])
    check("truncated frame is refused, not guessed", truncated is None)
    try:
        build_frame(1, [(1, b"x" * 70_000)])
        check("oversized body refused", False, "build_frame accepted 70 KB")
    except Refused:
        check("oversized body refused", True)

    # 7-9: id pairing through the enum
    check("CS_Login pairs with SC_Login", reply_id_for(10001) == 10002, str(reply_id_for(10001)))
    check("CS_StageInto pairs with SC_StageInto", reply_id_for(10306) == 10307, str(reply_id_for(10306)))
    check("an SC_ id has no reply", reply_id_for(10002) is None)

    # 10-13: comparison
    same = compare(b"\x08\x01", b"\x08\x01")
    check("identical payloads match", same.match and same.divergence is None)
    diff = compare(b"\x08\x01", b"\x08\x02")
    check("changed varint is a field difference",
          (not diff.match) and bool(diff.field_diffs) and diff.field_diffs[0][0] == 1, str(diff.field_diffs))
    longer = compare(b"\x08\x01", b"\x08\x01\x10\x05")
    check("extra field is reported", not longer.match and any(n == 2 for n, _, _ in longer.field_diffs),
          str(longer.field_diffs))
    shorter = compare(b"\x08\x01\x10\x05", b"\x08\x01")
    check("missing field is reported", not shorter.match and shorter.divergence == 2,
          str(shorter.divergence))

    # keyed nested comparison: two entries, one changed sub-field
    entry_a = b"\x08\x0a\x12\x02\x08\x01"          # f1=10, f2={f1:1}
    entry_b = b"\x08\x0a\x12\x02\x08\x02"          # f1=10, f2={f1:2}
    other = b"\x08\x0b\x12\x02\x08\x01"            # f1=11, f2={f1:1}
    payload_a = b"\x0a" + bytes([len(entry_a)]) + entry_a + b"\x0a" + bytes([len(other)]) + other
    payload_b = b"\x0a" + bytes([len(entry_b)]) + entry_b + b"\x0a" + bytes([len(other)]) + other
    keyed = compare(payload_a, payload_b)
    check("repeated field keyed by its id", bool(keyed.groups) and keyed.groups[0].key_field == 1,
          f"groups={len(keyed.groups)}")
    check("only the changed entry is reported",
          bool(keyed.groups) and [e.key for e in keyed.groups[0].changed] == [10],
          str([e.key for e in keyed.groups[0].changed]) if keyed.groups else "none")
    check("changed entry names its sub-field",
          bool(keyed.groups) and keyed.groups[0].changed[0].sub_fields == [2],
          str(keyed.groups[0].changed[0].sub_fields) if keyed.groups else "none")

    # shape mode: signature sets, order-independent, values ignored
    s_same, s_diffs, _, _ = compare_shape(b"\x08\x01", b"\x08\x02")
    check("shape ignores a value change", s_same and not s_diffs, str([d.detail for d in s_diffs]))
    s_kind, k_diffs, _, _ = compare_shape(b"\x08\x01", b"\x0a\x01A")
    check("shape sees a varint -> string change",
          not s_kind and bool(k_diffs), k_diffs[0].detail if k_diffs else "")
    s_missing, m_diffs, _, _ = compare_shape(b"\x08\x01\x10\x05", b"\x08\x01")
    check("shape sees a missing field", not s_missing and m_diffs[0].path == "f2",
          m_diffs[0].path if m_diffs else "")
    rep_a = b"\x0a\x02\x08\x01\x0a\x02\x08\x02"
    check("repeat count is not a shape difference", compare_shape(rep_a, b"\x0a\x02\x08\x01")[0])
    reordered = b"\x0a\x02\x08\x02\x0a\x02\x08\x01"
    check("item order is not a shape difference", compare_shape(rep_a, reordered)[0])
    var_item = b"\x0a\x02\x08\x01\x0a\x02\x08\x02\x0a\x04\x08\x03\x10\x01"
    s_var, v_diffs, _, _ = compare_shape(rep_a, var_item)
    check("a differently-shaped repeated item is a difference",
          (not s_var) and any("f1:m{f1:i,f2:i}" in d.detail for d in v_diffs),
          str([d.detail for d in v_diffs]))
    nest_a = b"\x12\x04\x08\x01\x10\x02"
    nest_b = b"\x12\x02\x08\x01"
    check("nesting is compared recursively", not compare_shape(nest_a, nest_b)[0])
    check("identical payloads share a signature",
          signatures(nest_a) == signatures(nest_a) and len(signatures(nest_a)) == 1,
          str(signatures(nest_a)))

    # gzip: same content compresses differently and still matches
    import gzip as _gz
    plain = b"\x08\x01\x12\x03abc"
    gz_a = _gz.compress(plain, 1)
    gz_b = _gz.compress(plain, 9)
    check("gzip payloads are unwrapped before comparison", compare(gz_a, gz_b).match,
          "compressed at level 1 vs 9")
    check("gzip note is reported", "gzip" in compare(gz_a, plain).note)
    check("gzip shape is the payload's shape", compare_shape(gz_a, plain)[0])
    bad = b"\x1f\x8b" + b"not-a-stream"
    check("invalid gzip is passed through, not crashed", unwrap(bad)[1].startswith("gzip magic"))

    # 14-17: extraction from a committed capture
    battle = os.path.join(CAPTURES, "steam3.0-5388-battle.pcap")
    if os.path.exists(battle):
        try:
            ex = exchanges(battle)
            check("capture yields exchanges", len(ex) >= 15, f"{len(ex)}")
            sync = [e for e in ex if e.request_id == 10105]
            check("CS_Sync is answered in the capture",
                  bool(sync) and all(e.reply is not None and len(e.reply) == 8 for e in sync),
                  f"{len(sync)} pair(s), reply lens {[len(e.reply or b'') for e in sync]}")
            stage = [e for e in ex if e.request_id == 10306 and e.reply is not None]
            check("CS_StageInto paired with a reply",
                  bool(stage) and len(stage[0].reply or b"") > 1000,
                  f"{len(stage)} pair(s), reply {len(stage[0].reply or b'') if stage else 0} B")
            check("request and reply differ", bool(stage) and stage[0].request != stage[0].reply)
        except Refused as exc:
            check("capture extractable", False, str(exc))
    else:
        check("battle capture present", False, battle)

    steam9 = os.path.join(CAPTURES, "steam9.pcap")
    if os.path.exists(steam9):
        try:
            idx = [e for e in exchanges(steam9) if e.request_id == 10130 and e.reply is not None]
            check("steam9 carries CS_Index with a reply", bool(idx), f"{len(idx)} pair(s)")
            check("SC_Index retail reply is 14,442 B",
                  bool(idx) and len(idx[0].reply or b"") == 14442,
                  f"{len(idx[0].reply or b'') if idx else 0} B")
            check("CS_Index request is empty",
                  bool(idx) and idx[0].request == b"", f"{len(idx[0].request) if idx else '-'} B")
        except Refused as exc:
            check("steam9 extractable", False, str(exc))
    else:
        check("steam9 present", False, steam9)

    # 18: live round-trip (opt-in)
    if live:
        try:
            token = sdk_login("https://127.0.0.1")
            check("SDK login issues a token", len(token) > 10, f"{len(token)} chars")
            result = live_send("127.0.0.1", 7001, token, "", 10105, b"")
            check("CS_Sync answered with SC_Sync", result["payload"] is not None,
                  f"frames {result['frames']}")
            if result["payload"] is not None:
                check("SC_Sync carries a timestamp field", 1 in field_table(result["payload"]),
                      str(field_table(result["payload"])))
        except Refused as exc:
            check("live round-trip", False, str(exc))

    failed = [c for c in cases if not c[1]]
    print(f"\n{len(cases) - len(failed)}/{len(cases)} checks passed")
    return 0 if not failed else 2


# --------------------------------------------------------------------------- cli


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="replay", description="replay captured requests against the emulator")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("list", help="exchanges in a capture")
    p.add_argument("capture")
    p.set_defaults(func=cmd_list)

    p = sub.add_parser("extract", help="write request/response payload pairs to disk")
    p.add_argument("capture")
    p.add_argument("--id", type=int)
    p.add_argument("--out", required=True)
    p.set_defaults(func=cmd_extract)

    p = sub.add_parser("compare", help="diff two payloads")
    p.add_argument("retail")
    p.add_argument("ours")
    p.add_argument("--json", action="store_true")
    p.add_argument("--shape", action="store_true", help="compare structure only, ignoring values")
    p.set_defaults(func=cmd_compare)

    p = sub.add_parser("script", help="replay a capture's request sequence on one connection")
    p.add_argument("capture")
    p.add_argument("--ids", help="comma-separated request ids to include")
    p.add_argument("--max", type=int, default=0)
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=7001)
    p.add_argument("--sdk", default="https://127.0.0.1")
    p.add_argument("--token")
    p.add_argument("--open-id", default="")
    p.add_argument("--timeout", type=float, default=REPLY_TIMEOUT)
    p.add_argument("--allow-state-change", action="store_true")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_script)

    p = sub.add_parser("live", help="send a captured request to the running server and compare")
    p.add_argument("capture")
    p.add_argument("--id", type=int, required=True)
    p.add_argument("--index", type=int, default=0, help="which occurrence to use (default 0)")
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=7001)
    p.add_argument("--sdk", default="https://127.0.0.1")
    p.add_argument("--token", help="use this access token instead of a fresh SDK login")
    p.add_argument("--open-id", default="")
    p.add_argument("--timeout", type=float, default=REPLY_TIMEOUT)
    p.add_argument("--allow-state-change", action="store_true")
    p.add_argument("--shape", action="store_true", help="judge by structure only, ignoring values")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_live)

    p = sub.add_parser("verify", help="known-answer self-test")
    p.add_argument("--live", action="store_true", help="also test the live round-trip (needs a running server)")
    p.set_defaults(func=lambda a: verify(live=a.live))

    args = ap.parse_args(argv)
    try:
        return args.func(args)
    except Refused as exc:
        print(f"refused: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
