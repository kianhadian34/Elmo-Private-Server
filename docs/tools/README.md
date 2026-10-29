# Tool documentation

One page per tool in [`tools/`](../../tools/README.md). The folder exists so that "what does this tool do, what
does it refuse to do, and which documented failure does it end" is answerable without reading the source — and
so that a later session can find the answer from the main map in one hop.

**Structure:** `tools/<name>/` holds the code and a one-screen `README.md`; `docs/tools/<name>.md` holds the
document. The code folder points here; this folder never points at scratch paths.

## Index

| Tool | Document | Status | Tool folder | Ends |
|---|---|---|---|---|
| Capture preflight/postflight | [`capture.md`](capture.md) | **verified** (29/29, live P267) | [`tools/capture/`](../../tools/capture/README.md) | worthless captures: wrong port/component, truncation, 443-only, loopback invisible, duplicate frames |
| Capture decoder | [`gf2cap.md`](gf2cap.md) | **verified** (11/11, P271) | [`tools/gf2cap/`](../../tools/gf2cap/README.md) | plausible-but-wrong decodes; dropping every message ≥256 B; losing everything after the first hole |
| Framing sweep | [`framing.md`](framing.md) | **spec — deprioritised** | [`tools/framing/`](../../tools/framing/README.md) | was for `steam9`'s gap; that gap closed in P271, leaving no stream this tool is needed for |
| Capture fixtures | [`captures.md`](captures.md) | **established** | [`tools/captures/`](../../tools/captures/README.md) | captures lost to scratch pruning; "which capture proves X" |
| Log triage | *not written* | backlog | — | unanswered `CS_*` hangs, retry storms, wrong-install `Player.log` |
| Table inspector/patcher | *not written* | backlog | — | repeated-field collapse, packed varints, unsafe table rebuilds |
| Message coverage | *not written* | backlog | — | handler coverage measured against the wrong enum |

## Status vocabulary

| Status | Means |
|---|---|
| **spec** | documented and agreed; not written yet. Nothing may cite it as evidence. |
| **implemented** | code exists in `tools/`, self-test passes against the fixtures |
| **verified** | implemented **and** used on new data whose result was confirmed independently (in game, against a capture, or against the DB) |
| *backlog* | named and scoped, not designed |

## The fixed skeleton

Every tool document has these eight sections, in this order. Deviating makes later search harder than the
tool's absence would.

1. **Status** — one line, plus the date and the audit phase.
2. **Why it exists** — the failure class, with a table of the concrete incidents (phase, symptom, cost).
3. **Interface** — commands, inputs, outputs, exit codes.
4. **Invariants** — what it must never do. Written as "must not", not "should try to avoid".
5. **Design decisions** — and the alternatives that were rejected, with the reason. This is where the tool's
   hard-won knowledge lives.
6. **Test plan** — the fixture and the known answer for each assertion.
7. **Open questions** — including anything the tool cannot settle.
8. **Links** — related documents, and the phase that introduced it.

## Adding a tool

1. `tools/<name>/` + a `README.md` pointer + the code.
2. `docs/tools/<name>.md` in the skeleton above.
3. A row in the index above **and** in [`tools/README.md`](../../tools/README.md#tool-index).
4. An entry in the map: [`docs/README.md`](../README.md#tools) — that table is how later sessions find this.
5. An audit phase entry (`docs/audit/06-phases-241-300.md`) and a line in
   [`docs/handoff-global-standalone.md`](../handoff-global-standalone.md), per the project's three-place rule.

## Backlog, scoped

These are named so a later session does not re-invent them. Each becomes a real page when work starts.

| Tool | Would do | Evidence it answers |
|---|---|---|
| `ntrlog` | `Player.log`: fingerprint which install wrote it (two `GF2_Exilium` processes are normal), group exceptions by stack signature, diff two logs. `server.log`: pair `CS_*` → `SC_*` and list unanswered requests | P164 (the client's own traces are the only symbol map), P205 (`CS_StageInto` retried 235×), P262 (silent-return hangs on 11189/11191/11187) |
| `ntrtables` | `.bytes` reader/writer that keeps repeated fields, unpacks packed varints, distinguishes string vs varint; schema-drift diff between builds; in-place patch with width/row-count/size assertions; refuses to rebuild a table | the two confirmed wrong conclusions from `dict(fields(row))` collapse; `f30` is a string; `DormFormationData` rebuild black-screened the dorm |
| `coverage` | diff the generated 2,291-entry proto enum against `MsgId.cs` (182) and against which ids our handlers answer | "diff against the generated enum, never `MsgId.cs`" |
