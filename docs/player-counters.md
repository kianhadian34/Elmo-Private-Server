# Player counters — the gate behind the dorm poses and the Neural Helix

**Status: closed.** The counters are **not** the dorm pose gate (§5.7) — two byte-faithful attempts, including a copy of
retail's own counter for Groza, failed to move the pose list — so this line of work ended at P373 and the pose gate was
closed elsewhere. This file is the record of that investigation: what was tried, in what order, what the evidence was, and
whether it worked. Nothing here is written from memory — every claim has the capture, query or run that produced it.
Live state for the dorm is [`dorm.md`](dorm.md); the counter sync itself still differs from retail (81 vs 2 per session)
and is worth filling for reasons unrelated to poses.

Related: `audit/README.md` (P231 has the dorm/pose context), `handoff-global-standalone.md`.

---

## 1. The observation that started this

The dorm pose list gates three poses behind "Unlocked when <doll> reaches Level 20", and the Neural Helix gates node
1-02 behind "Doll reaches level 1". Both stay locked for dolls whose level is demonstrably correct:

- the client's own doll object holds `level = 20` (read out of live memory, `scratch/p153/scan_lewis.py`), and the
  level-20 poses stay locked;
- a fresh login with the doll at level 20 changes nothing (not a stale-snapshot problem);
- the same happens with `exp = 685` (the value `GunLevelExpData` gives for level 20), with `auth_level = 20`, with
  `grade = 6`/`gun_class = 5`/`level = 60`, and with affinity at 20;
- retail's own `SC_Guns` record for Groza `1017` (level 8, exp 1, class 1, grade 0, costume `1101700`, affinity 1) was
  reproduced on our server exactly, and the poses still stayed locked.

Retail, on the same client build and the same client tables, shows those poses unlocked for a level-8 Groza. Our
client tables are byte-identical to retail's (`DormFormationData`: 338 rows, the same 186 `unlockType` fields), so the
answer is not table data either.

## 2. What the dorm actually asks the server (retail capture, `retail6.pcap`)

| Message | Retail reply |
|---|---|
| `SC_DormInfo` (11627) | `0a 00` — `info {}` empty |
| `SC_GetDormFormationInfo` (10932) | zero-length |
| `SC_GetCharacterDailyInfo` (10930) | zero-length |
| `SC_EnterDorm` (11631) | echoes `gunId` |

So the dorm's room list and pose unlock state are **client-side**. Everything our `DormHandler` used to invent (a
hardcoded ten-doll map, then a roster map with guessed `273`/`545` room skins) was state retail never sends. Both
handlers now answer exactly like retail (P231).

## 3. Where the state actually lives: `SC_PlayerCounterSync`

A session-wide diff of retail's traffic against ours showed a large gap in the counter system:

| Message | Retail (one login session) | Ours before this work |
|---|---|---|
| `SC_PlayerCounterSync` (20038) | 81 messages, payloads to 3.3 KB, 102 distinct counters | 2 |
| `SC_PlayerStatusCounterSync` (20063) | 50 messages, 372 status counters | 86, tiny |
| `SC_NewGun` (11102) | 1 (60 B) | never sent |

Decoding retail's `SC_PlayerCounterSync` produced the answer. Counters are `PlayerCounter { id, watchers[], counter }`,
and the watchers name a `(system_id, unique_id)` condition. Three examples from the capture:

```
id=1   watchers=[s1:410081, s1:410082]   counter: num={2:60}  f4=58  packed=[58, 1008]
id=4   watchers=[s1:410171, s1:410172]   counter: num={2:34}  f4=58  packed=[58, 1017]
id=23  watchers=[s1:410011, s1:410012]   counter: num={2:1}   f4=58  packed=[58, 1001]
```

**`410171` and `410172` are exactly the `unlockType` values on Groza's two locked poses.** `410081`/`410082` are
Nemesis's. So the pose gate and the Helix gate are the same mechanism: a player counter watching the condition id.

### The condition id encodes the doll

| Condition id | Decomposition | Meaning |
|---|---|---|
| `410081` | 4 · 1008 · 1 | doll 1008 (Nemesis), tier 1 |
| `410171` | 4 · 1017 · 1 | doll 1017 (Groza), tier 1 |
| `410621` | 4 · 1062 · 1 | doll 1062 (Lewis), tier 1 |
| `410622` | 4 · 1062 · 2 | doll 1062 (Lewis), tier 2 |

That is, `id = 4<dollId><tier>`, which matches every `unlockType` value found across `DormFormationData` for the dolls
we checked (Groza `410171`/`410172`, Nemesis `410081`/`410082`, Lewis `410621`/`410622`).

### Counter payload layout (wire → proto)

| Wire field | Proto member | Retail value (id=4) |
|---|---|---|
| `f1` | `id` | 4 |
| `f2` | `watchers[]` | `{system_id:1, unique_id:410171, focused:1, GBBABCAJHBL:410171}`, then `410172` |
| `f3` | `counter.num` (`PlayerCounter.Params`) | `{f2: 34}` — **our proto had this message empty** |
| `f4` | `counter.DNGBLDDNGIN` | 58 |
| `f6` | `counter.BBFIKDDGMFN` | packed `[58, 1017]` |

`f4 = 58` appears on every one of these condition counters, and `f6 = [58, dollId]`. `f3.f2` varies per doll
(60 for Nemesis, 34 for Groza, 1 for Krolik), and is the only field our proto could not express.

## 4. Plan

1. Add the missing `PlayerCounter.Params` field (`f2`) to the proto so a counter can carry that value.
2. Emit a condition counter for **every** `(doll, tier)` that appears in `DormFormationData.unlockType` for a doll the
   account owns: watchers = `(system 1, conditionId)`, `DNGBLDDNGIN = 58`, `BBFIKDDGMFN = [58, dollId]`, `num = {58}`.
3. Test in the dorm and on the Neural Helix.
4. If the poses unlock, trim the emitter to only the counters that matter; if not, record it and move to mirroring
   retail's full counter set verbatim.

## 5. Log

Newest entry last. Every attempt gets an entry, successful or not.

### 5.1 — decoding retail's counters (succeeded)

Wrote `scratch/p153/extract_counters.py`, which pulls every `SC_PlayerCounterSync` / `SC_PlayerStatusCounterSync`
payload out of `retail6.pcap` and decodes it into `counters.json`:

```
raw payloads: 20038=81 20063=50
distinct player counters: 102
distinct status counters: 372
watcher system ids: [(1, 131), (63, 56), (21, 6), (30, 4), (9, 4), (3, 4), (39, 4), (2, 3), (7, 1), (79, 1)]
```

The condition ids (`410171`, `410081`, …) are **not** in the status counter list, so "satisfied" is not expressed by
membership there; it must come from the counter's own values.

### 5.2 — failed attempt, recorded for the future: patching the client table

Stripping the 186 `unlockType` fields from the client's `DormFormationData.bytes` produced a **black screen** on
entering the dorm. The client evidently indexes that table rather than only parsing it, so a record-by-record rebuild
is not a valid edit. Restored from `DormFormationData.bytes.orig-backup`, md5 verified
(`29f6ebfe8e90d0d466112460cac52641`). Not to be retried without a writer that preserves the file's indexing.

### 5.3 — the client never *asks* for counters (finding)

First implementation was attached to `PlayerCounterHandler.HandlePlayerCounterSync`, which only runs when the client
sends `CS_PlayerCounterSync`. It never does: a full login+dorm session produced **zero** requests, and therefore zero
replies — verified by `grep -c 'MsgCsPlayerCounterSync'` on the server log (1 hit, and that hit is the handler-registry
mapping line, not a request).

That matches the retail capture: retail's **server pushes** `SC_PlayerCounterSync` 81 times a session. So the counters
have to be pushed by us at login, not answered on demand.

### 5.4 — implementation (built, awaiting in-game test)

**Proto gap closed.** `PlayerCounter.Params` was declared empty in `GF2_deobfuscated.proto`, which made retail's
`counter.Params.value` (34 for Groza, 60 for Nemesis, 1 for Krolik) unreachable from our code. Added `int32 value = 2;`
and confirmed the build regenerates `tcp/GF2Deobfuscated.cs` with `ValueFieldNumber = 2` / `public int Value`.

**Shared emitter.** New `ElmoSimulator.GameServer/Services/DollConditionCounters.cs`:

- `ConditionsByDoll(ITableService)` walks the client's own `DormFormationData`, takes each row's `unlockType`
  (field 14, singular `uint`) and its doll id (field 3, `ALGACOIICPI`), and keeps the pairs where the id decomposes to
  `4<dollId><tier>` with a matching doll. Nothing is computed that the client would not itself ask about.
- `Append(reply, guns, tables)` emits, per owned doll and condition, a `PlayerCounter` with
  watcher `(system 1, conditionId, focused, gb=conditionId)`, `Params.Value = 58`, `DNGBLDDNGIN = 58`,
  `BBFIKDDGMFN = [58, dollId]`, ids starting at `900000` so they cannot collide with the captured static block.

**Call sites.** `PlayerCounterHandler` now delegates to the helper for its request path, and `LoginHandler.HandleLogin`
pushes a `SC_PlayerCounterSync` containing the condition counters after `SC_MomentFetch`.

**Build:** `dotnet build ElmoSimulator.sln` → 0 errors. Server up, 2 listeners, 0 errors.

### 5.5 — first push of synthetic condition counters (failed)

Built `DollConditionCounters` and pushed it from `HandleLogin`. Verified on the wire — the log shows the push with
**10 condition counters**, correctly shaped and including Groza's:

```
id=900004 (sCounterSystemAchievement:410171) value={'value': 58} target=58 packed=[58, 1017]
id=900005 (sCounterSystemAchievement:410172) value={'value': 58} target=58 packed=[58, 1017]
```

**Result: poses still locked.** So arriving at the client with the right shape is not sufficient.

### 5.6 — retail-exact ids and values (failed)

Retail's counter ids are not derived from the doll — Groza's is `4`, Nemesis's is `1`, Krolik's is `23` — and
`Params.value` differs per doll (`34`, `60`, `1`). Hypothesised that the client matches on the counter id and/or the
value, so the three known dolls were reproduced verbatim (retail's id, retail's value, one counter watching both of
the doll's conditions) while unknown dolls kept the synthetic form.

**Result: poses still locked** for all three mirrored dolls.

### 5.7 — conclusion on counters: not the pose gate

Two well-formed attempts fail, including a byte-faithful copy of retail's own counter for Groza. The counter system is
therefore **not** what the dorm pose list reads, and this line of work is closed. The `SC_PlayerCounterSync` gap
(81 vs 2 per session) is still a real difference from retail and worth filling for other reasons, but it does not
explain the poses.

That was P231's open question at the time. **It is answered now:** the pose gate was `SC_CountSection`
Achievement → rewards, closed in P373 (`docs/dorm.md` §5) — every pose renders unlocked on a level-1 account, and no
capture of the panel was needed. Nothing in this document is still pending.

### 5.8 — the `IsAllTalentUnlock` hack is removed

Every doll had `IsAllTalentUnlock = true`, which is what made the Neural Helix render its node tree at all (P225) — and
it also left every doll with its Common Keys available, regardless of progression. At the account owner's request this
is reverted: `IsAllTalentUnlock = false` on all dolls. The Helix tree is hidden again until the real unlock condition
is modelled. Recorded here so the trade-off is explicit: a readable Helix with false state, or an honest empty one.

> **Correction (2026-11-01, audit P238/P364).** The last sentence is obsolete. **P238 found the real unlock condition**:
> the client evaluates a node's `UnlockCondition` against the `SC_CountSection` **achievement rewards map**
> (`PlayerCounterHandler` section 6, filled from `DollConditionCounters`). With that map populated the tree renders and
> activates with `IsAllTalentUnlock = false` — verified in game, and re-confirmed by P249 (activation survives a relog via
> `Gun.DKKBDFJPOOA`, field 51). The counter *values* remain eliminated as the pose gate (§5.7 stands); the achievement *map*
> is a different structure in the same message.

> **Second correction (2026-11-01, audit P366).** `IsAllTalentUnlock` is **not** a global switch to keep false. Retail
> sends it `true` on exactly the dolls whose Helix tree is complete (1048 14/14, 1069 13/13) and on none of the partial
> ones, and it is the field that paints a **claimed key node**. `TalentKeyClaims` now sets it when the spine completes
> (together with the Common Key node and `f44`) and clears it otherwise, so a doll reads `IsAllTalentUnlock = true` only
> when nothing is left to unlock. Setting it early — P225 — is what unlocked Common Keys for everyone.

### 5.9 — the two unearned "Fixed Keys" (my doing, reverted)

The Key screen showed Groza holding two **Fixed Keys** she never earned. Cause, established by elimination:

- `Items` holds no key rows at all (`select "Type", count(*) from "Items"` → a single `Type 3` group, 23 stacks of
  currency/material only);
- every doll's `PublicTalentSkillItems` / `PublicTalentSkillItemsUid` / `PrivateTalentSkillItems` were `{0,0,0}` and
  `IsGetPublicTalentSkillItem = false`;
- the server log for the Key screen confirms we send nothing: `PublicTalentSkillItems: uid 1 -> 0 item(s) across
  0 doll(s)`, `MsgScPublicTalentSkillItems: { }`.

What was left was the **talent tree**: `Guns.TalentTree` held `{"1005001001": 1}` for Groza — a node activated through
the `HandleGunTalentLvUp` implementation from P228, which activates whatever node the client asks for with no key cost
and no requirement check. The client renders the fixed keys from that activated state, so they were a side effect of
my helix work rather than anything the account earned, and they cannot be "used up" because no server-side key
inventory exists to spend.

**Reverted:** `TalentTree = {}`, `GunTalentConsume = {}`, `IsGetPublicTalentSkillItem = false` and
`IsAllTalentUnlock = false` on all five dolls.

**Consequence worth stating:** `HandleGunTalentLvUp` is still implemented and still does not validate that the player
holds the key or meets the requirement. Any node the client offers can be activated. That is a missing-rule problem,
not a data problem, and it is the reason unearned keys can appear at all — a proper implementation has to consume the
key item and refuse nodes whose condition is unmet — the condition side is now settled (P373's `SC_CountSection`
achievement map), so the remaining gap is only the **key-ownership** rule.

> **Correction (2026-11-01, audit P228/P238/P364).** This paragraph describes the state **before** the validation landed.
> `HandleGunTalentLvUp` now checks, in order: the node exists in `SquadTalentGroupData`; it belongs to the doll's own tree
> (`SquadTalentTreeId` → `SquadTalentTreeData`); it is not already active; and its `Cost` is affordable — charging it and
> answering on every refusal path (silence is a hang on this client). The **key-ownership** rule is still not enforced: a
> node whose prerequisites are satisfied by the achievement map can be bought without holding a Fixed Key item, because node
> costs are materials, not keys. That residual gap is what "unearned keys can appear" means today.
