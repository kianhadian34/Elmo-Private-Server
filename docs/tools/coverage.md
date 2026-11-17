# `coverage` — protocol coverage against the client's enum

## 1. Status

**verified** — 2026-10-29, audit Phase 281. Code: [`tools/coverage/coverage.py`](../../tools/coverage/coverage.py).
Self-test: **24/24** (`coverage verify`, exit 0) — five of them live ids already proven against captured
traffic, and it passes identically with and without the generated `.proto` present.

## 2. Why it exists

Coverage in this project was measured against `MsgId.cs`, the enum the server dispatches on. That is circular:
the enum only contains messages somebody already named, so "everything in the enum has an id" is true by
construction and says nothing about what the client can send.

The backlog item called for diffing against the generated enum "never `MsgId.cs`". Doing that measured
something different from what everyone assumed:

| Assumption | Measurement |
|---|---|
| "`MsgId.cs` has 182 entries" | **2,294 members**, of which only **182 carry an explicit number** |
| "we know which messages exist" | the client's proto defines **961 `CS_`** and **1,198 `SC_`** messages |
| "we route what we know" | the generated TCP layer routes **960** requests (99.9 % of `CS_`) |
| "we implement what we route" | **192** are overridden by our handlers — **20.0 %** |

The 182/2,294 split is the dangerous one: ids are C# auto-increment, so inserting a member renumbers every
member after it. `MsgCsLogin = 10001` is only true while nobody edits above line 8.

## 3. Interface

```text
coverage sources                 # the three lists, their files and sizes
coverage report [--verbose]      # coverage headline + per-family (id // 1000) breakdown
coverage missing [--family N] [--limit N]   # routed but not implemented, with id, method, file
coverage gaps [--limit N]        # enum-without-proto, proto-without-enum, routed-without-proto
coverage index                   # regenerate proto-messages.txt + routing.txt from the generated sources
coverage verify
```

The four inputs, in dependency order:

| List | File | What it is |
|---|---|---|
| enum | `ElmoSimulator.Common/Protocol/MsgId.cs` | 2,294 members; numbering computed, not assumed |
| proto | `ElmoSimulator.Common.Proto/protos/GF2_deobfuscated.proto`, else `tools/coverage/proto-messages.txt` | 3,677 messages; `CS_`/`SC_` prefixes are the addressable ones. **The `.proto` is gitignored** (generated from the client), so the committed index is what a fresh clone reads |
| routing | `ElmoSimulator.Common.Proto/tcp/GF2DeobfuscatedTcp.cs`, else `tools/coverage/routing.txt` | one `[PacketHandler(MsgId.X)]` per RPC on a virtual `Handle*` method; the `tcp/` folder is gitignored, so the committed index carries 960 `<MsgId> <HandleXxx>` pairs |
| implementation | `ElmoSimulator.GameServer/Handlers/*.cs` | which `Handle*` methods are actually `override`n |

Exit `0` no gaps · `1` gaps found · `2` refused (missing file, or the enum is not where it should be).

## 4. Invariants

* **Must compute numbering, never trust a literal.** Explicit `= N` resets the counter; bare members are N+1.
* **Must strip comments before numbering.** A commented-out member would otherwise shift every id after it —
  this is the exact class of silent error the tool exists to catch, so the parser is tested with a
  commented-out member present.
* **Must not call a routed-but-unimplemented message a bug.** The generated layer routes all 960; a stub that
  returns nothing is still a route. `missing` reports the gap, the reader judges.
* **Must not modify source.** Read-only: no regeneration, no rewriting of `MsgId.cs`.
* **Must name its evidence.** `sources` prints each path and count so a report can be reproduced by hand.

## 5. Design decisions

| Decision | Rejected | Why |
|---|---|---|
| Parse `MsgId.cs` as text | Reflect over the built assembly | The tool must work on a checkout without a build, and the text is the source of truth for numbering |
| Compute implicit numbering | Require explicit ids | That is what the file does today; requiring explicit ids would be a code change, not a measurement |
| Join on name (`MsgCsLogin` ↔ `CS_Login`) | Join on numeric id | The proto carries no ids at all (measured: zero `msg_id` occurrences), so name is the only join key |
| Separate *routed* from *implemented* | One "handled" set | The generated layer routes everything; only overrides do work. Collapsing them hides a 768-request gap |
| Report by `id // 1000` family | Report a flat list | The families are real: 10xxx is session/login, 11xxx is guns/weapons/helix, 21xxx–23xxx is guild/control-fight |

## 6. Test plan

`coverage verify` builds its fixtures in place (a temp enum, a temp tcp layer, a temp handlers folder) and
removes them afterwards:

| # | Fixture | Expected |
|---|---|---|
| 1 | `MsgCsLogin = 10001` then bare `MsgScLogin` | 10002 |
| 2 | `MsgCsSync = 10105` then bare `MsgScSync` | 10106 |
| 3 | bare member after that | 10107 |
| 4 | a commented-out member between them | 7 members, name absent, ids unchanged |
| 5 | explicit count | 4 |
| 6 | `MsgCsLogin`/`MsgScSync`/`MsgNone` → proto name | `CS_Login`, `SC_Sync`, `None` |
| 7 | attribute followed by a method | pairs with `HandleLogin` |
| 8 | attribute with only a request id | reply is `None` |
| 9 | handler folder with one `override` | discovered |
| 10 | tcp fixture with two attributes | two entries |
| 11 | overridden method | `implemented = True` |
| 12 | non-overridden method | `implemented = False` |
| 13 | entry for the overridden method | names `DemoHandler.cs` |
| 14 | repo: `MsgCsLogin` | 10001 |
| 15 | repo: `MsgScLogin` | 10002 |
| 16 | repo: `MsgCsSync` | 10105 |
| 17 | repo: `MsgScSync` | 10106 |
| 18 | repo: `MsgCsStageInto` | 10306 |
| 19 | repo: enum size | 2,294 members |
| 20 | repo: explicit numbers | 182 |
| 21 | repo: routing map | non-empty |
| 22 | repo: implemented handlers | > 0 |
| 23 | committed `routing.txt` | 960 routed requests |
| 24 | committed `proto-messages.txt` | 3,677 names |

## 7. Open questions

* **133 enum members name no proto message** (`MsgCsAchievement`, `MsgCsClientChooseGun`, the room family
  `20201`–`20215`, …). Either they are names we invented for ids we observed, or the client renamed them in
  `3.0`. Both matter: if they are invented, those ids are held by dead entries that also *shift* real ids.
  `coverage gaps` lists them; a decision per family is outstanding.
* **`CS_BattlepassGetUniqueQuestReward` is the only unrouted `CS_` message.** One attribute would close the
  routing gap; the reply shape is unknown.
* **Reply ids are never set.** All 960 attributes pass only the request, so `RespMsgId` is `MsgNone`
  everywhere and the map cannot tell what a handler answers. Either the generator should fill it or the
  registry should not pretend.
* **Per-family share is not per-difficulty.** 20 % overall hides 30 % in 11xxx (guns/helix) and 3 % in 20xxx.
* **Both indexes must be regenerated when the client moves.** `coverage index` derives them; nothing detects that a
  newer client has new messages until someone runs it, and a stale index overstates coverage quietly.
* **No drift check against a previous build.** A `--baseline` snapshot would have caught the `182 explicit`
  reality years earlier; not implemented.

## 8. Links

* [`docs/handoff-global-standalone.md`](../handoff-global-standalone.md) — current feature state.
* [`docs/tools/ntrlog.md`](ntrlog.md) — which requests the *server* leaves unanswered at runtime; this tool
  answers the static version of the same question.
* [`docs/audit/06-phases-241-332.md`](../audit/06-phases-241-332.md) — P281.

## Two numbers, and only one of them matters for planning

`report` prints coverage against **960 routed ids**, but 802 of those have never been requested by the client.
Quote that number for "how much protocol exists", never for "how much of the game works".

For planning, weight by traffic (P299):

```bash
python tools/coverage/coverage.py missing --limit 2000        # candidates
grep -ho "MsgCs[A-Za-z0-9_]*" scratch/*/server-p*.log | sort -u # names the client really sends
```

Then keep only the ids whose `Handle<Name>` is absent from `ElmoSimulator.GameServer/Handlers/*.cs`. Two traps:

- **Join on `Handle<Name>`.** The override map is keyed by method name; `"StageRecord" in overrides` is false for
  a message that is in fact implemented.
- **Exclude the `Mapped MsgCs…` startup dump.** It mentions every registered route once per session and will make
  unrequested ids look like demand.
