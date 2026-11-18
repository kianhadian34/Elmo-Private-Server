# 01 — Scope and goals

## The problem

The DPS simulator (`C:\Personal Programs\Girls Frontline 2 Simulation`) has to be taught what every ability does:
damage type, multiplier, hit count, targeting, conditions, buff interaction. Today that is done by reading
tooltips and playing fights one at a time — a grind that scales with the roster and is re-done whenever a patch
changes numbers.

The game itself already knows all of it. The goal is to **extract that knowledge** instead of transcribing it:
a battle becomes a labelled dataset, and abilities become table-derived records that measured damage confirms or
refutes.

## What "done" looks like

| # | criterion | how it is proved |
|---|---|---|
| 1 | one battle produces a machine-readable hit stream | a JSONL file with one `hit` record per damage event, joined to the battle's `battle` record |
| 2 | every hit carries exact inputs | the `battle` record's per-doll stats equal the server's `f22` log line for that deploy |
| 3 | every ability has a catalogue row | `BattleSkillData` row + its effects + its tooltip, exported as `ability` records |
| 4 | coefficients are recoverable | for a sample of abilities, `damage ÷ (ATK × known modifiers)` reproduces the catalogue's candidate multiplier |
| 5 | the simulator can be regression-tested | a report that replays recorded battles and prints predicted versus measured damage per ability |

Criteria 1–3 are pipeline work. 4 and 5 are the point: they turn "I think this ability is 120 % ATK" into a
checked statement.

## Explicitly out of scope

- **Automating gameplay.** Input automation is not part of this project. Fights are played by the operator; the
  recorder observes.
- **Modifying the simulator project.** It consumes exported data. Nothing in it is edited from here.
- **Writing to game memory.** Read-only, always. This is a hard invariant (see `04-architecture.md`).
- **Retail first.** The lab (our own server) is where this is built and validated; retail support is a later
  source with a different risk profile, not a prerequisite.
