# The Remoulding Pattern (Growth Data)

The doll's **Remoulding Pattern** — the "Vanguard Core" screen behind the Refitting Room's pattern slot: its level, the six
plugin slots, the **Imago Factor**, the **Imagoform** stages and the stats they contribute. Written 2026-11-02 (P376);
rewritten 2026-11-16 after P479–P489 closed the combat side.

> **Status: complete and verified in game, end to end.** The room draws the pattern, names the doll's own core, gates the
> six Imagoform entries on class nodes and prints `6/6` when covered; the battle record carries the pattern block (`f55`),
> the plugin instances (`f30.f6`), the plugin skills and the gated entry skills (`f11`), and the pattern's own flats
> (`f22`). Both gate directions are witnessed: all six tiers `SHORT` with two flowers, all six active with six.
> `docs/refitting-room.md` §1.6 keeps the panel inventory; this page is the subsystem.

---

## 1. The gate was `grass_group` presence, not a level

The slot printed the level-55 hint on a doll at 60, and every obvious input was already satisfied:

| candidate | state |
|---|---|
| doll level ≥ 55 | 60, class 5 — passes |
| `SC_SystemUnlocks` → `17002` "Complete Story Campaign 2-1 to unlock Remoulding Pattern" | already sent `true` (`SystemHandler`) |
| the on-screen text | `HintData[398052]` → lang `198885`, a **static** string in the Growth Data tooltip block (398050 "This Growth Data is currently equipped by…", 398051 "No Growth Data, you can obtain some from [Phase Clash]", 398053 "Vocation Type"). Not a comparison — it is the requirement *text* of a feature the client thinks is absent |
| `SC_CountSection` | retail ships 41 sections; no capture carries a `398xxx` key in any of them, so the map is not where this hint lives |

**The actual input is the doll record:** `Gun.f55 grass_group { idx, plugin_uids, core_id }`. With no `grass_group` at all
the panel has nothing to draw and prints the Growth Data hint. Retail sends it on every levelled doll (`steam6`):
1048 → `idx 60`, six plugin uids, `f3 = 19` (its core id, §2); 1049 → `idx 30` alone. `idx` is the **pattern level**, not
the doll's combat level.

---

## 2. The model

| piece | where |
|---|---|
| pattern level | `Guns.RemouldIdx` → `grass_group.f1` (0…60) |
| **core id** | `Guns.RemouldCoreLevel` → `grass_group.f3` — a `CoreData` row id, **not** a level (P485) |
| six slots | `Guns.RemouldPluginUids` (`numeric(20,0)[]`, 6 entries) → `grass_group.f2` |
| migration | `20261102071548_AddGunRemoulding` |

**The column name is legacy.** `RemouldCoreLevel` stores the doll's **core id**; the name survives only because renaming
needs a migration and nothing outside `RemouldingDefaults` reads it. Treat it as `RemouldCoreId` when reading code.

`CoreData` has one row per doll (`1` Papasha … `4` **Qiongjiu** … `19` **Qiuhua** … `60` Welrod). The row is matched to the
doll by icon tail (`RemouldingPattern_Core_<Type>_<Doll>.png`) against `GunData.en_name` (`QiongjiuSSR`) — **65 of 67**
names resolve, four of them through `CoreAliases` because the two tables romanise the name differently (`Macqiato` →
`Makiatto`, `Clukay` → `Klukai`, `Mishty` → `Mechty`, `Dusevnyj` → `Dushevnaya`). The suffix is stripped **one rarity token
at a time**, never with a blind `EndsWith("SSR")` — that test also matches `"NemesisSR"` and used to eat the doll's last
letter (P489). Unresolved dolls (`CharolicSR`, `BiyocaSSR`) are logged by name at boot rather than silently keeping a stale
core. Its `f6/f7/f8` are the flats (§5.4) and its `f9…f14` are the six entries (§5.3).

**NTR override:** every doll is created at `idx 60` — retail's own maxed doll — with **its own core id**, in the same
spirit as the affinity cap. Retail starts at `idx 0` with no Growth Data. `RemouldingDefaults.Apply(gun, tables)` writes
both at login, and `HandleGunRemouldingCoreLvUp` never touches `f3`: a request cannot overwrite a core id with a level.

### Slot numbering is 1-based on the wire

`CS_GunRemouldingPluginBelong.slot` is **1…6** (`{ gun_id, slot 1, uid }` = first circle, captured). Storage is
0-based, so the handler converts: `index = slot - 1`. Two defects came from getting this wrong:

- treating `slot` as an index shifted every install one place and made slots 5 and 6 overwrite each other (the 6th
  never appeared);
- dropping empty slots from the repeated field collapsed `{0,uid,uid2,0,0,0}` into `[uid,uid2]`, so copies landed in
  slots 1–2 instead of their own.

**Both rules are needed:** fill positions *while any slot is filled* (zeros preserved), and **omit the list entirely when
the ring is empty** — an all-zero repeated field reads as "no data" and the panel keeps the old ring (that is why
Remove All cleared the database while the screen stayed full).

---

## 3. A plugin is a rolled instance, not a definition

`GunRemouldingPlugin { id, stc_id, ACEIFDEGLMH (2 or 3 rolled ids), gun_id, MDFIDAFPBJN }`. Filling `ACEIFDEGLMH` with
`PluginData`'s definition ids (`f7`/`f8`) made every entry render as **corrupt**, which is how this was found: those are
five-digit definition ids, while an instance id is seven digits.

**The inventory is a real capture** (P378): `tools/captures/steam3.0-5388-growth-data.pcap`, 430 entries in nine 50-entry
pages, 375 distinct variants, **220 of them rolling three stats**. `RemouldingDefaults.Captured` holds all 375 verbatim;
`Expand` filters on `FlowerStar` and replicates the survivors 8× — shipped at `FlowerStar = 4` (80 variants, 640 copies).

### A roll id is a `FeaturesEntryData` row (P481) — this supersedes P378's decode

A roll such as `1400103` is **not** `slot · attribute · … · level`. It is a `FeaturesEntryData` id, and its row carries:

| field | meaning |
|---|---|
| `type` (f7) | the class — **2 Vanguard**, **3 Support**, **4 Sentinel**, **1** the unnamed blue one |
| level (f9) | the **nodes** it contributes to that class |
| `skill_id` (f11) | the `4003xxxx` boost skill the client applies (§5.3) |
| `f2` | the effect name — "Attack Boost", "Freezing Smite", "Headhunter" |

So the icons on a flower's tile are its class nodes, and they are exactly what the Imago Factor counts: Glaciate
`1400103` (type 4, Lv.3) + `2200202` (type 2, Lv.2) + `2401001` (type 4, Lv.1) = **▲2 · 🔥4**, the pair that tile prints.
`ItemData.f9` and `PluginData.f5` are falsified as the source of that number (four flowers with identical values print
different numbers depending only on their rolls).

Note the **`98x` family is the unidentified set** (`mouldingPattern_Data_Unknown_Guard_N`); the real items are `99x`
(`mouldingPattern_Data_Guard_03_4`).

---

## 4. Messages

| id | message | behaviour |
|---:|---|---|
| 11162 → 11163 | `CS/SC_GunRemouldingPlugins` | the account's plugin list: one entry per captured instance, `gun_id` set on installed copies |
| 11164 → 11165 | `CS/SC_GunRemouldingPluginBelong { gun_id, slot, uid }` | install / uninstall one copy; `uid = 0` clears the slot. One copy lives in one slot, including across dolls |
| 11181 → 11182 | `CS/SC_GunRemouldingPluginBatchBelong { gun_id, repeated uids }` | **empty list = Remove All**, populated = Quick Equip into the first free slots |
| 11158 → 11159 | `CS/SC_GunRemouldingCoreLvUp { core_level, idx, gun_id }` | the panel's **Max Level**; only `idx` moves, clamped to 60. `core_level` is **not** written back — `f55.f3` is a core id (P485). **Nothing is charged**: the payload has no item ids or counts, so the Growth Data price is unwritten rather than guessed |
| 11402 → 11403 | `CS/SC_TutorialFinish` | group **9201** is the pattern's system tutorial; it is answered *and* recorded, or the page re-offers it every visit |

**The reply is the whole protocol — echo only.** Retail's captured stream is request → echo, with nothing after
(`remoulding-retail-2`, 2026-11-02):

```
CS 11181 { gun_id 1051, plugin_uids [6] }  →  SC 11182 { gun_id 1051, plugin_uids [6] }
CS 11181 { gun_id 1051 }                   →  SC 11182 { gun_id 1051 }
CS 11164 { gun_id 1051, slot 1, uid }      →  SC 11165 { gun_id 1051, slot 1, uid }
```

No `11163`, no `SC_Guns`, no `SC_NewGun`. Our handlers replied *and then* pushed the roster, the doll record and a
fresh list; the echo painted and the pushes re-rendered from cached data, so only the first action of a session looked
right and re-entering the page "fixed" it. Removing the pushes fixed the repaint. **Do not add a roster or list push to
these handlers.**

---

## 5. The combat side

The room reads `Gun.grass_group` from the login roster; **combat reads the camp unit record**, which carried no pattern
block until P479 — so opening the pattern screen in battle printed the same static hint the room printed before P376.
Four fields now carry the pattern into a fight.

### 5.1 `f55` — the pattern block

Retail's camp core carries it on every captured unit (`golden/msg_10307_3.0-5388.bin`):

```
f55 { f1 = idx (45 / 60 / 60 / 1), f2 = six packed plugin instance uids (54 B), f3 = core id (14 / 34 / 13 / 37) }
```

`StageHandler.BuildPatternBlock` emits the same three fields from `RemouldIdx`, `RemouldPluginUids` and
`RemouldCoreLevel`; slots stay positional while any is filled, and a doll with no pattern gets no field at all. Log:
`StageInto: f55 pattern — gun N idx .. core .. plugins [..]`.

### 5.2 `f30.f6` — the plugin instances (P480)

That field is not a definition id: retail writes the whole instance per slot, six slots,
`{f1 = PluginData id, f2 = packed roll ids (2–3), f3 = instance uid, f4 = an optional gun id}`. The server sent six empty
messages from P380 to P479, so an equipped flower had an instance in `f55.f2` and nothing to resolve it from.
`BuildPluginSlots` fills them from `RemouldingDefaults.Inventory` (`Find(uid)` → stc + rolls), positional while any slot is
filled. Log: `StageInto: f30.f6 plugins — gun N [slot5:…/uid…]`.

### 5.3 `f11` — two runs, in this order

Retail's list is a run of `4003xxxx` **plugin skills** followed by a run of `4000/4001/4002xxxx` **entry skills**
(`3333…12202` on all four captured units). `BuildBoostSkills` writes both.

**The plugin run (P481).** One `skill_id` per plugin roll, in slot order then roll order. Before P481 the server never
sent `f11` at all, which is why a flower could be equipped, render in the room, and do nothing in the fight.
Log: `StageInto: f11 boost skills — gun N plugins [..]`.

**Duplicate skills apply once (P488).** Two flowers rolling the same skill put that id in `f11` twice; the card counts it
once — `2068 × 1.08 × 1.02 = 2275`, not `× 1.12 = 2316`. Before "fixing" a flower whose boost looks missing, check for a
duplicate: the wire keeps one entry per roll, and deduplication is the client's.

**The entry run — the Imagoform (P482/P485).** Six rows, `Embryo / Seedling / Sprout / Shoot / Bud / Blossom`, one
`MasterEntryData` per tier, taken from **`CoreData[core].f9…f14`** — a table row per doll, not per-account state. Each row
carries its effect (`f3`) and its boost skill (`f6`).

**The gate.** `MasterEntryData.f4` is a four-slot requirement vector per class (`U, Vanguard, Support, Sentinel`), and a
doll's **Imago Factor** is the sum of its equipped plugins' nodes (§3). `ImagoGateMet` compares the two and writes the
entry skill **only** when the factor covers the vector; the rest are logged `SHORT` with the exact deficit:

```
StageInto: f11 imago — gun 1027 core 4 factor U5 V12 S0 N17;
  [Embryo 40010020, Seedling 40020040, Sprout 40020060, Shoot 40000010, Bud 40020010, Blossom 40000020];
  active [40010020,40020040,40020060,40000010,40020010,40000020]
```

Qiongjiu's vectors: Embryo `V2 N4`, Seedling `U1 V3 N6`, Sprout `U2 V5 N7`, Shoot `U3 V6 N9`, Bud `U4 V6 N13`,
Blossom `U5 V9 N15`. Support is never required, and `U` and `N` are the binding classes — six single-class star-6 flowers
reach `U5 V12 N17`, where `U5` is exactly Blossom's need.

### 5.4 `f22` — the pattern's flats

The panel header prints them: **Qiongjiu `⚔245 ♥679 🛡224`**, which is `CoreData[4].f6/f7/f8` (`35 / 97 / 32`) × 7.
Qiuhua's core 19 (`33 / 88 / 33`) × 7 is `231 / 616 / 231` — the constant this server used to hardcode for every doll, so
the old "pattern flats" were Qiuhua's core. `StageHandler.PatternFlats(coreId)` computes it per doll and falls back to the
old constants only for a doll with no core.

**The ×7 is measured, not derived.** Every doll here is `RemouldIdx 60` (`Lv.60/60`); how the factor scales below 60 is
untested.

---

## 6. Verified state

| what | value |
|---|---|
| room header | `Sentinel Core - Qiongjiu`, `Lv.60/60`, `245 / 679 / 224` |
| Imagoform | `6/6` with six flowers (`U5 V12 S0 N17`); `1/6` with two (`U0 V6 S1 N4`) |
| battle card | at dispatch **Lv.1**: `ATK 2275` = `2068 × 1.08 (Bud) × 1.02 (one Attack Boost)`; HP `4045/4045`; DEF `1114`; crit `30.0 %` / `131.9 %`. At **Lv.36** (P495) the same doll reads `2406 / 4701 / 1374` → card `2647` |
| `StatMap` | `pattern=245` (was 231), `%ATK 465 / %HP 265 / %DEF 170` |
| pre-battle card | agrees with the room and the battle card since P501 (`SC_StageUsableGuns` carries no `lineup_guns`) |

---

## 7. Still not implemented

| id | message | state |
|---:|---|---|
| 11160/11161 | `CS/SC_GunRemouldingCoreBelong` | no handler; the client never sends it unasked, and `f55.f3` is a core id assigned at login (P485) |
| 11167 | `CS_GunRemouldingPluginDecompose` | missing |
| 11169 / 11173 | plugin lock / batch lock | missing |
| 11171/11172 | `CS/SC_GetGunRemouldingPluginLockPlan` | **placeholder** — `DJNPEOFHKHD = { COFDFFJMNMA = false }`, no rows |
| 11175 / 11177 / 11179 | lock plan get / set / del | missing |
| 11197 | `CS_GunTransform` | missing |

Each of those is a spinner when clicked. The Growth Data **currency cost** of a level is also unwired (see §4), and two
inputs remain unmeasured: how the `×7` scales below `Lv.60`, and what `CoreLvUp`'s `core_level` field actually raises.

---

## 8. Evidence

| artefact | what it shows |
|---|---|
| `tools/captures/steam3.0-5388-remoulding.pcap` | retail's requests and echo replies for Remove All, Quick Equip and a single equip (11181/11182, 11164/11165), 1-based `slot` |
| `tools/captures/steam3.0-5388-growth-data.pcap` | 430 plugin instances in nine pages — 375 variants, 220 with three rolls |
| `tools/captures/golden/msg_10307_3.0-5388.bin` | the camp `f55` blocks, the `f11` plugin/entry runs (`3333…12202`), the four units' entry tails |
| `tools/captures/steam6.pcap` (`SC_Guns`, doll 1048 = Qiuhua) | `grass_group { idx 60, 6 plugin uids, f3 = 19 }` — 19 is Qiuhua's **core id**, the origin of the core bug |
| live logs 2026-11-02 … 2026-11-16 | the gate before/after, the 1-based slot defects, the echo-only fix, the core-id bug, and the gate in both directions |

Tools: `python tools/gf2cap/gf2cap.py dump tools/captures/steam3.0-5388-remoulding.pcap --id 11182`, and the live log for
`GunRemouldingPluginBelong:` / `GunRemouldingPluginBatchBelong:` / `GunRemouldingCoreLvUp:` / `StageInto: f55 pattern` /
`StageInto: f30.f6 plugins` / `StageInto: f11 boost skills` / `StageInto: f11 imago`.
