# Neural Helix activation — making node activation honest

**Status:** step 1 implemented, awaiting in-game verification. Worked in explicit steps, each one documented with its
evidence and its result, successful or not.

Related: `player-counters.md` (the counter investigation and the Fixed Key finding), `global-compatibility-audit.md`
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
