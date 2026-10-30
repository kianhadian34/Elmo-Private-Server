# `replay` — send a captured request, diff the reply against retail

## 1. Status

**verified** — 2026-10-29, audit Phase 282. Code: [`tools/replay/replay.py`](../../tools/replay/replay.py).
Self-test: **39/39** (`replay verify`), **42/42** with `--live` against the running emulator.

## 2. Why it exists

Every reply-shape bug in this project was found the same way: guess a field, rebuild, relaunch the client, ask
a human to click something, read a screenshot. The Helix reply took an entire arc (`FKOIBNPGCME` holding the
point id instead of the level, plus a deprecated `Level` field), and the phantom-reward bug was found only
because a player noticed a second payout.

A capture already contains the answer: the client's request **and** retail's exact response. `gf2cap` can decode
both, `ntrlog` already pairs ids, and the emulator accepts framed requests. So the comparison can be a
command instead of a conversation.

## 3. Interface

```text
replay list    <capture>                            # exchanges: request id, reply id, sizes, answered count
replay extract <capture> [--id N] --out DIR         # request/response payload pairs + pairs.json
replay compare <retail.bin> <ours.bin> [--json] [--shape]
                                                    # bytes + keyed field diff, or structure only
replay script  <capture> [--ids 1,2] [--max N]      # a whole sequence on one connection
                [--allow-state-change] [--shape]
replay live    <capture> --id N [--index K]         # full round-trip against a running server
                [--host 127.0.0.1] [--port 7001] [--sdk https://127.0.0.1]
                [--token T] [--open-id ID] [--timeout S]
                [--allow-state-change] [--shape] [--verbose]
replay verify  [--live]                             # known-answer self-test
```

Exit `0` success / match · `1` difference found · `2` refused or failed.

**Framing** (`docs/gf2_encryption_logic.md`): bodies are plain protobuf; the only transform is the 2-byte
big-endian body length XOR-masked with `[encryptionByte, 0]`:

```text
[seq u16 LE][bodyLen u16 BE ^ enc][enc u8][ (rawMsgId u16 LE)(payloadLen u16 LE)(payload) ]...
```

**Live handshake**, in order: `POST /passport/mail_login` (no body — the server owns the credentials) →
`data.access_token` → TCP to the game port → `CS_Login` (10001) carrying `open_id` + the fresh token →
wait for `SC_Login` (10002) → send the captured request with the next sequence → read until the paired `SC_*`
arrives → compare.

## 4. Invariants

* **Must refuse to replay a mutating request** without `--allow-state-change`. Only `CS_Sync` is exempt.
  A replay is a real edit to the live account.
* **Must compare against retail, not against a previous run of ours.** The capture side is the reference.
* **Must never write to a capture** or to the client install.
* **Must pair by the enum, never by `id + 1`.** `CS_Login` 10001 → `SC_Login` 10002, but the offset is not a
  rule; `reply_id_for()` resolves `MsgCsX` → `MsgScX` through `MsgId.cs`.
* **Shape mode must be order-independent.** It compares the *set* of structural signatures per message, so a
  reordered list is the same shape and a differently-shaped item is not. Two earlier implementations compared
  entry #1 with entry #1 and produced differences that were pure ordering artefacts.
* **Must decompress before comparing.** `CS/SC_StageResultNext` are gzip on 3.0 (P269); comparing compressed
  bytes reports a difference for every stream. `unwrap()` inflates a `1f 8b` payload and the note says so.
* **Must not treat data as structure.** Repeat counts, entry membership, string contents and blob contents are
  excluded from the shape verdict: two accounts legitimately differ in what they hold.
* **Must not collapse repeated entries.** A nested repeated field is compared entry-by-entry, keyed by the
  entry id; an unkeyed comparison is reported as unkeyed rather than silently comparing only the last entry.
* **Must fail loudly on truncation.** A frame that does not tile exactly is refused, never partially parsed.
* **Must be safe for a locked account.** Login failure, missing `SC_Login` and timeouts are all refusals with
  the observed frames printed, not hangs.

## 5. Design decisions

| Decision | Rejected | Why |
|---|---|---|
| Reuse `gf2cap` for capture decoding | Parse pcap again here | `gf2cap` is verified (11/11 fixtures) and hole-tolerant; a second decoder is how six generations of bugs happened |
| Reuse `ntrtables.parse_fields` | New protobuf reader | Same argument; it already preserves repeats and classifies strings/nested/packed |
| Resolve reply ids through `MsgId.cs` | Assume `id + 1` | The enum is the authority; the offset happens to hold for many families, not all |
| Key nested repeats by an id field | Compare entry *i* with entry *i* | Entry order is not guaranteed and one missing entry would shift every subsequent comparison |
| Majority vote for the key field | Require the id on **every** entry | One malformed entry made the field "unkeyed" and collapsed 18 entries into one comparison — caught during the first live run |
| Uniqueness checked per side | Check across both payloads | Retail and our reply legitimately share ids; a combined check made every keyed field look non-unique (also caught live) |
| `--allow-state-change` gate | Replay anything | These are real requests against the real account |
| Shape = signature **set** per message | Shape = first item of each field | First-item comparison made `SC_Index` look broken (retail starts at index 181, we start at 10) when it is structurally identical |
| Counts excluded from the shape verdict | Counts as structural | `SC_Index` holds different numbers of dolls/stages per account; counting them as shape made every comparison fail |

## 6. Test plan

`replay verify` — 27 checks, 3 more with `--live`:

| # | Assertion |
|---|---|
| 1–3 | frame header is 5 B + body; seq little-endian; length big-endian when `enc = 0` |
| 4–5 | `parse_frame` round-trips, including an empty payload |
| 6–7 | `enc` masks the high length byte; the masked frame parses back |
| 8 | multi-byte body is consistent with `enc == len >> 8` |
| 9–10 | truncated frame refused; oversized payload/body refused with a message, not `struct.error` |
| 11–13 | `CS_Login`→`SC_Login`, `CS_StageInto`→`SC_StageInto`; an `SC_` id has no reply |
| 14–17 | comparison: identical, changed varint, extra field, missing field |
| 18–20 | nested repeats keyed by id; only the changed entry reported; sub-field named |
| 29–32 | gzip: same content at levels 1 and 9 matches; the note says gzip; shape uses the inflated payload; invalid gzip is passed through rather than crashing |
| 21–28 | shape: ignores values; sees varint→string; sees a missing field; ignores repeat count; ignores item order; sees a differently-shaped item; compares nesting recursively; identical payloads share one signature |
| 21–23 | battle capture: ≥15 exchanges, `CS_Sync` answered (8 B), `CS_StageInto` answered (4,326 B) |
| 24–26 | `steam9`: `CS_Index` present, empty request, retail `SC_Index` = 14,442 B |
| 27 | committed captures present |
| 28–30 | live: SDK login issues a token, `CS_Sync` answered by `SC_Sync`, payload carries a timestamp |

## 7. Open questions

* **Which requests are safe to replay?** Only `CS_Sync` is on the allow-list. Reads (`CS_Index`, `CS_Guns`,
  `CS_Items`) are almost certainly idempotent but are not classified as such — the split is by name heuristics
  or a hand-maintained list, and neither exists yet.
* **Account-dependent replies will never match byte-for-byte** — use `--shape` for those. On `SC_Index` it
  reports **MATCH** (3 identical signature sets), which is the honest reading: the 14,442 B / 7,918 B gap is
  account data, not a protocol difference. What `--shape` cannot say is whether a *value* means the right
  thing — that still needs the field semantics.
* **Sequence handling is minimal** — login uses seq 1, the request seq 2. The server echoes the client seq;
  nothing depends on monotonicity today, but a replay of a session fragment would.
* **`script` is a smoke test, not a per-request verdict.** A stateful handler answers differently as the session
  evolves and one timeout desynchronises the rest; `StageRecord` showed 12/17 "differences" in sequence and 1/4
  when replayed per-id from a fresh session. Use `live --id N --index K` for a verdict on one request.
* **`script` sends only `CS_Sync` by default.** With `--allow-state-change` it replays the capture's whole
  request order on one connection; the state it leaves behind is the state the capture's requests produce, which
  is not necessarily coherent (the capture's account differs).
* **Gzip is detected by magic only.** A payload compressed with something else (or a truncated stream) is compared
  raw with a note; the client's compressor options are not modelled.

## 8. Links

* [`docs/gf2_encryption_logic.md`](../gf2_encryption_logic.md) — framing and the `>>8` correction.
* [`docs/tools/gf2cap.md`](gf2cap.md), [`ntrtables.md`](ntrtables.md), [`ntrlog.md`](ntrlog.md) — the tools this one composes.
* Fixtures: [`tools/captures/`](../../tools/captures/README.md) (`steam9.pcap` carries `CS_Index`/`SC_Index`).
* Audit: P282 (this tool), P238/P240 (the reply-shape bugs it would have caught).
