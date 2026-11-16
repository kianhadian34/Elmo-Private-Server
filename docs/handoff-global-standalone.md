# Handoff — Global standalone client (`3.0.5400.15024.28917.3300`)

> **Migration status.** The installed Darkwinter client is `3.0.5400`; login is verified on it (P241) and the
> server's root table set is now **byte-identical to that client's** (all 1,572 files match, md5, re-checked
> 2026-10-29). Claims below written before P241 remain *2.7-era* where they describe message shapes or in-game
> behaviour; re-verify ids against the running build rather than trusting the phrasing.

Last updated: 2026-11-09 (after Phase 478). **Combat & deployment now has its own one-page resume document:
[`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md) — read that first for anything in the battle
path.** The combat block closed at **P477**: the camp record's `f12` carries the battle skill of **every** installed key
— fixed ring, the Expansion key twice, and the Common ring — matching retail on 4/4 units and reproducing retail's bytes
exactly for the Common ring (P476), and every key's **stat block** now reaches `f22` (P477: own key only, affinity block
scaled ×1.50 at the affinity cap, dispatch buff gated to Vanguard dolls). Headline: the doll stat formula is finished and
verified end to end (`ceil(level-1 stat × curve(level)/1000 + Σ Neural Expansion grants)`, then `× (1 + Σ%)`), proven
**11 for 11 / 33 of 33 exact** on a pre-registered ladder across levels 1–60 and all five expansion classes; the three
fitted growth constants are deleted. **Attachments can be equipped, survive a relog and now change the refitting room's
stats** (P429/P430 — the room's numbers are the *client* computing over our instance record; the battle card gets them
from `f22`, which the server computes, P435/P436); `f30.f9` carries the worn instances. Dispatch is no longer "parked" as
a stat: the 16/48/16 is a **Vanguard-class** buff and is gated on `GunData.Duty == 2` (P477); only the Dispatch Room's
*assignment* side remains unimplemented.

**Latest (P452) — the weapon trait and effect work in battle.** The camp unit's skills block (`f11`) is three table
lookups, not three unknowns: `f9 = WeaponBreakData[weapon, break_num].skill` (the trait **at her break level** — the
break-6 capture carries `5104036`, not the base `5104031`), `f16 = BattleWeaponData.IADBOPNDJMN` (the effect, omitted when
the weapon declares none), and `f13 = BattleWeaponData.IHDKEPFCNJB` (the imprint, sent **only when the weapon is that
doll's own**, `weaponId == dollId*10+3`). All three reproduce **11 of 11** retail units exactly. Verified in game: Faye on
`Hestia` (`10433`, trait "Vestal Suspire") took stability from **2 → 3** and damage from **1236 → 1348** across the 3-tile
boundary — the trait's +10 % plus its ≤3-tile +10 %, **stacking additively** (`1348/1236 = 1.0906` vs `1.20/1.10 =
1.0909`; a multiplicative reading predicts 1360). The hardcoded `f9 = 5110091` is gone; `NTR_WEAPON_SKILLS=0` restores it.
This closes the last item P437 had listed as "rendered, not applied". Detail: audit P452, and §4.5 of
[`Combat-and-deployment.md`](Combat-and-deployment.md).

Earlier note (Phase 388 — **the stat model is settled** by the operator's own DPS simulator
(`C:\Personal Programs\Girls Frontline 2 Simulation`, read-only): `ceil((base + flat) × (1 + pct))` at one final-stat
point, a **flat bucket per source**, percentages applied **per source** (helix `+12 %` global, `+5 %` nodes), "Basic
Doll" as per-doll level-N data. **Target for Groza's `f22` 1/2/4: 1181 / 4131 / 1163**; we send 276 / 964 / 269.
P387 reverted P386 (its table row is another entity's block); P385 proved the unit card prints attrs 1/2/4 verbatim;
P383 named all 127 attributes, P382 wired the universal key, and blocker 1 landed in P380. The combat hub is
[`Combat-and-deployment.md`](Combat-and-deployment.md) — read it first for anything in the battle path.
Subsystem pages: [`remoulding.md`](remoulding.md), [`affinity.md`](affinity.md), [`dorm.md`](dorm.md),
[`gacha-and-banners.md`](gacha-and-banners.md), [`key-evolution.md`](key-evolution.md)).
**`docs/target-study-rewards.md`** — read it before touching anything in the Supply/Target Study path.
**`docs/dorm.md`** — read it before touching anything in the dormitory.

## CURRENT WORKSTREAM — Combat and deployment (2026-11-02, P380)

**We are working through the combat blockers one at a time. Blocker 1 is done to the extent the evidence
allows; blocker 2 (per-doll systems) is next.** Hub: [`Combat-and-deployment.md`](Combat-and-deployment.md);
phase: audit P380.

| Blocker | State |
|---|---|
| 1. Camp record is 2.7-shaped | **landed** — `f30` is 13 sub-fields, `f41` removed, `f62` = `f30.f11.f1`, `f3` from the stage table |
| 2. Per-doll systems → the camp record | **in progress** — P381 put the universal key in `f30.f8`; P382 decoded the key's `KeyStates` rows (`attr << 8 \| level`) and added its crit rate / crit damage to `f22`, because **the battle panel prints `f22` verbatim** while the refitting room computes its own numbers. Attachments (`f9`), fixed keys (`f6`), helix, affinity and Covenant still need their `f22` attribute ids identified |
| 3. `LECCHKLIOOK` declares no fields, so the unit is hand-assembled | open, low risk |
| 4. 5 stage messages + the whole 20701–20713 battle channel unhandled | open; not needed for PvE |
| 5. `ChapterHandler` is a hardcoded literal; `DifficultyInfo` empty | open, cosmetic |
| 6. Stage-specific deploy restrictions not modelled | open |
| 7. 3.0's stat scale unknown (~6× ours); 13 `f22` ids unattributed | **open, needs retail evidence** |

**Latest (P381): blocker 2 started.** The camp record's equipment block has three arrays; only the
universal-key one has both a known shape and a database source, and it is wired —
`f30.f8 = {f1 instance uid, f2 TalentKeyData id, f3 the doll it is bound to}`, one entry per filled slot,
absent when the ring is empty. Groza `1017` holds `901017` (uid `12682136551742619545`), so a battle that
deploys her must carry `42 12 08 99 ff f6 fc 83 80 80 80 b0 01 10 99 ff 36 18 f9 07` in her `f30`.
`f6` stays empty because retail's ids there (`985302`/`985101`/`995101`) are in **no** key family, and `f9`
because an attachment slot needs per-instance values no table carries. Detail: audit P381;
[`Combat-and-deployment.md`](Combat-and-deployment.md) §4.1.

**Latest (P416) — `f23` is now retail-shaped, and the bytes match exactly.** The camp unit's second stat map was sent
empty. Decoded from four retail units across three dolls and three levels, it is an exact mirror of `f22`:
`{101: f22[2] MaxHp, 102: f22[6] Ap, 103: f22[8] WillValue, 105: 3 Potential}` — unconditional, and `105` reads **3 on
all four**. `BuildStatMap` now returns `(Map, Values)` so the caller reuses the numbers it already computed;
`BuildInheritMap` emits `f23`; `SendStageIntoRaw` sends it. Encoding doll 1035 reproduces the capture **byte for byte**.
First combat/deployment work since P409 — old open item 4 is closed.

**Latest (P415) — REGRESSION FIX: the key-state import crashed the key list.** `ImportFromGuns`
asked EF per key with `FirstOrDefault`, and a query does not see `Add()`ed-but-unsaved entities — two dolls holding the
same key produced two rows, and `SaveChanges` hit `23505 duplicate key … IX_PublicTalentKeys_AccountUid_KeyId`. Because
it ran at the top of `CS_PublicTalentSkillItems`, the throw suppressed the whole reply: no Common Key, no Affinity Key.
Fixed: the import tracks a `Dictionary<uint, PublicTalentKeyEntity>` seeded from the DB and updated as it adds, merging
richest-value; the import **and** `Build`'s state load are wrapped in `try/catch` so nothing in the migration path can
stop the list being served.

**Data cost, stated plainly:** the original word `9939041525258` (attr 30/29/9) was destroyed by P413's stray-trim; only
`7690` (Groza) and `11038217608714` (Welrod) survive, both key `901017`, and the import keeps the larger. The key must be
evolved once more.

**Latest (P414) — the architectural fix: key evolution is ACCOUNT state.** `GunEntity.KeyStates` stored an inventory item's state on a doll — the doll is a
*location*, not an owner — and every bug in P410–P413 was compensation for that placement. New table
**`PublicTalentKeys`** (`KeyId`, `State numeric(20,0)`, `AccountUid`, **unique on `(AccountUid, KeyId)`**), migration
`20261103090702_AddPublicTalentKeyState` (applied at startup), and `PublicTalentKeyStore` with `Load`/`Get`/`Set` plus
`ImportFromGuns`, which copies leftovers out of the doll dictionaries once, richest word per key. Level-up, `Build`, the
`Belong2` reply and `KeyPercentBonuses` all read/write the account row. **One key, one evolution — enforced by a database
constraint, not by id arithmetic.**

**Latest (P413) — the move reply hard-coded `Locked = 0`.** `HandleGunPublicTalentSkillItemBelong2`
(`GunHandler.cs:1220`) **does exist** and performs the move correctly — P412's "no handler" claim came from a grep piped
through `head -6` that truncated the handler off the list; compiling caught the duplicate (`CS0111`). The real defect is
one literal in the reply: `Public1 = { …, Locked = 0 }`, so every move told the client the key had never been evolved and
the panel repainted at default regardless of what the database held. Fixed to
`Locked = TalentKeyClaims.StateOn(gun, uid)`, and `TransferState(roster, gun, …)` now runs before the slot is written so
the word lands on the doll holding the key (keeping `KeyPercentBonuses` right in battle too).

**Latest (P412) — BUG FIX third pass: the uid names the MINTING doll.** The DB showed the *same* key id
with *different* values on two dolls — Groza `{…: 7690}` (partial, attr 30 only) and Soppo `{…: 9939041525258}` (full).
`12682136551742619545` = `0xB00000003F9DBF99` decodes to **gunId 1017 / keyId 901017** *always*, because 901017 is Groza's
own Common Key and the client re-sends that id wherever the key is installed. Level-ups routed to Groza while the panel
read Soppo, and each "Evolve" restarted from zero.

Fix: state keyed by **key id alone**; `ResolveHolder` routes a level-up to the doll that actually holds the key;
`StateAcross` returns the **richest** word for that key anywhere on the account (used by `Build` for both installed and
owned entries) so the damaged save displays correctly with **no migration**; level-up trims stale copies. `StateOn`
keeps the P410/P411 shapes as fallbacks.

**Latest (P411) — BUG FIX second pass.** P410 didn't fix an already-broken save, and its migration had an id bug. The DB
after the repro showed the key installed on **Soppo (1076)** while the evolution sat on **Groza (1017)**.
`TransferState` searched for the legacy id with the high half **zeroed** (`0x000000003F9DBF99`) while the save carries
`0xB00000003F9DBF99` — the `0xB0…` family marker must be preserved. It now takes the family from the incoming id and
matches **canonical or legacy (same key id + family, any doll)**.

`HealInstalledKeyStates` runs at the top of `HandlePublicTalentSkillItems` (fires on login) and moves every installed
key's state onto the doll that holds it. Dry-run on the real values: Groza `{0xB00000003F9DBF99: 9939041525258}` →
Soppo `{0xB0000000000DBF99: 9939041525258}`, rows attr 30/29/9 all level 10. Wire proof of the symptom: the post-move
reply carried **no `locked` field** — exactly what renders as `3.0%` plus two `Unknown` rows.

**Latest (P410) — a universal key's evolution follows the KEY, not the doll.** Reported: evolve a Common Key,
move it to another doll, upgrades drop. `TalentKeyClaims.InstanceId` packs the **doll id** into bits 20–51 (needed to
route `CS_PublicTalentItemLevelUp`) and `GunEntity.KeyStates` was keyed by that doll-scoped id — so the same key on
another doll minted a different id and read back 0. **Wire id unchanged**; new `StateId()` clears bits 20–51 leaving
`high | keyId`, stable across dolls. Level-up writes canonical (dropping the legacy copy), `State()` and
`KeyPercentBonuses` read canonical with a doll-scoped fallback so existing saves migrate, and `TransferState()` moves the
evolution onto the new doll on install.

**Latest (P409) — OPERATOR CONFIRMED: combat and refitting room agree. Combat-stats workstream CLOSED.** The chain is
computed entirely from tables — no per-doll data, no hand-filled table — so the whole roster and any doll added in a
future patch are covered by the same three expressions. ATK base is accurate to **±1** (the `pow`-rounding floor of
P408); MaxHp, ShieldArmor, weapon flat + %, helix, affinity, pattern and covenant are exact. Dispatch out of scope by
instruction. Five dolls verified covering helix/no-helix, 4★/5★, %/no-% weapons and tiers 400/600/900 — **every branch
of `BuildStatMap` exercised against real game data**.

**Latest (P408) — THE CAUSE of the last point: the game multiplies a FRACTIONAL Pow we can't read.** With `K = 8.68`
held fixed, solving for the `pow` each verified base actually needs gives offsets of **−0.07 / +0.04 / +0.18 / +0.34 /
+0.25** — every one inside ±0.5, the exact signature of a decimal rounded to an integer. Our tables are protobuf
varints, so the fractional input is simply not there.

Every family searched bottoms out at error **1**: single constant (4), `ceil`/`round`/`floor` of `pow × (a + b·tier)`
(1), a three-parameter form (1), two-step rounding (**no solution**). It's structurally excluded too — within tier 600
Welrod needs a *higher* multiplier than Soppo despite a *smaller* `pow`, so no monotone function of (pow, tier) fits
regardless of parameter count.

**Consequence: more dolls and the unmeasured tiers cannot help. Only the client binary can.** No code change — the
constants are provably optimal for integer inputs.

**Latest (P407) — Welrod sets the precision floor: ±1 point and no better.** Welrod = doll `1063`, tier **600** (no new
tier), identified by **HP 3479.70 / DEF 973.35 exact**; her weapon `PropertyData[41175] = { Pow 45, PowPercent 150 }`
confirms the weapon path a third time. But tier 600 now holds **three** dolls whose admissible constants are **disjoint**
— Groza (8.6774, 8.6935], Soppo (8.6907, 8.7010], Welrod (8.7013, 8.7143] — so **no** (base, perTier) pair fits all
five. Brute force over the whole space bottoms out at total error **1**, which the code already achieves (Welrod −1,
the rest exact); **constants left unchanged**.

**Consequence:** measuring tiers 500/700/800 would **not** make the model exact — the residual is per-doll, not
per-tier. That work is now optional rather than "the last gap".

**Latest (P426) — THE LADDER CAME BACK 11 FOR 11.** A prediction table written *before* the data (P425) was checked
against eleven in-game cards: Faye `1043` at levels 25 / 30 / 35 / 40 / 45 / 50 / 55 / 60 **and all three expansion
steps**. **33 of 33 figures exact, zero residual.** That confirms levels 21–29 and 31–59, and — for the first time — the
class-3 (`+34/+53/+17`), class-4 (`+40/+63/+21`) and class-5 (`+46/+73/+24`) grant rows **individually**, not merely as a
cumulative sum through a level-60 doll. Levels 1–60 are now closed end to end.

**Latest (P423) — NEURAL EXPANSION IS THE MISSING TERM; THE FITTED CONSTANTS ARE GONE.** The operator named it: expanding
a doll raises its level cap **and** grants a flat stat block. Source chain, all from the shipped tables —
`GunData.f35` (class group) → `GunClassData[group][class].PropertyId` → `PropertyData[f2 Pow, f3 MaxHp, f5 Armor]` —
summed over every class bought, added **after** the level multiplier:

```
base = ceil(level-1 stat × curve(level)/1000 + Σ grants[class 2..GunClass])     curve = PropertyData[100000+level].f2
```

Class 1 points at the sentinel `99999999` and grants nothing. **19 figures across 7 dolls are exact**: Faye `1043` at L1
`84/198/65`, L10 `122/288/95`, L20 `181/426/140` and her own class-2 preview `208/469/154` (= `+27/+43/+14` =
`PropertyData[10003301]`, the only class-2 row of 68 groups that matches); Harpsy **`1049`** at L30 class 2
`294/706/220`; Groza at L60 class 5 `539/1981/553`; plus Nemesis `703`, Phaetusa `802`, Soppo `844`, Welrod `671`.

`Services/GunBaseStats.cs` no longer carries any growth constant — `AtAnchorLevel`, `8.647735 + 7.40e-05×tier`, `8.1162`
and `8.1202` are **deleted**. The `f7` "attack growth tier" was a **proxy** for the grant sum, which is why ATK looked
like it grew at a different rate for every doll; the ±1 of P407–P418 was the same term rounded. `G(L)` from P418–P422
does not exist.

**Latest (P406) — VERIFIED IN GAME.** Soppo's battle card reads **1502 / 881 / 3008** against her refitting room's
1501.20 / 880.95 / 3007.20 — the exact P405 prediction — and the log for that battle reads
`%ATK=200 helix=0 love=120 pattern=231 weapon=56`, i.e. **20 % = weapon 15 % + covenant 5 %**, the branch that was
broken until P405. She is the first doll to exercise the weapon-percentage path.

**Four dolls are now verified against their own panels**, covering helix and no-helix, 4★ and 5★, percentage and
percentage-free weapons, and growth tiers 400 / 600 / 900 — **every branch of `BuildStatMap` has been exercised in a live
battle**.

**Latest (P405) — Soppo settles the tier question AND exposes a weapon bug.** Doll `1076`, L1 97/240/62, tier **600** —
the **same tier as Groza but 5★ against her 4★** — and the two admit a **common** constant `(8.690722, 8.693548]`. Two
dolls of different rarity sharing one tier **kills the rarity hypothesis**; `f7` survives, and its range halves again
(`5.51e-5…1.014e-4 → 5.90e-5…8.85e-5`; constants now base **8.647735**, perTier **7.40e-05**).

Her Boost panel also read **20 % = Weapon 15 % + Covenant 5 %**, and `PropertyData[41196] = { Pow 56, PowPercent 150 }`
— a weapon carries its **own attack percentage** in field 29, which `WeaponAttack` never read. `WeaponContribution` now
returns both.

All four dolls exact: Groza 1181/4131/1163 · Nemesis 1116/2654/828 · Phaetusa 1262/3057/911 · Soppo 1502/3008/881.

**Latest (P404) — THE PER-DOLL ATTACK GROWTH IS `f7`.** The doll's `PropertyData` row
carries a growth tier in **field 7** (six values across the roster: 400/500/600/700/800/900). Groza 600 → 539,
Nemesis 400 → 703, Phaetusa 900 → 802. Solving `ceil(stat × (base + perTier × f7))` over all three returns `perTier`
**non-zero for Pow** but **exactly zero for MaxHp and ShieldArmor** — which is why ATK was the only stat whose growth
looked per-doll. Rarity (`GunData` f15) and `f7` are **independent**: both rarities span 400–900, so P403's
two-constant rarity split was sampling luck and is **withdrawn**.

```
ATK60 = ceil(Pow × (8.641310 + 7.83e-05 × f7))
HP60  = ceil(MaxHp × 8.116201)      DEF60 = ceil(ShieldArmor × 8.120227)
```

All three verified dolls still exact. **Open:** three dolls bound but do not pin `perTier` (feasible
`5.51e-05 … 1.014e-04`, worth ≤2 points). Decisive test: a **tier-400** doll such as `1034` or `1070` — this model says
**841–842**, a rarity split says **846**.

**Latest (P403) — superseded by P404.** Phaetusa is doll `1060` (**5★**, L1
92/245/65) with a base block of 802/1989/528. Her **HP 1989 ✓** and **DEF 528 ✓** fall exactly inside the 4★
intervals, but **Pow 802 is unreachable** — the 4★ Pow interval caps at 8.679 (→ 799) while she needs
`(8.706522, 8.717391]`. Disjoint intervals ⇒ **rarity splits Pow only**. `GunData` field 15 is the discriminator
(57 dolls 5★, 10 4★). Implemented: Pow 4★ 8.678216 / 5★ **8.711957**, MaxHp and Armor shared across rarity.

All three verified dolls now exact: Groza 539/1981/553, Nemesis 703/1656/463, Phaetusa 802/1989/528.
**Caveat, stated plainly:** the 5★ Pow constant rests on **one** doll — ±0.4 % (±3 points at 800) until a second
5★ confirms it. It is the only number in the chain built from a single observation.

**Latest (P402) — THE BASE CURVE, FROM TWO DOLLS.** Nemesis's panel identifies her as doll `1008` (81/204/57 →
703/1656/463, the only match among all 67) and turns the level curve into three **measured** constants:

```
base(L60) = ceil(level-1 stat × K)     K = 8.678216 Pow / 8.116201 MaxHp / 8.120227 Armor
```

Each K is the intersection of both dolls' admissible intervals, so **zero residual** on the known data. Against the
P389 curve: `Pow 6.95×1.2487`, `HP 6.95×1.1678`, `DEF 6.95×1.1684` — **Pow grows faster than HP/DEF**, which is why
one curve could never fit and what P391–P397 were circling.

Two more facts from the same screenshots: the Remoulding Pattern is a **maxed-pattern constant** (231/616/231 on both
dolls — Nemesis has no plugins at all), and the helix's 12 % must apply **only when a helix exists** (Nemesis prints
5 % Covenant-only; Groza 17 %). **All 67 dolls now compute — no per-doll table, no hand-filling.**

**Latest (P401) — VERIFIED IN GAME. THE BATTLE CARD EQUALS THE REFITTING ROOM.** Groza reads **1181 / 1163 / 4131**
against the room's 1180.53 / 1162.98 / 4130.04 (its ceil), with crit 20 % / 120 %, mobility 6, stability reduction
60 %. The `StatMap` log for the same battle shows `helix=131 love=77 pattern=231 weapon=31` and
`%ATK=170 %HP=270 %DEF=170` — every term the reconciled one. **The combat-stats blocker is closed for a fully-equipped
level-60 doll.**

```
Initial 539/1981/553  +  weapon 31  +  helix 131/349/97  +  love 77/306/113  +  pattern 231/616/231
  = 1009 / 3252 / 994   x (1 + 17/27/17 %)   = 1180.53 / 4130.04 / 1162.98   ->  1181 / 4131 / 1163
```

Remaining scope: base-block and pattern anchors exist for **one doll only** — others still use `level-1 × curve`,
~25 % low on Attack at 60. Dispatch stays excluded by instruction.

**Latest (P400) — THE HELIX INDEX BUG, found from the log and fixed.** A `StatMap` log line now prints the `f22` actually
sent; in a live battle the card read **1367 / 1378 / 4165** while the log showed `helix=290 %HP=320` — both impossible
under the table sums of 131 and 270. Cause: `HelixBonuses` keyed each node's `PropertyData` row with `PointId % 1000`,
the index **within its group** (1..3), not the node's place in the tree. Tree `1005` has eight nodes with index 1 and
three each with 2 and 3, so eight collapsed onto row `8100501` and three each onto `8100502`/`8100503` — Pow 290 not
131, MaxHpPercent 150 not 100, and rows `8100504`–`06` never reached. The buggy mapping reproduces the log's numbers
exactly. Fixed to the node's **ordinal** sorted by point id — the same ordering `DollTalentMask` uses. Card →
**1181 / 4131 / 1163**, %HP → 270.

**Latest (P398) — THE CHAIN CLOSES.** The Unit Information panel shows 539 / 1981 / 553 is Groza's **base stat block**,
not a derived value. All **1,572 tables** were scanned: no row contains that triple, and no row contains the pattern's
231 with 616 — **both are client-computed**. They are now recorded as per-doll data in
`NTRSimulator.GameServer/Services/GunBaseStats.cs` (anchor + pattern) and added to the map:

- ATK (539 + 470) × 1.17 = **1181**
- HP (1981 + 1271) × 1.27 = **4131**
- DEF (553 + 441) × 1.17 = **1163**

against the panel's 1180.53 / 4130.04 / 1162.98 — **exact to the ceil**, which is what the client's header row prints.
Limitation: anchored for **one** doll; every other doll still falls back to `level-1 × curve` (~25 % low on ATK at 60).
Dispatch remains excluded by instruction.

**Latest (P396) — THE MODEL IS FULLY RECONCILED.** Read the panel as the formula's **output**: Initial (the "Basic
Doll" line, used **raw**) + Flat (weapon + helix + affinity + pattern, raw) × (1 + 17/27/17 %):

- ATK: (539 + 470) × 1.17 = **1180.53** ✓
- HP: (1981 + 1271) × 1.27 = **4130.04** ✓
- DEF: (553 + 441) × 1.17 = **1162.98** ✓

Three for three, no residual. The helix line is **flat + its % share** (131 + 12 % of 1009 = 252.08; DEF 97 + 12 % of
994 = 216.28; HP 349 + 22 % of 3252 = 1064.44), and Covenant's 50.45 / 162.60 / 49.70 is 5 % of the pre-% sum.
**P395's covenant divisor is retracted** — the 5 % was always inside Σ — and removed from the code. Single remaining
error: our Initial is **431** (62 × 6.95), the game's is **539**; the Initial is not `base × levelCurve`.

**Latest (P395): Covenant is a percentage, not a flat.** Each panel total divided by its own multiplier gives a
pre-% sum (1009.00 / 3252.00 / 994.00), and the Covenant line is **exactly 0.0500** of it on all three stats — so it
is self-referential and divides out (`/ (1 − 0.05)`) rather than adding a 5 % line. Card → **826 / 3143 / 842**. This
also exposes the last gap: the pre-% sums need ~339 more ATK and ~901 more HP than our flats supply, both **larger**
than the pattern's displayed 231/616 — so the pattern line is displayed after the multiplier too, like the helix.
That per-line display scaling is the final unknown.

**Latest (P394): affinity projected and exact.** `LovePropertyGroupData[GunId]` row ids are themselves `PropertyData`
ids (`6551<gunId><tier>`); Groza's four tiers sum to **77 Pow / 306 MaxHp / 113 Armor** — precisely her panel's
"Affinity" line, no scale applied. Note the tier count is **per doll** (4 rows), not the affinity level (9), so love 9
and love 4 pay the same. **Dispatch is excluded by instruction** — not implemented here, so it must not contribute.
Card → **784 / 2986 / 800**. Remaining: the covenant flat and the remolding pattern.

**Latest (P393): the percentages are sourced and exact — 17 % / 17 % / 27 %.** The operator's in-game Boost panels
decompose to `Neural Helix 12 % + Covenant 5 %` on Attack and Defense, `Neural Helix 22 % + Covenant 5 %` on Health.
The helix's own node rows already carry the extra +10 % MaxHp, and `PercentBaseline = 50` is the Covenant line — so a
single new constant, `HelixGlobalPercent = 120`, reproduces all three totals exactly. Card → **694 / 2598 / 667**.
The percentage half of the model is now exact; only the flats (affinity, remolding pattern, dispatch) remain.

**Latest (P392): the stat map is multiplicative** — `ceil((base × curve + flats) × (1 + Σ%))`, per the operator. A
contribution's percentage comes from **every** system, not only its own — which is why 131 of helix flat prints as
252.08 and 430.9 of Basic Doll prints as 539. Solving the panel gives **99.1 % / 102.0 % / 104.2 %** for ATK/HP/DEF,
one consistent ≈2.0× that the additive reading never produced. The missing ~90 % must come from affinity, covenant,
pattern, weapon sub-stats and dispatch as **percentages**, not flats — which is why adding flats one at a time never
converged. Card now ≈ **623 / 2352 / 599**.

**Latest (P391): helix flats are projected.** Tree id is `SquadTalentGunData.SquadTalentTreeId` — Groza's is `1005`,
**not** her GunId — and each stat node owns `PropertyData[8000000 + treeId × 100 + nodeIndex]`, six per tree. Her six
nodes sum to **131 Pow / 349 MaxHp / 97 Armor / +10 % MaxHp** and now ride in `f22`, so the card should read
**≈ 593 / 2045 / 570**. The panel's helix line for those same nodes is 252 / 1064 / 216 — ratios 1.92 / 3.05 / 2.23,
i.e. the client scales **per stat**, and that scale is the next thing to identify.

**Latest (P390): the level curve is wired.** `LevelFactor()` in `StageHandler.cs` reads `PropertyData[100000 + level]`
and `BuildStatMap` scales attrs 1/2/4 with it — Groza's battle card should now read **≈ 462 / 1696 / 473** instead of
276 / 964 / 269. Build 0 errors, server on 7001, client relaunched; **the card has not been re-read in game yet.** The
≈1.17 residual is deliberately not baked in — it would double-count the helix once that term is projected.

**Latest (P389): the level curve was in our own tables.** `GunLevelExpData` (60 rows) carries a `PropertyId` =
`100000 + level`, and that `PropertyData` row holds the multiplier **per-mille in `f2`/`f3`/`f5` only** — Pow, MaxHp
and ShieldArmor — running **1000 at level 1 → 6950 at level 60**. `LevelPropertyData` never references the family, so
searching by table name never found it. Our old curve (3.95× at level 60) is wrong by 3×; the table says **6.95×**,
on the same three attributes the old code scaled. Residual on "Basic Doll" is 1.25× (ATK) and 1.17× (HP/DEF), and
1.17 is within 0.5 % of the helix's `1.12 × 1.05` — i.e. the panel line is probably post-percentage. Detail: audit
P389; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P388): the stat model, from the operator's DPS simulator.** `C:\Personal Programs\Girls Frontline 2
Simulation` (read-only) implements the same game's stats and validates them in game: `finalStat = ceil((base + flat)
× (1 + pct))` at **one** final-stat point, a **flat bucket per source** (weapon, dispatch, remolder, neural helix,
affinity, attachments, cooking), and the percentage applied **per source** — including the universal helix
`NEURAL_HELIX_GLOBAL_PCT = 0.12` and per-doll `atkPct/hpPct 5 %`, which must never be folded into the total. "Basic
Doll" there is per-doll level-N data (Vector 748/1819/569 at 60); the simulator does **not** model the growth curve,
so that remains our single unknown. **Target for Groza's `f22` 1/2/4: 1181 / 4131 / 1163** (we send 276 / 964 / 269).
Detail: audit P388; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P387): retraction of P386, and the real stat model.** The operator's `View Details` panel decomposes each
stat **additively** — Basic Doll + Weapon + Neural Helix + Affinity + Covenant + Remolding Pattern — and sums
exactly (Attack 539 + 31 + 252.08 + 77 + 50.45 + 231 = 1180.53). That shows P386's table row (2726 / 745 / 8284) is
**some other entity's block**, so P386 is **reverted**. What we now know for certain: "Basic Doll" is 539 / 553 /
1981 for a level-60 Groza — **≈ 8.1×** her level-1 row (62 / 68 / 244), where the emulator assumes 3.95× — and the
five system terms are **absent from `f22` entirely**. Next: one `View Details` panel on a **level-1** doll pins the
growth curve. Detail: audit P387; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P386, REVERTED): the per-level stat ladder exists — the invented curve is gone.** `PropertyData` carries a full
per-doll, per-level row for all 60 levels, reached through `GunPresetGroupPropertyByGroupIdData` (74 groups):
`PropertyData[group × 1000 + level]`. Groza's level-60 row `101710060` is Pow **2726** / MaxHp **8284** /
ShieldArmor **745** / CritMult **1400**, where the map had been sending 276 / 964 / 269 / 1200 — her level-1 row
multiplied by an invented `1 + 0.05 × (level − 1)` from a 2.7 client. P214 had concluded no per-level rows existed.
**Expected card now: Attack ≈ 2757, HP 8284, Defence 745, Critical Damage 140.0 %.** Residual: the captured retail
dolls still sit 1.6–1.9× above their own per-level row — a class/grade/gear term, untouched. Detail: audit P386;
[`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P385): the card prints the attribute, it does not apply the percentage.** With `29:50 30:50 33:50`
provably in the payload, Groza's card still printed Attack 276 / HP 964 / Defence 269 — attrs `1/2/4` verbatim. So
P383's game-code change is **inert on the card**, and the same `level × 5` arithmetic only worked for crit damage
because it landed on attr 10, which the card does print. Combat Effectiveness moves with the doll record
(7455 with the key, 6947 without) while the card does not — two different sources. **Consequence: to move
Attack/HP/Defence the final numbers must be written into `1/2/4`**, which makes the flat scale the whole remaining
gap. Detail: audit P385; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P384): the stat formula, from the operator.** `ATK/HP/DEF = (Initial + Flat) × (1 + %)`, rounded up —
which maps straight onto P383's ids: Initial `1/2/4`, Flat `225/226/227`, % `29/30/33`. So `f22` carries
**components** and the panel computes; "the panel prints the map verbatim" was wrong and is corrected in the hub
page. Two gaps fall out of the captured data: the flat scale steps from 5.5–7.1× `PropertyData` at level ≤20 to
**42–47×** at level 60 (the `GunClass` ladder is the candidate), and `%ATK` is **gear-derived** — retail level-60
dolls carry 79–96 % against our 5 % baseline, so the baseline describes an unequipped doll only. Detail: audit
P384; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**Latest (P383): every `f22` attribute has a name.** `tools/ClientInspect` gained `--consts`, which prints a
type's literal fields, and the client's `ProtoObject.Property` enum (127 ids) came out of metadata in one
command — so `29/30/33` are `PowPercent` / `MaxHpPercent` / `ShieldArmorPercent`, `87–91` is elemental mastery,
and the "one family per doll" block (`201–224`) is the doll's **class** block, not elements. `29/30/33` are now
sent with their measured baseline of 50 (5.0 %), plus the key's rows. The open question this answers in game:
**does the panel apply percentages, or print the flat stats alone?** Detail: audit P383;
[`Combat-and-deployment.md`](Combat-and-deployment.md) §4.2.

**Latest (P382): the key's stats now ride in `f22`.** Sending the key in `f30.f8` was necessary but not
sufficient — with it present the battle panel still printed **120.0 %** crit damage while the refitting room
showed **125.0 %**, because the room computes its own numbers and the **battle prints `f22` verbatim**. A key's
`Guns.KeyStates` word is three 16-bit rows of `attributeId << 8 | level` (`0x1D0A0A0A1E0A` = attr 30/10/29,
level 10 each), each level worth 0.5 %, so Groza's level-10 Critical Damage row is `+50` → `1250`. Applied for
crit rate (9) and crit damage (10); attrs 29/30 are that key's other two rows and are **not** in `StatFields`,
so they stay unapplied. **Verified in game 2026-11-02: the panel prints 125.0 % with `f22 = 1250` on the wire**
and Crit Rate unchanged at 20.0 %. Detail: audit P382; [`Combat-and-deployment.md`](Combat-and-deployment.md) §6.

**What P380 measured, in one line each:** `f30` carries `f5`=36 and `f10`=`ef028f02` as constants on 11/11
retail units; four `f9` attachment slots exist only from 3.0; `f62` = `f30.f11.f1` in 17/17 and is a
per-doll score nobody has a formula for; `f3` is the deploy point's coordinates from
`StageConfigData.GunBirthPoints`; and retail's `f22` is 26–27 entries whose Pow/MaxHp/ShieldArmor are 5–7×
the doll's `PropertyData` row — **no row in 150,483 `PropertyData` rows carries those triples**, no
`GunPresetData` row resolves to them, and the per-level family `1101<level>` is not them either.

**Do not widen `StatFields` to 27 by filling constants.** The 12 constant-looking ids
(`29/30/33` = 50, `87–91`/`301` = 300) are observed, not understood; they were deliberately left out.

> **Correction, same day (P380 §7).** The first build of this phase stopped the dolls deploying. The unit's
> `f3` position was sliced from one character too early and went out as `:(0.0, 90.0, 0.0)` (17 B where retail
> sends 16). The client **accepted** the message — one request, one reply, **no retries, no exception** — and
> placed nothing. That is a **third rejection mode**: parse failure retries, an unresolved instance reference
> hangs, and this one is silent. Only a **value-level** diff of our own `StageInto raw:` hex against a fixture
> catches it, so run one for every change in this path. Fixed, plus a guard that refuses a coordinate which
> does not start with `(` and end with `)`.

## Resume here — 2026-11-02 (P380, combat blocker 1)

**Read order for this workstream:** this block → [`Combat-and-deployment.md`](Combat-and-deployment.md) →
audit P380 (`docs/audit/06-phases-241-332.md:7927`). The combat page supersedes every older statement about
the battle path and lists them in its §12; do not re-derive from P162–P176 or from the handoff's older
resume blocks.

**Next action: blocker 2 — wire the per-doll systems into the camp unit.** The slots exist now:
`f30.f6` ×6 fixed-key slots, `f30.f8` universal/common keys as `{keyId, dollId}`, `f30.f9` ×4 attachment
slots (each mirrored into `f11.f8`). The account data is already in the database (`Guns`, `WeaponMods`), so
this is a projection job in `StageHandler.BuildRecordTail`, not a decode.

**The one thing not to do:** do not pad `f22` with the 12 constant-looking attribute ids to reach retail's
26–27 entries. They are observed (`29/30/33` = 50, `87–91`/`301` = 300 on 11/11 units), not understood, and
inventing semantics for them is the failure mode this project keeps paying for.

**Verification loop for any change in this path:**

```
# 1. stop the server ONLY — it is what locks bin/Debug/net8.0
powershell -NoProfile -Command "Get-Process NTRSimulator -EA SilentlyContinue | Select Id,Path"
# 2. build
dotnet build NTRSimulator.sln
# 3. start the server, wait ~16 s, then confirm the listeners and zero errors
scripts\run-server-global-3.0.cmd
# 4. the client is launched by the agent; a battle still has to be started by hand
scripts\launch-client.cmd
# 5. after one battle, diff our record against retail's fixture
grep 'StageInto raw:' <server log>        # then decode both with tools/gf2cap
```

> **Never kill a process by image name on this host.** The Steam retail client
> (`C:\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe`) and our standalone client
> (`F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium.exe`) share the name `GF2_Exilium`.
> `taskkill /IM GF2_Exilium.exe` or `Stop-Process -Name GF2_Exilium` kills **both**, including someone's
> retail session. Always resolve by path first and kill by **PID**:
> `Get-Process NTRSimulator,GF2_Exilium,launcher | Select Id,ProcessName,Path`, then
> `Stop-Process -Id <ours>`. The launcher itself is safe — it is hardcoded to the standalone path and
> rejects any `steamapps` path (`launcher/src/main.rs:28,36`) — but the *watchdog* restarts it whenever the
> **standalone** client is running, so a killed standalone client comes back within ~1 s. Since P478 the
> watchdog matches the executable **path**, not the image name, so the Steam client no longer triggers it.

## PREVIOUS WORKSTREAM — Growth Data flowers + universal key evolution (2026-11-02, P378/P377 verified in game)

**Latest: P378 — the flowers are real now.** A live retail capture (430 entries → 375 variants) replaced the synthetic
set; the tile number is an **attribute stat total**, not a rarity (`ItemData.f9` and `PluginData.f5` both falsified);
`FlowerStar = 4` ships 80 variants × 8 = 640, confirmed in game. Detail: [`remoulding.md`](remoulding.md) §3, capture
`tools/captures/steam3.0-5388-growth-data.pcap`, phase audit P378.

## Universal key evolution (2026-11-02, P377: verified in game, survives a relog)

**Latest: P377.** The Common Key evolve page works end to end. Detail: [`key-evolution.md`](key-evolution.md); phase:
audit P377. Superseded workstream below is P376 (Remoulding Pattern), still current for that room.

| piece | detail |
|---|---|
| message | `CS_PublicTalentItemLevelUp` **11191 → 11192** — one message, three actions: `LEVELUP` (0, default when `type` is absent), `RESET` (1), `Type_CHOOSE` (2, also used by **Unlock Array**) |
| the payload | in practice only `{ id, type?, locked }` — a Build click sends **no `level` field at all** |
| `locked` | **the whole row state, computed by the client**: three 16-bit words, one per row, each `statBase + level` — row 1 static `0x1E06`, row 2 Critical Damage `0x0A01 + level`, row 3 Crit Rate `0x0901 + level` |
| the rule | **store and echo, never parse.** While the page was unanswered, two different array picks sent the identical word; once answered, every word moved exactly as the screen did |
| storage | `Guns.KeyStates` — `Dictionary<ulong, ulong>`, `jsonb`, migration `20261102092614_AddGunKeyStates`; **reassign** the dictionary, never mutate it |
| read path | `PublicTalentHandler.Build` publishes the word on each `PublicSkillItem.locked` (it was a hard-coded `0`, which is why rows 2-3 always read "Unknown") |
| charging | **none, by decision** — resources are infinite here. Item `228` Universal Chain Key sits at 999 999 999 and is row 285 of the starter snapshot (`reset-starter.ps1` now expects 25 items) |
| open | the array pool is not reproduced server-side; `TalentKeyCopyableCostCsData` (55 rows) is unread; `Type_RESET` has never been seen |

## SUPERSEDED WORKSTREAM — Remoulding Pattern (2026-11-02, P376: verified in game + retail capture)

**Latest: P376.** The pattern screen is real and responsive. Detail: [`remoulding.md`](remoulding.md); phase: audit P376.

| piece | detail |
|---|---|
| the gate | **`Gun.f55 grass_group`** — absent, the panel prints `HintData[398052]`'s static "Unlocks after reaching Level 55". `idx` is the **pattern level**, not the doll's; `17002` (system unlock) and the doll's level were both already satisfied |
| state | `Guns.RemouldIdx` 60 / `RemouldCoreLevel` 19 / `RemouldPluginUids[6]` (migration `20261102071548_AddGunRemoulding`), override marked in source |
| slots | `slot` is **1…6 on the wire**; the repeated uid list is positional while filled and **omitted when the ring is empty** (six zeros read as "no data") |
| inventory | 41 captured Growth Data instances with their per-instance rolled ids (`RemouldingDefaults.Inventory`) — a definition id in `ACEIFDEGLMH` renders as **corrupt** |
| messages | `11162/11163` list, `11164/11165` single, `11181/11182` batch (empty = Remove All), `11158/11159` Max Level (uncharged) |
| repaint | **echo only** — retail sends nothing after the reply; our extra roster/doll/list pushes re-rendered from cached data and made only the first action look right |
| tutorial | group **9201** recorded and listed, so the page stops re-offering it |

**Retail capture promoted:** `tools/captures/steam3.0-5388-remoulding.pcap` (12 messages, 8 ids, 100 %, 0 drops).

**Correction, same day:** the roster push P376 added after `SC_GunClassUpdate`/`SC_GunLevelUp` made doll **expansion**
revert (20/20 → animation → 20/20, refused clicks until the room was re-entered). Both pushes are removed; the rule is
now "a state reply is the whole repaint". Record: audit P376 §6 and [`doll-levelling.md`](doll-levelling.md).

**Still open:** `11160` core belong, `11167` decompose, `11169`/`11173` locks, `11171` lock plan (placeholder), `11175/11177/11179`, `11197` transform — each a spinner; and the Growth Data **cost** of a level is unwired (`11158` carries no price).

## CONTINUE HERE — 2026-11-02 (P375: the Covenant works)

**Latest: P375.** Every doll is covenanted with the player at creation and on every login, next to the level-9 cap. The
panel's two requirements are satisfied (Covenant Ring `300001`, granted once per account; Affinity 9/5), the 5 %
endowment is applied, and the ring renders on the doll's hand. Detail: [`affinity.md`](affinity.md) §6; phase: audit P375.

| piece | detail |
|---|---|
| message | `CS_LoveVow` 21806 → `SC_LoveVow { gun_id, int64 PCPEAMOJPCF }` — `LoveHandler`, idempotent, roster push |
| doll state | `Gun.love.f4` (`APPPIAJDHLD`) flag + `f5` (`PCPEAMOJPCF`) date; `Guns.IsCovenanted` / `CovenantTime`, migration `20261102054253_AddGunCovenant` |
| the date | `StaticConfig.ServerTimeUnix` (the advertised clock), never `UtcNow` |
| in game | Groza: 62.00 + 167.12 + **77.00 Affinity** + 31.00 + 13.54 + **15.05 Covenant** = **365.71**; hand ring renders |

**Open on this path:** the 5 % base is a client formula (`15.05` = 5 % of `301.0`, not of the 350.66 subtotal). Direct
upgrade (21808/9), event gifts (21803/4), reward claims (29050/29052) and `SC_LoveLevelUpdate` (21805) stay unimplemented.

> **Battle is in scope now, one blocker at a time (P380).** The subsystem deferral is over — combat is the current
> workstream and its hub is [`Combat-and-deployment.md`](Combat-and-deployment.md). What remains deliberately
> unwired is the five per-doll systems (helix, keys, attachments, affinity, covenant), which is blocker 2.
> **Corrected in P380:** `BuildStatMap` does *not* use `GunData.f40 → PropertyData` alone — it also applies the
> level curve to three attributes and adds the equipped weapon's attack (`StageHandler.cs:309-332`). Those five
> systems are what make the refitting room disagree with a battle.

## CONTINUE HERE — 2026-11-02 (P374: gifts, rewards and the Affinity Key work)

**Latest: P374.** The dorm's affinity chain is implemented end to end and verified in game. Subsystem page:
[`affinity.md`](affinity.md); phase chapter: audit P374.

**The messages:** `CS_LoveSendGift` (21801 → 21802) was unhandled — that is what made the Gift button spin.
`CS_GunLoveTalentSkillItemBelong` (11193 → 11194) is the **affinity ring's own** install message, separate from the
Common ring's 11141 and the Fixed ring's 11139. The account key list is `SC_PublicTalentSkillItems` (11138).

**The numbers are the client's tables, not constants:** `LoveGiftData` (100 exp for a quality-5 gift), `LoveLevelData`
(cumulative **840 · 2 800 · 6 720 · 12 600 · 13 300 · 14 700 · 17 500 · 41 500**, cap 9), `LoveLevelData.f7` (the per-level
item bundle), `LovePropertyGroupByGunIdData → PropertyData` (stats: Attack f2, Health f3, Defense f5 — the refitting
room derives them; the server never sends a stat vector), `TalentKeyData` type 4 (the Affinity Key, `910000 + dollId`).

**NTR override, deliberate:** every doll is created at **level 9** (`LoveExp = 41 500`) and reconciled at login —
`Services/AffinityDefaults.cs`, marked in-source. Retail starts at level 1.

**Field facts, measured:** `SC_LoveSendGift.JLHFICPMAEI` is the **level** (sending exp there painted a `090` badge);
`JKGBIKEDACK` is the exp total; `LoveExp` is **cumulative** and the panel prints `exp − need(level−1)` over
`need(level) − need(level−1)`, so a level's bar starts at its floor; `Gun.f59/f60` (`INKGHGACOKA`/`HMKBFECHGJD`) are the
affinity ring's id/uid — hardcoded to `[0]` before P374, which is why an installed key painted nothing.

**Schema:** `Guns.LoveTalentSkillItem` (`bigint`) + `LoveTalentSkillItemUid` (`numeric(20,0)`), migration
`20261102050532_AddGunLoveTalentSkillItem`; backup + restore proof in `artifacts/backups/pre-affinity-key.dump` (ignored).

**Not modelled:** Covenant (`CS_LoveVow` 21806/7), direct upgrade (21808/9), event gifts (21803/4) and the reward-claim
messages (29050/29052); `SC_LoveLevelUpdate` (21805) is never sent; the bar at level 9 has not been read back; and the
affinity **battle** stats are not in the camp unit's f22 map.

## CONTINUE HERE — 2026-11-01 (P373: the pose gate is CLOSED)

**Latest: P373.** The dorm has no behavioural gate left. The operator confirms **every pose on every doll is unlocked**
— on an account whose nine dolls are all **level 1** (`Guns`: `Level 1`, `GunClass 1`, `LoveLevel 1`, read-only SQL).
So the printed "Doll reaches level 20" was the hint for an absent id, never a comparison: presence in `SC_CountSection`
type `Achievement` → `rewards` is the whole condition, exactly as P238 measured on a Helix node.

**Wire evidence, same session** (live server log; the scratch path is pruned, but every number here is re-derivable from
any login): the login `SC_CountSection` arrives as six sections; the `Achievement` one carries **84 keys** — **9/9** dorm
ids, **18/18** pose condition ids (`DormFormationData.f14` for the nine owned dolls), 56 Helix ids and the `398052` hint
(the only `true`). `DormFormationData`: 48 pose rows across those dolls, **27** gated, 18 distinct ids. `SC_DormInfo`
213 B, `EnterDorm` 9/9 answered, 0 `Handler … failed`.

**What this closes, and what not to retry:** the counter family stays display data (`player-counters.md` §5.7); P237's
"the populated `SC_DormInfo` may unlock the poses" is closed by absence; P370's proposed empty-`SC_DormInfo` A/B is
**moot**, because the populated reply has been live all along. **No code changed in P373 — documents only.**

**Still open on the dorm, all non-gate:** displayed doll has no persistence (11628 unimplemented, client never sends it),
a dorm outfit change is an echo (11620), room skins are a five-entry literal + `273` fallback, affinity is display-only,
`CS_DormGetCharacterReward` (11624) has no handler, and `DormGeneralData` (31 dolls) is not consulted.

**Documentation defects fixed in this pass:** `docs/dorm.md` §12's `ntrtables` example passed a table **name** (the tool
takes a file path — verified failing); `docs/README.md` and `docs/audit/README.md` disagreed on the `06` era's range and
chapter count (now 241–373 / 125, recounted); eight `06`-era index line numbers had drifted by 4–8 lines and P372's by
one — **all** recomputed from the headings in code.

## CONTINUE HERE — 2026-11-01 (P371 + P372 verified in game)

**Latest: P372.** Opening **Change Outfit** showed every costume padlocked — not a dorm regression. `CS_Index` made
`IndexHandler.HandleIndex` throw `Key already exists in map` at `IndexHandler.cs:653` (`Indices[21].Details.Add(...)` on a
duplicate attachment definition), which killed the **entire** index reply, so the client thought the account owned
nothing. Fixed: every index loop is now `map[key] = true` (types 21, 60, 61 were still `Add`). Wire: `SC_Index` 9,214 B,
177 costumes, 338 accessories, 143 attachment definitions, 0 handler failures.

**P371 put the dorm models back.** `SC_DormInfo` had carried each doll's **battle** costume; a combat suit
(`ClothesData.Type == 1`) has no dormitory idle timeline, so the client logged `Timeline Model: , Clip:
c__Bedroom_0N_Idle` + `LoadAsset Failed: …/Player///Animations/c__Bedroom_0N_Idle.anim` and left the doll in its bind
pose. Groza, Nagant and Sabrina rendered only because their equipped outfits happened to be `Type 2` (casual).

**The fix (in tree, wire-verified 20:42).** `DormHandler` sends a casual outfit per doll — the equipped costume when it is
`Type 2`, else that doll's lowest-id `Type 2` row. All nine owned dolls now go out as `Type 2`
(`1008→1100804, 1025→1102501, 1043→1104301, 1060→1106001, 1073→1107301, 1078→1107801`, the other three unchanged).

**Needs the operator:** nothing on these two — both confirmed below.

**Confirmed in game (operator, 2026-11-01):** every dorm model is back and animating, and every costume in the refitting
room is unlocked and selectable. The client's own log for the confirming session (`log_20261101205116.bin_c*`) carries
**0** empty-model timeline lines and **0** failed player-asset loads, with `GrozaSR0105`, `TololoSSR0101`, `FayeSSR0101`,
`PhaetusaSSR0101`, `SextansSSR0101`, `FaelynnSSR0101` and `SabrinaSSR0101` all resolving.

**Still the first non-visual question:** the pose list (`dorm.md` §5). Its unlock ids are in the login `SC_CountSection`;
no in-game read since P365.

Also on record: **affinity is display-only** — `Guns.LoveLevel` is written once at creation and never raised, and no
message in this build carries a gift/dialogue/reward. Do not build affinity from UI strings.

## CONTINUE HERE — 2026-11-01 (P369: calibration moves all four stats on a muzzle — verified in game)

**Full record: audit `06-phases-241-332.md` P369.** Verified on the wire and in game.

**Cause.** `AttachmentCalibration.Roll` drew a fixed **three** values and `PackSuit` wrote three 16-bit words, while a
slot-54 muzzle carries **four** attributes in `locked`. The client multiplies base word *i* by vector word *i*, so the
fourth stat never moved. `AddPoints` (Extreme Calibration) also dropped the fourth word when it repacked.

**Why positional, not family-typed:** retail's captured bipod is a three-attribute definition
(`WeaponModData.f15 = 53`; base `0x1D26_0115_092D` = Attack Boost 45 / Attack 21 / Crit Rate 38) and its two vectors are
`[700, 900, 700]` and `[200, 1700, 800]` — three multipliers, fourth word zero, base roll unchanged. The account holds
**171** four-word attachments; before this phase **none** had a fourth multiplier.

**Fix.** `PackSuit` takes four words; `Roll(tables, stc, baseRoll)` draws one value per populated word, in the same
slots; `AddPoints` carries and steps word 3; `MaxVector` fills four; `WeaponHandler` accepts key 3 on the Extreme screen.

**Verified on the wire:** probe on attachment **716** (`stc 40114453`, slot 54, base `[30:33, 4:9, 10:26, 1:19]`) →
suit `[1200, 1300, 1300, 1700]`, persisted, then reverted; a three-attribute probe on **720** → `[2000, 1100, 1200, 0]`,
also reverted. Build 0 errors / 79 warnings, server gate `200`, 0 `[ERR]`/`[FTL]`, client relaunched.

**Confirmed in game (operator, 2026-11-01):** on a four-stat muzzle (713, `stc 20223453`) Calibrate gave
`[1200, 1400, 1800, 2000]`, Restore `[1000, 1700, 1500, 1100]`, a second Calibrate `[1300, 1200, 1500, 1400]`; Extreme
Calibration then sent `{3:12, 0:10, 1:9, 2:7}` and produced `[2000, 2000, 2000, 2000]` — the four-row Extreme screen is
real, not inferred. Four-word attachments holding a fourth multiplier went **0 → 1**. Attachments calibrated under the
old three-word vector keep that vector until they are recalibrated.

## CONTINUE HERE — 2026-11-01 (P368: Extreme Calibration works — verified in game)

**Full record: audit `06-phases-241-332.md` P368.** The chip-bought upgrade on the calibration screen applies what its
preview promises; the operator confirmed it in game.

**The button is not 12702.** Extreme Calibration is `CS_WeaponModAdvanceEnhance` (**11058** → 11059 `{ mod }`), declared
on **`WeaponHandlerBase`** — the row the inventory had as MISSING. 12700/12702/12704 are the state read and the ordinary
dialog's confirm/select; a speculative "extreme" branch on 12702 (offering `MaxVector()` candidates) was written, proven
wrong by the click and **deleted**.

**Payload is stat key → chips:** `{ id, NOADAJNECCF: {2: 6, 1: 5, 0: 3} }`, key = the word index, and the panel prints
the words bottom-up (word 2 is the top row).

**Two bars, two stores.** `locked` (f3, served from `WeaponMods.Uid`) is the **base roll** — four words of
`attr << 8 | value`; `suit` (f7) is the multiplier. The tick under each bar is the attribute's **max roll** from the
census (`AttachmentRolls.RangeOf`). Rule: the base of every paid row goes **to the line**, the multiplier takes
**+10 points per chip**, capped at 200 %. Stepping the base by a fraction of its range is what produced 23 / 3.7 instead
of 24 / 3.8 — the preview's green bar always ends on the line, at any chip count.

**Not done, stated plainly:** nothing is charged (11058 carries no item ids — the chip stack is unidentified, the feed
prices 50 000 credits + one chip each); "cannot be calibrated normally after extreme" is not enforced; a partial chip
spend also jumps to the line, which matches the preview but may not match retail.

## CONTINUE HERE — 2026-11-01 (P367: attachment calibration works — verified in game)

**Full record: audit `06-phases-241-332.md` P367.** Calibrate, Confirm and Restore all answer; the operator confirmed
the flow in game.

**Three messages, three bases.** Calibrate is `CS_GunWeaponModPolarization` (11073 → 11074); Confirm is
`CS_GunWeaponModContinuouslyPolarization` (12702 → 12703); Restore is `CS_WeaponModPolarityRollBack` (11077 → 11078,
**0 bytes**). Restore is declared on **`WeaponHandlerBase`** (`WeaponHandler`), the other two on `GunWeaponHandlerBase` —
a `CS0115` from the compiler is the tell that the override belongs in another class.

**The roll.** `Services/AttachmentCalibration` draws three affix values and packs them with
`AttachmentRolls.PackSuit` (crit | attack<<16 | boost<<32, `base × (1 + pct)`). Charging uses the crystal map the client
sends, validates before subtracting, and **every** path answers — silence is the spinner.

**The undo needs server memory.** `WeaponMods.PreviousSuit` (migration `20261101095709_AddWeaponModPreviousSuit`) keeps
the pre-calibration vector; Restore copies it back, Confirm clears it.

**Deliberate deviation, confirmed in game:** the draw is uniform over **100 %–200 %**
(`AttachmentCalibration.MinPercent/MaxPercent`), not retail's weighted 10 %–200 % ladder — the operator's call, so every
calibration is an upgrade, and they signed off on the result in game. Restoring parity means deleting `DrawWithinRange`
and drawing from `PolarityValue` weights again.

**Not verified:** `GENGCMEPHFM` in 12703 (the accepted vector) — no committed capture carries 12702/12703.

## CONTINUE HERE — 2026-11-01 (P366: the Common Key node is FIXED — verified in game)

**Full record: audit `06-phases-241-332.md` P366.** The `#-02` Common Key column now works: gold ring, *Claimed* badge,
key in the Key Regulation belt, effect applied — on any doll whose spine is complete.

**What decides it.** Field **47 `is_all_talnet_unlock`** paints a claimed key node. The mask bit (`f51`) and the claim
flag (`f44`) alone paint nothing — measured one variable at a time on a completed doll. Retail sets `f47` only on
completed trees (1048 14/14 mask 16383, 1069 13/13 mask 8191) and on no partial doll.

**Two grants existed, and only one was known.** `TalentKeyClaims` set `f44` at login *and*
`ProtoExtensions.ToProtoGunCharacter` forced it again in the projection, which is why fixing the first left the column
reading "Claimed" on a freshly drawn doll. The projection override is gone; `f44` now comes from the entity.

**The rule** (`TalentKeyClaims.Apply`, idempotent, runs at login and after every node activation):

```
spine complete (every PointType 1/3 node active)?
  yes → activate the Common Key node (PointType 4) + f44 + f47
  no  → f44 = false, f47 = false   (no key in the belt, node stays locked)
```

`SC_PublicTalentSkillItems` lists a key only when `f44` is set, and `HandleGunTalentLvUp` pushes `SC_Guns` + the key
list when a claim fires, so the node and belt update without a relog.

**Deviation left, deliberately:** the client still refuses the *click* on that node (IL2CPP, Phases 258/259), so the
server performs the activation on the doll's behalf at the moment the spine completes. Wire state for a completed doll
is identical to retail's. Do not re-introduce the blanket grant, and do not set `f47` early — P225's shortcut.

**Verified mid-session (operator, 2026-11-01):** a freshly acquired doll can be walked through every Helix node in one
session — key claimed, node lit, no relog. That covers the push path (`PushRoster` + `PushKeyList`).

## CONTINUE HERE — 2026-11-01 (P365: a doll drawn mid-session is level 1 immediately — CLOSED, verified in game)

**Full record: audit `06-phases-241-332.md` P365 (§1–§5 the Helix, §6 the rail).** Verified in game by the operator: the
rail renders, and a fresh pull's `1-02` offers `Activate Node` without a relog.

**The unlock is a map, not a number.** A node is offered when its id exists in
`SC_CountSection.Counters[Type = Achievement].Rewards`; the red `Doll reaches level N` caption is the hint printed for an
**absent** id. Per doll that means her dorm id (`GunData.POBHEFFJGOP[0]`) plus her Helix condition ids
(`DollConditionCounters.ConditionsByDoll`).

**Defect.** Two per-doll messages were login-only, and a gacha draw pushed neither:

| message | built by | what it feeds |
|---|---|---|
| `SC_CountSection` (10833) | `DollUnlockSections.BuildAchievementSection` | every Helix gate, dorm unlocks |
| `SC_LobbyGetGunSetting` (29163) | `LobbyHandler.BuildGunSetting` | the refitting-room doll rail (one entry per doll with her `costume_id`) |

**Fix.** `GachaHandler.DrawStandardBanner` (single and ten pulls — one code path) pushes both in the reply, in the order
`SC_Guns → SC_LobbyGetGunSetting → SC_CountSection → SC_GunWeapons → SC_Items`. `PlayerCounterHandler` and `InventoryCommand`
now share `DollUnlockSections` instead of carrying their own copies.

**A stale rail is silent.** It does not error: the card binder throws `NullReferenceException` once per card per frame
(`%LOCALAPPDATA%Low/SunBorn/EXILIUM/Player.log`) and the rail renders as blank cards plus a `?`. That log is the fastest way
to tell "no data" from "wrong data" on any UI screen.

**Any future grant path** (mail, compensation, event reward) must push both messages — the rule is in the builder's
`<remarks>` and in the `gf2-exilium-server` skill's `references/talent-state.md` (outside this repository).

## CONTINUE HERE — 2026-11-01 (P363: Target Study — all four categories now award attachments)

**Full record: audit `06-phases-241-332.md` P363 (index row 363).** Verified on the wire at the time; the operator had not
yet cleared a mission in game on that build — **since then clears have been exercised**, and P466's 128-attachment audit
came from a fresh Target Study clear after the starter reset.

**Cause.** `Data/target-study-pools.json` held only `27101–27108` (AR & SG). `TargetStudyPools.Roll` returns 0 for a stage with
no pool and the builder breaks on 0, so the other 24 missions ran, recorded the clear, granted the ordinary item and dropped
**no attachments** — silently.

**Fix (data + a tool, no code path change).** `scripts/make-target-study-pools.py` (new) derives every stage from
`StageData.f18` → `DropPackageData` entries → `WeaponModData` rows with `f15` **and** tier 5, and refuses unless it reproduces
the committed AR & SG stages. The JSON now holds **32 stages / 1,176 attachment entries**: AR & SG 42 per stage, SMG & MG 48,
RF & BLD 39, HG 18. The eight AR & SG stages are byte-identical (the generator asserted it before writing).

**Verified through the wire** (`CS_Raid`, no combat): `TargetStudyPools: 32 stage pool(s) loaded`; stages `27201`, `27301`,
`27401` each returned a 224 B `SC_Raid` with 16 `relate`-linked attachments + the ordinary item and 16 × `SC_NewGunWeaponMod`.
Build 0 errors / 81 warnings, gate `200`, 0 `[ERR]`/`[FTL]`.

**Confirmed in game by the operator, 2026-11-01:** Target Study and the Lock Plan are fully functional across all four
categories — "working as intended until proven otherwise". The phase is closed; the two findings below are behaviour changes,
not defects, and neither blocks play.

**Two open findings from this phase, both deliberate deferrals:**
1. The **ordinary item is hardcoded** to `300003` and `TargetStudyPools.RollItems` is never called. Retail rolls `300003`
   ~45 % and `300064` ~9 % per clear. Changing it alters rewards, so it waits for the operator's go-ahead (doc §8.10).
2. **The tier-4 half of every package is unused** (slot 43/44, `f3 = 4`): the pool has only ever held tier 5. Needs one retail
   clear showing a slot-43 attachment before the filter is widened (doc §8.11).

## CONTINUE HERE — 2026-10-31 (P362: Lock Plan catalogue **FIXED** — login must not send `11062`)

**Full record: audit `06-phases-241-332.md` P362 (index row 362). Verified in game by the operator.**

**Cause.** `LoginHandler.PushAttachmentStash` sent one `SC_NewGunWeaponMod` (11062) per owned attachment before the list
(inherited from P333). The Lock Plan catalog is built from what the client was **enrolled** with, so with attachments the
catalog collapsed to those powers; with an empty bag nothing was enrolled and it painted all 17 cards. Retail's login sends
**22 × 11061 and 0 × 11062** (`steam9`, `steam6`).

**Fix.** The list only, twice, at both call sites; real acquisitions still enrol in `TargetStudyDropBuilder` at the stage
result. Login now logs `Login: pushing GunWeaponMods, 16 attachment(s)` with **0** × 11062 on the wire.

**Closed in the same session, on the same build:** the store renders (**`Own 144/1800`**, full grid — so the P333 list path is
sufficient without any enrolment), 8 clears produced 144 attachments with the catalog still correct, and a **relog** stayed
correct. In-session grants (still `11062`) do not rebuild the member set, which is why the catalog holds for the whole session.

**Probes that preceded it** (both negative, so they do not need repeating): `level` (f5) = 1 on all rows, and `suit` (f7) =
retail's `24464467694568`. The per-mod record is not the input — the enrolment stream is.

**Drop rule (separate, settled):** plan-pinned. Burn drops Burn only — operator's ground truth, and the capture agrees once
P360 corrected six messages → four instances.

**Do not** seed the inventory (P356, rejected three times), and do not re-add login enrolment to "fix" a store that looks empty
— push the list twice instead (P333/P362).

**Stack state (2026-10-31, 20:35):** build 0 errors / 81 warnings, server up on the 3.0 profile (gate `200`, 0
`[ERR]`/`[FTL]`), standalone client patched (`daiyan.dll` loaded — verified by process **path**; a Steam/Haoplay session
running alongside is normal and is never an injection target). `WeaponMods` currently holds **16 rows** — one clear, 13 at
power 8 + 3 at power 0 — after the deliberate inventory clear (backup
`artifacts/backups/weaponmods-p358-20261031-203134.dump`). The operator's plan is intact: uid 1, `autoLock true`, row 8
entry 1 = `[1,29,9] ×3`.

**Also fixed this session (P358a):** the drop log's `attribute mixes` line was nested under `powers.Count > 0` in
`TargetStudyDropBuilder` — now guarded on its own collection (`Services/TargetStudyDropBuilder.cs:142-151`).

**Drop behaviour (settled, and confirmed against retail by P360):** plan-pinned. The selected suit plan's set effect stamps
every drop; secondary slots carry none. Burn drops Burn only. The P357 per-drop random power is reverted and should not
return — it was never retail behaviour, only a misread capture (P360).

## Resume here — 2026-10-31 (P357: the card list is keyed on the powers the bag covers — SOLVED)

**Mechanism.** The dialog's rows are the client's `ModAutoLockData` table: **17 rows, 0..16**, one per power plus "No Set
Effects". With an empty bag the client paints all 17; once attachments exist it keeps **only the rows whose power appears in the
bag**. Rows and rules do not create cards (P359 ruled that out); powers do (P356: a power-5 attachment produced a card).

**Retail passes the filter by coverage — WITHDRAWN (P361).** This argued that retail's 1,097-entry `SC_GunWeaponMods` covering
powers 1–16 is why its list looks complete, and that "a card reading 0 simply means the account owns none of that particular
set". The first half is false: retail lists a set the account owns **none** of, at count `0`, and a plan can be created for it
(operator, in game). The bag filter is **our** build's behaviour; the catalogue divergence is an open defect (P361).

**Our deviation was the drop rule — WITHDRAWN (P360).** This argued that retail's clear grants powers 8, 9, absent, absent,
3, 3 in one mission. Those six messages are **four instances**, two re-announced with contradictory powers, and the copies
matching the session's own selector (`HDABMJHKFIE = 104` → power 3) are the plan-pinned ones. Retail does **not** spread: a
Burn stage drops Burn only. P353's plan-pinned rule therefore stands and was never a deviation.

**Do not re-open this as a plan-reply, row, or seeding problem.** All three were excluded with in-game reads. The list fills as
the bag covers powers — and a one-plan account reads two cards on retail too (P360).

## Resume here — 2026-10-31 (P356: the set list is the account's collection — the SEED WAS REVERTED)

**Closed.** A card exists per set effect **present in the inventory**, with the owned count beside it — proven by inserting
two attachments of unowned powers and watching the dialog go **2 → 4 cards**. An empty inventory lists all 33 because the
client falls back to the catalogue with nothing to derive from. Retail looks complete because a played-in account spans
nearly every effect; the emulator's account is fresh and, since P353, deliberately Burn-only.

**The seed was a bad call and is reverted.** Granting one attachment per power filled the inventory with 30 fake pieces that
render as broken tiles (duplicate art, empty badge, set effects paired with definitions that are not theirs — powers 17–33
belong to a different suit plan). All 32 rows were deleted; account is back to **144 attachments at powers 0 and 8**, and
`scripts/seed-set-effects.{cmd,sql}` are removed. **Do not re-add fabricated stock to populate a UI.**

**Open decision for the operator:** accept the list as the collection it is (one card per owned set effect), or let a minority
of drops land off-plan so a Burn-focused account still accumulates other sets over time, the way a retail account did. The
second is the only option that widens the list with *real* items.

**Do not re-investigate this as a plan-reply bug.** Seventeen rows, the switch, `PushLockPlan` ordering and the plan rules were
all excluded across P352–P355; the list never came from a message.

## Resume here — 2026-10-31 (P355: the plan has SEVENTEEN rows — row 0 is "No Set Effects")

**Cause of the Lock Plan crash, found and fixed.** Retail's reply carries rows **0..16**, seventeen of them: the first has
**no index field at all** (protobuf default 0) and holds rules, then 1..16. **Row 0 is the "No Set Effects" card** — the one
covering families with no set effect (muzzles, P350). We served 1..16 only, so the client had no row for that card: the tab
would not switch and Settings crashed it, without a single request reaching the server (P354's zero-traffic freeze).

`ModLockPlans.FirstRow = 0`; `Build` loops `0..RowCount`. Verified in game — the crash is gone. Consequence: rules on row 0
are evaluated against **power-0** attachments, so muzzles can finally be plannable.

**Record correction:** P343's "fabricated 17 rows (indices 0-16)" was right about the row count and wrong about everything
else; calling the indices fabricated hid this missing row 0 for several phases. Do not trust a shape claim that came from a
rejected payload — decode the capture (above) instead.

**Still open: the set catalogue in that dialog.** On this build the card list is the sets present in the **inventory**
(verified: the two counts, 38 and 106, equal the owned-per-power rows exactly), with a show-everything fallback when nothing
is owned. The Haoplay retail build lists the whole catalogue regardless. Owner's expectation is retail behaviour, so this
is unresolved — next step is to find what the client reads to build that list (nothing we have altered affects it: 17-row
plan reply, switch, `PushLockPlan` ordering all ruled out).

## Resume here — 2026-10-31 (P354: never send an empty attribute list — it crashes the client)

**Experiment:** seed all sixteen plan rows with a never-matching placeholder rule (empty attribute list), to test whether a
card is drawn for a row that holds a rule. **Result:** the catalogue did not return, and **Settings on "No Set Effects"
crashes the client**. The client's `Player.log` shows, inside the packet dispatcher:

```
System.ArgumentOutOfRangeException  Parameter name: index
  at DHMLCLBBMPB[T].DGBJPKONJHD (UInt16, IMessage)        <- our message being handled
System.NullReferenceException  at LAHAOLEEDHJ.JLADANNFLAC (HOGAGMIEOGC)
  at DHMLCLBBMPB[T].DGBJPKONJHD (UInt16, IMessage)
```

A handler indexing `CEAEBKMHDCJ[0]` on an empty list produces exactly that. **Reverted**: rows without rules go out with no
map entry, exactly as retail's reply does; `ModLockPlans` now carries a remark forbidding empty attribute lists on the wire.

**State:** reply back to 81 B, store `1 row(s), auto-lock on` (Burn rule intact), build 0 errors, server up, gate `200`,
0 `[ERR]`/`[FTL]`.

**Open:** whether the "No Set Effects" tab/Settings crash predates the placeholders. If it reproduces on this reverted
build, it is a separate fault around a **power-0 set**: our reply has rows 1..16 only (retail's captured reply is the same),
so the difference is client-build behaviour and the next step is to find what the client expects for row 0.

## Resume here — 2026-10-31 (P353: the suit plan decides the set effect again)

**P351 is reverted at the operator's instruction** ("doing Burn gives all kind of sets"): a Target Study mission is run to
raise **one** set, so a clear must not scatter across sixteen. `TargetStudyDropBuilder` again stamps
`CarriesSetEffect(stc) ? planPower : 0` with `planPower = SuitPlanPowers.EffectivePower(uid)` (Burn = plan 109 → power 8).

**P350's family rule is kept:** a secondary slot (slot 54 / set 541, muzzles) carries no set effect at all → power 0, which
is what retail shows (292 of 292 absent).

**Expected, not a bug:** with one set effect in the inventory the Lock Plan list collapses to that set plus "No Set Effects"
— this build derives the list from the inventory (P352). It is complete while the inventory is empty, or once it holds
several sets.

**Inventory reset** for the test: `WeaponMods` cleared, sequence restarted at 1, no weapon had equipped mods.

**Verified:** build 0 errors, server up, gate `200`, 0 `[ERR]`/`[FTL]`, client relaunched. **Not verified in game:** one
clear should log `set effects power 8xN` and nothing else.

## Resume here — 2026-10-31 (P352: the Lock Plan set list is inventory-derived on THIS client build)

**Answer to "only two sets appear".** On this build (3.0.5400.15024.28917.3300) the dialog's left list is the distinct
`mod_suit_power_id` values **present in the inventory**, with a "show everything" fallback when the account owns no
attachments. Measured one minute apart on the same build: **960 attachments → 2 entries** (No Set Effects 39, Burn Boost
722); **0 attachments → every set, all counts 0**.

**Retail differs, and it is a client-build difference, not a protocol one.** Haoplay's build lists the whole catalogue
regardless of ownership (Emergency Repair with count **0**, "No lock-on plan yet"). No message carries this list — the plan
reply is 16 rule-rows plus the switch, `ModAutoLockData` is a client table — so the list cannot be produced from the server
on this build. **Do not "fix" the plan reply to restore it**; the reply was never the carrier.

**The root cause was P351, already fixed — WITHDRAWN (P360).** This credited the per-drop draw with widening the list. The
capture behind it is a duplicate announcement (see P360), retail pins the drop to the selected plan, and the code has been
plan-pinned since P353. The list widens only as the account plays different plans — or by an explicit design change (P359's
options B/C).

**Open question with only one data point — CLOSED by P360.** "Retail's single captured clear grants powers 8, 9, absent,
absent, 3, 3" was a misread of six messages as six grants; those messages carry four instances. There is no observed spread
to weight toward.

## Resume here — 2026-10-31 (P350: a family's secondary slot carries no set effect — muzzles were never Burn)

**Report:** one Burn lock plan, yet muzzles arrived locked (16 of 183 slot-54 vs 93 of 521 slot-53). **Cause:** the plan row
is keyed by `mod_suit_power_id`, and this server stamped the chosen power on **every** drop — all 704 attachments carry
power 8 — so a muzzle claimed the Burn effect and matched row 8. Retail cross-tabbed (1,097 mods): **slot 53 / set 531 spans
powers 1–16** (758 mods) and **slot 54 / set 541 has the field absent on 292 of 292**; same for slot 43 vs 44. A family's
**secondary (even) slot carries no set effect at all**.

**Fix:** `TargetStudyPools.CarriesSetEffect(stc)` (slot kept on each pool `Entry`; false for even slots, true for odd, true
when the slot is unknown) and `TargetStudyDropBuilder` stamps `Field5 = CarriesSetEffect(stc) ? roll.Power : 0`, passing the
same value to `ModLockPlans.ShouldLock` — so a power-less drop cannot match a power-keyed row. Log now also reports
`{NoPower} without set effect`.

**Open, with evidence already collected — WITHDRAWN (P360):** the claim that retail's clear grants powers **8, 9, absent,
absent, 3, 3** (and therefore draws the power per drop) is a misread — six messages, four instances, two re-announced with
contradictory powers. Retail pins the power to the selected plan; P353's `SuitPlanPowers.EffectivePower` once per clear is the
retail-faithful behaviour and stays.

**Existing rows not rewritten:** the 183 slot-54 attachments keep power 8. Normalising them with
`UPDATE "WeaponMods" SET "Field5"=0` over slot-54 definitions, or clearing the inventory, are both the operator's call.

**Verified:** build 0 errors, server up, gate `200`, 0 `[ERR]`/`[FTL]`. **Not verified in game** — one clear.

## Resume here — 2026-10-31 (P349: attribute count is fixed per definition — muzzles always four)

**Report:** some muzzles carried 3 stats. **Data:** every definition rolls a **fixed** number — 114 definitions always 3,
43 always 4, 8 always 2, **zero mixed** — and in the pool that is exact by slot: **53 / set 531 → 3**, **54 / set 541 →
**4** (the muzzles). **Bug:** `GenerateRoll` drew the count from one global 75/27 split copied from retail's *pool-wide*
ratio, so 69 of 103 slot-54 drops came out 3-stat and 71 slot-53 drops came out 4-stat.

**Fix:** `CountByDefinition` is loaded from the census and `GenerateRoll` uses `count = min(CountByDefinition[stc], legal
attributes)`; the 75/27 split remains only as the fallback for a definition with no census entry. Which attributes and
which values are still uniform (P348) — only the **number** is deterministic now.

**Check:** the loader logs `counts 8x2/114x3/43x4` on the first roll after a restart; then a clear should give four stats
on every slot-54 (muzzle) drop and three on every slot-53 drop.

**Verified:** build 0 errors, server up, gate `200`, 0 `[ERR]`/`[FTL]`. **Not verified in game** — one clear.
**Left alone:** the 69 + 71 mis-counted attachments already granted keep their stats (valid payloads, wrong family count);
clearing the inventory is the clean remedy if wanted.

## Resume here — 2026-10-31 (P348: attachment stats are real RNG now)

**The roll is generated, not sampled.** `Data/base-rolls.json` is a census of retail's *surviving* attachments — the combo
Attack + Attack Boost + Crit Rate (ids 1, 9, 29) is **270 / 1,097 = 24.6 %** of it and **84 of the operator's 160 (52 %)** —
and `BaseRollFor` sampled it uniformly, so it replayed a survivor bias as if it were the game's RNG.

`AttachmentRolls.GenerateRoll(stc)` now keeps only **legality** from the census (which attributes a definition has ever
shown: 3–8 of the 8 ids; and each attribute's observed value range — Attack 15–24, Health 30–54, Defense 8–16, Attack
Boost 18–50, Health Boost 19–50, Crit Rate/30/33 all 26–38) and draws everything inside that space uniformly: **3
attributes 75 % / 4 27 %** (retail's 793 / 295 split), drawn without replacement, slot order shuffled, values uniform in
range. Simulated over the 42 pool definitions: (1, 9, 29) drops **24.6 % → 12.7 %**, nothing above ~13 %.

**Check it from the log, not the screen:**

```
TargetStudyDrops: attribute mixes {1,9,29}x3, {1,29,33}x2, {1,9,10,29}x2, ...
```

(six most common, per clear; a raid at `x8` = 128 drops is the useful sample). The first roll also logs
`AttachmentRolls: 165 definition(s) censused, 8 attribute id(s) with ranges — rolls are generated, not sampled (P348)`.

**Verified in game 2026-10-31.** Three raids of 128 drops: `29 / 35 / 18 locked by plan`, and splitting the inventory at the
change (`Id <= 160` before, `161+` after) the dominant combo **Attack + Attack Boost + Crit Rate fell 52.5 % → 16.3 %**, with
nothing else above ~4 %. The operator confirmed the drops read as random. The `attribute mixes` line stays in the drop log
as the standing check.

## Resume here — 2026-10-31 (P347c: the lock plan WORKS — `exp` is the lock state)

**The lock plan is finished and verified in game.** The piece nobody had: `GunWeaponMod.exp` (f6) is the attachment's
**lock state**, not experience — **1 = locked, 2 = unlocked** — and the **server** decides it per grant by evaluating the
account's plan. The client only renders the field; it never re-derives the lock from the plan, which is why five plan shapes
and both auto-lock switch values changed nothing while every drop carried `exp = 2`, and why the whole inventory was locked
back when every drop carried `exp = 1`.

```
[18:02:54] TargetStudyDrops: stage 27108 x1 -> 16 kept ...; 9 locked by plan; 17 entr(ies); suit power 8 (Burn Boost)
WeaponMods by Field6: 1 -> 9 (locked) | 2 -> 167 (unlocked)
```

**Where the decision lives.** `Services/ModLockPlans.ShouldLock(uid, power, roll)`: row = the attachment's **mod power**
(Burn Boost = 8, `WeaponPart_ModPower_Fire`); each rule lists **attribute ids**; `count` is the dialog's "**Any N items**",
so a rule fires when at least that many of its attributes are on the roll. Attributes unpack as `word >> 8` from the four
16-bit roll words — the `attr*100+value` reading in older notes is **wrong** (it yields ids 74/77/84 that no table uses).

**The full chain, as it now stands:** the dialog edits the plan (`11148` add / `11150` delete) into
`Data/mod-lock-plans.json`; the switch is `11144`→`11145`; every change re-pushes the whole plan (`11147` + `11145`) so the
client's copy never drifts; each drop asks `ShouldLock` and stamps `Field6` with `AttachmentRolls.LockedExp`/`UnlockedExp`.

**Next phase, already documented and NOT started: the roll distribution is not uniform.** `Data/base-rolls.json` is a census
of retail's *surviving* attachments — the combo Attack + Attack Boost + Crit Rate (ids 1, 9, 29) is **84 of the operator's
160 attachments (52 %)** and 270 of retail's 1,097 (24.6 %). `AttachmentRolls.BaseRollFor` samples that census, so it
reproduces the bias; fix by generating rolls from the client's rules (uniform over `{1,2,4,9,10,29,30,33}` and each
attribute's range) and keep the census only as a render check. Numbers and direction: audit `06-phases-241-332.md`
"Next issue" + `docs/target-study-rewards.md` §10b.

## Resume here — 2026-10-31 (P347b: the plan now reaches the client, and survives a restart)

**Why the first real rule did not lock.** The operator saved Burn Boost → row 8, entry 1, `[1, 29, 9]` ×3, flipped auto-lock
on, cleared — and the drop arrived unlocked even though the server held both the rule and the switch (`ModLockPlan: uid 1 row
8 entry 1 = attributes [1, 29, 9] x3`, `auto-lock = on`) and the dropped item was power 8 with attributes {9, 29, 1}, i.e.
3 of 3. The client evaluates auto-lock **against the plan copy it was last handed**, and it only asks for that on `11146`
(once, at login). That copy said "no rules, switch off", because saving a rule and flipping the switch never re-sent the plan.

**Fix:** `PushLockPlan(connection, uid)` in `Handlers/GunWeaponHandler.cs` sends `SC_GetGunWeaponModLockPlan` (the whole
16-row plan) **and** `SC_GunWeaponModLockPlan` (the switch), and is called on `11146` and after **every** change — `11144`
(switch), `11148` (add rule), `11150` (delete rule). Answering `11144` with the bool alone is not enough; that updates the
dialog, not the plan the client evaluates.

**Fix 2, forced by the test cycle:** the plan was in memory, so every restart wiped it. `Services/ModLockPlans.cs` now
persists to `Data/mod-lock-plans.json` — `{ accounts: { <uid>: { autoLock, rows: { <row>: { <entry>: { stats, count } } } } } }`
— loaded once per process, written on every mutation. The operator's plan was restored into that file from the logged values.
The durable home is still an account column (schema change, own phase).

**Verified:** build 0 errors; server restarted, gate `200`, 0 `[ERR]`/`[FTL]`. **Not verified:** that a matching drop now
locks — one break with the switch on.

**Next issue, already documented and NOT started:** the drop roll distribution is not uniform — `Data/base-rolls.json` is a
census of retail's *surviving* attachments, and the combo Attack + Attack Boost + Crit Rate (ids 1, 9, 29) is **270 of 1,097
rolls = 24.6 %** of it. `AttachmentRolls.BaseRollFor` samples that census, so it reproduces the bias. The fix is to generate
rolls from the client's own rules (uniform over attribute ids `{1,2,4,9,10,29,30,33}` and their value ranges) instead of
sampling the census. Details and numbers: `audit/06-phases-241-332.md`, "Next issue".

## Resume here — 2026-10-31 (P347: the lock-plan dialog no longer freezes)

**Symptom → cause.** Entering the attachment dialog's **Lock Plan** settings froze the client. Every action there is a
request whose handler was never written: the generated base threw `NotImplementedException`, the dispatcher swallowed it and
sent **nothing**, and the client waited forever — the same failure mode as the padlock click before P344.

**Now handled (4 pairs).**

| id | message | reply |
|---|---|---|
| 11148 | `CS_SetGunWeaponModLockPlan` row + entry + stat ids + count | `SC_Set…{ CLMMDIGBOJC = the changed row }` |
| 11150 | `CS_DelGunWeaponModLockPlan` row + entry | `SC_Del…{ CLMMDIGBOJC = the changed row }` |
| 11152 | `CS_LockGunWeaponModLockPlan` ids + row | `SC_Lock…{ Ids, Locked = true }` |
| 11154 | `CS_UnlockGunWeaponModLockPlan` ids | `SC_Unlock…{ Ids, Locked = false }` |

**Files.** `Services/ModLockPlans.cs` (new) holds the plan per account in memory: `row → entry → {stat ids, count}` for rows
1..16 plus the auto-lock switch, and `Build(uid)` produces the whole `FJKJEJJPNLI` (16 rows always — rows with no rules are
still present, as retail's reply has them). `Handlers/GunWeaponHandler.cs` gained 11144 (stores the switch), 11148, 11150 and
11154, and 11146 now serves `ModLockPlans.Build`. `Handlers/LockGunWeaponHandler.cs` (new) holds 11152 — **its generated base
is `LockGunWeaponHandlerBase`, not `GunWeaponHandlerBase`**, so putting that method on `GunWeaponHandler` fails to compile
(`CS0115`). Handlers are found by reflection over `IPacketHandler`, so no registration was needed.

**Verified:** build 0 errors / 81 warnings; server restarted on the 3.0 profile, gate `200`, 0 `[ERR]`/`[FTL]`; the client
fetched the plan and the server logged `GetGunWeaponModLockPlan: uid 1 -> 16 rows, 0 rule(s), auto-lock off`.
**Not verified:** that adding a rule in the dialog now completes — needs the operator. Watch for
`ModLockPlan: uid 1 row R entry E = stats [...] xN`.

**Deliberately in memory.** A restart serves an empty plan again, like `SuitPlanPowers`. Persisting needs an account column.
**Open if bulk lock looks inert:** 11152/11154 echo the ids without per-item `11065` pushes; if the tiles do not change, the
client wants those too — one banner per attachment, so only on the operator's word.

## Resume here — 2026-10-31 (P346: SOLVED — every attachment arrived Locked because the auto-lock **switch** was never sent)

**The one-line cause.** The lock plan carries the *rules*; the auto-lock *switch* is a separate one-bool message pair —
`CS_GunWeaponModLockPlan` (11144, `KJDFHNBFOMB`) and `SC_GunWeaponModLockPlan` (11145, `HKBKJOJOBOB`) — and this server
had **no handler for 11144 and never sent 11145**. A client that is never told the switch state runs with auto-lock **on**,
which locks every attachment it hands out, whatever the plan says and whatever the in-game toggle displays (that toggle
renders the *plan's* `FJKJEJJPNLI.KJDFHNBFOMB`, a different field). **Hence five different plan shapes changed nothing.**

**The fix, in `Handlers/GunWeaponHandler.cs`.**

```csharp
// HandleGetGunWeaponModLockPlan (11146 → 11147)
connection.Send(new SC_GetGunWeaponModLockPlan { DEOAAPJBIGP = plan });   // 16 rows present, flag false
connection.Send(new SC_GunWeaponModLockPlan { HKBKJOJOBOB = false });     // the switch itself

// HandleGunWeaponModLockPlan (11144 → 11145) — new, echoes the player's flip so the dialog no longer hangs
connection.Send(new SC_GunWeaponModLockPlan { HKBKJOJOBOB = request.KJDFHNBFOMB });
```

Also `Services/AttachmentRolls.cs`: grants now stamp **`exp = 2`**, matching all six of retail's captured
`SC_NewGunWeaponMod` grants (we stamped 1 — the last field-level difference from retail).

**Verified in game by the operator, 2026-10-31:** new drops arrive **unlocked**. **Scope:** the switch governs *new* grants
only — already-owned attachments were locked at acquisition and only the per-item toggle (11064 → 11065, P344) changes
them. The operator's inventory was therefore cleared on request: **281 rows deleted** from `WeaponMods` (account 1),
`WeaponMods_Id_seq` restarted at 1, no weapon had an `EquippedModIds` entry so nothing dangled.

**Do not re-derive these eliminations** (P343–P346, all measured, table in `docs/target-study-rewards.md` §11):
`GunWeaponMod.locked` (f3) is the **stat roll** (zeroing one row wiped its stats/badge/set panel and the padlock stayed);
retail **never** sends 11064/11065 or 11150/11151 in any of the 19 fixtures; the reward `UserDropCache` entry is
field-for-field retail's (`f1 item_id`, `f2 1`, `f6 relate = mod id`); `OKPBGHGHPCH` is `modId → weaponId` for installed
attachments (27 weapons × ≤4 slots); `ClientDataGet` is lobby state. `ModAutoLockData` when a plan *is* wanted is
**row = mod power, `f4` = stat ids, `f5` = how many must match** — e.g. `ModPower_Attack01` {1,2,4}×2.

**Still open:** plan editing (`CS_Set/Del/Lock/UnlockGunWeaponModLockPlan`, 11148/11150/11152/11154) is unimplemented, so
saving a plan from the UI will hang the same way the padlock click did before P344. Also open: `SuitPlanPowers` holds the
chosen suit plan in memory only, so a restart resets the drop power to 8 (`ModPower_Fire`, i.e. Burn Boost).

## Resume here — 2026-10-31 (P345: the auto-lock rule is set + stats, and the plan we sent was matching our own drops)

**The operator's rule, and it is the whole mechanism.** The lock plan is a list of rules, each naming a **set** and the
**stats** an attachment must have. When an attachment is acquired the client checks the plan: match → it arrives
**Locked**; no match → it arrives unlocked. There is no per-item lock field on the wire and no server unlock step.

**Consequence, and it makes the original bug arithmetic rather than mysterious.** The plan we fabricated before P343 had 17
rows with stat lists `{1,2,9,10}`, `{1,2,4}`, `{1,2,10}`. Our rolls draw stats from
`{2, 5, 10, 23, 25, 26, 74, 77, 84}`, so **2 and 10 sit in every one of those rules** — our own invented plan was matching
our own drops. Retail's captured plan, which replaced it in P343b, also lists 2 and 10, so it locked them too.

**Plan shapes and outcomes.**

| Reply | Outcome |
|---|---|
| 17 fabricated rows (`{1,2,9,10}` …) | all locked — rules match stats 2/10 |
| bare `FJKJEJJPNLI()` (flag false) | all locked — reads as "no plan", client falls back to locking new T4s |
| retail's 306 B plan verbatim (lists contain 2 and 10) | all locked — matches again |
| grant-time 11065 push `locked=false` | unlocks, but shows a player-facing **“Unlocked”** banner before rewards — **reverted** |
| `KJDFHNBFOMB = true`, **zero rules** | **live now — the test in progress** |

The current reply is `SC_GetGunWeaponModLockPlan { DEOAAPJBIGP { KJDFHNBFOMB = true } }`: plan enabled, no rules, nothing
can match. If new drops arrive unlocked, the mechanic is confirmed and this is the answer; if they still lock, the client
is not honouring a rule-less plan and the next probe is a real plan containing one rule that cannot match our pool (a
different set id), to prove rules are being evaluated at all.

**Also settled here** (so the next session does not re-derive it): `OKPBGHGHPCH` in `SC_GunWeaponMods` is
`modId → weapon row id` for installed attachments (107 entries, 27 values, ≤4 per value = 4 slots × 27 weapons), **not**
a lock list; grant order is retail's (grants at ordinals 18–23, `SC_StageResult` at 53); our grant record is field-for-field
retail's shape, the only deltas being `exp` 1 vs 2 and retail omitting power on 2 of 6; and `ClientDataGet`'s 842 B literal
is lobby/room state, not a plan.

**Verified:** build 0 errors / 81 warnings; server restarted on the 3.0 profile, gate `200`, 0 `[ERR]`/`[FTL]`; client
relaunched. **Not verified:** the outcome of the zero-rule plan — that needs one clear.

**Next action:** launch/confirm login and clear one Target Study mission; if the 16 new tiles carry no padlocks, the phase
closes and the handoff above becomes the answer. The 185 attachments already on the account stay locked — they were locked
at acquisition and only a player toggle changes that (which now works, without any toast).

## Resume here — 2026-10-31 (P344: the lock toggle, and drops that announce themselves unlocked)

**What the wire said.** Clicking the padlock on a locked attachment sends
`CS_GunWeaponModLockUnlock` (11064) with **only the mod row id** — captured live as `08 E5 02` = `{ id: 357 }`, no intent
field, i.e. a toggle. The base class threw `NotImplementedException`, the dispatcher swallowed it and sent nothing: that
is the spinner. The reply is `SC_GunWeaponModLockUnlock { id, locked }` (11065).

**Why this is settled rather than hypothesised.** The operator clicked three of six tiles that all carried the same Burn
Boost set: those three unlocked, the other three stayed locked. The only difference was the click — so the client applies
11065 per attachment, and "locked" is a per-item state the server can set. It is **not** the tier, the set, the power id,
or the lock plan (an empty plan and retail's captured plan both left every drop locked).

**Changes (2 files).**

- `Handlers/GunWeaponHandler.cs` — `HandleGunWeaponModLockUnlock` answers `{ id, locked = false }`. No stored state yet:
  no wire field carries a per-item lock flag (all 1,097 retail `GunWeaponMod` records have `locked` (f3) non-zero, and f3
  is the stat roll, so it cannot be the flag).
- `Services/TargetStudyDropBuilder.cs` — after each `SC_NewGunWeaponMod`, the grant sends
  `SC_GunWeaponModLockUnlock { id, locked = false }`, so new drops arrive unlocked instead of inheriting the locked default.

**Verified:** build 0 errors / 81 warnings; server restarted (7001 + 443/80, gate 200, **0** `[ERR]`/`[FTL]`); client
relaunched and logged in.

**Not verified:** (1) a fresh clear now drops unlocked — needs a store look; (2) whether an unlocked attachment stays
unlocked across a **relog**. That second test decides the remaining design: if it reverts, the client re-derives the state
and the server must carry it (a `WeaponMods.IsLocked` column + a login push); if it holds, the state is client-local and
the server's only duty is the toggle reply. Until then, deliberately no migration.

**Note for the next session:** the account's 185 attachments are 138 set-bearing (slot 53, type 3) and 47 set-less
(slot 54, type 4) — 74.6 % / 25.4 %, the same share as the padlocked tiles in the screenshot. That is a visual
correlation only; the sim above proves the state is per item.

## Resume here — 2026-10-31 (P343: dropped attachments showed as Locked)

**Symptom → cause in one line.** Every granted attachment rendered Locked with no plan configured, because
`GunWeaponHandler.HandleGetGunWeaponModLockPlan` answered `SC_GetGunWeaponModLockPlan` (11147) with a hardcoded
**17-row** plan table (indices 0-16, type lists `{1,2,9}`/`{1,2,4}`/`{1,2,10}`, kinds 2/3, header `KJDFHNBFOMB=false`)
and reused `SimCombatMythicInfo` as the entry type — invented data, its header saying "no plan" while the rows
described seventeen.

**Eliminated first, with numbers:** `GunWeaponMod.locked` (f3) is **not** the lock flag — all **1,097** retail mod
records carry it and none is zero (P337 stands: f3 is the base stat roll). The base-roll pool is clean; the suit-plan →
power mapping matches `ModPowerBySuitPlanIdData`; and retail does **not** re-push `SC_GunWeaponMods` after a grant
(`steam3.0-target-study-clear.pcap`: 6 × 11062, no 11061), so a stale list is not the cause either.

**Change:** that handler now answers an **empty plan** (`DEOAAPJBIGP = new FJKJEJJPNLI()`), `0A 00` on the wire (2 B,
was 290 B). Retail's own reply is 306 B in every committed capture (`KJDFHNBFOMB = true`, five rows, type lists to 33);
ours is deliberately empty because this account has no plan. If a plan is ever wanted, serve a captured payload verbatim.

**Verified:** build 0 errors / 81 warnings; server restarted (7001 + 443/80, gate 200, 0 `[ERR]`/`[FTL]`); client
logged in; reply `0A 00` on the wire. **Not verified:** that the padlocks are gone — needs the operator's screen. If
they persist, the next experiment is retail's 306 B plan verbatim, then `CS_GunWeaponModLockUnlock` (11064/11065),
which is still unimplemented and has no known wire field.

**P343b — the empty plan did not clear them.** With the plan empty and the screen reading "No Lock Plan", every drop
still arrived locked. What that eliminated, measured: f3 is not the flag (1,097 retail records, none zero); set-less
definitions are only 12 of the pool's 42; every power id 1-16 appears in retail's own list, so our values are in range;
`exp` is 1/2/3, not a boolean; retail does not re-push the mod list after a grant. The client's localisation names the
feature: `19614` *"Auto-lock T4 Attachments that meet conditions"* — and every drop is T4.
**Now:** retail's captured `SC_GetGunWeaponModLockPlan` (**306 B**, `Data/gunweaponmod-lockplan.bin`, md5
`7b0bf89e…54df1`) is served verbatim, `KJDFHNBFOMB = true` with type lists {1,2,9,10,21,29,30,33}; our pool's types are
3/4 and slots 53/54, so nothing we drop matches a rule.
**If padlocks persist:** one controlled write — set a single granted mod's f3 to `0` and relog — proves whether f3
carries a flag bit; failing that, the state is client-local and a retail capture of one `CS_GunWeaponModLockUnlock`
(11064) toggle is the only way to model it.

## Resume here — 2026-10-31 (P342: every rolled attachment is kept)

**One change, two files, and the symptom was not what it looked like.** The result screen was mostly "auto-dismantled
into Focusing Crystal Cluster" tiles on an account whose `8307` stack is already `2,147,483,647` — so most of each
reward was being thrown away. The operator's hypothesis was that Tier 2/3 attachments were dropping; the table says
otherwise and a tier filter would have been a no-op.

| Question | Answer, with evidence |
|---|---|
| Was a lower tier dropping? | **No.** `WeaponModData` pairs `f3`/`f9` one-to-one over 782 rows: `2→200` (147), `3→400` (147), `4→600` (161), `5→1000` (327). All **42** ids in `target-study-pools.json` (same set for all 8 stages) and all **41** account rows are `f3 = 5`, the top tier |
| Then why the dismantle tiles? | The identity key was `(definition, suit)` and `suit` is **always 0** on a drop, so it collapsed to the definition id. 42 definitions, nearly all owned ⇒ most rolls "collided": `6 kept + 10`, `5 + 11`, `2 + 14`, and one `x8` raid `9 kept + 119 dumped` |
| Did the crystals arrive? | **No — nothing ever granted `8307`.** The constant existed only to fill `tran_items`; the stack is still the starter snapshot's value. A real payout would also have wrapped it negative (`ItemGrant.Add` added into an `int`) |

**What changed.** `Services/TargetStudyDropBuilder.cs` — the duplicate branch is deleted, not disabled: every roll is
created, announced with `SC_NewGunWeaponMod`, and enters the package with `relate`. `Handlers/ItemGrant.cs` accumulates
in `long` and clamps to `int.MaxValue`/`0`. `Handlers/StageResultHandler.cs` lost six dead constants from the pre-P334
grant path (including a `DefaultSuitPowerId` note describing a freeze that no longer exists).

**Operator's rule, now in-source:** an attachment is an *instance*. There is no such thing as a duplicate attachment
drop — two rolls with identical stats are two attachments.

**Verified:** build 0 errors / 81 warnings; server restarted on the 3.0 profile (`7001`, Kestrel `443`/`80`), gate `200`,
**0** `[ERR]`/`[FTL]`; client relaunched through `scripts/launch-client.cmd` and reached the SDK handshake.
**Not verified:** a clear since the change — expect `TargetStudyDrops: stage <id> x1 -> 16 kept (every roll, no
duplicates); 17 entr(ies)` and 16 attachment tiles with no crystal line.

**Still open in this subsystem** (priority order): `drop_type 9` (gold ×945, Combat Report ×1140) and `drop_type 1`
(item `200` ×30) are never emitted and neither is `SC_DropCollect`/`SC_ResourceUpdate`; `DropsPerClear = 16` is one
observation on `27108`; the 30 expenditure is never charged; `OMCNCBCGMEB` (20066 f2) unidentified; the suit-plan
selection is still in memory per account; `statId → attribute` derivation of the base roll is unsolved.

## Resume here — 2026-10-31 (P334–P341: attachments, Auto Mode, suit plan, four ladders, new starter snapshot)

**Attachment instance contract — decoded, not guessed** (`Services/AttachmentRolls.cs`, skill ref `attachment-instances`):
`locked` (f3) = base stat roll, 4x uint16 **`attr << 8 | value`** (high byte = attribute id, low byte = the roll;
corrected in P347 — the older `statId*100 + roll%` reading produced attribute ids like 74/77/84 that no client table
uses); `suit` (f7) = calibration vector
`crit | attack<<16 | boost<<32` tenths of %; `exp` always 1 with a vector; power only {1,2,3,7,8,9,10,11,12,16}.
**A drop is always stock: `suit = 0`.** Random `locked` => tile with no stats AND no set.

**Drops** ride `SC_StageResult` (`drop_type 2` package, kept `relate` + duplicate `tran_items{8307:n}`, `drop_type 7`
empty), each kept mod announced with 11062 first; 20066 is a receipt. `Services/TargetStudyDropBuilder.cs` is the single
builder (clear and raid). `Handlers/RaidHandler.cs` implements **Auto Mode** = `CS_Raid {stage, times}` -> `SC_Raid
{drops, stage, times}`, no combat, `times x 16` rolls in one package (spinner came from the generated base throwing
`NotImplementedException`).

**Selector — SOLVED in P339, and the previous note was wrong.** `HDABMJHKFIE` is a **suit plan id**, not a set:
`ModPowerBySuitPlanIdData` maps plan → power (`104 → 3` = `WeaponPart_ModPower_Critical01`, `109 → 8` =
`WeaponPart_ModPower_Fire` = "Burn Boost"), and that power is what `GunWeaponMod.mod_suit_power_id` carries. `531` is
`WeaponModData.f11` — a property of the definition, not of the choice. The server now records the plan from `20066`
(a measured millisecond before `CS_Raid`) and every drop is stamped with its power via
`Services/SuitPlanPowers.cs` + `Data/suit-plans.json`. **Nothing filters the pool**; there is no selector → set mapping
to build.

**Verified in game (2026-10-31):** Auto Mode with the Fire plan gave `plan 109 -> power 8 (WeaponPart_ModPower_Fire)`;
the run built `14 kept + 2 dismantled` and the screen's own line read "auto-dismantled into Focusing Crystal Cluster 6"
(= the two `tran_items {8307: 3}`). Only Burn attachments dropped. Set-less muzzles show a padlock by design.

**Ladder state (P340):** the Target Study ladder is **four categories × eight missions** (271xx, 272xx, 273xx, 274xx —
exactly the 32 rows `us/StageData.bytes` holds), and `type 41` now maps all four; it previously answered 8 of 32 while
retail answers 32. All 32 are part of the starter snapshot (P341), and `scripts/unlock-target-study.sql` remains for
re-unlocking without regenerating it. Verified by replay: `retail 32 vs ours 32`, `SHAPE MATCH 0`.

**Starter snapshot (P341) — the reset is now the account you left.** `scripts/make-starter-snapshot.py` (tracked) dumps
every table carrying an `AccountUid` column — 12 of them — with explicit ids and re-seeded sequences, and
`scripts/starter-account.sql` is that dump with the stage history **inline** (698 rows). `scripts/reset-starter.cmd`
verifies `guns 2 / levelled 0 / weapons 52 / items 24 / stages 698 / tutorial 3 / cleared_today 0 / up_selected 0` and
was proved by resetting over the same state it captured. Consequence for the next session: the Target Study ladder
comes back already unlocked, and `scripts/unlock-target-study.sql` is only needed for an in-place re-unlock.

**Open:** the selection is in memory per account (persisting it needs an account column); `drop_type 9` gold/Combat
Report + `drop_type 1` exp books (no decoded source); 16-per-clear is observed on 27108 only; raid does not deduct the
"Expenditure 30" cost; statId -> attribute derivation of the base roll. *(The duplicate/dismantle path and its crystal
payout were removed in P342 — every rolled attachment is kept.)*

**Captures:** `tools/captures/steam3.0-target-study-clear.pcap` (drop package), `steam3.0-calibration-polarization.pcap`
(polarization = calibration, 11073/11074, decodes `suit`).

**Open:** `drop_type 9` gold/Combat Report + `drop_type 1` crystals (no decoded source); 16-per-clear is observed on
27108 only; raid does not deduct the "Expenditure 30" cost; statId -> attribute derivation of the base roll.
## Resume here — 2026-10-30 (Phases 317–332: Target Study attachments + launcher hardening)

**What this session landed**

| Phase | Change | State |
|---|---|---|
| 317–318 | Target Study decoded as **SimCombat** (not TargetBoss); the clear sends `CS_SimCombatWeaponModAssignedDrop` (20066) | capture `tools/captures/steam3.0-target-study.pcap` |
| 319–320 | Reward chain solved: `StageData.f18` → packages `900N`/`10022`/`10023` → `DropPackageData` `id:count:weight` → membership in `WeaponModData`; handler grants 2 weighted attachments per clear | verified by replay (`MATCH 0 B`, `SHAPE MATCH`) and by DB rows |
| 321–323 | Screen-building messages: supply list (`GuildSupplyCData`, not `SupplyData`), weekly ladder served from `Data/simcombat-week.bin`, `gf2cap` taught to read map values | tool suite still green |
| 324 | **The spinner was `CS_Plan`** — `default:` logged and sent nothing; unknown plan types now answer an empty `SC_Plan` | screen renders |
| 325 | Ordinary item drops (`300003` ~45 %, `300064` ~9 %) and duplicate→crystal payout (item 200 ×30) | handler implemented |
| 326 | **`CS_StageRecord` type 41 was unmapped** — clears were stored but never reported, so mission II stayed locked | `41 => Range(27101, 27108)` |
| 327–332 | Launcher hygiene: single hidden instance, logon watchdog, binary baseline + `verify-client-patch.cmd`, table version aligned to `1199858` | see below |

**The three things a new session must not re-derive**

1. Attachment ids are **nine digits** (`110113353`); a six-digit filter finds nothing and produced a false "packages
   contain no attachments" conclusion (P319 → P320).
2. `SC_SimCombatInfo` (11801) is **empty** in retail. The screen is built from the weekly ladder, the supply list, the
   plan reply and stage-record type 41 — not from `SimCombatInfo`.
3. An unanswered `CS_Plan` is a **spinner**, not a slow screen. If any screen hangs, check the log for the last
   `Received` with no `Sending` after it before investigating data.

**Launch discipline (this cost the operator real time)**

* Start the game **through the patcher** — desktop shortcut **`GF2 Exilium (Patched)`**, or
  `scripts\launch-client.cmd`. Never start `GF2_Exilium.exe` directly.
* `launcher.exe` does two jobs: it **starts** the game and injects, then **watches** and re-injects on every relaunch.
  A resident launcher therefore covers close/reopen by itself (`relaunch detected: pid … Injected daiyan.dll into pid …`).
* If it is killed, `scripts/launcher-watchdog.vbs` (logon task `NTRSimulator Launcher`) repairs it **only while our
  standalone client is running** — matched by **executable path**, because Steam's retail build shares the image name
  (P478) — within ~1 s, and logs to `%LOCALAPPDATA%\NTRSimulator\launcher-watchdog.log`. It deliberately does not
  start a launcher when no game is running, because starting the launcher *also starts the game*.
* Before playing: `scripts\verify-client-patch.cmd` → expects `RESULT: OK`. It fails when no launcher/watchdog is
  running, when the game runs without `daiyan.dll`, or when `GameAssembly.dll` / `GF2_Exilium.exe` no longer match
  `artifacts/client-baseline.txt`.
* An unpatched launch **reaches the retail updater**. On 2026-10-30 that replaced 5,281 resource files and moved the
  table version to `1199858`. The binaries survived and the drop table was identical after re-derivation, but the server
  had been advertising `1199366`, which pulled the client backwards — `NTR_STC_VERSION` is now `1199858`.

**Open, in priority order**

1. **Attachments were not visible in the mod screen** after a clear, although two rows exist
   (`120113121`, `90113132`) and `HandleGunWeaponMods` reads straight from the database. Check after a relog; if still
   empty, decode retail's `SC_GunWeaponMods` and diff. Details in `docs/target-study-rewards.md` §8.
2. **Mission II unlock after a clear** — the `type 41` fix was verified only by build/inspection, never in game.
3. `OMCNCBCGMEB: 41/109` and `HDABMJHKFIE: 104` in `20066` remain unidentified (logged and ignored);
   `suit_power_id`/`exp` are 0 for that reason.
4. The weekly ladder is one cycle's snapshot (`cycle_id 16`, `plan_id 10016`) — regenerate per cycle from the
   `SimCombat*Data` tables.
5. `DropsPerClear = 2` and `CrystalsPerDuplicate = 30` are each a single observation.

## Resetting to a starter account — one command

```bash
scripts\reset-starter.cmd            # backup, reset, verify (recommended)
scripts\reset-starter.cmd -SkipBackup
```

It is a wrapper around `scripts/starter-account.sql` that cannot be forgotten half-way:

1. writes `artifacts/backups/pre-reset-<timestamp>.dump` (**custom format** — restore with
   `pg_restore --clean --if-exists -d ntrsimulator <file>`; a plain `pg_dump -f` cannot be replayed over a live schema),
2. applies `scripts/starter-account.sql`, which wipes every account-scoped table and re-inserts the snapshot **taken
   2026-10-31** (see *What the starter account contains* below),
3. the snapshot carries the stage history **inline** — 698 rows, the 666-row retail baseline plus the 32 Target Study
   missions — so there is no side-car seed script; without stage history the client treats the account as brand new and
   replays the tutorial (P298),
4. verifies the counts and fails loudly instead of leaving a half-reset account:

```
guns 2 / levelled 0 / weapons 52 / items 24 / stages 698 / tutorial 3 / cleared_today 0 / up_selected 0
```

Restart the server **and** the client afterwards. Last verified live: P306 (2026-10-30), and again through the wrapper.

**The maintenance trap is closed by construction (P341).** `scripts/make-starter-snapshot.py` discovers every table
that carries an `AccountUid` column and wipes + snapshots it, so a new account-scoped table is picked up automatically.
Do not replace that with a hardcoded list, and do not derive it from foreign keys: `StageRecords` has the column but no
FK constraint, and it is the table that silently stopped being reset (P306).

## Resume here — stage progress, after Phase 294

**Where the feature stands.** `StageRecords` exists in PostgreSQL (10 columns, unique `(AccountUid, StageId)`,
migration `20261030093738_AddStageRecords` recorded in `__EFMigrationsHistory`) and
`IStageRecordService` (`NTRSimulator.Database/Services/StageRecordService.cs`) is registered with
`GetForAccount` / `GetForStage` / `RecordClear`. **The table is empty and nothing calls the service**, so
`SC_StageRecord` still answers from the per-type constants in `StageHandler.HandleStageRecord` — behaviour is
unchanged from P287.

**The next three moves, in this order.** The write path must land first: a read path over an empty table returns
nothing and is indistinguishable from the canned behaviour, so it cannot be verified.

1. Find the clear handler — `StageHandler` has **no** `HandleStageResult` (only `StageStart`, `StageInto`,
   `StageExit`, `StageRecord`):
   `grep -rn "CS_StageResult" --include=*.cs NTRSimulator.GameServer/Handlers`
2. Inject `IStageRecordService` there (constructor injection, same shape as `IInventoryService`) and call
   `RecordClear(...)` from the result payload. `FirstPassTime` is write-once by design.
3. Then switch `HandleStageRecord`: resolve `type` → stage ids via `ITableService`, answer `record` (singular)
   for one stage and `records` (map) for a range. Verify per type with
   `python tools/replay/replay.py live --id 10320 --index N` in its own session — targets from P286 are type 12
   → 62 B, type 11 → 720 B, type 32 → 26,338 B, type 14 → a single 22 B `record` (not a 7 KB map).

**Four traps that cost phases 289–292 and will bite again:**

- **`dotnet ef` is installed** at `$HOME/.dotnet/tools` (10.0.14); `export PATH="$PATH:$HOME/.dotnet/tools"` first.
- **Scaffold only with `-s NTRSimulator.Database`.** With `-s NTRSimulator` EF boots `Program.Main`, the
  design-time host build fails, and it silently scaffolds against an **empty model** — a full-schema migration
  that recreates every table and fails at startup with `42P07`.
- **Exactly one `IDesignTimeDbContextFactory` may exist** (`NTRSimulator.Database/Core/NTRSimulatorDbContextFactory.cs`).
  A second one gives `An item with the same key has already been added. Key: …NTRSimulatorDbContext`.
- **Every scaffold re-emits `CreateTable("GachaProgress")`** + its index + the `Down` drops. Delete those
  statements by hand before applying (see the `<remarks>` in the `AddStageRecords` migration), and check
  `git status --short` afterwards: a failed scaffold rewrites
  `NTRSimulator.Database/Migrations/NTRSimulatorDbContextModelSnapshot.cs`, which must be reverted or it corrupts
  every later scaffold.

**Safe state to resume from:** server up (2 listeners, 0 errors), clock `NTR_SERVER_TIME=1793349000`
(2026-10-30 12:00), starter account intact (2 dolls, 52 weapons, 22 items), 45 character + 45 weapon banners live.
Full backup with a **proven** restore: `scratch/p153/ntr-FULL-20261030-1253.dump` (`pg_restore --clean
--if-exists`; verified by restoring into a scratch DB → guns=2, items=22, weapons=52). Full dump means a plain
`pg_dump -f` cannot be replayed over a live schema — always `-Fc` + `pg_restore`.

**Current workstream: tooling.** [`tools/README.md`](../tools/README.md) is the index and
[`docs/tools/`](tools/README.md) is the documentation. The capture arming tool
(`python tools/capture/capture.py probe|arm|mark|status|stop|self-test`) refuses invalid sessions before they are
taken; the decoder (`gf2cap`, with a coverage verdict) and the framing sweep are **specified, not implemented**.
The Helix work stands at P366 — the three key rings work **and the Common Key node is fixed** (field 47 paints it;
the activation is derived from a complete spine). Still open: the level-gated text on dorm poses and the Pattern
Remoulder. The `2.7 -> 3.0.5400`
migration is done and login-verified (P241); the ordered playbook for the next client patch is
[`docs/client-migration.md`](client-migration.md).
## Where things stand

> **Historical — P264 era.** The two bullets below record the repository state as it was when this section was written;
> the current state is in this file's header and in [`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md).
> Everything after the bullets is the phase narrative up to P264, kept as history.

- Repo `C:\Personal Programs\NTRSimulator-main`, branch `main`, HEAD **`44760bc` (P263 — a universal key lives in
  one ring)**; push status **not re-verified**. The tooling phase (**P264**) is in the working tree, uncommitted.
- Latest work: **P264** (tooling: tracked `tools/`, committed capture fixtures, per-tool docs), **P263** (universal
  key moves between rings instead of being duplicated), **P262** (the three key rings), then **P249** (Helix relog
  restore — the client reads `Gun.DKKBDFJPOOA`, field 51), **P248** (starter account is a snapshot),
  **P247/P246** (all banners live, deduped per family), **P245/P244** (a future doll is visible but not
  deployable — client-side), **P243** (future dolls are clock-gated to Cecilia), **P241–P242** (3.0.5400
  migration + the content clock gate).
- **Launch** (both scripts clear `HTTP(S)_PROXY` first, see P159/P161):
  `scripts/run-server-global.cmd` and `scripts/run-client.cmd`. The Global env vars are mandatory — without them
  the server advertises the CN build and the client fails the pack download.
- **Account `uid 1`**: level 60, 26 dolls at the last login (27 after two ten-pulls on banner `197001`), all
  **104 costumes** and **327 costume accessories** granted at login (`NTR_ALL_COSTUMES=0` disables).
- **Gacha**: the rail serves **86 banners** (one per character and one per weapon, re-runs closed in P153), each
  drawn from the client's own `GachaData` table — 211 rows read, per-banner pools and featured ids.
- **Known limitation**: the accessory combination (Headwear/Top/Legwear) resets to the costume default on each
  launch. Accepted in **P160**; the outfit itself persists (P156).

### Running it

```
# server — USE THE 3.0 SCRIPT. The installed client is 3.0.5400; the 2.7 script advertises 2.7
# versions and the client answers with a force-update box.
"C:/Personal Programs/NTRSimulator-main/scripts/run-server-global-3.0.cmd"

# (scripts/run-server-global.cmd is the 2.7 profile, kept for reference only.)

# client (watch-and-inject launcher) — run-client.cmd clears HTTP(S)_PROXY first
"C:/Personal Programs/NTRSimulator-main/scripts/run-client.cmd"
```

Both scripts clear `HTTPS_PROXY` / `HTTP_PROXY` / `ALL_PROXY` before starting, so a proxy carried in Hermes'
environment cannot reroute the client's loopback SDK calls to `:4000` (verified: a child spawned by the script
sees them empty). The WinINET/system proxy is left alone, so CDN downloads follow the machine's own setting.

`appsettings.json` is copied to the output folder by the build now (it was not, and the host ran a stale copy).
TLS: the listener must present the `CN=127.0.0.1` certificate with `SAN IP:127.0.0.1`
(thumbprint `2AA9B1C6B03814C7477D729B6DB9AC1074BF3B9B`, trusted in `CurrentUser\Root`), because the patcher
installs no certificate bypass — see P159.

Env for the standalone run: `NTR_CLIENT_VERSION=2.7.4330.0.0`, `NTR_GAME_CLIENT_VERSION=2.7.4330`,
`NTR_STC_VERSION=1186541`, `NTR_CODE_RES_VERSION=2.7.4330`,
`NTR_RES_VERSION=2.7.4330.14886.28279`, `NTR_BINARY_VERSION=2.7.4330.3201`,
`NTR_MUST_UPDATE_CLIENT=14631.28279`, `NTR_MUST_UPDATE_BIN=3201`, `NTR_MUST_UPDATE_STC=1181802`,
`NTR_RES_CDN`/`NTR_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod`.

Client tree: `F:/Exilium Standalone Global/GF2Exilium/GF2 Game`. DB: PostgreSQL 16, `ntrsimulator`,
password in `NTRSimulator/appsettings.json`. Client log: `GF2_Exilium_Data/LocalCache/Log/*.bin_c1`
(UTF-16LE).

## Tooling — captures, decoding, and where tools live

Tooling is **tracked** as of P264. One sub-folder per tool under [`tools/`](../tools/README.md); one page per tool
under [`docs/tools/`](tools/README.md). The code folder holds a pointer, the doc holds the design, the invariants
and the test plan — read the doc before using or changing a tool.

| Path | What | Status |
|---|---|---|
| [`tools/captures/`](../tools/captures/README.md) | **9 captures (18 MB) + 6 golden payloads** — the evidence set every tool self-tests against | committed |
| [`tools/capture/`](../tools/capture/README.md) | capture preflight/postflight — arm a session, refuse a worthless one | **spec** |
| [`tools/gf2cap/`](../tools/gf2cap/README.md) | decoder that reports **coverage**, not message count | **spec** |
| [`tools/framing/`](../tools/framing/README.md) | framing hypothesis sweep for `steam9`'s 344 KB stream | **spec** |
| `tools/ClientInspect/`, `X64Scan/`, `ClientIL/`, `IlProbe/`, `IlInjector/` | client analysis / injection projects — tracked for the first time (the upstream `tools/` ignore rule had been masking them) | as before |

Two facts established while assembling the fixtures, both measured rather than reasoned:

- **Every capture is pcapng**, including the eight named `.pcap` (`0a 0d 0d 0a`). Sniff the magic; a decoder that
  dispatches on the extension picks the wrong parser and it reads as a framing problem.
- **`encryptionByte = bodyLen >> 8`**, proven on four messages where `>>8` and `/255` disagree (`steam6`,
  `retail3`). `docs/gf2_encryption_logic.md` has been corrected; `MainMessage.cs:110` was right all along.

Which capture proves which claim is a table, not folklore: [`docs/tools/captures.md`](tools/captures.md). A claim
cites a committed fixture or it is labelled inferred.

## Hard rule: never inject into the Steam-managed install

**The rule.** `C:\Personal Programs\Steam\steamapps\common\EXILIUM` (Steam AppID 3308670) is the
store-managed copy. It is read-only for inspection and **must never be injected, patched or launched by
us**, and no file inside it modified. The only client this project drives is the standalone install at
`F:\Exilium Standalone Global\GF2Exilium\GF2 Game`.

**Passive capture is not injection (P266).** Observing the Steam client's packets with `pktmon`
([`tools/capture/`](../tools/capture/README.md)) reads frames already leaving the machine and touches nothing in
the process or its files — so it is allowed, and it is the main source of retail reference captures. What stays
forbidden is injecting into that client, patching it, launching it through our launcher, or modifying a file
inside it.

**Why injecting there cannot work — it fails silently.** The HaoPlay SDK authenticates through Steam: at
`_Login()` the patched process **exits by design** and Steam starts its own registered installation. That
second `GF2_Exilium.exe` never passed through the launcher, and Steam owns its lifetime and its files. So an
injection there produces no patched session — the game simply carries on unpatched — and there is nothing to
see: the exit is the documented handoff, not a crash, so a wasted injection looks exactly like a successful
one. Worst case it also hooks a binary the user never asked us to modify.

**The exact mechanism that caused the incident.** Two defects, both in `launcher/src/main.rs`:

1. The launcher started the target by **bare name** (`GF2_Exilium.exe`) with `lpCurrentDirectory = NULL`, so
   the real target was decided by whatever directory the launcher happened to be run from. Run it from the
   Steam library and it launched and injected the original installation instead of the working copy
   (`main.rs:24-27`).
2. The watch-and-inject loop matches on **process name** (`WATCH_EXE = "GF2_Exilium.exe"`, `main.rs:293`), so
   a Steam copy running alongside the standalone client is a valid match — and the loop was not calling the
   guard that already existed, so it injected there.

**What enforces it now.**

| Mechanism | Where |
|---|---|
| Target and working directory are absolute, never resolved from the CWD | `EXPECTED_TARGET`/`EXPECTED_DIR`, `main.rs:28,31` |
| `validate_target` rejects non-absolute paths, any name that is not `GF2_Exilium.exe`, **any path with a `steamapps` component** (every component, case-insensitive, checked *before* the directory test), and any parent outside `ALLOWED_PARENT_DIRS` (`EXILIUM`, `GF2 Game`) | `main.rs:101-147` |
| Validation runs on the **canonicalised** path, so junctions and `..` cannot smuggle the original past it | `resolve_target`, `main.rs:153-175` |
| The watcher re-validates `image_of(pid)` before `OpenProcess`, logs `skipping pid <n>: <reason>` and marks the pid handled | `main.rs:423-427` |
| Watch mode can be disabled entirely | `--no-watch`, `main.rs:452` |

**Standing rule for any new injection path** — a second launcher, a Frida session, a handoff watcher, a test
harness, anything:

1. It calls `validate_target` / `resolve_target` on the **resolved image path of the specific process**, not
   on a name it saw.
2. It **never matches on process name alone**. A name is a candidate filter at most; the path guard is the
   gate.
3. It never derives its target from the current working directory or from a relative name.
4. If it cannot resolve the image path, it refuses to inject rather than guessing.

Watch-and-inject stays enabled by default (`--no-watch` disables it) *because* it now goes through the same
guard; that guard is the condition of its existence, not an optional extra.

## Replaying a request instead of asking someone to test it

`python tools/replay/replay.py live <capture> --id <N>` logs in through the SDK (`POST /passport/mail_login`),
frames the captured `CS_*`, sends it to `127.0.0.1:7001`, reads our `SC_*`, and diffs it against retail's bytes.
Use it before every "does our reply look right?" question — it replaces relaunch-and-screenshot.

| Command | Use |
|---|---|
| `replay list <capture>` | which exchanges a capture holds (request id, reply id, sizes) |
| `replay extract <capture> --id N --out DIR` | payload pairs on disk, for repeated comparisons |
| `replay compare a.bin b.bin` | byte + keyed field diff between two payloads |
| `replay live <capture> --id N [--allow-state-change]` | full round-trip; **only `CS_Sync` is sent without the flag** |
| `replay verify [--live]` | 27 checks offline, 30 with a running server |

Measured on the starter account (P282): `SC_Index` is 7,918 B against retail's 14,442 B, but with `--shape` it
is **an exact structural match** (3 identical signature sets) — the gap is account data, not protocol.

`replay script <capture>` replays a whole request sequence on one connection. Its first run found a real gap:
retail's `SC_Sync` carries `active_time` (`f2`, counting 30, 60, …), ours omitted it entirely (6 B vs 8 B). Fixed
in P283 — `Connection.ActiveSeconds` feeds both `SyncHandler` and `LoginHandler`.

## Protocol coverage: 20 % of 960 routed requests

`python tools/coverage/coverage.py report` — measured P281:

| | |
|---|---|
| `MsgId.cs` | 2,294 members, **only 182 explicitly numbered** (2,112 auto-increment) |
| client `CS_` messages | 961 · routed **960** (99.9 %) |
| implemented handlers | **192 / 960 = 20.0 %** |
| enum members naming no proto message | 133 |
| proto `CS_` with no route | 1 (`CS_BattlepassGetUniqueQuestReward`) |

Highest-coverage families are 11xxx (guns/weapons/helix, 30.3 %) and 10xxx (session/stage, 28.9 %); lowest is
20xxx (3.4 %). Because ids are auto-numbered, **never quote an id without recomputing it** — inserting one enum
member renumbers everything after it.

## Reading logs: fingerprint first

`%LOCALAPPDATA%Low/SunBorn/EXILIUM/Player.log` is written by **both** installs — our standalone `F:` client and
Steam retail — because they share the company/product name. Unity keeps one file and the last run wins, so the
log you open may belong to a retail session that never touched our server. Measured in P280: 176 Steam paths
at 10:13, zero Steam and one `F:` path after our launcher ran at 10:22.

Always ask the file who wrote it:

```bash
python tools/ntrlog/ntrlog.py fingerprint "$LOCALAPPDATA/../LocalLow/SunBorn/EXILIUM/Player.log"
python tools/ntrlog/ntrlog.py exceptions  <same> --top 5     # grouped by stack signature
python tools/ntrlog/ntrlog.py server      <server log> --top 8 # unanswered CS_*, retry storms
```

Expected fingerprint for the build we emulate: install `F:/Exilium Standalone Global/…`, gate
`3.0.5400.0.0 channel 5` → *Darkwinter (standalone Global)*. `3.0.5388` + channel `10001` is Steam/Haoplay and
nothing in it is evidence about our server. `Player-prev.log` is the previous session (the other install, if
you alternated).

## Resetting the account to the starter account

**The starter account is a snapshot, not a description.** `scripts/starter-account.sql` restores uid 1 to exactly the
state the account was in when the snapshot was taken (captured 2026-10-28). Run it with the server stopped:

```bash
export PATH="/c/Program Files/PostgreSQL/16/bin:$PATH"
export PGPASSWORD=$(python -c "import json,re;print(re.search(r'Password=([^;]+)',json.load(open('NTRSimulator/appsettings.json'))['ConnectionStrings']['Postgres'],re.I).group(1))")
psql -U postgres -d ntrsimulator -f scripts/starter-account.sql
```

The script deletes every account-scoped row for uid 1 and re-inserts the snapshot with **explicit row ids**
(`OVERRIDING SYSTEM VALUE`), then re-seeds the identity sequences, so the restored rows are byte-identical — including
`Guns.WeaponId` pointing at weapon rows 2069/2070.

### What the starter account contains

| Table | Rows | Contents |
|---|---|---|
| `Guns` | 2 | Nemesis `1008`, Groza `1017` — level 1, grade 0, class 1, exp/energy 120, costumes `1100803` / `1101705`, all talent state empty |
| `Weapons` | 52 | `11009` (`.50 Nemesis`, OM50) on 1008 and `11023` (**OTs-14**) on 1017, each level 1 with `Weapons.GunId` = the **doll id**; the remaining 50 are unassigned gacha weapons (`GunId = 0`) as captured |
| `Items` | 24 | 22 stackables at **999,999,999** (Sardis Gold, Combat Report, Analysis Blueprint, Credit Token, Access Key, Basic Info Core, Collapse Piece, Targeted Access Permission, Redundant Pieces, Stock Boost Bar T1-T7, Transcription Conductor I-VI) plus two grants at the column maximum **2,147,483,647**: item `8307` (Focusing Crystal Cluster) and `131004` (Targeting Calibration Chip) |
| `Costumes` | 177 | every costume |
| `CostumeParts` | 338 | every accessory, captured from a live account (an older snapshot restored 327 and the login grant topped it up to `PartsListData`'s 338 — P155) |
| `GachaProgress` | 19 | `Step 0`, pity counters as captured (P248 measured 19; the earlier "18" here was stale) |
| `StageRecords` | 698 | the 666-row retail campaign baseline **plus the 32 Target Study missions** (271xx–274xx), so the ladder comes back already unlocked |
| `WeaponMods` | 11 | attachment instances exactly as they stood when the snapshot was taken |

Regenerate the snapshot after deliberately changing the starter definition:

```bash
python scripts/make-starter-snapshot.py          # regenerates scripts/starter-account.sql from live state
```

`Weapons.GunId` holds the **doll id** (`Guns.GunId`, e.g. 1008), NOT `Guns.Id`: `GunService.CreateDefaultWeapon` is
called with `gData.Id` (the doll id) and the client resolves the weapon's owner through it. A row id there leaves the
weapon screen showing `TEXTNAME` instead of the doll's name.

## Restarting game + server (the loop to use for every test)

Every change needs the server restarted, and the client relaunched through the launcher so the hook
re-injects. These exact commands are proven on this host; run them in this order.

```bash
# 1. stop everything (MSYS_NO_PATHCONV keeps PowerShell seeing native paths)
export MSYS_NO_PATHCONV=1
powershell -NoProfile -Command "Get-Process GF2_Exilium,launcher,NTRSimulator -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id \$_.Id -Force }"
sleep 3

# 2. build (with the processes stopped, otherwise the DLLs are locked and you get CS errors)
export PATH="/c/Program Files/dotnet:$PATH"
cd "C:/Personal Programs/NTRSimulator-main" && dotnet build NTRSimulator.sln | grep -E 'error CS|Build succeeded|Error\(s\)'

# 3. start the server as a TRACKED BACKGROUND PROCESS (never with a bare `&`)
#    terminal(background=true, command='bash "$HOME/AppData/Local/hermes/cache/scratch/p133/start-server.sh" <logpath>')
#    then health-check it in a separate call — the server needs ~16 s to bind:
sleep 16 && python -c "
import ssl,urllib.request
ctx=ssl.create_default_context(); ctx.check_hostname=False; ctx.verify_mode=ssl.CERT_NONE
print(urllib.request.urlopen('https://127.0.0.1/zone/gatelist?version=2.7.4330.0.0&type_id=3&game_channel_id=5', timeout=10, context=ctx).status)"

# 4. relaunch the client (launcher watches for the process and injects daiyan.dll)
cd "C:/Personal Programs/NTRSimulator-main/daiyan-patcher-0.2.0/target/release"
./launcher.exe > "<logpath>" 2>&1 &
sleep 8 && grep -c Injected "<logpath>"     # must print 1
```

Rules that save time:

- **Never** background with `&` inside a foreground `terminal` call — the tool rejects it. Use
  `background=true` for anything long-lived, then health-check separately.
- Killing the server between builds is mandatory; file locks produce ~14 phantom `error CS` lines.
- The client must be closed before editing anything it loads; the launcher re-injects on relaunch.
- After a restart, `grep` the new server log for the lines the change is supposed to emit — do not
  assume it took effect because the build succeeded.

## Fixed and verified in game this session

1. **Doll invisible after a draw** — the draw reply never refreshed the roster. Now sends
   `SC_Guns` + `SC_GunWeapons` after the save.
2. **Default outfits shown as locked** — owning a doll never granted its outfit. `CostumeEntity` is
   now granted with the doll (`Costumes` went 0 → 2).
3. **Refitting room dropped dolls; un-obtained list collapsed** — *root cause*:
   `LobbyHandler.HandleLobbyGetGunSetting` returned **every doll in the game** (`1001–1078`)
   regardless of ownership, so the client's "player's set" contradicted `SC_Guns` on every rebuild and
   it intermittently dropped an entry. Now built from `IInventoryService.GetPlayerInventory<GunEntity>`.
4. **Duplicates** — a second copy now grants 30 archive items instead of nothing; new dolls start at
   `Grade = 0` (was hardcoded 6); `HandleGunUpgrade` implemented (30 archives → +1 grade, cap V6).
5. **Banners vanishing by themselves (P131)** — not a payload defect. `SC_Sync.timestamp` is Unix
   **seconds**; the 30 s heartbeat sent **milliseconds**, so the client's server clock jumped ~1007×
   on the first heartbeat and every schedule window closed at once. The clock is now pinned in
   `StaticConfig.ServerTimeUnix` (`1779518860` = 2026-05-23, four days inside the advertised banner
   window), used by both the login bundle and `SyncHandler`; `NTR_SERVER_TIME` overrides, `/timewarp`
   still wins. Verified in game: banners persist.
6. **Gacha distribution (P132)** — character banners now draw at the disclosed **base** rates (Elite
   0.6 %, Standard doll 3 %, Standard weapon 3 %), the 10th access re-normalises over the three
   non-retired outcomes instead of cutting at an absolute 3 %, and pity is per banner (80 for
   characters) instead of a global 50. Free pulls, permanently open banners, no carry-over.

## Open issues

### Resolved — was deferred / brute-forced

- **Common Key node `#-02` (`1005007001`) — solved in P366, verified in game.** History: the client refuses a *click*
  on that node with "Must unlock all previous nodes" (IL2CPP, Phases 258–259), so the column was brute-forced for three
  phases by handing every doll the key and setting `f44` at login. What was missing was **field 47
  `is_all_talnet_unlock`**: it is what paints a claimed key node, retail sends it only for completed trees, and neither
  the mask bit nor `f44` alone has any visual effect. `TalentKeyClaims.Apply` now derives the whole column from a
  completed spine (activate the node, `f44`, `f47`) and clears it for unfinished dolls, so no key is granted at login.
  The remaining deviation is the interaction only: the server activates the node instead of accepting a click.
- Everything else about the rings — activation of ordinary nodes, per-slot install/uninstall, cross-doll installation
  of universal keys, live repaint — is real server behaviour and was verified in game.

_Full detail: `docs/neural-helix.md` §12 (status banner) and §13; audit Phase 262._

1. ~~**Banner disappears by itself after rendering.**~~ **Closed in P131** — the cause was the server
   clock, not the cumulative payload: `SC_Sync.timestamp` is seconds, the heartbeat sent milliseconds.
   Contract kept for reference: `SC_GetGachaCumulativeInfo.EMFOHMKKMKA` = `bannerId → KBDFEEOPPJK
   { GachaTimes: uint, Rewards: RepeatedField<uint> }`, filled by the shared `BuildCumulativeInfo(uid)`.
   The earlier suspicion that `4101` (`times 0`, `rewards 0`) was "treated as invalid" was **wrong**.
2. ~~**Pity mismatch**~~ **Closed in P132** — character banners use 80, the 50 belonged to a special
   banner type. Pity is now per banner in `GachaRules.PityFor` and read by the draw, the reply's
   `GachaRecord`/`GachaDetails` limits and `SC_Record.guarantee`.
3. ~~**`HandleGachaOnetime` unimplemented**~~ **Implemented** — single Access pulls share the same
   counter and now carry a non-null `Gacha` record so the result card cannot fault.
4. **Gacha result cards never render** — client `NullReferenceException` inside
   `COBJOAICOKI.BLMGMJOJNEB(PBABIMBONIA)`; suspect a null field on weapon drops, not bad ids.
5. ~~Archive item id assumed `doll*10 + 1`~~ **Wrong — fixed in P136.** The archive is
   `GunData.CoreItemId` (Groza 1017 → **4017**); `doll*10+1` pointed at ids that exist in no table and
   collided with real weapon ids. Existing phantom/inflated `Items` rows were repaired in P136.3.
6. ~~**Duplicate conversion in the result grid**~~ **Closed in P139.** The retail capture settled it: a
   converted duplicate sends `item_id` = the doll, `ext_items { CoreItemId: 30 }`, and **no `item_num`** —
   `item_num = 1` was what made the grid paint it as a real grant (NEW, no chip). Verified in game: chip
   renders, no NEW label, in both the reveal and the grid. Remaining sub-item: the 8th-plus-copy piece
   conversion (`tran_items { 47: 18 }`) is not modelled yet.
7. **Gacha sprawl** — `NTR_GACHA_MINIMAL=1` still suppresses the ~19-message side-effect batch, and
   `NTR_GACHA_COUNTERS` is still off.
8. **Accessory selection does not survive a relaunch — ACCEPTED as-is (P160).** All costumes and accessories
   are unlocked (P154/P155) and the doll's outfit persists across restarts (P156), but the three accessory
   slots (Headwear / Top / Legwear) come back as the costume's default combination. The client never reads the
   saved value back: `Gun.costume_parts` has **0 referencing methods** in `Assembly-CSharp`, and pushing
   `SC_GunCostumeParts` at login, on Barrack load and on sync all changed nothing (P157/P158). Decision taken
   in P160: accept, do not spend more on it. Revisit only if `Assembly-CSharp.dll.bytes_HUDll.u` (152 MB,
   packaged/not a PE) is ever decoded, or a newer client build behaves differently.
9. ~~**Battles have no player units**~~ **FIXED in P205 — the dolls deploy and combat is playable.** The cause was
   never the team payload: a GF2 main message with a **non-zero encryption byte** must XOR-mask the low byte of its
   length, and retail sets that byte to `body length >> 8`. The hand-built `SC_StageInto` path passed `0`, so every
   reply over 256 bytes was silently discarded (`CS_StageInto` retried 235+ times, `收到 into stage 消息` never logged),
   while the small experimental payloads passed and merely failed to spawn dolls — which is why the search kept
   chasing camp contents. Fix is three lines in `StageHandler.SendStageIntoRaw`; see the P205 section of the audit.
   Two further requirements, both verified: the stage's fields must be written in retail's order (`f9` camps before
   `f16`), and the reply must carry the **request's** sequence id, captured before the inventory query.
   **Closed in P206-P213:** the camp unit needs no captured data at all. The mandatory `f11` block is generated from
   the doll's own id (`f6` = `dollId*10000 + {0101,0401,0501,0701,0801}`, `f9` = 5110091, `f12` = 10000002), so every
   doll deploys with her own skills, and `f22` is built from `GunData` field 40 -> `PropertyData` (verified in game:
   Sakura 89/65/216, Soppo 97/62/240 match their rows exactly). The captured-doll table is deleted. Remaining limit:
   `PropertyData` rows are level-1 stats and every doll on this account is level 1, so level scaling, talents and
   weapon bonuses are not modelled.
10. **Client static analysis is blocked (P162.4).** The shipped `Codes/*.dll.bytes` are NOT the running code —
   `BattleDirector`, a string logged every frame, appears in none of the 34 assemblies. The runtime code lives
   in the `*_HUDll.u` hot-update payloads. This also voids P158's "0 methods reference costume_parts" claim as
   evidence; the live experiments remain the support for the accessory limitation.
0b. **Future dolls: modelled, clock-gated, and the gate stops at Cecilia (P243).** `NTR_SERVER_TIME` is
   pinned to **1793349000 (2026-10-30 12:00)** — one day past the rotation start. Stepping further shows
   Koleda `1079`, Asteria `1080` (unowned, fully modelled) and Cecilia `1082`, but **Eagletta `1081`,
   Agent `1083` and Colphne Doppelgaenger `1084` never appear at any date up to +210 days**, and the order
   is not the release ordinal. The eight current banners had their `end_time` extended +2 years
   (→ 2028-11-18) so the rail survives a forward clock; `GachaData.bytes.orig-backup` predates all edits.
   Full record: `docs/audit/06-phases-241-332.md` P243 and `docs/doll-release-order.md`.

0a. **Content gates on 3.0.5400 are date-driven (P242).** New dolls/banners appear only when the server
   clock is inside the table window; `scripts/run-server-global-3.0.cmd` pins `NTR_SERVER_TIME=1793349000`
   (2026-10-30 12:00) for that reason. Two server defects were also fixed and should be kept regardless:
   `SC_Index` type 10 is now derived from `GunData` × ownership (the literal ended at `1077` and hardcoded the
   old account's flags), and `SC_LobbyGetGunSetting` is pushed at login (the 3.0 client never requests it,
   the 2.7 one always did). The `us/GachaData.bytes` window patch is now redundant and can be reverted from
   `GachaData.bytes.orig-backup`.

0. ~~**3.0.5400 migration — client reaches the lobby (P241).**~~ **Login verified on 3.0.5400**: `CS_Login`
   answered, 175 sequenced packets, no download or force-update gates. The patcher needed a fourth profile
   (image `0x05E1C000`) and the server needed the official `ResVersion 3.0.5400.15024.28917`. **Still 2.7-era:
   the server's table set** — back up `bin/Debug/net8.0/Resources/Tables` (not in git, no table dir in the E:
   backup) before staging the 3.0 tables, and re-test every subsystem. Was: The client updated to
   `3.0.5400`; `GameAssembly.dll` is `SizeOfImage 0x05E1C000` (2.7 was `0x05740000`). The patcher had no
   profile for it and silently installed no hooks, which is why the client reached the real SDK hosts and the
   emulator saw zero packets. A fourth profile (`global-3.0.5400-mica-us`, make `0x3E7AB40`, set `0x3E72AF0`)
   fixes the redirect, and `scripts/run-server-global-3.0.cmd` clears the force-update gate. Blocked now on
   `LuaPack DownLoadFailed!` — the client never reaches the game socket, so no 3.0 protocol has been tested.
   Full record: `docs/audit/06-phases-241-332.md`.
11. ~~**Neural Helix activation does not survive a relog**~~ **CLOSED in P249 — fixed and verified in game.**
   The client does not rebuild activation from `talent_tree` (f46); it reads `Gun.DKKBDFJPOOA` (**field 51**), a
   packed `repeated uint32` bitmask of the doll's activated nodes (a 14-node doll reads `16383` when full,
   `1` with only her root). Retail never sends f46 at all — absent on all 39 dolls of `steam6`/`steam9` — which
   is why three replay channels failed. `Services/DollTalentMask.cs` now derives the mask from `TalentTree` and
   every `Gun` construction site sends it. The evidence needed a decoder fix first: the body length is
   XOR-masked, and the old decoder skipped every message ≥ 256 bytes, `SC_Guns` included. Record:
   `docs/neural-helix.md` §7.
12. **Dorm poses — CLOSED in game (P373, 2026-11-01).** *(Was: "still level-gated — OPEN".)* `SC_DormInfo` now
   carries the real per-doll map, yet Deep Sleep / Observing / Pondering stay padlocked on a level-60 doll. "Decorating"
   unlocking was the *wear this skin* condition, so it is **not** evidence that the level gate moved. The counter family
   is eliminated as the gate (`docs/player-counters.md` §5.7) — do not re-open it. Tracked with the rest of the
   Refitting Room inventory in [`refitting-room.md`](refitting-room.md) §3.
   **Correction (2026-11-01, P370).** The gate is identified: `SC_CountSection` type `Achievement` → `rewards` (P238),
   and `DollUnlockSections` has added every owned doll's dorm id **and** every `DormFormationData.unlockType` id since
   P365 — verified on the wire (`410171`/`410172`/`44001` in the login reply).
   **Closure (2026-11-01, P373).** The missing read happened and the poses are **unlocked**: every pose on every doll,
   on an account whose nine dolls are all **level 1**. The login `Achievement` section carries **84 keys** — 9/9 dorm
   ids, 18/18 pose condition ids, 56 Helix ids, `398052` — so presence alone satisfies the condition and the printed
   level was only the hint for an absent id. Counters stay eliminated, and the empty-`SC_DormInfo` A/B P370 proposed is
   **moot** (the populated reply was live throughout). No code changed. Record: [`dorm.md`](dorm.md) §5 and audit P373.
13. **Pattern Remoulder (Refitting Room) — CLOSED in P376 (2026-11-02).** *(Was: "OPEN, and now measured".)* The slot reads "Level 55" above the doll's level, so
   the panel's own lock is still unexplained. What the server does today, from
   [`refitting-room.md`](refitting-room.md) §1.6: `CS_GunRemouldingPlugins` (11162) answers **41 plugins hardcoded from a
   capture**, every `GunId = 0` and nothing persisted; `CS_GetGunRemouldingPluginLockPlan` (11171) answers a **placeholder**
   (`COFDFFJMNMA = false`, no rows); and **ten** messages of the remoulding family have no handler at all — plugin install
   (11164), decompose (11167), lock (11169), batch lock (11173), lock plan get/set/del (11175/11177/11179), batch belong
   (11181), core level-up (11158) and core belong (11160) — plus `GunTransform` (11197). Every one of those clicks hangs the
   client. `398052` is a display hint, not the unlock key.
   **Closure (P376).** The gate was the doll record's missing **`grass_group`** (`Gun.f55`), not a level: the screen prints
   `HintData[398052]`'s static text when the field is absent, and `idx` inside it is the *pattern* level. The panel now
   lists the account's Growth Data, the six slots equip/swap/Remove All/Quick Equip, and each action repaints — because
   the reply is **echo-only** (retail capture `steam3.0-5388-remoulding.pcap` proves nothing follows it). Subsystem page:
   [`remoulding.md`](remoulding.md).
14. **Affinity — implemented in P374/P375, with the family incomplete.** Gifts (21801), the level/exp model, the
   per-level item bundles, the level-9 override, the **Affinity Key** ring (11193) and the **Covenant** (21806, with its
   5 % endowment and hand ring) all work and are verified in game; the subsystem page is
   [`affinity.md`](affinity.md). Still open there: the direct-upgrade message (21808/9), event gifts (21803/4) and the
   reward-claim path (29050/29052); the bar at level 9 has not been read back; and neither the affinity nor the covenant
   bonuses are in the camp unit's f22 map (the refitting-room numbers are client-derived, combat still uses the base
   line).

15. **Combat — blocker 1 landed in P380; the 3.0 stat scale is unresolved and is the top open question.**
   The camp unit record now matches 3.0's shape (`f30` = 13 sub-fields including the four `f9` attachment
   slots, `f5`=36, `f10`=`ef028f02`; `f41` removed; `f62` = `f30.f11.f1`; `f3` from
   `StageConfigData.GunBirthPoints`). **What could not be done honestly:** retail's `f22` carries 26–27
   entries whose Pow/MaxHp/ShieldArmor are 5–7× the doll's `PropertyData` row. Three searches came back
   empty — no `PropertyData` row carries either retail triple (150,483 rows scanned), no `GunPresetData`
   row resolves to them, and the per-level family `1101<level>` is not them. `StatFields` was therefore
   **left at 14** rather than padded with constants whose meaning is unknown. Next evidence needed: one
   retail doll captured at **two levels**, diffing `f22` ids 1/2/4. Page:
   [`Combat-and-deployment.md`](Combat-and-deployment.md) §6 and §9; phase audit P380.

## Dead ends — do not retry

- Root `LocalCache/Data/Table/*.bytes` are **not read** by the client: deleting `CostumeData.bytes` changed
  nothing, no error, file not recreated. All table patching there was inert. **Scope: the root directory
  only** — the client reads the per-region copies (P147).
- Bundles are not a table source: GF2's XOR is invertible (`scratch/p138/gf2bundle.py`, key =
  `header ^ "UnityFS\0"+version`, first `0x8000` bytes), but all **8,055** bundles were decrypted and
  contain **zero** table `TextAsset`s and no `Skin_0001` marker.
- Completing `CostumeData` (53 → 104 rows) had **no effect**; pointing a doll at another doll's costume
  empties the entire room.
- `CostumeId = 0` is **not** "no outfit" — it breaks the refitting room outright.
- **Accessory persistence (P157/P158/P160):** do not retry `Gun.costume_parts` in the doll list, a pushed
  `SC_GunCostumeParts` (login, Barrack load, sync), or DB edits to `Guns.CostumeParts` as a way to restore the
  player's accessory choice. The client writes that field and never reads it; every channel was tried in game
  and the metadata scan agrees (0 referencing methods in `Assembly-CSharp`). Accepted as a limitation.
- Missing-table log noise (`500261`, `63408–63410`) belongs to `AchievementChallengeData` /
  `Rouge2ChipPoolData`; unrelated to dolls.

## Useful scratch tooling

| Path | Purpose |
|---|---|
| `NTRSimulator/bin/Debug/net8.0/NTRSimulator.exe` | server launch (content root must be that folder) |
| `scratch/p153/scan/` | metadata scanner: which methods reference a *member* by name (validated: 35 hits on the server's own proto dll) |
| `scratch/p153/scan2/` | same for *types*, e.g. "who references `SC_GunCostumeParts`" (found: nobody) |
| `scratch/p153/scan3/` | string-literal scanner — **broken** (returns 0 on a control); fix before trusting |
| `scratch/p135/table_probe2.py` | read `.bytes` tables into `(field, value)` pairs |
| `scratch/p137/fill_costumes.py` | append rows to a `.bytes` table (verified re-parse before swap) |
| `scratch/p138/gf2bundle.py` | decrypt / re-encrypt GF2 `.bundle` (XOR, lossless) |
| `scratch/p139/marker.py` | snapshot + diff the client log around a reproduction |
| `scratch/p140/save-backup/` | CSVs of the pre-reset save |
| `scratch/p142/gf2_capture.py` | decode a retail/emulator capture: pcapng or pcap → TCP → GF2 main messages → protobuf fields. Handles bare-IP frames from a TUN adapter |
| `~/mica-pull.pcapng` | retail ten-pull capture (V2Ray TUN, game host `172.65.178.147:7015`) — the source of the P139 contract |
| `patch_gacha_duration.py` (**repo root**, not scratch — `.gitignore` excludes any `tools/` dir; root is where `proxy.py` lives) | rewrite a banner's `end_time` in `us/GachaData.bytes`; dry-runs, backs up to `.bak`, re-parses what it writes (P147) |

## Resume here — 2026-10-24 session (Phases 139-147)

Everything below is verified in game unless marked otherwise. Full reasoning lives in
`docs/audit/` (index: `audit/README.md`) under the matching phase.

### The one thing not to get wrong

**The clock gates CONTENT, not just banners — dolls included.** Doll availability on `3.0.5400` is
date-gated by `SC_Sync.timestamp` exactly like a banner card: with the host clock before the rotation's
start (`2026-10-29 16:30`) the new dolls were absent from the refitting room in **both** tabs, and no table
or message change fixed it. `NTR_SERVER_TIME` set past the start made them appear (P242). Check
`SC_Sync.timestamp` against the table windows **before** touching tables — see the old note below.
**Do not pin the server clock to make banners behave.** `StaticConfig.ServerTimeUnix` now follows the host
clock, and that clock **selects the banner rotation**: the client carries the whole shipped schedule and lists
the entries whose window contains it. Pinning to 2026-05-23 (P131) made banners stop disappearing *and silently
froze the rotation on that week* — it showed Phaetusa/Alva/Dushevnaya while the live service runs Mityl/Liushih
on the identical client. `NTR_SERVER_TIME=<epoch>` is the intentional override for choosing a rotation.

### Landed and verified this session

| Phase | Change | Evidence |
|---|---|---|
| 139 | Duplicate doll drops match retail exactly: `item_id` = doll, `ext_items { CoreItemId: 30 }`, **no** `item_num` | grid shows the `30` chip, no NEW tag |
| 140 | Elite pool is curated per banner: rate-up + the seven standard SSRs (1015, 1021, 1025, 1027, 1029, 1033, 1043) | Mechty can no longer drop from the Phaetusa banner |
| 141 | Pity countdown is live: `limit - Elite-free streak` in `SC_Record.guarantee` and per draw | display moved 53 → 51, reset 80 |
| 142 | Lost 50/50 arms `GachaProgress.SsrUp`; next Elite is the rate-up, then the flag clears | guaranteed pull returned Phaetusa |
| 143 | Fortification sends the archive spend back; a spent-to-zero item is sent as an explicit `0` | verified on 1015, 1033, 1043 |
| 144 | Weapon drops create `WeaponEntity` instances + `SC_NewGunWeapon`, drop `relate` = instance id | 19 → 120 weapon rows |
| 145 | Rail is not server-controlled (7 tests) — superseded by 146 | — |
| 146 | The **clock** selects the rotation | real time → Mityl/Liushih appeared |
| 147 | A banner's **duration** is one `int64` in the client's region table; Mityl's window widened to 200 days | card reads "Ends in 199 days 23 hours" |
| 148 | Phaetusa's rules applied to the whole October rotation: featured dolls, per-banner Elite pool, all served | `pools E8+up1077`; 1077 and 1049 dropped; login map carries 4 banners |
| 149 | Weapon banners modelled ("Military Upgrade"): 0.7 % / 7 % / retired, 75 % rate-up, ramp 50→70, no dolls | `pools E8+up10773/S0/SW18/RW18`; 0 doll drops in 120; lost rate-up delivered the featured weapon next |
| 150 | **Every banner at once**: all 93 character + 93 weapon rows widened to 2028-10-23 | rail scrolls through the old banners, they render, "Ends in 729 days 23 hours" |
| 151 | Drops read from the client's own `GachaData` table instead of hand-written lists | `211 banners read`; login map carries 186 counters; `2001 -> 70` / `3001 -> 80` per type |
| 152 | Character rate-ups: `f30` is a decimal **string**, not a varint — every character banner had `up0` | `pools E8+up1076`; Soppo dropped, roster 22 → 23, pity reset |
| 153 | Re-runs closed: one card per character/weapon, newest run kept | 186 → 86 cards; `86 featured ids, 0 with >1 card`; server serves 86 |
| 154 | Every account owns every costume (login-time grant, `NTR_ALL_COSTUMES=0` disables) | `granted all costumes to uid 1 (25 -> 104)`, 0 errors |
| 155 | Costume accessories: separate inventory (`PartsListData`, 327 rows) granted at login, and index type 14 now reports `true` instead of `false` | `granted all costume accessories to uid 1 (0 -> 327)`, 327 distinct ids, 0 errors |
| 156 | Outfit choice persists: `HandleGunCostume` / `HandleGunCostumeParts` save `Guns.CostumeId` + `CostumeParts` instead of only echoing | build 0 errors, 0 ERR/FTL; costume verified in game |
| 157 | Accessories after relaunch — **open**. Encoding cracked (4 bits/slot, 1-based, head/top/leg); client never reads `costume_parts` (0 refs in `Assembly-CSharp`) | values `274/275/531/787`; every push ignored; speculative pushes reverted |
| 158 | Cosmetics dug to the bottom: client assemblies scanned with custom metadata tools (control-validated), 4 delivery channels tried live | `Assembly-CSharp` has **no type reference** to `GunCostumeParts`; accessory state is write-only in this build; options recorded (ilhook / hot-update payload / accept) |
| 159 | Login restored: trusted the `CN=127.0.0.1` cert (SAN `IP:127.0.0.1`) and attached it in `Program.cs`; Global env vars moved into `scripts/run-server-global.cmd`; `appsettings.json` now copied to output | `/passport/auto_login` 200, `CS_Login` served, 211 banners, 26 dolls, 0 errors |
| 160 | Cosmetics: accessory persistence **accepted as a limitation** (option 3 of 3), revisit triggers recorded | no code change; decision + evidence pointer in the audit |
| 162 | Target Practice (first battle): `HandleStageStart`, `HandleStageUsableGuns`, `HandleStageInto` implemented — arena, deployment and combat start work; **player dolls do not spawn** | `StageInto: … -> battle …`, client logs `[预部署] teamData … Gun count 0`; open |
| 163 | Battle team hunt: `SC_GetCustomFormation` filled from `GunEntity` (kept); `lineup_guns` keyed by deploy point (regressed the picker, **reverted**; combat start was never broken). Campaign 1-1 fails like Target Practice, so the gap is general | `CustomFormation: uid 1 -> 5 dolls …`; picker back to full roster; **battle still has no units** |
| 164 | Client instrumentation: proved the build is IL2CPP with stripped bodies + encrypted metadata strings; the client **log carries stack traces** (usable symbol map); `CS_StageResult`/`Next`/`Confirm`/`Exit` now answered | `Mapped MsgCsStageResult -> StageResultHandler.HandleStageResult`, 0 errors; `memscan` finds literals in 27 s |
| 165 | Client instrumentation: proved the build is IL2CPP with a metadata-only assembly and encrypted metadata strings; the **client log carries stack traces** (usable symbol map) | `memscan` finds literals in 27 s |
| 166 | **Captured a live retail battle** (Steam client 2.0.3936 via TUN + pktmon) and decoded it: player side = **1**, team travels in `StageBattle.Camps`, `UserSides` maps uid → side | `decode_capture.py` reads StageStart/UsableGuns/StageInto/StageResult |
| 167-172 | Side 1, `UserSides`, `PredeploymentComplated`, `FormationId` + `NeedSyncFormation`; formation reply verified in game as preset 1 "Default" | **"Preset Synced Default"** toast (turn colour is not evidence — corrected), still no dolls |
| 173 | Found `GoogIeProtobufOverwriteProtos=true` (build overwrites `protos/`) and that the camp-unit type is declared empty in the checked-in C# | set to `false`; camps now built on the wire |
| 174 | Hand-built `SC_StageInto` with a `camps` field via `SendRawMainMessageHexStream`; fixed msgId + body-length framing bugs that hung the client | builds, 0 errors; no visible change in battle |

> **Table trap worth remembering:** `GachaData` stores the featured doll (`f30`) as text, and the weapon
> featured (`f29`) as a `"5:10763,4:…"` string. Only ids inside the pool strings (`f22`/`f23`) are decimal
> text too — the numeric fields (`f1`, `f4`, `f7`, `f8`, `f11`) are the varints.

### Changing a banner's window (P147) — the procedure, proven

A card's *"Ends in D days H hours"* is `GachaData.end_time − SC_Sync.timestamp`, computed by the client
from its **own** table. The server cannot move it. The table is the region copy:

```
…\GF2_Exilium_Data\LocalCache\Data\Table\us\GachaData.bytes      (us = the standalone Global build)
```

`GachaData.bytes` exists **only** in the region dirs (`intl jp kr tw us vn`); the root
`LocalCache\Data\Table\` that `TableService` fills has none, which is why the server side never saw these
windows. `StaticTable.dll.bytes` (the P146.5 guess) holds no table values — only .NET type/field names.

```bash
# 1. close the client — it holds the table open and only re-reads it at startup
export MSYS_NO_PATHCONV=1
powershell -NoProfile -Command "Get-Process GF2_Exilium,launcher -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id \$_.Id -Force }"

# 2. dry run (prints the row before/after, writes <table>.patched), then install
cd "C:/Personal Programs/NTRSimulator-main"
python patch_gacha_duration.py 248001 $(( $(date +%s) + 200*86400 ))          # preview
python patch_gacha_duration.py 248001 $(( $(date +%s) + 200*86400 )) --apply   # backs up to .bak

# 3. relaunch through the launcher; the card picks the new value up at login
```

Facts that make the tool safe to reuse: header `f3` entries are `{key = (rowId−1)/10, {offset, length}}`,
records are `0x0A <varint len> <row>`, and the tool rebuilds every offset before installing then re-parses
what it wrote. Only `f8` changes. It refuses a row with no `end_time`.

Row `248001` in the `us` table, for reference: start `1791464400`, end **now `1810132380`** (2027-05-12
14:33 UTC), `ssr_times` **70**, Elite pool string `5:1077:1015:1021:1025:10…`, `f32` =
`MitylSSR01_GunGetShow` → **the featured doll is `1077`**.

### Open, with the exact next action

1. ~~**Register `248001` (Mityl).**~~ **Closed in P148** — and it did not stop at Mityl: all three character
   banners on the rail are registered (`ServedBanners` = `168001, 248001, 201001, 209001`), each with its
   disclosed featured doll (Mityl `1077`, Liushih `1072`, Cheyanne `1070`) and its own Elite pool. No pull was
   needed on Liushih's card: the dolls came out of `us/GachaData.bytes` (`f30`, `f32`, `f22`). The login
   guarantee map is now built from `ServedBanners`, so a new banner cannot be left printing "0 access(es)".
2. **Reviving an expired banner — the lever is located, the demonstration is not done.** The window is
   `GachaData.end_time` in `us/GachaData.bytes`, and P147 proved it is writable and honoured by the client
   (Mityl shows 200 days). To bring an expired banner back *alongside* the current rotation, widen its row's
   `end_time` forward instead of moving the clock — the expired cards already present in the table
   (`168001`/`162001` end `1780527599`, `169001` shares it) are the candidates. Steps 3–4 of audit P146.5
   ("anchor the schedule in `StaticTable.dll`") are superseded: the schedule is not in that assembly.
3. **`SC_PlanActivity` ids are fabricated.** Type 6 sends `63409/63410/63408`, type 5 sends `500261/50064`; none
   exist in any table, and the client logs `StcTableDataMap… 表ID:… 找不到` **546 times per session**. Replace with
   real ids or send empty lists.
4. **4101's pity limit.** Retail's `SC_Record.limit` says `{4001: 50, 4101: 50}`; we send 80. Unconfirmed either
   way — the 80 came from "character banners are 80", which is true of 168001.
5. **8th+ duplicate copies** should convert to Redundant Pieces (`tran_items { 47: 18 }`), not more archives.
   Needs a per-doll copy count (archives ÷ 30 already implies it) and a currency for item 47.
6. **Deviation, deliberate:** item grants use `SC_Items` rather than retail's `SC_UpdateItem { item_id, item_num }`.
   The `SC_Items` path is verified working; switching is a separate change with its own regression surface.
7. ~~**Weapon banners are not modelled.**~~ **Closed in P149** — `249001`, `202001`, `210001` now run a weapon
   engine: Elite 0.7 % / Standard 7 % / Retired 92.3 % base, 75 % rate-up share, ramp from 50 with an Elite
   guaranteed by 70, every-10th floor, no dolls in any pool, and 12/60 Redundant Pieces per rule 4. Two
   leftovers: **Withdrawal Receipts have no item id** (rule 4's 2 per retired weapon is logged, not granted —
   `GachaData`/`ItemData` carry no names and localization is not in the client tree we can read), and the
   Standard rate-up trio is split uniformly because the screen states only the group's 75 %.
8. **The every-10 floor is measured against the wrong counter (P149 finding, affects character banners too).**
   The disclosure says you cannot see ten non-Standard-or-Elite accesses in a row; the code forces the 10th
   access of every ten. Simulated: forced-every-10th gives Standard 15.1 % (characters) / 15.9 % (weapons)
   against disclosed 13.0 % / 13.6 %; a "no Standard in the last 10" model gives 12.1 % / 12.6 % — closer, still
   ~0.9 short. The fix needs a persisted Standard-free streak on `GachaProgress` (column + migration), so it was
   not folded into P149. Elite rates are unaffected and match to two decimals (1.89 % / 2.18 %).
9. **The draw reply still carries a ~230-entry canned `Guarantee` map** (`GachaHandler.cs` ~`:800` ten-pull,
   the single-pull twin below it) that `ApplyPityCounters` now overlays with the ~186 served entries — the same
   defect P145 removed from `SC_Record`, and pure packet weight. Mechanical deletion, but it edits the reply the
   client dereferences, so do it with a pull to verify.
10. **The card prints the limit, not the countdown.** With `SC_Record.guarantee[248001] = 60` the card read
   "80 access(es)", and it still read 80 after 130 pulls. P141 saw the number move on Phaetusa (53 → 51, reset
   80), so some surface does read the countdown — which one is unresolved. Also unresolved: the table's
   `ssr_times` is **70** for every character banner while this server sends `CharacterPity` **80**.
11. **Select banners (types 6/7) and skin gachas (type 9) are not modelled.** 16 + 4 rows are parsed but
   `GachaBanner.IsModelled` excludes them, so a pull there runs the default engine. The Select banners are a
   "choose one of the pool" mechanic, not a rate-up banner.

### Dead ends — do not retry

- **Editing `.bytes` tables in the *root* `LocalCache/Data/Table`.** Those are the **server's** download
  copies (`TableService` fills 1,526 of them, including `GachaTypeListData.bytes`). Deleting
  `CostumeData.bytes` there changed nothing. That does **not** generalise to the region directories: the
  client reads `LocalCache/Data/Table/<region>/*.bytes`, and P147 changed a banner window by editing
  `us/GachaData.bytes`. Corrected in P147 — the old wording of this entry ("if a table must change, the
  compiled `StaticTable.dll` is the target") is **wrong**.
- **`CS_Plan` type 22, `SC_GachaList`, the `SC_Record.guarantee` map, `ServedBanners`** — none of them add, remove
  or repoint a Procurement card. Measured, seven ways.
- **`GachaTypeListData` row removal** — no effect, and the first attempt was also internally invalid: the table
  header carries the row-blob length and must be rewritten (`scratch/p152/patch_table.py` does it correctly).

### Server clock sanity

`SC_Sync.timestamp` is **seconds**. Milliseconds there advanced the client's clock ~1000× and closed every
window (P131). Anything that writes this value must stay in seconds.

---

## Resume here — 2026-10-27 session (Phases 220-228)

### Where things stand

The Neural Helix is **half working**: claiming the Common Key and activating nodes both work end to end, and the
Remolding/Refit screen renders correctly. The blocker is the client-side **level gate** on later nodes.

| Phase | What landed | Verified by |
|---|---|---|
| 220-223 | Neural expansion (`HandleGunClassUpdate`), starter materials (conductors 8328-8334, blueprint 8301), expansion animation is client-side | `GunClassUpdate: doll 1017 expanded to class 2` |
| 224 | Helix/remolding handlers were placeholder capture data, not a level bug | handler inventory |
| 225 | `IsAllTalentUnlock` is the unlock switch; Claim = `CS_GetGunPublicSkillItem` -> `SC_GetGunPublicSkillItem` | Common Key claimed in game |
| 226 | `Gun.WeaponId` is the weapon **row id**; two dolls pointed at another gun's weapon | 0 mismatches across 28 dolls |
| 227 | Capture decoding fixed; retail's talent block recorded; the fake talent state reverted | capture decodes with 0 misaligned bytes |
| 228 | **Activate Node implemented** — reply needs `FKOIBNPGCME`, not the deprecated `level`; conductors = 9006-9011 | Groza 1-02 activated and stayed lit |

### Open, with the exact next action

1. **Neural Helix level gate.** Groza is level 60 and node 2-02 still says "Doll reaches level 20". Eliminated:
   `level`, `authLevel`, `grade`, `gunClass`, `exp`, weapon level, `TalentTree`, key items, public talent items, and the
   retail talent block. **Next action:** capture a retail session where a node is *actually activated* (retail Papasha
   can do this at Lv20) and diff `SC_GunTalentLvUp` + the following `SC_Guns`. Decoder is ready.
2. **Material costs are not charged** on activation or level-up — deliberate, but if costs are wanted later,
   `HandleGunTalentLvUp` is where to deduct conductors 9006-9011.
3. **Talent state is not modelled.** `f42/f43/f45/f51/f52/f59` are the fields retail uses; a legit implementation needs
   per-doll key ownership persisted and granted on acquisition, not hardcoded. The columns already exist on `GunEntity`.

### Dead ends — do not retry

| Don't retry | Why it fails |
|---|---|
| Hardcoding the doll's talent block (`f42` 3 keys + `f43` 3 plug-ins + `f51` constant `16383`) | Keys appear in the Key screen, but the level gate stays red **and** it breaks something else. Reverted in P227. |
| Populating `Gun.TalentTree` (f46) to unlock nodes | Retail never sends `f46` at all; the client ignores it. Every experiment built on it was meaningless. |
| Filling `SC_Guns.IOEOJAFMAMG` | It is a **second collection merged into the roster**, not a lookup map — every doll appears twice. |
| Rewriting `Guns.WeaponId` to stc ids (`10131`-`11054`) | The column holds the weapon **row id** (`weapon.Id`); rewriting breaks every doll's weapon link. |
| Trusting a pcapng's linktype | TUN captures are **bare IPv4** under a fake Ethernet linktype — three captures looked empty for this reason. `gf2cap.py` handles it. |
| Decoding a capture whose packets are all port 443 | The session went out over TLS; nothing is recoverable. Dump a port histogram first and abandon it. |
| Reading the level gate off any field | `level`, `authLevel`, `grade`, `gunClass`, `exp` (incl. 5,000,000), weapon level, `TalentTree`, key items, public talent items and the retail talent block are all eliminated. |

### Tooling

| Path | What |
|---|---|
| `scratch/p153/gf2cap.py` | pcapng/pcap -> bare-IP-aware TCP reassembly -> GF2 main messages (BE bodyLen + XOR length) |
| `~/mica-pull.pcapng` | known-good retail capture used as the decoder's sanity check |
| `scratch/p153/scan_obj.py` | finds live `Gun` objects in client memory (`id, timestamp, level, class, costume, parts, grade, energy`) |

## Resume here — 2026-10-29 session (Phases 229–240)

**Changed this session**

| Commit | What |
|---|---|
| `7324a3e` | P238 — Helix unlock: each doll's condition ids go into the `SC_CountSection` achievement map (verified in game) |
| `17b2a68` | P240 — activation deadlock, phantom rewards, `TalentTree` persistence; new `docs/neural-helix.md` |
| `650cf71` | P240 — retail reply bytes corrected to the verified decode |
| `27647aa` | docs — audit split into `docs/audit/`, `docs/README.md` added |
| `5cc444e`, `757fa6d` | docs — pre-split capture notes marked provenance-unknown |

**Verified working in game**

- Gated Helix nodes are clickable — the achievement map is the gate, not a level comparison.
- "Activate node" activates, charges the cost and applies the effect.
- Phantom rewards gone: `FKOIBNPGCME = [level]`, not the nine-digit point id, on both reply paths.
- Activation reaches the database — the ids come back in the next login's `SC_Guns`.

**Open, in priority order**

1. **Relog restore of Helix activation** — the blocker. Cheapest test: set `is_all_talnet_unlock` (field 47) on
   **one** doll and relog. Second: dump our outbound `SC_Guns` bytes and hand-decode field 46 — the log prints the
   proto object, not the wire form.
2. Dorm pose gate and Pattern Remolder — see Open issues 12 and 13.
3. Do **not** replay activations more than once per login until the restore mechanism is understood: field 5 is
   what makes the client pay node rewards.

**Standing rules** — run fully offline, launch via `scripts/run-server-global.cmd` and `scripts/run-client.cmd`,
and never drive or capture the in-game UI: change, restart, then ask the user to test.

## Resume here — 2026-10-29 (Phase 241, 3.0.5400 migration)

**State:** client at `3.0.5400`, patcher fixed, SDK handshake reaching the emulator, game socket never opened.

| Commit/file | What |
|---|---|
| `daiyan/src/rvas.rs` | new profile `global-3.0.5400-mica-us` — image `0x05E1C000`, make `0x3E7AB40`, set `0x3E72AF0`, policy `GlobalMicaUs` |
| `daiyan/src/util.rs` | `IMAGE_SIZE_STANDALONE_GLOBAL_3_0` |
| `scripts/run-server-global-3.0.cmd` | 3.0 version advertisement, empty `MUST_UPDATE_*` |

**Verified this phase:** injection now installs hooks (SDK endpoints `/configs/5`, `/zone/gatelist`,
`/zone/client_res_v1`, `/client_config`, `/zone/collect_res` all answered 200 by the emulator); the
force-update box is gone; the client logs `二进制版本号是3.0.5400.3300`.

**Result: lobby reached.** `CS_Login` (10001) at 13:06:33, then `CS_ChangeLanguage`, `CS_GetPrefaceRecord`,
`CS_StageRecord`; 175 sequenced packets, zero download failures, zero message boxes. User-verified.

The last gate was the pack download: `ResVersion` must be the **official** `3.0.5400.15024.28917`. The
client's own `GameConfig.CacheResVersion` has `0` in the fourth segment and produces
`Unknown error occurred during download` at `0.00MB/0.00MB` with `LuaPack DownLoadFailed!`. Fetch the value
from `/zone/client_res_v1` rather than reading the client's config.

**Do not:** start the server with `scripts/run-server-global.cmd` (2.7 versions) against this client — it
forces an update prompt. Do not assume the Helix/dorm/remolding findings carry over by id: the tables were
rewritten and condition ids moved.

**Next after this:** ~~stage the 3.0 tables into the server~~ — **done, verified 2026-10-29**: all 1,572 root
tables in `NTRSimulator/bin/Debug/net8.0/Resources/Tables` are md5-identical to the client's
`LocalCache/Data/Table` set, `SquadTalent*`, `GunData`, `GunClassData`, `DormFormationData` and
`TalentKeyData` included. Then re-test each subsystem in game.

### Phase 242 — the date gate (do this first next time)

1. Print `SC_Sync.timestamp` and compare it to the window in the table (`GachaData.start/end`, and the
   doll's availability). A rotation that starts later today reads as "everything missing".
2. `NTR_SERVER_TIME=<epoch>` in `scripts/run-server-global-3.0.cmd` is the lever; no system clock change needed.
3. Only then look at tables or messages. This phase burned three layers (banner list, costume table, index
   literal) on a symptom a single clock comparison explains.

---

## Resume here — 2026-10-29 (Phase 249, Neural Helix relog restore)

**State:** activation survives a relogin, verified in game on `3.0.5400`. Stack unchanged: server from
`scripts/run-server-global-3.0.cmd`, client via `scripts/run-client.cmd`.

| What | Where |
|---|---|
| The restore field is `Gun.DKKBDFJPOOA` (**51**), a packed bitmask of the doll's activated nodes | `docs/neural-helix.md` §7.1 |
| Bit index = node ordinal by ascending point id (Groza `19` = root, 2-01, 3-01) | §7.2 |
| The decoder that hid it: body length is XOR-masked, so the old one dropped every message ≥ 256 B | §7.3 |
| Fix: `Services/DollTalentMask.cs` + `ProtoExtensions.ToProtoGunCharacter(gun, tables)` + 6 call sites | §7.5 |
| Why the three earlier replay channels could not have worked | §7.4 |

**Do not re-try:** replaying `SC_GunTalentLvUp` at login or on `CS_PublicTalentSkillItems`; populating
`talent_tree` (f46 — retail never sends it); or setting `is_all_talnet_unlock` (f47) to make nodes appear. The
mask replaced all three.

**Next, in order:**
1. Activate a **second** node on the same doll and relog — the multi-bit path is proven against retail's bytes,
   never by a click (our account has only ever had one node active).
2. The level-gated text (dorm poses, Pattern Remolder) is a *separate, still-open* mechanism. It is not
   affected by P249 and the counter family is eliminated; the next lever is a retail capture of that screen.
3. Unhandled Helix messages still hang the client until answered: `GunSpTalentLvUp` (11187),
   `PublicTalentItemLevelUp` (11191), `LockGunPublicTalentItem` (11189), `GunTalentReset`.

**Account state as left by this phase:** Groza `1017` level 30 / class 2, `TalentTree {"1005001001": 1}`,
`IsAllTalentUnlock` false; items 2 and 9006 reduced by her node's cost; everything else at the starter
snapshot. Server log for the run: `scratch/p249/server-p249.log`.

## Resume here — 2026-10-29 (Phases 258–260: Neural Helix key system)

**State:** the Helix is functional end to end except the Common Key node's own activation, which is a documented
client-side dead end.

| Area | Status |
|---|---|
| Node activation, persistence, live repaint, cost accounting | working (P249–P253) |
| Fixed Key install/uninstall (field 42, 3 slots) | working (P260) |
| Expansion / Peak Key install/uninstall (field 52 + `IsPeakTalentKeyInstalled`) | working (P260) |
| Common Key claim + inventory presence | working via `SC_PublicTalentSkillItems` (P259) |
| Common Key **node activation** (`#-02`) | blocked — client refuses with "Must unlock all previous nodes"; rule is in protected IL2CPP code, unreachable offline (P258) |
| Common Key install/uninstall | **open** — deferred at the operator's request (P260) |

**Traps recorded so they are not repeated:** untracked entities from `inventoryService` make `SaveChanges` a no-op;
install and uninstall share one message so key state is a toggle; `SC_NewGun` does not repaint the key ring,
`SC_Guns` does; field 52 is the Peak key, field 42 fixed, field 43 universal.

**Docs:** `docs/neural-helix.md` §12 (the key column and the blocker) and §13 (install/uninstall mechanics);
audit Phases 258, 259, 260.

## Resume here — 2026-10-29 (Phases 261–263: the three key rings)

**Where it stands:** all three rings work in game — activate nodes, install/uninstall a Fixed, Common or Peak key in
any slot, install a *universal* key on a doll other than its owner, and every screen repaints live without a relog.
Build 0 errors / 80 warnings (project baseline). Committed and pushed as `a9f8958` (Phases 261–262); Phase 263 follows in the same session.

### The protocol facts that cost the most to learn

| Fact | Detail |
|---|---|
| `SC_GunTalentLvUp` field 5 (`FKOIBNPGCME`) is the **activation mask**, not a level and not a node id | retail's lone capture (`2a 01 01`) was ambiguous because that player had one node. Send `DollTalentMask.Build(...)` on **every** path, including refusals |
| Install vs uninstall on msg **11141** differ only by payload | install `{gunId, slot, publicTalentSkillItemUid}`; uninstall `{gunId, slot}`. `slot` is zero-based. Answer **both** — a silent `return` hangs the client forever |
| Common Key family is **universal** | any doll may install any type-2 key (retail doll 1069 holds `901044` = doll 1044's key). Fixed and Peak are doll-bound |
| Peak key lives **only** in `Gun` field 52 | never in `SC_PublicTalentSkillItems` — retail lists 0 of 119 ids in the 920xxx range. Listing it made it selectable for Common slots |
| The account key list must be re-pushed after every key change | it is otherwise fetched on request only, so the store room kept showing "Already Equipped on Groza" |
| Replies must describe **persisted** state | `db.Entry(gun).Reload()` before replying; the in-memory array and the database disagreed and the ring followed the database |
| A universal key is **one instance in one ring** | installing it elsewhere must clear the old doll's slot **and** push `SC_Guns` — the ring renders from the doll record, so the doll that lost the key needs a repaint just as much as the one that gained it (Phase 263) |

### Deferred / brute-forced (superseded by P366)

This block described the state before P366: the Common Key **node** `#-02` could not be activated, and the key was
force-granted with `f44` so the column read *Claimed* while the node bit stayed off. **That is fixed** — see the P366
CONTINUE-HERE block at the top of this file and `docs/neural-helix.md` §12. The interaction is still derived rather than
clicked, and that is the only part that remains a deviation.

### Next action when work resumes on this system

The remaining unhandled Helix messages: `GunSpTalentLvUp` (11187), `PublicTalentItemLevelUp` (11191),
`LockGunPublicTalentItem` (11189), GunTalentReset, and the Fortification tab. None were touched in 261–262.

## Resume here — 2026-10-29 (Phase 264, tooling)

**State:** no gameplay work this phase. `tools/` is now tracked and the capture pipeline has documentation but
**no implementation**. Nothing was built, restarted or launched, and no account state was touched.

| What landed | Where |
|---|---|
| `tools/` un-ignored, one folder per tool, build output still excluded (`tools/**/target/`, `*.rlib`, `*.rmeta`) | `.gitignore` |
| 9 captures + 6 golden payloads, with a manifest saying which claim each proves | `tools/captures/` |
| per-tool docs (fixed 8-section skeleton) + index + status vocabulary | `docs/tools/` |
| map fixes: era `06` was missing from two tables and both said "append to `05`"; `audit/README.md` claimed 23–24 chapters for a file holding 17 and had six wrong line anchors | `docs/README.md`, `docs/audit/README.md`, `docs/global-compatibility-audit.md` |
| transport doc corrected: `enc = bodyLen >> 8`, measured on four messages | `docs/gf2_encryption_logic.md` |
| broken link `neural-helix-activation.md` → `neural-helix.md` | `docs/doll-levelling.md` |

**Next action, in order** (each ships its fixture test before it is used on new data):

1. `tools/capture/capture.py` — the arming tool. It is first because every later conclusion depends on the input
   being valid. Open blocker to settle before code: `pktmon` needs an elevated shell, and the tool must refuse
   loudly rather than silently no-op.
2. `tools/gf2cap/gf2cap.py` — decoder with the **coverage verdict**; its self-test is the six goldens plus the
   documented `steam6` figures (345,694 B / 242 messages / 134 encrypted).
3. `tools/framing/framing.py` — control on `steam6` first, then the verdict on `steam9`.

**Do not** re-derive the framing by hand, and do not trust a decode that reports messages without a coverage
number — that is precisely the defect (`final_decode.py`, P249) the tool exists to end.

**Standing rules unchanged:** run fully offline; only the standalone Darkwinter client is ever driven; the agent
launches the client itself but never drives or captures the in-game UI; one variable per live test; a restart is a
user test.

## Resume here — 2026-10-29 (Phase 265, the capture tool)

**State:** `tools/capture/capture.py` is implemented. Self-test **18/18**, and `self-test --plumbing` drove real
pktmon over the physical adapter (5,372 frames, 0 drops) and correctly returned *unusable*. Nothing was built,
restarted or launched; no account state touched.

| What it refuses | Why |
|---|---|
| any client whose image path contains `steamapps` | the Steam copy is reference-only; proven live against pid 10540 |
| a client with only loopback peers | pktmon cannot see loopback — that is the emulator or the system proxy |
| a client with no established game socket | title screen / not in game |
| an adapter id not resolved in this run | it changes on every V2Ray restart |
| a stale armed session | one capture at a time |
| counters that do not move | nothing is arriving, so any verdict would be fiction |

**First session to run** (needs a retail-reachable client, i.e. not the emulator loop):

```bash
python tools/capture/capture.py probe            # expect READY, or a named refusal
python tools/capture/capture.py arm --name <what you are capturing>
python tools/capture/capture.py mark "dorm screen"   # at each screen, as you reach it
python tools/capture/capture.py stop             # verdict: usable / partial / unusable
```

**Not yet verified:** the live `arm → mark → stop` round trip with a standalone client. Every step is proven
individually (including real pktmon), but the session-file path with real game traffic is untested — say so in any
write-up until it is.

**Next after that:** `gf2cap` — the tracked decoder with a coverage verdict, self-tested against the six goldens
and the documented `steam6` figures (345,694 B / 242 messages / 134 encrypted) before it is pointed at anything
new.

## Resume here — 2026-10-29 (Phase 266, Steam capture + the ExitLag blocker)

**State:** `tools/capture/capture.py` — **26/26** assertions. The Steam retail client is an accepted capture
target (`reference_only: true`); the adapter comes from the peer's route; a loopback refusal names the process
that absorbed the connection. **No game traffic has been captured yet.**

| Question | Answer, with evidence |
|---|---|
| Can we capture the Steam client? | **Yes** — pktmon is passive; injecting/patching/launching it stays forbidden (handoff §Hard rule) |
| Which adapter? | **The route's.** Retail gate `47.253.141.106` → if2 → Intel I225-V; `WireSock` was Disconnected. A tunnel-first guess would have captured nothing |
| Why did the live attempt refuse? | ExitLag relays the game socket: client `→ 127.0.0.1:9896` (ExitLag pid 14068) `→ 94.242.197.89:38255` / `103.253.37.2:50590`. The GF2 plaintext never reaches an adapter |
| Is ExitLag ever capturable? | **Open.** `steam3` was an ExitLag session (1,040,358 packets, 884 drops) — one of its modes does surface traffic. Do not generalise from the mode in use today |

**To get the first real capture:** close ExitLag, log the Steam client in, then

```bash
python tools/capture/capture.py arm --wait-peer 300 --name steam-retail
#   play the screens you want; mark them as you go:
python tools/capture/capture.py mark "helix"
python tools/capture/capture.py stop
```

`--wait-peer` arms the moment the game socket appears, so the capture starts at the login rather than after it.
If the verdict says **unusable** with 0 GF2 messages while counters moved, the adapter was wrong — re-run with
`--comp <the other id>` before concluding anything about the client.

## Resume here — 2026-10-29 (Phase 271, both tools finished: capture + gf2cap)

**State:** the pipeline works end to end. A Steam `3.0.5388` session on **V2Ray TUN mode** was captured on the
Xray Tunnel adapter: **1,467,622 packets, 0 drops, 74 s of game traffic, 65 messages / 22 ids / 100 % coverage**,
and it contains **a full battle cycle** (`StageStart → UsableGuns → Into → Result → Next`, twice).

**The proven recipe — this is what to repeat:**

```bash
python tools/capture/capture.py probe        # must say READY: peer + "route → component 68 (xray_tun)"
python tools/capture/capture.py arm --name <label> [--wait-peer 300]
python tools/capture/capture.py mark "dorm"  # at each screen you care about
python tools/capture/capture.py stop         # verdict: usable / partial / unusable
```

| Requirement for a usable capture | Why |
|---|---|
| V2Ray **TUN** mode (or no VPN) | the client's plaintext must cross a capturable adapter; a relay (ExitLag, system proxy) terminates it on loopback |
| `probe` says **READY** | it has already checked elevation, install kind, game socket, adapter, and stale sessions |
| capture the adapter the **route** names | on this host retail goes via `xray_tun` (component 68); the physical NIC only carries the encrypted tunnel |
| expect ~18 MB/s on the TUN | 1.3 GB in 2.5 min; other traffic dominates — everything off the game port is discarded by the scan |

**Evidence now in the repo:** `tools/captures/steam3.0-5388-battle.pcap` (32,868 B, the 81 game-port frames) and
three 3.0 goldens — `msg_10307_3.0-5388.bin` (`SC_StageInto`), `msg_10305_3.0-5388.bin` (`SC_StageStart`),
`msg_20038_3.0-5388.bin` (a counter push). Full capture: `~/gf2-captures/20261029-220153-steam-tun-live/`.

**Hardened in P268:** `arm` installs a **port filter** by default (`pktmon filter add ntr-game -t tcp -p <port>`)
— the TUN carries ~18 MB/s and the log is **circular**, so an unfiltered long session silently keeps only its
tail. `arm`/`status` now print a measured rate and the minutes of headroom; `--no-filter` restores everything;
`stop` removes the filter. Also settled: `All counters are zero.` is a zero (not unreadable), a pre-allocated
`.etl` is not throughput, and an idle client is reported as idle rather than as a broken decode.

**`gf2cap` is also finished (P271).** `tools/gf2cap/gf2cap.py` — `decode` / `ids` / `streams` / `verify`, exit
`0` ≥ 99 % coverage, `1` 50–99 %, `2` below or a failed assertion. **11/11 fixtures pass `verify`**, and it
decodes `steam9` at 100 % coverage with 0 holes, which closes the gap that `framing.py` was written for
(that tool is now deprioritised). It is the only decoder in the project: `capture.py`'s private copy was
deleted, so `capture.py stop` and `gf2cap decode` agree by construction.

Hole tolerance is no longer a promise (P272): `tools/captures/steam6-hole.pcapng` is `steam6` with one
1,424 B server segment removed, and `verify` asserts the loss lands at byte 172,195 with 1,424 B, that ≥ 230
server messages survive, and that coverage stays ≥ 90 %. Holes are read from **TCP sequence continuity** —
they were previously inferred from parse failures, which located this loss 11 kB late.

Corrections it established, all recorded in `EXPECT` with notes: steam6 is **241 messages / 133 encrypted**
(not 242/134); `steam9` and `retail6` are **not** partial; `steam8` is a full session, not keepalives.

**Battle structure (P273–P278) — the equipment question is settled.** `core.f30` is the equipment block:
`f6` = six fixed-key slots, `f8` = three common/universal keys (`920xx` common, `901xxx` universal, with the doll
id in `f3`), `f9` = four attachment slots (3.0 only; absent as fields in 2.7). All exist on every doll and are
**empty** when nothing is equipped — proven on one level-3 doll in three states (nothing / 3 keys / 4
attachments). `f44/f47/f53/f55/f57` are **level-gated**, and every alternative is eliminated: keys, attachments,
and **fortification** (that doll is V6 and has none of them). `f53 = 11` and `f57.f1 = 257` are identical across
four level-60 dolls, so they are capacities/flags, not per-doll progress; `f55.f1/f3` vary and are unattributed.
Threshold is in (20, 60]. `f62` = `f30.f11.f1` in all samples and is doll-intrinsic, not equipment-derived.

**Battle structure (P273–P275).** The per-unit growth is **equipment, not level**: `core.f30` is an equipment
block of fixed slot arrays — six `f6` fixed-key slots (`f1` = key id, `f4` = doll), three `f8` universal-key
entries (`f2` = 901xxx key id, `f3` = doll), four `f9` attachment slots (`f1` = slot id), plus `f11` per-slot
contributions. Every slot exists on every doll and is **empty** at low level; 3.0 added the four `f9` slots
(2.7 has none). Our `BuildRecordTail` emits six empty slots and no `f8`/`f9`, i.e. it reports "no keys, no
attachments" even for dolls whose keys are in the database. Also: `f62` is a value equal to `f30.f11.f1` in
all 12 sampled units, not a schema marker; `f22` is 27 entries in every 3.0 unit (the earlier 108 was a
cross-unit total).

**Battle structure (P273–P274) — earlier summary.** The 2.7 camp map holds on 3.0: `camps` = f9, unit = wrapper with `f1` = doll
record, and the record's outer fields are unchanged. Genuine 3.0 changes at comparable level: talent block
`f30` 7 → 13 entries (adds `f5`, `f9`, `f10`), stat map `f22` 14 → 26 entries, `f41` removed. **Not** version
changes, despite P273: `f11 auto` and `f21 formation_id` are conditional (a manual 3.0 battle omits both), and
`f44/f47/f53/f55/f57` are level-gated. Record sizes: ≈280 B (2.7) → ≈400 B (3.0 base) → ≈1,065 B at level 60.

**Next:** diff the 3.0 `SC_StageInto` against `dw.pcap`'s 2.7 payload — the camp field map we use was reverse
engineered on 2.7/2.0 and has never been checked on 3.0. Then identify `21917` (12,447 B) and `21935`
(1,537 B).
