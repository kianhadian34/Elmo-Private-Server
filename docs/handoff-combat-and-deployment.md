# Handoff — Combat and deployment

**Read this first; it is the short version.** The long form is [`Combat-and-deployment.md`](Combat-and-deployment.md);
the phase-by-phase history is [`audit/`](audit/README.md). This page is what a new session needs to resume in one read.

| | |
|---|---|
| **State as of** | Phase 475, branch `main`, tree clean, 0 ahead / 0 behind (`86e6395` = code, `77820b5` = this docs pass) |
| **Running build** | P475 (`f6` skills + **module tail**, core `f6` grade, `f31` class, `f12` key skills). `dotnet build NTRSimulator.sln` → **0 errors** |
| **Server** | up, `GameServer listening on port 7001`, 0 errors; launched with `scripts\run-server-global-3.0.cmd` |
| **Client** | Darkwinter standalone, launched with `scripts\launch-client.cmd`; connected to 7001 |
| **Bottom line** | **Doll stats, attachments, all 16 set effects, weapon effect/trait/imprint and fixed keys all work and are verified in game.** Nothing in combat is known-broken. What remains is coverage no one has tested (dispatch system, battle channel, Growth Data plugins) and one unexplained `f12` tail. |

### Resume here

P468–P475 closed fixed keys. The mechanism is worth knowing before touching this block again:

| part | field | what it does |
|---|---|---|
| presentation | core **`f42`** | lists the installed keys — makes the client *draw* them |
| execution | skills **`f12`** | `10000002` + each installed key's `BattleSkillId` — makes the client *run* them |
| modification | skills **`f6`** tail | the **module** skills that turn "modify Guide to Victory" into reality — `GunGradeData[gunId*100+grade].f5` + the `ReplaceSkillData` replacement's own module |

All three are required; one alone changes nothing. Verified end to end in game (P472 index key, P475 the two skill-modifying keys).

**Next, pick one:** the unexplained `f12` tail (`xxxxxx908`/`907` ids — likely universal-key skills); fortification-driven ability levels (`…0403`-style ids from `GunGradeData`, a real system, not a test lever); Growth Data plugins (`f30.f6`, operator-parked); Dispatch Room (operator-parked); the battle channel (only if battles ever become server-validated).

---

## 1. What works, in one table

| System | State | Evidence |
|---|---|---|
| Stage enter / deploy / battle | **works** | `StageInto` → camp → `f30` record; dolls deploy and fight |
| Doll base stats (Attack / HP / Defence) | **works, verified** | 33/33 figures exact across levels 1–60 and all 5 expansion classes |
| Weapon flat + weapon % | **works** | Soppo's card 1502/881/3008 vs room 1501.20/880.95/3007.20 |
| Neural Helix flats + 12 % global | **works** | Groza, tree `1005`; gated on a helix existing |
| Affinity (love) flats | **works** | Groza 77/306/113, exact |
| Common / Universal keys (crit, crit dmg, %) | **works** | key evolution is account state, `PublicTalentKeys` |
| Remoulding Pattern flats | **works** | constant 231/231/616 at `RemouldIdx >= 60` |
| Covenant 5 % | **works** | `PercentBaseline = 50` per-mille |
| Attachments — **equip** (`11068`) | **works** | realised into `Weapons.EquippedModIds`; **survives relog** (the worn state rides `GunWeaponLite.WeaponMods` in `SC_GunWeapons`, `ProtoExtensions.cs:150`); P429/P430 | 
| Attachments — **stats, room and battle** | **works, verified** | computed server-side into `f22`: `value × (1 + suit/1000)` per roll word (attrs 1/2/4 flats, 9/10/29/30/33 percentages). Faye 1742/929/2646/45 %/160 % (P436); Sharkry 469/455/1231 at Lv.1 with uncalibrated mods (P447) |
| Attachments — **set effect** | **works; all 16 sets audited, 3 seen live — CLOSED (P461/P467)** | the set is the piece's **suit power id** (`WeaponMods.Field5`), resolved through `ModPowerEffectData.power_skill` (`{3: skill}`, one 3-piece tier per set). P461 audited every power: 16/16 resolve a skill whose own text agrees with the set's name, plans 102–117 contiguous. Live: Sharkry 3 × power 8 → `1011` (Burn), 604 → 723; Tololo 3 × power 12 → `1015` (Hydro); Groza 3 × power 3 → `1003` (Phase Strike, P467). `531` was a slot group, not a set (P454). **Edge:** plans 201/301 map to powers 17–33 with no effect row — a drop carrying them completes nothing (logged), which is correct but silent to the player |

| `f30.f9` — the four attachment slots | **complete: all seven captured fields** | per slot `{f1 instance, f2 definition, f3 roll, f4 suit power id, f5 piece level, f6 = 1, f7 calibration vector}` in retail's order (P454/P463). `f4` carries the set (`WeaponMods.Field5`); `f7` carries the calibration (`Field7`) and is **descriptive only** — the card still equals the room to the ceil (2578.27 → 2579), so the `× (1 + suit/1000)` in `BuildStatMap` is not duplicated. `f5` is wired but empty: nothing writes `WeaponMods.Level` (`11058` changes rolls and suit). The slots never carried attachment **stats** — those live in `f22` (P435) **A muzzle never carries a set** (slot 54/44, absent 292/292 in retail): `ModSetEffects.CarriesSet` enforces it, withholds `f4` on such a piece and logs a warning if the row was stamped — three such rows exist (`20314453`, `20312453`, `20113453`, all power 8). Verified: two slot-53 pieces (Sight + Link) plus a muzzle reads **2/3** on the panel and the log prints `no set is complete`, so `f15` is withheld |

| Fixed keys | **works, verified in game** | three parts, all required: core `f42` lists the installed keys (display), skills-block **`f12`** lists their `BattleSkillId`s (execution), and the tail of skills-block **`f6`** lists the MODULE ids that make a "modify skill X" key real — `GunGradeData[gunId*100+grade].f5` plus the `ReplaceSkillData` replacement's own module (Qiongjiu: `102705001, 102704011, 102704033` + `102705111`). Abilities stay at base ids; levelled skills belong to fortification, never to a test |




| Weapon **Effect** (`f9`) / **Trait** (`f16`) / imprint (`f13`) | **works, verified in game** | The client's panel labels them the other way round from our pre-P457 wording: the boxed **Weapon Effect** is `f9` (`WeaponBreakData[weapon, break].skill`) and the popup **Trait** is `f16` (`BattleWeaponData.IADBOPNDJMN`); the imprint is `f13`, sent only for a doll's own weapon — gated on `GunData.f24` — and the panel renders an Imprint block only then. Live — **Weapon Effects (5 classes)**: Hestia distance, Planeta on-kill, Papa-Figo HP-threshold (1158 vs 1007 = ×1.15), QBZ-191 on-buff, plus the unconditional case. **Traits (4 classes)**: Hestia stability 2 → 3, Papa-Figo range +1, QBZ-191 random buff at full HP, Pluma Edge +1 Confectance on an active attack. **Goal A closed at P459**: guarantee is the mapping + 9 observed classes, not a measurement of every trait — ledgers in audit P457 §3, P458 §2, decision in P459 |

| Attachment set bonus (`Burn Boost` 3/3) | **works, verified** | the client does not compute set effects — the server sends them. Sharkry (Burn) **604 → 723** with the set (P450/P451); all **16** sets now derive from the piece's power id (P454). Element matters: a Physical doll cannot show a Burn set |
| Dispatch Room | **constant sent, system parked** | the room's own 16 / 48 / 16 flat is now in `f22` (`DispatchFlats`); the dispatch *system* (assignments, the 16/16/48 panel) is not implemented and stays parked by the operator |
| Battle channel 20701–20713 | **open** | only needed for server-validated battles |

---

## 2. The stat formula — this is the whole thing

```
final = ceil( ( base + flats ) × ( 1 + Σ% ) )

base  = ceil( level-1 stat × curve(level)/1000 ) + Σ expansion grants[class 2..GunClass]
```

Every input is a table read. **Nothing is fitted. Do not reintroduce a growth constant.**

| term | where it comes from |
|---|---|
| level-1 stat | `PropertyData[GunData.f40]` → `f2` Pow, `f3` MaxHp, `f5` ShieldArmor |
| `curve(level)` | `PropertyData[100000 + level].f2` — per-mille, **1000 at L1 → 6950 at L60** |
| expansion grants | `GunData.f35` (class group) → `GunClassData[group][class].PropertyId` → `PropertyData[f2,f3,f5]`, summed for classes 2..`Guns.GunClass`. Class 1 points at the sentinel `99999999` and grants nothing |
| flats | weapon (flat + its own `f29` PowPercent) · helix · affinity · pattern · **dispatch (16 / 48 / 16)** · **attachments** (`value × (1 + suit/1000)` per roll word, attrs 1/2/4) |
| `Σ%` | Covenant 5 % + **attachment Attack Boost** (attr 29) + helix global 12 % (only if the doll has an active helix) + helix node % + key % + weapon % |
| crit terms | `9` = crit rate: doll base + **attachment attr 9**; `10` = crit damage: doll base + **weapon `f10`** + **attachment attr 10** |

Attribute ids: `1` Pow, `2` MaxHp, `4` ShieldArmor; percentages `29` PowPercent, `30` MaxHpPercent, `33` ShieldArmorPercent.
The card prints `f22` attrs **1/2/4 verbatim** and ignores 29/30/33 — all percentage work must be done server-side.

**Group-33 (Faye) grants**, for reference: class 2 `(27,43,14)`, class 3 `(34,53,17)`, class 4 `(40,63,21)`,
class 5 `(46,73,24)`.

---

## 3. The evidence ledger — what is actually proven

| claim | how it was proven |
|---|---|
| Expansion grants a flat stat block | Faye's own Expand preview: `181→208`, `426→469`, `140→154` = `+27/+43/+14` = `PropertyData[10003301]` |
| `f2` is `WeaponModData` id for attachments | 4/4 fixture ids exist there and in no other `Mod*` field |
| The formula holds at every level | **pre-registered prediction, 11 panels, 33/33 exact** — L25/30/35/40/45/50/55/60 and all 3 expansion steps |
| The rule is not Faye-specific | Groza `1017` (539/1981/553), Nemesis `1008` (703), Phaetusa `1060` (802), Soppo `1076` (844), Welrod `1063` (671), Harpsy `1049` at L30 (294/706/220) — all exact |
| `G(L)` does not exist | refuted: what looked like a growth multiplier was the grant sum divided by each doll's own base |
| `f7` "growth tier" is not causal | it correlated with the grant sum; both it and the three fitted constants are **deleted** from the code |

**Never identify a doll by name.** Use: a level-1 panel equals her `PropertyData` row exactly; otherwise crit `f9` +
stability `f8` + the scale-invariant HP/DEF ratio. Harpsy is **`1049`**, not `1032` — the crit/stability filter alone put
her on the wrong doll for two phases.

---

## 4. Code map

| file | what it owns |
|---|---|
| `NTRSimulator.GameServer/Handlers/StageHandler.cs` | `BuildStatMap` (the formula) · `ExpansionFlats` · `LevelFactor` · `HelixBonuses` · `KeyPercentBonuses` · `LoveFlats` · `BuildRecordTail` (`f30`, `f23`, `f51`) · `ParseBirthPoints` · `SendStageInto` |
| `NTRSimulator.GameServer/Services/GunBaseStats.cs` | Remoulding Pattern flats only (`231/231/616`, `MaxPatternIndex = 60`) — the growth constants were removed in P423 |
| `NTRSimulator.GameServer/Services/TalentKeyClaims.cs` | key ownership (`ResolveHolder`, `StateAcross`, `StateOn`) · **`FixedKeySkillBytes`** (`f12`) · **`ReplacementSkill`** + **`ReplacementModules`** (`ReplaceSkillData`) · **`GradeModules`** (`GunGradeData`) |
| `NTRSimulator.GameServer/Services/WeaponBattleSkills.cs` | `f9` (`WeaponBreakData[weapon, break].skill`), `f16` (`IADBOPNDJMN`), `f13` (`IHDKEPFCNJB`, own weapon only — gated on `GunData.f24`) |
| `NTRSimulator.GameServer/Handlers/GunHandler.cs` | `HandleGunClassUpdate` = **Neural Expansion** (cap + `GunClass`); charges `GunClassData.ItemCost` |
| `NTRSimulator.GameServer/Handlers/PublicTalentHandler.cs` | key install/move/level-up, holder routing |
| `NTRSimulator.GameServer/Handlers/DispatchHandler.cs` | answers `CS_GetDispatchInfo` with an **empty list** |

Database (`ntrsimulator`): `Guns` (`GunId, Level, GunClass, Grade, WeaponId, LoveLevel, RemouldId, KeyStates, …`) ·
`Weapons` · `WeaponMods` (11 rows, **not projected anywhere**) · `PublicTalentKeys` · `Items` · `Accounts`.
Credentials are in `NTRSimulator/appsettings.json`.

---

## 5. Open items, in the order they should be attacked

**1. Attachments — DONE and verified (P429–P436).** Equip via `11068`, worn state carried at login by
`GunWeaponLite.WeaponMods`, and the **stat contribution computed server-side into `f22`**: each roll word is
`value × (1 + suit/1000)` — attr `1` attack, `9` crit rate, `10` crit damage, `29` attack boost — plus the weapon's own
`f10` crit damage and the Dispatch constant. Faye's card matches her room to the point: **1742 / 929 / 2646 / 45.0 % /
160.0 %** against 1741.34 / 928.20 / 2646.00 / 45.00 % / 160.00 %. `f30.f9` is **not** how the card gets these numbers
(P435 proved it by sending the instance id and changing nothing).

Remaining, in order: unequip (`weapon_mod_id = 0`, never produced by the client), and the `f9` fields the capture
exposed — `f5` (per-instance level) and `f7` (calibration vector), which we still do not send. `f9.f4` — the suit power
id, i.e. **which set the piece belongs to** — is sent since P454.

Both ends of the range are measured: one attachment reads `1742 / 929 / 2646 / 45.0 % / 160.0 %` and four read
`2579 / 929 / 2646 / 90.0 % / 160.0 %`, each matching the room's unrounded totals (`1741.34`, `2578.27`).

**1b. CLOSED (P450/P451, completed P454) — the attachment set → buff id mapping.** The retail capture gave `531` (Burn)
×3 → buff `1011` / value `500`; P454 then found the real chain and it needs **no captures at all**: the set is the
piece's **suit power id** (`WeaponMods.Field5`), `ModPowerEffectData.power_skill` maps `{3: skill}` for all **16** sets,
and `ModPowerBySuitPlanIdData` is the Target Study selector that decides which power a drop carries (`102…117` → `1…16`).
`531` was never a set — it is the definition's slot group, shared by every sight of every element.

**1c. CLOSED (P452) — the weapon's own three skills.** `f9` (`WeaponBreakData[weapon, break].skill`), `f16`
(`BattleWeaponData.IADBOPNDJMN`) and `f13` (`BattleWeaponData.IHDKEPFCNJB`, own weapon only) are wired and verified in
game: stability 2 → 3 and damage 1236 → 1348 for Faye on `Hestia`. **No capture was needed** — the four committed `10307`
fixtures were enough once the ids were traced to their tables. Detail: audit P452.

**2. CLOSED (P472/P475) — fixed keys.** Three fields, all required, all table-sourced: core **`f42`** (which keys are
installed), skills-block **`f12`** (`10000002` + each key's `TalentKeyData.BattleSkillId`), and the **module tail** of the
skills block's `f6` (`GunGradeData[gunId*100+grade].f5` plus the modules riding with each `ReplaceSkillData` replacement).
Retail Qiongjiu: `f12 = 10000002, 10270902, 10270905, 10270906` and `f6` tail `102705001, 102704011, 102704033, 102705111`.
`f30.f6` is **not** involved — that is the Growth Data plugin array and still holds `92xxxx`/`985xxx` ids. Verified in
game: `202701` +3 Confectance Index (3 → 6) and both skill-modifying keys. Detail: audit P472, P475.

**3. Dispatch Room — parked by the operator.** The panel counts `16/16/48` that our `f22` omits, so a doll's card reads
~17 low against her room. Options recorded in `Combat-and-deployment.md` §9; do not act without the operator's call.

**4. `f62` / `f30.f11.f1` per-doll score** — formula unknown, currently `1`. Equipment-independent. Never observed to
matter. `f52`/`f59`/`f60` are ring bookkeeping, same low value.

**5. Battle channel 20701–20713** — no handlers. Only needed if a battle is ever server-validated.

**6. Class-group coverage** — 7 of 68 groups exercised, all consistent. This is sampling breadth, not an open question.

---

## 6. Traps that have already cost phases — do not repeat

- **Never anchor a growth model at max level.** `anchor(60) × curve(level)/curve(60)` is exact at 60 and **25 % high at
  20**; it survived several phases because every doll being checked was level 60. Sample the level range.
- **A level-1 doll is the cheapest calibration in the game** — the curve is 1.0 and no grant exists, so the panel equals
  the table row and a wrong model has nowhere to hide.
- **A button that shows an arrow is a measurement.** `current → next` on the level-up or Expand card is the client's own
  retail formula; read it instead of levelling dolls for data.
- **Pre-register predictions.** The 11/11 result is only strong because the numbers were committed before the panels
  existed. Same number of screenshots without that is hindsight.
- **A record slot is not a stat map.** Putting an item in `f30` tells the client the doll *has* it; it does not add its
  stats. Both are needed.
- **Do not trust schema column names as a wire mapping.** `WeaponMods.Field6 = 1` matches `f9.f6`, but `Level = 0` sits
  against retail's `f4 = 7` and `PreviousSuit = 0` against a 2.4e13 `f7`.
- **Never kill a game process by image name.** Steam retail and our standalone build are both `GF2_Exilium.exe`. Stop by
  PID after checking `Path`.
- **Build against a stopped server**, and `mkdir -p` the log directory *before* the redirect or "errors: 0" reads a file
  that was never created.
- **A skill id in the record is not the same as a working effect.** A fixed key's own skill in `f12` made the *unconditional*
  key fire and nothing else: a "modify skill X" key also needs the modified skill's **module** in the `f6` tail. When a
  passive renders and does nothing, look for the module, not another passive.
- **Never raise a doll's grade, ability level or fortification to make a test pass.** P474 did exactly that (level-2 skill
  variants) and it neither fixed the key nor was true to the account. Those are player-earned properties; derive the record
  from the row, never the other way round.
- **A retail capture shows one player's equipment, not the canonical one.** Retail's Qiongjiu carried `f9 = 5110384`
  (weapon `11038`, Tololo's) and no imprint because she was wearing someone else's gun; ours sends `5110441` for weapon
  `11044`, which `GunData[1027].f24` names as **hers**. Diff against the tables before calling a field wrong.
- **Cheap experiments first.** Slot order was ruled out in one battle (the index key works in any slot) — do that before
  touching the wire.

---

## 7. Run and verify

```bash
# build + restart (server must be stopped first or the copy fails with MSB3027, which looks like a compile error)
powershell -NoProfile -Command "Get-Process NTRSimulator -EA SilentlyContinue | Stop-Process -Force"
mkdir -p <scratch>/<phase>
cd "C:/Personal Programs/NTRSimulator-main" && dotnet build NTRSimulator.sln -v q --nologo
./scripts/run-server-global-3.0.cmd > <scratch>/<phase>/server.log 2>&1 &
./scripts/launch-client.cmd                     # agent launches the client; never ask the operator to
```

Confirm `GameServer listening on port 7001` **and** a real error count from that log file. Then, in game, the check is
one line per doll — `BuildStatMap` logs it:

```
StatMap uid=… gun=… L…: ATK=… HP=… DEF=… %ATK=… %HP=… %DEF=… helix=… love=… pattern=… weapon=… map=[…]
```

Compare that against the Refitting Room's `View Details → Basic Doll` (base only) and the header row (ceiled total).
`scripts\verify-client-patch.cmd` should print `RESULT: OK` before any capture.

---

## 8. Where the detail lives

| question | read |
|---|---|
| the message loop, the full 3.0 `f30` field map, every dead end | [`Combat-and-deployment.md`](Combat-and-deployment.md) |
| why a formula was abandoned, phase by phase | [`audit/README.md`](audit/README.md) → `06-phases-241-332.md` (P380, P404, P407, P418, P423, P426, P427) |
| levels, expansion, class costs | [`doll-levelling.md`](doll-levelling.md) |
| the helix | [`neural-helix.md`](neural-helix.md) |
| keys | [`key-evolution.md`](key-evolution.md) |
| fixed keys on the wire | audit **P472** (the `f12` skills), **P475** (the module tail, grade/class in the core) |
| the character record, field by field | [`Combat-and-deployment.md`](Combat-and-deployment.md) §`f30` map |
| the refitting room, including what blocks equipping attachments | [`refitting-room.md`](refitting-room.md) |
| the operator's DPS simulator, which carries the validated model | `C:\Personal Programs\Girls Frontline 2 Simulation` — **read-only, never modify** |
