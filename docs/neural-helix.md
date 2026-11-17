# Neural Helix — complete investigation record

This is the full account of the Neural Helix work: what the system is, every hypothesis that was
tested, which ones failed and why, how the two fixes that work were found, and exactly what is still
broken. It is deliberately blunt about the difference between *verified in game* and *inferred*.

Companion documents:

| File | Contents |
|---|---|
| `docs/audit/05-phases-200-240.md` | phases P235–P240 — the raw log this document summarises |
| `docs/player-counters.md` | counter/condition plumbing the helix depends on |
| `docs/how-to-capture.md` | pktmon + decoder recipe used for all retail reference data |
| `docs/audit/` (index: `audit/README.md`) | phase-by-phase audit, P235–P239 cover this arc |

Status at time of writing (2026-10-29, client `SUNBORN 3.0.5400`; the arc itself was worked on `2.7.4330`):

| Behaviour | State |
|---|---|
| Gated nodes become clickable ("Activate Node" instead of a padlock) | **works** — verified in game |
| Clicking "Activate Node" activates the node, charges the cost, applies the effect | **works** — verified in game |
| Phantom rewards (wrong nodes paying out on repeat activation) | **fixed** — verified in game |
| Activation persisted to the database | **works** — verified by reading it back off the wire at next login |
| Activation restored in the UI after relog | **works — fixed in P249** (field 51, `DKKBDFJPOOA`); verified in game on `3.0.5400`. See §7 |

> **Status refresh (2026-11-01, audit P364).** The table above is the state at the end of the P235–P249 arc and is kept as
> written. What has happened since, and what a reader needs to know before touching this panel:
>
> | | State now |
> |---|---|
> | Helix panel, activation, relog restore | **working** — the two mechanisms are §3 (which nodes are offered) and §7 (which are active) |
> | Keys — Fixed / Common / Peak rings, install + uninstall | **working** (§12–§13); a universal Common Key lives in one ring at a time and both dolls are repainted on a move |
> | `#-02` Common Key node | **FIXED in P366, verified in game** — when every spine tier is active the server activates the node and sends `f44` + `f47`; it renders gold/Claimed and the key lands in the belt. An unfinished doll gets none of it. The client still refuses the *click*, so the activation is derived (§12) |
> | `CS_LockGunPublicTalentItem` (11189) | **implemented** since P347 (`GunHandler.HandleLockGunPublicTalentItem`) — §11.3 below still listed it as missing |
> | `CS_GunSpTalentLvUp` (11187), `CS_GunTalentReset` (11118) | **still unimplemented** — each hangs the client on click. (`PublicTalentItemLevelUp` 11191 was listed here too; it is the universal-key evolution and has been **implemented and verified since P377** — `PublicTalentHandler.HandlePublicTalentItemLevelUp`) |
> | A doll **drawn mid-session** | **fixed in P365, verified in game** — the achievement map *and* `SC_LobbyGetGunSetting` (the room's doll rail) are pushed in the draw reply, so neither her Helix nor her card waits for a relog. The map is the gate; no level is compared. **P366** adds the other half: her whole tree can be walked in the same session, the Common Key claimed, without a relog |
> | Dorm poses and the Pattern Remoulder's own lock | **both CLOSED** — the pose gate was `SC_CountSection` Achievement → rewards (P373, `docs/dorm.md` §5), and the pattern slot's gate was the doll record's `grass_group` (P376), with the pattern itself finished at P479–P489 (`docs/remoulding.md`). Neither was ever the counters |
> | Account state on this host (2026-11-01, after the P365 in-game test) | 5 dolls (`1008, 1017, 1026, 1029, 1078`), all level 1 / class 1, `TalentTree` empty, `IsAllTalentUnlock = false`, `IsGetPublicTalentSkillItem = true` (the forced Common Key). The seven probe-drawn dolls were removed and dumped to `artifacts/backups/guns-weapons-pre-reset-20261101-104043.dump` |

---

## 1. What the Neural Helix is

The Helix is the per-doll talent panel (`Overview / Fortification / Neural Helix`). Each doll owns one
tree; the tree is a small graph of "nodes" that are paid for individually.

From `SquadTalentGunData` / `SquadTalentGroupData`:

* **14 nodes per doll**, always.
* Each node carries an `UnlockCondition` (`SquadTalentGroupData.UnlockCondition`, field 5). Condition
  `0` means "free"; anything else is a condition id the client evaluates.
* Gated/free split per doll (table scan, `SquadTalentGroupData` ⋈ `SquadTalentGunData`):

| Doll | Name | Nodes | Gated | Free | First conditions |
|---|---|---|---|---|---|
| 1062 | Lewis | 14 | 13 | 1 | `406401, 406402, 406403, 406404, …` |
| 1017 | Groza | 14 | 12 | 2 | `401702, 401703, 401704, …` |
| 1001 | Krolik | 14 | 12 | 2 | `400102, 400103, 400104, …` |
| 1008 | Nemesis | 14 | 12 | 2 | `400802, 400803, 400804, …` |
| 1021 | Peritya | 14 | 12 | 2 | `402102, 402103, 402104, …` |

### Node identity

A node id ("point id") is `tree × 1,000,000 + group × 1,000 + index`:

| Point id | Tree | Group | Index |
|---|---|---|---|
| `1047001001` | 1047 (Lewis) | 001 | 001 |
| `1047002001` | 1047 (Lewis) | 002 | 001 |
| `1001001001` | 1001 (Krolik) | 001 | 001 |

Observed pairs from the UI (server log `server-p319.log`):

* Node labelled **1-02** → client sends `groupId = 1047001001`
* Node labelled **2-02** → client sends `groupId = 1047002001`

The label's second field is *not* the raw `index`; the mapping between the painted label and
`(group, index)` is still only partially understood. Padlocked nodes (2-01, 2-03 in the Lewis panel)
send **nothing** — the client does not even offer them for activation.

### Costs

From the in-game panel: node 1-02 costs **19 of an item + 1,000 Sardis Gold**; node 2-02 costs
**2,000 Sardis Gold**. `SquadTalentGroupData.Cost` is the table field behind this.

---

## 2. The protocol pieces

```protobuf
// GF2_deobfuscated.proto
message CS_GunTalentLvUp {          // 11116
  uint32 talent_id = 1;             // doll id, e.g. 1062
  uint64 group_id  = 2;             // node point id, e.g. 1047001001
}

message SC_GunTalentLvUp {          // 11117
  uint32 talent_id = 1;
  uint64 group_id  = 2;
  uint32 level     = 3 [deprecated = true];
  map<uint32, uint32> consume = 4 [deprecated = true];
  repeated uint32 FKOIBNPGCME = 5;  // obfuscated name; carries the activation
}
```

Relevant `Gun` fields (the doll record):

| Field | # | Meaning |
|---|---|---|
| `talent_tree` | 46 | `map<uint64, uint32>` — node point id → level. **Stored by this server, but retail never sends it and the client does not use it to restore activation** (§7.1) |
| `gun_talent_consume` | 35 | `map<uint32, uint32>` — per-node consumed resources |
| `is_all_talnet_unlock` | 47 | bool — **what paints the key nodes**: retail sets it on dolls whose tree is complete (1048 14/14, 1069 13/13) and not before; setting it early is what P225's shortcut did, and it is why the key column read "unlocked" for everyone (§12) |
| `public_talent_skill_items` | 43 | plug-in item ids |
| `public_talent_skill_items_uid` | 45 | plug-in instance ids |
| `is_get_public_talent_skill_item` | 44 | bool |
| `DKKBDFJPOOA` | 51 | **`repeated uint32` — the activation bitmask the client restores nodes from** (§7). Omitted entirely when nothing is activated |

Retail reference (Krolik activating her root, `steam7.pcap`):

```
08 e9 07             talent_id = 1001
10 a9 a0 a8 dd 03    group_id  = 1,001,001,001   (tree 1001, group 001, index 001)
2a 01 01             FKOIBNPGCME = [1]
```

> **Correction to an earlier reading.** This reply was previously described as carrying a
> "~16-billion, not a point id" group id, which led to the wrong conclusion that retail's `[1]` meant
> something structurally different from our replies. The varint actually decodes to **1,001,001,001** —
> a perfectly ordinary point id. Retail omits the deprecated `level`, sets `group_id` to the node, and
> puts `[1]` in field 5. Our working click reply is therefore structurally identical to retail's.

---

## 3. The unlock gate — what was wrong and how it was fixed (P238)

### Symptom

Every gated node was padlocked. Lewis's 1-02 showed the localisation string `3210`
("Doll reaches level 1") in red even on a level-60 doll, and Refitting/Dorm panels showed the same
class of failure — which is what made it look like a level-gating problem across three systems.

### What it actually is

The client evaluates a node's `UnlockCondition` against the **achievement map** in `SC_CountSection`
(counter section 6, `Type = Achievement`). A condition is "satisfied" when its key is **present** in
`Counters[0].Rewards`. It is not a level comparison at all — the level text is only the hint the client
prints for an unsatisfied condition.

### Fix

`ElmoSimulator.GameServer/Handlers/PlayerCounterHandler.cs:3019` — counter section 6 is
`Type.Achievement`; `:3040` writes each doll's condition ids into `Rewards`. The condition set comes
from `DollConditionCounters.ConditionsByDoll(ITableService)`
(`ElmoSimulator.GameServer/Services/DollConditionCounters.cs:71`).

Commit: `7324a3e` — *"counters: list per-doll helix conditions in the SC_CountSection achievement map —
unlocks helix nodes (P238)"*.

**Verified in game**, by the user: gated nodes became clickable.

### What was tried before that, and did not work

| Attempt | What it did | Result |
|---|---|---|
| Per-doll level counters (`P237`, `cd80135`) | one counter per doll carrying level watcher + all her condition ids, `num.value`/`num.level` = level | nodes stayed locked |
| `SC_NewGun` (11102) for every owned doll at login (`P236`) | full `Gun` record per doll | no effect on any gate |
| 10 small entity packets replayed (`SC_NewGunWeapon` 11022, `SC_GunWeaponBelong` 11032, `SC_NewPublicTalentSkillItem` 11114) | ~260 bytes | no effect, reverted |
| `countSection6.Counters[0].Rewards[398052] = true` | flipped the "Unlocks after reaching Level 55" hint id | pattern slot stayed locked — `398052` is a *display* hint, not a key |
| Per-node counters `dollId × 1000 + index` | invented watcher per node | **wrong formula**, based on a `dict()` collapse of repeated watcher fields; raw bytes showed watchers `3050007`, `3050017`. Reverted to `4619505` |
| `CharacterAvgData` affinity rows (`410171`/`410172`) | treated affinity text as a level gate | dead end — affinity is the gifting system, unrelated to doll level |
| Remoulding core push (`SC_GunRemouldingCoreBelong` 11160) | invented core state at login | no effect; retail does not send it. Reverted `0db556b` |

---

## 4. The activation deadlock

### Symptom

After P238, the node was clickable but clicking **"Activate node" did nothing**: no error, no cost
charged, and the UI silently moved selection to the next node as if the click had registered.

### Cause

The request arrived and our own validation refused it:

```
MsgCsGunTalentLvUp: { talentId: 1062, groupId: "1047001001" }
GunTalentLvUp refused: doll 1062 node 1047001001: condition 406401 needs an earlier node
```

The P197 rule said: *a node with a non-zero `UnlockCondition` requires at least one already-active node
in an earlier group.* Lewis's **root** carries `406401`, and a root has no earlier group — so the rule
was unsatisfiable for it, and no node in her tree could ever be activated. The client believed the node
was unlocked (we published the condition), the server refused to act on it. Deadlock.

### Fix

`ElmoSimulator.GameServer/Handlers/GunHandler.cs` — a conditioned node is now allowed when its
condition is one **we publish for that doll** (`DollConditionCounters.ConditionsByDoll`), so client and
server agree by construction. Unknown conditions are still refused, so the guard did not disappear.

**Verified in game:** the first node activated and the cost was charged.

---

## 5. Phantom rewards

### Symptom

Activating one node paid out rewards belonging to *other* nodes — 4-03 and 6-03 on the first
occurrence, then 4-03, 6-01, 6-02, 5-02, 2-03.

### Cause

The reply echoed the **point id** in field 5:

```
MsgScGunTalentLvUp: { "talentId": 1062, "groupId": "1047001001", "FKOIBNPGCME": [ 1047001001 ] }
```

Field 5 is what the client uses to mark activation; a nine-digit value there made it mark unrelated
nodes as newly active and pay their rewards. It was worst on **repeat** clicks, because the
"already active" branch had its own copy of the reply and still echoed the point id.

### Fix

Both reply paths now send the field, and omit the deprecated `level` field — matching retail's captured bytes.

> **Superseded reading (Phase 253).** This section originally recorded `FKOIBNPGCME = [1]` as "the level", and every
> later phase inherited that mistake. Field 5 is the doll's **whole activation mask**, not a level and not a node id:
> `[1]` is only correct for a doll with one node, which is exactly what retail's single capture showed. Sending a
> node id — or a stale `[1]` — **overwrote the client's tree**, which is what made progress collapse mid-session
> (Phases 250–252) until it was fixed in Phase 253. The handler now sends `DollTalentMask.Build(...)` on every reply
> path, including the refusal and already-active branches.

**Verified in game:** activating 1-02 lit the node (Attack 39.0 / Defense 21.0 applied), and a relog produced **no
phantom rewards**.

---

## 6. Persistence — the database half, which does work

### Symptom

The user's report: *"EVERY TIME I RELOG, AND GO TO LEWIS I SEE THIS, even if i have activated this node
before, in the next login it appears like this."*

### A real bug found on the way

`GunEntity.TalentTree` is a `Dictionary<ulong, uint>` persisted as a JSON column through an EF value
converter (`ElmoSimulator.Database/Entities/GunEntity.cs:51`, mapped in
`ElmoSimulatorCoreDbContext` via `ConfigureJsonDictionary`). The handler mutated it in place:

```csharp
gun.TalentTree[pointId] = level;   // invisible to EF
db.SaveChanges();
```

EF tracks the *property*, not the dictionary's contents, so nothing was marked modified and **no
UPDATE was written**. The activation lived only in that process's memory — which is also why an
immediately-following click reported `already active`.

Fixed by replacing the instance (`GunHandler.cs`, success path):

```csharp
gun.TalentTree = new Dictionary<ulong, uint>(gun.TalentTree) { [pointId] = level };
db.SaveChanges();
```

**Verified:** the next login's `SC_Guns` carried the stored nodes:

```
1062 (Lewis)  talentTree {'1047001001': 1, '1047002001': 1}
1015          talentTree {'1004001001': 1}
1017 (Groza)  talentTree None
```

> This is a **database** verification, not a UI verification. The same values coming back at login while
> the UI still shows "Activate Node" is what proves the two halves are independent — see next section.
>
> Rule for the future: **any JSON-mapped dictionary on an entity must be reassigned, not mutated.**
> `GunTalentConsume` (field 35) is mapped the same way and has the same failure mode.

---

## 7. The relog restore — cause found, fixed, verified in game (P249, 2026-10-29)

**Status: fixed and verified in game.** An activated node now survives a relogin on the `3.0.5400` client.

The node that carries activation between sessions is **`Gun.DKKBDFJPOOA`, field 51** — a packed
`repeated uint32` holding a **bitmask of the doll's activated nodes** — and this server never sent it. It
stored the activation in `TalentTree` and re-sent that in field 46, which retail does not use for this at
all: f46 is absent on **all 39 dolls** of both retail captures examined.

So the three "delivery channels" below were never the mechanism, and the panel came back dark because the
one field the client reads was missing from the record — not because the replay was mistimed or shaped
wrongly.

### 7.1 The evidence, from captures this project already owned

`steam6` (login) and `steam9` (a later session, same retail account, ~2 h later) both contain a full
`SC_Guns`. Krolik (`1001`) activated her root between them. Her entire record, field by field:

| Field | `steam6` — before the activation | `steam9` — after | Note |
|---|---|---|---|
| `id` / `timestamp` / `costume` / `grade` / `gun_class` | `1001` / `1733395788` / `1100103` / `6` / `1` | identical | unchanged |
| `level` | 5 | 6 | the only other change |
| `private_talent_skill_items` (42), `public_…` (43), `…_uid` (45) | `{0,0,0}` | `{0,0,0}` | **not** the carrier |
| `talent_tree` (46) | **absent** | **absent** | **not** the carrier |
| `gun_talent_consume` (35) | absent | absent | not the carrier |
| `DKKBDFJPOOA` (51) | **absent** | **`1`** | **the carrier** |

Value distribution across the 39-doll account, which fixes what the mask means:

| Doll | Nodes in her tree | `DKKBDFJPOOA` | Reading |
|---|---|---|---|
| 30 dolls (the account's developed roster) | 13 or 14 | `16383` (14 bits) / `8191` (13 bits) | every node activated |
| `1017` Groza | 14 | `19` = `0b10011` | bits 0, 1, 4 |
| `1041` | 14 | `3` = `0b11` | bits 0, 1 |
| `1036`, `1061`, `1001` | 14 | `1` | bit 0 only |

`16383` is exactly `2^14-1` and `8191` is `2^13-1`, and 14 / 13 are the only two node counts in
`SquadTalentGroupData` (50 trees have 14, 18 have 13). One bit per node, no padding.

### 7.2 The bit order, and the sample that settles it

Bit index = **the node's position in the doll's tree ordered by point id**, ascending, root first.

Groza's `19` is the discriminating sample: sorted ascending her points are `1005001001`(0),
`1005002001`(1), `1005002002`(2), `1005002003`(3), `1005003001`(4). Bits 0, 1 and 4 are the root, **2-01**
and **3-01** — the main spine, exactly what a player unlocks first. Ordering by *group* would have put
`1005003001` at bit 2 and produced `7`, not `19`; grouping the three nodes that share a condition into one
bit would make 2-01 / 2-02 / 2-03 indistinguishable, which the UI contradicts. So the ordinal is derived
from a capture, not assumed.

The algorithm was reproduced against retail **before any code was written**, from the server's own tables:
root-only → `0x1` ✓ (Krolik), Groza's three → `0x13` ✓ (Groza), full 14-node tree → `0x3fff` ✓, full
13-node tree → `0x1fff` ✓.

### 7.3 Why this took so long: the decoder skipped every message ≥ 256 bytes

`SC_Guns` for a 39-doll account is ~6 KB, and the main-message body length is **XOR-masked with the
encryption byte** for anything that size (`docs/gf2_encryption_logic.md`). The capture decoder used by
P227–P240 read the big-endian length **without** unmasking it, so every encrypted message failed its
"packets must tile the body exactly" test and was dropped. What survived was only small `enc = 0` traffic —
which is why the recovered payloads in `scratch/p153/` are all 2–235 bytes and why no `msg_11101.bin`
existed to look at. §7 of the previous revision of this document concluded "retail traversal is not the
easy answer" on that basis; the answer was in `steam6`/`steam9` the whole time, one XOR away.

Corrected decoder: `~/AppData/Local/hermes/cache/scratch/p249/decode_xor.py` (unmasks the length, splits a
reused 4-tuple into epochs, then tiles). First run on `steam6` recovered 345,694 bytes / 242 messages on
the server→client stream, 134 of them encrypted, including `11101`.

**Rule for the next capture question: a decoder that returns only tiny payloads is broken, not "the client
does not send that".** The size histogram of what was recovered is the tell.

### 7.4 What was tried before, and why none of it could work

Kept as history — every one of these is a plausible-looking attempt at a mechanism that does not exist.

| # | Channel | Payload | Result | Why it could not work |
|---|---|---|---|---|
| 1 | Replay at login, right after `SC_Guns` + `SC_NewGun` | `FKOIBNPGCME = [pointId]` | node still dark **and the tree collapsed** | the client never reads a pushed `SC_GunTalentLvUp` as state — it reads it as a mask (Phase 253) |
| 2 | Replay at login, same position | `FKOIBNPGCME = [level]` (`[1]`) | node still dark | same |
| 3 | Replay on `CS_PublicTalentSkillItems` (11137), the request the helix makes when it opens | `FKOIBNPGCME = [level]` | node still dark (`server-p324.log`) | same — the reply only paints the click |
| 4 | Populate `Gun.TalentTree` (f46) and re-send it | map of point id → level | node still dark | retail never sends f46; the client does not decode it |
| 5 | Set `is_all_talnet_unlock` (f47) | `true` on every doll | nodes lit — **by the wrong mechanism** | it lights everything regardless of progression; rejected by the account owner and reverted |

The expensive part was not the field, it was the framing: each attempt was judged by "does the node come
back lit", so a wrong mechanism looked like a wrong *value* and invited a sixth variant instead of a
different channel.

### 7.5 The fix

New `ElmoSimulator.GameServer/Services/DollTalentMask.cs` builds the mask from `Gun.TalentTree` plus the
doll's tree (`SquadTalentGunData.SquadTalentTreeId` → the tree's points from `SquadTalentGroupData`,
ordered ascending) and returns `0` when nothing is activated, so the field is **omitted** exactly as retail
omits it:

```csharp
int bit = points.IndexOf((long)node.Key);   // ordinal in the tree, ascending point id
mask |= 1u << bit;
```

`ProtoExtensions.ToProtoGunCharacter` now takes `ITableService` and appends the mask
(`proto.DKKBDFJPOOA.Add(talentMask)`). Every construction site of a `Gun` record was updated in the same
change — `GunHandler.HandleGuns`, `LoginHandler` (roster push **and** `SC_NewGun`), `GachaHandler`'s
post-draw roster, `StageHandler`'s lineup and the `/inventory` command — because a partial fix moves the
symptom instead of removing it.

Deliberately **not** touched: `IsAllTalentUnlock` (still `false` on every doll at that point — since P366 it is
`true` only for dolls whose tree is complete), the counter emitters, and
the activation reply. This is one variable.

### 7.6 Verification, in order

| Layer | Check | Result |
|---|---|---|
| Algorithm | mask reproduced from the server's tables vs retail's values | `0x1`, `0x13`, `0x3fff`, `0x1fff` — all match |
| Build | `dotnet build ElmoSimulator.sln` | **0 errors**, 80 warnings (the project's usual count) |
| Pre-state | `SC_Guns` on a virgin account | no `DKKBDFJPOOA` at all — correct, nothing activated |
| Activation | 15:49:04 `GunTalentLvUp: doll 1017 node 1005001001 -> level 1 (1 node(s) unlocked)` | charged: item 2 `999,999,999 → 999,997,999`, item 9006 `→ 999,999,979`, item 9007 untouched — exactly the node's `Cost` |
| Wire, after relog | 15:49:37 new `CS_Login`; the roster push and `SC_NewGun` carry `"DKKBDFJPOOA": [ 1 ]` | **3 sends**, session-wide |
| Database | `Guns.TalentTree` for `1017` = `{"1005001001": 1}`, `GunTalentConsume` `{}`, `IsAllTalentUnlock` **f** | persisted honestly, no blanket flag |
| **In game** | activate node 1-02 → relog → reopen the panel | **still activated** ("Node activated", Attack 25.0 / Defense 23.0), user-supplied screenshots |

The two screenshots are the first time this project has seen a Helix node survive a relogin: same node, same
label, same live stat contribution, after a fresh login.

### 7.7 What this does *not* mean

- **Activation ≠ availability.** Which nodes are *offered* is still the `SC_CountSection` achievement map
  (§3); the mask only tells the client what is already active. Two mechanisms, both per-doll, neither a
  level comparison.
- **The red "reaches Level N" line is still display.** Nothing here changes the level-gated text. The two gates it was
  hinting at are both closed since: dorm poses at P373 (`SC_CountSection` Achievement → rewards) and the Pattern
  Remoulder at P376 (`grass_group`).
- **Revoking progression is now correct by construction**: clear `Guns.TalentTree` and the mask disappears
  from the next `SC_Guns` without any extra code.
- **Not tested:** a doll with a *partially* activated tree (our account only ever had one node active, so
  the multi-bit path is proven against retail's bytes and the table arithmetic, not by a click); a second
  activation in the same session; and the `2.7` client, where the field is presumably identical but was not
  re-tested.

---

## 8. Verified vs inferred

| Claim | Grade |
|---|---|
| Unlock is driven by condition presence in `SC_CountSection` achievement map | **verified** (user-tested) |
| Root nodes with conditions were unactivatable due to our own validation | **verified** (log line) |
| `FKOIBNPGCME` is the doll's whole activation mask | **verified** (Phase 253: `[1]` = root only; a node id or a stale `[1]` overwrites the tree) |
| Echoing the point id causes phantom rewards on repeat activation | **verified** (user-tested) |
| In-place dictionary mutation is not persisted by EF | **verified** (DB round-trip at next login) |
| Client ignores `talent_tree` when restoring activation | **verified** (stored ids re-sent, UI dark, three channels) |
| Retail never sends `talent_tree` (f46) | **verified** (absent on all 39 dolls, `steam6` + `steam9`) |
| The relog restore field is `DKKBDFJPOOA` (f51), a bitmask of activated nodes | **verified** (Krolik absent → `1` across two sessions; reproduced in game) |
| Bit index = node ordinal by ascending point id | **verified** (Groza `19` reproduces; group ordering would give `7`) |
| Retail reply is `group_id = node`, `FKOIBNPGCME = [1]`, no `level` field | **verified** (byte decode) |
| The label "1-02" maps to `1047001001` | **observed** (log + screenshot pairing); on our account 1-02 = `1005001001` in the server log |
| Which field restores activation on relog | **answered: field 51** (§7) |

---

## 9. Diagnostic recipes

Server log patterns that answer "what happened to my click":

```bash
grep -nE "MsgCsGunTalentLvUp|GunTalentLvUp:|MsgScGunTalentLvUp" server-p*.log
```

Login-side state (proof of what the database actually holds):

```bash
grep -o 'MsgScGuns: .*' server-p*.log | tail -1
# then look for the doll: "1062 level 60 talentTree {'1047001001': 1}"
```

Confirm the reply shape in the log — it must show `FKOIBNPGCME: [ 1 ]`, never a nine-digit id:

```
MsgScGunTalentLvUp: { "talentId": 1062, "groupId": "1047001001", "FKOIBNPGCME": [ 1 ] }
```

Confirm the activation mask is on the wire after a relogin — a doll with one node active must show
`"DKKBDFJPOOA": [ 1 ]` in the `SC_Guns` dump, and a doll with nothing active must show no
`DKKBDFJPOOA` key at all:

```bash
grep -o 'DKKBDFJPOOA": \[[^]]*\]' server-p*.log | sort | uniq -c
grep -o 'MsgScGuns: .*' server-p*.log | tail -1 | grep -o '"id": 1017[^}]*'
```

Retail captures used for reference: `steam6` (login, ~70 ids), `steam7` (gameplay, activation of
Krolik's root), `steam9` (level-60 remoulding session). All in `scratch/p153/`. Decode them with
`~/AppData/Local/hermes/cache/scratch/p249/decode_xor.py`, **not** `final_decode.py` — the latter does not
unmask the body length and therefore silently drops every message of 256 bytes or more (§7.3).

---

## 10. Session log of this arc (newest last)

| Log | What was tested |
|---|---|
| `server-p313` | `398052 = true` hint experiment — no unlock |
| `server-p315` | current build, activation click recorded as refused |
| `server-p316` | validation fixed; "already active" path still echoing point id |
| `server-p317` | success path switched to `[level]`; repeat click still phantom |
| `server-p318` | both reply paths switched to `[level]` |
| `server-p319` | EF dictionary fix; DB round-trip verified; UI still dark |
| `server-p320` | login replay with `[pointId]` — dark |
| `server-p321` | login replay with `[level]` — dark, but phantom rewards gone |
| `server-p322` | replay moved to `CS_PublicTalentSkillItems` — dark |
| `server-p323`/`p324` | confirmation run, then stop-work |
| `server-p249` | **fixed**: corrected decoder (§7.3) → retail `SC_Guns` readable → field 51 identified → `DollTalentMask` emits it → node survives relog, verified in game |

---

## 11. Where to resume

The relog restore is **closed** (§7). What is left on this subsystem, in priority order:

1. ~~The level-gated text~~ **CLOSED — both gates were the message map, not a level.** Dorm poses unlock from
   `SC_CountSection` Achievement → rewards (P373, every pose renders on a level-1 account) and the Pattern Remoulder slot
   from the doll record's `grass_group` (P376). The counters were never involved (`docs/player-counters.md` §5.7). Do not
   re-open this: if a pose is locked again, the achievement map stopped being sent.
2. **A partial tree has never been exercised in game.** Our account activated exactly one node, so the
   multi-bit path is proven against retail's bytes (`1017` = `19`, `1041` = `3`) and the table arithmetic,
   not by a click. Two activations on one doll, then a relog, is the cheap confirmation.
3. **The rest of the Helix is still unhandled messages**: `GunSpTalentLvUp` (11187) and `GunTalentReset` (11118). Each
   one hangs the client until implemented — reply even on refusal. (`PublicTalentItemLevelUp` 11191 is implemented, P377;
   `LockGunPublicTalentItem` 11189 since P347; the Fortification tab is covered by `GunClassUpdate`.)
4. **Do not replay activation.** With field 51 carrying state, a replay is not merely useless, it can pay
   node rewards again through field 5. The mask is the mechanism; leave §7.4's channels in the ground.
5. If a future patch renumbers the trees, `DollTalentMask` follows the tables automatically (it resolves
   the doll's tree and orders its points); only the *bit order convention* would need re-checking against a
   fresh capture.

---

## Appendix A — earlier note on the unlock mechanism (P238), verbatim

Kept because it records what was believed at the time it was written, and the reasoning in it is still
the clearest short explanation of *why* the achievement map is the gate. It is superseded by sections
3–7 above.

# Neural Helix activation — making node activation honest

**Status:** step 1 implemented, awaiting in-game verification. Worked in explicit steps, each one documented with its
evidence and its result, successful or not.

Related: `player-counters.md` (the counter investigation and the Fixed Key finding), `audit/README.md`
P228 (node activation) and P231 (the level gates).

---

## 1. Why this work exists

`HandleGunTalentLvUp` stored whatever node id the client sent as activated:

```csharp
uint level = gun.TalentTree.TryGetValue(pointId, out uint existing) && existing > 0 ? existing : 1;
gun.TalentTree[pointId] = level;
db.SaveChanges();
```

No existence check, no tree check, no requirement check, no cost. The client renders Fixed Keys from activated nodes,
so clicking node 1-02 on Groza produced **two Fixed Keys** the account had never paid for. The account owner spotted
it and asked for validation.

## 2. What the tables say the rules are

`SquadTalentGroupData` (852 rows) holds the per-node rules:

| Field | Constant | Meaning |
|---|---|---|
| 1 | `PointId` | the node id the client sends in `CS_GunTalentLvUp.groupId` |
| 2 | `SquadTalentTreeGroup` | which tree group the node belongs to |
| 5 | `UnlockCondition` | condition id, e.g. `401702` — **not yet decoded** |
| 6 | `PointType` | node kind (1, 3, 4, 6 seen) |
| 9 | `Level` | empty on every Groza node inspected |
| 10 | `Cost` | `MapField<uint,uint>` — item id → count |

`SquadTalentGunData` (62 rows) maps doll → tree: `Id` = gun id, field 8 `SquadTalentTreeId`, field 10
`InitialTalentKeyId = 10000`, field 6 `TpItemId = 9000`, field 7 `MaxTpNum = 32`.

`SquadTalentTreeData` (480 rows) maps `SquadTalentTreeId` → the set of `SquadTalentTreeGroupId`s.

### Groza (gun 1017)

`SquadTalentGunData[1017].SquadTalentTreeId = 1005`, and her nodes are:

| Node | Unlock condition | Type | Cost |
|---|---|---|---|
| `1005001001` | none (root) | 1 | 20 × 9006 + 1000 × 2 |
| `1005002001` | `401702` | 1 | 20 × 9007 + 2000 × 2 |
| `1005002002` | `401702` | 3 | 1 × 9012 + 3000 × 2 |
| `1005003001` | `401703` | 1 | 4000 × 2 + 40 × 9008 |
| `1005004001` | `401704` | 1 | 80 × 9009 + 8000 × 2 |
| `1005005001` | `401705` | 1 | 120 × 9010 + 10000 × 2 |
| `1005006001` | `401706` | 1 | 160 × 9011 + 12000 × 2 |
| `1005007001` | none | 4 | free |
| `1005008001` | `401710` | 6 | 3 × 9012 + 15000 × 2 |

Item `2` is Sardis Gold; `9006`–`9011` are Transcription Conductors I–VI; `9012` is the activation material. Every node
in the tree is therefore paywalled in the data, and the root node — the one that hands out the Fixed Keys — costs
20 Transcription Conductor I plus 1000 Sardis Gold.

## 3. Steps

- **Step 1 — the node must exist, belong to the doll's tree, be unactivated, and be paid for.** (implemented)
- **Step 2 — decode `UnlockCondition`** (`401702` …) so a node cannot be bought before its prerequisite. This is the
  same id family that gates the dorm poses (`410171`) and the Helix level requirements, so it is likely to answer the
  open question in P231 at the same time.
- **Step 3 — model `TpItemId` / `MaxTpNum`** (the talent-point item and its cap), which currently play no part.

## 4. Log

### 4.1 — step 1 implemented

In `GunHandler.HandleGunTalentLvUp`, before anything is written:

1. look the node up in `SquadTalentGroupData` by `PointId`; unknown id → refuse;
2. resolve the doll's tree from `SquadTalentGunData`, collect its groups from `SquadTalentTreeData`, and refuse a node
   whose `SquadTalentTreeGroup` is not in that set;
3. refuse a node already present in `Gun.TalentTree`;
4. check the account holds every entry of `node.Cost`; on shortfall log what was needed and what was held, and refuse;
5. deduct the cost — `Count -= n`, removing the row when it reaches zero — and save.

A refusal sends **no reply**. That is deliberate: the client marks a node activated only from `FKOIBNPGCME` on
`SC_GunTalentLvUp`, so staying silent leaves the node untouched rather than granting it.

Build: `dotnet build ElmoSimulator.sln` → 0 errors.

### 4.2 — step 1 verified in game (succeeded)

Groza's node `1005001001` was activated with `TalentTree` cleared beforehand, so the charge is unambiguous.

Server log:

```
[17:40:31 INF] MsgCsGunTalentLvUp: { "talentId": 1017, "groupId": "1005001001" }
[17:40:31 INF] GunTalentLvUp: doll 1017 node 1005001001 -> level 1 (1 node(s) unlocked)
[17:40:31 INF] MsgScGunTalentLvUp: { "talentId": 1017, "groupId": "1005001001", "level": 1,
                                     "FKOIBNPGCME": [ 1005001001 ] }
```

Item counts around the activation:

| Item | Before | After | Charged | `Cost` says |
|---|---|---|---|---|
| 2 — Sardis Gold | 999,999,999 | 999,998,999 | −1,000 | 1,000 |
| 9006 — Transcription Conductor I | 999,999,999 | 999,999,979 | −20 | 20 |
| 9007 — Transcription Conductor II | 999,999,999 | 999,999,999 | 0 | not in this node |
| 9012 — activation material | 999,999,999 | 999,999,999 | 0 | not in this node |

`Guns.TalentTree` → `{"1005001001": 1}`.

**Not verified:** the refusal path. Every account item stack is at 999,999,999, so no node can fail its cost check and
there is no way to trigger a shortfall from the client without editing the account first. The refusal branch is
reviewed by reading, not by execution — recorded here so it is not mistaken for tested.

### 4.3 — "server loading symbol" on node 1-02: silent refusals hang the client (fixed)

Clicking the already-active node 1-02 left the client spinning forever. Cause: every refusal path in step 1/2 simply
`return`ed without a reply, and the client keeps its loading spinner up until `SC_GunTalentLvUp` arrives. Node
`1005001001` was already in `TalentTree` from the earlier paid activation, so the "already active" branch fired and
nothing was ever sent back.

Two fixes:

- **Already active → idempotent success.** Reply with `Level = <existing>` and the doll's current activation mask in
  `FKOIBNPGCME` (see §12 — that field is the mask, not a node id, and sending anything else overwrites the client's
  tree state). The node is active, so answering "success" is truthful and the spinner clears.
- **Real refusals → explicit refusal.** `RefuseTalentActivation(connection, request, gun, reason)` sends
  `SC_GunTalentLvUp` with `Level = 0` and the doll's **current** mask, so no bit is newly set and nothing is granted.
  Used by: unknown node, node outside the doll's tree, unmet `UnlockCondition`, and unaffordable `Cost`.

**Lesson for the rest of this work:** on this client a handler that refuses must still reply. Staying silent is not a
neutral no-op — it is a hang.

Build: 0 errors (after stopping the running server, which had the output DLL locked).

## 12 — The Common Key column (`#-02`, `#-03`): what it is, what we send, and the rule that unlocks it

> **STATUS: FIXED (P366, verified in game).** The column works: with every spine tier active the doll's Common Key node
> renders gold with a *Claimed* badge, the key appears in the Key Regulation belt, and its effect applies.
> The paint input is **field 47 `is_all_talnet_unlock`** — retail sends it only for completed trees (1048 14/14, 1069
> 13/13) and it is what marks the key node claimed; the mask bit and `f44` alone paint nothing (measured one variable at
> a time, 2026-11-01).
> The client still refuses the node's **click** ("Must unlock all previous nodes", IL2CPP, Phases 258–259), so
> `TalentKeyClaims` performs the activation the rule entitles the doll to: complete spine → key node active + `f44` +
> `f47`. Inside `SC_PublicTalentSkillItems` a key is listed only for dolls whose `f44` is set, which is why an
> unfinished doll now carries no key at all. The old blanket grant (every doll, at login) is **gone** and must not
> return — it is what made a freshly drawn doll read "Claimed" with an empty tree.

### The fields involved

| Field | Meaning | Retail evidence |
|---|---|---|
| `Gun` 42 `private_talent_skill_items` | **Fixed Keys the doll has EQUIPPED** (3 slots) | doll 1048 `[204802, 204801, 204804]`; it is not an ownership list |
| `Gun` 43 `public_talent_skill_items` | Common / Expansion Key ids the doll holds (3 slots) | 1048 `[91030, 93013, 93011]`; 1069 `[901044, 93016, 0]` |
| `Gun` 44 `is_get_public_talent_skill_item` | "this doll has its public talent skill item" — this is what makes the key node read **Claimed** | true on every doll at 13/14 nodes or more, absent below |
| `Gun` 45 `public_talent_skill_items_uid` | instance ids for the above | matches slot for slot |
| `SC_PublicTalentSkillItems` (11138) | the ACCOUNT-level key list — what the Key Regulation belt shows | ~50 entries in the retail capture, each `{uid, stcId, gunId}` |

Key ids come from `TalentKeyData`: type 1 = Fixed (`200000 + (dollId % 100)·100 + n`), type 2 = Common
(`900000 + dollId`), type 3 = Expansion (`920000 + dollId`). Verified for 1017 (`201701..201706`, `901017`,
`921017`), 1048 (`204801..204809`) and 1049 (`204901..204909`).

### What the server does now

Ownership and installation are kept strictly apart:

| Piece | Behaviour |
|---|---|
| `Gun` 44 `is_get_public_talent_skill_item` | **derived, not granted**: true only when the doll's Common Key node is active, which the server reaches by completing the spine (P366) |
| `Gun` 43 / 45 (equip list) | **never written by the server**; only the player's install action writes it |
| `SC_PublicTalentSkillItems` | the key **inventory**: a doll's Common Key **only if her `f44` is set**, plus anything the player has installed. The Expansion Key is **not** listed — it lives only in field 52 (retail: 0 of 119 ids are in the 920xxx range) |
| `HandleLockGunPublicTalentItem` (11189) | the player's install/uninstall — persists the slot in field 43/45 (arrays replaced, not mutated, or EF sees no change) |

Earlier revisions got this wrong twice: field 42 filled from activated Fixed Key nodes silently **equipped** three
fixed keys, and field 43 filled from the Common Key grant silently **equipped** the common key. Both writes are gone.

### What was tried and did not work (kept so nobody repeats it)

`#-02` (`1005007001`, `PointType 4`, no unlock condition) refuses a **click** with **"Must unlock all previous
nodes"** even when all twelve of its predecessors are active (mask `4095`, all painted). Each of these was varied
alone against a live client and none of them changed that message — the resolution is in P366 above, and none of these
was the answer:

| Varied | Result |
|---|---|
| Activation mask (field 51) | correct and painted — not the gate |
| `talent_tree` (field 46), present and absent | no effect |
| `is_get_public_talent_skill_item` (field 44) | **changes the message** to "Claimed" — but the node still does not activate |
| Field 43/45 key list populated | key appears in the belt; node still refused |
| Fixed keys in field 42 | node still refused (and it equipped them — reverted) |
| Reply shape, `SC_ResourceUpdate`, `SC_UpdateItem` | reel accounting only, no effect |

The check lives in client code. That code cannot be read: the client is **IL2CPP** (`GameAssembly.dll`, no Mono),
`global-metadata.dat` is encrypted at rest (18 identifier searches, all zero), the `il2cpp_*` exports are renamed
(0 of 240), and a 3 GB sweep of live process memory found no decrypted metadata header. Phases 258–259 in the audit
record each of those with its evidence.

### What happens in game now

| Doll state | `#-02` renders | Key Regulation belt |
|---|---|---|
| spine incomplete | locked, "Must unlock all previous nodes" — the same message as before, but now it is *true* | no key for her |
| spine complete | **gold ring, "Claimed" badge on the node**, effect applied | her Common Key, installable into any doll's right ring |
| Expansion node (`#-03`) | the player's own click, available once the Common Key node is active | Peak key enters `Gun` field 52 |

The one deviation left is the *interaction*: retail claims it on a click, this server claims it on the activation that
completes the spine, because the client will not send that click. The end state on the wire is identical to a completed
retail doll's — key node in the mask, `f44`, `f47`, key in the account list. Recorded as P366 in
`docs/audit/06-phases-241-332.md`.

## 13 — Installing and uninstalling keys (the three rings)

### Where each key category lives

| Category | Ring | `Gun` field | Stored in |
|---|---|---|---|
| Exclusive / Fixed (`201701…`) | left | 42 `private_talent_skill_items`, 3 slots | `Guns.PrivateTalentSkillItems` |
| Universal / Common (`901017`) | right | 43 `public_talent_skill_items` + 45 uids, 3 slots | `Guns.PublicTalentSkillItems(Uid)` |
| Peak / Expansion (`921017`) | centre | **52 `NJKHKDCNJPK`, single value** | `Guns.IsPeakTalentKeyInstalled` (bool, migration `20261029200000`) |

The Peak key is *not* an array slot: retail's doll 1048 carries `[921048]` in field 52 when its Expansion Key node is
active and `[0]` otherwise (1069, 1049). Deriving it from the node alone was wrong — the player could never take it
out of the ring — so the flag decides and field 52 follows it.

### The protocol has no install/uninstall distinction

```
install   : CS_GunPrivateTalentSkillItemBelong2 { gunId 1017, privateTalentSkillItemId 921017 }
uninstall : CS_GunPrivateTalentSkillItemBelong2 { gunId 1017, privateTalentSkillItemId 921017 }
```

Identical, even with the client knowing the key is installed. So installation is a **toggle** keyed on the current
state, which only behaves correctly if the client is told the result (see below). The client also routes Peak keys
down the *private* message with no `slot` field, so slot category must follow the key's own type, not the message.

### Repainting the ring

The ring renders from the doll record, so a state change needs a roster push. `SC_NewGun` (11102) is ignored by that
screen; `SC_Guns` (11101) works. That push is safe now — the P250 corruption came from field 5 carrying `[1]` instead
of the activation mask, fixed in P253.

### Persistence trap that silently ate every write

`inventoryService.GetPlayerInventory<GunEntity>()` returns instances the handler's `DbContext` does **not** track.
`db.SaveChanges()` then writes nothing while the in-memory copy (and therefore the reply) looks correct. Every
handler that mutates a doll must load it itself:

```csharp
GunEntity? gun = db.Guns.FirstOrDefault(g => g.GunId == request.GunId && g.Account.Uid == uid);
```

Symptom to recognise: the reply shows the new value, the next request behaves as if it never happened.

### Validation the client does not do

The install UI offers any key for any slot, and it has sent the Expansion Key down the Fixed Key path and another
doll's key onto the wrong doll. The server therefore checks ownership per category
(`TalentKeyClaims.IsFixedKeyOf` / `IsPublicKeyOf`) and refuses anything else, while still answering the request so the
client never spins.

### Which keys are doll-bound, and which are universal

| Family | Bound to | Installable on another doll? |
|---|---|---|
| Exclusive / Fixed (`2017xx`, type 1) | one doll | **no** — refused server-side |
| Peak / Expansion (`9210xx`, type 3) | one doll | **no** — refused server-side |
| Common / Universal (`9010xx`, type 2) | granted by one doll, **owned account-wide** | **yes** |

The Common Key family is universal by design, and retail proves it: doll **1069** carries `901044` in its public
slots, while `901044 = 900000 + 1044` — another doll's Common Key, installed on 1069 (steam6/steam9 captures). So
the server accepts any type-2 key for any doll, and the key list is de-duplicated account-wide with an installed
entry taking precedence over the "merely owned" copy of the same id.

The install UI does not enforce any of this; it offers every universal key for every doll and toasts success
regardless of the reply. Category and ownership rules therefore live on the server.

**Install vs uninstall on `CS_GunPublicTalentSkillItemBelong2` (11141)**

| Intent | Payload |
|---|---|
| Install | `{ gunId, slot, publicTalentSkillItemUid }` |
| Uninstall | `{ gunId, slot }` — no uid |

`slot` is zero-based and is the ring position (the ring's "1" is slot 0). A Common (universal) key exists as **one instance** and sits in **one ring at a
time**: installing it on another doll MUST clear it from the doll that held it, or both renders show it equipped
(reported as "Groza and Vector are using the keys at the same time"). Fixed and Peak keys are doll-bound and never
move.

Clearing the old slot is only half the fix — **the doll that lost the key must be repainted too**. The ring renders
from the doll record, so an install that only pushed the account key list left the previous doll's ring untouched and
the same key looked equipped on both while the database held exactly one copy (verified: the move logged correctly and
the screen did not change). Every install/uninstall branch therefore pushes **both** `SC_Guns` and
`SC_PublicTalentSkillItems`. The uninstall must be applied to the slot
it names: clearing the first occupied slot instead removed a different key than the one the player emptied
(installing into slot 2 uninstalled slot 1). A request with neither uid nor slot falls back to slot 0 and still gets
a reply — a silent return leaves the client spinning forever.
