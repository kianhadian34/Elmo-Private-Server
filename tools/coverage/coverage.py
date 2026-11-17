#!/usr/bin/env python3
"""coverage - how much of the client's protocol do we actually answer?

import re
Three lists, one question:

  1. `MsgId.cs`      the enum the server dispatches on - 2,294 members, only 182 of which
                     carry an explicit number; every other id is C# auto-increment
  2. `GF2_deobfuscated.proto`  the message universe the client actually speaks (CS_/SC_ pairs)
  3. `GF2DeobfuscatedTcp.cs`   the generated `[PacketHandler(MsgId.X)]` map (what is *routed*)
     `Handlers/*.cs`            the methods that are *overridden* (what is *implemented*)

`coverage` computes the enum numbering, joins the three, and reports the gaps. Measuring against
`MsgId.cs` alone is circular: the enum only names ids we already knew about.

Exit codes: 0 report produced · 1 gaps found (unmapped or unimplemented) · 2 refused / fixture missing.
"""
from __future__ import annotations

import argparse
import glob
import json
import os
import re
import sys
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from typing import Any

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
MSGID = os.path.join(REPO, "ElmoSimulator.Common", "Protocol", "MsgId.cs")
PROTO = os.path.join(REPO, "ElmoSimulator.Common.Proto", "protos", "GF2_deobfuscated.proto")
# The .proto is gitignored (generated from the client), so a committed name index is the fallback that
# makes coverage reproducible on a fresh clone. Regenerate with `coverage index`.
PROTO_INDEX = os.path.join(os.path.dirname(os.path.abspath(__file__)), "proto-messages.txt")
# `ElmoSimulator.Common.Proto/tcp/` is gitignored as well (generated), so the routing map needs the same
# treatment: a committed index of "<MsgId member> <HandleXxx method>" lines.
ROUTING_INDEX = os.path.join(os.path.dirname(os.path.abspath(__file__)), "routing.txt")
TCP = os.path.join(REPO, "ElmoSimulator.Common.Proto", "tcp", "GF2DeobfuscatedTcp.cs")
HANDLERS = os.path.join(REPO, "ElmoSimulator.GameServer", "Handlers")


class Refused(Exception):
    pass


# --------------------------------------------------------------------------- parsers


def strip_comments(src: str) -> str:
    src = re.sub(r"/\*.*?\*/", "", src, flags=re.S)
    src = re.sub(r"//[^\n]*", "", src)
    return src


def parse_msgid(path: str) -> tuple[list[tuple[int, str]], int]:
    """Return [(id, name)] in declaration order plus the count of explicit numbers.

    C# rules apply: an explicit `= N` sets the counter, the next bare member is N+1.
    Comments are stripped first - a commented-out member would otherwise shift every id
    after it, which is the single most expensive mistake this tool exists to catch.
    """
    if not os.path.exists(path):
        raise Refused(f"enum not found: {path}")
    src = strip_comments(open(path, encoding="utf-8", errors="replace").read())
    if "enum MsgId" not in src:
        raise Refused(f"{path} does not contain `enum MsgId`")
    body = src[src.index("enum MsgId"):]
    body = body[body.index("{") + 1: body.rindex("}")]
    members: list[tuple[int, str]] = []
    explicit = 0
    value = -1
    for chunk in body.split(","):
        chunk = chunk.strip()
        if not chunk:
            continue
        m = re.match(r"([A-Za-z_]\w*)\s*(?:=\s*(-?\d+))?$", chunk)
        if not m:
            continue
        if m.group(2) is not None:
            value = int(m.group(2))
            explicit += 1
        else:
            value += 1
        members.append((value, m.group(1)))
    return members, explicit


def parse_proto(path: str) -> list[str]:
    """Prefer the generated .proto; fall back to the committed name index."""
    if os.path.exists(path):
        txt = open(path, encoding="utf-8", errors="replace").read()
        return re.findall(r"^message\s+([A-Za-z0-9_]+)", txt, re.M)
    if os.path.exists(PROTO_INDEX):
        with open(PROTO_INDEX, encoding="utf-8") as fh:
            return [l.strip() for l in fh if l.strip() and not l.startswith("#")]
    raise Refused(f"neither {path} nor {PROTO_INDEX} exists")


ATTR_RE = re.compile(
    r"PacketHandlerAttribute\(\s*global::ElmoSimulator\.Common\.Protocol\.MsgId\.(\w+)"
    r"(?:\s*,\s*global::ElmoSimulator\.Common\.Protocol\.MsgId\.(\w+))?\s*\)")
METHOD_AFTER_RE = re.compile(
    r"PacketHandlerAttribute\([^\n]*\n\s*(?:\[[^\]\n]*\]\s*)*public\s+(?:virtual|override)\s+"
    r"[\w<>.,\s]+?\s+(\w+)\s*\(")


@dataclass
class Mapped:
    req: str                    # MsgId member name, e.g. MsgCsLogin
    resp: str | None            # reply member name, or None (attribute passes only the request)
    method: str = ""            # Handle* method the attribute sits on
    implemented: bool = False
    file: str = ""


def parse_tcp(path: str, overrides: dict[str, str]) -> list[Mapped]:
    """Prefer the generated tcp layer; fall back to the committed routing index."""
    if not os.path.exists(path):
        if not os.path.exists(ROUTING_INDEX):
            raise Refused(f"neither {path} nor {ROUTING_INDEX} exists")
        entries: list[Mapped] = []
        with open(ROUTING_INDEX, encoding="utf-8") as fh:
            for line in fh:
                line = line.strip()
                if not line or line.startswith("#"):
                    continue
                parts = line.split()
                req, method = parts[0], (parts[1] if len(parts) > 1 else "")
                entries.append(Mapped(req=req, resp=None, method=method,
                                      implemented=method in overrides,
                                      file=overrides.get(method, "")))
        return entries
    txt = open(path, encoding="utf-8", errors="replace").read()
    methods = METHOD_AFTER_RE.findall(txt)
    entries: list[Mapped] = []
    for i, m in enumerate(re.finditer(ATTR_RE, txt)):
        req, resp = m.group(1), m.group(2) or None
        method = methods[i] if i < len(methods) else ""
        entries.append(Mapped(req=req, resp=resp, method=method,
                              implemented=method in overrides,
                              file=overrides.get(method, "")))
    return entries


def parse_handlers(directory: str) -> dict[str, str]:
    """method name -> file name, for overrides in the server handler assembly."""
    overrides: dict[str, str] = {}
    for f in sorted(glob.glob(os.path.join(directory, "*.cs"))):
        src = open(f, encoding="utf-8", errors="replace").read()
        for name in re.findall(r"override\s+[\w<>.,\s]+?\s+(\w+)\s*\(", src):
            overrides.setdefault(name, os.path.basename(f))
    return overrides


# --------------------------------------------------------------------------- model


@dataclass
class Model:
    members: list[tuple[int, str]]
    explicit: int
    proto: list[str]
    mapped: list[Mapped]
    overrides: dict[str, str]

    @property
    def ids(self) -> dict[str, int]:
        return {n: v for v, n in self.members}

    def load(self) -> None: ...


def build() -> Model:
    members, explicit = parse_msgid(MSGID)
    overrides = parse_handlers(HANDLERS)
    mapped = parse_tcp(TCP, overrides)
    return Model(members, explicit, parse_proto(PROTO), mapped, overrides)


def proto_for_member(name: str) -> str | None:
    """MsgCsLogin -> CS_Login ; MsgScSync -> SC_Sync ; MsgNone -> None"""
    if name.startswith("MsgCs"):
        return "CS_" + name[len("MsgCs"):]
    if name.startswith("MsgSc"):
        return "SC_" + name[len("MsgSc"):]
    return None


# --------------------------------------------------------------------------- commands


def cmd_sources(args) -> int:
    try:
        m = build()
    except Refused as exc:
        print(f"refused: {exc}", file=sys.stderr)
        return 2
    print(f"enum      {MSGID}")
    print(f"          {len(m.members)} members, {m.explicit} explicit, {len(m.members) - m.explicit} auto-numbered")
    print(f"proto     {PROTO if os.path.exists(PROTO) else PROTO_INDEX + ' (committed index)'}")
    cs = sum(1 for p in m.proto if p.startswith("CS_"))
    sc = sum(1 for p in m.proto if p.startswith("SC_"))
    print(f"          {len(m.proto)} messages: {cs} CS_, {sc} SC_, {len(m.proto) - cs - sc} obfuscated")
    print(f"routing   {TCP if os.path.exists(TCP) else ROUTING_INDEX + ' (committed index)'}")
    print(f"          {len(m.mapped)} [PacketHandler] entries, {sum(1 for e in m.mapped if e.resp)} with a reply id")
    print(f"handlers  {HANDLERS}")
    print(f"          {len(m.overrides)} overridden methods")
    return 0


def cmd_report(args) -> int:
    m = build()
    ids = m.ids
    implemented = [e for e in m.mapped if e.implemented]
    routed = m.mapped
    proto_cs = {p for p in m.proto if p.startswith("CS_")}
    proto_sc = {p for p in m.proto if p.startswith("SC_")}
    mapped_proto = {proto_for_member(e.req) for e in routed} & proto_cs
    unmapped_proto = sorted(proto_cs - {proto_for_member(e.req) for e in routed})
    impl_share = (100.0 * len(implemented) / len(routed)) if routed else 0.0

    print("the three lists")
    print(f"  enum members                 {len(m.members):>5}   ({m.explicit} explicit, {len(m.members) - m.explicit} auto)")
    print(f"  proto CS_ messages           {len(proto_cs):>5}")
    print(f"  proto SC_ messages           {len(proto_sc):>5}")
    print(f"  routed ([PacketHandler])     {len(routed):>5}")
    print(f"  implemented (overridden)     {len(implemented):>5}")
    print()
    print("coverage")
    print(f"  proto CS_ routed             {len(mapped_proto):>5} / {len(proto_cs)}  "
          f"{100.0 * len(mapped_proto) / max(1, len(proto_cs)):5.1f}%")
    print(f"  routed implemented           {len(implemented):>5} / {len(routed)}  {impl_share:5.1f}%")
    print(f"  proto CS_ with no route      {len(unmapped_proto):>5}")
    print()

    families: dict[int, list[Mapped]] = defaultdict(list)
    for e in routed:
        family = ids.get(e.req, 0) // 1000
        families[family].append(e)
    print("by family (id // 1000)")
    print(f"  {'family':<8}{'routed':>8}{'implemented':>13}{'share':>8}")
    for family in sorted(families):
        rows = families[family]
        done = sum(1 for r in rows if r.implemented)
        print(f"  {family * 1000:<8}{len(rows):>8}{done:>13}{100.0 * done / len(rows):>7.1f}%")

    if unmapped_proto and args.verbose:
        print("\nproto CS_ with no [PacketHandler] (first 20):")
        for name in unmapped_proto[:20]:
            print(f"  {name}")
    return 0 if not unmapped_proto else 1


def cmd_missing(args) -> int:
    m = build()
    rows = [e for e in m.mapped if not e.implemented]
    if args.family is not None:
        ids = m.ids
        rows = [e for e in rows if ids.get(e.req, 0) // 1000 == args.family]
    rows.sort(key=lambda e: (m.ids.get(e.req, 0), e.req))
    print(f"{len(rows)} routed-but-unimplemented request(s)"
          + (f" in family {args.family}" if args.family is not None else "") + "\n")
    print(f"{'id':>7}  {'msg':<34} {'method':<34} file")
    for e in rows[: args.limit]:
        print(f"{m.ids.get(e.req, -1):>7}  {e.req:<34} {e.method or '-':<34} {e.file or '-'}")
    if len(rows) > args.limit:
        print(f"... {len(rows) - args.limit} more (raise --limit)")
    return 0 if not rows else 1


def cmd_index(args) -> int:
    """Regenerate proto-messages.txt from the generated .proto."""
    if not os.path.exists(PROTO):
        raise Refused(f"{PROTO} not found - run the proto generation first")
    names = re.findall(r"^message\s+([A-Za-z0-9_]+)", open(PROTO, encoding="utf-8", errors="replace").read(), re.M)
    if os.path.exists(TCP):
        overrides: dict[str, str] = {}
        entries = parse_tcp(TCP, overrides)
        with open(ROUTING_INDEX, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("# [PacketHandler] routing from ElmoSimulator.Common.Proto/tcp/GF2DeobfuscatedTcp.cs\n")
            fh.write("# The tcp folder is gitignored (generated); this index keeps coverage reproducible.\n")
            fh.write("# Regenerate with: python tools/coverage/coverage.py index\n")
            for e in entries:
                fh.write(f"{e.req} {e.method}\n")
        print(f"{ROUTING_INDEX}: {len(entries)} routed requests")

    fields_index = os.path.join(os.path.dirname(os.path.abspath(__file__)), "proto-fields.txt")
    if os.path.exists(PROTO):
        txt = open(PROTO, encoding="utf-8", errors="replace").read()
        rows = 0
        with open(fields_index, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("# message field kind type - from GF2_deobfuscated.proto (generated, so the .proto itself\n")
            fh.write("# is gitignored). kind: i=varint s=string b=bytes m=message p=packed map. Rebuild: coverage index\n")
            stack: list[tuple[str, int]] = []      # (message path, brace depth it lives at)
            depth = 0
            for line in txt.splitlines():
                opens, closes = line.count("{"), line.count("}")
                m = re.match(r"^\s*message\s+(\w+)\s*\{", line)
                if m:
                    parent = stack[-1][0] + "." if stack else ""
                    stack.append((parent + m.group(1), depth + opens))
                elif stack:
                    fm = re.match(r"^\s*(repeated\s+|optional\s+)?([\w.<>, ]+?)\s+(\w+)\s*=\s*(\d+)\s*;",
                                  line)
                    if fm:
                        typ = fm.group(2).strip()
                        num = int(fm.group(4))
                        if typ.startswith("map<"):
                            kind = "map"
                        elif typ == "bytes":
                            kind = "b"
                        elif typ == "string":
                            kind = "s"
                        elif typ in ("double", "float", "int32", "int64", "uint32", "uint64", "sint32",
                                     "sint64", "fixed32", "fixed64", "sfixed32", "sfixed64", "bool"):
                            kind = "i"
                        else:
                            kind = "m"
                        fh.write(f"{stack[-1][0]} {num} {kind} {typ}\n")
                        rows += 1
                depth += opens - closes
                while stack and depth < stack[-1][1]:
                    stack.pop()
        print(f"{fields_index}: {rows} field declaration(s)")

    with open(PROTO_INDEX, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("# Message names from ElmoSimulator.Common.Proto/protos/GF2_deobfuscated.proto\n")
        fh.write("# The .proto is gitignored (generated from the client); this index keeps coverage reproducible.\n")
        fh.write("# Regenerate with: python tools/coverage/coverage.py index\n")
        for n in names:
            fh.write(n + "\n")
    print(f"{PROTO_INDEX}: {len(names)} names ({sum(1 for n in names if n.startswith('CS_'))} CS_, "
          f"{sum(1 for n in names if n.startswith('SC_'))} SC_)")
    return 0


def cmd_gaps(args) -> int:
    """The other direction: names that exist in one list but not another."""
    m = build()
    ids = m.ids
    routed = {e.req for e in m.mapped}
    cs_sc = {p for p in m.proto if p.startswith(("CS_", "SC_"))}

    member_to_proto = {n: proto_for_member(n) for n, _ in [(n, i) for i, n in m.members] if proto_for_member(n)}
    enum_without_proto = sorted(n for n, p in member_to_proto.items() if p not in cs_sc and n not in ("MsgNone", "MsgMin", "MsgMax"))
    proto_without_enum = sorted(p for p in cs_sc if ("MsgCs" + p[3:]) not in ids and ("MsgSc" + p[3:]) not in ids)
    routed_without_proto = sorted(r for r in routed if proto_for_member(r) not in cs_sc)
    proto_without_route = sorted(p for p in cs_sc if p.startswith("CS_") and any(
        r == "MsgCs" + p[3:] for r in routed) is False)

    print(f"enum members with no proto message : {len(enum_without_proto)}")
    for n in enum_without_proto[: args.limit]:
        print(f"  {ids[n]:>7}  {n}")
    print(f"\nproto messages with no enum member : {len(proto_without_enum)}")
    for n in proto_without_enum[: args.limit]:
        print(f"  {n}")
    print(f"\nrouted entries with no proto message: {len(routed_without_proto)}")
    for n in routed_without_proto[: args.limit]:
        print(f"  {ids.get(n, -1):>7}  {n}")
    print(f"\nproto CS_ with no route             : {len(proto_without_route)}")
    for n in proto_without_route[: args.limit]:
        print(f"  {n}")
    return 0


# --------------------------------------------------------------------------- self-test


def verify(verbose: bool = True) -> int:
    cases: list[tuple[str, bool, str]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        cases.append((name, ok, detail))
        if verbose:
            print(f"  {'PASS' if ok else 'FAIL'}  {name}{'  - ' + detail if detail else ''}")

    # --- fixtures: enum numbering ---
    tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_selftest.enum.cs")
    enum_src = """namespace X { public enum MsgId
    {
        MsgNone = 0,
        MsgMin = 9999,
        // MsgCommentedOut,
        MsgCsLogin = 10001,
        MsgScLogin,
        MsgCsSync = 10105,
        MsgScSync,
        MsgBare,
    } }"""
    try:
        with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(enum_src)
        members, explicit = parse_msgid(tmp)
        ids = {n: v for v, n in members}
        check("explicit value then auto-increment", ids["MsgScLogin"] == 10002, str(ids["MsgScLogin"]))
        check("second explicit block resets the counter", ids["MsgScSync"] == 10106, str(ids["MsgScSync"]))
        check("auto-increment continues after it", ids["MsgBare"] == 10107, str(ids["MsgBare"]))
        check("commented-out member does not shift ids", len(members) == 7 and "MsgCommentedOut" not in ids,
              f"{len(members)} members")
        check("explicit count", explicit == 4, str(explicit))
    finally:
        if os.path.exists(tmp):
            os.remove(tmp)

    # --- fixtures: proto + routing + handlers ---
    check("proto CS_/SC_ names convert to enum members",
          proto_for_member("MsgCsLogin") == "CS_Login" and proto_for_member("MsgScSync") == "SC_Sync"
          and proto_for_member("MsgNone") is None)

    sample = ('x\n[global::ElmoSimulator.Common.Packets.PacketHandlerAttribute('
              'global::ElmoSimulator.Common.Protocol.MsgId.MsgCsLogin)]\n'
              'public virtual void HandleLogin(CS_Login req) { }\n')
    meths = METHOD_AFTER_RE.findall(sample)
    check("attribute pairs with its method", meths == ["HandleLogin"], str(meths))
    check("attribute without a reply id parses", ATTR_RE.search(sample).group(2) is None)

    tcp_tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_selftest.tcp.cs")
    hdir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_selftest_handlers")
    try:
        os.makedirs(hdir, exist_ok=True)
        with open(os.path.join(hdir, "DemoHandler.cs"), "w", encoding="utf-8", newline="\n") as fh:
            fh.write("public sealed class DemoHandler { public override void HandleLogin(CS_Login r) { } }")
        attr = ("[global::ElmoSimulator.Common.Packets.PacketHandlerAttribute("
                "global::ElmoSimulator.Common.Protocol.MsgId.{0})]\n")
        with open(tcp_tmp, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(attr.format("MsgCsLogin") + "public virtual void HandleLogin(CS_Login r) { }\n")
            fh.write(attr.format("MsgCsLogout") + "public virtual void HandleLogout(CS_Logout r) { }\n")
        ov = parse_handlers(hdir)
        check("override discovered in a handler file", "HandleLogin" in ov, str(list(ov)))
        entries = parse_tcp(tcp_tmp, ov)
        by_req = {e.req: e for e in entries}
        check("two attributes parse to two entries", len(entries) == 2, str(len(entries)))
        check("overridden method marks implemented", by_req["MsgCsLogin"].implemented is True)
        check("untouched method stays unimplemented", by_req["MsgCsLogout"].implemented is False)
        check("entry carries the handler file", by_req["MsgCsLogin"].file == "DemoHandler.cs",
              by_req["MsgCsLogin"].file)
    finally:
        for p in (tcp_tmp, os.path.join(hdir, "DemoHandler.cs")):
            if os.path.exists(p):
                os.remove(p)
        if os.path.isdir(hdir) and not os.listdir(hdir):
            os.rmdir(hdir)

    check("committed routing index exists",
          os.path.exists(ROUTING_INDEX) and sum(1 for l in open(ROUTING_INDEX, encoding="utf-8")
                                                if l.strip() and not l.startswith("#")) == 960,
          f"{os.path.basename(ROUTING_INDEX)}")
    check("committed proto index exists",
          os.path.exists(PROTO_INDEX) and sum(1 for l in open(PROTO_INDEX, encoding="utf-8")
                                              if l.strip() and not l.startswith("#")) == 3677,
          f"{os.path.basename(PROTO_INDEX)}")

    # --- live repo known answers (ids proven against captured traffic) ---
    try:
        model = build()
        live = model.ids
        for name, expected in (("MsgCsLogin", 10001), ("MsgScLogin", 10002),
                               ("MsgCsSync", 10105), ("MsgScSync", 10106), ("MsgCsStageInto", 10306)):
            check(f"repo: {name} = {expected}", live.get(name) == expected, str(live.get(name)))
        check("repo: enum has 2,294 members", len(model.members) == 2294, str(len(model.members)))
        check("repo: exactly 182 explicit numbers", model.explicit == 182, str(model.explicit))
        check("repo: routing map is non-empty", len(model.mapped) > 0, f"{len(model.mapped)} entries")
        check("repo: some handlers are implemented",
              sum(1 for e in model.mapped if e.implemented) > 0,
              f"{sum(1 for e in model.mapped if e.implemented)} of {len(model.mapped)}")
    except Refused as exc:
        check("repo present", False, str(exc))

    failed = [c for c in cases if not c[1]]
    print(f"\n{len(cases) - len(failed)}/{len(cases)} checks passed")
    return 0 if not failed else 2


# --------------------------------------------------------------------------- cli


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="coverage", description="protocol coverage against the client's enum")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("sources", help="which file feeds which list, and how big each is")
    p.set_defaults(func=cmd_sources)

    p = sub.add_parser("report", help="coverage headline plus per-family breakdown")
    p.add_argument("--verbose", action="store_true")
    p.set_defaults(func=cmd_report)

    p = sub.add_parser("missing", help="routed but not implemented")
    p.add_argument("--family", type=int, help="restrict to id//1000, e.g. 11 for 11xxx")
    p.add_argument("--limit", type=int, default=40)
    p.set_defaults(func=cmd_missing)

    p = sub.add_parser("gaps", help="names present in one list but not another")
    p.add_argument("--limit", type=int, default=10)
    p.set_defaults(func=cmd_gaps)

    p = sub.add_parser("index", help="regenerate proto-messages.txt from the generated .proto")
    p.set_defaults(func=cmd_index)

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
