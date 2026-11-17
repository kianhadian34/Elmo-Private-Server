#!/usr/bin/env python3
"""Generate `ElmoSimulator.GameServer/Data/target-study-pools.json` from the client's own tables.

The Target Study ladder is four categories x eight missions (271xx AR&SG, 272xx SMG&MG,
273xx RF&BLD, 274xx HG). Each stage's `StageData.f18` names drop packages; a package row in
`DropPackageData` is a list of `'id:count:weight'` entries; entries whose id is a
`WeaponModData` row are attachment definitions, the rest are ordinary items.

Filter, and why it is not simply "id in WeaponModData" (P333/P342):

  * `WeaponModData` holds 782 rows and only the rows carrying `f15` (the slot) have a slot and
    a set for the store to group by. The others are the minimal family retail never owns.
  * Of the f15-bearing rows, the packages carry two families: slot 43/44 (tier `f3` = 4) and
    slot 53/54 (tier `f3` = 5). The pool keeps **tier 5 only**, which is what the committed
    file has held since P342 and what every drop the operator has seen was.

Usage:
    python scripts/make-target-study-pools.py              # verify against the committed file
    python scripts/make-target-study-pools.py --write      # regenerate all 32 stages
    python scripts/make-target-study-pools.py --table DIR  # override the Table directory

Exit codes: 0 ok, 2 refused (a stage or package is missing, or the committed 271xx stages
would change).
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(REPO / "tools" / "ntrtables"))
import ntrtables as T  # noqa: E402

DEFAULT_TABLE = Path(r"F:/Exilium Standalone Global/GF2Exilium/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table")
OUT = REPO / "ElmoSimulator.GameServer" / "Data" / "target-study-pools.json"

CATEGORIES = {271: "AR&SG", 272: "SMG&MG", 273: "RF&BLD", 274: "HG"}
STAGES_PER_CATEGORY = 8


def rows_by_id(table: T.Table) -> dict[int, T.Row]:
    return {row.id: row for row in table.rows if row.id is not None}


def stage_packages(row: T.Row) -> list[int]:
    """The stage's drop packages, in table order (f18 is sometimes packed, sometimes nested)."""
    packages: list[int] = []
    for field in row.all(18):
        packed = T.packed_varints(field.value)
        if packed:
            packages.extend(packed)
            continue
        for sub in T.parse_fields(field.value):
            if sub.wire == 0:
                packages.append(sub.value)
                continue
            more = T.packed_varints(sub.value)
            if more:
                packages.extend(more)
    return packages


def package_entries(row: T.Row) -> list[tuple[int, int, int]]:
    entries: list[tuple[int, int, int]] = []
    for field in row.all(2):
        text = field.value.decode("utf-8", "replace")
        for part in text.split(";"):
            bits = part.split(":")
            if len(bits) != 3:
                continue
            try:
                entries.append((int(bits[0]), int(bits[1]), int(bits[2])))
            except ValueError:
                continue
    return entries


def build(table_dir: Path) -> dict[str, dict]:
    stage_rows = rows_by_id(T.load(str(table_dir / "us" / "StageData.bytes")))
    package_rows = rows_by_id(T.load(str(table_dir / "intl" / "DropPackageData.bytes")))
    mod_rows = rows_by_id(T.load(str(table_dir / "WeaponModData.bytes")))

    out: dict[str, dict] = {}
    problems: list[str] = []

    for category in sorted(CATEGORIES):
        for mission in range(1, STAGES_PER_CATEGORY + 1):
            stage_id = category * 100 + mission
            if stage_id not in stage_rows:
                problems.append(f"StageData has no row {stage_id}")
                continue

            packages = stage_packages(stage_rows[stage_id])
            if not packages:
                problems.append(f"stage {stage_id}: f18 names no drop package")
                continue

            mods: list[dict] = []
            items: list[dict] = []
            seen_mods: set[int] = set()

            for package_id in packages:
                row = package_rows.get(package_id)
                if row is None:
                    problems.append(f"stage {stage_id}: DropPackageData has no row {package_id}")
                    continue

                for (entry_id, count, weight) in package_entries(row):
                    mod = mod_rows.get(entry_id)
                    if mod is None:
                        items.append({"id": entry_id, "count": count, "weight": weight})
                        continue

                    slot = mod.first(15) or 0
                    tier = mod.first(3) or 0
                    if slot == 0 or tier != 5 or entry_id in seen_mods:
                        continue

                    seen_mods.add(entry_id)
                    mods.append({"stc": entry_id, "weight": weight, "set": mod.first(11) or 0, "slot": slot})

            if not mods:
                problems.append(f"stage {stage_id}: no attachment definitions survived the filter")
            out[str(stage_id)] = {"mods": mods, "items": items}

    if problems:
        print("REFUSED:", file=sys.stderr)
        for problem in problems:
            print(f"  - {problem}", file=sys.stderr)
        raise SystemExit(2)

    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--table", type=Path, default=DEFAULT_TABLE, help="the client's Table directory")
    parser.add_argument("--write", action="store_true", help="write the JSON (default: verify only)")
    args = parser.parse_args()

    generated = build(args.table)
    committed = json.loads(OUT.read_text(encoding="utf-8")) if OUT.exists() else {}

    # The eight AR&SG stages are the calibration: the generator must reproduce them exactly.
    drift = [stage for stage in committed if stage in generated and committed[stage] != generated[stage]]
    if drift:
        print(f"REFUSED: the generator disagrees with the committed data for {drift}", file=sys.stderr)
        for stage in drift[:1]:
            a, b = committed[stage], generated[stage]
            print(f"  {stage}: committed {len(a['mods'])} mods / {len(a['items'])} items, "
                  f"generated {len(b['mods'])} / {len(b['items'])}", file=sys.stderr)
        raise SystemExit(2)

    print(f"{'stage':>6}  {'league':<7} {'mods':>4} {'items':>5}  sets/slots            weights")
    for stage, pool in generated.items():
        slots = sorted({(m["set"], m["slot"]) for m in pool["mods"]})
        weights = sorted({m["weight"] for m in pool["mods"]})
        league = CATEGORIES.get(int(stage) // 100, "?")
        print(f"{stage:>6}  {league:<7} {len(pool['mods']):>4} {len(pool['items']):>5}  "
              f"{str(slots):<21} {weights[:3]}{'…' if len(weights) > 3 else ''}")

    if not args.write:
        print(f"\nverified {len(generated)} stage(s) against {OUT.name}; nothing written (use --write)")
        return 0

    OUT.write_text(json.dumps(generated, indent=1) + "\n", encoding="utf-8", newline="\n")
    print(f"\nwrote {OUT} — {len(generated)} stage(s), {sum(len(p['mods']) for p in generated.values())} attachment entries")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
