# Gacha and banners

> **Status: banners work and are deduplicated** — verified in game 2026-11-02. 45 dolls each carry one character
> banner and one weapon banner; 104 reruns are closed; the back catalogue is live again. Everything below was measured
> on the running standalone client, not inferred.

## 1. The banner table is client data

The Procurement rail is driven by the **client's own** `us/GachaData.bytes` — not by the server. The server reads the
same file (`GachaBannerTable.Path`, overridable with `ELMO_GACHA_TABLE`) only to know what exists.

| | |
|---|---|
| rows | **228 total** (was 219 before the 2026-11-19 table update), **207 modelled** (`type` 1-5) |
| path | `F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium_Data\LocalCache\Data\Table\us\GachaData.bytes` |

Row fields that matter:

| field | meaning |
|---|---|
| `f1` | banner id |
| `f4` | type — `1` standard dolls, `2` standard weapons, `3` character UP, `4` weapon UP, `5` other |
| `f7` / `f8` | `start` / `end` as unix seconds; `end = 0` means **permanent** (no window) |
| `f30` | featured **doll** on a character banner, as a decimal string (`"1060"`) |
| `f29` | weapon disclosure, `"5:10453,4:10452:11015:11023"` — the elite weapon after `5:` |
| `f17`, `f18` | **not ids.** Two distinct values across all 97 weapon rows; keying on them collapses every weapon banner into two groups |

**Visibility is the window.** A banner is drawn only while the client's clock sits inside `start…end`. That is why
`SC_GachaList` alone brought nothing back: naming a banner whose own window has closed does nothing.

## 2. What the server sends

| message | role |
|---|---|
| `SC_GachaList` (pushed once at login) | the **only** message that names banners. `GachaHandler.Served` = modelled ∧ (live ∨ permanent) |
| `SC_GetGachaCumulativeInfo` | one entry per banner plus any banner with progress rows — the counter/track map |
| `SC_Record.guarantee` + the draw reply | live pity counters, recomputed for every served banner after each pull |
| `CS_Gacha…` → bundle | draws; drops come from the client's own banner table (P151) |

A banner the server never names cannot be reached (P304), and a banner outside its window is not drawn even when named
(P379). Both halves are needed: **name it and open its window.**

## 3. Extending the windows

`scripts/patch-gacha-window.py` — P147's method, an in-place int64 write per banner.

```text
python scripts/patch-gacha-window.py --dry-run          # what would change
python scripts/patch-gacha-window.py                    # end = max(end + 2y, now + 2y); future starts pulled to now
python scripts/patch-gacha-window.py --dedupe           # close reruns (see §4)
python scripts/patch-gacha-window.py --restore <backup> # put a backup back
```

Measured effect on this client: **8 live → 194 live**. A literal `end + 2y` resurrects only 176 of 194 — the 18
banners that closed in early 2024 land back in mid-2026 and stay dead — so the tool applies a floor, not an offset.

The client must be **closed** while patching: it holds the file open and the write fails with `Permission denied`.
Restart the server too, or it keeps the table it read at boot.

**Which copy matters.** The patch targets the **client's** file, and that is also the file the server reads —
`GachaBannerTable.Path` defaults to `F:\Exilium Standalone Global\…\us\GachaData.bytes` (overridable with
`ELMO_GACHA_TABLE`), and the boot line `Gacha: 228 banners read from …` names it. The server's own
`Resources/Tables/us/GachaData.bytes` is a **separate copy** used for table loads; it does **not** decide `Served`. Keep
the two aligned anyway (`artifacts/table-backups/` holds the pristine one), because a tool that reads `Resources` will
otherwise report windows the running server never uses — the trap that made a background scan report Koleda's banner
"closed" at a pin where the server had it live.

### Two ways this corrupts the table

- **Every timestamp is a 6-byte padded varint** while a minimal encode is 5. Writing the minimal form shrinks the file
  by one byte per row and shifts every offset the header index points at. Encode with the original width (`0x80` on the
  last byte, then `0x00` padding).
- **A protobuf field offset points at the TAG byte**, not the value. Writing from `start` overwrites `0x40` and turns
  `end` into a stray field-18 blob — the table still parses, it simply has no end times, which reads as "0 live".

Both were hit and fixed on 2026-11-02; the tool now guards both. Backups: `<table>.pre-window-patch-<ts>.bak`,
`<table>.pre-dedupe-<ts>.bak`.

## 4. Dedupe — one character banner, one weapon banner per doll

Reruns are separate rows with the same rate-up. The rail drew each of them, so a doll with a rerun appeared twice
(character and weapon).

| type | key | |
|---|---|---|
| `3` character | `f30` — the doll | keep the **earliest** start |
| `4` weapon | elite weapon from `f29` (`5:(\d+)`) | keep the earliest start |

Every later row in the group gets `end = start - 1`, i.e. permanently not-live. Rows are not deleted: the data stays
and a rerun can be re-opened by extending its window again.

Result: **90 live banners = 45 character (45 distinct dolls) + 45 weapon**, 104 reruns closed, file length unchanged.

## 5. State after the 2026-11-19 patch day

| | |
|---|---|
| table | `us/GachaData.bytes` **228 rows**, 116,174 B — the client update replaced the file, so the window patch had to be re-run |
| window patch | `end = max(end + 2y, now + 2y)`, future starts clamped, then `--dedupe`; **200 rows extended, 121 reruns closed** |
| live banners | **99** at the `2026-11-19 17:30` pin (46 character, 46 weapon, 4 permanent, 3 other) |
| `SC_GachaList` | **96 ids** at login (payload 277 B, up from 10 B) |
| server | serves live banners only; the window patch is what restores the catalogue, and it must be **re-run after every client update** |

## 6. Open

- The 4 permanent banners (`end = 0`) are untouched by both modes; they have no window to extend.
- Weapon banners carry no `f30`; their doll is implied by the elite weapon in `f29`, so pairing a weapon banner to a doll
  relies on that disclosure staying in the same order.
- The server cannot add a banner the client's table does not contain — new banners need client data, not a message.
  The table *can* be edited, though: `scripts/gacha-add-banner.py` rebuilds it safely (§8).
- Whether the client will draw a **brand-new card** (a row it has never seen) is still open: one was built for
  Asteria with every field derived correctly, the server read it and named it in `SC_GachaList`, and the rail showed
  nothing. Editing a card that already exists works.
- The same "the client decides, not the server" boundary applies to **dolls**: Eagletta `1081` is complete in every table,
  grantable, and pushed in the roster, yet the client filters her out at every date pin (P506,
  [`asset-bundles.md`](asset-bundles.md)). Do not look for a banner or table fix for a doll the client will not draw.

## 7. The pull reply — what must be sent, and in what order

Six separate defects in this path all produced the same two symptoms (a blank doll rail and a doll stuck in
*Doll(s) Not Obtained*), so the contract is written down here rather than rediscovered (P503/P504/P561).

| Rule | Why it is not optional |
|---|---|
| **The drop list goes out before the roster.** | A duplicate conversion names the doll with no `item_num`. If it arrives after `SC_Guns`, the client applies it as "shards for a doll I do not own" and un-owns a doll the roster just registered. |
| **One `SC_NewGun` per doll the draw actually created**, built from her own entity. | The roster push alone does not confer ownership: without it a pulled doll stays in *Doll(s) Not Obtained* with her archives and an Unlock button until a relog. |
| **Never a hardcoded doll id.** | The bundle used to carry a replayed `SC_NewGun` for `1082` (Cecilia, unreleased) on every pull. It registered a doll with no content, which blanked the room's grid and greyed `Combat Start`, and it is why a drawn doll was never announced. |
| **Send the acquisition object after the draw has filled it.** | It is constructed with a canned drop list. Sending it before the loop hands the client the fixture — the result screen showed Cecilia while the roster granted Koleda. |
| **Same-pull duplicate: the conversion entry goes *before* the acquisition.** | Otherwise the conversion is the last thing the client reads for that id and the doll lands at 30/30 with an Unlock button (Krolik `1001`, Welrod `1063`). |
| **A duplicate conversion needs an `SC_NewGun` for the converted doll after the drops.** | The conversion drop (doll id, no `item_num`) un-owns her client-side; only `SC_NewGun` re-registers ownership (P561). Without it a pull that converts her leaves her in *Doll(s) Not Obtained* with her archives and an Unlock button until a relog. |

**The costume rule belongs to the grant, not the reply.** A newly created doll must keep `GunData.f38`; substituting a
`CostumeData` row can produce a costume the client cannot resolve a portrait for, which blanks the whole rail. See
[`refitting-room.md`](refitting-room.md) §1.1.

Probes kept for this class of bug, all env-gated and inert by default: `ELMO_NO_NEWGUN=<id>` (skip one doll's
announcement), `ELMO_ROOM_SKIP_GUNS=<ids>` (omit dolls from the room list), `ELMO_BLOCKED_DOLLS=<ids>` (keep dolls out of
the pools).

## 8. Putting a doll on a card the client already draws

The rail would not draw a **new** banner row for Asteria `1080` even with the row complete (`f2` unique, `f3 = id/1000`,
`f22`/`f27` naming her, `f32` her show prefab, `f35` her icon) — the server read 229 rows and named the new id in
`SC_GachaList`, and the client showed no card. What does work is **editing a card that is already on the rail**, which is
enough to make any doll obtainable.

`scripts/gacha-add-banner.py` is the only sanctioned way to change this table. It refuses to write unless it can
reproduce the input file **byte for byte** first, which is what makes a rebuild safe here — that guard caught two things
before anything was written: each header entry carries an ordinal of `id/10`, and the header's entry order is not the
physical order of the records.

### The edits that made Asteria pullable

On Koleda's card `246001`:

| Field | Change | Why |
|---|---|---|
| `f22` | `5:1079:…` → `5:1079:1080:…` | the elite pool the server rolls from and the client lists |
| `f27` | `5:1079` → `5:1080` | the rate-up line the client renders |
| `f30` | `1079` → `1080` | the featured doll: 50 % of elite hits, and the target of the pity guarantee |

Everything else stayed Koleda's — including `f35` (card art) and `f32` (the 3D reveal prefab), because a missing
Asteria icon is what makes a card disappear. The result: the card still looks like Koleda but pays out Asteria.

### Two dolls on one rate-up

A row has exactly **one** featured doll, so a second one has to be added at the point the tier is resolved. The setting
is **per banner**, because more than one card can carry a pair at the same time:

```
ELMO_SECOND_UP=246001:1079,257001:1082     # banner:doll, banner:doll
ELMO_SECOND_UP=1079                        # bare id = any banner that pools that doll
```

The featured share (50 % of elite hits) flips a coin between `f30` and the paired doll, which puts each at ~30 % of
elites against ~5.5 % for the other eight, and the 50-access guarantee alternates between them. The doll must be a
real `GunData` row. If the banner's own `f22` pool lost her — the 1229935 rebuild dropped `1082` from `257001` while
`f27` kept it (P552) — the server appends her to the elite pool and logs one warning, so a configured second rate-up
still drops.

It is set in `scripts\run-server-global-3.0.cmd`, so it survives a restart; **delete the line** to return every card to
a single featured doll. The server logs the mode on the first gacha message of a session (at login, not at boot, because
the handler is loaded lazily):

```
Gacha: second rate-up configured [246001:1079, 257001:1082] (ELMO_SECOND_UP)
Gacha: single rate-up (ELMO_SECOND_UP unset)
```

### Two cards carrying pairs, as of 2026-11-19

| Card | Featured (`f30`) | Paired doll | Edits made to the row |
|---|---|---|---|
| `246001` (Koleda's) | Asteria `1080` | Koleda `1079` | `f22` +`1080`, `f27` → `5:1080`, `f30` → `1080` |
| `257001` (Welrod's) | Welrod `1063` | Cecilia `1082` | `f22` +`1082`, `f27` → `5:1063:1082` — featured left alone |

On the Welrod card the second doll was simply appended to the pool and the rate-up line, so Welrod stays the card's
face; on the Koleda card the featured doll itself was moved, which is why its art no longer matches its payout.

### The clock the server judges banners by

`GachaHandler.Served` used `DateTimeOffset.UtcNow`, i.e. the **host** clock, while the client judges its own windows by
the `SC_Sync.timestamp` the server sends it. As soon as `ELMO_SERVER_TIME` is pinned anywhere else the two disagree: a
banner the client draws is not "live" to the server, so it is never named in `SC_GachaList` and carries no pity counter
(observed at a 2027 pin — a banner starting 2026-12-31 was read from the table and then silently dropped). It now reads
`StaticConfig.ServerTimeUnix`, which is the value the client is given and falls back to the real clock when unset.
