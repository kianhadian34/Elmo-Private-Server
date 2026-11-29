# `tools/` — tracked tooling for ElmoSimulator

**Status:** structure established 2026-10-29 (Phase 264). **Six of seven tools are built and verified** —
`capture` (P267), `gf2cap` (P271), `ntrtables` (P279), `ntrlog` (P280), `coverage` (P281), `replay` (P282).
`framing` is spec-deprioritised: its target closed in P271.

Everything in this folder is **tracked by git** — that is the point of it. Before this folder existed the
project had 55 Python scripts in the Hermes scratch directory (which is pruned after 24h idle) and the
capture decoder existed in six successive generations (`gf2cap` → `decode_capture` → `final_decode` →
`decode_retail`/`decode3`/`decode4` → `decode_xor` → `resync`/`anchored_decode`). Each generation was
written because the previous one lived in a path that had already been deleted, and the audit document
still cites those dead paths (`scratch/pNNN/...`) as if they resolve.

The rule this folder enforces: **a tool that is not here does not exist**, and a tool that is here has a
page in [`docs/tools/`](../docs/tools/README.md) describing what it is for, what it refuses to do, and
which documented failure it ends.

---

## Layout

| Path | What |
|---|---|
| [`captures/`](captures/README.md) | The fixture captures and the golden payloads every tool self-tests against |
| [`capture/`](capture/README.md) | **Tool 1** — capture preflight/postflight: arm a session, refuse a worthless one |
| [`gf2cap/`](gf2cap/README.md) | **Tool 2** — lossless capture decoder with a coverage verdict |
| [`framing/`](framing/README.md) | **Tool 3** — framing hypothesis sweep for streams that do not decode |
| [`ntrtables/`](ntrtables/README.md) | **Tool 5** — `.bytes` reader/writer: inspect, diff, equal-width patch, never rebuild |
| [`ntrlog/`](ntrlog/README.md) | **Tool 4** — client/server log triage: fingerprint the install, group failures by signature, list unanswered `CS_*` |
| [`coverage/`](coverage/README.md) | **Tool 6** — protocol coverage: computed enum numbering, routed vs implemented, unmatched names |
| [`replay/`](replay/README.md) | **Tool 7** — replay a captured request against the emulator and diff the reply against retail |
| `ClientInspect/`, `X64Scan/`, `ClientIL/`, `IlProbe/`, `IlInjector/` | Pre-existing client-analysis/injection projects, now tracked for the first time (they were masked by the upstream `tools/` ignore rule) |

Build output under this tree is **not** tracked: `.gitignore` excludes `tools/**/target/`, `tools/**/*.rlib`,
`tools/**/*.rmeta`, and the global rules already exclude `[Bb]in/` and `[Oo]bj/`.

## Tool index

| # | Tool | Folder | Status | Ends this failure class |
|---|---|---|---|---|
| 1 | capture preflight/postflight | `tools/capture/` | **verified** (29/29; live capture P267, hardened P268) | captures that were never valid: wrong port, wrong component, truncation, 443-only, loopback invisible, duplicate frames |
| 2 | lossless decoder + coverage verdict | `tools/gf2cap/` | **verified** (11/11 fixtures, P271) | decoders that return plausible-but-wrong output, and lose everything after the first hole |
| 3 | framing sweep | `tools/framing/` | **spec — deprioritised** | was aimed at `steam9`'s 344 KB stream; gf2cap now decodes it at 100 % (P271), so the hypothesis it tests is unsupported |
| 4 | log triage (client + server) | `tools/ntrlog/` | **verified** (15/15, live logs P280) | "the client hangs": unanswered `CS_*` requests, retry storms, wrong-install `Player.log` |
| 5 | table inspector/patcher | `tools/ntrtables/` | **verified** (13/13, live table P279) | repeated-field collapse, packed varints, off-by-one length-delimited slices, unsafe table rebuilds |
| 6 | message coverage report | `tools/coverage/` | **verified** (24/24, P281) | diffing handlers against the wrong enum; ids renumbered by implicit C# auto-increment |
| 7 | request replay + reply diff | `tools/replay/` | **verified** (27/27, 30/30 live; P282) | reply shapes guessed and validated by asking a human to click something |
| 8 | scripted client driving | `tools/gamedrv/` | **in use** (P519–P520) | UI tests that cost minutes per action through the vision loop; blind click sequences that cascade; verification that depends on a vision model |

Backlog rows get their folder when work starts, not before. Their specs live in
[`docs/tools/README.md`](../docs/tools/README.md#backlog-scoped).

## Conventions every tool here follows

1. **One folder, one tool.** The folder holds the code and a `README.md` that is a pointer, not the document.
2. **The document lives in `docs/tools/<name>.md`** and follows the fixed skeleton in
   [`docs/tools/README.md`](../docs/tools/README.md): status → why it exists → interface → invariants →
   design decisions → test plan → open questions → links.
3. **A known-answer test against `tools/captures/` is mandatory.** A tool that cannot be shown to reproduce a
   documented result on a fixture does not get used on new data.
4. **Read-only by default.** Anything that writes takes an explicit flag (`--apply`) and prints what it will do
   first. Nothing writes into the client install.
5. **Python 3, standard library only** unless a dependency is argued for in the tool's document. The host
   `python` is 3.14.7; `python3` does not exist here.
6. **Exit codes are meaningful**: `0` success, `1` usable-but-degraded, `2` refused / not usable as evidence.
   The suite is built to be called from a script and to *stop* an investigation rather than feed it bad data.
