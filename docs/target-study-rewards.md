# Target Study (SimCombat) — attachments, items and progress

Everything the server does for **Supply → Targeted Study**, why each piece exists, and what is still unproven.
Written 2026-10-30 after the feature was made to work end to end (audit Phases 317–326).

**Read this before touching the reward path.** The chain is four hops long and every hop was a separate wrong guess
before it was decoded; the notes below say which hop each earlier mistake belonged to.

---

## 1. What the mode actually is

| Fact | Value | Evidence |
|---|---|---|
| Where it lives | Supply tab → **Targeted Study** | in-game screen, P317 |
| Mission stages | `27101`–`27108` (`Target – AR and SG I … VIII`) | `StageData` rows |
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
| `CS_SimCombatWeaponModAssignedDrop` | 20066 | 20067 (empty) + `SC_NewGunWeaponMod` ×N + `SC_DropCollect` + `SC_Items` | the actual rewards |

Two of these produced the three "black screen" phases:

* **`CS_Plan` had a `default:` branch that logged a warning and sent nothing** (P324). Our client asks type `99` exactly
  when the screen opens; retail only asked type `8` in the captured session, which is why the gap was invisible.
  Fix: unknown plan types now answer the same empty 2-byte `SC_Plan` retail sends for an empty plan (`080c`).
* **`CS_StageRecord` type `41` had no universe mapping** (P326), so the reply was an empty map: mission II stayed
  locked and the result screen kept saying "no more items for repeated challenges" *after a genuine first clear*.
  Fix: `41 => Range(27101, 27108)` in `StageRecordUniverses` and `41` added to its type list.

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

`110201`–`110204` (the stage's `f19` reward ids) are **items**, and their `ItemData` row is literally named
`Item_Icon_WeaponPartScope_RandomBox_5` — an **icon name only**. Missions grant attachments directly; there is no box
opening step. Anything that reintroduces a box step is wrong.

---

## 4. What the server sends on a clear

For `CS_SimCombatWeaponModAssignedDrop` (`20066`), in this order:

1. **`SC_SimCombatWeaponModAssignedDrop` (20067), empty.** Retail sends a 0-byte reply; omitting it leaves the request
   unpaired and the client waits.
2. **`SC_NewGunWeaponMod` (11062) once per attachment** — not an array, not a generic item add:
   `GunWeaponMod { id, stc_id, locked, mod_suit_power_id, exp }`.
3. **`SC_DropCollect` (11216)** with `drops[]` of `UserDropCache { item_id, item_num }` for every ordinary item gained,
   plus the crystal payout for auto-dismantled duplicates.
4. **`SC_Items` (11211)** — the **whole** item list (4,731 B in the capture), not a delta.

### Rules encoded

| Rule | Value | Status |
|---|---|---|
| attachments per clear | **2** | observed once in the capture; a constant (`DropsPerClear`) so it is trivial to change |
| duplicate attachment | auto-dismantled into **item 200 × 30** (Focusing Crystal Cluster) | observed in the capture |
| ordinary items | `300003` ~45 %, `300064` ~9 %, one roll each per clear | from the packages |
| `locked` (wire) | generated per grant (ms since epoch) | retail's value (~1.2e12) exists in **no table** |
| `suit_power_id`, `exp` | left **0** | retail showed 9 and 2; which request field feeds them is unknown, so they are omitted rather than faked |

---

## 5. Implementation map

| File | Role |
|---|---|
| `NTRSimulator.GameServer/Services/TargetStudyPools.cs` | loads the drop table, `Roll(stage)` for an attachment, `RollItems(stage)` for ordinary items, weighted picks |
| `NTRSimulator.GameServer/Data/target-study-pools.json` | generated table: `{ "<stage>": { "mods": [{stc, weight}], "items": [{id, count, weight}] } }` (76,803 B) |
| `NTRSimulator.GameServer/Handlers/SimCombatHandler.cs` | `HandleSimCombatWeaponModAssignedDrop`, duplicate→crystal handling, stack-aware `GrantItem`, constants `DropsPerClear = 2`, `FocusingCrystalItemId = 200`, `CrystalsPerDuplicate = 30` |
| `NTRSimulator.GameServer/Handlers/SimCombatWeekHandler.cs` | serves `Data/simcombat-week.bin` verbatim (1,005 B retail payload) |
| `NTRSimulator.GameServer/Data/simcombat-week.bin` | retail's `SC_SimCombatWeekInfo` body, extracted from `tools/captures/steam3.0-target-study.pcap` |
| `NTRSimulator.GameServer/Handlers/GuildHandler.cs` | supply list: one entry per **`GuildSupplyCData`** row (25 = 5 categories × 5 tiers, `801001…900005`) |
| `NTRSimulator.GameServer/Handlers/PlanHandler.cs` | `default:` answers an empty `SC_Plan` (kills the spinner) |
| `NTRSimulator.GameServer/Handlers/StageRecordUniverses.cs` | `41 => Range(27101, 27108)` |
| `tools/captures/steam3.0-target-study.pcap` | the capture every number above comes from |

`SupplyData` (8 rows: 80001/80002, 80011/80012, 80021/80022, 80031/80032) is the **dorm/expedition** table — it was used
for the supply list first and was the wrong table (P321).

---

## 6. Regenerating the drop table

Needed whenever the client build changes (the retail updater rewrites `Table/*.bytes` — see
`handoff-global-standalone.md`).

```bash
T="F:/Exilium Standalone Global/GF2Exilium/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table"
# 1. the attachment id universe
python tools/ntrtables/ntrtables.py rows "$T/WeaponModData.bytes" --limit 100000 | grep -oE "id=[0-9]+"
# 2. a stage's packages
python tools/ntrtables/ntrtables.py show "$T/intl/DropPackageData.bytes" --id 9001
# 3. parse entries 'id:count:weight', partition by membership in (1), write the JSON
```

Sanity checks that must hold (they did on 2026-10-30, before **and** after a retail update):

| Check | Expected |
|---|---|
| `WeaponModData` rows | 782 |
| attachments per stage | 168 |
| ordinary items per stage | `300003` and `300064`, each as a 0/1 weighted pair |
| weights | first attachment 9,666 on `27101`, 3,833 on `27108` |

---

## 7. Verification evidence

| Claim | Evidence |
|---|---|
| reply shape matches retail | `replay live … --id 20066` → `MsgScSimCombatWeaponModAssignedDrop MATCH 0 B`, `SHAPE MATCH 0 structural difference(s)` |
| grants persist | replay run: `granted 2 attachment(s): 20312443,30112353`; DB rows `30113343, 20314443, 20312443, 30112353` |
| a live clear reaches the handler | log `18:33:34 … stage 27101 granted 2 attachment(s): 120113121, 90113132` |
| the screen renders | `CS_Plan` fix (P324); user confirmed the mission list with unlocked entries |
| progress is reported | `type 41` mapping (P326) — **not yet confirmed in game** |

---

## 8. Open, with the exact next action

1. **Attachments are not visible in the mod screen** (user report after a clear). The rows exist and
   `GunWeaponHandler.HandleGunWeaponMods` maps every `WeaponModEntity` straight from the database, so either the list
   was built before the grant arrived, or the screen filters by owned weapon classes.
   *Next action:* relog, open the attachment screen, then `psql` the `WeaponMods` table and compare ids. If the screen
   is still empty with rows present, decode retail's `SC_GunWeaponMods` from the capture and diff our payload.
2. **Mission II unlocking after a clear.** `StageRecords` had `27101 → CompleteChallenges 7` and `type 41` now reports
   it. *Next action:* open the ladder and check II is unlocked; if it is, close this item.
3. **`OMCNCBCGMEB` (41 / 109) and `HDABMJHKFIE` (104)** in `20066` are unidentified and ignored. They are the most
   likely carriers of "set effect / number of battles". *Next action:* capture the preparation screen while changing the
   set effect, and diff these two fields.
4. **`suit_power_id` / `exp` are 0** while retail's were 9 / 2. Blocked on (3).
5. **The weekly ladder is a single-cycle snapshot** (`cycle_id 16`, `plan_id 10016`). Serving it forever will look
   wrong once the cycle rolls. *Next action:* generate it per cycle from the `SimCombat*Data` tables.
6. **`DropsPerClear = 2` and `CrystalsPerDuplicate = 30`** are each one observation. Another clear in the capture
   session would settle both.

---

## 9. Quick check for the next session

```powershell
# stack
scripts\verify-client-patch.cmd          # expect RESULT: OK
# then launch the game from the desktop shortcut "GF2 Exilium (Patched)"
```

```sql
-- after a clear (password: NTRSimulator/appsettings.json → ConnectionStrings:Postgres)
SELECT COUNT(*) FROM "WeaponMods";
SELECT "WeaponModId" FROM "WeaponMods" ORDER BY "Id" DESC LIMIT 4;
SELECT "ItemId", "Count" FROM "Items" WHERE "ItemId" IN (200, 300003, 300064);
SELECT "StageId", "CompleteChallenges" FROM "StageRecords" WHERE "StageId" BETWEEN 27101 AND 27108;
```

Expected after one first-clear of mission I: **+2** `WeaponMods`, `ItemId 200` only if a roll was a duplicate,
`StageRecords 27101` with `CompleteChallenges 7`.
