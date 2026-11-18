# MakiDamageMeter

Combat data extraction for **GFL2 Exilium** — the pipeline that turns a battle into machine-readable
records (`battle`, `hit`, `ability`) so the DPS simulator can be built and validated from evidence instead of
hand-audited tooltips.

**Status: scaffolding + investigation. No code yet.** The design, the data sources and the open questions live
in [`docs/MakiDamageMeter/`](../docs/MakiDamageMeter/README.md) — read that first.

## Layout

| path | what |
|---|---|
| `src/catalogue.py` | **working** — dumps every ability (skill id, name, description, effects, candidate multiplier) to JSONL from the tables alone |
| `src/winmem.py` | read-only process-memory API (path-based process selection, region sweep, `int32` reads) |
| `src/collector.py` | **working, awaiting a live fight** — anchors on the deployed dolls' HP, polls their addresses and writes every change as a `hit` record |
| `probes/scan_hp.py` | the M1 spike: `scan` a value, `watch` addresses, print a hex window |
| `../docs/MakiDamageMeter/` | the documents: scope, data sources, schema, architecture, investigation log, roadmap |

## Recording a fight (M1)

1. Start the server (`scripts\run-server-global-3.0.cmd`) and the standalone client (`scripts\launch-client.cmd`).
2. Deploy a team — the server writes a `battle` record to `artifacts/battles/battles.jsonl` at `StageInto`, carrying
   each doll's exact `f22`, skill ids and the battle seed.
3. Start the collector **before** pressing Combat Start — it arms on the next battle record:

```
python MakiDamageMeter/src/collector.py --wait 120 --retry 30 --seconds 240 --dump-window 512 --out hits.jsonl
```

4. Press Combat Start and play the fight. Every HP change on a watched address becomes a line in `hits.jsonl`, and `hits.dumps.json` holds the
   `int32` neighbourhood of each anchor — that dump is how the turn/actor field gets found next.

Read-only by construction: the collector opens the process with `PROCESS_VM_READ` only and has no write path.

## The idea in one paragraph

A PvE battle in this game is computed inside the client and thrown away: `CS_StageResult` is 63 bytes and carries
no damage at all. But **we own the server**, so the *inputs* to every fight are already ours — exact `f22` stats,
the `f11`/`f12` skill lists, weapon/attachments/keys, the stage configuration, and the battle's `RandomSeed`.
Only the *outcomes* have to come from the client. Join the two and every hit becomes a labelled sample:
`damage = f(stats, skill, target, buffs)` with both sides of the equation measured.

## Non-negotiables

- **Read-only on the game.** The collector never writes to game memory.
- **The simulator project is read-only.** `C:\Personal Programs\Girls Frontline 2 Simulation` is a consumer of
  this data, never a target of edits.
- **No invented mechanics.** A table row is data; what it *means* is a hypothesis until a measured hit confirms it.
