# `tools/gf2cap/` — capture decoder with a coverage verdict

**Status: verified (P271–P272).** 12/12 fixtures pass `verify`; decodes `steam9` at 100 % coverage and
proves hole tolerance against a fixture with a known 1,424 B loss.
Document: [`docs/tools/gf2cap.md`](../../docs/tools/gf2cap.md).

Decodes a `.pcap`/`.pcapng` into GF2 main messages and, unlike every previous generation, **refuses to be
believed when coverage is low**.

```text
python tools/gf2cap/gf2cap.py decode  <capture> [--port N] [--out DIR] [--stream ...] [--json] [--expect id:file]
python tools/gf2cap/gf2cap.py verify  <capture>         # the documented assertions for that fixture
python tools/gf2cap/gf2cap.py ids     <capture>         # per-id histogram, largest payload each
python tools/gf2cap/gf2cap.py streams <capture>         # 4-tuples, epochs, byte counts, holes
python tools/gf2cap/gf2cap.py dump    <capture> --id N    # schema-aware field tree (named by the .proto)

Exit: 0 ≥ 99 % coverage · 1 50–99 % (usable with holes, reported) · 2 below 50 % or a failed assertion.

It is also the decoder behind `tools/capture/capture.py`: that tool's private copy was deleted in P271, so
`capture.py stop` and `gf2cap decode` now report the same numbers by construction.
```

It is the tracked replacement for six scratch decoders (`gf2cap.py`, `decode_capture.py`, `final_decode.py`,
`decode_retail.py`, `decode_xor.py`, `resync.py`), and it takes the good parts of each: `pcapng.py`'s raw
IP/TCP extraction, `decode_xor.py`'s XOR-unmask and epoch split, `resync.py`'s hole tolerance.

The bug that forced it: `final_decode.py` read the big-endian body length **without** the XOR unmask, so every
message of 256 bytes or more — `SC_Guns` included — was silently discarded. That single defect hid the Helix
relog-restore field for four phases (P227 → P249).
