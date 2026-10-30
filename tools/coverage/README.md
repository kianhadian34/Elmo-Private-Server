# `tools/coverage/` — how much of the client's protocol do we answer?

**Status: verified (P281).** 22/22 self-test checks, including five enum ids proven against captured traffic
(`MsgCsLogin` 10001, `MsgScLogin` 10002, `MsgCsSync` 10105, `MsgScSync` 10106, `MsgCsStageInto` 10306).
Document: [`docs/tools/coverage.md`](../../docs/tools/coverage.md).

```text
python tools/coverage/coverage.py sources                  # which file feeds which list, and how big
python tools/coverage/coverage.py report [--verbose]       # coverage % + per-family breakdown
python tools/coverage/coverage.py missing [--family 11] [--limit N]   # routed but not implemented
python tools/coverage/coverage.py gaps [--limit N]         # names present in one list but not another
python tools/coverage/coverage.py verify
```

Exit: `0` no gaps · `1` gaps found · `2` refused / fixture missing.

It computes the `MsgId` numbering the way C# does — explicit `= N` sets the counter, bare members
auto-increment — because **only 182 of 2,294 members carry an explicit number**. That is why ids in this
project can shift silently when someone inserts a member, and why "the enum says 10001" is only true as long
as nobody edits above it.

Current measurement: **960 requests routed, 192 implemented (20.0 %)**, 133 enum members that name no proto
message, 1 proto message with no route (`CS_BattlepassGetUniqueQuestReward`).
