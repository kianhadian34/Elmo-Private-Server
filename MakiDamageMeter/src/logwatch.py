#!/usr/bin/env python3
"""Read the client's own action log into structured events.

The game writes an action-command stream to `Player.log` while it runs — every skill cast and every move, with the caster's
grid, the target's grid and (for skills) the attack grid mask. Measured on a live session: 1,190 skill lines, 336 move
lines, and no damage/buff lines at all.

That makes this the zero-risk half of a combat log: what was used, by whom, from where, on what — though not how much it
hit for. Skill ids resolve to names through the ability catalogue.

Usage:
    python MakiDamageMeter/src/logwatch.py --once --out actions.jsonl
    python MakiDamageMeter/src/logwatch.py --follow          # tail while playing
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import time
from pathlib import Path

LOG = Path(r"C:/Users/IMMorTal34/AppData/LocalLow/SunBorn/EXILIUM/Player.log")

# A skill id starts with its owner's gun id: 102701011 -> doll 1027. Measured across every family in the log.
# Names are the ones confirmed by OCR from the Damage Stats screen; unknown ids print as "gun NNNN".
DOLL_NAMES = {
    # Confirmed by reading the Damage Stats dialog for single-doll fights.
    1027: "Qiongjiu",
    1034: "Makiatto",
    1008: "Nemesis",
    # The five-doll dialog named Qiongjiu / Vector / Nemesis / Peritya / Makiatto for the lineup
    # 1021, 1034, 1027, 1008, 1043 — so these two are Vector and Peritya in an order the dialog does not fix.
    # Note: "Faye" was OUR server-side label for 1043; the client's own dialog disagrees, so the name is not used here.
    1021: "Vector/Peritya?",
    1043: "Peritya/Vector?",
    7201: "Blaze Master (enemy)",     # EnemyData[72022].f23 — the boss logs its actions in the same stream
}
CATALOGUE = Path(__file__).resolve().parents[1] / "data" / "catalogue.jsonl"

SKILL = re.compile(r"skillID = (\d+)\s+RoleGrid = \(([^)]*)\)\s+TargetGrid = \(([^)]*)\)\s+AttackGrid = (\d+)"
                   r"\s+BatchIndex = (\d+)\s+BatchCount = (\d+)")
MOVE = re.compile(r"##ActCmdMove maker = (\d+) endGrid = (.*?) path = (.*)$")


def grid(text: str) -> tuple[float, ...] | None:
    try:
        return tuple(float(part) for part in text.split(","))
    except ValueError:
        return None


def skill_names() -> dict[int, str]:
    names: dict[int, str] = {}
    if not CATALOGUE.exists():
        return names
    for line in CATALOGUE.read_text(encoding="utf-8").splitlines():
        try:
            row = json.loads(line)
        except json.JSONDecodeError:
            continue
        if row.get("name"):
            names[row["skill_id"]] = row["name"]
    return names


def parse_lines(lines: list[str], names: dict[int, str]) -> list[dict]:
    events: list[dict] = []
    for line in lines:
        line = line.strip()
        if match := SKILL.search(line):
            skill_id = int(match.group(1))
            # The log's id carries the skill LEVEL as its last digit (measured: 102701011 -> row 10270101, level 1),
            # which is why lightspeed's own ids never matched the catalogue directly.
            base_id, level = divmod(skill_id, 10)
            gun_id = int(str(skill_id)[:4])
            events.append({
                "kind": "skill",
                "skill_id": skill_id,
                "skill_base_id": base_id,
                "caster_gun_id": gun_id,
                "caster_name": DOLL_NAMES.get(gun_id, f"gun {gun_id}"),
                "skill_level": level,
                "skill_name": names.get(base_id) or names.get(skill_id),
                "caster_grid": grid(match.group(2)),
                "target_grid": grid(match.group(3)),
                "attack_grid": int(match.group(4)),
                "batch_index": int(match.group(5)),
                "batch_count": int(match.group(6)),
            })
        elif match := MOVE.search(line):
            events.append({
                "kind": "move",
                "maker": match.group(1),
                "end_grid": match.group(2).strip(),
                "path": [grid(p) for p in re.findall(r"\(([^)]*)\)", match.group(3))],
            })
    return events


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--log", type=Path, default=LOG)
    parser.add_argument("--out", type=Path, default=Path("actions.jsonl"))
    parser.add_argument("--once", action="store_true", help="parse the whole log once and exit")
    parser.add_argument("--follow", action="store_true", help="keep tailing the log")
    args = parser.parse_args()

    if not args.log.exists():
        raise SystemExit(f"no client log at {args.log}")

    names = skill_names()
    args.out.parent.mkdir(parents=True, exist_ok=True)

    if args.once:
        events = parse_lines(args.log.read_text(encoding="utf-8", errors="ignore").splitlines(), names)
        with args.out.open("w", encoding="utf-8") as sink:
            for event in events:
                sink.write(json.dumps(event, ensure_ascii=False) + "\n")
        skills = sum(1 for e in events if e["kind"] == "skill")
        moves = len(events) - skills
        print(f"{len(events)} event(s): {skills} skill cast(s), {moves} move(s) -> {args.out}")
        for event in events[-6:]:
            if event["kind"] == "skill":
                print(f"  {event['caster_name']:<10} {event['skill_name'] or event['skill_id']} "
                      f"from {event['caster_grid']} -> {event['target_grid']}")
            else:
                print(f"  move {event['maker']} -> {event['end_grid']}")
        return 0

    # --follow: start at the end of the file and emit new events as they appear
    with args.log.open("r", encoding="utf-8", errors="ignore") as source, args.out.open("w", encoding="utf-8") as sink:
        source.seek(0, 2)
        while True:
            chunk = source.readline()
            if not chunk:
                time.sleep(0.3)
                continue
            for event in parse_lines([chunk], names):
                event["t_ms"] = int(time.time() * 1000)
                sink.write(json.dumps(event, ensure_ascii=False) + "\n")
                sink.flush()
                print(json.dumps(event, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    raise SystemExit(main())
