# `framing` — framing hypothesis sweep

## 1. Status

**spec — deprioritised** (re-checked 2026-10-29, P279). Documented in Phase 264, never implemented, and the
question it was designed to answer closed in P271: `gf2cap` decodes the gap stream at **100 % coverage** —
`steam9` server→client, 344,710 B, 253 messages, 0 lost spans. The tool stays specified for the next time a
stream stops short; it is not built, and nothing cites it as evidence.

Folder: [`tools/framing/`](../../tools/framing/README.md)

## 2. Why it exists

There is exactly **one** open decoder gap left in this project, and it has been open since P239:

> `steam9`'s server→client stream is 344 KB and contiguous — zero pktmon drops — but the walk stops after 2–4
> messages and everything after the first hole is lost.

**Closed in P271/P272: the second reading below was right.** The bytes were fine; the decoder's reassembly was
not. `gf2cap streams steam9.pcap` now reports `344,710 B · 253 msgs · coverage 100.0% · 0 lost span(s) · 0
unparsed span(s)`, and hole tolerance was proved against a fixture with a known 1,424 B loss. So this tool's
premise — an underived 2.0-era framing variant — is unsupported, which is why it was deprioritised rather than
written. It remains the right instrument if a future build stops short: one sweep still distinguishes
"framing" from "reassembly" instead of costing another decoder generation.

Two documents disagree about what that means:

| Reading | Source | Implication |
|---|---|---|
| "Those messages use a 2.0-era framing variant that has not been derived yet" | [`docs/how-to-capture.md` §5](../how-to-capture.md) | a **framing** problem: a different header/length rule |
| "The capture is clean at the packet level, so the holes are in this decoder's reassembly" | audit P239 | a **reassembly** problem: same framing, broken TCP stitching |

Both cannot be right, and the honest position today is that nobody has distinguished them. Hand-writing a
seventh decoder variant to guess is how the last four generations were spent. This tool exists to make the
question an experiment: enumerate the plausible framings, score each against the real bytes, and report which
one tiles the stream — or report that none does, with the offset where every candidate dies.

## 3. Interface

```text
python tools/framing/framing.py sweep <capture> [--stream server|client|both] [--top 5] [--json]
python tools/framing/framing.py sweep <capture> --at <offset> [--context 64]   # hexdump around a stop point
python tools/framing/framing.py variants                                        # list the search space
```

Output is a ranked table, always with the control stream included for comparison:

```text
stream  7016→9033  (client→server, 2,340 B)
  #1  hdr5 len=BE mask=[enc,0] enc>>8  tiles 1 run  2,340 B / 2,340 B   100.0%   ids 12   ◀ documented framing
  #2  hdr5 len=BE mask=none            tiles 1 run    218 B / 2,340 B     9.3%   ids 3
  ...
  #7  hdr4 len=LE mask=[enc,0]         tiles 0 runs        0 B             0.0%

stream  12556←7001  (server→client, 344,096 B)
  best: #1  run 1  3,904 B (1.1%)  STOP at offset 3,904 — body length 344,096 needs 2 bytes, header claims 901
        next 8 bytes: 00 00 85 03 43 28 81 03 …          ← every variant stops at the same offset
```

Exit: `0` exactly one variant covers ≥ 99 % · `1` a variant wins on a prefix but stops (report the stop offset —
this is a **reassembly** verdict, hand it back to `gf2cap`) · `2` nothing tiles, or the control failed.

## 4. Invariants

- **Must run the control first and refuse to report otherwise.** The sweep must independently rediscover the
  documented framing on `steam6` (5-byte header, big-endian length, `[enc,0]` mask, `enc = bodyLen >> 8`). A
  sweep whose own control fails is measuring noise.
- **Must score by bytes covered, not messages found.** Message count rewards fragmentation; a variant that
  decodes one 26 KB message has covered more of the truth than one that decodes forty 8-byte keepalives.
- **Must not call a variant "correct" on tiling alone.** A 5-byte-header variant will tile some byte stream by
  chance. The tie-break is semantic: at least one decoded payload must satisfy a known-shape assertion (a
  zero-length payload at an id that is documented zero-length, `CS_EnterDorm` = `08 <gunId>`, or a golden
  byte-match from `tools/captures/golden/`).
- **Must not modify the capture**, and must not write into `tools/captures/`.
- **Must be deterministic** — same input, same ranking, byte for byte.
- **Must not conclude "the client does not send X"** from a failed sweep. It concludes "no framing in this
  search space tiles this stream", which is a statement about the search space.

## 5. Design decisions

| Decision | Rejected | Why |
|---|---|---|
| Enumerate and score | Write another decoder | Four generations were written by guessing; none of them was compared against the others |
| Report the first-failure offset for every variant | Report only the winner | When nothing wins, the offsets are the finding: if all candidates die at the same byte, it is a hole; if they die at different bytes, it is framing |
| Semantic tie-break required | Rank purely by tiling | Tiling is necessary, not sufficient — a wrong framing can tile a stream by construction |
| Control stream compulsory | Sweep the hard capture directly | Without the control there is no evidence the sweep can find a known answer at all |
| Hand the stop-offset result back to `gf2cap` | Patch `gf2cap` from inside the sweep | Each tool gets one job; the decoder owns reassembly, this tool owns the hypothesis space |

## 6. The search space (v1)

| Axis | Values |
|---|---|
| header length | 4, 5, 6 bytes |
| sequence id | u16 LE, u16 BE (and "absent") |
| body length | u16 BE, u16 LE |
| mask | `[enc,0]`, `[0,enc]`, repeating over 2 bytes, none |
| `enc` derivation | `bodyLen >> 8`, `bodyLen / 255`, independent byte |
| body content | packets tile exactly · packets + 1-byte trailer · one extra packet header at the end |
| main-message coalescing | one header per message · merged: `seq` repeats before the body ends |

That is 3 × 2 × 2 × 4 × 3 × 3 = 432 combinations per stream, each walked to its first failure — cheap, and it
can never be less thorough than a human with one hypothesis.

## 7. Test plan

| Test | Expected |
|---|---|
| Control: `sweep steam6.pcap` | `#1` is the documented framing, ≥ 99 % coverage on the server→client stream — **and the documented framing must emerge from the data, not be hardcoded** |
| Control: `sweep dw.pcap` | the documented framing wins; the 901-byte `SC_StageInto` body with `enc = 3` is among the messages covered |
| `sweep retail6.pcap` | wins with the documented framing, exit `1` (lossy capture, holes expected) |
| `sweep steam8.pcap` | wins with near-zero coverage — a **control against over-fitting** |
| `sweep steam9.pcap` | the verdict the project actually wants; either a winning variant (framing problem) or a common stop offset (reassembly problem) — recorded either way, exit `1` or `2` |
| Synthetic negative | re-frame `steam6`'s stream with a deliberately wrong mask; the sweep must **fail** to claim ≥ 99 % |

## 8. Open questions

- **How many axes is enough?** v1 covers header shapes and length rules. If nothing tiles, the next axes are
  chunk-level framing (a main header per `socket.Write` chunk, 1,024 B) and the possibility that the 344 KB
  stream carries a **different message family** on the same socket rather than GF2 main messages at all.
- **Does `steam9` need two captures?** P239 proposes merging two sessions of the same login so holes differ.
  That is a `capture`-side task, and it only becomes worth doing once the framing verdict is known.
- **Reassembly authority.** If the verdict is "reassembly", `gf2cap`'s overlap stitching must be built before
  anything else on this path; the sweep should then be re-run as a regression.

## 9. Links

- Decoder: [`docs/tools/gf2cap.md`](gf2cap.md)
- Fixtures: [`docs/tools/captures.md`](captures.md)
- Wire format + the `>>8` correction: [`docs/gf2_encryption_logic.md`](../gf2_encryption_logic.md)
- Known gap: [`docs/how-to-capture.md` §5](../how-to-capture.md)
- Audit: P239 (the gap), P227 (the framing that does work), P249 (the decoder defect that hid it)
