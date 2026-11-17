# `gf2cap` — capture decoder with a coverage verdict

## 1. Status

**verified — implemented and passing on all eleven fixtures, 2026-10-29 (P271).** 11/11 `verify` runs green;
the tool decodes `steam9` at 100 % coverage (closing the P239 gap) and `capture.py` no longer owns a decoder.
The wire rules in §4 are what it implements; one of them (payload compression) was falsified by P269 and has
been corrected below.

Folder: [`tools/gf2cap/`](../../tools/gf2cap/README.md)

## 2. Why it exists

The project has written this decoder **six times**, and three of the six produced confident, wrong answers.

| Generation | Scratch path | What it got wrong |
|---|---|---|
| 1. `gf2cap.py` | `p153/` | assumed Ethernet framing under a TUN capture; three captures "looked empty" (P227) |
| 2. `decode_capture.py` | `p153/` | same linktype assumption; no XOR unmask on the length |
| 3. `final_decode.py` | `p153/` | **read the big-endian body length without the XOR unmask**, so every message ≥ 256 B failed its tiling test and was silently dropped — `SC_Guns` included. The surviving payloads in `p153/` are all 2–235 bytes for this reason (P249 §7.3) |
| 4. `decode_retail.py` | `p153/` | correct recipe, but a linear walk that abandons the rest of a 344 KB stream after one hole (P239) |
| 5. `decode_xor.py` | `p249/` | correct: unmasks, splits a reused 4-tuple into epochs, then tiles. Found `SC_Guns`, hence field 51 |
| 6. `resync.py`, `anchored_decode.py` | `p153/` | hole-tolerant attempts, never consolidated |

Generation 3 is the one that matters: it hid the Helix relog-restore field across four phases, and the answer
was sitting in a capture the project already owned. Generation 5 found it in one run.

The lesson is not "use XOR". It is that **a decoder must publish how much of the stream it actually decoded**,
because the failure mode is not an exception — it is a smaller, plausible output.

## 3. Interface

```text
python tools/gf2cap/gf2cap.py decode <capture> [--out DIR] [--stream both|client|server]
                                              [--json] [--expect id:path,...]
python tools/gf2cap/gf2cap.py verify <capture>        # run the fixture assertions for that capture
python tools/gf2cap/gf2cap.py ids    <capture>        # per-id message counts, largest first
python tools/gf2cap/gf2cap.py streams <capture>       # 4-tuples, epochs, byte counts, hole list
python tools/gf2cap/gf2cap.py dump    <capture> --id N [--message M] [--depth D]  # schema-aware field tree
```

Exit: `0` coverage ≥ 99 % · `1` 50–99 % (usable with holes, **report it**) · `2` < 50 % or a failed assertion.

`decode` prints, and `--json` emits, this summary — the shape is the point:

```text
capture        steam6.pcap            9,193 frames → 2,431 unique segments (deduped by TCP seq)
streams        2 (client→server 118,204 B · server→client 345,694 B · epochs 1)
coverage       server→client 100.0% (345,694/345,694 B) · client 100.0%
messages       242 (134 encrypted) · distinct ids 71
sizes          min 2 B · median 41 B · max 26,338 B          ← a tiny-only histogram means BROKEN
largest id     msg 10321 ×1 (26,338 B), msg 10833 ×6 (24,908 B), msg 11101 ×1 (6,004 B)
gaps            0
goldens        6/6 byte-identical
```

`dump` prints a payload as a **named** field tree using the generated `.proto`, so a structural comparison
between builds is a table instead of an afternoon (P273). It never invents a name: unknown numbers print as
`?N`, and a message that the proto declares with no fields is annotated as such — that annotation is how the
empty `LECCHKLIOOK` was found.

`--raw` descends into those unnameable blobs anyway (P380). When a declared type has no fields — the camp
unit is the case that matters — the schema walker stops at the wrapper and the battle record inside it is
unreachable. `--raw` tests each len-delimited blob for a protobuf parse that consumes it **exactly** and is
not printable text, then recurses, printing `raw descent (type unreadable)` as the marker. Numbers come out
as `?N`: that is structural evidence (how many slots, which attribute ids, what values), never a field name.
It is heuristic, so a blob can be over-descended — read the shape, not the labels.

## 4. Wire rules it must implement

These are settled and must not be re-derived. Sources are given so a disagreement can be checked.

| Layer | Rule | Source |
|---|---|---|
| Main header | `[seq u16 LE @0][bodyLen u16 BE @2][enc u8 @4][body]` — `bodyLen` covers the body only, not the header | `docs/gf2_encryption_logic.md`, `MainMessage.cs` |
| Length mask | when `enc > 0`, XOR bytes 2–3 with `[enc, 0]` before reading BE | same |
| **`enc` value** | **`enc = bodyLen >> 8`** — `MainMessageHeader.ComputeEncryptionByte`, `ElmoSimulator.Common/Protocol/MainMessage.cs:110`. The `bodyLen / 255` formula still printed in `docs/gf2_encryption_logic.md` is **wrong** and is refuted by that document's own examples (audit P10). The doc is being corrected in the same change as this page | P10, P205 |
| Client quirk | when `enc == 0` the client reads only the low length byte, so any body ≥ 256 B **must** be sent with `enc > 0` | P205 |
| Packet | `[msgId u16 LE][payloadLen u16 LE][payload]`, repeated, tiling the body exactly | P227 |
| Payload | protobuf, no per-packet encryption. Bool-**map** wire patching (`ProtobufGameWireSerializer`) affects payload bytes only | `gf2_encryption_logic.md` |
| **Payload compression** | **not always plain:** a length-delimited field can hold a **gzip** stream (`12 dd 34 \| 1f 8b 08 …` = field 2 of `CS_StageResultNext`). Detect it structurally, never by testing `payload[:2]` — the magic sits *inside* the payload | P269, P271 |
| TUN framing | the adapter emits **bare IPv4** while the pcapng interface claims linktype 1 (Ethernet). Detect the IP-version nibble at offset 0; never trust the linktype | P227, `how-to-capture.md` §4 |
| Duplication | pktmon records each packet ~4×: dedupe on TCP sequence before assembling | P166 |
| **Loss** | a hole is **TCP sequence discontinuity** — the gap between one segment's end and the next one's start. Never infer a hole from a failed parse: that misses both its location and its size, and accepts garbage as messages until it happens to notice | P272 |
| 4-tuple reuse | the same 4-tuple is reused across sessions: split into epochs on a sequence restart | P249 |
| Direction | keep the stream whose **source port** is the game port; mixing directions yields plausible-but-wrong ids | `how-to-capture.md` §4 |

Hand-checkable validation, to be used as a first sanity test on any decode: `CS_EnterDorm` is `08 <gunId>`;
`SC_EnterDorm` echoes it (`P231`).

## 5. Invariants

- **Must not** report success without the coverage number. `0.0%` printed as "no messages" is exactly the
  failure that cost four phases.
- **Must not** drop a message silently. Every unparsed byte is either inside a reported hole or the run exits
  non-zero.
- **Must not** print only the ids. The **size histogram** is the acceptance test: all-tiny payloads mean the
  decoder is broken, not that the client is quiet (P249 §7.3).
- **Must not** guess a value into existence: no fabricated ids, no "probably 7001", no assumed linktype.
- **Must not** overwrite a fixture or a golden file. `--out` is the only write path.
- **Must not** depend on dict/set iteration order — the same input must produce the same output byte for byte.
- **Must not** hardcode a capture's expected numbers in the decoder; the expectations live in `verify` only.

## 6. Design decisions

| Decision | Rejected | Why |
|---|---|---|
| Coverage as the primary output | "messages found" | Message count is not a measure of correctness; a dropped 6 KB `SC_Guns` barely moves the count |
| Hole-tolerant walk with overlap stitching | Linear `expect` pointer | One lost segment abandoned 6.4 KB of a 6.5 KB session (P237) |
| Epoch split on sequence restart | One stream per 4-tuple | Produced garbage ids (1, 302, 49,917) that read like findings |
| Detect encapsulation, don't configure it | A `--linktype` flag | The wrong flag was set three times; the IP nibble cannot be wrong |
| Dedupe by TCP seq before counting | Trust pktmon's packet count | ~4× inflation made tool-to-tool comparisons meaningless |
| `--expect id:path` known-answer assertions | Compare against the tool's own previous output | Self-consistent garbage passes that test — that is precisely what generation 3 did |

## 7. Test plan

Run `verify` before believing any new decode. Expectations live in `gf2cap.py`'s `EXPECT` and each corrected one
carries a `note` explaining the change.

| Fixture | Assertion (measured, P271) | Result |
|---|---|---|
| `steam6.pcap` | server→client **100 %**, **345,694 B / 241 messages / 133 encrypted**, `SC_Guns` (11101) byte-identical to `golden/msg_11101_0.bin` | ✅ 5/5 |
| `steam7.pcap` | full decode; `SC_GunTalentLvUp` (11117) byte-identical to `golden/msg_11117_0.bin` | ✅ 3/3 |
| `steam8.pcap` | full decode, 242 server messages, `SC_Guns` present — **the old "no game ids beyond keepalives" claim was wrong**: this is a full session | ✅ 3/3 |
| `steam9.pcap` | **100 % coverage, 253 server messages, 0 holes, exit 0** — not partial. The gap was reassembly, not framing | ✅ 2/2 |
| `retail6.pcap` | 100 % coverage and `SC_DormInfo` (11627) decodes to exactly `0a 00` — not lossy | ✅ 2/2 |
| `mica-pull.pcapng` | `MsgScGachaAcquirement` (10402) present | ✅ 1/1 |
| `retail3.pcap` | server 347,480 B / 250 messages / 137 encrypted | ✅ 3/3 |
| `dw.pcap` | the 2.7 battle: one `SC_StageInto` (10307) | ✅ 3/3 |
| `steam3.0-5388-battle.pcap` | 65 messages, `SC_StageInto` ×2, `SC_StageStart` ×2, 100 % | ✅ 4/4 |
| `steam3.0-5388-stage-result.pcap` | 44 messages, `CS_StageResultNext` ×2, one carrying gzip | ✅ 4/4 |
| `steam3.0-5388-cafe-dorm.pcap` | 71 messages (73 packets), 45 ids, 100 % | ✅ 4/4 |
| **`steam6-hole.pcapng`** | `steam6` with one 1,424 B server segment removed at byte 172,195: exactly **1 lost span of 1,424 B at 172,195**, server messages ≥ 230, coverage ≥ 90 % | ✅ 5/5 |

## 8. Open questions

- ~~**Is `steam9` a framing difference or a reassembly failure?**~~ **Answered (P271): reassembly.** The same
  344,710 B server stream decodes at 100 % with 0 holes once the walk dedupes by sequence, splits epochs and
  tolerates holes. No framing variant is needed, and `framing.py` is no longer on the critical path.
- **Do we need a merged-capture mode?** Still open, but less pressing: with 0 holes on every fixture, merging two
  captures to fill holes has no demonstrated use yet.
- ~~**Where does `retail6`'s lossiness come from?**~~ **Answered (P271): it was the old decoders.** The fixture
  decodes at 100 % and its `SC_DormInfo` is intact.
- ~~**Hole tolerance has never run on real data.**~~ **Answered (P272):** `steam6-hole.pcapng` removes one
  1,424 B segment from a real 345,694 B retail stream. The tool reports the loss at exactly byte 172,195 with
  exactly 1,424 B, recovers every message after it, and loses only the one 26 KB message the hole cut in half
(241 → 240 messages, coverage 92.4 %). Asserted permanently in `EXPECT`.
- **New:** only a *single* known loss has been exercised. Concurrent loss, loss inside a small message, and
  loss spanning an epoch boundary are untested. The epoch split (sequence restart beyond 1 MB) is likewise
  still a heuristic that no fixture exercises.

## 9. Links

- Wire format: [`docs/gf2_encryption_logic.md`](../gf2_encryption_logic.md) (with the `/255` correction)
- Capture recipe: [`docs/how-to-capture.md`](../how-to-capture.md)
- Framing follow-up: [`docs/tools/framing.md`](framing.md)
- Fixtures: [`docs/tools/captures.md`](captures.md)
- Audit: P205 (length masking), P227 (linktype), P237 (holes), P239 (the open gap), P249 (the XOR fix)
