# Combat and deployment

The single page for the battle path: how a stage is started, what the camp unit carries, what the
emulator sends today, and what is proven versus still open. Everything here that came from an older
page carries a **correction** block where the old text and the measured text disagree — the audit keeps
its history deliberately, so this page states what stands rather than deleting what was believed.

**Build:** emulated client is Darkwinter **3.0.5400** (`F:\Exilium Standalone Global\GF2Exilium\GF2 Game`).
Reference captures are Haoplay **3.0.5388**; the 2.7 capture is `tools/captures/dw.pcap`. Never carry a
field map across builds without diffing it — `docs/README.md:5-14`.

**Evidence tags:** `[VERIFIED-REPO]` observed in this repository with a path · `[VERIFIED-EXTERNAL]` observed
in a live probe, capture or table row · `[INFERRED]` a conclusion from those, not directly observed ·
`[UNKNOWN]` not determinable with current evidence.

---

## 1. Scope — battle is fully wired

Everything a doll carries now reaches combat. The unit record is assembled per doll from tables and account state:
level and Neural Expansion, the equipped weapon (flat, %, crit damage, **Effect**, **Trait**, imprint), the Neural
Helix, affinity and its key, the Covenant, the Remoulding Pattern, the worn attachments and their set buff, the
**Vanguard-class dispatch buff**, and **all four key rings** — fixed, Common, Expansion and affinity.

So a disagreement between the refitting room and the battle card is a **bug**, not a standing decision. Three were found
and fixed in P476/P477: a key's baked stat was projected nowhere, the affinity ring was not scanned, and the dispatch
buff was handed to every level-60 doll. The `StatMap` log line prints every input, so a residual names itself.

> **Historical (P380), kept for the record.** This section used to read "battle is deliberately unwired past its base
> line … the per-doll systems do not reach combat, by the operator's decision", and it also asserted that `f22` came from
> `GunData.f40 → PropertyData` alone. Both were true of the P380 build and were overtaken by P390–P406 (helix, affinity,
> Covenant, pattern), P429–P436 (attachments), P452 (weapon effect/trait/imprint) and P472–P477 (all four key rings).
> Do not restore that wording from an older phase log.

---

## 2. The message loop

| Step | Client → server | Reply | Handler |
|---|---|---|---|
| Start | `CS_StageStart` **10304** | 10305 | `StageHandler.cs:516` |
| Picker | `CS_StageUsableGuns` **10300** | 10301 | `:450` |
| Commit line-up | `CS_StageInto` **10306** | 10307 | `:45` (assembled as raw bytes, §4) |
| Result | `CS_StageResult` **10310** | 10311 | `StageResultHandler.cs:57` |
| Advance | `CS_StageResultNext` 10312 | 10313 | `:242` |
| Confirm | `CS_StageResultConfirm` 10323 | 10324 | `:249` |
| Exit | `CS_StageExit` 10308 | 10309 | `StageHandler.cs:31` |
| Auto Mode | `CS_Raid` 10337 | 10338 | `RaidHandler.cs:34` |

`CS_StageResult` carries **no stage id**; the server keeps the committed battle per connection in
`StageSession` (`StageSession.cs:14`), filled by `CS_StageInto`. A replayed `CS_StageResult` on its own
therefore resolves `stage 0` — use the raid path, which carries `stc_stage_id`.

`ret code -1000001` in the client log means **success** (`[OriginalName("Success")]`). Do not read it as
an error.

### 2.1 Handler coverage

Three distinct states, and the difference decides diagnosis `[VERIFIED-REPO]` — measured by grepping
`override void Handle*` in `Handlers/` and then reading the server's own startup route map:

**Overridden — 9:** 10300, 10304, 10306, 10308, 10310, 10312, 10320, 10323, 10330.

**Routed to the generated base, no override — 4.** The router maps these to `StageHandlerBase` /
`ChapterHandlerBase`, whose method throws `NotImplementedException`; the dispatcher swallows it and sends
nothing, so the screen spins:

| Id | Message | Route exists | Override |
|---|---|---|---|
| 10314 | `CS_StageAssistantRandom` | yes → `StageHandler.HandleStageAssistantRandom` | **none** |
| 10317 | `CS_StageOp` `{timestamp, NBCOP, debug}` | yes → `StageHandler.HandleStageOp` | **none** |
| 10326 | `CS_GetCurrStage` | yes → `StageHandler.HandleGetCurrStage` | **none** |
| 10334 | `CS_ChapterTakeReward` | yes → `ChapterHandler.HandleChapterTakeReward` | **none** |

**Not routed at all — 1 stage message and the whole battle channel.** No base declares them, so the
dispatcher never calls anything and the message is dropped in silence:

- `CS_ChapterHeroMode` **10328**
- `CS_BattleLogin` 20701 · `CS_BattleLoading` 20703 · `CS_OnlineGameStageInfo` 20705 ·
  `CS_BattleHeartBeat` 20707 · `CS_BattleDeploymentModification` 20709 ·
  `CS_BattlePlayerReadyForAction` 20712 · `CS_BattlePlayerAction` 20713

> **Method note.** Counting `override void Handle…` alone is not enough to call an id "missing": four of
> these are routed and only throw, and one plus the battle family are not routed at all. Read
> `grep 'Mapped MsgCs…' <server log>` — the startup map is authoritative.

That is not an accident and it is not currently a defect: **the client simulates the fight locally** and
reports the outcome with `CS_StageResult`. Nothing server-side validates a battle. Any mode that opens the
battle channel would spin.

---

## 3. Why the deployment screen is client-side

`Deploy N/N` is assembled by the client from the owned roster. The server is not asked for a deploy list
and does not send one — an account with a doll the client cannot index collapses the whole list.

| Observation | Evidence |
|---|---|
| Koleda `1079` owned → `Deploy 0/0`, panel empty, `Combat Start` greyed; deleted → `Deploy 5/5` | `[VERIFIED-EXTERNAL]` audit `06:283-294` |
| Server logged nothing wrong during the collapse (`matches=0` for `Exception\|FTL\|ERR\|refused`) | `[VERIFIED-REPO]` `06:296-298` |
| Re-granting her **with** her real SSR weapon reproduced `0/0` exactly | `[VERIFIED-REPO]` `06:308-313` |
| The `ArgumentOutOfRangeException` attributed to her fires on an account that has no Koleda at all | `[VERIFIED-REPO]` `06:395-412` |

**What stands:** the measured behaviour (`0/0` with her owned, `5/5` without) is real; the mechanism is
not established. An unreleased doll can be made **visible** but not **deployable** on this build, and no
server data fixes it.

`SC_StageUsableGuns` is what the deployment screen is built from, and its shape is load-bearing. Retail's reply is
**27–29 B**: `stage_id`, `lineup` (the auto-filled first `GunLimit` dolls, by **gun id**), `sequence`, one constant, and
an assist-gun record. There is **no `lineup_guns`** — the deployable list comes from the roster the client already holds.
This server sent the whole roster in that field until P501, and with it present the client rendered the pre-deployment
preview from those records instead of its normal stat path, which dropped the Dispatch Room term from the card.
Stage-specific restrictions are **not modelled** — every owned doll is offered on every stage.

> **Correction.** Keying `lineup_guns` by **deploy point** is a dead end: it shrank the picker from 27
> dolls to the stage's slot count and changed nothing on the field (`audit/04:841-850`). The field itself is gone as of
> P501 — retail never sends it, and sending it silently changes which code path draws the pre-battle card.

---

## 4. The camp unit record — 3.0 reference

The team travels in `StageBattle.Camps` (**f9** of the stage), one camp per side:

```
stage   { f1 id, f2 stc_stage_id, f4 seed, f5 battle_level, f7 side, f8 user_sides, f9 camps, f16 predeployment }
camp    { f1 = side, f2 = unit*, f7 = len 0 }
unit    { f1 = <record> }
record  { f1 core, f2 deploy point, f3 "(x, y, z)", f11 skills, f22 stats, f23 mirror, f24 index }
core    { f1 gun id, f2 timestamp, f3 level, f4 exp, f5 costume, f6?, f30 talents, f31,
          f42, f43, f45, f50, f51?, f52, f55 pattern, f59/f60, f62 }
```

Structure identical across **2.0 / 2.7 / 3.0** `[VERIFIED-EXTERNAL]` audit `06:1776-1786`. Only the contents
changed, so nothing here needs re-deriving.

### 4.1 `f30` — the equipment block, 13 sub-fields

Measured on **11 retail units** across four captures (`gf2cap dump --raw`, plus `golden/msg_10307_*.bin`):

| Sub-field | Wire | Content | Constant? |
|---|---|---|---|
| `f5` | varint | **36** | **yes — 11/11** |
| `f6` ×6 | len 0 | **Growth Data plugin slots** — full instances since P480 (`{PluginData id, rolls, uid}`), not bare ids | slot count |
| `f9` ×4 | len 0 | **attachment slots — 3.0 only**, absent from the 2.7 shape | slot count |
| `f10` | 4 B | `ef 02 8f 02` | **yes — 11/11** |
| `f11` | message | `f1` = doll score (see `f62`), `f2` = equipped weapon **stc id**, `f3` = 1, `f6` = 1, `f8` ×4 = per-attachment contributions | per doll |

`f11.f8` mirrors the `f9` slot ids: 4 entries, all empty when nothing is equipped.

#### The key families — what may legally appear in `f8`

`TalentKeyData.f2` is the key **type**, and the four families are disjoint ranges `[VERIFIED-EXTERNAL]`
(`TalentKeyByTalentKeyTypeData`, 4 rows):

| Type | Range in the table | Means | In the camp record |
|---:|---|---|---|
| 1 | `200101 … 208406` (402 keys) | per-doll / fixed | **not `f8`** |
| 2 | `91001 … 901084` (158 keys) | universal / common | **`f30.f8`** |
| 3 | `921001 … 921072` (50 keys) | peak | not `f8` |
| 4 | `911001 … 911083` (65 keys) | affinity | `f59`/`f60` of the doll record |

Retail's `f30.f6` carries ids that are in **none** of these families (`985302`, `985101`, `995101` are not
`TalentKeyData` rows at all). P462 found what they are: **`PluginData` rows** — Growth Data plugins (Ovule Leaf γ, Ovule
Root γ, Onslaught – Heaven Blossom γ) — so `f6` is the Remoulding Pattern's camp-record twin, not a key system. This
server leaves it empty because nothing installs plugins.

`f8` entry shape, measured on the 3-keys and level-60 fixtures:

```
f30.f8 { f1 = instance uid, f2 = TalentKeyData id (type 2), f3 = the doll the key is bound to }
```

One entry per **filled** slot, and the array is **absent entirely** when the ring is empty — six empty `f8`
entries are not the same thing as none.

### 4.2 `f22` — the stat map, 26–27 entries

Attribute ids observed across five low-level units and four level-60 units `[VERIFIED-EXTERNAL]`, and **every one
of them is now named** by the client's own `ProtoObject.Property` enum (127 ids, read with
`ClientInspect --consts`, P383):

```
1, 2, 4, 6, 8, 9, 10, 15, 24, 29, 30, 33, 55, 56, 57, 71, 77, 87..91, 301
 + one per-class family: 201/209/217 Guard · 203/211/219 Scout · 205/213/221 Assist · 207/215/223 Suppress
 + 314 on one doll only
```

| Group | Values | Ids |
|---|---|---|
| flat stats matching `PropertyData` **exactly** | `6, 8, 9, 10, 15, 24, 55, 56, 57, 71, 77` | mapped, proven |
| `1, 2, 4` | Pow / MaxHp / ShieldArmor — **5–7× the doll's `PropertyData` row** | mapped, **scale unexplained — see §6** |
| `29, 30, 33` | `PowPercent` · `MaxHpPercent` · `ShieldArmorPercent` — 50 = 5.0 % | **wired in P383** (baseline 50 + key rows) |
| `87–91`, `301` | `DevelopPropertyMastery{Fire,Electric,Ice,Poison,Water}` · `MasteryAllElement` — 300 each | named, not yet sent |
| `201…224` | per-class Pow / MaxHp / ShieldArmor — `Guard 201/209/217`, `Scout 203/211/219`, `Assist 205/213/221`, `Suppress 207/215/223`, each with a `1` variant | named; per-doll values, source not identified |
| `225–227` | `AllAddPow` / `AllAddMaxHp` / `AllAddShieldArmor` | not seen in the captures |
| `314` | `MaxSpecialEnergy` — one doll only | named |

**Correction to the earlier reading of this table:** `203/211/219` etc. are **not** an elemental family — they
are the doll's **class** block, which is why each doll carries exactly one of the four.

### 4.3 `f23` — a mirror of four stats, in a second id namespace

Present on **every** retail unit, 26 bytes, 4 entries — serialised as a map, so entry **order varies**
between units: `{101, 102, 103, 105}` with values that equal `f22`'s `{2, 6, 8, …}` for the same doll.
`ProtoObject.InheritProperty` names all four `[VERIFIED-EXTERNAL]` (P383): `Hp = 101`, `Ap = 102`,
`WillValue = 103`, `ShieldHp = 104`, `Potential = 105` — so `105` is **Potential**, not an unknown.

The emulator sends `f23` **empty**, and that is measured-safe (dolls deploy and display) but it is not what
retail sends. The ids are now attributable, so filling it is a decode-and-write job rather than a guess — but
its `Potential` entry needs a value source before it can be written.

### 4.4 `f24` — the unit index, and `f3`

`f3` is the deploy point's **coordinates from `StageConfigData.GunBirthPoints`** — proven by matching three
captured units against stage `80970`'s own f3 string: point `1310742` → `(0.0, 90.0, 0.0)`, `1638420` and
`1441812` → `(0.0, 0.0, 0.0)`. `[VERIFIED-EXTERNAL]`

> **`f3` is the one field that empties a battle while being accepted on the wire.** The table entry reads
> `1310745:(0.0, 90.0, 0.0)::false`, so the index of `(` sits *after* the separator `:`. Slicing from
> `open - 1` prepends the colon and sends `:(0.0, 90.0, 0.0)` — 17 bytes where retail sends 16. The client
> **takes the message** (one `CS_StageInto`, no retries, no exception anywhere) and then places nothing: the
> battle loads with no dolls, exactly the P162 symptom. Found in P380's first build by decoding our own
> `StageInto raw:` hex against the fixture; fixed the same day. Do not slice a table string to build this
> field — assert the result starts with `(` and ends with `)` before it reaches the wire.

`f24` is **not** array order. In the level-60 capture it reads 1,2,3,4 in array order; in the low-level
capture the same array reads 3,4,5,2,1. It does not match the point's index in `GunBirthPoints` either
(those would be 2,4,6,7,8). `[UNKNOWN]` — the emulator writes array order and that has never been observed
to break a spawn.

### 4.5 `f11` — the skills block, six fields

Retail's block is `{ f6, f9, f12, f13, f15, f16 }` **in ascending order**, and every field is conditional — retail omits
one rather than sending zero. Measured across the 11 units in the four `10307` fixtures (P452):

| Field | Wire | Content | Source |
|---|---|---|---|
| `f6` | len-delim, packed u32 | the doll's skill ids, `dollId*10000 + {0101,0401,0501,0701,0801}` when unlevelled; levelled suffixes (`0403`, `0502`) and two extra 9-digit ids once the skill-upgrade system is used | doll skill table (upgrades not implemented) |
| `f9` | varint | the **Weapon Effect** line at her break level — the boxed text on the weapon panel | `WeaponBreakData[weapon, break_num].skill` — `5104331` = "Vestal Suspire" |
| `f11` | len-delim, packed varint | the **boost-stat** skills (`4003xxxx`: "Attack +2 %", "Electric critical damage +0.4 %") the doll's equipped Growth Data plugins grant — one per plugin roll | `FeaturesEntryData[roll].SkillId`; **sent since P481** |
| `f12` | len-delim varint | `10000002` + one `BattleSkillId` per installed key: fixed ring → **Expansion ×2** → Common ring (4/4 units, P476) | `TalentKeyBattleSkillData[<key>]` |
| `f13` | varint | the weapon's **imprint** skill, **only when the weapon is that doll's own** | `BattleWeaponData.IHDKEPFCNJB`, gated on `GunData.f24` (her exclusive weapon) — **not** on the `dollId*10+3` id shape, which 7 dolls do not follow (P453) |
| `f9` (slot) | `f4` | the piece's **suit power id** = which set it belongs to (`WeaponMods.Field5`), omitted when 0 (the muzzles) | retail sends it on every sights slot; **sent since P454** |
| `f15` | message `{1 buff, 2 value, 3 0}` | the attachment **set** battle buff | `ModSetEffects`: count worn pieces by power id → `ModPowerEffectData[power].power_skill` (`{3: skill}`), all **16** sets |
| `f16` | len-delim, packed u32 | the **Trait** line — the popup behind the panel's Trait button | `BattleWeaponData.IADBOPNDJMN`, omitted when the weapon declares none (\*\*P457: the client's "Trait" and "Weapon Effect" labels are the opposite way round from this document's pre-P457 wording\*\*) |

**The Weapon Effect is break-levelled.** `5104031` is Guiding Glory +15 % at break 1 and `5104036` is +30 % at break 6; the
captured unit wearing that weapon at break 6 carries `f9 = 5104036`. `f9` and `f11.f6` must therefore be resolved from the
**same** break level or the record contradicts itself.

**The Weapon Effect's clauses stack additively.** Faye on `Hestia` (Physical +10 %, plus +10 % within 3 tiles) measured 1236 at
≥4 tiles and 1348 at ≤3 tiles: `1348/1236 = 1.0906` against `1.20/1.10 = 1.0909`. A multiplicative reading predicts 1360
and is excluded.

---

## 5. What the emulator sends today

| Field | Retail 3.0 | Ours | Gap |
|---|---|---|---|
| `f11` skills | `f6` skill ids + **`f9` trait, `f11` boost stat, `f12`**, `f13` imprint, `f15` set buff, `f16` effect — six conditional fields, ascending | same list, with `f9`/`f13`/`f16` resolved per weapon from the tables (**P452**), `f12` complete for all three key rings (**P476**), and **`f11` carrying both runs**: the equipped plugins' `4003xxxx` skills (**P481**) followed by the Imagoform entry skills whose class-node gate is met (**P482/P485/P488**) | **parity** — the tail is `CoreData` entries, and the order (`4003…` then `4000/4001/4002…`) matches retail on all four captured units |
| `f30` | **13** sub-fields (f5, 6×f6, 4×f9, f10, f11) | **13 — byte-identical to retail except `f11.f1`** | **fixed in P380** |
| `f30.f8` (universal keys) | one entry per filled slot: `{uid, keyId, dollId}` | **filled from `PublicTalentSkillItems` + uids** | **wired in P381** |
| `f30.f6` (Growth Data plugins) | six slots, each `{f1 `PluginData` id, f2 packed rolls, f3 instance uid, f4 optional gun id}` | **filled since P480** from `RemouldingDefaults.Inventory` (`Find(uid)`), positional while any slot is filled; empty slots stay empty messages | **wired** — the instance record the battle needs; a plugin's effect is a skill in `f11`, never a stat in `f22` |
| `f30.f9` (attachments) | 4 slots `{f1 instance, f2 modId, f3 base roll, f4, f6, f7}` | **sent since P431**, now with `f1` = the attachment instance (P434) | **not a stat carrier** — sending the instance changed nothing in battle (P435); the card's numbers come from `f22` only |
| `f30.f11` | f1 score, f2 weapon, f3, f6, **4× f8** | f1 = 1, f2 weapon, **f3 = `Weapons.Level`, f6 = `BreakTimes`** since P432 | f3/f6 were hardcoded 1; retail's 1s came from an unlevelled-weapon account, so the role was never measured. Confirmation pending one battle (card must print 60) |
| `f62` | = `f30.f11.f1`, a per-doll score | `1`, from the same constant | open (§6) |
| `f41` | **removed in 3.0** | removed | **fixed in P380** |
| `f22` | 26–27 entries | **17** — 14 flat stats plus `29/30/33`, which the card ignores | P383 added the three; P385 proved them inert on the card |
| `f23` | 4 entries | `{101: f22[2], 102: f22[6], 103: f22[8], 105: 3}` — **byte-identical to retail** (P416) | **wired** |
| `f52`, `f59`, `f60` | `f52` only while the Expansion key is installed; `f59`/`f60` while an affinity key is | **real values, not zeros** — `f52 = PeakKey(...) ?? 0`, `f59` = the type-4 key id, `f60` = its instance uid (P374/P417) | **wired** |
| `f51` | conditional (helix mask) | packed varint from `DollTalentMask.Build`, **omitted when nothing is activated** (P417) | **wired** |
| `f55` | `GrassGroup { f1 idx, f2 plugin uids, f3 **core id** }` | **sent since P479** from `RemouldIdx` / `RemouldPluginUids` / `RemouldCoreLevel` — the last is a `CoreData` row id, not a level (P485); slots positional while any is filled, field omitted for a doll with no pattern | **wired** — the block the battle UI needs before it will draw the pattern screen |
| `f3` | point coordinates | hardcoded `(0.0, 0.0, 0.0)` | **before P380** |
| `f11 auto`, `f21 formation_id` | **only on auto/sweep** | omitted | **correct — do not add** |

---

## 6. The stat map: what is proven and what is not

**The game's own formula** `[VERIFIED-EXTERNAL]` — the operator supplied it from the game (2026-11-02):

```
ATK = (InitialATK + FlatATK) × (1 + %ATK)
HP  = (InitialHP  + FlatHP)  × (1 + %HP)
DEF = (InitialDEF + FlatDEF) × (1 + %DEF)      — rounded up
```

| Term | Attribute | Id |
|---|---|---|
| Initial | `Pow` / `MaxHp` / `ShieldArmor` | **1 / 2 / 4** |
| Flat | `AllAddPow` / `AllAddMaxHp` / `AllAddShieldArmor` | **225 / 226 / 227** |
| % | `PowPercent` / `MaxHpPercent` / `ShieldArmorPercent` | **29 / 30 / 33** |

The formula is the game's aggregate rule, but **the unit card does not evaluate it over the map**: P385 measured
that the card prints attrs 1/2/4 verbatim and ignores `29/30/33` entirely (see below). Treat the formula as the
*accounting* model — what the numbers mean, and how a screen would derive them — and the card as a display of
specific attributes.

`BuildStatMap` (`StageHandler.cs:294-345`) emits components from the doll's **own per-level row**
(`PropertyData[group × 1000 + level]`, reached through `GunPresetGroupPropertyByGroupIdData`, P386), then:

- `WeaponAttack` on Pow (`:347`),
- plus the **universal key's percentage rows** on crit rate (9) and crit damage (10), since P382 — see below.

Until P386 the base was the **level-1** row multiplied by an invented `1 + 0.05 × (level − 1)` curve. P386 replaced
it with `PropertyData[group × 1000 + level]` and P387 **reverted that**: the operator's `View Details` breakdown
shows the doll's own "Basic Doll" share at level 60 is 539 / 553 / 1981, and that table row (2726 / 745 / 8284)
matches nothing on the panel.

**The real model, from the game's own breakdown** `[VERIFIED-EXTERNAL]` — the panel is **additive over sources**, and
each source carries its own percentage:

| | Basic Doll | Weapon | Neural Helix | Affinity | Covenant | Remolding Pattern | exact | ceil (attr 1/2/4) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Attack | 539.00 | 31.00 | 252.08 | 77.00 | 50.45 | 231.00 | 1180.53 | **1181** |
| Defense | 553.00 | — | 216.28 | 113.00 | 49.70 | 231.00 | 1162.98 | **1163** |
| Health | 1981.00 | — | 1064.44 | 306.00 | 162.60 | 616.00 | 4130.04 | **4131** |

The game's header row agrees (`1181 / 4131 / 1163`). At P380 we sent **276 / 964 / 269** — five of the six terms absent;
that payload is history: P390–P406 wired weapon, helix, affinity, Covenant and pattern, and P401/P409 verified the card
equals the room (and P477 closed the last key-side gaps).

> **Status of this section.** §6 is the **discovery record** (P380–P436), kept because each dead end is evidence. The
> model that actually ships is the formula in
> [`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md) §2 — `ceil((base + flats) × (1 + Σ%))` with the
> level curve and the expansion grants. Where an older sentence here says a term is missing or a payload is short, read
> it as the state at that phase, not as the current behaviour.

**The level curve is in our own tables** (P389): `GunLevelExpData` carries a `PropertyId` = `100000 + level`, and that
`PropertyData` row holds the per-mille multiplier in **`f2`/`f3`/`f5` only** — Pow, MaxHp, ShieldArmor — running
**1000 at level 1 → 6950 at level 60**. `LevelPropertyData` never references that family; the exp table is the only
join, which is why table-name searches missed it for so long. Our old curve was 3.95× at level 60; the table says
**6.95×**, and it scales the same three attributes.

**Confirmed against the operator's DPS simulator** (`C:\Personal Programs\Girls Frontline 2 Simulation`, read-only,
P388), which models the same game and validates its model in game:

- `finalStat(base, flat, pct) = ceil((base + flat) × (1 + pct))` — `src/engine/stats.ts`, the single final-stat point.
- the panel sums a **flat bucket per source** (`computePanel`, `src/engine/state.ts:209-230`): weapon, dispatch,
  remolder, neural helix, affinity, attachments, cooking — plus percentage buckets.
- a source's line on the panel may already be **post-percentage**: Vector's helix reads 432.73 but her node flats are
  **183 / 319 / 100** with `atkPct 5 %` / `hpPct 5 %`, and the universal **`NEURAL_HELIX_GLOBAL_PCT = 0.12`** is a
  global constant that must not be written into a doll (it double-counts).
- "Basic Doll" is **per-doll level-N data**; the simulator stores the level-60 value (Vector 748 / 1819 / 569) and
  does **not** model the growth curve.

The last piece at the time was that growth — closed later by P398 (the base block is data), P423 (Neural Expansion grants
flats) and P426 (levels 1–60 verified 33/33), so what Groza's panel showed is now reproduced exactly.

### A record slot feeds the map — but the card only prints some of it

The refitting room calculated **125.0 %** crit damage while the battle panel showed **120.0 %** for a doll whose key
was already in `f30.f8` — and the key's stat only appeared once the server added it to `f22`. A system absent from
the map contributes nothing, however loudly its id appears in the record.

**But the card does not apply the formula to the whole map.** P385 measured it: with `29:50 30:50 33:50` provably in
the payload, the card still printed Attack 276 / HP 964 / Defence 269 — attrs 1/2/4 verbatim, with the percentages
ignored. So the numbers on the card are the ones written into the attributes it names, and `PowPercent` (29) is not
consulted for the display.

| Attribute | Card shows it | Notes |
|---|---|---|
| 1 / 2 / 4 | **yes**, verbatim | the only way to move Attack / HP / Defence on the card |
| 9 / 10 | yes, as percentages | `Crit` / `CritMult`, already in display units |
| 29 / 30 / 33 | **no** | sent for parity; effect inside the battle simulation not established |

So a per-doll system needs **two** things — the id in the camp record *and* its contribution in `f22` — and for
Attack / HP / Defence that contribution has to be the **final number in 1/2/4**, not a percentage beside it.

A key's stored state (`Guns.KeyStates`, one 64-bit word per instance) is three 16-bit rows of
`attributeId << 8 | level`. Groza's key reads `0x1D0A0A0A1E0A`:

| Word | Attr | Level | Meaning |
|---|---:|---:|---|
| `0x1E0A` | 30 | 10 | not in `StatFields` — unapplied |
| `0x0A0A` | **10** | 10 | **Critical Damage** → `+10 × 5 = +50` → 125.0 % |
| `0x1D0A` | 29 | 10 | not in `StatFields` — unapplied |

Each level of an array row is 0.5 %, and `f22` stores tenths of a percent (`1200 = 120.0 %`), so the increment
is `level × 5`. `[VERIFIED-EXTERNAL]` — the battle panel prints **125.0 %** with `f22 = 1250` on the wire
(2026-11-02).

The old 5 %-per-level curve was derived from a 2.7 client (`Soppo L1 97 → L2 102`; retail Groza L8 `330 HP`
against base `244`, i.e. ×1.35). P386 replaced it with a per-level table row and **P387 reverted that** — the row is
not this doll's stat block. The curve is still wrong (8.1×, not 3.95× at level 60), but it is the current state:

| Doll | Level | `PropertyData` level-1 row | Retail 3.0 `f22` |
|---|---|---|---|
| 1009 | 1 | 59 / 220 / 62 | **354 / 1169 / 426** |
| 1001 | 6 | 71 / 172 / 57 | **446 / 1057 / 396** |

What the captures give is the **battle** value, which already includes every system the captured account had:

| Doll | Level | `PropertyData` level-1 row | Retail 3.0 `f22` | implied multiple |
|---|---|---|---|---|
| 1009 | 1 | 59 / 220 / 62 | **354 / 1169 / 426** | 6.0 / 5.3 / 6.9× |
| 1001 | 6 | 71 / 172 / 57 | **446 / 1057 / 396** | 6.3 / 6.1 / 6.9× |

So those are an upper bound, not the doll's own share. **The one clean measurement of "Basic Doll" is the operator's
panel**, and it says 8.1× at level 60 — against the 3.95× the emulator assumes. The percentage `%ATK` (29) is
**gear-derived** on top of that: every level-60 captured doll carries 79–96 %, so the 5 % baseline describes an
*unequipped* doll and nothing more.

Three searches, all negative `[VERIFIED-REPO]`:

1. **No `PropertyData` row carries the triple.** 150,483 rows scanned byte-for-byte for
   `(f2,f3,f5) = (354,1169,426)` and `(446,1057,396)` — **0 hits**.
2. **No `GunPresetData` row helps.** Doll `1009` has 272 preset rows; every one resolves to a *property*
   row in the same small scale (`11008` Pow 81 / `11009` Pow 59 / `11015` Pow 80).
3. **The per-level property family exists but is not this.** `LevelPropertyData` maps
   `group 1101, level N → id 1101001..1101080`, and `PropertyData` `1101001` = Pow 49 / HP 72 / Armor 5 —
   a growth *row*, still an order of magnitude below retail's battle values.

`f62` / `f30.f11.f1` is likewise not a `GunData` constant: no field of `1009`'s row equals her observed
`188`, and the value is equipment-independent (188 with three keys, 188 with four attachments) and
level-independent (188 at level 1 and 3).

**Conclusion, stated precisely:** 11 of the 14 attributes we emit are exact against retail; the three
combat stats are ~6× too low against 3.0 retail; 13 further attribute ids have no located source. Widening
`StatFields` to 27 would mean inventing values. **Do not do that until the source is found** — see §9.

> **Contradiction resolved here.** `affinity.md:163-169` and the handoff say the camp `f22` map does not
> include the per-doll systems "by decision". True — but they also imply nothing else is modelled. Level
> and weapon are, as of P213; only the five systems are out.

---

## 7. Stage records and rewards

| Piece | Behaviour | Source |
|---|---|---|
| `complete_challenges` | **bit mask of objectives**, OR-ed never incremented: bit0 victory, bit1 all units survive, bit2 win within 4 turns; `7` = full clear | `StageResultHandler.cs:27-54`, audit `06` P302 |
| credit on win | **policy, not measurement** — a win records bits 0/1/2 (`ObjectivesAwardedOnWin = 7`) | same |
| record write | win only (`BattleResult.Win`); a loss or an exit writes nothing | `:70` |
| list push | `SC_StageRecordUpdate` for the affected `type`, so the list updates without a relog | `:213` |
| universes | `StageRecordUniverses`: 11 chapter 1 · 12 tutorial · 13 prologue · 14 challenge · 21 · 36 · **41 Target Study (4 categories × 8)** · 59 | `StageRecordUniverses.cs:23-45` |
| first-clear reward | `StageData.FirstReward`, granted once (`oldCcs == 0`) | `:169` |

The client never reports what it achieved — `stageProgress` appears zero times in any captured log — so
the objective award is a deliberate policy. Change `ObjectivesAwardedOnWin` the day battle state (turns
used, survivors) is derived.

**Current account state** `[VERIFIED-REPO]`, read-only SQL 2026-11-02: 698 rows,
**666 of them the seeded baseline** (`ccc = 0`, `scripts/seed-stage-records.sql`, retail-captured values
from the deleted constants), **32 Target Study** (all `ccc = 7`), plus chapter-1/tutorial play. 44 rows
carry `ccc = 7` overall.

> **Correction.** Deleting the canned `SC_StageRecord` constants in favour of a DB read emptied the
> account's history and the client concluded it was a new player, replaying the tutorial. Seed first, then
> switch over — `seed-stage-records.sql` is idempotent.

---

## 8. Adjacent combat surfaces

| Surface | State |
|---|---|
| **Auto Mode** (`CS_Raid` 10337) | implemented — not a battle: one `StageTotalDrop` covering `raid_times` (1–8) clears |
| **Target Study** (type 41) | 4 categories × 8 missions, drops built by `TargetStudyDropBuilder`; 16 attachments per clear |
| **Chapters** (`10330`) | `ChapterHandler` answers a **hardcoded literal** chapter map — canned, not table-driven |
| **DifficultInfo** | `DifficultHandler` answers an empty `SimCombatDifficult` |
| **Dark Zone / PvP / Guild battle** | `NrtPvpHandler.HandleNrtPvpInfo` sends **nothing** — an empty override, which reads as a frozen screen |

---

## 9. Open items

**Closed since P389** (kept for the record of what was open):

| was | closed by |
|---|---|
| "Basic Doll" curve unknown | **P389** curve found; **P402–P409** per-doll transform solved and verified in game |
| the five system terms absent from `f22` | **P390–P406** — weapon (flat + %), helix, affinity, covenant and pattern all projected and verified |
| `f23` sent empty | **P416** — now `{101: f22[2], 102: f22[6], 103: f22[8], 105: 3}`, byte-identical to retail |
| `f51` (helix mask) absent | **P417** — packed varint from `DollTalentMask.Build`, omitted when nothing is activated |

**The open list — with what has since closed.** Items **1, 2, 3, 4, 9 and 10 are CLOSED**; their reasoning is kept
because each one is easy to re-break. What genuinely remains is **5–8** below (score formula, battle channel, stage
messages) plus the Dispatch Room's *assignment* side.

1. **CLOSED — Neural Expansion grants flat stats, verified end to end across levels 1–60** (P423, P426). Source:
   `GunData.f35 (class group) → GunClassData[group][class].PropertyId → PropertyData[f2 Pow, f3 MaxHp, f5 Armor]`,
   summed over every class bought and added **after** the level multiplier:
   `base = ceil(level-1 stat × curve(level)/1000 + Σ grants)`. A prediction ladder written *before* the data (P425) came
   back **11 for 11 panels, 33 of 33 figures exact** on Faye `1043` — levels 25/30/35/40/45/50/55/60 **and all three
   expansion steps** (`+34/+53/+17`, `+40/+63/+21`, `+46/+73/+24`), so classes 3 and 4 are confirmed individually rather
   than only through a cumulative class-5 sum. Six further dolls confirm the rule at 60 (and one at 30). The three fitted
   growth constants and the `f7` "attack growth tier" are **deleted** — the tier was a proxy for the grant sum, which is
   also why ATK looked like it grew at a different rate per doll, and the ±1 of P407–P418 was this term rounded.
2. **CLOSED (P477) — the Dispatch Room line.** The panel's 16 / 16 / 48 belongs to **Vanguard-class dolls only**: the
   Dispatch Buff panel itself reads "Vanguard Doll Attack Up +16.00 / Health Up +48.00 / Defense Up +16.00". P433 measured
   it on Faye (a Vanguard) and P447/P448 gated it on level 60, which gave it to every maxed doll — Qiongjiu (Sentinel)
   was reading +23 attack / +56 health / +19 defence her own panel never showed. Now gated on `GunData.Duty == 2`.
   What is still open is the *assignment* side of the room, not the buff.
3. **CLOSED as a key question (P462) — `f6` is not fixed keys.** The six slots hold the doll's **Growth Data plugin**
   ids (`PluginData`: `985302` Ovule Leaf γ, `985101` Ovule Root γ, `995101` Onslaught – Heaven Blossom γ), the camp-record
   twin of `gun.f55 grass_group.plugin_uids` — not any `TalentKeyData` family, which is why the id spaces never matched.
   Wired in P480; the slots are filled from the captured inventory. The double-count worry here is **resolved**: the
   pattern's flats are the doll's `CoreData` row × 7 (P486), and the plugins contribute skills through `f11` (P481),
   never stats through `f22`.
4. **CLOSED (P429–P463) — `f30.f9`, the four attachment slots.** `11068` is implemented and the equip persists; the slots
   carry all seven captured fields `{f1 instance, f2 WeaponModData.Id, f3 roll, f4 suit power id, f5 piece level, f6 = 1,
   f7 calibration vector}` (P454/P463) and `f30.f11.f8` mirrors the four `f1`s. The stat path is server-side arithmetic,
   not a table: `value × (1 + suit/1000)` per roll word — and `f7` is descriptive, measured not double-counted. `f9` itself
   carries no stats (P435): the numbers live in `f22`.
5. **`f52` / `f59` / `f60`** in the nested gun record — all three are ring bookkeeping and none carries stats. `f52` is
   the Expansion (Peak) key id, and retail's own captures send it as **0** even with keys installed (P468); `f59`/`f60`
   are the **affinity key's** id and instance uid (`INKGHGACOKA` / `HMKBFECHGJD`), which is what paints the affinity ring
   (P374/P417). The server sends them from `Guns`.
6. **`f62` / `f30.f11.f1`** is a computed per-doll score. Next action: find the formula or accept `DollScore` (current,
   never observed to matter).
7. **The 20701–20713 battle channel** has no handlers. Not needed for PvE; would be needed for any server-validated battle.
8. **5 stage messages unhandled** (§2.1). `10317 CS_StageOp` carries an `NBCOP` battle-op envelope, the only *action*
   channel in the proto — worth a probe if a battle ever needs to report actions.
9. **CLOSED (P472/P475/P476) — fixed keys contribute nothing in battle.** The claim was true until P472: `StageHandler`
   never read the key rings into the record's skills block. `f12` now carries `10000002` + the battle skill of every
   installed key — fixed ring, the Expansion key twice, then the Common ring — and the `f6` tail carries the modules a
   skill-modifying key needs. **Verified in game:** Confectance Index 3 → 6 (P472), both modifying keys (P475), and in
   P476 the Expansion key fires and the Common key's passive applies — out-of-turn damage **2306 → 2632** with the key
   installed vs removed, same doll. Detail: audit P472, P475, P476.
10. **CLOSED (P477) — a key's baked stat never reached `f22`.** `TalentKeyData.PropertyId` is now projected for **all
    four rings** (fixed, Common, Expansion, **affinity**): the key's own `PropertyData` row contributes its percentage
    attributes (9/10/29/30/33) on top of the evolution rows, gated to the doll's own key (owner is `f9` on fixed/peak
    keys, `f15` on Common/affinity), with coverage tracked per key. Affinity keys additionally scale by
    `LoveTalentKeyData` — `(1 + f2/100)`, **×1.50 at the affinity cap**, so `911027`'s 3.0 % block reads **4.5 %**.
    Each applied stat is logged with its multiplier. `PropertyData` field numbers are translated to `f22` attributes by
    name (`f32` is `ShieldArmorPercent` = attribute 33, **not** 32 — P492), so no key bonus lands in the wrong slot.
    **Verified in game:**
    card = room (`2047 / 3965 / 1123, 30.0 % / 129.5 %` at P477; now
    `2068 / 4045 / 1114` with the P486 pattern flats — the property that holds is card = room). Detail: audit P477.

---

## 10. Dead ends — do not retry

- Judging an `SC_StageInto` payload by "the client accepted it". Every payload under 256 bytes passed that
  test while the real 895+ byte reply was being discarded for an unmasked length byte. **A GF2 main message
  with a non-zero encryption byte must XOR-mask the length low byte; retail sets it to `bodyLength >> 8`.**
- Keying `lineup_guns` by deploy point.
- Reading `[预部署] teamData … Gun count 0` as the battle team — it is logged before the reply is consumed
  and `teamIndex 0` is the enemy's team.
- `SC_GetCustomFormation` as the battle's team source. Populate it; do not expect dolls from it.
- Sending retail's `SC_StageInto` verbatim, or retail's `SC_StageStart` verbatim (it carries retail's uid
  and gives a black screen).
- Swapping only the gun ids in retail's unit bytes — hangs, because the blocks reference retail instance ids.
- Building camp units through the generated protobuf classes: `message LECCHKLIOOK { }` declares no fields,
  so they serialise zero-length units. The record is assembled by hand.
- Hand-editing `protos/GF2_deobfuscated.proto` with `GoogIeProtobufOverwriteProtos=true`.
- Adding `f11 auto` / `f21 formation_id` to a manual fight — P273 recommended it, P274 disproved it.
- Populating `f23` from a guess, or adding `f22` attributes whose values cannot be sourced.
- **Building the unit's `f3` position by slicing the `GunBirthPoints` entry.** The colon is the trap: a
  17-byte `:(0.0, 90.0, 0.0)` is accepted on the wire and spawns nothing (P380's first build). It cannot be
  caught by "did the client retry" — it never retries.
- Searching the client tables for a stored per-level combat curve: the rows exist
  (`PropertyData` `1101<level>`) but they are not the battle values.

---

## 11. Change log

| Phase | Change | Verified |
|---|---|---|
| P162–P164 | `StageStart`/`UsableGuns`/`Into` implemented; `CS_StageResult` answered | in game: arena, picker, `Combat Start` — no dolls |
| P166–P176 | retail captures; side = 1; team travels in camps; camp unit structure decoded | capture |
| **P205** | **length-mask fix — the actual cause of "no dolls"** | in game: dolls deploy |
| P206–P213 | `f11` generated per doll; `f22` from `PropertyData`; `f23` dropped | in game: per-doll skills and stats |
| P214–P219 | level curve `ceil(base × (1+0.05(level−1)))` on 3 attributes; weapon attack added | in game |
| P273–P278 | 3.0 camp-record census: 13-entry `f30`, 27-entry `f22`, `f41` gone, slots are equipment | capture, 4 fixtures |
| P286–P305 | stage-record persistence, objective bitmask, first-clear rewards | in game |
| P326–P340 | Target Study ladder and drops, `CS_Raid` | in game |
| **P380** | `f30` rebuilt to the 3.0 shape, `f41` removed, `f62` = `f11.f1`, `f3` from `GunBirthPoints`; `gf2cap dump --raw` added | **`f30` 46/47 bytes identical to retail**; the field was verified on the wire in the phases that followed (P381 added `f8`, P416 `f23`, P480 the `f6` instances) |
| **P380 correction** | `f3` sliced with a leading separator colon (`:(0.0, 90.0, 0.0)`, 17 B) — the client accepted it and spawned **no dolls**; slice fixed, plus a guard that rejects a malformed position | regression found in game, fixed same day |
| **P381** | `f30.f8` filled from the doll's universal/common key ring (`{uid, keyId, dollId}`); `f6`/`f9` left empty with the reason recorded; the four key families mapped (`TalentKeyData.f2`) | structural, prediction stated before the test |
| **P382** | the key's `KeyStates` rows decoded (`attr << 8 \| level`) and applied to crit rate / crit damage in `f22`, because the panel computes from the map and the key was contributing nothing | **verified in game — 125.0 % crit damage, `f22 = 1250`** |
| **P383** | `ClientInspect --consts` reads the client's `ProtoObject.Property` enum (127 ids) — every `f22` id is now named; `29/30/33` (Pow %, MaxHp %, ShieldArmor %) wired with their measured 50 baseline | payload pending; panel test in flight |
| **P384** | the game's stat formula `(Initial + Flat) × (1 + %)`, supplied by the operator, maps onto ids `1/2/4` + `225/226/227` + `29/30/33`; the ratio table shows a class-cap step in the flat scale and gear-derived percentages | analysis only — no code change |
| **P385** | controlled capture: `29:50 30:50 33:50` provably in the payload, card still printed 276 / 964 / 269 — **the card displays attrs 1/2/4 and does not apply the percentages**; CE tracks the doll record, the card tracks `f22` | **verified in game + payload** |
| **P386** | the per-level stat ladder found (`GunPresetGroupPropertyByGroupIdData` → `PropertyData[group × 1000 + level]`, 74 groups × 60 levels); base switched off the level-1 row and the invented 5 %-per-level curve removed | **reverted in P387** |
| **P387** | **retraction:** the operator's `View Details` panel decomposes Attack/Defense/Health **additively** (Basic Doll + Weapon + Helix + Affinity + Covenant + Pattern) and shows Basic Doll = 539/553/1981 at level 60 — the P386 row matches nothing, so it was reverted; "Basic Doll" grows ≈ 8.1× from level 1, not the 3.95× we assume | **verified in game (operator panel)** |
| **P388** | the operator's DPS simulator supplies the model the panel implements: `ceil((base + flat) × (1 + pct))` at one final-stat point, a **flat bucket per source**, percentages applied **per source** (helix `+12 %` global and `+5 %` nodes), and "Basic Doll" as per-doll level-N data — the simulator stores the level-60 value and does not model the growth | **read-only review; model validated in that project** |
| **P389** | **the level curve was in our own tables**: `GunLevelExpData.PropertyId = 100000 + level` → `PropertyData[f2/f3/f5]` = per-mille **1000 → 6950** (L1 → L60) for Pow/MaxHp/ShieldArmor only; the old 3.95× curve is wrong by 3× | reading verified against the tables |
| **P390** | the curve is **wired**: `LevelFactor()` reads `PropertyData[100000 + level]` and `BuildStatMap` scales attrs 1/2/4 with it — Groza 276/964/269 → **≈ 462/1696/473**; the 1.17 residual is deliberately **not** baked in (it would double-count the helix) | build 0 errors, server up; **card not yet re-read in game** |
| **P391** | **helix flats projected**: tree id is `SquadTalentGunData.SquadTalentTreeId` (Groza `1005`), node stats live at `PropertyData[8000000 + treeId×100 + node]` — six per tree; Groza sums **131 Pow / 349 MaxHp / 97 Armor / +10 % MaxHp**, now in `f22` → **≈ 593 / 2045 / 570**. The panel's helix line for the same nodes is 252/1064/216, i.e. the client scales **per stat** (1.92× / 3.05× / 2.23×) — unmodelled | build 0 errors, server up; **not re-read in game** |
| **P392** | **the map is multiplicative** — `ceil((base × curve + flats) × (1 + Σ%))`. The percentage comes from *every* system, not just the contribution's own, which is why 131 of helix flat prints as 252.08. Solving the panel for P gives **99.1 % / 102.0 % / 104.2 %** for ATK/HP/DEF — one consistent ≈2.0×, which the additive reading never produced. Wired; the missing ~90 % must come from affinity / covenant / pattern / weapon sub-stats / dispatch as **percentages**, not flats | build 0 errors, server up; **not re-read in game** |
| **P393** | **the percentages are sourced and exact**: the operator's Boost panels read Helix 12 % + Covenant 5 % (ATK, DEF) and Helix 22 % + Covenant 5 % (HP) = **17 / 17 / 27 %**. The helix's own node rows already carry the extra +10 % MaxHp, and `PercentBaseline = 50` is the Covenant line — so one new constant, `HelixGlobalPercent = 120`, reproduces all three. Wired → **694 / 2598 / 667** | build 0 errors, server up; **not re-read in game** |
| **P394** | **affinity projected and exact**: `LovePropertyGroupData[GunId]` ids are themselves `PropertyData` ids (`6551<gunId><tier>`); Groza's four tiers sum to **77 Pow / 306 MaxHp / 113 Armor** — precisely her panel's "Affinity" line, no scale applied. Dispatch deliberately **excluded** (not implemented here). Wired → **784 / 2986 / 800**. Remaining: covenant flat (50/163/50) + remolding pattern (231/231/616) | build 0 errors, server up; **not re-read in game** |
| **P395** | **Covenant is a percentage, not a flat**: each panel total ÷ its own multiplier gives a pre-% sum, and the Covenant line is exactly **0.0500** of it on all three stats. Self-referential, so the other terms divide by `1 − 0.05` instead of adding a 5 % line. Wired → **826 / 3143 / 842**. Exposes that the pre-% sums need ≈339 more ATK than our flats supply — pattern remains | build 0 errors, server up; **not re-read in game** |
| **P396** | **the panel reconciles exactly as the formula's OUTPUT**: Initial (the "Basic Doll" line) used raw + Flat (weapon/helix/affinity/pattern) × (1 + 17/27/17 %) = **1180.53 / 4130.04 / 1162.98 — three for three, exact**. The helix line is flat + its % share (131 + 12 % of 1009 = 252.08 ✓, HP 349 + 22 % of 3252 = 1064.44 ✓). **Retracts P395's covenant divisor** (the 5 % is already in Σ) — removed from code. Remaining error: our Initial is 431, the game's is 539 | build 0 errors, server up; **not re-read in game** |
| **P397** | **the Initial is not in the grade ladder** — `GunGradeData[1017]` grade 0 has no property ref, grades 2–7 point at ids absent from `PropertyData`, and the `LevelPropertyData` ladders (`101701`–`101709`) give 1924–2050 Pow at L60, an order of magnitude off 539. Also kills a tempting coincidence (539 = 430.9 + 12 % of 900.9 fails on HP/DEF). Next: `GunPresetGroupProperty*`, or the Initial is client-computed | **negative result, no code changed** |
| **P398** | **the base block and the pattern are DATA — and the chain closes.** The operator's Unit Information panel identifies 539/1981/553 as Groza's base block; all **1,572 tables** were scanned for that triple and for the pattern's `231 ∧ 616` — **neither exists anywhere**. Both are client-computed, so they are recorded in `Services/GunBaseStats.cs` (anchor + pattern, per doll) and added to the map. Result: **1181 / 4131 / 1163** against the panel's 1180.53 / 4130.04 / 1162.98 — **exact**. Limitation: anchored for one doll; others still fall back to `level-1 × curve` (~25 % low on ATK at 60) | build 0 errors, server up; **card not yet read in game** |
| **P400** | **the helix index bug — found from the log, then fixed.** A `StatMap` log line now prints the `f22` actually sent (verified in a live battle: the card read 1367/1378/4165, and the log showed `helix=290 %HP=320`, both impossible under the table sums of 131 and 270). Cause: `HelixBonuses` keyed each node's `PropertyData` row with `PointId % 1000` — the index *within its group* (1..3), not the node's place in the tree. Tree `1005` has eight nodes with index 1 and three each with 2 and 3, so eight collapsed onto row `8100501` and three each onto `8100502`/`8100503`: Pow summed to **290** not 131, MaxHpPercent to **150** not 100, and rows `8100504`–`06` were never reached. Fixed to the node's **ordinal** sorted by point id — the same ordering `DollTalentMask` uses, so the two can't drift. Card → **1181 / 4131 / 1163**, %HP → 270 | build 0 errors, server up; **not yet re-read in game** |
| **P401** | **VERIFIED IN GAME — the battle card equals the refitting room.** Groza reads **1181 / 1163 / 4131** against the room's 1180.53 / 1162.98 / 4130.04, with crit 20 % / 120 %, mobility 6, stability reduction 60 %. The `StatMap` log for the same battle shows `helix=131 love=77 pattern=231 weapon=31`, `%ATK=170 %HP=270 %DEF=170` — every term the reconciled one. **Combat-stats blocker closed for a fully-equipped level-60 doll** | **verified in game (operator screenshot + server log)** |
| **P402** | **the base curve, from two dolls.** Nemesis's panel identifies her as doll `1008` (81/204/57 → 703/1656/463, the only match) and turns the curve into three measured constants: `ceil(L1 × K)` with **K = 8.678216 / 8.116201 / 8.120227** for Pow/MaxHp/Armor — each the intersection of both dolls' admissible intervals, so **zero residual**. Against the P389 curve: `Pow 6.95×1.2487`, `HP 6.95×1.1678`, `DEF 6.95×1.1684` — **Pow grows faster**, which is why no single curve ever fit. Also: the pattern is a **maxed-pattern constant** (231/616/231 on both dolls) and the helix 12 % must apply **only when a helix exists** (Nemesis prints 5 %, Groza 17 %). **All 67 dolls now compute — no per-doll table** | build 0 errors, server up; **Nemesis not yet re-read in game** |
| **P403** | **Pow's growth is rarity-dependent; HP and DEF are not** *(withdrawn in P404)*. Phaetusa = doll `1060` (**5★**, L1 92/245/65) gives a base block of 802/1989/528. HP **1989** ✓ and DEF **528** ✓ fall inside the 4★ intervals, but Pow **802** is unreachable — the 4★ Pow interval caps at 8.679 (→ 799) while she needs `(8.706522, 8.717391]`. Two-constant rarity split implemented | build 0 errors; **superseded** |
| **P404** | **the per-doll attack growth is `f7`, a table field — not rarity.** The doll's `PropertyData` row carries a growth tier in field 7 (six values: 400/500/600/700/800/900). Solving `ceil(stat × (base + perTier × f7))` across all three dolls gives `perTier` **non-zero for Pow** but **exactly 0 for MaxHp and ShieldArmor** — which is *why* ATK was the only stat whose growth appeared per-doll. Rarity and `f7` are **independent** (both rarities span 400–900), so P403's split was sampling luck and is withdrawn. Wired: `ATK60 = ceil(Pow × (8.641310 + 7.83e-05 × f7))`, all three dolls still exact. **Open:** `perTier` is bounded to `[5.51e-05, 1.014e-04]` — ≤2 points of movement; a tier-400 doll (1034/1070) would settle it (this model 841–842 vs rarity 846) | build 0 errors, server up; **not yet re-read in game** |
| **P405** | **Soppo settles the tier question and exposes a weapon bug.** Doll `1076`, L1 97/240/62, tier **600** — the same tier as Groza but **5★ vs her 4★** — and the two admit a **common** constant `(8.690722, 8.693548]`. Two dolls of different rarity sharing one tier **kills the rarity hypothesis**; `f7` survives. Range narrowed again `5.51e-5…1.014e-4 → 5.90e-5…8.85e-5`; constants now base **8.647735**, perTier **7.40e-05**. Her Boost panel also read **20 % = Weapon 15 % + Covenant 5 %**, and `PropertyData[41196] = { Pow 56, PowPercent 150 }` — the weapon carries its **own attack percentage** in field 29, which `WeaponAttack` never read. `WeaponContribution` now returns both. **All four dolls exact** | build 0 errors, server up; **not yet re-read in game** |
| **P406** | **VERIFIED IN GAME — Soppo 1502 / 881 / 3008** against her room's 1501.20 / 880.95 / 3007.20, the exact P405 prediction. Log: `%ATK=200 helix=0 love=120 pattern=231 weapon=56` — **20 % = weapon 15 % + covenant 5 %**, the branch that was broken until P405. Four dolls now verified against their panels (helix/no-helix, 4★/5★, percentage/no-percentage weapon, tiers 400/600/900); **every branch of `BuildStatMap` has been exercised live** | **verified in game (screenshot + server log)** |
| **P407** | **Welrod sets the precision floor: ±1 point and no better.** Welrod = doll `1063`, tier **600** (no new tier), ID'd by HP 3479.70 / DEF 973.35 **exact**; her weapon `PropertyData[41175] = { Pow 45, PowPercent 150 }` confirms the weapon path a third time. But tier 600 now has three dolls whose admissible constants are **disjoint** — Groza K∈(8.6774, 8.6935], Soppo (8.6907, 8.7010], Welrod (8.7013, 8.7143] — so **no** (base, perTier) fits all five. Brute force over the whole space bottoms out at total error **1**, which is what the code already produces (Welrod −1, others exact). **Constants unchanged.** Consequence: measuring tiers 500/700/800 would **not** make the model exact — the residual is per-doll, not per-tier | build 0 errors; **Welrod verified against her panel** |
| **P408** | **the cause of the last point: the game multiplies a FRACTIONAL Pow we cannot read.** Holding `K = 8.68` and solving for the `pow` each verified base needs gives offsets of **−0.07 / +0.04 / +0.18 / +0.34 / +0.25** — all inside ±0.5, which is the signature of a decimal rounded to an integer. Our tables are all protobuf varints, so the fractional input is absent. Every family searched bottoms out at error **1**: single constant (4), `ceil`/`round`/`floor` of `pow × (a + b·tier)` (1), three-parameter (1), two-step rounding (**no solution**). Structurally excluded too — within tier 600 Welrod needs a *higher* multiplier than Soppo despite a *smaller* `pow`, so no monotone function of (pow, tier) can fit. **More dolls and the unmeasured tiers cannot help; only the client binary can.** The tier term stays (it beats a constant 1 to 4) | **no code change — current constants provably optimal for integer inputs** |
| **P409** | **OPERATOR CONFIRMED: combat and refitting room agree. Combat-stats workstream closed.** The stat chain is computed entirely from tables — no per-doll data, no hand-filled table — so the whole roster and any future doll are covered by the same three expressions. ATK base accurate to ±1 (the `pow`-rounding floor of P408); MaxHp, ShieldArmor, weapon flat + %, helix, affinity, pattern and covenant are exact. Dispatch out of scope by instruction. Five dolls verified (screenshots + server log where possible) covering helix/no-helix, 4★/5★, %/no-% weapons and tiers 400/600/900 — **every branch of `BuildStatMap` exercised against real game data** | **verified in game (operator)** |
| **P410** | **BUG FIX — a universal key's evolution now follows the KEY, not the doll.** Reported: evolve a Common Key, move it to another doll, upgrades drop. Cause: `TalentKeyClaims.InstanceId` packs the **doll id** into bits 20–51 (needed to route `CS_PublicTalentItemLevelUp`), and `GunEntity.KeyStates` was keyed by that doll-scoped id — so the same key on another doll minted a different id and read back 0. Wire id **unchanged**; new `StateId()` clears bits 20–51 leaving `high \| keyId`, stable across dolls. Level-up writes canonical (and drops the legacy copy), `State()` and `KeyPercentBonuses` read canonical with a doll-scoped fallback so existing saves migrate, and `TransferState()` moves the evolution onto the new doll on install. Verified: same key on Groza and Soppo collapse to one slot `0xB0000000000DBC1B`; common/expansion stay separate; routing fields still recoverable | build 0 errors, server up; **did not fix an already-broken save — see P411** |
| **P411** | **BUG FIX second pass — P410's migration had an id bug, and existing saves were still split.** DB after the repro: key installed on **Soppo (1076)**, evolution sitting on **Groza (1017)**. `TransferState` searched for the legacy id with the high half **zeroed** (`0x000000003F9DBF99`) while the save carries `0xB00000003F9DBF99` — the `0xB0…` family marker must be preserved. It now takes the family from the incoming id and matches **canonical or legacy (same key id + same family, any doll)**. Added `HealInstalledKeyStates`, run at the top of `HandlePublicTalentSkillItems` (fires on login), which moves every installed key's state onto the doll that holds it and saves once. Dry-run on the real values: Groza `{0xB00000003F9DBF99: 9939041525258}` → Soppo `{0xB0000000000DBF99: 9939041525258}`, rows attr 30/29/9 all lvl 10. Wire proof: the post-move reply had **no `locked` field**, which is what renders as `3.0%` + two `Unknown` rows | build 0 errors, server up; **still reset — see P412** |
| **P412** | **BUG FIX third pass — the uid names the MINTING doll, not the holder.** DB showed the *same* key id with *different* values on two dolls: Groza `{…: 7690}` (partial, attr 30 only) and Soppo `{…: 9939041525258}` (full). `12682136551742619545` = `0xB00000003F9DBF99` decodes to **gunId 1017 / keyId 901017** *always* — 901017 is Groza's own Common Key and the client re-sends that id wherever the key is installed. So level-ups routed to Groza while the panel read Soppo; seeing no state, each Evolve restarted from zero and left the partial behind. Fix: state is keyed by **key id alone** (`StateId`); `ResolveHolder` routes a level-up to the doll that actually holds the key; `StateAcross` returns the **richest** word for that key anywhere on the account and `Build` uses it for both installed and owned entries, so the damaged save displays correctly with **no migration**; level-up trims the stale copies from other dolls. `StateOn` keeps the P410/P411 shapes as fallbacks so nothing is lost | build 0 errors, server up; **still reset — see P413** |
| **P413** | **THE ACTUAL BUG: the move reply hard-coded `Locked = 0`.** `HandleGunPublicTalentSkillItemBelong2` (`GunHandler.cs:1220`) **does exist** and performs the move correctly — P412's "no handler" claim came from a `grep \\| head -6` that truncated the handler off the list; compiling caught the duplicate (`CS0111`). The real defect is one literal in the reply: `Public1 = { …, Locked = 0 }`, so every move told the client the key had never been evolved and the panel repainted at default regardless of what the database held. Fixed to `Locked = TalentKeyClaims.StateOn(gun, uid)`, and `TransferState(roster, gun, …)` now runs before the slot is written so the word lands on the doll that holds the key (keeping `KeyPercentBonuses` right in battle too). P412's `StateId`/`StateAcross`/`StateOn`/`ResolveHolder` all stand | build 0 errors, server up; **verification = operator move test** |
| **P414** | **THE ARCHITECTURAL FIX, identified by the operator: a key is an INVENTORY item, so its evolution belongs to the ACCOUNT, not the doll.** `GunEntity.KeyStates` stored an inventory item's state on a doll — the doll is a *location*, not an owner — and every bug in P410–P413 was compensation for that. New table **`PublicTalentKeys`** (`PublicTalentKeyEntity`: `KeyId`, `State numeric(20,0)`, `AccountUid`, unique on `(AccountUid, KeyId)`), migration `20261103090702_AddPublicTalentKeyState` (applied at startup), and `PublicTalentKeyStore` with `Load`/`Get`/`Set` plus `ImportFromGuns` which copies leftovers from the doll dictionaries **once**, richest word per key. Level-up, `Build`, the `Belong2` reply and `KeyPercentBonuses` all read/write the account row; `StageHandler` gained the `DbContext` for the last. **One key, one evolution — enforced by a database constraint, not by id arithmetic** | build 0 errors; **broke the key list — see P415** |
| **P415** | **REGRESSION FIX: the key-state import crashed the key list, so NO keys rendered.** `ImportFromGuns` asked EF per key with `FirstOrDefault`; a query does not see `Add()`ed-but-unsaved entities, so two dolls holding the same key produced two rows and `SaveChanges` hit `23505 duplicate key … IX_PublicTalentKeys_AccountUid_KeyId`. It ran at the top of `CS_PublicTalentSkillItems`, so the throw suppressed the whole reply — no Common Key, no Affinity Key. Fixed: the import tracks a `Dictionary<uint, PublicTalentKeyEntity>` seeded from the DB and updated as it adds, merging richest-value; the import **and** `Build`'s state load are wrapped in try/catch so nothing in the migration path can stop the list being served. **Data cost, stated plainly:** the original word `9939041525258` (attr 30/29/9) was destroyed by P413's stray-trim; only `7690` (Groza) and `11038217608714` (Welrod) survive, both key `901017`, and the import keeps the larger — it must be re-evolved once | build 0 errors, server up; **verification = operator relog** |
| **P416** | **`f23` is now retail-shaped — and the bytes match exactly.** Decoded from four retail units / three dolls / three levels: `f23` = `{101: f22[2] MaxHp, 102: f22[6] Ap, 103: f22[8] WillValue, 105: 3 Potential}` — the mirror is exact and unconditional, and `105` reads **3 on all four**. `BuildStatMap` now returns `(Map, Values)` so the caller reuses the numbers it already computed; `BuildInheritMap` emits `f23`; `SendStageIntoRaw` sends it instead of `LenDelim(23, [])`. Encoding doll 1035 reproduces the capture **byte for byte** (`0a05086510cb23…`), which is the strongest check available without a live capture | build 0 errors, server up; **not yet observed in a battle** |
| **P417** | **`f51` (helix mask) added — plus a correction: the affinity STATS were never missing.** The operator asked why the affinity key counts as open when Groza's stats rise correctly with it; both are true of different things — affinity numbers come from `LovePropertyGroupData` → `f22` (P394, **working and confirmed in game**), while `f52`/`f59`/`f60` are key-ring bookkeeping. Retail's nested gun record decodes as: `f51` `ff7f` = mask **16383**, `f52` `cb9b38` = **921035** (Peak key id, `920000 + gunId`), `f59` `bbcd37` = 927419, `f60` = a key uid — **none carry stats**. `f51` was absent from `BuildRecordTail`; now sent from `DollTalentMask.Build` as a packed varint, matching retail's three shapes (`9a0302ff7f` / `ff3f` for 8191 / **omitted** when nothing is activated) | build 0 errors, server up; **not yet observed in a battle** |
| **P418–P451** | the per-doll stat chain closed (**P418–P426**), attachments equipped and priced server-side (**P427–P436**), the effect layer traced to the `f15` battle buff (**P437–P449**), the set buff captured from retail and implemented (**P450–P451**) | see `audit/06-phases-241-332.md` — each phase records its own evidence; this table resumes here |
| **P452** | **the skills block (`f11`) is three table lookups, not three unknowns**: `f9 = WeaponBreakData[weapon, break].skill`, `f16 = BattleWeaponData.IADBOPNDJMN`, `f13 = BattleWeaponData.IHDKEPFCNJB` gated on `weaponId == dollId*10+3`. 11/11 retail fixtures reproduced exactly; Faye on `Hestia` measured stability **2 → 3** and damage **1236 → 1348** — trait and effect both live, clauses stacking **additively** | **verified in game (operator) + byte-exact fixture replica + live wire `f9/f13/f16`** |
| **P476** | **`f12` carries every installed key, not just the fixed ring.** Decoded from four retail units: fixed keys (`f42`, ring order) → the **Expansion key twice** → the Common ring (`f43`, ring order), every id `TalentKeyBattleSkillData[<key>].BattleSkillId`. The affinity family is falsified as a source (0 of 65 type-4 keys has a battle skill); the `908` pair is structural (4/4 dolls, `f52` absent on all four), not the rare two-expansion-key case. `InstalledKeySkillBytes` replaces the fixed-only builder; `ELMO_KEY_SKILLS=0\|fixed` bisect it. Executed against the live tables: Qiongjiu `1027` → `10270905, 10270902, 10270903, 10270908, 10270908`, and a Common-ring doll's bytes are **identical to retail's** | **verified in game** — Expansion key fires; Common key renders and applies (**2306 without → 2632 with** the key, same doll). The record logged exactly the predicted rings. Two findings recorded, not fixed: a key's baked stat is projected nowhere (item 10), and the uplift is 14.1 % against the key's stated 7 % (audit P476 §4b) |
| **P477** | **the dispatch buff is Vanguard-class only, and a key's baked stat reaches `f22`.** The Dispatch Buff panel scopes the 16/48/16 to "Vanguard Doll" lines; `GunData.Duty` 2 = Vanguard (Faye, Koleda, Zhaohui) and 4 = Sentinel (Qiongjiu, Clukay, Mosin, Nikketa). P447/P448's `Level >= 60` gate was wrong in both directions. `KeyPercentBonuses` now also reads `TalentKeyData.PropertyId → PropertyData` for **all four rings** — own key only, per-key coverage, owner resolved from `f9` (fixed/peak) or `f15` (Common/affinity) — and **scales affinity keys by `LoveTalentKeyData`** (`(1 + f2/100)`, ×1.50 at the affinity cap) | **superseded by P495** — the gate was right only for Lv.1: the ladder carries Vanguard values alone at level 1, and the buff is per class from the moment its fields appear. Qiongjiu logs `dispatch=0` at Lv.1 and `dispatch=231` at Lv.36 |
| **P479** | **the Remoulding Pattern reaches combat: the camp core's `f55`.** Retail's unit record carries `f55 = {f1 idx, f2 packed plugin uids, f3 core id}` on all four captured units; ours jumped from `f52` to `f59`, so the battle UI printed "Unlocks after reaching Level 55" on a Lv.60 doll. `BuildPatternBlock` emits the same three fields from the doll row, slots positional while any is filled, omitted when there is no pattern | **verified in game** — the level-55 bubble is gone (operator, 2026-11-16) |
| **P480** | **the pattern's plugin slots (`f30.f6`) are instances, not ids.** Retail writes `{f1 `PluginData` id, f2 packed rolls (2–3), f3 instance uid, f4 optional gun id}` per slot, six slots; ours were six empty messages since P380, so an equipped flower had an instance in `f55.f2` and nothing to resolve it from — the card did not move. `BuildPluginSlots` fills them from `RemouldingDefaults.Inventory`. A plugin's *effect* is not a stat: it rides `f11` (P481) | build **0 errors**; verified on the deploy — the `f6` line carries `985401` and the `StatMap` unchanged, which is what sent the work to `f11` |
| **P481** | **a plugin's effect is the skills block's `f11`.** A plugin's rolls are `FeaturesEntryData` ids — `1400103` Attack Boost Lv.3, `2200202` Freezing Smite Lv.2, `2401001` Headhunter Lv.1 — and each row carries a `4003xxxx` boost skill (`40030013`, `40032022`, `40031101`). Retail ships them as a **packed `f11`** (44–72 B on all four units, `40030013` among them); this server never sent the field. `BuildBoostSkills` writes one skill per plugin roll; the entry run behind it is `CoreData` (P482/P485) | **verified in game** — log `f11 boost skills - gun 1027 [40030013,40032022,40031101]`; card **2047 → 2088 (▲, +41)** = `2047 × 1.02`. The client applies boost skills **on top of `f22`** and recomputes the displayed stat |
| **P482** | **the `f11` tail is the pattern's Master Entries.** `MasterEntryData` is a six-tier catalogue (Embryo / Seedling / Sprout / Shoot / Bud / Blossom, thresholds 10/20/30/45/60) where each row's `f6` is one boost skill; a doll owns one entry per tier, which is why retail's lists end in 5–6 `4000/4001/4002xxxx` ids after the `4003xxxx` plugin run (`3333…12202` on all four). Passives are real: gun 1056's are **+8 % Attack, +4 % Attack & max HP, +10 % vs Stability Break, +12 % single-target** | **superseded by P485** — the entry set is `CoreData[core].f9…f14`, a table row per doll; the "per-account state, no source" conclusion in this phase was wrong |
| **P484** | **Imagoform gated on the doll's class nodes.** A plugin roll's `FeaturesEntryData.type` is the class (2 Vanguard, 3 Support, 4 Sentinel, 1 unnamed) and its level is the node count; the sum over equipped plugins reproduces both Glaciate's own header and the room's `Imago Factor` (`0·4·1·0` for a Frost Halo with 4 Vanguard + 1 Support nodes). `MasterEntryData.f4` is a per-class requirement vector, so `BuildBoostSkills` appends an entry's skill only when the factor covers it | gate **verified in game** (both directions). The entry ids this phase "captured from the tooltips" were **Qiuhua's** — the panel was showing the wrong core; see P485 |
| **P485** | **`grass_group.f3` is a core id, not a core level — the "Qiuhua" bug.** The client names the core from that field; `CoreData[19]` is Qiuhua and gun `1048` **is** Qiuhua, so the retail value was right and its label was wrong. The constant `19` was stamped on every doll, so every Imagoform claimed Qiuhua's core **and Qiuhua's six entries** — which falsifies P482/P484: the entries are `CoreData.f9…f14` (one row per doll), never account state. `CoreForDoll` resolves each doll's core (65/67 since P489, aliases for romanisation drift), `Apply` writes it at login, `CoreEntries` feeds `BuildBoostSkills`, and `CoreLvUp` no longer writes that field | **verified in game** — the room reads **Sentinel Core - Qiongjiu**, Imago Factor `0·6·1·4`, Embryo active, and the log prints `f11 imago - gun 1027 core 4 factor U0 V6 S1 N4; [Embryo 40010020, … SHORT]; active [40010020]` |
| **P486** | **the pattern's flats are the core row × 7 — P483 answered.** The room prints `⚔245 ♥679 🛡224` for Qiongjiu, which is `CoreData[4].f6/f7/f8` (`35/97/32`) × 7; Qiuhua's `33/88/33` × 7 is exactly the old `231/616/231`, so the constant was the same core bug. `PatternFlats(coreId)` computes it per doll, falling back to the old constants for an unknown core | **verified in game** — `pattern=245`, card **2047 → 2068 / 3965 → 4045 / 1123 → 1114** (the one off-by-one is rounding in my prediction, not the model); room and card now agree |
| **P487** | **the Imagoform gate prints its own shortfall.** `ImagoDeficit` renders each verdict as `Seedling 40020040 SHORT(U1,N2)` — the missing classes and counts, so the log states what a tier needs. With star-6 single-class flowers the account can reach `U6 V12 S1 N16` (keep the two equipped, add one U+6, one Vanguard+6, two Sentinel+6), which covers **all six tiers** including Blossom's `U5 V9 N15` | build **0 errors**, server `07:30:31`, 0 errors; the recommended loadout was equipped and **all six tiers went active** |
| **P488** | **the loadout lands: Imagoform 6/6, and duplicate skills don't stack.** Six flowers give `factor U5 V12 S0 N17` — every tier met, all six entries in `f11`, `Imagoform 6/6` in the room, and the card moves **2068 → 2275**. That is `×1.08` (Bud) + `×1.02` from a single Attack Boost: the run carries `40030013` twice and only one counts, so an `f11` skill id applies **once** however often it appears | **verified in game** — log `active [40010020,40020040,40020060,40000010,40020010,40000020]`, no `SHORT`; card `Attack 2275 ▲`, Combat Effectiveness `10620 → 11895` |
| **P489** | **the core matcher failed on two kinds of name.** `EndsWith("SSR")` also matches `"NemesisSR"` (it ends `sSR`), so a 3-char strip produced `Nemesi`; and `MacqiatoSSR` vs the `Makiatto` icon is romanisation drift. Both left `CoreForDoll` at 0, `Apply` skipped the write, and the stale `19` kept naming Qiuhua. Now: candidates strip **one** rarity token at a time, `CoreAliases` covers the four drifts, the map is built at boot with a `65/67` count, every alias hit and every unresolved doll logged, and `Apply` logs `core corrected {Old} -> {New}` | **verified in game** — boot log `65/67` + four alias lines + two named unresolved (`CharolicSR`, `BiyocaSSR`, neither owned); the login produced `doll 1034 core corrected 19 -> 8` and `doll 1008 core corrected 19 -> 2`, and both panels now read their own cores (`210/595/196`, `252/651/217`) |
| **P495** | **the dispatch buff is a per-class ladder, and the level was 1.** `PropertyData[510000 + level]` carries attack `f83` Bulwark / `f85` Vanguard / `f87` Support / `f89` Sentinel, health `f91–f97`, defence `f99–f105`. Lv.1 fills only the Vanguard fields (16/48/16) — which is why the buff read as class-exclusive — and Lv.36 fills all four. `SC_ControlRoomInfo.Level` was hardcoded to 1; it is now 36, and `DispatchFlats` picks the doll's class. `IsVanguard` deleted | **verified in game** — Qiongjiu `f22 = 2406/4701/1374` with `dispatch=231` (room 2405.53, battle card 2647), Faye `1359/3157/1113` with `dispatch=192` |
| **P496–P499** | **the pre-battle card was short exactly the dispatch term — and nine probes got the *why* wrong.** The card read `f22 − dispatch` on every doll (`337.5 = 231 × 1.465` on Qiongjiu, `200.7 = 192 × 1.05` on Faye) while it did include helix, affinity, pattern, weapon and attachments. Ruled out one at a time: roster stats (`SC_Guns` has none), `SC_StageStart` (34–37 B), `SC_StageUsableGuns` (read as 26 B with no dolls), `ControlRoomInfo.Level` answered *and* pre-pushed, staffed rooms, `SC_ControlRoomScheme` (decoration ids), a roster re-send after the room record, the client settings blob (842 B, byte-stable), and the level-0/ordering theory — tested by holding the roster 2500 ms behind the room reply so the snapshot could not be taken at level 0 | **all superseded by P501** — every one of them changed *values* inside messages the preview was not reading |
| **P501** | **the deployment preview was wrong because we sent too much, not too little.** `SC_StageUsableGuns` carried a full `Gun` record per doll in `lineup_guns`; retail's reply is 27–29 B with no doll records, and with ours present the client rendered the preview from those records instead of the normal stat path — so no Dispatch Room term. Field removed | **verified in game** — Qiongjiu 2406/4701/1374, Faye 1359/3157/1113, CE 13561/7284, room and battle unchanged |

---

## 12. What this page supersedes

- `docs/handoff-global-standalone.md` — the "battle is out of scope / `f22` from `PropertyData` alone"
  paragraph: correct on scope, wrong on what is modelled (§1).
- `docs/audit/06` P273 — "the record tail comes from `TemplateRecordTail`". It has been generated per doll
  since P213; the three `Template*` constants at `StageHandler.cs:218-221` are **dead** and kept only as
  reference.
- `docs/audit/06` P275 — "`f5 = 36`" reads as a value; it is a varint 36, confirmed on 11/11 units, and
  `f10` is a fixed 4-byte blob, not a length.
- `docs/audit/06` P274 — "12 new `f22` attribute ids". Measured: **13** ids beyond our 14, in four groups
  (§4.2), and the map is 26–27 entries because a zero value is omitted.
- `docs/dorm.md:156`, `docs/player-counters.md:3` — status banners older than their own closures; combat
  state is not written there.
