"""Generate scripts/starter-account.sql from the live database.

The starter account is defined as *exactly* what the account holds right now, so the snapshot is generated
from the database rather than described in prose. Explicit row ids are kept and the identity sequences are
re-seeded afterwards, so a restore reproduces the same rows byte for byte.

Table discovery is deliberate: every table that carries an `AccountUid` column is wiped and snapshotted, so a
new account-scoped table cannot be forgotten the way `StageRecords` was (P306). Do not replace this with a
hardcoded list, and do not derive it from foreign keys — `StageRecords` has the column but no FK constraint,
and it is the table that silently stopped being reset.

Usage:
    python scripts/make-starter-snapshot.py            # rewrite scripts/starter-account.sql
    scripts\\reset-starter.cmd                          # then prove it round-trips

Rows are written with explicit ids (`OVERRIDING SYSTEM VALUE`) and every identity sequence is re-seeded from
the maximum id, so a restore is byte-identical to the state this ran against.
"""
import csv
import datetime
import os
import re
import subprocess

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(REPO, "scripts", "starter-account.sql")
TMP = os.path.join(REPO, "artifacts", "snapshot-tmp")
os.makedirs(TMP, exist_ok=True)

PSQL = r"C:/Program Files/PostgreSQL/16/bin/psql.exe"

cfg = open(os.path.join(REPO, "ElmoSimulator", "appsettings.json"), encoding="utf-8-sig").read()
parts = dict(
    (p.split("=", 1)[0].strip(), p.split("=", 1)[1].strip())
    for p in re.search(r'"Postgres"\s*:\s*"([^"]+)"', cfg).group(1).split(";")
    if "=" in p
)
PW, USER, DB = parts.get("Password"), parts.get("Username", "postgres"), parts.get("Database", "elmosimulator")
HOST = parts.get("Host", "127.0.0.1")


def psql(sql, copy_from=None):
    env = dict(os.environ, PGPASSWORD=PW)
    return subprocess.run([PSQL, "-w", "-U", USER, "-h", HOST, "-d", DB, "-t", "-A", "-c", sql],
                          capture_output=True, text=True, env=env)


def account_tables():
    """Every table with an AccountUid column — by column, never by FK (see the module docstring)."""
    r = psql("SELECT c.relname FROM pg_class c JOIN pg_attribute a ON a.attrelid = c.oid "
             "AND a.attname = 'AccountUid' WHERE c.relkind = 'r' ORDER BY 1")
    tables = [line.strip() for line in r.stdout.splitlines() if line.strip()]
    if not tables:
        raise SystemExit("no account-scoped tables found — is the database up?")
    return tables


def columns(table):
    r = psql("select column_name||':'||data_type from information_schema.columns "
             f"where table_name='{table}' order by ordinal_position")
    return [tuple(line.split(":", 1)) for line in r.stdout.strip().splitlines() if ":" in line]


def literal(value, typ):
    if value == "" or value == "NULL":
        return "NULL"
    if typ.startswith("ARRAY"):
        inner = value.strip("{}")
        return "'{}'" if inner == "" else "'{" + ",".join(inner.split(",")) + "}'"
    if typ in ("integer", "bigint", "numeric", "smallint"):
        return value
    if typ == "boolean":
        return "true" if value.lower() in ("t", "true") else "false"
    if typ == "jsonb":
        return "'" + value.replace("'", "''") + "'::jsonb"
    if typ.startswith("timestamp"):
        return "'" + value + "'"
    return "'" + value.replace("'", "''") + "'"


def dump(table):
    cols = columns(table)
    names = ", ".join(f'"{c}"' for c, _ in cols)
    csv_path = os.path.join(TMP, f"{table}.csv")
    psql(f'\\copy (SELECT * FROM "{table}" ORDER BY "Id") TO \'{csv_path}\' CSV HEADER')
    rows = list(csv.DictReader(open(csv_path, encoding="utf-8")))
    if not rows:
        return f"-- {table}: empty\n", 0
    values = ["  (" + ", ".join(literal(row[c], t) for c, t in cols) + ")" for row in rows]
    head = f'INSERT INTO "{table}" ({names}) OVERRIDING SYSTEM VALUE VALUES\n'
    return head + ",\n".join(values) + ";\n", len(rows)


tables = account_tables()
body, counts = [], {}
for t in tables:
    sql, n = dump(t)
    counts[t] = n
    body.append(f"-- ===== {t} ({n} row(s)) =====\n{sql}")

seqs = "\n".join(
    f"SELECT setval(pg_get_serial_sequence('\"{t}\"','Id'), COALESCE((SELECT MAX(\"Id\") FROM \"{t}\"), 1));"
    for t in tables)

wipes = "\n".join(f'DELETE FROM "{t}" WHERE "AccountUid" = 1;' for t in tables)

verify_cols = ",\n       ".join(f'(SELECT count(*) FROM "{t}") AS {t.lower()}' for t in tables)

script = f"""-- Starter account snapshot — generated from the live database on {datetime.date.today()}.
-- Restores uid 1 to exactly the state documented in docs/handoff-global-standalone.md.
-- Regenerate:  python scripts/make-starter-snapshot.py
-- Run:         psql -U postgres -h 127.0.0.1 -d elmosimulator -f scripts/starter-account.sql
--
-- Every table carrying an AccountUid column is wiped and restored here, discovered from the column rather
-- than a hardcoded list, and the stage history is captured inline (no side-car seed script): an account with
-- no cleared stages is read by the client as brand new and replays the tutorial (P298).
BEGIN;

-- Wipe every account-scoped table (uid 1 is the only account on this server).
{wipes}

{chr(10).join(body)}
-- Re-seed identity sequences so future inserts do not collide with the explicit ids above.
{seqs}

COMMIT;

SELECT {verify_cols};
SELECT g."GunId", g."Level", g."Grade", g."CostumeId", g."WeaponId", w."WeaponId" AS weapon_def, w."GunId" AS weapon_owner
FROM "Guns" g LEFT JOIN "Weapons" w ON w."Id" = g."WeaponId" ORDER BY g."GunId";
"""

open(OUT, "w", encoding="utf-8", newline="\n").write(script)
print(f"wrote {OUT} ({len(script):,} bytes) from {len(tables)} account table(s)")
for t in tables:
    print(f"  {t:<16} {counts[t]:>5} row(s)")
