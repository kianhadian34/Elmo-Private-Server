# Handoff — Combat and deployment

**Read this first; it is the short version.** The long form is [`Combat-and-deployment.md`](Combat-and-deployment.md);
the phase-by-phase history is [`audit/`](audit/README.md). This page is what a new session needs to resume in one read.

| | |
|---|---|
| **State as of** | Phase 501 — **`ElmoSimulator` / Goon Patcher (`goon.dll`), DB `elmosimulator`; the Refitting Room, the pre-battle card and combat all read the same numbers** |
| **Running build** | P501 — `f12` all rings · **dispatch buff at Lv.36, per class** · key stats for all four rings · camp `f55` pattern · `f30.f6` plugin instances · **`f11` plugin boost skills** · **Imagoform entries from `CoreData`, gated on the class-node factor** · **per-doll core id, 65/67 resolved with aliases** · **pattern flats from the core row × 7** · **`SC_StageUsableGuns` carries no `lineup_guns`**. `dotnet build ElmoSimulator.sln` → **0 errors**, 78 warnings |
| **Server** | up — `GameServer listening on port 7001`, Kestrel `443`/`80`, **0** errors; started with `scripts\run-server-global-3.0.cmd` |
| **Client** | Darkwinter standalone `3.0.5400.15024.28917.3300`, started with `scripts\launch-client.cmd`; SDK handshake answers 200 (`/configs/5`, `/zone/*`) |
| **Bottom line** | **Three surfaces now agree (P495/P501).** The Dispatch Room buff is a **per-class ladder at Lv.36** — Sentinel `231/519/222`, Vanguard `192/576/192`, Bulwark `168/720/270`, Support `183/618/240` — and the Refitting Room, the pre-deployment card and the battle card read the same three numbers for every doll tested: Qiongjiu `2406/4701/1374`, Faye `1359/3157/1113`, Groza at **Lv.1** `766/955/3068`. The pre-battle card had been short exactly the dispatch term because **our `SC_StageUsableGuns` carried a full roster in `lineup_guns`**, a field retail never sends; with it present the client rendered the preview from those records instead of its normal stat path. Removing the field (P501) fixed every doll at once. |

### Resume here

**Dispatch and the deployment preview are closed (P495–P501).** Its chain, in the order it must be read:

| part | where | what it does |
|---|---|---|
| the level | `SC_ControlRoomInfo.Level` — `DispatchDefaults.Level = 36` | what the room dialog reads; hardcoded `1` until P495 |
| the ladder | `PropertyData[510000 + level]` | attack `f83–f89`, health `f91–f97`, defence `f99–f105`, one triple per class; **Lv.1 fills only the Vanguard fields**, which is why the buff looked class-exclusive |
| the gate | `GunData.Duty` | 1 Bulwark · 2 Vanguard · 3 Support · 4 Sentinel — the `IsVanguard` special case is gone |
| the preview | `SC_StageUsableGuns` | must stay `{stage_id, lineup, sequence}`; **never populate `lineup_guns`** (P501) |

Verified in game on Sentinel, Vanguard and Bulwark; the Support ladder (`183/618/240`) is the only one not yet put
through a doll, and it needs no code — the lookup is class-generic.

**Next, in this order:**

1. ~~The Vanguard positive case~~ **CLOSED (P491)** — Faye `1043` (`Duty 2`) is in the account and deploys with
   `dispatch=16` at Lv.1 / `192` at Lv.36, while Qiongjiu (`Duty 4`) logs `dispatch=0` at Lv.1 and `231` at Lv.36.
2. ~~Name `f32`~~ **CLOSED (P492)** — it is **`ShieldArmorPercent` (defence)**, not stability damage: `PropertyData`'s
   field numbers are not `f22` attribute ids and `f32` maps to attribute **33**.
3. ~~The dispatch buff at Lv.36 and the pre-battle card~~ **CLOSED (P495/P501)** — the buff is per class, and the card
   was our own extra field rather than missing data.
4. ~~Fortification-driven ability levels~~ **CLOSED (P532)** — the camp record's skill list now comes from
   `GunGradeData.f4` at the doll's own grade, and the module tail reads the row for the grade reached. Qiongjiu at V6
   reproduces retail's captured ids exactly (`10270101, 10270403, 10270512, 10270712, 10270803`); the probe that proved
   it also found two pre-existing lookup defects (a cross-line `ReplaceSkillData` row winning over the exact one, and
   header-shaped rows with ids `1…5` — the latter had been giving Groza doll 1005's line-5 skill in every battle).
   **Verified in game**: operator, Makiatto `1034` at V1 — "her Fortification (V1) is working". Wire record:
   `StageInto: gun 1034 grade 1 skills [10340101,10340401,10340512,10340711,10340801,103405022,103404012,1034040111,103405122]`
   — her line-05 skill and module both moved, which no earlier build could produce at any grade.
5. ~~Gate the `ReplaceSkillData` substitution on the key that owns it~~ **CLOSED (P533)** — `TalentKeyData.f14` names the
   row a fixed key replaces (60/60 resolve, and no Common/Expansion/affinity key carries one), so a keyless doll now keeps
   her plain abilities. Verified by probe in five cases, including Qiongjiu with her keys still reproducing retail's exact
   nine ids; **verified on the wire** at 12:04:51 — Makiatto V6 now sends `…0502 / …0702` with no replacement module, and
   `BattleSkillData` shows the only player-visible change is line 7 losing the key's two extra `f17` clauses.
6. Then pick one workstream: the Dispatch Room's assignment side (`CS_ControlRoomDispatch`), or readiness for the incoming
   client patch — a protocol/table fingerprint taken now is what makes that diff cheap.

---

## 1. What works, in one table

| System | State | Evidence |
|---|---|---|
| Stage enter / deploy / battle | **works** | `StageInto` → camp → `f30` record; dolls deploy and fight |
| Doll base stats (Attack / HP / Defence) | **works, verified** | 33/33 figures exact across levels 1–60 and all 5 expansion classes |
| Weapon flat + weapon % | **works** | Soppo's card 1502/881/3008 vs room 1501.20/880.95/3007.20 |
| Neural Helix flats + 12 % global | **works** | Groza, tree `1005`; gated on a helix existing |
| Affinity (love) flats | **works** | Groza 77/306/113, exact |
| Keys — Common / Universal (crit, crit dmg, %) | **works, verified in game** | two sources, both projected into `f22`: the **evolution rows** in `PublicTalentKeys` (`attr << 8 \| level`, 0.5 %/level) and each key's **baked** `TalentKeyData.PropertyId` row, own-key only. P477: Qiongjiu's crit **30.0 %** = 20 base + 5 row + 5 baked |
| Keys — **affinity ring** (`f59`/`f60`) | **works, verified in game** | the block is `PropertyData[8200005]` = 3.0 % crit dmg / attack / health, **scaled by `LoveTalentKeyData`** — `(1 + f2/100)`, so **×1.50 at the affinity cap = 4.5 %**. P477: card and room both read 129.5 % crit dmg and 2047 attack |
| Remoulding Pattern — **combat block** (`f55`) | **works, verified in game** | the camp core carries `GrassGroup {f1 idx, f2 plugin uids, f3 **core id**}`; the level-55 bubble is gone (P479) |
| Remoulding Pattern — **core id** (`f55.f3`) | **fixed (P485/P489)** | the field is a **core id**, not a level; the constant `19` (Qiuhua) had been on every doll. `CoreForDoll` resolves each doll's row: names are matched against the `CoreData` icon with **one rarity token** stripped (never a blind `EndsWith("SSR")`, which ate Nemesis's `s`) plus `CoreAliases` for romanisation drift — **65/67**, logged at boot with any unresolved doll named. `Apply` writes it at login and logs `core corrected` |
| Remoulding Pattern — **plugin slots** (`f30.f6`) | **wired (P480)** | six positional `{f1 `PluginData` id, f2 packed rolls, f3 instance uid}` from `RemouldingDefaults.Inventory` |
| Remoulding Pattern — **plugin effect** (`f11`) | **works, verified in game (P481/P488)** | one `4003xxxx` skill per plugin roll (`40030013` = Attack Boost Lv.3, +2 %); duplicate skill ids apply **once**. Card: 2047 → 2088 = `×1.02` |
| Remoulding Pattern — **Imagoform entries** (`f11`) | **works, verified in game (P488)** | each doll's six entries are `CoreData[core].f9…f14` — a table row per doll, **not** account state. Gated on the doll's **Imago Factor** (class nodes its plugins contribute) vs `MasterEntryData.f4`; Qiongjiu at `U5 V12 S0 N17` reads **6/6 active** |
| Remoulding Pattern — **flats** (`f22`) | **works, verified in game (P486)** | the term is the doll's `CoreData` row × 7: Qiongjiu's core 4 (`35/97/32`) prints `245/679/224` in the room and `pattern=245` in the map. Card **2047 → 2068 / 3965 → 4045 / 1123 → 1114**, so room and card agree |
| **Fortification (V0–V6) — ability levels** | **works, verified in game (P532)** | the record's five skill ids now come from `GunGradeData.f4` at the doll's own grade (row = grade + 1); each fortification level swaps one line (`…0501 → 0502`, later `…0403 / …0803`). Retail's captured V6 list is reproduced exactly — `10270101, 10270403, 10270512, 10270712, 10270803` + tail `102705001, 102704011, 102704033, 102705111` — proved by executing the shipped helpers over all 469 doll×grade states (0 anomalies). Live: Makiatto `1034` at V1, **V3 and V6** — each record matching a list the probe printed **before** she was fortified (V6: `…0403 / …0502 / …0702 / …0803`, i.e. two level-3 ids, the case a `base + 1` lookup could never produce); all three operator-confirmed. **P533**: the `ReplaceSkillData` substitution is gated on the installed fixed key that owns the row (`TalentKeyData.f14`), so a keyless doll keeps `…0502` rather than the key-modified `…0512`. Fortification carries **no stats**: `GunGradeData` has no stat field, so `BuildStatMap` is untouched |
| Covenant 5 % | **works** | `PercentBaseline = 50` per-mille |
| Attachments — **equip** (`11068`) | **works** | realised into `Weapons.EquippedModIds`; **survives relog** (the worn state rides `GunWeaponLite.WeaponMods` in `SC_GunWeapons`, `ProtoExtensions.cs:150`); P429/P430 |
| Attachments — **stats, room and battle** | **works, verified** | computed server-side into `f22`: `value × (1 + suit/1000)` per roll word (attrs 1/2/4 flats, 9/10/29/30/33 percentages). Faye 1742/929/2646/45 %/160 % (P436); Sharkry 469/455/1231 at Lv.1 with uncalibrated mods (P447) |
| Attachments — **set effect** | **works; all 16 sets audited, 3 seen live — CLOSED (P461/P467)** | the set is the piece's **suit power id** (`WeaponMods.Field5`), resolved through `ModPowerEffectData.power_skill` (`{3: skill}`, one 3-piece tier per set). P461 audited every power: 16/16 resolve a skill whose own text agrees with the set's name, plans 102–117 contiguous. Live: Sharkry 3 × power 8 → `1011` (Burn), 604 → 723; Tololo 3 × power 12 → `1015` (Hydro); Groza 3 × power 3 → `1003` (Phase Strike, P467). `531` was a slot group, not a set (P454). **Edge:** plans 201/301 map to powers 17–33 with no effect row — a drop carrying them completes nothing (logged), which is correct but silent to the player |
| `f30.f9` — the four attachment slots | **complete: all seven captured fields** | per slot `{f1 instance, f2 definition, f3 roll, f4 suit power id, f5 piece level, f6 = 1, f7 calibration vector}` in retail's order (P454/P463). `f4` carries the set (`WeaponMods.Field5`); `f7` carries the calibration (`Field7`) and is **descriptive only** — the card still equals the room to the ceil (2578.27 → 2579), so the `× (1 + suit/1000)` in `BuildStatMap` is not duplicated. `f5` is wired but empty: nothing writes `WeaponMods.Level` (`11058` changes rolls and suit). The slots never carried attachment **stats** — those live in `f22` (P435) **A muzzle never carries a set** (slot 54/44, absent 292/292 in retail): `ModSetEffects.CarriesSet` enforces it, withholds `f4` on such a piece and logs a warning if the row was stamped — three such rows exist (`20314453`, `20312453`, `20113453`, all power 8). Verified: two slot-53 pieces (Sight + Link) plus a muzzle reads **2/3** on the panel and the log prints `no set is complete`, so `f15` is withheld |
| Fixed keys | **works, verified in game** | three parts, all required: core `f42` lists the installed keys (display), skills-block **`f12`** lists their `BattleSkillId`s (execution), and the tail of skills-block **`f6`** lists the MODULE ids that make a "modify skill X" key real — `GunGradeData[gunId*100+grade].f5` plus the `ReplaceSkillData` replacement's own module (Qiongjiu: `102705001, 102704011, 102704033` + `102705111`). Abilities follow the doll's **fortification grade** (`GunGradeData.f4`, P532); raising a grade to make a test pass is still forbidden. **Since P476 `f12` also carries the Common ring (`f43`, the universal keys of any doll) and the Expansion key twice — 4/4 retail units**, and both were read in a battle that session: the Expansion key fires, and the Common key's passive measured **2306 → 2632** on the same doll |
| Weapon **Effect** (`f9`) / **Trait** (`f16`) / imprint (`f13`) | **works, verified in game** | The client's panel labels them the other way round from our pre-P457 wording: the boxed **Weapon Effect** is `f9` (`WeaponBreakData[weapon, break].skill`) and the popup **Trait** is `f16` (`BattleWeaponData.IADBOPNDJMN`); the imprint is `f13`, sent only for a doll's own weapon — gated on `GunData.f24` — and the panel renders an Imprint block only then. Live — **Weapon Effects (5 classes)**: Hestia distance, Planeta on-kill, Papa-Figo HP-threshold (1158 vs 1007 = ×1.15), QBZ-191 on-buff, plus the unconditional case. **Traits (4 classes)**: Hestia stability 2 → 3, Papa-Figo range +1, QBZ-191 random buff at full HP, Pluma Edge +1 Confectance on an active attack. **Goal A closed at P459**: guarantee is the mapping + 9 observed classes, not a measurement of every trait — ledgers in audit P457 §3, P458 §2, decision in P459 |
| Attachment set bonus (`Burn Boost` 3/3) | **works, verified** | the client does not compute set effects — the server sends them. Sharkry (Burn) **604 → 723** with the set (P450/P451); all **16** sets now derive from the piece's power id (P454). Element matters: a Physical doll cannot show a Burn set |
| Dispatch Room | **buff works at Lv.36, per class, and the deployment preview now agrees (P495/P501)** | `PropertyData[510000+level]`: attack `f83–f89`, health `f91–f97`, defence `f99–f105` for Bulwark/Vanguard/Support/Sentinel. Verified: Qiongjiu 2406/4701/1374, Faye 1359/3157/1113 in the **room, the pre-deployment card and the battle**. The card was wrong until P501 removed `lineup_guns` from `SC_StageUsableGuns` (retail sends 27–29 B there, no doll records) — with that field present the client rendered the preview from the handed-over `Gun` records, a path with no room buffs. Assignments still unimplemented |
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
| `ElmoSimulator.GameServer/Handlers/StageHandler.cs` | `BuildStatMap` (the formula) · `ExpansionFlats` · `LevelFactor` · `HelixBonuses` · `KeyPercentBonuses` · `LoveFlats` · `BuildRecordTail` (`f30`, `f23`, `f51`) · `ParseBirthPoints` · `SendStageInto` |
| `ElmoSimulator.GameServer/Services/GunBaseStats.cs` | the old pattern flats (`231/616/231`, `MaxPatternIndex = 60`) — now only a **fallback** for a doll with no core (P486); the growth constants were removed in P423 |
| `ElmoSimulator.GameServer/Services/TalentKeyClaims.cs` | key ownership (`ResolveHolder`, `StateAcross`, `StateOn`) · **`FixedKeySkillBytes`** (`f12`) · **`ReplacementSkill`** + **`ReplacementModules`** (`ReplaceSkillData`) · **`GradeModules`** (`GunGradeData`) |
| `ElmoSimulator.GameServer/Services/WeaponBattleSkills.cs` | `f9` (`WeaponBreakData[weapon, break].skill`), `f16` (`IADBOPNDJMN`), `f13` (`IHDKEPFCNJB`, own weapon only — gated on `GunData.f24`) |
| `ElmoSimulator.GameServer/Handlers/GunHandler.cs` | `HandleGunClassUpdate` = **Neural Expansion** (cap + `GunClass`); charges `GunClassData.ItemCost` |
| `ElmoSimulator.GameServer/Handlers/PublicTalentHandler.cs` | key install/move/level-up, holder routing |
| `ElmoSimulator.GameServer/Handlers/DispatchHandler.cs` | answers `CS_GetDispatchInfo` with an **empty list** |

Database (`elmosimulator`): `Guns` (`GunId, Level, GunClass, Grade, WeaponId, LoveLevel, RemouldId, KeyStates, …`) ·
`Weapons` (the worn state lives in `EquippedModIds`) · `WeaponMods` (the attachment bag; projected into `f30.f9` and
priced into `f22`) · `PublicTalentKeys` (key evolution) · `Items` · `Accounts`.
Credentials are in `ElmoSimulator/appsettings.json`.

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

**2. CLOSED (P472/P475), extended in P476 — fixed keys, and now every key.** Three fields, all required, all
table-sourced: core **`f42`** (which keys are installed), skills-block **`f12`** (`10000002` + each key's
`TalentKeyBattleSkillData[<key>].BattleSkillId`), and the **module tail** of the skills block's `f6`
(`GunGradeData[gunId*100+grade].f5` plus the modules riding with each `ReplaceSkillData` replacement).
Retail Qiongjiu: `f12 = 10000002, 10270902, 10270905, 10270906` and `f6` tail `102705001, 102704011, 102704033,
102705111`. `f30.f6` is **not** involved — that is the Growth Data plugin array and still holds `92xxxx`/`985xxx` ids.
Verified in game: `202701` +3 Confectance Index (3 → 6) and both skill-modifying keys. Detail: audit P472, P475.
**P476 closed the field's remaining question:** `f12` carries the **Common ring** (`f43`) and the **Expansion key
twice** as well, 4/4 retail units, executed against the live tables (our Common-ring bytes are byte-identical to
retail's). Three open threads from it: a doll with **two Expansion keys** is not representable (one boolean, one derived
id); the `908` duplicate's mechanism is a hypothesis (Expansion and Peak rings both resolving to `920000 + dollId`);
and `SpTalentKeyData`'s seven `…909` skills have never been seen in `f12`.

**3. CLOSED (P477 → corrected by P495/P501) — the Dispatch Room line.** The buff is a **per-class ladder** read from
`PropertyData[510000 + level]` and selected by `GunData.Duty` (1 Bulwark · 2 Vanguard · 3 Support · 4 Sentinel). At **Lv.1
only the Vanguard fields exist** (`16/48/16`), which is why it read as Vanguard-class and why P447/P448's `Level >= 60`
gate (every maxed doll, Qiongjiu included) was wrong in both directions. At **Lv.36** all four classes are filled —
`168/192/183/231` attack, `720/576/618/519` health, `270/192/240/222` defence — and `SC_ControlRoomInfo.Level` reports 36.
Verified on Sentinel, Vanguard and Bulwark, with the room, the pre-battle card and the battle card agreeing (P501). What
remains unimplemented is the room's **assignment** side (`CS_ControlRoomDispatch`), not the buff.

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
- **When a panel disagrees, diff the message SHAPE before probing values.** The pre-battle card was short exactly the
  Dispatch Room term for nine phases because `SC_StageUsableGuns` carried a roster in `lineup_guns` that retail never
  sends; the client drew the preview from those records and skipped its normal stat path. Every value-level probe (level,
  staffing, login order, re-sends) fed a path the preview was not using. `dump` the same message id from a retail capture
  and compare **field by field**: a field we populate and retail leaves empty is a second code path, and it can win.
- **Cheap experiments first.** Slot order was ruled out in one battle (the index key works in any slot) — do that before
  touching the wire.

---

## 7. Run and verify

```bash
# build + restart (server must be stopped first or the copy fails with MSB3027, which looks like a compile error)
powershell -NoProfile -Command "Get-Process ElmoSimulator -EA SilentlyContinue | Stop-Process -Force"
mkdir -p <scratch>/<phase>
cd "C:/Personal Programs/NTRSimulator-main" && dotnet build ElmoSimulator.sln -v q --nologo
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
| the deployment preview and the Dispatch Room buff | audit **P495** (per-class ladder at Lv.36), **P501** (why the pre-battle card was short exactly that term) |
| the character record, field by field | [`Combat-and-deployment.md`](Combat-and-deployment.md) §`f30` map |
| the refitting room, including what blocks equipping attachments | [`refitting-room.md`](refitting-room.md) |
| the operator's DPS simulator, which carries the validated model | `C:\Personal Programs\Girls Frontline 2 Simulation` — **read-only, never modify** |
