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
