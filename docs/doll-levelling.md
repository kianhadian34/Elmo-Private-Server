# Doll levelling — the cost, the exp, and the negative number

**Status:** fixed and verified in game. Related: `neural-helix-activation.md` (the same "handler exists but charges
nothing" pattern), `global-compatibility-audit.md`.

---

## 1. How a level-up actually works

The client sends **only the target level** — no item, no exp, no price:

```
MsgCsGunLevelUp: { "gunId": 1017, "level": 2 }
```

So every number on the training screen is derived:

- **`GunLevelExpData[level].Exp`** is what that level needs (`L2=2, L3=2, L4=5 … L20=685 … L60=31360`).
- **`Gun.exp`** is progress *within* the current level.
- The screen shows `required(target) − exp` as the price, and converts exp to **Combat Reports (item 25)**.

`ItemData 25` carries no exp value of its own — the weapon equivalent `8301` has `Args = "1,200"`, item 25 has no
`Args`. The client is therefore applying the conversion, and it showed **2 reports for a 2-exp requirement**, i.e.
**1 report = 1 exp**.

## 2. What was broken

`HandleGunLevelUp` applied the level for free and echoed back the stored `exp` unchanged. Every doll carried
`Exp = 120`, a starter value, so on a level-2 doll the client computed:

```
required(level 3) 2 − exp 120 = −118
```

and printed the cost as **`9999999/-118`** (screenshot, 2026-10-28). Nothing was ever deducted — item 25 stayed at
`999999999` across level-ups.

## 3. The fix

In `GunHandler.HandleGunLevelUp`, after the existing cap check:

1. look up `GunLevelExpData[target]`;
2. price `= requirement − gun.Exp`, floored at 0;
3. check **and deduct** that many `DollExpItemId = 25` (Combat Report, "Can be used to upgrade Dolls"), removing the
   item row at zero;
4. on a shortfall, reply with the untouched state so the client stops waiting instead of hanging;
5. set the level and reset **`Exp = 0`**.

Stored data corrected too: every doll's `Exp` set to `0` (the old `120` was not a real value for any level).

## 4. Verification (succeeded)

Groza, levelled in game while the server ran the new build:

| Step | Client sent | Server charged | Table says | Item 25 after |
|---|---|---|---|---|
| 1 → 2 | `{ level: 2 }` | (before fix, free) | `L2 = 2` | 999999999 |
| 2 → 3 | `{ level: 3 }` | **2** × item 25 | `L3 = 2` | 999999997 |
| 3 → 4 | `{ level: 4 }` | **5** × item 25 | `L4 = 5` | 999999992 |

Log:

```
GunLevelUp: doll 1017 -> level 3 cost 2 x item 25
MsgScGunLevelUp: { "gunId": 1017, "level": 3 }
GunLevelUp: doll 1017 -> level 4 cost 5 x item 25
MsgScGunLevelUp: { "gunId": 1017, "level": 4 }
```

Final state: `Level = 4`, `Exp = 0`, `Items[25].Count = 999999992` — a total of 7 deducted, exactly 2 + 5.

## 5. Open items

- **Partial exp is not modelled.** `exp` resets to 0 on every level-up and the full requirement is always charged, so
  a doll never sits mid-level with progress. Whether retail accumulates partial exp (training without levelling) is
  unknown; the current behaviour is consistent but simpler.
- **Only item 25 is accepted.** If retail has other doll-exp items (advanced reports or similar), we would charge the
  wrong one. `ItemData` gives no list, so this needs a retail level-up capture to settle — blocked on the same
  level-15 requirement that blocks the Helix capture.
- **`CS_UseItems` has no handler** (`ItemHandler.HandleUseItems` exists in the base and throws). Nothing in a level-up
  needs it, but any UI that spends exp items directly would break.
