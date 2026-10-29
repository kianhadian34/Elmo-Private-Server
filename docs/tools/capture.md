# `capture` — capture preflight / postflight

## 1. Status

**spec** — documented 2026-10-29 (audit Phase 264). Not implemented. Nothing may cite its output as evidence
until it is implemented and its own self-test passes.

Folder: [`tools/capture/`](../../tools/capture/README.md)

## 2. Why it exists

Captures in this project fail silently in at least eleven distinct ways, and each failure has already cost a
session. This is not a theory: [`docs/how-to-capture.md` §6](../how-to-capture.md) is a table of them, and the
audit logs the incidents behind it.

| Incident | Symptom | What it cost |
|---|---|---|
| `pktmon filter add -i <ip>` without `-d IPv4` (P237) | `Packets total: 0`, filter listed as if valid | a whole arm/run cycle, twice |
| `-c 97` used instead of `--comp 97` (P237) | `-c` is `--capture`; the component filter silently did nothing | one run |
| TUN component id remembered from a previous session (P237, §6) | `'97' is not a valid component Id` after every V2Ray restart | one run per restart |
| game port assumed to be `7001` (§6) | retail moved it: `7010`, `7013`, `7014`, `7015`, `7016`, `7022` all observed | an empty capture read as "the client sends nothing" |
| game had no game socket at that moment (§6) | 0 packets; the title screen was still up | one run |
| screen was static (P162/P237, `steam8`) | 4,529 packets of keepalives, no game protocol | a decoder pass that found nothing, correctly |
| `--pkt-size` left at the 128-byte default (§6) | every payload truncated, every message unparseable | two runs, plus a false "framing is different" hypothesis |
| capture taken with the system proxy on (P116, corrected in P117) | TUN answered `200` with **0 bytes** for `https://127.0.0.1/…` while the server logged **0** requests | the empty body was read as a server fault |
| full-machine capture instead of one component (P237) | 884 drops, 6.5 KB of a session | a decode that "proved" absence |
| pktmon records each packet ~4× (P166) | every count is 4× the truth | message-count comparisons between tools disagreed |
| single lost segment (P237) | the linear decoder abandoned 6.4 KB of a 6.5 KB session | the wrong conclusion that the stream could not be decoded |

The pattern is always the same: **the capture looked like a result**. The tool's job is to make an invalid
capture impossible to mistake for a valid one.

## 3. Interface

```text
python tools/capture/capture.py probe            # readiness report only; starts nothing
python tools/capture/capture.py arm  [--name N]  # validate, start pktmon, prove traffic, write marker file
python tools/capture/capture.py mark "text"      # append a timestamped screen marker
python tools/capture/capture.py stop             # stop, etl2pcap, verdict, print the one-line summary
python tools/capture/capture.py status           # current session: file size, counters, drops, duration
```

| Exit | Meaning |
|---|---|
| `0` | usable: capture stopped cleanly, 0 drops, both directions present, game protocol ids seen |
| `1` | usable but degraded: drops > 0, or one direction missing — **label it partial in any write-up** |
| `2` | refused / not usable: no game socket, no non-loopback peer, 0 packets, TLS-only, or a validation step failed |

`arm` refuses unless **all** of these hold, and names the failing one:

1. a `GF2_Exilium` process exists **and** its image path is under the standalone install (never `steamapps`);
2. that pid holds at least one **established non-loopback** TCP connection — i.e. there is game traffic to see;
3. the TUN component id was resolved **in this run** from `pktmon component list`;
4. `pktmon status` shows a running session and `pktmon counters` moves between two samples 30 s apart;
5. a written marker file exists, so screen slices are possible afterwards.

`stop` computes the verdict from: `etl2pcap`'s `Packets total` / `Packet drop count`, a **port histogram**, and
a first-pass id histogram from `gf2cap`. A histogram dominated by `443` exits `2` with "went out over TLS —
nothing decodable".

## 4. Invariants

- **Must not** start a capture before step 2 passes. An armed capture with no traffic is the failure this tool
  exists to prevent.
- **Must not** filter by port by default. Ports move between sessions; filtering is what silently matched nothing.
- **Must not** use the default `--pkt-size`. Full packets, always.
- **Must not** reuse a recorded component id across runs.
- **Must not** report `usable` when either the drops counter is non-zero or only one direction is present.
- **Must not** leave a session, filter or file handle behind — every refusal path stops what it started.
- **Must not** touch the firewall, the system proxy, the hosts file, or anything inside the client install.
  It reports those settings; it does not change them. (P92's egress rule and P161's proxy clearing stay
  hand-managed.)

## 5. Design decisions

| Decision | Rejected alternative | Why |
|---|---|---|
| Discover the port from the live socket table | Hardcode `7001` | Every observed port is in the audit; `7001` is only one of them, and the retail socket moved mid-project |
| Resolve the TUN component id per run | Store it in config | It changes on every V2Ray restart |
| Refuse when the game has only loopback peers | Warn and continue | With the system proxy absorbing loopback, pktmon sees nothing, and the resulting file is *indistinguishable* from "the client is idle" |
| Marker file with screen labels | Ask the user to note the clock time | The P237 write-up depends on slicing a 250-packet stream by screen; manual timestamps drift by minutes |
| Verdict from counters + histogram, not file size | Trust the `.etl` size | The file is pre-allocated at ~16 MB the instant the session starts |
| One component, not the whole machine | Capture all components | 884 drops in one minute of browser noise (P237) |

## 6. Test plan

| Test | Expected |
|---|---|
| `probe` with no game running | exit `2`, reason "no GF2_Exilium process" |
| `probe` with the client at the title screen | exit `2`, reason "no established non-loopback peer" |
| `probe` with a live session | exit `0`, prints pid, port, component id, peer count |
| `stop` on a hand-made 5-packet truncation | exit `1`, "drops/truncation" |
| `stop` on a synthetic 443-only pcap | exit `2`, "went out over TLS" |
| `arm` then `stop` with no client traffic | exit `2`, "0 game messages" |

The last three need no live client: synthetic `.pcap` files are generated by the test harness, so the verdict
logic is provable without spending a user session.

## 7. Open questions

- **Elevation.** `pktmon start` needs an administrator shell; the project's terminal runs unprivileged. Either
  the tool detects and instructs, or it is invoked through an elevated wrapper — to be decided before
  implementation, because a tool that silently fails on permission is the same class of bug it is fighting.
- **Loopback.** Confirmed by measurement that pktmon does not capture loopback (P116/P237). Whether a
  loopback-capable backend (raw socket on the host, or WinPcap/Npcap) is worth adding is open; the current
  answer is "run the client with the proxy cleared, through the launcher", which P161 already does.
- **pcapng vs pcap.** `pktmon etl2pcap` produces pcap; `mica-pull.pcapng` came from a different path. The
  decoder must read both (headless pcapng is already implemented in the old `pcapng.py`).

## 8. Links

- Recipe and failure table: [`docs/how-to-capture.md`](../how-to-capture.md)
- Decoder it feeds: [`docs/tools/gf2cap.md`](gf2cap.md)
- Fixtures: [`docs/tools/captures.md`](captures.md)
- Audit: P116/P117 (TUN vs proxy), P161 (proxy env), P166 (TUN framing), P237 (the mechanical list)
