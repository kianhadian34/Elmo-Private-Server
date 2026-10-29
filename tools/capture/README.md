# `tools/capture/` — capture preflight / postflight

**Status: verified (P267–P268).** Self-test 29/29, a real-pktmon plumbing run, and a live retail capture
(1.47 M packets, 0 drops, 100 % coverage). Live
`arm` against a standalone client is still unverified — see the document.
Document: [`docs/tools/capture.md`](../../docs/tools/capture.md).

One command that arms a retail/emulator capture session and refuses to produce a worthless one.

```text
python tools/capture/capture.py probe      # checks + readiness report, starts nothing
python tools/capture/capture.py arm        # validate, start pktmon, prove traffic, write a marker file
python tools/capture/capture.py mark "dorm screen"   # timestamped screen marker
python tools/capture/capture.py status     # what the armed session looks like now
python tools/capture/capture.py stop       # stop, etl2pcap, verdict
python tools/capture/capture.py self-test [--plumbing]   # 29 assertions; --plumbing drives real pktmon
python tools/capture/capture.py arm --name L [--wait-peer N] [--no-filter]
```

Exit codes: `0` usable, `1` usable-but-degraded (drops / holes / TLS share), `2` refused / not usable.
Sessions are written to `~/gf2-captures/<timestamp>-<label>/` — outside the repo on purpose.

It exists because eleven separate silent failures of this exact kind are already catalogued in
[`docs/how-to-capture.md` §6](../../docs/how-to-capture.md): `pktmon filter add -i <ip>` needs `-d IPv4`,
`--comp` is not `-c`, the TUN component id changes on every V2Ray restart, the game port is not fixed,
`pktmon` does not see loopback traffic that the system proxy is absorbing, and a 128-byte `--pkt-size`
truncates every payload.
