# Affinity — gifts, levels, rewards and the Affinity Key

Everything this server does for a doll's **affinity** (the operator's word; the proto calls it `love`), what the client
actually sends, which tables decide each number, and what is still unmodelled. Written 2026-11-02 (Phase 374), after
the whole chain was made to work in game: gift → exp → level → stat rewards → level item bundles → **Affinity Key** →
install / switch / uninstall in the Key Regulation ring.

> **Status 2026-11-02: working end to end, verified in game.** `CS_LoveSendGift` (21801) is handled, the exp curve and
> the level bundles come from the client's own tables, the Affinity Key is in the account key list and can be installed
> on any doll, moved between dolls and uninstalled, and the **Covenant** (`CS_LoveVow` 21806) is formed for every doll —
> the ring on her hand renders and the 5 % endowment appears as its own line in the attribute breakdown. **Every doll is
> created at affinity level 9 (the cap) and covenanted — a deliberate override of retail, marked in
> `Services/AffinityDefaults.cs`.** Nothing is committed to retail parity on the direct-upgrade message, the event gifts
> or the reward-claim messages (§8).

Read [`dorm.md`](dorm.md) for the room itself (messages, poses, outfits); this page is the affinity subsystem only.

---

## 1. What the system is

| fact | value |
|---|---|
| stored per doll | `Guns.LoveLevel` (1…9) and `Guns.LoveExp` (`long`) |
| projected to the client | `Gun.love` (`LoungeChatMessage`) — `f1 KFIAKLNJHMB` = level, `f2 ABOJJOJODME` = exp (int64), `f4 APPPIAJDHLD` bool, `f5 PCPEAMOJPCF` int64 |
| raised by | dorm gifts (`CS_LoveSendGift`), one message, item → exp |
| levels | 9 (`LoveConfigData.f1`), Covenant FX from level 5 (`LoveLevelData.f9/f10 = FX_Love_Vow`) |
| rewards per level | stat bonuses (L2-L5) and an item bundle (L2/3/4/5/8/9) — §4 |
| the key | a doll-bound **universal** key (`TalentKeyData` type 4, `910000 + dollId`) — §5 |
| the Covenant | `Gun.love.f4` flag + `f5` date; the 5 % endowment and the ring on her hand — §6 |

---

## 2. Message surface

| id | message | status |
|---:|---|---|
| **21801 → 21802** | `CS/SC_LoveSendGift { gun_id, map<itemId,count> }` → `{ gun_id, JLHFICPMAEI, FDKIHAPHHPD, int64 JKGBIKEDACK }` | **implemented** (`LoveHandler`), verified in game |
| **11193 → 11194** | `CS/SC_GunLoveTalentSkillItemBelong { gun_id, slot, public_talent_skill_item_uid }` | **implemented** (`GunHandler`), verified in game — install / switch / uninstall of the Affinity Key |
| **11137 → 11138** | `CS/SC_PublicTalentSkillItems` | implemented — the account key list; the Affinity Key is listed here (§5) |
| 21805 | `SC_LoveLevelUpdate` | **not sent.** The roster push carries the new level; no capture shows retail sending it |
| 21803/21804 | `CS/SC_LoveSendEventGift { gun_id }` | not implemented (event gifts; no observed traffic) |
| **21806 → 21807** | `CS/SC_LoveVow { gun_id }` → `{ gun_id, int64 PCPEAMOJPCF }` | **implemented** (`LoveHandler`), verified in game — the Covenant |
| 21808/21809 | `CS/SC_LoveUpgradeDirectly { gun_id }` | not implemented — buying a level outright |
| 29050 / 29052 | `CS_LobbyClaimSingleLove` / `ClaimAllLove` | not implemented — the per-level reward *claim* path (see §8) |

The dorm's own `MsgCsDorm*` block is unrelated: `CS_DormSetLove` (11628) is a bare `gun_id` and this client never sends
it (it does not raise affinity).

---

## 3. The tables (all from the client, `Resources/Tables/`)

| table | meaning | numbers measured |
|---|---|---|
| `LoveGiftData` | `itemId → exp` (f1 = item, f2 = quality, f3 = exp) | quality 5 = **100**, 4 = 60, 3 = 40; 44 gift items; `300005` Next-Gen Memory Stick = 100 |
| `LoveLevelData` | the curve; f1 = level, f2 = **cumulative exp to leave that level** | 840, 2 800, 6 720, 12 600, 13 300, 14 700, 17 500, 41 500; level 9 has no next requirement |
| `LoveLevelData.f7` (`GPPLKONHPAM`) | **the level's item bundle**, `map<itemId,count>` | L2 item 8 Access Key ×1 · L3 item 12 Access Permission ×1 · L4 131002 Precision Boost Chip · L5 item 12 ×2 · L8 item 1 Collapse Piece ×300 · L9 310002 ×1 |
| `LovePropertyGroupByGunIdData` | doll → 4 property rows | Phaetusa `1060 → [65510601, 65510602, 65510603, 65510604]` = L2…L5 |
| `PropertyData` | the stat bonuses behind those ids | `f2 = Attack`, `f3 = Health`, `f5 = Defense`; 1060 = `23/86`, `98/32`, `40/76`, `52/122` — matches the panel exactly |
| `LoveConfigData` | cap and misc | `f1 = 9` |
| `TalentKeyData` | keys; **type 4 = Affinity Key**, `field 15 = doll id` | `910000 + dollId` (`911017` Groza, `911060` Phaetusa); 65 rows |

**The panel's arithmetic** (measured, §6): it prints `exp − need(level−1)` over `need(level) − need(level−1)`. That is
why a doll stored at level 2 with exp 60 rendered **`-780/1960`** — `LoveExp` is cumulative and must never sit below the
floor of the level it belongs to.

---

## 4. What the server does

`Services/AffinityDefaults.cs` — **NTR overrides retail** (documented in-source; do not "restore parity" without
reading it):

| rule | value |
|---|---|
| starting level | **9** at doll creation and reconciled at every login |
| starting exp | **41 500** = `need(8)`, the floor of level 9, so the bar reads 0 |
| why | the operator asked for every doll to be at the cap so the rewards and key are testable without a grind |

`Handlers/LoveHandler.cs` — the gift:

1. validates the doll is owned and every id is a gift in `LoveGiftData`, refusing **with a reply** (never silence);
2. charges the stacks through its own `DbContext`, removes rows at zero, reports `SC_UpdateItem`;
3. `LoveExp += Σ(count × giftExp)`, then the level is the highest tier whose requirement the running total reached;
4. on a level-up, exp is set to the new level's **floor** — a level's bar starts at 0 (operator's rule; retail is not
   measurable here, no capture carries 21802);
5. pays every crossed level's `GPPLKONHPAM` bundle, creating rows with the item's real `Type`;
6. replies `SC_LoveSendGift { gun_id, JLHFICPMAEI = level, FDKIHAPHHPD = 0, JKGBIKEDACK = exp }`, then pushes
   `SC_UpdateItem`s and the **roster** (the panel renders `Gun.love`, so a live gift must re-send it).

**Field semantics, measured, not inferred:** `JLHFICPMAEI` is the **level** (sending 900 exp there painted a `090`
badge on a level-2 doll); `JKGBIKEDACK` is the exp total. `FDKIHAPHHPD` is the same field name as `LoungeChatMessage.f3`
— a third per-doll value this server does not model — and is sent as absent.

---

## 5. The Affinity Key

| step | mechanism |
|---|---|
| ownership | `TalentKeyData` row with `TalentKeyType = 4`, id `910000 + dollId`, listed in `SC_PublicTalentSkillItems` for every doll at level ≥ 5 — **unbound** (`gunId` 0) while not installed |
| install / switch / uninstall | `CS_GunLoveTalentSkillItemBelong` (11193); uid 0 = uninstall. **Any affinity key fits any doll's ring** — the doll's own key only adds extra bonuses on her |
| move | one instance lives in one ring: installing a key another doll holds clears the previous holder and reports it in `Gun2` |
| persistence | `Guns.LoveTalentSkillItem` (`bigint`) + `LoveTalentSkillItemUid` (`numeric(20,0)`), migration `20261102050532_AddGunLoveTalentSkillItem` |
| the doll record | `Gun.f59 INKGHGACOKA` = key id, `Gun.f60 HMKBFECHGJD` = instance id — **this is what paints the ring**; retail doll 1048 carries `911048` there, dolls without a key carry `[0]` |

**What an affinity key can carry — the closed set.** Only five stat families, ever: **ATK %, HP %, DEF %, Crit rate,
Crit damage**. No will, no shield, no stability, no elemental lines. In a key's `PropertyData` row those arrive as fields
`29`, `30`, **`32`**, `9` and `10` — and `32` is the one that bites, because `PropertyData`'s numbering is *not* the
`f22` attribute numbering (`f32` is `ShieldArmorPercent`, attribute **33**; the table has no `MaxShieldHp` field).
`StageHandler.PropertyFieldAttribute` is deliberately limited to those five fields, and a key carrying anything else
logs a **warning** (`carries non-affinity fields`) instead of being projected — P492.

So the three lines every key panel shows are attack / health / defence, or crit rate / crit damage where the key rolls
that way; Groza's `911017` is `{29, 30, 32}` = **+3 % attack, +3 % health, +3 % defence** (×1.50 at affinity 9).

---

## 6. The Covenant

The Covenant ("vow") is the affinity system's endgame: it needs **affinity level 5** and one **Covenant Ring**, then
gives a 5 % endowment and a ring on the doll's hand.

| piece | value |
|---|---|
| message | `CS_LoveVow` (21806) → `SC_LoveVow { gun_id, int64 PCPEAMOJPCF }`; `PCPEAMOJPCF` is the same token as `Gun.love.f5` |
| the ring item | `ItemData` **300001** "Covenant Ring" (type 4) — the panel's "Hold 1 Covenant Ring"; `LoveConfigData.f7` names the same id. Granted once per account |
| state on the doll | `Gun.love.f4` (`APPPIAJDHLD`, bool) is the flag the client paints the hand ring and the 5 % endowment from; `f5` (`PCPEAMOJPCF`, int64) is the date the reply echoes |
| persistence | `Guns.IsCovenanted` (bool) + `Guns.CovenantTime` (bigint), migration `20261102054253_AddGunCovenant` |
| the date | the server's **advertised clock** (`StaticConfig.ServerTimeUnix`), not `UtcNow` — a date in the future relative to `SC_Sync` is not worth risking |
| override | every doll is covenanted at creation and reconciled at login, alongside the level-9 cap (`AffinityDefaults.ApplyCovenant`) |
| second icon in the panel | `300002` "Covenant Projection" — **not granted**; the hand ring renders without it |

**Verified in game (2026-11-02), Groza's attribute breakdown:**

| line | value | note |
|---|---:|---|
| Basic Doll | 62.00 | `PropertyData 11017.f2` |
| Affinity | **77.00** | exactly the sum of her three affinity rows (15 + 27 + 35) |
| Neural Helix | 167.12 | her tree is complete (mask 16383, `f47`) |
| Weapon | 31.00 | — |
| Universal Key | 13.54 | — |
| **Covenant** | **15.05** | the 5 % endowment, its own additive line; the base it multiplies is a client formula (15.05 = 5 % of 301.0, not of the 350.66 pre-covenant subtotal) |
| Attack | **365.71** | the six lines sum exactly to the total |

The ring on the doll's hand renders as well (operator, 2026-11-02).

## 7. Defects found while building this (each measured)

| # | symptom | cause | evidence |
|---:|---|---|---|
| 1 | Gift button spun for ever | no handler for 21801 | `WRN No handler for MsgCsLoveSendGift`; request `{gunId 1060, {300005: 9}}` |
| 2 | badge painted **090** | the gained exp was sent in the **level** field | `SC_LoveSendGift { JLHFICPMAEI: 900 }` on a level-2 doll |
| 3 | bar read **`-780/1960`** | exp is cumulative, the handler had subtracted the level requirement | `60 − 840` over `2 800 − 840` |
| 4 | bar showed **60/1960** right after a level-up | overflow carried into the new level | operator: "I have not gifted her during level 2" — rule changed to start each level at 0 |
| 5 | no level rewards | nothing paid `LoveLevelData.f7` | inventory had no Access Permission / Precision Boost Chip |
| 6 | Affinity Key absent from the belt although the panel said **Claimed** | it was granted as an **item** (type 31) — keys are not bag items | `SC_PublicTalentSkillItems` had no 911xxx entry |
| 7 | key installed, ring stayed empty | the ring renders `Gun.f59/f60`, which were hardcoded to `[0]` | retail `steam6` 1048: `f59 = 911048` |
| 8 | "Replacement successful" but the key did not change | the handler refused a **foreign** affinity key | `WRN … key 911078 (Faelynn's) is not doll 1017's affinity key` |

---

## 8. Open, and deliberately not modelled

- **Direct upgrade** (`CS_LoveUpgradeDirectly` 21808/9) and **event gifts** (21803/4): routed, unimplemented.
- **Reward claims** (29050/29052): the panel shows each level's bundle as unlocked; this server pays the bundle on the
  level-up itself. Whether retail pays on level-up or on a claim has never been captured — if a claim message appears
  in a retail capture, the bundle has to move to it.
- **`SC_LoveLevelUpdate` (21805)**: never sent by us, never observed. The roster push is what repaints.
- **The bar at level 9**: `LoveLevelData` has no next requirement, so the client may render a strange band. Not read
  back yet.
- **Stats are table-derived and the server projects them.** The doll record has no stat vector (`curr_property` exists
  only on `DarkZonePlayer`), so both sides read the same rows: the client derives the panel's line from
  `LovePropertyGroupByGunIdData → PropertyData` using `Gun.love`, and `StageHandler.BuildStatMap` reads them too
  (`LoveFlats`, P394) — plus the **affinity key's** block since P477, scaled by `LoveTalentKeyData`. Verified: Groza
  `77 / 306 / 113` exact, and Qiongjiu's card equals her room — `2047 / 3965 / 1123` when this was measured (P477), now
  `2068 / 4045 / 1114` since the pattern flats became her own core row (P486).
- **Battle wiring is closed.** The "one final pass" the operator planned ran through P390–P406 (helix, affinity,
  Covenant, pattern), P429–P436 (attachments), P452 (weapon effect/trait/imprint) and P472–P477 (all four key rings).
  Nothing in this subsystem is withheld from the camp record any more; if the room and the card disagree, that is a bug.

---

## 9. Evidence index

| artefact | what it shows |
|---|---|
| live log 2026-11-02 (`scratch/p373/*.log`) | the gift request/reply, the level/exp after each gift, the 11193 install/refusal/move, the key list |
| `tools/captures/steam6.pcap` (`SC_Guns`) | retail doll 1048: `f50 love {9, 41500}`, `f52 = 921048`, `f59 = 911048` + uid |
| `LoveLevelData` / `LoveGiftData` / `PropertyData` via `tools/ntrtables` | the curve, the exp per gift, the stat rows |
| operator, in game | stats appear; the key lists, installs, switches and uninstalls; the panel's `-780/1960` and `60/1960` |
| operator, in game — Covenant | Groza's breakdown: `62.00 + 167.12 + 77.00 Affinity + 31.00 + 13.54 + 15.05 Covenant = 365.71`, and the ring on her hand (§6) |
| audit P374, P375 | the phase records |

Tools for the next session: `python tools/ntrtables/ntrtables.py show bin/Debug/net8.0/Resources/Tables/LoveLevelData.bytes --id 5 --deep`,
`python tools/ntrlog/ntrlog.py server <log>` (unanswered `CS_*`), and the live server log for `LoveSendGift:` /
`GunLoveTalentSkillItemBelong:` lines.
