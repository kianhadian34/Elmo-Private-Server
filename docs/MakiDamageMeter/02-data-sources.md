# 02 — Where the data lives

Three layers, in descending order of how much we already have. The first two need no client access at all.

## Layer 1 — the static catalogue (we hold it)

The server's table set is byte-identical to the client's (**1,580 tables**, `ElmoSimulator/bin/Debug/net8.0/
Resources/Tables`, parsed by `tools/ntrtables`). The ability system is entirely table-driven:

| table | rows | role | evidence |
|---|---:|---|---|
| `BattleSkillData` | **12,609** | one row per skill variant: costs, ranges, hit structure, effect links, **and comma-separated parameter text** (`f17`, `f23`) that carries the multiplier | [VERIFIED-REPO] |
| `BattleEffectData` | **766** | the effects a skill applies — the numbers behind damage | [VERIFIED-REPO] |
| `BattleSkillDisplayData` | **6,710** | skill → name and descriptions: **`f1` is the skill id** (6,560 rows); `f2/f3/f5/f6/f8` carry `LangPackage` ids in **every** row (name / full description / short description) | [VERIFIED-REPO] |
| `BattleBuffData` | **24,654** | buff definitions (ids are **sparse** across 1…2141000253, so "value is a buff id" is not a usable test) | [VERIFIED-REPO] |
| `BattleEffectConditionData` | 5 | conditional gates | [VERIFIED-REPO] |
| `LangPackageTableEnusData` | — | the English tooltip text for every id | [VERIFIED-REPO] |

### What the row shapes already tell us

**[VERIFIED-REPO]** `BattleSkillData.f10` carries `BattleEffectData` ids in **8,363 of 12,609** rows — measured by
intersecting every field's values against the set of effect ids. `f17` carries them in 297 rows, `f27` in 42.
That makes `f10` the primary skill → effect edge.

**[VERIFIED-REPO]** The text chain resolves end to end, exercised on real rows:

```
BattleSkillData.id 6704101 → display f2 "Light Bomber" · f3 "Selects 1 enemy target within 5 tiles and deals…"
BattleSkillData.id 6864101 → display f2 "Wintry Grave" · f3 "Selects the furthest enemy unit, dealing Freeze damage…"
```

Coverage of the join, measured over all 12,609 skill rows: **6,499 exact**, **1,771** through the parent at
`//10`, **240** through `//100`, and **4,099 with no display row at any depth** — the residue is assumed to be
non-player-facing (system/buff internals), which is **[INFERRED]** and unexamined.

**[VERIFIED-REPO]** `BattleEffectData` scalar field inventory (766 rows):

| field | rows | range | note |
|---:|---:|---|---|
| `f1` | 766 | 104 … 990000002 | row id |
| `f3` | 761 | 30 … `0xFFFFFFFFFFFFFFFF` | wide range, includes a sentinel (`-1` as u64) — meaning **[UNKNOWN]** |
| `f4` | 638 | **always 3** | constant where present; a type discriminator is plausible **[INFERRED]** |
| `f18` | 766 | 1 … 215 | **[UNKNOWN]** |
| `f19` | 361 | 1 … 11 | **[UNKNOWN]** |
| `f20` | 765 | **40 … 400**, mode **100** | a percentage-shaped distribution: **candidate damage multiplier** **[INFERRED]** |
| `f36` | 765 | **7 in 743 rows** | near-constant; target/element discriminator is plausible **[INFERRED]** |
| `f21` | 4 | 60 … 150 | rare, **[UNKNOWN]** |
| `f24` | 108 | 1 … 4 | **[UNKNOWN]** |

**The `f20` hypothesis is the single most valuable thing to confirm** (roadmap M3): if it is the damage
percentage, the catalogue's damage side is already extracted and only its *conditions* remain.

## Layer 2 — the exact inputs (we already produce them)

Our server logs, per deploy, the full input side of the fight [VERIFIED-REPO]:

```
StatMap uid=1 gun=1027 L60: ATK=2406 HP=4701 DEF=1374 %ATK=465 %HP=265 %DEF=170
  helix=0 love=105 pattern=245 weapon=49 attach=0 dispatch=231 crit+=0 critdmg+=250 boost+=0
  map=[1:2406 2:4701 4:1374 …]
```

plus `f11` (skills block), `f12` (key rings), the weapon/attachment/key record, the stage id, and — the lever —
**`StageBattle.RandomSeed`**, sent in `SC_StageStart` [VERIFIED-REPO, `StageHandler.HandleStageStart`].

**Why the seed matters [INFERRED]:** if the client's damage RNG derives from it, two runs with the same seed and
the same actions crit identically. A stat change then yields a *paired* difference, so a multiplier falls out
exactly instead of being estimated. This is the first experiment the recorder should run.

### The unit record (measured 2026-11-18)

224-byte records, anchored by the **8-byte `(id, id)` pair** (the id alone matches thousands of ints and is not
usable). Fields observed: `+0x00` id, `+0x04` id (duplicate), `+0x0C` level, **`+0x1C` HP**, **`+0x20` max HP**,
`+0x50` costume id, `+0xC8` Combat Effectiveness. Each doll appears twice, 224 bytes apart — which copy is live is
decided by watching them through a fight.

## Layer 3 — the outcomes (client only)

Measured constraints on every other route [VERIFIED-EXTERNAL, this session]:

| route | finding |
|---|---|
| `CS_StageResult` (10310) | **63 bytes**: `count`, `battle_result` (enum), `ivd` int64s, two version strings — **no damage, no per-doll stats** |
| the `20701–20713` battle channel | `CS_BattleLogin` / `CS_BattlePlayerAction` (`role_action`/`end_round`/`tactic_skill` oneof) — present in **zero** PvE captures; it is the online-battle path |
| retail protection | `NEP2.dll` **39 MB, packed, single unnamed export**; `KernelDumpAnalyzer.exe` present; **no kernel driver or service** found |

So the outcomes must be read from the client, in one of three ways:

| mode | mechanism | fidelity | risk |
|---|---|---|---|
| **lab, in-process** | injected read-only collector; unit array located by value (our `f22` HP values are the anchor) | per-hit, exact | none — our own server, `goon.dll` already injects |
| **retail, external** | `ReadProcessMemory` from a separate process; anchor on the **UI HP string** (`cur/max`), actor from the turn panel | ~10 Hz, damage = ΔHP | no injection; the game's protection module still sees a foreign process |
| **retail, screen** | `PrintWindow` + OCR of the same two fields | 2–5 Hz | none from the game process; least precise |

## Layer 3 (chosen) — the client's own Damage Stats screen

Measured 2026-11-18 on a live battle: after a fight the client shows **Mission Completed → Damage Stats** with
per-doll `Damage dealt / Stability broken / Damage taken / Damage healed`, a summary (`Damage dealt`, `Damage taken`,
`Combat turns`), and Challenge Points. Worked example: Qiongjiu Lv.60 dealt **29462**, took **28**, healed **4**,
broke **17** stability, over **7** turns.

That is authoritative and exact, and it is archived automatically by `src/damagestats.py` (dialog crop + full frame +
sidecar, keyed by `battle_id`) so it pairs with the server's `battle` record for the same fight.

**Why this and not the three reader modes.** All three were tried and measured (see the investigation log): the unit
records do not update during combat, the enemy's HP exists only as text and that text is a cached copy, and the HP bar
cannot be isolated by colour because the battle HUD has many red elements that move. The Damage Stats screen needs no
memory layout, no pixel heuristics and no OCR to *locate* — only to read the digits.

## What is permanently unavailable

- Per-hit damage over the network, in PvE. Measured above; do not look again without new evidence.
- Retail's exact stat block — our `f22` oracle exists only because we compute it.
- Any meaning of a table field that a measured hit has not confirmed.
