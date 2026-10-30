# Handoff — Global standalone client (`3.0.5400.15024.28917.3300`)

> **Migration status.** The installed Darkwinter client is `3.0.5400`; login is verified on it (P241) and the
> server's root table set is now **byte-identical to that client's** (all 1,572 files match, md5, re-checked
> 2026-10-29). Claims below written before P241 remain *2.7-era* where they describe message shapes or in-game
> behaviour; re-verify ids against the running build rather than trusting the phrasing.

Last updated: 2026-10-30 (after Phase 332 — Target Study rewards work end to end; launcher made self-healing).
Read this first, then `docs/audit/` (index: `audit/README.md`). The reward chain has its own document:
**`docs/target-study-rewards.md`** — read it before touching anything in the Supply/Target Study path.

## Resume here — 2026-10-30 (Phases 317–332: Target Study attachments + launcher hardening)

**What this session landed**

| Phase | Change | State |
|---|---|---|
| 317–318 | Target Study decoded as **SimCombat** (not TargetBoss); the clear sends `CS_SimCombatWeaponModAssignedDrop` (20066) | capture `tools/captures/steam3.0-target-study.pcap` |
| 319–320 | Reward chain solved: `StageData.f18` → packages `900N`/`10022`/`10023` → `DropPackageData` `id:count:weight` → membership in `WeaponModData`; handler grants 2 weighted attachments per clear | verified by replay (`MATCH 0 B`, `SHAPE MATCH`) and by DB rows |
| 321–323 | Screen-building messages: supply list (`GuildSupplyCData`, not `SupplyData`), weekly ladder served from `Data/simcombat-week.bin`, `gf2cap` taught to read map values | tool suite still green |
| 324 | **The spinner was `CS_Plan`** — `default:` logged and sent nothing; unknown plan types now answer an empty `SC_Plan` | screen renders |
| 325 | Ordinary item drops (`300003` ~45 %, `300064` ~9 %) and duplicate→crystal payout (item 200 ×30) | handler implemented |
| 326 | **`CS_StageRecord` type 41 was unmapped** — clears were stored but never reported, so mission II stayed locked | `41 => Range(27101, 27108)` |
| 327–332 | Launcher hygiene: single hidden instance, logon watchdog, binary baseline + `verify-client-patch.cmd`, table version aligned to `1199858` | see below |

**The three things a new session must not re-derive**

1. Attachment ids are **nine digits** (`110113353`); a six-digit filter finds nothing and produced a false "packages
   contain no attachments" conclusion (P319 → P320).
2. `SC_SimCombatInfo` (11801) is **empty** in retail. The screen is built from the weekly ladder, the supply list, the
   plan reply and stage-record type 41 — not from `SimCombatInfo`.
3. An unanswered `CS_Plan` is a **spinner**, not a slow screen. If any screen hangs, check the log for the last
   `Received` with no `Sending` after it before investigating data.

**Launch discipline (this cost the operator real time)**

* Start the game **through the patcher** — desktop shortcut **`GF2 Exilium (Patched)`**, or
  `scripts\launch-client.cmd`. Never start `GF2_Exilium.exe` directly.
* `launcher.exe` does two jobs: it **starts** the game and injects, then **watches** and re-injects on every relaunch.
  A resident launcher therefore covers close/reopen by itself (`relaunch detected: pid … Injected daiyan.dll into pid …`).
* If it is killed, `scripts/launcher-watchdog.vbs` (logon task `NTRSimulator Launcher`) repairs it **only while the game
  is running**, within ~1 s, and logs to `%LOCALAPPDATA%\NTRSimulator\launcher-watchdog.log`. It deliberately does not
  start a launcher when no game is running, because starting the launcher *also starts the game*.
* Before playing: `scripts\verify-client-patch.cmd` → expects `RESULT: OK`. It fails when no launcher/watchdog is
  running, when the game runs without `daiyan.dll`, or when `GameAssembly.dll` / `GF2_Exilium.exe` no longer match
  `artifacts/client-baseline.txt`.
* An unpatched launch **reaches the retail updater**. On 2026-10-30 that replaced 5,281 resource files and moved the
  table version to `1199858`. The binaries survived and the drop table was identical after re-derivation, but the server
  had been advertising `1199366`, which pulled the client backwards — `NTR_STC_VERSION` is now `1199858`.

**Open, in priority order**

1. **Attachments were not visible in the mod screen** after a clear, although two rows exist
   (`120113121`, `90113132`) and `HandleGunWeaponMods` reads straight from the database. Check after a relog; if still
   empty, decode retail's `SC_GunWeaponMods` and diff. Details in `docs/target-study-rewards.md` §8.
2. **Mission II unlock after a clear** — the `type 41` fix was verified only by build/inspection, never in game.
3. `OMCNCBCGMEB: 41/109` and `HDABMJHKFIE: 104` in `20066` remain unidentified (logged and ignored);
   `suit_power_id`/`exp` are 0 for that reason.
4. The weekly ladder is one cycle's snapshot (`cycle_id 16`, `plan_id 10016`) — regenerate per cycle from the
   `SimCombat*Data` tables.
5. `DropsPerClear = 2` and `CrystalsPerDuplicate = 30` are each a single observation.

## Resetting to a starter account — one command

```bash
scripts\reset-starter.cmd            # backup, reset, verify (recommended)
scripts\reset-starter.cmd -SkipBackup
```

It is a wrapper around `scripts/starter-account.sql` that cannot be forgotten half-way:

1. writes `artifacts/backups/pre-reset-<timestamp>.dump` (**custom format** — restore with
   `pg_restore --clean --if-exists -d ntrsimulator <file>`; a plain `pg_dump -f` cannot be replayed over a live schema),
2. applies `scripts/starter-account.sql`, which wipes every account-scoped table and re-inserts the 2026-10-28 snapshot,
3. that script ends with `\ir seed-stage-records.sql`, restoring the **666-row retail stage baseline** — without it the
   client treats the account as brand new and replays the tutorial (P298),
4. verifies the counts and fails loudly instead of leaving a half-reset account:

```
guns 2 / levelled 0 / weapons 52 / items 22 / stages 666 / tutorial 3 / cleared_today 0 / up_selected 0
```

Restart the server **and** the client afterwards. Last verified live: P306 (2026-10-30), and again through the wrapper.

**Maintenance trap, stated once:** the snapshot enumerates account tables by hand, so **any new account-scoped table
must be added to `scripts/starter-account.sql`**. That is exactly how stage progress silently stopped being reset when
`StageRecords` was introduced (P306).

## Resume here — stage progress, after Phase 294

**Where the feature stands.** `StageRecords` exists in PostgreSQL (10 columns, unique `(AccountUid, StageId)`,
migration `20261030093738_AddStageRecords` recorded in `__EFMigrationsHistory`) and
`IStageRecordService` (`NTRSimulator.Database/Services/StageRecordService.cs`) is registered with
`GetForAccount` / `GetForStage` / `RecordClear`. **The table is empty and nothing calls the service**, so
`SC_StageRecord` still answers from the per-type constants in `StageHandler.HandleStageRecord` — behaviour is
unchanged from P287.

**The next three moves, in this order.** The write path must land first: a read path over an empty table returns
nothing and is indistinguishable from the canned behaviour, so it cannot be verified.

1. Find the clear handler — `StageHandler` has **no** `HandleStageResult` (only `StageStart`, `StageInto`,
   `StageExit`, `StageRecord`):
   `grep -rn "CS_StageResult" --include=*.cs NTRSimulator.GameServer/Handlers`
2. Inject `IStageRecordService` there (constructor injection, same shape as `IInventoryService`) and call
   `RecordClear(...)` from the result payload. `FirstPassTime` is write-once by design.
3. Then switch `HandleStageRecord`: resolve `type` → stage ids via `ITableService`, answer `record` (singular)
   for one stage and `records` (map) for a range. Verify per type with
   `python tools/replay/replay.py live --id 10320 --index N` in its own session — targets from P286 are type 12
   → 62 B, type 11 → 720 B, type 32 → 26,338 B, type 14 → a single 22 B `record` (not a 7 KB map).

**Four traps that cost phases 289–292 and will bite again:**

- **`dotnet ef` is installed** at `$HOME/.dotnet/tools` (10.0.14); `export PATH="$PATH:$HOME/.dotnet/tools"` first.
- **Scaffold only with `-s NTRSimulator.Database`.** With `-s NTRSimulator` EF boots `Program.Main`, the
  design-time host build fails, and it silently scaffolds against an **empty model** — a full-schema migration
  that recreates every table and fails at startup with `42P07`.
- **Exactly one `IDesignTimeDbContextFactory` may exist** (`NTRSimulator.Database/Core/NTRSimulatorDbContextFactory.cs`).
  A second one gives `An item with the same key has already been added. Key: …NTRSimulatorDbContext`.
- **Every scaffold re-emits `CreateTable("GachaProgress")`** + its index + the `Down` drops. Delete those
  statements by hand before applying (see the `<remarks>` in the `AddStageRecords` migration), and check
  `git status --short` afterwards: a failed scaffold rewrites
  `NTRSimulator.Database/Migrations/NTRSimulatorDbContextModelSnapshot.cs`, which must be reverted or it corrupts
  every later scaffold.

**Safe state to resume from:** server up (2 listeners, 0 errors), clock `NTR_SERVER_TIME=1793349000`
(2026-10-30 12:00), starter account intact (2 dolls, 52 weapons, 22 items), 45 character + 45 weapon banners live.
Full backup with a **proven** restore: `scratch/p153/ntr-FULL-20261030-1253.dump` (`pg_restore --clean
--if-exists`; verified by restoring into a scratch DB → guns=2, items=22, weapons=52). Full dump means a plain
`pg_dump -f` cannot be replayed over a live schema — always `-Fc` + `pg_restore`.


**Current workstream: tooling.** [`tools/README.md`](../tools/README.md) is the index and
[`docs/tools/`](tools/README.md) is the documentation. The capture arming tool
(`python tools/capture/capture.py probe|arm|mark|status|stop|self-test`) refuses invalid sessions before they are
taken; the decoder (`gf2cap`, with a coverage verdict) and the framing sweep are **specified, not implemented**.
The Helix work stands where P262/P263 left it — the three key rings work, the Common Key node is deferred and
brute-forced, and the level-gated text (dorm poses, Pattern Remoulder) is still open. The `2.7 -> 3.0.5400`
migration is done and login-verified (P241); the ordered playbook for the next client patch is
[`docs/client-migration.md`](client-migration.md).
## Where things stand

- Repo `C:\Personal Programs\NTRSimulator-main`, branch `main`, HEAD **`44760bc` (P263 — a universal key lives in
  one ring)**; push status **not re-verified**. The tooling phase (**P264**) is in the working tree, uncommitted.
- Latest work: **P264** (tooling: tracked `tools/`, committed capture fixtures, per-tool docs), **P263** (universal
  key moves between rings instead of being duplicated), **P262** (the three key rings), then **P249** (Helix relog
  restore — the client reads `Gun.DKKBDFJPOOA`, field 51), **P248** (starter account is a snapshot),
  **P247/P246** (all banners live, deduped per family), **P245/P244** (a future doll is visible but not
  deployable — client-side), **P243** (future dolls are clock-gated to Cecilia), **P241–P242** (3.0.5400
  migration + the content clock gate).
- **Launch** (both scripts clear `HTTP(S)_PROXY` first, see P159/P161):
  `scripts/run-server-global.cmd` and `scripts/run-client.cmd`. The Global env vars are mandatory — without them
  the server advertises the CN build and the client fails the pack download.
- **Account `uid 1`**: level 60, 26 dolls at the last login (27 after two ten-pulls on banner `197001`), all
  **104 costumes** and **327 costume accessories** granted at login (`NTR_ALL_COSTUMES=0` disables).
- **Gacha**: the rail serves **86 banners** (one per character and one per weapon, re-runs closed in P153), each
  drawn from the client's own `GachaData` table — 211 rows read, per-banner pools and featured ids.
- **Known limitation**: the accessory combination (Headwear/Top/Legwear) resets to the costume default on each
  launch. Accepted in **P160**; the outfit itself persists (P156).

### Running it

```
# server — USE THE 3.0 SCRIPT. The installed client is 3.0.5400; the 2.7 script advertises 2.7
# versions and the client answers with a force-update box.
"C:/Personal Programs/NTRSimulator-main/scripts/run-server-global-3.0.cmd"

# (scripts/run-server-global.cmd is the 2.7 profile, kept for reference only.)

# client (watch-and-inject launcher) — run-client.cmd clears HTTP(S)_PROXY first
"C:/Personal Programs/NTRSimulator-main/scripts/run-client.cmd"
```

Both scripts clear `HTTPS_PROXY` / `HTTP_PROXY` / `ALL_PROXY` before starting, so a proxy carried in Hermes'
environment cannot reroute the client's loopback SDK calls to `:4000` (verified: a child spawned by the script
sees them empty). The WinINET/system proxy is left alone, so CDN downloads follow the machine's own setting.

`appsettings.json` is copied to the output folder by the build now (it was not, and the host ran a stale copy).
TLS: the listener must present the `CN=127.0.0.1` certificate with `SAN IP:127.0.0.1`
(thumbprint `2AA9B1C6B03814C7477D729B6DB9AC1074BF3B9B`, trusted in `CurrentUser\Root`), because the patcher
installs no certificate bypass — see P159.

Env for the standalone run: `NTR_CLIENT_VERSION=2.7.4330.0.0`, `NTR_GAME_CLIENT_VERSION=2.7.4330`,
`NTR_STC_VERSION=1186541`, `NTR_CODE_RES_VERSION=2.7.4330`,
`NTR_RES_VERSION=2.7.4330.14886.28279`, `NTR_BINARY_VERSION=2.7.4330.3201`,
`NTR_MUST_UPDATE_CLIENT=14631.28279`, `NTR_MUST_UPDATE_BIN=3201`, `NTR_MUST_UPDATE_STC=1181802`,
`NTR_RES_CDN`/`NTR_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod`.

Client tree: `F:/Exilium Standalone Global/GF2Exilium/GF2 Game`. DB: PostgreSQL 16, `ntrsimulator`,
password in `NTRSimulator/appsettings.json`. Client log: `GF2_Exilium_Data/LocalCache/Log/*.bin_c1`
(UTF-16LE).

## Tooling — captures, decoding, and where tools live

Tooling is **tracked** as of P264. One sub-folder per tool under [`tools/`](../tools/README.md); one page per tool
under [`docs/tools/`](tools/README.md). The code folder holds a pointer, the doc holds the design, the invariants
and the test plan — read the doc before using or changing a tool.

| Path | What | Status |
|---|---|---|
| [`tools/captures/`](../tools/captures/README.md) | **9 captures (18 MB) + 6 golden payloads** — the evidence set every tool self-tests against | committed |
| [`tools/capture/`](../tools/capture/README.md) | capture preflight/postflight — arm a session, refuse a worthless one | **spec** |
| [`tools/gf2cap/`](../tools/gf2cap/README.md) | decoder that reports **coverage**, not message count | **spec** |
| [`tools/framing/`](../tools/framing/README.md) | framing hypothesis sweep for `steam9`'s 344 KB stream | **spec** |
| `tools/ClientInspect/`, `X64Scan/`, `ClientIL/`, `IlProbe/`, `IlInjector/` | client analysis / injection projects — tracked for the first time (the upstream `tools/` ignore rule had been masking them) | as before |

Two facts established while assembling the fixtures, both measured rather than reasoned:

- **Every capture is pcapng**, including the eight named `.pcap` (`0a 0d 0d 0a`). Sniff the magic; a decoder that
  dispatches on the extension picks the wrong parser and it reads as a framing problem.
- **`encryptionByte = bodyLen >> 8`**, proven on four messages where `>>8` and `/255` disagree (`steam6`,
  `retail3`). `docs/gf2_encryption_logic.md` has been corrected; `MainMessage.cs:110` was right all along.

Which capture proves which claim is a table, not folklore: [`docs/tools/captures.md`](tools/captures.md). A claim
cites a committed fixture or it is labelled inferred.

## Hard rule: never inject into the Steam-managed install

**The rule.** `C:\Personal Programs\Steam\steamapps\common\EXILIUM` (Steam AppID 3308670) is the
store-managed copy. It is read-only for inspection and **must never be injected, patched or launched by
us**, and no file inside it modified. The only client this project drives is the standalone install at
`F:\Exilium Standalone Global\GF2Exilium\GF2 Game`.

**Passive capture is not injection (P266).** Observing the Steam client's packets with `pktmon`
([`tools/capture/`](../tools/capture/README.md)) reads frames already leaving the machine and touches nothing in
the process or its files — so it is allowed, and it is the main source of retail reference captures. What stays
forbidden is injecting into that client, patching it, launching it through our launcher, or modifying a file
inside it.

**Why injecting there cannot work — it fails silently.** The HaoPlay SDK authenticates through Steam: at
`_Login()` the patched process **exits by design** and Steam starts its own registered installation. That
second `GF2_Exilium.exe` never passed through the launcher, and Steam owns its lifetime and its files. So an
injection there produces no patched session — the game simply carries on unpatched — and there is nothing to
see: the exit is the documented handoff, not a crash, so a wasted injection looks exactly like a successful
one. Worst case it also hooks a binary the user never asked us to modify.

**The exact mechanism that caused the incident.** Two defects, both in `launcher/src/main.rs`:

1. The launcher started the target by **bare name** (`GF2_Exilium.exe`) with `lpCurrentDirectory = NULL`, so
   the real target was decided by whatever directory the launcher happened to be run from. Run it from the
   Steam library and it launched and injected the original installation instead of the working copy
   (`main.rs:24-27`).
2. The watch-and-inject loop matches on **process name** (`WATCH_EXE = "GF2_Exilium.exe"`, `main.rs:293`), so
   a Steam copy running alongside the standalone client is a valid match — and the loop was not calling the
   guard that already existed, so it injected there.

**What enforces it now.**

| Mechanism | Where |
|---|---|
| Target and working directory are absolute, never resolved from the CWD | `EXPECTED_TARGET`/`EXPECTED_DIR`, `main.rs:28,31` |
| `validate_target` rejects non-absolute paths, any name that is not `GF2_Exilium.exe`, **any path with a `steamapps` component** (every component, case-insensitive, checked *before* the directory test), and any parent outside `ALLOWED_PARENT_DIRS` (`EXILIUM`, `GF2 Game`) | `main.rs:101-147` |
| Validation runs on the **canonicalised** path, so junctions and `..` cannot smuggle the original past it | `resolve_target`, `main.rs:153-175` |
| The watcher re-validates `image_of(pid)` before `OpenProcess`, logs `skipping pid <n>: <reason>` and marks the pid handled | `main.rs:423-427` |
| Watch mode can be disabled entirely | `--no-watch`, `main.rs:452` |

**Standing rule for any new injection path** — a second launcher, a Frida session, a handoff watcher, a test
harness, anything:

1. It calls `validate_target` / `resolve_target` on the **resolved image path of the specific process**, not
   on a name it saw.
2. It **never matches on process name alone**. A name is a candidate filter at most; the path guard is the
   gate.
3. It never derives its target from the current working directory or from a relative name.
4. If it cannot resolve the image path, it refuses to inject rather than guessing.

Watch-and-inject stays enabled by default (`--no-watch` disables it) *because* it now goes through the same
guard; that guard is the condition of its existence, not an optional extra.

## Replaying a request instead of asking someone to test it

`python tools/replay/replay.py live <capture> --id <N>` logs in through the SDK (`POST /passport/mail_login`),
frames the captured `CS_*`, sends it to `127.0.0.1:7001`, reads our `SC_*`, and diffs it against retail's bytes.
Use it before every "does our reply look right?" question — it replaces relaunch-and-screenshot.

| Command | Use |
|---|---|
| `replay list <capture>` | which exchanges a capture holds (request id, reply id, sizes) |
| `replay extract <capture> --id N --out DIR` | payload pairs on disk, for repeated comparisons |
| `replay compare a.bin b.bin` | byte + keyed field diff between two payloads |
| `replay live <capture> --id N [--allow-state-change]` | full round-trip; **only `CS_Sync` is sent without the flag** |
| `replay verify [--live]` | 27 checks offline, 30 with a running server |

Measured on the starter account (P282): `SC_Index` is 7,918 B against retail's 14,442 B, but with `--shape` it
is **an exact structural match** (3 identical signature sets) — the gap is account data, not protocol.

`replay script <capture>` replays a whole request sequence on one connection. Its first run found a real gap:
retail's `SC_Sync` carries `active_time` (`f2`, counting 30, 60, …), ours omitted it entirely (6 B vs 8 B). Fixed
in P283 — `Connection.ActiveSeconds` feeds both `SyncHandler` and `LoginHandler`.

## Protocol coverage: 20 % of 960 routed requests

`python tools/coverage/coverage.py report` — measured P281:

| | |
|---|---|
| `MsgId.cs` | 2,294 members, **only 182 explicitly numbered** (2,112 auto-increment) |
| client `CS_` messages | 961 · routed **960** (99.9 %) |
| implemented handlers | **192 / 960 = 20.0 %** |
| enum members naming no proto message | 133 |
| proto `CS_` with no route | 1 (`CS_BattlepassGetUniqueQuestReward`) |

Highest-coverage families are 11xxx (guns/weapons/helix, 30.3 %) and 10xxx (session/stage, 28.9 %); lowest is
20xxx (3.4 %). Because ids are auto-numbered, **never quote an id without recomputing it** — inserting one enum
member renumbers everything after it.

## Reading logs: fingerprint first

`%LOCALAPPDATA%Low/SunBorn/EXILIUM/Player.log` is written by **both** installs — our standalone `F:` client and
Steam retail — because they share the company/product name. Unity keeps one file and the last run wins, so the
log you open may belong to a retail session that never touched our server. Measured in P280: 176 Steam paths
at 10:13, zero Steam and one `F:` path after our launcher ran at 10:22.

Always ask the file who wrote it:

```bash
python tools/ntrlog/ntrlog.py fingerprint "$LOCALAPPDATA/../LocalLow/SunBorn/EXILIUM/Player.log"
python tools/ntrlog/ntrlog.py exceptions  <same> --top 5     # grouped by stack signature
python tools/ntrlog/ntrlog.py server      <server log> --top 8 # unanswered CS_*, retry storms
```

Expected fingerprint for the build we emulate: install `F:/Exilium Standalone Global/…`, gate
`3.0.5400.0.0 channel 5` → *Darkwinter (standalone Global)*. `3.0.5388` + channel `10001` is Steam/Haoplay and
nothing in it is evidence about our server. `Player-prev.log` is the previous session (the other install, if
you alternated).

## Resetting the account to the starter account

**The starter account is a snapshot, not a description.** `scripts/starter-account.sql` restores uid 1 to exactly the
state the account was in when the snapshot was taken (captured 2026-10-28). Run it with the server stopped:

```bash
export PATH="/c/Program Files/PostgreSQL/16/bin:$PATH"
export PGPASSWORD=$(python -c "import json,re;print(re.search(r'Password=([^;]+)',json.load(open('NTRSimulator/appsettings.json'))['ConnectionStrings']['Postgres'],re.I).group(1))")
psql -U postgres -d ntrsimulator -f scripts/starter-account.sql
```

The script deletes every account-scoped row for uid 1 and re-inserts the snapshot with **explicit row ids**
(`OVERRIDING SYSTEM VALUE`), then re-seeds the identity sequences, so the restored rows are byte-identical — including
`Guns.WeaponId` pointing at weapon rows 2069/2070.

### What the starter account contains

| Table | Rows | Contents |
|---|---|---|
| `Guns` | 2 | Nemesis `1008`, Groza `1017` — level 1, grade 0, class 1, exp/energy 120, costumes `1100803` / `1101705`, all talent state empty |
| `Weapons` | 52 | `11009` (`.50 Nemesis`, OM50) on 1008 and `11023` (**OTs-14**) on 1017, each level 1 with `Weapons.GunId` = the **doll id**; the remaining 50 are unassigned gacha weapons (`GunId = 0`) as captured |
| `Items` | 22 | every stackable set to **999,999,999** (Sardis Gold, Combat Report, Analysis Blueprint, Credit Token, Access Key, Basic Info Core, Collapse Piece, Targeted Access Permission, Redundant Pieces, Stock Boost Bar T1-T7, Transcription Conductor I-VI) |
| `Costumes` | 177 | every costume |
| `CostumeParts` | 327 in the script | every accessory. The file restores **327** rows; a login then tops the account up to `PartsListData`'s **338** rows (P155 grant), so a live account reads **338** — both numbers are correct for their moment |
| `GachaProgress` | 19 | `Step 0`, pity counters as captured (P248 measured 19; the earlier "18" here was stale) |

Regenerate the snapshot after deliberately changing the starter definition:

```bash
python ~/AppData/Local/hermes/cache/scratch/p153/make_starter_snapshot.py   # rewrites scripts/starter-account.sql
```

`Weapons.GunId` holds the **doll id** (`Guns.GunId`, e.g. 1008), NOT `Guns.Id`: `GunService.CreateDefaultWeapon` is
called with `gData.Id` (the doll id) and the client resolves the weapon's owner through it. A row id there leaves the
weapon screen showing `TEXTNAME` instead of the doll's name.


## Restarting game + server (the loop to use for every test)

Every change needs the server restarted, and the client relaunched through the launcher so the hook
re-injects. These exact commands are proven on this host; run them in this order.

```bash
# 1. stop everything (MSYS_NO_PATHCONV keeps PowerShell seeing native paths)
export MSYS_NO_PATHCONV=1
powershell -NoProfile -Command "Get-Process GF2_Exilium,launcher,NTRSimulator -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id \$_.Id -Force }"
sleep 3

# 2. build (with the processes stopped, otherwise the DLLs are locked and you get CS errors)
export PATH="/c/Program Files/dotnet:$PATH"
cd "C:/Personal Programs/NTRSimulator-main" && dotnet build NTRSimulator.sln | grep -E 'error CS|Build succeeded|Error\(s\)'

# 3. start the server as a TRACKED BACKGROUND PROCESS (never with a bare `&`)
#    terminal(background=true, command='bash "$HOME/AppData/Local/hermes/cache/scratch/p133/start-server.sh" <logpath>')
#    then health-check it in a separate call — the server needs ~16 s to bind:
sleep 16 && python -c "
import ssl,urllib.request
ctx=ssl.create_default_context(); ctx.check_hostname=False; ctx.verify_mode=ssl.CERT_NONE
print(urllib.request.urlopen('https://127.0.0.1/zone/gatelist?version=2.7.4330.0.0&type_id=3&game_channel_id=5', timeout=10, context=ctx).status)"

# 4. relaunch the client (launcher watches for the process and injects daiyan.dll)
cd "C:/Personal Programs/NTRSimulator-main/daiyan-patcher-0.2.0/target/release"
./launcher.exe > "<logpath>" 2>&1 &
sleep 8 && grep -c Injected "<logpath>"     # must print 1
```

Rules that save time:

- **Never** background with `&` inside a foreground `terminal` call — the tool rejects it. Use
  `background=true` for anything long-lived, then health-check separately.
- Killing the server between builds is mandatory; file locks produce ~14 phantom `error CS` lines.
- The client must be closed before editing anything it loads; the launcher re-injects on relaunch.
- After a restart, `grep` the new server log for the lines the change is supposed to emit — do not
  assume it took effect because the build succeeded.

## Fixed and verified in game this session

1. **Doll invisible after a draw** — the draw reply never refreshed the roster. Now sends
   `SC_Guns` + `SC_GunWeapons` after the save.
2. **Default outfits shown as locked** — owning a doll never granted its outfit. `CostumeEntity` is
   now granted with the doll (`Costumes` went 0 → 2).
3. **Refitting room dropped dolls; un-obtained list collapsed** — *root cause*:
   `LobbyHandler.HandleLobbyGetGunSetting` returned **every doll in the game** (`1001–1078`)
   regardless of ownership, so the client's "player's set" contradicted `SC_Guns` on every rebuild and
   it intermittently dropped an entry. Now built from `IInventoryService.GetPlayerInventory<GunEntity>`.
4. **Duplicates** — a second copy now grants 30 archive items instead of nothing; new dolls start at
   `Grade = 0` (was hardcoded 6); `HandleGunUpgrade` implemented (30 archives → +1 grade, cap V6).
5. **Banners vanishing by themselves (P131)** — not a payload defect. `SC_Sync.timestamp` is Unix
   **seconds**; the 30 s heartbeat sent **milliseconds**, so the client's server clock jumped ~1007×
   on the first heartbeat and every schedule window closed at once. The clock is now pinned in
   `StaticConfig.ServerTimeUnix` (`1779518860` = 2026-05-23, four days inside the advertised banner
   window), used by both the login bundle and `SyncHandler`; `NTR_SERVER_TIME` overrides, `/timewarp`
   still wins. Verified in game: banners persist.
6. **Gacha distribution (P132)** — character banners now draw at the disclosed **base** rates (Elite
   0.6 %, Standard doll 3 %, Standard weapon 3 %), the 10th access re-normalises over the three
   non-retired outcomes instead of cutting at an absolute 3 %, and pity is per banner (80 for
   characters) instead of a global 50. Free pulls, permanently open banners, no carry-over.

## Open issues

### Deferred / brute-forced — do not report as fixed

- **Common Key node `#-02` (`1005007001`) cannot be activated.** The client refuses it with *"Must unlock all
  previous nodes"* even with all twelve predecessors active (mask `4095`), and the rule lives in IL2CPP code that
  cannot be read (`ilspycmd` aborts, `global-metadata.dat` is encrypted at rest, a 3 GB live-memory sweep found no
  decrypted header — audit Phases 258–259). **We force it**: every owned doll gets its Common Key in the key
  inventory plus field 44 set, so the column reads *Claimed* and the key is installable. The node bit stays **off**,
  so the node's own effect never applies. This is a workaround, not parity.
- Everything else about the rings — activation of ordinary nodes, per-slot install/uninstall, cross-doll installation
  of universal keys, live repaint — is real server behaviour and was verified in game.

_Full detail: `docs/neural-helix.md` §12 (status banner) and §13; audit Phase 262._


1. ~~**Banner disappears by itself after rendering.**~~ **Closed in P131** — the cause was the server
   clock, not the cumulative payload: `SC_Sync.timestamp` is seconds, the heartbeat sent milliseconds.
   Contract kept for reference: `SC_GetGachaCumulativeInfo.EMFOHMKKMKA` = `bannerId → KBDFEEOPPJK
   { GachaTimes: uint, Rewards: RepeatedField<uint> }`, filled by the shared `BuildCumulativeInfo(uid)`.
   The earlier suspicion that `4101` (`times 0`, `rewards 0`) was "treated as invalid" was **wrong**.
2. ~~**Pity mismatch**~~ **Closed in P132** — character banners use 80, the 50 belonged to a special
   banner type. Pity is now per banner in `GachaRules.PityFor` and read by the draw, the reply's
   `GachaRecord`/`GachaDetails` limits and `SC_Record.guarantee`.
3. ~~**`HandleGachaOnetime` unimplemented**~~ **Implemented** — single Access pulls share the same
   counter and now carry a non-null `Gacha` record so the result card cannot fault.
4. **Gacha result cards never render** — client `NullReferenceException` inside
   `COBJOAICOKI.BLMGMJOJNEB(PBABIMBONIA)`; suspect a null field on weapon drops, not bad ids.
5. ~~Archive item id assumed `doll*10 + 1`~~ **Wrong — fixed in P136.** The archive is
   `GunData.CoreItemId` (Groza 1017 → **4017**); `doll*10+1` pointed at ids that exist in no table and
   collided with real weapon ids. Existing phantom/inflated `Items` rows were repaired in P136.3.
6. ~~**Duplicate conversion in the result grid**~~ **Closed in P139.** The retail capture settled it: a
   converted duplicate sends `item_id` = the doll, `ext_items { CoreItemId: 30 }`, and **no `item_num`** —
   `item_num = 1` was what made the grid paint it as a real grant (NEW, no chip). Verified in game: chip
   renders, no NEW label, in both the reveal and the grid. Remaining sub-item: the 8th-plus-copy piece
   conversion (`tran_items { 47: 18 }`) is not modelled yet.
7. **Gacha sprawl** — `NTR_GACHA_MINIMAL=1` still suppresses the ~19-message side-effect batch, and
   `NTR_GACHA_COUNTERS` is still off.
8. **Accessory selection does not survive a relaunch — ACCEPTED as-is (P160).** All costumes and accessories
   are unlocked (P154/P155) and the doll's outfit persists across restarts (P156), but the three accessory
   slots (Headwear / Top / Legwear) come back as the costume's default combination. The client never reads the
   saved value back: `Gun.costume_parts` has **0 referencing methods** in `Assembly-CSharp`, and pushing
   `SC_GunCostumeParts` at login, on Barrack load and on sync all changed nothing (P157/P158). Decision taken
   in P160: accept, do not spend more on it. Revisit only if `Assembly-CSharp.dll.bytes_HUDll.u` (152 MB,
   packaged/not a PE) is ever decoded, or a newer client build behaves differently.
9. ~~**Battles have no player units**~~ **FIXED in P205 — the dolls deploy and combat is playable.** The cause was
   never the team payload: a GF2 main message with a **non-zero encryption byte** must XOR-mask the low byte of its
   length, and retail sets that byte to `body length >> 8`. The hand-built `SC_StageInto` path passed `0`, so every
   reply over 256 bytes was silently discarded (`CS_StageInto` retried 235+ times, `收到 into stage 消息` never logged),
   while the small experimental payloads passed and merely failed to spawn dolls — which is why the search kept
   chasing camp contents. Fix is three lines in `StageHandler.SendStageIntoRaw`; see the P205 section of the audit.
   Two further requirements, both verified: the stage's fields must be written in retail's order (`f9` camps before
   `f16`), and the reply must carry the **request's** sequence id, captured before the inventory query.
   **Closed in P206-P213:** the camp unit needs no captured data at all. The mandatory `f11` block is generated from
   the doll's own id (`f6` = `dollId*10000 + {0101,0401,0501,0701,0801}`, `f9` = 5110091, `f12` = 10000002), so every
   doll deploys with her own skills, and `f22` is built from `GunData` field 40 -> `PropertyData` (verified in game:
   Sakura 89/65/216, Soppo 97/62/240 match their rows exactly). The captured-doll table is deleted. Remaining limit:
   `PropertyData` rows are level-1 stats and every doll on this account is level 1, so level scaling, talents and
   weapon bonuses are not modelled.
10. **Client static analysis is blocked (P162.4).** The shipped `Codes/*.dll.bytes` are NOT the running code —
   `BattleDirector`, a string logged every frame, appears in none of the 34 assemblies. The runtime code lives
   in the `*_HUDll.u` hot-update payloads. This also voids P158's "0 methods reference costume_parts" claim as
   evidence; the live experiments remain the support for the accessory limitation.
0b. **Future dolls: modelled, clock-gated, and the gate stops at Cecilia (P243).** `NTR_SERVER_TIME` is
   pinned to **1793349000 (2026-10-30 12:00)** — one day past the rotation start. Stepping further shows
   Koleda `1079`, Asteria `1080` (unowned, fully modelled) and Cecilia `1082`, but **Eagletta `1081`,
   Agent `1083` and Colphne Doppelgaenger `1084` never appear at any date up to +210 days**, and the order
   is not the release ordinal. The eight current banners had their `end_time` extended +2 years
   (→ 2028-11-18) so the rail survives a forward clock; `GachaData.bytes.orig-backup` predates all edits.
   Full record: `docs/audit/06-phases-241-332.md` P243 and `docs/doll-release-order.md`.

0a. **Content gates on 3.0.5400 are date-driven (P242).** New dolls/banners appear only when the server
   clock is inside the table window; `scripts/run-server-global-3.0.cmd` pins `NTR_SERVER_TIME=1793349000`
   (2026-10-30 12:00) for that reason. Two server defects were also fixed and should be kept regardless:
   `SC_Index` type 10 is now derived from `GunData` × ownership (the literal ended at `1077` and hardcoded the
   old account's flags), and `SC_LobbyGetGunSetting` is pushed at login (the 3.0 client never requests it,
   the 2.7 one always did). The `us/GachaData.bytes` window patch is now redundant and can be reverted from
   `GachaData.bytes.orig-backup`.

0. ~~**3.0.5400 migration — client reaches the lobby (P241).**~~ **Login verified on 3.0.5400**: `CS_Login`
   answered, 175 sequenced packets, no download or force-update gates. The patcher needed a fourth profile
   (image `0x05E1C000`) and the server needed the official `ResVersion 3.0.5400.15024.28917`. **Still 2.7-era:
   the server's table set** — back up `bin/Debug/net8.0/Resources/Tables` (not in git, no table dir in the E:
   backup) before staging the 3.0 tables, and re-test every subsystem. Was: The client updated to
   `3.0.5400`; `GameAssembly.dll` is `SizeOfImage 0x05E1C000` (2.7 was `0x05740000`). The patcher had no
   profile for it and silently installed no hooks, which is why the client reached the real SDK hosts and the
   emulator saw zero packets. A fourth profile (`global-3.0.5400-mica-us`, make `0x3E7AB40`, set `0x3E72AF0`)
   fixes the redirect, and `scripts/run-server-global-3.0.cmd` clears the force-update gate. Blocked now on
   `LuaPack DownLoadFailed!` — the client never reaches the game socket, so no 3.0 protocol has been tested.
   Full record: `docs/audit/06-phases-241-332.md`.
11. ~~**Neural Helix activation does not survive a relog**~~ **CLOSED in P249 — fixed and verified in game.**
   The client does not rebuild activation from `talent_tree` (f46); it reads `Gun.DKKBDFJPOOA` (**field 51**), a
   packed `repeated uint32` bitmask of the doll's activated nodes (a 14-node doll reads `16383` when full,
   `1` with only her root). Retail never sends f46 at all — absent on all 39 dolls of `steam6`/`steam9` — which
   is why three replay channels failed. `Services/DollTalentMask.cs` now derives the mask from `TalentTree` and
   every `Gun` construction site sends it. The evidence needed a decoder fix first: the body length is
   XOR-masked, and the old decoder skipped every message ≥ 256 bytes, `SC_Guns` included. Record:
   `docs/neural-helix.md` §7.
12. **Dorm poses still level-gated — OPEN.** `SC_DormInfo` now carries the real per-doll map, yet Deep Sleep /
   Observing / Pondering stay padlocked on a level-60 doll. "Decorating" unlocking was the *wear this skin*
   condition, so it is **not** evidence that the level gate moved.
13. **Pattern Remolder (Refitting Room) still locked — OPEN.** The weapon reads `Lv.60` while the slot still says
   "Level 55"; `398052` is the display hint, not the unlock key. Retail appears to send no core state at login, and
   the 2.0 decoder cannot read its large-payload frames (P239).

## Dead ends — do not retry

- Root `LocalCache/Data/Table/*.bytes` are **not read** by the client: deleting `CostumeData.bytes` changed
  nothing, no error, file not recreated. All table patching there was inert. **Scope: the root directory
  only** — the client reads the per-region copies (P147).
- Bundles are not a table source: GF2's XOR is invertible (`scratch/p138/gf2bundle.py`, key =
  `header ^ "UnityFS\0"+version`, first `0x8000` bytes), but all **8,055** bundles were decrypted and
  contain **zero** table `TextAsset`s and no `Skin_0001` marker.
- Completing `CostumeData` (53 → 104 rows) had **no effect**; pointing a doll at another doll's costume
  empties the entire room.
- `CostumeId = 0` is **not** "no outfit" — it breaks the refitting room outright.
- **Accessory persistence (P157/P158/P160):** do not retry `Gun.costume_parts` in the doll list, a pushed
  `SC_GunCostumeParts` (login, Barrack load, sync), or DB edits to `Guns.CostumeParts` as a way to restore the
  player's accessory choice. The client writes that field and never reads it; every channel was tried in game
  and the metadata scan agrees (0 referencing methods in `Assembly-CSharp`). Accepted as a limitation.
- Missing-table log noise (`500261`, `63408–63410`) belongs to `AchievementChallengeData` /
  `Rouge2ChipPoolData`; unrelated to dolls.

## Useful scratch tooling

| Path | Purpose |
|---|---|
| `NTRSimulator/bin/Debug/net8.0/NTRSimulator.exe` | server launch (content root must be that folder) |
| `scratch/p153/scan/` | metadata scanner: which methods reference a *member* by name (validated: 35 hits on the server's own proto dll) |
| `scratch/p153/scan2/` | same for *types*, e.g. "who references `SC_GunCostumeParts`" (found: nobody) |
| `scratch/p153/scan3/` | string-literal scanner — **broken** (returns 0 on a control); fix before trusting |
| `scratch/p135/table_probe2.py` | read `.bytes` tables into `(field, value)` pairs |
| `scratch/p137/fill_costumes.py` | append rows to a `.bytes` table (verified re-parse before swap) |
| `scratch/p138/gf2bundle.py` | decrypt / re-encrypt GF2 `.bundle` (XOR, lossless) |
| `scratch/p139/marker.py` | snapshot + diff the client log around a reproduction |
| `scratch/p140/save-backup/` | CSVs of the pre-reset save |
| `scratch/p142/gf2_capture.py` | decode a retail/emulator capture: pcapng or pcap → TCP → GF2 main messages → protobuf fields. Handles bare-IP frames from a TUN adapter |
| `~/mica-pull.pcapng` | retail ten-pull capture (V2Ray TUN, game host `172.65.178.147:7015`) — the source of the P139 contract |
| `patch_gacha_duration.py` (**repo root**, not scratch — `.gitignore` excludes any `tools/` dir; root is where `proxy.py` lives) | rewrite a banner's `end_time` in `us/GachaData.bytes`; dry-runs, backs up to `.bak`, re-parses what it writes (P147) |

## Resume here — 2026-10-24 session (Phases 139-147)

Everything below is verified in game unless marked otherwise. Full reasoning lives in
`docs/audit/` (index: `audit/README.md`) under the matching phase.

### The one thing not to get wrong

**The clock gates CONTENT, not just banners — dolls included.** Doll availability on `3.0.5400` is
date-gated by `SC_Sync.timestamp` exactly like a banner card: with the host clock before the rotation's
start (`2026-10-29 16:30`) the new dolls were absent from the refitting room in **both** tabs, and no table
or message change fixed it. `NTR_SERVER_TIME` set past the start made them appear (P242). Check
`SC_Sync.timestamp` against the table windows **before** touching tables — see the old note below.
**Do not pin the server clock to make banners behave.** `StaticConfig.ServerTimeUnix` now follows the host
clock, and that clock **selects the banner rotation**: the client carries the whole shipped schedule and lists
the entries whose window contains it. Pinning to 2026-05-23 (P131) made banners stop disappearing *and silently
froze the rotation on that week* — it showed Phaetusa/Alva/Dushevnaya while the live service runs Mityl/Liushih
on the identical client. `NTR_SERVER_TIME=<epoch>` is the intentional override for choosing a rotation.

### Landed and verified this session

| Phase | Change | Evidence |
|---|---|---|
| 139 | Duplicate doll drops match retail exactly: `item_id` = doll, `ext_items { CoreItemId: 30 }`, **no** `item_num` | grid shows the `30` chip, no NEW tag |
| 140 | Elite pool is curated per banner: rate-up + the seven standard SSRs (1015, 1021, 1025, 1027, 1029, 1033, 1043) | Mechty can no longer drop from the Phaetusa banner |
| 141 | Pity countdown is live: `limit - Elite-free streak` in `SC_Record.guarantee` and per draw | display moved 53 → 51, reset 80 |
| 142 | Lost 50/50 arms `GachaProgress.SsrUp`; next Elite is the rate-up, then the flag clears | guaranteed pull returned Phaetusa |
| 143 | Fortification sends the archive spend back; a spent-to-zero item is sent as an explicit `0` | verified on 1015, 1033, 1043 |
| 144 | Weapon drops create `WeaponEntity` instances + `SC_NewGunWeapon`, drop `relate` = instance id | 19 → 120 weapon rows |
| 145 | Rail is not server-controlled (7 tests) — superseded by 146 | — |
| 146 | The **clock** selects the rotation | real time → Mityl/Liushih appeared |
| 147 | A banner's **duration** is one `int64` in the client's region table; Mityl's window widened to 200 days | card reads "Ends in 199 days 23 hours" |
| 148 | Phaetusa's rules applied to the whole October rotation: featured dolls, per-banner Elite pool, all served | `pools E8+up1077`; 1077 and 1049 dropped; login map carries 4 banners |
| 149 | Weapon banners modelled ("Military Upgrade"): 0.7 % / 7 % / retired, 75 % rate-up, ramp 50→70, no dolls | `pools E8+up10773/S0/SW18/RW18`; 0 doll drops in 120; lost rate-up delivered the featured weapon next |
| 150 | **Every banner at once**: all 93 character + 93 weapon rows widened to 2028-10-23 | rail scrolls through the old banners, they render, "Ends in 729 days 23 hours" |
| 151 | Drops read from the client's own `GachaData` table instead of hand-written lists | `211 banners read`; login map carries 186 counters; `2001 -> 70` / `3001 -> 80` per type |
| 152 | Character rate-ups: `f30` is a decimal **string**, not a varint — every character banner had `up0` | `pools E8+up1076`; Soppo dropped, roster 22 → 23, pity reset |
| 153 | Re-runs closed: one card per character/weapon, newest run kept | 186 → 86 cards; `86 featured ids, 0 with >1 card`; server serves 86 |
| 154 | Every account owns every costume (login-time grant, `NTR_ALL_COSTUMES=0` disables) | `granted all costumes to uid 1 (25 -> 104)`, 0 errors |
| 155 | Costume accessories: separate inventory (`PartsListData`, 327 rows) granted at login, and index type 14 now reports `true` instead of `false` | `granted all costume accessories to uid 1 (0 -> 327)`, 327 distinct ids, 0 errors |
| 156 | Outfit choice persists: `HandleGunCostume` / `HandleGunCostumeParts` save `Guns.CostumeId` + `CostumeParts` instead of only echoing | build 0 errors, 0 ERR/FTL; costume verified in game |
| 157 | Accessories after relaunch — **open**. Encoding cracked (4 bits/slot, 1-based, head/top/leg); client never reads `costume_parts` (0 refs in `Assembly-CSharp`) | values `274/275/531/787`; every push ignored; speculative pushes reverted |
| 158 | Cosmetics dug to the bottom: client assemblies scanned with custom metadata tools (control-validated), 4 delivery channels tried live | `Assembly-CSharp` has **no type reference** to `GunCostumeParts`; accessory state is write-only in this build; options recorded (ilhook / hot-update payload / accept) |
| 159 | Login restored: trusted the `CN=127.0.0.1` cert (SAN `IP:127.0.0.1`) and attached it in `Program.cs`; Global env vars moved into `scripts/run-server-global.cmd`; `appsettings.json` now copied to output | `/passport/auto_login` 200, `CS_Login` served, 211 banners, 26 dolls, 0 errors |
| 160 | Cosmetics: accessory persistence **accepted as a limitation** (option 3 of 3), revisit triggers recorded | no code change; decision + evidence pointer in the audit |
| 162 | Target Practice (first battle): `HandleStageStart`, `HandleStageUsableGuns`, `HandleStageInto` implemented — arena, deployment and combat start work; **player dolls do not spawn** | `StageInto: … -> battle …`, client logs `[预部署] teamData … Gun count 0`; open |
| 163 | Battle team hunt: `SC_GetCustomFormation` filled from `GunEntity` (kept); `lineup_guns` keyed by deploy point (regressed the picker, **reverted**; combat start was never broken). Campaign 1-1 fails like Target Practice, so the gap is general | `CustomFormation: uid 1 -> 5 dolls …`; picker back to full roster; **battle still has no units** |
| 164 | Client instrumentation: proved the build is IL2CPP with stripped bodies + encrypted metadata strings; the client **log carries stack traces** (usable symbol map); `CS_StageResult`/`Next`/`Confirm`/`Exit` now answered | `Mapped MsgCsStageResult -> StageResultHandler.HandleStageResult`, 0 errors; `memscan` finds literals in 27 s |
| 165 | Client instrumentation: proved the build is IL2CPP with a metadata-only assembly and encrypted metadata strings; the **client log carries stack traces** (usable symbol map) | `memscan` finds literals in 27 s |
| 166 | **Captured a live retail battle** (Steam client 2.0.3936 via TUN + pktmon) and decoded it: player side = **1**, team travels in `StageBattle.Camps`, `UserSides` maps uid → side | `decode_capture.py` reads StageStart/UsableGuns/StageInto/StageResult |
| 167-172 | Side 1, `UserSides`, `PredeploymentComplated`, `FormationId` + `NeedSyncFormation`; formation reply verified in game as preset 1 "Default" | **"Preset Synced Default"** toast (turn colour is not evidence — corrected), still no dolls |
| 173 | Found `GoogIeProtobufOverwriteProtos=true` (build overwrites `protos/`) and that the camp-unit type is declared empty in the checked-in C# | set to `false`; camps now built on the wire |
| 174 | Hand-built `SC_StageInto` with a `camps` field via `SendRawMainMessageHexStream`; fixed msgId + body-length framing bugs that hung the client | builds, 0 errors; no visible change in battle |

> **Table trap worth remembering:** `GachaData` stores the featured doll (`f30`) as text, and the weapon
> featured (`f29`) as a `"5:10763,4:…"` string. Only ids inside the pool strings (`f22`/`f23`) are decimal
> text too — the numeric fields (`f1`, `f4`, `f7`, `f8`, `f11`) are the varints.

### Changing a banner's window (P147) — the procedure, proven

A card's *"Ends in D days H hours"* is `GachaData.end_time − SC_Sync.timestamp`, computed by the client
from its **own** table. The server cannot move it. The table is the region copy:

```
…\GF2_Exilium_Data\LocalCache\Data\Table\us\GachaData.bytes      (us = the standalone Global build)
```

`GachaData.bytes` exists **only** in the region dirs (`intl jp kr tw us vn`); the root
`LocalCache\Data\Table\` that `TableService` fills has none, which is why the server side never saw these
windows. `StaticTable.dll.bytes` (the P146.5 guess) holds no table values — only .NET type/field names.

```bash
# 1. close the client — it holds the table open and only re-reads it at startup
export MSYS_NO_PATHCONV=1
powershell -NoProfile -Command "Get-Process GF2_Exilium,launcher -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id \$_.Id -Force }"

# 2. dry run (prints the row before/after, writes <table>.patched), then install
cd "C:/Personal Programs/NTRSimulator-main"
python patch_gacha_duration.py 248001 $(( $(date +%s) + 200*86400 ))          # preview
python patch_gacha_duration.py 248001 $(( $(date +%s) + 200*86400 )) --apply   # backs up to .bak

# 3. relaunch through the launcher; the card picks the new value up at login
```

Facts that make the tool safe to reuse: header `f3` entries are `{key = (rowId−1)/10, {offset, length}}`,
records are `0x0A <varint len> <row>`, and the tool rebuilds every offset before installing then re-parses
what it wrote. Only `f8` changes. It refuses a row with no `end_time`.

Row `248001` in the `us` table, for reference: start `1791464400`, end **now `1810132380`** (2027-05-12
14:33 UTC), `ssr_times` **70**, Elite pool string `5:1077:1015:1021:1025:10…`, `f32` =
`MitylSSR01_GunGetShow` → **the featured doll is `1077`**.

### Open, with the exact next action

1. ~~**Register `248001` (Mityl).**~~ **Closed in P148** — and it did not stop at Mityl: all three character
   banners on the rail are registered (`ServedBanners` = `168001, 248001, 201001, 209001`), each with its
   disclosed featured doll (Mityl `1077`, Liushih `1072`, Cheyanne `1070`) and its own Elite pool. No pull was
   needed on Liushih's card: the dolls came out of `us/GachaData.bytes` (`f30`, `f32`, `f22`). The login
   guarantee map is now built from `ServedBanners`, so a new banner cannot be left printing "0 access(es)".
2. **Reviving an expired banner — the lever is located, the demonstration is not done.** The window is
   `GachaData.end_time` in `us/GachaData.bytes`, and P147 proved it is writable and honoured by the client
   (Mityl shows 200 days). To bring an expired banner back *alongside* the current rotation, widen its row's
   `end_time` forward instead of moving the clock — the expired cards already present in the table
   (`168001`/`162001` end `1780527599`, `169001` shares it) are the candidates. Steps 3–4 of audit P146.5
   ("anchor the schedule in `StaticTable.dll`") are superseded: the schedule is not in that assembly.
3. **`SC_PlanActivity` ids are fabricated.** Type 6 sends `63409/63410/63408`, type 5 sends `500261/50064`; none
   exist in any table, and the client logs `StcTableDataMap… 表ID:… 找不到` **546 times per session**. Replace with
   real ids or send empty lists.
4. **4101's pity limit.** Retail's `SC_Record.limit` says `{4001: 50, 4101: 50}`; we send 80. Unconfirmed either
   way — the 80 came from "character banners are 80", which is true of 168001.
5. **8th+ duplicate copies** should convert to Redundant Pieces (`tran_items { 47: 18 }`), not more archives.
   Needs a per-doll copy count (archives ÷ 30 already implies it) and a currency for item 47.
6. **Deviation, deliberate:** item grants use `SC_Items` rather than retail's `SC_UpdateItem { item_id, item_num }`.
   The `SC_Items` path is verified working; switching is a separate change with its own regression surface.
7. ~~**Weapon banners are not modelled.**~~ **Closed in P149** — `249001`, `202001`, `210001` now run a weapon
   engine: Elite 0.7 % / Standard 7 % / Retired 92.3 % base, 75 % rate-up share, ramp from 50 with an Elite
   guaranteed by 70, every-10th floor, no dolls in any pool, and 12/60 Redundant Pieces per rule 4. Two
   leftovers: **Withdrawal Receipts have no item id** (rule 4's 2 per retired weapon is logged, not granted —
   `GachaData`/`ItemData` carry no names and localization is not in the client tree we can read), and the
   Standard rate-up trio is split uniformly because the screen states only the group's 75 %.
8. **The every-10 floor is measured against the wrong counter (P149 finding, affects character banners too).**
   The disclosure says you cannot see ten non-Standard-or-Elite accesses in a row; the code forces the 10th
   access of every ten. Simulated: forced-every-10th gives Standard 15.1 % (characters) / 15.9 % (weapons)
   against disclosed 13.0 % / 13.6 %; a "no Standard in the last 10" model gives 12.1 % / 12.6 % — closer, still
   ~0.9 short. The fix needs a persisted Standard-free streak on `GachaProgress` (column + migration), so it was
   not folded into P149. Elite rates are unaffected and match to two decimals (1.89 % / 2.18 %).
9. **The draw reply still carries a ~230-entry canned `Guarantee` map** (`GachaHandler.cs` ~`:800` ten-pull,
   the single-pull twin below it) that `ApplyPityCounters` now overlays with the ~186 served entries — the same
   defect P145 removed from `SC_Record`, and pure packet weight. Mechanical deletion, but it edits the reply the
   client dereferences, so do it with a pull to verify.
10. **The card prints the limit, not the countdown.** With `SC_Record.guarantee[248001] = 60` the card read
   "80 access(es)", and it still read 80 after 130 pulls. P141 saw the number move on Phaetusa (53 → 51, reset
   80), so some surface does read the countdown — which one is unresolved. Also unresolved: the table's
   `ssr_times` is **70** for every character banner while this server sends `CharacterPity` **80**.
11. **Select banners (types 6/7) and skin gachas (type 9) are not modelled.** 16 + 4 rows are parsed but
   `GachaBanner.IsModelled` excludes them, so a pull there runs the default engine. The Select banners are a
   "choose one of the pool" mechanic, not a rate-up banner.

### Dead ends — do not retry

- **Editing `.bytes` tables in the *root* `LocalCache/Data/Table`.** Those are the **server's** download
  copies (`TableService` fills 1,526 of them, including `GachaTypeListData.bytes`). Deleting
  `CostumeData.bytes` there changed nothing. That does **not** generalise to the region directories: the
  client reads `LocalCache/Data/Table/<region>/*.bytes`, and P147 changed a banner window by editing
  `us/GachaData.bytes`. Corrected in P147 — the old wording of this entry ("if a table must change, the
  compiled `StaticTable.dll` is the target") is **wrong**.
- **`CS_Plan` type 22, `SC_GachaList`, the `SC_Record.guarantee` map, `ServedBanners`** — none of them add, remove
  or repoint a Procurement card. Measured, seven ways.
- **`GachaTypeListData` row removal** — no effect, and the first attempt was also internally invalid: the table
  header carries the row-blob length and must be rewritten (`scratch/p152/patch_table.py` does it correctly).

### Server clock sanity

`SC_Sync.timestamp` is **seconds**. Milliseconds there advanced the client's clock ~1000× and closed every
window (P131). Anything that writes this value must stay in seconds.

---

## Resume here — 2026-10-27 session (Phases 220-228)

### Where things stand

The Neural Helix is **half working**: claiming the Common Key and activating nodes both work end to end, and the
Remolding/Refit screen renders correctly. The blocker is the client-side **level gate** on later nodes.

| Phase | What landed | Verified by |
|---|---|---|
| 220-223 | Neural expansion (`HandleGunClassUpdate`), starter materials (conductors 8328-8334, blueprint 8301), expansion animation is client-side | `GunClassUpdate: doll 1017 expanded to class 2` |
| 224 | Helix/remolding handlers were placeholder capture data, not a level bug | handler inventory |
| 225 | `IsAllTalentUnlock` is the unlock switch; Claim = `CS_GetGunPublicSkillItem` -> `SC_GetGunPublicSkillItem` | Common Key claimed in game |
| 226 | `Gun.WeaponId` is the weapon **row id**; two dolls pointed at another gun's weapon | 0 mismatches across 28 dolls |
| 227 | Capture decoding fixed; retail's talent block recorded; the fake talent state reverted | capture decodes with 0 misaligned bytes |
| 228 | **Activate Node implemented** — reply needs `FKOIBNPGCME`, not the deprecated `level`; conductors = 9006-9011 | Groza 1-02 activated and stayed lit |

### Open, with the exact next action

1. **Neural Helix level gate.** Groza is level 60 and node 2-02 still says "Doll reaches level 20". Eliminated:
   `level`, `authLevel`, `grade`, `gunClass`, `exp`, weapon level, `TalentTree`, key items, public talent items, and the
   retail talent block. **Next action:** capture a retail session where a node is *actually activated* (retail Papasha
   can do this at Lv20) and diff `SC_GunTalentLvUp` + the following `SC_Guns`. Decoder is ready.
2. **Material costs are not charged** on activation or level-up — deliberate, but if costs are wanted later,
   `HandleGunTalentLvUp` is where to deduct conductors 9006-9011.
3. **Talent state is not modelled.** `f42/f43/f45/f51/f52/f59` are the fields retail uses; a legit implementation needs
   per-doll key ownership persisted and granted on acquisition, not hardcoded. The columns already exist on `GunEntity`.

### Dead ends — do not retry

| Don't retry | Why it fails |
|---|---|
| Hardcoding the doll's talent block (`f42` 3 keys + `f43` 3 plug-ins + `f51` constant `16383`) | Keys appear in the Key screen, but the level gate stays red **and** it breaks something else. Reverted in P227. |
| Populating `Gun.TalentTree` (f46) to unlock nodes | Retail never sends `f46` at all; the client ignores it. Every experiment built on it was meaningless. |
| Filling `SC_Guns.IOEOJAFMAMG` | It is a **second collection merged into the roster**, not a lookup map — every doll appears twice. |
| Rewriting `Guns.WeaponId` to stc ids (`10131`-`11054`) | The column holds the weapon **row id** (`weapon.Id`); rewriting breaks every doll's weapon link. |
| Trusting a pcapng's linktype | TUN captures are **bare IPv4** under a fake Ethernet linktype — three captures looked empty for this reason. `gf2cap.py` handles it. |
| Decoding a capture whose packets are all port 443 | The session went out over TLS; nothing is recoverable. Dump a port histogram first and abandon it. |
| Reading the level gate off any field | `level`, `authLevel`, `grade`, `gunClass`, `exp` (incl. 5,000,000), weapon level, `TalentTree`, key items, public talent items and the retail talent block are all eliminated. |

### Tooling

| Path | What |
|---|---|
| `scratch/p153/gf2cap.py` | pcapng/pcap -> bare-IP-aware TCP reassembly -> GF2 main messages (BE bodyLen + XOR length) |
| `~/mica-pull.pcapng` | known-good retail capture used as the decoder's sanity check |
| `scratch/p153/scan_obj.py` | finds live `Gun` objects in client memory (`id, timestamp, level, class, costume, parts, grade, energy`) |

## Resume here — 2026-10-29 session (Phases 229–240)

**Changed this session**

| Commit | What |
|---|---|
| `7324a3e` | P238 — Helix unlock: each doll's condition ids go into the `SC_CountSection` achievement map (verified in game) |
| `17b2a68` | P240 — activation deadlock, phantom rewards, `TalentTree` persistence; new `docs/neural-helix.md` |
| `650cf71` | P240 — retail reply bytes corrected to the verified decode |
| `27647aa` | docs — audit split into `docs/audit/`, `docs/README.md` added |
| `5cc444e`, `757fa6d` | docs — pre-split capture notes marked provenance-unknown |

**Verified working in game**

- Gated Helix nodes are clickable — the achievement map is the gate, not a level comparison.
- "Activate node" activates, charges the cost and applies the effect.
- Phantom rewards gone: `FKOIBNPGCME = [level]`, not the nine-digit point id, on both reply paths.
- Activation reaches the database — the ids come back in the next login's `SC_Guns`.

**Open, in priority order**

1. **Relog restore of Helix activation** — the blocker. Cheapest test: set `is_all_talnet_unlock` (field 47) on
   **one** doll and relog. Second: dump our outbound `SC_Guns` bytes and hand-decode field 46 — the log prints the
   proto object, not the wire form.
2. Dorm pose gate and Pattern Remolder — see Open issues 12 and 13.
3. Do **not** replay activations more than once per login until the restore mechanism is understood: field 5 is
   what makes the client pay node rewards.

**Standing rules** — run fully offline, launch via `scripts/run-server-global.cmd` and `scripts/run-client.cmd`,
and never drive or capture the in-game UI: change, restart, then ask the user to test.

## Resume here — 2026-10-29 (Phase 241, 3.0.5400 migration)

**State:** client at `3.0.5400`, patcher fixed, SDK handshake reaching the emulator, game socket never opened.

| Commit/file | What |
|---|---|
| `daiyan/src/rvas.rs` | new profile `global-3.0.5400-mica-us` — image `0x05E1C000`, make `0x3E7AB40`, set `0x3E72AF0`, policy `GlobalMicaUs` |
| `daiyan/src/util.rs` | `IMAGE_SIZE_STANDALONE_GLOBAL_3_0` |
| `scripts/run-server-global-3.0.cmd` | 3.0 version advertisement, empty `MUST_UPDATE_*` |

**Verified this phase:** injection now installs hooks (SDK endpoints `/configs/5`, `/zone/gatelist`,
`/zone/client_res_v1`, `/client_config`, `/zone/collect_res` all answered 200 by the emulator); the
force-update box is gone; the client logs `二进制版本号是3.0.5400.3300`.

**Result: lobby reached.** `CS_Login` (10001) at 13:06:33, then `CS_ChangeLanguage`, `CS_GetPrefaceRecord`,
`CS_StageRecord`; 175 sequenced packets, zero download failures, zero message boxes. User-verified.

The last gate was the pack download: `ResVersion` must be the **official** `3.0.5400.15024.28917`. The
client's own `GameConfig.CacheResVersion` has `0` in the fourth segment and produces
`Unknown error occurred during download` at `0.00MB/0.00MB` with `LuaPack DownLoadFailed!`. Fetch the value
from `/zone/client_res_v1` rather than reading the client's config.

**Do not:** start the server with `scripts/run-server-global.cmd` (2.7 versions) against this client — it
forces an update prompt. Do not assume the Helix/dorm/remolding findings carry over by id: the tables were
rewritten and condition ids moved.

**Next after this:** ~~stage the 3.0 tables into the server~~ — **done, verified 2026-10-29**: all 1,572 root
tables in `NTRSimulator/bin/Debug/net8.0/Resources/Tables` are md5-identical to the client's
`LocalCache/Data/Table` set, `SquadTalent*`, `GunData`, `GunClassData`, `DormFormationData` and
`TalentKeyData` included. Then re-test each subsystem in game.

### Phase 242 — the date gate (do this first next time)

1. Print `SC_Sync.timestamp` and compare it to the window in the table (`GachaData.start/end`, and the
   doll's availability). A rotation that starts later today reads as "everything missing".
2. `NTR_SERVER_TIME=<epoch>` in `scripts/run-server-global-3.0.cmd` is the lever; no system clock change needed.
3. Only then look at tables or messages. This phase burned three layers (banner list, costume table, index
   literal) on a symptom a single clock comparison explains.

---

## Resume here — 2026-10-29 (Phase 249, Neural Helix relog restore)

**State:** activation survives a relogin, verified in game on `3.0.5400`. Stack unchanged: server from
`scripts/run-server-global-3.0.cmd`, client via `scripts/run-client.cmd`.

| What | Where |
|---|---|
| The restore field is `Gun.DKKBDFJPOOA` (**51**), a packed bitmask of the doll's activated nodes | `docs/neural-helix.md` §7.1 |
| Bit index = node ordinal by ascending point id (Groza `19` = root, 2-01, 3-01) | §7.2 |
| The decoder that hid it: body length is XOR-masked, so the old one dropped every message ≥ 256 B | §7.3 |
| Fix: `Services/DollTalentMask.cs` + `ProtoExtensions.ToProtoGunCharacter(gun, tables)` + 6 call sites | §7.5 |
| Why the three earlier replay channels could not have worked | §7.4 |

**Do not re-try:** replaying `SC_GunTalentLvUp` at login or on `CS_PublicTalentSkillItems`; populating
`talent_tree` (f46 — retail never sends it); or setting `is_all_talnet_unlock` (f47) to make nodes appear. The
mask replaced all three.

**Next, in order:**
1. Activate a **second** node on the same doll and relog — the multi-bit path is proven against retail's bytes,
   never by a click (our account has only ever had one node active).
2. The level-gated text (dorm poses, Pattern Remolder) is a *separate, still-open* mechanism. It is not
   affected by P249 and the counter family is eliminated; the next lever is a retail capture of that screen.
3. Unhandled Helix messages still hang the client until answered: `GunSpTalentLvUp` (11187),
   `PublicTalentItemLevelUp` (11191), `LockGunPublicTalentItem` (11189), `GunTalentReset`.

**Account state as left by this phase:** Groza `1017` level 30 / class 2, `TalentTree {"1005001001": 1}`,
`IsAllTalentUnlock` false; items 2 and 9006 reduced by her node's cost; everything else at the starter
snapshot. Server log for the run: `scratch/p249/server-p249.log`.

## Resume here — 2026-10-29 (Phases 258–260: Neural Helix key system)

**State:** the Helix is functional end to end except the Common Key node's own activation, which is a documented
client-side dead end.

| Area | Status |
|---|---|
| Node activation, persistence, live repaint, cost accounting | working (P249–P253) |
| Fixed Key install/uninstall (field 42, 3 slots) | working (P260) |
| Expansion / Peak Key install/uninstall (field 52 + `IsPeakTalentKeyInstalled`) | working (P260) |
| Common Key claim + inventory presence | working via `SC_PublicTalentSkillItems` (P259) |
| Common Key **node activation** (`#-02`) | blocked — client refuses with "Must unlock all previous nodes"; rule is in protected IL2CPP code, unreachable offline (P258) |
| Common Key install/uninstall | **open** — deferred at the operator's request (P260) |

**Traps recorded so they are not repeated:** untracked entities from `inventoryService` make `SaveChanges` a no-op;
install and uninstall share one message so key state is a toggle; `SC_NewGun` does not repaint the key ring,
`SC_Guns` does; field 52 is the Peak key, field 42 fixed, field 43 universal.

**Docs:** `docs/neural-helix.md` §12 (the key column and the blocker) and §13 (install/uninstall mechanics);
audit Phases 258, 259, 260.

## Resume here — 2026-10-29 (Phases 261–263: the three key rings)

**Where it stands:** all three rings work in game — activate nodes, install/uninstall a Fixed, Common or Peak key in
any slot, install a *universal* key on a doll other than its owner, and every screen repaints live without a relog.
Build 0 errors / 80 warnings (project baseline). Committed and pushed as `a9f8958` (Phases 261–262); Phase 263 follows in the same session.

### The protocol facts that cost the most to learn

| Fact | Detail |
|---|---|
| `SC_GunTalentLvUp` field 5 (`FKOIBNPGCME`) is the **activation mask**, not a level and not a node id | retail's lone capture (`2a 01 01`) was ambiguous because that player had one node. Send `DollTalentMask.Build(...)` on **every** path, including refusals |
| Install vs uninstall on msg **11141** differ only by payload | install `{gunId, slot, publicTalentSkillItemUid}`; uninstall `{gunId, slot}`. `slot` is zero-based. Answer **both** — a silent `return` hangs the client forever |
| Common Key family is **universal** | any doll may install any type-2 key (retail doll 1069 holds `901044` = doll 1044's key). Fixed and Peak are doll-bound |
| Peak key lives **only** in `Gun` field 52 | never in `SC_PublicTalentSkillItems` — retail lists 0 of 119 ids in the 920xxx range. Listing it made it selectable for Common slots |
| The account key list must be re-pushed after every key change | it is otherwise fetched on request only, so the store room kept showing "Already Equipped on Groza" |
| Replies must describe **persisted** state | `db.Entry(gun).Reload()` before replying; the in-memory array and the database disagreed and the ring followed the database |
| A universal key is **one instance in one ring** | installing it elsewhere must clear the old doll's slot **and** push `SC_Guns` — the ring renders from the doll record, so the doll that lost the key needs a repaint just as much as the one that gained it (Phase 263) |

### Deferred / brute-forced (unchanged, do not report as fixed)

The Common Key **node** `#-02` still cannot be activated — client-side "Must unlock all previous nodes", unreadable
IL2CPP (Phases 258–259). The server force-grants the key and sets field 44 so the column reads *Claimed*. The node bit
stays off, its effect never applies. See "Deferred / brute-forced" under Open issues, `docs/neural-helix.md` §12
status banner, and audit Phase 262.

### Next action when work resumes on this system

The remaining unhandled Helix messages: `GunSpTalentLvUp` (11187), `PublicTalentItemLevelUp` (11191),
`LockGunPublicTalentItem` (11189), GunTalentReset, and the Fortification tab. None were touched in 261–262.

## Resume here — 2026-10-29 (Phase 264, tooling)

**State:** no gameplay work this phase. `tools/` is now tracked and the capture pipeline has documentation but
**no implementation**. Nothing was built, restarted or launched, and no account state was touched.

| What landed | Where |
|---|---|
| `tools/` un-ignored, one folder per tool, build output still excluded (`tools/**/target/`, `*.rlib`, `*.rmeta`) | `.gitignore` |
| 9 captures + 6 golden payloads, with a manifest saying which claim each proves | `tools/captures/` |
| per-tool docs (fixed 8-section skeleton) + index + status vocabulary | `docs/tools/` |
| map fixes: era `06` was missing from two tables and both said "append to `05`"; `audit/README.md` claimed 23–24 chapters for a file holding 17 and had six wrong line anchors | `docs/README.md`, `docs/audit/README.md`, `docs/global-compatibility-audit.md` |
| transport doc corrected: `enc = bodyLen >> 8`, measured on four messages | `docs/gf2_encryption_logic.md` |
| broken link `neural-helix-activation.md` → `neural-helix.md` | `docs/doll-levelling.md` |

**Next action, in order** (each ships its fixture test before it is used on new data):

1. `tools/capture/capture.py` — the arming tool. It is first because every later conclusion depends on the input
   being valid. Open blocker to settle before code: `pktmon` needs an elevated shell, and the tool must refuse
   loudly rather than silently no-op.
2. `tools/gf2cap/gf2cap.py` — decoder with the **coverage verdict**; its self-test is the six goldens plus the
   documented `steam6` figures (345,694 B / 242 messages / 134 encrypted).
3. `tools/framing/framing.py` — control on `steam6` first, then the verdict on `steam9`.

**Do not** re-derive the framing by hand, and do not trust a decode that reports messages without a coverage
number — that is precisely the defect (`final_decode.py`, P249) the tool exists to end.

**Standing rules unchanged:** run fully offline; only the standalone Darkwinter client is ever driven; the agent
launches the client itself but never drives or captures the in-game UI; one variable per live test; a restart is a
user test.

## Resume here — 2026-10-29 (Phase 265, the capture tool)

**State:** `tools/capture/capture.py` is implemented. Self-test **18/18**, and `self-test --plumbing` drove real
pktmon over the physical adapter (5,372 frames, 0 drops) and correctly returned *unusable*. Nothing was built,
restarted or launched; no account state touched.

| What it refuses | Why |
|---|---|
| any client whose image path contains `steamapps` | the Steam copy is reference-only; proven live against pid 10540 |
| a client with only loopback peers | pktmon cannot see loopback — that is the emulator or the system proxy |
| a client with no established game socket | title screen / not in game |
| an adapter id not resolved in this run | it changes on every V2Ray restart |
| a stale armed session | one capture at a time |
| counters that do not move | nothing is arriving, so any verdict would be fiction |

**First session to run** (needs a retail-reachable client, i.e. not the emulator loop):

```bash
python tools/capture/capture.py probe            # expect READY, or a named refusal
python tools/capture/capture.py arm --name <what you are capturing>
python tools/capture/capture.py mark "dorm screen"   # at each screen, as you reach it
python tools/capture/capture.py stop             # verdict: usable / partial / unusable
```

**Not yet verified:** the live `arm → mark → stop` round trip with a standalone client. Every step is proven
individually (including real pktmon), but the session-file path with real game traffic is untested — say so in any
write-up until it is.

**Next after that:** `gf2cap` — the tracked decoder with a coverage verdict, self-tested against the six goldens
and the documented `steam6` figures (345,694 B / 242 messages / 134 encrypted) before it is pointed at anything
new.

## Resume here — 2026-10-29 (Phase 266, Steam capture + the ExitLag blocker)

**State:** `tools/capture/capture.py` — **26/26** assertions. The Steam retail client is an accepted capture
target (`reference_only: true`); the adapter comes from the peer's route; a loopback refusal names the process
that absorbed the connection. **No game traffic has been captured yet.**

| Question | Answer, with evidence |
|---|---|
| Can we capture the Steam client? | **Yes** — pktmon is passive; injecting/patching/launching it stays forbidden (handoff §Hard rule) |
| Which adapter? | **The route's.** Retail gate `47.253.141.106` → if2 → Intel I225-V; `WireSock` was Disconnected. A tunnel-first guess would have captured nothing |
| Why did the live attempt refuse? | ExitLag relays the game socket: client `→ 127.0.0.1:9896` (ExitLag pid 14068) `→ 94.242.197.89:38255` / `103.253.37.2:50590`. The GF2 plaintext never reaches an adapter |
| Is ExitLag ever capturable? | **Open.** `steam3` was an ExitLag session (1,040,358 packets, 884 drops) — one of its modes does surface traffic. Do not generalise from the mode in use today |

**To get the first real capture:** close ExitLag, log the Steam client in, then

```bash
python tools/capture/capture.py arm --wait-peer 300 --name steam-retail
#   play the screens you want; mark them as you go:
python tools/capture/capture.py mark "helix"
python tools/capture/capture.py stop
```

`--wait-peer` arms the moment the game socket appears, so the capture starts at the login rather than after it.
If the verdict says **unusable** with 0 GF2 messages while counters moved, the adapter was wrong — re-run with
`--comp <the other id>` before concluding anything about the client.

## Resume here — 2026-10-29 (Phase 271, both tools finished: capture + gf2cap)

**State:** the pipeline works end to end. A Steam `3.0.5388` session on **V2Ray TUN mode** was captured on the
Xray Tunnel adapter: **1,467,622 packets, 0 drops, 74 s of game traffic, 65 messages / 22 ids / 100 % coverage**,
and it contains **a full battle cycle** (`StageStart → UsableGuns → Into → Result → Next`, twice).

**The proven recipe — this is what to repeat:**

```bash
python tools/capture/capture.py probe        # must say READY: peer + "route → component 68 (xray_tun)"
python tools/capture/capture.py arm --name <label> [--wait-peer 300]
python tools/capture/capture.py mark "dorm"  # at each screen you care about
python tools/capture/capture.py stop         # verdict: usable / partial / unusable
```

| Requirement for a usable capture | Why |
|---|---|
| V2Ray **TUN** mode (or no VPN) | the client's plaintext must cross a capturable adapter; a relay (ExitLag, system proxy) terminates it on loopback |
| `probe` says **READY** | it has already checked elevation, install kind, game socket, adapter, and stale sessions |
| capture the adapter the **route** names | on this host retail goes via `xray_tun` (component 68); the physical NIC only carries the encrypted tunnel |
| expect ~18 MB/s on the TUN | 1.3 GB in 2.5 min; other traffic dominates — everything off the game port is discarded by the scan |

**Evidence now in the repo:** `tools/captures/steam3.0-5388-battle.pcap` (32,868 B, the 81 game-port frames) and
three 3.0 goldens — `msg_10307_3.0-5388.bin` (`SC_StageInto`), `msg_10305_3.0-5388.bin` (`SC_StageStart`),
`msg_20038_3.0-5388.bin` (a counter push). Full capture: `~/gf2-captures/20261029-220153-steam-tun-live/`.

**Hardened in P268:** `arm` installs a **port filter** by default (`pktmon filter add ntr-game -t tcp -p <port>`)
— the TUN carries ~18 MB/s and the log is **circular**, so an unfiltered long session silently keeps only its
tail. `arm`/`status` now print a measured rate and the minutes of headroom; `--no-filter` restores everything;
`stop` removes the filter. Also settled: `All counters are zero.` is a zero (not unreadable), a pre-allocated
`.etl` is not throughput, and an idle client is reported as idle rather than as a broken decode.

**`gf2cap` is also finished (P271).** `tools/gf2cap/gf2cap.py` — `decode` / `ids` / `streams` / `verify`, exit
`0` ≥ 99 % coverage, `1` 50–99 %, `2` below or a failed assertion. **11/11 fixtures pass `verify`**, and it
decodes `steam9` at 100 % coverage with 0 holes, which closes the gap that `framing.py` was written for
(that tool is now deprioritised). It is the only decoder in the project: `capture.py`'s private copy was
deleted, so `capture.py stop` and `gf2cap decode` agree by construction.

Hole tolerance is no longer a promise (P272): `tools/captures/steam6-hole.pcapng` is `steam6` with one
1,424 B server segment removed, and `verify` asserts the loss lands at byte 172,195 with 1,424 B, that ≥ 230
server messages survive, and that coverage stays ≥ 90 %. Holes are read from **TCP sequence continuity** —
they were previously inferred from parse failures, which located this loss 11 kB late.

Corrections it established, all recorded in `EXPECT` with notes: steam6 is **241 messages / 133 encrypted**
(not 242/134); `steam9` and `retail6` are **not** partial; `steam8` is a full session, not keepalives.

**Battle structure (P273–P278) — the equipment question is settled.** `core.f30` is the equipment block:
`f6` = six fixed-key slots, `f8` = three common/universal keys (`920xx` common, `901xxx` universal, with the doll
id in `f3`), `f9` = four attachment slots (3.0 only; absent as fields in 2.7). All exist on every doll and are
**empty** when nothing is equipped — proven on one level-3 doll in three states (nothing / 3 keys / 4
attachments). `f44/f47/f53/f55/f57` are **level-gated**, and every alternative is eliminated: keys, attachments,
and **fortification** (that doll is V6 and has none of them). `f53 = 11` and `f57.f1 = 257` are identical across
four level-60 dolls, so they are capacities/flags, not per-doll progress; `f55.f1/f3` vary and are unattributed.
Threshold is in (20, 60]. `f62` = `f30.f11.f1` in all samples and is doll-intrinsic, not equipment-derived.

**Battle structure (P273–P275).** The per-unit growth is **equipment, not level**: `core.f30` is an equipment
block of fixed slot arrays — six `f6` fixed-key slots (`f1` = key id, `f4` = doll), three `f8` universal-key
entries (`f2` = 901xxx key id, `f3` = doll), four `f9` attachment slots (`f1` = slot id), plus `f11` per-slot
contributions. Every slot exists on every doll and is **empty** at low level; 3.0 added the four `f9` slots
(2.7 has none). Our `BuildRecordTail` emits six empty slots and no `f8`/`f9`, i.e. it reports "no keys, no
attachments" even for dolls whose keys are in the database. Also: `f62` is a value equal to `f30.f11.f1` in
all 12 sampled units, not a schema marker; `f22` is 27 entries in every 3.0 unit (the earlier 108 was a
cross-unit total).

**Battle structure (P273–P274) — earlier summary.** The 2.7 camp map holds on 3.0: `camps` = f9, unit = wrapper with `f1` = doll
record, and the record's outer fields are unchanged. Genuine 3.0 changes at comparable level: talent block
`f30` 7 → 13 entries (adds `f5`, `f9`, `f10`), stat map `f22` 14 → 26 entries, `f41` removed. **Not** version
changes, despite P273: `f11 auto` and `f21 formation_id` are conditional (a manual 3.0 battle omits both), and
`f44/f47/f53/f55/f57` are level-gated. Record sizes: ≈280 B (2.7) → ≈400 B (3.0 base) → ≈1,065 B at level 60.

**Next:** diff the 3.0 `SC_StageInto` against `dw.pcap`'s 2.7 payload — the camp field map we use was reverse
engineered on 2.7/2.0 and has never been checked on 3.0. Then identify `21917` (12,447 B) and `21935`
(1,537 B).

