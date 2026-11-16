# The Remoulding Pattern (Growth Data)

The doll's **Remoulding Pattern** — the "Vanguard Core" screen behind the Refitting Room's pattern slot: its level, the
six plugin slots, the Imago Factor and the Imagoform stages. Written 2026-11-02 (Phase 376), after the gate was traced,
the panel made real and a retail capture pinned the wire behaviour.

> **Status: working, verified in game and against a retail capture.** The Overview slot unlocks (it was printing
> "Unlocks after reaching Level 55" on a level-60 doll), the panel lists the account's Growth Data instances, single
> equip / swap / Remove All / Quick Equip all work, and **each action repaints immediately** — no re-entry needed.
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

**The actual input is the doll record:** `Gun.f55 grass_group { idx, plugin_uids, core_level }`. With no `grass_group` at
all the panel has nothing to draw and prints the Growth Data hint. Retail sends it on every levelled doll (`steam6`):
1048 → `idx 60`, six plugin uids, `core_level 19`; 1049 → `idx 30` alone. `idx` is the **pattern level**, not the doll's
combat level.

---

## 2. The model

| piece | where |
|---|---|
| pattern level | `Guns.RemouldIdx` → `grass_group.idx` (0…60) |
| core level | `Guns.RemouldCoreLevel` → `grass_group.core_level` (retail's maxed doll: 19) |
| six slots | `Guns.RemouldPluginUids` (`numeric(20,0)[]`, 6 entries) → `grass_group.plugin_uids` |
| migration | `20261102071548_AddGunRemoulding` |

**NTR override:** every doll is created at `idx 60 / core_level 19` — retail's own maxed doll — in the same spirit as the
affinity cap. Retail starts at `idx 0` with no Growth Data.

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

**The inventory is a real capture** (P378): `tools/captures/steam3.0-5388-growth-data.pcap`, 430 entries in nine
50-entry pages, 375 distinct variants, **220 of them rolling three stats**. `RemouldingDefaults.Captured` holds all 375
verbatim; `Expand` filters on `FlowerStar` and replicates the survivors 8×.

### The number on a tile is a stat total, not a rarity

The roll id is `slot · attribute · 0 · a · b · 0 · level` — the **second digit is the attribute**, the **last is the
level**. The tile prints the total level of each attribute it rolled, measured on five live tiles:

| stc id | stats | tile |
|---|---|---:|
| `995130` | Lv.3 + Lv.3, one attribute | 6 |
| `984301` | Lv.2 + Lv.2, one attribute | 4 |
| `984101` | Lv.2 blue, Lv.1 + Lv.1 red | 2 · 2 |

`ItemData.f9` and `PluginData.f5` are both **falsified** as the source — four flowers with identical values print
different numbers depending only on their rolls. Also note the **`98x` family is the unidentified set**
(`mouldingPattern_Data_Unknown_Guard_N`); the real items are `99x` (`mouldingPattern_Data_Guard_03_4`).

Shipped: `FlowerStar = 4` → 80 variants → 640 copies, verified on the wire and in game (P378).

---

## 4. Messages

| id | message | behaviour |
|---:|---|---|
| 11162 → 11163 | `CS/SC_GunRemouldingPlugins` | the account's plugin list: one entry per captured instance, `gun_id` set on installed copies |
| 11164 → 11165 | `CS/SC_GunRemouldingPluginBelong { gun_id, slot, uid }` | install / uninstall one copy; `uid = 0` clears the slot. One copy lives in one slot, including across dolls |
| 11181 → 11182 | `CS/SC_GunRemouldingPluginBatchBelong { gun_id, repeated uids }` | **empty list = Remove All**, populated = Quick Equip into the first free slots |
| 11158 → 11159 | `CS/SC_GunRemouldingCoreLvUp { core_level, idx, gun_id }` | the panel's **Max Level**; clamps to the caps and never lowers. **Nothing is charged** — the payload has no item ids or counts, so the Growth Data price is unwritten rather than guessed |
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

## 5. The combat side — `f55` in the camp record

The room reads `Gun.grass_group` from the login roster. **Combat reads the camp unit record**, and that record carried no
pattern block until P479 — so opening the pattern screen in battle printed the same static "Unlocks after reaching Level
55" hint the room printed before P376.

Retail's camp core carries `f55` on every captured unit (`golden/msg_10307_3.0-5388.bin`):

```
f55 { f1 = idx (45 / 60 / 60 / 1), f2 = six packed plugin instance uids (54 B), f3 = core level (14 / 34 / 13 / 37) }
```

`StageHandler.BuildPatternBlock` emits the same three fields from `RemouldIdx`, `RemouldPluginUids` and
`RemouldCoreLevel`; slots stay positional while any is filled, and a doll with no pattern gets no field at all. The log
line `StageInto: f55 pattern — gun N idx .. core .. plugins [..]` reports it per deploy.

**The other half is `f30.f6` (P480).** That is not a definition id — retail writes the whole plugin instance per slot,
six slots, `{f1 = `PluginData` id, f2 = packed roll ids (2–3), f3 = instance uid, f4 = an optional gun id}`. The server
sent six empty messages from P380 to P479, so an equipped flower had an instance in `f55.f2` and nothing to resolve it
from. `StageHandler.BuildPluginSlots` now fills the slots from `RemouldingDefaults.Inventory` (`Find(uid)` → stc + rolls),
positional while any slot is filled, and logs `StageInto: f30.f6 plugins — gun N [slot5:…/uid…]`.

**Plugin stats are still not modelled.** The pattern's own contribution to `f22` is the hardcoded `231 / 231 / 616`, and
whether that constant already counts the plugins is the double-count question P462 left open — it needs a controlled
pair (flower on / off) with the room and the card read at each step.

**The plugin's actual effect is the skills block's `f11` (P481).** A plugin's rolls are `FeaturesEntryData` ids —
`1400103` "Attack Boost" Lv.3, `2200202` "Freezing Smite" Lv.2, `2401001` "Headhunter" Lv.1 — and each row carries a
`4003xxxx` boost skill in its field 11. Retail sends those as a **packed `f11`** in the camp unit's skills block; the
server never sent the field until P481, which is why a flower equipped, rendered, and did nothing in the fight.
`StageHandler.BuildBoostSkills` now writes one skill per plugin roll and logs
`StageInto: f11 boost skills — gun N [40030013,…]`. Retail's per-doll tail (5–6 ids) is still unidentified and is
deliberately not written.

**The tail is the pattern's Master Entries (P482), and it is not small.** In game the panel is called **Imagoform** — six
rows, `Embryo / Seedling / Sprout / Shoot / Bud / Blossom`, each printing its stat values (`f4`, e.g. Blossom `3 · 18 · 8`
= `[3,0,18,8]`). `MasterEntryData` is that catalogue in six plant
tiers — Embryo `10001–10055`, Seedling `20001–20067`, Sprout `30010–30055`, Shoot `40001–40067`, Bud `50001–50067`,
Blossom `60001–60067` — each row carrying one boost skill in `f6` and a pattern-level threshold in `f8`
(10 / 20 / 30 / 45 / 60; Embryo has none). A doll owns **one entry per tier**, which is why retail's lists end with 5–6
`4000/4001/4002xxxx` ids after the `4003xxxx` plugin run. The passives are real stats — e.g. gun 1056's entries are
`+8 % Attack`, `+4 % Attack & max HP`, `+10 %` vs Stability Break, `+12 %` single-target — so every doll here is currently
short them. The panel's numbers pin the **tier**, not the entry: nine or ten catalogue rows share each tier's `f4` and
differ only in effect, which the tile shows on its own tooltip.

**The entry selection is captured and gated (P484).** The catalogue is readable; the assignment still is not — no table
keys a doll to entries, `Guns` has no column for them (only `RemouldCoreLevel`, `RemouldIdx`, `RemouldPluginUids`), and
the client never transmits them (`CS_GunRemouldingCoreBelong` 11160 is never sent). So `RemouldingDefaults.Imagoform`
holds what the room's tooltips actually printed — Qiongjiu `1027`'s six entries — and nothing for dolls that have not
been read.

**The Imago Factor gate.** A plugin roll's `FeaturesEntryData.type` is the class (1 unnamed, **2 Vanguard**, **3 Support**,
**4 Sentinel**) and its level is the node count, so a doll's factor is the sum over its equipped plugins and matches both
the flower's own header and the room's `Imago Factor` readout (Glaciate → type2 2 / type4 4; Frost Halo → 4 / 1).
`MasterEntryData.f4` is a four-slot requirement vector per class; `ImagoGateMet` compares the two and
`BuildBoostSkills` appends an entry's skill **only** when it passes. Qiongjiu's factor `U0 V4 S1 N0` is short of all six
tiers, so her list carries no entry skills — which is the correct retail outcome for a doll with one flower equipped.

---

## 6. Still not implemented

| id | message | state |
|---:|---|---|
| 11160/11161 | `CS/SC_GunRemouldingCoreBelong` | no handler; an earlier phase invented core state at login and it had no effect — retail does not send it unasked |
| 11167 | `CS_GunRemouldingPluginDecompose` | missing |
| 11169 / 11173 | plugin lock / batch lock | missing |
| 11171/11172 | `CS/SC_GetGunRemouldingPluginLockPlan` | **placeholder** — `DJNPEOFHKHD = { COFDFFJMNMA = false }`, no rows |
| 11175 / 11177 / 11179 | lock plan get / set / del | missing |
| 11197 | `CS_GunTransform` | missing |

Each of those is a spinner when clicked. The Growth Data **currency cost** of a level is also unwired (see 11158).

---

## 6. Evidence

| artefact | what it shows |
|---|---|
| `tools/captures/steam3.0-5388-remoulding.pcap` | retail's requests and echo replies for Remove All, Quick Equip and a single equip (11181/11182, 11164/11165), 1-based `slot` |
| `tools/captures/steam6.pcap` (`SC_Guns`, doll 1048) | `grass_group { idx 60, 6 plugin uids, core_level 19 }` |
| live logs 2026-11-02 | the gate before/after, the 0-based/1-based slot defects, Remove All clearing the DB while the panel stayed full, and the echo-only fix |
| operator, in game | the slot unlocks at 60/60, six slots fill, swap and Remove All and Quick Equip all repaint immediately |

Tools for the next session: `python tools/gf2cap/gf2cap.py dump tools/captures/steam3.0-5388-remoulding.pcap --id 11182`,
and the live server log for `GunRemouldingPluginBelong:` / `GunRemouldingPluginBatchBelong:` / `GunRemouldingCoreLvUp:`.
