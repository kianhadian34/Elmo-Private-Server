#!/usr/bin/env python3
"""ntrlog - triage for GF2 client (`Player.log`) and server (Serilog) logs.

Four questions, one command each:

  fingerprint  which install wrote this Player.log?  (two GF2 installs share one file)
  exceptions   what is failing, grouped by stack signature rather than by line
  diff         what is failing in B that was not failing in A
  server       which `CS_*` requests were never answered, and which are retry storms

Design contract (docs/tools/ntrlog.md):

  * a signature is derived from the *stable* parts of a stack (type + obfuscated frames),
    never from line numbers, `[0x...]` addresses or argument lists,
  * `fingerprint` reports *every* install it finds and refuses to claim a single one when a
    log contains more than one - the shared `LocalLow/SunBorn/EXILIUM/Player.log` is
    last-writer-wins, so an unattributed log is the normal failure, not a rare one,
  * nothing is written: every command is read-only.

Exit codes: 0 clean / success · 1 findings (exceptions, unanswered requests, drift) · 2 refused.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import sys
from collections import Counter, OrderedDict
from dataclasses import dataclass, field
from typing import Any

EXC_RE = re.compile(r"^(?P<type>[A-Za-z_][\w.<>`]*Exception)\b\s*:?")
PARAM_RE = re.compile(r"^(Parameter name|Actual value|Object name)\b", re.I)
FILENAME_RE = re.compile(r"^\(Filename: .*Line: \d+\)$")
ADDR_RE = re.compile(r"\[0x[0-9a-fA-F]+\]")
ARGS_RE = re.compile(r"\([^()]*\)")
ANGLE_RE = re.compile(r"<[^<>]*>")
NUM_RE = re.compile(r"\b\d{2,}\b")
PATH_RE = re.compile(r"[A-Za-z]:[\\/][^\s\"']+")

INSTALL_RE = re.compile(r"Discovering subsystems at path (?P<root>[A-Za-z]:[\\/].*?)[\\/]GF2_Exilium_Data")
GATE_RE = re.compile(r"version=(?P<version>[\d.]+)&type_id=\d+&game_channel_id=(?P<channel>\d+)")
HOST_RE = re.compile(r"gf2-zoneinfo-(?P<region>[a-z]+)\.(?P<domain>sunborngame|haoplay)\.com")
ENGINE_RE = re.compile(r"Initialize engine version: (?P<engine>[\d.a-z]+)")

SRV_RECV_RE = re.compile(r"Received .*?raw msg id (?P<id>\d+).*?proto (?P<proto>\w+)")
SRV_SEND_RE = re.compile(r"Sending .*?raw msg id (?P<id>\d+).*?proto (?P<proto>\w+)")
SRV_TIME_RE = re.compile(r"^\[(?P<time>\d{2}:\d{2}:\d{2}) ")

PUBLISHERS = {
    ("sunborngame", "5"): "Darkwinter (standalone Global) - the build we emulate",
    ("haoplay", "10001"): "Haoplay (Steam retail) - reference only",
}

# A hooked client logs the gate call with no host (the URL is rewritten before it is logged),
# so the channel id has to be enough on its own - measured on the live 3.0.5400 log.
CHANNEL_PUBLISHERS = {
    "5": "Darkwinter (standalone Global) - the build we emulate",
    "10001": "Haoplay (Steam retail) - reference only",
}


class Refused(Exception):
    pass


# --------------------------------------------------------------------------- Player.log


@dataclass
class Block:
    line: int                  # 1-based line number of the message
    message: str
    stack: list[str] = field(default_factory=list)
    kind: str = ""             # exception | error | warning | log
    signature: str = ""

    @property
    def detail(self) -> str:
        return self.stack[0] if self.stack else ""

    def sample(self, n: int = 4) -> list[str]:
        return [self.message] + self.stack[:n]


def parse_player_log(text: str) -> list[Block]:
    """Split a Unity log into message blocks. A block ends at a blank line."""
    lines = text.splitlines()
    blocks: list[Block] = []
    i = 0
    while i < len(lines):
        if not lines[i].strip():
            i += 1
            continue
        start = i
        body: list[str] = []
        while i < len(lines) and lines[i].strip():
            if FILENAME_RE.match(lines[i].strip()):
                i += 1
                continue
            body.append(lines[i].rstrip())
            i += 1
        if not body:
            continue
        blk = Block(line=start + 1, message=body[0], stack=body[1:])
        joined = "\n".join(blk.stack)
        m = EXC_RE.match(blk.message.strip())
        if m:
            blk.kind = "exception"
            # the exception type, and any "Parameter name:" continuation on the next line(s)
            extra = ""
            for line in body[1:3]:
                if PARAM_RE.match(line.strip()):
                    extra = line.strip()
                    break
            blk.signature = frame_signature(m.group("type"), blk.stack, extra)
        elif "UnityEngine.Debug:LogError" in joined:
            blk.kind = "error"
            blk.signature = message_signature(blk.message, blk.stack)
        elif "UnityEngine.Debug:LogWarning" in joined:
            blk.kind = "warning"
            blk.signature = message_signature(blk.message, blk.stack)
        else:
            blk.kind = "log"
        blocks.append(blk)
    return blocks


def normalize_frame(line: str) -> str:
    s = line.strip()
    s = s.split(" in ")[0]
    s = ADDR_RE.sub("", s)
    s = ARGS_RE.sub("", s)        # drop argument lists
    s = ANGLE_RE.sub("", s)
    s = s.rstrip(":").strip()
    return s


BOILERPLATE = ("UnityEngine.", "Sentry.", "System.", "Google.", "DG.Tweening", "Steamworks.")


def frame_signature(exc_type: str, stack: list[str], extra: str) -> str:
    frames: list[str] = []
    for line in stack:
        if not line.strip() or PARAM_RE.match(line.strip()):
            continue
        f = normalize_frame(line)
        if not f or f.startswith(BOILERPLATE):
            continue
        if f not in frames:
            frames.append(f)
        if len(frames) >= 5:
            break
    parts = [exc_type] + frames
    if extra:
        parts.append(extra)
    raw = " | ".join(parts)
    return raw


def message_signature(message: str, stack: list[str]) -> str:
    base = PATH_RE.sub("<path>", message.strip())
    base = NUM_RE.sub("<n>", base)
    frames = [normalize_frame(l) for l in stack if l.strip()]
    frames = [f for f in frames if f and not f.startswith(BOILERPLATE)][:3]
    return " | ".join([base] + frames)


def group(blocks: list[Block], kinds: tuple[str, ...]) -> list[tuple[str, list[Block]]]:
    groups: "OrderedDict[str, list[Block]]" = OrderedDict()
    for b in blocks:
        if b.kind in kinds:
            groups.setdefault(b.signature or f"{b.kind}: {b.message[:60]}", []).append(b)
    return sorted(groups.items(), key=lambda kv: (-len(kv[1]), kv[0]))


def fingerprint_text(blocks: list[Block], raw: str) -> dict[str, Any]:
    roots = sorted({m.group("root").replace("\\", "/") for m in INSTALL_RE.finditer(raw)})
    gates = [(m.group("version"), m.group("channel")) for m in GATE_RE.finditer(raw)]
    hosts = sorted({f'{m.group("region")}.{m.group("domain")}' for m in HOST_RE.finditer(raw)})
    engines = sorted({m.group("engine") for m in ENGINE_RE.finditer(raw)})
    combos = sorted(set(gates))
    classifications = []
    for version, channel in combos:
        for host in hosts or [""]:
            domain = host.split(".")[-1] if host else ""
            label = PUBLISHERS.get((domain, channel)) or CHANNEL_PUBLISHERS.get(channel)
            classifications.append({"version": version, "channel": channel, "host": host or None,
                                    "publisher": label or "unrecognised combination"})
    warnings: list[str] = []
    if len(roots) > 1:
        warnings.append(f"{len(roots)} install roots appear in one log - mixed writers")
    if len(combos) > 1:
        warnings.append(f"{len(combos)} distinct version/channel pairs appear in one log - mixed writers")
    if not roots:
        warnings.append("no install path found - this is not a GF2 Player.log, or it was truncated")
    if not combos:
        warnings.append("no gate URL found - the client never reached the point of asking for a gate")
    return {"install_roots": roots, "engine": engines, "gate": combos, "hosts": hosts,
            "classification": classifications, "warnings": warnings,
            "exceptions": sum(1 for b in blocks if b.kind == "exception"),
            "errors": sum(1 for b in blocks if b.kind == "error"),
            "warnings_logged": sum(1 for b in blocks if b.kind == "warning")}


# --------------------------------------------------------------------------- server log


def base_name(proto: str) -> str:
    name = proto
    for prefix in ("MsgCs", "MsgSc", "MsgSC", "CS_", "SC_"):
        if name.startswith(prefix):
            name = name[len(prefix):]
            break
    return name


@dataclass
class RequestStats:
    cs_ids: Counter = field(default_factory=Counter)      # raw id
    sc_ids: Counter = field(default_factory=Counter)
    cs_proto: dict[int, str] = field(default_factory=dict)
    sc_proto: dict[int, str] = field(default_factory=dict)

    def add(self, proto: str, raw_id: int, direction: str) -> None:
        if direction == "cs":
            self.cs_ids[raw_id] += 1
            self.cs_proto.setdefault(raw_id, proto)
        else:
            self.sc_ids[raw_id] += 1
            self.sc_proto.setdefault(raw_id, proto)


def parse_server_log(text: str) -> RequestStats:
    stats = RequestStats()
    for line in text.splitlines():
        m = SRV_RECV_RE.search(line)
        if m:
            stats.add(m.group("proto"), int(m.group("id")), "cs")
            continue
        m = SRV_SEND_RE.search(line)
        if m:
            stats.add(m.group("proto"), int(m.group("id")), "sc")
    return stats


def paired_view(stats: RequestStats) -> dict[str, dict[str, Any]]:
    """Pair by base name: MsgCsLogin (10001) answered by MsgScLogin (10002)."""
    out: dict[str, dict[str, Any]] = {}
    for raw_id, count in stats.cs_ids.items():
        base = base_name(stats.cs_proto[raw_id])
        entry = out.setdefault(base, {"cs": 0, "sc": 0, "ids": set(), "sc_ids": set()})
        entry["cs"] += count
        entry["ids"].add(raw_id)
    for raw_id, count in stats.sc_ids.items():
        base = base_name(stats.sc_proto[raw_id])
        entry = out.setdefault(base, {"cs": 0, "sc": 0, "ids": set(), "sc_ids": set()})
        entry["sc"] += count
        entry["sc_ids"].add(raw_id)
    return out


# --------------------------------------------------------------------------- commands


def read(p: str) -> str:
    if not os.path.exists(p):
        raise Refused(f"no such log: {p}")
    try:
        with open(p, "r", encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except PermissionError:
        raise Refused(f"{p} is locked - close the client before reading it")


def cmd_fingerprint(args) -> int:
    raw = read(args.log)
    blocks = parse_player_log(raw)
    fp = fingerprint_text(blocks, raw)
    if args.json:
        print(json.dumps(fp, indent=2))
    else:
        print(f"lines        {len(raw.splitlines()):,}")
        print(f"engine       {', '.join(fp['engine']) or 'unknown'}")
        print(f"install      {', '.join(fp['install_roots']) or 'NOT FOUND'}")
        print(f"gate         {', '.join(f'{v} channel {c}' for v, c in fp['gate']) or 'none'}")
        print(f"hosts        {', '.join(fp['hosts']) or 'none'}")
        for c in fp["classification"]:
            print(f"->           {c['publisher']}   ({c['version']} ch {c['channel']})")
        print(f"blocks       {len(blocks):,}  exceptions {fp['exceptions']}  errors {fp['errors']}  warnings {fp['warnings_logged']}")
        for w in fp["warnings"]:
            print(f"WARN         {w}")
    return 0 if not fp["warnings"] or args.force else (1 if fp["install_roots"] else 2)


def cmd_exceptions(args) -> int:
    raw = read(args.log)
    blocks = parse_player_log(raw)
    kinds = ("exception",) if args.kind == "exception" else (
        ("warning",) if args.kind == "warning" else ("error",) if args.kind == "error" else
        ("exception", "error", "warning"))
    groups = group(blocks, kinds)
    if args.min_count:
        groups = [(s, g) for s, g in groups if len(g) >= args.min_count]
    print(f"{len(blocks):,} blocks | {sum(len(g) for _, g in groups)} matching | {len(groups)} signature(s)\n")
    for sig, items in groups[: args.top]:
        first = items[0]
        print(f"x{len(items):<4} {sig}")
        print(f"      first at line {first.line}"
              + (f", last at line {items[-1].line}" if len(items) > 1 else ""))
        for line in first.sample(args.show):
            print(f"        {line}")
        print()
    remaining = len(groups) - args.top
    if remaining > 0:
        print(f"... {remaining} more signature(s), raise --top to see them")
    return 0 if not groups else 1


def cmd_diff(args) -> int:
    a_blocks = parse_player_log(read(args.a))
    b_blocks = parse_player_log(read(args.b))
    a = {sig: len(items) for sig, items in group(a_blocks, ("exception", "error", "warning"))}
    b = {sig: len(items) for sig, items in group(b_blocks, ("exception", "error", "warning"))}
    only_b = [(sig, b[sig]) for sig in b if sig not in a]
    only_a = [(sig, a[sig]) for sig in a if sig not in b]
    changed = [(sig, a[sig], b[sig]) for sig in b if sig in a and a[sig] != b[sig]]
    print(f"a {args.a}: {len(a)} signature(s)")
    print(f"b {args.b}: {len(b)} signature(s)")
    for title, rows in (("only in b (new)", only_b), ("only in a (gone)", only_a)):
        print(f"\n{title}: {len(rows)}")
        for sig, n in rows[: args.top]:
            print(f"  x{n:<4} {sig}")
    print(f"\ncount changed: {len(changed)}")
    for sig, na, nb in changed[: args.top]:
        print(f"  {na} -> {nb}  {sig}")
    return 0 if not (only_b or only_a or changed) else 1


def cmd_server(args) -> int:
    stats = parse_server_log(read(args.log))
    view = paired_view(stats)
    rows = []
    for base, e in view.items():
        unanswered = max(0, e["cs"] - e["sc"])
        rows.append((base, e["cs"], e["sc"], unanswered, sorted(e["ids"]), sorted(e["sc_ids"])))
    rows.sort(key=lambda r: (-r[3], -r[1], r[0]))
    print(f"requests {sum(r[1] for r in rows):,} | responses {sum(r[2] for r in rows):,} | "
          f"{len(rows)} exchange(s)\n")
    print(f"{'exchange':<28} {'CS':>5} {'SC':>5} {'unanswered':>10}  ids")
    for base, cs, sc, unanswered, ids, sc_ids in rows[: args.top]:
        flag = "  <<<" if unanswered else ""
        print(f"{base:<28} {cs:>5} {sc:>5} {unanswered:>10}  {ids[:4]}{flag}")
    storms = [(b, cs, sc) for b, cs, sc, u, _, _ in rows if sc == 0 and cs >= args.storm]
    silent = [(b, cs, sc, ids) for b, cs, sc, u, ids, _ in rows if u and sc and cs > sc]
    if storms:
        print(f"\nretry storms (CS >= {args.storm}, zero responses): {len(storms)}")
        for b, cs, sc in storms[: args.top]:
            print(f"  {b}: {cs} requests, 0 responses")
    if silent:
        print(f"\npartial answers (some requests never answered): {len(silent)}")
        for b, cs, sc, ids in silent[: args.top]:
            print(f"  {b}: {cs} CS vs {sc} SC  ids {ids}")
    total_unanswered = sum(r[3] for r in rows)
    return 0 if total_unanswered == 0 else 1


# --------------------------------------------------------------------------- self-test


def verify(verbose: bool = True) -> int:
    cases: list[tuple[str, bool, str]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        cases.append((name, ok, detail))
        if verbose:
            print(f"  {'PASS' if ok else 'FAIL'}  {name}{'  - ' + detail if detail else ''}")

    player = """Initialize engine version: 2019.4.40f1 (ffc62b691db5)
[Subsystems] Discovering subsystems at path F:/Games/GF2 Game/GF2_Exilium_Data/UnitySubsystems
设置Gate地址：https://gf2-zoneinfo-us.sunborngame.com/zone/gatelist?version=3.0.5400.0.0&type_id=3&game_channel_id=5

System.ArgumentOutOfRangeException: Specified argument was out of the range of valid values.
Parameter name: index
UnityEngine.Debug:LogError(Object)
DHMLCLBBMPB:DGBJPKONJHD(UInt16, IMessage)
JBCJIKJNKCF:NJCDBMBMKHC(UInt16, Int32, IMessage)
GameRoot:Update()

(Filename: Line: 39)

System.ArgumentOutOfRangeException: Specified argument was out of the range of valid values.
Parameter name: index
UnityEngine.Debug:LogError(Object)
DHMLCLBBMPB:DGBJPKONJHD(UInt16, IMessage) [0x00012]
JBCJIKJNKCF:NJCDBMBMKHC(UInt16, Int32, IMessage)
GameRoot:Update()

(Filename: Line: 41)

NullReferenceException: Object reference not set to an instance of an object.
NELMAJAAKCN+FDPKDKNNLMA:ONMGPLENGPE()
NELMAJAAKCN:MAPDBNEMJMJ(Int32)
GameRoot:Update()
"""
    blocks = parse_player_log(player)
    fp = fingerprint_text(blocks, player)
    check("fingerprint finds the install root", fp["install_roots"] == ["F:/Games/GF2 Game"], str(fp["install_roots"]))
    check("fingerprint reads version and channel", fp["gate"] == [("3.0.5400.0.0", "5")], str(fp["gate"]))
    check("channel 5 + sunborngame is Darkwinter",
          "Darkwinter" in (fp["classification"][0]["publisher"] if fp["classification"] else ""))
    check("clean log raises no warnings", not fp["warnings"], str(fp["warnings"]))

    exc = group(blocks, ("exception",))
    check("two identical stacks collapse to one signature", len(exc) == 2 and len(exc[0][1]) == 2,
          f"{len(exc)} signature(s), biggest {len(exc[0][1])}")
    check("line numbers and [0x..] do not split signatures", len(exc[0][1]) == 2)
    check("different exception type is a different signature",
          any("NullReferenceException" in sig for sig, _ in exc))

    haoplay = player.replace("sunborngame", "haoplay").replace("game_channel_id=5", "game_channel_id=10001")
    check("channel 10001 + haoplay is Haoplay",
          "Haoplay" in fingerprint_text(parse_player_log(haoplay), haoplay)["classification"][0]["publisher"])

    mixed = player + "\n[Subsystems] Discovering subsystems at path C:/Steam/GF2_Exilium_Data/UnitySubsystems\n"
    mfp = fingerprint_text(parse_player_log(mixed), mixed)
    check("mixed writers are flagged", any("install roots" in w for w in mfp["warnings"]), str(mfp["warnings"]))

    server = "\n".join([
        "[15:26:50 INF] Received sequenced packet raw msg id 10001, resolved msg id MsgCsLogin (10001), proto CS_Login",
        "[15:26:52 INF] Sending sequenced packet raw msg id 10002, resolved msg id MsgScLogin (10002), proto SC_Login",
        "[15:26:53 INF] Received ranked packet raw msg id 11026, resolved msg id MsgCsGunWeaponLvUp (11026), proto CS_GunWeaponLvUp",
        "[15:26:54 INF] Received ranked packet raw msg id 11026, resolved msg id MsgCsGunWeaponLvUp (11026), proto CS_GunWeaponLvUp",
        "[15:26:55 INF] Received ranked packet raw msg id 11026, resolved msg id MsgCsGunWeaponLvUp (11026), proto CS_GunWeaponLvUp",
        "[15:26:56 INF] Received ranked packet raw msg id 11189, resolved msg id MsgCsFoo (11189), proto CS_Foo",
        "[15:26:57 INF] Sending ranked packet raw msg id 11190, resolved msg id MsgScFoo (11190), proto SC_Foo",
        "[15:26:58 INF] Received ranked packet raw msg id 11189, resolved msg id MsgCsFoo (11189), proto CS_Foo",
    ])
    stats = parse_server_log(server)
    view = paired_view(stats)
    check("CS/SC pair by name", view["Login"]["cs"] == 1 and view["Login"]["sc"] == 1, str(view.get("Login")))
    check("retry storm detected (3 CS, 0 SC)",
          view["GunWeaponLvUp"]["cs"] == 3 and view["GunWeaponLvUp"]["sc"] == 0)
    check("partial answer counted", view["Foo"]["cs"] == 2 and view["Foo"]["sc"] == 1 and
          view["Foo"]["cs"] - view["Foo"]["sc"] == 1, str(view.get("Foo")))

    # --- fixtures: committed logs, so the known answers run on a fresh clone ---
    fx = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "captures", "logs")
    player_fx = os.path.abspath(os.path.join(fx, "player-darkwinter-3.0.5400.log"))
    server_fx = os.path.abspath(os.path.join(fx, "server-stageinto-silent.log"))

    if os.path.exists(player_fx):
        raw = read(player_fx)
        fblocks = parse_player_log(raw)
        ffp = fingerprint_text(fblocks, raw)
        check("fixture: install root", ffp["install_roots"] == ["F:/Exilium Standalone Global/GF2Exilium/GF2 Game"],
              str(ffp["install_roots"]))
        check("fixture: gate version + channel", ffp["gate"] == [("3.0.5400.0.0", "5")], str(ffp["gate"]))
        check("fixture: classified Darkwinter",
              bool(ffp["classification"]) and "Darkwinter" in ffp["classification"][0]["publisher"])
        sigs = dict(group(fblocks, ("exception",)))
        check("fixture: 'Parameter name: index' is its own signature",
              any("ArgumentOutOfRangeException" in s and "Parameter name: index" in s for s in sigs),
              f"{len(sigs)} signature(s)")
        check("fixture: ArgumentException is a separate signature",
              any(s.startswith("System.ArgumentException") for s in sigs)
              and not any(s.startswith("System.ArgumentException") and "Parameter name: index" in s for s in sigs),
              f"{len(sigs)} signature(s)")
    else:
        check("fixture: player log present", False, player_fx)

    if os.path.exists(server_fx):
        stats = parse_server_log(read(server_fx))
        view = paired_view(stats)
        check("fixture: CS_StageInto never answered",
              view.get("StageInto", {}).get("cs") == 2 and view.get("StageInto", {}).get("sc") == 0,
              str(view.get("StageInto", {}).get("cs")))
        check("fixture: ClientDataUpload is a 6-request storm",
              view.get("ClientDataUpload", {}).get("cs") == 6 and view.get("ClientDataUpload", {}).get("sc") == 0)
        check("fixture: StageRecord is a partial answer",
              view.get("StageRecord", {}).get("cs", 0) > view.get("StageRecord", {}).get("sc", 0),
              f"{view.get('StageRecord', {}).get('cs')} CS vs {view.get('StageRecord', {}).get('sc')} SC")
        check("fixture: Login is balanced",
              view.get("Login", {}).get("cs") == 1 and view.get("Login", {}).get("sc") == 1)
    else:
        check("fixture: server log present", False, server_fx)

    live = os.environ.get("NTRLOG_PLAYER")
    if live and os.path.exists(live):
        raw = read(live)
        lblocks = parse_player_log(raw)
        lfp = fingerprint_text(lblocks, raw)
        check("live log is a GF2 log", bool(lfp["install_roots"]), str(lfp["install_roots"]))
        check("live log classified", any("Darkwinter" in (c["publisher"] or "") for c in lfp["classification"])
              or any("Haoplay" in (c["publisher"] or "") for c in lfp["classification"]),
              str(lfp["classification"]))
        check("live log yields at least one signature", len(group(lblocks, ("exception", "error", "warning"))) >= 1)

    failed = [c for c in cases if not c[1]]
    print(f"\n{len(cases) - len(failed)}/{len(cases)} checks passed")
    return 0 if not failed else 2


# --------------------------------------------------------------------------- cli


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="ntrlog", description="GF2 client/server log triage")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("fingerprint", help="which install wrote this Player.log?")
    p.add_argument("log")
    p.add_argument("--json", action="store_true")
    p.add_argument("--force", action="store_true", help="exit 0 even when warnings are raised")
    p.set_defaults(func=cmd_fingerprint)

    p = sub.add_parser("exceptions", help="group failures by stack signature")
    p.add_argument("log")
    p.add_argument("--kind", choices=["exception", "error", "warning", "all"], default="all")
    p.add_argument("--top", type=int, default=10)
    p.add_argument("--show", type=int, default=4, help="sample lines per signature")
    p.add_argument("--min-count", type=int, default=0)
    p.set_defaults(func=cmd_exceptions)

    p = sub.add_parser("diff", help="signatures that appeared or vanished between two logs")
    p.add_argument("a")
    p.add_argument("b")
    p.add_argument("--top", type=int, default=10)
    p.set_defaults(func=cmd_diff)

    p = sub.add_parser("server", help="unanswered CS requests and retry storms")
    p.add_argument("log")
    p.add_argument("--top", type=int, default=15)
    p.add_argument("--storm", type=int, default=3, help="requests with zero responses to count as a storm")
    p.set_defaults(func=cmd_server)

    p = sub.add_parser("verify", help="known-answer self-test")
    p.set_defaults(func=lambda a: verify())

    args = ap.parse_args(argv)
    try:
        return args.func(args)
    except Refused as exc:
        print(f"refused: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
