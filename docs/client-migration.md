# Client migration — taking the server from one game patch to the next

The playbook for moving `NTRSimulator` from one client build to a newer one. Written from the
`2.7.4330` → `3.0.5400` migration (2026‑10‑29), which is the only one performed end to end, but every
step is ordered the way the failures showed it must be.

Read this **before** touching a newly updated client. The whole migration took several hours of wrong
turns that this document is designed to prevent.

---

## 0. The short version

| Order | Step | Why it is in this position |
|---|---|---|
| 1 | Inventory the new install, read `GameConfig.cfg` | Never trust file dates; the update mixes old and new files |
| 2 | Check the patcher still hooks (`SizeOfImage`) | A mismatch disables the patcher **silently** and looks like a network fault |
| 3 | Verify SDK traffic reaches the server | Proves the redirect layer before anything else is debugged |
| 4 | Advertise the new build's **official** version values | Wrong values = force‑update box or "Unknown error occurred during download" |
| 5 | **Compare the clock to the content windows** | A rotation that starts later today reads as "all content is missing" |
| 6 | Stage / reconcile tables | Data drift is real, but it is rarely the first cause |
| 7 | Audit server-side literals | Hardcoded doll ids, banner ids and flags do not survive a patch |
| 8 | Verify in game, screen by screen | Nothing above is "fixed" until a person sees it |

Steps 4 and 5 are the two that cost the most time by being done late.

---

## 1. What a patch actually changes

Measured on `2.7.4330` → `3.0.5400`:

| Artifact | Before | After | Notes |
|---|---|---|---|
| `GF2_Exilium.exe` | 675,392 B | 675,392 B | identical size, different content |
| `GameAssembly.dll` | 87,980,096 B, `SizeOfImage 0x05740000` | 95,104,576 B, `SizeOfImage 0x05E1C000` | **the value that breaks the patcher** |
| `global-metadata.dat` | 16,610,824 B | 18,088,112 B | still NEP2-encrypted; no game code recoverable |
| `LocalCache/Data/Table/*` | 1,572 root + 431 us | 2,003 files, all rewritten | 1,168 differ in content |
| `ClientRes_Windows/<version>/` | `2.7.4330` | `3.0.5400` | code + tables bundle, version-named directory |
| New binaries | — | `necrashpad.dll`, `necrashpad_handler.exe` | crash reporter, unrelated to us |
| `GameConfig.cfg` | `ClientVersion:2.7.4330` | `ClientVersion:3.0.5400` | reflects the **data**, not necessarily the binaries |

Two traps in that table:

* **File mtimes lie.** The 3.0 `GameAssembly.dll` initially still carried an Oct‑20 timestamp while being a
  completely different binary. Compare `SizeOfImage`, hashes and sizes — never a date.
* **`GameConfig.cfg` is not a source of truth for advertised versions.** It is written by the launcher
  from whatever it last did; see §5 for the case where it was flat wrong.

---

## 2. Inventory the install

```bash
# version the client believes it is
cat "<install>/GF2 Game/GF2_Exilium_Data/LocalCache/Data/GameConfig.cfg" | head -12

# everything the launcher thinks
cat "<install>/config.ini"
```

`GameConfig.cfg` carries the fields the server has to mirror:

```
ClientVersion:3.0.5400          CacheResVersion:3.0.5400.0.28917
CodeResVersion:3.0.5400.0.15024  StcTableVersion:1199366     DownlodBinaryData:3.0.5400.3300
```

Note the backups: a second directory (`E:\GFL Global BU\...`) may look like a working install but be a
launcher stub — its `GameConfig.cfg` pointed at the *live* path and it had **no `Table/` directory at
all**. Verify `LocalCache/Data/Table/*.bytes` exists and has ~1,500+ files before treating a directory as
a client.

`SizeOfImage` (the patcher's discriminator) lives at `PE + 24 + 56`:

```python
import struct
b = open(path, "rb").read(0x400)
e = struct.unpack_from("<I", b, 0x3C)[0]
print(hex(struct.unpack_from("<I", b, e + 24 + 56)[0]))
```

Known values: CN `0x05D72000`, Haoplay 2.0 `0x04E81000`, standalone 2.7 `0x05740000`,
standalone 3.0 `0x05E1C000`.

---

## 3. The patcher (daiyan) — the silent failure

`daiyan` selects a hook profile **strictly by `SizeOfImage`** (`daiyan/src/rvas.rs:161`). A build it does
not know matches nothing, **no hooks are installed**, and the launcher still prints
`Injected daiyan.dll` — indistinguishable from success.

**Symptom when this happens:** server logs `listeners: 2`, `errors: 0`, then **zero packets**; the client
holds `Established 127.0.0.1:4000` (the system proxy) and `Player.log` requests the real
`*.sunborngame.com`, `gas.17996api.net`, `events.appsflyer.com` hosts.

Diagnose in this order — the proxy and hosts file are red herrings in this exact case:

1. `Get-NetTCPConnection -OwningProcess <client pid>` — where is it actually talking?
2. `Player.log` — which hostnames does it request?
3. `SizeOfImage` of the new `GameAssembly.dll` vs the profile table.
4. Only then: proxy settings, hosts file.

### Adding a profile

Two hooks must be re‑derived: `MakeInitialUrl` and `SetRequestHeader`.

```text
2.7.4330: make 0x039D7730, set 0x039CF6E0   (delta 0x8050)
3.0.5400: make 0x3E7AB40,  set 0x3E72AF0    (delta 0x8050 — preserved)
```

How the 3.0 values were found, and why they are trustworthy:

* the 20‑byte prologues are **not unique** in a new build (26 and 51 hits) — do not match on them alone;
* a **32‑byte window** taken from the old function body occurred exactly once in the new image;
* the old `make − set` distance (`0x8050`) still held, and the byte at `make − 0x8050` was a
  `SetRequestHeader` prologue;
* both candidates are preceded by `CC` padding, i.e. they are function starts, not mid‑body coincidences.

Then add the profile (`daiyan/src/rvas.rs`) with `policy: HostPolicy::GlobalMicaUs` for the standalone
build, the new `image_size` constant (`daiyan/src/util.rs`), register it in `PROFILES`, and widen the
exhaustive tests that iterate profiles.

```bash
cargo test --workspace        # 41 + 20 assertions
cargo build --release
# deploy: copy target/release/daiyan.dll next to GF2_Exilium.exe (the launcher does not do this)
```

**Verification that the hooks are live:** the emulator starts receiving the SDK handshake —
`POST /configs/5`, `GET /zone/gatelist`, `/zone/client_res_v1`, `/client_config`, `/zone/collect_res`,
all 200. Until that appears, nothing downstream is worth debugging.

**Improvement worth making:** a size the patcher does not know should refuse loudly. Silently no‑opping
turned a five‑minute diagnosis into an hour.

---

## 4. Version advertisement

`StaticConfig` reads the advertised versions from environment variables; `scripts/run-server-global-3.0.cmd`
is the 3.0 profile (`scripts/run-server-global.cmd` remains the 2.7 one — pairing the wrong script with a
client produces a **force‑update box** rather than a login).

Values for 3.0.5400:

```
NTR_CLIENT_VERSION=3.0.5400.0.0     NTR_GAME_CLIENT_VERSION=3.0.5400
NTR_CODE_RES_VERSION=3.0.5400       NTR_STC_VERSION=1199366
NTR_RES_VERSION=3.0.5400.15024.28917
NTR_BINARY_VERSION=3.0.5400.3300
NTR_MUST_UPDATE_CLIENT=14631.28279  NTR_MUST_UPDATE_BIN=3201  NTR_MUST_UPDATE_STC=1181802
```

### Fetch them, never synthesise them

```python
import urllib.request, json
u = ("https://gf2-zoneinfo-us.sunborngame.com/zone/client_res_v1"
     "?type_id=3&version=3.0.5400.0.0&game_channel_id=5")
d = json.loads(urllib.request.urlopen(urllib.request.Request(u, headers={"User-Agent":"UnityPlayer/2019.4.40"}),
                                      timeout=25).read())["data"]
for k in ("ResVersion","BinaryVersion","MustUpdateVersionClient","MustUpdateVersionBin",
          "MustUpdateVersionStc","StcVersion"):
    print(k, d[k])
```

Official 3.0.5400 answer:

| Field | Official | Wrong value that looked plausible |
|---|---|---|
| `ResVersion` | `3.0.5400.15024.28917` | `3.0.5400.0.28917` (from `GameConfig.CacheResVersion`) |
| `BinaryVersion` | `3.0.5400.3300` | — |
| `MustUpdateVersionClient` | `14631.28279` | *(empty)* |
| `MustUpdateVersionBin` | `3201` | *(empty)* |
| `MustUpdateVersionStc` | `1181802` | *(empty)* |
| `StcVersion` | `1199366` | — |

**The bucket rule:** the client derives its pack path from the **last dotted segment** of `ResVersion`,
and the other segments are part of the path too. A wrong segment makes every pack 404 while the UI sits
at `0.00MB/0.00MB` and the log says `LuaPack DownLoadFailed!` /
`Unknown error occurred during download, please try again`. That is **not** a CDN, proxy or missing‑pack
fault.

Emptied `MUST_UPDATE_*` values are also wrong on this build — they carry the official numbers. Setting
them empty produced a force‑update prompt on the previous patch too.

### `CodeResVersion` must match the directory the client has

```
LocalCache/Data/ClientRes_Windows/3.0.5400/        <- CodeResVersion = "3.0.5400"
```

### Known‑good milestones while in this stage

* client log: `二进制版本号是3.0.5400.3300 是否审核中 False`;
* no `ShowForceUpdateMessageBox`;
* no `LuaPack DownLoadFailed!`;
* `CS_Login` (10001) arrives and the session proceeds.

---

## 5. The clock — check this before any table work

**Content on 3.0.5400 is date‑gated by the client's clock, and that clock comes from the server.**

```csharp
// LoginHandler
Timestamp = StaticConfig.ServerTimeUnix      // SC_Sync.timestamp, SECONDS
// "the client gates banner/activity visibility on SC_Sync.timestamp"
```

The gate covers **dolls as well as banners**. Both symptoms of the 3.0 migration — "all our banners are
gone" and "the two new dolls are not in the refitting room" — were the same thing: the rotation started at
`2026-10-29 16:30`, the host clock was `13:xx`, so the client considered the content not yet released.

Diagnostic, one comparison:

```python
import time, struct
now = int(time.time())          # or the pinned NTR_SERVER_TIME
# for each row: start = f7, end = f8
print(time.strftime("%Y-%m-%d %H:%M", time.localtime(start)), "->", time.strftime("%Y-%m-%d %H:%M", time.localtime(end)), "live:", start <= now <= end)
```

Fix without touching the host clock:

```
set NTR_SERVER_TIME=1793349000     rem 2026-10-30 12:00
```

**Verified:** with that pin, Welrod, Faelynn and their banners appeared, no other change (P242).

Do **not** conclude "the tables are broken" before this comparison. On this migration the following were
tried and were all inert:

| Attempt | Result |
|---|---|
| server‑side `SC_GachaList` with a curated banner list | no effect — the client never requests it (P145, seven tests) |
| `CostumeData.bytes` backfill for 47 dolls | no effect — the client does not read that loose table (P130.6) |
| `Index` type 10 filled only for missing dolls | consistent, not correct — the flags must reflect ownership |

---

## 6. Tables

### Where they live, and which copies are read

| Path | Read by whom | Notes |
|---|---|---|
| `<install>/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table/<region>/*.bytes` | **the client** | the region copy is what renders (P147) |
| `<install>/.../LocalCache/Data/Table/*.bytes` (root) | the server's download copies | do **not** expect edits here to change the client |
| `ClientRes_Windows/<version>/Codes/StaticTable.dll.bytes` | the client | compiled table blob; verified to contain 3.0 doll names |
| `NTRSimulator/bin/Debug/net8.0/Resources/Tables/` | the server | **not in git**; back it up before staging |

### Schema drift check

Compare the set of field numbers present per table, not just row counts:

```python
# for each table: collect {field numbers} across rows on both sides and diff
```

Measured 2.7 → 3.0: schemas identical **except `GunData` gained field 72**; unknown fields are ignored by
the typed classes. Row counts did change (`GunData` 62 → 67, Helix nodes 852 → 934, formations 338 → 363).

### Which tables to re‑derive after a patch

| Table | Why |
|---|---|
| `GachaData` (`us/`) | banner windows, featured dolls, pools — ids move between patches |
| `SquadTalentGroupData` / `SquadTalentGunData` / `SquadTalentTreeData` | Helix condition ids renumber (2.7 `406401…` → 3.0 `406402…`) |
| `DormFormationData` | pose condition ids |
| `GunData` | new dolls; field 38 default costume; field 72 new |
| `CostumeData` | may stop at an older doll id — but see the warning below |
| `CoreData` | remoulding cores |

> **Warning, measured:** appending missing `CostumeData` rows has **no effect** on the client (P130.6).
> The table looks like the obvious cause of a missing doll and is not. Fix the payloads instead (§7).

### Staging the tables (when you do it)

1. **Stop server and client** — a running client holds its table files open (`PermissionError`).
2. Back up: the server's `Resources/Tables` is **not in git**, and the E: backup install had **no
   `Table/` directory**, so there may be no second copy anywhere.
3. Copy the client's region set over the server's, keep any server‑only extras, note the difference.
4. Rebuild and check the log's table load lines.

---

## 7. Server‑side literals to audit

Hardcoded ids and flags do not survive a patch. Grep for these before believing a table fix:

```bash
grep -rn "1077\|1078\|168001\|ServedBanners" --include=*.cs NTRSimulator.GameServer/
```

Found and fixed in this migration:

| Location | Defect | Fix |
|---|---|---|
| `IndexHandler` `Index` type 10 | literal map of doll ids ending at `{ 1077u, false }` with the old account's ownership flags; dolls above 1077 and newly pulled dolls belonged to neither tab | build from `GunData` × real ownership per login |
| `LoginHandler` / `LobbyHandler` | `CS_LobbyGetGunSetting` answered but never sent; the 2.7 client asked once per session, the 3.0 client **never** asks, so the room's "player's set" never arrived | push `SC_LobbyGetGunSetting` at login (channel 1) |
| `LoginHandler` banner push | `SC_GachaList { 168001 }` — one expired banner | advertise the served set (still only affects pity/cumulative; the rail is clock‑driven) |
| `GachaHandler.ServedBanners` | live‑window filter yields nothing when the rotation is in the future | includes always‑on pools + newest UP of each kind |

**The general rule:** any place the server enumerates "all dolls" or "all banners" as a literal is a
latent migration bug. Derive from the table.

---

## 8. Verification checklist

Run in this order and record what you actually see:

| # | Check | Pass condition |
|---|---|---|
| 1 | Patcher | launcher injects; server receives `/configs/5`, `/zone/gatelist`, `/zone/client_res_v1` |
| 2 | Versions | client log shows the new binary version, no force‑update box |
| 3 | Download gate | no `LuaPack` / "Unknown error occurred during download" |
| 4 | Login | `CS_Login` (10001) + a stream of sequenced packets |
| 5 | Lobby | user confirms the lobby renders |
| 6 | Banners | the current rotation's cards appear ("Ends in D days" matches the window) |
| 7 | Refitting room | owned dolls listed; un‑obtained tab runs to the highest doll id in `GunData` |
| 8 | Pull | a 10‑pull resolves and the new doll appears without a relog |
| 9 | Helix | nodes reflect the new condition ids; activation charges |

Anything not observed by the user in game stays **unverified** in the write‑up.

---

## 9. Rollback

| Layer | Rollback |
|---|---|
| Patcher | revert `daiyan/src/{rvas,util}.rs`, `cargo build --release`, redeploy `daiyan.dll` |
| Server code | `git revert <commit>` (all migration changes are committed individually) |
| Server tables | `Resources/Tables` backup (not in git — verify the backup exists **before** staging) |
| Client tables | `.orig-backup` files written next to each patched table (`GachaData.bytes.orig-backup`, `CostumeData.bytes.orig-backup`) |
| Clock | remove `NTR_SERVER_TIME` from the launch script |
| Versions | switch back to `scripts/run-server-global.cmd` **only** with a matching client |

---

## 10. The 2.7.4330 → 3.0.5400 log, in order

| Step | Finding | Where recorded |
|---|---|---|
| Inventory | live install is 3.0 data with 2.7‑looking binaries; E: copy is a launcher stub with no tables | P241 |
| Patcher | `SizeOfImage 0x5E1C000` matched no profile → no hooks, zero packets | P241 |
| Profile | make `0x3E7AB40`, set `0x3E72AF0` derived and verified | P241 |
| Versions | force‑update box with 2.7 values; wrong `ResVersion` fourth segment produced the pack‑download failure | P241 |
| Login | `CS_Login` + 175 packets, lobby reached | P241 |
| Banners | three cards only; the two current banners started `16:30` that day | P242 |
| Dolls | absent from both room tabs; index literal + missing lobby payload + **date gate** | P242 |
| Resolution | clock pinned past the rotation start → everything appeared | P242 |

---

## 11. The one thing to remember

**A patch that lands before its own content window makes every screen look broken at once.** Before
editing a table, a message or a handler, compare three numbers: the client's `SC_Sync.timestamp`, the
table's `start`/`end`, and now. If the window is in the future, change the clock — not the data.
