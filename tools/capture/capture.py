#!/usr/bin/env python3
"""tools/capture/capture.py — capture preflight / postflight for GF2 Exilium.

Document: docs/tools/capture.md   (read it before changing behaviour)

One job: make it impossible to mistake an invalid capture for a valid one.

    probe    readiness report; starts nothing
    arm      validate, start pktmon, prove traffic is flowing, write a marker file
    mark     append a timestamped screen marker to the session
    status   what the armed session looks like right now
    stop     stop, convert to pcap, print the verdict

Exit codes: 0 usable · 1 usable-but-degraded · 2 refused / not usable as evidence.

Standard library only. Python 3.14 on this host (`python`, not `python3`).
"""

from __future__ import annotations

import argparse
import collections
import ctypes
import datetime as dt
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import time

EXIT_OK, EXIT_DEGRADED, EXIT_REFUSED = 0, 1, 2

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
DEFAULT_OUT = os.path.join(os.path.expanduser("~"), "gf2-captures")

# The only client we ever capture is the standalone Darkwinter install. The Steam-managed
# copy is read-only for inspection and must never be injected, patched or driven (handoff §Hard rule).
FORBIDDEN_PATH_PARTS = ("steamapps",)
ALLOWED_PARENT_DIRS = ("exilium", "gf2 game")

LOOPBACK = ("127.", "::1", "0.0.0.0", "::")

GAME_PROCESS = "GF2_Exilium"


# --------------------------------------------------------------------------- shell


def run(args: list[str], timeout: int = 60) -> tuple[int, str]:
    """Run a native command. Never raises for a non-zero exit."""
    try:
        p = subprocess.run(
            args,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        out = (p.stdout or "") + (p.stderr or "")
        return p.returncode, out
    except FileNotFoundError:
        return 127, f"not found: {args[0]}"
    except subprocess.TimeoutExpired:
        return 124, f"timeout after {timeout}s: {' '.join(args)}"


def parse_ps(body: str) -> list:
    """Parse PowerShell JSON into a list — a single object is a one-item list.

    `@(...) | ConvertTo-Json` emits a bare `{...}` when the pipeline yields exactly one object,
    which is the common case (one client, one connection). Searching for `[` returned [] and the
    process check silently saw nothing; found by probing a machine with one game process.
    """
    text = body.strip()
    for opener in ("{", "["):
        idx = text.find(opener)
        if idx < 0:
            continue
        try:
            value = json.loads(text[idx:])
        except json.JSONDecodeError:
            continue
        if isinstance(value, list):
            return [v for v in value if isinstance(v, dict)]
        if isinstance(value, dict):
            return [value]
    return []


def ps_json(expr: str) -> list:
    """Evaluate a PowerShell expression and parse its JSON as a list of dicts."""
    cmd = f"@({expr}) | ConvertTo-Json -Depth 4 -Compress"
    rc, out = run(["powershell", "-NoProfile", "-NonInteractive", "-Command", cmd])
    if rc != 0 or not out.strip():
        return []
    return parse_ps(out)


def is_admin() -> bool:
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


# ------------------------------------------------------------------ process / sockets


def game_processes() -> list[dict]:
    rows = ps_json(
        "Get-Process -Name %s -ErrorAction SilentlyContinue | "
        "Select-Object Id,Path,StartTime" % GAME_PROCESS
    )
    if isinstance(rows, dict):
        rows = [rows]
    procs = []
    for r in rows or []:
        if not isinstance(r, dict) or not r.get("Id"):
            continue
        path = r.get("Path") or ""
        procs.append(
            {
                "pid": int(r["Id"]),
                "path": path,
                "start": str(r.get("StartTime") or ""),
                "kind": classify_client(path),
            }
        )
    return sorted(procs, key=lambda p: p["start"])


def classify_client(path: str) -> str:
    """→ "standalone" | "steam" | "unknown".

    Both installs may be *captured*: pktmon is passive observation, so reading the Steam copy's
    packets neither injects into it nor modifies a file. What stays forbidden is injection,
    patching, or launching it — which this tool never does (handoff §Hard rule).

    The Steam retail build is the reference client for captures; the standalone Darkwinter build
    is the one we emulate. Both are in scope for traffic, so both are capturable.
    """
    if not path:
        return "unknown"
    low = path.lower()
    if any(part in low for part in FORBIDDEN_PATH_PARTS):
        return "steam"
    parent = os.path.basename(os.path.dirname(path)).lower()
    grandparent = os.path.basename(os.path.dirname(os.path.dirname(path))).lower()
    if parent in ALLOWED_PARENT_DIRS or grandparent in ALLOWED_PARENT_DIRS:
        # The CN build has the same directory shape as the standalone Darkwinter one
        # (…\GF2Exilium\GF2 Game\). Capturing it is harmless; treating its traffic as
        # Darkwinter evidence is the one thing this project keeps getting wrong, so it gets
        # its own kind and is flagged reference-only.
        if re.search(r"exilium cn|gf2 cn|\bcn\b", low):
            return "cn"
        return "standalone"
    return "unknown"


def can_capture(kind: str) -> bool:
    """All three installs can be captured; only the two retail-shaped ones are ever evidence of
    retail behaviour, and `cn` must never be read as Darkwinter."""
    return kind in ("standalone", "steam", "cn")


def is_standalone(path: str) -> bool:
    """True only for the build we emulate. Kept for the guard tests; capture uses classify_client."""
    return classify_client(path) == "standalone"


def tcp_connections(pid: int) -> list[dict]:
    rows = ps_json(
        "Get-NetTCPConnection -OwningProcess %d -ErrorAction SilentlyContinue | "
        "Select-Object LocalAddress,LocalPort,RemoteAddress,RemotePort,State" % pid
    )
    if isinstance(rows, dict):
        rows = [rows]
    out = []
    for r in rows or []:
        if not isinstance(r, dict):
            continue
        try:
            out.append(
                {
                    "laddr": str(r.get("LocalAddress")),
                    "lport": int(r.get("LocalPort") or 0),
                    "raddr": str(r.get("RemoteAddress")),
                    "rport": int(r.get("RemotePort") or 0),
                    "state": norm_state(r.get("State")),
                }
            )
        except (TypeError, ValueError):
            continue
    return out


def is_loopback(addr: str) -> bool:
    return not addr or addr.startswith(LOOPBACK)


# Get-NetTCPConnection serialises State as the NUMERIC enum value, not a name:
# 5 = Established, 100 = Bound. Comparing the string "Established" therefore never matched and the
# peer check silently reported "no connection" for a client holding nine of them.
STATE_NAMES = {
    1: "Closed", 2: "Listen", 3: "SynSent", 4: "SynReceived", 5: "Established",
    6: "FinWait1", 7: "FinWait2", 8: "CloseWait", 9: "Closing", 10: "LastAck",
    11: "TimeWait", 12: "DeleteTCB", 100: "Bound",
}


def norm_state(value) -> str:
    if isinstance(value, bool):
        return str(value)
    if isinstance(value, int):
        return STATE_NAMES.get(value, f"State{value}")
    text = str(value or "").strip()
    if text.isdigit():
        return STATE_NAMES.get(int(text), f"State{text}")
    return text


def established(c: dict) -> bool:
    return norm_state(c.get("state")).lower() == "established"


# ------------------------------------------------------------------------- pktmon


def pktmon_components() -> list[dict]:
    """`pktmon component list` → [{id, name, detail}]. The TUN id changes per V2Ray restart."""
    rc, out = run(["pktmon", "component", "list"])
    if rc != 0:
        return []
    comps = []
    for line in out.splitlines():
        m = re.match(r"^\s*(\d+)\s+(.+?)\s*$", line)
        if not m:
            continue
        rest = m.group(2)
        # columns are separated by two or more spaces; the last token is a description
        parts = [p.strip() for p in re.split(r"\s{2,}", rest) if p.strip()]
        comps.append(
            {
                "id": int(m.group(1)),
                "name": parts[0] if parts else rest,
                "detail": " ".join(parts[1:]) if len(parts) > 1 else "",
                "raw": line.strip(),
            }
        )
    return comps


def norm_name(text: str) -> str:
    """'xray_tun' and 'Xray Tunnel' must compare equal — adapters and pktmon components name the
    same device differently (Get-NetAdapter Name vs InterfaceDescription)."""
    return re.sub(r"[_\-\s]+", " ", str(text).lower()).strip()


def adapter_states() -> list[dict]:
    rows = ps_json("Get-NetAdapter | Select-Object Name,InterfaceDescription,Status")
    return [r for r in rows if isinstance(r, dict)]


def component_state(comp: dict, states: list[dict]) -> str:
    key = norm_name(comp["name"])
    for st in states:
        for field in ("Name", "InterfaceDescription"):
            val = norm_name(st.get(field, ""))
            if val and (val == key or val in key or key in val):
                return str(st.get("Status") or "?")
    return "?"


def find_tun(comps: list[dict], states: list[dict] | None = None) -> dict | None:
    """Pick the tunnel adapter, preferring one that is actually Up.

    Both tunnel adapters can be installed at once (here: WireSock, Disconnected, and xray_tun, Up).
    Returning the disconnected one captures nothing and reads as a dead client.
    """
    needles = ("xray", "wintun", "wireguard", "wiresock", "virtual adapter", "tap ",
               "tunnel", "vpn", "proxy")
    matches = [c for c in comps
               if any(n in norm_name(c["name"] + " " + c["detail"]) for n in needles)]
    if not matches:
        return None
    if states:
        up = [c for c in matches if component_state(c, states).lower() == "up"]
        if up:
            return up[0]
    return matches[0]


def counters_sum() -> int | None:
    """Format-tolerant traffic gauge: sum every integer `pktmon counters` prints.

    pktmon's counter table has changed shape between builds; summing the numbers makes the
    check survive that. None means "the command gave us nothing to read" — an explicit state,
    never silently treated as zero traffic.
    """
    # `pktmon start` returns before the session is queryable, so an immediate read can fail.
    # Found live in P268: arm declared "traffic is NOT proven" on a capture that status watched
    # tick 199 → 389 three seconds later.
    for attempt in range(5):
        rc, out = run(["pktmon", "counters"])
        if rc == 0 and out.strip():
            # "All counters are zero." is a legitimate ZERO reading with no digits in it — the
            # regex below would call that unreadable and arm would refuse a perfectly good
            # capture. Found live in P268 on an idle filtered session.
            if re.search(r"all counters are zero", out, re.I):
                return 0
            nums = [int(n) for n in re.findall(r"\b\d+\b", out)]
            if nums:
                return sum(nums)
        time.sleep(0.6)
    return None


def pktmon_filter_add(port: int, name: str = "ntr-game") -> tuple[bool, str]:
    """Restrict the capture to one TCP port. Precedent: P176 captured dw.pcap with
    `pktmon filter add game -t tcp -p 7001`, so a port filter demonstrably works.

    Only ever called with a port resolved from the live socket in this run — a stale or invented
    port is how a capture silently matches nothing (the failure this tool exists to prevent).
    """
    rc, out = run(["pktmon", "filter", "add", name, "-t", "tcp", "-p", str(int(port))])
    return rc == 0, out.strip()


def pktmon_log_mode() -> str | None:
    rc, out = run(["pktmon", "status"])
    m = re.search(r"Logging mode:\s*(\w+)", out or "", re.I)
    return m.group(1).lower() if m else None


def capacity(rate_bps: float, size_bytes: int, cap_mb: int) -> tuple[float, float]:
    """→ (seconds until the log wraps, bytes/second). pktmon logs Circular: the OLDEST data goes
    first, so a long session silently keeps only its tail."""
    if rate_bps <= 0:
        return float("inf"), 0.0
    return max(0.0, (cap_mb * 1024 * 1024 - size_bytes) / rate_bps), rate_bps


def growth_rate(etl: str, window: float = 2.0) -> float:
    """Bytes/second actually written, measured between two samples.

    A just-created etl is pre-allocated (16 MB seen on an idle filtered session), so
    `size / elapsed` reports megabytes per second of nothing. Only a delta is evidence.
    """
    first = os.path.getsize(etl) if os.path.exists(etl) else 0
    time.sleep(window)
    second = os.path.getsize(etl) if os.path.exists(etl) else 0
    return max(0.0, (second - first) / window)


def live_game_ports(pid: int) -> set[int]:
    """Remote ports the client currently has an established, non-loopback connection to."""
    out = set()
    for c in tcp_connections(pid):
        if established(c) and not is_loopback(c.get("raddr", "")):
            try:
                out.add(int(c["rport"]))
            except (KeyError, TypeError, ValueError):
                continue
    return out


def game_ports_for(pid: int, chosen: int | None = None) -> list[int]:
    """All ports worth filtering for this client.

    A retail client can hold more than one game connection at once (observed: 7011 **and** 7024).
    Filtering only the peer that `check_peers` happened to pick would silently drop the other
    stream — the capture would look healthy and be half missing.
    """
    ports = {p for p in live_game_ports(pid) if 7000 <= p <= 7999}
    if chosen:
        ports.add(int(chosen))
    return sorted(ports)


def pktmon_running() -> bool:
    """Is a capture active?

    An ACTIVE session prints a `Monitored Components` table and a `Logger Parameters` block; it never
    contains the word "running". An idle one prints "Packet Monitor is not running." Both earlier
    checks (match /running/, then match /not running/ first) were therefore wrong in one direction
    each — found live in P266 against a 1.4 GB capture it called "not running".
    """
    rc, out = run(["pktmon", "status"])
    if rc != 0 or not out.strip():
        return False
    text = out.lower()
    if "not running" in text or "no active" in text:
        return False
    return "monitored components" in text or "collected data" in text or "log file:" in text


# ------------------------------------------------------------------------- sessions


def session_root(out_dir: str) -> str:
    return os.path.abspath(out_dir)


def new_session_dir(out_dir: str, name: str) -> str:
    stamp = dt.datetime.now().strftime("%Y%m%d-%H%M%S")
    slug = re.sub(r"[^A-Za-z0-9._-]+", "-", name).strip("-") or "session"
    return os.path.join(session_root(out_dir), f"{stamp}-{slug}")


def find_active_session(out_dir: str) -> str | None:
    """Most recent session directory that has a session.json."""
    root = session_root(out_dir)
    if not os.path.isdir(root):
        return None
    cands = []
    for entry in os.listdir(root):
        d = os.path.join(root, entry)
        if os.path.isfile(os.path.join(d, "session.json")):
            cands.append((os.path.getmtime(os.path.join(d, "session.json")), d))
    if not cands:
        return None
    return max(cands)[1]


def load_session(path: str) -> dict:
    with open(os.path.join(path, "session.json"), encoding="utf-8") as fh:
        return json.load(fh)


def save_session(path: str, data: dict) -> None:
    tmp = os.path.join(path, "session.json.tmp")
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(data, fh, indent=2)
    os.replace(tmp, os.path.join(path, "session.json"))


def append_marker(path: str, label: str) -> dict:
    now = time.time()
    rec = {
        "t": round(now, 3),
        "iso": dt.datetime.fromtimestamp(now).isoformat(timespec="milliseconds"),
        "label": label,
    }
    with open(os.path.join(path, "markers.jsonl"), "a", encoding="utf-8") as fh:
        fh.write(json.dumps(rec) + "\n")
    return rec


# ------------------------------------------------------------------ capture reading


def frames(path: str):
    """Yield (ts_seconds, linktype, frame_bytes), streaming, magic-sniffed.

    The extension lies (pktmon writes pcapng as .pcap) and a TUN capture reaches gigabytes within a
    minute, so this reads block by block instead of loading the file.
    """
    with open(path, "rb") as fh:
        magic = fh.read(4)
        if magic == b"\x0a\x0d\x0d\x0a":  # pcapng
            fh.seek(0)  # the magic was sniffed by consuming it; block walking starts at 0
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
                fh.read(4)  # trailing block length
                if btype == 1:  # Interface Description Block
                    linktypes[len(linktypes)] = struct.unpack_from("<H", body, 0)[0]
                elif btype == 6:  # Enhanced Packet Block
                    iface, ts_hi, ts_lo, caplen, _ = struct.unpack_from("<IIIII", body, 0)
                    yield (((ts_hi << 32) | ts_lo) / 1_000_000,
                           linktypes.get(iface, 1), body[20:20 + caplen])
                elif btype == 3:  # Simple Packet Block
                    origlen = struct.unpack_from("<I", body, 0)[0]
                    yield 0.0, linktypes.get(0, 1), body[4:4 + origlen]
            return
        if magic in (b"\xd4\xc3\xb2\xa1", b"\x4d\x3c\xb2\xa1"):
            endian = "<"
        elif magic in (b"\xa1\xb2\xc3\xd4", b"\xa1\xb2\x3c\x4d"):
            endian = ">"
        else:
            return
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


def tcp_streams(path: str, port_filter: int | None = None):
    """→ (flows, port_hist, frame_count).

    Handles both encapsulations: Ethernet if the link layer really is Ethernet, otherwise the
    bare-IPv4 frames a TUN adapter emits under a fake Ethernet linktype (P227). Deduped by TCP
    sequence because pktmon records each packet ~4× (P166).

    `port_filter` keeps only payloads for flows touching that port — a TUN capture carries every
    other byte on the machine, and retaining them costs gigabytes of RAM for no evidence.
    """
    flows: dict[tuple[int, int], dict[int, bytes]] = collections.defaultdict(dict)
    ports: collections.Counter = collections.Counter()
    n = 0
    for _ts, lt, frame in frames(path):
        n += 1
        ip = frame
        if lt == 1 and len(frame) > 14 and frame[12:14] == b"\x08\x00":
            ip = frame[14:]
        if len(ip) < 20 or (ip[0] >> 4) != 4 or ip[9] != 6:
            continue
        ihl = (ip[0] & 0x0F) * 4
        tcp = ip[ihl:]
        if len(tcp) < 20:
            continue
        sport, dport = struct.unpack_from(">HH", tcp, 0)
        seq = struct.unpack_from(">I", tcp, 4)[0]
        doff = (tcp[12] >> 4) * 4
        payload = tcp[doff:]
        ports[dport] += 1
        ports[sport] += 1
        if payload and (port_filter is None or port_filter in (sport, dport)):
            flows[(sport, dport)].setdefault(seq, payload)
    ordered = {}
    for key, segs in flows.items():
        ordered[key] = b"".join(segs[s] for s in sorted(segs))
    return ordered, ports, n


def walk_messages(buf: bytes):
    """Walk GF2 main messages: [seq u16 LE][bodyLen u16 BE, XOR [enc,0]][enc u8][body].

    `enc == bodyLen >> 8` (MainMessage.cs:110 — NOT /255). Returns (messages, stop_reason, stop_at).
    """
    msgs, i = [], 0
    while i + 5 <= len(buf):
        hi, lo, enc = buf[i + 2], buf[i + 3], buf[i + 4]
        if enc:
            hi ^= enc
        blen = (hi << 8) | lo
        if blen == 0:
            return msgs, "zero-length body", i
        if i + 5 + blen > len(buf):
            return msgs, f"truncated body ({blen} B wanted, {len(buf) - i - 5} B left)", i
        body = buf[i + 5 : i + 5 + blen]
        j, ok, ids = 0, True, []
        while j + 4 <= len(body):
            mid, ln = struct.unpack_from("<HH", body, j)
            if ln > len(body) - j - 4:
                ok = False
                break
            ids.append((mid, ln))
            j += 4 + ln
        if not ok or j != len(body):
            return msgs, "packets do not tile the body", i
        msgs.append({"offset": i, "enc": enc, "body": blen, "packets": ids})
        i += 5 + blen
    return msgs, None, i


def quick_scan(pcap: str, game_port: int | None):
    """First-pass histogram. gf2cap supersedes this; it exists so `stop` can give a verdict."""
    flows, ports, nframes = tcp_streams(pcap, port_filter=game_port)
    hist = collections.Counter()
    sizes = []
    encrypted = 0
    decoded = total = 0
    stops = []
    for (sport, dport), buf in flows.items():
        if game_port and game_port not in (sport, dport):
            continue
        msgs, reason, at = walk_messages(buf)
        total += len(buf)
        for m in msgs:
            decoded += 5 + m["body"]
            if m["enc"]:
                encrypted += 1
            for mid, ln in m["packets"]:
                hist[mid] += 1
                sizes.append(ln)
        if reason:
            stops.append({"flow": f"{sport}->{dport}", "reason": reason, "offset": at})
    return {
        "frames": nframes,
        "flows": len(flows),
        "ports": ports,
        "bytes_seen": total,
        "bytes_decoded": decoded,
        "coverage": (decoded / total) if total else 0.0,
        "messages": sum(hist.values()),
        "encrypted": encrypted,
        "ids": hist,
        "sizes": sizes,
        "stops": stops,
    }


# --------------------------------------------------------------------------- checks


def check_elevation(report: list) -> bool:
    ok = is_admin()
    report.append(
        (
            "elevation",
            ok,
            "administrator shell" if ok
            else "NOT elevated — `pktmon start` needs admin; re-run from an elevated shell "
                 "(or run `probe` there first). The tool will not pretend to arm.",
        )
    )
    return ok


def check_process(report: list) -> dict | None:
    procs = game_processes()
    if not procs:
        report.append(("process", False, f"no {GAME_PROCESS}.exe running"))
        return None

    capturable = [p for p in procs if can_capture(p["kind"])]
    unknown = [p for p in procs if not can_capture(p["kind"])]
    detail = "; ".join(
        f"pid {p['pid']} [{p['kind']}] {p['path'] or '(path unavailable)'}" for p in procs
    )
    if not capturable:
        report.append(
            ("process", False,
             f"{len(procs)} client(s) running but none is a capturable install (standalone or "
             f"Steam). {detail}")
        )
        return None

    # Pick the client that is actually in a game: any established non-loopback peer wins, then a
    # standalone install, then the newest process (a stale pid from an earlier launch is idle).
    def score(p: dict) -> tuple:
        conns = [c for c in tcp_connections(p["pid"]) if established(c)]
        remote = [c for c in conns if not is_loopback(c["raddr"])]
        return (1 if remote else 0, 1 if p["kind"] == "standalone" else 0, p["start"])

    best = max(capturable, key=score)
    if unknown:
        detail += f" | ignored {len(unknown)} unknown install(s)"
    if len(capturable) > 1:
        detail += f" | chose pid {best['pid']} of {len(capturable)} capturable"
    report.append(("process", True, detail))
    if best["kind"] == "steam":
        report[-1] = (
            "process", True,
            detail + " — Steam copy: reference capture only (never injected, patched or launched)",
        )
    return best


_PID_NAME: dict[int, str] = {}


def _process_name(pid: int) -> str:
    if pid not in _PID_NAME:
        rows = ps_json(f"Get-Process -Id {pid} -ErrorAction SilentlyContinue | Select-Object Id,ProcessName")
        _PID_NAME[pid] = rows[0].get("ProcessName", "?") if rows else "?"
    return _PID_NAME[pid]


def _listener_owner(port: int) -> tuple[int, str] | None:
    """Who is listening on this loopback port — i.e. what absorbed the connection."""
    rows = ps_json(f"Get-NetTCPConnection -LocalPort {int(port)} -State Listen -ErrorAction "
                   f"SilentlyContinue | Select-Object OwningProcess")
    for row in rows:
        try:
            pid = int(row.get("OwningProcess"))
        except (TypeError, ValueError):
            continue
        return pid, _process_name(pid)
    return None


def describe_loopback(conns: list[dict]) -> tuple[str, set[str]]:
    """Name the process behind each loopback peer. → (description, absorber names).

    Loopback is not one failure but three, and the remediation differs: our own emulator (nothing
    to capture — it is in the server log), an HTTP proxy (xray/V2Ray — the client's SDK calls), and
    a game accelerator (ExitLag — the *game socket* is being relayed). Naming the owner turns
    "loopback" into an instruction.
    """
    seen: dict[str, str] = {}
    absorbers: set[str] = set()
    for c in conns:
        key = f"{c['raddr']}:{c['rport']}"
        if key in seen:
            continue
        owner = _listener_owner(c["rport"])
        if owner:
            seen[key] = f"{key} ({owner[1]}, pid {owner[0]})"
            absorbers.add(owner[1].lower())
        else:
            seen[key] = key
    return ", ".join(seen.values()), absorbers


def check_peers(report: list, proc: dict) -> dict | None:
    conns = [c for c in tcp_connections(proc["pid"]) if established(c)]
    remote = [c for c in conns if not is_loopback(c["raddr"])]
    loop = [c for c in conns if is_loopback(c["raddr"])]
    if not conns:
        report.append(
            ("game socket", False,
             f"pid {proc['pid']} has no established TCP connection — title screen, or the "
             f"session is not in game yet")
        )
        return None
    if not remote:
        seen, absorbers = describe_loopback(loop)
        hint = ""
        if absorbers & {"exitlag", "exitlagg", "exitlagpmservice"}:
            hint = (" ExitLag is relaying this session: it listens on the loopback port the "
                    "client dialled and opens its own connection to a relay host, so the game "
                    "protocol never reaches an adapter. Close ExitLag for the capture run.")
        elif absorbers & {"xray", "v2ray", "v2rayx", "sing-box"}:
            hint = (" That is the HTTP proxy absorbing the client's SDK traffic; the game socket "
                    "must go out directly (clear the system proxy) before a capture is worth taking.")
        report.append(
            ("game socket", False,
             f"every established peer is loopback — {seen}. pktmon does not capture loopback, so "
             f"the plaintext stops inside those processes.{hint}")
        )
        return None
    # The game port is the remote port of the game's own connection. Prefer 7000-7999
    # (every game port observed in this project is in that band: 7001, 7010, 7013-7016,
    # 7022); otherwise take the lowest, so the choice is deterministic.
    game_like = [c for c in remote if 7000 <= c["rport"] <= 7999]
    best = min(game_like or remote, key=lambda c: (c["rport"], c["raddr"]))
    report.append(
        ("game socket", True,
         f"pid {proc['pid']} → {best['raddr']}:{best['rport']} "
         f"({len(remote)} remote peer(s), {len(loop)} loopback ignored)")
    )
    return best


def check_tun(report: list) -> dict | None:
    comps = pktmon_components()
    if not comps:
        report.append(
            ("adapter", False,
             "`pktmon component list` returned nothing — pktmon unavailable or silent")
        )
        return None
    states = adapter_states()
    tun = find_tun(comps, states)
    if not tun:
        names = ", ".join(f"{c['id']}={c['name']}" for c in comps[:6])
        report.append(
            ("adapter", False,
             f"no tunnel/VPN adapter found (have: {names}). If the client connects directly to "
             f"a retail host this is fine — arm with --comp <id> of the physical adapter.")
        )
        return None
    state = component_state(tun, states)
    report.append(("adapter", True,
                   f"component {tun['id']} — {tun['name']} {tun['detail']} ({state})".strip()))
    return tun


IPV4 = re.compile(r"^\d{1,3}(\.\d{1,3}){3}$")


def adapter_for_peer(remote_ip: str) -> dict | None:
    """Which adapter does this peer's traffic actually traverse?

    The tunnel is not automatically the answer: on this host the retail gate routed out the
    *physical* NIC (interface 2) while WireSock sat idle, so a tunnel-first default would have
    produced a silent empty capture. `Find-NetRoute` gives the interface, `Get-NetAdapter` its
    name, and the pktmon component is matched on that name (pktmon prefixes some names with the
    MAC address, so it is a substring match).
    """
    if not remote_ip or is_loopback(remote_ip) or not IPV4.match(remote_ip):
        return None
    idx = None
    for row in ps_json(f"Find-NetRoute -RemoteIPAddress {remote_ip} | "
                       f"Select-Object InterfaceIndex,InterfaceAlias"):
        try:
            idx = int(row.get("InterfaceIndex"))
            break
        except (TypeError, ValueError):
            continue
    if idx is None:
        return None
    names: list[str] = []
    for row in ps_json(f"Get-NetAdapter -InterfaceIndex {idx} | "
                       f"Select-Object Name,InterfaceDescription"):
        for key in ("Name", "InterfaceDescription"):
            val = row.get(key)
            if isinstance(val, str) and val:
                names.append(val)
    comps = pktmon_components()
    for needle in names:
        want = norm_name(needle)
        for c in comps:
            hay = norm_name(c["name"] + " " + c["detail"])
            if want and (want == hay or want in hay or hay in want):
                return {**c, "adapter": needle, "interface_index": idx}
    return None


def check_stale_session(report: list) -> None:
    if pktmon_running():
        report.append(
            ("existing capture", False,
             "a pktmon capture is already running — `pktmon stop` it before arming (the tool "
             "will do this, but say so out loud)")
        )
    else:
        report.append(("existing capture", True, "none running"))


# -------------------------------------------------------------------------- commands


def cmd_probe(args) -> int:
    print("capture preflight — read-only, nothing started")
    print("=" * 78)
    report: list[tuple[str, bool, str]] = []
    check_elevation(report)
    proc = check_process(report)
    peer = check_peers(report, proc) if proc else None
    tun = check_tun(report)
    routed = adapter_for_peer(peer["raddr"]) if peer else None
    if routed:
        report.append(("route", True,
                       f"{peer['raddr']} routes via if{routed['interface_index']} "
                       f"→ component {routed['id']} ({routed['adapter']})"))
    check_stale_session(report)

    for name, ok, detail in report:
        print(f"[{'PASS' if ok else 'FAIL'}] {name:<16} {detail}")

    blocking = [r for r in report if not r[1]]
    print("=" * 78)
    if blocking:
        print(f"verdict: REFUSED ({len(blocking)} blocking) — arm would produce nothing usable")
        return EXIT_REFUSED
    comp = args.comp if args.comp else (
        (routed or tun)["id"] if (routed or tun) else None)
    print("verdict: READY")
    print(f"next:    python tools/capture/capture.py arm --comp {comp} --name <label>"
          if comp else "next:    arm needs --comp <adapter id>")
    return EXIT_OK


def cmd_arm(args) -> int:
    if getattr(args, "wait_peer", 0):
        deadline = time.time() + args.wait_peer
        print(f"waiting up to {args.wait_peer}s for a client with a game socket …")
        while time.time() < deadline:
            proc = check_process([])
            peer = check_peers([], proc) if proc else None
            if peer:
                print(f"game socket appeared: pid {proc['pid']} → {peer['raddr']}:{peer['rport']}")
                break
            time.sleep(2)
        else:
            print(f"REFUSED: no game socket within {args.wait_peer}s — log in and enter the "
                  f"lobby first (a title screen has no game connection).", file=sys.stderr)
            return EXIT_REFUSED

    if not is_admin():
        print("REFUSED: not elevated — `pktmon start` requires an administrator shell.", file=sys.stderr)
        print("         Run the same command from an elevated terminal (or `probe` first).", file=sys.stderr)
        return EXIT_REFUSED

    existing = find_active_session(args.out)
    if existing and not args.force:
        data = load_session(existing)
        if data.get("etl") and os.path.exists(data["etl"]) and not data.get("stopped"):
            print(f"REFUSED: a session is already armed: {existing}", file=sys.stderr)
            print("         `stop` it first, or pass --force to abandon it.", file=sys.stderr)
            return EXIT_REFUSED

    report: list[tuple[str, bool, str]] = []
    proc = check_process(report)
    peer = check_peers(report, proc) if proc else None
    tun = check_tun(report)
    blocking = [r for r in report if not r[1]]
    if blocking:
        for name, _ok, detail in blocking:
            print(f"REFUSED [{name}] {detail}", file=sys.stderr)
        return EXIT_REFUSED

    routed = adapter_for_peer(peer["raddr"]) if peer else None
    chosen = routed or tun
    comp_id = args.comp or (chosen["id"] if chosen else None)
    if not comp_id:
        print("REFUSED: no adapter selected — pass --comp <id>.", file=sys.stderr)
        return EXIT_REFUSED
    if routed:
        print(f"adapter: component {routed['id']} ({routed['adapter']}) — the route "
              f"{peer['raddr']} actually takes, if{routed['interface_index']}")
    elif tun:
        print(f"adapter: component {tun['id']} ({tun['name']}) — no route match, using the tunnel")

    sdir = new_session_dir(args.out, args.name)
    os.makedirs(sdir, exist_ok=True)
    etl = os.path.join(sdir, "session.etl")
    pcap = os.path.join(sdir, "session.pcap")

    # A previous filter or session is the classic silent zero-packet capture.
    run(["pktmon", "stop"])
    run(["pktmon", "filter", "remove"])

    filter_ports: list[int] = []
    if not args.no_filter and peer:
        for port in game_ports_for(proc["pid"], peer["rport"]):
            ok, fout = pktmon_filter_add(port, f"ntr-game-{port}")
            if ok:
                filter_ports.append(port)
            else:
                print(f"warning: filter for port {port} rejected by pktmon: {fout[:120]}",
                      file=sys.stderr)
        if filter_ports:
            print(f"filter: TCP {', '.join(map(str, filter_ports))} — every game-port flow this "
                  f"client has open, nothing else (a TUN carries ~18 MB/s; --no-filter keeps all)")
    filter_port = filter_ports[0] if filter_ports else None

    rc, out = run([
        "pktmon", "start", "--capture",
        "--comp", str(comp_id),
        "--pkt-size", "0",
        "--file-size", str(args.file_size_mb),
        "-f", etl,
    ])
    if rc != 0:
        print(f"REFUSED: pktmon start failed (exit {rc})\n{out.strip()}", file=sys.stderr)
        return EXIT_REFUSED

    session = {
        "started": time.time(),
        "started_iso": dt.datetime.now().isoformat(timespec="seconds"),
        "pid": proc["pid"],
        "image": proc["path"],
        "client_kind": proc["kind"],
        "reference_only": proc["kind"] in ("steam", "cn"),
        "peer": f"{peer['raddr']}:{peer['rport']}" if peer else None,
        "game_port": peer["rport"] if peer else None,
        "component": comp_id,
        "component_name": (tun or {}).get("name"),
        "etl": etl,
        "pcap": pcap,
        "settle": args.settle,
        "file_size_mb": args.file_size_mb,
        "filter_port": filter_port,
        "filter_ports": filter_ports,
        "stopped": False,
    }
    save_session(sdir, session)
    append_marker(sdir, f"armed: {args.name}")

    print(f"armed: {sdir}")
    print(f"       component {comp_id}, full packets, port {session['game_port']}, pid {proc['pid']}")
    # Admission proof = the log GROWS. `pktmon counters` only proves the monitor is alive: under a
    # port filter it kept counting (923) while the filter admitted 46 packets (P269), so a moving
    # counter is not evidence that the captured stream carries anything.
    deadline = time.time() + max(args.settle, 20)
    print(f"proving capture for up to {max(args.settle, 20)}s (log growth, not counters) …")
    first = counters_sum()
    admitted, grew = None, 0.0
    while time.time() < deadline:
        grew = growth_rate(etl, 2.0)
        if grew > 0:
            admitted = os.path.getsize(etl) if os.path.exists(etl) else 0
            break
    second = counters_sum()
    print(f"counters: {first} → {second} (component Rx/Tx — the monitor's view, not the filter's)")
    if admitted is None:
        # The log is allocated in 16 MB chunks and only advances at a boundary, so a filtered
        # session carrying a few kB reads as 0 B/s while packets are demonstrably being captured
        # (P270: 16 packets in a 16,777,216 B log that never moved). Absence of growth at this
        # volume is UNMEASURABLE, not a failure — and the postflight packet count is authoritative.
        print("admission: UNPROVEN — the log is allocated in 16 MB chunks, so a low-volume filtered "
              "capture never moves it. Not a failure: `stop` counts the packets and decides.",
              file=sys.stderr)
        return EXIT_OK
    print(f"admitted: log growing at {grew/1e3:,.0f} kB/s — packets are reaching the capture")

    # The log is circular: say when the beginning would start disappearing.
    mode = pktmon_log_mode()
    rate = growth_rate(etl)
    size = os.path.getsize(etl) if os.path.exists(etl) else 0
    if mode == "circular" and rate > 0:
        left, _ = capacity(rate, size, args.file_size_mb)
        if left < 1800:
            print(f"WARNING: log mode is circular and it holds ~{left/60:.0f} more minutes at "
                  f"{rate/1e6:.1f} MB/s — the OLDEST data is dropped first. Stop sooner, or raise "
                  f"--file-size-mb.", file=sys.stderr)
        else:
            print(f"log: circular, ~{left/60:.0f} min of headroom at {rate/1e6:.1f} MB/s")
    elif mode == "circular":
        print("log: circular, 0 B/s written — the filter is holding (only the game port is kept)")

    print("READY — take the session now.")
    print(f"        mark screens as you reach them:  python {os.path.relpath(__file__, REPO)} "
          f"mark \"dorm\"")
    return EXIT_OK


def cmd_mark(args) -> int:
    sdir = args.session or find_active_session(args.out)
    if not sdir or not os.path.isdir(sdir):
        print("REFUSED: no session to mark.", file=sys.stderr)
        return EXIT_REFUSED
    rec = append_marker(sdir, args.label)
    print(f"marker {rec['iso']}  {rec['label']}  → {os.path.join(sdir, 'markers.jsonl')}")
    return EXIT_OK


def cmd_status(args) -> int:
    sdir = args.session or find_active_session(args.out)
    if not sdir:
        print("no session found", file=sys.stderr)
        return EXIT_REFUSED
    data = load_session(sdir)
    elapsed = time.time() - data["started"]
    size = os.path.getsize(data["etl"]) if os.path.exists(data["etl"]) else 0
    print(f"session   {sdir}")
    print(f"elapsed   {elapsed/60:.1f} min since {data.get('started_iso')}")
    print(f"component {data['component']} ({(data.get('component_name') or '?')})")
    print(f"pid       {data['pid']}   peer {data.get('peer')}   game port {data.get('game_port')}")
    print(f"etl       {size:,} B (pre-allocated; size is NOT readiness)")
    ports_used = data.get("filter_ports") or ([data["filter_port"]] if data.get("filter_port") else [])
    print(f"filter    {'TCP ' + ', '.join(map(str, ports_used)) if ports_used else 'none (all traffic)'}")
    running = pktmon_running()
    print(f"pktmon    {'running' if running else 'NOT RUNNING'}")
    print(f"counters  {counters_sum()}")
    # A reconnect moves the game port. The filter cannot follow it, so a filtered capture would
    # silently stop admitting traffic while looking healthy. Checked whether or not the logger is
    # up: an armed-but-not-running session is exactly the broken state worth shouting about.
    if not data.get("stopped") and ports_used:
        try:
            now = live_game_ports(int(data["pid"]))
        except (KeyError, TypeError, ValueError):
            now = set()
        if now and not (set(now) & set(ports_used)):
            print(f"WARNING:   the client is now on port {sorted(now)} but the filter is on "
                  f"{ports_used} — nothing is being admitted. Stop and re-arm.")
        else:
            missing = sorted({p for p in now if 7000 <= p <= 7999} - set(ports_used))
            if missing:
                print(f"note:      port {', '.join(map(str, missing))} open but NOT filtered — "
                      f"that stream is not in this capture")

    if running:
        rate = growth_rate(data.get("etl", ""), 1.5)
        size = os.path.getsize(data["etl"]) if data.get("etl") and os.path.exists(data["etl"]) else 0
        left, _ = capacity(rate, size, data.get("file_size_mb", 4096))
        mode = pktmon_log_mode()
        if rate > 0:
            print(f"rate      {rate/1e6:6.2f} MB/s   log mode {mode or '?'}   "
                  f"headroom ~{left/60:.0f} min")
            if mode == "circular" and left < 120:
                print("WARNING:   the log will wrap in under 2 minutes — the start of this "
                      "capture is about to be discarded")
        else:
            print(f"rate      below one 16 MB chunk — normal for a filtered session; the log "
                  f"only advances at a chunk boundary (log mode {mode or '?'})")
    return EXIT_OK


def parse_etl2pcap(out: str) -> dict:
    nums = {}
    m = re.search(r"Packets total:\s*(\d+)", out, re.I)
    if m:
        nums["packets"] = int(m.group(1))
    m = re.search(r"Packet drop count:\s*(\d+)", out, re.I)
    if m:
        nums["drops"] = int(m.group(1))
    m = re.search(r"Packets formatted:\s*(\d+)", out, re.I)
    if m:
        nums["formatted"] = int(m.group(1))
    return nums


def cmd_stop(args) -> int:
    sdir = args.session or find_active_session(args.out)
    if not sdir:
        run(["pktmon", "stop"])
        print("REFUSED: no session found (pktmon stopped anyway).", file=sys.stderr)
        return EXIT_REFUSED
    data = load_session(sdir)
    if data.get("stopped") and not args.force:
        print(f"session already stopped: {sdir}")
        return EXIT_OK

    run(["pktmon", "stop"])
    # Leaving a port filter installed would silently constrain the next capture — the exact
    # "matched nothing" class of failure this tool exists to prevent.
    run(["pktmon", "filter", "remove"])
    etl, pcap = data["etl"], data["pcap"]
    if not os.path.exists(etl):
        print(f"REFUSED: the .etl is missing — {etl}", file=sys.stderr)
        return EXIT_REFUSED

    rc, out = run(["pktmon", "etl2pcap", etl, "-o", pcap], timeout=600)
    counts = parse_etl2pcap(out)
    if rc != 0 or not os.path.exists(pcap):
        print(f"REFUSED: etl2pcap failed (exit {rc})\n{out.strip()[-800:]}", file=sys.stderr)
        return EXIT_REFUSED

    data["stopped"] = True
    data["stopped_iso"] = dt.datetime.now().isoformat(timespec="seconds")
    data["counts"] = counts
    save_session(sdir, data)

    size_mb = os.path.getsize(pcap) / (1024 * 1024)
    if size_mb > 4096:
        scan = {"frames": 0, "flows": 0, "ports": collections.Counter(), "bytes_seen": 0,
                "bytes_decoded": 0, "coverage": 0.0, "messages": 0, "encrypted": 0,
                "ids": collections.Counter(), "sizes": [], "stops": []}
        print(f"note: {size_mb:.0f} MB is beyond the first-pass scan — decode it with "
              f"tools/gf2cap before judging it", file=sys.stderr)
    else:
        scan = quick_scan(pcap, data.get("game_port"))
    verdict, reasons = verdict_for(counts, scan, data)
    data["verdict"] = verdict
    save_session(sdir, data)

    print("capture postflight")
    print("=" * 78)
    print(f"session    {sdir}")
    print(f"file       {pcap} ({os.path.getsize(pcap):,} B)")
    print(f"pktmon     packets {counts.get('packets', '?')} · drops {counts.get('drops', '?')}"
          f" · formatted {counts.get('formatted', '?')}")
    print(f"ports      " + ", ".join(f"{p}:{c}" for p, c in scan["ports"].most_common(5)))
    print(f"game flow  {scan['flows']} flow(s) · {scan['bytes_seen']:,} B on port "
          f"{data.get('game_port')} · coverage {scan['coverage']*100:.1f}%")
    print(f"messages   {scan['messages']} ({scan['encrypted']} encrypted) · "
          f"distinct ids {len(scan['ids'])}")
    if scan["sizes"]:
        sizes = sorted(scan["sizes"])
        print(f"sizes      min {sizes[0]} · median {sizes[len(sizes)//2]} · max {sizes[-1]} B")
    if scan["stops"]:
        for s in scan["stops"][:4]:
            print(f"stop       {s['flow']} at +{s['offset']}: {s['reason']}")
    print("=" * 78)
    print(f"verdict: {verdict.upper()}")
    for r in reasons:
        print(f"  - {r}")
    if verdict == "usable":
        print(f"promote:   copy into tools/captures/ only after a decode proves it "
              f"(docs/tools/captures.md §6)")
    return EXIT_OK if verdict == "usable" else (EXIT_DEGRADED if verdict == "partial" else EXIT_REFUSED)


def verdict_for(counts: dict, scan: dict, data: dict) -> tuple[str, list[str]]:
    reasons = []
    packets = counts.get("packets")
    drops = counts.get("drops")
    if packets is None:
        reasons.append("pktmon's packet counts could not be read — file completeness is unverified")
    if packets == 0:
        return "unusable", ["0 packets: nothing was captured (wrong adapter, or no traffic)"]
    if drops:
        reasons.append(f"{drops} packet drop(s) — anything missing may be a hole, not an absence")
    ports = scan["ports"]
    total_ports = sum(ports.values()) or 1
    tls_share = (ports.get(443, 0) / total_ports) if total_ports else 0
    if tls_share > 0.9:
        return "unusable", [
            f"{tls_share*100:.0f}% of frames are port 443 — the session went out over TLS and "
            f"the game protocol is not in this file"
        ]
    if scan["messages"] == 0:
        return "unusable", [
            "no GF2 main messages decoded on the game port — wrong port, or the client's traffic "
            "went to the proxy (check the port histogram above)"
        ]
    if tls_share > 0.5:
        reasons.append(f"{tls_share*100:.0f}% of frames are TLS — most of the session is not readable")
    if scan["coverage"] < 0.5:
        reasons.append(f"only {scan['coverage']*100:.1f}% of the game stream decoded — treat any "
                       f"absence in it as unproven")
    elif scan["coverage"] < 0.99:
        reasons.append(f"{scan['coverage']*100:.1f}% of the game stream decoded (holes reported above)")
    if scan["sizes"] and max(scan["sizes"]) < 256:
        # Distinguish "nothing happened" from "the decode is broken": a menu idle sends a handful
        # of tiny keepalives, which is not the same evidence failure as unreadable payloads.
        try:
            elapsed_s = max(1.0, time.time() - float(data.get("started") or 0))
        except (TypeError, ValueError):
            elapsed_s = 0.0
        pps = (packets / elapsed_s) if (packets and elapsed_s) else None
        if pps is not None and pps < 2:
            reasons.append(f"the client was idle — {packets} packets in {elapsed_s:.0f}s, no "
                           f"payload over 256 B. The capture is sound; nothing was played")
        else:
            reasons.append("every payload is < 256 B — looks like a broken decode, not a quiet client")
    return ("partial" if reasons else "usable"), reasons


# ------------------------------------------------------------------------- self-test


def _build_pcapng(path: str, frames: list[bytes]) -> None:
    """Minimal pcapng writer for the self-test: one IDB (linktype 1) + one EPB per frame."""
    def block(btype: int, body: bytes) -> bytes:
        total = 12 + len(body)
        return struct.pack("<II", btype, total) + body + struct.pack("<I", total)

    out = [block(0x0A0D0D0A, struct.pack("<IHHq", 0x1A2B3C4D, 1, 0, -1))]
    out.append(block(1, struct.pack("<H", 1) + b"\x00\x00" + struct.pack("<I", 65535)))
    ts = 1_700_000_000_000_000
    for f in frames:
        out.append(block(6, struct.pack("<IIIII", 0, ts >> 32, ts & 0xFFFFFFFF, len(f), len(f))
                         + f + b"\x00" * ((4 - len(f) % 4) % 4)))
        ts += 1000
    with open(path, "wb") as fh:
        fh.write(b"".join(out))


def _eth_tcp(sport: int, dport: int, seq: int, payload: bytes) -> bytes:
    tcp = (struct.pack(">HHII", sport, dport, seq, 0)      # ports, seq, ack
           + b"\x50\x18"                                  # data offset 5, PSH|ACK
           + struct.pack(">HHH", 65535, 0, 0)             # window, checksum, urgent
           + payload)
    ip = b"\x45\x00" + struct.pack(">H", 20 + len(tcp)) + b"\x00\x00\x00\x00\x40\x06\x00\x00" + \
         b"\x0a\x00\x00\x01\x0a\x00\x00\x02"
    eth = b"\x00" * 12 + b"\x08\x00"
    return eth + ip + tcp


def _gf2_message(seq: int, body: bytes) -> bytes:
    blen = len(body)
    enc = (blen >> 8) & 0xFF
    hi, lo = (blen >> 8) & 0xFF, blen & 0xFF
    if enc:
        hi ^= enc
    return struct.pack("<H", seq) + bytes([hi, lo, enc]) + body


def _packet(msg_id: int, payload: bytes = b"") -> bytes:
    return struct.pack("<HH", msg_id, len(payload)) + payload


def cmd_self_test(args) -> int:
    """Prove the verdict logic without a live client: synthetic captures, known verdicts."""
    import tempfile

    # --- PowerShell JSON parsing (the bug that made the process check blind) ---
    parse_cases = [
        ('{"Id":10540,"Path":"C:\\\\x\\\\GF2_Exilium.exe"}', 1,
         "single object → one-item list"),
        ('[{"Id":1},{"Id":2}]', 2, "array stays an array"),
        ('warning: something\n[{"Id":7}]', 1, "leading noise is skipped"),
        ('', 0, "empty → empty"),
        ('not json at all', 0, "garbage → empty"),
    ]
    failures = 0
    for payload, expected, label in parse_cases:
        got = len(parse_ps(payload))
        ok = got == expected
        failures += 0 if ok else 1
        print(f"[{'PASS' if ok else 'FAIL'}] parse_ps: {label:<38} expected {expected} got {got}")

    # --- guard logic: what we may capture, and where we refuse to look ---
    guard_cases = [
        ("standalone classifies as standalone",
         classify_client(r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium.exe"), "standalone"),
        ("Steam classifies as steam",
         classify_client(r"C:\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe"), "steam"),
        ("Steam is capturable (passive only)",
         can_capture(classify_client(r"C:\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe")),
         True),
        ("unknown install is refused",
         can_capture(classify_client(r"C:\Windows\System32\notepad.exe")), False),
        ("CN classifies as its own kind",
         classify_client(r"F:\EXILIUM CN\GF2Exilium\GF2 Game\GF2_Exilium.exe"), "cn"),
        ("CN is capturable but must never be read as Darkwinter",
         can_capture(classify_client(r"F:\EXILIUM CN\GF2Exilium\GF2 Game\GF2_Exilium.exe")), True),
        ("empty path is unknown", classify_client(""), "unknown"),
        ("State 5 normalises to Established", norm_state(5), "Established"),
        ("State 100 normalises to Bound", norm_state(100), "Bound"),
        ("numeric 5 counts as established", established({"state": 5}), True),
        ("Bound does not count as established", established({"state": 100}), False),
        ("capacity: 18 MB/s, 1 GB used of 4 GB ≈ 179 s",
         round(capacity(18e6, 1024**3, 4096)[0]), 179),
        ("capacity: full log has no headroom", capacity(18e6, 4096 * 1024**2 + 1, 4096)[0], 0.0),
        ("capacity: no rate → infinite headroom", capacity(0, 1024, 4096)[0], float("inf")),
        ("127.0.0.1 is loopback", is_loopback("127.0.0.1"), True),
        ("TUN gateway is not loopback", is_loopback("172.18.0.1"), False),
        ("tunnel adapter is found",
         (find_tun([{"id": 60, "name": "Intel Ethernet", "detail": "", "raw": ""},
                    {"id": 10, "name": "WireSock Virtual Adapter", "detail": "", "raw": ""}]) or {}).get("id"), 10),
        ("physical-only list finds no tunnel",
         find_tun([{"id": 60, "name": "Intel Ethernet", "detail": "", "raw": ""}]), None),
    ]
    for label, got, expected in guard_cases:
        ok = got == expected
        failures += 0 if ok else 1
        print(f"[{'PASS' if ok else 'FAIL'}] guard: {label:<38} expected {expected!r} got {got!r}")

    cases = []

    def small_ok(tmp: str):
        # two messages, one > 256 B so it exercises the length mask
        body_big = _packet(11101, b"\x0a\x05" + b"\x01" * 300)
        stream = _gf2_message(1, _packet(10001)) + _gf2_message(2, body_big)
        payloads = [stream[i:i + 1400] for i in range(0, len(stream), 1400)]
        frames = [_eth_tcp(50000, 7001, 1000 + i * 1400, p) for i, p in enumerate(payloads)]
        path = os.path.join(tmp, "ok.pcapng")
        _build_pcapng(path, frames)
        return path, {"packets": len(frames), "drops": 0}, 7001, "usable"

    cases.append(("clean capture → usable", small_ok))

    def tls_only(tmp: str):
        frames = [_eth_tcp(50000, 443, 1000 + i, b"\x16\x03\x01" + b"\x00" * 40) for i in range(20)]
        path = os.path.join(tmp, "tls.pcapng")
        _build_pcapng(path, frames)
        return path, {"packets": len(frames), "drops": 0}, 7001, "unusable"

    cases.append(("443-only capture → unusable", tls_only))

    def empty(tmp: str):
        path = os.path.join(tmp, "empty.pcapng")
        _build_pcapng(path, [])
        return path, {"packets": 0, "drops": 0}, 7001, "unusable"

    cases.append(("0 packets → unusable", empty))

    def lossy(tmp: str):
        path, counts, port, _ = small_ok(tmp)
        return path, {"packets": counts["packets"], "drops": 884}, port, "partial"

    cases.append(("drops > 0 → partial", lossy))

    def tiny(tmp: str):
        # body under 256 B: no mask, valid framing, but only small payloads
        body = _packet(10105) + _packet(10106, b"\x08\x01")
        stream = _gf2_message(1, body)
        frames = [_eth_tcp(50000, 7001, 5000, stream)]
        path = os.path.join(tmp, "tiny.pcapng")
        _build_pcapng(path, frames)
        return path, {"packets": 1, "drops": 0}, 7001, "partial"

    cases.append(("tiny-only payloads → partial", tiny))

    def wrong_port(tmp: str):
        body = _gf2_message(1, _packet(11101, b"\x01" * 300))
        frames = [_eth_tcp(50000, 7001, 1, body)]
        path = os.path.join(tmp, "wrongport.pcapng")
        _build_pcapng(path, frames)
        return path, {"packets": 1, "drops": 0}, 7016, "unusable"

    cases.append(("game port mismatch → unusable", wrong_port))

    with tempfile.TemporaryDirectory(prefix="ntr-selftest-") as tmp:
        for name, builder in cases:
            path, counts, port, expected = builder(tmp)
            scan = quick_scan(path, port)
            got, reasons = verdict_for(counts, scan, {"game_port": port})
            ok = got == expected
            failures += 0 if ok else 1
            print(f"[{'PASS' if ok else 'FAIL'}] {name:<34} expected {expected:<8} got {got:<8}"
                  + ("" if ok else f"  reasons={reasons}"))
            if ok and args.verbose:
                for r in reasons:
                    print(f"         · {r}")
    total = len(cases) + len(parse_cases) + len(guard_cases)
    print(f"\n{total - failures}/{total} self-tests passed")

    if args.plumbing:
        failures += plumbing_test(args.comp)

    return EXIT_OK if failures == 0 else EXIT_REFUSED


def plumbing_test(comp_id: int | None = None) -> int:
    """Exercise the real Windows plumbing and assert an UNUSABLE verdict.

    This can never be mistaken for a real capture: the assertion is that an idle adapter yields
    no GF2 messages. It proves elevation, component discovery, pktmon start/stop, etl2pcap, the
    pcap reader and `parse_etl2pcap`'s wording all work — the parts a self-test on synthetic files
    cannot reach.
    """
    import tempfile

    print("\nplumbing test (real pktmon, ~6 s, discarded)")
    if not is_admin():
        print("[SKIP] not elevated")
        return 1
    comps = pktmon_components()
    if not comps:
        print("[FAIL] `pktmon component list` returned nothing")
        return 1
    if comp_id:
        target = next((c for c in comps if c["id"] == comp_id), None)
        if not target:
            print(f"[FAIL] no component with id {comp_id}")
            return 1
    else:
        # Prefer an adapter that can actually carry traffic: one with a MAC address is physical.
        # A tunnel adapter with no session is silent, which still proves the pipeline but does
        # not exercise the pcap reader on real frames.
        with_mac = [c for c in comps if re.search(r"\b[0-9A-F]{2}(-[0-9A-F]{2}){5}\b", c["raw"], re.I)]
        target = (with_mac or [find_tun(comps)] or comps)[0]
    if not target:
        print("[FAIL] no network component found")
        return 1
    print(f"       adapter {target['id']} — {target['name']}")
    pktmon = getattr(shutil, "which", lambda _x: _x)("pktmon")
    if not pktmon:
        print("[FAIL] pktmon not found on PATH")
        return 1
    failures = 0
    with tempfile.TemporaryDirectory(prefix="ntr-plumbing-") as tmp:
        etl = os.path.join(tmp, "p.etl")
        pcap = os.path.join(tmp, "p.pcap")
        run(["pktmon", "stop"])
        run(["pktmon", "filter", "remove"])
        rc, out = run(["pktmon", "start", "--capture", "--comp", str(target["id"]),
                       "--pkt-size", "0", "--file-size", "32", "-f", etl])
        if rc != 0:
            print(f"[FAIL] pktmon start (exit {rc}) {out.strip()[:200]}")
            return 1
        time.sleep(6)
        run(["pktmon", "stop"])
        rc, out = run(["pktmon", "etl2pcap", etl, "-o", pcap], timeout=300)
        if rc != 0 or not os.path.exists(pcap):
            print(f"[FAIL] etl2pcap (exit {rc}) {out.strip()[:300]}")
            return 1
        counts = parse_etl2pcap(out)
        ok_counts = "packets" in counts
        failures += 0 if ok_counts else 1
        print(f"[{'PASS' if ok_counts else 'FAIL'}] parse_etl2pcap              {counts}")
        scan = quick_scan(pcap, None)
        verdict, reasons = verdict_for(counts, scan, {})
        ok = verdict != "usable"
        failures += 0 if ok else 1
        print(f"[{'PASS' if ok else 'FAIL'}] idle adapter is not usable   verdict={verdict} "
              f"({scan['frames']} frames, {len(scan['ports'])} ports, {scan['messages']} GF2 msgs)")
        for r in reasons[:2]:
            print(f"       · {r}")
    return failures


# ------------------------------------------------------------------------------ main


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="GF2 capture preflight/postflight")
    ap.add_argument("--out", default=DEFAULT_OUT,
                    help=f"session root (default {DEFAULT_OUT}; kept outside the repo)")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("probe", help="readiness report; starts nothing")
    p.add_argument("--comp", type=int, help="override the adapter id")
    p.set_defaults(func=cmd_probe)

    a = sub.add_parser("arm", help="validate, start pktmon, prove traffic")
    a.add_argument("--name", default="session")
    a.add_argument("--comp", type=int, help="adapter id (default: the tunnel adapter)")
    a.add_argument("--settle", type=int, default=30, help="seconds to prove traffic (default 30)")
    a.add_argument("--file-size-mb", type=int, default=4096)
    a.add_argument("--force", action="store_true", help="abandon an already-armed session")
    a.add_argument("--no-filter", action="store_true",
                   help="capture all traffic instead of only the resolved game port")
    a.add_argument("--wait-peer", type=int, default=0,
                   help="wait up to N seconds for a client with a game socket before arming")
    a.set_defaults(func=cmd_arm)

    m = sub.add_parser("mark", help="append a timestamped screen marker")
    m.add_argument("label")
    m.add_argument("--session")
    m.set_defaults(func=cmd_mark)

    s = sub.add_parser("status", help="state of the armed session")
    s.add_argument("--session")
    s.set_defaults(func=cmd_status)

    t = sub.add_parser("stop", help="stop, convert, verdict")
    t.add_argument("--session")
    t.add_argument("--force", action="store_true")
    t.set_defaults(func=cmd_stop)

    st = sub.add_parser("self-test", help="verdict logic against synthetic captures")
    st.add_argument("--verbose", action="store_true")
    st.add_argument("--comp", type=int, help="adapter id for --plumbing (default: a physical one)")
    st.add_argument("--plumbing", action="store_true",
                    help="also exercise real pktmon for ~6 s (admin; asserts an unusable verdict)")
    st.set_defaults(func=cmd_self_test)

    args = ap.parse_args(argv)
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
