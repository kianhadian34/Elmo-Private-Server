# `tools/framing/` — framing hypothesis sweep

**Status: spec. Not implemented.** Document: [`docs/tools/framing.md`](../../docs/tools/framing.md).

When a stream does not decode, this tool answers *why* instead of inviting a seventh decoder variant. It
scores framing hypotheses against one capture and reports the variant that tiles the stream, with the first
failure offset when none does.

```text
python tools/framing/framing.py sweep <capture> [--stream server|client|both] [--top 5]
python tools/framing/framing.py sweep <capture> --at 344000 --context 64   # hexdump around a stop point
```

Sweep space: header length 4/5/6 · length big/little endian · mask `[enc,0]` / `[0,enc]` / repeating / none ·
`>>8` vs `/255` · packets-tile vs extra trailer · coalesced main messages.

Its first test is a control: the sweep must independently rediscover the documented framing on
`tools/captures/steam6.pcap`, which is already known to decode fully. Only then is its verdict on `steam9.pcap`
worth reading — and `steam9` is the one open decoder gap in the project
([`docs/how-to-capture.md` §5](../../docs/how-to-capture.md), P239).
