# Documentation map

Start here. Every document in this folder, what question it answers, and when to read it.

## Build identity — read this before trusting any version number

Three different clients exist, from two different publishers. Conflating them has already cost us
time and produced wrong conclusions in this documentation:

| Name | What it is | Version | Path | Role |
|---|---|---|---|---|
| **Darkwinter** | the build we **emulate** | `3.0.5400.15383.29578.3378` (was `3.0.5400.15024.28917.3300`, and `2.7.4330` before that) — patcher, login and the server's root table set re-staged and **byte-identical (1,565 root + 439 `us/`, re-checked 2026-11-19 at P502)**; subsystem behaviour has since been **re-verified on this client** across combat/deployment, the Dispatch Room buff, keys, affinity, the Refitting Room and the Remoulding Pattern (P380–P501) | `F:\Exilium Standalone Global\GF2Exilium\GF2 Game` | the target — all compatibility work is against this |
| **Haoplay** | launcher (PCLauncher) / Steam retail | `3.0.5388` — 12 builds behind Darkwinter, same `3.0` protocol generation; the launcher-delivered client holds the **same table set `1229935`** as Darkwinter, region `intl`, resource bucket `30356` (`f_r_ab_v = 3.0.5388.15706.30356`). Earlier captures were `2.0.3936` | `F:\haoplay\GF2Exilium\GF2 Game` | supported by the installer (0.1.21+); reference for protocol captures |
| **CN** | Chinese client | `4.0.5136` | `F:\EXILIUM CN\GF2Exilium\GF2 Game` | explicitly out of scope |

Consequences:

* A version string in an older phase log is **not** the version we emulate. Phases written before
  this table existed sometimes say "Global 2.0.3936" as if it were our client — that is Haoplay.
* Captures are labelled by publisher in the newer documents and by capture name in the older ones
  (`steam6`, `steam7`, `steam9` are all Haoplay `2.0.3936`).
* **Login on 3.0 is verified** (P241) and the server's root table set is **byte-identical to the client's**
  (1,572 files, md5, re-checked 2026-10-29). Behaviour has since been re-verified **on this client** for the battle
  path (stat formula 33/33, camp record, keys, attachments, weapons), the Remoulding Pattern and the Refitting Room's
  panels — see [`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md). The dorm, gacha and Target Study
  were verified on their own pages; anything *not* listed there is still 2.7-era. Launch with
  `scripts/run-server-global-3.0.cmd`.
* **Both retailers are on `3.0`, and 3.0 is what this project runs.** The Global 3.0.5400 client has been the target
  since P380 and behaviour has been re-verified on it across the login/lobby, combat/deployment, refitting room, gacha
  and installer (P380–P561). The 2.0 captures remain as history only — each document says what is verified on 3.0 and
  what is not.

## Start here, by question

| If you want to… | Read |
|---|---|
| **ship, rebuild or install the packaged release (wizard, panel, installer, uninstall)** | **[`handoff-release.md`](handoff-release.md) — current state of 0.1.24: build/run commands, architecture in one screen, what was verified, what is open, and the traps that already cost time** |
| run the server and client | [`handoff-global-standalone.md`](handoff-global-standalone.md) — the chronological phase log: startup, the launcher/watchdog, and the full history. It is **history, not current state** — each entry is true as of its phase |
| **work on Combat and deployment — stage messages, the camp unit, battle stats** | **[`handoff-combat-and-deployment.md`](handoff-combat-and-deployment.md) — read this first: one page, the verified stat formula, the code map, the open items in order, and the traps.** Then [`Combat-and-deployment.md`](Combat-and-deployment.md) for the message loop, the 3.0 camp record field by field, and the deployment screen's client-side rules |
| **work on the Refitting Room — dolls, weapons, attachments, keys, the Pattern Remoulder** | [`refitting-room.md`](refitting-room.md) — the panel-by-panel inventory: what is implemented, what is only canned, which message ids are missing (they hang the client), and **§1.1: why the doll rail goes blank** (one unresolvable costume aborts the whole grid, 4-5 fps, `Combat Start` greyed) |
| **work on the Dormitory — rooms, poses, outfits, affinity** | [`dorm.md`](dorm.md) — the dorm hub: the six routed messages, the pose gate (**closed in game, P373**), the displayed doll, room skins, and affinity → [`affinity.md`](affinity.md) |
| **work on gacha banners — windows, reruns, the Procurement rail, or the pull reply** | [`gacha-and-banners.md`](gacha-and-banners.md) — the client's banner table, what the server names, the window patch and the dedupe (**verified in game, P379**), and **§7: the six rules of the pull reply** (drops before roster, one `SC_NewGun` per granted doll, no hardcoded ids, send after filling, conversion before acquisition, `SC_NewGun` for every converted doll after the drops) |
| **work on universal key evolution — Common Key stat arrays, levels, `locked`** | [`key-evolution.md`](key-evolution.md) — the evolve page end to end: the three rows, `11191`, the three 16-bit state words, and the store-and-echo rule (**works in game, P377**) |
| **work on a doll's affinity — gifts, levels, rewards, the Affinity Key** | [`affinity.md`](affinity.md) — the gift message, the exp curve, the per-level stat/item rewards, the **level-9 override**, and the key's install/switch/uninstall |
| **work on the Remoulding Pattern (Growth Data)** | [`remoulding.md`](remoulding.md) — the `grass_group` model (f3 is the doll's **core id**), the six 1-based slots, the captured plugin instances, the echo-only reply rule, and the combat side: plugin skills, the Imagoform entries with their class-node gate, and the flats from the core row |
| **take the server to a newly patched client — or check whether new content needs server work at all** | [`client-migration.md`](client-migration.md) — the ordered playbook (2.7 → 3.0) **and §0.1: a new doll or weapon is pure data when the table set matches**, with the one-command audit (`scripts/weapon-coverage.py`), the per-doll log line, and the four things a patch can still invalidate |
| know which dolls are released vs shipped-but-future | [`doll-release-order.md`](doll-release-order.md) |
| know the current state of the Neural Helix, including what is broken | [`neural-helix.md`](neural-helix.md) |
| understand the counter/condition plumbing the whole client hangs off | [`player-counters.md`](player-counters.md) — the investigation record (**closed**: counters are not the pose gate), plus the counter payload layout and the remaining 81-vs-2 sync difference |
| work on **Targeted Study / SimCombat attachments and their drops** | [`target-study-rewards.md`](target-study-rewards.md) — the four-hop reward chain, what the client needs to draw the screen, and what is still unproven |
| work on doll levels, expansion, class and talent costs | [`doll-levelling.md`](doll-levelling.md) |
| capture retail traffic (`pktmon`) and decode it | [`how-to-capture.md`](how-to-capture.md) |
| understand the transport encryption | [`gf2_encryption_logic.md`](gf2_encryption_logic.md) |
| work on the **guild screen / Gunsmoke Frontline** — the season plan, the mission record, why the event will not open, and what the boss tables actually contain | [`guild-and-gunsmoke.md`](guild-and-gunsmoke.md) |
| work on **client asset bundles** — decryption, the addressables catalog, and what a bundle tool can and cannot answer | [`asset-bundles.md`](asset-bundles.md) |
| start the stack and know the launch rules | **Operational scripts** below |
| find out what was tried in an earlier phase, and why it failed | [`audit/README.md`](audit/README.md) — the phase index |
| **take a capture, decode one, or work on the tooling** | [`tools/README.md`](tools/README.md) — one page per tool, plus the fixture set |
| **drive the client for an in-game test (attachments, panels, a battle)** | [`tools/gamedrv.md`](tools/gamedrv.md) — one script, gated navigation, DB/OCR asserts, seconds instead of minutes |

## Tools

The project's capture pipeline is tracked in [`tools/`](../tools/README.md) — one sub-folder per tool — and
documented one page per tool here. The code folder holds a pointer; these pages hold the design, the invariants
and the test plan.

| Tool | Doc | Status | Answers |
|---|---|---|---|
| capture preflight/postflight | [`tools/capture.md`](tools/capture.md) | **verified** (P267–P268) | "why is this capture empty?" — before it is taken |
| capture decoder | [`tools/gf2cap.md`](tools/gf2cap.md) | **verified** (P271–P272) | "did this decode actually work?" — coverage, not message count |
| framing sweep | [`tools/framing.md`](tools/framing.md) | spec (deprioritised) | "why does this stream stop after 4 messages?" |
| table inspector/patcher | [`tools/ntrtables.md`](tools/ntrtables.md) | **verified** (P279) | "what does this `.bytes` row actually contain, and can I change one value safely?" |
| log triage | [`tools/ntrlog.md`](tools/ntrlog.md) | **verified** (P280) | "which install wrote this log, what is failing, and which request was never answered?" |
| protocol coverage | [`tools/coverage.md`](tools/coverage.md) | **verified** (P281) | "how much of the client's 960 requests do we actually answer, and which ids are we missing?" |
| request replay | [`tools/replay.md`](tools/replay.md) | **verified** (P282) | "does our reply match retail's, byte for byte — without asking anyone to click?" |
| capture fixtures | [`tools/captures.md`](tools/captures.md) | established | "which capture proves X?" |
| scripted client drive | [`tools/gamedrv.md`](tools/gamedrv.md) | **in use** (P519–P520) | "run this in-game test in seconds and assert it against the DB/OCR" |

Conventions, status vocabulary and the fixed document skeleton: [`tools/README.md`](tools/README.md).

> **Moved out (2026-11-18).** The combat-data extraction project **MakiDamageMeter** no longer lives in this
> checkout. It is at `C:\Personal Programs\Misc Project\MakiDamageMeter` with its own documents, and this repo keeps
> no copy. The server-side work it depended on (`BattleRecordWriter`, the table set) stays here.

## The audit archive

[`global-compatibility-audit.md`](global-compatibility-audit.md) is now a stub. The history lives in
[`audit/`](audit/README.md), split by era and indexed per chapter — **that index is the source of truth for counts and
line numbers; this table is a copy of its summary:**

| File | Phases | Chapters |
|---|---|---:|
| [`audit/00-preface.md`](audit/00-preface.md) | — | original preamble, evidence conventions |
| [`audit/01-phases-002-049.md`](audit/01-phases-002-049.md) | 2–49 | 50 |
| [`audit/02-phases-050-099.md`](audit/02-phases-050-099.md) | 50–99 | 35 |
| [`audit/03-phases-100-149.md`](audit/03-phases-100-149.md) | 100–149 | 42 |
| [`audit/04-phases-150-199.md`](audit/04-phases-150-199.md) | 150–199 | 23 |
| [`audit/05-phases-200-240.md`](audit/05-phases-200-240.md) | 200–240 | 24 |
| [`audit/06-phases-241-332.md`](audit/06-phases-241-332.md) | **241–562** | **308** |

Total **482 chapters** (recounted 2026-12-10 at Phase 542; the file kept growing past its original 300 ceiling, hence the
name).

The split was verified lossless — 15,855 non-blank lines, 0 missing, 0 extra, original order preserved.
Phase numbers have gaps (74 numbers were never used); those phases were never written.

**When appending a new phase:** write it in `audit/06-phases-241-332.md` (the current era file) and add the chapter
to `audit/README.md`. Do not append to the stub, and do not append to `05` — that file closed at Phase 240.
**Then recompute every `Line` value in the index mechanically** (`grep -nE '^#{1,2} Phases? '` per file, compare against
the rows): inserting one chapter above shifts every later row, and a hand-typed number is wrong sooner or later — P501 was
already off by 90 lines before the recount.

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

**Captures themselves are fixtures, not notes.** The decoded evidence set (nine captures + six golden payloads,
with which claim each proves) now lives in the repository:
[`tools/captures/`](../tools/captures/README.md) and [`tools/captures.md`](tools/captures.md).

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

## Operational scripts — the ones that matter

| Script | What it does | Notes |
|---|---|---|
| `scripts\run-server-global-3.0.cmd` | starts the 3.0 server (clears `HTTPS_PROXY`/`HTTP_PROXY`/`ALL_PROXY`, sets `ELMO_STC_VERSION=1229935` and `ELMO_SERVER_TIME=1801483200` = 2027-02-01 12:00 UTC) | the **only** correct launcher for this client; the 2.7 script advertises wrong versions |
| `scripts\launch-client.cmd` | ensures exactly one hidden goon launcher is running | wraps `launch-client-hidden.vbs` |
| `scripts\launch-client-hidden.vbs` | starts `launcher.exe` with `WshShell.Run(..., 0, False)` so no console window appears; quits if one already runs | starting the launcher **also starts the game** |
| `scripts\launcher-watchdog.vbs` | every 1 s: if the **standalone** client is running — matched by executable **path**, not image name (Steam's build is also `GF2_Exilium.exe`, P478) — and no `launcher.exe` exists, start the launcher so it injects | repair-only; does nothing when no game runs. Logs to `%LOCALAPPDATA%\ElmoSimulator\launcher-watchdog.log`, including a line when it ignores a foreign client. `cscript scripts\launcher-watchdog.vbs /selftest` prints what the filter sees |
| scheduled task `ElmoSimulator Launcher` | runs the watchdog at logon (`wscript.exe //nologo`, auto-restart on failure) | the reason a killed launcher heals within ~1 s |
| `scripts\verify-client-patch.cmd` | **run before playing**: launcher present, watchdog present, game carries `goon.dll`, binaries match `artifacts/client-baseline.txt` | `RESULT: OK` or the exact line that failed |
| `scripts\weapon-coverage.py` | **run after touching the weapon record**: proves all 194 weapon definitions resolve and that the id space is consistent across `GunWeaponData` / `BattleWeaponData` / `ItemData` | `RESULT: OK`, exit 0; writes `artifacts/weapon-coverage.csv` (P453) |
| `scripts\table-diff.py` | **run on patch day**: diffs two table sets on two layers — files (added/removed/resized/content) and ids per entity table | answers "re-export or content drop?"; `--json` writes the file lists, `--no-hash` skips the content pass (P542) |
| `scripts\reset-starter.cmd` | backup → starter account → 666-row stage baseline → verify counts | any new account-scoped table must be added to `starter-account.sql` |
| `scripts\build-release.ps1` | publishes the server + setup, drops the patcher pair into the payload, writes the README | produces `dist/ElmoSimulator-<version>/`; see P521 |

Launch rule in one line: **start the game through the patcher** (desktop shortcut `GF2 Exilium (Patched)`), never
`GF2_Exilium.exe` directly — an unpatched start reaches the retail updater.
