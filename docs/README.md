# Documentation map

Start here. Every document in this folder, what question it answers, and when to read it.

## Build identity — read this before trusting any version number

Three different clients exist, from two different publishers. Conflating them has already cost us
time and produced wrong conclusions in this documentation:

| Name | What it is | Version | Path | Role |
|---|---|---|---|---|
| **Darkwinter** | the build we **emulate** | `3.0.5400.15024.28917.3300` (was `2.7.4330`) — patcher and login migrated, server tables still 2.7 | `F:\Exilium Standalone Global\GF2Exilium\GF2 Game` | the target — all compatibility work is against this |
| **Haoplay** | Steam retail | `3.0.5388.15024.28917.3300` (was `2.0.3936` when our captures were made) — 12 builds behind Darkwinter, same `3.0` protocol generation | `C:\Personal Programs\Steam\steamapps\common\EXILIUM` | reference only, for protocol captures |
| **CN** | Chinese client | `4.0.5136` | `F:\EXILIUM CN\GF2Exilium\GF2 Game` | explicitly out of scope |

Consequences:

* A version string in an older phase log is **not** the version we emulate. Phases written before
  this table existed sometimes say "Global 2.0.3936" as if it were our client — that is Haoplay.
* Captures are labelled by publisher in the newer documents and by capture name in the older ones
  (`steam6`, `steam7`, `steam9` are all Haoplay `2.0.3936`).
* **Login on 3.0 is verified** (P241); the server's table set, and every subsystem's behaviour, is still
  2.7-era and unverified on the new client. Launch with `scripts/run-server-global-3.0.cmd`.
* **Both retailers have moved to `3.0`.** Our reference captures are `2.0`, and our emulated target *was*
  `2.7` — so every message id and payload shape derived from those captures must be re-verified against `3.0`
  before being trusted. Nothing in the 2.0 or 2.7 findings is proven for 3.0 yet.

## Start here, by question

| If you want to… | Read |
|---|---|
| run the server and client, or see what currently works | [`handoff-global-standalone.md`](handoff-global-standalone.md) |
| **take the server to a newly patched client** | [`client-migration.md`](client-migration.md) — ordered playbook (2.7 → 3.0) |
| know which dolls are released vs shipped-but-future | [`doll-release-order.md`](doll-release-order.md) |
| know the current state of the Neural Helix, including what is broken | [`neural-helix.md`](neural-helix.md) |
| understand the counter/condition plumbing the whole client hangs off | [`player-counters.md`](player-counters.md) |
| work on doll levels, expansion, class and talent costs | [`doll-levelling.md`](doll-levelling.md) |
| capture retail traffic (`pktmon`) and decode it | [`how-to-capture.md`](how-to-capture.md) |
| understand the transport encryption | [`gf2_encryption_logic.md`](gf2_encryption_logic.md) |
| find out what was tried in an earlier phase, and why it failed | [`audit/README.md`](audit/README.md) — the phase index |

## The audit archive

`docs/global-compatibility-audit.md` is now a stub. The history lives in [`audit/`](audit/README.md),
split by era and indexed per chapter:

| File | Phases | Chapters |
|---|---|---:|
| [`audit/00-preface.md`](audit/00-preface.md) | — | original preamble, evidence conventions |
| [`audit/01-phases-002-049.md`](audit/01-phases-002-049.md) | 2–49 | 49 |
| [`audit/02-phases-050-099.md`](audit/02-phases-050-099.md) | 50–99 | 32 |
| [`audit/03-phases-100-149.md`](audit/03-phases-100-149.md) | 100–149 | 42 |
| [`audit/04-phases-150-199.md`](audit/04-phases-150-199.md) | 150–176 | 23 |
| [`audit/05-phases-200-240.md`](audit/05-phases-200-240.md) | 205–240 | 24 |

The split was verified lossless — 15,855 non-blank lines, 0 missing, 0 extra, original order preserved.
Phase numbers have gaps (74 numbers were never used); those phases were never written.

**When appending a new phase:** write it in `audit/05-phases-200-240.md` (or a new era file once this
one passes ~250) and add the chapter to `audit/README.md`. Do not append to the stub.

## Capture notes

| File | Contents | Build provenance |
|---|---|---|
| [`login-lobby-packet-order.md`](login-lobby-packet-order.md) | login → lobby ordering | not recorded (2026-10-20) |
| [`beginner-acc-login-lobby-packet-order.md`](beginner-acc-login-lobby-packet-order.md) | same flow on a beginner account | not recorded — **despite its title, it is not a copy of the file above** (2% line overlap) |
| [`instant-dorm-lobby-packet-order.md`](instant-dorm-lobby-packet-order.md) | 3D dorm lobby entry | not recorded |
| [`instant-gacha-packet-order.md`](instant-gacha-packet-order.md) | gacha request/response bundle | not recorded |

These four predate the Haoplay/Darkwinter distinction, state no build, and **the build is not recoverable**
from the files themselves. They are therefore marked *provenance unknown* in their own headers: nothing in
them should be trusted until re-derived from a fresh capture. Where a message id from these notes has been
used in the code, it has since been confirmed against live traffic — but the notes themselves carry no
guarantee.

## Conventions used across these documents

**Evidence grading.** The audit tags every claim:

- **[VERIFIED-REPO]** — observed in this repository, with a file path.
- **[VERIFIED-EXTERNAL]** — observed via a live probe or capture; re-verify before relying on it.
- **[INFERRED]** — a conclusion from the above, not directly observed.
- **[UNKNOWN]** — not determinable with current evidence.

**Execution honesty.** When a document says a build compiled or a test passed, it must say whether it
was actually run. "Implemented but not executed" is a valid and expected statement here.

**Numbers over adjectives.** No claim about game behaviour is accepted without either a capture, a
table row, or an in-game observation with the screen it came from.
