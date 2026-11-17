# Universal keys — evolution (Common Key stat arrays)

> **Status: the evolve page works end to end and survives a relog** — array pick, level build, and the third-row
> unlock, all verified in game 2026-11-02 (P377). **Nothing is charged**: the operator's standing decision is that this
> server has infinite resources, so the "Requires" line is decoration here.

## The page

Every universal key carries three stat rows:

| row | behaviour |
|---|---|
| 1 | a **fixed** stat baked into the key — 3.0 % Health Boost on `Common Key — Sustained Endurance`. It cannot be swapped, but it still levels up. |
| 2, 3 | chosen from a pool of 0.5 % arrays — Defense Boost, Attack Boost, Crit Rate, Critical Damage — and changeable later with the refresh icon. An unchosen row reads *Unknown · Select Stat Array · Unlock Array*. |

The stepper beside each row is the number of levels to build **now**; `Build` commits them. It reads `0` after every
commit, which is why a reopened page shows 0 next to a row that is clearly levelled.

## The message

`CS_PublicTalentItemLevelUp` — **11191 → 11192** — one message for all three actions:

| `type` | value | action |
|---|---:|---|
| `TYPE_LEVELUP` | 0 | build the pending levels (the default when the field is absent) |
| `TYPE_RESET` | 1 | clear a row |
| `Type_CHOOSE` | 2 | pick or change a row's array — also used by `Unlock Array` |

The request carries `{ id (key instance), type, index, level, field 5, locked }`, and in practice sends **only `id`,
sometimes `type`, and `locked`**:

```
13:00:22  { "id": "12682136551742619545", "type": "Type_CHOOSE", "locked": "167845382" }   ← array pick
13:00:28  { "id": "12682136551742619545", "locked": "167910918" }                          ← Build, no level field
13:05:13  { "id": "12682136551742619545", "type": "Type_CHOOSE", "locked": "9900067528198" } ← row 3 unlock
```

## The `locked` word

`locked` is **the whole row state, computed by the client**: three 16-bit words, one per row, each `statBase + level`.

| row | base | how it was proven |
|---|---:|---|
| 1 Health Boost (static) | `0x1E06` = 7 686 | identical in every sample — the base never changes, so the word cannot move |
| 2 Critical Damage | `0x0A01` = 2 561 | `0x0A02` after one Build = level 1 = the 1.0 % the panel printed (0.5 % base + 0.5 %) |
| 3 Crit Rate | `0x0901` = 2 305 | 0 until the row was unlocked, then `0x0901` |

**Do not parse it.** The client needs its own value echoed before it can advance: while the page was unanswered, two
*different* array picks sent the identical word and a Build click left the level where it was. Storing and echoing it is
both simpler and safer than modelling the arithmetic server-side — the rendering then cannot disagree with the record.

## Where the state lives

| layer | detail |
|---|---|
| server | `Guns.KeyStates` — `Dictionary<ulong, ulong>` (key instance uid → word), Postgres `jsonb` through the same converter as `TalentTree` |
| migration | `20261102092614_AddGunKeyStates` |
| write | `PublicTalentHandler.HandlePublicTalentItemLevelUp` — resolves the doll from the uid (`uid >> 20`), reassigns the dictionary (mutating it writes no `UPDATE`), echoes the request |
| read | `PublicTalentHandler.Build` puts the stored word on each `PublicSkillItem.locked` — it used to be a hard-coded `0`, which is why rows 2 and 3 always read "Unknown" |

## Battle wiring

A key's **evolution** is its stat arrays; a key's **battle skill** is a different field entirely, and it is what makes
an installed key *do* something. The mapping is `TalentKeyBattleSkillData[<key>].BattleSkillId`, sent in the camp
record's skills block as `f12` (after the `10000002` constant).

Since **P476** that list carries every installed key, in retail's order: fixed ring (`f42`) → the Expansion key twice →
the Common ring (`f43`). Practical consequence: **evolving a key is not what activates it — installing it is.** A
Common Key that has been evolved but sits in the account list contributes nothing to a battle record; install it in a
doll's ring and its passive executes. Affinity keys are the exception: the type-4 family carries no battle skill at all
(0 of 65 rows), so an affinity ring never contributes to `f12`.

**Verified in game (P476):** Qiongjiu's Expansion key fires; her Common Key (`901027`) renders in the ring and its
passive applies — out-of-turn damage **2306 without the key → 2632 with it**, same doll, one variable, with the record
logging `common[10270907]` and then `common[]`. The measured uplift is 14.1 % against the key's own text of 7 %
(`暴击提高 5%; 自身行动回合外造成伤害提高 7%`); the record sends the skill once, so the doubling is not ours — recorded
as unexplained in audit P476 §4b.

**A key's baked stat is now projected too (P477).** `TalentKeyData[901027].f5 = 8000006` →
`PropertyData[8000006].f9 = 50` is `+5.0 %` crit — the half of the panel's 10 % that no evolution row supplies. Nothing
read `TalentKeyData.PropertyId` before P477. Three rules keep it honest:

* **all four rings count** — fixed, Common, Expansion and the affinity ring (`Gun.LoveTalentSkillItem`);
* **only the doll's own key bakes** — the owner is `f9 GunId` on fixed/peak keys but `f15` on Common/affinity keys
  (asking one field silently dropped every Common and affinity key);
* **an affinity key's block scales with the doll's affinity** — `LoveTalentKeyData` (5→10 … 9→50) multiplies it by
  `(1 + f2/100)`, so at the level-9 cap a 3.0 % key reads **4.5 %**.

Verified in game (P477): the **in-battle** card read 2047 / 3965 / 1123 with 30.0 % crit and 129.5 % crit damage, and the
key's own contribution landed in `f22`. Those numbers moved to **2068 / 4045 / 1114** at P486, when the pattern flats became
the doll's own core row.

> **Correction (P501).** This entry originally said the *pre-combat panel* agreed with the battle card. It did not — that
> panel was short exactly the Dispatch Room term until `lineup_guns` was removed from `SC_StageUsableGuns`. The key chain
> itself was never affected: only the preview panel was reading a different code path.

Detail: audit P472 (fixed ring), P475 (the module tail a "modify skill" key needs), P476 (all three rings), P501 (the
preview panel).

## Verification

| criterion | result |
|---|---|
| array pick persists | row 2 reads "Critical Damage 1.0 %" |
| level persists | Build sent `0x0A02`; further builds accepted |
| survives a relog | after a fresh login the key list carried `locked: 167910918` and the page repainted at 1.0 % with no re-entry |
| third row | `Unlock Array` → the same `Type_CHOOSE`; row 3 then reads "Crit Rate 0.5 %" |
| handler health | 0 "not implemented", 0 handler failures |

## Open items

- **The array pool is not reproduced server-side.** The four 0.5 % options and the owned static row all come from the
  client's tables; the server only stores the resulting word.
- **`TalentKeyCopyableCostCsData` is unread** — 55 rows, one per key, each with a nested cost list (the 65 × item `228`
  plus gold). Irrelevant while charging is off; the first thing to read if that decision changes.
- **`Type_RESET` has never been seen.** The refresh icon sends `Type_CHOOSE`; whether a reset path exists on this page
  is unknown, and the handler treats `1` like any other state write.
