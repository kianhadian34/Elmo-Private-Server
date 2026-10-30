# `ntrlog` — client and server log triage

## 1. Status

**verified** — 2026-10-29, audit Phase 280. Code: [`tools/ntrlog/ntrlog.py`](../../tools/ntrlog/ntrlog.py).
Self-test: **21/21 on a fresh clone** (committed log fixtures), **24/24** with `NTRLOG_PLAYER` set for the live
checks; exit 0 in both cases.
Verified in the folder's sense: it ran on real logs whose results were then confirmed by hand (see §6).

## 2. Why it exists

Every hard failure in this project was diagnosed by reading a log by eye, and two of those readings were
wrong. The concrete incidents:

| Phase | Symptom | Cost | Root cause the tool ends |
|---|---|---|---|
| P245 | `ArgumentOutOfRangeException: Parameter name: index` read as *caused by* the granted doll | a wrong causal claim in the audit, corrected in P280 | the same signature also fires on a starter account without her — `exceptions` groups it and `diff` shows it is not new |
| P280 | `Player.log` at 10:13 contained **only** Steam paths, while the server had just accepted our client | nearly analysed the wrong install | `fingerprint` reports the install root, gate version and channel, and flags mixed writers |
| P205 | `CS_StageInto` retried 235× | hours | `server` lists the storm in one line |
| P262 | hangs on 11189/11191/11187 (silent returns) | a session | `server` pairs `CS_*` → `SC_*` by name and lists what was never answered |
| P164 | the client's own traces are the only symbol map | — | signatures keep obfuscated frame names, which is what makes them searchable |

Two GF2 installs share one `%LOCALAPPDATA%Low/SunBorn/EXILIUM/Player.log`. Unity writes whichever ran
last, so **an unattributed log is the normal state, not an edge case**. Measured on this host: the file held
176 Steam paths at 10:13; launching our standalone client at 10:22 replaced it with `F:` paths and zero
Steam ones.

## 3. Interface

```text
ntrlog fingerprint <Player.log> [--json] [--force]
ntrlog exceptions  <Player.log> [--kind exception|error|warning|all] [--top N] [--show N] [--min-count N]
ntrlog diff        <a.log> <b.log> [--top N]
ntrlog server      <server.log> [--top N] [--storm N]
ntrlog verify
```

* `fingerprint` — install root(s), Unity engine version, gate `version`/`game_channel_id`, gate host(s), and a
  publisher classification: `channel 5` → **Darkwinter standalone** (what we emulate), `channel 10001` →
  **Haoplay Steam** (reference only). Warns when a log holds more than one install root or more than one
  version/channel pair — the mixed-writer case — and warns when there is no install path or no gate URL at all
  (truncated log, or the client never got that far).
* `exceptions` — groups blocks by **signature**, not by line. Signature = exception type + up to five
  non-boilerplate frame names + any `Parameter name:` line. Args, `[0x...]` addresses, `<...>` generics and
  ` in <file>` trailers are stripped, so two occurrences of one bug collapse even when the addresses differ.
  Non-exception `LogError`/`LogWarning` blocks get a message-based signature with paths and long numbers
  masked.
* `diff` — signatures only in B (new), only in A (gone), and count changes between them.
* `server` — pairs `CS_*`/`SC_*` **by base name** (`MsgCsLogin` ↔ `MsgScLogin`, `CS_StageInto` ↔
  `SC_StageInto`), then reports: exchanges with more requests than responses, storms (≥ `--storm` requests,
  zero responses) and partial answers.
* `verify` — the fixtures in §6. `NTRLOG_PLAYER` adds live checks.

Exit codes: `0` clean · `1` findings (exceptions present, unanswered requests, drift) · `2` refused
(unreadable/locked file, failed self-test). A script can therefore gate on "did this run introduce failures"
rather than parsing output.

## 4. Invariants

* **Read-only.** No command writes to a log, a client install or the repository.
* **Must not split one bug into many.** Line numbers, `[0x...]` addresses and argument lists never enter a
  signature — they are exactly what differs between two runs of the same failure.
* **Must not merge two bugs.** Exception type and `Parameter name:` are part of the signature, so
  `ArgumentOutOfRangeException: index` and `…: key` stay separate.
* **Must not claim an install it cannot see.** When the path is absent, `fingerprint` says so and exits 2
  rather than guessing from the product name.
* **Must not call an unanswered `CS_*` a bug.** Several are fire-and-forget by design; the tool reports
  *which* requests have no paired response and leaves the judgement to the operator (§7).

## 5. Design decisions

| Decision | Rejected | Why |
|---|---|---|
| Signature from obfuscated frame names | Signature from the exception message | Messages repeat across unrelated bugs (`Null`, `Object reference not set…`); the frame chain is the identity |
| Boilerplate frames dropped from signatures | Keep the whole stack | `Sentry.*`, `UnityEngine.*`, `DG.Tweening.*` appear in every entry and would dominate |
| Console `Version`/`channel` as the install identity | Detect the process name or the window title | The log must answer this offline, for a file someone mailed in |
| Channel id fallback for the publisher | Require the gate host | A hooked client logs the gate URL without a host (measured: `hosts none`, channel 5) |
| Pair `CS`/`SC` by base name | Pair by raw id ± 1 | Ids are not reliably adjacent (`CS_Login` 10001 → `SC_Login` 10002, but other families differ); names survive message renumbering |
| Findings ⇒ exit 1 | Always exit 0 and let the reader decide | The tool must be usable inside a test script (the same reason `gf2cap` exits 2 below 50 % coverage) |

## 6. Test plan

`ntrlog verify` builds fixture text in memory:

| # | Fixture | Expected |
|---|---|---|
| 1 | one `Player.log` with `Discovering subsystems at path F:/Games/GF2 Game/…` | install root found |
| 2 | gate `version=3.0.5400.0.0…game_channel_id=5` | `("3.0.5400.0.0", "5")` |
| 3 | no host in the log | still classified **Darkwinter** by channel |
| 4 | clean single-install log | no warnings |
| 5 | two identical `ArgumentOutOfRangeException` stacks, one with `[0x00012]` | one signature, count 2 |
| 6 | same, different line numbers | still one signature |
| 7 | a `NullReferenceException` block | a separate signature |
| 8 | same log with `haoplay` + `game_channel_id=10001` | classified **Haoplay** |
| 9 | log with two install roots | mixed-writer warning |
| 10 | `CS_Login` + `SC_Login` | paired, balanced |
| 11 | `CS_GunWeaponLvUp` ×3, no `SC_` | storm of 3 with zero responses |
| 12 | `CS_Foo` ×2, `SC_Foo` ×1 | partial answer, 1 unanswered |
| 13 | `logs/player-darkwinter-3.0.5400.log` install root | `F:/Exilium Standalone Global/GF2Exilium/GF2 Game` |
| 14 | same, gate | `("3.0.5400.0.0", "5")` |
| 15 | same | classified **Darkwinter** |
| 16 | same, signatures | `ArgumentOutOfRangeException` + `Parameter name: index` is one group |
| 17 | same | `System.ArgumentException` is a *separate* group |
| 18 | `logs/server-stageinto-silent.log` | `CS_StageInto` 2, `SC_StageInto` 0 |
| 19 | same | `ClientDataUpload` 6 requests, 0 responses |
| 20 | same | `StageRecord` 9 CS vs 4 SC — partial answer |
| 21 | same | `Login` 1 CS / 1 SC — balanced |
| 22–24 | live `Player.log` (`NTRLOG_PLAYER`, optional) | is a GF2 log, is classified, yields ≥ 1 signature |

## 7. Open questions

* **Which `CS_*` ids are legitimately answer-less?** The live log shows `ClientDataUpload` (10415) ×6 with no
  `SC_`, which is almost certainly telemetry. Until a list exists, every run reports a few harmless storms.
  The candidate mechanism is a documented allow-list in this file, keyed by id.
* **`StageInto` with no `SC_`** (`10306` ×2 in `server-p358`) — either the stage handler is silent when it
  refuses, or the response is sent on another exchange. Worth a dedicated probe; the tool can only name it.
* **Server-side timestamps are not used.** Pairing ignores ordering, so a response that arrives one session
  later still counts. Sequence-aware pairing needs the per-session seq numbers, which only some log lines carry.
* **`Player-prev.log` is not chained.** Unity keeps one previous session; nothing merges the two.
* **Crash dumps and `necrashpad` reports** are out of scope — this tool reads text logs only.

## 8. Links

* [`docs/handoff-global-standalone.md`](../handoff-global-standalone.md) — the log paths and the launch loop.
* [`docs/tools/ntrtables.md`](ntrtables.md) — the other verified inspection tool.
* [`docs/audit/06-phases-241-300.md`](../audit/06-phases-241-300.md) — P245 (the misread), P280 (this tool and
  the correction), P205 (retry storm), P262 (silent returns).
