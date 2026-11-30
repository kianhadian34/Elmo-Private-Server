# The Refitting Room — what the server does, panel by panel

The Refitting Room (Barrack → a doll → **Overview / Fortification / Neural Helix**, plus the weapon and
attachment screens and the **Pattern Remoulder**) is the largest surface the server exposes after login, and it is the one
with the most *silent* failures: an unimplemented handler throws inside the generated base, the dispatcher swallows it and
sends nothing, and the client keeps its loading spinner up for ever. A missing handler here reads as a frozen screen, not as
an error.

This page is the inventory: **what is implemented, what is only canned data, what is missing**, with the file that owns each
answer. Deep material lives in the companion documents it links to.

Written 2026-11-01 (audit P364) against client `3.0.5400.15024.28917.3300`; statuses re-checked against source and
corrected 2026-11-16 (P489) — the Pattern Remoulder is closed, and one row that said `11191` was missing contradicted §1.3.

---

## 1. Panels and the messages behind them

Legend — **VERIFIED** = exercised in game and confirmed by the operator; **IMPL.** = implemented and answered, not
re-verified recently; **CANNED** = the reply is a hardcoded capture, not derived from the account; **PLACEHOLDER** = answers
a shape retail does not send (usually empty); **MISSING** = no override exists, so the client hangs on the click.

### 1.1 Dolls (Overview / levelling / expansion)

| id | message | handler | status |
|---:|---|---|---|
| 11101 | `SC_Guns` (roster push) | `GunHandler.HandleGuns`, pushed from `LoginHandler` | **VERIFIED** — every screen renders from this record |
| 11111 | `CS_GunLevelUp` → `SC_GunLevelUp` | `GunHandler.HandleGunLevelUp` | **VERIFIED** — charges item 25, multi-level jumps priced correctly (`docs/doll-levelling.md` §6) |
| 11109 | `CS_GunClassUpdate` → `SC_GunClassUpdate` | `GunHandler.HandleGunClassUpdate` | **VERIFIED** — requires cap, charges `GunClassData.ItemCost` |
| 11135 | `CS_GetGunPublicSkillItem` | `GunHandler.HandleGetGunPublicSkillItem` | IMPL. |
| 11118 | `CS_GunTalentReset` | — | **MISSING** |
| 11122 / 11124 / 11126 | level-up finish / reduce-cd / exit | — | **MISSING** (the client sends these around the training screen; no click has hung on them yet) |

> **The rail down the left side** is not built from `SC_Guns`. It comes from `SC_LobbyGetGunSetting` (29163): one entry per
> owned doll carrying her `costume_id`. This client never *requests* it (`CS_LobbyGetGunSetting` is never sent on
> `3.0.5400`), so it is pushed at login — and, since P365, pushed again in the gacha reply, because a doll granted after
> login was otherwise missing from the rail until a relog. A stale list does not produce an error screen: the card binder
> throws `NullReferenceException` once per card per frame (`Player.log`) and the rail renders as blank cards plus a `?`.
>
> **The costume id must be one the client can resolve, and `GunData.f38` is the safe value** (P504). Each card resolves a
> portrait from a costume, and `LoopGridView.Update()` binds the whole visible range in one pass — so the *first* card
> whose portrait cannot be resolved aborts every card in that frame, and the binder retries on the next one. One wrong
> costume id therefore blanks the entire rail, drops the frame rate to **4-5 fps** and greys out `Combat Start`, while the
> server's data looks perfect. Measured on Ksenia `1036`: `costume 1103601` (a `CostumeData` row, `Skin_0002`) blanks the
> rail with 1,331 grid exceptions; `costume 1103600` (`f38`, which has **no** `CostumeData` row at all) renders and combat
> starts. The grant path used to substitute the `CostumeData` row for `f38` — that substitution is gone, and `f38` is kept
> unless it is zero.
>
> **Diagnosing a blank rail.** `python tools/ntrlog/ntrlog.py exceptions <Player.log>` — the signature to look for is
> `MCFKJOMLPEL.KMENBFCAOKG` → `PINDGJPLLOE(UnityEngine.UI.Image, System.String, System.UInt32)` →
> `CFFHJIPLJPG.FLNIAKLCOME` under `SuperGridScrollerController`; the count (dozens vs hundreds) tells you whether the room
> was merely opened or left sitting. Then bisect the doll, not the message: `ELMO_ROOM_SKIP_GUNS=<id>` omits her from the
> rail, and restoring her with one field changed at a time (costume first) identifies the offending value. Do not assume
> the newest doll is guilty — P503 blamed Koleda for a fixture that was poisoning every pull, and P504 blamed Ksenia for a
> costume the grant path wrote.

### 1.1a Attachments — Remove All is a slot-less request

`CS_GunWeaponModBelong` (11068) is one message doing three jobs, distinguished only by its fields:

| Request | Meaning | Answer |
|---|---|---|
| `{ weaponId, slot 1..4, weaponModId }` | equip that slot | echo of the slot's new contents |
| `{ weaponId, slot 1..4 }` | unequip that slot | echo with `weaponModId = 0` |
| **`{ weaponId }`** — no slot at all | **Remove All** | four `SC_GunWeaponModBelong` packets: slot 1..4, each with the **removed** mod id, no weapon id |

The third form was read as "slot 1" for a long time, so the button appeared to do nothing on a weapon with several
attachments: it cleared `slots[0]` and left the rest (P508). It now clears every slot and answers with retail's reply,
captured live from the Steam (Haoplay `3.0.5388`) client (P519,
`tools/captures/haoplay-3.0.5388-remove-all-261129.pcap`):

```
client seq 304   CS_GunWeaponModBelong  08 28            { weaponId: 40 }
server seq 304   ONE main message, four packets:
                 10 01 18 dc 05   slot 1, mod 732      10 02 18 e7 09   slot 2, mod 1255
                 10 03 18 d6 04   slot 3, mod 598      10 04 18 ea 05   slot 4, mod 746
```

**The four rules that shape encodes** (each one cost a phase to learn):

- **echo the removed mod, not `0`** — the echoes tell the client which instances were detached; `0` says "nothing was
  removed" and moved nothing (P509);
- **no weapon id** — correlation is by sequence id; retail sends only `slot` + `weaponModId`;
- **one message, four packets** — separate messages with the same seq are de-duplicated by this client (P509);
- **nothing else** — no roster, no `SC_RemoveGunWeapon`, no `SC_GunWeaponMods`, no second message.

**Verified in game on our client (P519), driven end to end:** `Weapons.EquippedModIds` `{433,440,449,465}` →
`{0,0,0,0}`; the attachment page goes to "No attribute bonus" with four empty slots; the doll overview drops from
**148 %** to **145 %** and its weapon-card region is **pixel-identical** to a zero-attachment reference; `Player.log`
carries neither `same key has already been added` nor `HLCDNNPNAIA`.

### 1.1b Fortification (V0–V6) — the ability levels, and how they reach combat

| id | message | handler | status |
|---:|---|---|---|
| 11103 → 11104 | `CS/SC_GunUpgrade` | `GunHandler.HandleGunUpgrade` | **VERIFIED** — 30 archives per level (`GunData.CoreItemId`), cap V6, echoes the grade **and** the new archive count (a spent-to-zero item must be sent as an explicit `0`; P143) |
| — | the ability levels a grade grants (not a message) | `TalentKeyClaims.GradeSkills` / `GradeModules` | **VERIFIED (P532)** — `GunGradeData.f4` at the doll's grade, `f5` for the module tail; operator-confirmed in game on Makiatto `1034` at **V1, V3 and V6**, each record matching a list printed before she was fortified (V6: `0403/0502/0702/0803`, two level-3 ids) |
| — | key-modified skill variants (`ReplaceSkillData`) | `TalentKeyClaims.ReplacementGroups` | **VERIFIED (P533)** — only a **fixed** key the doll carries opens its row (`TalentKeyData.f14`, 60/60 resolve; no Common/Expansion/affinity key names one). A keyless V6 doll keeps `…0502 / …0702`; on Makiatto only line 7 loses the key's two extra effect clauses, line 5's variant being data-identical to its plain skill |

**Why this needed wiring at all.** The Fortification tab paints from `Gun.grade` (field 6 of `SC_Guns`) plus the
client's own `GunGradeData`, so it has always looked right. The **battle** executes the five skill ids the camp record
carries, which were hardcoded to the V0 set — a V6 doll fought with level-1 abilities and the module tail of the grade
below her. `GunGradeData` row `gunId*100 + N` is the doll at **grade N-1** (row 1 has no cost, rows 2…7 each carry
`cost_piece = 30`), and its `f4` names the one skill each level reaches; taking the highest level per line reproduces
retail's captured V6 list exactly. `f11` — the CSV that looks like the answer — is display-only: it omits the 08xx
line and on doll `1045` holds a module in a skill's place.

A fortification changes **no stats** in this build: `GunGradeData` has no stat field and `BuildStatMap` has no
fortification term. The observable difference is the skill id in the fight (e.g. `1034` at V1: `10340501 → 10340502`,
module `103405011 → 103405022`), which the server logs once per deployment as
`StageInto: gun N grade G skills […]`.

### 1.2 Neural Helix (per-doll talent tree)

| id | message | handler | status |
|---:|---|---|---|
| 11116 | `CS_GunTalentLvUp` → `SC_GunTalentLvUp` | `GunHandler.HandleGunTalentLvUp` | **VERIFIED** — validates tree/condition/cost, replies on refusal, sends the activation mask (f5) |
| — | unlock gate (not a message) | `PlayerCounterHandler` counter section 6 + `DollConditionCounters` | **VERIFIED** — `SC_CountSection` achievement map |
| — | relog restore (not a message) | `Services/DollTalentMask.cs` → `Gun.DKKBDFJPOOA` (f51) | **VERIFIED** |
| 11187 | `CS_GunSpTalentLvUp` | — | **MISSING** |
| 11191 | `CS_PublicTalentItemLevelUp` | `PublicTalentHandler.HandlePublicTalentItemLevelUp` | **VERIFIED** (P377) — this is the universal-key evolution, listed in full at §1.3; the earlier "missing" note here was wrong |
| 11148/11150/11152/11154 | lock-plan editing (attachments) | `GunWeaponHandler` / `LockGunWeaponHandler` | **VERIFIED** (P347–P362) |

Full record: [`neural-helix.md`](neural-helix.md). The **Common Key node `#-02` is FIXED (P366)** — when every spine
tier is active the server activates the node, sets `f44` and `f47`, and the key appears in the belt; an unfinished doll
has none of that. The click itself is still refused by the client, so the activation is derived rather than clicked
(§12 of that document).

### 1.3 Keys — the three rings, plus the affinity ring

| id | message | handler | status |
|---:|---|---|---|
| 11137 → 11138 | `CS/SC_PublicTalentSkillItems` | `PublicTalentHandler.HandlePublicTalentSkillItems` | **VERIFIED** — the account-level key inventory |
| 11139 | `CS_GunPrivateTalentSkillItemBelong2` (Fixed + Peak rings) | `GunHandler.HandleGunPrivateTalentSkillItemBelong2` | **VERIFIED** — toggle, doll-bound keys refused on another doll, repaints both dolls |
| 11141 | `CS_GunPublicTalentSkillItemBelong2` (Common ring) | `GunHandler.HandleGunPublicTalentSkillItemBelong2` | **VERIFIED** — one universal key sits in one ring at a time |
| 11191 → 11192 | `CS/SC_PublicTalentItemLevelUp` (**universal key evolution**) | `PublicTalentHandler.HandlePublicTalentItemLevelUp` | **VERIFIED** (P377) — level build, array choose and row unlock; `locked` is three 16-bit row states, stored and echoed, never parsed ([key-evolution.md](key-evolution.md)) |
| 11193 → 11194 | `CS/SC_GunLoveTalentSkillItemBelong` (**affinity ring**) | `GunHandler.HandleGunLoveTalentSkillItemBelong` | **VERIFIED** (P374) — any affinity key on any doll, one ring at a time, install/switch/uninstall; the ring paints from `Gun.f59/f60` |
| 11189 | `CS_LockGunPublicTalentItem` | `GunHandler.HandleLockGunPublicTalentItem` | IMPL. |

### 1.4 Weapons

| id | message | handler | status |
|---:|---|---|---|
| 11020 → 11021 | `CS/SC_GunWeapons` | `GunWeaponHandler.HandleGunWeapons` | **VERIFIED** |
| 11026 | `CS_GunWeaponLvUp` | `GunWeaponHandler.HandleGunWeaponLvUp` | **VERIFIED** (P219) |
| 11031 | `CS_GunWeaponBelong` | `GunWeaponHandler.HandleGunWeaponBelong` | IMPL. |
| 11042 | `CS_GunWeaponRedDotClear` | `GunWeaponHandler` | IMPL. |
| — | weapon skins | `WeaponHandler.HandleUnlockAllWeaponAndModSkin`, `ReplaceGunWeaponHandler` | IMPL. |
| 11024 | `CS_GunWeaponLockUnlock` | — | **MISSING** |
| 11029 | `CS_GunWeaponDismantle` | — | **MISSING** |
| 11033 | `CS_GunWeaponBreak` | — | **MISSING** |
| 11034 | `CS_GunWeaponEvolution` | — | **MISSING** |
| 11036 / 11038 | weapon polarization (get / select) | — | **MISSING** |
| 11040 | `CS_WeaponCompose` | — | **MISSING** |

### 1.5 Attachments (weapon mods)

**Auto-lock (P534).** The plan dialog's rules are per **mod power** — row 9 is `WeaponPart_ModPower_Ice`, row 0 is
"No Set Effects" — and a matching roll is stamped `exp = 1` at grant time. The master switch (`11144`) **defaults on**,
as retail's captured reply carries `KJDFHNBFOMB = true`; until P534 ours defaulted off, and because this client only sends
`11144` when the toggle is touched, a saved plan locked nothing and reported nothing. A rule whose `count` equals its
attribute count requires every one of them.

| id | message | handler | status |
|---:|---|---|---|
| 11060 → 11061 | `CS/SC_GunWeaponMods` | `GunWeaponHandler.HandleGunWeaponMods` (+ login push, twice) | **VERIFIED** |
| 11064 → 11065 | `CS_GunWeaponModLockUnlock` (padlock toggle) | `GunWeaponHandler.HandleGunWeaponModLockUnlock` | **VERIFIED** |
| 11144/11146/11147/11148/11150/11152/11154 | the Lock Plan family | `GunWeaponHandler`, `LockGunWeaponHandler` | **VERIFIED** |
| 12700 → 12701 | `CS_GunWeaponModGetContinuouslyPolarization` | `GunWeaponHandler` | IMPL. |
| 11073 → 11074 | `CS_GunWeaponModPolarization` (**Calibrate**) | `GunWeaponHandler` + `Services/AttachmentCalibration` | **VERIFIED** (P367) — roll range 100 %–200 % by operator request; **one multiplier per base-roll word** since P369, so a four-stat muzzle gains all four (verified in game 2026-11-01) |
| 12702 → 12703 | `CS_GunWeaponModContinuouslyPolarization` (**Confirm** on the success dialog) | `GunWeaponHandler` | **VERIFIED** (P367). Not the Extreme button — see 11058 |
| 11077 → 11078 | `CS_WeaponModPolarityRollBack` (**Restore**) | `WeaponHandler` (its base owns the message) | **VERIFIED** (P367) — undo from `WeaponMods.PreviousSuit` |
| 11066 | `CS_GunWeaponModDismantle` | — | **MISSING** |
| 11068 → 11069 | `CS/SC_GunWeaponModBelong` (**equip / unequip an attachment**) | `GunWeaponHandler.HandleGunWeaponModBelong` | **VERIFIED** (P429–P430) — `weapon_id` = the **Weapons row id**, `slot` **1-based**, `weapon_mod_id` = the **WeaponMods row id**; persists into `Weapons.EquippedModIds`, one instance in one slot, `weapon_mod_id = 0` clears. **Remove All** is the slot-less third form — reply is retail's, captured live (P519): one message, four packets, each `slot 1..4` with the mod id **just removed** and no weapon id. **Verified in game on our client** (page, tile and DB all agree; §1.1a). **Survives relog** (operator, P430): the worn state reaches the client through `GunWeaponLite.WeaponMods` in the login `SC_GunWeapons` (`ProtoExtensions.cs:150`), so it is server-sourced, not a client cache. **Stats:** the room computes its own line over the instance record (P430), while the **battle card gets them from `f22`** — the server prices each worn piece at `value × (1 + suit/1000)` (P435/P436) |
| 11070 | `CS_GunWeaponModLvUp` | — | **MISSING** |
| 11075 | `CS_GunWeaponModCalibration` (deprecated in the proto, never fires) | — | n/a — `deprecated = true` |
| 11056 | `CS_GunWeaponModRedDotClear` | `GunWeaponHandler.HandleGunWeaponModRedDotClear` | IMPL. (P429) — echo of `repeated uint32 EIONDNAHHFF`; it fires seconds after an equip, so this is the message that proved the client consumed the `11069` |
| 11058 → 11059 | `CS_WeaponModAdvanceEnhance` (**Extreme Calibration**) | `WeaponHandler` + `AttachmentRolls.RangeOf` | **VERIFIED** (P368) — payload is `{ id, map<statKey, chips> }`; base stat → its line, multiplier +10/chip to 200 %. **Nothing is charged**: the message carries no item ids |

Drops and the reward chain: [`target-study-rewards.md`](target-study-rewards.md). The attachment instance contract
(`locked` = stat roll, `suit` = calibration vector, `exp` = 1/2 lock state) is in that document §10.

### 1.6 Pattern Remoulder (Remoulding plugins)

| id | message | handler | status |
|---:|---|---|---|
| 11162 → 11163 | `CS/SC_GunRemouldingPlugins` | `GunHandler.HandleGunRemouldingPlugins` | **VERIFIED** (P376) — the account's captured Growth Data instances, `gunId` set on installed copies |
| 11171 → 11172 | `CS/SC_GetGunRemouldingPluginLockPlan` | `GunHandler.HandleGetGunRemouldingPluginLockPlan` (`:1190`) | **PLACEHOLDER** — `DJNPEOFHKHD = { COFDFFJMNMA = false }`, no rows |
| 11158 → 11159 | `CS_GunRemouldingCoreLvUp` (**Max Level**) | `GunHandler.HandleGunRemouldingCoreLvUp` | **VERIFIED** (P376) — only the pattern level (`idx`) moves, clamped to 60 and never lowered; `core_level` is **not** written back because `f55.f3` is a core id (P485). **Uncharged** (the payload carries no price) |
| 11160 → 11161 | `CS_GunRemouldingCoreBelong` | — | **MISSING** — never sent by the client unasked; `grass_group.f3` is a per-doll core id assigned at login (P485) |
| 11164 → 11165 | `CS_GunRemouldingPluginBelong` (**install / swap / uninstall a plugin**) | `GunHandler.HandleGunRemouldingPluginBelong` | **VERIFIED** (P376) — `slot` is **1…6** on the wire, one copy in one slot across dolls |
| 11167 | `CS_GunRemouldingPluginDecompose` | — | **MISSING** |
| 11169 | `CS_GunRemouldingPluginLockUnlock` | — | **MISSING** |
| 11173 | `CS_GunRemouldingPluginBatchLockUnlock` | — | **MISSING** |
| 11175 | `CS_GunRemouldingPluginLockPlan` | — | **MISSING** |
| 11177 / 11179 | `CS_GunRemouldingPlugin{Set,Del}LockPlan` | — | **MISSING** |
| 11181 → 11182 | `CS_GunRemouldingPluginBatchBelong` (**Remove All / Quick Equip**) | `GunHandler.HandleGunRemouldingPluginBatchBelong` | **VERIFIED** (P376) — empty uid list clears, populated fills from slot 1 |
| 11197 | `CS_GunTransform` | — | **MISSING** |

**Consequence (closed P479–P489).** The slot unlocks (its gate is the doll record's `grass_group`, not a level), the panel
lists the account's Growth Data instances — **430 captured, 375 distinct variants, expanded to 640 copies at
`FlowerStar = 4`** — and install / swap / uninstall / Remove All / Quick Equip all work and repaint. The *combat* side is
finished too: the equipped instances travel in `f30.f6`, their skills in `f11`, and the Imagoform entries unlock on the
Imago Factor (see [`remoulding.md`](remoulding.md)). What still hangs the client here: decompose (11167), the lock pair
(11169/11173), the lock plan (11171 placeholder, 11175/11177/11179) and `GunTransform` (11197). `11160` needs no handler —
`grass_group.f3` is assigned per doll at login (P485).

---

## 2. How a "nothing happens" click is diagnosed

1. `python tools/ntrlog/ntrlog.py server <server-log> --top 8` — unanswered `CS_*` requests and retry storms.
2. Grep the last `Received ... raw msg id N` with no `Sending ... raw msg id N+1` after it. That id is the missing handler.
3. Confirm the id's owner class in the generated base — a `NotImplementedException` from `…HandlerBase` is swallowed by the
   dispatcher (see `docs/audit/` P324 and P344 for two worked examples).
4. Cross-check the id in §1 above: if it is **MISSING**, implement the reply (even for a refusal — silence is a hang).
5. **A whole catalogue locked or empty is a thrown reply, not a payload bug.** Grep the server log for
   `Handler … failed for MsgCs…`; a `MapField.Add` on a duplicate id kills the message before it is sent (P372:
   `SC_Index` type 21, 720 attachments over 143 definitions, every outfit padlocked). Every ownership/index map must be
   written `map[key] = value`.

The client's own `Player.log` (`%LOCALAPPDATA%Low/SunBorn/EXILIUM/Player.log`) names the handler when the fault is a crash
rather than a hang (`DGBJPKONJHD(UInt16, IMessage)` in the stack is the packet dispatcher).

---

## 3. What is open here, in the order the player meets it

| # | Panel | Symptom | Cause, with evidence |
|---:|---|---|---|
| 1 | Attachments → details | ~~**Calibrate** spins for ever~~ **fixed in P367** | 11073 now answers (11074 with the re-rolled vector) and the dialog's Confirm/Restore are handled too; the roll is uniform 100 %–200 % by operator request |
| 2 | Attachments → weapon | ~~**Equip** spins for ever~~ **fixed in P429, confirmed across relog in P430** | 11068 `CS_GunWeaponModBelong` had no handler; it now resolves the weapon and instance, writes `Weapons.EquippedModIds` and echoes, and the worn state comes back at login through `GunWeaponLite.WeaponMods`. The panel's stats move with the attachment because the client computes them (P430) |
| 3 | Weapons | dismantle / break / evolution / polarization / compose all silent | 11024, 11029, 11033, 11034, 11036/11038, 11040 unimplemented |
| 4 | Pattern Remoulder | **closed (P479–P489)** — install, swap, Remove All, Quick Equip, Max Level and the whole combat side work; the remaining hangs are decompose, the lock family and `GunTransform` | 11167, 11169/11173, 11171 (placeholder), 11175/11177/11179, 11197 unimplemented (§1.6). `11160` needs no handler — `f3` is a core id assigned at login (P485) |
| 5 | Neural Helix | `GunSpTalentLvUp` (11187) hangs | unimplemented. `PublicTalentItemLevelUp` (11191) **is** implemented — that row above was stale (§1.3, P377). The `#-02` Common Key node is closed too — fixed in P366 |
| 6 | Dolls | ~~dorm poses stay padlocked above their printed level~~ **CLOSED in P373** | the gate was **`SC_CountSection` type Achievement → rewards** (`docs/dorm.md` §5). Every pose now renders unlocked on an account whose dolls are all **level 1** (operator, 2026-11-01); the printed level was only the hint for an absent id. The counter family stays eliminated (`docs/player-counters.md` §5.7) |

---

## 4. Grading

**Verified** in game by the operator at some point in the record: roster, levelling, expansion, Helix activation + relog
restore, key installation/uninstallation (three rings), weapon level-up, attachment list, padlock toggle, Lock Plan
(catalogue, rules, switch), attachment calibration and Extreme Calibration, **attachment equip (P429, wire + save)**,
Target Study drops in all four categories, **every dorm pose (P373)**, and the **Growth Data install / swap / Remove All /
Quick Equip plus the Imagoform panel (P376, P488)**.

**Inventory claims on this page** (which ids have a handler) are **verified from the source**, not by clicking: they come from
`grep -r "override void Handle<Name>" ElmoSimulator.GameServer/Handlers`, and the ids from
`ElmoSimulator.Common.Proto/tcp/GF2Deobfuscated.cs`. A `MISSING` row is a prediction that the click hangs — cheap to confirm
by attempting it once per panel. Re-checked against `HEAD` at P489: `11191` had been listed as missing while §1.3 already
had it verified (now corrected), and every other `MISSING` row in §1 still has no `Handle…` override.

**Plugin ownership:** the captured Growth Data inventory came from a **developed retail account**, so the ids are retail's
and are shipped here as the account's inventory by decision (`RemouldingDefaults`), not claimed as this account's own drops.
