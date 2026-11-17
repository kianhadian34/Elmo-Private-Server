#!/usr/bin/env python3
"""weapon-coverage - prove every weapon definition resolves, and that its id is the right one.

The question this answers: **"does every elite weapon in the game work as intended?"** - in the only two
senses the server controls. Behaviour belongs to the client's simulation; what we own is (a) that every
weapon definition resolves to the ids the record has to carry, and (b) that we are feeding the *right*
weapon id, not one that merely looks right.

Design contract (see the skill's `references/combat-record-and-effects.md`):

  * the weapon id space is proven before any mapping - `GunWeaponData` and `BattleWeaponData` must hold
    identical id sets, and `GunWeaponData[id].f8` must equal `ItemData[id].f8` (internal name, two
    independent tables agreeing). A weapon id is never trusted because a display name looked right.
  * the break join is falsified, not assumed: each weapon's six `WeaponBreakData` rank skills must share
    ONE trait name. A wrong `weapon*10 + break` pairing lands on another weapon's family and splits them.
  * the imprint gate is `GunData.f24` (the doll's exclusive weapon), NEVER the `dollId*10+3` id shape -
    that shape holds for 50 of the 57 imprint weapons and fails for the 7 `110xx` owners.
  * skill-id arithmetic (`5,000,000 + weaponId*10 + k`) is a cross-check, not a rule: 63 weapons borrow a
    shared armament, so a weapon that breaks the arithmetic is not automatically wrong.

Nothing here writes to the client. The only output is a CSV under `artifacts/` (gitignored).

Exit: 0 every assertion passed - 1 an assertion failed (the failing rows are printed) - 2 cannot run.
"""
from __future__ import annotations

import argparse
import csv
import os
import re
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(REPO, "tools", "ntrtables"))

try:
    import ntrtables as nt  # type: ignore[import-not-found]
except ImportError:  # pragma: no cover
    print("cannot import tools/ntrtables/ntrtables.py - run from the repository", file=sys.stderr)
    raise SystemExit(2)

DEFAULT_TABLES = os.environ.get(
    "ELMO_TABLE_DIR",
    r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium_Data\LocalCache\Data\Table",
)

TABLES = ("GunWeaponData", "BattleWeaponData", "WeaponBreakData", "BattleSkillData",
          "BattleSkillDisplayData", "LangPackageTableEnusData", "GunData", "ItemData")


def varint(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        if value:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def load(tables_dir: str, name: str):
    for candidate in (os.path.join(tables_dir, name + ".bytes"),
                      os.path.join(tables_dir, "us", name + ".bytes")):
        if os.path.exists(candidate):
            return nt.load(candidate)
    raise FileNotFoundError(f"{name}.bytes not found under {tables_dir}")


def text_of(langmap: dict, field):
    """Resolve a `LanguageStringData { f1: textId }` field (or a bare id) to its English text."""
    if field is None:
        return None
    if isinstance(field, int):
        return langmap.get(field)
    kind, decoded = nt.classify(field)
    if kind == "nested" and decoded:
        first = decoded[0]
        return langmap.get(first.value) if first.wire == 0 else None
    if kind == "packed_varint" and decoded:
        return langmap.get(decoded[0])
    return None


def field_values(row, number: int) -> list:
    """Every value of a field, flattening packed/nested repeats. Never collapses repeats."""
    out = []
    for f in row.fields:
        if f.number != number:
            continue
        if f.wire == 0:
            out.append(f.value)
        elif f.wire == 2:
            kind, decoded = nt.classify(f.value)
            if kind == "packed_varint":
                out += decoded
            elif kind == "nested":
                out += [g.value for g in decoded if g.wire == 0]
    return out


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="prove every weapon definition resolves to the right ids")
    ap.add_argument("--table-dir", default=DEFAULT_TABLES)
    ap.add_argument("--csv", default=os.path.join(REPO, "artifacts", "weapon-coverage.csv"))
    ap.add_argument("--quiet", action="store_true")
    args = ap.parse_args(argv)

    try:
        tables = {name: load(args.table_dir, name) for name in TABLES}
    except FileNotFoundError as exc:
        print(f"cannot run: {exc}", file=sys.stderr)
        return 2

    langmap = {}
    for row in tables["LangPackageTableEnusData"].rows:
        text = row.first(2)
        if isinstance(text, bytes):
            try:
                langmap[row.id] = text.decode("utf-8")
            except UnicodeDecodeError:
                pass

    gw = {r.id: r for r in tables["GunWeaponData"].rows}
    bw = {r.id: r for r in tables["BattleWeaponData"].rows}
    items = {r.id: r for r in tables["ItemData"].rows}
    guns = {r.id: r for r in tables["GunData"].rows}
    skills = {r.id for r in tables["BattleSkillData"].rows}
    display = {r.id: r for r in tables["BattleSkillDisplayData"].rows}

    break_skill = {(r.first(2), r.first(3)): r.first(4) for r in tables["WeaponBreakData"].rows}
    universe = sorted(set(gw) | set(bw))

    def skill_name(sid: int | None):
        return text_of(langmap, display[sid].first(2)) if sid in display else None

    def skill_desc(sid: int | None):
        return text_of(langmap, display[sid].first(3)) if sid in display else None

    def owned_weapon(doll_id: int) -> list:
        """GunData.f24 (ILMACLKBCFF) - the doll's exclusive weapon."""
        return field_values(guns[doll_id], 24) if doll_id in guns else []

    failures: list[str] = []
    if set(gw) != set(bw):
        failures.append(f"id sets differ: only GunWeaponData {sorted(set(gw) - set(bw))[:5]}, "
                        f"only BattleWeaponData {sorted(set(bw) - set(gw))[:5]}")

    rows = []
    for wid in universe:
        g, b = gw.get(wid), bw.get(wid)
        item = items.get(wid)
        name = text_of(langmap, g.first(2)) if g else None
        internal_raw = g.first(8) if g is not None else None
        internal = internal_raw.decode() if isinstance(internal_raw, bytes) else (internal_raw or "")
        item_internal = item.first(8) if item is not None else None

        if item is None or item_internal != internal_raw:
            failures.append(f"{wid}: GunWeaponData.f8 {internal_raw!r} != ItemData.f8 {item_internal!r}")
        if not name:
            failures.append(f"{wid}: no display name")

        ranks = {lvl: break_skill.get((wid, lvl)) for lvl in range(1, 7)}
        missing = [lvl for lvl, s in ranks.items() if not s]
        if missing:
            failures.append(f"{wid}: missing break ranks {missing}")
        if any(s not in skills for s in ranks.values() if s):
            failures.append(f"{wid}: a rank skill is not a BattleSkillData row")
        names = {skill_name(s) for s in ranks.values() if s}
        if len(names) > 1:
            failures.append(f"{wid} ({name}): rank names split across {sorted(n for n in names if n)}")

        base = b.first(2) if b else None
        if base in skills and ranks.get(1) and base != ranks[1]:
            failures.append(f"{wid} ({name}): BattleWeaponData.skill {base} != break-1 {ranks[1]}")

        effects = field_values(b, 4) if b else []
        imprint = (b.first(5) or 0) if b else 0
        own = wid in {w for doll in guns for w in owned_weapon(doll)}
        owner = next((doll for doll in guns if wid in owned_weapon(doll)), "")

        if imprint and not own:
            failures.append(f"{wid} ({name}): imprint {imprint} but no doll lists it in GunData.f24")
        if own and not imprint and wid % 10 == 3:
            print(f"note: weapon {wid} ({name}) is a doll's own but declares no imprint", file=sys.stderr)

        rows.append(dict(id=wid, name=name, internal=internal, rarity=g.first(11) if g else None,
                         owner=owner, trait=base, trait_name=skill_name(base),
                         ranks=ranks, effect=effects[0] if effects else 0,
                         effect_desc=(skill_desc(effects[0]) or "") if effects else "",
                         imprint=imprint, imprint_name=skill_name(imprint) if imprint else ""))

    # arithmetic cross-check - reported, never enforced (63 weapons borrow a shared armament)
    arithmetic = [r for r in rows if r["ranks"].get(1) == 5_000_000 + r["id"] * 10 + 1]
    shared = {}
    for r in rows:
        shared.setdefault(r["trait"], 0)
        shared[r["trait"]] += 1

    os.makedirs(os.path.dirname(args.csv), exist_ok=True)
    with open(args.csv, "w", newline="", encoding="utf-8") as fh:
        writer = csv.writer(fh)
        writer.writerow(["weapon_id", "weapon_name", "internal", "rarity", "owner_doll", "trait_id",
                         "trait_name", "ranks", "effect_id", "effect_desc", "imprint_id", "imprint_name"])
        for r in rows:
            writer.writerow([r["id"], r["name"], r["internal"], r["rarity"], r["owner"], r["trait"],
                             r["trait_name"], "|".join(str(r["ranks"][l]) for l in range(1, 7)),
                             r["effect"], r["effect_desc"].replace("\n", " ")[:90],
                             r["imprint"], r["imprint_name"]])

    if not args.quiet:
        print(f"weapons                 {len(rows)}")
        print(f"owned by a doll (f24)   {sum(1 for r in rows if r['owner'] != '')}")
        print(f"distinct traits         {len({r['trait'] for r in rows})}"
              f"  (shared: {[(t, c) for t, c in shared.items() if c > 1]})")
        print(f"with an effect          {sum(1 for r in rows if r['effect'])}"
              f"   without: {sum(1 for r in rows if not r['effect'])}")
        print(f"with an imprint         {sum(1 for r in rows if r['imprint'])}")
        print(f"all six ranks present   {sum(1 for r in rows if all(r['ranks'].values()))}/{len(rows)}")
        print(f"id arithmetic holds     {len(arithmetic)}/{len(rows)} (the rest borrow a shared armament)")
        print(f"csv                     {args.csv}")

    if failures:
        print(f"\nFAILED {len(failures)} assertion(s):", file=sys.stderr)
        for line in failures:
            print("  " + line, file=sys.stderr)
        return 1

    print("\nRESULT: OK - every weapon definition resolves, and every id agrees across tables")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
