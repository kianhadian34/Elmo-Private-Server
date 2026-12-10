#!/usr/bin/env python3
"""table-diff - what actually changed between two client table sets.

The question this answers: **"a patch landed - is this a content drop, a system change, or just a re-export?"**

A table-set bump rewrites nearly every file: the exporter re-emits rows, strings and ordering, so a byte-level
diff reports thousands of "changes" that mean nothing. Measured on Haoplay `1212770 -> 1229935` (2026-12-10):
2,409 of 4,201 files differ byte-for-byte, and the **semantic** delta was six banners and 28 items.

So this tool prints two layers and keeps them apart:

  * **file layer** - added / removed / resized / same-size-but-different (md5), so a layout move or a genuinely
    rewritten table is visible at a glance;
  * **id layer** - for a curated set of entity tables, the row ids that appeared or disappeared. That is the
    layer a session acts on: new dolls, weapons, banners, stages, items.

Contract:

  * never writes to either tree - the only output is the report on stdout (and an optional JSON);
  * a table missing on one side is reported, not skipped silently: `ItemLimitData`/`LobbyConfigData` moved from
    the table root into each region folder in 1229935, and a silent skip would hide exactly that;
  * hashing only runs on files whose **size** matches, so a resized table is never hashed twice;
  * ids are read through `tools/ntrtables` like every other table question here - never by guessing a layout.

Usage:

    python scripts/table-diff.py <old-tables-dir> <new-tables-dir> [--json out.json] [--no-hash] [--tables a,b]

Typical pair: the server's staged set (old) against the client's LocalCache table dir (new), e.g.

    python scripts/table-diff.py ElmoSimulator/bin/Debug/net8.0/Resources/Tables \
        "F:/Exilium Standalone Global/GF2Exilium/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table"

Exit: 0 the report was produced - 2 cannot run (missing directory or ntrtables).
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(REPO, "tools", "ntrtables"))

try:
    import ntrtables as nt  # type: ignore[import-not-found]
except ImportError:  # pragma: no cover
    print("cannot import tools/ntrtables/ntrtables.py - run from the repository", file=sys.stderr)
    raise SystemExit(2)

# The tables a session actually acts on. Root first, then the region-localised ones that only exist under us/.
KEY_TABLES = [
    "GunData", "GunWeaponData", "WeaponModData", "CostumeData", "EnemyData", "CoreData", "SkillGroupData",
    "us/GachaData", "us/StageData", "us/ItemData",
]


def index(root: str) -> dict[str, int]:
    out: dict[str, int] = {}
    for dirpath, _, files in os.walk(root):
        for name in files:
            if not (name.endswith(".bytes") or name.endswith(".txt")):
                continue
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, root).replace(os.sep, "/")
            out[rel] = os.path.getsize(full)
    return out


def md5(path: str) -> str:
    digest = hashlib.md5()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def row_ids(path: str) -> set[int] | None:
    try:
        table = nt.load(path)
    except Exception:
        return None

    ids: set[int] = set()
    for row in table.rows:
        value = row.as_dict().get("f1")
        if isinstance(value, int):
            ids.add(value)
    return ids


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="diff two GF2 table sets, semantically")
    parser.add_argument("old", help="the staged/baseline table directory")
    parser.add_argument("new", help="the incoming table directory")
    parser.add_argument("--json", dest="json_path", default=None, help="also write the file lists here")
    parser.add_argument("--no-hash", action="store_true", help="skip the content check (fast, size-only)")
    parser.add_argument("--tables", default=None, help="comma-separated table names to id-diff (default: curated set)")
    args = parser.parse_args(argv)

    for path in (args.old, args.new):
        if not os.path.isdir(path):
            print(f"not a directory: {path}", file=sys.stderr)
            return 2

    old, new = index(args.old), index(args.new)
    added = sorted(set(new) - set(old))
    removed = sorted(set(old) - set(new))
    common = sorted(set(old) & set(new))
    resized = [name for name in common if old[name] != new[name]]
    same_size = [name for name in common if old[name] == new[name]]

    print(f"old {len(old):5} files   new {len(new):5} files")
    print(f"added {len(added)}   removed {len(removed)}   resized {len(resized)}   same-size {len(same_size)}")
    if added:
        print("added  :", ", ".join(added[:20]) + (" …" if len(added) > 20 else ""))
    if removed:
        print("removed:", ", ".join(removed[:20]) + (" …" if len(removed) > 20 else ""))

    content_changed: list[str] = []
    if not args.no_hash:
        for name in same_size:
            if md5(os.path.join(args.old, name)) != md5(os.path.join(args.new, name)):
                content_changed.append(name)
        print(f"same-size but different content: {len(content_changed)}")

    print()
    print("id-level delta (the layer that matters):")
    tables = [t.strip() for t in args.tables.split(",")] if args.tables else KEY_TABLES
    for name in tables:
        rel = name if name.endswith(".bytes") else name + ".bytes"
        old_path, new_path = os.path.join(args.old, rel), os.path.join(args.new, rel)

        if not (os.path.exists(old_path) and os.path.exists(new_path)):
            side = "old" if not os.path.exists(old_path) else "new"
            print(f"  {name:18} missing on the {side} side")
            continue

        before, after = row_ids(old_path), row_ids(new_path)
        if before is None or after is None:
            print(f"  {name:18} could not be parsed")
            continue

        gained, lost = sorted(after - before), sorted(before - after)
        marker = "" if not (gained or lost) else "   <-- changed"
        print(f"  {name:18} rows {len(before):5} -> {len(after):5}  +{len(gained)} -{len(lost)}{marker}")
        if gained:
            print(f"      added  : {gained[:12]}{' …' if len(gained) > 12 else ''}")
        if lost:
            print(f"      removed: {lost[:12]}{' …' if len(lost) > 12 else ''}")

    if args.json_path:
        json.dump(
            {"added": added, "removed": removed, "resized": resized, "content_changed": content_changed},
            open(args.json_path, "w"),
            indent=1,
        )
        print(f"\nfile lists written to {args.json_path}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
