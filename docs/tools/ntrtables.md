# `ntrtables` — `.bytes` table reader/writer

## 1. Status

**verified** — 2026-10-29, audit Phase 249. Code: [`tools/ntrtables/ntrtables.py`](../../tools/ntrtables/ntrtables.py).
Self-test: 13/13 (`ntrtables verify`, exit 0), of which 4 are live known-answer checks against the client's
`us/GachaData.bytes`. Used on new data in P246–P247 and its output matched results confirmed independently
(in-game rail, DB) — which is what "verified" means in this folder.

## 2. Why it exists

Every table operation in this project used to be an ad-hoc Python snippet in the Hermes scratch directory,
written to a specific table's shape, deleted by pruning, and re-written next session with the same bugs.
The concrete incidents:

| Phase | Symptom | Cost | Root cause the tool ends |
|---|---|---|---|
| P197 | a watcher id `1030001` appeared in a payload that does not contain it | wrong conclusion recorded, then retracted | `dict(fields)` collapsed repeated fields — the second value overwrote the first |
| P238 | per-node watcher block reverted | a working change was rolled back on the strength of a fake reading | same collapse, this time of `f25` |
| P246 | every doll name came back truncated (`oymastinaSSR01…`) | first dedupe pass found 6 "duplicates" instead of 105 | a length-delimited slice started at the length byte instead of after it |
| P246 | `PermissionError` mid-edit | patch failed with the client running | the tool refuses up front and names the cause |
| P246 | the bulk-edit loop hung until the kernel was killed | one 300 s timeout, state lost | row parsing advances an explicit offset; the loop is bounded by the file end |
| P247 | `f30` treated as an int, then as a nested message | a dedupe key that worked by accident | payload classification is explicit and printed |
| P147/P241 | `DormFormationData` rebuild black-screened the dorm | client had to be restarted from a backup | the tool **cannot** rebuild: equal-width in-place only |

The lesson all seven share: **a table reader that guesses is worse than no reader**, because its wrong output
looks exactly like data.

## 3. Interface

```text
ntrtables info   <table>
ntrtables rows   <table> [--id N] [--limit N]
ntrtables show   <table> (--id N | --row N) [--deep] [--json]
ntrtables diff   <a> <b> [--values]
ntrtables patch  <table> --field K --set V [--id N | --row N] [--case first|last] [--apply]
ntrtables verify [--verbose]
```

* `info` — file size, md5, header length and preview, row count, tail bytes skipped, then a per-field
  histogram: how many rows carry the field, wire types, varint range, whether it repeats, and the payload
  classes seen (`string`/`nested`/`packed_varint`/`bytes`).
* `rows` — one line per row: index, `f1` value, payload length, field count, file offset of the payload.
* `show` — field tree with the **offset of each value inside the file**, which is what a patch needs. `--deep`
  descends one nesting level. `--json` prints the diagnostic dict, where repeats are lists.
* `diff` — field presence, wire/kind drift, payload-width drift, row-count delta. `--values` additionally
  reports rows whose field values differ (capped at 25 printed rows, with a total).
* `patch` — one varint field in one row, in place. Refuses non-varint fields and width changes.
* `verify` — the fixtures below. Set `NTRTABLES_CLIENT_TABLE` to include the live checks.

Exit codes: `0` success · `1` usable but degraded (drift reported, unparsed rows) · `2` refused or failed.
Scripts should treat `1` and `2` as "do not cite this output as evidence".

## 4. Invariants

* **Must not** collapse repeated fields. Any consumer that wants a scalar asks for `first()` explicitly.
* **Must not** write without `--apply`. Without it, `patch` prints the offset and the before/after bytes and
  exits 0.
* **Must not** change the file size. A patch that would is refused; there is no rebuild path.
* **Must not** change the row count. After writing, the file is re-read and the row count compared; a
  difference exits 2 and tells the operator to restore the backup.
* **Must not** write while the file is locked, or leave a partial write. `PermissionError` is converted into a
  refusal with the reason.
* **Must not** silently guess a payload's class. `show` always prints the chosen class; `info` lists the classes
  per field.
* **Must not** overwrite an existing backup: the first backup of a table is kept.

## 5. Design decisions

**Classification order: printable → string first.** A length-delimited payload is a string if every byte is
printable ASCII; only then is nesting tried, then packed varints, then raw bytes. The order is deliberate: art
prefabs, icon names, pool strings and — measured in P279 — `f30` (the featured doll id, stored as the string
`"1073"`) all live in fields that a nesting-first classifier would mis-read as messages. The cost is that a
packed varint run that happens to be all printable is reported as a string; `info` shows both classes when a
field is mixed, so the ambiguity stays visible instead of silent.

**Equal width only.** Widening a varint changes the row length, which changes the row's length varint, which
means rewriting the container. P147 established that in-place writes are safe and rebuilds are not (the dorm
black screen). So `patch` encodes into the existing byte width and refuses when the value does not fit —
`encode_varint(1 << 40, 3)` raises, and that is one of the fixtures.

**Offsets, not offsets-into-a-model.** `show` prints the absolute file offset of each value. That is what made
the P246 edits possible by hand, so it is what the tool exposes; it keeps the tool usable even for a field whose
semantics are unknown.

**`as_dict` is diagnostic, not authoritative.** It exists so a human can print a row quickly, and it returns
lists for repeats. It is not a serialisation format and nothing downstream should depend on it.

**`diff` separates schema from values.** Schema drift (`--values` absent) is the build-migration question; value
drift is the "what did I actually change" question. Mixing them hides the first behind hundreds of the second.

## 6. Test plan

`ntrtables verify` builds synthetic tables in `_selftest.bytes` (removed afterwards) and asserts:

| # | Fixture | Known answer | Failure it pins |
|---|---|---|---|
| 1 | row with `f25` twice | 2 occurrences preserved | P197/P238 repeated-field collapse |
| 2 | same row via `as_dict` | `f25` is a **list** | silent scalarisation |
| 3 | `f32` = nested message holding a string | class `nested` | classification |
| 4 | inner string | exactly `VoymastinaSSR01_GunGetShow` | P246 off-by-one truncation |
| 5 | `f7` = `01 02 03` | `packed_varint [1,2,3]` | packed runs |
| 6 | patch `f8` `1858114799 → 1750000000` | value changed, rc 0 | equal-width patch |
| 7 | same patch | file size unchanged | accidental rebuild |
| 8 | `1 << 40` into 3 bytes | `Refused` | silent widening |
| 9 | truncated header | `TableError` | garbage in, garbage out |
| 10 | live table row count | 219 | live regression |
| 11 | live table size | 111,602 B | live regression |
| 12 | live `207001` | `f4 == 3` (character banner) | P247 family discriminator |
| 13 | live `208001` | `f4 == 4` (weapon banner) | P247 family discriminator |

Live checks are skipped when `NTRTABLES_CLIENT_TABLE` is unset, so the suite runs on a machine with no client.

## 7. Open questions

* The **header** (3,107 B for `GachaData`, itself a protobuf) is parsed only for its length. Its meaning — schema
  version, field list, language — is not decoded; `diff` compares it byte-for-byte instead.
* **Printable packed varints** are classified as strings; there is no disambiguator yet.
* **Length-delimited patches** (changing a string of a different length) are out of scope by invariants, so
  renaming an art prefab or a pool string cannot be done with this tool.
* No **multi-field** or **multi-row** patch transaction; each `patch` is one value. Today's bulk work is a loop
  over the CLI or a short script that imports the module.
* `f30` being a string is measured on `GachaData` only. Other tables may store ids as varints; do not generalise
  without checking `info`.

## 8. Links

* [`tools/README.md`](../../tools/README.md) — tool index and conventions.
* [`docs/tools/README.md`](../tools/README.md) — status vocabulary and document skeleton.
* [`docs/audit/06-phases-241-332.md`](../audit/06-phases-241-332.md) — P246/P247 (the failures), P279 (this tool).
* [`docs/doll-release-order.md`](../doll-release-order.md), [`docs/handoff-global-standalone.md`](../handoff-global-standalone.md) —
  the banner work whose editing loop this tool replaces.
