# `tools/replay/` — replay a captured request and diff the reply against retail

**Status: verified (P282).** 27/27 self-test checks, including a live round-trip against the running
emulator (SDK login → framed `CS_Sync` → `SC_Sync` carrying the pinned clock `1793349000`).
Document: [`docs/tools/replay.md`](../../docs/tools/replay.md).

The loop this closes: for any request we know what **retail** replied (it is in the capture) and previously
could only see what **we** reply by playing the game and reading a screenshot. Now:

```text
python tools/replay/replay.py list    tools/captures/steam9.pcap
python tools/replay/replay.py extract tools/captures/steam9.pcap --id 10130 --out fixtures/index/
python tools/replay/replay.py compare fixtures/index/10130-0003-req.bin ours.bin
python tools/replay/replay.py live    tools/captures/steam9.pcap --id 10130 --allow-state-change
python tools/replay/replay.py verify  [--live]
```

`live` proves identity by replaying the request: SDK login → TCP `127.0.0.1:7001` → `CS_Login` with the fresh
token → send the captured payload → read the paired `SC_*` → diff.

Exit: `0` success / match · `1` difference found · `2` refused or failed.

**Safety:** only `CS_Sync` (10105) is sent without `--allow-state-change`; anything else is refused, because
replaying a mutating request edits the live account. The tool never writes to a capture.
