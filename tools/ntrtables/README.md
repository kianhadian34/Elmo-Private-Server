# `tools/ntrtables/` — `.bytes` table reader/writer with a refusal policy

**Status: verified (P279).** 13/13 self-test checks pass, and the tool was used on the live client table
where its answers were confirmed against today's known results (219 rows, `f32` a plain string, 200 rows
changed between backup and patched file).
Document: [`docs/tools/ntrtables.md`](../../docs/tools/ntrtables.md).

Reads, inspects, diffs and patches the game's protobuf `.bytes` tables **without ever rebuilding one**.

```text
python tools/ntrtables/ntrtables.py info   <table>                      # header, rows, per-field histogram
python tools/ntrtables/ntrtables.py rows   <table> [--id N] [--limit N] # row index, id, length, offset
python tools/ntrtables/ntrtables.py show   <table> --id N|--row N [--deep] [--json]
python tools/ntrtables/ntrtables.py diff   <a> <b> [--values]          # schema drift, and value changes
python tools/ntrtables/ntrtables.py patch  <table> --field K --set V [--id N|--row N] [--apply]
python tools/ntrtables/ntrtables.py verify                             # known-answer self-test
```

Exit: `0` success · `1` usable but degraded (drift found, unparsed rows) · `2` refused / failed.

Three things it will not do, by design:

1. **collapse repeated fields** — `dict(fields)` is what produced a fake `1030001` in P197 and hid `f25`
   repeats in P238,
2. **change a table's size or row count** — patches are equal-width in place; a value that needs a wider
   varint is refused rather than rebuilt,
3. **write while the file is locked** — if the client holds it, it refuses and says so instead of half-writing
   (the P246 `PermissionError`).

Self-test needs no game files; set `NTRTABLES_CLIENT_TABLE` to add the live known-answer checks.
