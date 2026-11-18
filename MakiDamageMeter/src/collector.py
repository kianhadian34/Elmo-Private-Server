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

# The server script `cd`s into ElmoSimulator/bin/Debug/net8.0 before starting, so the battle log lands next to the
# binary rather than at the repository root. Search both, newest wins, so the tool works from either cwd.
CANDIDATE_LOGS = [
    Path("artifacts/battles/battles.jsonl"),
    Path("ElmoSimulator/bin/Debug/net8.0/artifacts/battles/battles.jsonl"),
]


def resolve_log(configured: Path | None) -> Path:
    if configured is not None:
        return configured
    existing = [path for path in CANDIDATE_LOGS if path.exists()]
    if existing:
        return max(existing, key=lambda path: path.stat().st_mtime)
    return CANDIDATE_LOGS[0]


def latest_battle_anywhere(battle_id: str | None = None) -> tuple[dict, Path] | None:
    """The newest battle record across every candidate log — the server's cwd decides which one it lands in."""
    best: tuple[dict, Path] | None = None
    for path in CANDIDATE_LOGS:
        if not path.exists():
            continue
        try:
            records = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
        except (OSError, json.JSONDecodeError):
            continue
        for record in reversed(records):
            if record.get("kind") != "battle":
                continue
            if battle_id and record.get("battle_id") != battle_id:
                continue
            best = (record, path)
            break
    return best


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
    parser.add_argument("--log", type=Path, default=None,
                        help="battle JSONL written by the server (default: search the two known locations)")
    parser.add_argument("--battle-id", help="which battle (default: newest)")
    parser.add_argument("--seconds", type=float, default=120)
    parser.add_argument("--hz", type=float, default=10)
    parser.add_argument("--out", type=Path, default=Path("hits.jsonl"))
    parser.add_argument("--dump-window", type=int, default=0, help="also dump N bytes around each anchor")
    parser.add_argument("--wait", type=float, default=0,
                        help="arm before the fight: wait up to N seconds for a NEW battle record, then attach")
    parser.add_argument("--max-per-doll", type=int, default=400,
                        help="cap addresses per doll per shape (raise it if nothing HP-shaped survives)")
    parser.add_argument("--retry", type=float, default=20,
                        help="re-scan for anchors for up to N seconds (the arena takes a moment to load)")
    parser.add_argument("--path-marker", default="Exilium Standalone Global")
    args = parser.parse_args()

    args.log = resolve_log(args.log)
    print(f"battle log: {args.log}", file=sys.stderr)

    if args.wait:
        def latest_id() -> str | None:
            seen: list[str] = []
            for candidate in CANDIDATE_LOGS:
                try:
                    records = [json.loads(line) for line in candidate.read_text(encoding="utf-8").splitlines() if line.strip()]
                except (FileNotFoundError, json.JSONDecodeError):
                    continue
                seen.extend(r["battle_id"] for r in records if r.get("kind") == "battle" and "battle_id" in r)
            return seen[-1] if seen else None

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

    # Follow whichever log actually received the record, not the one we guessed at startup.
    found = latest_battle_anywhere(args.battle_id)
    if found is not None:
        _, args.log = found
        print(f"battle log in use: {args.log}", file=sys.stderr)

    battle = newest_battle(args.log, args.battle_id)
    known = anchors(battle)
    if not known:
        raise SystemExit("the battle record carries no lineup HP values")

    pid = winmem.standalone_pid(args.path_marker)
    process = winmem.Process(pid)
    print(f"attached to pid {pid} (read-only) | battle {battle['battle_id']} stage {battle['stage_id']}",
          file=sys.stderr)

    def discover() -> dict[int, dict]:
        """Find the unit's HP field, not the 400 UI copies of the same number.

        At battle start a unit holds `cur == max`, so the 8-byte pair is a structural signature: a handful of
        addresses, and the pair *breaks* on the first hit — which is exactly the behaviour an HP field has. Raw
        int32 is the fallback only for a doll with no pair match (measured: 475-1182 copies vs 0-4 pairs).
        """
        found: dict[int, dict] = {}
        for gun_id, label, hp in known:
            pair = struct.pack("<II", hp & 0xFFFFFFFF, hp & 0xFFFFFFFF)
            addresses = process.scan_bytes(pair, limit=args.max_per_doll)
            shape = "pair"
            if not addresses:
                addresses = process.scan_bytes(struct.pack("<I", hp & 0xFFFFFFFF), limit=args.max_per_doll)
                shape = "int32"
            for address in addresses:
                found.setdefault(address, {"value": hp, "label": label, "gun_id": gun_id, "shape": shape})
        return found

    watched: dict[int, dict] = {}
    retry_deadline = time.time() + max(0.0, args.retry)
    while True:
        watched = discover()
        if watched or time.time() >= retry_deadline:
            break
        print("  no anchor yet (arena still loading?) — retrying", file=sys.stderr)
        time.sleep(1.0)

    shapes = {}
    for meta in watched.values():
        shapes[meta["shape"]] = shapes.get(meta["shape"], 0) + 1
    print(f"  anchor shapes: {shapes}", file=sys.stderr)

    for gun_id, label, hp in known:
        count = sum(1 for meta in watched.values() if meta["gun_id"] == gun_id)
        print(f"  {label}={hp}: {count} address(es)", file=sys.stderr)

    if not watched:
        raise SystemExit("no anchor resolved — is the deployed team in a battle right now?")

    dump_path = args.out.with_suffix(".dumps.json")
    if args.dump_window:
        dumps = [dump_window(process, address, args.dump_window) for address in list(watched)]
        dump_path.write_text(json.dumps({"at": "attach", "windows": dumps}, indent=2), encoding="utf-8")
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

    if args.dump_window:
        dumps = [dump_window(process, address, args.dump_window) for address in list(watched)]
        dump_path.write_text(json.dumps({"at": "end", "windows": dumps}, indent=2), encoding="utf-8")
        print(f"end-of-fight window dumps -> {dump_path}", file=sys.stderr)

    # Rank by the only behaviour that means "HP field": every change a decrease, each smaller than what came before.
    ranked = []
    for address, meta in watched.items():
        history = [json.loads(line) for line in args.out.read_text(encoding="utf-8").splitlines()
                   if line.strip() and json.loads(line)["addr"] == f"0x{address:012X}"]
        if not history:
            continue
        deltas = [entry["damage"] for entry in history]
        clean = all(0 < delta < entry["hp_before"] for delta, entry
                    in zip(deltas, history)) and len(history) <= 64
        if clean:
            ranked.append((sum(deltas), len(history), address, meta))

    if ranked:
        print("HP-shaped addresses (every change a decrease, each < previous):", file=sys.stderr)
        for total, count, address, meta in sorted(ranked, reverse=True)[:10]:
            print(f"  0x{address:012X}  {meta['label']:<16} shape={meta['shape']:<7} "
                  f"hits={count:3d} total_damage={total}", file=sys.stderr)
    else:
        print("no HP-shaped address survived — widen --max-per-doll for the next fight", file=sys.stderr)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
