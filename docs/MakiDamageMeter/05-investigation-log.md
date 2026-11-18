# 05 — Investigation log

Dated, method-first, verdict-last. Newest entries on top. Anything not measured is marked as such; nothing here
is a plan.

---

## 2026-11-17 — table reconnaissance (first pass)

**Question.** Can the ability system be extracted from tables alone, and where is the damage number?

**Method.** Loaded `BattleSkillData`, `BattleEffectData`, `BattleSkillDisplayData`, `BattleBuffData` with
`tools/ntrtables`. For each field of `BattleSkillData`, intersected its values against the set of
`BattleEffectData` ids to find the linking field. Inventoried every scalar field of `BattleEffectData`
(presence count and min/max) to find percentage-shaped distributions.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | `BattleSkillData` has **12,609** rows; `BattleEffectData` **766**; `BattleSkillDisplayData` **6,710**; `BattleBuffData` **24,654** | [VERIFIED-REPO] |
| 2 | **`BattleSkillData.f10` is the skill → effect edge**: its values are `BattleEffectData` ids in **8,363** rows. `f17` in 297, `f27` in 42 | [VERIFIED-REPO] |
| 3 | `BattleEffectData.f20` = **765 rows, range 40…400, mode 100** — a percentage distribution with 100 as the natural "100 %" mode | **[INFERRED]** candidate damage multiplier |
| 4 | `BattleEffectData.f4` is **always 3** where present (638 rows); `f36` is **7 in 743 of 766** rows | [VERIFIED-REPO]; meaning **[UNKNOWN]** |
| 5 | Buff ids are **sparse** over 1…2,141,000,253, so "this value is a buff id" is not a usable test — an earlier pass that reported buff links on fields 18/19/24/60 was a false positive from dense small integers | [VERIFIED-REPO] |
| 6 | `BattleSkillDisplayData` carries packed id arrays (f2, f3, f5, f8, f10, …) — the skill → display/lang link exists but its field semantics are unread | [VERIFIED-REPO] |

**Verdict.** The catalogue is buildable from tables without touching the game. The damage side has a strong
candidate field (`f20`) that needs one measured hit to confirm or refute. Conditions remain the real unknown.

**Next probe (cheapest decisive test).** Take one ability whose tooltip states a percentage, find its
`BattleSkillData` row, follow `f10` to the effect, and compare `f20` with the tooltip. If they match on three
different abilities, the multiplier field is settled.

---

## 2026-11-17 — what the network does *not* carry

**Question.** Can hits be read from the traffic instead of the process?

**Method.** Decoded `CS_StageResult` (10310) from a retail battle capture; searched every capture for the
`20701–20713` battle channel; read the channel's message definitions from the proto.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | `CS_StageResult` is **63 B**: `count`, `battle_result` (an enum), `ivd` int64 array, two version strings — **no damage, no per-doll data** | [VERIFIED-EXTERNAL] |
| 2 | `20701–20713` (`CS_BattleLogin`, `CS_BattlePlayerAction` with its `role_action`/`end_round`/`tactic_skill` oneof, `SC_BattlePresentationEvent`) appears in **zero** PvE captures — it is the online-battle path | [VERIFIED-EXTERNAL] |
| 3 | Retail ships `NEP2.dll` (**39 MB, packed, one unnamed export**) and `KernelDumpAnalyzer.exe`; **no kernel driver or service** matching an anti-cheat exists on this machine | [VERIFIED-EXTERNAL] |

**Verdict.** PvE outcomes are client-only. The pipeline needs a client reader; the retail posture should be
external and read-only (no injection) because the game carries its own user-mode protection module.

---

---

## 2026-11-17 — the text chain, and a working extractor

**Question.** Where do a skill's name and description live, and how much of the roster can be catalogued without
touching the game?

**Method.** Intersected every field of `BattleSkillDisplayData` against the sets of `BattleSkillData` ids and
`LangPackage` ids; then resolved three real skills end to end (display row → lang id → UTF-8 text). Built
`MakiDamageMeter/src/catalogue.py` and ran it over all 12,609 skill rows.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | **`BattleSkillDisplayData.f1` is the skill id** — 6,560 rows carry a value present in `BattleSkillData` | [VERIFIED-REPO] |
| 2 | **`f2`, `f3`, `f5`, `f6`, `f8` carry `LangPackage` ids in 6,710 / 6,710 rows** — the text is always there | [VERIFIED-REPO] |
| 3 | The chain resolves: `6704101 → "Light Bomber"`, `6864101 → "Wintry Grave"` with full descriptions | [VERIFIED-REPO] |
| 4 | Level variants share the parent's text: falling back to `skill_id // 10` adds **1,771** rows, `//100` adds **240** | [VERIFIED-REPO] |
| 5 | Final coverage: **6,499 exact + 1,771 parent10 + 240 parent100 = 8,397 of 12,609 (67 %)** with name and description; 4,099 have no display row at any depth | [VERIFIED-REPO] |
| 6 | The extractor produced a **12,609-record JSONL** (8.6 MB) in one pass, 8,363 of them with effects and a candidate multiplier | [VERIFIED-REPO] |

**Verdict.** M2 is no longer speculative — a working prototype exists (`MakiDamageMeter/src/catalogue.py`) and
the per-ability text grind is now a join. The 4,099 rows without text are untriaged; the 49 % of skills without
effects (4,246) are the ones whose damage comes from a follow-up skill or a buff rather than their own effect row.

**Command.**

```
python MakiDamageMeter/src/catalogue.py --out catalogue.jsonl
catalogue: 12609 abilities | 8397 with name+description (67%) | 8363 with effects | 8363 with a candidate multiplier
```


---

## 2026-11-17 — M1 plumbing: the anchor works, the actor does not exist yet

**Question.** Can a read-only external process find live game values in the standalone client, and can the server
half of the dataset be produced automatically?

**Method.** Built `MakiDamageMeter/probes/scan_hp.py` (read-only `ReadProcessMemory`, process chosen **by path**)
and `MakiDamageMeter/src/winmem.py` + `src/collector.py`. Implemented `BattleRecordWriter` on the server and wired
it into `HandleStageInto`. Ran the scanner against the running standalone client while it sat at the title screen.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The scanner attaches to the **standalone** by path while Steam retail runs alongside it — the two are both `GF2_Exilium.exe` | [VERIFIED-EXTERNAL] |
| 2 | A sweep reads **1.9–2.2 GB** of committed, readable memory and returns matches for a searched `int32` | [VERIFIED-EXTERNAL] |
| 3 | `4701` (Qiongjiu's HP) returned **179 addresses** at the title screen — value matches alone are *not* anchors; they must be discriminated by watching which ones change during a fight | [VERIFIED-EXTERNAL] |
| 4 | `5110441` (her weapon `stc_id`) returned **0** — the roster is not in memory before login, which is a useful negative: absence of a value is evidence about load state | [VERIFIED-EXTERNAL] |
| 5 | The server writes one `battle` record per deploy to `artifacts/battles/battles.jsonl` (or `ELMO_BATTLE_LOG`), with `f22` per doll, skill/key/boost ids, stage and seed | [VERIFIED-REPO] |
| 6 | Collector failure path is explicit: with no battle record it refuses with "deploy a team first" rather than scanning blindly | [VERIFIED-REPO] |

**Verdict.** The mechanical half of M1 is done and proven; the discriminating half needs a live fight. The 179
`4701` hits are exactly why the collector anchors on *changes*, not on values: a unit's HP is the field that moves
when a hit lands, and everything else holding the same number does not.

**Still open in M1.** Attacker attribution. Nothing in this pass names the acting doll; the turn/actor field is
the next thing to find, and the collector's `--dump-window` mode exists to dump the `int32` neighbourhood of a
resolved anchor so that field can be identified from a real battle.


## Open questions (carried forward)

| # | question | blocks | how it gets answered |
|---:|---|---|---|
| 1 | Is `BattleEffectData.f20` the damage percentage? | the whole damage side of the catalogue | one measured hit against a known tooltip (M1/M3) |
| 2 | Does the client's damage RNG derive from `StageBattle.RandomSeed`? | paired A/B experiments | two runs, same seed, same actions, compare crit pattern |
| ~~3~~ | ~~Which `BattleSkillDisplayData` field maps a skill to its tooltip?~~ **ANSWERED 2026-11-17**: `f1` = skill id, `f2/f3/f5` = name/description; 67 % coverage with the parent fallback | — | resolved |
| 4 | Where does the battle unit array live, and is it findable by HP-value anchor? | the lab collector | **partly answered 2026-11-17**: a raw HP value is not discriminating (179 hits); the anchor is the *changing* field — needs one live fight |
| 5 | Does the client keep per-hit damage anywhere after it is displayed (a log, a result panel)? | a collector-free path | inspect a finished battle's result screen and any `Player.log` |
