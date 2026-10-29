# `capture` — capture preflight / postflight

## 1. Status

**verified, 29 assertions passing 2026-10-29 (P265–P268).** Proven end to end on a live retail
session (P267) and hardened against long-session volume (P268). Steam retail is an accepted capture target
(passive observation only); the adapter is chosen from the route the game traffic actually takes; and the
refusal message names the process absorbing a loopback session.

**Still unverified: a real capture of game traffic.** Every path up to and including a live pktmon capture is
proven, but no session has yet been captured end to end — the only client running was sitting at a title screen
whose game socket is relayed through ExitLag onto loopback (see §7).

Folder: [`tools/capture/`](../../tools/capture/README.md) · code: `tools/capture/capture.py` (stdlib only)

## 2. Why it exists

Captures in this project fail silently in at least eleven distinct ways, and each failure has already cost a
session. [`docs/how-to-capture.md` §6](../how-to-capture.md) is a table of them; the audit logs the incidents.

| Incident | Symptom | What it cost |
|---|---|---|
| `pktmon filter add -i <ip>` without `-d IPv4` (P237) | `Packets total: 0`, filter listed as valid | two arm/run cycles |
| `-c 97` used instead of `--comp 97` (P237) | `-c` means `--capture`; the component filter did nothing | one run |
| TUN component id remembered across sessions (P237) | `'97' is not a valid component Id` after a V2Ray restart | one run per restart |
| game port assumed `7001` (§6) | retail moved it: 7010, 7013, 7014, 7015, 7016, 7022 all observed | an empty capture read as "the client sends nothing" |
| no game socket at that moment (§6) | 0 packets; the title screen was still up | one run |
| static screen (P162, `steam8`) | 4,529 packets of keepalives, no protocol | a decode pass that correctly found nothing |
| `--pkt-size` left at 128 (§6) | every payload truncated, nothing parses | two runs and a false "framing differs" theory |
| system proxy on (P116, corrected P117) | TUN answered `200` with **0 bytes** while the server logged **0** requests | an empty body read as a server fault |
| full-machine capture (P237) | 884 drops, 6.5 KB of a session | a decode that "proved" absence |
| pktmon records each packet ~4× (P166) | every count is 4× the truth | tools disagreed on message counts |
| one lost segment (P237) | the linear decoder abandoned 6.4 KB of a 6.5 KB session | the wrong conclusion |

The pattern is always the same: **the capture looked like a result.** This tool's job is to make an invalid
capture impossible to mistake for a valid one.

## 3. Interface

```text
python tools/capture/capture.py probe     [--comp ID]              # read-only readiness report
python tools/capture/capture.py arm       [--comp ID] [--name LABEL] [--settle SECS]
                                          [--file-size-mb MB] [--wait-peer SECS] [--force]
python tools/capture/capture.py mark      "dorm screen" [--session DIR]
python tools/capture/capture.py status    [--session DIR]
python tools/capture/capture.py stop      [--session DIR] [--force]
python tools/capture/capture.py self-test [--verbose] [--plumbing] [--comp ID]
python tools/capture/capture.py arm --name L [--wait-peer N] [--no-filter] [--file-size-mb 4096]
```

| Exit | Meaning |
|---|---|
| `0` | usable: clean stop, 0 drops, game messages decoded on the right port |
| `1` | usable but degraded: drops, holes, TLS share, or counters unreadable — **label it partial** |
| `2` | refused / not usable: no client, loopback-only peers, 0 packets, TLS-only, no GF2 messages |

Sessions live **outside the repository** under `~/gf2-captures/<timestamp>-<label>/`:

```
session.etl     pktmon's own file (pre-allocated — its size is not readiness)
session.pcap    after stop
session.json    pid, image, client kind, reference_only, peer, port, component, counts, verdict
markers.jsonl   timestamped screen markers, one JSON object per line
```

`arm` refuses unless all of these hold, and names the failing one:

1. the shell is **elevated** (`pktmon start` requires it) — `IsUserAnAdmin`, not a failed attempt;
2. a `GF2_Exilium` process exists **and** is a capturable install — standalone Darkwinter, Steam retail, or CN
   (the last flagged reference-only). An unrecognised image is refused;
3. that pid holds an **established non-loopback** peer: 7000–7999 preferred, otherwise the lowest;
4. an adapter was resolved **in this run** — from the peer's **route** where possible (§5), else the tunnel;
5. no capture is already armed;
6. after starting, `pktmon counters` **moves** between two samples.

`--wait-peer N` waits up to N seconds for the game socket to appear before arming — arm first, log in second,
and the capture starts at the login instead of after it. The wait is for the *precondition*; it does not skip it.

## 4. Invariants

- **Must not** start a capture before the peer check passes. An armed capture with no traffic is the failure
  this tool exists to prevent.
- **Must not** inject into, patch, or launch any client — capturing is passive, and that is the only reason the
  Steam copy is allowed at all. A Steam capture is recorded `reference_only: true`; it is evidence about retail,
  never about the build we emulate.
- **Must not** let a CN install be read as Darkwinter: same directory shape, so it gets its own kind.
- **Must not** filter by a port it has not resolved from the live socket **in this run**. A port filter is now
  the default (`--no-filter` keeps everything) because a TUN capture is ~18 MB/s of almost entirely unrelated
  traffic; the port comes from the socket check in the same run, never from a stored value, and the postflight
  verdict (0 messages → unusable) is the safety net that catches a filter matching nothing. Precedent for the
  filter itself: P176 used `pktmon filter add game -t tcp -p 7001` for `dw.pcap`.
- **Must not** leave a filter installed after `stop`. A stale filter silently constrains the next, unrelated
  capture — the same class of failure as the tool's whole reason to exist.
- **Must not** read the `.etl` size as throughput, and **must not** read its not growing as failure. The log is
  allocated in **16 MB chunks** and only advances at a boundary, so a filtered session that captures a few kB sits
  at exactly 16,777,216 B for its whole life (16 packets captured, log never moved — P270). Growth *is* throughput
  once the volume exceeds a chunk (25.2 MB/s observed unfiltered); below it, absence of growth is **unmeasurable,
  not failed**. `arm` therefore reports `admission: UNPROVEN` and exits 0, and `stop`'s packet count decides.
- **Must not** treat `pktmon counters` as proof the filter admitted anything: it is the component's Rx/Tx
  (`9 Xray Tunnel Upper Rx 120,341 152,575,877 | Tx 59,972 2,404,452`), counted before filtering.
- **Must filter every port in the game band the client has open**, not the single peer that `check_peers` picked.
  A retail client can hold two at once (7011 **and** 7024 observed), and filtering one silently halves the capture.
- **Must keep the stale-filter check outside `if pktmon_running`** — an armed-but-dead session is precisely the
  state worth reporting, and nesting it inside that guard is how the first version never ran.
- **Must not** treat `All counters are zero.` as unreadable. It is zero — pktmon just prints no digits, and a
  regex that needs digits refuses a perfectly good idle capture.
- **Must not** read `pktmon counters` as proof the *filtered* stream carries traffic: under a port filter the
  counter tracks what the monitor sees, not what the filter admits (0 → 0 at an 8 s settle beside a `status`
  reading of 923 and a `USABLE` capture, P269). The postflight packet count is the real check, and `--settle`
  should outlast the moment the player starts sending.
- **Must not** call an idle client a broken decode: packets/second below ~2 with tiny payloads means *nothing was
  played*, which is a different report from *the payloads did not parse*.
- **Must not** use the default `--pkt-size`. Full packets, or nothing.
- **Must not** reuse a recorded component id across runs.
- **Must not** assume the tunnel is the right adapter — see §5.
- **Must not** compare connection states as strings: `Get-NetTCPConnection` serialises `State` as a **number**
  (`5` = Established, `100` = Bound). The peer check was blind for exactly this reason until P266.
- **Must not** read `pktmon status` loosely: `"Packet Monitor is not running"` contains the word *running*.
- **Must not** treat an unparseable result as a good one: unreadable counters, unreadable packet counts and an
  unresolved adapter are each their own reported state.
- **Must not** report `usable` with drops, >90 % TLS frames, or no GF2 message on the game port.
- **Must not** touch the firewall, the system proxy, the hosts file, the accelerator, or the client install. It
  reports those settings and names what to close; it does not change them.

## 5. Design decisions

| Decision | Rejected alternative | Why |
|---|---|---|
| Steam and CN are capturable, flagged `reference_only` | Refuse anything under `steamapps` | Pktmon is passive: reading packets neither injects nor modifies. P177's rule forbids injecting/launching the Steam copy, not observing it — and the retail Steam client is the reference source for captures |
| CN gets its own kind | Treat every `…\GF2 Game\` path as the standalone build | The two installs have identical directory shapes; conflating the publishers is this project's most repeated premise error |
| Pick the adapter from the peer's route (`Find-NetRoute`) | Tunnel-first | Measured on this host: the retail gate routes out the **physical** NIC (if2) while WireSock is idle — a tunnel-first default captures nothing and looks like a dead client |
| Name the process behind each loopback peer | Say "loopback" | Loopback is three different failures with three different fixes: our emulator (read the server log), xray (clear the proxy), ExitLag (close the accelerator). The tool now prints `127.0.0.1:9896 (ExitLag, pid 14068)` |
| `--wait-peer` | Ask the user to time their login | Arming before the login means the capture starts at the socket, not after it |
| Sessions outside the repo | Write into `tools/captures/` | A multi-GB exploratory capture must not be one `git add` away |
| `--plumbing` asserts an **unusable** verdict | A happy-path plumbing test | It exercises real pktmon and can never be mistaken for a real capture |

## 6. Verification — what was actually run (2026-10-29)

`self-test` → **29/29**: 5 `parse_ps` · 12 guards (path classification, state normalisation, loopback, adapter)
· 3 log-capacity (circular wrap headroom)
· 6 verdicts.

Three of those guards exist because the live runs found the checks were silently blind:

| Defect | Shape | Fixed by |
|---|---|---|
| `ps_json` searched for `[`, but `@(...)` emits a bare `{…}` for one object | process list always empty → "no client running" while one was | `parse_ps()`, 5 assertions |
| `pktmon status` matched `/running/` | "Packet Monitor **is not running**" read as running | positive-match with `not running` first |
| connection `State` compared as a string, but it is numeric (`5`, `100`) | peer list always empty → "no established TCP connection" on a client holding nine | `norm_state()`, 4 assertions |

`self-test --plumbing` (real pktmon, ~6 s, discarded):

```
adapter 60 — Intel(R) Ethernet Controller (3) I225-V
[PASS] parse_etl2pcap              {'packets': 5372, 'drops': 0, 'formatted': 5372}
[PASS] idle adapter is not usable   verdict=unusable (5372 frames, 25 ports, 0 GF2 msgs)
```

Live `probe` against the running Steam client, ExitLag active:

```
[PASS] process      pid 10540 [steam] …\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe
                    — Steam copy: reference capture only (never injected, patched or launched)
[FAIL] game socket  every established peer is loopback — 127.0.0.1:9896 (ExitLag, pid 14068),
                    127.0.0.1:8216, 127.0.0.1:8217, 127.0.0.1:4000 (xray, pid 26232).
                    … ExitLag is relaying this session: it listens on the loopback port the
                    client dialled and opens its own connection to a relay host, so the game
                    protocol never reaches an adapter. Close ExitLag for the capture run.
verdict: REFUSED (1 blocking) — arm would produce nothing usable
```

## 7. Open questions / not yet verified

- **No game traffic has been captured yet.** The blocker is environmental, not a defect: with ExitLag relaying,
  the client's game socket terminates at `127.0.0.1:9896` and ExitLag opens its own connections to
  `94.242.197.89:38255` / `103.253.37.2:50590`. The game protocol never touches an adapter.
- **Whether ExitLag is *ever* capturable** is open. `steam3` was an ExitLag session — 1,040,358 packets with 884
  drops — so some ExitLag mode does put readable traffic on an adapter; the mode in use here does not. Do not
  generalise from one mode.
- **The live `arm → mark → stop` round trip** is the remaining untested hop.
- **Loopback-only sessions with our own emulator** will always be refused, correctly: that traffic is already in
  the server log, and pktmon cannot see loopback.
- **pktmon counter format** is undocumented; `counters_sum()` sums the integers it sees and reports "unreadable"
  rather than zero.

## 8. Links

- Recipe and failure table: [`docs/how-to-capture.md`](../how-to-capture.md)
- Decoder it feeds: [`docs/tools/gf2cap.md`](gf2cap.md) — since P271 `quick_scan` is a thin adapter over
  `gf2cap`, and the private copy that used to live here (165 lines) is deleted. `capture.py stop` and
  `gf2cap decode` report the same numbers by construction, not by being kept in step by hand.
- Fixtures: [`docs/tools/captures.md`](captures.md)
- Audit: P116/P117 (TUN vs proxy), P161 (proxy env), P166 (TUN framing), P237 (the mechanical list),
  **P265/P266 (this tool)**
