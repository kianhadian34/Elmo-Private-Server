# The Dormitory — rooms, poses, outfits, affinity

Everything this server does for the dormitory, what the client actually asks for, which table drives each surface, and
what is still unproven. Written 2026-11-01 (Phase 370) as the dorm hub; `docs/refitting-room.md` keeps the wider
Refitting-Room inventory and links here for anything dorm-specific.

> **Status 2026-11-01 (P373): the pose gate is CLOSED — every pose on every owned doll renders unlocked.** Room entry
> works and every owned doll has a dorm record on the wire; the `SC_CountSection` achievement map satisfies the pose
> conditions on an account whose dolls are all **level 1** (operator, in game — `dorm.md` §5). No behavioural gate is
> left in the dorm. What remains is unpersisted or canned state: **affinity is display-only** (`LoveLevel` is written
> once, at doll creation, and never raised again), the displayed doll and the dorm outfit are not persisted, and room
> skins are a five-entry literal. Two dorm messages have no handler; this client does not send either of them in a normal
> dorm visit.

**Read this before touching the dorm.** The subsystem is small — six routed messages — but three separate earlier
conclusions about it were wrong, and each one is recorded below with the evidence that replaced it. In particular the
dorm reply is **account-dependent**: an account with no dorm dolls gets an empty `SC_DormInfo`, a populated account gets
a per-doll map. "Retail sends it empty" and "retail sends it populated" are both true, of different accounts.

---

## 1. What the dorm is

| Fact | Value | Evidence |
|---|---|---|
| Where it lives | Barracks → **Dormitory**; one room per doll | in-game screen |
| Dolls with dorm content | **31** (`DormGeneralData` rows, ids `1001`–`1048`) | table |
| Room templates | **9** (`DormRoomData`) | table |
| Pose rows | **363** across dolls `1001`–`1084`, ~12 per doll | `DormFormationData` |
| Poses with an unlock condition | **201** (`unlockType` present) | `DormFormationData.f14` |
| Poses tied to an outfit | **28** (`ClothesId` present) | `DormFormationData.f16` |
| Room scene ids observed | `273`, `545`, `546` | captures (steam6, retail6) |
| Affinity | per-doll level (1–9) + exp; gifts raise it, levels pay stats, items and the Affinity Key | §8, [`affinity.md`](affinity.md) |

UI labels, scanned out of `LangPackageTableEnusData` by phrase (the ids are per-feature blocks; read neighbours, do not
guess ids): `Go to the Dormitory ({0})`, `Dormitory of {0}`, `Select Display Doll`, `Display Doll`, `Change Dormitory`,
`Combat Suits cannot be worn in the Dormitory`, `Accompany any Doll in the Dormitory 6/12/20/30 times`, `Collect
Affinity`, `Affinity Level`, `Affinity Gift - <Doll>`, `Dormitory Shop`, `Dormitory Gifting`.

---

## 2. The message surface — six routed messages, four handlers

Ids computed from `MsgId.cs` (never quote one without recomputing: the enum auto-increments; `MsgCsDorm = 11600` and
`MsgCsCharacterAffection = 11619` are the only explicit anchors in this block).

| id | message | proto | handler | status | sent by this client? |
|---:|---|---|---|---|---|
| 10929 → 10930 | `CS/SC_GetCharacterDailyInfo` | yes | `CharacterDailyHandler` (empty reply) | IMPL. — dorm-adjacent, not dorm-specific | yes, once per session |
| 10931 → 10932 | `CS/SC_GetDormFormationInfo` | yes | `DormHandler.HandleGetDormFormationInfo` | **VERIFIED shape** — zero-length reply, as retail | yes, once per session |
| 11620 → 11621 | `CS/SC_DormSkinChange` `{gun_id, costume_id}` | yes | `DormHandler.HandleDormSkinChange` | **ECHO ONLY** — nothing persisted | **no** |
| 11624 → 11625 | `CS/SC_DormGetCharacterReward` `{id}` | yes | — | **MISSING** (base throws; silence = spinner) | **no** |
| 11626 → 11627 | `CS/SC_DormInfo` | yes | `DormHandler.HandleDormInfo` | **VERIFIED** — wire shape and in-game effect (poses unlock with it live, P373) | yes, once per session |
| 11628 → 11629 | `CS/SC_DormSetLove` `{gun_id}` | yes | — | **MISSING** | **no** |
| 11630 → 11631 | `CS/SC_EnterDorm` `{gun_id}` | yes | `DormHandler.HandleEnterDorm` | **VERIFIED** — bare echo, as retail | yes, every room change |

**The rest of the `MsgCsDorm*` block has no proto message in this build** and therefore cannot be sent by the client:
`MsgCsDorm` (11600), `DormBindCharacter` (11602), `DormUnlock` (11604), `DormUpgrade` (11606), `DormSendGift` (11608),
`DormDialogue` (11610), `DormCostume` (11612), `DormPlotRecord` (11614), `DormDecoration` (11616). They are enum
members that name no `message` in `GF2_deobfuscated.proto`, so "implement a handler" is not the fix for any of them —
there is nothing to parse. Do not add handlers for those ids.

Payloads (`NTRSimulator.Common.Proto/protos/GF2_deobfuscated.proto`):

```proto
message CS_DormInfo {}                       // empty request
message SC_DormInfo { NOMHELOJFLJ info = 1; map<uint32,uint32> GDJOKNOBNBM = 2; }
message NOMHELOJFLJ { map<uint32,IIAPLDFGPNF> PIOFFPPPEPK = 3; uint32 KBCJNGDOGKJ = 9; }
message IIAPLDFGPNF { uint32 OFOAKMGLEPL = 1; uint32 PPMIBJEJABD = 8; }   // doll id, costume id
message CS_GetDormFormationInfo {}
message SC_GetDormFormationInfo { map<uint32,bool> AHFNBKINDGB = 1; }     // retail: zero-length
message CS_DormSkinChange { uint32 gun_id = 1; uint32 costume_id = 2; }
message CS_DormSetLove  { uint32 gun_id = 1; }
message CS_DormGetCharacterReward { uint32 id = 1; }
message CS_EnterDorm   { uint32 gun_id = 1; }
```

---

## 3. What each handler does

`NTRSimulator.GameServer/Handlers/DormHandler.cs` — one class, four overrides.

| line | handler | behaviour | what it does not do |
|---:|---|---|---|
| `:44` | `HandleDormInfo` (11626) | builds `info.PIOFFPPPEPK` from **every owned doll**: `dollId → {dollId, costumeId}` where the costume is the doll's **casual outfit** (`ClothesData.Type == 2`, P371) — her equipped costume when that is casual, else her lowest-id casual row; `GDJOKNOBNBM` maps each costume to a room scene (`:15` five-costume dictionary, else `DefaultRoomSkin = 273`); `KBCJNGDOGKJ` = the **lowest gun id** | does not persist a displayed-doll choice; does not filter to dorm-eligible dolls; room skins are canned (§7) |
| `:81` | `HandleGetDormFormationInfo` (10931) | answers a **zero-length** `SC_GetDormFormationInfo` | — (retail does the same; the unlock state is client-side) |
| `:88` | `HandleEnterDorm` (11630) | echoes `{gun_id}` | does not change the displayed doll or any state |
| `:96` | `HandleDormSkinChange` (11620) | echoes `{gun_id, costume_id}` | **does not write `Guns.CostumeId`** — a dorm outfit change is lost |

Live evidence: the **pre-P371** session (2026-11-01, `MsgScDormInfo`, 213 B for a 9-doll account) carried the *battle*
costumes (`1008 → 1100803`, `1017 → 1101705`, …) — that is what T-posed six of the nine. The **post-P371** reply on the
same account carries casual outfits (`1008 → 1100804`, `1025 → 1102501`, `1043 → 1104301`, `1060 → 1106001`,
`1073 → 1107301`, `1078 → 1107801`; Groza/Nagant/Sabrina unchanged) and `GDJOKNOBNBM` maps every costume to `273`.

---

## 4. The dorm tables

All under `NTRSimulator/bin/Debug/net8.0/Resources/Tables/` (root set, not per locale).

| table | rows | what it carries | used by |
|---|---:|---|---|
| `DormFormationData` | 363 | one row per doll pose: `f1` = `dollId*100 + pose`, `f3` = doll id, `f10` animation (`c_{0}_Bedroom_01_Idle`), `f11` prefab, `f13` `Unlock`, **`f14` `UnlockType`** (201 rows, `410011`–`410842` = `4<dollId><tier>`), `f16` `ClothesId` (28 rows) | the pose gate (§5) |
| `DormGeneralData` | 31 | the **id list of dolls that have a dorm** (`1001`–`1048`); every row carries only `f1` | eligibility reference — **not consulted by the handler** |
| `DormRoomData` | 9 | room templates (`f1` 1–9, `f4` name bytes, `f10`) | client-side room rendering |
| `DormRoomskinData` | 2 | two room-skin rows | unidentified; too small to be the costume→scene map |
| `DormFavorData` | 7 | seven **personalities**, `f3` names: Charolic, Colphne, Groza, Nemesis, Vepley, Lenna, Peritya; `f4 = 1000`, `f5 = 10`, `f6` = 10 thresholds `100…1000` | affinity tuning, not per-doll progress (P231/P232) |
| `DormCharacterData` | 1 | single config row | client-side |
| `DormCharacterPartData`, `DormDecorationData` | — | character parts / decorations | client-side |
| `DormActionarrayData`, `DormActionsData`, `DormBranchstateData`, `DormCameraData`, `DormFacialexpressData`, `DormMainstateData`, `DormPathpointData`, `DormWalkData` | — | idle animation, camera, pathing, facial expressions | client-side only; no server message carries them |
| `PlotDormParagraphData`, `PlotDormSentenceData` | — | dorm story text | client-side |
| `GunData.f60` (`POBHEFFJGOP`) | all dolls | the doll's **dorm id** (`1008 → 44003`, `1017 → 44001`, `1039 → 44039`, `1078 → 44078`) | `DollUnlockSections` keys the unlock map by it (§5) |

---

## 5. The pose gate — CLOSED in game (P373): every pose renders unlocked

A pose the account has not "unlocked" renders padlocked with a printed requirement ("Doll reaches level 20"). The
requirement is **not** a level comparison; it is the hint printed for an id missing from the client's unlock map.

### What is known, in order

| phase | finding |
|---|---|
| P231 | the dorm is computed client-side; retail6's `SC_DormInfo` was `0a 00`, formation info zero-length; a **fabricated** room map made the client show the wrong poses and "Unlocked after obtaining Lewis" |
| P232 | Groza levelled to 60 **in game** still showed the level-20 poses locked → the gate is not a level field |
| P234 | the player-counter family was eliminated two ways (including retail's own counter copied verbatim) |
| P238 | **the per-doll unlock gate is `SC_CountSection` type `Achievement` → `rewards: map<uint32,bool>`**; presence of an id makes the entity's unlock entries exist. Adding the Helix condition ids unlocked a node — verified in game |
| P365 | one builder (`DollUnlockSections.BuildAchievementSection`) is shared by login, the counter reply, the admin command and a gacha draw; a doll obtained mid-session gets her entries in the same reply — verified in game for Helix nodes |
| **P373** | **every pose renders unlocked on an account whose nine dolls are all level 1** — presence in the map is the whole condition; no level field, counter value or `SC_DormInfo` variant is involved (operator, in game) |

### What the server sends today

`NTRSimulator.GameServer/Services/DollUnlockSections.cs:43` adds, for every owned doll:

1. her **dorm id** (`GunData.POBHEFFJGOP[0]`), `DollUnlockSections.cs:70`;
2. every **pose condition id** — `DollConditionCounters.ConditionsByDoll` (`DollConditionCounters.cs:71`) walks
   `DormFormationData.f14` and keeps the `4<dollId><tier>` ids whose owner matches the row's doll (`:75`–`:90`);
3. every **Helix condition id** from `SquadTalentGroupData.UnlockCondition`;
4. the Pattern Remoulder hint `398052` (sent `true`).

Verified on the wire (2026-11-01 live session): the login `SC_CountSection` arrives as **six sections**, and the
`Achievement` one carries **84 keys** — Groza's two pose conditions `410171`/`410172` and her dorm id `44001` among them,
alongside every other owned doll's entries. So the **input P238 proved for Helix is sent for dorm poses too**, and since
P373 it is confirmed to *satisfy* them.

### Verified in game (P373, 2026-11-01)

**Every pose on every owned doll renders unlocked.** The confirmation is the one this section asked for, and it lands on
the account's own state:

| fact | value | source |
|---|---|---|
| poses in game | all unlocked, every doll | operator |
| dolls / their level | **9** (`1008, 1017, 1025, 1026, 1029, 1043, 1060, 1073, 1078`) — **all level 1**, class 1, affinity 1 | read-only SQL |
| pose rows for those dolls / with `unlockType` | **48 / 27** (18 distinct condition ids — tier 1 covers two rows per doll) | `DormFormationData` |
| login `SC_CountSection` → `Achievement` | **84 keys**: 9/9 dorm ids, **18/18 pose condition ids**, 56 Helix ids, `398052` (the only `true`) | live server log |

A level-1 doll cannot satisfy a level-20 comparison, so the printed requirement was never a comparison — it is the hint
for an absent id, which is what P234 read out of the tables and P238 proved on a Helix node. The earlier "level 60 still
locked" observation (P232) is explained by timing: her ids were not in the map yet.

**Consequences, recorded so they are not re-litigated:**

- The **counters** remain display data — they still carry the pose ids and they are still **not** the gate
  (`player-counters.md` §5.7). This phase is not evidence for re-opening that family.
- **P237's "the populated `SC_DormInfo` may unlock the poses" is closed by absence**, and the single-variable test P370
  proposed (serve `SC_DormInfo` empty) is **moot**: the populated 213 B reply has been live throughout, so the variable
  that changed is the map, not the dorm payload. Do not run that A/B.
- Nothing here needed a table edit, and none was made (P231's black screen still stands as the reason not to try).


---

## 6. The displayed doll

`SC_DormInfo.info.KBCJNGDOGKJ` is the doll the room shows by default. Our handler always sends **the lowest gun id**
(`DormHandler.cs:55`, guns sorted by `GunId`), so a fresh login shows Nemesis (`1008`) whatever the player last picked.

There is no server-side record of a chosen doll: `CS_DormSetLove` (11628) is the only message whose payload is a bare
`gun_id`, and it has **no handler**. P232 read it as a displayed-doll toggle rather than a favour level (it carries
nothing else); that reading is plausible but has never been exercised, because this client does not send it during a
normal dorm visit (0 of 5 room changes in the live session).

**Next action if the player reports "it keeps opening the wrong doll":** implement 11628 as
`{gun_id} → store → echo + push SC_DormInfo`, with the stored choice in an account column. Get a capture or a click
first; do not guess between "displayed doll" and "affinity".

---

## 7. Outfits and room skins

- **The dorm outfit is the doll's casual outfit, not her battle suit (P371).** `SC_DormInfo` sends a costume id per
  doll, and the client refuses a combat suit in the dormitory: the model-specific idle timeline does not resolve, the
  log reads `Timeline Model: , Clip: c__Bedroom_0N_Idle` + `LoadAsset Failed: …/Player///Animations/c__Bedroom_0N_Idle.anim`,
  and the doll stands in its bind pose. `ClothesData.Type` is the discriminator — **2 = casual outfit, 1 = combat
  suit** — and it matched every doll in the 2026-11-01 session (the three working ones were `Type 2`) and all three
  costumes in retail's captured map. `DormHandler` therefore sends `Guns.CostumeId` only when that row is `Type 2`,
  otherwise the doll's lowest-id `Type 2` row. Twenty dolls in `ClothesData` have no `Type 2` row at all; for those the
  handler falls back to the equipped costume.
- `CS_DormSkinChange` echoes and **does not persist** (`DormHandler.cs:96`). The dorm's own skin panel can change the
  outfit, but the change is lost on relog because nothing writes a dorm outfit; today the casual-outfit rule above is
  what keeps the room renderable.
- The client itself refuses combat suits in the dorm ("Combat Suits cannot be worn in the Dormitory") — a client-side
  rule, nothing for the server to enforce.
- **Room skins are canned.** `DormHandler.RoomSkinsByCostume` (`:15`) maps five costume ids to scene `273`, except
  `1105203 → 545`; everything else falls back to `273` (`:24`). Retail's captured map had at least `1104402 → 273` and
  `1106901 → 546`, i.e. three distinct scenes exist. No table has been identified that derives costume → scene
  (`DormRoomskinData` has two rows; `CostumeData` has no scene field). Treat the mapping as **UNKNOWN** and capture a
  populated account's `SC_DormInfo` before extending the literal — extending a five-entry guess is how the P226-era
  fabricated map happened.

---

## 8. Affinity — gifts, levels, rewards and the Affinity Key

Affinity (the proto's `love`) is the dorm's progression system, and it works: gifting a doll raises her level, the
level pays its stat bonuses and its item bundle, and level 5 earns her **Affinity Key**. The subsystem now has its own
page — [`affinity.md`](affinity.md) — with the message surface, both field layouts and the rules as implemented.

| fact | value |
|---|---|
| state | `Guns.LoveLevel` / `LoveExp`, projected as `Gun.love` (`f1` level, `f2` exp) |
| raised by | `CS_LoveSendGift` (21801) → `SC_LoveSendGift` (21802) — **implemented**, verified in game 2026-11-02 |
| **every doll is created at level 9** | NTR override (`Services/AffinityDefaults.cs`); retail starts at 1 — marked in-source, do not "restore parity" without reading it |
| level rewards | stats L2–L5, client-derived from `LovePropertyGroupByGunIdData → PropertyData`; items L2/3/4/5/8/9 from `LoveLevelData.f7` |
| the Affinity Key | `TalentKeyData` type 4, id `910000 + dollId`; listed in `SC_PublicTalentSkillItems`, installed/switched/uninstalled with **11193**, painted on the doll by `Gun.f59/f60` |
| not modelled | Covenant (`CS_LoveVow` 21806), direct upgrade (21808), reward claims (29050/29052) — [`affinity.md`](affinity.md) §7 |

The old note here said the UI strings ("Collect Affinity", "Affinity Gift - <Doll>") described a system with no server
side. That was true of this server, not of the protocol: `CS_LoveSendGift` existed all along and the whole chain is
driven by tables in the client.

---

## 9. Verification status

| claim | status | evidence |
|---|---|---|
| `SC_DormInfo` in retail is account-dependent | **verified** | `0a 00` on retail6 (2.7) and Haoplay 3.0 cafe/dorm capture; 215 B per-doll map on steam6 (2.0, populated account); P237 |
| our `SC_DormInfo` carries every owned doll + costume | **verified on the wire** | 213 B live reply, 2026-11-01 |
| our `SC_GetDormFormationInfo` is zero-length | **verified on the wire** | matches retail's 0-byte reply in the 3.0 capture |
| `CS_EnterDorm` is a bare echo | **verified in game** | doors open for owned dolls (P231); 5 echoes in the live session |
| the pose unlock ids are in the login map | **verified on the wire** | 84-key `Achievement` section, 2026-11-01 |
| a combat-suit costume breaks the dorm model | **verified in the client's own log and in game** | `Timeline Model: , Clip: c__Bedroom_0N_Idle` + `LoadAsset Failed: …/Player///…` for every `Type 1` costume; after P371 the same log has **0** empty-model lines and **0** failed player-asset loads, and the operator confirms every model animates |
| the dorm now receives a casual outfit per doll | **verified on the wire** | `SC_DormInfo` 2026-11-01 20:42: all nine owned dolls `Type 2` (P371) |
| poses paint unlocked | **verified in game** | every pose unlocked on every doll, all nine dolls **level 1** (P373) |
| `SC_DormInfo` unlocks the poses | **not tested, and no longer needed** | the populated reply has been live since P237 and the poses are unlocked with it (P373); the empty-reply A/B is moot |
| dorm outfit change persists | **not implemented** | `DormSkinChange` echo only |
| affinity grows | **not implemented** | no writer |
| room scene mapping | **CANNED** | five hardcoded costumes, fallback 273 |

---

## 10. Open, with the exact next action

1. ~~**Pose gate**~~ — **CLOSED in game (P373, 2026-11-01): every pose renders unlocked on every doll, on an account
   whose dolls are all level 1.** Presence in the `SC_CountSection` achievement map is the whole condition (§5). Do not
   re-open the counter family (eliminated twice) or run the `SC_DormInfo` empty-reply A/B (moot — the populated reply is
   what has been live all along).
2. **Displayed doll** — no persistence. Needs a capture/click of 11628 before modelling it (§6).
3. **Dorm outfit change** — renderability is fixed (P371: the handler now sends a casual outfit). Persistence is not:
   `HandleDormSkinChange` only echoes, and a dorm outfit is a **different** value from `Guns.CostumeId` (battle), so it
   needs its own stored field plus a push, not a write to the battle costume.
4. **Room skins** — replace the five-entry literal only with a rule derived from a table or a populated capture (§7).
5. ~~**Affinity**~~ — **implemented and verified in game (P374)**: gifts → exp → level → stat bonuses + item bundle +
   Affinity Key, with every doll capped at level 9 by design. What is left is the Covenant (21806), the direct-upgrade
   message (21808) and the reward-claim path (29050/29052) — [`affinity.md`](affinity.md) §7.
6. **`CS_DormGetCharacterReward` (11624)** — no handler, and the client has not sent it. Capture the reward panel before
   implementing; a guessed reward is worse than silence for a currency.
7. **Dorm eligibility** — the handler lists every owned doll; `DormGeneralData` lists 31 dolls with dorm content. If a
   doll without a dorm ever appears in the room, filter by that table. Not observed with 31 ≥ 9.

---

## 11. Dead ends — do not retry

| don't | why it fails |
|---|---|
| Patch `DormFormationData.bytes` in place (stripping `unlockType`) | **black screen** entering the dorm — the client indexes the records; restored from `DormFormationData.bytes.orig-backup` (P231) |
| Send `SC_GetDormFormationInfo` with every formation `true` | fills the room but does not unlock poses (P231) |
| Rebuild `SC_DormInfo` from a **literal** doll list | that was the P226 defect: the capture account's roster leaked into the handler and the client drew a different pose list than retail |
| Assume "retail sends the dorm payloads empty" and revert the handler | the empty captures had no dorm dolls; a populated account gets a per-doll map (P237). The reply is account-dependent |
| Re-open the player-counter family for the pose gate | eliminated twice, including a byte-faithful copy of retail's counter (P234, `player-counters.md` §5.7) |
| Read the level off any doll field | level 1, 20 and 60 all locked (P232) |
| Add handlers for 11600/11602/11604/11606/11608/11610/11612/11614/11616 | no proto message exists in this build; nothing can be sent |
| Send the equipped **battle** costume in `SC_DormInfo` | combat suits (`ClothesData.Type == 1`) have no dorm timeline; the client logs `Timeline Model: ,` and the doll T-poses — fixed in P371 |
| Re-test the pose gate, or hunt a level field / counter value for it | **closed in P373**: every pose is unlocked on dolls that are **level 1**; presence in the `SC_CountSection` achievement map is the whole condition |
| Serve `SC_DormInfo` empty "to unlock the poses" | the populated 213 B reply has been live since P237 and every pose is unlocked with it (P373) — there is no variable left in that A/B |
| Gate the dorm costume on `ClothesData.f7 == f8`, or on the 6-hex `f6` field | both look plausible and both are wrong: `f7 == f8` predicts Groza broken (she renders), and `f6` is the outfit's `Color`, not an asset hash. The discriminator is `Type` (P371) |

---

## 12. Evidence index

| artefact | what it proves |
|---|---|
| `tools/captures/steam6.pcap` | populated account: `SC_DormInfo` 215 B — per-doll map, displayed doll, costume→scene |
| `tools/captures/retail6.pcap` | empty account: `SC_DormInfo` `0a 00`, formation info zero-length |
| `tools/captures/steam3.0-5388-cafe-dorm.pcap` | 3.0 retail: `CS_DormInfo` → **0-byte** reply; formation info 0 bytes; 45 ids, 100 % coverage |
| live server log 2026-11-01 (`p372-server.log`) | 213 B `SC_DormInfo`, 9 × `EnterDorm` echo, and the 84-key `CountSection` achievement map — 9 dorm ids + 18 pose ids |
| `docs/audit/05-phases-200-240.md` P231, P232, P234, P237, P238 | the four earlier conclusions and their evidence |
| `docs/audit/06-phases-241-332.md` P365, P373 | the shared unlock builder; then the pose gate closed in game |
| operator, in game 2026-11-01 | **every pose unlocked on every doll**, on an account whose nine dolls are all level 1 (P373) |
| `docs/player-counters.md` §5.7 | why the counter family is not the gate |
| `docs/instant-dorm-lobby-packet-order.md` | **provenance unknown** — predates the Haoplay/Darkwinter split; do not cite until re-derived |

Tools for the next session: `python tools/replay/replay.py list <capture>` (which dorm exchanges a capture holds),
`python tools/ntrtables/ntrtables.py show bin/Debug/net8.0/Resources/Tables/DormFormationData.bytes --id <doll*100+pose> --deep` (pose row and its condition; the argument is a **file path**, never a table name),
`python tools/ntrlog/ntrlog.py server <log>` (is a dorm click unanswered?), `python tools/capture/capture.py mark "dorm"`
(arm a dorm capture properly).
