# `tools/ntrlog/` — client and server log triage

**Status: verified (P280).** 15/15 self-test checks, including live checks against this host's
`Player.log`. It immediately produced two findings on logs we had already read by hand: the "Koleda"
exception signature also fires on a starter account without her, and `CS_StageInto` is sent twice with no
`SC_StageInto` in reply.
Document: [`docs/tools/ntrlog.md`](../../docs/tools/ntrlog.md).

```text
python tools/ntrlog/ntrlog.py fingerprint <Player.log> [--json] [--force]
python tools/ntrlog/ntrlog.py exceptions  <Player.log> [--kind exception|error|warning|all] [--top N] [--show N]
python tools/ntrlog/ntrlog.py diff        <a.log> <b.log> [--top N]
python tools/ntrlog/ntrlog.py server      <server.log> [--top N] [--storm N]
python tools/ntrlog/ntrlog.py verify
```

Exit: `0` clean · `1` findings (exceptions, unanswered requests, drift) · `2` refused.

Why it exists in one line: **two GF2 installs write the same `Player.log`** (last writer wins), so the first
question is always *which* install produced the file — `fingerprint` answers it from the install path, the
gate version and the channel id, and refuses to guess when a log contains more than one.

It is read-only, never rewrites a log, and derives signatures from exception type plus obfuscated frame
names so line numbers and `[0x...]` addresses do not split one bug into twenty.
