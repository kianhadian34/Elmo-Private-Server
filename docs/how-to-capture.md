# How to capture and decode GF2 Exilium traffic

Everything here is written from captures that actually worked on this machine, and each rule exists because
ignoring it produced an empty or unreadable capture.

---

## 1. The recipe

```bash
# 1. find the tunnel component id (it changes whenever v2ray restarts)
pktmon component list | grep -i "Xray Tunnel"        # -> e.g. "67  wintun.sys  Xray Tunnel"

# 2. clear any old filters and start a full-packet capture on that component only
pktmon stop
pktmon filter remove
pktmon start --capture --comp 67 --pkt-size 0 --file-size 2048 -f steamN.etl

# 3. ... let the client do the thing you want to observe ...

# 4. stop and convert
pktmon stop
pktmon etl2pcap steamN.etl -o steamN.pcap
```

`etl2pcap` should report `Packets total: N` with `Packet drop count: 0` and `Packets formatted: N`. If
`Packets total` is 0, the capture matched nothing — see the failure table in §6.

### Why each flag matters

| Flag | Why |
|---|---|
| `--comp <id>` | Captures one interface. The TUN adapter is the only place the game's plaintext exists — see §3. |
| `--pkt-size 0` | Full packets. The default 128 bytes truncates payloads and every message fails to parse. |
| `--file-size 2048` | MB cap; a 1-minute login session is ~6 MB. |
| no `-i` / `-p` filter | Prefer no filter. Filters are how captures silently return zero — see §6. |

---

## 2. Verify the capture is alive BEFORE asking anyone to act

Never ask for an in-game action until the counters prove traffic is flowing:

```bash
pktmon counters | grep -i "Xray"
```

Rx/Tx packet counts must move. Baseline right after start, check again 30 s later. If they are static, nothing is
arriving and no amount of clicking will help.

Capture the **login**, not a static screen. Login is the one phase guaranteed to produce a burst. A fully idle
screen (e.g. the Remoulding Core page) sends nothing at all: an armed capture of it returned 4,529 packets and only
keepalives.

---

## 3. Where the traffic lives

The game client talks plaintext to the game socket, but under V2Ray **TUN** the client connects to the tunnel
interface (`172.18.0.1`), and what leaves the physical NIC is an encrypted tunnel. So:

- Capture on the **TUN component** (`wintun.sys / Xray Tunnel`). That is the only place the game protocol is visible.
- Capturing "all components" also works but mixes in browser traffic — that is what caused 884 drops and a 6.5 KB
  fragment of a whole session.
- `pktmon` records each packet ~4×, so reassembly MUST dedupe by TCP sequence.

---

## 4. Converting and decoding

Reference decoder scripts live in `scratch/p153/` (outside the repo):

| Script | Purpose |
|---|---|
| `anchored_decode.py` | Anchored linear decode: finds a valid chain of messages (seq increments, bodies tile), then walks. |
| `run_decode.py` | Same, but splits the stream into contiguous runs first, so one damaged message does not kill the rest. |
| `find_core_value.py` | Value-based search (doll id / core id / level marker) — finds records even when the framing is unknown. |
| `gf2cap.py` | Original decoder, handles the bare-IPv4 case. |

### The framing

```
main message : [seq u16 LE][bodyLen u16 BE][encrypt u8][body]
body         : concatenated packets [msgId u16 LE][msgLen u16 LE][payload]
```

Two rules that must both be applied or everything desynchronises:

1. **Bare IPv4, not Ethernet.** The TUN adapter emits bare IPv4 frames while the pcapng interface claims linktype 1
   (Ethernet). Trust the IP-version nibble at offset 0, not the linktype. Reading bytes 12–13 as an ethertype makes
   `0xac12`/`0xac41` look like protocols and yields zero streams.
2. **XOR-masked length.** When `encrypt != 0`, the big-endian `bodyLen` is XOR-masked with `[encrypt, 0]`:

   ```python
   hi, lo = blob[pos+2], blob[pos+3]
   if enc:
       hi ^= enc
   blen = (hi << 8) | lo
   ```

   Skipping this desyncs at the first encrypted message.

Decode output you can trust: retail's login session (9,193 packets) yields ~70 message ids and decodes completely.

---

## 5. Large payloads — solved; use `tools/gf2cap`, not the scratch scripts

This section used to say large server→client payloads "do not decode with the framing above" and that the 344 KB
stream stopped after ~4 messages on an underived 2.0-era variant. **That was the decoder, not the capture** (P271):
`python tools/gf2cap/gf2cap.py decode steam9.pcap` reports `344,710 B · 253 messages · coverage 100.0% · 0 lost
span(s)` and exit 0. Hole tolerance was then proved against a fixture with a known 1,424 B loss (P272).

The recipe below still explains the wire format, but the decoder to use is `tools/gf2cap/gf2cap.py`, and the scripts
this document named (`scratch/p153/*.py`) are historical — they lived in a directory that is pruned, which is why six
generations were written. `python tools/gf2cap/gf2cap.py verify <capture>` is the accepted check before any capture is
cited as evidence.

## 6. Failure table — every way a capture has silently failed here

| Symptom | Cause | Fix |
|---|---|---|
| `Packets total: 0`, filter listed | `pktmon filter add -i <ip>` **silently matches nothing** without an address family | add `-d IPv4` |
| 0 packets, no filter | wrong port: retail moved its game socket off `7001` to `7010`, `7013`, `7014` | do not filter by port |
| 0 packets, filter correct | the client held **no game socket** at that moment (title screen / disconnected) | check `netstat -ano \| grep <pid>` first |
| Capture runs but only keepalives | the screen was static and sends nothing | capture login, or an action that transmits |
| `'97' is not a valid component Id` | the TUN component id changes on every v2ray restart | `pktmon component list` before each capture |
| `-c 97` does nothing | `-c` means `--capture`; the component selector is `--comp` | use `--comp` |
| ~4× duplicate payloads | pktmon records each packet several times | dedupe by TCP sequence |
| Every payload looks like garbage | 128-byte truncation, or bare-IPv4 misparse, or missing XOR length | see §4 |
| 884 drops, 6.5 KB of a session | capturing all components (browser noise) | capture `--comp <TUN id>` only |

---

## 7. Verifying a capture is worth keeping

Before drawing conclusions from a capture, confirm it contains something:

```bash
python anchored_decode.py steamN.pcap | head -40
```

- `<N> messages, distinct ids: <list>` — decoded.
- 0 packets, or zero messages → discard it; do not reason from it.

**Never** conclude "the server does not send X" from a capture unless that capture decoded fully **and** contained
the same entity (the same account, the same doll). A partial decode proves nothing about absence: that mistake
produced a wrong audit entry that had to be retracted.

---

## 8. Capture inventory (this investigation)

| File | Packets / drops | Decoded | Contents |
|---|---|---|---|
| `steam6` | 9,193 / 0 | full | Retail login: ~70 ids, `SC_DormInfo` (215 B), `SC_GunWeapons`, counters |
| `steam7` | 19,252 / 0 | full | Helix node unlock, `CS_GunLevelUp`, `CS_EnterDorm`, counter pushes |
| `steam8` | 4,529 / 0 | yes, empty | Idle Remoulding screen — keepalives only |
| `steam9` | 34,467 / 0 | partial | Same account with Vector's core at Lv.60; large-message framing gap |
| `steam3` | 1,040,358 / 884 | partial | ExitLag session, lossy, superseded |
| `retail6` | — / lossy | partial | Older capture; `SC_DormInfo` = `0a 00` (account had no dorm dolls) |
