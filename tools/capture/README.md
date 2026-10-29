# `tools/capture/` — capture preflight / postflight

**Status: spec. Not implemented.** Document: [`docs/tools/capture.md`](../../docs/tools/capture.md).

One command that arms a retail/emulator capture session and refuses to produce a worthless one.

```text
python tools/capture/capture.py arm      # checks + starts pktmon, prints READY + writes a marker file
python tools/capture/capture.py stop     # etl2pcap + verdict: usable / empty / lossy / tls-only
python tools/capture/capture.py probe    # readiness only, starts nothing
python tools/capture/capture.py mark "dorm screen"   # timestamped screen marker for later slicing
```

Exit codes: `0` usable, `1` usable-but-degraded (drops, or one direction missing), `2` refused / not usable.

It exists because eleven separate silent failures of this exact kind are already catalogued in
[`docs/how-to-capture.md` §6](../../docs/how-to-capture.md): `pktmon filter add -i <ip>` needs `-d IPv4`,
`--comp` is not `-c`, the TUN component id changes on every V2Ray restart, the game port is not fixed,
`pktmon` does not see loopback traffic that the system proxy is absorbing, and a 128-byte `--pkt-size`
truncates every payload.
