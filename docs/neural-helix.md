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

Status at time of writing (2026-10-29, client `SUNBORN 2.7.4330`):

| Behaviour | State |
|---|---|
| Gated nodes become clickable ("Activate Node" instead of a padlock) | **works** — verified in game |
| Clicking "Activate Node" activates the node, charges the cost, applies the effect | **works** — verified in game |
| Phantom rewards (wrong nodes paying out on repeat activation) | **fixed** — verified in game |
| Activation persisted to the database | **works** — verified by reading it back off the wire at next login |
| Activation restored in the UI after relog | **BROKEN — unresolved.** Three delivery channels tried, all failed |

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
| `talent_tree` | 46 | `map<uint64, uint32>` — node point id → level |
| `gun_talent_consume` | 35 | `map<uint32, uint32>` — per-node consumed resources |
| `is_all_talnet_unlock` | 47 | bool |
| `public_talent_skill_items` | 43 | plug-in item ids |
| `public_talent_skill_items_uid` | 45 | plug-in instance ids |
| `is_get_public_talent_skill_item` | 44 | bool |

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

`NTRSimulator.GameServer/Handlers/PlayerCounterHandler.cs:3019` — counter section 6 is
`Type.Achievement`; `:3040` writes each doll's condition ids into `Rewards`. The condition set comes
from `DollConditionCounters.ConditionsByDoll(ITableService)`
(`NTRSimulator.GameServer/Services/DollConditionCounters.cs:71`).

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

`NTRSimulator.GameServer/Handlers/GunHandler.cs` — a conditioned node is now allowed when its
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

Both reply paths (`GunHandler.cs:466` and `:546`) now send `FKOIBNPGCME = [level]`, i.e. `[1]`, and
omit the deprecated `level` field — matching retail's captured bytes exactly.

**Verified in game:** activating 1-02 lit the node (Attack 39.0 / Defense 21.0 applied), and a relog
produced **no phantom rewards**.

---

## 6. Persistence — the database half, which does work

### Symptom

The user's report: *"EVERY TIME I RELOG, AND GO TO LEWIS I SEE THIS, even if i have activated this node
before, in the next login it appears like this."*

### A real bug found on the way

`GunEntity.TalentTree` is a `Dictionary<ulong, uint>` persisted as a JSON column through an EF value
converter (`NTRSimulator.Database/Entities/GunEntity.cs:51`, mapped in
`NTRSimulatorCoreDbContext` via `ConfigureJsonDictionary`). The handler mutated it in place:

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

## 7. The unresolved part: the UI never restores activation

Every relog shows the node dark with an "Activate Node" button, even though the id is stored and is
being re-sent. Three delivery channels were tried:

| # | Channel | Payload | Result |
|---|---|---|---|
| 1 | Replay at login, right after `SC_Guns` + `SC_NewGun` | `FKOIBNPGCME = [pointId]` | node still dark |
| 2 | Replay at login, same position | `FKOIBNPGCME = [level]` (`[1]`) | node still dark |
| 3 | Replay appended to the reply of `CS_PublicTalentSkillItems` (11137) — the request the helix makes when it opens | `FKOIBNPGCME = [level]` | node still dark (final test, `server-p324.log`) |

What this establishes: the client does **not** build node activation from `Gun.talent_tree`, and it
does not apply an `SC_GunTalentLvUp` pushed outside a click either. Since the click reply is now
byte-equivalent to retail's, the difference must be elsewhere — a sibling field on the `Gun` record, or a
state the client is granted only while it is showing that panel.

### Candidate causes, none yet excluded

| Candidate | Why it is plausible | How to settle it |
|---|---|---|
| `is_all_talnet_unlock` (field 47) | if the client requires this flag before trusting `talent_tree`, our `false` makes the tree look virgin | set it `true` for one doll only and relog |
| `gun_talent_consume` (field 35) | retail may record consumed resources per node as the "this happened" marker | compare with retail's `SC_Guns` for Krolik after her activation |
| `public_talent_skill_items`/`_uid` (43/45) | activation may be materialised as skill-item instances, not a node map | inspect retail's fields 43/45 for Krolik |
| Ordering | the login replay may arrive before the gun list is committed | send per-doll replay *between* `SC_Guns` and `SC_NewGun` |
| Field 46 dropped on the wire | our log prints the proto object, not the bytes; a malformed map would be silently ignored | dump the outbound `SC_Guns` bytes and decode field 46 |

### Why retail traversal is not the easy answer

Decoding retail's `SC_Guns` for a doll with an activated node would settle candidates 2–3 immediately —
but the 2.0 captures resist framing: a naive `[u16 seq][u16 len][u8 enc]` scan over `steam9.pcap`
yields **43,854 distinct "message ids"**, i.e. mostly false positives. Getting a trustworthy answer
needs proper per-connection stream demux plus a validated message dictionary before any field can be
read. `docs/how-to-capture.md` documents the approach and the known limitation.

---

## 8. Verified vs inferred

| Claim | Grade |
|---|---|
| Unlock is driven by condition presence in `SC_CountSection` achievement map | **verified** (user-tested) |
| Root nodes with conditions were unactivatable due to our own validation | **verified** (log line) |
| `FKOIBNPGCME` determines whether the UI marks a node activated | **verified** (with it, node lights; `[1]` vs `[pointId]` changes behaviour) |
| Echoing the point id causes phantom rewards on repeat activation | **verified** (user-tested) |
| In-place dictionary mutation is not persisted by EF | **verified** (DB round-trip at next login) |
| Client ignores `talent_tree` when restoring activation | **verified** (stored ids re-sent, UI dark, three channels) |
| Retail reply is `group_id = node`, `FKOIBNPGCME = [1]`, no `level` field | **verified** (byte decode) |
| The label "1-02" maps to `1047001001` | **observed** (log + screenshot pairing), encoding not derived |
| Which field restores activation on relog | **unknown** |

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

Retail captures used for reference: `steam6` (login, ~70 ids), `steam7` (gameplay, activation of
Krolik's root), `steam9` (level-60 remoulding session). All in `scratch/p153/`.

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

---

## 11. Where to resume

1. **Set `is_all_talnet_unlock = true` for one doll only** (Groza, so Lewis stays a control) and relog.
   Cheapest test of the most likely sibling field.
2. **Dump our outbound `SC_Guns` bytes** and decode field 46 by hand. If the map is on the wire and
   correct, the client is ignoring it deliberately; if it is missing, the serialization is the bug and
   everything else in §7 is moot.
3. **Compare with retail's `SC_Guns`** for Krolik from `steam7`/`steam9`, fields 35/43/45/46/47 — but
   only after the framing problem in §7 is solved, otherwise the output is noise.
4. Do **not** replay activation more than once per login until item 3 is understood: field 5 is what
   makes the client pay rewards, so a working replay could pay them repeatedly.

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

Build: `dotnet build NTRSimulator.sln` → 0 errors.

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

- **Already active → idempotent success.** Reply with `Level = <existing>` and `FKOIBNPGCME = [pointId]`. The node is
  active, so answering "success" is truthful and the spinner clears.
- **Real refusals → explicit refusal.** New `RefuseTalentActivation(connection, request, reason)` sends
  `SC_GunTalentLvUp` with `Level = 0` and an **empty** `FKOIBNPGCME`. The client only marks a node active from the ids
  in that list, so this stops the spinner without granting anything. Used by: unknown node, node outside the doll's
  tree, unmet `UnlockCondition`, and unaffordable `Cost`.

**Lesson for the rest of this work:** on this client a handler that refuses must still reply. Staying silent is not a
neutral no-op — it is a hang.

Build: 0 errors (after stopping the running server, which had the output DLL locked).
