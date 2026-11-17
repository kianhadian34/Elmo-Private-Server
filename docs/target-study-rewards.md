# Target Study (SimCombat) — attachments, items and progress

Everything the server does for **Supply → Targeted Study**, why each piece exists, and what is still unproven.
Written 2026-10-30 after the feature was made to work end to end (audit Phases 317–326).

> **Status 2026-11-03: the drops half is functional and operator-confirmed** across all four categories (AR & SG, SMG & MG, RF & BLD, HG) and
> all 32 missions, together with the attachment Lock Plan (drops, lock evaluation, plan editing, the seventeen-row catalogue)
> and attachment calibration (P367/P369 — a muzzle's four stats all move).
> "Working as intended until proven otherwise." The only open items in **this** document are deliberate behaviour changes listed in §8 (the
> hardcoded ordinary item, and the unused tier-4 half of every drop package) — neither is a defect.
>
> **The equip half lives next door and is no longer blocked:** `11068 CS_GunWeaponModBelong` is implemented (P429) and an
> equip persists into `Weapons.EquippedModIds`. What still gates the attachment's contribution to a battle is the
> **stat path** — see [`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md) §5 item 1 and P427/P429.

**Read this before touching the reward path.** The chain is four hops long and every hop was a separate wrong guess
before it was decoded; the notes below say which hop each earlier mistake belonged to.

---

## 1. What the mode actually is

| Fact | Value | Evidence |
|---|---|---|
| Where it lives | Supply tab → **Targeted Study** | in-game screen, P317 |
| Mission stages | **32**: `271xx` AR & SG, `272xx` SMG & MG, `273xx` RF & BLD, `274xx` HG (8 missions each) | `StageData` rows, §1a |
| Energy cost | 30 | `StageData.f9` |
| Categories | 4 tabs (AR & SG / SMG & MG / RF & BLD / HG) | `SupplytypeData` = exactly **4** rows (`Physical`, …) |
| Protocol family | **`SimCombat`**, *not* `TargetBoss` | no `TargetBoss*` id appears in a capture taken while clearing a mission (P318) |

The last line matters: `CS_TargetBossGetInfo` was implemented for this screen first and was aimed at the wrong system.

---

## 2. Message flow — what the screen needs before it will draw at all

The screen is built almost entirely from **login-time** data; clicking into it adds only a `CS_Plan`.

| Client → server | id | Server → client | What it drives |
|---|---|---|---|
| `CS_SimCombatInfo` | 11800 | 11801, **2 B, empty `info`** | nothing — retail sends it empty too. Populating it is a mistake waiting to happen |
| `CS_SimCombatWeekInfo` | 11920 | 11921, **1,005 B** | the weekly SimCombat ladder (plan/storey/lineups) |
| `CS_GetGuildSupplyList` | 21934 | 21935 | the Supply list itself (see §5) |
| `CS_Plan` **type 99** | 10450 | 10451 | **opening the screen blocks on this** — an unanswered plan is the spinner |
| `CS_StageRecord` **type 41** | 10320 | 10321 | mission progress: which stages are cleared, which are unlocked |
| `CS_SimCombatWeaponModAssignedDrop` | 20066 | 20067 (empty) | a **receipt** for a drop list already granted at the stage result — grants nothing. It also carries the **selected set effect** in `HDABMJHKFIE` (§10) |

Two of these produced the three "black screen" phases:

* **`CS_Plan` had a `default:` branch that logged a warning and sent nothing** (P324). Our client asks type `99` exactly
  when the screen opens; retail only asked type `8` in the captured session, which is why the gap was invisible.
  Fix: unknown plan types now answer the same empty 2-byte `SC_Plan` retail sends for an empty plan (`080c`).
* **`CS_StageRecord` type `41` had no universe mapping** (P326), so the reply was an empty map: mission II stayed
  locked and the result screen kept saying "no more items for repeated challenges" *after a genuine first clear*.
  Fix: `41` now covers **all four ladders** — `Range(27101, 27108)`, `Range(27201, 27208)`, `Range(27301, 27308)`,
  `Range(27401, 27408)` (P340) — 32 stages, which is exactly what `us/StageData.bytes` holds.

---

## 1a. The ladder is four categories, and so are the drop packages (P363)

| category | stages | `StageData.f18` packages | attachments per stage after the filter |
|---|---|---|---:|
| AR & SG | `27101`–`27108` | `9001`–`9008` + `10022` + `10023` | **42** |
| SMG & MG | `27201`–`27208` | `9101`–`9108` + `10022` + `10023` | **48** |
| RF & BLD | `27301`–`27308` | `9201`–`9208` + `10022` + `10023` | **39** |
| HG | `27401`–`27408` | `9301`–`9308` + `10022` + `10023` | **18** |

Until P363 the drop table held only the AR & SG stages, so the other 24 missions ran, recorded their clear and granted the
ordinary item — **no attachments at all**. `TargetStudyPools.Roll` returns 0 for a stage that has no pool and the builder
breaks out of its loop on 0, which is why the failure was silent rather than an error.

---

## 3. The reward chain (the core of the attachment work)

```
StageData.f18  ──►  drop packages   900N (per stage) + 10022 + 10023
                        │
                        ▼
              DropPackageData row:  repeated strings 'id:count:weight'
                        │
        ┌───────────────┴────────────────┐
        ▼                                ▼
 id ∈ WeaponModData  ──►  attachment      id ∉ WeaponModData  ──►  ordinary item
 (168 per stage, weighted)                (300003, 300064 — weighted 0/1)
```

| Hop | Detail | How it was proved |
|---|---|---|
| stage → packages | `27101` → `[9001, 10022, 10023]`, `27108` → `[9008, 10022, 10023]` | raw protobuf parse of `StageData` rows (text dumps truncate long arrays) |
| package → entries | `9001` has **168** entries of the form `'110113353:1:666'` | `ntrtables show DropPackageData --id 9001` |
| entries → attachments | filter by membership of `WeaponModData` ids (**782** rows in this build) | the captured grant `stc_id 110113353` **is** one of those entries, weight 666 |
| weights | per-stage scaling: first entry 9,666 on `27101` → 3,833 on `27108` | same package slot, different weight per stage |
| ordinary items | `10022` = `300003` 0/1 at 55/45; `10023` = `300064` 0/1 at 91/9 | package dumps |

**The trap that cost a whole phase:** attachment ids are **nine digits** (`110113353`), not six (`110201`). An early
filter tested for the six-digit band, found nothing, and the conclusion "the packages contain no attachments" was
recorded before it was caught (P319 → corrected in P320).

**The trap that cost the *next* four phases: half the pool was not a renderable attachment.** Membership in
`WeaponModData` is necessary but **not sufficient**. The table's 782 rows split by which fields they carry:

| family | rows | `f12` | `f13/f14/f15` | retail owns | slot/set |
|---|---:|---|---|---:|---|
| complete | 349 | `201` | yes | 118 | yes |
| set-only | 137 | — | yes | 47 | yes |
| **minimal** | **295** | — | **no** | **0** | **no** |

The id encodes the family — `stc_id = f10 × 100 + f15` (`110113353` = `1101133 × 100 + 53`) — and a minimal row has no
`f15`, so it has no slot and no set for the store to group by. Across the 165 attachments retail owns in
`steam3.0-target-study.pcap`, **not one is minimal**. The generated pool was filtered by `WeaponModData` membership
alone, so 84 of each stage's 168 entries were rows retail never owns. `target-study-pools.json` is now regenerated with
`f15`-bearing rows only: **84 attachments per stage**. If the regeneration sanity check reports 168 again, the filter was
dropped.

`110201`–`110204` (the stage's `f19` reward ids) are **items**, and their `ItemData` row is literally named
`Item_Icon_WeaponPartScope_RandomBox_5` — an **icon name only**. Missions grant attachments directly; there is no box
opening step. Anything that reintroduces a box step is wrong.

---

## 4. What the server sends on a clear

**Measured on retail 2026-10-30** (`tools/captures/steam3.0-target-study-clear.pcap`, mission VIII `27108`, 100 %
coverage). The result payload is **339 B** and everything the screen draws is inside `drops`:

```
SC_StageResult {
  stage_id = 27108
  drops = StageTotalDrop { drop = StageDrop { drop_cache_ = [ 4 groups ] } }
  battle_result = 1
  old_ccs = 7                                  // no new_ccs, no first_drop on a repeat
}

drop_type 2 = DropPackage      16 entries — the attachments
    kept (new to the account):  { item_id, item_num 1, relate = <WeaponMod instance id> }
                                relate 3737/3738/3739/3740 — the SAME ids the 11062 grants carry
    duplicate:                  { item_id, item_num 1, tran_items { 8307: n }, f10 = 240 }
                                11 entries, n = 1..3, i.e. auto-dismantled into item 8307
    ordinary:                   { item_id 300003, item_num 1, f10 240 }
drop_type 7 = ExtraDropPackage  empty
drop_type 9 = LobbyStamina      { item 2 (Sardis Gold) ×945 }, { item 25 (Combat Report) ×1140 }
drop_type 1 = ExpBook           { item 200 ×30, f10 240 }
```

> **Ours diverges in one place, deliberately (P342).** This server no longer emits the `duplicate` row: every roll is
> kept as its own instance with `relate`, because an attachment is an instance and two rolls with identical stats are
> two attachments. The branch existed from P325 until P342 and was harmful twice over — its identity key was
> `(definition, suit)` and `suit` is always `0` on a drop, so 10-14 of each 16 rolls were declared duplicates; and the
> crystal chip it produced paid nothing, because **`8307` is never granted by any code path** (the account's stack is
> still exactly the starter snapshot's `2,147,483,647`). The group list is therefore `drop_type 2` (16 kept + 1
> ordinary) and `drop_type 7` (empty) only — `drop_type 9` and `drop_type 1` remain unimplemented, see §8.

Then, in this order: **`SC_NewGunWeaponMod` (11062) per kept attachment** (ids 3737–3740, `stc_id` = the dropped
definition, `mod_suit_power_id` 8/9, `exp 2`, `locked` a 64-bit id) — sent **at the result**, not at a later login — and
only then the client's `CS_SimCombatWeaponModAssignedDrop` (20066), which is an **acknowledgement**: the server answers
the empty 20067 and grants nothing.

So the order this server had backwards: grants belong to the clear, and 20066 is a receipt. Implementing it the other way
(the pre-P333 behaviour) produces exactly the reported symptom — a result screen with no attachment tiles, and mods that
appear only on a later login.

### The older, campaign-only contract (still true for non-simulation stages)

For a campaign stage the same field carries only `drop {}` — `1a 00` — which is what this server sends for every stage
including Target Study, and why the tiles were missing.

1. **`SC_SimCombatWeaponModAssignedDrop` (20067), empty.** Retail sends a 0-byte reply; omitting it leaves the request
   unpaired and the client waits.
2. **`SC_NewGunWeaponMod` (11062) once per attachment** — not an array, not a generic item add:
   `GunWeaponMod { id, stc_id, locked, mod_suit_power_id, exp }`. **This is what enrols the attachment**; a
   `SC_GunWeaponMods` list entry the client was never told about is discarded, so the store stays at `Own 0/1800`. Same
   rule as `SC_NewGun` for dolls and `SC_NewGunWeapon` for weapons (P333).
3. **`SC_DropCollect` (11216)** with `drops[]` of `UserDropCache { item_id, item_num }` for every ordinary item gained,
   plus the crystal payout for auto-dismantled duplicates.
4. **`SC_Items` (11211)** — the **whole** item list (4,731 B in the capture), not a delta.

### Rules encoded

| Rule | Value | Status |
|---|---|---|
| attachments per clear | **16** | `TargetStudyDropBuilder.DropsPerClear`; 16 entries observed on `27108` (P334). The earlier `2` was the pre-P334 grant-at-20066 model and is superseded |
| duplicate attachment | **none — every roll is kept** (P342) | retail's capture does carry `tran_items { 8307: n }` rows, `n = 1..3`, but this server does not emit them: the identity that produced them was the definition id alone, and `8307` was never actually granted. An attachment is an instance, so two identical rolls are two attachments |
| ordinary items | `300003` ~45 %, `300064` ~9 %, one roll each per clear | from the packages |
| `locked` (wire) | retail's own base roll for that definition (or any sampled) | **the base stat roll**: 4 × uint16 **`attr << 8 \| value`** (§10; corrected in P347) |
| `suit_power_id`, `exp` | the selected suit plan's power, and `exp = 1` | **superseded by P339**: `HDABMJHKFIE` is a suit plan id → `ModPowerBySuitPlanIdData` → `mod_suit_power_id`; `exp` is 1 once a calibration vector exists. The old "left 0" row was the pre-P339 state |

---

## 5. Implementation map

| File | Role |
|---|---|
| `ElmoSimulator.GameServer/Services/TargetStudyPools.cs` | loads the drop table, `Roll(stage)` for an attachment, `RollItems(stage)` for ordinary items, weighted picks |
| `ElmoSimulator.GameServer/Data/target-study-pools.json` | generated table: `{ "<stage>": { "mods": [{stc, weight, set, slot}], "items": [{id, count, weight}] } }` — **32 stages** since P363, 1,176 attachment entries |
| `scripts/make-target-study-pools.py` | **the generator** (P363): reads `StageData`/`DropPackageData`/`WeaponModData`, refuses unless it reproduces the committed AR & SG stages, writes all 32 (`--write`) |
| `ElmoSimulator.GameServer/Services/TargetStudyDropBuilder.cs` | the single builder for both a clear and a raid: `DropsPerClear = 16`, every roll kept as an instance with `relate`, one ordinary item, `drop_type 2` + `drop_type 7` |
| `ElmoSimulator.GameServer/Handlers/SimCombatHandler.cs` | `HandleSimCombatWeaponModAssignedDrop` — records the suit plan from `HDABMJHKFIE` and answers 20067; it grants nothing (P334/P339) |
| `ElmoSimulator.GameServer/Handlers/SimCombatWeekHandler.cs` | serves `Data/simcombat-week.bin` verbatim (1,005 B retail payload) |
| `ElmoSimulator.GameServer/Data/simcombat-week.bin` | retail's `SC_SimCombatWeekInfo` body, extracted from `tools/captures/steam3.0-target-study.pcap` |
| `ElmoSimulator.GameServer/Handlers/GuildHandler.cs` | supply list: one entry per **`GuildSupplyCData`** row (25 = 5 categories × 5 tiers, `801001…900005`) |
| `ElmoSimulator.GameServer/Handlers/PlanHandler.cs` | `default:` answers an empty `SC_Plan` (kills the spinner) |
| `ElmoSimulator.GameServer/Handlers/StageRecordUniverses.cs` | `41` → four ranges, `27101–27108`, `27201–27208`, `27301–27308`, `27401–27408` (P340) |
| `tools/captures/steam3.0-target-study.pcap` | the capture every number above comes from |

`SupplyData` (8 rows: 80001/80002, 80011/80012, 80021/80022, 80031/80032) is the **dorm/expedition** table — it was used
for the supply list first and was the wrong table (P321).

---

## 6. Regenerating the drop table

Needed whenever the client build changes (the retail updater rewrites `Table/*.bytes` — see
`handoff-global-standalone.md`).

```bash
python scripts/make-target-study-pools.py            # verify only: exits 2 if the AR & SG stages would change
python scripts/make-target-study-pools.py --write    # regenerate all 32 stages
python scripts/make-target-study-pools.py --table "F:/Exilium Standalone Global/GF2Exilium/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table"
```

The generator prints one row per stage (mods, items, sets/slots, weights) and **refuses** on: a stage missing from
`StageData`, an `f18` package missing from `DropPackageData`, a stage whose pool would be empty, or any disagreement with the
committed AR & SG stages — so it cannot silently rewrite the eight stages that were derived by hand before it existed.

Sanity checks that must hold (they did on 2026-10-31, after the client update to `3.0.5400`):

| Check | Expected |
|---|---|
| `WeaponModData` rows | 782 |
| stages in the file | **32** (four categories × 8) |
| attachments per stage | AR & SG **42**, SMG & MG **48**, RF & BLD **39**, HG **18** (tier-5 rows with a slot; the rest of each package is the tier-4 family and the minimal family retail never owns — P333/P342) |
| ordinary items per stage | `300003` and `300064`, each as a 0/1 weighted pair |
| weights | 333 on mission I → 3,333 on mission VIII, the same progression in every category |

---

## 7. Verification evidence

| Claim | Evidence |
|---|---|
| reply shape matches retail | `replay live … --id 20066` → `MsgScSimCombatWeaponModAssignedDrop MATCH 0 B`, `SHAPE MATCH 0 structural difference(s)` |
| grants persist | replay run: `granted 2 attachment(s): 20312443,30112353`; DB rows `30113343, 20314443, 20312443, 30112353` |
| a live clear reaches the handler | log `18:33:34 … stage 27101 granted 2 attachment(s): 120113121, 90113132` |
| the screen renders | `CS_Plan` fix (P324); user confirmed the mission list with unlocked entries |
| progress is reported | `type 41` mapping (P326), confirmed in game in P340 (all four tabs unlocked) |
| the dialog's suit plan reaches the drops | **P339, in game:** log `plan 109 -> power 8 (WeaponPart_ModPower_Fire)`; `14 kept + 2 dismantled` where both dismantles were `tran_items {8307: 3}`, and the screen printed "auto-dismantled into Focusing Crystal Cluster **6**" (3 + 3). Only Burn attachments dropped. The dismantle half of this observation is retired in P342 |
| every roll is kept | **P342:** the duplicate branch is deleted; expected log `-> 16 kept (every roll, no duplicates)` — *not yet observed, needs a clear* |

---

## 8. Open, with the exact next action

1. ~~**Attachments are not visible in the mod screen**~~ **Closed.** Two causes fixed in P333 (rows with no slot/set
   filtered out of the pool; every granted mod enrolled with `SC_NewGunWeaponMod`), and a live clear on 2026-10-31
   rendered the tiles.
2. ~~**Mission II unlocking after a clear**~~ **Closed in P340** — `type 41` now maps all four ladders (32 stages) and
   the owner confirmed all four tabs unlocked in game.
3. **`OMCNCBCGMEB` (field 2, `41` / `109`) in `20066` is unidentified and ignored** — `HDABMJHKFIE` is settled as the
   suit plan (P339), but field 2 is not. *Next action:* capture the preparation screen while changing the number of
   battles, and diff that field.
4. ~~**`suit_power_id` / `exp` are 0**~~ **Superseded by P339:** the drop carries the selected plan's power and
   `exp = 1`. Verified in game (`plan 109 -> power 8`).
5. **The weekly ladder is a single-cycle snapshot** (`cycle_id 16`, `plan_id 10016`). Serving it forever will look
   wrong once the cycle rolls. *Next action:* generate it per cycle from the `SimCombat*Data` tables.
6. **`DropsPerClear = 16` is one observation** (mission VIII, `27108`, one capture). *Next action:* a second clear on a
   different mission, or derive the count per stage from `StageData.f18`/`DropPackageData` instead of a constant.
7. **The clear package is two groups short of retail's four** (P342 re-check): `drop_type 9` (Sardis Gold ×945, Combat
   Report ×1140) and `drop_type 1` (item `200` ×30) are never emitted, and neither is `SC_DropCollect` (11216) or
   `SC_ResourceUpdate` (11202). The result screen therefore shows no gold/report rows and the item counters never move.
   *Next action:* implement the two groups from the captured 339-byte payload, then add the accounting pushes.
8. **Duplicate drops no longer exist (P342).** Every roll is kept as an instance; the `tran_items { 8307: n }` chip is
   not emitted. Do not reintroduce a definition-keyed dedupe: `suit` is `0` on every drop, so that key collapses to the
   definition id and discards most of the reward.
9. ~~**Only AR & SG awards attachments**~~ **Closed in P363, confirmed in game 2026-11-01** — the drop table held only
   `27101–27108`; all 32 stages are now generated (`scripts/make-target-study-pools.py`) and the operator confirmed every
   category awards attachments.
10. **The ordinary item is hardcoded, and `RollItems` is dead code (P363).** `TargetStudyDropBuilder` always grants
    `300003`; the generated item pools say retail rolls `10022` → `300003` at 55/45 and `10023` → `300064` at 91/9, i.e.
    **300003 ~45 %, 300064 ~9 %**, with a real chance of neither. *Next action:* call `RollItems(stage)` and grant what it
    returns — a deliberate reward-behaviour change, so it needs the operator's go-ahead first.
11. **Half of every package is unused: the tier-4 family** (P363). Each package carries slot 43/44 definitions (`f3 = 4`)
    at the same weights as the tier-5 family the pool uses — 30/12 for `27101`, 36/12 `27201`, 27/12 `27301`, 12/6 `27401`.
    The committed pool has only ever held tier 5. *Next action:* one retail clear showing a slot-43 attachment, or evidence
    they come from elsewhere, before widening the filter.

---

## 9. Quick check for the next session

```powershell
# stack
scripts\verify-client-patch.cmd          # expect RESULT: OK
# then launch the game from the desktop shortcut "GF2 Exilium (Patched)"

# the ladder is part of the starter snapshot since P341, so a reset keeps all 32 cleared.
# this script is for re-unlocking in place, without regenerating the snapshot:
psql -U postgres -d elmosimulator -f scripts/unlock-target-study.sql
```

```sql
-- after a clear (password: ElmoSimulator/appsettings.json → ConnectionStrings:Postgres)
SELECT COUNT(*) FROM "WeaponMods";
SELECT "WeaponModId" FROM "WeaponMods" ORDER BY "Id" DESC LIMIT 4;
SELECT "ItemId", "Count" FROM "Items" WHERE "ItemId" IN (200, 300003, 300064);
SELECT "StageId", "CompleteChallenges" FROM "StageRecords" WHERE "StageId" BETWEEN 27101 AND 27108;
```

Expected after one first-clear of mission I: **+2** `WeaponMods`, `ItemId 200` only if a roll was a duplicate,
`StageRecords 27101` with `CompleteChallenges 7`.

## 10. The attachment instance — what a dropped mod must carry (P335–P338)

A `GunWeaponMod` is a definition plus **instance data**, and the stat block lives entirely in the instance.

| field | truth | failure if wrong |
|---|---|---|
| `stc_id` (f2) | definition only: set, slot, tier, icon | — |
| `locked` (f3) | **base stat roll**, 4 × uint16 **`attr << 8 \| value`** — high byte = **attribute id**, low byte = the roll (P347 correction of the earlier `statId*100 + roll%` reading, which produced ids such as 74/77/84 that no client table uses); the stock RNG (same cap, different landing) | random 64-bit ⇒ tile with **no stats and no set** |
| `suit` (f7) | **calibration** vector: **one 16-bit multiplier per base-roll word, in the same slot** (word *i* multiplies `locked` word *i*); tenths of a %, `base × (1 + pct)`. A three-attribute row uses three words and leaves the fourth 0 — retail's captured bipod does exactly that; a four-attribute muzzle uses all four (P369) | — |
| `mod_suit_power_id` (f4) | plan id; on a calibrated instance only {1,2,3,7,8,9,10,11,12,16} | blank tile |
| `exp` (f6) | always 1 once a vector is present | blank tile |

**Attribute ids, corrected in P347.** The lock-plan dialog settles the id space definitively: picking *Attack, Crit Rate,
Attack Boost* on a Burn Boost plan sends `CEAEBKMHDCJ = [1, 29, 9]`, so **1 = Attack, 29 = Crit Rate, 9 = Attack Boost**.
Decoding retail's 1,097 rolls as `attr << 8 | value` yields exactly the id set those plans address —
**{1, 2, 4, 9, 10, 29, 30, 33}** — while the older `statId*100 + roll%` reading yields {2, 5, 10, 23, 25, 26, 74, 77, 84},
whose 74/77/84 appear in no table and no plan. `ModAutoLockData`'s preset lists ({1,2,4}, {1,2,9}) are in the same space,
which is the second independent confirmation. Nothing in the server decodes stats — the roll is passed through — so this
changes documentation and any future rule evaluation, not the drop path.

**A drop is always stock: `suit = 0`.** The orange fill on the bars *is* the calibration path; a result screen handing out
calibrated instances is wrong even when the stats render.

- Builder: `Services/TargetStudyDropBuilder.cs` (`DropsPerClear = 16`, ordinary item 300003, duplicates →
  `tran_items {8307: n}`). One clear and a raid share it.
- Roll: `Services/AttachmentRolls.cs` → `Next(stc) = { Suit = 0, Power = 1..16, Exp = 1, Locked = base roll }`, base rolls
  from `Data/base-rolls.json` (per-definition preferred, global pool fallback).
- `suit` was decoded from `tools/captures/steam3.0-calibration-polarization.pcap`: calibration is **polarization**
  (`CS/SC_GunWeaponModPolarization`, 11073/11074); both `*ModCalibration` messages are `deprecated` and never fire.
- **Calibration is implemented (P367).** `Services/AttachmentCalibration` rolls the vector and
  `GunWeaponHandler.HandleGunWeaponModPolarization` answers 11073, charges the crystal map the client sends and returns
  the re-rolled mod. The success dialog's Confirm (12702) and Restore (11077) are handled too; the undo lives in
  `WeaponMods.PreviousSuit`. **One multiplier per base-roll word (P369):** the roll draws as many values as the
  instance's `locked` roll has populated words and packs them in the same slots — three for a sight, **four for a
  muzzle**. The earlier fixed three left a muzzle's fourth stat at its base value. **Deliberate deviation:** the roll is
  uniform over **100 %–200 %** (every calibration doubles-to-triples the stat) instead of retail's weighted 10 %–200 %
  ladder, at the operator's request. **Verified in game 2026-11-01:** on a four-stat muzzle (attachment 713) Calibrate
  produced `[1300, 1200, 1500, 1400]`, Restore returned `[1000, 1700, 1500, 1100]`, and Extreme Calibration sent
  `{3:12, 0:10, 1:9, 2:7}` → `[2000, 2000, 2000, 2000]` — all four rows move.

### The instance's stat contribution — decoded (P436)

An attachment's contribution to the wearer is the instance record's own arithmetic, and the panel prints it per mod:

```
per roll word i:  value × (1 + suit[i]/1000)      // suit adds its percentage over a 100 % floor
attr 1  → attack (flat)          attr 9  → crit rate  (tenths of a %, added to the doll's 30 %)
attr 2  → health (flat)          attr 10 → crit damage (tenths, added to the doll's 120 %)
attr 4  → defence (flat)         attr 29 → attack boost (tenths, multiplies the attack base)
```

Verified on a muzzle at suit `2000` (rolls `24 / 50 / 50 / 38` → `+72 attack / +15.0 % crit / +15.0 % crit dmg /
+11.4 % attack boost`), and the room's totals then reconcile exactly: `1496 + 170.544 + 74.80 = 1741.344`. **The battle
card matches it** (`1742 / 929 / 2646 / 45.0 % / 160.0 %`) because the server writes these into `f22` — `f30.f9` carries
no stats (P435). Note the id mapping here is the attachment's own: `9` = crit rate and `29` = attack boost, the reverse
of the lock-plan reading in P347.

### Auto Mode is a raid (§10a)

`CS_Raid { stc_stage_id, raid_times }` (10337) → `SC_Raid { drops, stc_stage_id, raid_times }` (10338). **No combat** —
one package with `raid_times × 16` rolls. `Handlers/RaidHandler.cs` clamps 1–8, records the clear once, replies; the
generated `RaidHandlerBase.HandleRaid` used to `throw NotImplementedException`, which was the Confirm-button spinner.

**The selector (P339 — decoded, applied).** `HDABMJHKFIE` in `20066` is a **suit plan id**, and
`ModPowerBySuitPlanIdData` maps it to the power a `GunWeaponMod` carries in `mod_suit_power_id`:

| plan (`HDABMJHKFIE`) | power (`mod_suit_power_id`) | effect (`ModPowerEffectData.f5`) |
|---:|---:|---|
| `104` | `3` | `WeaponPart_ModPower_Critical01` |
| `109` | `8` | `WeaponPart_ModPower_Fire` ("Burn Boost") |

`531` is **not** part of that chain: it is `WeaponModData.f11`, the *set* of the definition (row `110113353` =
`f9 1000`, `f10 1101133`, `f11 531`, `f15 53`). So the earlier "selector → f11 → filter the pool" plan was a
misreading, and no set filter exists or is needed. `Services/SuitPlanPowers.cs` records the plan when the client sends
it and `TargetStudyDropBuilder` stamps every drop with its power. **Open:** the selection is per-session in memory
(persisting it needs an account column); which of the 18 plans the dialog offers is unmeasured.

---

## 10b. The roll distribution — fixed in P348: rolls are generated, not sampled

`Data/base-rolls.json` is a **census of retail's surviving attachments**, not a distribution of legal rolls: 1,097 rolls
over 165 definitions, and Attack + Attack Boost + Crit Rate (ids `1, 9, 29`) was **270 of them = 24.6 %** (52 % on the
operator's own account). Sampling it — what `BaseRollFor` used to do — replayed survivor bias as if it were the game's RNG.

`AttachmentRolls.GenerateRoll(stc)` now uses the census for **legality only** and draws the rest uniformly:

| roll property | rule |
|---|---|
| attribute set | the definition's own (3–8 of the 8 known ids); a generated roll never uses an unseen attribute |
| attribute count | **3 at 75 %**, **4 at 27 %** — retail's own 793 / 295 split |
| which attributes | drawn without replacement, slot order shuffled |
| values | uniform inside the attribute's observed range (Attack 15–24, Health 30–54, Defense 8–16, Attack Boost 18–50, Health Boost 19–50, Crit Rate / 30 / 33 all 26–38) |

Simulated over the 42 pool definitions the top combo falls from 24.6 % to **12.7 %** with nothing above ~13 %. The drop
path logs the result per clear — `TargetStudyDrops: attribute mixes {1,9,29}x3, …` — so the mix is checkable without a
screenshot.

## 11. The lock state — solved in P346: the auto-lock **switch** (11145), not the plan

**What was eliminated before the switch was found** (all measured in P343–P346; the full account is in
`audit/06-phases-241-332.md`):

| Candidate | Test | Verdict |
|---|---|---|
| `GunWeaponMod.locked` (f3) is the lock | set one row's `Uid` to `0` and relog | stats, Burn badge and set panel **vanished**; padlock **stayed** → f3 is the stat roll |
| the plan's rules lock the drop | 17 fabricated rows, retail's 306 B plan verbatim, flag-only, 16 empty rows, flag `false` + 16 rows | every drop still locked, all five shapes |
| our stats match a rule | ours {2,5,10,23,74,77,84} vs `ModAutoLockData` {1,2,4}/{1,2,9} (need 2–3) and retail's rows (need 4 of {1,2,9,10}) | at most **one** match possible — no rule can fire |
| retail pushes per-item lock state | all 19 fixtures | **no** 11064/11065 and **no** 11150/11151, ever |
| the reward entry says "locked" | our `UserDropCache` vs retail's | identical (`f1 item_id`, `f2 1`, `f6 relate = mod id`) |
| `OKPBGHGHPCH` is a lock list | decode retail's 1,097-mod reply | `modId → weaponId`, 27 weapons × ≤4 slots |

### The answer (P346)

The plan answers the **rules**. The auto-lock **switch** is a separate one-bool message pair, and this server sent neither
side of it until P346:

```
11144  CS_GunWeaponModLockPlan  { bool KJDFHNBFOMB }   player flips auto-lock
11145  SC_GunWeaponModLockPlan  { bool HKBKJOJOBOB }   server states it
```

The switch defaults **on** in a client that is never told otherwise, and switch-on means "lock every attachment I hand the
player" — which is why five different plan shapes changed nothing, and why the in-game toggle (which renders the *plan's*
`FJKJEJJPNLI.KJDFHNBFOMB`) being off made no difference either.

**Served now**, from `HandleGetGunWeaponModLockPlan`, in the same reply path where the client asks about the plan:

```csharp
connection.Send(new SC_GetGunWeaponModLockPlan { DEOAAPJBIGP = plan });   // 16 rows, flag false
connection.Send(new SC_GunWeaponModLockPlan { HKBKJOJOBOB = false });     // the switch itself
```

and `HandleGunWeaponModLockPlan` (11144) echoes it back so the in-game toggle no longer hangs.

**Verified in game 2026-10-31:** new drops arrive unlocked. **Scope:** the switch governs *new* grants; attachments already
in the inventory were locked at acquisition and only the player's per-item toggle (11064 → 11065) changes them.

### The plan's real structure (for the next phase that implements plan editing)

`SC_GetGunWeaponModLockPlan.f1 = FJKJEJJPNLI { KJDFHNBFOMB (bool), PMDFJCLFFPB (repeated SimCombatMythicInfo) }`; each
`SimCombatMythicInfo` is `{ BEFHELAINLN (uint row index), LCPMEOFCFPB (map<uint, DCDLLEBGAHH>) }` and each rule is
`DCDLLEBGAHH { CEAEBKMHDCJ (stat ids, one byte each), IFKCJEAGCFH (how many must match) }`. Retail's reply is 306 B with
sixteen rows; rows 3, 5, 6, 13, 14 and 15 carry no entries. `ModAutoLockData` is the same rule shape as a table
(row = **mod power**, `f4` = stat ids, `f5` = required count) — `ModPower_Attack01` {1,2,4}×2, `ModPower_Critical01`
{1,2,9}×3. **Plan editing is implemented as of P347** — `CS_SetGunWeaponModLockPlan` (11148) and `CS_DelGunWeaponModLockPlan` (11150)
add/remove one rule and answer with the changed **row**; `CS_Lock`/`CS_UnlockGunWeaponModLockPlan` (11152/11154) answer
`{ids, locked}`. Before that, every one of them threw in the generated base, the dispatcher sent nothing, and entering the
dialog's settings froze the client. Note `11152`'s base is **`LockGunWeaponHandlerBase`**, a separate handler class —
`Handlers/LockGunWeaponHandler.cs`. The plan itself is held per account **in memory** (`Services/ModLockPlans.cs`), so a
server restart serves an empty plan again; persisting it needs an account column.

## 12. Lock Plan attachment catalogue — **FIXED (P362)**: the list came from the **enrolment stream**, not the mod list

The Lock Plan dialog lists the 17 rows of the client table `ModAutoLockData` (0..16; names resolve through the language
table — No Set Effects `64028`, Ultimate Pursuit `64029`, Phase Resonance `64032`, Emergency Repair `29045`, Phase Strike
`6929`, Double Strategy `6928`).

**The cause, and it was ours.** `LoginHandler.PushAttachmentStash` announced every owned attachment with
`SC_NewGunWeaponMod` (**11062**) before sending the list, inherited from P333's "an attachment is a collection member only once
it is announced". That is true for a **grant** and wrong for **login**: the client builds the card list from what it was
*enrolled* with. So an empty bag (nothing to enrol) painted all 17 cards, and any non-empty bag collapsed the list to those
powers — 2 cards for a Burn bag. Retail's login sends **22 × `SC_GunWeaponMods` (11061) and zero 11062** (`steam9`, `steam6`).

**The fix.** The list only — pushed twice, at the top and the end of the login bundle, as retail does. A real acquisition still
enrols itself in `TargetStudyDropBuilder` (one 11062 per kept attachment at the stage result), which is the only place it
belongs. Verified in game by the operator.

**What the earlier record got wrong, so it is not rediscovered:** the 2-card state was described (P356/P357/P359) as retail
behaviour — "retail looks complete because its bag covers powers 1–16". It is not: on retail the list shows every card
**including a set the account owns none of, at count 0**, and a plan can be created for it. P359's "no per-mod field can be
responsible" was also unsound, because it argued from the empty-bag state, which has no records to filter. Both probes were
then run and both were negative (`f5`, `f7`), which is what pointed at the enrolment.

**Do not** re-add login enrolment to make an empty-looking store render; push the list twice (P333/P362). And do not seed the
inventory (P356, rejected three times).

**Confirmed on the same build:** the store renders **`Own 144/1800`** with the full grid (the P333 list path is sufficient on
its own), eight clears left the catalog correct, and a relog stayed correct. In-session grants still send `11062` but do not
rebuild the member set, so the catalog holds for the whole session.
