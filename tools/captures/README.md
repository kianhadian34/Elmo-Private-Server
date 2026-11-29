# `tools/captures/` — capture fixtures

**Status:** populated 2026-10-29 (audit Phase 264), log fixtures added P280, 3.0-era captures added
P267–P341, the Remove All exchange added P519. **20 captures, 17 golden payloads**, two log excerpts, 21 MB total.

These are the **evidence** every tool in `tools/` self-tests against. They are committed deliberately: until
now they lived in `~/AppData/Local/hermes/cache/scratch/`, which is pruned after 24 hours idle, and three
audit arcs had to be re-derived because a capture had been deleted.

> **Privacy note.** These are protocol captures of a live retail session. They contain the retail account's
> uid, doll records and inventory, not credentials. The repository is private for exactly this reason — see
> the security notice in the root `README.md`. Do not publish, and do not paste payloads into a public issue.

> **Counting caveat that matters for every expectation below.** `pktmon` records each packet roughly four
> times, so "packets" here are *recorded frames*, not unique TCP segments. Any decoder must dedupe by TCP
> sequence before counting; a tool that reports 4× the messages of another is probably not deduping.

## The log fixtures (`logs/`)

Text logs are fixtures too, and these two exist so `ntrlog verify` has committed known answers instead of
depending on whichever session last wrote `Player.log`:

| File | Proves |
|---|---|
| `logs/player-darkwinter-3.0.5400.log` | install root `F:/Exilium Standalone Global/…`, gate `3.0.5400.0.0` channel `5` → Darkwinter; two exception signatures that must stay separate (`ArgumentOutOfRangeException` + `Parameter name: index`, and `ArgumentException`) |
| `logs/server-stageinto-silent.log` | `CS_StageInto` ×2 with **no** `SC_StageInto`; `CS_ClientDataUpload` ×6 unanswered; `CS_StageRecord` 9 vs `SC_StageRecord` 4 (partial); `CS_Login`/`SC_Login` balanced |

Both are derived from real sessions and contain no credentials — the player excerpt is header + two exception
blocks, the server excerpt is 23 message lines. Per the privacy note above, treat them the same way: private
repository only.

## The captures

| File | Bytes | Packets / drops | Build & publisher | What it is worth | Decode status |
|---|---:|---|---|---|---|
| `steam6-hole.pcapng` | 2,019,732 | 9,192 / 0 | derived from `steam6` — **one 1,424 B server segment removed** | The loss fixture: proves the decoder reads holes from TCP sequence continuity and recovers every message after them. Loss lands at stream byte 172,195; one 26 KB message is the only casualty (241 → 240), coverage 92.4 % | used by `gf2cap verify` (P272) |
| `steam6.pcap` | 2,021,364 | 9,193 / 0 | Haoplay `2.0.3936` | Retail **login**: ~70 distinct ids; populated `SC_DormInfo` (215 B — the one that disproves the "dorm is always empty" reading); `SC_GunWeapons`; counter pushes. Krolik before her root was activated | **full** — 345,694 B / 242 messages on the server→client stream, 134 encrypted (P227, P249) |
| `steam7.pcap` | 2,916,520 | 19,252 / 0 | Haoplay `2.0.3936` | Retail **gameplay**: the Helix activation itself (`CS_GunTalentLvUp` 11116 → `SC_GunTalentLvUp` 11117), `CS_GunLevelUp` 11111, `CS_EnterDorm` 11630, counter pushes | full |
| `steam8.pcap` | 1,332,124 | 4,529 / 0 | Haoplay `2.0.3936` | **Negative control**: idle Remoulding Core screen, keepalives only. A decoder that finds structure here is inventing it | full (by construction: almost nothing) |
| `steam9.pcap` | 6,108,480 | 34,467 / 0 | Haoplay `2.0.3936` | Same account, later session, level-60 cores. Contains the **344 KB server→client stream that stops decoding after 2–4 messages** — the one open decoder gap (`docs/how-to-capture.md:107-117`, P239) | **full** — 253 messages, 100 % coverage, 0 holes (P271); the old "stops after 2–4 messages" reading was that decoder, not this capture |
| `retail6.pcap` | 838,640 | — / lossy | Darkwinter `2.7.4330` | Older capture on an account with **no dorm dolls**: `SC_DormInfo` is exactly `0a 00`. The counter shape decode (P237 finding 2) and the "empty dorm" fact come from here | partial (lossy) |
| `retail3.pcap` | 1,539,576 | 1,952 / 0 | retail `7016` | The **richest id coverage** (a naive walk already yields 81 distinct ids): `SC_UpdateItem` 11212, weapon lists, counters, sync. Its 1,952-packet count matches the capture P227 describes as decoding "with zero misaligned bytes" | full (P227 reference) |
| `dw.pcap` | 74,748 | 392 / 0 | **Darkwinter `2.7.4330`**, real Ethernet, tcp/7001 | The **only 2.7 game-protocol capture**: the camp structure `SC_StageInto` 10307 was derived from (P176). Also the clearest single example of the length rule — see below | full — 14 stage messages |
| `steam3.0-5388-attachments-equipped.pcap` | 34,924 | 125 / 0 | **Steam `3.0.5388`**, Xray TUN + port filter, retail | The same level-3 doll with **keys off and four weapon attachments on**: `f30.f9` fills 4/4 while `f8` empties. With the two sibling captures it forms a controlled three-way set (P277) | full — 92 messages, 48 ids, 100 % |
| `steam3.0-5388-keys-equipped.pcap` | 56,136 | 150 / 0 | **Steam `3.0.5388`**, Xray TUN + port filter, retail | **The decisive equipment sample**: one level-3 doll with three common keys (`92030`/`92031`). `f30.f8` filled 3/3 while `f6` and `f9` stayed empty — keys are equipment, not level (P276) | full — 137 messages, 49 ids, 100 % |
| `steam3.0-5388-lowlevel-battle.pcap` | 61,292 | 202 / 0 | **Steam `3.0.5388`**, Xray TUN + port filter, retail | **A full battle cycle with dolls at levels 6/15/20/1/1** — the low-level end of the P273 confound. `SC_StageInto` 2,098 B against 4,326 B at level 60. Settles which differences are schema and which are levels (P274) | full — 135 messages, 51 ids, 100 % |
| `steam3.0-5388-cafe-dorm.pcap` | 32,036 | 70 / 0 | **Steam (Haoplay) `3.0.5388`**, Xray TUN + port filter, retail | Richest session in the project: **73 messages, 45 ids** — dorm (`CS_DormInfo`), sim café warm-up ×8, dark zone, support chip, plan activity. Contains two **unmapped** ids (21917 @ 12,447 B, 21935 @ 1,537 B) | full (P270) |
| `steam3.0-5388-remoulding.pcap` | 2,836 | 32 / 0 | **Steam (Haoplay) `3.0.5388`**, Xray TUN + port filter (7011/7024), retail | The Remoulding Pattern protocol, measured: `11181` Remove All (`{gun_id}`, 3 B) and Quick Equip (`{gun_id, 6 uids}`, 59 B) answered by byte-identical `11182` echoes, and `11164` equipping into **slot 1** — the reply is echo-only (nothing follows it) and the slot is 1-based (P376) | full — 12 messages, 8 ids, 100 % |
| `steam3.0-5388-stage-result.pcap` | 18,400 | 46 / 0 | **Steam (Haoplay) `3.0.5388`**, Xray TUN **with a port filter**, retail | Second live session: 49 messages, 11 ids, 100 % coverage — and the discovery that `CS_StageResultNext` carries a **gzip** blob (6,749 B → 61,787 B) | full (P269) |
| `steam3.0-5388-battle.pcap` | 32,868 | 81 / 0 | **Steam (Haoplay) `3.0.5388`**, Xray TUN, retail | **The first 3.0-era capture in this project**, and a complete battle cycle: `StageStart` → `UsableGuns` → `Into` → `Result` → `Next`, plus 31 `PlayerCounterSync` pushes. Trimmed to the game port out of a 1.29 GB session — the full capture stays in `~/gf2-captures/` | full — 65 messages, 22 ids, 100 % coverage (P267) |
| `mica-pull.pcapng` | 1,513,864 | — | retail, V2Ray TUN | Retail ten-pull; game host `172.65.178.147:7015`. Source of the **P139 duplicate contract** (`item_id` = doll, `ext_items { CoreItemId: 30 }`, no `item_num`) | full for the gacha bundle |
| `steam3.0-target-study.pcap` | 1,285,500 | — | **Steam (Haoplay) `3.0.5388`**, Xray TUN | Supply screen + the 22 × `SC_GunWeaponMods` emissions (1,097 entries — the number the store counts) + `20066` for `27108` at a later login | full |
| `steam3.0-calibration-polarization.pcap` | 6,388 | 22 / 0 | Steam `3.0.5388`, Xray TUN, filter `TCP 7010/7023` | **The calibration capture** (2026-10-31): one `[MG] Foldable Bipod` (`stc_id 130113353`) calibrated twice. `CS/SC_GunWeaponModPolarization` (11073/11074) carry the whole `GunWeaponMod` back with a new `suit` — `0x0000_02BC_0384_02BC` = `[700,900,700]` and `0x0000_0320_06A4_00C8` = `[200,1700,800]`, i.e. crit/attack/boost in tenths of a percent. This is what decoded `suit` (P336). | full — 22 messages, 13 ids, 100 % coverage |
| `steam3.0-target-study-clear.pcap` | 60,600 | 201 / 0 | **Steam (Haoplay) `3.0.5388`**, Xray TUN, filter `TCP 7010/7022` | **The only capture of a Target Study clear** (mission VIII, `27108`, 2026-10-30): `SC_StageResult` 339 B with `drops.drop.drop_cache_` groups — 16 attachment entries (4 kept via `relate`, 11 auto-dismantled via `tran_items {8307: n}`), gold ×945 / Combat Report ×1140, crystals ×30 — then 4 × `SC_NewGunWeaponMod` (3737–3740) and the `20066` ack | full — 128 messages, 59 ids, 100 % coverage |
| `haoplay-3.0.5388-remove-all-261129.pcap` | 19,688 | 246 / 0 | **Steam (Haoplay) `3.0.5388`**, Wintun TUN, port 7015 | **THE Remove All exchange, captured live 2026-11-29**: `CS_GunWeaponModBelong { weaponId: 40 }` (seq 304, 2 B) answered by **ONE main message with FOUR `SC_GunWeaponModBelong` packets** — `10 01 18 dc 05 … 10 04 18 ea 05`, slot 1..4 each carrying the mod id **just removed** (732/1255/598/746) and **no weapon id** — and nothing else. Every reply shape P508–P518 tried was wrong in at least one of those four ways (zeros, weapon id, roster, separate messages) | full — 64 messages, 6 ids, 100 % |
| `retail-gacha.pcapng` | 1,496,824 | — | retail, V2Ray TUN | Second gacha capture, for cross-checking the contract | full for the gacha bundle |

## Deliberately **not** committed

| File | Size | Why not |
|---|---:|---|
| `steam3.pcap` | 635 MB | 1,040,358 packets with **884 drops** (ExitLag session) — documented as lossy and superseded in `docs/how-to-capture.md:162` |
| `retail2.pcap` | 298 MB | superseded; no unique evidence |
| `retail5.pcap` | 237 MB | superseded |
| `steam2.pcap` | 182 MB | went over TLS, nothing decodable — kept only as an example of a worthless capture |
| `*.etl` originals | small | `pktmon`'s own format; `etl2pcap` output is what the tooling reads. Regenerable from the `.pcap` chain if ever needed |

If one of these becomes load-bearing, copy it in and add a row — do not cite a scratch path.

## The extension lies on every fixture

All nine files start with `0a 0d 0d 0a` — they are **pcapng**, including the ones named `.pcap` (that is what
`pktmon etl2pcap` produced here). A decoder that dispatches on the file extension picks the wrong parser and
produces garbage that looks like a framing problem. **Sniff the magic, never the name.** Measured this session.

## What the fixtures proved (2026-10-29)

**`enc == bodyLen >> 8`, not `bodyLen / 255`.** The disputed formula in `docs/gf2_encryption_logic.md` was
tested directly against these bytes: four messages exist where the two rules disagree, and every one of them
matches `>>8` and refutes `/255`:

| Capture | Header on the wire | `enc` | Unmasked body | `>>8` | `/255` |
|---|---|---|---:|---:|---:|
| `steam6` | `00 00 00 f9 09` | 9 | 2,553 | **9 ✓** | 10 ✗ |
| `steam6` | `ce 00 00 fb 09` | 9 | 2,555 | **9 ✓** | 10 ✗ |
| `retail3` | `00 00 00 fa 0c` | 12 | 3,322 | **12 ✓** | 13 ✗ |
| `retail3` | `00 00 00 ff 09` | 9 | 2,559 | **9 ✓** | 10 ✗ |

`dw.pcap` adds the clean example the audit already quotes: header `f6 00 00 85 03` → `0x0085 ^ 0x0300 = 0x0385`
= **901**-byte body with `enc = 3` = `901 >> 8` (P205).

The document has been corrected. This is the standard the tool docs hold themselves to: a rule is not "settled"
until a fixture reproduces it.

## Unidentified captures (deliberately not committed)

A first pass over the remaining scratch captures, recorded so nobody re-sniffs them:

| File | Bytes | Magic | What it looks like |
|---|---:|---|---|
| `game.pcap` | 160,360 | pcapng | 724 frames on **7016**; 46 distinct ids (`SC_UpdateItem` 11212 ×180, 20038, 10105/10106). Real session, provenance unknown — worth identifying before use |
| `v2.pcap` | 220,180 | pcapng | 1,427 frames on 7012/7022 shared across three 4-tuples; **0** parseable GF2 messages |
| `cap1.pcap` | 109,956 | pcapng | 341 frames, non-game ports; **0** parseable messages |
| `t1.pcap` | 4,168 | pcapng | 52 frames on 7012; only `CS_Sync`/`SC_Sync` |
| `steam1/4/5.pcap` | 184 each | pcapng | header only — **zero packets**. The canonical "armed capture, no traffic" artefact |
| `retail2.pcap`, `retail5.pcap`, `steam3.pcap` | 298 / 237 / 635 MB | — | superseded or lossy, see above |

## `golden/` — known-answer payloads

Six decoded payloads extracted from the captures above, each pinning a claim the documents make. See
[`golden/README.md`](golden/README.md) — every one of them was byte-checked against the sentence it pins
before being committed.

## Conventions

- **Naming.** Existing captures keep their historical names (`steamN`, `retailN`) because the audit cites them
  by name in dozens of places. New captures follow
  `<publisher>-<build>-<purpose>-<yymmdd>.pcap`, e.g. `darkwinter-3.0.5400-dorm-261101.pcap`.
- **Every new capture gets a row here before it is cited anywhere**, with recorded packet count, drop count and
  which screen it covers.
- **A capture with drops is labelled partial**, never "the client does not send X".
- The manifest row is the write-up: what it proves, not what it contains.
