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
| `src/` | the collector and the join/calibration tools (not started) |
| `probes/` | throwaway experiments — each one answers a single question and is deleted or promoted |
| `../docs/MakiDamageMeter/` | the documents: scope, data sources, schema, architecture, investigation log, roadmap |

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
