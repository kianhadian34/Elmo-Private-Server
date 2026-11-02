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

`GunRemouldingPlugin { id, stc_id, ACEIFDEGLMH (two rolled ids), gun_id, MDFIDAFPBJN }`. The two values in
`ACEIFDEGLMH` differ between copies of the same `stc_id` — the capture holds `983101` three times with three different
pairs. Filling them with `PluginData`'s definition ids (`f7`/`f8`) made every entry render as **corrupt**, which is how
this was found.

Those definitions are real, though: `PluginData` (128 rows) ∩ `ItemData` `f6 = 99` is the Growth Data set. This build
ships **no roll table**, so the inventory the panel lists is the captured instance list (41 copies, verbatim) held in
`RemouldingDefaults.Inventory` — account-independent, and labelled as such in source. It becomes derived when a roll
table or a richer capture arrives.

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

## 5. Still not implemented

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
