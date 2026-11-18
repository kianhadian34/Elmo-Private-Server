#!/usr/bin/env python3
"""Dump the ability catalogue: skill -> display text -> effects -> candidate multiplier.

Read-only. Loads four tables from the server's table directory (which is byte-identical to the client's):

    BattleSkillData          every skill variant; field 10 carries effect ids (8,363 / 12,609 rows)
    BattleSkillDisplayData   field 1 = skill id; fields 2/3/5/6/8 = LangPackage ids (name + descriptions)
    BattleEffectData         the effect rows; field 20 is the *candidate* damage percentage (40..400, mode 100)
    LangPackageTableEnusData id -> text (field 1 = id, field 2 = UTF-8 text)

Every semantic claim in the output is labelled: `candidate_multiplier_pct` is a hypothesis until a measured
hit confirms it (docs/MakiDamageMeter/05-investigation-log.md).

Usage:
    python MakiDamageMeter/src/catalogue.py --out catalogue.jsonl
    python MakiDamageMeter/src/catalogue.py --limit 5 --pretty
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "tools" / "ntrtables"))

import ntrtables  # noqa: E402

DEFAULT_TABLES = REPO / "ElmoSimulator" / "bin" / "Debug" / "net8.0" / "Resources" / "Tables"


def varints(blob: bytes) -> list[int]:
    """Decode a packed varint array (protobuf `repeated uint32` without the length prefix)."""
    out: list[int] = []
    i = 0
    while i < len(blob):
        shift = 0
        value = 0
        while i < len(blob):
            byte = blob[i]
            i += 1
            value |= (byte & 0x7F) << shift
            if not byte & 0x80:
                break
            shift += 7
        out.append(value)
    return out


def load_table(tables: Path, name: str):
    return ntrtables.load(str(tables / f"{name}.bytes"))


def build_lang(tables: Path) -> dict[int, str]:
    """id -> English text. Field 2 holds the UTF-8 string."""
    lang: dict[int, str] = {}
    for row in load_table(tables, "LangPackageTableEnusData").rows:
        for field in row.fields:
            if field.number == 2 and isinstance(field.value, bytes):
                try:
                    lang[row.id] = field.value.decode("utf-8")
                except UnicodeDecodeError:
                    pass
                break
    return lang


def build_display(tables: Path) -> dict[int, dict]:
    """skill id -> {name, description, short} resolved through LangPackage.

    Field 1 of a display row carries the **skill id** (6,560 of 12,609 skills have an exact row). Level
    variants of one ability usually share the parent's text, so the lookup falls back to `skill_id // 10`
    (1,770 more) and then `skill_id // 100` (255 more). The record says which match produced the text, so a
    consumer is never misled about a parent's description being the variant's own.
    """
    lang = build_lang(tables)
    display: dict[int, dict] = {}

    for row in load_table(tables, "BattleSkillDisplayData").rows:
        fields = {f.number: f.value for f in row.fields}
        skill_id = fields.get(1)
        if not isinstance(skill_id, int):
            continue

        def first_text(number: int) -> str | None:
            blob = fields.get(number)
            if not isinstance(blob, bytes):
                return None
            for lang_id in varints(blob):
                text = lang.get(lang_id)
                if text:
                    return text
            return None

        display[skill_id] = {
            "name": first_text(2),
            "description": first_text(3),
            "short": first_text(5),
        }

    return display


def resolve_display(display: dict[int, dict], skill_id: int) -> tuple[dict | None, str | None]:
    """Exact first, then the parent id shapes; returns (row, how)."""
    for divisor, label in ((1, "exact"), (10, "parent10"), (100, "parent100")):
        row = display.get(skill_id // divisor)
        if row and row.get("name"):
            return row, label
    return None, None


def build_effects(tables: Path) -> dict[int, dict]:
    effects: dict[int, dict] = {}
    for row in load_table(tables, "BattleEffectData").rows:
        scalars = {f.number: f.value for f in row.fields if isinstance(f.value, int)}
        effects[row.id] = {
            "effect_id": row.id,
            "f4": scalars.get(4),
            "f18": scalars.get(18),
            "f19": scalars.get(19),
            "f20": scalars.get(20),
            "f36": scalars.get(36),
            # Explicitly a hypothesis: see the module docstring and the audit entry.
            "candidate_multiplier_pct": scalars.get(20),
        }
    return effects


def build_abilities(tables: Path) -> list[dict]:
    display = build_display(tables)
    effects = build_effects(tables)
    abilities: list[dict] = []

    for row in load_table(tables, "BattleSkillData").rows:
        scalars = {f.number: f.value for f in row.fields if isinstance(f.value, int)}
        # Skill rows carry comma-separated parameter strings ("1,1,pow,800,..." and "800,0"); the second is the
        # per-skill multiplier in thousandths of ATK (measured: Makiatto 900 -> 1630 damage over 2 hits).
        params_text = {}
        for field in row.fields:
            if not isinstance(field.value, bytes):
                continue
            try:
                text = field.value.decode("ascii")
            except UnicodeDecodeError:
                continue
            if text and all(32 <= ord(ch) < 127 for ch in text) and "," in text:
                params_text[f"f{field.number}"] = text
        linked: list[int] = []
        for number in (10, 17, 27):  # 10 = primary edge; 17/27 = rarer ones, see the investigation log
            value = scalars.get(number)
            if isinstance(value, int) and value in effects:
                linked.append(value)

        shown, how = resolve_display(display, row.id)
        divisor = 1 if how is None else {"exact": 1, "parent10": 10, "parent100": 100}[how]
        abilities.append(
            {
                "schema": 1,
                "kind": "ability",
                "skill_id": row.id,
                "display_id": row.id // divisor if shown else None,
                "display_match": how,
                "name": (shown or {}).get("name"),
                "description": (shown or {}).get("description"),
                "short": (shown or {}).get("short"),
                "params": scalars,
                "params_text": params_text,
                "effects": [effects[e] for e in linked],
                "sources": ["BattleSkillData", "BattleEffectData", "BattleSkillDisplayData",
                            "LangPackageTableEnusData"],
            }
        )

    return abilities


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tables", type=Path, default=DEFAULT_TABLES, help="table directory")
    parser.add_argument("--out", type=Path, help="write JSONL here (default: stdout)")
    parser.add_argument("--limit", type=int, default=0, help="only the first N abilities")
    parser.add_argument("--pretty", action="store_true", help="indented JSON (debugging)")
    args = parser.parse_args()

    if not args.tables.is_dir():
        print(f"table directory not found: {args.tables}", file=sys.stderr)
        return 2

    abilities = build_abilities(args.tables)
    if args.limit:
        abilities = abilities[: args.limit]

    with_text = sum(1 for a in abilities if a["name"] and a["description"])
    with_effects = sum(1 for a in abilities if a["effects"])
    with_mult = sum(1 for a in abilities if any(e["candidate_multiplier_pct"] for e in a["effects"]))

    payload = (
        json.dumps(abilities, indent=2, ensure_ascii=False)
        if args.pretty
        else "\n".join(json.dumps(a, ensure_ascii=False) for a in abilities)
    )

    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(payload + "\n", encoding="utf-8")
        print(f"wrote {len(abilities)} abilities to {args.out}", file=sys.stderr)
    else:
        print(payload)

    print(
        f"catalogue: {len(abilities)} abilities | {with_text} with name+description "
        f"({100 * with_text / max(1, len(abilities)):.0f}%) | {with_effects} with effects | "
        f"{with_mult} with a candidate multiplier",
        file=sys.stderr,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
