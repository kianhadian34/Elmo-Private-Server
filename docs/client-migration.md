# Client migration and patch day — taking the server from one game patch to the next

The playbook for moving `ElmoSimulator` onto a newer client build, and for answering the question that comes
first on every patch: **does new content need server work, or is it just data?**

Written from the `2.7.4330` → `3.0.5400` migration (P241–P242, 2026‑10‑29) — the only one performed end to
end — plus the weapon and attachment record work of P452–P459. Every step is ordered the way the failures
showed it must be, not the way it reads best.

Read this **before** touching a newly updated client.

---

## 0. The short version

| Order | Step | Why it is in this position |
|---|---|---|
| **0** | **sha256 the two binaries against `artifacts/client-baseline.txt`** | If they match, this is a **content hot-update inside the same build** — the patcher chapter (§3) is out of scope and the work is versions + tables + clock |
| 1 | Inventory the new install, read `GameConfig.cfg` | Never trust file dates; the update mixes old and new files |
| 2 | Check the patcher still hooks (`SizeOfImage`) | A mismatch disables the patcher **silently** and looks like a network fault |
| 3 | Verify SDK traffic reaches the server | Proves the redirect layer before anything else is debugged |
| 4 | Advertise the new build's **official** version values | Wrong values = force‑update box or "Unknown error occurred during download" |
| 5 | **Compare the clock to the content windows** | A rotation that starts later today reads as "all content is missing" |
| 6 | Stage / reconcile tables | Data drift is real, but it is rarely the first cause |
| 7 | Audit server‑side literals | Hardcoded doll ids, banner ids and flags do not survive a patch |
| 8 | Verify in game, screen by screen | Nothing above is "fixed" until a person sees it |

Steps 4 and 5 cost the most time by being done late.

### 0.1 A new doll or weapon on a build we already support — no server change

The combat record is **derived from tables**, not from per‑weapon or per‑doll constants. If the server's table
set contains the new rows, the content works the moment the account owns it:

| record field | source | anything hardcoded? |
|---|---|---|
| `f9` **Weapon Effect** — the boxed line on the weapon panel | `WeaponBreakData[weapon, break_num].skill` | no |
| `f16` **Trait** — the popup behind the panel's *Trait* button | `BattleWeaponData[weapon].IADBOPNDJMN` | no |
| `f13` **Imprint** — only for a doll's own weapon | `BattleWeaponData[weapon].IHDKEPFCNJB`, gated on `GunData[gunId].f24` containing the weapon | no |
| attachment set buff (`f15`) | worn pieces' `Weapons.Field5` → `ModPowerEffectData[power].power_skill` | no |

The client's own labels are the opposite way round from how this project described them before P457: `f9` is the
**Weapon Effect**, `f16` is the **Trait**. Do not "fix" the ids to match an old sentence.

**Verify in one command:** `python scripts/weapon-coverage.py` → `RESULT: OK` (exit 0). It audits all 194 weapon
definitions against whatever tables are loaded — identical id sets across `GunWeaponData`/`BattleWeaponData`,
internal names agreeing with `ItemData`, six break ranks each, one trait name per weapon, imprints only on a
doll's own weapon — and writes `artifacts/weapon-coverage.csv`.

**Verify in one log line**, printed per deployed doll on every stage entry:

```
StageInto: gun 1043 weapon 10433 break 1 -> skills f9=5104331 f13=5104330 f16=5104329
```

An unknown weapon degrades rather than crashing: `Resolve` returns null, the server logs
`resolves to no battle skills`, sends the generic `f9 = 5110091` (Fire Armament +1 %) and omits Trait and
Imprint. **That is the signature of a stale table set, not of a code bug.**

---

## 1. What a patch actually changes

Measured on `2.7.4330` → `3.0.5400`:

| Artifact | Before | After | Notes |
|---|---|---|---|
| `GF2_Exilium.exe` | 675,392 B | 675,392 B | identical size, different content |
| `GameAssembly.dll` | 87,980,096 B, `SizeOfImage 0x05740000` | 95,104,576 B, `SizeOfImage 0x05E1C000` | **the value that breaks the patcher** |
| `global-metadata.dat` | 16,610,824 B | 18,088,112 B | still NEP2‑encrypted; no game code recoverable |
| `LocalCache/Data/Table/*` | 1,572 root + 431 us | 2,003 files, all rewritten | 1,168 differ in content |
| `ClientRes_Windows/<version>/` | `2.7.4330` | `3.0.5400` | code + tables bundle, version‑named directory |
| New binaries | — | `necrashpad.dll`, `necrashpad_handler.exe` | crash reporter, unrelated to us |
| `GameConfig.cfg` | `ClientVersion:2.7.4330` | `ClientVersion:3.0.5400` | reflects the **data**, not necessarily the binaries |

Two traps:

* **File mtimes lie.** The 3.0 `GameAssembly.dll` carried an Oct‑20 timestamp while being a different binary.
  Compare `SizeOfImage`, hashes and sizes — never a date.
* **`GameConfig.cfg` is not authoritative for advertised versions.** It is written by the launcher from
  whatever it last did; §4 has the case where it was flat wrong.

---

## 2. Inventory the install

```bash
cat "<install>/GF2 Game/GF2_Exilium_Data/LocalCache/Data/GameConfig.cfg" | head -12   # what the client believes
cat "<install>/config.ini"                                                             # what the launcher thinks
```

`GameConfig.cfg` carries the fields the server has to mirror:

```
ClientVersion:3.0.5400          CacheResVersion:3.0.5400.0.28917
CodeResVersion:3.0.5400.0.15024  StcTableVersion:1199858     DownlodBinaryData:3.0.5400.3300
```

A second directory (`E:\GFL Global BU\…`) may look like a working install but be a launcher stub: its
`GameConfig.cfg` pointed at the live path and it had **no `Table/` directory at all**. Verify
`LocalCache/Data/Table/*.bytes` exists with ~1,500+ files before treating a directory as a client.

`SizeOfImage` (the patcher's discriminator) lives at `PE + 24 + 56`:

```python
import struct
b = open(path, "rb").read(0x400)
e = struct.unpack_from("<I", b, 0x3C)[0]
print(hex(struct.unpack_from("<I", b, e + 24 + 56)[0]))
```

Known values: CN `0x05D72000`, Haoplay 2.0 `0x04E81000`, standalone 2.7 `0x05740000`, standalone 3.0 `0x05E1C000`.

---

## 3. The patcher (goon) — the silent failure

`goon` selects a hook profile **strictly by `SizeOfImage`** (`goon/src/rvas.rs:161`). A build it does not
know matches nothing, **no hooks are installed**, and the launcher still prints `Injected goon.dll` —
indistinguishable from success.

**Symptom:** server logs `listeners: 2`, `errors: 0`, then **zero packets**; the client holds
`Established 127.0.0.1:4000` (the system proxy) and `Player.log` requests the real `*.sunborngame.com`,
`gas.17996api.net`, `events.appsflyer.com` hosts.

Diagnose in this order — proxy and hosts file are red herrings in this exact case:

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

* the 20‑byte prologues are **not unique** in a new build (26 and 51 hits) — never match on them alone;
* a **32‑byte window** taken from the old function body occurred exactly once in the new image;
* the old `make − set` distance (`0x8050`) still held, and the byte at `make − 0x8050` was a
  `SetRequestHeader` prologue;
* both candidates are preceded by `CC` padding — function starts, not mid‑body coincidences.

Then add the profile (`goon/src/rvas.rs`) with `policy: HostPolicy::GlobalMicaUs` for the standalone build,
the new `image_size` constant (`goon/src/util.rs`), register it in `PROFILES`, and widen the exhaustive tests
that iterate profiles.

```bash
cargo test --workspace        # 41 + 20 assertions
cargo build --release
# deploy: copy target/release/goon.dll next to GF2_Exilium.exe (the launcher does not do this)
```

**Hooks are live when** the emulator receives the SDK handshake — `POST /configs/5`, `GET /zone/gatelist`,
`/zone/client_res_v1`, `/client_config`, `/zone/collect_res`, all 200. Until that appears, nothing downstream is
worth debugging. An unknown image size should refuse loudly; the silent no‑op turned a five‑minute diagnosis
into an hour.

---

## 4. Version advertisement

`StaticConfig` reads the advertised versions from environment variables. `scripts/run-server-global-3.0.cmd` is
the 3.0 profile; `scripts/run-server-global.cmd` is the 2.7 one, and pairing the wrong script with a client
produces a **force‑update box** rather than a login.

```
ELMO_CLIENT_VERSION=3.0.5400.0.0     ELMO_GAME_CLIENT_VERSION=3.0.5400
ELMO_CODE_RES_VERSION=3.0.5400       ELMO_STC_VERSION=1199858
ELMO_RES_VERSION=3.0.5400.15024.28917
ELMO_BINARY_VERSION=3.0.5400.3300
ELMO_MUST_UPDATE_CLIENT=14631.28279  ELMO_MUST_UPDATE_BIN=3201  ELMO_MUST_UPDATE_STC=1181802
```

`ELMO_STC_VERSION` is the one that decides **which table set the server loads** — a stale value is why a new
weapon would "not work" (§0.1).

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

| Field | Official | Wrong value that looked plausible |
|---|---|---|
| `ResVersion` | `3.0.5400.15024.28917` | `3.0.5400.0.28917` (from `GameConfig.CacheResVersion`) |
| `BinaryVersion` | `3.0.5400.3300` | — |
| `MustUpdateVersionClient` | `14631.28279` | *(empty)* |
| `MustUpdateVersionBin` | `3201` | *(empty)* |
| `MustUpdateVersionStc` | `1181802` | *(empty)* |
| `StcVersion` | `1199366` → later `1199858` | — |

**The bucket rule:** the client derives its pack path from the **last dotted segment** of `ResVersion`, and the
other segments are part of the path too. A wrong segment makes every pack 404 while the UI sits at
`0.00MB/0.00MB` and the log says `LuaPack DownLoadFailed!` / `Unknown error occurred during download` — **not**
a CDN or missing‑pack fault. Emptied `MUST_UPDATE_*` values are also wrong on this build; they carry the official
numbers.

`CodeResVersion` must match the directory the client has:
`LocalCache/Data/ClientRes_Windows/3.0.5400/` ⇒ `ELMO_CODE_RES_VERSION=3.0.5400`.

Known‑good milestones: client log `二进制版本号是3.0.5400.3300 是否审核中 False`; no
`ShowForceUpdateMessageBox`; no `LuaPack DownLoadFailed!`; `CS_Login` (10001) arrives.

---

## 5. The clock — check this before any table work

**Content is date‑gated by the client's clock, and that clock comes from the server** (`LoginHandler` sends
`SC_Sync.timestamp` from `StaticConfig.ServerTimeUnix`, in seconds). The gate covers **dolls as well as banners**:
both symptoms of the migration — "all our banners are gone" and "the two new dolls are not in the refitting
room" — were the same thing, because the rotation started at `2026-10-29 16:30` while the host clock read
`13:xx`.

```python
import time
now = int(time.time())      # or the pinned ELMO_SERVER_TIME
# per row: start = f7, end = f8
print(time.strftime("%Y-%m-%d %H:%M", time.localtime(start)), "->",
      time.strftime("%Y-%m-%d %H:%M", time.localtime(end)), "live:", start <= now <= end)
```

Fix without touching the host clock: `set ELMO_SERVER_TIME=1793349000` (2026‑10‑30 12:00) — with that pin,
Welrod, Faelynn and their banners appeared with no other change (P242).

Do **not** conclude "the tables are broken" before this comparison. Tried and inert on this migration:
server‑side `SC_GachaList` with a curated list (the client never asks — P145), `CostumeData.bytes` backfill for
47 dolls (the client does not read that loose table — P130.6), `Index` type 10 filled only for missing dolls.

---

## 6. Tables

| Path | Read by whom | Notes |
|---|---|---|
| `<install>/GF2 Game/GF2_Exilium_Data/LocalCache/Data/Table/<region>/*.bytes` | **the client** | the region copy is what renders (P147) |
| `<install>/.../LocalCache/Data/Table/*.bytes` (root) | the server's download copies | edits here do **not** change the client |
| `ClientRes_Windows/<version>/Codes/StaticTable.dll.bytes` | the client | compiled table blob |
| `ElmoSimulator/bin/Debug/net8.0/Resources/Tables/` | the server | **not in git**; back it up before staging |

**Schema drift check** — compare the set of *field numbers* per table, not row counts. Measured 2.7 → 3.0:
schemas identical except `GunData` gained field 72 (unknown fields are ignored by the typed classes); row counts
moved (`GunData` 62 → 67, Helix nodes 852 → 934, formations 338 → 363).

**Tables to re‑derive after a patch:**

| Table | Why |
|---|---|
| `GachaData` (`us/`) | banner windows, featured dolls, pools — ids move between patches |
| `SquadTalentGroupData` / `SquadTalentGunData` / `SquadTalentTreeData` | Helix condition ids renumber (2.7 `406401…` → 3.0 `406402…`) |
| `DormFormationData` | pose condition ids |
| `GunData` | new dolls; field 38 default costume; field 72 new |
| `CoreData` | remoulding cores |
| `WeaponBreakData` / `BattleWeaponData` / `BattleSkillData` | new weapons and skills — audited by `scripts/weapon-coverage.py` (§0.1) |
| `ModPowerEffectData` / `ModPowerBySuitPlanIdData` | new attachment sets: ids resolve automatically, but **nothing drops them** until `scripts/make-target-study-pools.py` regenerates `Data/target-study-pools.json` |

> **Warning, measured:** appending missing `CostumeData` rows has **no effect** on the client (P130.6). The
> table looks like the obvious cause of a missing doll and is not. Fix the payloads instead (§7).

**Staging:** stop server *and* client (a running client holds its table files open — `PermissionError`); back up
the server's `Resources/Tables` (not in git, and the E: backup install had no `Table/` at all); copy the client's
region set over it, keeping server‑only extras; rebuild and read the table‑load lines in the log.

**Or let the server fetch it.** `TableService.EnsureTables` (`ElmoSimulator.Common.Table/TableService.cs:21`) compares
`Resources/Tables/version.txt` with `ELMO_STC_VERSION` and, on a mismatch, **deletes the directory** and downloads
`{ResUrlCdn}/data/{Stc}/bk_stc_pb.zip`. That is the official packed set the client's own updater uses — 213,999,302 B for
`1212770`, fetched in ~10 s — so bumping the variable is enough, provided the backup exists first (the delete is
unconditional). Verify by md5 against the client's own set: **1,565 root + 439 `us/` byte-identical** is the pass
condition, not the download log line (P502).

**Re-run the window patch after every table update.** The update replaces the client's `us/GachaData.bytes`, which
silently reverts the Procurement rail to the honest (mostly closed) windows even though the server side is correct:
`python scripts\patch-gacha-window.py --years 2`, then `--dedupe`, with the **game closed**, and restart the server
afterwards so it re-reads the table. See [`gacha-and-banners.md`](gacha-and-banners.md) §5.

---

## 7. Server‑side literals to audit

Hardcoded ids and flags do not survive a patch:

```bash
grep -rn "1077\|1078\|168001\|ServedBanners" --include=*.cs ElmoSimulator.GameServer/
```

Found and fixed in this migration:

| Location | Defect | Fix |
|---|---|---|
| `IndexHandler` `Index` type 10 | literal doll map ending at `{ 1077u, false }` with the old account's ownership flags | build from `GunData` × real ownership per login |
| `LoginHandler` / `LobbyHandler` | `CS_LobbyGetGunSetting` answered but never sent; the 3.0 client never asks | push `SC_LobbyGetGunSetting` at login |
| `LoginHandler` banner push | `SC_GachaList { 168001 }` — one expired banner | advertise the served set |
| `GachaHandler.ServedBanners` | live‑window filter yields nothing when the rotation is in the future | includes always‑on pools + newest UP of each kind |

**General rule:** anywhere the server enumerates "all dolls" or "all banners" as a literal is a latent migration
bug. Derive from the table.

**One assumption that is not a table read:** the camp record's `f6` skill ids are built as
`gunId * 10000 + {101, 401, 501, 701, 801}` (`StageHandler.cs:227-243`). A new doll whose base skills do not
follow that numbering gets wrong or absent skill ids in battle, and no table audit will catch it. Check a new
doll's `f6` against her skill list before trusting her in combat.

---

## 8. Verification checklist

Run in this order and record what you actually see.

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
| 10 | **Weapons and sets** | `python scripts/weapon-coverage.py` → `RESULT: OK`, then one stage entry per new doll shows `skills f9=… f13=… f16=…` matching that weapon's table rows |

Anything not observed by the user in game stays **unverified** in the write‑up.

---

## 9. Rollback

| Layer | Rollback |
|---|---|
| Patcher | revert `goon/src/{rvas,util}.rs`, `cargo build --release`, redeploy `goon.dll` |
| Server code | `git revert <commit>` (migration changes are committed individually) |
| Server tables | `Resources/Tables` backup (not in git — verify the backup exists **before** staging) |
| Client tables | `.orig-backup` files written next to each patched table |
| Clock | remove `ELMO_SERVER_TIME` from the launch script |
| Versions | switch back to `scripts/run-server-global.cmd` **only** with a matching client |

---

## 10. The 2.7.4330 → 3.0.5400 log, condensed

| Step | Finding | Phase |
|---|---|---|
| Inventory | live install was 3.0 data with 2.7‑looking binaries; the E: copy was a launcher stub with no tables | P241 |
| Patcher | `SizeOfImage 0x5E1C000` matched no profile → no hooks, zero packets | P241 |
| Profile | make `0x3E7AB40`, set `0x3E72AF0` derived and verified | P241 |
| Versions | force‑update box with 2.7 values; a wrong `ResVersion` segment produced the pack‑download failure | P241 |
| Login | `CS_Login` + 175 packets, lobby reached | P241 |
| Banners | three cards only; the two current banners started `16:30` that day | P242 |
| Dolls | absent from both room tabs: index literal + missing lobby payload + **date gate** | P242 |
| Resolution | clock pinned past the rotation start → everything appeared | P242 |

### 3.0.5400 content hot-update, 2026-11-19

Not a new build: `GameAssembly.dll` and `GF2_Exilium.exe` hashed **identical** to the baseline, so the patcher needed
nothing. What moved was `StcTableVersion` `1199858 → 1212770`, `CodeResVersion` `…15024 → …15383`, `CacheResVersion`
`…28917 → …29578` and `BinaryVersion` `…3300 → …3378`; the six advertised values were fetched from
`/zone/client_res_v1`, never synthesised. Semantic diff of the tables: roster (67), weapons (194), `PropertyData`
(150,483) and `LevelPropertyData` (151,020) **unchanged**; `EnemyData` +1, `us/GachaData` +9 banners. The clock moved to
`2026-11-19 17:30` because the new rotation opened at 16:30 that day. Full record: audit P502.

### Steam table set `1212770 -> 1229935`, 2026-12-10 (P542)

Again **not a new build**: the Haoplay install's `GameAssembly.dll` (85,782,000 B), `GF2_Exilium.exe` and
`UnityPlayer.dll` all still date from 2026-10-29 and hash unchanged. Only the table set moved — `StcVersion`
`1212770 -> 1229935`, `bv_version` `1211079 -> 1225284` — and the ~200-300 MB the operator saw was the compressed
download: **5,323 files / 1.78 GB** were rewritten on disk.

**Byte-by-byte is useless here**: **2,409 of 4,201** table files differ, because the exporter re-emits rows, strings
and ordering on a version bump. The layer that matters is the id layer, and it is small:

```
python scripts/table-diff.py <old-tables-dir> <new-tables-dir>
```

| table | rows old -> new | delta |
|---|---|---|
| `us/GachaData` | 228 -> 234 | **+6 banners** |
| `us/ItemData` | 8,411 -> 8,439 | **+28 items** (ids `21311, 21314, 23235, 24416, 26003, 31137, 110096-110099, 1570061, 1650143, ...`) |
| `GunData` / `GunWeaponData` / `WeaponModData` / `CostumeData` | 67 / 194 / 782 / 53 | unchanged |
| `EnemyData` / `CoreData` / `SkillGroupData` | 2,346 / 67 / 816 | unchanged |
| `us/StageData` | 4,810 | unchanged |

One layout move: `ItemLimitData` and `LobbyConfigData` left the table root and now live in **all six region folders**
(`us/`, `intl/`, `jp/`, `kr/`, `tw/`, `vn/`) — 12 added files, 2 removed, and nothing else added or removed.

The six banners, all `2026-12-10 13:00 -> 2026-12-30 22:59 UTC`:

| banner | type | featured |
|---|---|---|
| `222001` | character | **Soppo `1076`** (+1017/1009 standard) |
| `255001` | character | **Asteria `1080`** (+1022/1026) |
| `259001` | character | **Lainie `1058`** (+1017/1009) |
| `223001`, `256001`, `260001` | weapon | - |

**Our Darkwinter client did not move** (`1212770`; its newest files are the 2026-12-01 `ClientRes_Windows/3.0.5400/Codes`
re-fetch and its own logs), so the server still matches it and no action was taken. When Darkwinter ships this set,
§0.1 applies as written - it is pure data - and because the gacha now reads the server's own table (P539) the new
banners surface as soon as the table set is re-staged; no message changes.

**Caveat to keep:** this comparison is Darkwinter `1212770` against Haoplay `1229935` - two publishers. The id-level
equality across every entity table makes the delta trustworthy; the 1,389 same-size content differences are export
noise and must not be read as edits.

---

## 11. The two things to remember

**A patch that lands before its own content window makes every screen look broken at once.** Before editing a
table, a message or a handler, compare three numbers: the client's `SC_Sync.timestamp`, the table's `start`/`end`,
and now. If the window is in the future, change the clock — not the data.

**A weapon or set that "does nothing" is usually a stale table set or a wrong gate, not a missing mechanism.**
Check the log first — `f9`/`f13`/`f16` for the weapon, `set power N x{P} -> battle buff K` for the set — and only
then the behaviour.
