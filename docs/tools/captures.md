# Capture fixtures — the evidence set and which claim each one proves

## 1. Status

**established** — committed 2026-10-29 (audit Phase 264), extended through P519. Twenty captures and seventeen golden
payloads live in [`tools/captures/`](../../tools/captures/README.md); the operational manifest is that folder's
`README.md`, and this page is the **lookup table**: which capture answers which question, so a later session does not
decode all of them.

## 2. Why this page exists

Until today the captures lived in the Hermes scratch directory, which is pruned after 24 h idle, and the audit
refers to them by names (`steam6`, `steam9`, `retail6`, `mica-pull`) that resolved to nothing for a fresh
session. Three consequences, all of them already paid for:

- Two arcs had to be re-derived because the capture behind them was gone (P239's core records, P237's counter
  shape).
- A decoder was rewritten six times because its input kept moving.
- "The client does not send X" was concluded twice from a capture that could not support the claim, and
  retracted twice (P231 → P237, and the `steam6`-only dorm reading).

The rule this page enforces: **a claim cites a committed fixture, or it is labelled inferred.**

## 3. Lookup — question → capture

Log fixtures (added P280, in `tools/captures/logs/`):

| Question | Fixture | Known answer |
|---|---|---|
| Which install wrote a `Player.log`? | `logs/player-darkwinter-3.0.5400.log` | `F:/Exilium Standalone Global/…`, `3.0.5400.0.0`, channel `5` → Darkwinter |
| Do two different exceptions stay two signatures? | same | `…Parameter name: index` and `System.ArgumentException` are separate groups |
| What does a silently-refused combat entry look like? | `logs/server-stageinto-silent.log` | `CS_StageInto` 2, `SC_StageInto` 0 |
| What does a retry storm look like in Serilog? | same | `ClientDataUpload` 6 requests, 0 responses |
| What does a partial answer look like? | same | `StageRecord` 9 CS vs 4 SC |

| If you need… | Capture | Phase | Note |
|---|---|---|---|
| the duplicate-conversion contract (`item_id` = doll, `ext_items { CoreItemId: 30 }`, no `item_num`) | `mica-pull.pcapng`, `retail-gacha.pcapng` | P139 | ten-pull bundle; second capture for cross-check |
| a doll with **keys but no attachments** at low level | `steam3.0-5388-keys-equipped.pcap` + `golden/msg_10307_keys_3.0-5388.bin` | P276 | level 3, three common keys, `f30.f8` 3/3 |
| a **low-level** 3.0 battle (separates schema from doll level) | `steam3.0-5388-lowlevel-battle.pcap` + `golden/msg_10307_lowlevel_3.0-5388.bin` | P274 | units at levels 6/15/20/1/1 |
| the **richest** 3.0 session (45 ids: dorm, sim café, dark zone) | `steam3.0-5388-cafe-dorm.pcap` | P270 | 73 messages; two unmapped ids |
| an **unmapped** message (21917, 12.4 kB) | `steam3.0-5388-cafe-dorm.pcap` + `golden/msg_21917_3.0-5388.bin` | P270 | not in `MsgId.cs` nor the 2,946-name generated enum |
| retail's **Remoulding Pattern** protocol | `steam3.0-5388-remoulding.pcap` | P376 | `11181`/`11182` echo pair (Remove All = `{gun_id}` only) and `11164` into **slot 1** — the reply is echo-only and slots are 1-based |
| the **Remove All** reply for weapon attachments (`11068` slot-less → `11069` ×4) | `haoplay-3.0.5388-remove-all-261129.pcap` | P519 | one main message, four packets: `slot 1..4`, each with the **removed** mod id, no weapon id — and nothing else |
| **Growth Data inventory** (the flowers) | `steam3.0-5388-growth-data.pcap` | P378 | 430 entries in nine `11163` pages, 375 distinct variants, 2-3 rolls each, 100 % coverage — the tile number is an attribute stat total, not a rarity |
| a **gzip-compressed** client message (`CS_StageResultNext`) | `steam3.0-5388-stage-result.pcap` + `golden/msg_10312_6752B_3.0-5388.bin` | P269 | field 2 is `1f 8b` — inflates 6,749 → 61,787 B |
| a **3.0 battle cycle** — `StageStart` → `UsableGuns` → `Into` → `Result` → `Next` | `steam3.0-5388-battle.pcap` | P267 | the first 3.0-era capture in the project; 65 messages, 22 ids, 100 % coverage |
| the **3.0** `SC_StageInto` camp shape (until P267 only known on 2.7 and 2.0) | `steam3.0-5388-battle.pcap` + `golden/msg_10307_3.0-5388.bin` | P267 | 4,326 B — diff it against `dw.pcap`'s 2.7 payload before trusting the old field map on `3.0.5388` |
| a 3.0 counter push (`SC_PlayerCounterSync`), 31 of them in 74 s | `steam3.0-5388-battle.pcap` + `golden/msg_20038_3.0-5388.bin` | P267 | the density the counter work kept citing |
| the 2.7 battle camp structure | `dw.pcap` | P176 | the only 2.7 game-protocol capture |
| the length-mask rule in one clean example (901-byte body, `enc = 3`) | `dw.pcap` | P205 | header `f6 00 00 85 03` |
| a **populated** `SC_DormInfo` (215 B, per-doll map + costume→scene) | `steam6.pcap` | P237 | disproves "the dorm is always empty" |
| an **empty** `SC_DormInfo` (`0a 00`) | `retail6.pcap` | P231 | an account with no dorm dolls — not retail behaviour |
| the per-doll counter shape (`num.level`, `DNGBLDDNGIN = 58`, `args [58, dollId]`) | `retail6.pcap`, `steam7.pcap` | P237 | Krolik's counter 17 is the decoded example |
| the achievement map that unlocks gated Helix nodes / dorm poses | `steam6.pcap`, `steam9.pcap` | P238 | `SC_CountSection` 10833 — golden `msg_10833_0.bin` |
| field 51 (`DKKBDFJPOOA`) absent → present across a session | `steam6.pcap` vs `steam9.pcap` | P249 | the relog-restore field; Krolik's root between the two |
| the activation reply bytes (`08 e9 07 10 a9 a0 a8 dd 03 2a 01 01`) | `steam7.pcap` | P253 | golden `msg_11117_0.bin`, byte-identical |
| `SC_NewGun` / `SC_NewGunWeapon` shapes (60 B / 13 B) | `retail6.pcap` | P236 | goldens `msg_11102_0.bin`, `msg_11022_0.bin` |
| a decoder that decodes **fully**, as the reference | `steam6.pcap`, `steam7.pcap`, `retail3.pcap` | P227 | `retail3` has the widest id coverage (81+ ids) |
| a **negative control** — a capture that must yield nothing | `steam8.pcap` | P237 | idle Remoulding screen, keepalives only |
| the **open decoder gap** — a stream that stops after 2–4 messages | `steam9.pcap` | P239 | tool 3's target; 344 KB, zero drops |
| item/currency update messages (`SC_UpdateItem` 11212 ×180) | `retail3.pcap` | P251 | the `11202`/`11212` bundle family |

## 4. What the fixtures are **not** good for

| Temptation | Why it fails |
|---|---|
| "Retail sends no X" argued from `retail6` | it is lossy **and** its account is atypical (no dorm dolls) — this exact mistake was made and retracted (P231→P237) |
| "Our server sends X" argued from a capture | our server's behaviour is proved from the **server log**, not from captures; captures are retail evidence |
| Counting packets as segments | `pktmon` records each packet ~4×; every count needs TCP-seq dedupe first |
| Trusting the file extension | all nine files are pcapng, including the `.pcap` ones |
| Treating `steam8`'s emptiness as a finding | it is a control, by design |

## 5. Fixture integrity

- Golden payloads were **byte-checked against the sentence they pin** before being committed; two
  (`msg_11101_0.bin`, `msg_10833_0.bin`) are sized-only and are marked as such in
  [`golden/README.md`](../../tools/captures/golden/README.md).
- The `>>8` vs `/255` formula was settled **from these bytes** (four discriminating messages, all matching
  `>>8`), not from reasoning — see the manifest's "What the fixtures proved" and the corrected
  [`docs/gf2_encryption_logic.md`](../gf2_encryption_logic.md).
- A capture with a non-zero drop count is labelled **partial** in the manifest, and no conclusion may rest on an
  absence inside it.

## 6. Adding a capture

1. Name it `<publisher>-<build>-<purpose>-<yymmdd>.pcap` (historical `steamN`/`retailN` names are kept because the
   audit cites them).
2. Record in the manifest: bytes, packet count, **drop count**, build, the screen, and the claim it is evidence for.
3. If it is meant to be a known answer, extract goldens and state which documented sentence each pins.
4. Only then cite it in an audit phase.

## 7. Links

- Manifest (operational): [`tools/captures/README.md`](../../tools/captures/README.md)
- Goldens: [`tools/captures/golden/README.md`](../../tools/captures/golden/README.md)
- Decoder: [`docs/tools/gf2cap.md`](gf2cap.md) · capture recipe: [`docs/how-to-capture.md`](../how-to-capture.md)
- Index of all tool docs: [`docs/tools/README.md`](README.md)
