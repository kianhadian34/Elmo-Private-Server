#!/usr/bin/env python3
"""M1 collector: record HP changes during a battle, joined to a server `battle` record.

Read-only. Anchors on the deployed dolls' exact HP values (which the server wrote into `battles.jsonl` at deploy),
finds every address holding one of those values, then polls a window of nearby `int32` fields and writes every
change as JSONL.

What this pass does NOT do yet: name the attacker. Attribution needs the turn/actor field, which is the next
investigation once the unit layout is visible in a dump. Every record therefore carries `actor_id: null` and
`confidence: "delta"` — the schema allows that, and the joiner treats it as unattributed rather than guessing.

Usage:
    # newest battle record from the default log, 120 s of watching
    python MakiDamageMeter/src/collector.py --seconds 120 --out hits.jsonl

    # a specific battle, and dump the memory window around each anchor for analysis
    python MakiDamageMeter/src/collector.py --battle-id b1763000000000 --dump-window 512

    # replay a saved window dump later (no game needed)
    python MakiDamageMeter/src/collector.py --analyse hits.jsonl
"""

from __future__ import annotations

import argparse
import json
import struct
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import winmem  # noqa: E402

DEFAULT_LOG = Path("artifacts/battles/battles.jsonl")


def newest_battle(log_path: Path, battle_id: str | None) -> dict:
    if not log_path.exists():
        raise SystemExit(f"no battle log at {log_path} — deploy a team first (the server writes it at StageInto)")
    records = [json.loads(line) for line in log_path.read_text(encoding="utf-8").splitlines() if line.strip()]
    for record in reversed(records):
        if record.get("kind") != "battle":
            continue
        if battle_id and record.get("battle_id") != battle_id:
            continue
        return record
    raise SystemExit(f"no matching battle record in {log_path}")


def anchors(battle: dict) -> list[tuple[int, str, int]]:
    """(gun id, label, hp) for every doll whose exact HP we know."""
    out = []
    for entry in battle.get("lineup", []):
        hp = (entry.get("stats") or {}).get("hp")
        if isinstance(hp, int) and hp > 0:
            out.append((entry["gun_id"], f"doll {entry['gun_id']} hp", hp))
    return out


def dump_window(process: winmem.Process, address: int, size: int) -> dict:
    """All plausible int32 fields around an anchor — the raw material for finding AP/turn/actor later."""
    start = address - size // 2
    raw = process.read(start, size)
    if not raw:
        return {"address": address, "fields": []}
    fields = []
    for offset in range(0, len(raw) - 3, 4):
        value = struct.unpack_from("<i", raw, offset)[0]
        if 0 < value < 20_000_000:
            fields.append({"offset": offset, "address": start + offset, "value": value})
    return {"address": address, "window_start": start, "size": size, "fields": fields}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--log", type=Path, default=DEFAULT_LOG, help="battle JSONL written by the server")
    parser.add_argument("--battle-id", help="which battle (default: newest)")
    parser.add_argument("--seconds", type=float, default=120)
    parser.add_argument("--hz", type=float, default=10)
    parser.add_argument("--out", type=Path, default=Path("hits.jsonl"))
    parser.add_argument("--dump-window", type=int, default=0, help="also dump N bytes around each anchor")
    parser.add_argument("--wait", type=float, default=0,
                        help="arm before the fight: wait up to N seconds for a NEW battle record, then attach")
    parser.add_argument("--retry", type=float, default=20,
                        help="re-scan for anchors for up to N seconds (the arena takes a moment to load)")
    parser.add_argument("--path-marker", default="Exilium Standalone Global")
    args = parser.parse_args()

    if args.wait:
        def latest_id() -> str | None:
            try:
                records = [json.loads(line) for line in args.log.read_text(encoding="utf-8").splitlines() if line.strip()]
            except FileNotFoundError:
                return None
            battles = [r for r in records if r.get("kind") == "battle"]
            return battles[-1]["battle_id"] if battles else None

        before = latest_id()
        print(f"armed: waiting up to {args.wait:.0f}s for a new battle record (last: {before})", file=sys.stderr)
        deadline_wait = time.time() + args.wait
        while time.time() < deadline_wait:
            now = latest_id()
            if now and now != before:
                break
            time.sleep(0.5)
        else:
            raise SystemExit("no new battle record appeared — press Combat Start after arming")

    battle = newest_battle(args.log, args.battle_id)
    known = anchors(battle)
    if not known:
        raise SystemExit("the battle record carries no lineup HP values")

    pid = winmem.standalone_pid(args.path_marker)
    process = winmem.Process(pid)
    print(f"attached to pid {pid} (read-only) | battle {battle['battle_id']} stage {battle['stage_id']}",
          file=sys.stderr)

    watched: dict[int, dict] = {}
    retry_deadline = time.time() + max(0.0, args.retry)
    while True:
        watched.clear()
        for gun_id, label, hp in known:
            hits = process.scan(hp)
            for address in hits[:24]:
                watched[address] = {"value": hp, "label": label, "gun_id": gun_id}
        if watched or time.time() >= retry_deadline:
            break
        print("  no anchor yet (arena still loading?) — retrying", file=sys.stderr)
        time.sleep(1.0)

    for gun_id, label, hp in known:
        count = sum(1 for meta in watched.values() if meta["gun_id"] == gun_id)
        print(f"  {label}={hp}: {count} address(es)", file=sys.stderr)

    if not watched:
        raise SystemExit("no anchor resolved — is the deployed team in a battle right now?")

    if args.dump_window:
        dumps = [dump_window(process, address, args.dump_window) for address in list(watched)[:8]]
        dump_path = args.out.with_suffix(".dumps.json")
        dump_path.write_text(json.dumps(dumps, indent=2), encoding="utf-8")
        print(f"window dumps -> {dump_path}", file=sys.stderr)

    args.out.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.time() + args.seconds
    interval = 1.0 / max(1.0, args.hz)
    changes = 0

    with args.out.open("w", encoding="utf-8") as sink:
        while time.time() < deadline:
            for address, meta in watched.items():
                value = process.read_i32(address)
                if value is None or value == meta["value"]:
                    continue
                sink.write(json.dumps({
                    "schema": 1,
                    "kind": "hit",
                    "battle_id": battle["battle_id"],
                    "t_ms": int(time.time() * 1000),
                    "addr": f"0x{address:012X}",
                    "actor_id": None,
                    "target": meta["label"],
                    "hp_before": meta["value"],
                    "hp_after": value,
                    "damage": meta["value"] - value,
                    "confidence": "delta",
                    "source": "lab",
                }) + "\n")
                sink.flush()
                meta["value"] = value
                changes += 1
            time.sleep(interval)

    print(f"recorded {changes} change(s) from {len(watched)} address(es) -> {args.out}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
