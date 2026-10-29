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

**How the `⚠️` rows become tests.** Tool 2 (`tools/gf2cap/`) re-decodes the capture and must reproduce these
files byte for byte; if it cannot, the tool is wrong, not the fixture. Once it does, the two `⚠️` rows get
upgraded to assertions about their inner fields (field 51 present; section `Type == Achievement` with a
non-empty `rewards` map) — that is how "the document says X" becomes "a test proves X".

**Do not edit these files by hand.** They are extracted artefacts; regenerate with the tool and note the new
byte counts and hashes in the manifest.
