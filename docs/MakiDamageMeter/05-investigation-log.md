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


---

## 2026-11-18 — first live capture: the pipeline works, the anchors were UI copies

**Question.** Does the M1 collector survive a real fight end to end?

**Method.** Armed the collector before Combat Start on stage 80921 with five dolls deployed (1021, 1034, 1027,
1008, 1043). It detected the server's `battle` record by itself, attached read-only to pid 11624, resolved anchors
for all five, watched at 10 Hz for the fight, and dumped 512-byte windows per anchor.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The whole chain ran unattended: battle record → attach → anchors → 954 change records + window dumps | [VERIFIED-EXTERNAL] |
| 2 | **Most watched addresses were not HP.** They jumped to `1065353216` (`0x3F800000`, float `1.0`), `964689920`, `1056964608` (`0.5f`) — freed allocations reused by the allocator, not unit state | [VERIFIED-EXTERNAL] |
| 3 | Two addresses behaved exactly like HP: `0x008030F3EC0C` `3157 → 2261` (**896 damage**, one clean step) and `0x00805CB324` `1652 → 1650` | [VERIFIED-EXTERNAL] |
| 4 | Qiongjiu's watched address (`0x0080907D3A08`) was garbage — it sat at `4701` and then held float noise for the whole fight | [VERIFIED-EXTERNAL] |
| 5 | Copy counts depend on what is loaded: with the arena unloaded, `4701` appears **475** times, `1847` **672**, `2172` **1,029**, `1652` **1,182**, `3157` **530** — a raw value cannot be an anchor | [VERIFIED-EXTERNAL] |
| 6 | The **(cur, max) 8-byte pair** — `cur == max` at battle start — returns **0–4** addresses per doll instead of hundreds, and must break on the first hit | [VERIFIED-EXTERNAL] |
| 7 | A full sweep costs ≈6 s per 2 GB, so 15 sweeps (5 dolls × 3 shapes) is ≈90 s — too slow at battle start; pair-first reduces it to ≈30 s | [VERIFIED-EXTERNAL] |

**Verdict.** The mechanical chain is proven; anchor *selection* was the flaw, and it is now structural rather than
heuristic: pair-first discovery, with int32 only as a fallback. M1's acceptance is **not** met yet — attribution
still needs the actor field, and the first capture has no clean per-doll damage series to reconcile.

**Next.** One more fight with pair-first discovery; the pair that breaks at the first hit is the HP field, and its
512-byte window (dumped at attach) is where the AP/turn/actor fields should be visible as neighbours.


---

## 2026-11-18 — the unit array is real: 224-byte records, id at +0/+4, HP at +28

**Question.** Where is the battle unit itself, as opposed to the hundreds of UI copies of its HP?

**Method.** Second live capture (stage 80921, five dolls) with pair-first discovery, then offline analysis of the
419 dumped windows: for every window, every absolute address of a doll's id and of her HP, keeping only the pairs
at a fixed distance.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | A doll's **id and her HP are 28 bytes apart** — `id @X`, `hp @X+28` — and that relation holds across windows that overlap the same struct | [VERIFIED-EXTERNAL] |
| 2 | The id appears at **both `+0` and `+4`**, so a unit base can be validated as `mem[base]==id && mem[base+4]==id && mem[base+28]==hp` | [VERIFIED-EXTERNAL] |
| 3 | Records are **224 bytes apart** (`0xE0`): a run of six consecutive units was visible (`0x…8210, 82F0, 83D0, 84B0, 8590, 8670`) | [VERIFIED-EXTERNAL] |
| 4 | The (id, hp+28) relation returned **4–8 matches per doll** instead of 475–1182 — a structural anchor | [VERIFIED-EXTERNAL] |
| 5 | The pair-only anchors used in this capture were UI view-models: Qiongjiu's never changed in the whole fight, and the ones that did changed once, at the result write | [VERIFIED-EXTERNAL] |
| 6 | The client writes no battle log: `GF2_Exilium_Data/LocalCache/Log/*.bin` is network/engine noise ("Curl error 52"), containing no damage | [VERIFIED-EXTERNAL] |
| 7 | Stage `80921`'s enemy is `EnemyData[72022]` via `StageEnemyData[80921001]`, but the enemy's battle HP is not a field of that row — the table chain to it is unknown | [VERIFIED-REPO] / [UNKNOWN] |

**Verdict.** M1's anchor question is answered: the unit is a 224-byte record addressed by `(id, hp at +28)`, and
walking `±224` from a known unit exposes its neighbours — which is where enemy units and the AP/turn/actor fields
live. Discovery is now structural (`unit_bases_for`), with the old pair/int32 path kept only as a visible fallback.

**Next.** One fight with unit-anchored discovery, dumping ±1 KB per unit: that window contains the neighbours and
should show the actor/AP field as the one that changes on the same beat as an action.


---

## 2026-11-18 (later) — the per-doll record, field by field, and why the first attempt missed it

**Question.** Why did unit-anchored discovery fall back to nothing, when the `(id, hp+28)` relation was clearly in
the previous capture's dumps?

**Method.** Analysed the third capture's 417 windows for the relation (it was there: 4 pairs per doll), then tested
discovery live against the running client instead of waiting for another fight.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | Scanning the gun id with a 400-hit cap **never reaches the record**: the id matches thousands of ordinary ints first. Scanning the 8-byte **(id, id) pair** returns 11–25 matches | [VERIFIED-EXTERNAL] |
| 2 | With that fix, discovery resolves **2 bases per doll** in 7–9 s, and both a `unit-hp` and a `unit-max` anchor per base | [VERIFIED-EXTERNAL] |
| 3 | Measured 224-byte record: `+0x00` id, `+0x04` id (dup), `+0x0C` level (60), **`+0x1C` HP**, **`+0x20` max HP**, `+0x50` costume (`1102701` Qiongjiu, `1104300` Faye), `+0xC8` **Combat Effectiveness** (`13561`, matching her panel) | [VERIFIED-EXTERNAL] |
| 4 | The array is **mixed**: unit records are interleaved with 224-byte records of another kind (`id=3, hp=60`, values `1000/400/1200`) | [VERIFIED-EXTERNAL] |
| 5 | Every doll appears **twice**, 224 bytes apart — two layers (deployment and battle are the obvious candidates) | [VERIFIED-EXTERNAL] |
| 6 | Doll 1034 has a record that fails the id-pair test with her `2172` — her battle HP differs from the roster value, so the anchor check must allow it (open) | [VERIFIED-EXTERNAL] / [UNKNOWN] |

**Verdict.** The record is understood well enough to anchor on and watch. What is *not* yet established is which of
the two copies is the live combat state — that is decided by one fight in which the HP fields are watched: the copy
that moves is the live one.

**Next.** Watch both copies (`+0x1C` and `+0x20`) for every doll; the copy whose `+0x1C` drops while `+0x20` stays
fixed is the combat unit, and its neighbours are where AP/turn/actor live.


---

## 2026-11-18 (fourth capture) — discovery clean, recording empty, and why that is not yet a negative

**Question.** Do the 224-byte per-doll records update during combat?

**Method.** Armed the unit-anchored collector before Combat Start (stage 80921, five dolls), watched `+0x1C` (HP)
and `+0x20` (max HP) on both copies of every doll, and dumped ±1 KB per anchor at attach. Afterwards: checked the
recorded changes, scanned for float HP near the ids, and tried to anchor the enemy from the tables.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | Discovery resolved cleanly: `unit-hp: 16, unit-max: 16, fallback: 1` — 8 watched addresses per doll | [VERIFIED-EXTERNAL] |
| 2 | **No watched field changed** — `hits4.jsonl` is 0 bytes | [VERIFIED-EXTERNAL] |
| 3 | The operator reports **no doll took damage** in that fight, so (2) neither proves nor disproves that these records are live | [VERIFIED-EXTERNAL] |
| 4 | HP is not stored as `float` near the ids: 16 matches for `4701.0f`, all byte coincidences inside UTF-16 text (`33312` = `'A'`) | [VERIFIED-EXTERNAL] |
| 5 | The enemy chain stops at the tables: `StageEnemyData[80921001]` → `EnemyData[72022]`, whose `f16 = 208701` is **absent from `PropertyData`**, so the enemy's battle HP cannot be computed from that row | [VERIFIED-REPO] / [UNKNOWN] |
| 6 | Retained for the record: the record carries `+0xC8` Combat Effectiveness (`13561`, exactly the panel's number) and `+0x50` costume — both UI concepts, which is why a roster/deployment layer is the leading interpretation | [VERIFIED-EXTERNAL] |

**Verdict.** Inconclusive by construction, and recorded as such. The one experiment that settles it is a fight in
which a doll is deliberately left to be hit: if `+0x1C` drops, the record is live combat state; if it does not, the
record is roster data and the HUD-text route becomes the next build.


---

## 2026-11-18 (seventh capture, and a post-fight probe) — identity is not unique in the array

**Question.** Does a doll's record show damage after a fight in which she was hit?

**Method.** The seventh capture attached to the wrong battle (two records were written 22 s apart) and the eighth
armed after the operator's fight had already happened, so the probe was run **after** the 12:39 battle, while the
client still held the arena: scan the `(id, id)` pair for `1043`, then read level, `+0x1C` and `+0x20` for every hit.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | Two battle records can be written 22 s apart (`[1034]`, then `[1043]`); a collector that takes the first watches a doll that is not in the fight. Fixed with `--doll` selection plus a settle delay | [VERIFIED-EXTERNAL] |
| 2 | The 12:39 fight was recorded by the server (`b1794992993112`, lineup `[1043]`, seed `314084356324151053`) but the collector's 20-minute window had expired at 12:26 | [VERIFIED-EXTERNAL] |
| 3 | A post-fight scan of `(1043, 1043)` found **15 records**: twelve at `3157/3157` (roster copies) and **three at `cur = 562/563`, `max = 66 642`** — damaged entities at a completely different HP scale | [VERIFIED-EXTERNAL] |
| 4 | Therefore **the id at `+0x00` is not unique across record kinds**; the array holds more than dolls, and a record must be identified by its own coherent max HP, not by the id alone | [INFERRED] from (3) |
| 5 | The attach/end diff of an earlier capture proved the array *is* live: 16 fields changed between the dumps, including several exact `-1` steps | [VERIFIED-EXTERNAL] |

**Verdict.** The anchor is real and live; the *identification* rule was too loose. A record is a doll's unit only if
its max HP coheres with her stats — the twelve `3157/3157` copies do, the `66 642` ones do not.

**Next.** Watch every record whose max HP equals the doll's, at 20 Hz, through a fight the operator plays while the
collector is armed. The damaged `66 642` family is worth identifying later — it is the first non-doll unit found.


---

## 2026-11-18 (ninth capture) — attached correctly, empty again: no damage was dealt

**Question.** With doll-targeted selection and coherent-max-HP filtering in place, does a fight in which Faye is hit
produce HP changes?

**Method.** Armed for an hour, attached to `b1794993306201` (lineup `[1043]`, stage 80920, seed
`9027919533218819008`), watched **42 fields** at **20 Hz** for the whole fight, and probed the live records again
immediately afterwards.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The collector attached to the correct battle and the correct doll on its own | [VERIFIED-EXTERNAL] |
| 2 | `hits9.jsonl` is **0 bytes** — none of the 42 watched fields changed | [VERIFIED-EXTERNAL] |
| 3 | A live probe straight after the fight found **14 coherent records, all at `3157/3157`** — Faye ended the fight at full HP | [VERIFIED-EXTERNAL] |
| 4 | Therefore the capture is empty because **no damage was dealt to her**, not because the anchor or the filter is wrong | [INFERRED] from (2)+(3) |

**Verdict.** Still no positive control. Every remaining question about the anchor depends on one thing: a hit that
actually lands on the watched doll, confirmed by her HP number dropping on screen. The instrumentation is ready;
the experiment is not happening.

**Next.** A fight in which Faye is deployed alone and deliberately left exposed — end her turns without attacking and
let the enemy act several times — with her on-screen HP checked before and after. Anything else is another empty file.


---

## 2026-11-18 (tenth attempt) — the HUD's numbers ARE readable, and the enemy panel is the anchor

**Question.** The unit records do not update during combat and the enemy's HP is not stored as any plain numeric
encoding (int32/int64/float/double, plain or scaled, all scanned and absent). Where *is* the number the player sees?

**Method.** The operator supplied an enemy panel screenshot (Mech Puppet - Blaze Master, `1956K/1956K`, attack 46,
defence 98, shield 65/65). Scanned for every plausible numeric encoding, then for the **rendered text** in UTF-16.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The enemy's HP exists in memory **only as text**: `<color=#efefef>1956K</color>/1956K`, one occurrence in the whole process | [VERIFIED-EXTERNAL] |
| 2 | A full-process sweep for that pattern takes **~5.5–6 s** | [VERIFIED-EXTERNAL] |
| 3 | A sweep of the markup pattern `</color>/` surfaces **21 readouts**: `2590/4050`, `1295/4050`, `1652/1652`, `1956K/1956K`, `5/5`, `0/4`, plus unfilled `{0}/{1}` templates | [VERIFIED-EXTERNAL] |
| 4 | The buffer at the discovered address is **native** (`[int32 length][UTF-16 chars]`), not a managed string object — no pointers to it exist, and polling it for 45 s showed no change while other readouts did | [VERIFIED-EXTERNAL] |
| 5 | Therefore the right instrument is a **sweep sampler**, not a pointer watch: every sweep finds the current strings wherever the allocator put them | [INFERRED] from (1)(3)(4) |
| 6 | At a ~5.5 s cadence a turn-based fight is sampled roughly once per action, which is enough to attribute damage to the action that caused it | [INFERRED] |

**Verdict.** The outcome side now has a working source that needs no memory-layout knowledge and cannot be stale:
`src/hud.py` sweeps for `</color>/`, parses every `cur/max` pair, and writes a record whenever a value changes, with
the delta. It logs the enemy panel alongside the dolls' numbers, so both sides of a fight are visible.

**Caveat, stated plainly.** 5.5 s is not a per-hit resolution: two hits inside one sweep window appear as one delta.
For per-hit timing the next step would be to hook the text setter, which is a different (and much larger) job.


---

## 2026-11-18 (eleventh attempt) — the game already computes the answer: "Damage Stats"

**Question.** After the bar sampler also failed to isolate the enemy HP bar, is there a representation of damage the
client itself produces?

**Method.** Captured the window through a whole fight with `PrintWindow` (0.09 s/frame, 2 Hz, frames every ~10 s) and
inspected the saved frames afterwards.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The bar sampler's "longest red run" latched onto **different elements each frame** (`y` = 812, 368, 568, 708, 388 …) — damage numbers, buttons and highlights, not one persistent bar | [VERIFIED-EXTERNAL] |
| 2 | Saved frames show the fight completes and the client displays a **"Mission Completed"** screen whose bottom-left control is **"Damage Stats"** | [VERIFIED-EXTERNAL] |
| 3 | That screen is transient — by the time the next capture ran the game was back at the challenge setup | [VERIFIED-EXTERNAL] |
| 4 | The challenge setup panel's `1956K/1956K` is a **static preview of the boss**, which is why it never changed during any fight | [VERIFIED-EXTERNAL] |

**Verdict.** Stop building instruments for a number the game already computes and shows. The post-battle **Damage
Stats** view is authoritative, exact and per-doll; combined with the server's battle record (exact `f22`, skills, seed,
lineup) it gives a labelled sample per battle without any memory or pixel reverse-engineering.

**Cost, stated plainly.** It is per battle, not per hit, so ability-level attribution needs controlled runs rather than
one mixed fight. That is a methodology problem, not an instrumentation one.

**Next.** Capture the Damage Stats screen for one battle, confirm what it reports per doll, and wire it as the M1
outcome source — reading it from the window with the same capture already in `src/wincap.py`.


---

## 2026-11-18 (first dataset rows) — two paired samples, and a formula that nearly fits

**Question.** With Damage Stats captured, do the numbers reconcile with the tables?

**Method.** Two single-doll battles on the same stage/enemy (Blaze Master, `1956K`, DEF 98), Damage Stats archived by
`src/damagestats.py` and paired with the server's `battle` record (exact `f22`, skills, seed):

| battle | unit | level | ATK | damage dealt | taken | healed | turns |
|---|---|---|---:|---:|---:|---:|---:|
| `b1794996045918` | Qiongjiu | 60 | 2406 | **29462** | 28 | 4 | 7 |
| `b1794996407247` | Makiatto | 1 | 1010 | **1630** | 28 | 2628 | 7 |

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | Basic-attack skill rows carry comma-separated parameter **text**: `f17 = "1,1,pow,800,0,…"`, `f23 = "900,0"` (Makiatto) / `"800,0"` (Qiongjiu) | [VERIFIED-REPO] |
| 2 | `f10` does **not** link these rows to a `BattleEffectData` row — every basic attack has "no linked effect", so the effect edge alone under-describes a kit | [VERIFIED-REPO] |
| 3 | Hypothesis `damage_per_hit = ATK × (f23/1000) − DEF` reproduces Makiatto: `1010 × 0.9 − 98 = 811`, **×2 hits = 1622** against an observed **1630** (0.5 % off) | [INFERRED] |
| 4 | The same expression implies Qiongjiu's 29462 needs ~16 hits over 7 turns — consistent with a multi-hit kit, so it neither confirms nor refutes | [INFERRED] |
| 5 | Both fights report `damage taken 28` and `7 turns`: the boss attacks 4× per turn for 7 damage (`Fire Suppression`), and its damage does not scale with our DEF | [VERIFIED-EXTERNAL] |

**Verdict.** The first real formula lead, and it comes from a text field the catalogue was discarding. It is **not
confirmed**: the hit count (2) is inferred from the fit, not observed, and 1622 vs 1630 could be per-hit rounding.

**Next.** A controlled run with a known hit count — the operator states how many basic attacks were made — which turns
the hypothesis into a measurement. `params_text` is now exported for every skill (12,609 rows regenerated).


---

## 2026-11-18 (counted run) — the first controlled measurement: 817.29 damage per basic hit

**Question.** Is `damage = ATK × (f23/1000) − DEF` the basic-attack formula?

**Method.** Operator-controlled run, stated beforehand: **Makiatto alone, basic attack only, 7 turns = 7 attacks.**
Damage Stats archived (`b1794996979340`) and paired with the battle record (`ATK 1010`, `f23 = 900`, enemy DEF 98).

**Result.** `5721 / 7 = 817.29` per hit. The total decomposes exactly as **5×817 + 2×818 = 5721**, i.e. the client
rounds a fractional per-hit value — so the true base is between 817 and 818, not an integer formula.

| candidate | value | error |
|---|---:|---:|
| `ATK×(900/1000) − DEF` | 811.00 | −0.77 % |
| `(ATK − DEF)×(900/1000)` | 820.80 | +0.43 % |
| `ATK×0.905 − DEF` | 816.05 | −0.15 % |
| `ATK×0.9 − 90` | 819.00 | +0.21 % |

**Verdict.** The earlier 2-hit "fit" was coincidence: with a counted run the simple subtraction-underestimates by
0.8 %. Nothing here is confirmed yet, and the reason is structural — **one ATK and one DEF give one equation with two
unknowns.** A second doll (different ATK *and* different `f23`) is required to separate the attack term from the
defence term.

**Next.** A counted basic-attack run with Qiongjiu (`ATK 2406`, `f23 = 800`) on the same enemy. Two counted samples
with different ATK and different multipliers make the system solvable; a third at a different enemy DEF would pin the
defence term independently.


---

## 2026-11-18 — COURSE CORRECTION: extraction, not derivation

**The operator's objection, recorded because it is correct:** *"it's not our job to calculate formulas, we must read that
from the game."*

**What went wrong.** The last three phases drifted into empirical curve-fitting — three counted runs, a two-point solve,
a pre-registered prediction — to explain a coefficient. That is simulation work. The project's stated job is to
**record what the game computed**, so that the simulator can consume measured values instead of transcribed tooltips.

**What this changes.**

| was | becomes |
|---|---|
| derive `damage = f(ATK, DEF, f23)` from counted fights | **record** the per-battle totals the client prints (Damage Stats) and, when per-ability resolution is needed, the per-hit numbers the client displays |
| treat `f23` as a hypothesis to test | keep it as a **table fact** with no claim attached: `f23` is a field in the row, nothing more, until the game's own output labels it |
| ask the operator for runs to discriminate formulas | ask only for runs that **produce a recordable battle**, i.e. a controlled rotation so the numbers are attributable |

**What the measurements are still good for.** The counted runs are valid *observations* — `1 attack → one row of
damage` under fixed conditions. They stay in `data/samples.jsonl` as data, with no formula attached to them.

**What the pipeline delivers now.** For any battle: exact inputs (server: `f22`, skills, weapon, seed, lineup) plus the
client's own totals (Damage Stats: dealt / taken / healed / stability / turns / points). That is the dataset the
simulator needs; the coefficients are its problem, not ours.


---

## 2026-11-18 — OCR installed: the read step is now machine-only

**Question.** Can the Damage Stats digits be read by a machine instead of transcribed by hand?

**Method.** Installed **Tesseract 5.4.0** (UB-Mannheim, via `winget`, operator-approved). Wrote
`src/ocr_stats.py`: OCR with `--psm 6`, then parse the summary line, the Challenge Points row and the per-unit rows.
Built a fixture self-test from the three archived dialogs whose values were transcribed by hand.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | Tesseract reads the dialog cleanly: `Damage dealt 29462 / Damage taken 28 / Combatturns 7`, `Qiongjiu 29462 17 28 4` | [VERIFIED-EXTERNAL] |
| 2 | Unit rows often carry portrait noise as a prefix (`pty, Makiatto 5721 14 28 0`) — a name-then-four-integers regex handles it | [VERIFIED-EXTERNAL] |
| 3 | `--selftest` reproduces **all three** archived dialogs exactly: points, totals, turns, and all four per-unit metrics | [VERIFIED-EXTERNAL] |
| 4 | `damagestats.py` now OCRs its own capture, builds the full `battle_stats` record (with the battle's seed, stage, lineup and skills) and appends it to `data/samples.jsonl`, de-duplicating by battle id | [VERIFIED-REPO] |
| 5 | Re-processing the archive through the new path produced the same numbers as the hand transcription and replaced the placeholders: `samples.jsonl` is now **3 rows, all `source: ocr:tesseract`** | [VERIFIED-REPO] |

**Verdict.** The pipeline is machine-only end to end: fight → open Damage Stats → `python src/damagestats.py` → a dataset
row with exact inputs and the client's own totals. No transcription, no formulas, no operator counting.

**Note.** The OCR path is the one place where a wrong read could silently enter the dataset, so `--selftest` ships with it
and must be re-run whenever the dialog's layout changes (a client patch is the obvious trigger).


---

## 2026-11-18 — auto-capture watcher: the pipeline now runs unattended

**Question.** Can the capture happen without the operator doing anything after a fight?

**Method.** `src/autowatch.py`: poll the window at 1 Hz, OCR only a **title strip** (`x 0.35–0.65, y 0.16–0.245`) to
decide whether the Damage Stats dialog is on screen, and when it is, OCR the full dialog, pair it with the newest
unclaimed `battle` record and append the row.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | The title strip reads `"Damage Stats"` on the dialog and an empty string on the challenge screen — a reliable detector at a fraction of full-frame OCR cost | [VERIFIED-EXTERNAL] |
| 2 | A content hash of the parsed row prevents a dialog left open for minutes from producing duplicate rows | [VERIFIED-REPO] |
| 3 | Pairing takes the **newest unclaimed** battle record, so consecutive fights resolve in order even if several happen before the screen is opened | [VERIFIED-REPO] |
| 4 | Runs detached (`Start-Process -WindowStyle Hidden`) with a rolling log at `MakiDamageMeter/data/autowatch.log` | [VERIFIED-REPO] |

**What still needs the operator.** Exactly one click: **Damage Stats** on the results screen. The screen is not shown
automatically, and it is the only place the per-doll numbers exist — so the click is the hand-off point between the
game and the pipeline.


---

## 2026-11-18 — the unit list scrolls, and it cannot be paged from outside the game

**Question.** The Damage Stats dialog lists five units but only 3–4 fit; can the watcher page through them?

**Method.** With the dialog open: posted `WM_MOUSEWHEEL`, real `SendInput` wheel events, both with and without focusing the
game first (`probes/wheel_probe.py`, `probes/focus_scroll_probe.py`). Every variant was followed by a fresh capture and an
OCR of the visible rows.

**Findings.**

| # | finding | verdict |
|---|---|---|
| 1 | One posted wheel message moved the list once (top page → bottom page), then stopped responding to further messages | [VERIFIED-EXTERNAL] |
| 2 | `SendInput` wheels do nothing, focused or not; posting with focus also does nothing | [VERIFIED-EXTERNAL] |
| 3 | So the list cannot be paged reliably from outside the game — the scrollbar needs a real drag, which is input automation of a different kind (and lands next to Retry/Confirm) | [VERIFIED-EXTERNAL] |
| 4 | The screen prints a **grand total** beside the per-unit rows, so a partial read is detectable: `280624 − Σ(units)` | [VERIFIED-EXTERNAL] |
| 5 | The watcher now **accumulates rows across the dialog's lifetime** and flushes when it closes, so any scroll the operator performs (or a re-opened dialog) contributes rows to the same record | [VERIFIED-REPO] |
| 6 | Seven rows now exist in `data/samples.jsonl`; completeness is carried per row and the partial ones are marked `complete: false` with the unaccounted damage | [VERIFIED-REPO] |

**Verdict.** Record what is visible and reconcile against the printed total. A row that does not sum is flagged, never
silently accepted — and a 5-unit row (`b1794999039373`) was reconstructed exactly (`227003 + 41301 + 5697 + 4780 + 1843 =
280624`) from two captures.

**Open.** OCR can misread a unit name (`WSF`, `akiatto` were observed while the numbers stayed correct); names should be
validated against the roster. And per-unit data is only complete when the list happens to be showing.


---

## 2026-11-18 — toward a live combat log: debugger access works, the trap is armed

**Requirement (operator).** Not end-of-battle totals — a live, detailed report: which skill was used, how much it did,
which buffs/debuffs appeared, what events occurred. "I basically want the battle read completely."

**Why the existing pipeline cannot deliver it.** Everything we capture is the *results* screen (per battle, per doll).
The network carries no combat (63 B), the unit records do not update, and the enemy's HP exists only as text.

**Approach chosen.** Hook the client's **UI text pipeline**: every damage number, skill name, buff name and event banner
is text the game renders, so one hook yields the whole battle as displayed. To find the setter without symbols, trap the
memory it writes.

**Spike result.**

| # | step | result |
|---|---|---|
| 1 | `DebugActiveProcess` on the standalone client (`probes/debug_attach.py`) | **attach works**: 271 debug events in 4 s, no anti-debug block |
| 2 | Guard page on a live text buffer + guard-page protocol (trap flag, single-step, re-arm) (`probes/text_trap.py`) | implemented and stable — 12 s on a screen of static text produced **0 hits** |
| 3 | Interpretation of 0 hits | **not a failure**: TextMeshPro writes a string only when it changes, so an idle label is never touched — the trap is silent by design on static UI |

**Verdict.** The door is open and the trap is built; what it cannot do is fire on text that never changes. Validation needs
a screen where text actually changes — combat, where damage numbers are created per hit. That is normal play, not a
special test run.

**If it fires.** The instruction pointer of the write gives the text setter; hooking it once (the patcher already does
signature-verified `ilhook` sites) turns every rendered string into a timestamped event, and the owning object
distinguishes a floating damage number from a persistent label. That is the combat log.

**If it does not fire.** Fallback is structural RE of the battle entities — the largest and most patch-fragile option, and
the one I would only take on an explicit decision.


---

## 2026-11-18 — the client logs its own action stream (and the debugger trap crashed it)

**Outcome of the trap work.** The guard-page mechanism was fixed (`PROCESS_VM_OPERATION` was missing, so nothing had ever
been armed), it fired and reported writer addresses — and then **the client crashed mid-battle** during a trapping run
(battle `179500332136` has a `StageInto` and no result; the log ends abruptly). Guard pages plus single-stepping threads
in a live Unity game is too invasive. **The debugger route is dropped.**

**What the crash exposed.** The client's last log line was:

```
skillID = 102701011  RoleGrid = (22,0.01,24)  TargetGrid = (24,0.01,24)  AttackGrid = 1441816  BatchIndex = 0  BatchCount = 1
```

The game **logs its action stream to `Player.log`**: every skill cast and every move, with grids. Measured across the
session:

| pattern | count | content |
|---|---:|---|
| `skillID = … RoleGrid … TargetGrid … AttackGrid …` | **1,190–1,281** | skill cast, caster grid, target grid, attack mask, batch index/count |
| `##ActCmdMove maker = … endGrid = … path = …` | **336** | a unit's move with its path |
| damage / buff / crit lines | **0** | the client does not log amounts or statuses |

**Parsed (`src/logwatch.py`)**: 1,526 events, skill ids resolved to names and levels through the catalogue. The log's id
carries the **skill level in its last digit** (`102701011` → row `10270101`, level 1) — which is why the ids never matched
the catalogue before. Top casts in one session: Inertial Strike ×432, Fuse ×237, Absolute Mental Defense ×90, Pressing the
Momentum ×59.

**Verdict.** This is the zero-risk half of the combat log: *what* was used, by *whom* (maker uid on moves; grid on casts),
from *where*, on *what grid*, in order — no memory access, no debugger, no crash risk. It does **not** carry damage amounts
or buff/debuff applications, and the client logs nothing of that kind.

**Next.** Stream it live while playing (`logwatch.py --follow`) and pair it with the per-battle Damage Stats totals: the
action sequence says which skills were involved, the totals say how much the fight produced.


## Open questions (carried forward)

| # | question | blocks | how it gets answered |
|---:|---|---|---|
| 1 | Is `BattleEffectData.f20` the damage percentage? | the whole damage side of the catalogue | one measured hit against a known tooltip (M1/M3) |
| 2 | Does the client's damage RNG derive from `StageBattle.RandomSeed`? | paired A/B experiments | two runs, same seed, same actions, compare crit pattern |
| ~~3~~ | ~~Which `BattleSkillDisplayData` field maps a skill to its tooltip?~~ **ANSWERED 2026-11-17**: `f1` = skill id, `f2/f3/f5` = name/description; 67 % coverage with the parent fallback | — | resolved |
| 4 | Where does the battle unit array live, and is it findable by HP-value anchor? | the lab collector | **ANSWERED 2026-11-18**: 224-byte unit records; id at +0/+4, HP at +28; the `(id, hp+28)` relation is the anchor (4-8 hits per doll) |
| 5 | Does the client keep per-hit damage anywhere after it is displayed (a log, a result panel)? | a collector-free path | inspect a finished battle's result screen and any `Player.log` |
