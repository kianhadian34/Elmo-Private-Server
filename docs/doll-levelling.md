# Doll levelling — the cost, the exp, and the negative number

**Status:** fixed and verified in game. Related: [`neural-helix.md`](neural-helix.md) (the same "handler exists but charges
nothing" pattern), [`audit/README.md`](audit/README.md).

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

---

# Neural Expansion (raising the level cap)

## How it works

`CS_GunClassUpdate` carries only `{ gunId }` — the target class is implied as "current + 1". The client prices its
Expand panel from **`GunClassData[ClassLevel = current class].ItemCost`** (note: the *current* class, not the target,
which is why a 20→30 expansion shows the class-1 price).

`ItemCost` is a `MapField<uint,uint>` — item id → count. All 62 `GunClassGroupId` groups carry **identical** costs per
class, verified by grouping every row by `ClassLevel`:

| Expand from | Cap becomes | Cost |
|---|---|---|
| class 1 (cap 20) | 30 | gold ×1,000 + item `8328` ×4 |
| class 2 (cap 30) | 40 | gold ×2,000 + `8328` ×6 + `8329` ×8 |
| class 3 (cap 40) | 50 | gold ×4,000 + `8329` ×16 + `8330` ×8 |
| class 4 (cap 50) | 60 | gold ×12,000 + `8330` ×12 + `8331` ×5 |
| class 5 (cap 60) | — | max, nothing to buy |

## What was broken

`HandleGunClassUpdate` incremented `GunClass` unconditionally: no level requirement, no cost, no checks. A level-1 doll
could be expanded, and every expansion was free — the same "handler exists but charges nothing" pattern as
`HandleGunTalentLvUp` and `HandleGunLevelUp`.

## The fix

Before incrementing:

1. **require the doll to be at her current cap** (`LevelCapForClass(class)`), refusing otherwise;
2. look up `GunClassData` for the current class and check every entry of `ItemCost`;
3. on a shortfall, refuse **with a reply** (the client hangs on silence — see the 1-02 spinner incident);
4. deduct every entry, removing rows that reach zero;
5. increment the class and save.

## Verification (succeeded)

Groza, level 20 / class 1, expanded in game:

```
MsgCsGunClassUpdate: { "gunId": 1017 }
GunClassUpdate: doll 1017 class 1 paid 4 x item 8328
GunClassUpdate: doll 1017 class 1 paid 1000 x item 2
GunClassUpdate: doll 1017 expanded to class 2 (level cap 30)
MsgScGunClassUpdate: { "gunId": 1017, "gunClass": 2 }
```

| Item | Before | After | Charged | Table says |
|---|---|---|---|---|
| 2 — Sardis Gold | 999,997,999 | 999,996,999 | −1,000 | 1,000 |
| 8328 — Stock Boost Bar T1 | 999,999,999 | 999,999,995 | −4 | 4 |
| 8329 — Stock Boost Bar T2 | 999,999,999 | 999,999,999 | 0 | not in this row |

`Level = 20`, `GunClass = 2`, cap now 30.

## Open items

- **Is "must be at cap" the real rule?** The UI only offers Expand at 20/20, and enforcing it is the safe reading, but
  it is inferred from the button's availability rather than from a table field.
- **The orange "!" on the Expand button — a "you can do this" hint, not an error.** Corrected by the account owner: the
  client raises the marker when the action is *available* (materials in hand), which is why it was there before the
  cost was real and why it remained afterwards. It is **not** an invalid-price warning — do not read it as one. The
  only signal of a broken price on this client is the printed number itself (`9999999/-118` on the training screen).
- **Group mapping is unnecessary here** only because all groups share the same costs; if a future table version breaks
  that, the doll → `GunClassGroupId` mapping must be resolved (it is not in `GunData`'s scalar fields we inspected).

## 6. Multi-level jumps were charged as a single level (bug found at level 60)

The handler first charged `GunLevelExpData[target]` alone. That is correct for a one-level step but wrong for the
client's "max" action, which jumps several levels in one request. Groza went 20 → 30 → 40 → 50 → 60 with:

| Jump | Charged (target only) | Correct (sum of range) | Shortfall |
|---|---|---|---|
| 20 → 30 | 2,320 | 15,860 | 13,540 |
| 30 → 40 | 10,815 | 61,465 | 50,650 |
| 40 → 50 | 26,135 | 203,050 | 176,915 |
| 50 → 60 | 31,360 | 290,090 | 258,730 |

Total: **70,630** charged instead of **570,465**.

The arithmetic is self-consistent: item 25 went 999,999,999 → 999,928,677 (−71,322), which is the four jumps
(70,630) plus 2 + 5 + 685 from the earlier single-level steps.

**Fix:** the price is now the sum of every level in `(current, target]`, minus `gun.Exp`. Expansions were unaffected —
all four class costs (gold 1,000/2,000/4,000/12,000 with bars `8328`×4, `8328`×6+`8329`×8, `8329`×16+`8330`×8,
`8330`×12+`8331`×5) matched their rows exactly.

**Not retro-active:** Groza keeps level 60 with the underpaid total. Re-charging was not attempted; the account holds
~1e9 reports, so the only cost is accounting tidiness.

---

# A state reply must not be followed by a roster push (P376 correction, 2026-11-02)

**Symptom.** Nemesis at 20/20 → **Expand**: the "Neural Expansion Completed — Raises Maximum Level To 30" animation
played, the panel came back at **20/20** with Expand offered again, and every further click was refused. Levelling and
expanding only advanced after leaving the room and returning.

**Cause.** P376 added `PushRoster(connection)` after `SC_GunClassUpdate` and after `SC_GunLevelUp`, on the theory that
panels read a cached doll record. It made the training screen rebuild from the roster instead of the reply, so the new
cap never painted.

```
12:23:13  SC_GunClassUpdate { gunId 1008, gunClass 2 }      the expansion succeeded
12:23:16  GunClassUpdate refused: doll 1008 is level 20, needs 30 to expand
12:23:48  (the same click again, the same refusal)
```

The server was right and the screen was stale — a disagreement that resolves only on re-entry.

**Fix and rule.** Both pushes are gone. On this client a state reply is the whole repaint (`SC_GunLevelUp`,
`SC_GunClassUpdate`): **do not follow it with `SC_Guns`**, or the panel re-renders from the roster. The same rule came
out of the Remoulding Pattern capture (`docs/remoulding.md` §3) and from the echo-only reply pairs there.
