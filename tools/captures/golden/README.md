# `tools/captures/golden/` — known-answer payloads

Six payloads extracted from the captures in `../` with the corrected decoder
(`decode_xor.py`, i.e. the P249 fix: unmask the body length, split reused 4-tuples into epochs, then tile).
Each one pins a claim the project documents make, so a decoder can be tested **against the documentation
itself** rather than against its own output.

**Naming:** `msg_<rawMsgId>_<ordinal>.bin` — the same convention the P249 dumps use, so old scratch artefacts
and future dumps line up by name.

| File | Bytes | Message | First bytes | Claim it pins | Byte-verified |
|---|---:|---|---|---|---|
| `msg_11117_0.bin` | 12 | `SC_GunTalentLvUp` (11117) | `08 e9 07 10 a9 a0 a8 dd 03 2a 01 01` | `docs/neural-helix.md` §2 + audit P253: retail's activation reply is `talent_id = 1001`, `group_id = 1,001,001,001`, `FKOIBNPGCME = [1]`, **no** `level` field | ✅ yes — byte-identical to the hex quoted in the document |
| `msg_11627_0.bin` | 215 | `SC_DormInfo` (11627) | `0a a7 01 1a 0c 08 98 08 …` | audit P237 finding 1: a **populated** account's `SC_DormInfo` is 215 bytes with a per-doll map — the `0a 00` in `retail6` was an empty account, not retail behaviour | ✅ yes — length and shape match the P237 table |
| `msg_11102_0.bin` | 60 | `SC_NewGun` (11102) | `0a 3a 08 80 08 10 ed b1 87 d7 06 …` | audit P236: `SC_NewGun` is a 60-byte full `Gun` record for doll **1024** (`08 80 08` = varint 1024) | ✅ yes — length and doll id confirmed |
| `msg_11022_0.bin` | 13 | `SC_NewGunWeapon` (11022) | `0a 0b 08 06 10 9f 56 18 01 30 01 38 02` | audit P236: `GunWeaponLite` = `{id 6, stc 11039, level 1, exp 1, gun_id 2}` (`0x9f 0x56` = 11039) | ✅ yes — every value matches |
| `msg_11101_0.bin` | 6,004 | `SC_Guns` (11101) | `0a d8 01 08 98 08 10 ef b6 89 c4 06 …` | audit P249 §7.3: a real roster is ~6 KB, i.e. a body ≥ 256 B, i.e. **an encrypted frame the pre-P249 decoder silently dropped**; and field 51 (`DKKBDFJPOOA`) appears on developed dolls | ⚠️ sized only — tool 2 must re-extract it and prove byte equality |
| `msg_10833_0.bin` | 6,571 | `SC_CountSection` (10833) | `0a a8 33 08 0a 22 06 08 e1 c0 18 10 00 …` | audit P238: the achievement section's `rewards` map is what unlocks gated Helix nodes and dorm poses | ⚠️ sized only — the section index and rewards map have not been re-checked field by field |
| `msg_10307_attachments_3.0-5388.bin` | 590 | `SC_StageInto` (10307) | `12 ce 04 08 ...` | **level-3 doll, four weapon attachments, no keys** — `f30.f9` 4/4 filled, `f8` empty, `f44…` still absent (P277) | ✅ extracted + asserted |
| `msg_10307_keys_3.0-5388.bin` | 536 | `SC_StageInto` (10307) | `12 94 04 08 ...` | **level-3 doll with three common keys** — `f30.f8` carries `(92030, 1009)`, `(92031, 1009)`, `(92031, 1009)`; `f6`/`f9` empty. The sample that proved keys are equipment (P276) | ✅ extracted + asserted |
| `msg_10307_lowlevel_3.0-5388.bin` | 2,098 | `SC_StageInto` (10307) | `12 b6 10 08 ...` | the **low-level** 3.0 battle payload: 5 units at levels 6/15/20/1/1. Comparing it with the level-60 record is what broke the confound (P274) | ✅ extracted + asserted in `verify` |
| `msg_21917_3.0-5388.bin` | 12,447 | **unmapped** (id 21917) | `0a b6 02 0a 91 02 0a fa 01 08 d2 a7 …` | server → client, the largest message in the P270 session and **not named in `MsgId.cs` or the generated enum** — nothing in this project has identified it | ✅ extracted, unidentified |
| `msg_21935_3.0-5388.bin` | 1,537 | **unmapped** (id 21935) | `0a 16 08 88 a0 c0 f1 98 e7 b5 87 1a …` | second unmapped id from the same session | ✅ extracted, unidentified |
| `msg_11626_3.0-5388.bin` | 0 | `CS_DormInfo` (11626) | *(empty body)* | the dorm request carries no fields — the server answers with `SC_DormInfo` | ✅ extracted |
| `msg_10312_6752B_3.0-5388.bin` | 6,752 | `CS_StageResultNext` (10312) | `12 dd 34 1f 8b 08 00 00 00 00 00 00 …` | **gzip inside the protocol**: field 2 is a gzip stream (`1f 8b`) that inflates to 61,787 B of protobuf. Any handler that reads it as protobuf is wrong (P269) | ✅ extracted + decompressed |
| `msg_10312_4034B_3.0-5388.bin` | 4,034 | `CS_StageResultNext` (10312) | `12 bd 1f 12 ba 1f 0a 21 08 a7 8c 02 …` | the **plain-protobuf** variant of the same message — compression is per message, not universal (P269) | ✅ extracted |
| `msg_10307_3.0-5388.bin` | 4,326 | `SC_StageInto` (10307) | `12 e3 21 08 80 e0 c0 c2 df 81 a4 89 1a 10 81 8c …` | the **3.0** battle camp payload. Until P267 this message was only known on 2.7 (`dw.pcap`, derived in P176) and 2.0 (`steam6/7`) — this is the current retail shape, straight off a live TUN capture | ✅ extracted from `steam3.0-5388-battle.pcap`, tiles cleanly |
| `msg_10305_3.0-5388.bin` | 36 | `SC_StageStart` (10305) | `12 22 08 80 e0 c0 c2 df 81 a4 89 1a 10 81 8c 02 …` | 3.0 stage-start; pairs with the `StageInto` above so the pair can be replayed as a unit | ✅ extracted |
| `msg_20038_3.0-5388.bin` | 35 | `SC_PlayerCounterSync` (20038) | `0a 21 08 eb 13 12 0c 08 3f 10 d4 f2 01 18 01 20 …` | a 3.0 counter push — **31 of these** arrived inside 74 s of lobby/battle, which is the density the counter work kept citing from 2.0 captures | ✅ extracted |

**How the `⚠️` rows become tests.** Tool 2 (`tools/gf2cap/`) re-decodes the capture and must reproduce these
files byte for byte; if it cannot, the tool is wrong, not the fixture. Once it does, the two `⚠️` rows get
upgraded to assertions about their inner fields (field 51 present; section `Type == Achievement` with a
non-empty `rewards` map) — that is how "the document says X" becomes "a test proves X".

**Do not edit these files by hand.** They are extracted artefacts; regenerate with the tool and note the new
byte counts and hashes in the manifest.
