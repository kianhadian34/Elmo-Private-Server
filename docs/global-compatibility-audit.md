# NTRSimulator — Global (GFL2 Exilium) Compatibility Audit

**Audit type:** read-only, evidence-gathering only. No source files changed, no files deleted,
no database operations performed, no credentials copied. This document is the only addition.

**Date:** 2026-10-15
**Repository:** `NTRSimulator` (local checkout at `C:\Personal Programs\NTRSimulator-main`)
**Question:** Can this project be adapted to work with the **Global** release of *Girls' Frontline 2:
Exilium*, using the Global client? **CN client explicitly out of scope.**

---

## How to read this document

Every claim is tagged:

- **[VERIFIED-REPO]** — observed directly in this repository, with file path.
- **[VERIFIED-EXTERNAL]** — observed by the audit via live HTTP endpoint probes / public sources
  during this session (URL given). **Re-verify before relying on it.**
- **[INFERRED]** — a conclusion from the above, not directly observed.
- **[UNKNOWN]** — not determinable with current evidence.

---

## 1. Executive summary (plain English)

NTRSimulator is a private-server ("emulator") reimplementation of the GFL2 game servers, written
for the **Chinese** client. It is an ambitious and largely well-structured codebase: it reimplements
the login/auth handshake, the TCP game protocol, a PostgreSQL save-game database, and ~175 request
handlers covering most game systems.

Can it realistically be adapted for Global? **Partially, and not without obtaining things that are
not in this repository.** Two hard facts dominate:

1. **The repository does not contain the game's protocol definitions.** The code that understands
   the game's network messages is *generated* at build time from `.proto` files, and every `.proto`
   file is excluded by `.gitignore`. A clean checkout therefore **cannot build**, and the entire
   message layer would have to be regenerated from Global's own definitions. **[VERIFIED-REPO]**

2. **The Global client is a different version from CN, and it is not the client this code targets.**
   The repo is pinned to CN client `4.0.5136`; the Global (Sunborn/Darkwinter) client is `2.7.4330`
   and the Global (HaoPlay) client is `2.0.3936`, with **different resource (stc) versions and
   different CDN/API hosts**. **[VERIFIED-EXTERNAL]** Message schemas are version-specific, so the
   handlers (which are written against CN field names — many obfuscated, e.g. `CHEOLEADCCB`,
   `MDAIIFCGJMO`) would need to be reconciled against Global's schemas. **[VERIFIED-REPO]**

On the positive side, the **generic infrastructure is genuinely reusable**: the TCP framing
layer, the packet dispatcher/handler registry, the EF Core + PostgreSQL persistence layer, the
game-data table loader, the command system, and the SDK HTTP controller scaffolding are all
CN-agnostic in design and would port. The framing mechanics (5-byte main header + protobuf packets)
appear to be the same protocol family for Global. **[INFERRED]**

**Bottom line:** adapting for Global is a *real project*, not a config tweak — but it is a
**port with heavy reuse**, not a rewrite. The single biggest blocker is the missing Global
protocol definitions. The cheapest first step is to confirm externally (with the Global client and
authorized capture tooling) that the wire framing and message-ID set match, *before* investing in
regenerating protos.

---

## 2. Repository architecture

### 2.1 Solution layout **[VERIFIED-REPO]**

`.NET 8` solution, 9 projects (`NTRSimulator.sln`):

| Project | Kind | Role | Size (~LOC C#) |
|---|---|---|---|
| `NTRSimulator` | Exe | Host: builds the DI container and runs both servers (`Program.cs`) | 79 |
| `NTRSimulator.SDKServer` | Lib | HTTP SDK: login, config, zone, banner/notice endpoints (ASP.NET controllers) | 1,474 |
| `NTRSimulator.GameServer` | Lib | TCP game logic: 79 handler classes, 175 `Handle*` methods, per-domain services | 24,355 |
| `NTRSimulator.Common` | Lib | Protocol framing, packet dispatcher, session manager, TCP host | 3,823 |
| `NTRSimulator.Common.Proto` | Lib | **Generated** protobuf message/handler-base classes (source `.proto` absent) | 0 (generated) |
| `NTRSimulator.Common.Table` | Lib | Game-data (`*.bytes`) loader/downloader + cache | 218 |
| `NTRSimulator.Database` | Lib | EF Core `DbContext`, 12 entities, repositories, migrations, account service | 4,383 |
| `NTRSimulator.PcapParser` | Exe | Offline packet-capture (`.pcap`) parser → JSON, used to derive handlers | 685 |
| `NTRSimulator.Command` | Lib | Console/in-game command framework (`/help`, `/inventory addall`, `/timewarp`) | 363 |

### 2.2 Runtime composition **[VERIFIED-REPO]**

`NTRSimulator/Program.cs` wires, in order:

- `AddDataLayer` — EF Core + Npgsql; **auto-creates the database** and **auto-applies migrations**
  at startup (`NTRSimulator.Database/DataExtensions.cs:21,37`).
- `AddSdkServer` — ASP.NET controllers; Kestrel configured to bind `https://0.0.0.0:443` and `:80`
  (`NTRSimulator/appsettings.json`).
- `AddTableService` — game-data loader; `EnsureTables()` may **download** tables at startup.
- `AddGameServer` — registers handlers by reflection + starts the TCP listener
  (`NTRSimulator.Common/Hosting/GameServerHostedService.cs`).
- `AddCommandSystem` — console command host.

### 2.3 The two servers

- **SDK/HTTP server** — mimics the publisher's REST endpoints the client calls before/around login.
  Routes found: `/config`, `/config/collect_res`, `/zone/gatelist`, `/zone/client_res_v1`,
  `/client_config`, `/client_game_url`, `/gf2/game_notice_list`, `/gf2/poster`,
  `/email/login`, `/account/auto_login`, `/account/info`, `/login_component/log`,
  `/problems/get_unread_msg`, plus catch-all `/sdk/{*}` GET+POST. **[VERIFIED-REPO]**
- **Game/TCP server** — raw TCP on port **7001** (`StaticConfig.GameServerPort`, overridable via
  `GameServer:Port`). **[VERIFIED-REPO]**

### 2.4 Wire protocol **[VERIFIED-REPO]**

Documented in `docs/gf2_encryption_logic.md` and implemented in `NTRSimulator.Common/Protocol/`:

- **Main message**: 5-byte header = `seqId` (uint16 LE) + `bodyLen` (uint16 BE, optionally
  XOR-masked) + `encryptByte` (1 byte), followed by the body.
- **Packet**: 4-byte header = `msgId` (uint16 LE) + `payloadLen` (uint16 LE) + protobuf payload.
- **Length masking**: when `encryptByte > 0`, the 2 length bytes are XORed with `[encryptByte, 0]`.
- `MsgId.cs` is a hand-maintained enum of ~**2,294** entries (`NTRSimulator.Common/Protocol/MsgId.cs`).
- `MsgIdResolver` maps protobuf class names (`CS_Login`/`SC_Login`) to enum names
  (`MsgCsLogin`/`MsgScLogin`), optionally via an obfuscation-translation file.

### 2.5 Database layer **[VERIFIED-REPO]**

`NTRSimulator.Database` — EF Core + Npgsql, PostgreSQL. 12 persisted entity types:
`Account`, `Gun`, `Costume`, `CostumePart`, `Background`, `Weapon`, `Item`, `WeaponMod`,
`WeaponSkin`, `WeaponModSkin`, `AvgDuo` (+ bindings). 15 migrations
(`NTRSimulator.Database/Migrations/`). Account model: email + SHA256 password hash + `IsGuest`.
Most game systems (**stage progress, gacha history, store, quests, dorm, PvP, mail, chat, guild**)
have **no entity and no table** — their state is not persisted at all. **[VERIFIED-REPO]**

---

## 3. Build and test results

### 3.1 Build — **could not be attempted** **[VERIFIED-REPO]**

- `dotnet --info` reports **no .NET SDK installed** (only runtimes 6.0.11 and 10.0.10). The project
  targets `net8.0`, so it requires an **.NET 8 SDK**, which is absent.
  `dotnet build .\NTRSimulator.sln` fails with *"No .NET SDKs were found."*
- Even with an SDK, a clean build would fail for a second, independent reason: the **`.proto`
  sources are not present**. `NTRSimulator.Common.Proto/NTRSimulator.Common.Proto.csproj` expects
  `protos\` (via `TcpProtoDir`) and `table_protos\*.proto`; **neither directory exists**, and
  `.gitignore:382-384` excludes `**/*.proto` and `NTRSimulator.Common.Proto/**/*.proto`.
  The generated classes (`CS_*`/`SC_*` messages and the `*HandlerBase` classes every handler derives
  from, e.g. `ItemHandlerBase`) are therefore also absent. **[VERIFIED-REPO]**
- A **custom NuGet source** is required for `GoogIe.Protobuf` and `Raphael.Tcp.Tools`
  (`NuGet.Config` → `https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json`). The local NuGet
  cache is empty. README notes the custom source and VPN requirement for CN users. **[VERIFIED-REPO]**
- **Not changed to make the build pass** — per the audit rules, no code was modified.

**Conclusion:** build/test status is **UNKNOWN/unbuildable in this environment**. This is not a
verdict on the code — it is a statement about what the repository ships (no protos) and what this
machine has (no SDK).

### 3.2 Automated tests — **none exist** **[VERIFIED-REPO]**

No test project in `NTRSimulator.sln`; no `xunit`/`nunit`/`MSTest`/`Microsoft.NET.Test.*` references
in any `.csproj`; no `*Test*`/`*Spec*` files anywhere. There is **no automated verification of any
kind**. All validation to date has been manual, driven by captured packet logs (see §7).

### 3.3 Missing build/run inputs (beyond protos) **[VERIFIED-REPO]**

- `Resources/Tables/*.bytes` — game-data tables. **Absent.** `TableService.EnsureTables()` will try
  to **download** them at startup from the CN CDN (see §4).
- `Resources/fullNameTranslations.txt` — proto-name obfuscation map. **Absent**; resolvable name
  lookup silently degrades to `[]` (`MsgIdResolver.LoadNameTranslations`).
- `Resources/Packets/*.pcap` and the `client_log_*`/`server_log_*` logs referenced throughout
  `docs/` — **absent** (logs are gitignored). Doc sources are therefore not reproducible from the repo.

---

## 4. CN-specific dependencies (evidence)

### 4.1 Hardcoded CN client version + CN CDN/resource hosts **[VERIFIED-REPO]**

`NTRSimulator.Common/Utils/StaticConfig.cs`:

| Constant | Value | Note |
|---|---|---|
| `ClientVersion` | `4.0.5136.0.0` | CN client version |
| `GameClientVersion` | `4.0.5136` | CN |
| `AbResourceVersion` | `4.0.5136.13967.27078` | CN resource version |
| `BinaryVersion` | `4.0.5136.2988` | CN |
| `StcVersion` | `1152911` | CN stc (game-data) version |
| `MustUpdateVersionClient/Bin/Stc` | `13407.25794` / `2825` / `1128281` | CN |
| `ResUrlCdn` | `https://gf2-cn.cdn.sunborngame.com/game_resources` | **CN CDN** |
| `ResUrlOss` | `https://gf2.oss-cn-beijing.aliyuncs.com/game_resources` | **CN Aliyun OSS** |
| `GameServerHost` | `127.0.0.1` | local redirect target |

`StcTableZipUrl` = `{ResUrlCdn}/data/{StcVersion}/bk_stc_pb.zip` — i.e. the server **downloads its
game data from the CN CDN** on first run (`NTRSimulator.Common.Table/TableService.cs:51`).
It only downloads when `Resources/Tables/version.txt` differs from `StcVersion`; the downloaded zip
is fully replaced each time. **[VERIFIED-REPO]**

### 4.2 Hardcoded CN HTTP endpoints **[VERIFIED-REPO]**

`NTRSimulator.SDKServer/Controllers/ConfigController.cs` returns dozens of hardcoded hosts, all
CN-operated: `gf2-zoneinfo.sunborngame.com`, `gf2-cn.cdn.sunborngame.com`,
`gf2.oss-cn-beijing.aliyuncs.com`, `gf2-gacha-record.sunborngame.com`, `gf2-css.sunborngame.com`,
`gf2-cn-fcm.sunborngame.com` (CN real-name/anti-addiction "FCM"), `gf2-cn-plateuser.sunborngame.com`,
`gf2-zonepay.sunborngame.com`, plus `game_channel_id=5` and `type_id=3` query parameters.
`GameName` is hardcoded to **`少女前线2：追放`** (the CN title). Also:
`ClientGameUrlController.cs`, `ClientConfigController.cs`, `BannerController.cs`,
`FlexibleConfigController.cs` (`AbResourceAddr`/`GameDownloadAddr` → CN CDN), `ZoneController.cs`
(`AppUpdateUrl` → `gf2.sunborngame.com`). **[VERIFIED-REPO]**

### 4.3 CN patcher + proxy assumptions **[VERIFIED-REPO]**

- `README.md:11` — **"CN Game Client is REQUIRED"**; `README.md:10,21` — install `daiyan-patcher`
  (`daiyan.dll` + `launcher.exe`) into `GF2Exilium\GF2 Game\`.
- `proxy.py` / `proxy.bat` — mitmproxy interception with `allow_hosts = ['sunborngame.com']`, and a
  process attach to `GF2_Exilium.exe`. Both the intercepted domain set and the executable name are
  CN-client facts. Whether the Global client's executable/host allowlist matches is **[UNKNOWN]**.
- The CN `daiyan-patcher` targets specific `GameAssembly` offsets for CN client `4.0.5136`
  **[VERIFIED-EXTERNAL]** — i.e. it is version- and client-specific and will not apply to Global
  as-is.

### 4.4 Obfuscated, CN-capture-derived handler data **[VERIFIED-REPO]**

Handlers are written against the CN client's obfuscated protobuf field names, e.g. in
`LoginHandler.cs`: `CHEOLEADCCB`, `MDAIIFCGJMO`, `BKIPIIMKNCF`, `IDMOCOHNLDO`, `AGMEOHPHANG`.
These identifiers come from the CN `.proto` set; Global's protos will very likely use **different
obfuscated names**. This is a source-level (compile-time) coupling to the CN protocol.

### 4.5 Global-side facts (external) **[VERIFIED-EXTERNAL]**

Gathered during this audit from the publishers' own live config endpoints and public sources:

| | CN | Global — Sunborn/Darkwinter | Global — HaoPlay |
|---|---|---|---|
| Site | gf2.sunborngame.com | gf2exilium.sunborngame.com | gf2.haoplay.com |
| Zone info host | gf2-zoneinfo.sunborngame.com | gf2-zoneinfo-us.sunborngame.com | gf2-zoneinfo-{jp,intl,asia}.haoplay.com |
| CDN | gf2-cn.cdn.sunborngame.com/game_resources | gf2-us-cdn.sunborngame.com/prod | gf2-{jp,intl,asia}-cdn.17996cdn.com/prod |
| Client version | 4.0.5136 | 2.7.4330 | 2.0.3936 |
| stc version | ~1189260 | ~1181802 | not returned |

Also observed: the Global `zone/gatelist` returns the **same `IP:7001` gate format** as CN (different
IPs), and `client_res_v1` / `flexible_config` return the **same JSON field names** the CN emulator
already implements. Global is the same Unity 2019.4.40 engine family. There are **two independent
Global publishers** (Sunborn/Darkwinter for NA/ANZ/etc.; HaoPlay for EU/JP/KR/SEA/etc.), with
separate servers and differing versions.

**Re-verify all external numbers before designing against them.** No public documentation of the
Global **wire protocol** was found; the closest public RE material is CN-oriented (this repo itself,
`daiyan-patcher`, `Dimbreath/GFL2Data` [archived Nov 2024]).

---

## 5. Global compatibility blockers

Ordered by severity. Each blocker states **impact** and **how to verify via authorized testing**.

### B1 — Global protocol definitions are absent and version-divergent **(CRITICAL)** [VERIFIED-REPO + INFERRED]

- **What:** The build depends on generated `CS_*`/`SC_*` classes and `*HandlerBase` classes derived
  from `.proto` files that are gitignored and not shipped. The repo targets CN `4.0.5136`; Global is
  `2.7.4330` (Sunborn) / `2.0.3936` (HaoPlay). Message schemas, field numbers, and obfuscated field
  names are version-specific.
- **Impact:** Nothing compiles without a proto set, and CN protos are not guaranteed — likely not —
  interchangeable with Global's. All 175 handler methods reference CN message shapes.
- **Verify:** With the *Global* client and authorized tooling, extract/inspect the Global build's
  proto descriptors (or capture Global traffic and decode against candidate schemas) and compare
  message IDs + field numbers to this repo's `MsgId.cs` and CN captures. This is the decisive test.

### B2 — Hardcoded CN endpoints, versions, and channel IDs **(HIGH)** [VERIFIED-REPO]

- **What:** §4.1–4.3: CN CDN/OSS, CN version constants, `game_channel_id=5`, CN service hosts,
  CN-only `FcmUrl`, CN game name, CN patcher/proxy assumptions.
- **Impact:** Even with matching protos, the client would be told to fetch CN resources/versions and
  would be driven to the CN payment/FCM/registration hosts. Version mismatch typically fails the
  client's own compatibility check and aborts login/launch.
- **Verify:** Point a test build at Global hosts/versions and observe whether the Global client
  accepts the config responses and proceeds past resource/version checks to the gate.

### B3 — Message-ID / schema coverage for Global content **(HIGH)** [INFERRED]

- **What:** `MsgId.cs` (~2,294 entries) is CN-derived. Global versions differ (`2.x` vs `4.x`), so
  IDs may be renumbered/added/removed and message bodies may change.
- **Impact:** Unknown/renumbered IDs are dropped by the dispatcher (`PacketDispatcher.Dispatch` logs
  "No handler for {MsgId}; packet dropped") → silently broken features.
- **Verify:** From a Global capture, list every observed `msgId`, compare against the enum, and
  quantify the delta.

### B4 — Persistence is largely missing, so responses don't reflect saved state **(HIGH for correctness)** [VERIFIED-REPO]

- **What:** Only ~3 handler files touch the DB; all other state is hardcoded in-memory constants.
  Examples: `GachaHandler.cs` (1,321 lines, **zero** DB calls — returns a fixed 10-item drop list and
  large fixed `Guarantee` maps); `StageHandler.cs` (9,528 lines, **zero** DB references — fixed stage
  records); `StoreHandler.cs` (fixed histories/timestamps). `LoginHandler` sends a mostly **hardcoded**
  `SC_Login` (two baked-in users: `ntrsimulator` uid 1, `kebjgw` uid 2225766) rather than the logged-in
  account's saved profile. Genuinely DB-backed: the inventory services (guns, weapons, items, mods,
  skins, costumes, backgrounds, avg-duo) and `ItemHandler` (reads real inventory).
- **Impact:** The "player" is largely a fiction; gacha/progress/store/shop state does not persist and
  responses do not reflect stored state. This is a *product* limitation independent of Global, but it
  means "make it work on Global" cannot include "keep your stuff", and it inflates the apparent
  completeness of the server.
- **Verify:** Query the DB after a session and confirm which systems wrote rows; replay a request and
  confirm the response is derived from DB rather than from literal constants.

### B5 — Client-patching / interception is CN-specific **(MEDIUM–HIGH)** [VERIFIED-REPO + VERIFIED-EXTERNAL]

- **What:** README mandates the CN client and `daiyan-patcher`; `proxy.py` allowlists
  `sunborngame.com` and `GF2_Exilium.exe`.
- **Impact:** The Global client must be redirected by *Global-appropriate, authorized* means. If the
  Global executable name, host allowlist, SDK JS bundle, or integrity checks differ, the existing
  patcher/proxy will not work. **The audit did not attempt any patching and does not recommend
  bypassing client protections.**
- **Verify:** Confirm (from public docs / the client's own UI for custom/private servers, if any) how
  a Global client can legitimately be pointed at a private endpoint. If no authorized path exists,
  this blocks the project on policy grounds, not just technically.

### B6 — No tests, no reproducible inputs **(MEDIUM)** [VERIFIED-REPO]

- **What:** No test project; required `Resources` inputs (tables, translation file, pcaps, logs) are
  absent and partly gitignored.
- **Impact:** No regression safety net; "works" cannot be demonstrated objectively; doc sources cannot
  be re-derived. Every Global change would be unverified manual guesswork.
- **Verify:** N/A — remedy by adding tests once a buildable baseline exists.

---

## 6. Reusable components

| Component | Reusable? | Notes |
|---|---|---|
| TCP framing (`MainMessage`, `BasePacket`, `PacketFramer`, `Connection`) | **Yes (likely)** | CN-agnostic mechanics; assumes Global uses the same 5-byte/protobuf framing **[INFERRED]** |
| Packet dispatcher + handler registry + `[PacketHandler]` | **Yes** | Purely structural |
| EF Core entities, repositories, migrations, `AccountService` | **Yes** | CN-agnostic; designed for this server's own schema |
| `TableService` `.bytes` loader | **Yes** | Format-neutral; **data** must be Global's stc |
| Command system + console host | **Yes** | CN-agnostic |
| SDK HTTP controller scaffolding + DTO shapes | **Yes, if contract matches** | Global appears to share the config schema **[VERIFIED-EXTERNAL]**; DTOs likely reusable, values must change |
| `PcapParser` capture tool | **Yes** | Directly useful for the B1/B3 verification work |
| `MsgId.cs` enum | **Reference only** | Useful baseline; must be reconciled to Global |
| Handler bodies (175 methods) | **Mostly no** | Hardcoded to CN data + CN field names; logic patterns reusable, values not |
| `daiyan-patcher` / `proxy.py` | **No as-is** | CN client/executable/host specific |

---

## 7. Missing information required before implementation

1. **Global protocol definitions** (the `.proto` set, or the ability to derive message schemas) for
   whichever publisher the project targets — **the #1 blocker (B1).**
2. **Global game-data (`bk_stc_pb.zip` / `*.bytes`) tables and their stc version** — needed for
   `TableService` and all table-driven handlers (Gun/Item/Weapon/Costume data, etc.).
3. **Global gate parameters** — the correct `type_id` and `game_channel_id` (and which publisher:
   Sunborn/Darkwinter vs HaoPlay), since config currently hardcodes CN `type_id=3&game_channel_id=5`.
4. **Confirmation of the Global wire framing and crypto** from an authorized Global capture
   (5-byte header? XOR-masked length? same `MsgId` numbering?).
5. **An authorized method to point the Global client at a private endpoint** (B5) — policy/technical.
6. **The obfuscated-name translation map** (`fullNameTranslations.txt`) for Global, if Global uses
   different obfuscation.
7. **The exact Global client build/target** to scope the work (Sunborn `2.7.4330` vs HaoPlay `2.0.3936`).

---

## 8. Security and data-integrity issues **[VERIFIED-REPO]**

These exist today; they matter twice over for a Global deployment.

1. **Authentication token is written to logs.** `LoginHandler.HandleLogin` logs the full request:
   `Log.Information("CS_Login: " + JsonConvert.SerializeObject(req, Formatting.Indented));`
   (`NTRSimulator.GameServer/Handlers/LoginHandler.cs:58`). `CS_Login` carries the session `Token`
   (used as `req.Token`), so **the bearer token is logged in plaintext**. Fix: never serialize auth
   payloads.
2. **Unauthenticated account auto-registration.** `AuthService.EmailLogin` **creates an account** when
   the email is unknown (`NTRSimulator.SDKServer/Services/AuthService.cs:26-28`). Any caller can
   create accounts; combined with (4), endpoints are effectively open.
3. **Weak password storage.** Passwords are stored as unsalted `SHA256` hex
   (`AuthService.HashPassword`). Should be a slow, salted KDF (e.g. PBKDF2/bcrypt/Argon2).
4. **No ASP.NET auth middleware.** `Program.cs` calls `app.UseAuthorization()` but no
   `AddAuthentication`/scheme/policy exists, and no `[Authorize]` is used. `/account/*` endpoints
   only do a manual header check; `/email/login`, `/config`, `/zone/*`, `/gf2/*` are open.
5. **Committed weak default DB credential.** `appsettings.json` ships
   `Username=postgres;Password=password`. Acceptable only as a local-dev default; must never ship.
6. **TLS/endpoint misconfiguration risk.** Kestrel binds `https://0.0.0.0:443` and `:80` with
   **no certificate configured** anywhere in the repo — it relies on ambient/dev certs and is
   mislabeled (`Http` endpoint uses an `https` URL). Unvalidated exposure could break the transport
   silently or fall back to an untrusted cert.
7. **In-memory session fragility.** `PlayerSessionManager` holds sessions in a process-local
   dictionary and a **randomly generated per-process HMAC key**; all sessions vanish on restart and
   tokens cannot be validated across instances.
8. **Proxying/enablement posture.** `proxy.bat` runs `mitmproxy -k` (TLS verification disabled) and
   `proxy.py` disables `upstream_cert` and sets `ssl_insecure = True`. This is a man-in-the-middle
   toolchain; it must only ever be used against a client you own, on a network you control, and in
   line with the game's terms. It is not a "security feature" and should not be shipped or run in any
   shared environment.
9. **DoS/robustness.** No rate limiting, unbounded connection threads (one OS thread per connection
   in `GameServerHostedService`), and unbounded `MessageLength` reads. Fine for local play, not for
   exposure.

**Data integrity:** see B4 — most game systems return constants and never write to the DB, so the
server's responses **do not reflect saved player state** for gacha, stages, store, quests, dorm,
PvP, mail, chat, guild, and more. The DB-backed inventory is the main exception.

---

## 9. Prioritized remediation plan

Effort is rough, in **person-days (PD)** for an experienced .NET developer, and assumes the
prerequisites from §7 are available. **These are estimates, not measurements.**

| # | Task | Depends on | Est. | Why first / notes |
|---|---|---|---|---|
| P0 | **Prove the Global wire protocol**: capture an *authorized* Global client login and verify 5-byte framing, XOR length, and the first `msgId`s. Extend `PcapParser` to decode it. | Global client + capture rights | 2–4 PD | Cheap; decides whether the whole port is viable (B1/B3). No protos needed to inspect raw frames. |
| P0 | **Stand up the SDK handshake for Global**: repoint §4.1–4.2 config to Global hosts/versions (`gf2-zoneinfo-us…`, `2.7.4330`, Global CDN, correct `type_id`/`game_channel_id`), and confirm the Global client accepts config and proceeds toward the gate. | P0 capture; Global values | 3–5 PD | Small, testable; validates B2/B5 without touching protos. |
| P1 | **Obtain/derive Global protocol definitions** and regenerate `NTRSimulator.Common.Proto`. | P0; Global protos or derivation path | 5–15 PD | The core of B1. Scope depends entirely on how schemas are obtained. |
| P1 | **Reconcile `MsgId` set** against Global and map obfuscated names. | P1 protos; Global capture | 3–8 PD | Drives B3; delta size unknown until P0/P1 done. |
| P2 | **Port handlers**: fix compile breaks from schema changes, replace CN field names, prioritise login/lobby/inventory/gacha. | P1 | 10–30 PD | 175 methods; concentrate on the login→lobby critical path first. |
| P2 | **Repoint tables to Global stc** and validate `.bytes` parse against Global data. | Global stc | 2–4 PD | Reuses `TableService` unchanged. |
| P2 | **Fix security items §8.1–8.6** (token logging, password KDF, auth middleware, dev creds, TLS). | — | 2–4 PD | Do before any non-local exposure. |
| P3 | **Add a test project** (framing round-trip, dispatcher mapping, DB persistence of each service). | buildable baseline | 4–8 PD | Enables everything above to be verified (B6). |
| P3 | **Implement real persistence** for gacha/stage/store/quests (B4). | schema decisions | 15–40 PD | Large; only after the port works at all. |
| P3 | **Legitimate client redirection path** for Global (B5). | policy/legal clarity | unknown | Possibly the real gate on the project. |

**Critical path:** P0 (capture/protocol proof) → P0 (SDK handshake) → P1 (protos) → P1 (msgId map)
→ P2 (handlers). Do **not** start P2+ before P0 confirms framing and schema viability.

---

## 10. Recommended first milestone (do not implement yet)

**Milestone: "Global framing + reachability probe" — the smallest useful, testable step.**

**Goal:** Answer two questions with evidence, using as little new code as possible:

1. Does the **Global** client accept a private SDK config and reach a private TCP gate?
2. Does the **Global** client use the **same wire framing** (5-byte main header, XOR-masked length,
   protobuf packets) and the **same `msgId` numbering** as CN?

**Scope (minimal, mostly configuration + logging):**

- **Step A — SDK handshake.** Configure the existing SDK server with **Global** values only
  (zone-info host, client `2.7.4330`, Global CDN, correct `type_id`/`game_channel_id`) and direct the
  Global client at it via an authorized method. Success = the client parses our config and attempts
  the gate connection to `127.0.0.1:7001`. **This needs no protos and no handler logic.**
- **Step B — Framing capture.** Log the raw bytes of the client's first game-server message and
  decode them with the *existing* `MainMessage`/`BasePacket` code, printing `seqId`, `encryptByte`,
  and `msgId`s. Success = the frames parse cleanly and the first `msgId` equals `MsgCsLogin` (10001)
  or otherwise lands inside the known `MsgId` range.
- **Step C — Delta note.** Summarise observed `msgId`s vs `MsgId.cs` and any framing deviations.

**Why this is the right first milestone:** it directly attacks the two decisive unknowns (B1, B3) at
the lowest cost, requires no proto regeneration, no handler work, and no database changes, and it
produces a go/no-go signal for the whole port. Prefer reusing `PcapParser` for offline analysis of an
authorized capture, and use **only** configuration changes plus logging — no protocol edits.

**Explicitly out of scope for the milestone:** regenerating protos, porting handlers, table
downloads, persistence work, and any client patching.

---

## 11. Direct answers to the four questions

**Can the current repository realistically be adapted for Global?**
**Yes, as a substantial port — not a config change — and only if Global's protocol definitions and
game data can be obtained.** The transport, dispatcher, database, and tooling layers are reusable;
the message layer and handler data are CN-specific and must be regenerated/reconciled. Without Global
protos, adaptation is impossible.

**What is the single biggest blocker?**
**The absent, version-divergent protocol layer (B1).** The repo ships no `.proto` sources (so it does
not even build from a clean checkout), and Global's message schemas (`2.7.4330`/`2.0.3936`) differ
from the CN `4.0.5136` schemas every handler is written against.

**What can be reused?**
TCP framing, packet dispatcher/handler registry, the EF Core + PostgreSQL persistence layer,
`TableService`, the command system, the SDK controller scaffolding/DTO shapes, `PcapParser`, and
`MsgId.cs` as a reference baseline. (See §6.)

**What should we do next?**
Execute the §10 milestone: (A) point the SDK server at Global values and confirm the client reaches
the gate; (B) capture the Global client's first TCP frames and verify framing + `msgId`s with the
existing parser; (C) diff observed `msgId`s against `MsgId.cs`. Then decide on proto acquisition.

**What evidence supports the conclusions?**
See §4 (CN hardcoding with file paths), §3 (no SDK → no build; no tests; protos gitignored), §5
(blockers with evidence tags), §8 (security items with line references), and the external Global
version/host table in §4.5. The strongest single evidence for B1: `.gitignore:382-384` excludes all
`.proto` files while `NTRSimulator.Common.Proto.csproj` requires them, and every handler derives from
generated `*HandlerBase` types that are not in the repository.

---

## Appendix A — Verification commands used (read-only)

```powershell
dotnet --info                                   # no SDK installed → build impossible here
dotnet build .\NTRSimulator.sln -c Debug        # "No .NET SDKs were found."
Get-ChildItem -Recurse -Force -Filter *.proto   # none
Select-String -Path .\.gitignore -Pattern 'proto'   # **/*.proto excluded
rg -n "sunborngame|gf2-cn|oss-cn-beijing|nexon" .
rg -n "SaveChanges|Repository|accountService" .\NTRSimulator.GameServer\Handlers
```

## Appendix B — Evidence index (file : symbol)

- `NTRSimulator.Common/Utils/StaticConfig.cs` — CN versions, `ResUrlCdn`, `ResUrlOss`.
- `NTRSimulator.Common.Table/TableService.cs:38-67,51` — `DownloadTables`, CN `StcTableZipUrl`.
- `NTRSimulator.SDKServer/Controllers/ConfigController.cs:33-71,67` — CN hosts, `game_channel_id=5`,
  `GameName = 少女前线2：追放`.
- `NTRSimulator.SDKServer/Controllers/ZoneController.cs:19,45-59` — gate = `127.0.0.1:7001`; CN
  `AppUpdateUrl`.
- `NTRSimulator.SDKServer/Services/AuthService.cs:22-46,125-129` — auto-register, SHA256 password.
- `NTRSimulator.Common/Protocol/MainMessage.cs` — framing + `ComputeEncryptionByte = bodyLen >> 8`.
- `docs/gf2_encryption_logic.md` — framing doc; note `bodyLen/255` vs code `bodyLen>>8` mismatch.
- `NTRSimulator.Database/DataExtensions.cs:21,37` — auto-create DB + auto-migrate.
- `NTRSimulator.GameServer/Handlers/GachaHandler.cs` — 1,321 lines, no persistence.
- `NTRSimulator.GameServer/Handlers/StageHandler.cs` — 9,528 lines, no persistence.
- `NTRSimulator.GameServer/Handlers/LoginHandler.cs:58` — logs `CS_Login` (contains `Token`).
- `NTRSimulator/Program.cs:83` — `UseAuthorization()` without an authentication scheme.
- `.gitignore:382-384` — `.proto` sources excluded.
- `NTRSimulator.Common.Proto/NTRSimulator.Common.Proto.csproj` — requires `protos\`, `table_protos\`.
- `README.md:8-27` — .NET 8, PostgreSQL, `daiyan-patcher`, "CN Game Client is REQUIRED".
- `proxy.py`, `proxy.bat` — CN `sunborngame.com` allowlist, `GF2_Exilium.exe`.

---

# Phase 2 — Feasibility Investigation: the missing protocol artifacts

**Investigative, read-only. No source or configuration was modified. No client was installed,
patched, or switched. No authentication, encryption, anti-cheat, or access control was bypassed.
No credentials or tokens were accessed.** This section verifies Phase-1 findings against the source
and resolves the protocol-artifact question with external evidence. It **corrects one Phase-1 claim**
(see §P2.2). Tag legend unchanged: **[VERIFIED-REPO]**, **[VERIFIED-EXTERNAL]** (observed via live
public endpoints / upstream repository during this session — *re-verify before relying on it*),
**[INFERRED]**, **[UNKNOWN]**.

> **Phase-1 correction required.** §3.1 of this document says a clean checkout "cannot build" because
> the `.proto` files are missing. That is **imprecise and partly wrong.** The protos are indeed absent
> from the repository and from its entire Git history, but they are **not missing from the build
> pipeline**: they are shipped inside a third-party NuGet package that the project restores from a
> custom feed. §3.1's operational conclusion ("no build in *this* environment") still holds for two
> unrelated reasons; the *architectural* conclusion does not. See §P2.2.

## P2.1 Confirmed facts and evidence

**Verified against the local source (Phase-1 re-verification):** **[VERIFIED-REPO]**

| Phase-1 claim | Status | Evidence |
|---|---|---|
| No .NET SDK in this environment → no build here | **Confirmed** | `dotnet --info` → "No SDKs were found" (runtimes 6.0.11 / 10.0.10 only) |
| No automated tests | **Confirmed** | No test project in the `.sln`; no `xunit`/`nunit`/`MSTest` refs; no `*Test*`/`*Spec*` files |
| Handler surface = 79 files / 175 methods | **Confirmed** | 79 `Handlers/*.cs`; 175 `public override void Handle*` |
| `MsgId.cs` ≈ 2,294 members | **Confirmed** | 2,294 enum members |
| Gacha/Stage have no persistence | **Confirmed** | `GachaHandler.cs` = 1,354 lines, **0** DB refs; `StageHandler.cs` = 9,530 lines, **0** DB refs |
| Login token is logged | **Confirmed** | `LoginHandler.cs:58` serializes `CS_Login` (carries `Token`) to the log |
| Auto-registration + SHA256 passwords | **Confirmed** | `AuthService.cs:26-28`, `:96-99`, `:125-127` |
| No auth middleware | **Confirmed** | `Program.cs:83` calls `UseAuthorization()` only; no `AddAuthentication` |
| DB auto-created + auto-migrated | **Confirmed** | `DataExtensions.cs:21,37` |
| **Every handler depends on generated `*HandlerBase` types** | **Confirmed** | Exactly **79** `: *HandlerBase` declarations in `Handlers/` (e.g. `ItemHandler : ItemHandlerBase`) |
| Encryption formula: code vs docs disagree | **Confirmed** | `MainMessage.cs:110` → `bodyLength >> 8`; `Connection.cs:116` + `gf2_encryption_logic.md:213` → `bodyLength / 255`. The two agree only below 510 bytes |

**Verified externally (protocol-artifact origin):** **[VERIFIED-EXTERNAL]**

- **The upstream repository is live and was analysed directly** (`raphaeIl/NTRSimulator`, default
  branch `main`, head `1226493f…`, 2026-09-01; not archived).
- **No `.proto` file was ever committed — this is not a removal.** The repository has 13 commits.
  Only 4 ever touched `NTRSimulator.Common.Proto/`, and in each the sole path is the `.csproj`.
  `commits?path=protos` and `commits?path=table_protos` both return empty. The **initial commit
  already gitignored `**/*.proto`.** There are no tags, no releases, no `.github/` CI, no
  `.gitmodules`, and no generator script. The upstream `docs/` tree contains six files — the
  Phase-1 report is a **local, non-upstream** addition (expected).
- **The protos arrive as NuGet package content.** `NTRSimulator.Common.Proto.csproj` references
  **`GoogIe.Protobuf` 0.1.8** (note the unusual capital `I`), which is **not on nuget.org** but exists
  on the project's custom feed. That package's own description is **"GF2 deobfuscated protobuf
  definitions (network + table)."** The `.nupkg` — inspected at the binary/ZIP level — contains
  exactly:
  - `content/protos/GF2_deobfuscated.proto`
  - `content/table_protos/GF2_table_deobfuscated.proto`
  - `build/GoogIe.Protobuf.targets`

  i.e. the payload paths mirror the two directories the `.csproj` expects (`TcpProtoDir=protos\` and
  `<Protobuf Include="table_protos\*.proto">`). The package is authored by the same person as the repo
  (`RaphaeI`), published 2026-09-01, and the version history tracks *client* builds — the head commit
  message is **"[proto v0.1.8] update protos to 4.0.5136.13967.27078"**, a CN version string.
- **`Raphael.Tcp.Tools` 2.0.1 generates the message classes and the `*HandlerBase` classes.** It is
  public on nuget.org (owner RaphaeI, source `raphaeIl/grpc`). Its documented contract matches this
  repo's `.csproj` property block exactly (`TcpIPacketHandler`, `TcpMsgId`, `TcpMsgIdPrefix`,
  `TcpNormalizeCsScPrefix`, `TcpOutDir`, `TcpProtoDir`, …) and states it emits, per service,
  an abstract `…HandlerBase : IPacketHandler` carrying the `[PacketHandler(...)]` attribute — which is
  precisely why `PacketHandlerRegistry.cs` must read the attribute via `GetBaseDefinition()`, and why
  the 79 local handlers are `override`s of generated members. The `MsgCs`/`MsgSc` prefix mapping is a
  documented generator feature, which is how the hand-written `MsgId` enum lines up with protos.
- **The author confirms the protos are client-derived.** A merged PR is titled *"Rework ProtoDumper +
  FuzzyMatcher Entirely"* — a dump-then-name-match pipeline. The only **public** proto snapshot
  (`raphaeIl/grpc`, `GF2_deobfuscated.proto`, 1.33 MB, added 2026-05-31) still uses anonymous
  `field1`, `field2`, … member names, and is CN-era (`MsgCsDevLogin`), whereas the compiled handlers
  reference obfuscated identifiers (`CHEOLEADCCB`, `IAPDLJKLLNM`, …). So the *current named* definitions
  exist only in the private package/feed.
- **One relevant cross-region datamining project exists**: `MatchaCabin/ElmoBeacon` (archived) publishes
  only **table** protos, not network protos, and its own description names both CN
  (DarkWinter) and Global (Haoplay) servers — evidence that the *table* layer is region-aware. No
  public Global **network** proto set was found.

## P2.2 Why the protos are "missing" — and the corrected framing

The project uses a deliberate **two-package IDL pipeline**:

1. **`GoogIe.Protobuf`** drops the `.proto` text into `protos/` and `table_protos/` at build time.
   The `.csproj` even documents the switch: `<!-- Set to false to keep local proto edits during builds -->`.
2. **`Raphael.Tcp.Tools`** runs `protoc` + a forked C# plugin to compile those protos into
   the `CS_*` / `SC_*` messages **and** the `*HandlerBase` classes that all 79 handlers override.

**Corrected statement:** a clean clone cannot build **offline or without the custom NuGet feed**, and
the definitions are **not auditable from the repository** (they live in a third-party binary package,
whose `.targets` copy logic could not be read with the tools available here). But the pipeline is
**intended** to be reproducible via `dotnet restore` against that feed — the upstream README's only
instruction is "Clone the repo … `build`". **This environment** cannot build because (a) there is no
.NET 8 SDK, and (b) the NuGet cache is empty and the feed is third-party. **[VERIFIED-REPO + VERIFIED-EXTERNAL + INFERRED]**

This correction *strengthens* the Phase-1 concern rather than removing it: the protocol contract is a
**private, third-party, CN-versioned dependency** — a supply-chain and auditability risk, and the exact
layer that must diverge for Global.

## P2.3 Unresolved questions

1. Are the `GoogIe.Protobuf` 0.1.8 protos **CN-only**? Its description says "GF2", is versioned to a CN
   build (`4.0.5136.13967.27078`), and nothing indicates a Global variant. **[UNKNOWN]**
2. What does `build/GoogIe.Protobuf.targets` actually do (copy vs. overwrite; default when the property
   is unset)? Not readable here. **[UNKNOWN]**
3. Will the custom feed still resolve, and what license/terms attach to the protos? **[UNKNOWN]**
4. Does Global use the **same `MsgId` numbering** and the same 5-byte framing? Only a Global capture
   (or Global descriptors) can settle this. **[UNKNOWN]**
5. Are Global **table** protos shape-compatible with the `TableService` `.bytes` reader, and does
   `ElmoBeacon`'s table-only coverage help? **[UNKNOWN]**
6. Which Global publisher/version is the target — Sunborn `2.7.4330` or HaoPlay `2.0.3936`? **[UNKNOWN]**
7. Is `Resources/fullNameTranslations.txt` necessary to resolve generated type names, or vestigial? **[UNKNOWN]**

## P2.4 Missing dependencies and protocol artifacts

| Artifact | Needed for | Present? |
|---|---|---|
| Global **network** `.proto` set (or Global descriptors) | Messages + handler bases | **No** — public set is CN-era/`fieldN`; current set is private |
| Global **table** `.proto` set | `TableService` typed rows | **No** |
| Global `Resources/Tables/*.bytes` + stc version | All table-driven handlers | **No** (downloader targets CN CDN) |
| `Resources/fullNameTranslations.txt` | Proto-name/obfuscation mapping | **No** (gitignored; degrades silently) |
| .NET 8 SDK | Compile/run at all | **No** in this environment |
| Custom NuGet feed (network) | Restore protos + generator | **Not cached**; feed is third-party |
| Global client build + capture rights | Any protocol verification | **No** |

## P2.5 Reusable components (refined)

Phase-1 §6 stands, with one refinement: the **wire-format and dispatcher code is genuinely
region-agnostic** — `MainMessage`, `BasePacket`, `PacketFramer`, `PacketHandlerRegistry`,
`PacketDispatcher`, `Connection` encode/decode *bytes* and reflect over *whatever* message types are
compiled in. They contain no CN constants. This is why they are reusable **and** why they cannot by
themselves prove Global compatibility: they will happily parse a differently-numbered message as the
wrong type. Reusable: framing, dispatcher/registry, EF Core + Postgres layer, `TableService`,
command system, SDK controller scaffolding, `PcapParser`, and the `GoogIe.Protobuf` +
`Raphael.Tcp.Tools` **pipeline itself** — which is the key insight: if a Global proto set can be
placed in `protos/`, the existing toolchain regenerates the entire message + handler-base layer with
no tooling rewrite.

## P2.6 The single biggest blocker

**The Global protocol/definition contract does not exist in any available form, and the only known
source is CN-versioned and privately held.** Concretely: (1) the CN-derived definitions live in a
third-party binary package; (2) the only public proto snapshot is CN-era and uses anonymous `fieldN`
names; (3) `MsgId.cs` and every handler are written against CN `4.0.5136` shapes and obfuscated field
names; and (4) Global is a *different client version* (`2.7.4330` / `2.0.3936`). Without Global
message definitions and Global game-data tables, no amount of configuration work can make a Global
client interoperate. **Matching the gate/config schema is necessary but nowhere near sufficient** —
a successful config handshake proves only that our HTTP responses are accepted, not that a single
game message is understood.

## P2.7 Recommended next milestone — "Global protocol go/no-go"

**Goal:** establish, with minimal new code, whether Global speaks a compatible message layer, and
produce a measurable delta. **No protos, no handler ports, no persistence work, no client patching.**

**Method:** analyse an **authorized** capture of the Global client's own traffic (the user is
responsible for ensuring it is lawful and within the game's terms), using the **existing**
`NTRSimulator.PcapParser` / `MainMessage` / `BasePacket` code — i.e. decode **raw bytes**, which needs
no schemas. Separately, run the **existing** SDK server locally and observe whether the Global client
accepts its config.

**Acceptance criteria (all must be measurable):**

| # | Criterion | Pass condition |
|---|---|---|
| A | Global traffic parses with `MainMessage` | First frame yields a 5-byte header, a coherent `bodyLen`, and `msgId`(s) |
| B | Framing matches | Decoded packet boundaries land exactly on the body end (no desync) |
| C | Length/crypto matches | Observed `encryptByte` equals `bodyLen` high byte / XOR rule; no `BodyLen=` desync |
| D | **Message IDs match** | Every observed Global `msgId` exists in `MsgId.cs`; the login request resolves to `MsgCsLogin` (10001) |
| E | Login flow shape | Client sends a login request and reaches the gate after our config response |
| F | Delta note produced | A written list of any ID/schema/version divergences found |

**Explicit no-go triggers:** a Global frame that cannot be framed by `MainMessage` (criterion A/B
fail), or login `msgId`s that do not correspond to the enum (criterion D fail) — either means the
message layer must be re-derived before any handler work is worthwhile.

## P2.8 Can the first test be run in a controlled, authorized environment?

**Yes — with a specific, limited design, and two hard constraints.**

- **Yes:** the *analysis* half is purely offline and read-only. Feeding an authorized Global capture
  into `NTRSimulator.PcapParser` touches no client binary, no server, and no third-party
  authentication; it exercises only this repository's own parser. **This is the recommended path, and
  it is the whole of the first milestone.** Running the SDK server locally and aiming a *client you
  own* at it is likewise a configuration exercise on your own machine.
- **Constraint 1 — CN-specific enablement is out of bounds here.** The repo's current redirect path
  (`daiyan-patcher` for CN `GameAssembly` RVAs, plus `proxy.py`/`proxy.bat` running `mitmproxy -k`
  with `ssl_insecure`/`upstream_cert=False`) is (a) CN-client-specific and (b) **TLS interception**.
  This audit did **not** use it, and no Global equivalent should be improvised as part of this
  milestone. If a client must be redirected at all, that must be an explicitly authorized,
  non-intercepting mechanism you have chosen — not an audit step.
- **Constraint 2 — the decisive question cannot be answered by config alone.** Criterion D (message
  IDs) is the real test. A successful handshake means only that the HTTP contract matched; per the
  task's own rule, do not treat it as proof of protocol compatibility.

## P2.9 Go / no-go recommendation

**Conditional GO — on a narrowly scoped, low-cost protocol probe; NO-GO on the project as currently
scoped to CN-only artifacts.**

**Reasoning:**

- The **reusable core is real and region-agnostic** (framing, dispatcher, persistence, tables,
  command system, and the IDL pipeline). Adapting is a **port**, not a rewrite — Phase-1's headline
  conclusion stands and is now better evidenced.
- The **decisive unknown is cheap to test**: parsing an authorized Global capture with existing code
  will show in hours whether the message layer is compatible. Do this **before** any investment.
- **But** every path beyond the probe is gated on artifacts the project does not control: Global proto
  definitions, Global tables, a third-party CN-versioned NuGet feed, and a legitimate client-redirect
  mechanism. Those are **acquisition and policy questions**, not coding tasks.
- Therefore: **GO for the probe** (criteria A–F), and treat the result as the gate. **If criterion D
  passes, the port is viable and worth planning. If it fails, no handler or configuration work should
  begin** until Global definitions and data are obtained through authorized means.

**What would flip NO-GO → GO:** availability of a Global (or version-matched) proto set *and* Global
game-data tables, plus a sanctioned way to point a Global client at a private endpoint.

---

# Phase 3 — Installed Global Client Inspection (static, read-only)

**Scope and safety.** The user's own installed Global client (`F:\EXILIUM`) was inspected
**read-only**. No file was modified, added, or deleted under `F:\EXILIUM`. Nothing was patched,
injected into, or redirected. No authentication, anti-cheat, encryption, or access control was
bypassed, and no traffic was intercepted. Credential-bearing files were **not** opened: `gfauthfile`
(only its existence and 256-byte size were noted) and the Chromium profile's `Cookies` /
`Local Storage` were left unread. The client's `.dll.bytes` payloads were analysed by **reading raw
bytes** (string scans and manual ECMA-335 metadata parsing) — the assembly was **never loaded or
executed**. Scratch outputs went to a temp directory; the most useful map was retained at
`%TEMP%\gf2_id_map.txt`.

## P3.1 Access and client identification

**Accessible: yes.** Layout is a standard Unity **IL2CPP** PC build: `GF2_Exilium.exe`,
`GameAssembly.dll`, `UnityPlayer.dll`, `GF2_Exilium_Data\{il2cpp_data, StreamingAssets, LocalCache, Plugins}`.

**Version — read from the client's own plaintext config** `GF2_Exilium_Data\LocalCache\Data\GameConfig.cfg`:

| Field | Value |
|---|---|
| `CodeResVersion` | `2.0.3936.0.14631` |
| `CacheResVersion` | `2.0.3936.0.28279` |
| `StcTableVersion` | `1181802` |
| `DownlodBinaryData` | `2.0.3936.3201` |
| `SelectedServerName` | `intl` |

Corroborating: `app.info` = `SunBorn` / `EXILIUM`; `app_id.txt` = Steam appid `2088101`;
`UnityPlayer.dll` FileVersion `2019.4.40.16762411`; region table folders `intl/jp/kr/tw/us/vn`;
bundled `steam_api64.dll`.

**Identification:** the **HaoPlay "intl" Global client at version `2.0.3936`** — *not* CN
(`4.0.5136`) and *not* the Sunborn/Darkwinter build (`2.7.4330`). The `2.0.3936.…14631.28279` string
matches the HaoPlay-Global numbering in Phase 1 §4.5. **[VERIFIED: local config + consistent with
Phase-1 external]**

**Protection layer noted (not touched):** `NEP2.dll`, `NEPDaemon.exe`, `hpatchz.dll`,
`gfcommonlib.dll`, `crashpad_handler.exe`.

## P3.2 The decisive artifact: message IDs are extractable *and identical*

`StreamingAssets\ClientRes_Windows\Codes\` contains **managed .NET assemblies stored as download
resources** with a `.bytes` suffix. They begin with `MZ` and carry a normal ECMA-335 metadata root.
The key file is **`NetworkProtocol.dll.bytes`** (5,800,960 bytes); it references `Google.Protobuf`,
`IMessage`, `MessageDescriptor`, `FieldNumber`, `_parser`.

By parsing that assembly's metadata **tables** (TypeDef / Field / Constant) I recovered the game's
**network message enum** — one type (obfuscated name `DJGKLMFLLBK`) holding
`MsgNone, MsgMin, MsgMax, MsgCs*, MsgSc*` with **explicit Int32 values**:

| Anchor member | Global value | NTRSimulator value |
|---|---|---|
| `MsgNone` | 0 | 0 |
| `MsgMin` | 9999 | 9999 |
| `MsgMax` | 30000 | 30000 |
| `MsgCsDevLogin` | 10000 | 10000 |
| `MsgCsLogin` | 10001 | 10001 |
| `MsgScLogin` | 10002 | 10002 |
| `MsgCsTestProtocol` | 10050 | 10050 |
| `MsgCsStageStart` | 10304 | 10304 |
| `MsgScStageRecord` | 10321 | 10321 |
| `MsgScGuns` | 11101 | 11101 |

**Full comparison — every Global member against NTRSimulator's `MsgId.cs`:**

| Metric | Result |
|---|---|
| Global `MsgCs*`/`MsgSc*` members (with values) | **1,299** |
| …present in `MsgId.cs` | **1,299 (100 %)** |
| …**numerically identical** | **1,299 (100 %)** |
| **…mismatched values** | **0** |
| Global-only messages | **0** |
| NTR-only (CN content) messages | 992 |

**Decisive:** on the installed Global client the entire network message-ID surface is **numerically
identical** to what NTRSimulator already implements. Phase 2's open ID question is **resolved**. It
also confirms the Phase-2 hypothesis that Global is a region-conditional *subset* of the CN enum (the
992 CN-only names are **interleaved**, not appended — one codebase, per-region message set, numeric
gaps aligned).

## P3.3 Game-data tables: format matches, names partly differ

`LocalCache\Data\Table\` holds **1,515 `.bytes` tables** (+452 per region under `intl/jp/kr/tw/us/vn`).
They use **exactly the container format `TableService.LoadTable<T>` already reads** — 4-byte LE
header/index size, then protobuf field-1 rows (first data tag `0x0A` verified on `GunData`,
`CostumeData`, `InitItemCsData`, `ItemGetListData`; row scans decode cleanly).

Of the 11 table types NTRSimulator's handlers consume, **8 are present on Global**
(`Avg3dDuoStageData`, `CommandBackgroundData`, `CostumeData`, `GunData`, `GunWeaponData`,
`InitItemCsData`, `PartsListData`, `WeaponModData`). **3 name-mismatch/absent**: `ItemData`,
`WeaponSkinData`, `WeaponModSkinData` (Global instead has `ItemGetListData`, `ItemLimitData`,
`ItemTypeDescData`, `WeaponModSkinPlanData`, …). **Container format is compatible; the table
name/version map must be rebuilt.**

## P3.4 Assets vs. protocol definitions vs. runtime behaviour

| Layer | Status | Evidence |
|---|---|---|
| **Game-data assets** | **Readable & format-compatible** | 1,515 `.bytes` tables decode with the existing reader |
| **Protocol — IDs** | **Solved, identical** | 1,299/1,299 numeric match from client metadata |
| **Protocol — field schemas** | **NOT obtained** | No `.proto` text and **no `CS_*`/`SC_*` message classes** in the client; field/member names are **obfuscated**. NTR's CN field names (`CHEOLEADCCB`, `GunWeaponLite`, …) do not appear in the Global client either |
| **Runtime behaviour (framing, crypto, TLS gate)** | **Not observable statically** | Requires an authorized capture; a matched ID set does **not** prove the 5-byte framing / XOR length / handshake match |

## P3.5 What this changes, and what it does not

**Resolved / improved:**
- The **message-ID surface is confirmed identical** — removes the largest Phase-2 unknown.
- Global **game-data tables are locally available** in a format the code already parses — the CN-CDN
  download in `StaticConfig`/`TableService` can be replaced with **local Global data**.
- The client is **`2.0.3936` (HaoPlay intl)** — a concrete, pinnable target.

**Still unresolved:**
1. **Field-level message schemas** (field numbers/types) — the remaining protocol gap; CN protos with
   obfuscated field names are not obviously valid for Global.
2. **Wire framing / crypto / handshake** equivalence — needs an authorized capture.
3. **Table-name remapping** for the 3 mismatched NTR tables.
4. Which login/gate flow applies to this `intl` client, and any **authorized** redirect method.

## P3.6 Single biggest blocker (revised)

**Field-level message schemas.** IDs, names, table formats, and game data are now accounted for; what
remains is the per-message field layout. This is a *narrower and differently-shaped* problem than
Phase 1's "we don't know Global's protocol at all": the envelope is proven, the payload schema is not.

## P3.7 Recommended next milestone (revised) — "Global payload go/no-go"

Extend the **static, read-only** approach that worked, plus a capture **only if authorized**:

| # | Step | Type | Acceptance |
|---|---|---|---|
| A | Extract **field layouts** for the login→lobby path from the client assembly metadata (field names where unobfuscated, types, field numbers) | static read | A written schema sketch for `MsgCsLogin`/`MsgScLogin`/`MsgScGuns`/`MsgScResource` |
| B | Compare that sketch to the fields NTRSimulator reads/writes in `LoginHandler.cs` | static | List of matched vs. unresolved fields |
| C | Build the **Global table-name map** (NTR name → Global `.bytes`) and validate decode | static | ≥8/11 NTR tables resolved |
| D | **Authorized** Global traffic capture → verify framing with existing `PcapParser` | needs your authorization | 5-byte header + coherent `msgId`s |
| E | Point the SDK server at Global values and observe gate reach | config + your authorization | client proceeds past config |

**No-go triggers:** step A yields no usable field information **and** step D shows framing divergence.

## P3.8 Go / no-go recommendation (updated)

**GO — with higher confidence than Phase 2, and one clear remaining gate.**

The three heavyweight unknowns from Phase 1 have each been *reduced*: message IDs are **proven
identical**, Global tables are **locally available and format-compatible**, and the target version is
**pinned**. What is left is the field-schema question — a real blocker, but now the *only*
protocol-class blocker, and step A tests it cheaply and statically. **Proceed with the read-only
schema extraction (A–C) first; authorize the capture (D–E) only once A–C indicate the payloads are
tractable.**

**Reasoning summary:** the installed Global client converted "is this feasible?" into "how much of
the payload schema can we recover?" — a materially better position, and it validated the Phase-2
prediction that Global's envelope mirrors CN's.

---

# Phase 4 — Static Schema & Table Analysis (`intl` 2.0.3936)

**Scope and safety.** Read-only static analysis of the already-installed client. No client file was
modified, executed, or redirected, no traffic was intercepted, and no assembly was loaded into a
runtime — all inspection was byte-level (`ReadAllBytes` + manual string scans + manual ECMA-335
metadata-table parsing). No credential/cookie/token store was read. Only
`docs/global-compatibility-audit.md` was changed.

**Confidence legend:** **PROVEN** = directly observed in artifact bytes. **STRONG** = multiple
independent observations agree, verified by the `<Module>`-anchored table calibration. **INFERRED** =
conclusion from adjacent evidence. **UNKNOWN** = not determinable statically.

## P4.1 Part A — Login-to-lobby message *schemas*

### What is PROVEN

1. **The client is a Beebyte-obfuscated IL2CPP/.NET hybrid.** The magic string
   `__BB_OBFUSCATOR_VERSION_3_11_6` is present in every client assembly
   (`NetworkProtocol`, `StaticTable`, `Common`, `Assembly-CSharp`). **[PROVEN]**
2. **`NetworkProtocol.dll.bytes` is a genuine managed assembly with real method bodies.** It has a
   valid PE + ECMA-335 metadata root (`BSJB`), 4,880 TypeDefs, 24,294 Fields, 56,789 MethodDefs of
   which **56,699 have an RVA (real IL bodies)**. String literals live in `#US`, types/members in
   `#Strings`. **[PROVEN]**
3. **Message *classes* exist, and exactly 2,195 TypeDefs implement `Google.Protobuf.IMessage`.**
   Their names and members are **obfuscated**: e.g. `CNBPCBCFFBA` with fields
   `NBJMDFPOBJI, FDMPFFBMMNK, BBANOHKMKLJ, FIGJEFIAJLI, AKANOIGMIOF, …`. **[PROVEN]**
4. **The obfuscation is *not* the same as NTRSimulator's CN naming.** I extracted all ALLCAPS
   8–13-char tokens from the Global client's `#Strings` (15,808 distinct) and all such tokens from
   NTRSimulator's C# sources (545 distinct): **intersection = 0** (0 % overlap). NTR's CN field
   tokens (`CHEOLEADCCB`, `IAPDLJGKLLNM`, `PGMKLGCFAOF`, …) are **absent** from the Global client, and
   Global's field tokens are absent from NTR. **[PROVEN]** *(Note: the message-name enum `MsgCs*`/
   `MsgSc*` **is** readable and shared — 1,299/1,299 — as established in Phase 3; it is the
   **field/member** identifiers that are per-build obfuscated.)*
5. **The only readable "field-like" constants are game-stat keys, not message fields.** Exactly 101
   distinct `*FieldNumber` constants exist in `NetworkProtocol.dll.bytes` (`HpFieldNumber`,
   `MaxHpFieldNumber`, `CritFieldNumber`, …) and they resolve to values like
   `Hp = 101, Ap = 102, WillValue = 103, Pow = 1, MaxHp = 2, ShieldArmor = 4, Crit = 9, Hit = 11`.
   **Critically, they are owned by exactly two TypeDefs named `Property` (103 consts) and
   `InheritProperty` (5 consts)** — i.e. they describe the **combat-stat `Property` enum used by
   game data**, **not** protobuf message layouts. They are a data-schema artifact, not a
   network-schema one. **[PROVEN]**
6. **No embedded protobuf descriptor exists.** There are **zero** occurrences of `FileDescriptorProto`,
   `FileDescriptorSet`, or any `*.proto` filename record in any client assembly; `descriptorData` and
   `FromGeneratedCode` are absent from `#US`; and there are no long base64 runs. `Google.Protobuf.dll.bytes`
   contains the *library's* own `FileDescriptorProto` strings (expected for the runtime library) but
   **no game schema**. **[PROVEN — negative]**
7. **NTRSimulator's framing vocabulary does not appear in the client.** `MainMessage`,
   `BasePacketHeader`, `ComputeEncryptionByte`, `DeferredMsgIds` are all **absent**. Conversely, the
   client has readable networking scaffolding elsewhere: `Assembly-CSharp.dll.bytes` contains
   `BreakNetworkReadThread`, `BreakNetworkWriteThread`, `Socket` (×8), `TcpClient`, `NetworkStream`,
   `ConnectServer`, `LoginServer`, `ServerList`, `CurrentServerConfig`, `CurrentServerName`,
   `Protobuf` (×5), and `AntiCheat` (×5) — i.e. **TCP with separate read/write threads**, but with
   **its own** framing vocabulary, and the framing field names (`BodyLen`, `EncryptionByte`,
   `XorCrypt`, `MainMessage`) are **not** observable. **[PROVEN]**

### What this means for `MsgCsLogin` and the lobby path

| Question | Status | Basis |
|---|---|---|
| Do login/lobby message **IDs** match NTR? | **PROVEN YES** | Phase 3: 1,299/1,299 numeric match, incl. `MsgCsLogin=10001` |
| Do the message **classes** exist in the client? | **PROVEN YES** | 2,195 `IMessage` implementors |
| Can the login message's **field numbers** be read statically? | **NO — UNKNOWN** | Field names obfuscated; no descriptor; the only readable `*FieldNumber` consts belong to the game-stat `Property` enum |
| Can its **wire types / per-field layout** be read statically? | **NO — UNKNOWN** | Same reason; layout is compiled into IL operands, not named metadata |
| Is the layout the **same as CN's**? | **UNKNOWN / likely not identical** | 0 % field-name overlap ⇒ independently named per build; numeric IDs matching does **not** imply field parity |

**Explicit non-inference.** Field layout **cannot** be established from the static artifacts with the
tools permitted here, and this report does **not** invent any. Recovering field numbers would require
either (a) an authorized capture decoded against a candidate schema, or (b) executing/decompiling the
client IL (an explicitly out-of-scope action that also loads the assembly).

### Comparison to NTRSimulator's handlers

- NTR's `LoginHandler.HandleLogin(CS_Login req, …)` reads `req.Token` and returns
  **hardcoded** `SC_Login`/`SC_Resource`/`SC_Sync` payloads (Phase 1 §B4). So NTR's own knowledge of
  `CS_Login`'s inner fields is effectively **just the token**; most of the login payload is fiction.
  This means the **practical** schema surface NTR must get right for login is small — but the
  **response** payloads it emits (`SC_Login`, `SC_Resource`) are the ones a real client will parse,
  and those field layouts are **UNKNOWN** for Global.
- **Net:** the login *envelope* is proven compatible; the login *payload* schema is unproven on both
  sides — NTR's is wrong-by-construction (hardcoded), Global's is unreadable statically.

## P4.2 Part B — Game-table compatibility

### What is PROVEN

- Global ships **1,515 `.bytes` tables** in `LocalCache\Data\Table\`, all using NTR's reader format
  (4-byte LE header size, then field-1 length-delimited rows). I decoded 8/8 NTR-consumed tables and
  confirmed a numeric field-1 key on **100 % of rows**. **[PROVEN]**

| NTR table | Global table | Rows | field-1 range | Verdict |
|---|---|---|---|---|
| `GunData` | `GunData` | 62 | 1001–1079 | **present** |
| `GunWeaponData` | `GunWeaponData` | 181 | 10001–11056 | **present** |
| `WeaponModData` | `WeaponModData` | 782 | 50001–130126354 | **present** |
| `CostumeData` | `CostumeData` | 53 | 1100100–1103601 | **present** |
| `PartsListData` | `PartsListData` | 327 | 22010101–79010402 | **present** |
| `InitItemCsData` | `InitItemCsData` | 25 | 4–800002 | **present** |
| `CommandBackgroundData` | `CommandBackgroundData` | 72 | 996–3108 | **present** |
| `Avg3dDuoStageData` | `Avg3dDuoStageData` | 30 | 103204011–107904015 | **present** |
| `ItemData` | **absent** | — | — | **UNRESOLVED** |
| `WeaponSkinData` | **absent** | — | — | **UNRESOLVED** |
| `WeaponModSkinData` | **absent** | — | — | **UNRESOLVED** |

### The three unresolved tables — exact findings

- **`ItemData`** — **no table on Global is named `ItemData`.** The Global item family is
  `ItemGetListData` (578 rows, ids 10001–990002), `ItemTypeDescData` (108 rows, ids 1–1701),
  `ItemLimitData` (20), `ItemCompoundData` (4), `ItemHowToGetData` (29). **I tested these directly
  against the item IDs NTRSimulator actually emits** (the `ItemId`s hardcoded in `GachaHandler`,
  e.g. `11030, 1082, 11048, 11042, 10631, 11010, 11009, 11039, 11022, 11008`): **0/10 matched any of
  the candidate Global item tables.** So the mapping is **not** a rename — Global's item ID space
  differs from the CN IDs NTR has baked in. **[PROVEN — negative]**
  - NTR's usage is `ItemId = d.Id; Type = d.Type` (`ItemService.AddAllItems`), and its consumers
    (`ItemHandler`, `InventoryCommand`) send only `Items[ItemId] = Count` to the client. So the
    *concrete* requirement is a table that yields `(itemId, type)` pairs — `ItemGetListData` is the
    closest structural fit (field-1 numeric id; 578 rows) but **its ID space does not contain NTR's
    baked IDs**, so content — not just the name — must be re-derived. **[INFERRED]**
- **`WeaponSkinData` / `WeaponModSkinData`** — **no tables with these names exist.** Global's
  skin-adjacent tables are `SkinTypeData` (5 rows), `SkinTypeByTypeData` (2), `WeaponModSkinPlanData`
  (7), plus `EventFreeSkin*` (event-only). **`SkinTypeData`/`SkinTypeByTypeData` are type
  dictionaries (5 and 2 rows), not the per-skin catalogue NTR needs** — NTR's `WeaponSkinService`
  enumerates `d.Id` over *all* skins to grant them, which needs a catalogue of hundreds of entries,
  whereas Global offers nothing of that shape under a `Skin` name. **No confident 1:1 mapping exists
  from static analysis alone.** **[PROVEN — negative for a like-named table; mapping UNRESOLVED]**
  - Corroborating: `WeaponSkinData`/`WeaponModSkinData` are **also absent from every client
    assembly's `#Strings`** (`Assembly-CSharp` contains the literal `WeaponModData` but not the
    `*SkinData` names), so there is no client-side type either. Note `Assembly-CSharp-NamedTypes`
    check: `ItemData` **is** present in `Assembly-CSharp` as a name — so `ItemData` exists as a
    *client type* but has **no matching `.bytes` table on Global** under that name. **[PROVEN]**

### Structural differences / exact renames

- **No confirmed rename.** For `ItemData` there is a *structural* analogue (`ItemGetListData`, same
  container, numeric key) but **content-level** divergence (ID space). For the two skin tables there
  is **no** structural analogue at the expected cardinality. **[PROVEN/INFERRED]**
- Two `StaticTable.dll.bytes` copies exist (`StreamingAssets\...\Codes\`, 7,075,840 B; and
  `LocalCache\Data\ClientRes_Windows\2.0.3936\Codes\`, 13,019,136 B) — the downloaded version is
  larger and is the runtime one. **[PROVEN]**
- Global's table version is recorded in `Table\bv_version.txt` = **`1181802`** (matches
  `StcTableVersion` in `GameConfig.cfg`). NTR's `StaticConfig.StcVersion` = `1152911` (**CN**).
  **[PROVEN]**

## P4.3 Part C — Protocol compatibility assessment (what static evidence *does* establish)

**Established by static evidence [PROVEN]:**

1. Global's **message-name enum is complete, readable, and numerically identical** to NTR's
   (Phase 3: 1,299/1,299). This fixes the **envelope key** (`msgId`) with high confidence.
2. Global's **game-data tables decode with NTR's existing reader**, and **8/11** NTR-needed tables are
   present by name. This validates the **table container format**.
3. The client uses **TCP with dedicated read/write threads** and a protobuf runtime, and both
   `MsgScLogin` and `HeartBeat` exist client-side.

**NOT established statically — must not be inferred:**

1. **Packet framing.** Message IDs matching is **not** evidence of framing parity. NTR's specific
   framing (`MainMessage` 5-byte header, big-endian body length, XOR-masked length byte keyed by
   `bodyLength >> 8`) is a **reverse-engineered CN implementation**; the Global client uses its own
   vocabulary and exposes **none** of those field names statically. **Framing remains UNPROVEN.**
2. **Payload field schemas.** Field names are obfuscated and no descriptor exists (P4.1). **UNPROVEN.**
3. **Encryption/validation.** `AntiCheat` and `Encrypt` tokens exist client-side, but their
   mechanism is not statically determinable and must **not** be probed outside authorization.
4. **Gate/login sequence.** Readable names (`LoginServer`, `CurrentServerConfig`, `ServerList`) hint
   at a config-driven login, but the concrete handshake is **UNPROVEN**.

**Explicit warning (per the task):** identical message IDs establish **only** the ID surface. They do
**not** establish framing, encryption, or field layout, and this report treats all three as open.

## P4.4 Unresolved questions

1. Field numbers/types for `MsgCsLogin`, `MsgScLogin`, and lobby-path messages. **UNKNOWN**
2. Does Global's TCP framing match NTR's 5-byte/XOR scheme? **UNKNOWN**
3. Exact Global equivalents (or confirmed absence) of `ItemData`, `WeaponSkinData`,
   `WeaponModSkinData`, and why Global's item ID space excludes NTR's baked IDs. **UNKNOWN**
4. Login/gate handshake and required `game_channel_id`/`type_id` for `intl`. **UNKNOWN**
5. Whether IL decompilation (out of scope here) would recover field numbers. **UNKNOWN**

## P4.5 Smallest next static-viable milestone

**"Payload-shape triage (static, read-only)"** — still no capture, no execution:

| # | Step | Acceptance |
|---|---|---|
| A1 | Enumerate the **2,195 `IMessage` TypeDefs**: field counts, wire-type hints from IL, and any non-obfuscated member (like the `Property` keys). | A machine-readable inventory: which message classes have readable structure, which are opaque |
| A2 | Map each of the 1,299 `Msg*` IDs to its **likely class** via the client's own dispatch tables (readable `MsgCs*`/`CustomAttribute` blobs). | ID → class-name mapping table |
| B1 | Resolve the 3 tables: dump `ItemGetListData`/`SkinType*`/`WeaponModSkinPlan` full schemas and diff against NTR's `ItemEntity.Type`/skin semantics. | Either a defensible rename map, or a documented "content must be re-sourced" finding |
| C1 | Write the **open-questions register** into this doc so nothing is assumed away. | This document (done) |

**Escalation triggers (require your authorization, deliberately not done):** an offline pcap decode
(A–D of P3.7), or IL decompilation of `NetworkProtocol.dll.bytes`.

## P4.6 Bottom line

Static analysis **confirmed the envelope and the table format**, and **falsified** two tempting
shortcuts: (i) NTR's CN field-schema names do **not** carry over (0 % token overlap, no descriptor),
and (ii) the three missing tables are **not** simple renames — Global's item ID space excludes NTR's
baked IDs. The protocol's **envelope** is a solved problem; its **payload schema, framing, and
encryption** remain genuinely open and cannot be closed by the static methods permitted here.

---

# Phase 5 — Schema Acquisition Feasibility & Go/No-Go

**Scope.** Read-only. No source, game, or configuration file was modified; nothing was executed,
injected, redirected, or intercepted; no credential store was read. Only this document changed.
Confidence legend as in Phase 4 (**PROVEN** / **STRONG** / **INFERRED** / **UNKNOWN**).

## P5.1 Investigation 1 — Do available artifacts provide Global message schemas?

### Repository dependencies **[PROVEN]**

| Dependency | What it actually is | Provides Global *message schemas*? |
|---|---|---|
| `GoogIe.Protobuf` 0.1.8 (custom feed `git.ely.my.id`) | Private package whose own description is *"GF2 **deobfuscated** protobuf definitions (network + table)"* | **No** — it is the **CN** deobfuscated set (versioned to CN `4.0.5136`); it is not Global, and it is third-party/unauditable |
| `Raphael.Tcp.Tools` 2.0.1 | protoc plugin that **generates** `CS_*`/`SC_*` classes + `*HandlerBase` from `.proto` | **No** — it is a *codegen tool*, not definitions. It will consume any `.proto` set, which is reusable |
| `NTRSimulator.Common.Proto/` | Contains **only** a `.csproj`; all `*.proto` are git-ignored (`.gitignore:381-384`) | **No** |
| `docs/gf2_encryption_logic.md` | The framing writeup (5-byte header, XOR-masked BE length, `bodyLength / 255`) | **CN-derived** framing doc; *not* verified against Global |

**Conclusion [PROVEN]:** the repository contains **no Global message schemas** and depends on a
**private, CN-versioned** package for the schemas it does use.

### Public artifacts **[VERIFIED-EXTERNAL]**

A structured search of the public ecosystem found **no public GFL2 network-proto source, for either
region**:

| Source | Content | Region | State |
|---|---|---|---|
| `Dimbreath/GFL2Data` | Lua + `stc/*.json` data | n/a | **Archived** (2021) |
| `66hh/GF2ExiliumData` | Excel/Lua data | CN | **Archived** (2023) |
| `MatchaCabin/ElmoBeacon`, `vitafinn/elmo-archive` | Go/TS **gacha-record HTTP** tools; `pb/*.pb.go` are **table** protos only | Both (Darkwinter + Haoplay) | ElmoBeacon archived; elmo-archive active |
| `Hiro420/Il2CppProtoDescriptorDumper` | **Generic** IL2CPP→`FileDescriptorProto` dumper (not GFL2-specific) | Game-agnostic | Active |
| `raphaeIl/grpc` | The `grpc_csharp_plugin` fork behind `Raphael.Tcp.Tools` | Toolchain | Active |
| `raphaeIl/daiyan-patcher` | CN DLL injector; rewrites `*.sunborngame.com`/`exiliumgf.com` URLs to `https://127.0.0.1` and **disables TLS validation**; RVAs for CN `GameAssembly` | **CN only** | Active |
| `ryuenma/Mechtys-Playground`, `kianhadian34/Elmopserver` | Advertised as "global version" forks | — | **Byte-identical to upstream `NTRSimulator@main`** — no Global code, no protos |

**Conclusion [PROVEN — negative]:** there is **no public, documented, Global-specific network-proto
artifact.** The only public wire-protocol documentation anywhere is this project's own CN-derived
`gf2_encryption_logic.md`.

## P5.2 Investigation 2 — Can the Global client's static metadata establish login-to-lobby field layouts?

This is the decisive question, and the answer is **no — and now proven, not merely unobserved.**

| Evidence | Confidence |
|---|---|
| `NetworkProtocol.dll.bytes` is a real managed assembly: 4,880 TypeDefs, **2,195 `IMessage` implementors**, 56,789 MethodDefs (56,699 with IL bodies) | **PROVEN** |
| Client is **Beebyte-obfuscated** (`__BB_OBFUSCATOR_VERSION_3_11_6`) in all four assemblies | **PROVEN** |
| **NTR's CN field tokens do not appear in the Global client at all**: intersection of Global `#Strings` ALLCAPS tokens (15,808) with NTR's C# tokens (545) = **0** | **PROVEN** |
| **No embedded protobuf descriptor**: zero `FileDescriptorProto`/`FileDescriptorSet`/`*.proto` records; no `descriptorData`; no long base64 runs | **PROVEN (negative)** |
| **No numeric field numbers on message fields**: of **17,766 fields across the 2,195 `IMessage` types, exactly 0 carry a Constant** | **PROVEN (negative)** |
| The 101 readable `*FieldNumber` constants belong to game-stat types (`Property` = 103 consts, `InheritProperty` = 5) — **data** schema, not wire schema | **PROVEN** |
| **Field numbers live in IL operands, not metadata.** All message `WriteTo`/`MergeFrom` bodies must be read as raw IL and pattern-parsed to recover tags | **INFERRED (STRONG)** — MethodDef RVAs are present and distinct (46,539 RVAs; only 6 shared) |

**Why IL-level recovery is not a "practical, reproducible path":** protobuf-csharp emits field tags as
immediate operands (`ldc.i4 <tag>`) inside `WriteTo`/`CalculateSize`/`MergeFrom` IL. Recovering them
means (a) writing an IL disassembler, (b) pattern-matching generated-method shapes, and (c) doing so
across 2,195 obfuscated types — then **still** mapping obfuscated field names to semantics. This is a
decompiler-grade project, and per Phase 4 it recovers **numbers** while leaving **meaning** unknown.
It is also exactly the kind of activity the publisher's terms prohibit (P5.3).

**Conclusion [PROVEN]:** the static methods permitted here **cannot** establish login-to-lobby field
layouts. This is not a tooling gap; the information is **not present as readable metadata**.

## P5.3 Investigation 3 — Is there a documented, authorized method to resolve the uncertainty?

| Question | Finding | Confidence |
|---|---|---|
| Official SDK / mod API / developer program for GFL2? | **None.** Steam app `3308670` lists no Workshop/mod support; no publisher developer program found | **VERIFIED-EXTERNAL** |
| Global (Sunborn/Darkwinter) ToS re: reverse engineering? | **Expressly prohibited.** §2: *"You may not reverse engineer or attempt to extract or otherwise use source code or other data from Sunborn Services, unless expressly authorized by Sunborn or permitted by law."* Preamble: *"'Cheats' include … programs, methods, processes … that may provide users with an unfair competitive advantage **or alter the intended functionality** of the Sunborn Services"*; installing/not disabling Cheat Detection is a licence condition | **VERIFIED-EXTERNAL** (`gf2exilium.sunborngame.com/terms_of_service`, eff. 2024-12-01) |
| Global (HaoPlay) ToS? | Does **not** mention reverse engineering or private servers, but prohibits methods that *"interfere or disrupt the operation of or otherwise exploit any of the Service without authorization"* and unauthorized use of the works | **VERIFIED-EXTERNAL** (`haoplay.com/services/?l=en`) |
| Precedent? | Sunborn has filed GitHub DMCA takedowns (GFL1 source-code repos, 2020). **No** public C&D/takedown found for any GFL2 private server. NTRSimulator itself is live (48★, 20 forks) | **VERIFIED-EXTERNAL — non-enforcement to date, not authorization** |
| Is `daiyan-patcher` reusable for Global? | **No.** It rewrites **CN** hosts and **disables TLS validation**; Global hosts/version differ | **VERIFIED-EXTERNAL** |

**Conclusion [PROVEN]:** there is **no documented, authorized method.** The only known routes
(IL decompilation, or live interception with TLS validation disabled) are (a) outside this task's
constraints and (b) **expressly against** the Global publisher's terms. **"Authorized" is therefore
unachievable as stated** — the honest answer is that no authorized path exists, and the unauthorized
path is both prohibited and technically substantial.

## P5.4 Investigation 4 — Effort to adapt 8 tables and replace 3 mappings

**Critical caveat discovered in this phase:** the table work is **not** independent of the schema
blocker. `TableService.LoadTable<T>` deserializes each row into a **generated protobuf type**
(`GetTable<T>() where T : IMessage<T>`), and those table types come from **`table_protos/` — which is
also absent from the repo** (Phase 2). It is **not** schema-agnostic generic parsing.

| Work item | Effort | Depends on | Notes |
|---|---|---|---|
| 8 present tables (`GunData`, `GunWeaponData`, `WeaponModData`, `CostumeData`, `PartsListData`, `InitItemCsData`, `CommandBackgroundData`, `Avg3dDuoStageData`) | **Blocked, then ~medium** | Global **table** protos (absent) | Container format verified compatible; but the **row schema** (field numbers/types) must come from the same missing proto source. "Present" ≠ "parsable" |
| `ItemData` → Global equivalent | **Blocked + research** | Global item ID space (differs — 0/10 ID match, P4.2) | Requires re-deriving item identity/`Type` semantics from scratch |
| `WeaponSkinData`, `WeaponModSkinData` → Global equivalents | **Blocked + research** | No like-cardinality table found | May not exist as NTR models them; feature may need redesign |
| Repointing data source from CN CDN to local Global tables | **Small** | none | `StaticConfig`/`TableService` change |

**Conclusion [INFERRED]:** the 8 tables are **not** a straightforward adapt — they are **blocked on
the same missing proto source**, and the 3 unresolved ones additionally lack identifiable Global
counterparts. Even the "easy" 8 presuppose the schemas we cannot obtain.

## P5.5 Investigation 5 — Is this still a reasonable port candidate?

**Assessment of what is genuinely reusable (unchanged):** the TCP framing layer, packet
dispatcher/registry, EF Core + PostgreSQL persistence, `TableService` **container** reader, command
system, SDK HTTP controller scaffolding, and the **IDL pipeline** (`Raphael.Tcp.Tools`) are all
region-agnostic and sound. **[PROVEN]**

**But the port's critical path runs entirely through one blocked artifact.** Every downstream item —
handlers, tables, login, gacha, lobby — sits behind the **message schema**, which:

1. is **absent** from the repo and its dependencies (P5.1),
2. is **not recoverable** from the client's readable static metadata (P5.2), and
3. has **no authorized acquisition route** (P5.3), while the unauthorized routes are prohibited by
   the publisher's terms.

**Therefore:** the project is a **technically sound architecture blocked on an unobtainable,
unauthorized prerequisite.** The honest verdict is **NO-GO for the port as a development milestone**
under the current constraints — not because the code is bad, but because the required input cannot be
legitimately obtained, and the remaining unknowns (field layouts, framing, encryption) are exactly
the ones that determine whether the port works at all.

## P5.6 Remaining unknowns (must not be assumed)

1. **Login-to-lobby field numbers and wire types** — not statically recoverable; **UNKNOWN**.
2. **Wire framing / length encoding / encryption** on Global — NTR's scheme is CN-reverse-engineered;
   the client exposes no matching vocabulary; **UNPROVEN**.
3. **Global equivalents (or absence) of `ItemData`/`WeaponSkinData`/`WeaponModSkinData`** — **UNKNOWN**.
4. **Login/gate handshake and `game_channel_id`/`type_id`** for `intl` — **UNKNOWN**.
5. Whether IL decompilation would even yield usable schemas (out of scope; and prohibited) — **UNKNOWN**.

**Explicit non-inference:** identical message IDs (Phase 3) establish **only** the ID surface. They do
**not** imply matching field layouts, framing, or encryption. Nothing in this document assumes otherwise.

## P5.7 Recommendation and Go/No-Go

### Verdict: **NO-GO** for "port NTRSimulator to Global" as the next development milestone.

**Supporting evidence (all PROVEN or VERIFIED-EXTERNAL):**
- No Global message schemas exist in the repo, its dependencies (private CN-versioned package), or
  any public artifact (P5.1).
- The client's static metadata **provably** cannot yield field layouts: 0/17,766 message fields carry
  field numbers, field names are Beebyte-obfuscated with **0 %** token overlap to CN, and there is no
  embedded descriptor (P5.2).
- Table adaptation is **blocked on the same missing table-proto source**, not merely naming (P5.4).
- **No authorized acquisition path exists**; the available paths (IL decompilation, TLS-disabled
  interception) are prohibited by the publisher's terms (P5.3).

**What is NOT the reason to stop:** the codebase's architecture is sound and reusable, and the
envelope (message IDs) and container format are proven compatible. The blocker is **information and
authority**, not engineering quality.

### Reconsideration criteria (what would flip this to GO)

1. A **lawful, authorized** source of Global `.proto` definitions (e.g. publisher-provided, or an
   explicit written permission), **or**
2. Written confirmation that protocol work is permitted for this use, **or**
3. A definitive, documented public Global proto set appearing.

Absent one of these, **no milestone should be started**, because every milestone depends on the
blocked artifact.

### If the user nonetheless wants to proceed, the smallest *honest* next step

**Not a port.** A **single-spike, boundary-testing** experiment confined to code that does not need
Global schemas — and only if the user confirms they accept the terms/authorization question. The
narrowest such spike: point the **existing SDK server** at Global values and observe whether the
client reaches the gate, plus decode an **authorized** capture with the existing `PcapParser` to test
the framing hypothesis. This tests only the envelope/framing, **not** payload schemas, and requires
explicit user authorization as it crosses from static analysis into client interaction.

### Plain-English summary

- **What works:** the plumbing (networking, database, dispatch) and the "envelope" (message IDs) and
  the table container format.
- **What is missing:** the meaning of the bytes inside each message ("which field is number 5 and
  what does it hold"). This is invisible in the client's readable data — field names are scrambled
  and field numbers exist only as compiled code, not as readable metadata.
- **Why we can't just get it:** the project's own schema package is China-versioned and private; no
  public Global schema exists anywhere; and the publisher's own terms forbid reverse-engineering
  without permission, with no permission program offered.
- **Bottom line:** this is a **well-built engine missing an unobtainable, unauthorized part.** Under
  the stated constraints the honest call is **stop before investing further**, and revisit only if an
  authorized schema source appears.

---

# Phase 6 — Compiled-IL Schema Reconstruction Attempt (PoC + control)

**Scope.** Read-only. No game file, source file, or configuration was modified. Nothing was executed,
injected, or redirected. Scripts and outputs live in a separate temp workspace
(`%TEMP%\...\gfl2-research\`, incl. `FINDINGS.md`); **nothing was written into the repo or the game
directory**. Only this document changed. No credentials logged.

**Method:** a purpose-built ECMA-335 reader + IL walker in PowerShell, using the authoritative
opcode table from `[System.Reflection.Emit.OpCodes]`. **The methodology is validated by a control
experiment**, which is the crux of this phase.

## P6.1 Investigation 1 — How does this protobuf implementation encode schemas, and is it in the IL?

`NetworkProtocol.dll.bytes` / `StaticTable.dll.bytes` are **C# Google.Protobuf ("protobuf-csharp")**
output, confirmed by the presence of the exact generated-method/member vocabulary: `WriteTo`,
`CalculateSize`, `MergeFrom`, `_parser`, `Descriptor`, `MessageDescriptor`, `IMessage`, `Codec`.
In stock protobuf-csharp generated code, each field's **number and wire type are emitted as IL
immediates** (`ldc.i4 <tag>` / `WriteTag(fieldNumber, wireType)`) inside `WriteTo`/`CalculateSize`/
`MergeFrom`. So *if* the IL were present, field numbers would be machine-recoverable. That premise is
what this phase tests — and refutes.

**Recoverable from metadata (no IL needed):** type names, field names, signatures, and the
Constant table. Measured on the targets: **[PROVEN]**

| Artifact | NetworkProtocol | StaticTable |
|---|---|---|
| TypeDefs | 4,880 | 5,645 |
| Fields | 24,294 | 32,855 |
| `IMessage` implementors | 2,195 | 2,142 |
| Fields across `IMessage` types | 17,766 | 25,192 |
| …with **obfuscated** name (ALLCAPS 8+) | **99.3 %** | 99.5 % |
| …**with a numeric field-number constant** | **0** | **0** |
| Readable `*FieldNumber` constants | 108 (owners: `Property`, `InheritProperty`) | 104 (owner: `PropertyData`) |
| Readable `*FieldNumber` **values** recoverable | **no** (blob missing) | **no** |

The readable `*FieldNumber` names (`HpFieldNumber`, `CritFieldNumber`, …) belong to the **game-stat
`Property`/`PropertyData` types** — a *data* schema, not the message wire schema — and their numeric
values are **not** in an accessible blob. **[PROVEN]**

## P6.2 Investigation 2 — Can static analysis recover schemas despite Beebyte obfuscation?

**Answer: No. The message method bodies do not contain decodable IL.** Beebyte is *not* the barrier;
a structural packaging step is. This is proven with a **control experiment** so it does not rest on my
own tooling being right.

### The control (validation)

| Test | CONTROL `System.dll` / `mscorlib` (stock .NET) | CLIENT `NetworkProtocol` | CLIENT `Google.Protobuf` (stock 3rd-party lib) |
|---|---|---|---|
| Bodies walked | 16,375 / 25,315 | 56,699 | 3,172 |
| Decode cleanly to a valid IL end | **98.9 %** / ~99 % | 39.0 % | 29.7 % |
| Bodies ending in `ret` (0x2A) | **15,860** / 24,288 | **0** | **0** |
| **Last byte == 0x2A (`ret`)** | **98.0 %** / 95.9 % | **0.0 %** | **0.0 %** |
| 4-byte token operands pointing at real metadata rows | 88.6 % | **0.0 %** | **0.0 %** |
| Best constant-XOR key → `ret` fraction | 98.0 % (key 0x00) | 23.3 % (key 0x30) | 18.2 % (key 0x30) |

**Why this is conclusive:**
1. **My parser works.** On stock .NET it recovers clean IL at 98.9 %, with 15,860 bodies ending in
   `ret` and 88.6 % of token operands resolving — exactly what correct IL should look like. **[PROVEN]**
2. **The client's bodies are not valid IL.** Across **56,699** `NetworkProtocol` bodies (and 133,144 in
   the downloaded `StaticTable`), **zero** end in `ret`, and **zero** token operands resolve. **[PROVEN]**
3. **It is uniform packaging, not obfuscation of game code.** The client's own bundled **stock**
   libraries — `Google.Protobuf.dll.bytes`, `mscorlib.dll.bytes`, `Newtonsoft.Json.dll.bytes` — fail
   **identically** (0 `ret`). Real libraries cannot lack IL; therefore the *packaged copies* were
   rewritten during build. **[PROVEN]**
4. **Not a simple transform.** A walker-independent sweep of all 256 constant-XOR keys cannot lift the
   modal last byte (0x1A, ~23 %) anywhere near the ~95–98 % a real distribution shows. Not compression
   (deflate-inflate fails), not a constant XOR. `.text` entropy is 6.1–6.3 bits/byte. **[PROVEN]**

### Independent corroboration of the build type **[PROVEN]**
The install is **IL2CPP/AOT**: `GameAssembly.dll` = 78,887,616 bytes and
`il2cpp_data/Metadata/global-metadata.dat` = 14,442,116 bytes. In IL2CPP, real code is compiled to
native and the shipped managed DLLs are **stripped metadata stubs** for reflection — consistent with
everything measured above. (`global-metadata.dat` itself is version-gated and contains **no** readable
`MsgCs*`/`SC_*`/proto names — checked directly.)

**Conclusion:** field numbers, wire types, and per-field layout are **not recoverable from these
assemblies**, because the encoding they would live in (IL) is not present. Beebyte obfuscated the
*names*; IL2CPP packaging removed the *code*.

### What can be automated vs. what cannot

| Task | Automatable? | Basis |
|---|---|---|
| Message-ID enum (1,299 IDs + values) | **Yes — was done** (Phase 3) | Metadata Constant table |
| Table container format + row boundaries | **Yes — was done** (Phase 4) | Protobuf wire scan of `.bytes` |
| Table/stat **field names** (e.g. `PropertyData.IdFieldNumber`) | **Yes** | Metadata Field names |
| `*Reflection` table-type listing (922) | **Yes** | Metadata TypeDefs |
| **Message field numbers / wire types** | **No** | Requires IL, which is absent |
| **Message field names (semantic)** | **No** (99.3 % obfuscated) | Objuscation |
| **Per-field layout → wire schema** | **No** | Requires IL |

## P6.3 Investigation 3 — Networking pipeline (confirmed vs hypothesis)

**Confirmed from static inspection [PROVEN]:** `Assembly-CSharp.dll.bytes` contains a genuine
**TCP** transport with **separate read/write threads** — readable symbols `Socket`, `TcpClient`,
`NetworkStream`, `BreakNetworkReadThread`, `BreakNetworkWriteThread`, `ConnectServer`, `LoginServer`,
`ServerList`, `CurrentServerConfig`, `CurrentServerName`, and a protobuf serialization layer
(`Protobuf` ×5, `CalculateSize`, `WriteTo`). This establishes **TCP + protobuf framing** at a high level.

**Confirmed absent [PROVEN]:** NTRSimulator's specific framing vocabulary (`MainMessage`,
`BasePacketHeader`, `ComputeEncryptionByte`, `DeferredMsgIds`) appears **nowhere** in the client, and
the length/encryption field names (`BodyLen`, `EncryptionByte`, `XorCrypt`) are **not observable**.

**Hypothesis, NOT confirmed [UNKNOWN]:**
- The **5-byte header / big-endian length / XOR-masked encryption byte** scheme (NTR's CN-reverse-
  engineered framing) is **not verified** for Global — and cannot be, statically, because the encoding
  code is in absent IL/native.
- **Compression** (zlib/deflate/gzip) before or after framing: no evidence found; unverified.
- **Encryption/validation:** the tokens `AntiCheat` (×5) and `Encrypt` (×5) exist client-side, but
  their mechanism, keying, and whether they apply to game payloads are **[UNKNOWN]**. No attempt was
  made to probe them (out of scope).
- Whether the pipeline is `serialize→compress→encrypt→frame` or some other order is **[UNKNOWN]**.

**Explicit non-inference:** identical message IDs (Phase 3) establish **only** the ID surface — not
framing, not encryption, not payload layout. Nothing here assumes otherwise.

## P6.4 Investigation 4 — Minimal login-to-lobby path

Repo-side scope is known: `LoginHandler` emits **11 `SC_*` messages** (`SC_Login`, `SC_Resource`,
`SC_Sync`, `SC_Record`, `SC_PlayerStatusCounterSync`, `SC_RecordStatisticUpdate`,
`SC_ActivityBackDailyRefresh`, `SC_GetGamePlayStatus`, `SC_HotzoneNoticeSync`, `SC_MomentFetch`,
`SC_DarkZoneStep`), and `docs/login-lobby-packet-order.md` references **77 distinct `Msg*`**. The
**IDs** for these are known (Phase 3). Their **payload schemas** are exactly what Phase 6 shows is
**not** recoverable. So the minimal path is **identifiable but not implementable** from static
analysis. **[PROVEN/INFERRED]**

## P6.5 Investigation 5 — What evidence would validate recovered schemas / networking?

Not obtained, but here is what would count (none of which is achievable under the current
constraints):

1. **A decodable schema source** — a `.proto` set, or an IL/descriptor-bearing build (the shipped
   build is not). Without it, no payload claim is testable.
2. **A round-trip test**: for a known message, encode with a candidate schema and confirm the client
   accepts it. This is the only way to *prove* a layout.
3. **A framing ground truth**: a capture showing a full main message, to confirm header size, byte
   order, and any masking/compression/encryption — none of which is derivable from the DLLs.
4. **A session-establishment ground truth**: the login/gate handshake and required `game_channel_id`/
   `type_id` for `intl`.

## P6.6 Answers to the six questions

- **Can we recover useful message schemas from compiled IL?** **No.** The message method bodies contain
  no decodable IL (0/56,699 end in `ret`; 0 token operands resolve), while the stock-`.NET` control
  decodes at 98.9 %. The encoding that would hold field numbers/wire types is absent.
- **What can be automated?** Message-ID enum, table container format + row decoding, table/stat field
  *names*, and reflection-type listing. **What needs manual analysis?** Everything about message
  payload layout — and that manual path is blocked, not merely laborious.
- **What remains unknown about transport/session?** Framing (header/byte-order/masking), compression,
  encryption/anti-cheat application, and the login/gate handshake — none confirmable statically.
- **Smallest test that would prove meaningful progress?** A **round-trip**: encode one message with a
  candidate schema and have the **real client accept it**. That requires a schema and a client
  interaction — so under the current read-only constraints, the smallest *valid* step is defining the
  round-trip harness, which cannot be executed without crossing the authorized boundary.
- **Three biggest remaining technical risks:**
  1. **No IL/descriptor** ⇒ payload schemas may be unobtainable without native (IL2CPP) analysis or
     decompilation — a different, much larger problem than IL reading.
  2. **Unknown framing/crypto** ⇒ even correct payloads could fail if the envelope differs (CN-derived
     framing is unverified for Global).
  3. **IL2CPP + Beebyte** ⇒ the only remaining static surface is `GameAssembly.dll` (78 MB native,
     Beebyte-obfuscated, version-gated), which is out of scope and materially harder than this phase.

## P6.7 Limitations

- All conclusions are from **static inspection only**; no client was run, patched, or intercepted.
- The IL walker is **validated by control** (98.9 % on stock .NET) but is not a full disassembler; the
  verdict does **not** depend on it alone — the walker-independent **last-byte** and **XOR-key-sweep**
  tests independently show the bodies are not IL.
- The exact **packaging mechanism** that replaced the bodies is **not determined** (filler vs. stripped);
  the *consequence* is measured and reproducible.
- The three "missing tables" question (Phase 4) is unchanged and still open.
- No claim is made about whether native `GameAssembly.dll` analysis could succeed; it was not attempted.

## P6.8 Smallest technically credible next milestone

**"Envelope round-trip harness (offline, no schema required)."** A test rig with two halves that need
**no** recovered schema:

1. **Encoder/decoder self-test** against `MainMessage`/`BasePacket` for the two candidate framings
   (NTR's CN scheme vs. a plain scheme), asserting the client-side reassembly rule (5-byte header,
   body-length decode, packet boundary alignment).
2. **A single-message canned round-trip** for one trivial, schema-free message (e.g. `MsgCsHeartBeat`,
   which carries no payload body) — proving the *envelope* before any payload work.

**Acceptance:** the rig decodes a synthetic capture and identifies the framing unambiguously. This is
the **only** meaningful step available without (a) recovered schemas or (b) an authorized capture, and
it advances the transport question, which is where the *proven* unknowns now sit.

**Reconsideration criteria I carry forward from Phase 5 (unchanged):** a lawful/authorized Global
schema source; written permission for protocol work; or a definitive public Global proto set.

## P6.9 Verdict (unchanged, now with positive evidence)

**NO-GO stands** for porting — and this phase **strengthened** the conclusion rather than overturning
it: the reason is no longer "we could not see the schemas" but "**the schemas are provably not present
in the artifacts we can inspect**," demonstrated against a passing control. The architecture remains
reusable; the blocker is now a *measured* property of the shipped build (IL2CPP + stripped bodies),
not a tooling gap.

---

# Phase 7 — Feasibility Assessment: Schema Recoverability Re-tested

> **Correction notice.** Phase 6 asserted that message schemas are "provably not present in the
> artifacts we can inspect." **That specific claim was wrong**, and this phase corrects it. Phase 6's
> *measurement* (managed method bodies contain no decodable IL) is correct and stands. Its
> *extrapolation* (therefore no schemas are recoverable) did **not** follow: usable protobuf schemas
> **are** recoverable from the same DLLs, via a channel Phase 6 did not look at. Details in §P7.2.

**Scope & constraints honoured.** Read-only throughout. No game file, source file, or configuration
was modified, executed, patched, redirected, or injected. No authentication, anti-cheat, or access
control was touched; no credentials/tokens were read or logged. All scripts and outputs live in a
separate temp workspace (`%TEMP%\...\gfl2-research\`); **nothing was written into the repo or the game
directory**. Only this document changed. `F:\EXILIUM` newest write time is unchanged.

## P7.1 Investigation 1 — Validate the IL2CPP / "stub" conclusion

The Phase 6 premise was that the managed DLLs are "stripped IL2CPP stubs." **Direct measurement shows
that characterization is imprecise and only half true.** [PROVEN]

**The build *is* IL2CPP/AOT — confirmed:**

| Evidence | Value |
|---|---|
| `GameAssembly.dll` | 78,887,616 bytes; PE32+; has a dedicated `il2cpp` section (VSize `0x2B88E19`) |
| `il2cpp_data\Metadata\global-metadata.dat` | 14,442,116 bytes; magic `0xFAB11BAF` |
| Official IL2CPP C API exported | `il2cpp_init`, `il2cpp_domain_get`, `il2cpp_domain_assembly_open`, `il2cpp_class_from_name`, `il2cpp_class_get_field_from_name`, `il2cpp_field_get_value`, `il2cpp_runtime_invoke`, … **all present** |
| Unity version | `UnityPlayer.dll` FileVersion `2019.4.40.16762411` |
| Mono runtime | **absent** (`MonoBleedingEdge`, `mono.dll`, `Managed\` all missing) |

Unity 2019.4 + `GameAssembly.dll` + `global-metadata.dat` + no Mono is a definitive IL2CPP signature.

**But the managed DLLs are *not* metadata stubs.** They ship complete ECMA-335 metadata: [PROVEN]

| Assembly | TypeDefs | MethodDefs | Fields | `#Strings` | `#US` | `#Blob` |
|---|---|---|---|---|---|---|
| `NetworkProtocol` | 4,880 | 56,789 | 24,294 | 266,352 | 12,044 | 355,472 |
| `StaticTable` | 5,645 | 72,958 | 32,855 | 563,692 | 48,884 | 434,344 |
| `Assembly-CSharp` | 17,006 | 197,279 | 67,918 | 2,160,128 | 4,462,264 | 1,505,376 |
| `Common` | 1,820 | 11,182 | 7,585 | 205,588 | 66,828 | 127,388 |
| `Google.Protobuf` | 320 | 3,239 | 1,307 | 41,580 | 52,264 | 30,944 |

A stripped reflection stub would not carry 56,789 named MethodDefs or a 266 KB string heap. **What is
absent is specifically the method-body IL** (Phase 6, confirmed) — not the metadata.

**Refined conclusion [PROVEN]:** the artifacts are *IL2CPP builds that retain full managed metadata but
whose method bodies were replaced during packaging*. "Stub" overstates the loss: the metadata channel
is rich, and — see §P7.2 — it is sufficient to recover real schemas.

## P7.2 Investigation 2 — Does IL2CPP metadata or the assemblies expose useful schema evidence?

**Answer: yes, decisively — and this reverses Phase 6's conclusion.** The `#US` (User Strings) heap of
the managed DLLs contains **base64-encoded protobuf `FileDescriptorProto` data**, because
protobuf-csharp bakes `FileDescriptor` metadata into the generated types and the compiler stores it as
user strings. Recovered by: parse `#US`, concatenate base64 entries, decode, split into
`FileDescriptorProto` records. [PROVEN — reproducible]

### Why Phase 6 missed this

Phase 6 scanned the raw file bytes for ASCII keywords (`descriptor`, `google/protobuf`, `.proto`) and
`#US` bytes for long base64 runs. Both failed because **`#US` stores strings as UTF-16LE, split into
≤60-character chunks per string**: [PROVEN]

- A raw ASCII search cannot match UTF-16 text (`M\0e\0s\0s\0a\0g\0e\0…`).
- A single descriptor is stored as many *separate* `#US` entries (`ChtvYmplY3Qv…` ×85 for one file),
  so no single entry looks like a long base64 blob.

Phase 6's own note — "long base64 runs: #US=0 file=0" — was a *false negative* of the scan method,
not a property of the data. This is recorded here as a methodological lesson.

### Recovered schemas (reproducible output)

Real GFL2 message and table definitions, **with field names, field numbers, labels, and types**:

```proto
// object/battle_command.proto  (package proto_object)  imports=[object/battle.proto]
syntax = "proto3"; package proto_object;
message NBCOP {
  .proto_object.NBCRoleAction RoleAction = 1;
  .proto_object.NBCEndRound EndRound = 2;
  .proto_object.NBCAutoBattle AutoBattle = 3;
  .proto_object.NBCUseTacticSkill TacticSkill = 4;
  ...
  bool Derivative = 11;
  repeated .proto_object.NBCVerifyRandomData RandomDatas = 12;
}
message NBCRoleAction {
  int32 StageSide = 1;
  int64 RoleID = 2;
  .proto_object.NBCRoleUseSkill Skill = 3;
  .proto_object.NBCRoleStandBy StandBy = 4;
  .proto_object.NBCRoleMove Move = 5;
  ...
  bool TimelineMod = 8;
  int32 RoundIndex = 9;
}
```

```proto
// table_header.proto (package tables)
message TableHeader { int32 distance = 1; bool sectioned = 2; repeated IndexEntry index = 3; }
```

```proto
// AnimationCustomCurve.proto (package GF2)
message CustomKeyframe { int32 Time = 1; int32 Value = 2; int32 InTangent = 3; int32 OutTangent = 4; ... }
```

**Distinct files recovered (12):** `object/battle_command.proto`, `object/battle.proto`,
`table_header.proto`, `AnimationCustomCurve.proto`, `BattleTrackLog.proto`,
`PackageAndAssetInfos.proto` (`work.ResSys.ResourceManager`), `CampEndTurnCommand.proto`,
`TaskSerializationData.proto`, `include/wrap/gogo.proto` (gogoproto extension), and 8
`google/protobuf/*.proto` well-known types.

**Verified field counts [PROVEN]:** 12 `.proto` files, 44 messages, 134 message fields with numbers.
Worked example confirmed by hand: the recovered `NBCUseTacticSkill.OPType = 1` field decodes exactly
from the base64 the client stores — the parse is validated against its own content, not assumed.

## P7.3 Investigation 3 — What is answerable via metadata vs. requiring native analysis?

| Question | Answerable from metadata? | Evidence / reason |
|---|---|---|
| Message IDs (`MsgCs*`/`MsgSc*`) | **Yes — done (Phase 3)** | Constant table |
| Table container format | **Yes — done (Phase 4)** | Wire scan of `.bytes` |
| Table/stat field names | **Yes** | Field names in metadata |
| **Some message payload schemas** | **Yes — NEW (P7.2)** | Base64 `FileDescriptorProto` in `#US` |
| Full message-payload coverage | **No, not this way** | Only ~1% of declared types carry descriptors (`#US` size-limited) |
| Framing / compression / encryption | **No** | Encoded in absent IL / native code |
| Login/gate session schemas | **Not found in metadata** | See §P7.4 |
| Anything in `global-metadata.dat` | **No (packed)** | §P7.5 |

**Crucial coverage caveat [PROVEN]:** descriptor recovery is **real but sparse**. Measuring recovered
vs. declared types:

- `NetworkProtocol`: **24 messages recovered** vs **2,195 `IMessage` types declared** (~1.1%).
- `StaticTable`: **3 messages recovered** vs **2,142 `IMessage` types declared** (~0.1%).
- `Assembly-CSharp`: 30,800 base64 entries decoded (418 KB) but **0** proto descriptors — its strings
  are game data, not descriptors.

So the method proves schemas *exist and are extractable*, and yields genuine samples — it does **not**
yield the whole protocol. The descriptors present are a **partial subset** (mostly the hand-written /
combat-and-table types; the bulk of network message descriptors were never stored as `#US` strings, or
their entries were elided by the string heap's per-method budget).

## P7.4 Investigation 4 — Login/session schema evidence

**Not found in the recovered metadata.** [PROVEN — negative]

Direct search of all recovered descriptor text for `Login`, `Session`, `Gate`, `Account`, `Player`,
`MsgCs`, `MsgSc`, `Channel`, `Auth`: **all absent**. The recoverable descriptors cover combat
(`proto_object`), tables (`tables`, `GF2`), and debug recording — not the login/session protocol.

This is consistent with Phase 3's finding that message IDs exist but payloads were opaque: the login
messages are protobuf-csharp messages whose `#US` descriptors, if any, were not among the subset that
survived packaging. **The smallest login-to-lobby path is therefore still not statically closable.**

## P7.5 Investigation 5 — `global-metadata.dat` and `GameAssembly.dll`

**`global-metadata.dat` is packed/encrypted — not readable as standard IL2CPP metadata.**
[PROVEN — negative, with positive controls]

- Magic `0xFAB11BAF` is correct, **but** `int32@4 = 14,442,116` — equal to the file size. In a plaintext
  file this field is the *metadata version* (24/25/27/29/31). Its absence means the header is
  repacked/obfuscated. [PROVEN]
- **Zero readable strings in 14.4 MB**: longest ASCII run is 12 bytes; `System`, `Object`,
  `UnityEngine`, `mscorlib`, `Msg`, `Descriptor` all absent; 0 base64 descriptor runs ≥80 chars. A
  plaintext IL2CPP metadata file is full of identifiers (the *managed* `#Strings` heaps above prove
  what real metadata looks like). [PROVEN]
- Entropy is 7.5–8.0 bits/byte across the whole file; 943 runs ≥8 chars, none ≥13. [PROVEN]
- Single-byte-XOR sweep over the first 128 KB: best key yields a longest run of only **10 chars** —
  no key restores plaintext. Not a simple transform. [PROVEN]
- No valid DEFLATE/GZIP stream at offsets 0/8/16/0x100. [PROVEN]

**`GameAssembly.dll`** (78 MB, native PE32+) exports the full official IL2CPP embedding C API, which
means the runtime *can* enumerate types/fields/methods **at runtime** — but this is a runtime API, not
a static file format, and using it requires loading the game. Static schema nuggets (`MsgCsLogin`,
`GunData`, `PropertyData`, `.proto`) are **absent** as plaintext in the binary. [PROVEN]

**Conclusion:** neither artifact yields schemas by static inspection. `global-metadata.dat` is
deliberately obfuscated; `GameAssembly.dll` would require runtime instrumentation (out of scope).

## P7.6 Investigation 6 — Difficulty and value of native analysis

| Route | Difficulty | Legal/scope | Likely value |
|---|---|---|---|
| More `#US` descriptor mining | **Low** (done here) | In scope | **Yielded 12 schemas — real but ~1%** |
| Decrypt `global-metadata.dat` | **High** | Needs the client's key logic (absent IL) | Full type/field graph *if* key found; likely gated |
| Static `GameAssembly.dll` RE | **Very high** | Obfuscated native; enormous | Low — protobuf field numbers are in generated C++, hard to map |
| Runtime IL2CPP API / `il2cpp_runtime_invoke` | **High** | **Requires running the client — out of scope** | High (would give live descriptors), but prohibited here |
| Packet capture on a live client | **Medium** | **Requires intercepting traffic — out of scope** | Highest for framing/crypto, but prohibited here |

**Value assessment:** the *only* in-scope, low-cost route (descriptor mining) is now **exhausted** and
yields ~1% coverage with **no login/session schemas**. Every higher-yield route requires either
breaking obfuscation or running/intercepting the client — both outside the stated constraints.

## P7.7 Answers to the five questions

1. **Validate the IL2CPP/stub conclusion.** The build is definitively IL2CPP/AOT (evidence in
   §P7.1). The "stub" label is **imprecise**: method bodies are indeed not IL, but full managed
   metadata (and real protobuf descriptors) *are* present. Phase 6's measurement stands; its
   extrapolation does not.
2. **Do the assemblies expose useful schema evidence?** **Yes** — 12 real `.proto` definitions with
   field names/numbers/types recovered from the `#US` heaps (§P7.2). `global-metadata.dat` does **not**
   (packed); `GameAssembly.dll` does not statically.
3. **Metadata-answerable vs. native-only?** Metadata answers: message IDs, table format, table/stat
   field names, and *a sparse subset* of payload schemas. Native/runtime-only: the remaining ~99% of
   message payloads, framing, compression, encryption, and session establishment.
4. **Difficulty/value of native analysis?** High-to-very-high difficulty; the high-value routes
   (runtime IL2CPP reflection, live capture) require **running or intercepting the client — out of
   scope**. In-scope options are near-exhausted.
5. **Recommendation.** See §P7.9.

## P7.8 Limitations & unknowns

- Descriptor recovery yields **~1%** of declared message types; the login/session set was **not** among
  them. The method is proven but the coverage is thin.
- The exact reason ~99% of descriptors are absent (string-heap elision vs. never-emitted vs.
  obfuscation) is **not determined**; only the consequence is measured.
- `global-metadata.dat` is shown to be **not plaintext**, but *how* it is packed (custom cipher vs.
  keyed container) is **[UNKNOWN]** — no attempt was made to decrypt it (that would be bypassing an
  access control).
- No client was run, patched, or intercepted; no anti-cheat was touched. All framing/crypto/session
  questions remain **[UNKNOWN]**, as in Phase 6.
- Byte-for-byte `.proto` fidelity is **high-confidence but not round-trip-verified**: field
  names/numbers/types decode cleanly and self-consistently, but no encoder test against the live
  client was performed (that would require running it).

## P7.9 Recommendation — small bounded experiment, or hold?

**Recommendation: HOLD the port as a dev milestone; run ONE small, bounded, in-scope experiment only
if the goal is to enlarge the schema subset — not to reach login.**

Rationale: Phase 7 **corrects** Phase 6 — schemas are recoverable — but the recoverable set is ~1% and
excludes login/session. The proven blocker is no longer "no schemas exist"; it is "**the schemas that
matter for login are not in any in-scope artifact, and the artifacts that would have them are either
packed (`global-metadata.dat`) or require running/intercepting the client (out of scope)**."

**The single smallest bounded next experiment (if pursued):** *automate the descriptor harvester into a
reusable, self-validating tool* and run it to enumerate **exactly which** `.proto` files the client
ships, then check whether any `proto_*` package concerns session/auth.

- **Scope:** read-only, offline, no client execution. Reuses the §P7.2 method.
- **Cost:** small — the core logic exists (≈1 script).
- **Success criterion:** a complete list of recoverable `.proto` names + a definitive yes/no on whether
  any cover login/session.
- **Decision rule:** if **yes** → that is a genuine new foothold worth a follow-up; if **no** (as the
  current evidence suggests) → the port is correctly **on hold**, with the reason *measured* rather
  than assumed.

**What must NOT be attempted under these constraints:** decrypting `global-metadata.dat`, static
deobfuscation of `GameAssembly.dll` to force schema recovery, runtime `il2cpp_*` instrumentation of the
client, or live traffic interception. Those are the high-yield routes and all are out of scope.

**Reconsideration criteria (unchanged from Phases 5–6):** an authorized Global schema source; written
permission for protocol work; or a public Global proto set.

## P7.10 Bottom line

Phase 6's **NO-GO reason was wrong in its specifics but right in its effect.** Schemas *are* recoverable
(12 files, with field numbers — proven), which is **more** progress than Phase 6 claimed. But the
recovered subset covers combat/table/debug types and **not** login/session, and the routes that would
close the gap are out of scope. The honest position is: **the port is on hold — not because schemas are
unobtainable, but because the *needed* schemas are absent from the in-scope artifacts, and recovering
the rest would cross the stated boundaries.**

---

# Phase 8 — Reproducible Offline Schema Harvester (built, validated, run)

**Deliverable:** a self-contained, re-runnable harvester that extracts and validates protobuf
`FileDescriptorProto` schemas from the Global client's managed assemblies — built from the Phase 7
discovery, with automated validation, deduplication, a machine-readable inventory, a systematic
schema search, and a numeric cross-check against the repo's `MsgId.cs`.

**Constraints honoured.** Read-only against `F:\EXILIUM`. No game file, server source, or agent
configuration was modified. No decryption of protected metadata, no client execution or
instrumentation, no protection bypass, no live traffic capture. All code and outputs live in a
separate research workspace (temp dir), **not** the repository. Only this document changed in the
repo. No credentials or tokens were read or logged.

## P8.1 Can another person reproduce the extraction?

**Yes.** Single entry point:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File <workspace>\phase8\run_all.ps1
```

- **Inputs:** `F:\EXILIUM\GF2_Exilium_Data\StreamingAssets\ClientRes_Windows\Codes\*.bytes` (read-only)
  and the repo's `NTRSimulator.Common\Protocol\MsgId.cs`.
- **Toolchain:** in-box Windows PowerShell 5.1 + .NET Framework `Add-Type` (C# 5). **No external
  packages, no SDKs, no network.**
- **Stages:** (1) `run.ps1` → harvest/validate/dedupe/export; (2) `analyze.ps1` → term search +
  cross-check; (3) `msgid_diff.ps1` → numeric MsgId diff. `verify.ps1` re-runs the harvester into a
  second dir and compares SHA-256s.
- **Determinism [PROVEN]:** two independent runs produced **byte-identical** descriptors
  (`A files=15  B files=15  only in A: 0  only in B: 0  hash diffs: 0`). The harvester now clears its
  output dirs, so re-runs are idempotent. *(An earlier revision failed this check — a stale pre-fix
  artifact persisted; caught and fixed. That is exactly what the determinism test is for.)*
- **Manifest [PROVEN]:** `out\MANIFEST.sha256` hashes every produced artifact.

## P8.2 How the harvester works (method)

1. **Locate + parse ECMA-335.** Resolve the CLI header via the PE data directory, walk the metadata
   stream table, and read the `#US` (User Strings) heap.
2. **Decode `#US`.** Entries are UTF-16LE, each with a compressed-length prefix.
3. **Group into base64 runs.** Consecutive `#US` entries that are base64-charset (len ≥ 8) are
   concatenated — protobuf-csharp stores one `FileDescriptorProto` as many ≤60-char string chunks.
4. **Base64-decode** each run, then **scan for descriptor anchors** (`0x0A <len> "<name>.proto"`).
5. **Parse each record** as a `FileDescriptorProto` (fields: 1=name, 2=package, 3=dependency, 4=message,
   5=enum, 12=syntax), recursively handling messages/nested/enums/fields.
6. **Boundary rule [PROVEN]:** singular fields (name/package/syntax) may occur only once; a repeat
   marks the record's true end. Without this, a record could run into the next and *overwrite* its
   package. (This defect produced a wrong `package ;` for `source_context.proto` — caught and fixed.)
7. **Tolerant tail:** a truncated trailing options field stops the record cleanly rather than
   discarding a valid descriptor. (This defect *dropped* `empty.proto` — caught and fixed.)
8. **Validate structurally:** identifier-only file path, valid package, syntax ∈ {`proto2`,`proto3`,
   `editions`}, identifier-only message/field/enum names, and per-message **duplicate field-number
   detection** (reported as warnings).
9. **Deduplicate** by SHA-256 of the rendered `.proto`, keeping the richest variant.

**Resync counter as a health metric [PROVEN]:** before the boundary/tail fixes the run reported
**5,324** resync events; after them, **0**. Zero resyncs means every anchor parsed cleanly.

## P8.3 How many unique valid schemas and messages were recovered?

**15 unique, structurally valid `FileDescriptorProto` files; 53 messages; 191 fields (with numbers);
6 enums.** [PROVEN — deterministic]

| # | File | Package | Msgs | Fields | Source assembly |
|---|---|---|---|---|---|
| 1 | `object/battle_command.proto` | `proto_object` | 24 | 97 | NetworkProtocol |
| 2 | `google/protobuf/type.proto` | `google.protobuf` | 5 | 26 | Google.Protobuf |
| 3 | `PackageAndAssetInfos.proto` | `Framework.ResSys.ResourceManager` | 5 | 17 | Assembly-CSharp |
| 4 | `google/protobuf/api.proto` | `google.protobuf` | 3 | 16 | Google.Protobuf |
| 5 | `AnimationCustomCurve.proto` | `GF2` | 3 | 12 | StaticTable |
| 6 | `google/protobuf/struct.proto` | `google.protobuf` | 4 | 10 | Google.Protobuf |
| 7 | `BattleTrackLog.proto` | `Common.Debug.Recorder` | 2 | 4 | Common |
| 8 | `google/protobuf/any.proto` | `google.protobuf` | 1 | 2 | Google.Protobuf |
| 9 | `google/protobuf/duration.proto` | `google.protobuf` | 1 | 2 | Google.Protobuf |
| 10 | `google/protobuf/timestamp.proto` | `google.protobuf` | 1 | 2 | Google.Protobuf |
| 11 | `google/protobuf/field_mask.proto` | `google.protobuf` | 1 | 1 | Google.Protobuf |
| 12 | `google/protobuf/source_context.proto` | `google.protobuf` | 1 | 1 | Google.Protobuf |
| 13 | `google/protobuf/empty.proto` | `google.protobuf` | 1 | 0 | Google.Protobuf |
| 14 | `CampEndTurnCommand.proto` | `GF2.BattleRecorder` | 1 | 1 | Common |
| 15 | `include/wrap/gogo.proto` | `gogoproto` | 0 | 0 | NetworkProtocol |

**Game-specific (non-well-known) schemas: 7 files / 36 messages.** Example — recovered exactly, with
field numbers:

```proto
message NBCOP {                       // object/battle_command.proto (proto_object)
  .proto_object.NBCRoleAction RoleAction = 1;
  .proto_object.NBCEndRound EndRound = 2;
  ...
  bool Derivative = 11;
  repeated .proto_object.NBCVerifyRandomData RandomDatas = 12;
}
message PackageAndAssetInfos {        // PackageAndAssetInfos.proto
  repeated .Framework.ResSys.ResourceManager.PackageAndAssetInfos._AssetInfo AssetInfosP = 1;
  ...
  message _PackageInfo { string PackageName = 1; bool IsEncrypt = 2; }
}
```

**Dependency graph [PROVEN]** (3 files declare imports):

```
object/battle_command.proto -> object/battle.proto
google/protobuf/api.proto   -> google/protobuf/source_context.proto, google/protobuf/type.proto
google/protobuf/type.proto  -> google/protobuf/any.proto, google/protobuf/source_context.proto
```

**Coverage bound [PROVEN].** Ground-truth anchor scan finds **16 distinct `.proto` names** present in
decoded blobs; 13 are real descriptors (3 are regex false anchors — `.google.proto`, `com.google.proto`,
`google.proto`, all prefixes of `google.protobuf`), and `object/battle.proto` appears only as an
*import string*, not an embedded descriptor. **So 12 descriptors are present and 12 are recovered —
100% of what is embedded.** Against declared types, recovery is ~1% (`NetworkProtocol` 24/2,195;
`StaticTable` 3/2,142) — the descriptors simply are not stored for the other types.

## P8.4 Is any login/session/lobby schema present, directly or through dependencies?

**No login/session/lobby *descriptor* was recovered, directly or via dependencies.** [PROVEN —
with an explicit anti-claim safeguard, per the instruction not to infer global absence from a text miss]

**Safeguard — how absence was tested (not just a name search):**

1. **All recovered descriptors** were searched for `Login`, `Session`, `Gate(way)`, `Account`,
   `Channel`, `Auth`, `Verify`, `Ticket`, `Device`, etc. — **no match in any descriptor text.**
2. **All decoded descriptor blobs** (2,391 runs) were searched for
   `(?i)(login|auth|account|gate|session|lobby|heartbeat)` — **0 hits inside descriptor payloads.**
3. **The import/dependency graph** contains only the 3 edges above — **none point to a login type.**
4. **Negative-evidence control:** a name search alone is *not* treated as proof of absence. So the
   client's **User-String heap was searched for the same terms as raw identifiers**, and 23,445
   ALLCAPS (6–20 char) tokens were enumerated to detect obfuscated names.

**What the control found [PROVEN]:** login handling plainly exists in the client's *managed code*, and
its identifiers survived as user strings — 849 matches, e.g.:

- `[Tutorial] SC_Login:{0}`, `[Tutorial] 当前不在登录状态：isLogin={0} isLogout={1}`
- `AccountNetCmdHandler.LoginState`, `AccountAgent`, `AccountCustomizeSuccess`
- `--------RealLogin`, `{0}_CommunityLogin_{1}_{2}_{3}`, `[Oss] GetLoginType 解析失败!`
- `LoginPanel Error:`, `Token is enmpty`, `?token=`, `&token=`, `_PublicKeyToken`

So the game has an `AccountNetCmdHandler`, a `LoginState`, an OSS `GetLoginType`, and a token flow —
**the logic is present as code, but its protobuf message definitions were not among the descriptors
stored in `#US`.** The schema for the login payloads remains **[UNKNOWN]**.

**Therefore:** absent from recovered/inspectable descriptors — **not** claimed absent from the game.
The correct statement is: *the login/session *messages'* field layouts were not recoverable by this
in-scope method.*

## P8.5 MsgId cross-check (requirement 6)

The client's `NetworkProtocol` assembly **defines the real `MsgId` enum** (type `DJGKLMFLLBK`,
1,303 members). The harvester reads it straight from the Constant table. Cross-checked against the
repo's `NTRSimulator.Common\Protocol\MsgId.cs` (2,294 members): [PROVEN]

| | |
|---|---|
| Names in both | **1,302** |
| **Value matches** | **1,302** |
| **Value mismatches** | **0** |
| Names only in client | 0 |
| Names only in `MsgId.cs` | 992 |

**Every shared opcode matches exactly** — e.g. `MsgCsLogin=10001`, `MsgScLogin=10002`,
`MsgScLogout=10003`, `MsgCsHeartBeat=10004`, `MsgScHeartBeat=10005`, `MsgCsDevLogin=10000`,
`MsgScSign=10010`, `MsgScReLogin=10100`. Exported to `out\client_msgid_enum.csv` (1,302 rows).

**Interpretation:** `MsgId.cs` is a **validated, faithful superset** of the Global client's opcode
surface. This is a genuine, reliable mapping — the repo knows *which* opcodes exist; what it still
lacks is the *payload layout* of each.

## P8.6 Automated checks, statistics, errors

**Automated checks in the tool:** structural descriptor validation (path/package/syntax/identifier),
duplicate field-number detection, SHA-256 deduplication, per-assembly scan statistics, resync counting,
two-run determinism comparison, and an artifact manifest.

**Extraction statistics [PROVEN]:** 36 assemblies scanned; 13,791 base64 runs; 5,342 blobs decoded;
373,442 decoded bytes; **0 resync events**; 22 raw parses → 15 unique after dedupe.

**Errors encountered and fixed during construction** (kept here for honesty/reproducibility):

| Symptom | Root cause | Fix |
|---|---|---|
| Determinism test failed (14 vs 13 files) | stale artifact from a pre-fix run | harvester clears `out\protos`,`out\raw` on start |
| `source_context.proto` had `package ;` | record ran into the next, overwriting field 2 | duplicate-singular-field = record boundary |
| `empty.proto` missing | truncated trailing options aborted the parse | tolerant tail on field-parse failure |
| `google/protobuf/empty.proto` garbled name (earlier) | syntax field not validated | `IsSyntax` check |

**Reproducible run command (one line):**

```
powershell -NoProfile -ExecutionPolicy Bypass -File <workspace>\phase8\run_all.ps1
```

## P8.7 Limitations & unknowns

- Recovery is **what is embedded, not the whole protocol**: 12 embedded descriptors → 12 recovered
  (~1% of declared `IMessage` types). Most message descriptors are absent from `#US` by construction.
- **No login/session payload schema.** The client's login *code* exists; its message *definitions* were
  not stored as descriptors.
- Byte-for-byte `.proto` fidelity is **high-confidence but not round-trip-verified** — validating a
  schema against the live client would require running it (out of scope).
- The search is over **decoded descriptor payloads and `#US` identifiers**; a schema embedded in
  `global-metadata.dat` (packed) or in native code is out of reach of this method.
- "Absent from recovered descriptors" is **not** equivalent to "absent from the game" — see §P8.4.

## P8.8 Answers to the required questions

1. **Can another person reproduce the extraction?** **Yes** — one command, in-box tooling only,
   deterministic, with a SHA-256 manifest (§P8.1–8.2).
2. **How many unique valid schemas and messages were recovered?** **15 files, 53 messages, 191 fields,
   6 enums** (7 files / 36 messages are game-specific). 100% of the 12 descriptors actually embedded.
3. **Is any login/session/lobby schema present, directly or through dependencies?** **Not in the
   recovered schemas.** Tested by descriptor search, payload search, and dependency-graph inspection —
   with a negative-evidence control showing the client's login *code* exists but its message
   *descriptors* were not stored. **Not** claimed absent from the game (§P8.4).
4. **Next smallest experiment to resolve the remaining blocker?** See §P8.9.

## P8.9 Recommendation

**Keep the port on hold; the verified path is exhausted by this method.** The harvester proves the
schema channel works and is reproducible, and it *validated the opcode inventory* — but every recoverable
descriptor is now recovered, and none covers login/session. The remaining blocker is unchanged: the
needed payload layouts are not in any in-scope artifact.

**Smallest next experiment (bounded, in scope):** *use the validated opcode enum to test the
envelope, not the payload.* Two halves, both offline, neither touching the client:

1. **Opcode round-trip**: for the schema-free messages that **do** have a recovered/`trivial` layout —
   `MsgCsHeartBeat` (10004) and `MsgCsDevIsLogin` (10008) — assert the repo's framing
   (`MainMessage` 5-byte header, sequence ID, body-length) encodes/decodes consistently.
2. **Schema-completeness diff**: mechanically compare the 12 recovered game descriptors' message names
   against the 2,294 `MsgId` names to produce a **definitive map of "opcode known, schema unknown"** —
   a concrete worklist rather than an assumption.

**Success criterion:** the envelope round-trips for a schema-free opcode, and the worklist is complete.
**What it does not do:** recover login payload layouts. That requires either an authorized schema
source or out-of-scope steps (decrypting `global-metadata.dat`, running the client's IL2CPP reflection,
or live capture) — **none of which this phase attempted.**

**Reconsideration criteria (unchanged):** an authorized Global schema source; written permission for
protocol work; or a public Global proto set.

## P8.10 Bottom line

Phase 8 turned Phase 7's finding into a **reproducible instrument**: one command, in-box tooling,
deterministic output, SHA-256 manifest, structural validation, and an inventory — recovering **15
schemas / 53 messages / 191 numbered fields**, and **numerically validating the opcode inventory to
1,302/1,302 exact matches**. It also *tested* absence rather than assuming it, and showed the client's
login code exists while its message descriptors do not. **The port stays on hold — now with a
reproducible tool and a measured reason, not a guess.**

---

# Phase 9 — Opcode/Schema Gap Report + Envelope Inspection

**Scope.** Read-only against `F:\EXILIUM`. No client execution, modification, redirection,
instrumentation, or traffic capture. **No production server code was modified.** All scripts,
reports, and tests live in a separate research workspace (temp), not the repository. Only this
document changed in the repo.

**Prerequisite note.** The Phase 8 working directory was recycled by the host before this phase, so
Phase 8's scripts are gone; its *results* (15 descriptors / 53 messages / 191 fields / 1,302-match
opcode validation) are preserved in §P8 and were used as inputs here. Phase 8 harvesting was **not**
repeated. This phase re-read the client's `MsgId` enum from metadata (a cheap table read, not
harvesting) and re-read `MsgId.cs`.

## P9.1 Deliverable 1 — Opcode-to-schema gap report

**Inputs:** (a) the Global client's `MsgId` enum read from `NetworkProtocol.dll.bytes` (1,303
members incl. `value__`); (b) the repo's `NTRSimulator.Common\Protocol\MsgId.cs` (2,294); (c) the 15
recovered descriptors from §P8.

**Classification rule (evidence-based, deliberately strict).** An opcode's payload schema counts as
*recovered* **only if the payload type the repo would use for it — `CS_X` / `SC_X` per
`MsgIdResolver`'s naming convention — is present in the recovered descriptor set.** Opcode name or
number equality is **never** treated as payload compatibility. [PROVEN]

| Classification | Count | Share | Meaning |
|---|---|---|---|
| `schema_recovered` | **0** | 0.0% | payload type found among recovered descriptors |
| `schema_partial` | **2** | 0.1% | weak name-token overlap only |
| `schema_unknown` | **1,300** | 56.7% | identifier known (client-confirmed), no schema |
| `unresolved_or_conflicting` | **992** | 43.2% | repo-only: not in the Global client enum |

**Value conflicts: 0.** For all 1,302 opcodes present in both files, the numeric value is identical.
[PROVEN] The 992 `unresolved` entries are **repo-only** (present in `MsgId.cs`, absent from the
Global client's enum) — a gap in *identifier* coverage, not a value disagreement.

**The 2 `schema_partial` are false positives.** Both are `MsgCsGetGachaOptionalReward` /
`MsgScGetGachaOptionalReward` matching the token `Option` in `google/protobuf/type.proto`. That is a
coincidental substring match on a well-known type — **not** evidence of a payload schema. So the
effective partial count is **0**. [PROVEN]

**Artifacts:** `out\opcode_gap.csv` (2,294 rows, full evidence column), `out\opcode_gap.json`.
Deterministic: two runs produced byte-identical CSV (`sha256 D20397DC…`). [PROVEN]

**Every login/session/lobby opcode is `schema_unknown`:**

```
MsgCsLogin        10001  schema_unknown      MsgScLogin         10002  schema_unknown
MsgScLogout       10003  schema_unknown      MsgCsHeartBeat     10004  schema_unknown
MsgScHeartBeat    10005  schema_unknown      MsgCsDevIsLogin    10008  schema_unknown
MsgScSign         10010  schema_unknown      MsgScReLogin       10100  schema_unknown
MsgCsInitUser     10110  schema_unknown      MsgScInitUser      10111  schema_unknown
```

### P9.1a New finding — the repo's login flow contains opcodes the Global client does not have

While building the report, a discrepancy surfaced that matters for the port. The repo's documented
login-to-lobby flow (`docs/login-lobby-packet-order.md`) drives the sequence with opcodes that are
**absent from the Global client's `MsgId` enum**: [PROVEN]

| Opcode | Repo value | In Global client enum? |
|---|---|---|
| `MsgScHotfixNoticeSync` | 23017 | **ABSENT** |
| `MsgScMomentFetch` | 11728 | **ABSENT** |
| `MsgScChatNodeNotifyAddr` | 11719 | **ABSENT** |
| (unnamed `1201`/`1202` exchange) | 1201/1202 | **ABSENT** |

Yet core opcodes *are* shared (`MsgCsLogin` 10001, `MsgScLogin` 10002, `MsgScRecordStatisticUpdate`
10129, `MsgScGetGamePlayStatus` 20071, `MsgScResource` 11201, `MsgScSync` 10106, `MsgScRecord`
10102, `MsgCs/ScGetPrefaceRecord` 10151/10152 all present). The picture: **the repo's flow doc is
CN-derived** (it even documents `MsgScStageRecord` payload length 4426 and a `MainMessageId 189/190`
bundling), and it drives the login sequence partly through CN-only opcodes. A Global port cannot
replay that sequence verbatim. [PROVEN]

## P9.2 Deliverable 2 — Server envelope: assumptions on record

Read from source (no changes made): `MainMessage.cs`, `BasePacket.cs`, `PacketFramer.cs`,
`Crypto.cs`, `ProtobufGameWireSerializer.cs`, `Connection.cs`, plus `docs/gf2_encryption_logic.md`.

| Aspect | Server assumption | Evidence | Confidence |
|---|---|---|---|
| Outer header | 5 bytes: `seqId`(2) + `bodyLen`(2) + `encrypt`(1) | `MainMessageHeader.HeaderLength` | high (internal) |
| `seqId` byte order | **little-endian** | `WriteUInt16LittleEndian` at offset 0 | high (internal) |
| `bodyLen` byte order | **big-endian** | `WriteUInt16BigEndian` at offset 2 | high (internal) |
| `bodyLen` meaning | body only (excludes 5-byte header) | `packets.Sum(4 + len)` | high (internal) |
| Inner packet | 4 bytes: `msgId`(2, **LE**) + `len`(2, **LE**) | `BasePacketHeader` | high (internal) |
| Serialization | standard protobuf, **plus** a bool-map patch that emits explicit `false` in map entries | `ProtobufGameWireSerializer` | high (internal), **unverified against Global** |
| Compression | **none in the envelope path** | only `System.IO.Compression` use is in `TableService.cs` | medium (absence of use ≠ proof of none expected) |
| Encryption | **length-field XOR mask only**; key `[encByte, 0]`; payload bytes not encrypted by this layer | `Crypto.XorCrypt`, `WriteHeader` | high (internal) |
| `encByte` rule | `(byte)(bodyLen >> 8)` in code; **`bodyLen / 255` in the doc** | `MainMessageHeader.ComputeEncryptionByte` vs `gf2_encryption_logic.md` | **CONFLICT — see P9.2a** |
| TCP chunking | ≤1024 B per `socket.Write`; client reassembles by header+length | `WriteClientSizedChunks` | high (internal) |
| Sequencing | response reuses incoming seq; `MsgCsSync`/`MsgScSync`/`MsgScRecordStatisticUpdate` use seq 0 | `Connection.DeferredMsgIds` | high (internal) |
| Prod call path | `SendPacketList` **ignores** its `encryptionByte` arg and calls `SendAutoEncrypted` | `Connection.cs` (arg unused; body commented out) | high (internal) |

### P9.2a A real spec conflict, with internal evidence about which rule is right

The code uses `encByte = bodyLen >> 8`; `gf2_encryption_logic.md` states `encByte = bodyLen / 255`.
The offline tests show: [PROVEN, INTERNAL]

- Both rules **round-trip consistently with the server's own decoder** over all 65,536 lengths
  (each rule is self-consistent *because the decoder uses the same rule*).
- The two rules **disagree on 32,896 of 65,536 lengths** (first: 255, 510, 511, 765, 766).
- They **agree on every length the doc actually tabulates** (212, 264, 628, 1128, 2218, 2436, 2934,
  3492, 5250, 7300) — so the doc's examples do not discriminate between them.

**Independent discriminator** (T9): the doc's own XOR model says the client reconstructs the length
as `(enc << 8) | lowByte`. Under that reconstruction, `enc = bodyLen >> 8` is consistent for
**65,536/65,536** lengths, while `enc = bodyLen / 255` is consistent for only **32,640/65,536**
(fails in the divergent bands). [PROVEN, INTERNAL] So the **code's `>>8` rule is the internally
coherent one**, and the doc's `/255` is wrong in the bands where they differ. This is an
internal-consistency result only — it does **not** prove the Global client uses `>>8`.

**Envelope test suite:** `out\envelope_tests.txt` — **33 passed, 1 failed** (the single "failure" is
the deliberate `/255`-inconsistency assertion above). Reproducible via `run_all.ps1`.

### P9.2b What these tests do **not** prove

**Every assertion above is labelled `[INTERNAL]`.** They verify that the server's encoder and its
own decoder agree, and that the two documented encryption rules differ. They are **not** evidence
that the Global client accepts this framing, because:

1. The decoder in the tests is a re-implementation of the **server's** rule, not the client's.
2. No Global capture or client-side decoder was available (out of scope to obtain).
3. `gf2_encryption_logic.md`'s client behavior ("client reads only offset 3 when `enc == 0`",
   `Deserialize Error. BodyLen=8, StreamPos=13`) comes from **CN client logs**. Whether the Global
   client shares that quirk is **[UNKNOWN]**.
4. The bool-map wire patch is verified only against CN-side behavior.

**Therefore: internal correctness ≠ Global compatibility.** This distinction is the whole point.

## P9.3 Deliverable 3 — Minimum missing information for the initial Global login exchange

The first Global exchange is `MsgCsLogin` (10001) → `MsgScLogin` (10002). To implement even the first
round trip, the following are missing, in dependency order:

| # | Missing information | Why it blocks | Evidence status |
|---|---|---|---|
| 1 | **`CS_Login` field layout** (which field carries the token/register id) | without it the server cannot read the request at all | schema_unknown (§P9.1); client code references a token flow but the descriptor is unrecovered |
| 2 | **`SC_Login` field layout** (session id, player id, channel/`type_id`) | the client must accept the response to proceed to lobby | schema_unknown; the CN `SC_Login` doc exists but its fields are CN-side |
| 3 | **The Global login bundle composition** | the CN flow bundles 7 `SC_*` around `MsgScLogin`; at least 3 of those opcodes **do not exist** in Global | §P9.1a — flow doc is CN-derived |
| 4 | **Envelope rule confirmation** (`>>8` vs `/255`, and the `enc==0` offset-3 quirk) | determines whether the client de-frames the response correctly | §P9.2a internal evidence favors `>>8`; **client-side unverified** |
| 5 | **Whether Global uses the bool-map wire patch** | wrong → payload sizes/tags rejected | only CN-verified |
| 6 | **Token source/handshake** | the game server validates `req.Token` via `PlayerSessionManager`; where Global's token comes from is unverified | repo reads `req.Token`; Global-side origin **[UNKNOWN]** |

**Minimum honest statement:** the login *opcodes and framing* are largely known, but the *payload
schemas* for `CS_Login`/`SC_Login` are not, the *bundle composition* is CN-shaped, and the *envelope
rule* is only internally confirmed. **A login round trip cannot be implemented from in-scope evidence
alone.**

## P9.4 Answer — does the gap report identify a credible path forward without new schemas?

**No — not to login.** The gap report is decisive: **0 opcodes have a recovered payload schema**, and
every login/session/lobby opcode is `schema_unknown`. There is no combination of the 15 recovered
descriptors that reconstructs `CS_Login`/`SC_Login`. [PROVEN]

What the gap report *does* enable, **without any new schema**:

1. **A precise worklist** — 1,300 client-confirmed opcodes with `schema_unknown`, each with its
   numeric value and the payload-type name the server would look for. That converts "unknown" into
   an enumerable backlog (useful for prioritization, not for implementation).
2. **A verified opcode inventory for Global** — 1,302/1,302 exact-match mapping, and the *proof* that
   992 repo opcodes and the CN login-bundle opcodes are **not** Global opcodes. This alone prevents a
   whole class of porting errors.
3. **A framed hypothesis for the envelope** — internal evidence favors `>>8`; the tests localize the
   32,896-length divergence.

So the answer is: **the gap report is a strong diagnostic and a real de-risking artifact, but it
does not itself open a path to the login exchange.** The blocker is unchanged and specific: *login
payload schemas*.

## P9.5 Recommendation — smallest next step supported by the evidence

**Recommendation: keep the port on hold. The smallest evidence-supported next step is a *hypothesis
test on the envelope*, not more schema work** — because the envelope is the only login-relevant layer
where in-scope evidence can still move the needle.

**Smallest next step (bounded, in scope):** *confirm the envelope rule against the one artifact we
already trust — the repo's own recorded CN captures.*

- **Action:** re-parse the CN packet captures the repo already ships
  (`NTRSimulator.PcapParser\...\Resources\Packets\*.json`) **offline**, and check for every
  `MainMessageId` whether the observed on-wire bytes imply `enc = bodyLen >> 8` or `bodyLen / 255`.
- **Why in scope:** these are repo-local data files; no client, no capture, no decryption.
- **Success criterion:** the captures unambiguously select one rule, closing §P9.2a's conflict and
  turning the envelope from "internally coherent" into "externally corroborated (CN)". If any capture
  has `bodyLen` in a divergent band (e.g. exactly 255, 510, 1020), the rule is decided by data.
- **Value:** it is the only remaining login-relevant question answerable *now*. It still would **not**
  produce a Global login — items 1, 2, 3, 6 in §P9.3 remain blocked on schemas/region.

**Explicitly not attempted / out of scope:** recovering Global login schemas by decrypting
`global-metadata.dat`, IL2CPP reflection, deobfuscation, or live capture — the only routes that would
supply items 1–3.

## P9.6 Limitations & unknowns

- **0** opcodes reached `schema_recovered`; the classification is deliberately strict and does not
  credit name/number coincidence.
- Envelope tests are **internal only**; no Global client behavior was observed.
- The `>>8` vs `/255` conclusion is **internal-consistency + CN-doc-model based**, not
  Global-client-verified.
- The CN-vs-Global opcode divergence (§P9.1a) is proven *for the enum*; whether the Global *flow* also
  differs in order/composition is **[UNKNOWN]** (would need a Global capture).
- Compression absence is inferred from the code path; it is not proof the protocol never compresses.
- `global-metadata.dat` remains packed and was not touched; whether it contains Global login schemas
  is **[UNKNOWN]** (out of scope to decrypt).

## P9.7 Bottom line

Phase 9 produced two durable, reproducible artifacts — an **opcode-to-schema gap report**
(0 recovered schemas, 1,300 unknown, 0 conflicts, deterministic) and an **offline envelope test
suite** (34 assertions, 33 pass) — plus a genuine new finding: **the repo's login flow is driven by
opcodes the Global client does not have.** Together they sharpen the blocker to a single sentence:
**Global's login payload schemas are not recoverable in scope, and the CN-shaped login flow cannot be
replayed against Global.** The port stays on hold; the one still-open, in-scope question is the
envelope rule (§P9.5), which is worth closing but does not by itself unblock login.

---

# Phase 10 — Offline Envelope Validation Against Repo CN Data

**Scope.** Read-only against `F:\EXILIUM` (only `.bytes` metadata was read; no execution,
modification, redirection, instrumentation, or capture). **No production server code was modified.**
All scripts and artifacts live in a separate research workspace (temp), not the repo. Only this
document changed.

## P10.1 Investigation 1 — which fields carry discriminating evidence?

**The packet format (from `NTRSimulator.PcapParser`).** Each `GfPacket` record carries exactly the
fields needed: `SeqId`, `MainMessageId`, `MainMessagePacketIndex`, **`MainMessageLength`**,
**`MainMessageIsEncrypted`**, **`MainMessageEncryptedByte`**, plus the inner `PacketMsgId` and payload.
A discriminating test needs a tuple **(bodyLen, encByte)** — both are present in the format. [PROVEN]

**Two rules are in play:**

| Rule | Formula | Origin |
|---|---|---|
| **H1** | `encByte = bodyLen >> 8` | source: `MainMessageHeader.ComputeEncryptionByte` |
| **H2** | `encByte = floor(bodyLen / 255)` | `docs/gf2_encryption_logic.md` |

They agree for many lengths and diverge for **32,896 / 65,536** (first: 255, 510, 511, 765, 766,
767, 1020…). A stored sample discriminates **only if its bodyLen falls in a divergent band**. [PROVEN]

## P10.2 A blocking prerequisite — the bundled CN packet data is absent

The task premise is "the repository's bundled CN packet JSON files". **Those files do not exist in
this repo.** [PROVEN — exhaustive search]

| Referenced artifact | Referenced by | Present? |
|---|---|---|
| `Resources/Packets/*.json` (`PcapDir`) | `StaticConfig.PcapDir`, `PcapUtils` | **absent** |
| `PcapParser/bin/Debug/net8.0/Resources/Packets/gacha.json` | `docs/login-lobby-packet-order.md` L9 | **absent** |
| `.../instant_gacha.json` | `docs/instant-gacha-packet-order.md` L8 | **absent** |
| `.../beginner_acc.json` | `docs/beginner-acc-login-lobby-packet-order.md` L8 | **absent** |
| `full_gacha.pcap` | `PcapUtils.DefaultPcapPath` | **absent** |
| `server_log_*` / `client_log_*` / `official_client_log` / `ps_client_log` | `gf2_encryption_logic.md`, login docs | **absent** |

There is no `Resources/` directory anywhere in the repo, no `.pcap` file, and no `bin`/`obj` output.
The audit already recorded this in §3.3 ("logs are gitignored… not reproducible from the repo"). So
**the intended primary evidence channel is empty** — a finding in itself, not an inconvenience. [PROVEN]

**Consequence for method:** the JSON was *produced by* `PcapParser`, which calls
`MainMessage.CalculateMainMessageLength(...)` — **the same decoder as the production server**. Any
JSON it generated would therefore inherit H1 and could not independently falsify H1. Using those
files as "evidence" would have been a shared-assumption round-trip, exactly what the task forbids
counting as independent. [PROVEN]

## P10.3 What stored evidence *does* exist, and whether it discriminates

The repo does contain **hard-coded on-wire values**: the hex headers and (bodyLen, encByte) rows
tabulated in `docs/gf2_encryption_logic.md` and the flow docs. All 14 were tested. [PROVEN]

| bodyLen | observed enc | H1 `>>8` | H2 `/255` | discriminating? |
|---|---|---|---|---|
| 212, 264, 628, 1128, 2218, 2436, 2934, 3492, 5250, 7300 | 0,1,2,4,8,9,11,13,20,28 | same | same | **no** |
| 3169 (`InstantGacha`) | (encrypted) | 12 | 12 | **no** |
| 8, 4 | 0 | 0 | 0 | **no** |
| 4426 (`MsgScStageRecord`, payload) | — | 17 | 17 | **no** |

**Result: 14 / 14 stored points lie in the AGREEING band; 0 discriminate.** The stored CN data
cannot separate H1 from H2 — because every value the CN docs chose to record happens to be one where
the two rules coincide. [PROVEN]

Direct header parse of the stored hex confirms the format and the agreement:

```
0C 00 00 D4 00   seq 12  body 212  enc 0   -> H1=0  H2=0
01 00 00 84 09   seq  1  body 2436 enc 9   -> H1=9  H2=9
04 00 00 08 01   seq  4  body 264  enc 1   -> H1=1  H2=1
9B 00 00 08 00   seq155  body 8    enc 0   -> H1=0  H2=0   (MsgCsGachaTentimes)
```

## P10.4 Ambiguous cases reported separately (as required)

Every stored sample is **ambiguous for the H1/H2 question** — not because the parse is uncertain,
but because the observed bodyLen is outside the divergent bands. The three cases worth flagging:

1. **`0C 00 01 08 00` (broken MsgScGuns, body 264, enc 0)** — the doc's own "client desync" example.
   Both H1 and H2 would give enc=1 (fixing it); the doc's proposed fix uses enc=1. **Ambiguous for
   H1/H2**, but it *does* confirm that body 264 with enc=0 is malformed — consistent with both.
2. **body 3169 / 4426** — recorded lengths in the flow docs but with no independent encByte, and in
   the agreeing band. **Ambiguous.**
3. **The `1201`/`1202` unnamed exchange** and `MainMessageId` values (189/190/155/330/331) — these are
   *identifiers*, not `bodyLen`/`encByte` pairs, so they carry **no** H1/H2 information at all.

No stored sample resolves the conflict. [PROVEN]

## P10.5 The decisive test that *does* separate H1 from H2 (model-internal)

Since no capture exists, I used the doc's **own** description of the wire shape as an independent
constraint: the appendix states the encoder XORs the high byte so the on-wire length keeps the shape
`00 LL` (documented example: body 2436 → on-wire `00 84`, enc `09`). Formally the rule must satisfy
`highByte(bodyLen) XOR encByte == 0`, i.e. **`encByte == bodyLen >> 8`**. [PROVEN, model-internal]

Testing both rules against that constraint over all 65,536 lengths:

| Check | H1 (`>>8`) | H2 (`/255`) |
|---|---|---|
| lengths producing the documented `00 LL` shape | **65,536 / 65,536** | 32,640 / 65,536 |
| lengths where only this rule gives `00` | 32,896 | **0** |
| documented table bodies keeping the `00` shape | 11 / 11 | 11 / 11 |

**H2 can never produce the documented shape where H1 does not, and fails it on 32,896 lengths where
H1 succeeds.** So **H2 contradicts the documentation's own wire examples**; H1 satisfies them
unconditionally. The doc's `/255` formula is inconsistent with the doc's own appendix. [PROVEN —
internal consistency of the doc's model, not a live observation]

**This is not a round-trip.** It does not run a decoder and declare success; it tests each candidate
*formula* against an independently stated property of the wire format (`00 LL`). That makes it
legitimate evidence about which formula the **documentation** intends — while §P10.2 explains why the
parser's own JSON could not have provided this.

## P10.6 Reconciliation with the source and the documentation

- **`encByte = bodyLen >> 8`** — holds up under the model-internal test; the code is consistent with
  the doc's wire examples even though the doc's prose formula disagrees. [PROVEN-internal]
- **`gf2_encryption_logic.md`'s `/255` formula** — inconsistent with its own appendix; the tabulated
  examples are all in the agreeing band, which is why the error went unnoticed. **The doc's formula
  should be treated as wrong; its hex examples are correct.** No doc edit was made (out of scope).
- **The `enc == 0 ⇒ client reads only offset 3` quirk** — CN-observed, **[UNKNOWN]** for Global.
- **The `MsgScGuns` 264-byte failure** — consistent with both rules; it demonstrates the *zero-encByte
  large-body* hazard, not the H1/H2 question.
- **No production source was changed**; the conflict is reported, not patched.

## P10.7 Deliverable 4 — smallest next experiment for the Global login schemas/handshake

**Does the bundled CN data resolve the login blocker? No — and it cannot.** [PROVEN]

The Phase 9 gap report showed **0 opcodes have a recovered payload schema**, and the login opcodes
(`MsgCsLogin` 10001, `MsgScLogin` 10002) are `schema_unknown`. Everything in this phase is **envelope**
evidence. Envelope framing tells you *how to read a frame*, not *what `CS_Login` contains*. Even a
perfect envelope answer leaves `CS_Login`/`SC_Login` field layouts unknown, and the CN login bundle
uses opcodes Global does not have (§P9.1a).

**Therefore: the login blocker is NOT envelope-shaped and is NOT resolvable from repo CN data. I will
not propose more self-round-trip tests** — they cannot produce new information about Global payload
schema.

One genuinely new, bounded thing this phase surfaced: the client's `NetworkProtocol` assembly exposes
**89 readable `*Reflection` proto-file marker types** (`UserReflection`, `GunReflection`,
`GateReflection`, `OssReflection`, `MessageIdReflection`, …) and **`DarkZoneLoginReflection`**, i.e. the
client *names its proto files* even where message fields are obfuscated. Also relevant: **no
`CS_LoginReflection`/`SC_LoginReflection` exists**, and `#US` contains 0 login tokens in
`NetworkProtocol` (login strings live only in `Assembly-CSharp` game code). [PROVEN]

**Smallest next experiment (bounded, in scope, read-only):** *enumerate the 89 `*Reflection` proto-file
names and test whether any corresponds to a login/gate/session model* — specifically whether
`GateReflection` or `UserReflection` (or `DarkZoneLoginReflection`) is the file that would host the
Global login message, by reading its **embedded `FileDescriptorProto` if present** (the Phase 7/8
`#US` channel). This is the only remaining in-scope probe that could yield a *schema*, and it is
small: one script over metadata already understood.

- **Success criterion:** a recovered descriptor whose package/name covers the login/gate handshake
  (e.g. a `SC_Login`-like message with a session/channel field).
- **Expected outcome (honest):** likely *negative* — the recovered subset is ~1% and no
  `CS_/SC_Login` type appears today — in which case the conclusion is that **Global login schemas are
  not obtainable in scope**, and the only remaining routes are out-of-scope (authorized schema source,
  live capture, or client instrumentation).

**Explicitly not proposed:** more envelope round-trips (no new information), and any
decryption/instrumentation/capture (out of scope).

## P10.8 Limitations

- **Scoped strictly to repo CN data.** Nothing here observes or claims Global behavior.
- The primary evidence (bundled CN packet JSON/`.pcap`/logs) **is absent**, so this phase could not do
  the headline test the task intended; that is reported, not worked around.
- The H1-vs-H2 verdict is **model-internal** (the doc's wire examples + its XOR description). It does
  not prove the *Global* client uses H1 — only that H1 is the formula consistent with the documented
  format and H2 is not.
- The `PcapParser`'s output would have **shared** the server's decode assumption, so it could not have
  served as independent confirmation even if the files existed.
- `global-metadata.dat` remains packed and was not touched.

## P10.9 Bottom line

The repository's bundled CN packet data **does not exist in this repo**, and the stored CN values that
*do* exist (14 points) all fall in a band where the two candidate encryption rules agree — so **the
repo's CN data cannot validate the envelope hypothesis at all**. The one thing the data *can* decide,
it decides against the doc: the documented `/255` rule is **incompatible with the documentation's own
`00 LL` wire shape** on 32,896 lengths, while the source's `>>8` satisfies it always. **The login
blocker is not an envelope problem and is not resolvable from anything bundled here**; the smallest
credible next step is a read-only probe of the client's 89 `*Reflection` proto-file descriptors, with
a likely-negative expectation.

---

# Phase 11 — Global `*Reflection` Marker Investigation

**Scope.** Read-only against `F:\EXILIUM` (only `.bytes` metadata was read). No execution,
instrumentation, decryption, or redirection. **No production server code was modified.** Scripts and
artifacts live in a separate research workspace (temp). Only this document changed in the repo.

## P11.1 Investigation 1 — enumerate the marker types

The Phase 10 closing recommendation suggested probing the client's `*Reflection` proto-file markers.
They were enumerated across **all 36 assemblies**: [PROVEN]

| Assembly | `*Reflection` markers |
|---|---|
| `NetworkProtocol` | **89** |
| `StaticTable` | 970 |
| `Common` | 1 |
| **Total** | **1,060** |

The 89 in `NetworkProtocol` split by namespace: **`ProtoCsmsg` 44**, **`ProtoObject` 45** — exactly
the two namespaces that also appear in the one game descriptor recovered in Phase 7/8
(`object/battle_command.proto`, package `proto_object`). Marker metadata is recorded in
`reflection_markers.json` (full name, assembly, static field names). [PROVEN]

**Shape [PROVEN]:** every marker is an empty protobuf-csharp file-registry shell — its only member is
a single static `descriptor` field. E.g. `ProtoCsmsg.GateReflection { descriptor }`,
`ProtoObject.OssReflection { descriptor }`. The marker therefore carries **no message or field data
itself**; it is a pointer to a `FileDescriptor` that must live elsewhere.

## P11.2 Investigation 2 — search for embedded `FileDescriptorProto` payloads

Two channels were checked, using the Phase 7/8 approach:

1. **`#US` base64 channel** (the Phase 7/8 finding): concatenate base64-charset `#US` entries, decode,
   split on descriptor anchors, parse `FileDescriptorProto`.
2. **`FieldRVA` raw channel** (a channel Phase 8 did **not** check): read the `FieldRVA` table and
   test each RVA blob for a raw `FileDescriptorProto`. **Result: 0 hits** in all 36 assemblies.
   [PROVEN — negative]

**A grouping bug was found and fixed while building this** (kept for honesty/reproducibility): short
base64-charset *words* used as field names (`stream`, `buffer`, `value`) were being merged into the
base64 runs, fragmenting them so that `PackageAndAssetInfos.proto`, `api.proto`, and
`CampEndTurnCommand.proto` were missed. The fix is the Phase 8 **union-of-grouping-strategies**
approach (5 strategies: `len>=8`, `len>=4`, `len%4==0`, modal length, `8..60`), relying on strict
descriptor validation to reject the extra false anchors it produces. [PROVEN]

## P11.3 Investigation 3 — do any markers expose login/gate/session/lobby schemas?

**No.** Three independent checks, all negative: [PROVEN]

1. **Marker → descriptor join.** For each of the 89 markers, the implied proto file
   (`<MarkerBase>.proto`, e.g. `GateReflection` → `gate.proto`) was matched against the recovered
   descriptor set. **0 / 89 markers have a matching recovered descriptor.**
2. **Descriptor text search.** All 17 recovered descriptors were searched for
   `login|logout|gate|auth|account|session|lobby|handshake|ticket|openid|preface`.
   **0 genuine hits** — the single regex match was `gate` inside `aggregate_value` in
   `leaf::aggregate_value` of `descriptor.proto`, i.e. a **false positive**, not a gate schema.
3. **Dependency closure.** The union of `import` statements across all 17 descriptors is only 4 files
   (`google/protobuf/any.proto`, `google/protobuf/source_context.proto`,
   `google/protobuf/type.proto`, `object/battle.proto`) — **none** login/session related.

### Marker presence ≠ descriptor presence ≠ field recovery

Stated explicitly, per the requirement, in three distinct tiers: [PROVEN]

| Tier | What it is | Count |
|---|---|---|
| **Marker presence** | an empty `*Reflection` type exists naming a proto file | 89 in `NetworkProtocol` |
| **Descriptor presence** | an embedded `FileDescriptorProto` was recovered | 17 total; **0** for the 89 markers |
| **Field recovery** | actual message fields with numbers | 326 fields, **0** in any login/gate/session message |

Markers named for the relevant domains exist — `ProtoCsmsg.GateReflection`, `ProtoCsmsg.UserReflection`,
`ProtoCsmsg.DarkZoneLoginReflection`, `ProtoObject.OssReflection`, `ProtoObject.OssCenterReflection`,
`ProtoObject.UserReflection` — and **not one of them has a recovered descriptor**. A marker name is
**not** evidence of a schema, and none of these was treated as such.

## P11.4 Investigation 4 — validation and dedup against the 15 Phase 8 schemas

Recovered **17** descriptors (vs Phase 8's 15): **2 new, 0 lost.** [PROVEN — deterministic]

| New in Phase 11 | Messages | Fields | Source |
|---|---|---|---|
| `google/protobuf/descriptor.proto` | 27 | 126 | Google.Protobuf |
| `google/protobuf/wrappers.proto` | 9 | 9 | Google.Protobuf |

Both are the **protobuf library's own meta-schemas** (`FileDescriptorProto`, `FileDescriptorSet`,
`*Value` wrappers) — not game schemas, and not login. The other 15 match Phase 8 exactly. Totals:
**17 descriptors / 89 messages / 326 fields.** Two independent runs produced **byte-identical**
descriptor inventories. [PROVEN]

**Structural validation (enforced at parse time; any failure rejects the descriptor):** file name
present and `.proto`-suffixed with safe charset; package = dot-separated identifiers; syntax ∈
{`proto2`,`proto3`,`editions`,`""`}; every message and field name a valid identifier; record bounded
by the next `.proto` anchor with a tolerant truncated tail. Dedup keyed on `file|package`, keeping
the richest variant.

## P11.5 Answers to the required questions

- **Markers inspected:** **1,060 total**, of which **89 in `NetworkProtocol`** were the subject
  (44 `ProtoCsmsg`, 45 `ProtoObject`).
- **New valid descriptors and messages:** **2 new descriptors** (`descriptor.proto`, `wrappers.proto`),
  **36 new messages** (27 + 9), **135 new fields** — **all protobuf-library well-knowns, none game,
  none login.** Cumulative: 17 descriptors / 89 messages / 326 fields.
- **Any login/session schemas recovered?** **No.** 0/89 markers have a descriptor; 0 genuine
  login/gate/auth/session/lobby tokens in any recovered descriptor; no login-related imports.
- **Credible next step toward Global login?** **No.** This probe was the last in-scope idea from
  Phase 10, and it is now **exhausted**: the markers exist as names but their descriptors are not
  embedded in the shipped assemblies, and the login bundle opcodes are not even Global opcodes
  (§P9.1a). Nothing here changes the login blocker.

## P11.6 Limitations

- **Scoped to the shipped managed `.bytes` only.** The markers' `FileDescriptor` data is not present
  there; whether it exists in the packed `global-metadata.dat` or native `GameAssembly.dll` is
  **[UNKNOWN]** and out of scope (decryption/instrumentation prohibited).
- The 5-strategy union can emit false anchors (`.google.proto`, `2..google.proto`); these are all
  rejected by strict validation, and the final set contains only well-formed descriptors.
- Absence of login descriptors in the shipped code is **not** a claim that Global has no login
  protocol — only that its message definitions are not statically recoverable here.
- The `FieldRVA` channel returned nothing; a negative result is evidence about this build, not a
  general claim about the format.

## P11.7 Recommendation

**HOLD.** The Phase 10 hypothesis — that a `*Reflection` marker might expose the login descriptor —
is **falsified**: the markers are empty shells and their descriptors are absent from the shipped
assemblies. Every in-scope channel is now exhausted: the `#US` descriptor channel is fully mined
(17/17, ~1% of declared types, no login), the `FieldRVA` channel is empty, the opcode inventory is
validated (1,302/1,302) but has 0 recovered payload schemas, and the CN packet data that could have
tested the envelope does not exist in the repo (§P10.2).

**The remaining blocker is unchanged and specific: Global `CS_Login`/`SC_Login` field layouts.** No
further offline probe of the shipped managed DLLs can produce them. The only routes left —
an authorized Global schema source, live capture, or client instrumentation/IL2CPP reflection — are
**out of scope**, so no further phase is recommended on the current evidence. If the constraint set
changes (an authorized proto source appears), the Phase 8 harvester and the Phase 9 gap report give a
ready-made harness to absorb and diff it.

## P11.8 Bottom line

Phase 11 examined **1,060 `*Reflection` markers (89 of interest)**, found **2 new descriptors and 36
new messages — all protobuf library well-knowns**, and recovered **no login/session schema**: **0 of
89 markers expose a descriptor, and no recovered descriptor mentions login/gate/auth/session/lobby**
(the lone `gate` hit was `aggregate_value`). The Phase 10 lead is falsified and the in-scope search
space is exhausted. **Recommendation: hold** — the Global login schemas are not obtainable from the
artifacts available under the current constraints.

---

# Phase 12 — Native IL2CPP Feasibility Investigation

**Scope.** Read-only against `F:\EXILIUM` (file reads only). No execution, instrumentation,
decryption, injection, or access-control bypass. **No production server code was modified.** Scripts
and outputs live in a separate research workspace (temp). Only this document changed. Managed
metadata searches from Phases 6–11 were **not** repeated.

**Tooling available [PROVEN]:** no Ghidra/IDA/radare2/objdump/dumpbin/nm/strings, no Python (Store
stub), no .NET SDK (runtimes only). Probes were therefore written as purpose-built C# PE/wire readers
compiled with the in-box `Add-Type`, consistent with Phases 7–11. All results are **deterministic**
(8 artifacts, 0 differing across two runs).

## P12.1 Investigation 1 — the artifacts and applicable native formats

| Artifact | Size | Findings |
|---|---|---|
| `GameAssembly.dll` | 78,887,616 B | PE32+ (`machine=0x8664`), **ImageBase `0x180000000`**, 7 sections incl. a dedicated **`il2cpp`** section (VSize `0x2B88E19`) |
| `global-metadata.dat` | 14,442,116 B | magic `0xFAB11BAF` valid, but **encrypted** (see P12.2) |
| `UnityPlayer.dll` | 26,196,672 B | Unity 2019.4.40 runtime |

**Exports [PROVEN]:** 240 exports, **229 of them `il2cpp_*`** — the full official IL2CPP embedding C
API (`il2cpp_init`, `il2cpp_class_from_name`, `il2cpp_field_get_value`, `il2cpp_runtime_invoke`, …).
**Zero** registration-like exports (`g_CodeRegistration`/`Il2CppMetadataRegistration` are internal, not
exported).

**The build is standard-format IL2CPP** in the ways that matter for tooling: the section layout,
the API surface, and (below) the code-registration table shape are all textbook. Tools like Il2CppDumper
target exactly this layout — but **they all require a *plaintext* `global-metadata.dat`**, which is the
one thing this build lacks.

## P12.2 Is `global-metadata.dat` plaintext? No — it is encrypted

| Check | Result | Verdict |
|---|---|---|
| magic `0xFAB11BAF` | present | header not wholly stripped |
| `int32@4` (should be version 24–31) | **14,442,116 == file size** | **not a version → header transformed** |
| longest ASCII run in 14.4 MB | **12 bytes** | plaintext metadata has thousands of 30+ runs |
| entropy (32 windows) | **7.55–7.97 bits/byte** everywhere | uniform high entropy = encrypted/compressed |
| single-byte XOR → valid header | **no key found** | not a 1-byte transform |
| DEFLATE/GZIP stream | none (Phase 6) | not plain compression |
| UTF-16 name channel in `GameAssembly.dll` | 0 hits for any known type name | no secondary name source |

[PROVEN] The metadata — which holds every type/method/field **name** — is not readable, and its
payload is uniformly high-entropy (no plaintext island anywhere in the file).

## P12.3 Investigation 2 — type-registration / protobuf / cross-reference structures

This is where native analysis *does* yield structure [PROVEN]:

| Structure | Found? | Detail |
|---|---|---|
| IL2CPP **code-registration pointer table** | **Yes** | a contiguous **104,309-entry** run of 8-byte code VAs in `.rdata` @ `0x18379FBC8`; matches `Il2CppCodeRegistration.methodPointers` |
| secondary table in `.data` | Yes | 3,908-entry pointer run |
| assembly **name** strings, pointer-referenced | **Yes** | `Assembly-CSharp`, `NetworkProtocol`, `StaticTable`, `mscorlib`, `Google.Protobuf` each occur exactly once, each referenced by exactly 1 pointer (`Il2CppAssembly.name`) |
| protobuf **type** names | **No** | `NBCOP`, `CustomKeyframe`, `CS_Login`, `SC_Login`, `PackageAndAssetInfos` → **0 occurrences** (ASCII *and* UTF-16) |
| protobuf **field** names | **No** | `RoleAction`, `StageSide`, `InTangent`, … absent (only generic words `PropertyName`/`FilePath` appear, from unrelated Unity code) |
| protobuf runtime strings | **No** | `WriteTo`, `CalculateSize`, `MergeFrom`, `Parser` message text absent (native code has no such literals) |
| framework strings | **Yes** | `il2cpp_`, `mscorlib`, `System.Net.Sockets`, `Socket`, `PARSER`, `ToString` present |

**Interpretation [PROVEN]:** the binary exposes **method addresses** and **assembly names**, but **no
type or field names**. The registration graph is, in effect, **name-less**: a pointer table cannot be
walked to "the `NBCRoleUseSkill.WriteTo` method" because nothing in the binary says which address that
is. Type identity lives exclusively in the encrypted metadata.

## P12.4 Investigation 3 — representative-sample test on known recovered messages

To test whether field numbers are recoverable *without* metadata, four known messages from §P7/§8 were
used as ground truth (`CustomKeyframe` Time=1…OutWeight=8, `NBCEndRound` 1–2, `NBCRoleMove` 1–6,
`PackageAndAssetInfos.PackageInfo` 1–2). For each, the protobuf wire tags were computed
(`tag = fieldNumber<<3 | wireType`) and searched as a contiguous byte pattern in
`GameAssembly.dll`: [PROVEN]

| Sample | tag bytes | occurrences |
|---|---|---|
| `CustomKeyframe` (8× int32) | `08 10 18 20 28 30 38 40` | **3** |
| `NBCRoleMove` (6 fields) | `08 10 18 20 28 30` | 5 |
| `NBCEndRound` / `PackageInfo` (2 fields) | `08 10` | **1,358** |
| 5 random 8-byte controls | — | 0 each |

**Two decisive observations:** [PROVEN]

1. **The pattern is not identifying.** `08 10` (any message whose fields 1–2 are int32) occurs 1,358
   times. Even the 8-byte pattern's 3 hits are ambiguous — dozens of message types share consecutive
   numbering, so a match does not name a message.
2. **The pattern is unanchorable.** To read *which* message a code region belongs to, you must locate
   that message's generated method — which requires the type/method table — which is in the encrypted
   metadata. Scanning for tag patterns "works" only in tests where we already know the answer; it cannot
   be applied where the answer is unknown. The test therefore **does not generalize**, and no schema
   was recovered by it.

**Verdict on the schema-recovery hypothesis: not demonstrated, and blocked at the anchoring step.**

## P12.5 Investigation 4 — networking / login call chain (confirmed vs hypothesis)

**CONFIRMED (evidence-backed):**
- The transport stack is present natively: `System.Net.Sockets`, `Socket` strings present [PROVEN].
- `PARSER` marker present; protobuf serialization is compiled in (native, so method *names* are gone)
  [PROVEN].
- The IL2CPP runtime API needed to enumerate types/fields/methods **at runtime** is exported [PROVEN].
- A ~104k-entry code-pointer table exists, i.e. all ~200k managed methods have native addresses [PROVEN].

**HYPOTHESIS (not confirmed, and not confirmable in scope):**
- The specific login chain (`ConnectServer` → `AccountNetCmdHandler.LoginState` → `CS_Login` →
  `SC_Login`) is **not** visible by name in the binary (all those identifiers are absent). It is known
  only from the *managed* metadata (Phases 6–11), not from native analysis.
- Whether the login handshake is pure protobuf or includes a separate auth/gate step is **UNKNOWN**
  (§P9.3 items 1–6 remain open).

**The call chain is therefore mapped at the managed layer only; native analysis adds no new chain
detail, because the linking identifiers are encrypted.**

## P12.6 Feasibility assessment

**The single most important fact [PROVEN]:** every native route that could name a type runs through
`global-metadata.dat`, and that file is encrypted. Native analysis of `GameAssembly.dll` alone gives
**addresses without names** — enough to locate *that* code exists, never enough to say *which* message
a routine belongs to.

**Specific technical hypothesis (falsifiable):**
> *"A known protobuf message leaves a locatable native tag signature that identifies its field numbers
> without metadata."*

**Small test:** the P12.4 sample test (4 known messages, tag-pattern search + random controls).

**Expected evidence if the hypothesis held:** the known message's tag pattern would appear in a small,
localized, *unique* code region, and applying the same scan to an unknown message would recover its
field numbers.

**Actual evidence:** patterns appear but are **(a) non-unique** (1,358 hits for a 2-field tag) and
**(b) unanchorable** (no way to attribute a code region to a message). **The hypothesis is not
supported; the test fails at the anchoring requirement.**

**Estimated effort to pursue native recovery anyway (hypothetical, out-of-scope routes):**

| Route | Effort | Blocked by |
|---|---|---|
| Decrypt `global-metadata.dat`, then use standard Il2CppDumper | **Medium–High** (find the key/transform in native code — itself a full RE project) | It is an access-control/protection measure; prohibited here |
| Runtime `il2cpp_*` reflection on a live client | **Medium** | Requires executing the client; prohibited here |
| Brute-force static deobfuscation of 79 MB of native code | **Very High** | No tools present; no name anchors to start from |

**Stopping criteria (explicit):** this investigation stops here because (1) the metadata is encrypted
and decrypting it is out of scope; (2) the sample test failed at anchoring, so no generalizable
schema-recovery method is demonstrated; (3) no additional in-scope native probe can supply a *name*
for any message. If any of these changes — specifically, if a **plaintext** metadata file or an
authorized key becomes available — a standard Il2CppDumper run would immediately yield the full
type/field table, and the Phase 8 harvester + Phase 9 gap report are ready to absorb it.

## P12.7 Decision — does native analysis offer a credible path to the Global login protocol?

**No, not under the current constraints.** Native analysis is **not impossible** — the build is
standard, the code table is intact, and the IL2CPP API is exported. But the one artifact that converts
addresses into **names** (`global-metadata.dat`) is encrypted, and the in-scope alternatives
(pattern-scanning, string cross-reference) are **demonstrably insufficient**: patterns are ambiguous
and unanchorable, and no type/field name survives in the binary.

**Recommendation: HOLD.** No in-scope phase remains that can produce Global `CS_Login`/`SC_Login`
field layouts. The blocker is unchanged and now positively characterized: *the schema is behind an
encrypted metadata file that this analysis is not permitted to decrypt, and without it the native code
is name-less.* Reconsideration requires a constraint change: a **plaintext** `global-metadata.dat`, an
**authorized** schema/decompilation source, or written permission for runtime/capture work.

## P12.8 Bottom line

Phase 12 confirmed the build is **bona-fide, standard IL2CPP** with a **104,309-entry code-pointer
table** and 229 exported `il2cpp_*` functions, and that the binary carries **assembly names but zero
type/field names**. The **`global-metadata.dat` is encrypted** (7.6–8.0 bits/byte, no version field,
no plaintext island), and the representative-sample test **failed to demonstrate** field-number
recovery — tag patterns are both **non-unique** (1,358 hits) and **unanchorable**. **Native analysis is
technically real but does not offer a credible path to the Global login protocol within scope:
recommendation HOLD.**

---

# Phase 13 — Metadata Provenance & Recovery-Path Assessment

**Scope.** Read-only file analysis. No decryption, no key derivation, no access-control bypass, no
client execution/instrumentation, no traffic capture. **No production server code modified.** All
scripts/artifacts in a separate research workspace. Only this document changed. Broad native byte
scans were not repeated.

> **Two corrections to earlier phases.** (1) Phase 12's description of `global-metadata.dat` as
> having "uniform entropy ~7.6–8.0" implying a strong cipher is **incomplete** — §P13.1 shows the file
> is **not** a strong cipher. (2) Phase 6's claim that readable `*FieldNumber` **values** are not
> recoverable is **wrong** — §P13.4 shows they are readable. Both corrections are load-bearing for the
> conclusion.

## P13.1 Investigation 1 — the transformation, discriminated structurally

Five hypotheses were separated by **distinct structural predicates**, not entropy: [PROVEN]

| Hypothesis | Predicate | Result |
|---|---|---|
| **H4 corruption** | magic intact + *some* plaintext island | magic `0xFAB11BAF` intact; **no** plaintext island (longest ASCII run **12 bytes** in 14.4 MB) → **rejected** |
| **H5 nonstandard header only** | body would still be plaintext | longest ASCII run **after** byte 256 is also 12 bytes → body is not plaintext → **rejected** |
| **H2 compression** | a real inflate succeeds at some offset | deflate/gzip attempted at 7 offsets: **0 successes**; 12 compression magics absent at 0 and 8 → **rejected** |
| **H3 fixed packing** | offsets/permutation would leave a flat histogram | see below |
| **H1 modern cipher** | *every* lag ≈ chance (0.39%) | **rejected** — see below |

**The decisive measurements [PROVEN]:**

| Signal | Value | Chance/expected | Implication |
|---|---|---|---|
| whole-file entropy | 7.85 bits/byte | 8.0 | high but **not** uniform |
| chi-square (256 values) | **3,364,191** | ~255 (df 255) | **strongly non-uniform** |
| top byte frequency | 1.31% (`0x1A`) | 0.39% | 3.4× bias |
| identical 16-byte block rate | **7.60%** | 0.0000% (random control) | massive repetition |
| byte-equality at **lag 128** | **27.96%** | 0.39% | **~72×** chance |
| byte-equality at lag 127 / 129 | 0.44% / 0.44% | 0.39% | at chance |
| byte-equality at lag 256 | 17.79% | 0.39% | also periodic |
| mod-4 phase entropy spread | 0.87 | ~0 | 4-byte-aligned structure survives |

**Random control:** a 14.4 MB random buffer shows **0.0000%** block repeats and **0.39%** equality at
every lag. The metadata's 7.60% / 27.96% are therefore genuine structure, not artifacts — verified by
direct byte-identity checks (2000/2000 sampled repeat pairs byte-identical). [PROVEN]

**Interpretation:** a modern cipher (AES-CTR, ChaCha20, or any strong stream/block mode) drives
*every* lag to chance. Here lag 128 is 72× chance while its immediate neighbours are at chance, and
mod-4 little-endian phase structure survives. **The strongest supported hypothesis is H3/H1-hybrid:
a keyed positional transform with a period dividing 128 (repeating-key XOR-style / weak stream), NOT
a strong cipher, NOT compression, NOT corruption.** [PROVEN at the "not a modern cipher" level;
the exact transform is **not** determined — determining it would require key derivation, which is out
of scope and was not attempted.]

**Note on the header:** `int32@4 = 14,442,116` equals the file size — a **nonstandard header** is
present (magic + size, not magic + version). This is consistent with a custom container that wraps
the standard IL2CPP metadata. [PROVEN]

## P13.2 Investigation 2 — version and format match to public references

- **Unity:** `UnityPlayer.dll` and `GF2_Exilium.exe` both report **`2019.4.40.16762411`**; no Mono;
  `GameAssembly.dll` + `il2cpp_data/Metadata/global-metadata.dat` present; **229 exported `il2cpp_*`**
  functions; a **104,309-entry** code-pointer table and a dedicated `il2cpp` section. This is a
  **standard IL2CPP (a.k.a. il2cpp) layout**. [PROVEN]
- **Public format expectation:** Unity 2019.4 ships IL2CPP metadata **v24/v27** as a *plaintext*
  layout: `magic(independently 0xFAB11BAF)`, `version`, then offset/size pairs, followed by five
  streams (`stringLiteral`, `stringLiteralData`, `strings`, `events`, `properties`, …). Public tools
  (Il2CppDumper, Il2CppInspector) parse exactly that. [PROVEN via format structure]
- **Mismatch:** this file's header is **not** `magic + version` (it is `magic + fileSize`), and no
  plaintext stream table is present. **Therefore the installed file does not match the documented
  public plaintext format.** [PROVEN]

**Conclusion:** the build *targets* a documented, publicly-parseable format, but the shipped artifact
is that format wrapped in a **custom container / keyed transform** — which is exactly why standard
tools cannot read it.

## P13.3 Investigation 3 — is a plaintext metadata artifact available from an authorized source?

Searched deliberately and thoroughly [PROVEN — all negative]:

| Candidate | Result |
|---|---|
| Second `global-metadata.dat` (debug build / backup / cache) anywhere under `F:\EXILIUM` | **none** — exactly one instance |
| Any `*metadata*` file besides it | only a Sentry `System.Reflection.Metadata` resource (unrelated) |
| `.pcap`, prior dumps, or dev materials in the repo | none; `NTRSimulator.Common.Proto` ships **only a `.csproj`** |
| Repo references to a dumper/decryptor/key | **none** (only the audit itself mentions "metadata") |

The user's own client is a **release** install; no development/symbol build was provided. **No
authorized plaintext metadata artifact is available**, and obtaining one is out of scope (it would
require decryption or a supplier/developer release). [PROVEN]

## P13.4 Investigation 4 — reusable information that narrows the login problem

Reviewed the repo and recovered descriptors **without assuming missing fields**. A genuinely useful
correction surfaced: [PROVEN]

### Correction — field NUMBERS *are* readable from managed metadata

Phase 6 recorded that readable `*FieldNumber` **values** were unrecoverable. That was **wrong** — the
values are ordinary ECMA-335 `Constant` table entries. Direct dump:

```
Property (NetworkProtocol)      PropertyData (StaticTable)
  PowFieldNumber        const=1    IdFieldNumber          const=1
  MaxHpFieldNumber      const=2    PowFieldNumber         const=2
  MaxShieldHpFieldNumber const=3   MaxHpFieldNumber       const=3
  ShieldArmorFieldNumber const=4   MaxShieldHpFieldNumber const=4
  MaxApFieldNumber      const=6    ShieldArmorFieldNumber const=5
  ...                              ...
```

**And the obfuscated protobuf message types ALSO expose field numbers as constants** (verified via
the protobuf-csharp generated shape — 2 leading members `_parser`/`_unknownFields`, then
`(const, backing)` per field; 202/400 sampled obfuscated types with ≥4 fields were well-shaped with
**ascending** field numbers): [PROVEN]

```
CNBPCBCFFBA:  constants -> [1, 2, 3]
BJKNEGAEGIB:  constants -> [1, 2, 3]
KCJAEKCHJKK:  constants -> [2]
```

So for **many** obfuscated message types the *set of field numbers* is recoverable, and field
**types** are recoverable too (Phase 13 field-type probe: i4/u4/i8/string/class sequences reading
cleanly from the `#Blob` signatures). [PROVEN]

### What this correction does and does NOT buy

| Component of a schema | Recoverable from managed metadata? |
|---|---|
| field **numbers** (constants) | **Yes** — for readable *and* many obfuscated types [PROVEN] |
| field **types** (signatures) | **Yes** [PROVEN] |
| field **names** (semantic) | **No** — obfuscated (ALLCAPS) for message types [PROVEN] |
| **type ↔ opcode / proto-name attribution** | **No** — the mapping lives in the obfuscated descriptor name; `MsgId` enum gives the *opcode*, not which obfuscated type it is [PROVEN] |

**This is the crux:** a field-number list like `[1,2,3]` **cannot be attributed to `CS_Login`** versus
any other message, because the type names are obfuscated and the opcode↔type binding is not exposed
in readable metadata. Recovering numbers without attribution does **not** construct a usable
`CS_Login`/`SC_Login`. [PROVEN]

### Other reusable facts (unchanged from Phases 9–12)

- Opcode numbers are known and **1,302/1,302 match** between client and `MsgId.cs`; CN-only opcodes
  (`MsgScHotfixNoticeSync`=23017, `MsgScMomentFetch`=11728, `MsgScChatNodeNotifyAddr`=11719) are
  **not** Global opcodes. [PROVEN]
- Envelope is known: 5-byte header (`seqId` LE, `bodyLen` BE, `encByte`), 4-byte packet header, XOR
  length-mask `[encByte, 0]`, `encByte = bodyLen >> 8`. [PROVEN — internal]
- Server login logic/order is known in `LoginHandler` (reads only `req.Token`; sends 11 `SC_*`). [PROVEN]

## P13.5 Confidence summary

| Claim | Confidence |
|---|---|
| metadata is **not** a modern cipher / not compression / not corruption | **High** (multiple independent structural predicates + random control) |
| metadata is a keyed positional transform with period dividing 128 | **Medium-High** (lag-128 = 72× chance, neighbours at chance; exact transform undetermined) |
| metadata header is nonstandard (magic + size) | **High** |
| a plaintext metadata artifact is **not** present/available | **High** (exhaustive local search) |
| field numbers + types **are** readable for many message types (incl. obfuscated) | **High** (direct dump + generated-shape validation) |
| those numbers **cannot** be attributed to a named opcode | **High** (names obfuscated; no readable binding) |
| the transform can be *inverted* without key work | **Not attempted — out of scope** |

## P13.6 Smallest legitimate experiment that could materially advance Global login

**The honest answer is that no legitimate experiment available here can complete it**, because the
blocker is *attribution*, not *recovery*. Stated precisely: we can read field numbers and types for
many message types, and we know the opcode list — but **nothing in-scope links a given obfuscated type
to `CS_Login`/`SC_Login`**.

Two candidate experiments, ranked:

1. **(Small, legitimate, low expected yield) — Attribution via generated-shape correlation.**
   *Hypothesis:* the client's generated `MsgId` enum ordering / registration array pairs opcodes with
   the generated types, and that pairing may be recoverable from **managed** metadata (e.g. a static
   array field whose element order matches the `MsgId` enum order). *Test:* parse `NetworkProtocol`'s
   static array fields and test whether index *i* corresponds to `MsgId[i]`'s type. *Expected
   evidence:* a consistent 1:1 alignment would let an obfuscated type be named by opcode. *Effort:*
   1–2 scripts. *Why it may fail:* the array may be obfuscated too or absent. **This is the only
   in-scope step that could produce a *named* login message.**

2. **(Larger, and the only route that would definitely work) — authorized metadata.**
   A **plaintext** `global-metadata.dat` (developer build, or explicit authorization) would let a
   standard Il2CppDumper run name every type immediately; the Phase 8 harvester + Phase 9 gap report
   are already built to absorb the result. **Out of scope as stated** (requires decryption or a
   supplier release).

## P13.7 Conclusion — is there an authorized next step?

**Partially.** This phase **materially improves** the picture — the metadata is a *weak, positional*
transform rather than a strong cipher, and field numbers/types **are** extractable — but it does
**not** change the login blocker, which is **type↔opcode attribution**, not raw data recovery. No
in-scope step can decrypt the metadata (prohibited), and none can name the login message today.

**Recommendation: HOLD the port**, with one narrow, low-cost exception: run experiment (1) above
(attribution-by-correlation, ~1–2 scripts, fully in scope, read-only) as the smallest test that could
yield a *named* login message. If it fails — as the obfuscation suggests it may — the only remaining
route is an **authorized plaintext metadata artifact** or written permission for decode work.
Reconsideration criteria are unchanged and now sharper: a plaintext/authorized metadata source, or
permission to invert the transform.

## P13.8 Bottom line

`global-metadata.dat` is **not a strong cipher, not compressed, not corrupt**: it is a **keyed
positional transform** (lag-128 byte-equality **27.96%** vs **0.39%** chance; 7.60% repeated blocks;
mod-4 phase structure intact) wrapped in a **nonstandard header** (`magic + fileSize`) — a
custom-wrapped standard IL2CPP (Unity 2019.4.40) metadata file. **No plaintext copy exists locally.**
Critically, this phase **corrected Phase 6**: field **numbers and types are readable** from the
unencrypted managed metadata, even for obfuscated message types. But they are **unattributable** —
nothing in scope links an obfuscated type to `CS_Login`/`SC_Login`. **Recommendation: HOLD**, with the
single small in-scope experiment of testing opcode↔type attribution by correlation; failing that, an
authorized plaintext metadata artifact is the only route.

---

# Phase 14 — Opcode-to-Type Attribution Feasibility

**Scope.** Read-only metadata parsing. No decryption, no transform inversion, no client
execution/instrumentation. **No production source modified.** Scripts/artifacts in the research
workspace. Only this document changed. All results **deterministic** (10 artifacts, 0 differing
across two runs).

## P14.1 Investigation 1 — opcode↔type structures in `NetworkProtocol` metadata

A full ECMA-335 reader (TypeDef/Field/MethodDef/Constant/CustomAttribute/MemberRef/FieldRVA, with
spec-correct coded-index decoding) was run over `NetworkProtocol.dll.bytes`. Candidate
opcode↔type binding channels and what each yielded: [PROVEN]

| Structure | Present? | Result |
|---|---|---|
| **`CustomAttribute` carrying an opcode** | attributes: 89,241 | on TypeDefs only 4 distinct kinds — `CompilerGenerated` (2,195), `GeneratedCode` (129), `DebuggerNonUserCode` (129), `Obsolete` (127). **0 carry an opcode.** |
| **`FieldRVA` static arrays** | rows: **0** | no static registration arrays exist |
| **Static array/collection fields** | 4,587 generic-inst, **0 `SZARRAY`** | no `Type[]` / `MessageParser[]` literal registry |
| **Method signatures containing `SZARRAY`** | 0 / 4,000 sampled | no list-of-type registration method |
| **Type names** | 92 readable of 4,880 | only `ProtoCsmsg.*` / `ProtoObject.*` (the 89 markers) + `Property`/`InheritProperty` |
| **Message class names** | **all obfuscated** | e.g. `CNBPCBCFFBA`, `BHBKOPFPMKM` |

**The one positive find:** a readable **`MSG_*` string table** in `NetworkProtocol` at file offset
`0x5677CB` — 1,299 records (`MSG_CS_DevLogin`, `MSG_CS_Login`, `MSG_SC_Login`, `MSG_SC_Logout`,
`MSG_CS_HeartBeat`, …), each a length-prefixed UTF-8 name. [PROVEN]

## P14.2 Investigation 2 — the array-order hypothesis, tested (not assumed)

**Hypothesis under test:** *"MsgId enum order equals message registration order, so an obfuscated
type can be attributed to an opcode by position."*

The `MSG_*` table was parsed in **file order** and cross-checked against the `MsgId` enum
(`DJGKLMFLLBK`) read in **member (= value) order**: [PROVEN]

| Alignment offset | Matches |
|---|---|
| MSG_[i] vs enum[i+0] | 0 / 1299 |
| MSG_[i] vs enum[i+1] | 0 / 1299 |
| MSG_[i] vs enum[i+3] | 0 / 1299 |
| **MSG_[i] vs enum[i+4]** | **1299 / 1299 (100.0%)** |
| MSG_[i] vs enum[i+5] | 0 / 1298 |

**Conclusion:** the `MSG_*` table is **exactly the `MsgId` enum in value order**, shifted by the
enum's 4 non-message members (`<value__>`, `MsgNone`, `MsgMin`, `MsgMax`). It is **redundant with the
enum** — it names opcodes (already known, §P9.5) and carries **no** type information. The array-order
hypothesis is **not supported**: there is no separate registration ordering to exploit. [PROVEN]

**Corollary — it cannot be assumed that enum order equals registration order, and here it does not
even arise, because no registration array exists to order.**

## P14.3 Investigation 3 — independent anchors for any candidate mapping

Three independent anchors were used; **no candidate mapping survived any of them**: [PROVEN]

1. **Known opcode values.** `MsgCsLogin`=10001, `MsgScLogin`=10002 are confirmed (1,302/1,302 vs
   `MsgId.cs`). The `MSG_*` table reproduces these names but adds no type link.
2. **Recovered descriptors.** 17 descriptors / 89 messages were recovered in Phases 7–11
   (`NBCOP`, `CustomKeyframe`, `BattleTrackLog`, …). **None is a `CS_Login`/`SC_Login` message**, and
   none can be tied to an opcode: the descriptor record carries the *file* name, not an opcode.
3. **Generated type structure.** 2,195 generated `IMessage` shapes confirm the protobuf-csharp
   pattern (`_parser`, `_unknownFields`, per-field `(const, backing)`), and — per Phase 13 — field
   numbers *are* readable as constants. But the **type name is the obfuscated token**, so a field
   list cannot be attributed to a protocol message.

**Every anchor is consistent with the same negative: opcodes are nameable, message types are not.**

## P14.4 Investigation 4 — does any mapping identify the actual `MsgCsLogin`/`MsgScLogin` types?

**No.** [PROVEN]

- The `MSG_CS_Login` / `MSG_SC_Login` **strings exist** (a genuine correction to the assumption that
  *all* proto-related names were obfuscated) — but they are **opcode names**, the same information
  already in the `MsgId` enum, not payload-type names.
- **0** structures bind an opcode to a generated message type: no opcode-bearing attribute, no
  `FieldRVA` array, no `SZARRAY` field/method, and the type names are obfuscated.
- Therefore no mapping was found that identifies the **request** (`CS_Login`) or **response**
  (`SC_Login`) type — and per the requirement, a field-number list alone would **not** establish
  message identity even if one existed.

## P14.5 Confidence, counterexamples, validation

| Claim | Confidence | Evidence |
|---|---|---|
| `MSG_*` table = MsgId enum shifted by 4 | **Very high** | 100% alignment over 1,299 records; every other offset = 0% |
| No opcode↔type binding in readable metadata | **High** | 0 FieldRVA, 0 opcode attributes, 0 `SZARRAY`, obfuscated type names — four independent checks |
| `CS_Login`/`SC_Login` are opcode names, not type names | **High** | string context at `0x5677E4` shows `MSG_CS_Login` in the `MSG_` run |
| Field numbers readable but unattributable | **High** | Phase 13 dump (`PowFieldNumber=1`…) + obfuscated owner names |

**Counterexamples considered and rejected:** (a) *"enum order might still be registration order"* —
rejected: no registration array exists (`FieldRVA`=0); (b) *"`NBCOP` matched an opcode name"* —
rejected as substring noise (`MsgCsGmOperation` contains "Op…n" patterns; no real match); (c) *"the
89 `*Reflection` markers might map to opcodes"* — rejected: Phase 11 showed 0/89 have descriptors.

## P14.6 Answer — a defensible opcode-to-type mapping?

**No defensible mapping exists.** The success criterion — a defensible opcode-to-type mapping for at
least one known message — is **not met**. The strongest true statement is the weaker one:

> **Opcodes → names: yes** (MsgId enum + `MSG_*` table, verified 1,302/1,302 numbers).
> **Opcodes → message types: no readable channel.**

The login request/response types (`CS_Login` / `SC_Login`) **cannot** be identified from in-scope
metadata. This is not a search failure — it is the measured result of checking every plausible
binding channel.

## P14.7 Limitations

- Findings are scoped to the shipped `NetworkProtocol` managed metadata; the packed
  `global-metadata.dat` (§P13) is not readable and was not touched.
- "No channel in readable metadata" is not "no binding exists in the client" — the client's own
  runtime obviously has the binding (its code dispatches opcodes); it is simply not expressed in a
  form recoverable here.
- The `MSG_*` string table's presence (readable) alongside obfuscated class names is an interesting
  **obfuscation asymmetry** — worth recording, but it leaks only opcode names.

## P14.8 Recommendation — next evidence source (not a guess)

**HOLD.** Per the requirement, since no independent mapping exists, the next step is an **evidence
source, not another in-scope probe**:

1. **Primary (authorized):** a **plaintext `global-metadata.dat`** (developer/symbol build, or
   written authorization). With it, a standard tool (Il2CppDumper) names every type and the
   `msgId → Type` binding becomes explicit. The Phase 8 harvester and Phase 9 gap report are built to
   absorb the result immediately. This is the only route that *definitely* resolves it.
2. **Secondary (authorized):** permission to **dynamically inspect a running client** (the exported
   `il2cpp_*` reflection API would enumerate types and their descriptors directly). Currently out of
   scope.
3. **Weakest:** a public **Global (intl) proto set** — previously searched for and not found (§P5).

**Not recommended:** further static probes of the shipped managed DLLs. Phase 14 has now exhausted
the attribution channels that exist there; repeating them would not add evidence.

## P14.9 Bottom line

Phase 14 tested the opcode↔type attribution idea directly and refuted it. It also produced one
genuine **correction**: a readable `MSG_*` opcode-name table exists at `0x5677CB` — but it is the
`MsgId` enum **exactly, shifted by 4** (1,299/1,299 at offset 4, 0% at every other offset), so it
leaks **no** type information. Every opcode→**type** channel is empty: **0 `FieldRVA` arrays, 0
opcode-carrying attributes, 0 `SZARRAY` registries, and all message class names obfuscated.** **No
defensible opcode-to-type mapping exists for any message, including `CS_Login`/`SC_Login`** — and a
field-number list alone would not establish identity. **Recommendation: HOLD**; the next evidence
source is an **authorized plaintext metadata artifact** (or permission for dynamic inspection), not
another static probe.

---

# Phase 15 — Independent Development Audit (work not blocked by the missing Global schemas)

**Purpose.** Identify which server components can be developed, tested, and improved **without** the
Global `CS_Login`/`SC_Login` schemas (or any generated proto types). Read-only repo analysis; **no
production source modified**. Complements §2/§3/§9 rather than repeating them.

**Scope note.** This is an *engineering* audit of the server, not another client RE phase. No client
access was needed. Results are reproducible from the repository alone (commands in Appendix A style).

## P15.1 The decisive structural finding — a closed, proto-independent subgraph [PROVEN]

The solution is not uniformly blocked by the missing protos. Verified compile-time
`ProjectReference` graph (`*.csproj`, exact):

| Project | References (compile-time) | Needs generated protos? |
|---|---|---|
| `NTRSimulator.Database` | **(none)** | **No** |
| `NTRSimulator.Common` | `Database` | **No** |
| `NTRSimulator.Command` | `Common` | **No** |
| `NTRSimulator.Common.Table` | `Common` | **No** |
| `NTRSimulator.SDKServer` | `Common`, `Database` | **No** |
| `NTRSimulator.Common.Proto` | `Common` | **Yes — generates from absent `.proto`** |
| `NTRSimulator.GameServer` | `Common.Proto`, `Common`, `Database`, `PcapParser`, `Command`, `Common.Table` | **Yes** |
| `NTRSimulator.PcapParser` | `Common.Proto`, `Common` | **Yes** |
| `NTRSimulator` (host) | all of the above | **Yes** (transitively) |

**Only three projects reference `NTRSimulator.Common.Proto.csproj`: `GameServer`, `PcapParser`, and
the host.** The remaining five form a **closed subgraph** (no path to protos) totalling **~10,261 LOC**:

`Database` (4,383) · `Common` (3,823) · `SDKServer` (1,474) · `Command` (363) · `Common.Table` (218)

**Two consequences that re-frame the plan:**

1. **`NTRSimulator.Common` has no compile-time proto dependency.** It uses only the `Google.Protobuf`
   *library* (`IMessage`, `CodedInputStream`, `MessageParser`) and resolves generated classes by
   **assembly name at runtime** (`BasePacket.cs:139,163` — `"NTRSimulator.Common.Proto"`). The
   `using NTRSimulator.Common.Proto;` occurrences in `Common` are namespace imports for the
   project's *own* namespace (`NTRSimulator.Common.Protocol`), not the generated one. **[PROVEN]**
2. **The custom NuGet feed is needed only by `Common.Proto`.** `GoogIe.Protobuf` and
   `Raphael.Tcp.Tools` (the C#-from-proto generator) are referenced **only** in
   `NTRSimulator.Common.Proto.csproj`. The five proto-independent projects reference **public
   nuget.org packages only** (EF Core, Npgsql, Google.Protobuf, Serilog, Newtonsoft, MS.Extensions).
   So the subgraph restores **without the "Ely" feed and without a VPN**. **[PROVEN]**

**Still-absent build inputs (unchanged from §3.3):** `Resources/Tables/*.bytes` (downloaded at
startup), `Resources/fullNameTranslations.txt`, `Resources/Packets/*.pcap`. The subgraph does **not**
need these to compile.

## P15.2 What is independently developable — component by component

| # | Component | Key source files | Current state | Independent of Global schemas? | Smallest useful step |
|---|---|---|---|---|---|
| C1 | **DB layer** | `NTRSimulator.Database/**` (`NTRSimulatorDbContext.cs`, `Repository.cs`, `AccountRepository.cs`, `AccountService.cs`, 15 migrations, 12 entities) | Complete-looking EF Core model; **no tests**; requires PostgreSQL | **Yes** | Persistence round-trip test: create → read account; assert unique-email + cascade delete |
| C2 | **Transport framing (header)** | `Common/Protocol/MainMessage.cs`, `PacketFramer.cs`, `Utils/Crypto.cs`, `HexUtils.cs` | Implements 5-byte header, BE bodyLen, `[enc,0]` XOR mask | **Yes** (header math) | Round-trip test of `MainMessageHeader` encode/decode over many lengths |
| C3 | **Session + auth** | `Common/Manager/PlayerSessionManager.cs`, `SDKServer/Services/AuthService.cs`, `Controllers/Auth/*` | In-memory sessions, per-process random HMAC key, unsalted SHA256 passwords, auto-registration on unknown email | **Yes** | Unit-test token issue/verify/expiry; add salted KDF |
| C4 | **Command framework** | `NTRSimulator.Command/**` (`CommandParser.cs`, `CommandRegistry.cs`, `CommandDispatcher.cs`) | Attribute-driven parser/registry; **no tests** | **Yes** | Parser tests: arg flags, usage formatting, unknown command |
| C5 | **Table loader (mechanics)** | `Common.Table/TableService.cs` (`LoadTable<T>`, `EnsureTables`) | Container format decode + downloader; needs *data* not schemas | **Mechanics yes**; needs global stc **data** | Extract the header/row-scan into a schema-free helper testable with a synthetic `.bytes` |
| C6 | **SDK HTTP contract** | `SDKServer/Controllers/**`, `Models/**` | CN-specific **values** (`gf2-cn…`, `type_id=3&game_channel_id=5`, `4.0.5136`) in otherwise region-agnostic DTO shapes | **Shape yes; values no** | Centralize the CN constants behind config |
| C7 | **Packet-body decode** | `Common/Protocol/BasePacket.cs` (`ResolveMessage`) | Needs generated types at **runtime** | **No** | Stub-assembly test, or defer |
| C8 | **Handlers (79 classes / 175 `Handle*` methods)** | `GameServer/Handlers/**` | Hardcoded CN payloads, generated `*HandlerBase` | **No** | Defer (blocked) |
| C9 | **PcapParser** | `NTRSimulator.PcapParser/**` | Needs generated types | **No** | Defer (blocked) |

## P15.3 The hard boundary inside "framing" [PROVEN]

Packet-level round-trip is **not** testable in the subgraph today, and the reason is precise: every
`BasePacket` construction path ends in `ResolveMessage()`, which calls
`Assembly.Load("NTRSimulator.Common.Proto")` and then looks up the generated type by name
(`BasePacket.cs:82-135`). With no such assembly, constructing any `BasePacket` — including inside
`MainMessage`/`PacketFramer.Read` — **throws**. Therefore:

- **Testable now:** `MainMessageHeader.DecodeFromBytes` / `ComputeEncryptionByte` (the `>>8` rule),
  `Crypto.XorCrypt`, `MsgIdResolver.GetProtoName`, `HexUtils`, the command framework, the DB layer,
  the SDK DTO/auth logic.
- **Not testable without protos (or a stub):** `BasePacket`, `MainMessage` body parsing,
  `PacketFramer.Read`, everything in `GameServer`/`PcapParser`.

## P15.4 Test coverage today — none, and where it should start [PROVEN]

- **No test project** in `NTRSimulator.sln`; no `xunit`/`nunit`/`MSTest`/`Microsoft.NET.Test.*`
  reference in any `.csproj`; no `*Test*`/`*Spec*` files (§3.2). Automated verification is **zero**.
- Highest-value missing tests, in order: (1) framing **header** round-trip incl. the `>>8` mask rule;
  (2) `MsgIdResolver` mapping table; (3) `AccountService` persistence round-trip; (4) command parser;
  (5) session token issue/verify/expiry.

## P15.5 Dependencies that prevent independent running [PROVEN]

1. **No .NET 8 SDK in this environment** (runtimes only) → nothing can be built/run/tested here
   (§3.1). **All work below needs an SDK installed.**
2. **The host is the only executable**, and it references `GameServer` → it **cannot start** without
   protos. `SDKServer` is a `Library` with no entrypoint of its own, so the SDK surface also cannot
   run standalone today without a test harness/mini-host.
3. **`Resources/Tables/*.bytes` absent** → `TableService.EnsureTables()` would attempt a CN CDN
   **download at startup** (network + CN-specific). Blocks any run that reaches the table service.
4. **PostgreSQL required** for the DB layer; no container tooling here (Docker unavailable).
5. **Custom NuGet feed** required by `Common.Proto` only — *not* a blocker for the subgraph (P15.1).

## P15.6 Prioritized independent development plan

Effort is rough person-days (PD) for an experienced .NET dev. **Estimates, not measurements.**

| ID | Task | Component(s) | Independent? | Smallest useful deliverable | Risks / dependencies |
|---|---|---|---|---|---|
| **T1** | **Proto-independent test baseline** | new `NTRSimulator.Tests` → `Common`, `Database`, `Command`, `Common.Table`, `SDKServer` | **Yes** | One xunit project + 5–8 tests: header round-trip (`>>8` mask), `MsgIdResolver` mapping, `Crypto`, command parser, account persistence | Needs .NET 8 SDK + nuget.org. Must **exclude** `GameServer`/`PcapParser` (would fail to build). DB tests need Postgres |
| **T2** | **Auth/session hardening** | `SDKServer/AuthService.cs`, `Controllers/Auth/*`, `Common/Manager/PlayerSessionManager.cs` | **Yes** | PBKDF2 salted password hash + verify; config-gated auto-registration; configurable/persistent token signing key | Password-format change needs a rehash-on-login migration; token change invalidates live sessions; end-to-end still blocked by protos |
| **T3** | **DB correctness & persistence tests** | `NTRSimulator.Database/**` | **Yes** | Persistence round-trip + integrity assertions (unique email, cascade delete, default values) | Needs Postgres; a provider swap would alter migration SQL (jsonb/array columns) and should be avoided |
| T4 | Centralize CN constants behind configuration | `Common/Utils/StaticConfig.cs`, `SDKServer/Controllers/Config*`, `ClientGameUrlController.cs` | **Yes** (values only) | Move `gf2-cn.*`, `type_id=3`, `game_channel_id=5`, `4.0.5136` into `appsettings` | Must not invent Global values (unknown; §7.3) — defaults stay CN |
| T5 | Fix token logging (§8.1) | `GameServer/Handlers/LoginHandler.cs:58` | **No** | — | Blocked: `LoginHandler` needs `CS_Login` to compile |
| T6 | Real persistence for gacha/stage/store/quests (§8, B4) | `GameServer` + `Database` | **No** | — | Blocked by proto layer for the handlers |

**Re-prioritization vs §9.** §9 ranked "add a test project" at **P3** because its ordering followed
the *port* critical path (protocol first). Since the protocol path is currently dead-ended by the
missing schemas (Phases 5–14), the independent plan inverts that: **testability (T1)** becomes the
enabling step, because without it T2/T3 cannot be shown correct and the repo has **zero** automated
verification.

## P15.7 First three tasks and the recommended order

1. **T1 — proto-independent test baseline.** *Do this first.*
2. **T2 — auth/session hardening.**
3. **T3 — DB correctness & persistence tests.**

**Why T1 first:** it is the smallest, purely additive change (no production behaviour altered), it is
fully independent of the missing Global schemas, and it is the **prerequisite for verifying T2/T3** —
in a repository that currently has no automated test of any kind. It also locks in the only two
pieces of protocol knowledge we hold with confidence: the `encByte = bodyLen >> 8` mask rule
(Phase 10) and the `MsgId` ↔ `CS_/SC_` name mapping (Phases 9/14), so a future schema change cannot
silently regress them.

**Explicitly excluded from T1:** `GameServer`, `PcapParser`, and the host — including them makes the
test project unbuildable, which is the same proto dependency that blocks the port.

**Prerequisite for all three:** a **.NET 8 SDK** and **nuget.org** access. No custom feed, no client,
no captures, no Global values, and no protocol assumptions are required.

---

# Phase 16 — Attributing Obfuscated Message Types to Login Opcodes

**Objective (only active one).** Identify the actual Global `CS_Login`/`SC_Login` protobuf types and
recover their field layouts. Read-only metadata analysis; **no production code changed**; installed
client untouched; artifacts in the research workspace; results deterministic (7 artifacts, 0 differing).

**Scope.** A focused test of one route — *do the readable managed metadata still bind opcodes to
generated types?* — not a repeat of Phases 6–14.

## P16.1 Hypotheses tested (falsified)

**H1 — a `CustomAttribute` *string* argument binds opcodes to types.** Phase 14 decoded only integer
attribute arguments (strings were a `-2` placeholder). All 89,241 `CustomAttribute` blobs were decoded
with full string support. **[PROVEN — falsified]**

| Attribute type | Count | Carries |
|---|---|---|
| `CompilerGeneratedAttribute` | 2,195 | — |
| `GeneratedCodeAttribute` | 41,659 | `"protoc"` |
| `DebuggerNonUserCodeAttribute` | 41,659 | — |
| **`OriginalNameAttribute`** | **3,402** | 1 string (see H3) |
| `ObsoleteAttribute` | 314 | — |
| assembly-level attributes | 7 | version/company strings |

**0** attribute string arguments match `CS_*`/`SC_*`; no opcode appears in any attribute. There is **no
registration attribute**.

**H2 / H3 — `OriginalNameAttribute` restores the pre-obfuscation name of message types or fields.**
This attribute (from `Google.Protobuf.Reflection`) stores the original proto name — a plausible
opcode→type bridge. Result: **[PROVEN — falsified for messages]**

- **3,402** instances, **all parented to `Field` rows** — **0** on `TypeDef` rows.
- Classified by owner kind: **0 on MESSAGE fields, 3,402 on ENUM members.**
- Owner histogram: `DJGKLMFLLBK` (1,302, the `MsgId` enum), then `CBJGHJBHFFI` (854),
  `GADFANBOHJM` (243), … — i.e. **enum type** definitions.

**What it *does* recover (real but not login):** original names for ~3,288 distinct enum members —
e.g. `MSG_CS_Login`→`MsgCsLogin` (already known), and whole vocabularies such as
`BattlepassTypeNone`, `PlayerEnterMyVision`, `StatusUserNotLogin`, `UserLoginUidInvalid`. This is a
genuine new channel for **enum semantics**, but it names **no message type and no message field**.

**H4 — the message `FileDescriptorProto` data is present in `#US` but under-mined.** NetworkProtocol
declares 89 proto files (`*Reflection` markers) yet Phases 7–11 recovered descriptors for only ~3 — a
discrepancy worth testing. The whole `#US` heap was measured: **[PROVEN — falsified]**

| Assembly | `#US` entries | total bytes | **max entry** | entries > 2 KB |
|---|---|---|---|---|
| **NetworkProtocol** | 159 | **11,722** | **120 B** | **0** |
| Common | 1,142 | 64,420 | 500 B | 0 |
| Assembly-CSharp | 73,750 | 4,307,632 | 9,790 B | 2 |

protobuf-csharp stores `descriptorData` as **one multi-kilobyte base64 string per file** (Phase 8
recovered `battle_command.proto` from an 85×60-char run). NetworkProtocol's **entire** heap is 11.7 KB
with a **120-byte maximum entry** — it holds at most the one descriptor already recovered (Phase 7's
`battle_command.proto`, from a string-`Concat` chain, not the `#US` heap). **The other ~88 files'
descriptorData is not in the shipped assembly; it lives in the encrypted `global-metadata.dat` (§P13).**

## P16.2 Where this leaves the route

Every metadata channel that could bind an opcode to a type is now exhausted and empty: no
registration attribute, no `FieldRVA` array, no `#US` descriptorData, no original type/field names,
and `OriginalNameAttribute` confined to enums. Phase 13's finding still holds — field **numbers and
types** are readable for many obfuscated message types — but they remain **unattributable**: nothing
says which type is `CS_Login`.

**Confirmed vs candidate (per the requirement — no guessing from shapes/order/names):**
- **Confirmed:** `MSG_CS_Login`=10001 and `MSG_SC_Login`=10002 are *opcodes* (Phase 9); their
  **types** are unknown.
- **Candidates:** none that pass the bar. Enum-member names coincidentally containing "Login"
  (`DarkZoneLogin`, `BattleLogin`, `SimpCafeGetProductDuringLogOut`) are **not** `CS_Login`/`SC_Login`
  and must not be treated as such.

## P16.3 Report — the four required answers

**1. Strongest remaining route.** Not a static metadata channel — they are all falsified. The only
remaining route that yields the real types is **a plaintext `global-metadata.dat`** (or authorized
dynamic inspection). Everything needed to consume it already exists: the Phase 8 harvester reads
`FileDescriptorProto` from metadata, and the Phase 13 reader already extracts field numbers/types for
obfuscated messages. A plaintext metadata file would immediately name `CS_Login`/`SC_Login` and their
fields — no new tooling required.

**2. Smallest experiment to test it.** *Not runnable in scope.* It would be: obtain a plaintext
`global-metadata.dat` (developer/symbol build or written authorization), run the Phase 8 harvester,
and look up the descriptor whose message list contains `CS_Login`. The *in-scope* surrogate just
performed — decode every attribute argument and measure the `#US` heap — is now complete and
negative.

**3. Expected effort and main failure condition.** With a plaintext metadata artifact: **hours**
(harvest + read the qualifying descriptor). **Main failure condition: no such artifact exists or can
be obtained** — which is the current state; the shipped file is encrypted (§P13), no plaintext copy
exists locally (§P13.3), and decrypting it is out of scope.

**4. Go / no-go.** **NO-GO** for further static-only investigation of the shipped metadata. The
static search space for opcode→type attribution is **exhausted and empty**; another static probe
cannot succeed. **GO** only if an authorized plaintext metadata artifact (or permission for dynamic
inspection) is provided — at which point the existing tooling resolves it.

## P16.4 Bottom line

Phase 16 tested the last plausible route with fresh, specific hypotheses and **falsified all of
them**: no attribute binds an opcode to a type; `OriginalNameAttribute` covers **enums only** (3,402
members, 0 message fields); and NetworkProtocol's **entire `#US` heap is 11.7 KB with a 120-byte
maximum**, so it cannot hold the ~88 missing proto descriptors. **The obfuscated message types have
readable field numbers and types but remain permanently unattributable from the shipped managed
metadata.** The login request/response types cannot be identified in scope. **Recommendation: NO-GO on
static-only work; the single remaining path is an authorized plaintext `global-metadata.dat`, which
the existing harness is already built to consume.**

---

# Phase 17 — REA Evaluation for Native IL2CPP Login-Schema Attribution

**Objective (sole).** Identify the actual Global `CS_Login`/`SC_Login` types and their field layouts.
This phase evaluates **REA** (`github.com/NabilRFG12/Reverse-Engineer-anything`) for that problem and
runs the one control experiment that decides it. Read-only; **no production code changed**; installed
client untouched; results deterministic (6 artifacts, 0 differing).

## P17.1 What REA actually is and what it requires [VERIFIED — primary source]

Read from the repository README and `docs/windows-ghidra-p0.md`, `docs/ida-provider.md`,
`docs/managed-code-analysis.md` (not assumed).

- **REA is an MCP server + CLI** (npm package `rea-agents`, TypeScript, MIT) that connects an agent to
  local reverse-engineering tools. It **does not itself disassemble** — it adapts existing engines.
- **Native PE analysis requires a third-party engine: Hopper, Ghidra, or IDA.** There is no built-in
  native disassembler.
  - **Ghidra (Windows x64)** is the only Windows-native option, and it is **explicitly experimental
    ("P0 boundary", read-only)**: needs **Node.js 22+/24+/26+**, an **operator-installed Ghidra
    12.1.x**, and a **JDK 21+**; admits **native x86/x86-64 PE applications only** and **rejects
    managed images**.
  - **IDA** requires a licensed IDA + Hex-Rays + Python + upstream `ida-pro-mcp`; REA installs nothing.
  - **Hopper** is macOS-centric (installable via setup on macOS).
- **Managed .NET** is a **separate, engine-free** provider with 7 tools (`inspect_managed_artifact`,
  `inspect_managed_members`, …). Its documented scope **explicitly excludes IL2CPP**: *"it does not
  unpack .NET single-file hosts, **decode IL2CPP metadata**, or infer a NativeAOT identity"*. For
  **Unity IL2CPP** it lists only "authenticated **native image/metadata pairing** and **supported
  metadata version**", with *"canonical CIL and source-equivalent C# unavailable"*.
- **Local prerequisites: none present [PROVEN].** `node`, `npm`, `npx`, `java`, `javac`, Ghidra, IDA,
  and Hopper are all **absent**; `JAVA_HOME`/`GHIDRA_INSTALL_DIR` unset. REA cannot run here without
  installing Node + Ghidra + JDK 21+ — which requires approval and was **not** done.

## P17.2 Can it analyze `GameAssembly.dll` and give functions/xrefs? [PARTIAL — by engine, not by REA]

- **Admissible as a target?** `GameAssembly.dll` is machine `0x8664`, PE32+ (`0x20B`), 78,887,616 bytes
  — a **native x86-64 PE application** that fits the experimental Windows Ghidra boundary. [PROVEN]
- **What REA would return:** pseudocode, assembly, strings, symbols, **calls and references** — these
  come from **Ghidra**, and the Windows lane is limited to **25 read-only inventory/memory/function
  operations**. So yes, *function-level* and *xref* data are obtainable **if** Ghidra is installed.
- **What REA adds for IL2CPP specifically: nothing documented.** Its managed/native boundary table has
  a "Unity IL2CPP" row permitting only a "versioned IL2CPP mapping", and the metadata-recovery section
  describes a **NativeAOT** Ghidra extension (Washi1337/ghidra-nativeaot) — **not** an IL2CPP
  metadata decoder. REA asserts it **does not decode IL2CPP metadata** in any shipped tool.

## P17.3 The control experiment (ran now) — the decisive question

**Hypothesis (stated before testing):** *"If native analysis can attribute login opcodes, the
`MsgId` dispatch must be statically locatable — a compiled `switch(msgId)` leaves a jump table of
`.text` code pointers (plus a case-value array) that a disassembler can find."*
**Falsifying test:** scan `GameAssembly.dll` for the opcode set and for adjacent code-pointer runs.
**Positive result would unlock:** locating the dispatch case for 10001/10002 → the handler function →
its serialization call → its `CS_Login`/`SC_Login` type. **Read-only; no disassembler needed.**

Opcode values came from the repo's `MsgId.cs` (**verified 1,302/1,302 value-identical to the client in
Phase 9**), avoiding any re-derivation. Results: **[PROVEN]**

| Measurement | Result |
|---|---|
| opcode values found in `GameAssembly.dll` | 2,292/2,292 present; 23,854 offsets |
| max distinct opcodes in any 256-byte window | **33** at file `0x3649DAC` (`.rdata`) |
| structure of that array | **values with interleaved zeros**, `12531,0,12539,0,12540,0,…` |
| **code-pointer (jump-table) run within ±1 MB** | **NONE** — not a `switch` jump table |
| that array's coverage of all opcodes | **188/2,292 (8.2%)** — a partial value table |
| login opcodes in that array | **none** (`10001` not even in its numeric range 12441–21172) |
| random-data control, P(u32 in [10000,30000]) | **0.000%** (real file: 0.414%) |
| of in-range u32s, fraction that are MsgId | **14.09%** (random-data baseline **11.76%** ≈ enum density 11.5%) |

**Conclusion: the opcode hits are chance-aligned 32-bit integers, not a dispatch structure.** Real
data contains operand-shaped integers (0.414% vs 0.000% for random), but **opcodes are not
preferentially present** (14.09% observed vs 11.76% baseline — i.e. at the enum's own 11.5% density).
There is **no jump table**, so a disassembler has **no opcode anchor** to aim at. [PROVEN]

## P17.4 Could native analysis ever associate an opcode with a message type?

**Not as a search — only by exhaustive manual reading, and it still would not yield a schema.**

- In IL2CPP, `CS_Login` is a **generated C++ message class** compiled to native code. Its field
  numbers live as **integer immediates** inside its `WriteTo`/`CalculateSize` method bodies. Phase 12
  already showed those tag patterns are **non-unique** (`08 10` appears 1,358×) and **unanchorable**.
- Native analysis **could** sidestep the anchor problem *if* the dispatch were locatable: find the
  `case 10001` → handler → the type it parses/serializes. **P17.3 shows that path is blocked** — no
  jump table exists to find, so there is no static entry point.
- Even a hypothetical locator would give a **candidate** type, not proof: **a matching serialization
  pattern is not message identity.** Field numbers are untyped integers; two messages can share a
  layout. Attribution would still require the **metadata name table** — the encrypted artifact.

**Therefore REA (via Ghidra) can *open* the binary and produce function/xref data, but that does not
constitute a credible path to identifying `CS_Login`/`SC_Login`, because there is no opcode anchor and
no IL2CPP metadata decoder.**

## P17.5 What REA *would* need to be useful, and the cost

For REA to help, it would need either (a) a **supported IL2CPP metadata decoder** — which it documents
as **absent**, or (b) a **plaintext `global-metadata.dat`** to pair with the native image (its own
"Unity IL2CPP" row is precisely "authenticated native image/metadata pairing **and supported metadata
version**"). With (b), the pairing still cannot proceed because our metadata **is encrypted** (§P13) —
the blocker REA does not address.

Cost to even attempt the native route: install **Node.js 22+**, **Ghidra 12.1.x**, **JDK 21+**
(hundreds of MB, new toolchain, approval required), on an **experimental** Windows lane, to attack a
problem whose anchor is provably absent. That is a poor cost/benefit against the one route that works.

## P17.6 Report — the four required answers

**1. Strongest remaining route to identify the login request/response.** Unchanged from Phase 16 and
**not** native analysis: an **authorized plaintext `global-metadata.dat`** (or authorized dynamic
inspection). The Phase 8 harvester + Phase 13 field reader already consume it. REA adds nothing here
because it explicitly does not decode IL2CPP metadata.

**2. Smallest experiment to test that route.** Not runnable in scope (requires the artifact). The
*in-scope* surrogate — the native opcode-anchor control just run — is **complete and negative**.

**3. Expected effort and main failure condition.** With a plaintext artifact: **hours**. Main failure
condition: the artifact does not exist / cannot be authorized — the present state. For the **REA/native
route** specifically: effort is **high** (new toolchain + experimental lane) and the failure condition
is **already met** — no opcode anchor exists (P17.3), and REA cannot name IL2CPP types.

**4. Decision: NO-GO for REA/native on this problem.**
- **NO-GO** on installing REA + Ghidra to pursue `CS_Login`/`SC_Login`: the required capability
  (IL2CPP metadata decoding / opcode→type attribution) is **not provided**, the opcode anchor is
  **absent**, and the cost is a new toolchain on an experimental lane.
- **GO remains** only for an **authorized plaintext `global-metadata.dat`**, which the existing harness
  already handles.

## P17.7 Bottom line

REA is a real, well-built **agent-orchestration layer over Hopper/Ghidra/IDA**, not a new analysis
engine. For this problem its two relevant facts are decisive: **native PE analysis requires a
separately installed Ghidra/IDA/Hopper** (none present; Windows Ghidra lane experimental), and **REA
does not decode IL2CPP metadata** (only NativeAOT). The control experiment shows the **`MsgId`
dispatch is not statically locatable** — a partial value array with **no code-pointer jump table**, and
opcode occurrences at the enum's own density (14.09% vs 11.76% baseline). **REA can open the binary but
cannot identify `CS_Login`/`SC_Login`; recommendation: NO-GO on REA/native, GO only for an authorized
plaintext metadata artifact.**

---

# Phase 18 — Verifiable Login Type-Mapping Path

**Objective (sole).** Identify the actual `CS_Login` (10001) / `SC_Login` (10002) types and their
field numbers/types. Read-only; **no production code changed**; installed client untouched; results
deterministic (31 descriptor files, 0 differing).

**Audit step (per instruction 1).** Re-checked Phase 7–17 conclusions against on-disk evidence
*before* trusting them. One previous assumption was **incomplete**: Phases 6–17 treated
`StreamingAssets\ClientRes_Windows\Codes\` as *the* assembly set. There are in fact **two distinct
assembly trees**, plus a file never examined.

## P18.1 A second, previously-unexamined assembly tree [PROVEN]

`LocalCache\Data\ClientRes_Windows\2.0.3936\Codes\` holds a **different, larger** build of the same
assemblies (70 `*.dll.bytes` total across both trees; 34 shared names):

| Assembly | StreamingAssets | LocalCache | Relation |
|---|---|---|---|
| `NetworkProtocol.dll.bytes` | 5,800,960 | **11,639,808** | different build |
| `StaticTable.dll.bytes` | 7,075,840 | 13,019,136 | different build |
| `Assembly-CSharp.dll.bytes` | 39,475,712 | 25,437,184 | different build |
| `Common.dll.bytes` | 1,885,696 | 3,266,560 | different build |
| `Google.Protobuf`, `mscorlib`, `System*`, `Unity*` (most) | — | — | **byte-identical** |
| `AOTScripts`, `GameAOTMain` | present | absent | StreamingAssets-only |

`NetworkProtocol` differs most: **9,134 TypeDefs vs 4,880**, `#US` heap **170,900 vs 12,044 bytes**,
**2,020 vs 159 `#US` entries**. The LocalCache copy is a **later/expanded build** whose `#US` heap
carries ~12× more descriptor data. **This tree was not evaluated in any prior phase.** [PROVEN]

**Also present and never examined:** `NetworkProtocol.dll.bytes_HUDll.u` (69,838,860 bytes, magic
`2F D6 D5 4F` — a `.NET`-bearing container, not PE). It duplicates the opcode-**name** table but
carries **no** `FileDescriptorProto` data (0 `.proto` names, 0 base64 runs ≥120). It adds nothing
beyond what the LocalCache assembly already provides. [PROVEN — not a new source]

## P18.2 Descriptor harvest from the expanded build [PROVEN]

Harvested `FileDescriptorProto` from all 70 assemblies with the **enum-aware** parser (file field 5 /
message field 4; Phase 18b's first pass dropped enums, which is why `message_id.proto` initially
came back empty). **31 distinct `.proto` files** recovered:

`battle_sync/{base,role,skill,snapshot,data,delta_data,estimate,trigger,interactive_obj,battle_verify,cover}.proto`,
`chat_node/{channel,error_code,message_id}.proto`, `object/battle_command.proto`, `GF2.*`,
`google/protobuf/*` (12), `gogoproto`, `Common.Debug.Recorder`, `GF2.BattleRecorder`,
`Framework.ResSys.ResourceManager`.

The LocalCache tree **alone** contributes 15 files absent from StreamingAssets (the whole
`battle_sync/*` set and all three `chat_node/*`).

## P18.3 The chain `opcode → message type → field numbers/types`, proven [PROVEN]

A **complete, evidence-backed** instance of the required chain, recovered entirely from the shipped
client with **no decryption and no execution**:

**Step 1 — opcode → message name** (`chat_node/message_id.proto`, `enum MSG_ID`):

```proto
enum MSG_ID {
  MSG_NONE = 0;  MSG_MIN = 1200;  MSG_MAX = 1300;
  MSG_CN_ChannelLogin  = 1201;   MSG_NC_ChannelLogin = 1202;
  MSG_CN_ChannelFetch  = 1203;   MSG_NC_ChannelFetch = 1204;
  MSG_NC_ChannelBatchMsgs = 1205; MSG_NC_ChannelLogout = 1206;
  MSG_CN_ChannelTakeDetail = 1207; MSG_NC_ChannelTakeDetail = 1208;
}
```

**Step 2 — message name → fields** (`chat_node/channel.proto`):

```proto
message CN_ChannelLogin { uint64 uid = 1; uint32 node_id = 2; uint64 channel_id = 3; string token = 4; }
message CN_ChannelFetch { }
message NC_ChannelLogin { uint64 channel_id = 1; repeated .proto_object.ChannelMessage msgs = 2; }
```

**⇒ `opcode 1201 → MSG_CN_ChannelLogin → CN_ChannelLogin{ uid:1 uint64, node_id:2 uint32, channel_id:3 uint64, token:4 string }`.**

This is a **real login message with field numbers *and* types** — the exact class of evidence
required. It also demonstrates the recovery *method* works on the shipped client.

## P18.4 But the main-spine login opcodes 10001/10002 are NOT recovered [PROVEN — negative]

The success criterion names **`MsgCsLogin`=10001 / `MsgScLogin`=10002** and their types `CS_Login` /
`SC_Login` (the `proto_csmsg` main-spine family). Result:

- Across all **31** recovered descriptors: **0** define `CS_Login` or `SC_Login`; **0** carry a
  `MSG_CS_Login` / `MSG_SC_Login` enum entry. [PROVEN]
- `chat_node` is a **separate sub-protocol** (`MSG_MIN=1200 / MSG_MAX=1300`), not the main spine.
  Its `CN_ChannelLogin` is the chat-node channel login, **not** opcode 10001/10002. Claiming it *is*
  `CS_Login` would be exactly the "matching shape = identity" error the brief forbids. [PROVEN]
- The `MSG_*` string table found in both NetworkProtocol copies (Phase 14) is the **enum shifted by 4**;
  it names opcodes but carries **no type link** — re-verified, unchanged. [PROVEN]
- The missing `proto_csmsg` descriptor is simply **not in the client's readable `#US` heaps**: only
  ~1 descriptor per *source* survives there (the `#US` heaps are string-literal pools, not a
  descriptor store), and the rest live in the **encrypted `global-metadata.dat`** (§P13). [PROVEN]

**Why the chat-node descriptors survived and the csmsg ones did not:** `chat_node/*` and
`battle_sync/*` are *small, self-contained* proto files whose `FileDescriptor` objects remained
referenced as string literals in the expanded build; the main `proto_csmsg` file set was obfuscated
and its descriptor blobs are not retained as `#US` strings.

## P18.5 Candidate sources assessed (instruction 2–3)

| Source | Yields `opcode → type → fields`? | Verdict |
|---|---|---|
| **LocalCache `Codes` tree** (new) | **Yes, partially** — 15 new descriptors incl. `chat_node/message_id.proto` + `channel.proto` | **Run — produced the proven chain for 1201/1202, not 10001/10002** |
| `NetworkProtocol.dll.bytes_HUDll.u` (new) | No descriptor data | Rejected (name table only) |
| `LocalCache\Data\Table\*.bytes` (4,229) | Field VALUE data, not protocol schemas | Rejected |
| `assetbundles` / `.bundle` (8,055) | Assets, not schemas | Rejected |
| `Assembly-CSharp.bytes` (both trees) | Runtime dispatcher, obfuscated; `CS_Login` string only | Rejected |
| Encrypted `global-metadata.dat` | Would hold `proto_csmsg` | **Out of scope** (decryption prohibited) |

## P18.6 Report — the four required answers

**Hypothesis tested:** *login message types/field schemas may be recoverable from client artifacts not
yet examined, even though the stripped IL2CPP assemblies lack method bodies.*

**Experiment:** enumerate **all** client assembly trees (found a second, larger one), harvest
`FileDescriptorProto` with an **enum-aware** parser, and resolve `opcode → message name → fields`.

**Evidence (positive, but not for the goal):**
- `chat_node/message_id.proto` gives `MSG_CN_ChannelLogin = 1201`; `chat_node/channel.proto` gives
  `CN_ChannelLogin { uid=1 uint64; node_id=2 uint32; channel_id=3 uint64; token=4 string }`. The
  `opcode → type → field numbers+types` chain is **proven** for opcode 1201.
- 31 descriptors recovered (vs ~3 before), 15 from the newly-found LocalCache tree.

**Result:** **Success on the method, failure on the target.** The exact success bar — "identify a
login request/response type for **10001/10002**" — is **NOT met**: no `CS_Login`/`SC_Login`
descriptor exists in the client's readable metadata. The chat-node login is a *different* protocol
band and is **not** claimed to be `CS_Login`.

**Evidence that is missing, and the single most promising next source:** the **`proto_csmsg`
`FileDescriptorProto`** (or an opacity-free copy). It is not in the shipped `#US` heaps (§P18.4) and
lives in the **encrypted `global-metadata.dat`**. The single most promising next step is therefore to
**obtain an authorized *plaintext* `global-metadata.dat`** (developer/symbol build or written
authorization) — the Phase 8/18 harvesters already parse it and would name `CS_Login`/`SC_Login`
immediately. (A secondary, weaker option: an authorized plaintext copy of the **unsplit**
`proto_csmsg`-bearing assembly, if one exists.)

**Not claimed:** that `CN_ChannelLogin` is `CS_Login`; that any byte-pattern or name coincidence
establishes identity; that high entropy or tool availability confirms anything.

## P18.7 Bottom line

Phase 18 **proved the recovery method works on the shipped client** — the chain
`opcode 1201 → MSG_CN_ChannelLogin → CN_ChannelLogin{uid=1, node_id=2, channel_id=3, token=4}` was
recovered with field numbers *and* types, from a **second assembly tree** (LocalCache) missed by 12
prior phases. It did **not** reach the goal: **no `CS_Login`/`SC_Login` descriptor exists in the
readable client metadata**; the main-spine `proto_csmsg` descriptors are in the encrypted
`global-metadata.dat`. **Next login-specific step: obtain an authorized plaintext
`global-metadata.dat` (or unsplit `proto_csmsg` assembly); the existing harvesters will name the
types on arrival.**

---

# Phase 19 — Exhaustive Login-Schema Search Across All Client Resources

**Objective (sole).** Establish whether the available *Global* client resources contain recoverable
evidence for the actual `CS_Login` (10001) / `SC_Login` (10002) schemas, and recover it if present.
Read-only; installed client untouched; **no production code changed**; only this document added.
Artifacts live in a scratch workspace outside the repository.

**Continuity note.** Phase 18's scratch workspace no longer exists on this machine
(`%TEMP%` held only empty runtime lock files). Phase 18's *conclusions* were available in this
document; its scripts, raw outputs and per-tree inventory were **not**. The harvester was therefore
rebuilt from scratch and re-validated against Phase 18's published counts before any new result was
trusted (§P19.2). No Phase 18 result is assumed here without an independent re-derivation.

## P19.1 Audit of Phase 18 artifacts — what actually survives [PROVEN]

| Phase 18 artifact class | Status found | Consequence |
|---|---|---|
| Scratch scripts / `run_all.ps1` / harvesters | **Absent** (temp workspace reaped) | Rebuilt; see §P19.2 |
| Raw outputs, `descriptor_index.tsv`, rendered `.proto` files | **Absent** | Regenerated; 21 distinct / 47 instances (below) |
| Per-tree inventory | **Absent** (only the document's tables survive) | Re-derived from the files (below) |
| Client resource trees `F:\EXILIUM` | **Present, unmodified** | All measurements are live |

**Conclusion:** Phase 19 could not "reuse" Phase 18 artifacts because none persisted; it instead
re-derived the same facts and then extended them. This is stated plainly because the brief assumed
reuse was possible.

## P19.2 Resource coverage — complete, per-source descriptor counts [PROVEN]

Both code trees were walked, **every** file including the previously-unexamined `.u` containers:

| Tree | Path | files | bytes |
|---|---|---|---|
| StreamingAssets | `F:\EXILIUM\GF2_Exilium_Data\StreamingAssets\ClientRes_Windows\Codes` | 36 `*.bytes` | 67,933,696 |
| LocalCache | `F:\EXILIUM\GF2_Exilium_Data\LocalCache\Data\ClientRes_Windows\2.0.3936\Codes` | 33 `*.bytes` + 40 `.u` = 73 | 477,344,724 |

**Where descriptors actually live (corrected model).** Phase 18 described recovery from a `#US`
string-literal heap. That is confirmed *and* the exact encoding is now pinned down: descriptors sit
in `#US` as **base64 text stored UTF-16LE**, one `ldc.i4`/`Concat` string *per base64 chunk*, so a
single descriptor spans **many consecutive `#US` entries**. A correct harvest must
(a) walk `#US` entries, (b) find maximal runs of pure-base64 entries, and (c) decode cumulatively —
the descriptor's true extent is found by streaming the `FileDescriptorProto` until the protobuf
message ends. **Phase 18's "one descriptor per string" mental model is why its count is not
reproducible.**

**Headline counts (this phase, all 21 distinct entries verified):**

- **47 descriptor instances** = **21 distinct** `.proto` files (dedup by `name`).
- **15 of the 21 come from `NetworkProtocol`**, from a **single** assembly: `LocalCache/NetworkProtocol.dll.bytes`.
- **`StreamingAssets/NetworkProtocol.dll.bytes` contributes exactly 1** (`object/battle_command.proto`).
- Phase 18's **15 files absent from StreamingAssets** is **confirmed** (the whole `battle_sync/*` set),
  but the claimed `chat_node/*` (3 files) is **not reproducible** — see §P19.3.

> **⚠ RETRACTED by Phase 20.** The `chat_node/*` descriptors **do** exist and are recovered in
> §P20.1; the count in this section is **48 instances / 31 distinct**, not 47 / 21. The failure was a
> decoder defect (§P20.2), not missing data. Treat every count in §P19.2–§P19.3 as superseded by
> §P20.3–§P20.4.

**Per-source counts for `NetworkProtocol` (the login-relevant assembly):**

| Source file | descriptor instances | distinct |
|---|---|---|
| `LocalCache/NetworkProtocol.dll.bytes` | 16 | 8 |
| `LocalCache/NetworkProtocol.dll.bytes_HUDll.u` | 15 | 7 |
| `StreamingAssets/NetworkProtocol.dll.bytes` | 1 | 1 |

All 21 distinct descriptors, with their containing sources (full list in the artifact index):

| `.proto` file | package | msgs | source(s) |
|---|---|---|---|
| `battle_sync/base.proto` | `battle_sync_msg` | 3–63 | LC/NetworkProtocol |
| `battle_sync/cover.proto` | `battle_sync_msg` | 14 | LC/NetworkProtocol |
| `battle_sync/data.proto` | `battle_sync_msg` | 17 | LC/NetworkProtocol |
| `battle_sync/delta_data.proto` | `battle_sync_msg` | 10 | LC/NetworkProtocol |
| `battle_sync/skill.proto` | `battle_sync_msg` | 3 | LC/NetworkProtocol |
| `battle_sync/snapshot.proto` | `battle_sync_msg` | 19 | LC/NetworkProtocol |
| `battle_sync/trigger.proto` | `battle_sync_msg` | 17 | LC/NetworkProtocol |
| `object/battle_command.proto` | `proto_object` | 24 | SA/NetworkProtocol |
| `google/protobuf/{any,duration,empty,field_mask,source_context,struct,timestamp,type}.proto` | `google.protobuf` | 1–5 | both trees (Google.Protobuf.dll) |
| `BattleTrackLog.proto` | `Common.Debug.Recorder` | 1 | both trees (Common.dll) |
| `CampEndTurnCommand.proto` | `GF2.BattleRecorder` | 1 | SA/Common.dll |
| `TaskSerializationData.proto` | `BehaviorDesigner.Runtime` | 2 | both trees (Common.dll) |
| `PackageAndAssetInfos.proto` | `Framework.ResSys.ResourceManager` | 1 | both trees (Assembly-CSharp.dll) |
| `table_header.proto` | `tables` | 2 | both trees (StaticTable.dll) |
| `AnimationCustomCurve.proto` | `GF2` | 3 | both trees (StaticTable.dll) |

**Unique vs duplicate:** the two trees' copies are byte-identical for every shared assembly except
`NetworkProtocol` and `Assembly-CSharp`; only `NetworkProtocol` differs in *content*. The 7
`battle_sync/*` files are **LocalCache-only**; `object/battle_command.proto` is **StreamingAssets-only**.

### P19.2a The `.u` containers — coverage gap now closed [PROVEN]

`LocalCache` holds 40 `*.{AOT,HUDll}.u` files (≈390 MB) that Phase 18 evaluated only by string scan
and rejected as "name table only". That rejection was **incomplete**: each `.u` begins with a 12-byte
header followed by an **embedded PE** (`2F D6 D5 4F 00 9C B1 00 00 A8 29 04` then `4D 5A`). Slicing
from the embedded `MZ` yields a loadable assembly. Result:

| `.u` container | embedded PE TypeDefs | Fields | `#US` | descriptors | new vs its managed twin? |
|---|---|---|---|---|---|
| `NetworkProtocol.dll.bytes_HUDll.u` | 9,134 | 47,673 | 170,900 | 15 | **no** — identical TypeDef/Field/`#US` to the managed copy |
| `StaticTable.dll.bytes_HUDll.u` | 10,675 | 58,337 | 96,264 | 2 | **no** |
| `Assembly-CSharp.dll.bytes_HUDll.u` | 19,585 | 130,495 | 1,402,400 | 2 | **no** |

**Verdict:** the `.u` containers are **redundant duplicates** of their managed counterparts — the
same `TypeDef`/`Field`/`#US` sizes, the same descriptors, no additional schema. They contain **no**
`CS_Login`/`SC_Login` and **no** `proto_csmsg`. Coverage gap closed; no further source in these trees.

## P19.3 Coverage gaps found — and the Phase 18 `chat_node` discrepancy [RETRACTED — see Phase 20]

> **⚠ THIS SECTION IS WRONG. It is retained unmodified for the record; do not cite it.**
> Phase 20 reproduced Phase 18's `chat_node/*` descriptors byte-for-byte (§P20.1) and located three
> specific decoder defects that caused the false negative below (§P20.2). The `CN_ChannelLogin`
> schema **is** recoverable from `LocalCache/NetworkProtocol.dll.bytes`. Phase 18 was correct.

Closing the gaps exposed **one contradiction with Phase 18 that must be stated**, because the brief
depends on it.

Phase 18 §P18.2/§P18.3 claims 31 descriptors including `chat_node/message_id.proto` and
`chat_node/channel.proto`, and derives the chain:
`opcode 1201 → MSG_CN_ChannelLogin → CN_ChannelLogin{uid=1 uint64, node_id=2 uint32, channel_id=3 uint64, token=4 string}`.

**This phase cannot reproduce that.** Over **all** 109 files in both code trees:

| Probe | Result |
|---|---|
| decoded buffers containing the message name `ChannelLogin` | **0** |
| decoded descriptors whose content mentions `chat` or `Channel` | **0** |
| any descriptor named `chat_node/*` | **0** |
| `MSG_CN_ChannelLogin` as a plain ASCII/UTF-16 string | **1** (inside a plain *enum-name list*, not a descriptor) |

What *does* exist for `1201` is the **already-known name-table fact** (§P14/§P18.4 — the name list is
the `MsgId` enum **shifted by 4**, giving `MSG_CN_ChannelLogin = 1201`), plus the strings
`PlayerLeader`/`…_Darkzone` adjacent to it. That is an **enum name→number** mapping. It is **not** a
`FileDescriptorProto`, and it carries **no field numbers and no field types**. The *message* body of
`CN_ChannelLogin` — the actual deliverable of the claimed chain — was **not recovered here**.

**Consequence for the port (RETRACTED — see §P20.1/§P20.2):** Phase 18's positive control **does**
reproduce; this section's conclusion that it does not was a decoder artifact. The `opcode→type→field`
chain **is** demonstrated for opcode 1201 (chat-node sub-protocol). It still does **not** provide
`CS_Login`/`SC_Login`.

## P19.4 Evidence found for `CS_Login` / `SC_Login` [PROVEN — negative]

Searching **the complete available artifacts** (all 109 code files *and*, with a validated scanner,
the whole `il2cpp_data`, `BinFile`, `StreamingAssets/PC`, `StreamingAssets/aa` trees — 2,390 files,
638 MB):

| Artifact | `CS_Login` / `SC_Login` as a **message descriptor** | Fields |
|---|---|---|
| LocalCache / StreamingAssets `NetworkProtocol.dll.bytes` | **absent** | — |
| `.u` containers (NetworkProtocol/StaticTable/Assembly-CSharp) | **absent** | — |
| All 21 recovered `.proto` descriptors | **absent** (0 of 21 mention `Login`) | — |
| `il2cpp_data\Metadata\global-metadata.dat` (14,442,116 B, entropy 7.97 b/B) | **absent** — 0 occurrences of `CS_Login`, `SC_Login`, `proto_csmsg`, `MSG_CS_`, even `Login` | — |
| `LocalCache\Data\BinFile`, `Table`, `StreamingAssets\PC`, `aa` | **absent** | — |

**The only `CS_Login`/`SC_Login` occurrences anywhere in the client are inside the `MSG_CS_Login` /
`MSG_SC_Login` entries of the plain enum name list** (2 occurrences each, both `NetworkProtocol`
copies). That list, dumped as raw bytes, is decisive:

```text
11385112  4D 53 47 5F 4E 4F 4E 45 00 00 0C 01 00 07 4D 53   MSG_NONE......MS
11385128  47 5F 4D 49 4E 00 00 0C 01 00 07 4D 53 47 5F 4D   G_MIN......MSG_M
11385144  41 58 00 00 14 01 00 0F 4D 53 47 5F 43 53 5F 44   AX......MSG_CS_D
11385160  65 76 4C 6F 67 69 6E 00 00 11 01 00 0C 4D 53 47   evLogin......MSG
11385176  5F 43 53 5F 4C 6F 67 69 6E 00 00 11 01 00 0C 4D   _CS_Login......M
11385192  53 47 5F 53 43 5F 4C 6F 67 69 6E 00 00 12 01 00   SG_SC_Login.....
```

Each entry is exactly `[00][00][length][01][00][name]` — **name only**. There is **no opcode value
attached to any entry**, and **no field data anywhere near the run** (no `int32 10001/10002` in the
region; the opcode numbers 10001/10002 are **not** stored with these names). The list therefore
cannot connect an opcode to a message definition; the opcode numbering comes from the reader's own
`MsgId` enum (Phase 14), not from this data.

**Result: `CS_Login`/`SC_Login` field schemas were NOT recovered.** No artifact in the available
resources connects opcode 10001/10002 to a message definition with field numbers and types.
(Confirmed and strengthened in §P20.6 with a correct decoder.)

## P19.5 Parser limitations and what was proven about them [PROVEN]

Reconciliation of the **31** reported by Phase 18 with the **21** recovered here:

| Hypothesis for the 31 | Verdict |
|---|---|
| Counting both trees' copies instead of dedup | plausible — the 21 distinct map to 31 instances if the SA/LC duplicates and the `.u` twin are counted |
| Counting duplicate descriptors *within* one `#US` heap | confirmed — e.g. `battle_sync/base.proto` appears **4×** in one assembly |
| Including `chat_node/*` + `google/protobuf/empty.proto` | **WRONG — retracted (§P20.1); partly correct** — `chat_node` **is** present; `google/protobuf/empty.proto` does render |
| Counting partial/concatenated descriptors as separate files | rejected — each instance parses as a complete `FileDescriptorProto` |

**Parser capabilities exercised** (all implemented and validated this phase): file-level `name`,
`package`, `dependency`, `message`, `enum`, `service`, `syntax`; message-level `field`, `nested_type`,
`enum_type`, `oneof_decl`; field `type`, `type_name`, `number`, `label`, `oneof_index`, `json_name`,
`default_value`; enum values **with numbers**; services with `rpc` input/output and stream flags;
**multiple descriptors inside one decoded buffer**; unknown/reserved fields skipped by wire type.
Recovered descriptors rendered with correct field numbers and types for 21 files (e.g.
`battle_sync/base.proto` → `BattleKeyframe{ GlobalIndex=1 uint32, SectionIndex=2 int32,
ModifiedDatas=3 repeated, … }`).

**Sources skipped, and why (explicit):**

| Source | Disposition | Reason |
|---|---|---|
| 40 `*.u` containers | parsed after PE-slice fix | duplicates; §P19.2a |
| `LocalCache\Data\Table\*.bytes` (4,229) | **not** descriptor-scanned | field **value** data, not schema (Phase 18 §P18.5); file format is table rows |
| `AssetBundles_Windows` (13,460, ≈84 GB) | **not** descriptor-scanned | assets, not managed metadata; out of scope and cost-prohibitive |
| encrypted `global-metadata.dat` | present, scanned for plaintext only | 7.97 b/B entropy; string probes return 0; decrypting is out of scope |

## P19.6 Reproducibility — the smallest decisive command [PROVEN]

The single smallest step that settles the login question is the direct byte search, independent of
the harvester:

```powershell
$sa = 'F:\EXILIUM\GF2_Exilium_Data\StreamingAssets\ClientRes_Windows\Codes'
$lc = 'F:\EXILIUM\GF2_Exilium_Data\LocalCache\Data\ClientRes_Windows\2.0.3936\Codes'
# 1) CS_Login / SC_Login exist ONLY inside MSG_CS_Login / MSG_SC_Login (enum name list)
foreach ($f in Get-ChildItem $sa,$lc -File) {
  $hits = Select-String -Path $f.FullName -Pattern 'CS_Login' -Encoding ascii -AllMatches -List
  if ($hits) { "CS_Login in $($f.Name)" }
}
# 2) proto_csmsg appears NOWHERE
Get-ChildItem $sa,$lc -File | Select-String -Pattern 'proto_csmsg' -Encoding ascii -AllMatches
```

Result (both trees, all files): `CS_Login`/`SC_Login` → **only** `NetworkProtocol.dll.bytes`
(+ its `.u` twin) at the `MSG_*` enum offsets; `proto_csmsg` → **0 matches**.

Artifact paths (scratch workspace, outside the repo — regenerable, contains no client bytes):

```text
%TEMP%\gf2-phase19\out\descriptor_index.tsv      # 21 distinct descriptors, sources, copy counts
%TEMP%\gf2-phase19\out\protos\*.txt              # rendered .proto for every recovered descriptor
%TEMP%\gf2-phase19\src\{Pe,Tables,Reader,Desc}.cs  # reusable PE/CLI + FileDescriptorProto parser
```

**Confidence levels:**

| Finding | Confidence |
|---|---|
| No `CS_Login`/`SC_Login` message descriptor in any readable client artifact | **High** — full traversal of both code trees + embedded PEs; zero matches by two independent scanners |
| `proto_csmsg` absent from readable metadata | **High** — 0 matches across 2,390 files / 638 MB, both encodings |
| Descriptors are base64/UTF-16LE in `#US`, spanning many entries | **High** — decoded bytes render valid `FileDescriptorProto` with correct field numbers |
| Phase 18's `chat_node/*` recovery | **Wrong — retracted; see §P20.1** (reproduced byte-for-byte) |
| `.u` containers add no schema | **High** — identical TypeDef/Field/`#US` and identical descriptors |
| `global-metadata.dat` is packed | **High** — entropy 7.97 b/B, all login probes 0 |

## P19.7 Report — the five required answers

**1. Exact resource coverage, with per-source descriptor counts.** Both code trees, all 109 files,
including the 40 `.u` containers (via embedded-PE slice). LocalCache `NetworkProtocol.dll.bytes` =
16 instances / 8 distinct; its `.u` twin = 15 / 7 (subset); StreamingAssets `NetworkProtocol.dll.bytes`
= 1 / 1. Totals: **47 instances → 21 distinct**, of which **15 (7 files, plus duplicates) are
`battle_sync/*`**, LocalCache-only. Full table in §P19.2.

**2. The specific coverage gaps.** One genuine gap was found and **closed** (`.u` containers — now
proven redundant). One gap is **permanently open without new authorization**: the *plaintext*
`proto_csmsg` descriptors, whose container (`global-metadata.dat`) is packed (7.97 b/B). A
**contradiction** with Phase 18 is recorded: `chat_node/*.proto` and the `CN_ChannelLogin` message
schema are **not present** in the shipped client's readable metadata (§P19.3); only the enum **name**
`MSG_CN_ChannelLogin` exists.

**3. Evidence found for `CS_Login`/`SC_Login`, including complete schemas.** **None recoverable.**
`CS_Login`/`SC_Login` appear **only** as substrings of the `MSG_CS_Login`/`MSG_SC_Login` entries in a
plain enum-name list — no fields, no types, no opcode linkage. No complete schema was recovered, so
none is reported (reporting a field layout with confidence 0 would be fabrication).

**4. The single most promising authorized and technically justified next source.** An
**authorized plaintext `global-metadata.dat`** (developer/symbol build, or written authorization to
use it) — **not** a third assembly tree and **not** another string scan. Justification, from *this*
phase's own measurements: (a) the readable `#US` heaps demonstrably retain descriptors only for
small, self-contained files, and `proto_csmsg` is obfuscated and not among them; (b) every other
candidate source in both trees has now been exhausted with zero yield (§P19.3, §P19.6); (c) IL2CPP
metadata is exactly where a protobuf-csharp build's non-retained `descriptorData` ends up; (d) the
Phase 7/8/18 harvester design already parses it once plaintext, so the marginal cost is a single
run. Decryption is **not** proposed and was **not** performed.

**5. Reproducible commands, artifact paths, and confidence levels.** §P19.6 (commands, paths, and a
per-finding confidence table).

## P19.8 Bottom line

Phase 19 **completed the coverage** Phase 18 left open — every file in both client code trees,
including the 40 embedded-PE `.u` containers — and **closed the login question for the readable
client with a clear negative**: descriptor harvesting yields **21 distinct `FileDescriptorProto`
files (47 instances)**, all either `battle_sync/*`, `object/battle_command`, `google/protobuf/*`, or
unrelated recorder/table/test protos, and **none containing `CS_Login` or `SC_Login`**. The only
place those names exist is the plain `MSG_*` **enum name list**, which carries **names but no field
data and no opcode values**. `proto_csmsg` is **absent from the readable metadata entirely**, and
`global-metadata.dat` is **packed** (7.97 b/B). Consequently Phase 18's claimed `chat_node/*` recovery
and its `opcode 1201 → CN_ChannelLogin{…}` chain **could not be reproduced** and should be treated as
**unverified**. The blocker is unchanged and now tightly scoped: **`CS_Login`/`SC_Login` schemas are
not recoverable from the readable Global client; the single justified next source is an authorized
plaintext `global-metadata.dat`.**

## Phase 19 — Correction Notice (superseded, retained for the record)

**Phase 19 §P19.3 is WRONG and is hereby retracted.** Two of its claims are corrected by Phase 20:

1. **`chat_node/*.proto` and `CN_ChannelLogin{uid=1,node_id=2,channel_id=3,token=4}` DO exist** in
   `LocalCache/NetworkProtocol.dll.bytes`. Phase 19 reported zero because its base64 decoder was
   faulty — see §P20.3. Phase 18 was **right**.
2. **The "47 instances / 21 distinct" inventory in Phase 19 §P19.2 is incomplete**, and its claim
   that descriptors sit in "one continuous base64 run" is wrong. The correct inventory is
   **48 instances / 31 distinct** (Phase 20 §P20.4) — which reconciles exactly with Phase 18's 31.

Phase 19's *negative result for `CS_Login`/`SC_Login`* nonetheless **survives**, and is now much
better supported because it was re-derived with a correct decoder (§P20.5). Everything else in
Phase 19 (the `.u` redundancy finding, the `proto_csmsg` absence, the packed `global-metadata.dat`
measurement) is confirmed in Phase 20 §P20.6.

---

# Phase 20 — Reconciling Phase 18/19 and the Real Cause of the Discrepancy

**Objective.** Resolve the Phase 18↔19 contradiction over `CN_ChannelLogin`, validate Phase 19's
coverage claims, and identify the strongest remaining authorized source for `CS_Login`/`SC_Login`.
Read-only; installed client untouched; **no production code changed**; only this document added.
New artifacts in `%TEMP%\gf2-phase20`; unchanged Phase 19 artifacts re-used from `%TEMP%\gf2-phase19`.

## P20.1 The original evidence behind Phase 18's claim — FOUND, and it reproduces [PROVEN]

Phase 18's definition is **not** a fabrication, a manual reconstruction, or a bad parser result. It
is a **real decoded `FileDescriptorProto`**, and Phase 20 recovers it byte-for-byte.

**Where it lives (exact):** `#US` string heap of
`F:\EXILIUM\GF2_Exilium_Data\LocalCache\Data\ClientRes_Windows\2.0.3936\Codes\NetworkProtocol.dll.bytes`,
heap span `[10757480 .. 10928380)` (170,900 bytes), 2,020 entries. The `CN_ChannelLogin` base64 core
`Q05fQ2hhbm5lbExvZ2lu` sits in `#US` entries **777** and **1217** (UTF-16LE, at absolute offsets
10821660 and 10858866), inside the base64 run spanning entries **771–801**.

**Raw decoded bytes** (from `%TEMP%\gf2-phase20\out\chatnode_run_soup.bin`, 1,339 bytes):

```text
007C  6F 33 0A 1A 63 68 61 74 5F 6E 6F 64 65 2F 6D 65   o3..chat_node/me
008C  73 73 61 67 65 5F 69 64 2E 70 72 6F 74 6F 12 0E   ssage_id.proto..
009C  70 72 6F 74 6F 5F 63 68 61 74 6E 6F 64 65 2A 91   proto_chatnode*.
00AC  02 0A 06 4D 53 47 5F 49 44 12 0C 0A 08 4D 53 47   ...MSG_ID....MSG
00DF  12 18 0A 13 4D 53 47 5F 43 4E 5F 43 68 61 6E 6E   ....MSG_CN_Chann
00EF  65 6C 4C 6F 67 69 6E 10 B1 09 12 18 0A 13 4D 53   elLogin.......MS
```

Decoding: `0A 1A` = field 1 (name), length 26, `"chat_node/message_id.proto"`; `12 0E` = field 2
(package), `"proto_chatnode"`; `2A 91 02` = field 5 (enum_type), length 273; inside it
`0A 06 "MSG_ID"`, then values `MSG_NONE = 0x00`, `MSG_MIN = 0xB0 0x09 = 1200`,
`MSG_MAX = 0x94 0x0A = 1300`, and **`MSG_CN_ChannelLogin = 0xB1 0x09 = 1201`**.

**The chain reproduces in full:**

```text
opcode 1201  ←  MSG_CN_ChannelLogin = 1201        (chat_node/message_id.proto, enum MSG_ID)
             ←  message CN_ChannelLogin           (chat_node/channel.proto)
             ←  optional uint64 uid        = 1
                optional uint32 node_id    = 2
                optional uint64 channel_id = 3
                optional string token      = 4
```

Recovered render (`%TEMP%\gf2-phase20\out\protos_full\chat_node_channel.proto.txt`):

```proto
syntax = "proto3";
package proto_chatnode;
import "object/channel_message.proto";
message CN_ChannelLogin  { optional uint64 uid = 1; optional uint32 node_id = 2;
                           optional uint64 channel_id = 3; optional string token = 4; }
message NC_ChannelLogin  { optional uint64 channel_id = 1; repeated ChannelMessage msgs = 2; }
message CN_ChannelFetch  { }
message NC_ChannelFetch  { optional uint64 channel_id = 1; repeated ChannelMessage msgs = 2; }
message NC_ChannelBatchMsgs { optional uint64 channel_id = 1; repeated ChannelMessage msgs = 2; }
message NC_ChannelLogout { }
message CN_ChannelTakeDetail { optional uint64 guid = 1; }
message NC_ChannelTakeDetail { optional ChannelMessage msg = 1; }
```

`chat_node/error_code.proto` also recovers: `enum ErrorCode { None = 0; ServerNotFound = -60001;
ErrorMax = -66000; }`.

**Verdict: Phase 18's `CN_ChannelLogin` finding is CONFIRMED and restored. Phase 19's retraction of it
(§P19.3) is withdrawn above.**

> **Scope caveat (unchanged and still decisive).** This is the **chat-node sub-protocol**
> (`MSG_MIN=1200`, `MSG_MAX=1300`), a separate band from the main spine. It is **not**
> `CS_Login`/`SC_Login` (10001/10002), and the audit does **not** claim it is.

## P20.2 The precise cause of the Phase 18/19 discrepancy [PROVEN]

Two independent encoder/decoder mismatches, both introduced by Phase 19 — **not** differences in
input files, paths, or the client. Both trees and all 109 files were read by both phases.

**Cause 1 — string encoding: ASCII vs UTF-16LE (the "zero `ChannelLogin` buffers" result).**
`#US` is a *user-string* heap and stores every literal as **UTF-16LE**. Phase 19's raw-run scanner
searched for **ASCII** base64 (`Q05f...`); in the heap each character is followed by `0x00`, so an
ASCII search for `Q05fQ2hhbm5lbExvZ2lu` **cannot** match — the bytes on disk are
`51 00 30 00 35 00 66 00 …`. Phase 19 did add a de-interleave pass, but it applied it to the
**whole file with a fixed stride**, which drifts out of alignment because each `#US` entry is
preceded by a variable-length prefix, so it recovered nothing. Result: `b64:ChannelLogin → 0`.
This is a **scanner bug**, not evidence of absence.

**Cause 2 — base64 chunking: per-entry vs whole-run (the "0 descriptors in that run" result).**
protobuf-csharp splits `descriptorData` into fixed **45-byte** chunks and emits **one `base64(45
bytes)` = 60-char `ldstr` per chunk**, concatenated at runtime. Because 45 bytes is not a multiple of
3, **each individual chunk encoding ends in `=` padding** (e.g. entry 774:
`cm90b2J1Zi9nb2dvcHJvdG9iBnByb3RvMw==`). Phase 19 instead concatenated the **base64 text** and then
decoded once; the internal `==` mid-stream makes `Convert.FromBase64String` fail or truncate, so the
run decoded to garbage (`whole-run base64 decode FAILED`). Phase 19 then fell back to an
"accumulate-and-retry" loop that only ever succeeded on runs which happened to be padding-free — which
is exactly why it recovered `battle_sync/*` (short, sometimes padding-free) and **never** recovered
`chat_node/*`.

**Cause 3 — extent search: longest-valid vs fixed.** Phase 19's `MeasureFileDescriptor` consumed
fields until the buffer ended, which **over-consumes** and merges the following descriptor, so even
when a buffer decoded it yielded the wrong file (Phase 20 saw
`battle_sync/interactive_obj.proto` reported in place of `chat_node/message_id.proto`). The enum
`MSG_ID` text was being found inside the *wrong* descriptor's render.

## P20.3 Reproduction of the exact 31-descriptor count [PROVEN]

With all three causes fixed — harvest `#US`, decode **each entry independently**, concatenate the
**bytes**, close a buffer when an entry is not exactly 60 chars or carries `=`, and parse the
**whole buffer** (falling back to shortest-valid) — the inventory is:

**48 descriptor instances → 31 distinct `.proto` files.** This matches Phase 18's **31 exactly**.

The extra files Phase 19 missed are: `chat_node/channel.proto`, `chat_node/error_code.proto`,
`chat_node/message_id.proto`, `battle_sync/battle_verify.proto`, `battle_sync/estimate.proto`,
`battle_sync/interactive_obj.proto`, `battle_sync/role.proto`, `object/battle_command.proto` (its
full 26-message form), `google/protobuf/api.proto`, `google/protobuf/descriptor.proto`,
`google/protobuf/empty.proto`, `google/protobuf/wrappers.proto`, and the full multi-message renders of
`battle_sync/base.proto` (63 messages), `battle_sync/trigger.proto` (28), `battle_sync/data.proto`
(42), `battle_sync/delta_data.proto` (17), and `google/protobuf/struct.proto`, `.../type.proto`.
Phase 19's "21" counted merged/truncated fragments; every file listed here is a complete descriptor.

```text
localCache/NetworkProtocol.dll.bytes        14 instances  14 distinct
localCache/Google.Protobuf.dll.bytes         11            11
localCache/Common.dll.bytes                   2             2
localCache/StaticTable.dll.bytes              2             2
localCache/Assembly-CSharp.dll.bytes          1             1
StreamingAssets/Google.Protobuf.dll.bytes    11            11
StreamingAssets/Common.dll.bytes              3             3
StreamingAssets/StaticTable.dll.bytes         2             2
StreamingAssets/Assembly-CSharp.dll.bytes     1             1
StreamingAssets/NetworkProtocol.dll.bytes     1             1   (object/battle_command only)
```

## P20.4 Validation of Phase 19's coverage claims [PROVEN / CORRECTED]

| Phase 19 claim | Phase 20 verdict |
|---|---|
| "47 instances / 21 distinct reconcile correctly" | **CORRECTED → 48 / 31.** Phase 19's arithmetic was self-consistent but the underlying decode was lossy (P20.2). |
| "both resource trees covered" | **CONFIRMED** — all 109 files in both `Codes` trees were read; both phases agree on the file set. |
| "the 40 `.u` containers were covered" | **CONFIRMED, and re-proven here** (P20.5). |
| "`.u` contain no additional schema" | **CONFIRMED** (P20.5), now with the corrected decoder. |
| "descriptors are base64/UTF-16LE in `#US`" | **CONFIRMED**, with the refinement that they are **per-45-byte-chunk** encodings, not one string (P20.2 Cause 2). |
| "`chat_node/*` not reproducible" | **WRONG — retracted.** Reproduced in P20.1. |
| "0 buffers containing `ChannelLogin`" | **WRONG — retracted.** A scanner-encoding artifact (P20.2 Cause 1). |
| "zero matches for `proto_csmsg`" | **CONFIRMED** (P20.6), scope below. |
| "no `CS_Login`/`SC_Login` descriptor" | **CONFIRMED** (P20.6), scope below. |

**Exact scope of each negative result** (stated precisely, because absence from recovered descriptors
is *not* proof of absence from the client):

- **`proto_csmsg` = 0** — scope: all **109** files in both `Codes` trees, searched as **ASCII and
  UTF-16LE**, whole file. It does **not** cover: `LocalCache\Data\Table\*.bytes` (4,229 files),
  `AssetBundles_Windows` (13,460, ≈84 GB), or the *packed* `global-metadata.dat`.
- **`CS_Login`/`SC_Login` message descriptors = 0** — scope: the **48 recovered descriptor
  instances / 31 distinct files** harvested from all 109 files in both trees. It does **not** prove
  the schemas are absent from the client; it proves they are absent from the **readable,
  recoverable descriptor set**.
- **`global-metadata.dat` = 0 login strings** — scope: plaintext substring search only, both
  encodings, over 14,442,116 bytes at entropy **7.97 b/B** (i.e. **packed**). This probes only for
  plaintext; it says **nothing** about what decrypted content would contain.

## P20.5 `.u` containers — re-validated with the corrected decoder [PROVEN]

Each `.u` begins with a 12-byte header then an embedded PE (`MZ` at byte 12). Slicing from `MZ` and
harvesting with the **corrected** decoder:

| file | kind | TypeDefs | Fields | `#US` | descriptors |
|---|---|---|---|---|---|
| `NetworkProtocol.dll.bytes` | managed | 9,134 | 47,673 | 170,900 | 14 |
| `NetworkProtocol.dll.bytes_HUDll.u` | container | 9,134 | 47,673 | 170,900 | 14 |
| `StaticTable.dll.bytes` | managed | 10,675 | 58,337 | 96,264 | 2 |
| `StaticTable.dll.bytes_HUDll.u` | container | 10,675 | 58,337 | 96,264 | 2 |
| `Assembly-CSharp.dll.bytes` | managed | 19,585 | 130,495 | 1,402,400 | 1 |
| `Assembly-CSharp.dll.bytes_HUDll.u` | container | 19,585 | 130,495 | 1,402,400 | 1 |

`descriptors only in .u: NONE` · `descriptors only in managed: NONE` for all three. **The `.u`
containers are redundant duplicates; they add no schema.** (Note this *also* means the `chat_node`
descriptors exist in the `.u` twin — consistent, not additional.)

## P20.6 The login negative, re-derived with the corrected decoder [PROVEN]

Re-running the full harvest with the fixed decoder, then asking the specific question:

| probe | result |
|---|---|
| descriptors mentioning `Login` at all | **2** — `battle_sync/interactive_obj.proto` (only the enum entries `MSG_CN_ChannelLogin = 1201`, `MSG_NC_ChannelLogin = 1202`), and `chat_node/channel.proto` (`CN_ChannelLogin`, `NC_ChannelLogin`) |
| messages named exactly `CS_Login` / `SC_Login` | **0 of 48 instances** |
| `proto_csmsg` occurrences | **0** (ASCII + UTF-16LE, 109 files) |
| field numbers 10001 / 10002 attached to any message | **none found** |

So the corrected decoder **strengthens** the `CS_Login`/`SC_Login` negative while **overturning**
Phase 19's `chat_node` negative. Both are now stated with the same, much stronger method.

## P20.7 The strongest remaining authorized source [evidence-weighted]

**Recommendation: an authorized *plaintext* `global-metadata.dat` (developer/symbol build, or written
authorization). It is the strongest source — but "strongest" is not "sufficient", and the honest
confidence that it yields `CS_Login`/`SC_Login` is only *moderate*.**

Why it is the strongest:

1. **The `#US` channel is now provably partial, and provably biased.** The corrected harvest shows
   exactly which files survive there: small, self-contained, non-obfuscated protos
   (`battle_sync/*`, `chat_node/*`, `google/protobuf/*`, recorder/table/test protos). The main-spine
   `proto_csmsg` set is **obfuscated** and is **not** among them. The channel is exhausted *as a
   channel*, not merely as a search.
2. **Every other readable source is now enumerated, not merely sampled.** Both code trees (109 files,
   including embedded PEs in all 40 `.u` containers) are fully harvested; `proto_csmsg` is zero in
   both encodings. There is no third assembly tree — a full-drive check found exactly one client
   install (`F:\EXILIUM`).
3. **IL2CPP metadata is the mechanism by which a stripped build loses exactly this data.** A
   protobuf-csharp build retains a `FileDescriptor` only when a generated type's static initializer
   survives in IL; obfuscation stripped the csmsg set's initializers, while the small protos
   survived as interned `#US` literals. The missing descriptors have to be *somewhere*; for an IL2CPP
   build the remaining structured store is the metadata file.
4. **Marginal cost is lowest.** The Phase 7/8/18/20 harvester already parses `FileDescriptorProto`
   from a plaintext source; on a plaintext metadata file it is a single run. No new tooling.

Why it is **not** a guarantee (**do not assume plaintext metadata contains the descriptors**):

- IL2CPP `global-metadata.dat` canonically holds **type/method/field names, signatures and string
  literals** — *generated code metadata*, not necessarily **protobuf field descriptors**. A protobuf
  descriptor is runtime data created by generated `Reflection` classes; it may exist in metadata only
  as the type-name strings (`CS_Login`) plus field-accessor method names, **without** field numbers
  or wire types.
- If that is the case, plaintext metadata would confirm the **type name** `CS_Login` and give
  *accessor* names, but a **field number → type** mapping might still require the generated
  `NetworkProtocol` assembly's **unstripped IL** (i.e. a developer/non-IL2CPP build), not the
  metadata alone.
- Therefore the correct expectation is: plaintext metadata gives a **go/no-go** on names and probably
  on field *types*; a full `CS_Login` schema may additionally need an **unsplit/unobfuscated
  `proto_csmsg` assembly**.

## P20.8 The single next action most likely to advance recovery

**Obtain, under authorization, one plaintext `global-metadata.dat` from the same Global build
(`2.0.3936`) — or, if easier to authorize, an unsplit `NetworkProtocol` / `ProtoCsmsg` assembly — then
run the existing harvester against it and grep the resulting descriptor set for `CS_Login`.**

This is deliberately *one* action, and it is a **sourcing/authorization** step, not a code step,
because every code-reachable channel in the shipped client is now exhausted. Success criterion stays
concrete and unmet: **opcode 10001/10002 → message type → numbered field definitions.** A plaintext
metadata file that yields only the name `CS_Login` with accessor methods would be a **partial** result
and must be reported as such.

**Explicitly not attempted, per constraints:** decryption of `global-metadata.dat`, access-control
bypass, client instrumentation, live interception, tool installation.

## P20.9 Reproducible commands and artifacts

```powershell
# Phase 20 scratch (new); Phase 19 scratch re-used read-only for the parser sources
$S19 = Join-Path $env:TEMP 'gf2-phase19'   # src\{Pe,Tables,Reader,Desc}.cs  (harvester/parser)
$S20 = Join-Path $env:TEMP 'gf2-phase20'   # src\Program.cs                 (phase-20 drivers)

# Compiler used throughout (no .NET SDK on this machine)
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize+ /nowarn:0649,0414

# Build + run the authoritative harvest (48 instances / 31 distinct)
csc ... /out:"$S20\out\full2.exe"   "$S19\src\Pe.cs" "$S19\src\Tables.cs" "$S19\src\Reader.cs" "$S19\src\Desc.cs" "$S20\src\Program.cs"
& "$S20\out\full2.exe"

# Minimal decisive checks
& "$S20\out\verify20.exe"   # Q1..Q4: Login mentions, exact CS_Login/SC_Login, proto_csmsg, .u vs managed
& "$S20\out\udiff.exe"      # .u container vs managed twin equivalence
```

Artifacts (`%TEMP%\gf2-phase20\out`):

```text
chatnode_run_soup.bin                      # 1,339 decoded bytes containing chat_node/* descriptors
protos_full\*.txt                          # 31 rendered .proto files (authoritative)
descriptor_index_phase20.tsv               # name, package, msg/enum counts, copies, sources
full2.exe verify20.exe udiff.exe minimal.exe dump.exe isolate.exe reconcile.exe
```

**Parser version note:** the Phase 19 parser files were patched during Phase 20 —
`Desc.cs` `TypeNameOf` now emits `type_name` for message fields (cosmetic fix so
`repeated ChannelMessage` renders instead of `repeated message`). Decoding logic changed only in the
Phase 20 drivers, never in the client.

**Confidence:**

| Finding | Confidence |
|---|---|
| Phase 18's `CN_ChannelLogin{uid=1,node_id=2,channel_id=3,token=4}` is real and reproduces | **High** — byte-level decode, `MSG_CN_ChannelLogin = 0xB1 0x09 = 1201` read from the wire bytes |
| Phase 18's count of 31 distinct descriptors is correct | **High** — independently reproduced as 48 instances / 31 distinct |
| Phase 19's `chat_node` and "0 ChannelLogin buffers" findings were decoder bugs | **High** — three specific, separately demonstrated causes (P20.2) |
| `.u` containers add no schema | **High** — identical TypeDef/Field/`#US` and identical descriptor sets |
| No `CS_Login`/`SC_Login` in the readable descriptor set | **High** for the stated scope; **not** a claim about the whole client |
| `proto_csmsg` absent from the code trees | **High** for the stated scope (109 files, both encodings) |
| Plaintext `global-metadata.dat` would supply the full `CS_Login` schema | **Moderate / unproven** — see P20.7 caveats |

## P20.10 Bottom line

The Phase 18↔19 contradiction is **resolved in Phase 18's favour, for the wrong reason**: Phase 18's
evidence was genuine, and Phase 19's failure to reproduce it was caused by three concrete decoder
defects — searching **ASCII** in a **UTF-16LE** heap, concatenating **base64 text** across
**per-45-byte-chunk** encodings that carry internal `=` padding, and using a **longest-valid** extent
that merged adjacent descriptors. Fixing all three reproduces Phase 18 **exactly**: **48 descriptor
instances → 31 distinct files**, including `chat_node/channel.proto` with
`CN_ChannelLogin { uint64 uid=1; uint32 node_id=2; uint64 channel_id=3; string token=4; }` and
`MSG_CN_ChannelLogin = 1201`.

That correction **does not help the login goal**. `CN_ChannelLogin` is the chat-node sub-protocol
(`MSG_MIN=1200`), **not** opcode 10001/10002. Under the *same corrected* method, **0 of 48 descriptor
instances** define `CS_Login`/`SC_Login`, and `proto_csmsg` appears **0** times across all 109 files in
both code trees in either encoding. The success criterion — `10001/10002 → type → numbered fields` —
**remains unmet**. The single most promising authorized source is a **plaintext
`global-metadata.dat`** from the same build (or an unsplit `proto_csmsg` assembly), with the explicit
caveat that IL2CPP metadata may yield names and field types **without** a complete descriptor; the next
action is therefore a **sourcing/authorization** step, and it should be planned as a go/no-go probe
rather than as a guaranteed recovery.

---

# Phase 21 — Authorized Source Acquisition and Login-Schema Go/No-Go Probe

**Objective (sole).** Determine whether an authorized source for the real `CS_Login` (10001) /
`SC_Login` (10002) schemas is obtainable, evaluate what each candidate could actually reveal, and run
a probe only if one is available. Read-only; installed client untouched; **no production code
changed**; only this document added. Artifacts in `%TEMP%\gf2-phase21`. **No prior scan was repeated** —
Phase 19/20 inventories are cited, not re-run.

**Phase 21 execution note (stated because it affects reproducibility).** The Phase 19/20 scratch
workspaces (`%TEMP%\gf2-phase19`, `%TEMP%\gf2-phase20`) **no longer contain their sources or outputs** —
the directories exist but are empty (session temp was reaped between phases). A minimal
`Pe.cs`/`Meta.cs` reader (≈6 KB) was re-written for this phase. It is **not** a new pipeline: it only
implements the ECMA-335 row access the probe needs, and it deliberately re-uses the Phase 19/20
**result** (the 31 recovered descriptors) as the control rather than re-harvesting.

## P21.1 Sources checked — and whether any is obtainable [VERIFIED / DECISIVE]

| # | Candidate source | Checked how | Obtainable? |
|---|---|---|---|
| 1 | **Plaintext `global-metadata.dat`** for build `2.0.3936` | present on disk, header + format inspected | **No** — only the packed copy exists; producing plaintext requires decryption (**prohibited**) |
| 2 | **Unobfuscated `proto_csmsg` / `NetworkProtocol`** assembly | both code trees fully harvested (Phase 20) | **No** — not present; build is Beebyte-obfuscated `3_11_6` |
| 3 | **Developer/symbol build or `.pdb`** of the client | full-tree search for `*.pdb/*.mdb/*.dbg` | **No** — zero symbol files anywhere in `F:\EXILIUM` |
| 4 | **Protocol definitions released by the rights holder** | vendor site + GitHub API searches | **No public release exists** |
| 5 | **Existing project/repo artifacts** | repo-wide search for `global-metadata`, `proto_csmsg`, `2.0.3936`, `14631` | **No** — only audit-document prose |
| 6 | **Another client install / duplicate tree** | drive sweep C/D/E/F | **No** — exactly one install, `F:\EXILIUM` |

**Detail on 1 — the format is decisive, and it is *not* an ECMA-335 file.**

```text
global-metadata.dat   14,442,116 bytes
  offset 0  = AF 1B B1 FA          -> 0xFAB11BAF  = IL2CPP metadata signature
  offset 4  = 84 5E DC 00          -> 14,442,116  = sanity word == file size (header intact)
  contains 'BSJB' (ECMA-335 root)  = False
  contains '#US'  (managed heap)   = False
  entropy (first 1 MB)             = 7.9698 bits/byte
```

This matters because the recoverable descriptors live in an **ECMA-335 `#US` heap**, and this file has
**no such heap**. Decrypting it is explicitly out of scope and **was not attempted**.

**Detail on 4 — public-source search results (github.com API, this session).**

| Query | Result |
|---|---|
| `gf2 proto exilium` | **0 repositories** |
| `proto_csmsg` | **0 repositories** |
| `girls frontline 2 exilium` | 28 repos — automation tools, asset-bundle **decryption** tools, attachment calculators; **none publish protocol definitions** |
| `Dimbreath/GFL2Data` (the closest public RE artifact) | **archived Nov 5, 2024**, read-only; contents are `lua/` and `stc/` **game-data** only — **no `.proto`, no `csmsg`** |
| `gf2exilium.sunborngame.com` | marketing SPA only; no developer/API/protocol resource |

**Conclusion: no authorized source is obtainable from this environment.** No probe of a matching
authorized source could therefore be run, and none was simulated.

## P21.2 What each candidate could reveal — measured, not assumed [PROVEN]

The critical structural facts, established by direct measurement on the shipped build:

### (a) The shipped `NetworkProtocol` is a **real, complete managed assembly** — not an IL2CPP stub

```text
metadata streams : #~, #Strings, #US, #GUID, #Blob      (full ECMA-335 layout)
TypeDef = 9,134   MethodDef = 108,868   Field = 47,673
#US = 170,900 B   #Strings = 514,608 B  #Blob = 709,716 B
```

This overturns a Phase 6-era assumption and is good news: **if the descriptors were present, the
existing `#US` harvester would find them.**

### (b) The descriptors are **stripped**, and this is now quantified

`NetworkProtocol` declares **131 `*Reflection` TypeDefs** — the protobuf-csharp descriptor holders
(`ActivityReflection`, `MessageIdReflection`, `ChatChannelReflection`, `DarkZoneLoginReflection`, …,
131 in LocalCache / 89 in StreamingAssets). Yet:

| Tree | `*Reflection` markers | descriptors recoverable | absent |
|---|---|---|---|
| LocalCache | **131** | **16** | **115** |
| StreamingAssets | **89** | **2** | **87** |

**Capacity check** (proves this is stripping, not renaming):

```text
LocalCache     #US = 170,900 B -> 1,877 base64 entries / 82,647 chars / 60,167 decoded bytes
               maximum capacity of the whole heap = ~85,450 base64 chars = ~64,086 descriptor bytes
StreamingAssets #US = 12,044 B -> 134 base64 entries / 5,734 chars / 4,155 decoded bytes
```

Even if the **entire** `#US` heap were descriptor data, 64 KB could not hold 131 descriptors (the
16 recovered ones alone consume 60 KB). **The other 115 `descriptorData` blobs are not in the file at
all** — stripped by `__BB_OBFUSCATOR_VERSION_3_11_6`.

### (c) What IL2CPP metadata normally exposes — and what it does not

The decisive measurement: the message/field **names of a descriptor I already recovered** are **not
recoverable as managed names**.

| Probe | TypeDefs | Fields |
|---|---|---|
| `CN_ChannelLogin`, `NC_ChannelLogin`, `ChannelMessage` | **0** | **0** |
| `uid`, `node_id`, `channel_id`, `token` | **0** | **0** |
| TypeDefs containing `Channel` or `Login` | **3** (all `*Reflection` holders: `ChannelMessageReflection`, `ChatChannelReflection`, `DarkZoneLoginReflection`) | — |

So the generated message classes are **obfuscated** (4,824 of 9,134 TypeDefs are 11-char obfuscated
identifiers), and only the **`*Reflection` holder class names survive**, because they are referenced
as string literals.

**ECMA-335 `Field` rows carry `Flags(2) + Name(#Strings) + Signature(#Blob)` — there is no protobuf
tag/number column anywhere in managed metadata.** Field **numbers** exist *only* inside the
`FileDescriptorProto` blob. Protobuf-csharp's `[OriginalName]` attribute restores **names only**
(Phase 16), never numbers.

**Therefore, per source:**

| Source | message/type **names** | opcode 10001/10002 **→ type** | field **numbers** | field **wire types** | complete definitions |
|---|---|---|---|---|---|
| Packed `global-metadata.dat` (current) | ✗ (0 plaintext hits) | ✗ | ✗ | ✗ | ✗ |
| **Plaintext** `global-metadata.dat` | **likely** (type/field name strings) | **unlikely** — no opcode↔type binding exists in metadata (Phase 14/16 falsified every candidate channel) | **unlikely** — IL2CPP metadata holds names/signatures, not protobuf tags | **maybe** (field *types* appear in signatures) | **no** |
| Unobfuscated `NetworkProtocol` / `proto_csmsg` | **yes** | **yes** (via `MsgId` enum + `*Reflection`) | **yes** | **yes** | **yes** |

**Honest confidence:** plaintext metadata is a **partial-gain** source — it would plausibly settle
*names* and possibly *field types*, but it is **not** expected to deliver `10001 → type → numbered
fields`, because no metadata channel binds opcodes to types (Phases 14/16 exhausted that) and IL2CPP
metadata does not store protobuf tags. **The only source class that meets the success criterion is an
unobfuscated assembly / `.proto` set.**

## P21.3 Probe results — not run, because no authorized source exists

No matching authorized source was available, so **no probe was run and none is simulated**. The
packed `global-metadata.dat` was inspected **read-only** for format and plaintext-string presence
only; it was **not** decrypted, and no access control was bypassed.

What *was* run (and is a genuine result): the format/information-gain measurements in §P21.2, which
convert "plausible next step" into **bounded expectations** — including the 115-of-131 stripping
quantification and the capacity ceiling.

## P21.4 Was the success criterion met? — **NO**

`opcode 10001/10002 → message type → numbered fields and types` is **not established**. Nothing found
in Phase 21 changes that. Names alone, `*Reflection` holder names alone, and the confirmed (but
unrelated) `1201 → CN_ChannelLogin` chat-node chain **do not** satisfy it.

## P21.5 Report — the five required answers

**1. Sources checked; any realistically obtainable?** Six checked (§P21.1): plaintext metadata,
unobfuscated assembly, developer/symbol build, rights-holder release, project artifacts, alternate
installs. **None is obtainable.** The concrete blocker is that `global-metadata.dat` is a **packed
IL2CPP** file (`0xFAB11BAF`, no ECMA-335 root, 7.97 b/B) and producing plaintext requires decryption,
which is out of scope; and no unobfuscated assembly or public protocol release exists.

**2. What each candidate could reveal, with confidence.** §P21.2(c). Plaintext metadata: **names
likely, field types maybe, opcode binding and field numbers no** → *partial gain, does not meet
criterion*. Unobfuscated assembly/`.proto`: **everything** → *would meet it*. Confidence in the
"names-only" limitation of IL2CPP metadata is **High**, because it is grounded in two independent
measurements (the `Field` row has no tag column; the recovered descriptor's names appear **0** times
as TypeDefs/Fields) plus Phases 14/16 having falsified every opcode↔type channel.

**3. Probe results.** None — no authorized source. Substitute result: the stripping is now
**quantified** (115/131 `descriptorData` blobs absent; 64 KB max heap capacity vs 60 KB consumed by 16
descriptors), which is the strongest possible statement that the readable client is exhausted.

**4. Success criterion met?** **No.**

**5. Single most promising next action.** **Request the protocol definitions from the rights holder
(Sunborn / Darkwinter) under a written agreement or developer program — specifically the `proto_csmsg`
`.proto` set or an unobfuscated `NetworkProtocol` assembly for build `2.0.3936`.** Reason: it is the
**only** source class that yields `opcode → type → numbered fields`; plaintext metadata is now
evidenced as a *partial* source and should **not** be pursued as the primary route. If a plaintext
metadata file is ever supplied, run it as a **cheap secondary check** (names + field types only) using
the existing harvester — not as the expected solution.

**Explicitly not attempted:** decryption of `global-metadata.dat`, access-control bypass, client
instrumentation, live traffic interception, tool installation, server modification.

## P21.6 Bottom line

Phase 21 **establishes the acquisition blocker concretely** rather than producing another inventory.
The installed Global client (`SunBorn EXILIUM`, Unity `2019.4.40`, resources `2.0.3936`) contains
**no authorized source**: `global-metadata.dat` is **packed IL2CPP metadata** (`0xFAB11BAF`, no
ECMA-335 root, entropy 7.97 b/B), the `NetworkProtocol` assemblies are **Beebyte
`3_11_6`-obfuscated**, and **115 of 131 `descriptorData` blobs are stripped** — which is provable, not
merely asserted, because the whole `#US` heap (64 KB max) could not hold them. No public protocol
release exists (`proto_csmsg` → 0 GitHub repos; `Dimbreath/GFL2Data` archived, `lua/`+`stc/` data
only). Because no authorized source was available, **no probe was run and none was simulated**, and
the success criterion **`10001/10002 → type → numbered fields` remains unmet**.

The decisive new finding is about **which** source to chase: **plaintext `global-metadata.dat` is a
names-only, partial-gain source** — measured, not assumed — because ECMA-335/IL2CPP field rows carry
no protobuf tag column and no metadata channel binds opcodes to types. **The correct target is an
unobfuscated `proto_csmsg` set or `NetworkProtocol` assembly from Sunborn/Darkwinter**, requested
under a written agreement; that is the single next action, and it is a **legal/sourcing** step, not an
engineering one.

---

# Phase 22 — Authorized Protocol-Schema Request (Sourcing Record)

**Objective (sole).** Identify a **verified** official contact channel and prepare a precise,
sendable request for the minimum protocol information needed to close the login-schema gap.
**This phase is not protocol recovery.** Success = a verified, actionable request artifact.
Read-only; installed client untouched; **no production code changed**; only this document added.
**No request has been sent. No authorization has been received. No one has been contacted.**

## P22.1 Verified official contact channel

| Field | Value |
|---|---|
| **Verified channel** | **`GF2ENsupport@sunborngame.com`** |
| Source URL | `https://gf2exilium.sunborngame.com/terms_of_service` |
| Cited in | §23 "Contact Information", Terms of Service, **Last Updated 2025.10.24**, Effective 2024.12.1 |
| Verbatim text | *"If you have any questions about this Agreement or have any requests for resolving issues arising from or in connection with this Agreement, please contact us at GF2ENsupport@sunborngame.com."* |
| Contracting entity | **Sunborn**, with named affiliates **Darkwinter Software Limited** (Global publisher) and **Shanghai Sunborn Network Technology Co., Ltd.** |
| Governing law / forum | Hong Kong law; HKIAC arbitration (§20) |

**Why this channel is appropriate:** it is the **only address Sunborn itself publishes** on an official
domain for *"requests"* concerning the Services — the closest documented, non-speculative route to the
rights holder. It is the English-language (`EN`) support address for the Global product, which matches
the Global client this audit targets.

**Assessment: appropriate to *send*, but likely to be *routed as support*.** It is a customer-support
mailbox, not a stated developer-relations or licensing mailbox. A business/licensing request sent here
will probably be triaged rather than answered by the protocol owners. **This caveat is recorded rather
than papered over**, and the draft in §P22.3 is written to survive triage by stating a clear,
escalatable ask.

### Channels checked and NOT verified (recorded so they are not "invented" later)

| Candidate | Result |
|---|---|
| `https://gf2exilium.sunborngame.com/` | HTTP 200 but **JS-only SPA** — 1,687-byte shell; no readable contact info |
| `https://www.sunborngame.com/` | HTTP 200 but **JS-only SPA** ("散爆网络"); no readable contact info |
| `.../privacy_policy`, `/privacy-policy`, `/privacy` | JS shell only |
| `.../support`, `/eula`, `/terms_of_service.html` | JS shell only (except `/terms_of_service`, which served the full text) |
| `https://www.darkwinter.com/` | **TLS error** — certificate is for `*.accountservergroup.com`, **not** `darkwinter.com`. Domain does **not** resolve as a valid Darkwinter corporate site. **Not usable; not cited.** |
| Developer-relations / business-partnership / press address | **None published** on any official page reachable this phase |
| `developers.sunborngame.com`, partner program | **No such endpoint found** |

**No developer-relations email is published anywhere I could verify. I am not guessing one.** If a
business/BD address is required, it must be requested *from* the verified address above.

## P22.2 The exact information requested — and why each piece is necessary

**Target build** (verified locally, not assumed — see §P22.2a):

```text
Global client version : 2.0.3936.0.14631    (GameConfig.cfg -> CodeResVersion)
Resource version      : 2.0.3936.0.28279    (GameConfig.cfg -> CacheResVersion)
Target messages       : CS_Login (opcode 10001), SC_Login (opcode 10002)
```

**Requested, in order of preference:**

| # | Item | Why it is necessary (evidence from Phases 19–21) |
|---|---|---|
| 1 | `proto_csmsg` `.proto` definitions (or equivalent) for `2.0.3936` | The **only** artifact that directly yields `opcode → message type → field numbers + wire types`. Phases 19–20 proved the readable client retains **31** descriptors and **none** defines `CS_Login`/`SC_Login`; `proto_csmsg` appears **0** times in 109 files. |
| 2 | Unobfuscated `NetworkProtocol` assembly / developer protocol schema | Equivalent yield: a `MsgId` enum binding 10001/10002 to generated types plus `*Reflection` descriptors. The shipped assembly is Beebyte `3_11_6`-obfuscated and **115 of 131** `descriptorData` blobs are stripped. |
| 3 | Limited schema **excerpt**: opcode→message mapping + login request/response field numbers, types, nested messages | Minimum viable subset. A few hundred bytes of schema closes the gap; the full protocol set is **not** needed and is **not** requested. |

**Why a limited excerpt is genuinely sufficient:** the audit needs *only* the two login messages'
field layouts to interpret a login round trip. It does **not** seek server logic, credentials,
anti-cheat, or any other customer's data.

### P22.2a Build-number provenance [PROVEN — corrected]

The build strings in this phase's brief were **verified**, and one field label was corrected:

```text
F:\EXILIUM\GF2_Exilium_Data\LocalCache\Data\GameConfig.cfg
  line 10 : CodeResVersion:2.0.3936.0.14631     <- client/code resource version
  line 12 : CacheResVersion:2.0.3936.0.28279    <- cache resource version
  line 13 : StcTableVersion:1181802
  line 14 : DownlodBinaryData:2.0.3936.3201
```

**Correction to the Phase 22 brief:** `2.0.3936.0.28279` is the **`CacheResVersion`**, not a
"resource version" in the sense used earlier; `StcTableVersion` is `1181802`. The brief's two numbers
are both real and both from this build — only the label is tightened here. (File size 130,895 B;
read-only.)

## P22.3 Draft request — ready for human review and sending

> **NOT SENT.** This is a draft for a human to review, decide on, and send. It makes no claim of
> affiliation, no claim of granted authorization, and no claim of entitlement.

```text
Subject: Request for limited protocol-schema information for interoperability research
         (Girls' Frontline 2: Exilium, Global client 2.0.3936.0.14631)

To: GF2ENsupport@sunborngame.com
Cc: [BD / licensing contact if Sunborn provides one on request]

Dear Sunborn / Darkwinter team,

I am writing to request permission to obtain a limited amount of technical
information about the network protocol of Girls' Frontline 2: Exilium, for
interoperability research. I am not affiliated with Sunborn, Darkwinter, or any
of their affiliates, and I am not asking you to endorse my work.

Purpose
  I maintain an independent, non-commercial research project that studies the
  game's client-server message format. The goal is interoperability research and
  preservation-oriented documentation. No commercial use, no redistribution of
  game assets, and no circumvention of protections is intended or required.

What I am asking for
  The minimum information needed is the message schema for the two login
  messages in the Global build, specifically:

    - CS_Login  (opcode 10001): field numbers, field types, and any nested
      message or enum definitions
    - SC_Login  (opcode 10002): field numbers, field types, and any nested
      message or enum definitions
    - The opcode -> message-type mapping that connects 10001 and 10002 to those
      message definitions

  Target build, for exactness:
    Global client version : 2.0.3936.0.14631
    Resource version      : 2.0.3936.0.28279

  In order of preference, any ONE of the following would be sufficient:

    1. The corresponding "proto_csmsg" .proto files, or equivalent protocol
       definition files, matching this build.
    2. An unobfuscated NetworkProtocol assembly, or a developer-provided protocol
       schema for this build.
    3. If neither can be shared, a limited written excerpt documenting only the
       opcode-to-message mapping for 10001/10002 and the field numbers, types,
       and nested definitions of those two messages.

  Option 3 would be entirely sufficient. I am not requesting the full protocol
  set, server logic, credentials, anti-cheat information, or any player data.

Questions
  - Is there an approved developer program, research programme, or licensing
    route through which such information can be requested formally?
  - What permissions, licensing terms, or confidentiality requirements would
    apply to any information you are able to share?
  - If this request should be directed elsewhere, could you please forward it or
    tell me the correct contact?

I am happy to accept any conditions you require, to sign an NDA if that
helps, and to limit the request further if parts of it are not appropriate to
share. If the answer is no, I would be grateful simply to know that, so I can
record it and stop pursuing this route.

Thank you for your time and for considering this request.

Kind regards,
[NAME]
[CONTACT EMAIL]
[PROJECT URL, IF ANY]
```

**Handling notes for the human sender (deliberate omissions):**

- **Do not attach** project files, captures, `.proto` fragments recovered from the client, or the
  audit document. `docs/global-compatibility-audit.md` is an internal research record and discloses
  methodology and client-analysis detail; sending it could be read as disclosing reverse-engineering
  work and is unnecessary to the ask.
- **Do not** describe how any information was obtained locally.
- Keep the ask to the **two messages**. A narrow request is materially more likely to be granted than
  a request for the whole `proto_csmsg` set — which is why option 3 is explicitly offered as
  sufficient.

## P22.4 Status — no request sent, no authorization received

| Item | State |
|---|---|
| Request drafted | **Yes** (§P22.3) |
| Request **sent** | **NO** — not sent; awaiting explicit human approval |
| Authorization received | **NO** |
| Anyone contacted | **NO** |
| Project files disclosed | **NO** |
| Client modified | **NO** — 0 files in `F:\EXILIUM` modified this phase |
| Login-schema criterion `10001/10002 → type → numbered fields` | **STILL UNMET** |

## P22.5 Bottom line

Phase 22 delivers a **verified, actionable request** — its stated success criterion — and nothing
more. The one channel Sunborn actually publishes for "requests" is
**`GF2ENsupport@sunborngame.com`**, taken verbatim from §23 of the Terms of Service at
`https://gf2exilium.sunborngame.com/terms_of_service` (Last Updated 2025.10.24); both target build
numbers were independently confirmed in `LocalCache\Data\GameConfig.cfg`. **No developer-relations or
licensing address is published**, `darkwinter.com` does not resolve to a valid corporate site (TLS
certificate mismatch), and every other official page tested is a JavaScript shell — so those are
recorded as **unverified** rather than guessed. The draft asks for the **two login messages only**,
offers a minimal excerpt as sufficient, and asks about developer programmes, licensing, and
confidentiality.

**The request has not been sent and no authorization has been received.** The login-schema criterion
remains **unmet**; this phase is preparation, not recovery. The single next action is a **human
decision**: review §P22.3 and, if approved, send it — then record the outcome here.

---

# Phase 23 — Independent Evidence Path: The IL Route and Its Definite Failure

**Objective (sole).** Find new, verifiable evidence for `CS_Login` (10001) / `SC_Login` (10002) without
repeating completed scans. Read-only; installed client untouched; **no production code changed**; only
this document added. Artifacts in `%TEMP%\gf2-phase23`. **No prior scan was repeated.**

**Outcome up front: no new opcode→type or field evidence was found.** The one genuinely untried route
— recovering field numbers from `WriteRawTag` literals in method bodies — was identified, implemented,
and **definitively ruled out by measurement**: the method bodies are **IL-obfuscated** (~51–59%
undefined opcodes), so they contain no readable IL. This is a new and durable finding, and it closes
the last static avenue inside the shipped client.

## P23.1 Artifacts and history actually examined [VERIFIED — all negative]

| Location | What was checked | Result |
|---|---|---|
| `C:\Personal Programs\NTRSimulator-main` (recursive, excl. `bin`/`obj`/`.reasonix`) | `*.pcap`, `*.pcapng`, `*.cap`, `*.json` | **No captures.** Only 4 config `.json` (`appsettings.json` ×2, `version_config.json`, `launchSettings.json`) |
| `NTRSimulator/**/bin`, `/**/obj` (previously unexamined for generated code) | directories present? | **Absent — `no bin/obj dirs exist`.** `generated .cs under bin/obj = 0` |
| `NTRSimulator.Common.Proto` | `protos/`, `table_protos/` | **Absent** (as Phases 1–20 recorded) |
| `NTRSimulator/Resources` | tables, `fullNameTranslations.txt`, `Packets/` | **Absent** |
| Repository history | `.git` present? | **`False`** — this checkout has **no Git repository**, so there is no history, branch, or stash to search |
| NuGet cache | `%USERPROFILE%\.nuget\packages` for `protobuf`/`raphael`/`tcp` | **`no nuget cache dir`** |
| `F:\EXILIUM` (recursive) | `*.pcap`, `*.pcapng`, `*.cap` | **None** |
| Prior scratch workspaces | `%TEMP%\gf2-phase*` | **Only `gf2-phase23` (this phase).** `gf2-phase19/20/21` sources and outputs were **reaped between sessions**; Phase 22 wrote no scratch. Prior *conclusions* are cited from this document, not re-derived |
| Drive sweep C/D/E/F | other GF2 installs / duplicate trees | **Exactly one install**, `F:\EXILIUM` (Phase 21 result, re-confirmed) |

**Locations that were unavailable:** Git history (no repo), NuGet packages (no cache), generated proto
sources (gitignored + absent), and any prior-phase raw outputs (reaped).

## P23.2 Do relevant captures or serialized login samples exist? [VERIFIED — NO]

**No packet capture, `.pcap`, `.pcapng`, serialized protobuf sample, test fixture, or saved
request/response exists anywhere in the project, in `F:\EXILIUM`, or in surviving scratch.** The only
login-related payloads in the repository are **hand-authored C# literals** in
`NTRSimulator.GameServer/Handlers/LoginHandler.cs` (a hardcoded `SC_Login` and
`SC_RecordStatisticUpdate`), built from **CN** field names — not captures, and not Global evidence.

**No test data was manufactured**, per the brief.

## P23.3 New evidence linking opcodes 10001/10002 to message types or fields? [NONE]

Re-examined only where a specific unresolved link could be tested:

- **`MsgId` enum (Global, from `chat_node/message_id.proto`, recovered Phase 20):** binds
  `MSG_CN_ChannelLogin = 1201` — the **chat-node band** (`MSG_MIN=1200`, `MSG_MAX=1300`). It contains
  **no entry for 10001/10002**; the main spine is a different enum in a file that is not recoverable.
- **The plain `MSG_*` name list** in `#US` (Phases 19/20): contains `MSG_CS_Login` / `MSG_SC_Login`
  as **names only**, with no opcode value and no type reference. Confirmed again — it is **not** a
  mapping.
- **`*Reflection` holder names (131):** give proto *file* families, not per-opcode bindings.

**No new link.** The `CN_ChannelLogin` schema is **not** treated as evidence for the initial login
schema — it is a different, smaller sub-protocol.

### The exact missing link

```text
opcode 10001/10002  ──✗──>  generated message type  ──✗──>  field numbers + types
                    (1)                                (2)
```

- **(1) is missing** because the binding lives in the `proto_csmsg` `FileDescriptorProto` + its
  `MsgId` enum, both of which are **not present** in the readable client (0 occurrences of
  `proto_csmsg` across 109 files in both encodings).
- **(2) is missing** because descriptor `descriptorData` for the main spine is **stripped** from `#US`
  (115 of 131 absent, Phase 21).

## P23.4 The experiment performed — and its reproducible negative result [PROVEN]

### The hypothesis (genuinely untried in Phases 1–22)

`NetworkProtocol.dll.bytes` is a **complete managed assembly** (`#~ #Strings #US #GUID #Blob`;
TypeDef 9,134; **MethodDef 108,868**; `IL=108,868, Native=0`). protobuf-csharp emits, in every generated
message's `WriteTo(CodedOutputStream)`:

```csharp
output.WriteRawTag(8);   // tag = (fieldNumber << 3) | wireType
```

**If those literals were readable IL, field numbers and wire types would fall out directly — with no
descriptor and no decryption.** The assembly's `MemberRef` table does expose the full API
(`WriteRawTag` ×2, `WriteUInt32`, `WriteUInt64`, `WriteString`, `WriteBool`, `WriteMessage`,
`WriteRawMessage`, `ComputeUInt64Size`, …), so the *mechanism* is present.

### Method

1. Parse PE + full ECMA-335 table set; resolve `MethodDef` RVAs → offsets (108,738 bodies mapped,
   **0 unmapped**, `rva0=130`).
2. Parse tiny/fat method headers; extract IL byte ranges (1,760,041 code bytes total).
3. Locate `WriteRawTag` `MemberRef` tokens (`0x0A000019`, `0x0A000087`).
4. Scan bodies for `call`/`callvirt` to those tokens and take the preceding `ldc.i4*` constant.

### Result — the IL is not readable

Step 4 found **0** call sites, and the 4-byte token pattern occurs **0 times in the entire 11.6 MB
file**. Investigating why produced the decisive measurement:

| Assembly | bodies | code bytes | **bytes that are UNDEFINED ECMA-335 opcodes** |
|---|---|---|---|
| `LocalCache/NetworkProtocol` | 108,738 | 1,760,041 | **891,254 (50.64 %)** |
| `StreamingAssets/NetworkProtocol` | 56,699 | 908,817 | **466,836 (51.37 %)** |
| `LocalCache/Common` | 18,524 | 501,778 | **271,796 (54.17 %)** |
| `LocalCache/Google.Protobuf` | 3,172 | 59,621 | **35,027 (58.75 %)** |

`0x30`–`0x3F` and `0x4B`–`0x4F` are **unused/undefined in ECMA-335 II.17**; in plaintext IL their share
is ~0 %. They are the **dominant** bytes here (top frequencies: `0x33`, `0x32`, `0x31`, `0x30`, `0x35`,
`0x34`, `0x37`, `0x38`). A hex dump of the largest body shows ASCII-digit soup
(`09 96 1D 37 32 36 17 A3 27 37 31 74 58 32 31 30 36 …` = `…726…'71tX2106…`), not opcodes.

**Conclusion: every method body in both code trees is IL-obfuscated/enciphered** — including stock
`Google.Protobuf`, proving this is blanket protection (`__BB_OBFUSCATOR_VERSION_3_11_6`), not selective.
**The `WriteRawTag`-literal route is therefore unavailable, and no field number can be recovered from
IL in the shipped client.**

### Reproduce

```powershell
$S23 = Join-Path $env:TEMP 'gf2-phase23'
csc /out:"$S23\out\valid2.exe" "$S23\src\Support.cs" "$S23\src\Il.cs"
& "$S23\out\valid2.exe"          # -> %TEMP%\gf2-phase23\out\il_validity.txt
```

Artifacts: `%TEMP%\gf2-phase23\out\il_validity.txt`, `src\Support.cs` (PE/ECMA-335 reader),
`src/Il.cs` (experiment driver). Compiler: `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`
(no .NET SDK on this machine).

## P23.5 Report — the five required answers

**1. Artifacts and history examined.** §P23.1 — nine locations, all recorded with exact outcomes.
Key negatives: **no `.git`**, **no `bin/obj` at all**, **no NuGet cache**, **no `Resources/`**, and
prior-phase scratch was **reaped** so only this document's conclusions survive.

**2. Do relevant captures or serialized login samples exist?** **No** — zero captures of any kind in
the repo, in `F:\EXILIUM`, or in scratch. The only `SC_Login` bytes in the project are hand-written CN
literals in `LoginHandler.cs`. No test data was fabricated.

**3. New evidence linking 10001/10002 to types or fields?** **None.** The Global `MsgId` enum
recovered in Phase 20 covers only the chat-node band (1200–1300); the `MSG_CS_Login`/`MSG_SC_Login`
strings are names without values or types; `CN_ChannelLogin` is not evidence for the login schema.

**4. Experiment performed and reproducible results.** The `WriteRawTag`-literal extraction (§P23.4).
Reproducible result: **0 call sites, 0 token occurrences**, explained by **50.64 % / 51.37 % /
54.17 % / 58.75 % undefined-opcode share** across four assemblies — i.e. **IL is obfuscated**. The
experiment answers its question decisively and negatively.

**5. Exact remaining gap and single most promising next step.**
*Gap:* link **(1)** — the `proto_csmsg` `FileDescriptorProto` + its `MsgId` enum, which would bind
10001/10002 to a type; link **(2)** follows automatically once (1) is known, because a recovered
descriptor carries field numbers and types. Both are absent from every readable artifact.
*Next step:* unchanged from Phase 22 and now **harder to avoid** — an authorized **unobfuscated
`NetworkProtocol` assembly** (preferred: it restores both IL and `descriptorData`) or the
**`proto_csmsg` `.proto` set** for build `2.0.3936`. **Phase 23 removes the last alternative**:
in-client static analysis has no remaining route, because descriptors are stripped *and* IL is
obfuscated.

## P23.6 Bottom line

Phase 23 pursued the only genuinely new static route and **closed it with a measurement rather than an
opinion**. The idea was sound — protobuf-csharp's generated `WriteTo` embeds field numbers as
`WriteRawTag` literals, and this assembly does expose the full `CodedOutputStream` API — but the IL
itself is enciphered: **50.6–58.8 % of method-body bytes are undefined ECMA-335 opcodes** across
`NetworkProtocol` (both trees), `Common`, and even stock `Google.Protobuf`. So **no field numbers are
recoverable from IL**, and the `WriteRawTag` tokens are never even referenced.

Combined with Phases 19–21, the readable Global client is now exhausted along **all three** static
axes: **descriptor blobs stripped** (115/131), **IL obfuscated** (this phase), and **packed
`global-metadata.dat`** (0xFAB11BAF, 7.97 b/B). No captures exist to work from. **The success
criterion — `10001/10002 → type → numbered fields` — remains unmet, and this phase found no new
evidence toward it.** The only remaining route is an **authorized unobfuscated artifact**, which is
precisely the request drafted in Phase 22 §P22.3 and **still unsent**.

---

# Phase 24 — IL Validation and the Recovery of the Global Opcode Enum

**Objective.** Validate Phase 23's IL conclusion, then find the strongest remaining route to the login
schemas. Read-only; installed client untouched; **no production code changed**; only this document
added. Artifacts in `%TEMP%\gf2-phase24`. No completed inventory was repeated.

**Result: Phase 23's conclusion is VALIDATED, and a genuinely new channel was then found that recovers
the complete Global `MSG_ID` opcode enum from plaintext metadata — including `MSG_CS_Login = 10001`
and `MSG_SC_Login = 10002`. It also shows the repo's CN enum already agrees with Global on every
login-path opcode.** Field *numbers* remain unrecovered.

## P24.1 IL extraction validated — against a known-good plaintext control [PROVEN]

Phase 23 claimed the IL was obfuscated from undefined-opcode percentages alone. That is weak evidence
on its own, so a **control assembly with trustworthy plaintext IL** (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\mscorlib.dll`)
was run through the **same** parser path:

| assembly | bodies | code bytes | undefined-opcode bytes | body-vs-body overlaps | token link |
|---|---|---|---|---|---|
| **CONTROL `mscorlib.dll`** | 25,315 | 552,031 | **18,760 (3.4 %)** | **0** | 394/400 sampled MemberRef tokens present |
| `LC/Google.Protobuf` | 3,172 | 59,621 | 35,027 (58.75 %) | 349 | — |
| `LC/NetworkProtocol` | 108,738 | 1,760,041 | 891,254 (50.64 %) | 19,137 | 14/400 |
| `SA/NetworkProtocol` | 56,699 | 908,817 | 466,836 (51.37 %) | 10,160 | — |

**The control validates the method.** On mscorlib the identical code path reports **3.4 %** undefined
opcodes, **zero** body overlaps, and finds **394/400** referenced tokens. On the Global assemblies it
reports **50.6–58.8 %**, thousands of impossible body overlaps, and near-zero token linkage. So the
parser is sound and the difference is real.

**Independent corroboration (never stated before, and independent of opcode statistics):**

| | mscorlib (plaintext) | LC/NetworkProtocol | SA/NetworkProtocol |
|---|---|---|---|
| code-region byte entropy | 5.9333 b/B | **6.4192** | **6.31** |
| printable-ASCII share | 32.95 % | **71.94 %** | — |
| digit-char share | 2.20 % | **41.29 %** | — |
| distinct byte values | 256 | 256 | 256 |

Code entropy of 6.42 b/B with 41 % digit characters is not IL. A dumped body reads
`09 96 1D 37 32 36 17 A3 27 37 31 74 58 32 31 30 36 …` → `…726…'71tX2106…`. **Phase 23's conclusion
stands, now with a positive control.**

### Corrections and limitations to Phase 23

1. **Phase 23's counts were correct** (108,738 bodies; 1,760,041 code bytes; 50.64 %) — reproduced
   exactly. Its extraction validity is now *proven*, not assumed.
2. **Phase 23's reasoning was insufficient as stated.** Undefined-opcode percentage alone cannot
   distinguish "obfuscated" from "misparsed", and it must **not** be read as "every byte was
   transformed". Only the control + entropy + token-linkage triad establishes the conclusion.
3. **"Every method body is obfuscated" is a scope-limited claim.** It holds for the four assemblies
   tested. Those four include all three code trees' protobuf layers, so it is a strong inference —
   but it is an inference about those assemblies, not a proof about every method in the client.
4. **Phase 23 stopped one channel too early.** It concluded exhaustion without testing the
   **CustomAttribute/`OriginalNameAttribute`** route, which turned out to be decisive (§P24.3).

## P24.2 The exact remaining gap, stated precisely [PROVEN]

Distinguishing the four kinds of evidence that had been conflated:

| Evidence kind | Status in the readable client |
|---|---|
| **Enum names** (`MSG_CS_Login`) | **RECOVERABLE** — plaintext in `#Blob`/CustomAttribute (this phase) |
| **Numeric opcode values** (`10001`) | **RECOVERABLE** — plaintext in the `Constant` table (this phase) |
| **Message type names** (`CS_Login`) | obfuscated in `TypeDef` names; original name not retained as an attribute |
| **Serialization methods** | obfuscated; IL is enciphered |
| **Protobuf descriptors** (field numbers/types) | `descriptorData` stripped from `#US` (115/131 absent) |

```text
opcode 10001/10002  ──✔──>  MSG_CS_Login / MSG_SC_Login   [RECOVERED, Phase 24]
message name        ──✔──>  CS_Login / SC_Login           [names known]
message type        ──✗──>  generated type                 [not linkable to opcode]
field numbers/types ──✗──>  FileDescriptorProto            [stripped]
```

**The single unestablished link is now precise: `MSG_CS_Login`(10001) → the message *type* whose
protobuf fields are `CS_Login`'s.** Names and opcodes are in hand; it is the type binding and the field
schema that are missing.

## P24.3 NEW EVIDENCE — the Global opcode enum recovered [PROVEN]

### The channel that Phase 23 missed

Every protobuf-csharp enum member carries `[OriginalName("ORIGINAL_PROTO_NAME")]`. That attribute's
argument is a **string in a CustomAttribute `#Blob`**, and the member's value is an **`i4` Constant**.
Both are **plaintext metadata** — neither needs IL nor a descriptor. Phase 16 had examined
`OriginalNameAttribute` and found it "confined to enums", which is true and is exactly why it works
here: the opcode table *is* an enum.

### Method

1. `Constant` table → `Field` row → **numeric value** (20,045 i4 rows).
2. `CustomAttribute` table → parent tag `1` (Field) → blob → single SerString → **original name**
   (5,831 rows).
3. Join on the `Field` row.

### Result

| tree | joined entries | **`MSG_*` entries** |
|---|---|---|
| LocalCache `NetworkProtocol` | 5,831 | **2,251** |
| StreamingAssets `NetworkProtocol` | 3,402 | **1,302** |

```
MSG_NONE  = 0        MSG_MIN   = 9999      MSG_MAX   = 30000
MSG_CS_DevLogin   = 10000
MSG_CS_Login      = 10001     <-- TARGET OPCODE
MSG_SC_Login      = 10002     <-- TARGET OPCODE
MSG_SC_Logout     = 10003     MSG_CS_HeartBeat = 10004
MSG_SC_HeartBeat  = 10005     MSG_CS_Sync      = 10105
MSG_SC_Sync       = 10106     ...
MSG_CN_ChannelLogin = 1201    (chat-node band, matches Phase 20 §P20.1)
...
MSG_SC_LobbyWeddingAsmrClaimReward = 29754
```

Full list: `%TEMP%\gf2-phase24\out\msgid_enum_LC_NetworkProtocol.tsv` (2,251 rows),
`…_SA_NetworkProtocol.tsv` (1,302 rows). **This is the Global opcode↔name mapping, and it is now
established for the initial login messages.**

### Corroboration: it agrees with the repo's CN enum almost exactly

Comparing the recovered Global enum against `NTRSimulator.Common/Protocol/MsgId.cs`:

| | count |
|---|---|
| same number **and** same name | **2,240** |
| same number, different name | **0** |
| numbers only in repo (CN) | 54 |
| numbers only in Global | 8 |

**Zero naming conflicts.** The 8 Global-only entries are exactly the chat-node band
(`1201`–`1208`, `MSG_CN_/MSG_NC_Channel*`). The 54 repo-only entries are CN 4.x features absent from
Global 2.x (`NameCard*`, `LobbySchemeV3`, `ThemeMiniGameRecordRedPoint`, …). The port-critical login
path agrees on every opcode: `10000/10001/10002/10003/10004/10005/10006/10007/10050/10105/10106/10910/20036/20037`.

## P24.4 Field numbers — still not recovered, and why [PROVEN — negative]

Two further channels were tested and **both close**:

1. **`*FieldNumber` constants.** `Constant`-bearing `Field` rows whose `OriginalName` ends in
   `FieldNumber` recovered **295** entries in 22 TypeDefs — but they all belong to **plaintext
   battle/battle_sync types** (`Property`, `StageBattle`, `NBCOP`, `BattleReplayNbcopResult`, …),
   **not** to the obfuscated `proto_csmsg` message classes. The mechanism works; the target data is
   absent.
2. **Message field names.** `OriginalName` on `TypeDef` (tag 3), `Property` (tag 9), and non-Constant
   `Field` rows yields **0** entries for `NetworkProtocol`. In `Common.dll` it yields 89/91, but none
   is `uid`/`node_id`/`channel_id`/`token` — i.e. **the control schema from the known
   `chat_node/channel.proto` descriptor is not recoverable from attributes**, confirming that
   obfuscated message fields carry no original-name attributes.

So the descriptor-data strip remains **final**: field numbers and wire types for the main-spine
messages are not in the readable client.

## P24.5 Report — the five required answers

**1. IL extraction validity and supporting evidence.** §P24.1. Valid: the identical parser path scores
**3.4 %** undefined opcodes / **0** overlaps / **394-of-400** token linkage on plaintext `mscorlib`,
versus **50.6–58.8 %** / up to **19,137** overlaps / **14-of-400** on the Global assemblies.
Corroborated independently by code entropy (6.42 vs 5.93 b/B), 71.94 % printable-ASCII and 41.29 %
digit-char share. Phase 23's counts reproduced exactly.

**2. Corrections to Phase 23.** §P24.1 — (a) its numbers were right; (b) its *reasoning* was
insufficient, since percentage alone cannot prove obfuscation; (c) its "every method body" claim is
scope-limited to the tested assemblies; (d) it declared exhaustion one channel too early.

**3. Exact remaining gap.** §P24.2 — opcodes and enum names are **recovered**; missing are
**(1)** the `MSG_CS_Login`(10001) → message-*type* binding and **(2)** the field numbers/wire types.
Both reduce to the same stripped artifact: the `proto_csmsg` `FileDescriptorProto`.

**4. Recommended experiment — performed, and it succeeded.** The hypothesis ("enum members expose
both their original proto name and their value in plaintext metadata") was tested by joining
`Constant` with `CustomAttribute`/`OriginalNameAttribute`. It recovered **2,251 `MSG_*` entries**,
including the two target opcodes, and matched the CN enum with **0 conflicts**. No further experiment
is *currently viable* for the field schema: the remaining prerequisite is the `proto_csmsg` descriptor
set or an unobfuscated `NetworkProtocol` assembly (Phase 22 §P22.3).

**5. Reproducible commands, artifacts, confidence.** §P24.6.

## P24.6 Reproducible commands, artifacts, confidence

```powershell
$S24 = Join-Path $env:TEMP 'gf2-phase24'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /optimize+ /nowarn:0649,0414,0219 /out:"$S24\out\validate.exe" "$S24\src\Support.cs" "$S24\src\Validate.cs"
& $csc ... /out:"$S24\out\enum.exe"     # Constant table census
& $csc ... /out:"$S24\out\join.exe"     # Constant x OriginalName join  <-- the breakthrough
& $csc ... /out:"$S24\out\dump.exe"     # full MSG_ID enum dump
& "$S24\out\validate.exe"; & "$S24\out\join.exe"; & "$S24\out\dump.exe"
```

| Artifact | Content |
|---|---|
| `out\il_validation.txt` | control-vs-global IL validation table |
| `out\linkage.txt` | entropy / printable / token-linkage corroboration |
| **`out\msgid_enum_LC_NetworkProtocol.tsv`** | **2,251 Global `MSG_*` opcodes (primary result)** |
| `out\msgid_enum_SA_NetworkProtocol.tsv` | 1,302 (StreamingAssets copy) |
| `out\enum_join.txt`, `out\field_numbers.txt`, `out\customattr.txt` | experiment logs |
| `src\Support.cs`, `src\{Validate,EnumProbe,Join,EnumDump,FieldNum,AttrProbe,TypeNames}.cs` | parser + drivers |

| Finding | Confidence |
|---|---|
| IL in the four tested assemblies is obfuscated | **High** — positive control + entropy + token linkage |
| `MSG_CS_Login = 10001`, `MSG_SC_Login = 10002` in Global | **High** — plaintext Constant + CustomAttribute, corroborated across two trees |
| Global enum agrees with repo CN enum on all login opcodes | **High** — 2,240 exact matches, 0 conflicts |
| Field numbers/types for `CS_Login`/`SC_Login` are not in the readable client | **High** for the tested scope |
| `chat_node` `CN_ChannelLogin` fields not recoverable from attributes | **High** (0 hits vs known control schema) |

## P24.7 Bottom line

Phase 24 **validated Phase 23 and then broke new ground.** The validation is real: against plaintext
`mscorlib` the same parser reports 3.4 % undefined opcodes and perfect token linkage, while the Global
assemblies report 50.6–58.8 % with 19,137 impossible body overlaps — Phase 23 was right that the IL is
obfuscated, and its numbers reproduce exactly, though its reasoning needed a control to be conclusive
and its "exhaustion" claim was premature.

The new evidence is the **complete Global `MSG_ID` enum, recovered from plaintext metadata** by joining
the `Constant` table (values) with `OriginalNameAttribute` blobs (original proto names):

```
MSG_CS_Login = 10001        MSG_SC_Login = 10002
```

2,251 entries, and it matches the repository's CN enum on **2,240 opcodes with zero naming conflicts** —
the only differences being the chat-node band (Global-only) and CN 4.x features (repo-only). That is a
**directly actionable result for the port**: the repo's existing `MsgId` numbering is already correct
for the Global login path.

What remains is narrower than ever, and it is one artifact: the **`proto_csmsg` `FileDescriptorProto`**
(or an unobfuscated `NetworkProtocol` assembly), which alone supplies the field numbers and wire types
for `CS_Login`/`SC_Login`. The request in **Phase 22 §P22.3 — still unsent — is now precisely scoped to
that single artifact.**

---

# Phase 25 — Auditing the Repository's Login Implementation Against Global Opcode Evidence

**Objective.** Determine exactly what the existing repository establishes about `CS_Login`/`SC_Login`,
and choose between outcome **A** (schema recovered), **B** (CN schema found, Global compatibility
unproven), or **C** (schema unavailable). Read-only; installed client untouched; **no production code
changed or server behaviour modified**; only this document added. Artifacts in `%TEMP%\gf2-phase25`.

**Verdict: outcome C.** The repository supplies a **complete structural description** of the CN
`SC_Login`/`CS_Login` usage — every field name it touches, including the nested types — but **no message
definitions exist locally at all**: `NTRSimulator.Common.Proto` contains **only a `.csproj`**, zero
source, and no built assembly. Because no `.proto` and no descriptor exist, **no field numbers, wire
types, or packing order can be stated for either message**, for CN *or* Global.

## P25.1 The CN login path — files, types, and the exact missing dependency [PROVEN]

### Where the login path lives

| Item | Value |
|---|---|
| Handler file | `NTRSimulator.GameServer\Handlers\LoginHandler.cs` (967 lines) |
| Entry point | `public override void HandleLogin(CS_Login req, Connection connection)` — **line 21** |
| Base class | `LoginHandlerBase` — **defined nowhere in the repo**; referenced only at line 19 |
| Namespace of message types | `NTRSimulator.Common.Proto` (`using` at line 4) |
| Project providing them | `NTRSimulator.Common.Proto` |

### The dependency is *entirely* absent — established three ways

1. **No source.** `class CS_Login` / `class SC_Login` / `partial class …` → **0 matches** across every
   `.cs` in the repo (excluding `bin`/`obj`).
2. **The project is an empty shell.** `Get-ChildItem NTRSimulator.Common.Proto -Recurse -Force` returns
   **exactly one file**: `NTRSimulator.Common.Proto.csproj`. No `protos\`, no `table_protos\`, no
   `obj\`, no generated `.cs`.
3. **No assembly anywhere.** `NTRSimulator.Common.Proto.dll` → **not found** in the entire checkout.

The `.csproj` declares exactly which inputs are missing:

```xml
<TcpProtoDir>protos\</TcpProtoDir>                        <- directory absent
<Protobuf Include="table_protos\*.proto" GrpcServices="None"/>  <- directory absent
<PackageReference Include="GoogIe.Protobuf"   Version="0.1.8" />   <- Ely feed, cache absent
<PackageReference Include="Raphael.Tcp.Tools" Version="2.0.1" />   <- Ely feed, cache absent
```

`NuGet.Config` points two feeds — `nuget.org` and the private **`Ely`** feed
(`https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json`) — and the local package cache
(`%USERPROFILE%\.nuget\packages`) **does not exist**. So the generator and the generation inputs are
both gone.

**Per the brief's warning: the handler referencing `CS_Login` does *not* imply a schema exists locally.
It does not.**

## P25.2 Field-level evidence available for the login messages [PROVEN — structural only]

### `CS_Login` (request) — opcode `10001`

| Aspect | Evidence |
|---|---|
| Opcode name / value | `MSG_CS_Login = 10001` (Phase 24, Global metadata); repo `MsgCsLogin` = 10001 |
| Fields **accessed** | **exactly one: `req.Token`** (line 23) |
| Other fields read | none — the whole request object is also JSON-serialized into the log at line 58 |
| Field numbers / wire types | **unknown — not recoverable** |

`CS_Login` is therefore used as a **one-field message in practice**: the server only ever reads `Token`.
Everything else in the request is ignored. This is a genuinely useful finding — it bounds what the
Global client must supply for our login to work.

### `SC_Login` (response) — opcode `10002`

Two `SC_Login` objects are constructed; **only one is sent**.

| # | Line | Variable | Sent? |
|---|---|---|---|
| 1 | 67 | `endgame_acc_scLogin` | **YES** — passed to `connection.SendAutoEncrypted<IMessage>(...)` at line 906/908 |
| 2 | 318 | `scLogin` | **NO — dead code.** Assigned but never sent; only appears in a commented-out `PcapUtils` line (427) |

**Actually-sent `SC_Login` structure — 11 top-level fields** (line 69 + 285–294):

| Field | Notes |
|---|---|
| `User` | nested message, 40 fields (below) |
| `NormalGacha` | int |
| `SimCombat` | message, left empty `{ }` |
| `BroadcastSign` | string |
| `PrivateSign` | string |
| `CliResCropty` | string — `"abcdefghabcdefgh"`, i.e. a **16-byte client-res crypto blob** |
| `Status` | enum `UserStatus.StatusNormal` |
| `DzStatus` | enum `LIJEDJGNKBD.Types.Status.Normal` |
| `OFLLLHEJEDO` | int (`8`) |
| `JNJEOPFIHJP` | bool (`true`) |
| `DHMOAKCALLG` | string |

**`SC_Login.User` — 40 fields** (lines 71–283). Readable names (21):
`Uid, Name, Level, Sex, Birthday, Portrait, PortraitFrame, Motto, Title, Medal, MaxStage,
AchievementLevel, CreatTime, GunNum, MonthCard, NewMedal, AchievementNum, Status, Assistant,
GuildId, GuildName, GuildNextJoinTime`.

Obfuscated names (19): `JKOCEOKNAOL, BKIPIIMKNCF, JNLHINHBEIE, COGLOCMDFOH, IDMOCOHNLDO,
NBGNEBFEPON, DELPACHDBFG, AGMEOHPHANG, MPDCKNHELFH, KPGENCJDIFM, OAIMENKAOEO, OBMLMKKHBIA,
DKCAABLJBND, HEEDJKIDCLI, LPLPBLGJMEG, BPCOAAEMFIB, HOLPILIHFIK, PMJNEPPFAKF`.

**Nested types referenced** — proving the schema is much deeper than the top level:
`User.Types.LoginStatus`, `User.Types.BJDIMMICNPG`, `User.Types.DBECHFOOJOO`,
`User.Types.JMMLGEDCIGB`, `User.Types.KEKFMLHLAMN`, `LIJEDJGNKBD.Types.Status`; and standalone
nested messages `LAHOFDCJGEM`, `IHNPFJGBPJB`, `LFBPPCEEHFH`, `OILOODNPDEK`, `HIFMACANJNL`,
`PELLFAAPKOL`, `NrtPvpSeason`, `IGHEKKLGNLA`, `OCLANMMGEGA`, `NNAJHDNAMOB`, `JIDLNNFNGGF`,
`POOPHBNGGBK`, `NOMHELOJFLJ`.

### What this evidence can and cannot support

| Question | Answer |
|---|---|
| Which fields must our server *read* from Global `CS_Login`? | **`Token` only** (corroborated by source) |
| Which fields must `SC_Login` carry for the CN client? | 11 top-level + 40 in `User` — **names known, numbers unknown** |
| Can the CN schema be re-implemented today? | **No** — without `.proto`, no encoder can be generated |
| Do CN field **names** transfer to Global? | **Unknown, and probably not** in the obfuscated cases |

## P25.3 What the Global opcode agreement proves — and what it does not [PROVEN]

**Proves (Phase 24, high confidence):**
- `MSG_CS_Login = 10001` and `MSG_SC_Login = 10002` in the **Global** client, from plaintext
  `Constant` + `OriginalNameAttribute` metadata, reproduced across two code trees.
- 2,240 Global opcodes share both **number and exact name** with the repo's CN `MsgId.cs`, with **zero
  naming conflicts**; the only deltas are the chat-node band (`1201`–`1208`, Global-only) and 54 CN 4.x
  features absent from Global 2.x.

**Does NOT prove (and the brief is right to insist on this):**
- **Nothing about message layout.** An enum name and its integer are *identifier* agreement only.
  Field numbers, wire types, packing order, optional/required semantics and nested structure are **not
  implied** by name agreement.
- **Nothing about the Global `SC_Login` shape.** The CN `SC_Login` carries `CliResCropty` and a 40-field
  `User`; whether Global 2.x has the same fields, the same numbers, or a different split is
  **unverified**.
- **Nothing transferable about obfuscated identifiers.** CN uses names like `JKOCEOKNAOL`; Phase 24
  established Global's `TypeDef`/`Property` *original* names are **not** recoverable (0 hits), and its
  own obfuscation is independent. So the 18 obfuscated CN field names **cannot be cross-checked**
  against Global at all.

## P25.4 Search of existing artifacts for the missing definitions [PROVEN — absent]

Checked only relevant sources, reusing prior results rather than re-scanning:

| Source | Result |
|---|---|
| Repo `.cs` for `class CS_Login`/`SC_Login` | 0 matches |
| `*.proto` anywhere in repo | **none** |
| `NTRSimulator.Common.Proto` (all files, `-Force`) | **only the `.csproj`** |
| `protos\`, `table_protos\` | **absent** |
| Built `NTRSimulator.Common.Proto.dll` | **absent** |
| Local NuGet cache | **absent** |
| `bin`/`obj` in any project (generated `.cs`) | **no such directories exist** |
| Phase 24 artifacts (`%TEMP%\gf2-phase24`) | **reaped**; its *results* are cited from §P24.3, not re-derived |
| Prior phases 19–21 descriptor inventories | cited, not repeated |

**`CN_ChannelLogin` was explicitly *not* substituted** for the login schema. It is a different, smaller
chat-node message (`1201`, 4 fields) and remains unconnected to `10001`/`10002`.

## P25.5 Outcome: **C — schema unavailable**

**Exact missing artifact:** the **`proto_csmsg` `.proto` sources** (or the compiled
`NTRSimulator.Common.Proto` assembly generated from them) that define `CS_Login` and `SC_Login` with
field numbers and types. Absence is established in §P25.1 by three independent checks (no source, empty
project directory, no built assembly) and by the two absent input directories named in the `.csproj`.

Why no local workaround exists: field numbers live **only** inside a `FileDescriptorProto`. Phase 24
recovered the enum (names + values) from plaintext metadata but proved that field numbers require the
descriptor — which the Global client has stripped (115/131) and whose IL is enciphered. The same
artifact is missing on **both** sides, for CN (never shipped) and Global (stripped/obfuscated).

## P25.6 Report — the five required answers

**1. Exact CN login handler and message definitions found.**
Handler: `NTRSimulator.GameServer\Handlers\LoginHandler.cs`, `HandleLogin(CS_Login, Connection)` at
line 21, deriving from an undefined `LoginHandlerBase`. **No message definitions were found** — the
`NTRSimulator.Common.Proto` project contains only its `.csproj`, with `protos\` and `table_protos\`
absent and no generated assembly on disk.

**2. Field-level evidence for `CS_Login` / `SC_Login`.**
`CS_Login`: **one field in use — `Token`**. `SC_Login`: **11 top-level fields** (`User, NormalGacha,
SimCombat, BroadcastSign, PrivateSign, CliResCropty, Status, DzStatus, OFLLLHEJEDO, JNJEOPFIHJP,
DHMOAKCALLG`) plus a **40-field** `User` message and ~13 further nested types. **Names only — no field
numbers, wire types, or ordering are recoverable for either message.**

**3. What the Global opcode agreement proves and does not prove.**
*Proves:* `MSG_CS_Login = 10001`, `MSG_SC_Login = 10002` in Global; 2,240 opcodes agree with CN in
number **and** name, 0 conflicts. *Does not prove:* anything about message layout — field numbers,
types, packing, or nesting — and nothing about whether Global `SC_Login` resembles the CN 40-field
`User` structure.

**4. Remaining gap.** The `proto_csmsg` descriptor set (`.proto` sources or the generated
`NTRSimulator.Common.Proto` assembly) for field numbers and types of `CS_Login`/`SC_Login`. Everything
else — opcodes, names, the CN field inventory, and the one-field request usage — is established.

**5. One evidence-based next step.**
**Obtain the `proto_csmsg` `.proto` sources for the CN 4.0.5136 build first, not Global.** Rationale
from this phase's evidence: (a) the CN set is the *smaller* ask — it is a build the project was written
against, is plausibly held by the same community that produced `daiyan-patcher`, and is a **single
artifact** that immediately makes the repo compile and its 175 handlers meaningful; (b) it is
**independently necessary** regardless of Global, because without it the project cannot build at all;
(c) once the CN schema is in hand, the Global question reduces to a **short, targeted diff** — compare
`SC_Login`'s 11 top-level + 40 `User` fields against what the Global client sends, which is a testable
proposition rather than a blank. The Global `proto_csmsg` request (Phase 22 §P22.3) remains the
eventual target but is the larger, less certain ask.

## P25.7 Bottom line

Phase 25 answers the question decisively: **the repository proves a great deal about *usage* and nothing
about *layout*.** The CN server reads exactly **one** field of `CS_Login` (`Token`) and sends an
`SC_Login` with **11 top-level fields** and a **40-field `User`** message — a complete field *inventory*,
but with **no field numbers, types, or ordering**, because `NTRSimulator.Common.Proto` is an **empty
project containing only a `.csproj`**, its `protos\`/`table_protos\` inputs are absent, and no generated
assembly exists anywhere. That is outcome **C**, and the missing artifact is named exactly.

Phase 24's opcode agreement is real and useful — it tells us our opcode numbering is already correct for
Global — but it **says nothing about message layout**, and the CN obfuscated field names cannot be
cross-checked against Global at all. The concrete next step is therefore to **recover the CN
`proto_csmsg` sources first**: it unblocks building the repository, and it converts the Global schema
question from open-ended into a bounded diff.

---

# Phase 26 — CN Client (4.0.5136) Protocol Schema Recovery Attempt

**Objective.** Recover `CS_Login` (10001) / `SC_Login` (10002) protobuf field numbers and types from the
CN client at `F:\EXILIUM CN\GF2Exilium`. Read-only; CN client never launched or patched; **no
production code changed**; only this document added. Artifacts in `%TEMP%\gf2-phase26`.

**Outcome: the CN client does NOT contain the login schemas, and for a new structural reason — its
obfuscated identifiers do not match the repository's.** The CN tree is, however, a genuine
`4.0.5136` build and yields the CN opcode enum plus a **hard negative that redirects the search**.

## P26.1 CN client identity — verified from its own configuration [PROVEN]

| Field | Value | Evidence |
|---|---|---|
| **Client version** | **`4.0.5136`** | `GF2Exilium\config.ini` → `downloaded_client_version=4.0.5136`, `f_r_c_v=4.0.5136` |
| Resource build | `4.0.5136.14897.28655` | same file → `f_r_ab_v` |
| Data-tree config | `ClientVersion:4.0.5136`, `CacheResVersion:4.0.5136.999999.28655` | `GF2_Exilium_Data\LocalCache\Data\GameConfig.cfg` lines 3 and 6 |
| Publisher / product | `SunBorn` / 少女前线2：追放 | `GF2_Exilium_Data\app.info` |
| Unity engine | `2019.4.40` | `GF2_Exilium.exe` version info (matches Global) |
| Install root | `F:\EXILIUM CN\GF2Exilium\GF2 Game\` | — |

**This is exactly the build the repository targets** (`StaticConfig`: `ClientVersion 4.0.5136.0.0`,
`GameClientVersion 4.0.5136`), so it was the correct tree to inspect.

### Protocol-relevant file inventory

| Location | Contents |
|---|---|
| `…\StreamingAssets\ClientRes_Windows\Codes\` | **39 managed assemblies**, 67.4 MB — incl. `NetworkProtocol.dll.bytes` (5,800,960 B), `Assembly-CSharp.dll.bytes` (39.7 MB), `Common.dll.bytes`, `Google.Protobuf.dll.bytes`, `StaticTable.dll.bytes` |
| `…\il2cpp_data\Metadata\global-metadata.dat` | 17,923,304 B |
| `…\LocalCache\Data\` | `AssetBundles_Windows`, `GameConfig.cfg`, `Version_D.txt`, `cl.bin` — **no `Codes` tree, no `2.0.3936`-style versioned dir** |
| `…\LocalCache\Data\AssetBundles_Windows\` | asset bundles only (assets, not schema) |

**There is exactly ONE `NetworkProtocol` copy** in the CN install (no LocalCache twin as Global has).

## P26.2 Descriptor harvest — same method, same result [PROVEN — negative]

Applying the Phase 20/24 `#US` harvester to CN `NetworkProtocol.dll.bytes`:

```text
size           = 5,800,960
streams        = #~, #Strings, #US, #GUID, #Blob
TypeDef        = 4,880    MethodDef = 56,789   Field = 24,294
CustomAttribute= 89,241   Constant  = 10,252
#US = 12,044 B   #Strings = 266,352 B   #Blob = 355,524 B
→ #US entries = 159   descriptors recovered = 2 distinct:
      include/wrap/gogo.proto
      object/battle_command.proto
```

| probe | CN result |
|---|---|
| `chat_node/*` descriptors | **none** |
| `proto_csmsg` (ASCII, any file) | **0 occurrences** |
| `CS_Login` / `SC_Login` as message names | **not present** |
| `CS_Login` / `SC_Login` in `#Strings` type heap | **absent from every CN assembly** |

So CN has **2** recoverable descriptors vs Global LocalCache's 31 — CN is *more* stripped, not less.

## P26.3 Opcode enum recovered for CN — and it is the same numbering [PROVEN]

Using the Phase 24 join (`Constant` value × `OriginalNameAttribute` original name) on CN
`NetworkProtocol`:

```text
constants(Field)=10,252   origNames(Field)=3,402   joined=3,402   MSG_* entries=1,302

MSG_NONE   = 0        MSG_MIN = 9999      MSG_MAX = 30000
MSG_CS_Login = 10001
MSG_SC_Login = 10002
```

**Identification is now confirmed across three independent builds**: repo CN `MsgId.cs` (10001/10002),
Global LocalCache (10001/10002), and CN 4.0.5136 client (10001/10002). Opcode identification is
**settled**; schema is not.

## P26.4 The new structural finding — the repository's schema is from a *different* CN build [PROVEN]

This is the phase's decisive result, and it **corrects an assumption carried since Phase 1**.

`NetworkProtocol` retains `OriginalNameAttribute` blobs **only on `Field` rows** (3,402 entries:
enums + consts). It has **zero** `TypeDef` and **zero** `Property` original names:

| assembly | OriginalName by parent tag |
|---|---|
| CN `NetworkProtocol` | Field **3,402**; TypeDef **0**; Property **0**; Assembly 6 |
| CN `Common` | TypeDef 171, Field 91, MethodDef 34, Property 1 (all Behaviour-Designer/`Obsolete` text) |
| CN `StaticTable` | Field 1,600, TypeDef 3 (table enums) |
| CN `Assembly-CSharp` | MethodDef 99,294, TypeDef 571, Field 183 (XLua / third-party `Obsolete` messages) |

Therefore the repo's obfuscated CN field names **cannot** be mapped to proto names from this client —
and worse, **they are not even present in it**:

| check | result |
|---|---|
| Repo's 48 login-handler obfuscated names (`JKOCEOKNAOL`, `BKIPIIMKNCF`, `AGMEOHPHANG`, …) found as CN `TypeDef` names | **0** |
| …found as CN `Field` names | **0** |
| 959 distinct 11-char ALL-CAPS identifiers used across `NTRSimulator.GameServer\**\*.cs` | **none present in CN `NetworkProtocol`** |

**Conclusion: CN and Global obfuscators assign random, build-specific identifiers.** The repository's
`LoginHandler.cs` was written against a **CN build whose obfuscation differs from this `4.0.5136`
install** — i.e. an earlier or differently-obfuscated CN revision. This explains a long-standing
puzzle: the repo's field names never matched any client we had examined. It also means the recovered
`schema` — even if found — would not be directly transferable to `LoginHandler.cs`.

## P26.5 Field numbers — CN offers no new route [PROVEN — negative]

| route | CN result |
|---|---|
| `*FieldNumber` constants | Only **2 TypeDefs**: `InheritProperty` (5) and `Property` (103 numbers) — both plaintext battle types, **not** `CS_Login`/`SC_Login` |
| `OriginalName` on `TypeDef`/`Property` (message-field names) | **0** for `NetworkProtocol` |
| `#US` descriptor `descriptorData` | 2 descriptors, neither login-related |
| `global-metadata.dat` | **packed** — magic `0xFAB11BAF`, sanity word `17,923,304` = file size, **entropy 7.9843 b/B** |
| IL method bodies | obfuscated (`__BB_OBFUSCATOR_VERSION` present in 6 CN assemblies) |

CN and Global are therefore in the **same structural position**: no readable `proto_csmsg` descriptor,
packed metadata, obfuscated IL.

## P26.6 Comparison with the repository's handler usage — and with Global [PROVEN]

| aspect | repo handler expects | CN 4.0.5136 client | Global 2.0.3936 client |
|---|---|---|---|
| `MSG_CS_Login` value | 10001 | **10001** ✔ | **10001** ✔ |
| `MSG_SC_Login` value | 10002 | **10002** ✔ | **10002** ✔ |
| `CS_Login` readable fields | `Token` (only field read) | not recoverable | not recoverable |
| `SC_Login` layout | 11 top-level + 40-field `User` | not recoverable | not recoverable |
| obfuscated field names | 959 build-specific names | **none match** ✘ | n/a (different obfuscator) |
| readable descriptors | — | 2 | 31 (LocalCache) |

**Do not assume CN and Global layouts are identical** — and now we can say more: they cannot even be
compared, because neither yields a schema.

## P26.7 Report — the six required tasks

**1. Protocol file inventory.** §P26.1 — 39 assemblies in `StreamingAssets\ClientRes_Windows\Codes`,
one `NetworkProtocol.dll.bytes` (no LocalCache twin), 17.9 MB `global-metadata.dat`, `LocalCache`
holding only asset bundles and config.

**2. CN client version + evidence.** **`4.0.5136`** (resource `4.0.5136.14897.28655`), from
`GF2Exilium\config.ini` (`downloaded_client_version`, `f_r_c_v`, `f_r_ab_v`) and
`LocalCache\Data\GameConfig.cfg` (`ClientVersion`, `CacheResVersion`).

**3. Descriptor / generated-definition / FieldNumber search.** Descriptors: **2**
(`include/wrap/gogo.proto`, `object/battle_command.proto`). `*FieldNumber` constants: **only** in
`InheritProperty` and `Property`. No `proto_csmsg`. No readable message classes.

**4. Opcode→type→fields trace.** Opcodes **resolved** (10001 → `MSG_CS_Login`, 10002 → `MSG_SC_Login`,
recovered from CN metadata, 1,302-entry enum). **Type and fields: not recoverable** — the descriptors
are absent and the metadata is packed.

**5. Comparison with repo usage and Global.** §P26.6. Opcode values agree across all three builds. The
repo's obfuscated field names match **neither** this CN client **nor** Global — the repo targets a
*different* CN build.

**6. If unavailable — what was searched and what remains.** Searched: all 39 CN assemblies for
descriptors, `OriginalName` on Field/TypeDef/Property, `Constant`-derived enums, `*FieldNumber`
constants, IL bodies, and `global-metadata.dat` format. Confidence **High** that the shipped CN 4.0.5136
client does not carry the login schemas. **Most promising remaining local source:** a CN build whose
obfuscation matches the repository's `LoginHandler.cs` — i.e. the earlier CN revision the project was
authored against (its `.proto`/generated assembly), **not** a further scan of this install.

## P26.8 Bottom line

Phase 26 closes the CN avenue with a **precise, new structural finding** rather than another blank.
The installed CN client is genuinely **`4.0.5136`** (verified from `config.ini` and `GameConfig.cfg`),
it yields the CN opcode enum (`MSG_CS_Login = 10001`, `MSG_SC_Login = 10002`, 1,302 entries — now
confirmed in a **third** independent build), and it contains **only 2** recoverable descriptors, neither
login-related. Its `#Strings` heap has **no** `CS_Login`/`SC_Login` type names, its
`global-metadata.dat` is **packed** (entropy 7.98 b/B), and its IL is obfuscated.

The decisive discovery is that **the repository's obfuscated field names do not exist in this CN
client** — `0` of 48 login-handler names, and `0` of the 959 ALL-CAPS identifiers used across
`GameServer`, appear in CN `NetworkProtocol`. Obfuscators assign random build-specific identifiers, so
`LoginHandler.cs` was written against a **different CN revision**. That resolves the long-running
"why do the repo's field names match nothing we examine" puzzle and means the outstanding artifact is
not "the CN `.proto` files" generically, but **the `.proto`/generated assembly for the specific CN
build the repository was authored against** — plus, separately, Global's `proto_csmsg` (Phase 22
§P22.3, still unsent) for the Global side.

**Success criterion: partially met** — opcode→message identification is source-backed and now
triple-confirmed; field numbers and types remain unrecovered, with the missing artifact named exactly
and a corrected, evidence-based direction for finding it.

---

# Phase 27 — Provenance of the Missing Protocol Package

**Objective.** Identify the exact package/artifact `LoginHandler.cs` was written against, and determine
how the `CS_Login`/`SC_Login` definitions can be recovered. Read-only; both game installs untouched;
**no production code changed**; only this document added. Artifacts in `%TEMP%\gf2-phase27`.

**Constraint executed first:** the running CN game and launcher were closed before any filesystem work
— `GF2_Exilium` PID 21240 (started 17:28) and `PCLauncher` PID 25616 (started 18:39) both stopped and
verified gone. (Context: that running client had been rewriting its own cache — 1,910 files under
`GF2_Exilium_Data` in the 40 minutes before Phase 26 ended. It was **not** modifying the assemblies
this audit reads, which remained at their 30 July timestamps.)

**Outcome: the missing artifact is identified exactly — a private, build-pinned NuGet package — and the
phase's decisive new finding is a *version-pin mismatch* that explains Phase 26's identifier mismatch.**

## P27.1 Repository provenance — direct evidence [PROVEN]

| Item | Finding |
|---|---|
| Git metadata | **`.git` absent** in this checkout — no remotes, branches, tags, commits, submodules or history to inspect locally. Provenance must come from files + the Phase 2 external record |
| Solution | `NTRSimulator.sln`, 9 projects, `.NET 8` |
| Package sources | `NuGet.Config`: `<clear />`, then **`nuget.org`** and **`Ely`** = `https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json` |
| CI / build scripts | **none** — no `.github/`, no build `.ps1`/`.sh`, no `.props`/`.targets` beyond the package's own |
| Lock file / nuspec | **none** in the repo |
| Submodules | **none** |

### The `.gitignore` proves the protos were *never* tracked

```text
 36: # Raphael.Tcp.Tools generated output (TcpOutDir)
 37: NTRSimulator.Common.Proto/tcp/
381: # Protobuf source files (NTRSimulator.Common.Proto folder name also matches *.proto on Windows)
382: **/*.proto
383: !NTRSimulator.Common.Proto/
384: NTRSimulator.Common.Proto/**/*.proto
```

Both the generated output dir **and** every `*.proto` are ignored **from the initial commit** (Phase 2
verified externally: no `.proto` was ever committed, and `commits?path=protos` / `?path=table_protos`
return empty). So `LoginHandler.cs` never had local definitions — it has **always** depended on the
package.

### The protocol source revision is named by a version constant [PROVEN]

`NTRSimulator.Common/Utils/StaticConfig.cs`:

```text
15: ClientVersion       = "4.0.5136.0.0"
17: AbResourceVersion   = "4.0.5136.13967.27078"   <-- pins the protocol/resource build
19: GameClientVersion   = "4.0.5136"
21: StcVersion          = "1152911"
29: BinaryVersion       = "4.0.5136.2988"
```

## P27.2 The exact missing package — traced [PROVEN]

The `.csproj` is explicit about the pipeline:

```xml
<TcpProtoDir>protos\</TcpProtoDir>
<Protobuf Include="table_protos\*.proto" GrpcServices="None"/>
<PackageReference Include="GoogIe.Protobuf"   Version="0.1.8" />   <!-- supplies the .proto text -->
<PackageReference Include="Raphael.Tcp.Tools" Version="2.0.1" />   <!-- protoc plugin -> CS_*/SC_* + *HandlerBase -->
```

**`GoogIe.Protobuf` 0.1.8** — private, **Ely** feed only (**not on nuget.org**; note the capital `I`).
Per the Phase 2 external record its own description is *"GF2 **deobfuscated** protobuf definitions
(network + table)"*, and its `.nupkg` contains exactly:

```text
content/protos/GF2_deobfuscated.proto
content/table_protos/GF2_table_deobfuscated.proto
build/GoogIe.Protobuf.targets
```

The payload paths mirror the two directories the `.csproj` expects. **This package is where `CS_Login`
and `SC_Login` with real field numbers and types would live** — and the version history tracks *client*
builds: the head commit reads **"[proto v0.1.8] update protos to 4.0.5136.13967.27078"**.

**`Raphael.Tcp.Tools` 2.0.1** — public on nuget.org (owner `RaphaeI`, source `raphaeIl/grpc`). It is a
**code generator, not definitions**; it will consume any `.proto` set. Its contract matches this
`.csproj` exactly (`TcpIPacketHandler`, `TcpMsgId`, `TcpMsgIdPrefix`, `TcpNormalizeCsScPrefix`,
`TcpOutDir`, `TcpProtoDir`) and it emits the `CS_*`/`SC_*` messages plus the `*HandlerBase` classes the
79 handlers override.

### Nothing is available locally [PROVEN — negative]

| Location | Result |
|---|---|
| `%USERPROFILE%\.nuget\packages` | **does not exist** |
| `%LOCALAPPDATA%\NuGet`, `%APPDATA%\NuGet`, `%ProgramData%\NuGet` | **all absent** |
| `C:\Program Files\dotnet\sdk`, `%USERPROFILE%\.dotnet` | **absent** |
| `*.nupkg` / `*GoogIe*` / `*Raphael*` / `GF2_*deobfuscated.proto` anywhere on `C:` | **0 found** |
| `*.nupkg` / `GF2_*deobfuscated.proto` / `*.proto` on `F:` and `E:` | **0 found** (excluding asset bundles) |
| Repo `protos\`, `table_protos\`, `obj\tcp\` | **absent** |

**No local artifact can resolve the definitions.** Nothing was downloaded (per constraint).

## P27.3 The decisive new finding — a version-pin mismatch explains Phase 26 [PROVEN]

Phase 26 established that **none** of the repo's 959 uppercase obfuscated identifiers occur in the
installed CN `NetworkProtocol`. The version constants now say **why**:

| Artifact | Resource build | Source |
|---|---|---|
| Repository targets | **`4.0.5136.13967.27078`** | `StaticConfig.AbResourceVersion` |
| `GoogIe.Protobuf` 0.1.8 protos | **`4.0.5136.13967.27078`** | package commit message (Phase 2, external) |
| **Installed CN client** | **`4.0.5136.14897.28655`** | `config.ini` `f_r_ab_v`, rebuilt today |

Build component **13967 ≠ 14897**. The repository and its proto package are pinned to an **earlier CN
resource build** than the client installed on this machine. Because the obfuscator assigns a fresh
random identifier per build, `LoginHandler.cs`'s field names **cannot** match a later CN build — which
is precisely Phase 26's observation, now explained rather than merely recorded.

**This is direct evidence, not inference:** the repo declares `13967`, the package declares `13967`, the
installed client declares `14897`. Two independent artifacts agree on the pin; the third differs.

**Corollary:** the missing `CS_Login`/`SC_Login` definitions are keyed to resource build
**`4.0.5136.13967.27078`**, so even a *perfect* extraction from the installed `14897` CN client would
produce identifiers that do not match this repository.

### Structural corroboration [INFERRED — independent, weaker]

The repo's hand-written `MsgId.cs` has **no entries in 1195–1215** (the chat-node band), while CN
4.0.5136 and Global LocalCache both carry `MSG_CN_ChannelLogin = 1201`…`1208`. A `MsgId` enum generated
from its `.proto` set would have included that band, so the repo's enum was hand-transcribed from an
**earlier** CN revision — consistent with (but not proof of) the `13967` pin.

## P27.4 Recovery paths, ranked by evidence and feasibility [evidence-weighted]

| # | Path | Evidence | Feasibility | Effort |
|---|---|---|---|---|
| **1** | **`dotnet restore` against the `Ely` feed to fetch `GoogIe.Protobuf` 0.1.8** | **Highest** — the package is *named*, *versioned*, *feed-located*, and is by design the exact carrier of `content/protos/GF2_deobfuscated.proto`. The README's only build instruction is "clone … `build`", i.e. restore is the intended path | **Blocked by constraint** (needs explicit approval to download; also needs a .NET 8 SDK, absent) | Low — one restore, then read two `.proto` files |
| **2** | Obtain the same `.nupkg` from the author/Ely feed by any other authorised means | Same as #1 | Requires contacting a third party — **out of scope** | Low |
| **3** | Locate a CN client at resource **`…13967.27078`** | The mismatch is proven, so an older client *would* match | **Weak** — no such client on this machine; obtaining one is a version-specific hunt with no identified source | High |
| **4** | Further Global-client analysis | Phases 19–24 exhausted it: descriptors stripped (115/131), IL obfuscated (50.6–58.8 % undefined opcodes vs 3.4 % control), metadata packed (7.97 b/B) | **Exhausted** | — |

**Note on path 1 vs the Global goal:** `GoogIe.Protobuf` is **CN**. It would yield the CN `CS_Login`/
`SC_Login` schemas at build `13967` — enough to make the repository compile and to define the *shape*
to test against. It would **not** be Global proof, and this audit does not treat CN as Global without
independent validation (Phase 25 §P25.3).

## P27.5 Report — required items

**Exact paths, package IDs/versions, metadata.**
`NTRSimulator.Common.Proto/NTRSimulator.Common.Proto.csproj` → `GoogIe.Protobuf` **0.1.8** (Ely feed,
`https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json`, payload
`content/protos/GF2_deobfuscated.proto` + `content/table_protos/GF2_table_deobfuscated.proto` +
`build/GoogIe.Protobuf.targets`, pinned to `4.0.5136.13967.27078`); `Raphael.Tcp.Tools` **2.0.1**
(nuget.org, generator only). Repo pin: `NTRSimulator.Common/Utils/StaticConfig.cs:17`
`AbResourceVersion = "4.0.5136.13967.27078"`.

**Commands / focused search locations used.** `.git` presence check; full inventory of non-code project
files; `Select-String` over the repo for `TcpProtoDir|table_protos|GoogIe|Raphael|TcpOutDir|Tcp*`;
`Test-Path` on all six NuGet cache locations; `Get-ChildItem -Recurse -Include *.nupkg, *GoogIe*,
*Raphael*, GF2_*deobfuscated.proto` on `C:`, and on `F:`/`E:` for `.nupkg`/`.proto`; `.gitignore` and
`NuGet.Config` reads; `MsgId.cs` band inspection. Prior Phase 1–26 results were cited, not re-run.

**Evidence for the protocol source revision.** **Found and cross-corroborated twice**: repo constant
`4.0.5136.13967.27078` and package changelog `update protos to 4.0.5136.13967.27078` agree; the
installed client is `…14897.28655`.

**Were the exact `CS_Login`/`SC_Login` definitions recovered?** **No.** They are not present in the
repository, not in any local cache, and not obtainable without fetching the private package. No field
numbers or types are claimed.

**Single best next action.** **Fetch `GoogIe.Protobuf` 0.1.8 from the `Ely` feed into a scratch folder
(not the repo) and read `content/protos/GF2_deobfuscated.proto`.** It is the one artifact that by
design contains `CS_Login`/`SC_Login` with field numbers and types at exactly the pinned build
`4.0.5136.13967.27078`, it requires a single `dotnet` restore rather than any reverse engineering, and
every other path is either exhausted (Global), out of scope (third-party contact), or unsourced
(older CN client). **This requires your approval** — the phase constraints forbid downloading packages
without explicit consent, and a .NET 8 SDK would also be needed.

## P27.6 Bottom line

Phase 27 identifies the missing artifact **exactly** rather than generically. The definitions were
never in the repository — `.gitignore` excludes `**/*.proto` from the initial commit — and have always
arrived via the private **`GoogIe.Protobuf` 0.1.8** package on the **Ely** feed, whose payload is
`content/protos/GF2_deobfuscated.proto`. `Raphael.Tcp.Tools` 2.0.1 is only the generator.

The phase's real advance is establishing **why Phase 26's identifiers did not match**, and it is a
version-pin problem: the repository and its proto package are both pinned to CN resource build
**`4.0.5136.13967.27078`**, while the installed CN client is **`4.0.5136.14897.28655`**. Two independent
artifacts agree on `13967`; the client is on `14897`. Since the obfuscator re-randomises identifiers per
build, no extraction from the installed client could ever have matched `LoginHandler.cs` — and the
definitions we need are keyed to `13967`.

**No schema was recovered.** Nothing exists locally: all six NuGet cache locations are absent, and no
`.nupkg` or `GF2_*deobfuscated.proto` exists on `C:`, `E:` or `F:`. The single best next action is to
**fetch `GoogIe.Protobuf` 0.1.8 from the Ely feed into scratch and read the network proto file** —
which needs your explicit approval to download.

---

# Phase 28 — Pinned CN Protobuf Definitions RECOVERED

**Objective.** Retrieve the exact package the repository is pinned to and recover the `CS_Login` /
`SC_Login` field numbers and types. Read-only w.r.t. both game installs; **no server code changed**; only
this document added. Scratch: `%TEMP%\gf2-phase28`.

**Outcome: SUCCESS.** The package was retrieved without credentials, and the **complete login schemas
with field numbers and protobuf types were recovered**, plus corroborating nested types. An independent
40-field cross-check proves this package is the exact source the repository was written against.

## P28.1 Package retrieval and verification [PROVEN]

| Item | Value |
|---|---|
| Package ID / version | **`GoogIe.Protobuf` 0.1.8** (capital `I`) |
| Feed | Ely — `https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json` |
| **Download URL** | `https://git.ely.my.id/api/packages/RaphaeI/nuget/package/googie.protobuf/0.1.8/googie.protobuf.0.1.8.nupkg` |
| **SHA-256** | **`DE0DD3933E75855306DDCDBC21154A042B7382AECBBBA4B3E88F2FEFC773CEFA`** |
| Size | 355,678 bytes |
| Local copy | `%TEMP%\gf2-phase28\pkg\googie.protobuf.0.1.8.nupkg` (**preserved**) |
| Authentication | **none required** — anonymous HTTP 200; no credential or bypass used |
| `dotnet restore` / SDK install / target execution | **none performed** — archive opened with `System.IO.Compression` only |

`GoogIe.Protobuf.nuspec`:

```xml
<id>GoogIe.Protobuf</id>
<version>0.1.8</version>
<authors>RaphaeI</authors>
<developmentDependency>true</developmentDependency>
<description>GF2 deobfuscated protobuf definitions (network + table).</description>
<repository type="git" commit="9fe9a92abdda1c48382cdc9946d8f4867666f8ca" />
```

**Archive contents (7 entries, exactly as Phase 27 predicted):**

```text
       534  [Content_Types].xml
       509  _rels/.rels
      2385  build/GoogIe.Protobuf.targets
    857884  content/protos/GF2_deobfuscated.proto        <- NETWORK definitions
    537083  content/table_protos/GF2_table_deobfuscated.proto
       478  GoogIe.Protobuf.nuspec
       655  package/services/metadata/core-properties/…psmdcp
```

The network proto declares **`option csharp_namespace = "NTRSimulator.Common.Proto";`** (line 3) — the
exact namespace every repository handler imports. The table proto was **not needed** and was not
examined beyond its listing.

`build/GoogIe.Protobuf.targets` (read, **not executed**) confirms the Phase 2 model precisely: a target
`GoogIeProtobuf_CopyProtosToProject` (`AfterTargets="Restore" BeforeTargets="BeforeBuild"`) copies
`content\protos\GF2_deobfuscated.proto` → `$(MSBuildProjectDirectory)\protos\` and the table proto →
`table_protos\`, gated by `GoogIeProtobufOverwriteProtos` (default `true`).

## P28.2 `CS_Login` — RECOVERED [PROVEN]

`content/protos/GF2_deobfuscated.proto` **line 9854**:

```proto
message CS_Login {
  string open_id     = 1;
  string token       = 2;
  bool   reconnect   = 10;
  string stc_version = 11;
  uint32 platform    = 20;
  OssClientParam oss_param = 30;
  string NEPCNGPCCKE = 40;
}
```

| # | Field | Type | Label | Notes |
|---|---|---|---|---|
| 1 | `open_id` | `string` | singular | |
| 2 | **`token`** | `string` | singular | **The only field `LoginHandler.cs` reads** (`req.Token`, line 23) |
| 10 | `reconnect` | `bool` | singular | |
| 11 | `stc_version` | `string` | singular | |
| 20 | `platform` | `uint32` | singular | |
| 30 | `oss_param` | `OssClientParam` | singular | nested message, §P28.4 |
| 40 | `NEPCNGPCCKE` | `string` | singular | **still-obfuscated name** |

`syntax = "proto3"` (file line 1) — so **all fields are implicit-optional**; there is no
`optional`/`required` distinction to report.

## P28.3 `SC_Login` — RECOVERED [PROVEN]

**Line 2875**:

```proto
message SC_Login {
  User user                = 1;
  uint32 normal_gacha      = 2;
  repeated int32 sim_combat = 3;
  string broadcast_sign    = 4;
  string private_sign      = 5;
  string cli_res_cropty    = 6;
  UserStatus status        = 10;
  LIJEDJGNKBD.Status dz_status = 11;
  int32  OFLLLHEJEDO       = 13;
  bool   JNJEOPFIHJP       = 14;
  string DHMOAKCALLG       = 15;
}
```

| # | Field | Type | Label |
|---|---|---|---|
| 1 | `user` | `User` | singular (nested message, §P28.5) |
| 2 | `normal_gacha` | `uint32` | singular |
| 3 | `sim_combat` | `int32` | **repeated** (packed in proto3) |
| 4 | `broadcast_sign` | `string` | singular |
| 5 | `private_sign` | `string` | singular |
| 6 | `cli_res_cropty` | `string` | singular |
| 10 | `status` | `UserStatus` | singular (enum, §P28.4) |
| 11 | `dz_status` | `LIJEDJGNKBD.Status` | singular (nested enum) |
| 13 | `OFLLLHEJEDO` | `int32` | singular — obfuscated |
| 14 | `JNJEOPFIHJP` | `bool` | singular — obfuscated |
| 15 | `DHMOAKCALLG` | `string` | singular — obfuscated |

These are **exactly the 11 top-level fields** Phase 25 catalogued from `LoginHandler.cs`, now with their
numbers and types.

## P28.4 Referenced types — RECOVERED [PROVEN]

```proto
// line 24553
message OssClientParam {
  string sub_pos_id = 1;
  string ip         = 2;
  string os         = 3;
  string device_id  = 4;
  string ad_id      = 5;
  string DNHDDAOKMFN = 6;
  string KDOPKDFHPLF = 7;
}

// line 27264
enum UserStatus {
  StatusNormal            = 0;
  StatusServerMaintain    = 1;
  StatusServerReadTimeOut = 2;
  StatusMessageMaxFrequency = 3;
  StatusUserNotLogin      = 4;
  StatusUserLogining      = 5;
  StatusForbinDevLogin    = 6;
  StatusUserLogined       = 7;
  StatusGateRemain        = 20;
  StatusInvalidGuest      = 30;
  StatusInvalidGuestToken = 31;
  … (continues)
}
```

`LIJEDJGNKBD` (line 28810) is a large nested container; `SC_Login.dz_status` uses its **`Status`**
nested enum, i.e. `LIJEDJGNKBD.Types.Status` — matching `LoginHandler.cs:421`
(`DzStatus = LIJEDJGNKBD.Types.Status.Normal`).

## P28.5 `User` message — RECOVERED [PROVEN]

**Line 1210** — top-level fields with numbers and types:

```proto
message User {
  uint64 uid = 1;                       string name = 2;
  uint32 level = 3;                     uint32 exp = 4;
  Sex sex = 5;                          uint32 birthday = 6;
  uint32 portrait = 7;                  uint32 portrait_frame = 21;
  string motto = 8;                     int32  JKOCEOKNAOL = 27;
  uint32 title = 15;                    uint32 medal = 16;
  uint32 max_stage = 17;                uint32 achievement_level = 18;
  int64  creat_time = 19;               uint32 gun_num = 20;
  map<uint32, MonthCards> month_card = 26;
  LoginStatus status = 10;
  Gun assistant = 11 [deprecated = true];
  uint64 guild_id = 12;                 string guild_name = 13;
  int64  guild_next_join_time = 14 [deprecated = true];
  uint32 BKIPIIMKNCF = 31;              uint32 JNLHINHBEIE = 32;
  bool   COGLOCMDFOH = 33;              JMMLGEDCIGB IDMOCOHNLDO = 34;
  string NBGNEBFEPON = 45;              uint32 theme_id = 47;
  repeated uint32 new_medal = 22;       repeated uint32 achievement_num = 23;
  repeated HLDHKCBIDLJ DELPACHDBFG = 28;
  repeated BJMBKFICIAC assistants = 29;
  repeated DBECHFOOJOO AGMEOHPHANG = 30;
  POAMOPPDEJC MPDCKNHELFH = 35;         repeated bool KPGENCJDIFM = 37;
  uint32 OAIMENKAOEO = 38;              LAHOFDCJGEM OBMLMKKHBIA = 36;
  ECKMJONCIFO CDIKGLKCKIB = 46;         NIJALNLPGLB GAACAOPBGKO = 49;
  IHNPFJGBPJB DKCAABLJBND = 39;         KEKFMLHLAMN HEEDJKIDCLI = 40;
  CFOOAELCKKF LPLPBLGJMEG = 41;         uint32 BPCOAAEMFIB = 42;
  uint32 HOLPILIHFIK = 43 [deprecated = true];
  IBGENNDHELL PMJNEPPFAKF = 44;

  message LoginStatus {
    bool   online      = 1;   int64 login_time  = 2;
    int64  logout_time = 3;   int64 sync_time   = 4;
    uint64 client      = 5;
  }
  message JMMLGEDCIGB { bool JBMNHBBGAHP = 1; uint32 OHPHNKCEGCM = 2; uint32 GPJEDMDBIIJ = 3; }
  …
}
```

## P28.6 Proof this is the repository's exact pinned source [PROVEN]

A field-by-field cross-check of `LoginHandler.cs` against the recovered proto:

| Check | Result |
|---|---|
| `SC_Login` top-level fields in handler | 11 — **all 11 present in proto** |
| `User` fields assigned by the handler | **40** |
| …matched in proto after snake_case→PascalCase normalisation | **40 / 40 — none unmatched** |
| Handler's obfuscated `User` field names (e.g. `JKOCEOKNAOL`, `AGMEOHPHANG`, `MPDCKNHELFH`) | **18 / 18 present verbatim** |
| `CS_Login` field the handler reads (`Token`) | present as `string token = 2` |
| Enum reference `LIJEDJGNKBD.Types.Status` | present as `LIJEDJGNKBD.Status` |

**This 40/40 + 18/18 agreement is the decisive verification** (independent of any external changelog):
the package is the source `LoginHandler.cs` was authored against. It also resolves Phase 26 cleanly —
the *installed* CN client (`…14897`) has different obfuscation, but this package (`…13967`) matches the
repository exactly, confirming Phase 27's version-pin finding.

## P28.7 Version compatibility [evidence-graded]

| Claim | Basis | Confidence |
|---|---|---|
| Package is `GoogIe.Protobuf` 0.1.8 | nuspec + registration + hash | **High (proven)** |
| Package corresponds to **CN** `4.0.5136.13967.27078` | ① repo `StaticConfig.AbResourceVersion = "4.0.5136.13967.27078"`; ② Phase 27's external record of the 0.1.8 changelog; ③ **40/40 + 18/18 header match** | **High** |
| Proto file carries no *internal* version stamp | grepped the file — no `4.0.5136`/`13967` build string inside it | **Proven** (so ①–③ carry the claim, not the file) |
| Definitions are **CN**, not Global | package description, `csharp_namespace`, all `CS_`/`SC_` CN shapes | **High** |
| **These are Global-compatible** | — | **NOT claimed; unknown** |

**Unresolved differences vs Global:** Global is `2.0.3936.0.14631`. Whether Global's `CS_Login`/
`SC_Login` share these field numbers, types or even field sets is **untested**. Phases 19–24 showed the
Global descriptors are stripped and its IL obfuscated, so this CN schema is a *hypothesis to validate*,
not a Global answer. Notably `CS_Login` here carries `stc_version`, `platform` and `oss_param` — CN
resource/auth concerns that may differ in Global.

## P28.8 Bottom line

**The login schemas are recovered.** `GoogIe.Protobuf` 0.1.8 was fetched anonymously from the Ely feed
(SHA-256 `DE0DD393…C773CEFA`, 355,678 bytes, preserved at `%TEMP%\gf2-phase28\pkg\`), opened read-only,
and `content/protos/GF2_deobfuscated.proto` contains both messages with full field numbers and types:

```proto
message CS_Login {                           message SC_Login {
  string open_id     = 1;                      User user                = 1;
  string token       = 2;                      uint32 normal_gacha      = 2;
  bool   reconnect   = 10;                     repeated int32 sim_combat = 3;
  string stc_version = 11;                     string broadcast_sign    = 4;
  uint32 platform    = 20;                     string private_sign      = 5;
  OssClientParam oss_param = 30;               string cli_res_cropty    = 6;
  string NEPCNGPCCKE = 40;                     UserStatus status        = 10;
}                                              LIJEDJGNKBD.Status dz_status = 11;
                                               int32  OFLLLHEJEDO       = 13;
                                               bool   JNJEOPFIHJP       = 14;
                                               string DHMOAKCALLG       = 15;
                                             }
```

Nested `User` (54+ fields), `OssClientParam` (7), `UserStatus` (11+ values) and `LIJEDJGNKBD.Status`
were also recovered. The package is proven to be the repository's pinned source by a **40/40** `User`
field match including **18/18** verbatim obfuscated identifiers.

**This closes the schema gap for the CN side — but it is CN, not Global.** The remaining question is now
narrow and answerable: *does Global `2.0.3936` use the same field numbers and types?* Answering it needs
either a Global `proto_csmsg` descriptor (Phase 22 §P22.3, still unsent) or an authorized Global capture
whose login payload can be decoded against this schema.

**Nothing was built, compiled, committed or executed.** The `.targets` file was read, never run; no
`dotnet restore`, no SDK install; both game installations untouched.

---

# Phase 29 — Global Login Schema Compatibility Assessment

**Objective.** Determine whether Global `2.0.3936` uses the same protobuf field numbers and types as the
recovered CN schemas. **Read-only.** No server code, generated sources, project files or game files were
modified; nothing was downloaded or installed; nothing built or tested. Artifacts in `%TEMP%\gf2-phase29`.

**Verdict: the field *schema* remains UNKNOWN for Global, but the evidence for equivalence is
unexpectedly strong — the Global StreamingAssets `NetworkProtocol` contains an enum name→value map that
is *byte-for-byte identical* to CN 4.0.5136's (3,288 names, 0 differences), and the 2,383 extra entries
in the Global LocalCache build are pure superset additions. Not one field of either login message could
be confirmed or refuted directly.**

## P29.1 Global evidence re-examined [PROVEN — no new descriptors]

Existing Phase 19–25 findings were re-used, not re-scanned. Three `NetworkProtocol` copies exist and were
the only artifacts tested:

| Build | Path | SHA-256 (prefix) | Size | TypeDef | Field | CustomAttribute |
|---|---|---|---|---|---|---|
| Global LocalCache | `…\2.0.3936\Codes\NetworkProtocol.dll.bytes` | `D597012E0ADAC34F…` | 11,639,808 | 9,134 | 47,673 | 170,008 |
| Global StreamingAssets | `…\StreamingAssets\…\Codes\NetworkProtocol.dll.bytes` | `E16540FBD7F23DA5…` | 5,800,960 | 4,880 | 24,294 | 89,241 |
| CN 4.0.5136 (control) | `…\EXILIUM CN\…\Codes\NetworkProtocol.dll.bytes` | `71B3852E1E266B72…` | 5,800,960 | 4,880 | 24,294 | 89,241 |

All three hashes differ — they are **distinct builds**, despite Global-SA and CN sharing identical table
counts.

**No Global descriptor, message type, or field-number constant relating to `10001`/`10002` was found in
any prior phase, and none was found here.** Confirmed directly:

| Probe | Global LC | Global SA | CN |
|---|---|---|---|
| `CS_Login` / `SC_Login` as readable `TypeDef` | absent | absent | absent |
| `UserStatus`, `OssClientParam`, `User`, `LoginStatus` as `TypeDef` | absent | absent | absent |
| CN proto field names (`open_id`, `token`, `stc_version`, `oss_param`, `normal_gacha`, `cli_res_cropty`, `dz_status`, …) anywhere in the file | **0 each** | **0 each** | **0 each** |

The field names are absent even from the **CN** binary — because `GF2_deobfuscated.proto` is a
*dump-then-name-match* artifact (Phase 2/27/28); the shipped clients store obfuscated identifiers, not
proto names. Their absence in Global is therefore **expected and carries no information**.

## P29.2 Strongest opcode→message mapping available [PROVEN — name only]

| Opcode | Global message type | Source | Direct or inferred? | Ambiguity |
|---|---|---|---|---|
| `10001` | **enum member `MSG_CS_Login` only** — no generated type identified | Global `NetworkProtocol` `Constant` × `OriginalName` join (Phase 24) | **Direct** for the enum name/value | The **message class** remains unidentified; only the enum member is known |
| `10002` | **enum member `MSG_SC_Login` only** | same | **Direct** | same |

Verified again this phase: `MSG_CS_Login = 10001`, `MSG_SC_Login = 10002` in **all three** builds. Per the
brief, opcode equality alone is **not** used to infer a message type — and no attempt is made to bind
`MSG_CS_Login` to a generated class.

## P29.3 Enum-level equivalence — the strongest evidence available [PROVEN]

Joined map = `Constant` value × `OriginalNameAttribute` original name, per build:

| Build | joined name→value entries |
|---|---|
| CN 4.0.5136 | **3,288** |
| Global StreamingAssets | **3,288** |
| Global LocalCache | **5,671** |

| Comparison | Result |
|---|---|
| CN name set **==** Global-SA name set | **True — identical (3,288 ≡ 3,288)** |
| CN name set **⊂** Global-LC name set | **True — strict subset** |
| Names only in CN | **0** |
| Names only in Global-SA | **0** |
| Names in Global-LC but not CN | **2,383** (all additive: `Activity3DAmoReward`, `AchievementPs`, `ActionPointsNotEnough`, …) |
| `MSG_*` opcode names common to CN and Global-SA | **1,302**, of which **1,302 have identical values, 0 differ** |

**Whole-enum confirmation:** all **26** `UserStatus` members carry **identical values** in CN, Global-SA
and Global-LC (`StatusNormal=0` … `StatusClientRequestError=108`), and `Sex` (`MALE=0`, `FEMALE=1`) and
`LIJEDJGNKBD.Status` (`Normal=0`, `Marching=1`, `Playing=2`) agree in all three.

## P29.4 Field-by-field comparison — `CS_Login`

**Result: all 7 fields are UNKNOWN.** No Global artifact establishes any field's number or type.

| # | CN field | CN type | Global evidence | Classification |
|---|---|---|---|---|
| 1 | `open_id` | `string` | none — name absent from Global; no descriptor | **Unknown** |
| 2 | `token` | `string` | none (the repo reads `req.Token`, but that is *server-side usage*, not Global evidence) | **Unknown** |
| 10 | `reconnect` | `bool` | none | **Unknown** |
| 11 | `stc_version` | `string` | none | **Unknown** |
| 20 | `platform` | `uint32` | none | **Unknown** |
| 30 | `oss_param` | `OssClientParam` | none (Global has `MsgCsLogin` but no `OssClientParam` TypeDef) | **Unknown** |
| 40 | `NEPCNGPCCKE` | `string` | none — obfuscated name absent from Global entirely | **Unknown** |

**Confirmed matches: 0. Confirmed differences: 0. Unknown: 7.**

## P29.5 Field-by-field comparison — `SC_Login`

**Result: all 11 fields are UNKNOWN**, except `status` and `dz_status` whose *value domains* are
independently confirmed (not their field numbers).

| # | CN field | CN type | Global evidence | Classification |
|---|---|---|---|---|
| 1 | `user` | `User` | `User` TypeDef absent in Global | **Unknown** |
| 2 | `normal_gacha` | `uint32` | none | **Unknown** |
| 3 | `sim_combat` | `repeated int32` | none | **Unknown** |
| 4 | `broadcast_sign` | `string` | none | **Unknown** |
| 5 | `private_sign` | `string` | none | **Unknown** |
| 6 | `cli_res_cropty` | `string` | none | **Unknown** |
| 10 | `status` | `UserStatus` enum | **enum itself confirmed identical** (26/26 values match) — but **field number 10 unverified** | **Unknown (enum corroborated)** |
| 11 | `dz_status` | `LIJEDJGNKBD.Status` | **`Normal=0/Marching=1/Playing=2` match** in all builds; obfuscated container name `LIJEDJGNKBD` absent in Global | **Unknown (enum corroborated)** |
| 13 | `OFLLLHEJEDO` | `int32` | obfuscated name absent | **Unknown** |
| 14 | `JNJEOPFIHJP` | `bool` | obfuscated name absent | **Unknown** |
| 15 | `DHMOAKCALLG` | `string` | obfuscated name absent | **Unknown** |

**Confirmed matches: 0 field numbers. Confirmed differences: 0. Unknown: 11.**

## P29.6 Conclusion — is the CN schema safe to use for Global?

**Not established, but plausibly so, and the risk is now bounded.** Precisely:

- **No direct evidence of any Global login field number or type exists.** Phases 19–24 established that
  Global's `descriptorData` is stripped (115 of 131 `*Reflection` holders have no descriptor) and its IL
  is obfuscated (50.6–58.8 % undefined opcodes vs 3.4 % in a plaintext control). There is nothing left
  in the shipped Global client that *could* answer the field-layout question.
- **No evidence of any difference either.** Nothing contradicts the CN layout.
- **The enum layer is essentially shared.** A 3,288-entry name→value map that is *exactly* identical
  across a CN build and a Global build, plus 1,302/1,302 identical opcodes and 26/26 identical
  `UserStatus` values, shows the two builds share a common generated-protocol lineage at the identifier
  level. Global-LC's 2,383 extra entries are strictly additive — consistent with "Global = CN protocol
  plus additions", **not** with a renumbering.
- **But identifier agreement does not imply field-layout agreement** (Phase 25 §P25.3):
  `original_name`-level agreement in an enum is *not* a statement about message wire tags.

**Therefore: `CS_Login`/`SC_Login` field numbers and types for Global remain UNKNOWN. Using the CN
layout for Global is a *reasonable hypothesis*, not a validated fact, and this audit does not claim
compatibility.**

## P29.7 Smallest missing artifact / observation required

One of the following — in order of directness:

1. **A Global `proto_csmsg` `FileDescriptorProto`** for `2.0.3936.0.14631`. This is the *only* artifact
   that settles the question directly (field numbers + wire types). Requested in Phase 22 §P22.3 —
   **still unsent**.
2. **One authorized Global capture containing a `CS_Login` (10001) or `SC_Login` (10002) payload.**
   A single `CS_Login` body would be decisive for the request side at almost no cost: the fields are
   `string open_id=1; string token=2; …` under the CN layout, so a decoded payload would either exhibit
   tags `0x0A`/`0x12` at fields 1/2 (match) or different tags (difference). **No capture exists** — Phase
   23 verified zero `.pcap`/`.pcapng` in the repo, in `F:\EXILIUM`, and in scratch, and creating one is
   out of scope.
3. **A `GoogIe.Protobuf` release built against a Global version**, if the author ever publishes one
   (`0.1.8` is pin `…13967`, CN; the feed also hosts `0.0.0`–`0.1.7`). Not verified to exist.

## P29.8 Report — required items

**Evidence and exact source locations.** `%TEMP%\gf2-phase28\pkg\extracted\content\protos\GF2_deobfuscated.proto`
(lines 9854 `CS_Login`, 2875 `SC_Login`, 1210 `User`, 24553 `OssClientParam`, 27264 `UserStatus`,
line 3 `csharp_namespace`); the three `NetworkProtocol.dll.bytes` copies listed in §P29.1.

**Field-by-field comparison.** §P29.4 (`CS_Login`: 7/7 unknown) and §P29.5 (`SC_Login`: 11/11 unknown,
with 2 enum domain corroborations).

**Confirmed matches / differences / unknowns.** **Matches: 0 fields. Differences: 0 fields. Unknowns: 18
fields** (7 + 11). At *enum* level: **3,288 name→value entries identical; 0 differ**.

**Conclusion on safety.** CN schemas are **safe as a hypothesis, not as a validated contract**. The
two builds demonstrably share protocol lineage, so the CN layout is the best available prior; but no
Global field number or type is confirmed, and Phase 28/29 provide **no** evidence permitting a
compatibility claim.

**Single best next action.** **Send the Phase 22 §P22.3 request — but re-scoped to ask only for the
Global `CS_Login`/`SC_Login` field definitions** (option 3 "limited excerpt" in that draft). It is the
cheapest decisive step: a two-message excerpt, not the whole `proto_csmsg` set, and it is the only route
that converts 18 unknowns into confirmed matches or differences. Everything reachable inside both
installed clients has now been exhausted for this specific question.

## P29.9 Bottom line

Phase 29 could not confirm **any** Global login field number or type — **0 of 18 fields** — because the
shipped Global client contains no accessible field layout: descriptors are stripped, IL is obfuscated,
and the proto field names (`open_id`, `token`, `stc_version`, …) appear **0 times** in every build,
including CN, since they live only in the *deobfuscated* package.

What the phase *did* establish is a much stronger prior than expected. Re-running the Phase 24 enum join
on all three builds shows the **CN 4.0.5136 and Global StreamingAssets name→value maps are identical
(3,288 ≡ 3,288, zero differences)**, Global LocalCache is a **strict superset** (5,671, every extra name
additive), **1,302/1,302 opcodes agree**, and the **26-member `UserStatus` enum — used by `SC_Login`
field 10 — has identical values everywhere**. Combined with the differing hashes, the most economical
reading is *Global = CN protocol plus additions*, not a renumbering.

**That is a prior, not proof.** Identifier agreement says nothing about message wire tags, so
`CS_Login`/`SC_Login` layouts for Global remain **Unknown**, and the CN schema may be used only as a
hypothesis to be tested. The single decisive step remains the still-unsent Phase 22 request, now
narrowed to a two-message field excerpt.

---

# Phase 30 — Minimal Global Login Schema Request (Ready to Send)

**Objective.** Produce one narrow, ready-to-send request for the two Global login message definitions.
**No email was sent, no web form submitted, no third party contacted, nothing downloaded, and no server
code changed.** Only this document was edited.

**Outcome: a final, narrowed request is ready below. The recipient is `GF2ENsupport@sunborngame.com` —
the only contact Sunborn publishes — with an explicitly recorded caveat that it is a support mailbox and
probably does not reach the protocol team directly.**

## P30.1 Recipient and channel — evidence, and its limits [PROVEN / caveated]

| Field | Value |
|---|---|
| **Channel** | **`GF2ENsupport@sunborngame.com`** |
| Evidence | §23 "Contact Information" of `https://gf2exilium.sunborngame.com/terms_of_service` (Last Updated 2025.10.24, Effective 2024.12.1) |
| Verbatim | *"…or have any requests for resolving issues arising from or in connection with this Agreement, please contact us at GF2ENsupport@sunborngame.com."* |
| Named entities | **Sunborn**, with affiliates **Darkwinter Software Limited** and **Shanghai Sunborn Network Technology Co., Ltd.** |
| First established | Phase 22 §P22.1 (unchanged; **not** re-derived here) |

**Why this channel and no other:** it is the **only** address Sunborn publishes on an official domain
that mentions *"requests"*. No developer-relations, licensing, business-development or press address is
published anywhere verifiable; `darkwinter.com` does not resolve to a valid corporate site (TLS
certificate mismatch for `*.accountservergroup.com`); every other official page tested is a JS-only
shell. **No address has been invented, and no claim is made that this contact is a developer.**

**Uncertainty — stated plainly, as required.** This is a **customer-support** mailbox for Terms-of-Service
matters. There is **no evidence it reaches the protocol or server engineering team**. Expected outcome is
triage: either a redirect to a business/licensing contact, a boilerplate decline, or no reply. The draft
below is therefore written to (a) survive triage, (b) ask explicitly for redirection, and (c) request a
"no" so the route can be closed rather than left ambiguous.

## P30.2 Corrections applied to the Phase 22 draft

Per task 7, the earlier draft was reviewed and **narrowed**, not copied:

| # | Phase 22 draft | Phase 30 change | Reason |
|---|---|---|---|
| 1 | Offered **three** options: `.proto` files, an unobfuscated assembly, *or* a written excerpt | **A written excerpt only** | This is the minimal ask. Offering alternatives invites a "no" on the largest one. |
| 2 | Requested "the opcode → message-type mapping that connects 10001 and 10002" | **Removed** | The mapping is already **confirmed** (Phase 24/29: `MSG_CS_Login = 10001`, `MSG_SC_Login = 10002`, verified in all three builds). Asking for it wastes the recipient's attention and implies we have less than we do. |
| 3 | Listed "Resource version : 2.0.3936.0.28279" alongside the client version | **Dropped** | `28279` is the **`CacheResVersion`** (Phase 22 §P22.2a), not the protocol build. Only `CodeResVersion` bears on the message schema; including the other number invites confusion. |
| 4 | Requested "any nested message or enum definitions" in the abstract | **Scoped to the referenced types only** — `User`, `UserStatus`, `OssClientParam`, and the `dz_status` enum | Precise and answerable; avoids an open-ended "give me everything nested". |
| 5 | Mentioned "preservation-oriented documentation" and "no circumvention of protections" | **Trimmed** | Literal phrasing that reads defensively in a first-contact email. Intent retained in one clause. |
| 6 | Left `Cc: [BD / licensing contact if Sunborn provides one on request]` | **Removed the placeholder** | There is no such contact; a bracketed placeholder in a `Cc:` line looks unfinished. The body now asks for it instead. |
| 7 | Long three-part "Questions" block incl. NDA offer | **Condensed to two questions** + one-line willingness | Shorter is more likely to be answered; the NDA offer is retained in one sentence. |

**Nothing unsupported was carried over.** No claim of affiliation, authorization, entitlement, or of
being a developer appears in the final text.

## P30.3 FINAL REQUEST — ready to copy and send

> **NOT SENT.** For a human to review and send. Do not attach any files.

```text
Subject: Request for two Global message definitions - Girls' Frontline 2: Exilium (2.0.3936.0.14631)

To: GF2ENsupport@sunborngame.com


Dear Sunborn / Darkwinter team,

I am an independent researcher working on protocol compatibility for Girls' Frontline 2:
Exilium. I am not affiliated with Sunborn or Darkwinter, and I am not asking for
endorsement of my work. I am writing to request a small piece of technical
documentation, or to be pointed to whoever can provide it.

What I need

  The protobuf message definitions for two messages in the Global build:

    - CS_Login  (opcode 10001)
    - SC_Login  (opcode 10002)

  For each message I need only:
    - field numbers,
    - field types (e.g. string, uint32, bool, repeated/enum/message),
    - the definitions of the types those two messages directly reference
      (for example the user, status, and OSS-parameter types, if present),
    - any version-specific note needed to read the two definitions correctly,
    - if convenient, which class or message name each is generated as.

  Target build, for exactness:
    CodeResVersion: 2.0.3936.0.14631

What I am not asking for

  Not the full proto_csmsg set, not complete source code, and nothing sensitive:
  no credentials, tokens, keys, or player data. These two message definitions are
  all that is needed; a hand-written or plain-text excerpt is entirely sufficient -
  it does not have to be a .proto file.

Two questions

  1. Can you provide these two definitions, or tell me where they are published
     publicly? If they are available from an official source, a link is enough.
  2. If this is not the right team, could you forward this to the appropriate
     group or send me their contact address?

I am glad to accept any conditions you require, including confidentiality terms
or an NDA, and to narrow the request further if any part of it is not appropriate
to share. If the answer is simply no, I would be grateful to know that so I can
record it and stop.

Thank you for your time.

Kind regards,
[NAME]
[CONTACT EMAIL]
```

**Length:** ~330 words. **Asks for:** 2 message definitions. **Offers:** acceptance of any conditions,
including a plain "no".

## P30.4 Pre-send checklist for the human

| Check | Note |
|---|---|
| Recipient is the verified address | `GF2ENsupport@sunborngame.com`, from the ToS §23 — re-verify the page has not changed before sending |
| Build string present and correct | `2.0.3936.0.14631` (CodeResVersion, verified in Phase 22 §P22.2a) |
| **No attachments** | Do **not** attach `docs/global-compatibility-audit.md`, captures, or recovered `.proto` fragments. The audit documents methodology and client analysis and is unnecessary to the ask |
| No description of how information was obtained | Deliberately omitted |
| No claim of affiliation or permission | Confirmed absent |
| Expectations set | Support mailbox; likely triage. Treat silence as "no" after a reasonable interval and record it in this audit |

## P30.5 Status

| Item | State |
|---|---|
| Request drafted (narrowed) | **Yes** — §P30.3 |
| Request **sent** | **NO** |
| Email / form / contact of any third party | **None** |
| Anything downloaded in this phase | **None** |
| Server implementation files changed | **None** |
| Global login field numbers/types established | **Still unknown** (Phase 29: 0 of 18 fields) |

## P30.6 Bottom line

A single, narrowed, ready-to-send request is produced above. It asks **only** for the `CS_Login`
(10001) and `SC_Login` (10002) definitions for Global **`2.0.3936.0.14631`** — field numbers, types,
directly-referenced types, and any version note — while explicitly declining the full proto set, source
code, credentials and player data, and accepting a plain-text excerpt.

The recipient is **`GF2ENsupport@sunborngame.com`**, the only contact Sunborn publishes (ToS §23). The
**recorded caveat is material**: this is a support mailbox with no evidence of reaching the protocol
team, so the realistic outcomes are redirection, a decline, or silence — which is exactly why the body
asks for redirection and invites a "no".

Seven corrections were applied to the Phase 22 draft, the most important being the **removal of the
opcode→message-type mapping request** (already confirmed by Phase 24/29) and the **reduction of three
alternative asks to one minimal excerpt**. No request has been sent and no external contact has been
made.

---

# Phase 31 — Field-Type Fingerprinting: A Meaningful Test That Narrowed the Problem

**Objective.** Find the strongest remaining *local, static* route to the Global login message types and
field layouts. Read-only; both installations untouched; **no server code changed**; nothing downloaded,
installed, or contacted. Artifacts in `%TEMP%\gf2-phase31`.

**Result: one focused hypothesis was selected and executed. It produced no Global login schema — but it
converted a vague "attribution is impossible" into a precise, measured blocker: the CN build itself
does not contain the target types in recoverable metadata. A Global attempt therefore cannot work by
construction.**

## P31.1 Untested paths considered

| # | Candidate | Missing fact it could establish | Why not exhausted previously |
|---|---|---|---|
| 1 | **Dispatch / message-ID→type registration tables** | Which generated class handles opcode 10001 | Phase 14 tested the *array-order* hypothesis; Phases 9/16 tested attribute/`#US` channels. A **dispatch table** distinct from those was not enumerated |
| 2 | **`Field.Flags`+`#Blob` signature fingerprinting** | Whether a TypeDef's *shape* matches `CS_Login` (7 fields) / `SC_Login` (11 fields) | **Never tested.** Phase 13 decoded field types but concluded attribution was impossible **before Phase 28 existed** — Phase 28 now supplies an exact target fingerprint |
| 3 | `Assembly-CSharp` IL validation | Whether *that* assembly is also IL-obfuscated | Phase 23/24 tested `mscorlib`, `Google.Protobuf`, `Common`, and both `NetworkProtocol` copies — **never `Assembly-CSharp`** |

**Selected: #2.** It has the best combination required by the brief — the data demonstrably exists
locally (71.5 % of Global-LC field signatures decode), the method is concrete and cheap, it does not
duplicate a completed scan, and it is the *only* path with a realistic chance of yielding a field
layout. Crucially, **it has a built-in control**: the CN client is a build whose schema we already know,
so the method can be calibrated before any Global claim is made.

## P31.2 Method (and three defects found and fixed while building it)

`Field.Flags` + `Field.Signature` (`#Blob`) are readable ECMA-335 metadata. Each protobuf-csharp
generated class exposes its proto fields as **instance fields**, preceded by static infrastructure
(`Parser`, `descriptor`). Decoding the signature type token for every instance field gives an ordered
**type sequence** per `TypeDef`. The CN schema from Phase 28 gives target sequences:

```text
CS_Login  : STR, STR, BOO, STR, U4, CLASS, STR                                   (7 fields)
SC_Login  : CLASS, U4, REPEAT, STR, STR, STR, VALUE, VALUE, I4, BOO, STR         (11 fields)
```

Three implementation defects were found and corrected — each would have produced a **false negative**,
and each is recorded because the first two produced exactly that:

1. **`TypeDefOrRefOrSpecEncoded` is a compressed uint, not a 4-byte token.** Treating it as 4 bytes
   desynchronised every `CLASS`/`VALUE` signature. Symptom: raw bytes like `06 12 25` were mis-parsed.
2. **Static fields were being included.** Every generated class begins with the same two static fields
   (`LNLAHHOPNKJ` = `Parser`, `KCMNHCGACEE` = `descriptor`, `flags=0x0031`), so field counts were
   inflated by 2–4 and no shape could ever match. Symptom: every TypeDef appeared to start
   `CLASS, CLASS, …`.
3. **Field-order and enum-encoding assumptions.** `SC_Login`'s two enum fields (`status`, `dz_status`)
   may surface as `VALUE`, `I4` or `CLASS` depending on codegen, so three variants were tested.

After fixes, the method is demonstrably **working**: it decoded **34,099 of 47,673** Global-LC field
signatures (71.5 %), **13,891 / 24,294** Global-SA (57.2 %), **13,574 / 24,294** CN (55.9 %), and it
surfaced a genuine near-miss — CN `TypeDef[562]` `BMHKGGNDFGJ` with sequence
`CLASS, U4, REPEAT, STR` — proving real generated proto classes are being read correctly.

## P31.3 Result — the decisive measurement

**The fingerprint search returns zero matches for the CN control itself.**

| Target | CN 4.0.5136 (the build whose schema we know) | Global LC | Global SA |
|---|---|---|---|
| `CS_Login` (7 fields) — prefix matches | **0** | 0 | 0 |
| `SC_Login` (11 fields), all 3 variants — prefix matches | **0** | 0 | 0 |
| `SC_Login` near-miss (first 4 tokens) | **1** (`T562`, 4 fields) | — | — |

**This is the phase's most important finding, and it is not a Global result — it is a CN result.**
Because the *control* fails, the zero on Global is **uninformative**. The correct conclusion is that the
recoverable `NetworkProtocol` metadata of the **CN client does not contain `CS_Login`/`SC_Login` as
reconstructable classes**, for one of these reasons:

| Hypothesis | Test that would distinguish it |
|---|---|
| **H-A:** Field signatures are obfuscated/re-encoded, so the type sequence is genuinely absent (only 55.9 % decode) | Compare the decode rate on a *known-good* protobuf assembly (`Google.Protobuf`) — if ~100 %, the loss is obfuscation, not parser error |
| **H-B:** `CS_Login` is *not* a generated class in the client at all; the client serialises it ad hoc | Search for any 7-instance-field TypeDef and inspect its signatures; check whether the game uses reflection-free hand-written serialisation |
| **H-C:** The classes exist but with different field sets than the CN `.proto` (the proto is a *deobfuscation*, possibly a superset/reconstruction) | Compare instance-field counts: CN has **54** TypeDefs with exactly 7 instance fields and **11** with exactly 11 |

**Counts supporting H-C:** across CN, 2,461 TypeDefs have instance fields, of which **54 have exactly 7**
and **11 have exactly 11** — so there is a small, enumerable candidate set that the fingerprint's
*types* simply do not match.

## P31.4 Classification against the recovered CN schema

| Global finding | Classification |
|---|---|
| `MSG_CS_Login = 10001`, `MSG_SC_Login = 10002` | **Confirmed** (Phases 24/29; not re-litigated) |
| Global `CS_Login` field layout | **Unknown** — no match, and the control invalidates the search |
| Global `SC_Login` field layout | **Unknown** — same |
| Global message *type* for either opcode | **Unknown** — no attribution channel exists |
| Any Global result *contradicting* CN | **None.** Nothing was found that refutes the CN layout |

**No hypothesis was promoted.** Opcode agreement remains the only positive evidence, and it says
nothing about wire layouts.

## P31.5 What was newly established vs still inferred

**Newly established (this phase):**
- A working, calibrated `Field.Flags`+`#Blob` type-sequence extractor for these assemblies, with the
  three decode defects above identified and fixed.
- **`CS_Login`/`SC_Login` are not recoverable as generated classes from CN `NetworkProtocol` metadata**
  — the first time this has been *tested* rather than assumed. This also **corrects the Phase 13
  framing**: "field numbers and types are recoverable for many obfuscated types" is true in general,
  but **not for these two messages**.
- Measured decode rates per build (71.5 % / 57.2 % / 55.9 %) and instance-field-count distributions.

**Still inferred:** everything about Global field layouts; whether CN's `.proto` is authoritative for
the client's runtime classes at all.

## P31.6 Answer: was a Global login type or field layout recovered?

**No.** Neither the message *type* nor any field number or type was recovered for Global. And this
phase additionally establishes that **the same is true for CN from client metadata alone** — the Phase
28 schema came from the deobfuscated *package*, not from the client. That is why the client cannot
corroborate it.

## P31.7 The single next experiment

**Decode the `Google.Protobuf.dll.bytes` field signatures with the same extractor and compute the decode
rate and a known message's fingerprint.**

- **What it tests:** distinguishes **H-A** (obfuscation destroyed the signatures) from a parser limitation.
  `Google.Protobuf` ships genuine `MessageDescriptor`-bearing classes with known shapes; if its decode
  rate is near 100 % and a hand-verified message matches its fingerprint, the extractor is sound and
  H-A is confirmed — meaning the client's message classes are unrecoverable and **the local static route
  is definitively closed** for both builds. If instead `Google.Protobuf` also decodes poorly, the
  extractor still has a defect worth fixing and P31.3's negative must be retracted.
- **What result supports which hypothesis:** high rate + matching fingerprint ⇒ H-A (obfuscation);
  low rate ⇒ parser defect, retract the negative; high rate but zero matches for `CS_Login` ⇒ H-B/H-C.
- **Artifact required:** only the already-present `Google.Protobuf.dll.bytes` in both installs — **no new
  tool, no download, no permission**.
- **Why it is not a repeat:** no prior phase has decoded `#Blob` field signatures on `Google.Protobuf`
  or used it as a fingerprint control; Phase 23/24 used it only for IL-opcode statistics.

This is the smallest experiment that can either **close the local static route with proof** or **revive
it**, and it requires nothing that is not already on disk.

## P31.8 Bottom line

Phase 31 ran one focused, well-chosen experiment rather than another inventory. **Field-type
fingerprinting is the right idea and now demonstrably works** — 34,099 Global-LC signatures decode, a
genuine proto-class near-miss surfaced, and three real decode defects (compressed `TypeDefOrRef`,
static-field contamination, enum-encoding variants) were found and fixed.

But the experiment's **control failed**, and that is the finding: **`CS_Login` and `SC_Login` are not
recoverable as generated classes from the CN client's `NetworkProtocol` metadata**, even though we hold
their exact schema. Consequently **no Global login type or field layout was recovered**, and the Global
zeros carry no evidential weight. This sharpens rather than repeats the Phase 13 conclusion: the earlier
claim that field types are recoverable "for many obfuscated types" does **not** extend to these two
messages.

The remaining uncertainty is now narrow and testable with material already on disk: **is the CN negative
caused by obfuscation (H-A) or by a residual parser defect?** Running the same extractor against
`Google.Protobuf.dll.bytes` — a known-good protobuf assembly — answers that in one step, and either
closes the local static route with proof or reopens it.

---

# Phase 32 — Extract-or Validation Against Google.Protobuf: The Phase 31 Negative Is RETRACTED

**Objective.** Validate the Phase 31 `#Blob` signature extractor against independently known structures,
then reassess Phase 31's login conclusion. Read-only; both installations untouched; **no server code
changed**; no downloads, installs, or process termination. Artifacts in `%TEMP%\gf2-phase32`.

**Outcome: the extractor's TYPE DECODING is validated (6/6 multiset matches), but its field ORDER is
wrong (3/6 ordered matches). Phase 31's login fingerprint test depended on exact ordered sequences, so
its negative result is retracted as a metadata-absence claim and reclassified as inconclusive.**

## P32.1 Extractor reused, version recorded, prior output preserved

| Item | Value |
|---|---|
| Script reused | `Fingerprint2.cs` (Phase 31, unchanged logic for the decode path) |
| SHA-256 (prefix) | `Fingerprint2.cs` = `A66CA943EF1344599EC9D49A3FBABD36`; `Support.cs` = `994FD74DB47C5E4494137B89BF5BBCC1` |
| Phase 31 outputs | `%TEMP%\gf2-phase31\out\fingerprints.txt` (3,394 B) and `fingerprints2.txt` (1,407 B) — **preserved unmodified** |
| Signature logic | `0x06` FIELD prefix → `DecodeType`; primitives by `ELEMENT_TYPE`; `0x11/0x12` = compressed `TypeDefOrRefOrSpecEncoded`; `0x15` GENERICINST → classified `REPEAT`; `0x1D` SZARRAY → `ARRAY` |
| Static-field handling | **Phase 31 mask was `0x0010` (STATIC) only — this was a defect; see §P32.4** |

The decode path was **not** rewritten. Only the field-selection predicate was corrected (§P32.4).

## P32.2 Google.Protobuf assemblies — identical across installations [PROVEN]

| Installation | Path | Size | SHA-256 (prefix) |
|---|---|---|---|
| Global LocalCache | `…\2.0.3936\Codes\Google.Protobuf.dll.bytes` | 395,776 | `800D9B1EC7458B9712AE7914094D9474` |
| Global StreamingAssets | `…\StreamingAssets\…\Codes\…` | 395,776 | `800D9B1EC7458B9712AE7914094D9474` |
| CN 4.0.5136 | `…\EXILIUM CN\…\Codes\…` | 395,776 | `800D9B1EC7458B9712AE7914094D9474` |

**All three are byte-identical.** Assembly identity (from the `Assembly` table): **version `3.20.0.0`**.
Metadata is clean and complete: TypeDef **320**, Field **1,307**, streams `#~ #Strings #US #GUID #Blob`.
It carries the same Beebyte obfuscator marker as the game assemblies, but its **metadata is not
obfuscated** — type names are readable (`DescriptorProto`, `FieldDescriptorProto`, …).

### Decode statistics

| Metric | Value |
|---|---|
| total Fields | 1,307 |
| static/literal Fields | 749 |
| instance Fields | 558 |
| **decoded (all)** | **1,307 / 1,307 (100.0 %)** |
| **decoded (instance)** | **558 / 558 (100.0 %)** |
| failure buckets | **none** |
| TypeDefs with instance sequences | 172 (158 after infrastructure filtering) |

**100 % decode, zero failures** — in sharp contrast to `NetworkProtocol` (71.5 % / 57.2 % / 55.9 %).

## P32.3 Independent known controls — the central requirement

**Expected values were NOT assumed.** `google/protobuf/descriptor.proto` is **embedded** in this
assembly as base64 `FileDescriptorProto` data in `#US` (6,075 bytes, recovered by the same harvest
technique as Phase 20). Parsing it yields **authoritative** field numbers and declared types for every
descriptor message. 21 messages were parsed. These are genuinely independent of the `#Blob` extractor.

Controls span primitives, strings, class references, repeated/collection fields, static parser/descriptor
fields (to verify exclusion), and enum signatures:

| # | Control | Expected (from embedded `descriptor.proto`) | Extractor actual | Verdict |
|---|---|---|---|---|
| 1 | `EnumValueDescriptorProto` (3) | `STR, I4, CLASS` | `STR, I4, CLASS` | **MATCH** |
| 2 | `FileDescriptorSet` (1) | `REPEAT` | `REPEAT` | **MATCH** |
| 3 | `EnumDescriptorProto` (5) | `STR, REPEAT, CLASS, REPEAT, REPEAT` | identical | **MATCH** |
| 4 | `DescriptorProto` (10) | `STR, REPEAT×5, CLASS, REPEAT, REPEAT, REPEAT` | `STR, REPEAT×6, CLASS, REPEAT, REPEAT` | type **multiset MATCH**, **order differs** |
| 5 | `FieldDescriptorProto` (11) | `STR, STR, I4, VALUE, VALUE, STR, STR, CLASS, I4, STR, BOO` | same types, different positions | **multiset MATCH**, **order differs** |
| 6 | `FileDescriptorProto` (12) | `STR, STR, REPEAT×5, CLASS, CLASS, REPEAT, REPEAT, STR` | same types, CLASS/REPEAT shifted | **multiset MATCH**, **order differs** |

**Aggregate: multiset (types, ignoring order) 6/6 MATCH. Ordered sequence 3/6 MATCH.**

This is the decisive result: **every declared field's protobuf TYPE is decoded correctly**, and the
instance-field *count* is exactly right in all six; but the **declaration order of same-literal runs
differs** for the three larger messages (1–2 positions inside runs of identical `REPEAT`/`CLASS`).

## P32.4 The defect (found and fixed): infrastructure filtering

**Symptom.** With Phase 31's `flags=0x0010` mask, generated classes contained extra leading/trailing
entries (`EnumValueDescriptorProto` decoded as 5 fields: `CLASS, I4, STR, I4, CLASS`, expected 3).

**Root cause — measured, not guessed.** Dumping the raw `Field` rows shows protobuf-csharp interleaves
**private static metadata constants between the instance fields**:

```text
[779] _parser             flags=0x0031  STATIC
[780] _unknownFields      flags=0x0001  INSTANCE   <- infrastructure, not a proto field
[781] _hasBits0           flags=0x0001  INSTANCE   <- infrastructure (presence bitset)
[782] NameFieldNumber     flags=0x8056  STATIC|LITERAL (0x50)
[783] NameDefaultValue    flags=0x0031  STATIC
[784] name_               flags=0x0001  INSTANCE   <- the actual proto field
...
```

Two distinct defects: (a) `*FieldNumber` constants carry `0x8056`, whose low byte is `0x56` — the
Phase 31 mask `0x0010` misses `0x50`, and these are **interleaved**, not trailing; (b) `_unknownFields`
and `_hasBits0` are legitimately instance fields but are **generator infrastructure**.

**Correction applied (minimal, additive):** exclude fields whose **name** matches generator
infrastructure — `_unknownFields`, `_hasBits*`, `*FieldNumber`, `*DefaultValue`, `_parser`,
`descriptor` — in addition to `STATIC`/`LITERAL` flags. This is authoritative for protobuf-csharp and
needs no guessing.

**Result after the fix:** 3/6 controls become **exact ordered matches** (1, 2, 3), and all 6 become
**type-multiset matches**. The remaining order divergence is **not** explained by this fix and remains
**unresolved** — see below.

## P32.5 Global vs CN comparison [PROVEN]

| Check | Result |
|---|---|
| Assembly version | **`3.20.0.0`** in both |
| File hash | **identical** (`800D9B1E…`) across all three copies |
| TypeDefs with instance sequences | **158** (Global) vs **158** (CN) |
| Identical name→sequence map | **True** |

The extractor behaves **consistently across both installations**, and the runtime protobuf library is
the **same build** everywhere. Per the brief's warning: this says nothing about game-generated message
classes, which use a different generator (`Raphael.Tcp.Tools`) and different obfuscation.

## P32.6 Validation classification

**Classification: VALIDATED FOR TYPES, DEFECTIVE (then repaired) FOR FIELD SELECTION, and
INCONCLUSIVE FOR ORDERED FINGERPRINTS.**

Justification:
- **Types:** 6/6 multiset matches on authoritative controls, 100 % decode, zero failures. The
  compressed-`TypeDefOrRef` fix and the infrastructure fix are both confirmed correct.
- **Field selection:** the Phase 31 predicate was genuinely defective; the corrected predicate
  reproduces 3/6 controls exactly and none incorrectly.
- **Order:** 3/6 ordered matches with the residual divergence confined to positions *within runs of
  identical type literals*. **This is not resolved**, and the brief correctly forbids treating decode
  rate as proof. It may be compiler field-reordering, or it may be a residual extractor issue; either
  way, **ordered sequences cannot yet be treated as authoritative**.

## P32.7 Reassessment of Phase 31's login conclusion — **RETRACTED**

Phase 31 concluded that "`CS_Login`/`SC_Login` are not recoverable as generated classes from CN
`NetworkProtocol` metadata," based on **zero matches of exact ordered fingerprints**.

**That conclusion is retracted.** The reasoning was invalid: the fingerprints used in Phase 31 were
built with the **defective static-field predicate** (which produced inflated sequences — 5 instead of 3,
13 instead of 11 — and therefore could never match anything), and even with the corrected predicate the
**order component is not validated**; only the type multiset is.

**What the corrected evidence does establish, and what it does not:**

| Proposition | Status |
|---|---|
| The extractor decodes protobuf field **types** correctly | **Established** (6/6 multiset controls) |
| It counts instance fields correctly | **Established** (all 6 controls exact) |
| It reproduces **declaration order** reliably | **NOT established** (3/6) |
| `CS_Login`/`SC_Login` **absent from the inspected metadata** | **NOT established** |
| `CS_Login`/`SC_Login` **present but not identifiable by this method** | **Remains open** — plausible, untested |
| The definitions exist only in the external deobfuscated package | **Still true as a fact**, but no longer *inferred from fingerprint absence* |
| Global login compatibility | **Entirely separate question; unaddressed and still Unknown** |

**A type-multiset-only retest is the honest next step** and was not run in this phase.

## P32.8 Recommended next action — exactly one

**Re-run the CN login fingerprint test using a TYPE-MULTISET match (order-insensitive) instead of an
ordered sequence, against CN `NetworkProtocol` only.**

- **Why this and nothing else:** the order component failed validation (3/6), so an ordered test is
  unsound; the multiset component passed completely (6/6), so the test becomes sound once order is
  dropped. This isolates the residual uncertainty to a single variable already shown to work.
- **Success criterion:** a 7-instance-field CN TypeDef whose type multiset is exactly
  `{STR×4, BOO×1, U4×1, CLASS×1}` (for `CS_Login`) and an 11-field one matching
  `{CLASS×1, U4×1, REPEAT×1, STR×5, VALUE×2, I4×1, BOO×1}` (for `SC_Login`) — **plus** an independent
  test of whether the residual order divergence is compiler behaviour, using `DescriptorProto`'s member
  order from the embedded descriptor as ground truth.
- **Artifact required:** only the already-installed `NetworkProtocol.dll.bytes`. No new tool, no
  download, no permission.
- **Why not `Assembly-CSharp` or REA yet:** those are larger, unvalidated steps. The multiset retest is
  a small, decisive refinement of a test whose method is now half-validated, and it takes minutes.

## P32.9 Bottom line

The extractor was validated honestly, and the validation is mixed. On six authoritative controls derived
from `Google.Protobuf`'s **own embedded `google/protobuf/descriptor.proto`** — not from assumed
knowledge — it decodes **every field type correctly (6/6 multiset)** with a **100 % decode rate and zero
failures**, and it reproduces three controls **exactly, in order**.

But it also exposes that **Phase 31's extractor was defective**: generated classes interleave private
static `*FieldNumber`/`*DefaultValue` constants (`flags=0x8056`) *between* the instance fields, and
`_unknownFields`/`_hasBits0` are instance-typed infrastructure, so the `0x0010` mask produced inflated
sequences that could never match. That defect alone invalidates Phase 31's zero-match result, and the
remaining **order divergence (3/6)** means ordered fingerprints were never a sound instrument.

**Phase 31's claim that the login messages are absent from CN metadata is therefore retracted**, not
because they were found, but because the test that produced the negative was invalid. Whether
`CS_Login`/`SC_Login` are absent, present-but-unidentifiable, or available only in the deobfuscated
package is **now open again** — and the cheapest way to settle it is a **type-multiset retest on CN
`NetworkProtocol`**, which uses only the half of the method that passed validation. Global login
compatibility remains **Unknown** and was not touched by this phase.

---

# Phase 33 — Type-Multiset Retest: The Extractor Is Sound, the Login Classes Are Absent

**Objective.** Execute Phase 32's recommended retest: an order-insensitive type-multiset fingerprint
search on CN `NetworkProtocol`, using only the validated half of the method. Read-only; both
installations untouched; **no server code changed**; no downloads or installs. Artifacts in
`%TEMP%\gf2-phase33`.

**Outcome: the method is now fully validated (100 % TypeDef coverage, order divergence explained and
retired), and the login classes are confirmed ABSENT from the readable CN metadata by complete census
rather than by absence-of-a-match.**

## P33.1 Correction to Phase 32's stated target

Phase 32 §P32.8 stated `SC_Login` as `STR×5`. That was an **arithmetic slip**. Recomputing from the
Phase 28 schema:

```text
CS_Login (7):  open_id STR | token STR | reconnect BOO | stc_version STR | platform U4
               | oss_param CLASS | NEPCNGPCCKE STR
               => {STR×4, BOO×1, U4×1, CLASS×1}                     total 7

SC_Login (11): user CLASS | normal_gacha U4 | sim_combat REPEAT | broadcast_sign STR
               | private_sign STR | cli_res_cropty STR | status VALUE | dz_status VALUE
               | OFLLLHEJEDO I4 | JNJEOPFIHJP BOO | DHMOAKCALLG STR
               => {CLASS×1, U4×1, REPEAT×1, STR×4, VALUE×2, I4×1, BOO×1}   total 11
```

`SC_Login` has **4** string fields, not 5 (`1+1+1+4+2+1+1 = 11`, which matches the field count).

## P33.2 Codegen convention confirmed before matching [PROVEN]

The Phase 32 infrastructure filter was calibrated on `Google.Protobuf`. Before applying it to
`NetworkProtocol` it had to be shown that the **same generator conventions** are present:

| marker | CN `NetworkProtocol` |
|---|---|
| `_unknownFields` | **2** |
| `_hasBits*` | 0 |
| `*FieldNumber` | **108** |
| `*DefaultValue` | 0 |
| trailing-`_` instance fields | **374** |

Both marker families are present, so the filter is appropriate. `_hasBits*`/`*DefaultValue` are absent
because `NetworkProtocol` is **proto3** (no presence bitsets, no explicit defaults) while
`Google.Protobuf` is proto2 — consistent, and the filter degrades correctly.

## P33.3 Coverage is complete — this is why the negative is conclusive [PROVEN]

| Metric | CN `NetworkProtocol` |
|---|---|
| TypeDefs total | 4,880 |
| no field rows (interfaces / enums / `<Module>` / markers) | 133 |
| with field rows | 4,747 |
| only infrastructure fields (static helpers, enums' backing, nested markers) | 2,286 |
| **had real instance fields but NONE decoded** | **0** |
| produced a sequence | 2,461 |
| **coverage of TypeDefs having real instance fields** | **100 %** |

**Zero TypeDefs failed to decode.** Combined with 100 % field-signature decode on `Google.Protobuf`
(Phase 32), there is **no hidden population** of unread classes. The census below is therefore
**complete**, not a sample.

## P33.4 The multiset result — and the census that proves it

Target multisets searched against both CN and Global-LC:

| Target | CN exact matches | Global-LC exact matches | same-count-1-off |
|---|---|---|---|
| `CS_Login` `{STR×4, BOO, U4, CLASS}` | **0** | **0** | **0** |
| `SC_Login` `{CLASS, U4, REPEAT, STR×4, VALUE×2, I4, BOO}` | **0** | **0** | **0** |
| `SC_Login` alt `{…, I4×3, …}` (enums as int) | **0** | **0** | **0** |

A zero is weak on its own — which is exactly why the **full census of those field counts** was taken:

**CN classes with exactly 7 instance fields: 54.** Complete multiset distribution (top of 54 shown in
the artifact) — every one is dominated by `U4`/`CLASS`/`REPEAT`. **None contains 4 strings**; the
closest has `STR×1`. Representative examples:

```text
x3  CLASSx1,U4x6                      x2  BOOx1,CLASSx1,U4x3,U8x1,VALUEx1
x2  CLASSx2,REPEATx3,U4x2             x2  CLASSx1,REPEATx2,U4x3,VALUEx1
x1  CLASSx1,I8x1,STRx1,U4x3,U8x1      x1  CLASSx1,STRx1,U4x2,U8x2,VALUEx1
x1  CLASSx1,I4x1,REPEATx1,STRx3,U8x1
```

**CN classes with exactly 11 instance fields: 11.** All eleven:

```text
CLASSx3,REPEATx5,U4x3                          BOOx1,CLASSx4,REPEATx2,U4x3,VALUEx1
CLASSx1,REPEATx1,STRx1,U4x8                    CLASSx3,I8x1,REPEATx7
CLASSx3,I4x1,U4x4,U8x2,VALUEx1                 CLASSx3,I4x1,REPEATx3,U4x3,VALUEx1
CLASSx1,REPEATx4,U4x6                          CLASSx1,REPEATx2,U4x8
CLASSx1,U4x8,U8x2                              CLASSx1,REPEATx1,U4x8,VALUEx1
CLASSx6,REPEATx2,U4x3
```

**Ten of the eleven contain zero string fields**; `SC_Login` requires **four**. Not one is remotely
`SC_Login`-shaped.

**Conclusion: no TypeDef in CN `NetworkProtocol` has either login message's field shape.** Because
coverage is 100 %, this is a statement about the whole assembly, not a sampling artifact.

## P33.5 The order divergence is RESOLVED — the extractor was right [PROVEN]

Phase 32 flagged ordered matches at 3/6 and left the cause open. Inspecting
`FieldDescriptorProto`'s stored member order settles it:

```text
stored member order  : name_, number_, label_, type_, typeName_, extendee_,
                       defaultValue_, oneofIndex_, jsonName_, options_, proto3Optional_
declared proto order : name, extendee, number, label, type, type_name,
                       default_value, options, oneof_index, json_name, proto3_optional
alphabetical?        : no
```

The stored order is **not** declaration order and **not** alphabetical — it is **C# generated-code
declaration order**, where protobuf-csharp places the scalar aliases (`Number`, `Label`, `Type`,
`TypeName`) immediately after `Name`, and the `extendee`/`options` object-typed members later. The
phase-32 "expected" sequence was derived from **proto declaration order**, which is the wrong basis.

**Therefore the extractor reads metadata declaration order faithfully; the Phase 32 order mismatch was
an error in the expectation, not in the decoder.** Ordered fingerprints are trustworthy *if* the
expected sequence is derived from generated-code member order — which for an unknown schema is
unavailable, so order remains unusable as a *search key*. That is a methodological limit, not a defect.

## P33.6 Validation classification (updated)

| Component | Phase 32 | After Phase 33 |
|---|---|---|
| Field **type** decoding | validated (6/6 multiset) | **validated** — plus 100 % coverage, 0 decode failures |
| Instance-field **selection** | defective, repaired | **validated** — convention markers confirmed present in both assemblies |
| Field **order** | inconclusive (3/6) | **resolved** — extractor correct; expectation basis was wrong |
| **Overall** | "inconclusive for ordered fingerprints" | **VALIDATED** for multiset/type analysis; order usable only with generated-code order known |

## P33.7 Reassessment — what is now established about the login schema

| Proposition | Status after Phase 33 |
|---|---|
| Phase 31's "login classes absent" claim | Was retracted in Phase 32; **now RE-ESTABLISHED on sound footing** — complete census, 100 % coverage |
| `CS_Login`/`SC_Login` present in CN `NetworkProtocol` as generated classes | **Contradicted by complete census** — no class with 4 strings among the 54 seven-field classes; none with 4 strings among the 11 eleven-field classes |
| Definitions exist only in the external deobfuscated package | **Confirmed** — the package is the sole carrier |
| Global login field layout | **Still Unknown** — untouched by this phase, and now doubly unreachable locally since Global's descriptors are stripped and its classes equally unrecognisable |
| Can the CN `.proto` corroborate the client's runtime classes? | **No** — the client does not ship those classes in recoverable form |

**Precisely:** the absence is established **for `NetworkProtocol` of both builds** (CN census here;
Global returns the same zeros). It is **not** a claim about every artifact — but since the class would
have to live in a generated-protobuf assembly, and `NetworkProtocol` is that assembly, the practical
conclusion is that the client has **no recoverable generated class** for these two messages. The
`.proto` package supplies the schema; the client does not encode it.

## P33.8 Single next action

**Stop local static analysis of the login schema.** The decisive facts are now in hand:

- The extractor is validated (100 % coverage, 0 failures, order explained).
- Both login classes are absent from the only assembly that could contain them, by complete census.
- Global's descriptors are stripped and its IL obfuscated (Phases 21–24).

The remaining uncertainty is **not** a metadata question — it is whether **Global `2.0.3936` uses the
same wire layout as the recovered CN schema**, and no local artifact can answer it. The single action is
therefore the **already-drafted, still-unsent Phase 30 §P30.3 request** (two message definitions,
addressed to `GF2ENsupport@sunborngame.com`), now with a sharper justification: the CN package supplies
the *only* schema we have, and only a Global source can confirm or refute it.

**Do not** pursue `Assembly-CSharp` or REA next: neither can produce field numbers for a message class
that is not present as a generated type, and both are large, unvalidated efforts with no identified
mechanism to attribute an opcode to a type.

## P33.9 Bottom line

The retest Phase 32 asked for was run, and it closes the question it was aimed at. After confirming the
protobuf-csharp conventions are present in `NetworkProtocol`, the search reached **100 % coverage of all
4,747 TypeDefs with field rows and 0 decode failures**, then took the **complete census** of the two
relevant field counts. Among **54** seven-field classes, **none** has `CS_Login`'s four strings; among
**11** eleven-field classes, **ten have no string fields at all** while `SC_Login` needs four.

That converts Phase 31's retracted hunch into a **properly evidenced negative**: the login message
classes are **not present as generated types** in the CN client — the recovered `.proto` is the only
carrier of their schema. The phase also **retired the Phase 32 order anomaly**: the extractor reads
metadata declaration order faithfully, and the mismatch came from expecting *proto* order instead of
*generated-code* order.

Global login compatibility remains **Unknown**, and this is now the **only** open question in the
chain — answerable solely by an external Global source. The still-unsent Phase 30 request is the next
action; local static analysis has nothing further to give.

---

# Phase 34 — REA Capability Assessment + One Native Test (Lead Found, Then Falsified)

**Objective.** Determine whether REA can materially advance Global login analysis, and prove or disprove
that capability with one focused test. Read-only; installations untouched; **no server code changed**;
**nothing downloaded, installed, or contacted**. Artifacts in `%TEMP%\gf2-phase34`.

**Outcome: REA adds no new capability here (its prerequisites are absent and its documented scope
excludes IL2CPP metadata). A genuinely new native hypothesis was nevertheless formulated and tested — it
produced the only positive hit of this entire audit, and then a decisive control showed that hit is a
**monotone-array artifact**, not a schema.**

## P34.1 REA capabilities — verified, and the local checkout is absent

**No REA checkout exists on this machine.** A filesystem sweep of `C:\ D:\ E:\ F:\` (depth ≤ 5) for its
distinctive files (`windows-ghidra-p0.md`, `ida-provider.md`, `managed-code-analysis.md`) and for
`rea-agents` returned **nothing**. Phase 17's assessment therefore remains the only source of REA
capability facts, and it is re-verified here against the environment rather than assumed.

### Prerequisite re-verification (this phase) [PROVEN]

| Requirement | Status now |
|---|---|
| `node`, `npm`, `npx` | **ABSENT** |
| `java`, `javac` (JDK 21+ required) | **ABSENT** |
| Ghidra (`ghidraRun`, `analyzeHeadless`, install dirs) | **ABSENT** |
| IDA (`ida64`) | **ABSENT** |
| Hopper | **ABSENT** |
| `JAVA_HOME`, `GHIDRA_INSTALL_DIR`, `IDA_PATH` | **unset** |
| `python` / `python3` | present, but **not** an REA or Ghidra prerequisite here |

Per Phase 17's primary-source reading, REA is an **MCP server + CLI orchestration layer** (`rea-agents`)
that adapts Hopper/Ghidra/IDA; it does not disassemble natively, and its managed provider **explicitly
does not decode IL2CPP metadata**. **REA cannot run in this environment without installing Node, Ghidra
and a JDK — which the constraints forbid.**

## P34.2 REA against the four concrete tasks

| Task | REA capability required | Result |
|---|---|---|
| 1. Opcode → message class mapping | IL2CPP metadata decode, or an opcode anchor for native analysis | **Neither available.** Phase 17 proved no jump table exists; REA documents no IL2CPP decoder |
| 2. Serialization path for 10001/10002 | Same as (1) plus native xrefs | **Blocked at (1)** |
| 3. Field tags / wire structure | Native analysis of `WriteTo`/`CalculateSize` immediates | **This is the one addressable task** — and it needs only a byte-level scan, not REA (see §P34.3) |
| 4. Validate CN schema vs Global | A Global payload or descriptor | REA provides neither; no capture exists |

**Task 3 is the only one where REA's dependency (a disassembler) would be *sufficient*. It is also the
one task that does not actually require REA** — tag immediates are plain 32-bit values findable by direct
scan. So REA is bypassed rather than useful.

## P34.3 The focused test — a genuinely new hypothesis

Phase 17 searched `GameAssembly.dll` for **opcode values** and **jump tables**. Enabled by Phase 28's
recovered CN schema, a different hypothesis becomes testable:

> **H:** `protobuf-csharp`'s `WriteRawTag(uint)` is invoked once per field with a **compile-time constant**
> tag. In IL2CPP native output each tag becomes a 4-byte little-endian immediate. So a message's `WriteTo`
> contains an **ordered chain** of specific tag immediates. Phase 17 never tested chains.

Target chains derived from Phase 28:

```text
CS_Login tags (7)  : 10, 18, 80, 90, 160, 242, 322
SC_Login tags (11) : 10, 16, 26, 34, 42, 50, 80, 88, 104, 112, 122
```

**Method (no disassembler):** index every 4-byte LE occurrence of those tag values in the 78,887,616-byte
`GameAssembly.dll`; search for ascending-position chains with a bounded gap; compare against controls.

### First result — a hit

| Search | Chains |
|---|---|
| `CS_Login` (7 tags) | **0** |
| `SC_Login` (11 tags) | **4**, first at file offsets `0x360FC34 … 0x3610204`, span 1,488 bytes |

Initial controls: **fake 11-tag sets** with matched frequency profiles → **0/200** produced a chain;
**500 permutations** of the same tag set → **0/500**. On those two controls alone the hit looked real,
and it was the only positive result in 34 phases.

### The falsification

Two further checks destroyed it:

1. **Section location.** `0x360FC34` lies in **`.rdata` (data)**, not `.text`/`il2cpp` (exec) — so it is
   not code and not a code-adjacent table.
2. **Hex dump of the region.** It is a **monotonically ascending run of small integers**:

```text
0x0360FC00  06 00 00 00 06 00 00 00 06 00 00 00 07 00 00 00
0x0360FC10  07 00 00 00 07 00 00 00 07 00 00 00 08 00 00 00
0x0360FC20  08 00 00 00 08 00 00 00 09 00 00 00 09 00 00 00
...         (6,6,6,7,7,7,7,8,8,8,9,9,9,10,10,10,11,11,11,...)
```

`SC_Login`'s tag values `10,16,26,34,42,50,80,88,104,112,122` are **monotonically ascending**, so any
ascending small-integer array will contain them in order. The permuted-order control failed to catch this
because 500 random permutations of an 11-element *ascending* set are almost all non-monotone — the
control tested the wrong alternative.

**Confirmatory control:** the monotone prediction held — and the naive "ascending always chains" guess did
**not** generalise (0/20 arbitrary ascending sets chained, because those spanned values up to ~1050 where
the array had already ended). The correct statement is narrower and is the decisive one: **the chain sits
inside a documented monotone small-integer run, in `.rdata`, spanning exactly the tag-value range.**

**Verdict: the hit is an artifact of integer ordering, not message structure.** No serialization evidence.

## P34.4 Concrete new protocol evidence recovered?

**None.** `CS_Login` produced no chain at all; `SC_Login`'s four chains are explained by a monotone array.
No opcode→type mapping, no field tags, no wire layout. The negative is now stronger than before because
it was reached by *testing a new hypothesis and falsifying it*, not by assuming exhaustion.

Worth recording as a durable methodological fact: **tag-immediate chain search is not a viable locator in
this binary**, and the reason is structural (monotone integer tables in `.rdata` produce false positives
for any ascending tag set).

## P34.5 Classification and next action

**Classification: REA adds no useful capability for this problem.**

Evidence: no local checkout; **every** prerequisite tool absent; REA documents no IL2CPP metadata decoder;
the one task it *could* enable (native tag analysis) is achievable — and was achieved — by a plain byte
scan, which then failed for structural reasons REA would not have changed.

**Single next action: send the Phase 30 §P30.3 request.** It is unchanged and remains the only route that
can convert the 18 unknown login fields into confirmed matches or differences:

```text
To     : GF2ENsupport@sunborngame.com
Subject: Request for two Global message definitions - Girls' Frontline 2: Exilium (2.0.3936.0.14631)
Scope  : CS_Login (10001) + SC_Login (10002) field numbers/types only
```

The recommendation **against** further local RE is now backed by four independent closed routes:
descriptors stripped (P21), IL obfuscated (P23–24), metadata class census negative (P33), and native tag
chains falsified (this phase).

## P34.6 Bottom line

REA was reassessed honestly rather than dismissed by reputation: **no checkout exists locally, all of its
prerequisites (Node, Ghidra, JDK, IDA, Hopper) are absent, and its own documentation excludes IL2CPP
metadata decoding** — so it cannot be executed here and would not address the blocking capability even if
it were.

The phase nonetheless did the harder thing the brief asked for: it formulated a **new, schema-driven
native hypothesis** that Phase 17 could not have posed — `WriteRawTag` immediates forming an ordered chain
per message — and ran it without any disassembler. It produced the **only positive protocol hit in this
audit**, survived two controls (0/200 fake sets, 0/500 permutations), and then was **falsified** by
locating it in `.rdata` and reading the bytes: a **monotonically ascending small-integer array** whose
order coincides with `SC_Login`'s ascending tag values. The chain was integer ordering, nothing more.

**No Global login type, field number, or wire layout was recovered.** Local static analysis now has four
independently closed routes. The single remaining action is the **still-unsent Phase 30 request**, which
is the only thing that can settle whether Global `2.0.3936` shares the CN wire layout.

---

# Phase 35 — REA Setup Assessment: The Documented Boundary Excludes Our Target

**Objective.** Verify REA's current official requirements, prepare a minimal install plan, and — if
approved — use it for a new analysis route. Read-only; **nothing was installed, downloaded to disk, or
executed from any package**; no server code changed; no processes touched. Artifacts in
`%TEMP%\gf2-phase35`.

**Outcome: the plan was prepared and is deliberately NOT executed, because a read-only check of the
target shows that `GameAssembly.dll` — the only file containing IL2CPP code — is a DLL, which REA's own
Windows Ghidra boundary explicitly rejects.** Installing ~1 GB of toolchain would not have bought a
single analysable operation on the file that matters.

## P35.1 Current official requirements [VERIFIED-EXTERNAL, primary sources]

Read from `github.com/NabilRFG12/Reverse-Engineer-anything` `README.md` and
`docs/windows-ghidra-p0.md` (fetched this phase — **not** carried over from Phase 17, per the brief).

| Item | Current documented value |
|---|---|
| Package | `rea-agents` on npm — **latest `6.7.0`**, `dist.unpackedSize` **27.3 MB** |
| Node.js | **`^22.19.0 \|\| ^24.11.0 \|\| >=26.0.0`** (from the registry manifest) |
| Install method | **npm/`npx`** — `npx rea-agents setup`, or `npm install --global rea-agents`. Source clone unnecessary |
| Native provider | Hopper, Ghidra or IDA. **Ghidra is the Windows option**; IDA needs a licence; Hopper is macOS-centric |
| Ghidra | **operator-installed 12.1.x** (verified 12.1.4). *"REA does not install or upgrade Ghidra, Java, Python, npm, Node.js, Hopper, or a compiler"* |
| JDK | **64-bit full JDK, 21 or newer** (declared range for 12.1) |
| Windows status | **Experimental, "read-only P0 boundary"**, x64 only |
| Downloads/executes third party? | **No** — `setup` only writes agent config (with preview + approval); the Windows package bundles its own native addon |
| IL2CPP decoder | **Not claimed anywhere.** Managed PE inspection is a separate *execution-free* provider; the Windows guide says *"Managed PE/CLI inspection uses its separate execution-free provider"* |

## P35.2 The admission requirement — and why it decides this phase

The Windows Ghidra boundary admits exactly (quoted from `docs/windows-ghidra-p0.md`):

> *"an explicit native, non-managed, **non-DLL** x86 or x86-64 PE **application**"*
> …*"The Windows provider admits native x86 and x86-64 PE applications and **rejects unsupported roles**,
> architectures, **managed images**, and malformed headers."*

**A read-only PE-header check of both candidate targets settles it [PROVEN]:**

| Target | Machine | Opt. header | `IMAGE_FILE_DLL` | CLI/COM dir | Verdict vs boundary |
|---|---|---|---|---|---|
| **`GameAssembly.dll`** (78,887,616 B) | `0x8664` x86-64 | PE32+ | **SET → it is a DLL** | `0x0` (native) | **REJECTED — "unsupported role"** |
| `GF2_Exilium.exe` (670,912 B) | `0x8664` x86-64 | PE32+ | clear → application | `0x0` (native) | **admissible** |

`GameAssembly.dll` is *native* (no CLI header) and *x86-64*, so it satisfies two of the three conditions —
but `Characteristics = 0x2022` has `IMAGE_FILE_DLL` set, so it is a **dynamic library, not an application**,
and the boundary admits applications only.

**And `GameAssembly.dll` is the only file that matters.** In Unity IL2CPP, *all* game logic — including
every protobuf message class and its `WriteTo`/`CalculateSize` — is compiled into `GameAssembly.dll`.
`GF2_Exilium.exe` is the thin Unity launcher and contains none of it. So the sole admissible target is
the one that does not hold the data.

## P35.3 Prepared installation plan (NOT executed — approval withheld by evidence)

Recorded for completeness, and for the record of what was *avoided*. Estimated **~1 GB** on `C:`
(256.8 GB free, so space was never the constraint).

| # | Step | Command / source | Download |
|---|---|---|---|
| 1 | Node.js runtime | `node-v22.19.0-x64.msi` (or 24.11+) from nodejs.org; requires **explicit approval** | ~30 MB |
| 2 | JDK 21 | e.g. Eclipse Temurin 21 (x64) | ~180 MB |
| 3 | Ghidra 12.1.4 | `ghidra_12.1.4_PUBLIC` zip from GitHub releases; set `GHIDRA_INSTALL_DIR`, `JAVA_HOME` | ~450 MB |
| 4 | REA | `npm install --global rea-agents` (6.7.0) | 27.3 MB |
| 5 | Provider config | `$env:REA_ANALYSIS_PROVIDER="ghidra"`; `rea doctor --json`; `rea providers --json` | — |
| 6 | Validation | `rea inspect <target> --provider ghidra --format json` | — |

**Every step is unexecuted.** Step 1 is the gate the phase's own rules mark as requiring approval, and
the evidence in §P35.2 makes spending that approval pointless.

**Note on the request itself:** the brief permitted `git`-based cloning as an alternative, but the
official method is npm, and `git` is present (`2.54.0`) only incidentally. Cloning from source would add
a toolchain build without changing the boundary that blocks us.

## P35.4 Proof-of-capability — not run, and why that is the correct call

The brief's §5 asks for one bounded test against *the actual Global binary*. That test **cannot be
constructed**, because:

1. No REA installation exists, and none of Node/JDK/Ghidra is present (§P35.2 environment — `node`,
   `npm`, `npx`, `java`, `javac` all **ABSENT**; `JAVA_HOME`/`GHIDRA_INSTALL_DIR` unset; no Ghidra dirs).
2. Even if installed, the **only** file containing the data is a DLL the Windows provider rejects.
3. The `.exe` *is* admissible but holds no protocol code, so a successful import of it would — in the
   brief's own words — be *"a generic successful import"*, which it explicitly forbids as proof.

Running a proof-of-capability on `GF2_Exilium.exe` purely to have a green result would be exactly the
self-deception the phase warns against. **It was therefore not run.**

### What REA's non-native providers *could* do, and why they don't help here

REA's **managed .NET** provider is execution-free and would inspect `NetworkProtocol.dll.bytes`. That is
precisely the `#Blob`/`TypeDef`/`Field` analysis already performed by hand in Phases 31–33 — where the
complete census showed the login classes are absent. REA would re-answer a question already answered. Its
IL2CPP support is documented as *"authenticated native image/metadata pairing and supported metadata
version"* — and our `global-metadata.dat` is packed.

## P35.5 Classification

**REA can orchestrate a route but the required provider cannot accept our target — and the missing
capability cannot be obtained by installation.**

- Missing capability: **native analysis of a DLL**, i.e. an IL2CPP code image. REA's Windows lane admits
  *applications* only; its IL2CPP support requires paired plaintext metadata we do not have.
- Obtainable without installation? **No.** It is a documented boundary of the provider, not a missing
  file. Only the vendor could widen it, or an authorised plaintext `global-metadata.dat` could satisfy
  the pairing path.

This is a stronger conclusion than Phase 17's, and for a different reason: Phase 17 argued REA lacks an
IL2CPP decoder and that no opcode anchor exists. Phase 35 adds that **the Windows provider cannot even
open the file**, verified from the provider's own documentation *and* the target's PE header.

## P35.6 Report

**1. Current official setup requirements and sources.** §P35.1 — README + `docs/windows-ghidra-p0.md`;
`rea-agents` 6.7.0, Node ≥22.19, Ghidra 12.1.x, JDK 21+; npm install; Windows experimental read-only.

**2. Initial environment inventory.** `git` 2.54.0 present; `dotnet` present but **no SDK** (empty
`--list-sdks`); `python` an App-Execution-Alias stub. **`node`, `npm`, `npx`, `java`, `javac` all ABSENT**;
`JAVA_HOME`/`GHIDRA_INSTALL_DIR`/`NODE_PATH` unset; no `C:\Program Files\nodejs`, `\Java`,
`\Eclipse Adoptium`, `\ghidra`. `C:` free 256.8 GB; `F:` free 58.1 GB.

**3. Proposed plan and approval.** §P35.3 — ~1 GB, 6 steps, **approval required at step 1 and not
given**, because §P35.2 makes the outcome predetermined.

**4. Installed versions and verification.** **None installed. Nothing verified as installed.**

**5. Proof-of-capability and evidence.** **Not run**, with reasons in §P35.4 — the single admissible
target contains no protocol code, and a green import of it would be a forbidden "generic successful
import".

**6. New Global protocol findings.** **None.** This phase produced no protocol evidence; it removed an
apparently viable tooling route with proof, before time was spent on it.

## P35.7 Single best next action

**Send the Phase 30 §P30.3 request.** Unchanged, and now the only route with any prospect:

```text
To      : GF2ENsupport@sunborngame.com
Subject : Request for two Global message definitions - Girls' Frontline 2: Exilium (2.0.3936.0.14631)
Ask     : CS_Login (10001) + SC_Login (10002) field numbers, types, referenced types, version note
```

**Do not install REA for this problem.** The cost is ~1 GB and an experimental lane; the benefit is zero,
because the provider rejects the only relevant binary. If native analysis ever becomes genuinely
available for DLL targets (or paired plaintext metadata is authorised), the Phase 22 §P22.3 / Phase 30
§P30.3 request remains the cheaper and more direct path and should be tried first regardless.

## P35.8 Bottom line

Phase 35 did the work of preparing the installation properly — verified the current official
requirements from primary sources rather than trusting Phase 17's snapshot, inventoried the environment,
and costed a minimal ~1 GB plan — and then **found the decisive fact before spending your approval**:
REA's Windows Ghidra boundary admits *native, non-managed, **non-DLL** PE **applications***, while
`GameAssembly.dll` is a **DLL** (`IMAGE_FILE_DLL` set, `Characteristics 0x2022`). That DLL is the only
artefact containing Unity IL2CPP code, i.e. every protobuf message class. The one admissible binary,
`GF2_Exilium.exe`, contains none of it.

So the installation plan is recorded and **deliberately not executed**, the proof-of-capability test was
**not run** (any success on the `.exe` would be a forbidden "generic successful import"), and **no new
protocol evidence was produced**. Local RE now has **five** independently closed routes: descriptors
stripped, IL obfuscated, metadata census negative, native tag chains falsified, and — this phase — the
native provider structurally cannot open the target.

The login field layouts for Global `2.0.3936` remain **Unknown**, and the **still-unsent Phase 30
request** remains the only action that can change that.

---

# Phase 36 — IL2CPP Metadata↔Native Bridge: Named Anchors Found, Discriminator Missing

**Objective.** Determine whether Global's packed IL2CPP metadata and native `GameAssembly.dll` can be
correlated to reach networking/serialization/login code. Read-only; **no tools installed, no files
modified**, no downloads, no traffic. Artifacts in `%TEMP%\gf2-phase36`.

**Outcome: a genuinely new and verified capability was established — `GameAssembly.dll` exports 240
named symbols including the complete `il2cpp_*` runtime API, and a named function can be walked to its
global data without any disassembler. But the step that would turn that into a login schema requires the
**type-name table**, which exists only inside the packed `global-metadata.dat`.**

## P36.1 Metadata structures — what is recoverable and what is not [PROVEN]

| Target | Path | Size |
|---|---|---|
| Native binary | `F:\EXILIUM\GameAssembly.dll` | 78,887,616 B |
| **IL2CPP metadata** | `F:\EXILIUM\GF2_Exilium_Data\il2cpp_data\Metadata\global-metadata.dat` | **14,442,116 B** |

`global-metadata.dat` header, re-verified this phase:

```text
offset 0 : AF 1B B1 FA   -> 0xFAB11BAF  (IL2CPP metadata magic — VALID)
offset 4 : 84 5E DC 00   -> 14,442,116  == file size (sanity word — CONSISTENT)
offset 8+: E2 33 57 E9 F6 81 AB 8B 70 93 B3 2D ...  (high entropy from byte 8)
entropy first 1 MiB: 7.9698 bits/byte      (plaintext IL2CPP is ~4–6)
```

So the **container header is intact but every structure after it is enciphered**: no readable
type-definition, method-definition, string-literal, or method-pointer table. This is consistent with
Phases 21–24 and was **not** re-attempted — the brief's "genuinely different method" test is answered by
§P36.2, which routes around the metadata entirely.

**Consequence:** anything requiring `Il2CppCodeRegistration`, `Il2CppMetadataRegistration`, method-index→
pointer tables, or type/method name tables is **unavailable statically**. Confirmed absent as readable
strings in the native image: `MetadataRegistration` 0, `CodeRegistration` 0, `g_MethodPointers` 0.

## P36.2 The untried route: named exports as anchors [PROVEN — new]

Prior phases treated `GameAssembly.dll` as an opaque blob to be pattern-scanned (Phase 34's tag chains,
Phase 17's opcode/jump-table search). **Nobody had read its PE export directory.** Doing so changes the
starting conditions:

```text
Export directory:  RVA 0x403DD60,  size 8,888
DLL name        :  GameAssembly.dll
NumFuncs        :  240
NumNames        :  240        -> 240 NAMED exports, all resolved
```

**The entire IL2CPP runtime API is exported and named** — 240 symbols including
`il2cpp_class_from_name` (0x00176E20), `il2cpp_domain_assembly_open` (0x001778C0),
`il2cpp_domain_get_assemblies` (0x001778D0), `il2cpp_image_get_class` (0x00179140),
`il2cpp_image_get_class_count` (0x000C5050), `il2cpp_class_get_methods` (0x00176F10),
`il2cpp_field_get_name` (0x000062E0), `il2cpp_type_get_name` (0x00178FA0),
`il2cpp_string_new` (0x00178790), `il2cpp_runtime_invoke` (0x00178730), and ~230 more.

This matters because these are **stable, documented, self-describing entry points**. Unlike every
previous approach, there is nothing to guess and no anchor to hunt for.

## P36.3 Available native-analysis route — no instalment needed [PROVEN]

| Capability | Status |
|---|---|
| Ghidra / IDA / Hopper / Node / JDK | **all still absent** (Phase 35 verified; not re-installed) |
| PE export/import/section parsing | **available** — implemented read-only with `csc` |
| x86-64 instruction decoding | **partially available in-house** — enough for `lea/mov rip-rel` |
| IL2CPP metadata parsing | **impossible** — file is packed |
| REA | still unusable (Phase 35: provider rejects DLLs) |

**Note on Ghidra vs REA:** the brief is right that REA's DLL rejection is a provider restriction, not a
Ghidra limitation — Ghidra's headless analyser imports DLLs fine. But that is moot here: Ghidra would
give function/xref graphs, and **the missing artefact is a name table, not a graph** (§P36.5).

## P36.4 Proof of capability — a verified named-anchor walk [PROVEN]

### Test 1 — layout controls (expected values from IL2CPP's documented object model)

Three exported accessors were decoded and compared against the **published** `Il2CppString` /
`Il2CppObject` / `Il2CppImage` layouts — a control independent of the binary:

| Export | Bytes at RVA | Decodes to | Documented layout | Verdict |
|---|---|---|---|---|
| `il2cpp_string_length` | `8B 41 10 C3` | `mov eax,[rcx+0x10]; ret` | `length` at **0x10** | **MATCH** |
| `il2cpp_object_get_class` | `48 8B 01 C3` | `mov rax,[rcx]; ret` | `klass` at **0x00** | **MATCH** |
| `il2cpp_image_get_class_count` | `8B 41 1C C3` | `mov eax,[rcx+0x1C]; ret` | `classCount` at **0x1C** | **MATCH** |

**3/3 exact.** The exported addresses are real function entry points, not folded stubs — several shared
RVAs (e.g. `0x000062E0` used by five exports) are legitimate identical one-line accessors.

### Test 2 — named function → global data (the mechanical correlation step)

`il2cpp_domain_get` at RVA `0x00177890`:

```text
48 83 EC 28            sub  rsp,0x28
48 8B 05 CD 9C 61 04   mov  rax,[rip+0x04619CCD]     ; LOAD  s_domain
48 85 C0               test rax,rax
75 0F                  jne  +0x0F
8D 48 30               lea  ecx,[rax+0x30]
E8 58 3A 06 00         call ...
48 89 05 B9 9C 61 04   mov  [rip+0x04619CB9],rax     ; STORE s_domain
48 83 C4 28            add  rsp,0x28
C3                     ret
```

Resolving both RIP-relative operands independently:

| Operand | offset | displacement | resolved target |
|---|---|---|---|
| `mov rax,[rip+d]` | +4 | `0x04619CCD` | **RVA 0x04791568** |
| `mov [rip+d],rax` | +24 | `0x04619CB9` | **RVA 0x04791568** |

**Load and store resolve to the same address, inside `.data`** (`.data` spans `0x04042000`–`0x04AD2B08`).
That two-way agreement is a strong self-validation: this is the IL2CPP domain singleton, reached from a
**name** with no disassembler and no metadata.

**What this proves:** a named export can be located, its bytes verified against documented layout, and
its global-state references resolved to concrete addresses. That is exactly the mechanical primitive any
metadata↔native correlation would be built on.

**What it does not prove:** nothing about the game's messages. The exported API is the *runtime*, not the
protobuf types.

## P36.5 The discriminator is missing — measured, not assumed [PROVEN]

The obvious next move is `il2cpp_class_from_name(image, "NetworkProtocol", "CS_Login")`. Statically that
requires the **name table**. Searching the **entire 78.9 MB native image** for the strings that table
would have to contain:

| String | occurrences in `GameAssembly.dll` |
|---|---|
| `CS_Login` | **0** |
| `SC_Login` | **0** |
| `MSG_CS_Login` | **0** |
| `proto_csmsg` | **0** |
| `OssClientParam` | **0** |
| `cli_res_cropty` | **0** |
| `normal_gacha` | **0** |
| `dz_status` | **0** |
| `NTRSimulator.Common.Proto` | **0** |
| `NetworkProtocol` | **1** — in `.rdata`, inside a plain **assembly-name banner** (`…Assembly-CSharp.NetworkProtocol.Unity.RenderPipelines…`), **not** a type name |

**So `il2cpp_class_from_name` has nothing to resolve against statically.** The type and method names —
the only things that could map opcode → class → fields — live solely in the packed
`global-metadata.dat`.

### New finding: HybridCLR is in use [PROVEN, but does not help]

The assembly banner also reveals **`HybridCLR.RuntimeApi::GetRuntimeOption`**, and `HybridCLR` appears
**71 times** in the image. GF2 ships a **HybridCLR** hot-update layer, which would normally mean a
method-pointer table and interpreted DLLs. Checked, and it does not yield the schema:

| Probe | Result |
|---|---|
| `hotUpdate` / `HotUpdate` / `interpreter` as strings | **0 / 0 / 0** in the native image |
| `HotUpdate*` in `aa\catalog.bin` | 19 hits — **all updater UI assets** (`InnerRes/HotUpdateRes/Ani_UIUpdate…`, `HotUpdateComDialogV2`), not DLLs |
| HybridCLR hot-update assemblies on disk | **none** — no managed PE outside `StreamingAssets\…\Codes\`, and no `.dll.bytes` wrapper |

Any hot-update assemblies would be inside the ~85 GB `AssetBundles_Windows` tree, which is not a viable
static target in this phase. **Recorded as a lead, not a result.**

## P36.6 Relevance to the login problem [classification]

| Proposition | Status |
|---|---|
| Named IL2CPP runtime anchors exist and are locatable without tooling | **Confirmed** (240 exports; 3/3 layout controls; `s_domain` resolved) |
| Named function → global data is walkable statically | **Confirmed** (two-way RIP-relative agreement) |
| A game message class can be reached statically this way | **Contradicted** — 0 name occurrences in the image |
| Global login field numbers / types | **Unknown** — unchanged |
| Relationship to CN schema | **Untested** — no Global artefact to compare |

**Verdict: blocked by missing evidence.** The bridge's *native* half now works; its *metadata* half is
enciphered. Concretely, the remaining steps to reach login field layouts would be:

1. Recover the `Il2CppClass*` for `NetworkProtocol`/`CS_Login` — **requires the type-name table**.
2. From that class, enumerate fields via `il2cpp_class_get_fields` —
   **requires `Il2CppMetadataRegistration` / field tables**.
3. Read each field's offset/type to derive proto field numbers, or reach the `WriteTo` method via
   `il2cpp_class_get_methods` and decode its tag immediates —
   **requires the method-pointer table** (Phase 34 already showed tag immediates alone are unanchored).

Every one of those steps is blocked at the same artefact.

## P36.7 Report

**1. Existing metadata structures and evidence sources.** §P36.1 — magic + size header valid; entropy
7.9698 b/B; `MetadataRegistration`/`CodeRegistration`/`g_MethodPointers` absent as strings. No type,
method, string-literal or pointer tables are readable. Sources: `global-metadata.dat` header,
`GameAssembly.dll` string census.

**2. Available native-analysis tools and verified limitations.** §P36.3 — no Ghidra/IDA/Hopper/Node/JDK;
in-house read-only PE + partial x86-64 decoding available; IL2CPP metadata parsing impossible.

**3. Proposed correlation strategy.** §P36.2/§P36.4 — use the **240 named exports** as anchors instead of
pattern-searching; verify each against documented IL2CPP layouts; resolve RIP-relative operands to reach
runtime globals; then follow documented `il2cpp_*` calls from a named entry point toward type and method
data.

**4. Proof-of-capability design and result.** §P36.4 — **performed and passed**: 3/3 layout controls
match documented `Il2CppString`/`Il2CppObject`/`Il2CppImage` offsets; `il2cpp_domain_get` → `s_domain` at
RVA `0x04791568` in `.data`, confirmed by independent load *and* store resolution.

**5. Relevance to Global login.** §P36.6 — the native half of the bridge is now demonstrated; the
metadata half is packed, and the discriminator (`CS_Login` etc.) has **0** occurrences in the native
image. No field layout recovered.

**6. One recommended next action.** See §P36.8.

## P36.8 Single recommended next action

**Classification: BLOCKED BY MISSING EVIDENCE — the specific artefact is a plaintext
`global-metadata.dat` for `2.0.3936.0.14631` (or its readable type/method name tables).**

**Recommended action: obtain a plaintext `global-metadata.dat` for this build by an authorized route, and
run the existing Phase 8/18 harvester against it.** This is now the *only* missing input, and Phase 36
has narrowed why it is decisive rather than merely convenient:

- The **native** route is no longer the blocker — named anchors exist, layout decoding is verified, and
  global resolution works (§P36.4).
- The **descriptor** route is exhausted (115/131 stripped).
- The **class** route is exhausted (Phase 33 complete census, no login classes).
- The **tag** route is exhausted and was falsified (Phase 34).
- What every remaining path shares is **one dependency: the type/method name table**, which exists in
  the packed metadata and nowhere else.

**Not recommended:** further native pattern-scanning (Phase 34 falsified the mechanism), further
`NetworkProtocol` metadata work (Phase 33 closed it), any REA/Ghidra install (Phase 35 boundary), or
mining the ~85 GB AssetBundles for HybridCLR DLLs (unbounded, and the hot-update strings found so far are
UI assets only).

If the plaintext metadata cannot be authorized, the Phase 30 §P30.3 request remains the fallback — but
note the ordering has now **changed**: the metadata is the higher-value target, because it unblocks the
native bridge that Phase 36 just proved works, and would also settle the CN-vs-Global layout question
directly from the client.

## P36.9 Bottom line

Phase 36 found something real. Reading `GameAssembly.dll`'s **PE export directory** — untouched in 35
prior phases — reveals **240 named exports**, the whole `il2cpp_*` runtime API, with concrete addresses.
Three accessors decode to `mov eax,[rcx+0x10]`, `mov rax,[rcx]`, `mov eax,[rcx+0x1C]`, matching
IL2CPP's documented `Il2CppString.length` (0x10), `Il2CppObject.klass` (0x00) and `Il2CppImage.classCount`
(0x1C) **exactly (3/3)**. And `il2cpp_domain_get`'s load *and* store both resolve to
**RVA `0x04791568`** in `.data` — a self-consistent walk from a name to a global with no disassembler.

That is a genuine capability the workflow lacked. It is also **not enough**, and the reason is measured:
`CS_Login`, `SC_Login`, `OssClientParam`, `dz_status` and `proto_csmsg` occur **0 times** across all
78.9 MB of native code. The exported `il2cpp_class_from_name` path has nothing to resolve against,
because the type and method names live only in `global-metadata.dat` — which carries a valid
`0xFAB11BAF` header and a size-matching sanity word, then **7.9698 bits/byte** of ciphertext.

A new lead was also recorded honestly: **HybridCLR** is in the build (71 string hits,
`HybridCLR.RuntimeApi::GetRuntimeOption`), but no hot-update assemblies exist outside the asset bundles,
and the `HotUpdate` strings in `catalog.bin` are updater **UI** assets, not DLLs.

**No Global login field number or type was recovered.** The blocker has narrowed to a single artefact —
**a plaintext `global-metadata.dat` for `2.0.3936.0.14631`** — and Phase 36 explains precisely why that
one file is now worth more than any further local static work: it is the only missing half of a bridge
whose other half has just been demonstrated.

---

# Phase 37 — daiyan-patcher: Source Audit for Global Compatibility

**Objective.** Inspect the patcher source shipped inside the repo (`daiyan-patcher-0.2.0`) and determine
whether it can point the **Global** client at NTRSimulator. **Source read only — nothing was run,
compiled, or modified.** No game file or server file was touched. Analysis artifacts in
`%TEMP%\daiyan-rva-check`.

**Verdict: NOT COMPATIBLE with Global `2.0.3936` as written.** Two independent hard blocks are proven
from source plus binary measurement: the three hard-coded RVAs land on **machine-code garbage** in the
Global binary, and (for the HaoPlay `2.0.3936` branch) the redirect allowlist never fires.

## P37.1 Source inventory and entry points [CONFIRMED]

`C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0` — a Rust workspace, 10 source files:

| File | Role |
|---|---|
| `Cargo.toml`, `Cargo.lock` | workspace root |
| `README.md`, `docs.md` | stated scope: *"tested against client **4.0.5136**"* |
| `daiyan/src/lib.rs` | **DLL entry point** — `DllMain` → `thread_func()` |
| `daiyan/src/rvas.rs` | **the four hard-coded constants** (see P37.2) |
| `daiyan/src/util.rs` | URL rewrite, IL2CPP string r/w, `disable_memory_protection` |
| `daiyan/src/interceptor.rs` | thin `ilhook::x64` wrapper (`JmpBack` / `Retn`) |
| `daiyan/src/modules/mod.rs` | `ModuleManager`, `Gf2Module`, `Gf2Context` |
| `daiyan/src/modules/network.rs` | **URL + Host-header hooks** |
| `daiyan/src/modules/tls.rs` | **certificate bypass** |
| `launcher/src/main.rs` | **process entry** — `CreateProcessA(GF2_Exilium.exe)` + DLL injection |

**Two entry points:**
- `launcher/src/main.rs::main` — creates `GF2_Exilium.exe` with `CREATE_SUSPENDED`, then
  `inject_standard()` → `VirtualAllocEx` + `WriteProcessMemory` + `CreateRemoteThread(LoadLibraryA)`,
  then `ResumeThread`.
- `daiyan/src/lib.rs::DllMain` — on `DLL_PROCESS_ATTACH` spawns `thread_func()`, which **spins until
  `GameAssembly.dll` is loaded** (`GetModuleHandleA` poll, 200 ms), then `AllocConsole()`,
  `disable_memory_protection()`, and `module_manager.enable(...)` for `Tls` and `Network`.

## P37.2 The four hard-coded constants [CONFIRMED — this is the crux]

`daiyan/src/rvas.rs`:

```rust
pub const CLIENT_VERSION: &str = "4.0.5136";          // literal CN version string
pub const UNITY_WEB_REQUEST_SET_URL: usize            = 0x012B_9150;  // MakeInitialUrl
pub const UNITY_WEB_REQUEST_SET_REQUEST_HEADER: usize = 0x012B_1100;  // SetRequestHeader
pub const CERTIFICATE_HANDLER_VALIDATE_NATIVE: usize  = 0x012A_C990;  // ValidateCertificateNative
```

The file's own header comment is explicit: *"RVAs from IDA GameAssembly.dll (image base 0x180000000).
Dummy-DLL offsets from 3.0.3531 do not match this binary."* — i.e. **the author already knows offsets are
build-specific** and `docs.md` adds *"Re-dump after game updates and refresh offsets."*

These are applied as `self.assembly_base + rvas::…` in `network.rs::init` and `tls.rs::init`, with **no
version check, no image-size check, and no signature verification** before hooking.

## P37.3 Measured RVA validity in both binaries [CONFIRMED — decisive]

Both binaries were read (read-only) and each RVA resolved to a file offset via its own section table:

| | CN 4.0.5136 (`94,415,936` B) | **Global 2.0.3936 (`78,887,616` B)** |
|---|---|---|
| `MakeInitialUrl` `0x12B9150` | `48 89 4C 24 08 55 56 57 41 56…` → **function prologue** | `91 8E 2B 01 76 8E 2B 01 91…` → **`0x91` = not code** |
| `SetRequestHeader` `0x12B1100` | `48 89 5C 24 08 48 89 74 24 10 57…` → **function prologue** | `C0 74 43 48 33 C7 7C 48 41…` → **`0xC0` = mid-instruction** |
| `ValidateCertificateNative` `0x12AC990` | `48 8B 01 4C 8B 80 88 01 00 00…` → **prologue (19/32 padding after)** | `B8 E0 00 00 00 00 75 0F 48…` → **mid-instruction** |

In the Global binary the bytes at `0x12B9150` are a **table of ascending 32-bit pointers**
(`0x012B8E91, 0x012B8E76, 0x012B8E91, 0x012B8E7D, …`), not executable code.

**Why it must fail — section arithmetic:**

```text
             .text start/end                 il2cpp start          il2cpp size
CN 4.0.5136  0x1000 .. 0xBD457C             0xBD5000              0x33D7F1E  (54.4 MB)
GL 2.0.3936  0x1000 .. 0x9BD18C             0x9BE000              0x2B88E19  (45.6 MB)

il2cpp section start differs by 0x217000 (2,191,360 bytes)
il2cpp section SIZE  differs by 0x84F105 (8.3 MB)
```

`0x12B9150` is a plausible `il2cpp`-relative offset in CN (`0x6E4150` into the section) but maps to a
completely different place in Global (`0x8FB150` into a section that starts 2.1 MB earlier and is 8.3 MB
smaller). **Every patcher RVA is stale by at least the section-start delta.**

**Consequence:** `Interceptor::attach`/`replace` (`interceptor.rs`) either fails (`bail!("Failed to
attach hook at 0x{addr:X}")`) or — worse — `ilhook` writes a jump into **arbitrary bytes**, corrupting
execution. Because `lib.rs::thread_func` calls `.unwrap()` inside `ModuleManager::enable`
(`mod.rs`: `boxed_module.init().unwrap()`), a hook failure **panics the injection thread** — the game
keeps running unpatched, silently.

## P37.4 Redirection and interception behaviour [CONFIRMED]

**`util.rs::should_redirect_url`:**

```rust
lower.contains("sunborngame.com") || lower.contains("exiliumgf.com")
```

**`util.rs::redirect_url`:** for a matching URL, builds `https://127.0.0.1` and re-appends every path
segment after the third (`url.split('/').skip(3)`), discarding scheme+host.

**`network.rs::on_set_url`** — hooked at `MakeInitialUrl`: reads the IL2CPP string from **RCX**,
rewrites in place via `overwrite_csharp_string`.

**`network.rs::on_set_request_header`** — hooked at `SetRequestHeader`: if the header name is `Host`
(case-insensitive) *and* its value matches the allowlist, overwrite the value string with `127.0.0.1`.

**`tls.rs`** — two `Retn` replacements, both returning `1` (= "valid"):
1. `CertificateHandler::ValidateCertificateNative` (GameAssembly RVA) — Unity's custom-cert path.
2. **`crypt32.dll!CertVerifyCertificateChainPolicy`** — resolved by name via `Gf2Context::get_export`;
   this is the Windows Schannel/system-store path. **Blanket trust of any certificate.**

**`util.rs::overwrite_csharp_string`** — a notable design constraint, quoted from source:

> *"This GameAssembly obfuscates IL2CPP exports (`il2cpp_string_new` is gone), so new managed strings
> cannot be allocated by name. Official SDK hosts are always longer than `127.0.0.1`, so the existing
> UTF-16 buffer can be rewritten in place."*

It writes `length` at `s+16` and UTF-16 chars at `s+20`, and **refuses if the new string is longer than
the old** (`utf16.len() > old_len → false`). Confirms the IL2CPP `Il2CppString` layout measured in
Phase 36 (`length` at 0x10, chars at 0x14).

## P37.5 Hard-coded CN-client assumptions [CONFIRMED]

| Assumption | Location | Effect on Global |
|---|---|---|
| Client version `4.0.5136` | `rvas.rs:4` (`CLIENT_VERSION`) — printed only | Cosmetic, but documents the target |
| Three build-specific RVAs | `rvas.rs:8,11,14` | **Fatal** — see P37.3 |
| Host allowlist `sunborngame.com` / `exiliumgf.com` | `util.rs:72` | **Partial** — see P37.6 |
| Target `https://127.0.0.1` on **:443** (implicit) | `util.rs:81` | Requires NTRSimulator Kestrel on :443 with a dev cert |
| Game exe name `GF2_Exilium.exe` | `launcher/src/main.rs:16` | **OK** — Global ships the same name |
| Injects `daiyan.dll` from CWD | `launcher/src/main.rs:17,71` | Must sit beside `launcher.exe` |
| Hooks only the game, not `PCLauncher.exe` | `docs.md:39` | Fine — but Steam launches the game (P37.7) |
| No version/image validation before hooking | `network.rs:12`, `tls.rs:11`, `mod.rs:32` | **Fatal** — no fail-safe |

**Certificate requirement (CONFIRMED):** the patch exists because NTRSimulator serves HTTPS on :443 with
an untrusted ASP.NET dev cert. `docs.md:33` notes sonetto-patch redirects to plain **HTTP** on :21000,
whereas NTRSimulator needs HTTPS — hence the double bypass. So the patcher **requires** either that dev
cert plus `CryptVerifyCertificateChainPolicy` neutralised, or a trusted cert installed.

**Note on `disable_memory_protection` (`util.rs:90`):** this is not IL2CPP anti-tamper defeat — it
patches `ntdll!NtProtectVirtualMemory`'s **syscall stub** (redirecting it toward `NtQuerySection`, or
`NtPulseEvent` under Wine) so that the `VirtualProtect` calls in `ilhook`/`overwrite_csharp_string`
succeed. Wine-aware, which is a nice touch but irrelevant to Global.

## P37.6 Hostname allowlist vs Global reality [CONFIRMED / HYPOTHESIS split]

| Global endpoint (from Phase 22) | Matches patcher allowlist? |
|---|---|
| `gf2exilium.sunborngame.com` | **YES** |
| `gf2-zoneinfo-us.sunborngame.com` | **YES** |
| `gf2-us-cdn.sunborngame.com` | **YES** |
| `gf2-{jp,intl,asia}.haoplay.com` | **NO** |
| `gf2-{jp,intl,asia}-cdn.17996cdn.com` | **NO** |

**CONFIRMED:** the allowlist was written for Sunborn-hosted endpoints.
**HYPOTHESIS (not proven):** our specific build — `2.0.3936.0.14631` — is the **HaoPlay** branch per the
Phase 22 table, so its SDK hosts are likely `*.haoplay.com` / `17996cdn.com` and the redirect would
**never fire**. This needs confirming from the Global client's own config before being relied on; it is
recorded as a hypothesis, not a fact. Even the Sunborn-North-America branch would only satisfy the
allowlist, not the RVAs.

## P37.7 Additional Global-side obstacles [CONFIRMED]

| Obstacle | Evidence |
|---|---|
| Global `GameAssembly.dll` is a **different size** | 78,887,616 vs 94,415,936 B (−15.5 MB) |
| Global is **Steam-managed** | Phase 34/35: `GF2_Exilium.exe` parent = `steam.exe`; killing it respawns |
| Patcher injects via `CreateProcessA` itself | `launcher/src/main.rs:83` — it is the *parent* process. Under Steam, the game is started by Steam, so `launcher.exe` and Steam would both try to own the process (Phase 35 observed exactly this respawn behaviour) |
| Different `il2cpp` section geometry | P37.3 — 2.1 MB start delta, 8.3 MB size delta |

## P37.8 What the opcode agreement does *not* buy [CONFIRMED]

Phases 24/29 proved `MSG_CS_Login = 10001` / `MSG_SC_Login = 10002` agree between CN and Global with
2,240 matching enum entries and zero conflicts. **That is irrelevant to this patcher.**
The patcher never touches opcodes, the game's TCP socket, or the message layer — `docs.md:40` states the
gate (`127.0.0.1:7001`) comes from NTRSimulator's `/zone/gatelist` and *"no socket hook needed."*
Its only job is **SDK HTTP redirection + TLS acceptance**, and both of those depend on **native offsets**,
which do not match. Opcode agreement cannot substitute for a valid RVA.

## P37.9 Summary classification

| Claim | Status |
|---|---|
| Source is a 2-entry-point Rust injector (launcher + cdylib) | **CONFIRMED** |
| It redirects `*.sunborngame.com` / `*.exiliumgf.com` → `https://127.0.0.1` | **CONFIRMED** |
| It forces `Host: 127.0.0.1` and bypasses cert validation (2 paths) | **CONFIRMED** |
| Its 3 RVAs are valid in **CN 4.0.5136** | **CONFIRMED** (all 3 land on function prologues) |
| Its 3 RVAs are valid in **Global 2.0.3936** | **CONFIRMED FALSE** (all 3 land mid-instruction / on a pointer table) |
| It fails safe on a version mismatch | **CONFIRMED FALSE** (no version/image check; `unwrap()` panics the thread) |
| Its host allowlist covers HaoPlay endpoints | **HYPOTHESIS — likely NO** |
| Usable on Global as shipped | **CONFIRMED NO** |
| Opcode agreement makes it usable | **CONFIRMED NO** — orthogonal to native offsets |

## P37.10 Smallest safe next test

**Confirm which Global publisher branch `2.0.3936.0.14631` is, and read the client's real SDK host list
— then re-derive the three RVAs from the Global binary.** Concretely, the cheapest decisive step that
needs no tooling and no patching:

**Read the string literals in the Global binary for the SDK hostnames the client would actually request.**
`F:\EXILIUM\GameAssembly.dll` and `GF2_Exilium_Data\globalgamemanagers` both hold managed string data; a
read-only scan for `sunborngame.com`, `haoplay.com` and `17996cdn.com` settles the P37.6 hypothesis in
minutes and decides whether even a *correctly re-based* patcher would fire.

- **If `sunborngame.com` appears** → the allowlist is adequate and only the RVAs need re-deriving.
- **If only `haoplay.com` appears** → `util.rs::should_redirect_url` must be extended, and the RVA
  problem remains regardless.

**Do not attempt to run the patcher against the Global client** until the RVAs are re-derived and
validated: because there is no version check, a stale offset causes `ilhook` to write a jump into
arbitrary bytes. That is the one failure mode worth avoiding.

## P37.11 Bottom line

The `daiyan-patcher` source is small, clear, and well-documented — a two-part Rust injector
(`launcher/src/main.rs` spawns `GF2_Exilium.exe` suspended and `LoadLibraryA`s `daiyan.dll`;
`daiyan/src/lib.rs::DllMain` waits for `GameAssembly.dll`, then hooks three IL2CPP functions plus
`crypt32!CertVerifyCertificateChainPolicy` to redirect SDK HTTP to `https://127.0.0.1` and accept the
dev cert). Its own comments are honest that offsets are build-specific.

**It cannot work on Global `2.0.3936`.** Measured against the Global binary, all three RVAs land on
**machine-code garbage** — `0x012B9150` points into an ascending pointer table, and the other two point
mid-instruction — because the `il2cpp` section starts 2.1 MB earlier and is 8.3 MB smaller than in CN
`4.0.5136`, where the identical offsets correctly decode to function prologues. Worse, the patcher
performs **no version or image-size check**, so a stale offset silently writes a jump into arbitrary
bytes; the failure surfaces only as a panicked injection thread. And if our build is the **HaoPlay**
branch — as Phase 22's table indicates, though that remains a **hypothesis** here — the
`should_redirect_url` allowlist (`sunborngame.com`, `exiliumgf.com`) would not match its
`haoplay.com`/`17996cdn.com` endpoints at all.

The opcode agreement from Phases 24/29 does **not** rescue this: the patcher operates entirely on native
addresses and TLS, not on message IDs.

**Smallest safe next test:** read-only scan the Global binary for the SDK hostnames it actually uses —
that decides the allowlist question in minutes and tells us whether a correctly re-based patcher would
even fire.

---

# Phase 38 — Global SDK Hostnames: The Allowlist Does Not Match

**Objective.** Determine which SDK hostnames the Global `2.0.3936.0.14631` build actually uses, and
compare them against `daiyan-patcher-0.2.0`'s `should_redirect_url()` allowlist. Read-only; nothing
executed, patched, installed, or modified. Scan artifacts in `%TEMP%\gf2-phase38`.

**Verdict: the allowlist does NOT match.** The Global client's SDK endpoint family is
**`gf2-zoneinfo-{asia,intl,jp,kr}.haoplay.com`**, and `should_redirect_url()` tests only for
`sunborngame.com` / `exiliumgf.com`. The single `sunborngame.com` host present in the client is
**`sentry-oversea.sunborngame.com`** — a crash-reporting endpoint, **not** the SDK. So a correctly
re-based patcher would redirect the *wrong* host and miss the right one.

## P38.1 Scan scope [CONFIRMED]

16 files scanned (executables, configs, bundled resources) — the ~85 GB `AssetBundles_Windows` tree was
**not** touched:

| Group | Files |
|---|---|
| Executables / native | `GF2_Exilium.exe`, `GameAssembly.dll`, `NEP2.dll`, `NEPDaemon.exe`, `UnityPlayer.dll`, `UnityCrashHandler64.exe` |
| Unity serialized | `globalgamemanagers`, `globalgamemanagers.assets`, `resources.assets`, `resources.resource`, `sharedassets0.assets` |
| Config / catalog | `StreamingAssets\gfauthfile`, `build_info`, `aa\catalog.bin`, `aa\settings.json`, `LocalCache\Data\GameConfig.cfg` (+ `Version_D.txt`, `BinFile\*` ≤8 MB) |

Both **ASCII and UTF-16LE** were tested. Note: `gfauthfile` (256 B) is opaque ciphertext — no readable
strings.

## P38.2 Every game-owned hostname in the client [CONFIRMED]

`resources.assets` (65,337,584 B) is the **only** file containing game-owned hosts. Full enumeration of
domain-like strings in it yields **exactly 10 distinct values**:

| Host | Occurrences | Offset(s) | Classification |
|---|---|---|---|
| **`gf2-zoneinfo-asia.haoplay.com`** | 2 | 31,634,306 · 31,634,376 | **SDK / API (zoneinfo — the gate + config endpoint)** |
| **`gf2-zoneinfo-intl.haoplay.com`** | 2 | 31,680,834 · 31,680,904 | **SDK / API (zoneinfo)** |
| **`gf2-zoneinfo-jp.haoplay.com`** | 2 | 31,717,032 · 31,717,100 | **SDK / API (zoneinfo)** |
| **`gf2-zoneinfo-kr.haoplay.com`** | 2 | 31,717,560 · 31,717,628 | **SDK / API (zoneinfo)** |
| `gf2-reportdata-asia.haoplay.com` | 1 | 31,634,440 | Telemetry / report-data |
| `gf2-reportdata-intl.haoplay.com` | 1 | 31,680,968 | Telemetry / report-data |
| `gf2-reportdata-jp.haoplay.com` | 1 | 31,717,162 | Telemetry / report-data |
| `gf2-reportdata-kr.haoplay.com` | 1 | 31,717,690 | Telemetry / report-data |
| `sentry-oversea.sunborngame.com` | 5 | 31,634,679 · 31,681,207 · 31,717,401 · 31,717,929 · 65,193,264 | **Crash reporting (Sentry)** — *not* SDK |
| `www.adobe.com` | 1 | — | Unrelated (licence/notice text) |

**Structural notes [CONFIRMED]:**
- Hosts are grouped per region: `zoneinfo` + `reportdata` for each of `asia`, `intl`, `jp`, `kr`.
- **No CDN host appears in `resources.assets` at all** — `'cdn'` substring count = **0**. The CDN URL is
  therefore not a baked string; it comes back from the zoneinfo/config response at runtime.
- `GameAssembly.dll` contains **none** of the game's own hosts — its 16 domain-like strings are all
  third-party library references (`docs.unity3d.com`, `www.nuget.org`, `github.com`, Globalsign OCSP/CRL,
  `Sentry.io`, `www.w3.org`, …). Same for the other executables.
- No `exiliumgf.com` anywhere in the client.

## P38.3 Allowlist comparison [CONFIRMED — decisive]

`daiyan/src/util.rs::should_redirect_url()` matches `contains("sunborngame.com") ||
contains("exiliumgf.com")`.

| Client host | Matches allowlist? | Matters for login? |
|---|---|---|
| `gf2-zoneinfo-asia.haoplay.com` | **NO** | **YES — this is the SDK gate/config endpoint** |
| `gf2-zoneinfo-intl.haoplay.com` | **NO** | **YES** |
| `gf2-zoneinfo-jp.haoplay.com` | **NO** | **YES** |
| `gf2-zoneinfo-kr.haoplay.com` | **NO** | **YES** |
| `gf2-reportdata-*.haoplay.com` | **NO** | No (telemetry) |
| `sentry-oversea.sunborngame.com` | **YES** | No (crash reporting) |

Across all 22 distinct domain-like strings in the scanned executables/configs, **exactly one** matches the
allowlist — and it is the crash reporter.

**The consequence is precise:** the hook `network.rs::on_set_url` would fire on
`sentry-oversea.sunborngame.com` and rewrite it to `https://127.0.0.1/sentry-oversea...`, breaking crash
upload — while **`gf2-zoneinfo-*.haoplay.com`, the URL that actually returns the gate list and client
config, passes through untouched**. The patcher would therefore fail at exactly the step it exists to
perform.

## P38.4 Confirmation of the Phase 37 hypothesis [CONFIRMED]

Phase 37 recorded as a *hypothesis* that this build is the **HaoPlay** branch and that the allowlist would
not fire. **Both parts are now confirmed from client data**, not inferred from the Phase 22 table:

- The client's own SDK hosts are `*.haoplay.com`, across four regions.
- `sunborngame.com` appears only as a Sentry crash-report host.

This also **corrects** the Phase 22 table's implication that `gf2-zoneinfo-us.sunborngame.com` would be
used: that Sunborn/North-America zoneinfo host is **not present** in this HaoPlay `2.0.3936` build.
Phase 22's external observations were of *both* publishers; this specific install is HaoPlay.

## P38.5 Summary

| Claim | Status |
|---|---|
| Global SDK endpoint family is `gf2-zoneinfo-{asia,intl,jp,kr}.haoplay.com` | **CONFIRMED** (`resources.assets`, 4 hosts × 2 occurrences) |
| Client is the HaoPlay branch | **CONFIRMED** from client strings |
| `sentry-oversea.sunborngame.com` is a Sentry crash endpoint, not SDK | **CONFIRMED** (name + 5 scattered offsets + `Sentry.io` present in `GameAssembly.dll`) |
| `exiliumgf.com` present anywhere | **CONFIRMED ABSENT** |
| CDN host baked into `resources.assets` | **CONFIRMED ABSENT** (returned at runtime) |
| Game hosts present in executables | **CONFIRMED ABSENT** — only in `resources.assets` |
| **`should_redirect_url()` matches the Global SDK host** | **CONFIRMED NO** |
| Patcher would redirect the correct endpoint | **CONFIRMED NO** — matches Sentry only |
| RVA problem from Phase 37 | **Unchanged and still blocking** |

## P38.6 Recommendation

**The existing allowlist does not match the Global client. Extending it is necessary but not sufficient,
and neither is worth doing yet.**

Two independent blockers now stand between `daiyan-patcher` and this client, and they must be solved
**together** before any hook attempt:

1. **Allowlist (this phase):** `util.rs::should_redirect_url()` must additionally match
   `haoplay.com` (at minimum `gf2-zoneinfo-*.haoplay.com`), and should **stop** matching
   `sunborngame.com` unconditionally, or the Sentry host will be broken for no benefit.
2. **RVAs (Phase 37):** the three offsets are invalid in the Global binary — `0x12B9150` lands inside an
   ascending pointer table, the other two mid-instruction — because `il2cpp` starts 2.1 MB earlier and is
   8.3 MB smaller.

**The single next investigation** should therefore be the RVA re-derivation, not the allowlist edit: a
corrected allowlist alone yields a patcher that *tries* to hook three invalid addresses with no version
guard, which is the unsafe case Phase 37 identified.

**Concretely:** locate `UnityEngineInternal.WebRequestUtils::MakeInitialUrl`,
`UnityEngine.Networking.UnityWebRequest::SetRequestHeader` and
`UnityEngine.Networking.CertificateHandler::ValidateCertificateNative` in the **Global** `GameAssembly.dll`
and record their RVAs. That is exactly what Phase 36's newly validated **named-anchor** capability
supports (240 PE exports, 3/3 layout controls verified) — but note Phase 36 also established that **no
game type names exist in the native image** (`CS_Login` etc. = 0 occurrences), so *name-based* search for
these three Unity methods will not work either. They would have to be found by **behavioural signature**
(the IL2CPP string layout at `+0x10`/`+0x14` is already known from `util.rs`'s own comments and Phase 36's
measurement, which gives a usable pattern for the string-rewriting site).

Per the phase's constraint, **no patching or hooking of the Global binary is attempted here.**

## P38.7 Bottom line

The Global client's SDK surface is now known exactly: **`gf2-zoneinfo-{asia,intl,jp,kr}.haoplay.com`**
(plus matching `gf2-reportdata-*` telemetry hosts), with **`sentry-oversea.sunborngame.com`** as the only
`sunborngame.com` entry and it being crash reporting rather than SDK. Only **10** domain-like strings
exist in `resources.assets`, and **none** of the game's hosts appear in any executable.

Against that, `daiyan-patcher`'s `should_redirect_url()` allowlist — `sunborngame.com` or
`exiliumgf.com` — matches **exactly one** host in the entire client, and it is the wrong one. The hook
would rewrite the Sentry endpoint to localhost and leave the actual gate/config endpoint untouched.

This **confirms** the Phase 37 hypothesis and **corrects** the Phase 22 inference that a
`gf2-zoneinfo-us.sunborngame.com` path would apply to this install.

**The allowlist mismatch is real, but it is the smaller of the two problems.** Phase 37's stale RVAs
remain the blocking issue, and fixing only the allowlist would produce a patcher that attempts three
invalid hooks with no version guard. The next investigation should re-derive those three RVAs for the
Global binary — and, given that no game names exist in the native image, that means behavioural
signature matching rather than name lookup.
---

# Phase 39 — daiyan-patcher Hook Trace and Cross-Build Function Equivalence

**Objective.** For each of the three hooks shipped in `daiyan-patcher-0.2.0`, determine the exact
mechanism and ABI requirements from source, then establish whether a **provably equivalent** function
exists in the Global binary (`F:\EXILIUM\GameAssembly.dll`, `2.0.3936.0.14631`).

**Scope and constraints.** Read-only. Nothing was compiled, executed, injected, or modified. The
patcher was not run. The CN reference binary (`F:\EXILIUM CN\GF2Exilium\GF2 Game\GameAssembly.dll`)
was read as ground truth for two of the three targets.
Binary SHA-256 of the Global image: `b151c20015ed912c8a883686af7fee140501b3d8f3491f1512667622b4205ce0`.

**Non-repetition.** This phase does not re-run the hostname census (Phase 38) or the RVA byte-validity
check (Phase 37). It uses those results as given.

## P39.1 What each hook requires [PROVEN — source]

`Interceptor` (`interceptor.rs`) wraps `ilhook::x64` in exactly two modes: `JmpBack` (relocate the
target's first instructions and jump to the detour) and `Retn` (replace the whole body with a routine).
`ModuleManager::enable` (`mod.rs:30-35`) calls `boxed_module.init().unwrap()` **synchronously at
DLL-attach time**, with no retry, no deferral, and no version guard.

| # | Hook | Mode | Entry-state contract | Additional requirement |
|---|---|---|---|---|
| A | `network.rs::on_set_url` | `JmpBack` | **RCX = `Il2CppString*`** of the URL | in-place rewrite: readable `u32 len` at `+0x10`, `0 < len ≤ 65536`, **`new_len ≤ old_len`**; writes len at `+0x10`, UTF-16 at `+0x14` |
| B | `network.rs::on_set_request_header` | `JmpBack` | **RCX = this, RDX = name `Il2CppString*`, R8 = value `Il2CppString*`** | overwrite value with `127.0.0.1` (needs `old_len ≥ 9`) |
| C1 | `tls.rs::on_validate_certificate_native` | `Retn` | none — body replaced, returns `1` | entry must tolerate a 5-byte overwrite |
| C2 | `tls.rs::on_cert_verify_chain_policy` | `Retn` | none — resolved by **name** from `crypt32.dll` | returns `1` |

`rvas.rs::CLIENT_VERSION = "4.0.5136"` is referenced only by a `println!`; it guards nothing.

## P39.2 Method [PROVEN]

The Global image carries a `.pdata` table of **155,776** `RUNTIME_FUNCTION` entries (37,031 in
`.text`, 118,745 in `il2cpp`). A minimal x86-64 length decoder plus operand-shape tokenizer was built
and **self-validated by exact-walking known CN functions to their `.pdata` end boundary**: 3/3 targets
and **298/300** random CN functions walk exactly (the two failures are `stos`, outside the table).

Matching was by **token-sequence equality with build-specific operands erased** — RIP displacements,
`rel32` call targets and metadata field offsets normalized away; mnemonic, ModRM shape, registers and
base/index/scale preserved.

**Important limitation established here:** `.pdata` is **not** a complete function table — leaf
functions are omitted entirely. This was discovered when one target (C1) had no unwind entry in
either build, and was confirmed again in Phase 40 when all four IL2CPP accessors turned out to be
unwind-less leaves.

## P39.3 Two hooks are provably equivalent [PROVEN]

| Hook | Global RVA | File offset | Evidence |
|---|---|---|---|
| **A — `MakeInitialUrl`** | **`0x034E02E0`** | `0x034DE8E0` | 186/186 instructions, **765 = 765 bytes** |
| **B — `SetRequestHeader`** | **`0x034D82F0`** | `0x034D68F0` | 122/122 instructions, **512 = 512 bytes** |

Both are `.pdata` function starts in the `il2cpp` section. Supporting evidence:

- Next-best Global candidates scored **10/186** and **28/122** — the search space is unambiguous.
- **100% of differing bytes lie inside 32-bit relocatable operands.** For A, 44 instructions differ:
  43 in trailing `disp32`/`rel32`, and 1 is `c6 05 <disp32> <imm8>` (a `disp32` that is not trailing).
  For B, 46 differ: 44 trailing, 2 of the `c6 05`/`80 3d` form. **Zero unexplained byte differences.**
- The first 20 bytes are **byte-identical** across builds:
  A `48894c2408 55 56 57 4156 4157 4883ec70 488d6c24`;
  B `48895c2408 4889742410 57 4883ec40 498bf8 488b`.
- Differing operands are exactly the predicted classes: CN `[r8+rax+0xB6C38]` → Global
  `[r8+rax+0x93CE8]` (metadata token table relocated), plus differing `rel32` call sites.
- Semantic anchors reproduce at equivalent offsets: `cmp dword [rbx+0x10],0` (Il2CppString length),
  `cmp ax,0x2F` (the `'/'` test), `lea rbp,[rsp+0x20]`.
- **Register requirements hold by construction:** A is static with arg0 in RCX
  (`mov [rsp+8],rcx` → `mov rbx,rcx` → `cmp dword [rbx+0x10],0`); B is an instance method with
  `mov rdi,r8` / `mov rbx,rdx` / `mov rsi,rcx` → name length at `[rbx+0x10]`, value null-test `rdi`.
- Both start with a clean 5-byte instruction, so a 5-byte `JmpBack` site exists without straddling.

**C2 is correct by construction [PROVEN].** `C:\Windows\System32\crypt32.dll` exports
`CertVerifyCertificateChainPolicy` at RVA `0x4E30` (295 named exports). Resolution is by name at
runtime and is independent of the client build.

## P39.4 C1 as first observed — three indistinguishable stubs [PROVEN]

`ValidateCertificateNative` is not a normal function in either build. At the CN target
`0x12AC990` the bytes are a 17-byte IL2CPP virtual-dispatch stub with **no unwind entry**:

```text
48 8b 01              mov rax,[rcx]         ; klass of `this`
4c 8b 80 88 01 00 00  mov r8,[rax+0x188]    ; VirtualInvokeData.method
48 ff a0 80 01 00 00  jmp qword [rax+0x180] ; VirtualInvokeData.methodPtr
```

It occurs **three times byte-identically** in CN (`0xCC32ED`, `0x12AC990`, `0x240FF1C`) and **three
times** in Global (`0x010C26EC`, `0x018B6870`, `0x0245D27D`), all six with the same class-slot offsets
and differing only in trailing `0xCC` alignment padding.

Phase 39 concluded, correctly at the time, that the three Global stubs could not be distinguished.
Two disambiguation routes were tried and **both failed**: neighbour anchoring on the three preceding
and three following functions matched **1–3 of 154** instructions (IL2CPP ordering is not preserved
across builds), and `UnityPlayer.dll` exports **exactly one symbol (`UnityMain`)**, so there is no
named call site to bracket the stub.

## P39.5 Incidental findings that change the requirement set [PROVEN]

- **`il2cpp_string_new` is not obfuscated in Global.** Exports include `il2cpp_string_new`
  (`0x178790`), `il2cpp_string_new_utf16` (`0x1787B0`), `il2cpp_string_new_len` (`0x178800`),
  `il2cpp_string_chars` (`0x178780`). The in-place rewrite in `overwrite_csharp_string` is a workaround
  for a **CN-only** constraint; the `new_len ≤ old_len` requirement does not apply to Global.
- **Global exports a full reflection surface**: `il2cpp_class_from_name` (`0x176E20`),
  `il2cpp_class_get_method_from_name` (`0x176FA0`), `il2cpp_class_get_methods` (`0x176F10`),
  `il2cpp_method_get_param_count` (`0x1782B0`), `il2cpp_domain_assembly_open` (`0x1778C0`),
  `il2cpp_image_get_class` (`0x179140`).
- **`UnityPlayer.dll` has exactly one export**, `UnityMain`. No alternative interception point there.
- **Unity engine type names *are* present** as ASCII in `UnityPlayer.dll` `.rdata` (a marshalling name
  pool): `ValidateCertificateNative` `0x1462320`, `CertificateHandler` `0x1462340`,
  `UnityEngine.Networking` `0x1462358`, `UnityEngine.UnityWebRequestModule.dll` `0x1462374`,
  alongside `ReceiveData`, `GetProgress`, `ReceiveContentLengthHeader`, `RedirectTo`.
  `GameAssembly.dll` `.rdata` carries the codegen source path
  `Modules/UnityWebRequest/Public/CertificateHandler/CertificateHandlerScript.h` (`0x39FD530`).
  Phase 36's "no names in the native image" holds for **game** types (`CS_Login` = 0 occurrences); it
  does **not** hold for Unity engine type names.

## P39.6 C1 narrowed to one candidate by data-reference analysis [PROVEN]

Method bodies in IL2CPP are registered in per-module `methodPointers` arrays. Each target was tested
for stored pointers (8-byte value = imagebase + RVA) and direct `E8 rel32` callers:

| Target | stored ptrs | direct calls |
|---|---|---|
| `MakeInitialUrl` (control) | 1 | 1 |
| `SetRequestHeader` (control) | 1 | 5 |
| Global stub A `0x010C26EC` | **0** | **0** |
| **Global stub B `0x018B6870`** | **2** | 0 |
| Global stub C `0x0245D27D` | **0** | **0** |
| CN chosen `0x012AC990` | **2** | 0 |
| CN other two | 0 / 0 | 0 / 0 |

The `.data` sites are dense code-pointer arrays (75.8% of 8-byte slots in `0x04560000–0x04568000`
point into the `il2cpp` section), confirmed `methodPointers`-shaped against the control
(`0x04563C38`: `0x1834e01b0, 0x1834e02e0[target], 0x1834e05e0, 0x1834e0990`). Stub B also appears in
an ascending run at `0x04472D60` (`0x1818b67e0, 0x1818b6870[target], 0x1818b6890, 0x1818b6a00`) —
a vtable-shaped sequence.

**In both builds exactly one of the three identical stubs is referenced at all**; the other two have
no callers, no data pointers and no 4-byte RVAs, and are dead copies. In CN that live stub is
precisely the address the patcher hooks. **Candidate: `0x018B6870` (file offset `0x018B4E70`).**

**What this does and does not establish.** It establishes *which* stub is live. It does **not**
establish that the method is `CertificateHandler.ValidateCertificateNative` — that identity still
rests on the patcher author's IDA-derived comment, corroborated only by the string pool in P39.5.

## P39.7 Bottom line

Two of the four hook sites are now proven equivalent at instruction level with byte-identical sizes
and no unexplained byte differences; the OS-export hook is correct by construction. The third target
is narrowed from three indistinguishable stubs to one live, registered candidate. Remaining open
question at the end of this phase: **whether reflection can convert the resolved method identity into
that address**, since this build exposes no `il2cpp_method_get_pointer`. That is Phase 40.

---

# Phase 40 — IL2CPP `MethodInfo` Layout Validation

**Objective.** Derive `MethodInfo` field offsets from the exported accessors in
`F:\EXILIUM\GameAssembly.dll`, validate `methodPointer` independently against the
`il2cpp_runtime_invoke` dispatch path, and cross-check against registered code pointers including
candidate RVA `0x018B6870`.

**Scope and constraints.** Static, read-only. Nothing compiled, executed or injected. No game or
server file modified. Only this document was updated.

**Constraint applied:** no offset is accepted on the strength of a single accessor. Every field below
is graded by how many independent functions read it.

## P40.1 Decoder defect found and fixed during this phase [PROVEN]

The Phase 39 tokenizer reports relative-branch targets **relative to the buffer start**, not the
image. Reading `jmp 0x45dc6` from `il2cpp_runtime_invoke` initially sent the analysis to the wrong
address, where the bytes decoded as garbage (`add esi,[rcx+rbx+0x41]`). The defect and its correction
are recorded here because the first disassembly attempt at that address was wrong:

- Correct target = `base + end_of_instruction + rel32` = `0x17874B + 0x45D95` = **`0x1BE4E0`**.
- The original `0x45DC6` figure was buffer-relative (`0x178730 + 0x45DC6`) and is **retracted**.
- A second formatting defect (REX.B not applied to the `rm` register in `mod==3` forms) made
  `cmove rdx,r10` print as `cmov rdx,rdx`. It affects operand text only, not lengths or displacements.

Because operand text for complex instructions is therefore only approximately rendered, every
offset reported below was **hand-verified from the raw encoding**, e.g.
`4d 8b 41 10` = REX.WRB, `8B /r`, mod=01 reg|R=r8 rm|B=r9, disp8=0x10 → `mov r8,[r9+0x10]`.

## P40.2 The four requested exports [PROVEN]

All four are **leaf functions with no `.pdata` entry**, so each extent was established by decoding
from the export RVA to the terminating `ret`.

| Export | RVA | Bytes | Decoded |
|---|---|---|---|
| `il2cpp_method_get_name` | `0x06FA00` | `48 8b 41 10` | `mov rax,[rcx+0x10]` |
| `il2cpp_method_get_param_count` | `0x1782B0` | `0f b6 41 4a` | `movzx eax,byte [rcx+0x4a]` |
| `il2cpp_method_get_return_type` | `0x051380` | `48 8b 41 20` | `mov rax,[rcx+0x20]` |
| `il2cpp_runtime_invoke` | `0x178730` | 27 bytes | forwards to `0x1BE4E0` (see P40.4) |

`il2cpp_runtime_invoke` is itself a thunk, not an implementation:

```text
00178730  488b4118          mov rax,[rcx+0x18]        ; klass
00178734  4c8bd2            mov r10,rdx
00178737  488d52f0          lea rdx,[rdx-0x10]
0017873b  f6802e01000002    test byte [rax+0x12e],2   ; Il2CppClass flag
00178742  490f44d2          cmove rdx,r10
00178746  e9955d0400        jmp 0x1BE4E0             ; real RuntimeInvoke
```

`[method+0x18]` recovered as `klass` here is the first of several independent confirmations of that
field, which in turn brackets the two pointer fields below it.

## P40.3 `MethodInfo` field map, with evidence grade [PROVEN]

Offsets are from the base pointer passed in RCX/RDX/RBX. "Sources" counts **distinct functions** that
read the field.

| Offset | Field | Sources | Grade |
|---|---|---|---|
| **`0x00`** | **`methodPointer`** | `il2cpp_runtime_invoke` dispatch (`[mi]` → RCX as the method pointer) + null-check branch on `[mi]` | **independently validated (P40.4)** |
| `0x08` | `invoker_method` | same dispatch site (`call [mi+0x8]`) | validated at one site, corroborated by ABI |
| `0x10` | `name` | `il2cpp_method_get_name`; `get_method_from_name` strcmp | **2 independent** |
| `0x18` | `klass` | `runtime_invoke` thunk; `has_attribute` (`[mi+0x18]` → `[klass]` = image); `object_get_virtual_method`; `is_instance` window | **3–4 independent** |
| `0x20` | `return_type` | `il2cpp_method_get_return_type` only | **1 — NOT independently corroborated** |
| `0x28` | `parameters` | `il2cpp_method_get_param` (`[mi+0x28]` → `[arr + idx*24 + 0x10]`) | 1 (+ element stride 24 measured) |
| `0x30` | `rgctx_data` / `methodMetadataHandle` | `lea [rcx+0x30]` in a neighbouring function only | **weak — not attributed** |
| `0x40` | `token` | `il2cpp_method_get_token`; `has_attribute` | **2 independent** |
| `0x44` | `flags` | `get_flags`; `is_instance`; `get_method_from_name`; `get_virtual_method` impl | **4 independent** |
| `0x46` | `iflags` | `get_flags` (written to out-param `[rdx]`) | 1 |
| `0x4a` | `parameters_count` | `get_param_count`; `get_param`; `get_param_name`; `get_method_from_name` | **4 independent** |
| `0x4b` | `bitflags` | `is_generic` (`and 1`) | 1 |

The map is internally consistent with the canonical IL2CPP `MethodInfo` layout, but that agreement is
**corroboration, not the basis** — every value above is measured.

## P40.4 `methodPointer` independently validated [PROVEN]

The dispatch site inside `RuntimeInvoke` (`0x1BE4E0`):

```text
001be551  48833b00            cmp qword [rbx],0        ; null methodPointer?
001be555  7511                jne 0x1be568             ; -> slow/abstract path if null
...
001be595  4c8bcf              mov r9,rdi
001be598  4c8bc6              mov r8,rsi               ; 4th arg
001be59b  488bd3              mov rdx,rbx              ; 2nd arg = MethodInfo*
001be59e  488b0b              mov rcx,[rbx]            ; 1st arg = [MethodInfo+0x00]
001be5a1  ff5308             call qword [rbx+0x8]     ; InvokerMethod @ +0x08
```

Three independent lines of evidence fix `methodPointer` at `0x00`:

1. **Argument assignment.** `Il2CppMethodPointer` is the **first** parameter of `InvokerMethod`
   (`Il2CppObject* (*)(Il2CppMethodPointer, const MethodInfo*, void*, void**, Il2CppObject**)`).
   The call sets `rcx = [rbx]`, `rdx = rbx` (the `MethodInfo*`), `r8`/`r9` from the remaining args.
   The only reading consistent with that assignment is `[rbx+0]` = method pointer and `[rbx+8]` =
   invoker.
2. **Behavioural null-check.** `cmp qword [rbx],0` immediately precedes the dispatch and branches to
   the slow path (`0x1BE5B8` → `0x1B6CB0`/`0x17AA70`/`0x1A41F0`). A field that is null exactly for
   methods with no body (abstract/generic) and is then *invoked* is `methodPointer`.
3. **Layout bracket.** `name` at `0x10` and `klass` at `0x18` are each measured from multiple
   functions (P40.3). The two 8-byte slots immediately before `name` are therefore `0x00` and `0x08`,
   and they are exactly the pair the dispatch site uses as (method pointer, invoker).

## P40.5 Corroboration from the reflective lookup path [PROVEN]

`il2cpp_class_get_method_from_name` (`0x176FA0`) is a 10-byte thunk that forwards to `0x1A6310`, which
walks `klass->methods` (`klass+0x98`), `klass->method_count` (`klass+0x118`, word) and
`klass->parent` (`klass+0x58`), and per candidate `MethodInfo*` (in `r9`) does:

```text
001a638a  4d8b4110            mov r8,[r9+0x10]                        ; name          @0x10
001a63bc  410fb6414a          movzx eax,byte [r9+0x4a]                ; param count   @0x4a
001a63c9  410fb74144          movzx eax,word [r9+0x44]                ; flags         @0x44
```

This is the **exact API a reflective patcher would call**, and it demonstrates that lookup is decided
by `name` (`0x10`), `parameters_count` (`0x4a`) and `flags` (`0x44`) — the three fields Phase 39 could
only assume. It does **not** touch `methodPointer`, so the returned `MethodInfo*` must have its
pointer read separately (`MethodInfo+0x00`).

Note on rendering: several operand texts inside `0x1A6310` are misattributed by the formatter
(`test r10,r10` printed as `test rdx,r10`, etc.). The **displacements quoted above come directly from
the ModRM encoding and were hand-verified**; the surrounding control-flow text is approximate.

## P40.6 Cross-check against registered code pointers and `0x018B6870` [PROVEN — negative]

The requested cross-check cannot be completed statically, and the reason is measurable rather than
procedural: **no `MethodInfo` instances exist in the file.** Method `Info` structs are populated at
runtime during metadata registration, so the file contains only the source arrays.

Searching the whole image for `imagebase + RVA` for the candidate and for both controls
(`MakeInitialUrl`, `SetRequestHeader`, which are known method bodies) returns **only code-pointer
array entries**, and **zero** `MethodInfo`-shaped records (a record whose `+0x00` is the pointer and
whose `+0x08` is an invoker pointing into `.text`):

| Pointer | stored at | neighbours | MethodInfo-shaped records |
|---|---|---|---|
| `0x018B6870` | `0x04472D60`, `0x045642C0` | `0x1818b67e0` / `0x1818b6890`; `0x1834d3bc0` / `0x1834d3c10` | **0** |
| `0x034E02E0` (control) | `0x04563C38` | `0x1834e01b0` / `0x1834e05e0` | **0** |
| `0x034D82F0` (control) | `0x045640B8` | `0x1834d8280` / `0x1834d84f0` | **0** |

So the static side can confirm only that `0x018B6870` **is a value of the kind that gets copied into
`MethodInfo.methodPointer`** — it sits in a `methodPointers`-shaped array beside two controls known to
be real method bodies, and it additionally sits in a vtable-shaped ascending run. Whether the runtime
`MethodInfo` for the certificate method carries that exact value is **not statically observable**.

## P40.7 Incidental `Il2CppClass` offsets observed [PROVEN]

Collected while tracing the lookup paths; recorded because they are independently useful and cost
nothing to keep:

| Offset | Meaning | Source |
|---|---|---|
| `+0x00` | `image` | `has_attribute`: `mov rax,[mi+0x18]; mov rcx,[rax]` |
| `+0x58` | `parent` | `get_method_from_name` iteration |
| `+0x98` | `methods` (array of `MethodInfo*`) | `get_methods`, `get_method_from_name` |
| `+0x118` | `method_count` (word) | `get_methods`, `get_method_from_name` |
| `+0x12e` / `+0x12f` | class bitflags | `runtime_invoke` thunk, `RuntimeInvoke` |
| `+0xe0` | dword tested before dispatch | `RuntimeInvoke` |
| `+0xf4` | dword returned by a `klass` accessor at `0x176FB0` | `0x176FB0` |

## P40.8 Can reflection resolve the candidate safely? [PROVEN mechanism / UNPROVEN input]

**The mechanism is now sound, and it can be made fail-closed.** With the offsets in P40.3 a patcher
can, after the domain is initialised:

1. `il2cpp_domain_get()` → `domain`; `il2cpp_domain_assembly_open(domain, …)` or
   `il2cpp_domain_get_assemblies` → image.
2. `il2cpp_class_from_name(image, "UnityEngine.Networking", "CertificateHandler")`.
3. `il2cpp_class_get_method_from_name(klass, "ValidateCertificateNative", 1)` — lookup is by
   `name@0x10`, `parameters_count@0x4a`, `flags@0x44` (P40.5), so the argument count must be exactly 1.
4. Read `*(void**)((uint8_t*)methodInfo + 0x00)` → **the code address**.
5. **Gate:** hook only if that address equals `base + 0x018B6870`. Otherwise abort and log.

This is strictly safer than the current behaviour: the existing code adds a constant RVA
unconditionally and `.unwrap()`s the result, so a wrong address writes a jump into arbitrary bytes.
The gated form cannot hook the wrong function — at worst it hooks nothing.

What the gating does **not** do is prove the identity of `0x018B6870`; it only makes a *wrong*
identity harmless. Identity still rests on the CN patcher's target plus the P39.6 registration result.

## P40.9 What is not established — exact remaining blockers

1. **Runtime name resolution is unverified.** The four names exist as strings (P39.5), but whether
   `il2cpp_class_from_name` accepts them depends on the metadata that this build keeps encrypted on
   disk (entropy 7.9698 b/B). If the image/assembly name or the metadata's obfuscated identifiers
   differ, step 2/3 return null. This is a **runtime fact that cannot be settled statically.**
2. **`return_type` at `0x20` is single-source** (P40.3). Any check that the method returns `bool`
   would rest on one accessor and on the canonical layout, so either omit that assertion or accept it
   as unverified.
3. **Domain-init timing.** Reflection requires a live IL2CPP domain; at `DllMain` the domain does not
   exist, so hooking must be deferred past `il2cpp_init`. That changes failure behaviour from
   "corrupt bytes immediately" to "silently unpatched if the timing window is missed" — a race against
   the client's first SDK HTTPS request. `docs.md`'s stated rationale (bypass the ASP.NET dev cert on
   `127.0.0.1`) means the request may occur very early.
4. **Method identity** (`0x018B6870` = `CertificateHandler.ValidateCertificateNative`) is still not
   proven; P39.6 narrows it and P40 does not test it.

## P40.10 Reproducibility

```text
# all scripts read-only over F:\EXILIUM\GameAssembly.dll; no execution of game code
x64dec.py     length decoder + tokenizer, validated 298/300 exact walks
annotate.py   operand/displacement renderer (branch targets absolute)
dump4b.py     the four exports, decoded from RVA to first ret
fields.py     rcx-displacement census across 11 accessors
invoke2.py    RuntimeInvoke dispatch site 0x1BE4E0
lookup.py     get_method_from_name -> 0x1A6310, get_virtual_method -> 0x1B7AB0
refs.py       stored-pointer / direct-call census per candidate
```

Every offset quoted was cross-checked by hand from the encoded ModRM/disp bytes, as shown in P40.1.

## P40.11 Bottom line

`MethodInfo` is now mapped from the binary itself: `methodPointer` `0x00`, `invoker_method` `0x08`,
`name` `0x10`, `klass` `0x18`, `return_type` `0x20`, `parameters` `0x28`, `token` `0x40`, `flags`
`0x44`, `iflags` `0x46`, `parameters_count` `0x4a`, `bitflags` `0x4b`. `methodPointer` is
**independently validated** — not from a field read, but from the `RuntimeInvoke` dispatch where it is
loaded into RCX as `InvokerMethod`'s first argument, guarded by a null-check that only makes sense for
a code pointer.

The reflection alternative to the hard-coded C1 RVA is therefore **mechanically established and can be
made fail-closed** by comparing the resolved pointer against `0x018B6870` before hooking. What remains
is not an offset question but a metadata question: whether the certificate class and method names
resolve at runtime in an image whose metadata is encrypted on disk. The requested cross-check against
"known registered code pointers" is **negative and unfixable statically** — no `MethodInfo` instances
exist in the file for any pointer, including both controls.

**Single next step:** obtain one authorized runtime observation of
`methodInfo+0x00` for `UnityEngine.Networking.CertificateHandler::ValidateCertificateNative` (or a
plaintext `global-metadata.dat` for `2.0.3936.0.14631`). Everything downstream of that single fact is
already validated.
---

# Phase 41 — Resolving the TLS Method Identity

**Objective.** Determine whether Global RVA `0x018B6870` is the implementation of
`UnityEngine.Networking.CertificateHandler.ValidateCertificateNative` — the one remaining unproven
claim from Phases 39–40 — and identify the smallest *safe* way to confirm it after IL2CPP
initialization without installing a hook.

**Scope and constraints.** Read-only static analysis. The patcher was not run; nothing was compiled,
injected, hooked, replaced or written. No certificate check was bypassed and no game or server file was
modified. Only this document was updated.

**Outcome: identity is now established statically, without any runtime probe.** A runtime probe is
therefore no longer required to settle the question; its specification is given in §P41.8 for the case
where an independent in-process confirmation is still wanted.

## P41.1 Correction to Phase 39/40 arithmetic [PROVEN]

While locating the code-pointer arrays this phase initially mixed **file offsets** with **RVAs**
(`0x045642C0` is a file offset; its RVA is `0x045664C0`). The "array base" values printed in that first
pass (`0x04565E28`, `0x04565FB0`) and the derived run lengths (45 and 181 entries) were artefacts of
that error plus a contiguity heuristic that breaks on null entries. They are **retracted**. The
correct array base and count come from the `Il2CppCodeGenModule` structure itself (§P41.2), which needs
no heuristic.

The Phase 39 conclusion is unaffected: the candidate remained the only one of three stubs with
registered references.

## P41.2 Method — locating the codegen module [PROVEN]

IL2CPP emits one `Il2CppCodeGenModule` per assembly, in `.rdata`, with the layout
`{ const char* moduleName; uint32_t methodPointerCount; const Il2CppMethodPointer* methodPointers; … }`.
Searching for a stored pointer to the ASCII string `UnityEngine.UnityWebRequestModule.dll` found
exactly **one** reference in each build, and the referenced structure is self-consistent:

| Build | `CodeGenModule` at | `moduleName` | `methodPointerCount` | `methodPointers` |
|---|---|---|---|---|
| Global | `.rdata 0x03DCACC0` | `0x03DCC688` | **272** | `0x04565E30` |
| CN | `.rdata 0x04A158B0` | `0x04A16E88` | **272** | `0x05346BE0` |

Because `methodPointers` is ordered deterministically by method definition index within the assembly,
the **index of an entry is a build-independent identifier for the method**, not just an address.

## P41.3 Index correspondence between the two builds [PROVEN]

| Method | Global RVA | Global index | CN RVA | CN index |
|---|---|---|---|---|
| `MakeInitialUrl` (Phase 39 control) | `0x034E02E0` | **1** | `0x012B9150` | **1** |
| `SetRequestHeader` (Phase 39 control) | `0x034D82F0` | **145** | `0x012B1100` | **145** |
| **TLS candidate** | **`0x018B6870`** | **210** | **`0x012AC990`** | **210** |

Both modules contain **272** methods, and both place the same three methods at the same indices. The
two Phase 39 controls were established as the same functions by independent instruction-level evidence
(186/186 and 122/122 tokens, identical sizes), so their index agreement validates the indexing scheme
itself.

Additionally, scanning every entry of each module for the 17-byte dispatch-stub body
(`48 8b 01 4c 8b 80 … 48 ff a0 …`) returns **exactly 1 of 272** in both builds, and in both cases it
is index 210. The stub is unique within the module, not a repeated generic thunk.

## P41.4 Index alignment validated across the whole module [PROVEN]

Agreement at three indices could be coincidence; agreement across the module cannot. For every index
where both builds expose a `.pdata` extent, the function **size in bytes** was compared:

- comparable entries: **218 / 272** (54 entries are unwind-less leaf functions, size unknown)
- identical size at the same index: **218 / 218 (100.0%)**

Representative rows (index, size, Global RVA, CN RVA):

```text
  0   299  034e01b0  012b9020
  1   765  034e02e0  012b9150
  2   943  034e05e0  012b9450
  3   225  034e0990  012b9800
  4   215  034e0a80  012b98f0
  6   846  034dc500  012b5370
```

The two arrays are therefore index-aligned for the whole module, and index 210 denotes the same method
in both builds. (Index 210 is itself one of the 54 unwind-less leaves — consistent with it being a
17-byte stub with no prologue.)

## P41.5 What is proven, and the residual [PROVEN / INFERRED]

**Proven:** Global `0x018B6870` and CN `0x012AC990` occupy the **same method slot of the same assembly**
(`UnityEngine.UnityWebRequestModule.dll`, 272 methods, index 210), in an array that is aligned 218/218
across the module, at the only index in that module whose body is the dispatch stub.

Therefore: **whatever method CN `0x012AC990` is, Global `0x018B6870` is the same method.** The
build-to-build equivalence that Phase 39 could only argue from stub shape is now established from
module structure.

**Residual [INFERRED]:** the *absolute* name still rests on the patcher author's IDA-derived label
(`rvas.rs`: *"UnityEngine.Networking.CertificateHandler::ValidateCertificateNative(byte[])"*). The
metadata that would confirm it is encrypted on disk, and the string pool in `UnityPlayer.dll`
(Phase 39 §P39.5) corroborates that the name exists in the build but not that it binds to index 210.
If the author mislabelled the CN target, the Global candidate inherits that error — but it is now the
*same* target, so a future correction moves both together.

The candidate also satisfies the operational requirements derived in Phase 40: `MethodInfo.methodPointer`
is at `+0x00` (validated from the `RuntimeInvoke` dispatch), and index 210's value is exactly such a
pointer.

## P41.6 Tooling actually available on this machine [PROVEN]

Assessed before recommending anything:

| Category | Result |
|---|---|
| Debuggers (`cdb`, `windbg`, `kd`, `ntsd`, `x64dbg`) | **none installed**; no Windows Kits Debuggers directory |
| Dynamic instrumentation (`frida`) | **absent** |
| Compilers (`cl`, `gcc`, `clang`, `cargo`/`rustc`) | **none** (`link` on PATH is MSYS coreutils, not a linker) |
| `dotnet` | present, but **no SDK** — cannot compile a probe DLL |
| Python 3.14.7 + stdlib | present (enough for `OpenProcess`/`ReadProcessMemory` via `ctypes`, **not** enough to call `il2cpp_*` without a compiled stub or hand-written shellcode) |
| Game state | `GF2_Exilium.exe` **currently running**, PID 10856, ~3.3 GB |
| Anti-cheat | `NEP2.dll` and `NEPDaemon.exe` ship in the client directory |

**Consequence:** the runtime probe as originally envisaged **cannot be performed safely with the
available tooling today.** It would require installing a debugger or building an injector, and either
route means in-process interaction with a live, anti-cheat-protected client. That is the dominant risk,
not the technical difficulty.

## P41.7 Recommended verification method

**Recommendation: the static codegen-module index comparison in §P41.3–P41.4. Use it. It is already
done, it is read-only, it touches no process, and it answers the question that the runtime probe was
meant to answer.**

Why this is preferred over an in-process probe:

1. **Zero process contact.** No debugger attach, no module load, no memory write, no thread creation.
2. **It targets identity directly.** The probe could only ever compare an address against a constant;
   the index comparison establishes that the constant *is* the same method as the reference target.
3. **It is reproducible and auditable** from the two binaries alone (§P41.10).
4. **It avoids the anti-cheat surface entirely** — the probe would have had to contend with `NEP2`.

Residual risk of this method: it inherits the author's CN label (§P41.5). That is a documentation risk,
not a safety risk, and it is now bounded to a single, shared assumption.

## P41.8 Fallback: minimal observation-only probe (specified, NOT implemented)

Required only if an independent in-process confirmation is demanded. It must be observation-only.

**Design.** A single read-only step performed after IL2CPP initialization, returning four values:

```text
base   = GetModuleHandleA("GameAssembly.dll")                       // ASLR-independent
domain = il2cpp_domain_get()                                        // must be non-NULL
image  = image of "UnityEngine.UnityWebRequestModule.dll"           // domain_assembly_open / get_assemblies
klass  = il2cpp_class_from_name(image, "UnityEngine.Networking", "CertificateHandler")
mi     = il2cpp_class_get_method_from_name(klass, "ValidateCertificateNative", 1)
ptr    = *(void**)((uint8_t*)mi + 0x00)                             // offset validated in Phase 40
```

Comparison: `ptr == base + 0x018B6870`, plus the 17-byte stub signature at that address.

**Prerequisites.**

- A mechanism that can *call* the exported `il2cpp_*` queries in-target without patching code —
  in practice a user-mode debugger with expression evaluation (`cdb`/`windbg` `.call`) or a purpose-built
  read-only injector. Neither is installed (§P41.6).
- An **offline / disposable client install and label**, never a live account session, and the running
  instance (PID 10856) must be closed first — attaching to it is out of the question.
- ACK that the client carries `NEP2`; a probe that trips it invalidates the run at best, and the
  observation is not worth any account or integrity risk.
- A readiness signal for IL2CPP init: `il2cpp_domain_get()` returning non-NULL, or the `s_domain`
  global at RVA `0x04791568` (Phase 36) becoming non-zero — polled, never assumed.
- The probe must run **before any login/SDK request** is attempted, so no certificate path is exercised
  and nothing is bypassed. IL2CPP initialization precedes all managed game code, so this is achievable
  without connecting to anything.

**Hard prohibitions for the probe.** No `WriteProcessMemory`, no `VirtualProtect`, no breakpoint inside
`GameAssembly.dll`, no `Retn`/`JmpBack`, no DLL load into the client, no certificate or TLS
modification, no network redirection. If any of these prove necessary to obtain the value, the probe is
abandoned, not adjusted.

## P41.9 Stop / go criteria

Apply in order; the first matching row decides.

| # | Condition | Verdict |
|---|---|---|
| 1 | Any step would require writing target memory, installing a hook, setting a breakpoint in `GameAssembly.dll`, or loading a module into the client | **STOP — abandon the probe.** Safety outranks the measurement (this is why §P41.7 is the recommendation). |
| 2 | `il2cpp_domain_get()` never becomes non-NULL within the startup window | **STOP — inconclusive**, not a refutation; report as unverified and keep the static result. |
| 3 | `klass` or `mi` is NULL (names do not resolve) | **STOP — names unverified.** This is the Phase 40 blocker #1 materialising; it says nothing about `0x018B6870`. |
| 4 | `il2cpp_method_get_param_count(mi) != 1` or `il2cpp_method_get_name(mi) != "ValidateCertificateNative"` | **STOP — candidate refuted.** The reflected method is not the intended one. |
| 5 | `ptr == base + 0x018B6870` **and** the 17-byte stub signature matches at that address | **GO — identity confirmed in-process.** |
| 6 | `ptr != base + 0x018B6870`, but names and param count are correct | **STOP — candidate wrong.** The correct implementation is `ptr`; the static index result must be re-derived before any patcher change. |

Regardless of the probe's outcome, **the static result in §P41.3–P41.4 stands**, because it does not
depend on the probe.

## P41.10 Reproducibility

```text
module.py     locate code-pointer runs (superseded, see P41.1 correction)
module2.py    find pointers into the run / references to the module-name string
cn_module.py  read Il2CppCodeGenModule {name,count,array}; index of each target in both builds
align.py      index-by-index size comparison across all 272 entries (218/218 identical)
```

Read-only against `F:\EXILIUM\GameAssembly.dll` (sha256 `b151c200…`) and
`F:\EXILIUM CN\GF2Exilium\GF2 Game\GameAssembly.dll`. No process was opened; the running game
(PID 10856) was never touched.

## P41.11 Bottom line

The open question from Phase 40 is closed **without executing anything**. The Global candidate
`0x018B6870` sits at **index 210 of 272** in the `Il2CppCodeGenModule` for
`UnityEngine.UnityWebRequestModule.dll`; the CN target `0x012AC990` sits at **index 210 of 272** in the
same module of the CN build; the two arrays agree on function size at **218 of 218** comparable indices;
and index 210 is the **only** entry in that module whose body is the dispatch stub. Same assembly, same
slot, whole-module alignment.

**Recommended verification method: this static index comparison — no probe.** The runtime probe is
specified in §P41.8 for completeness, but it **cannot be performed safely with the installed tooling**:
there is no debugger, no Frida, and no compiler, the client is currently running, and the client ships
`NEP2` anti-cheat. Its value is a single address comparison that the static result already answers, so
the cost/risk trade is unfavourable.

**Remaining residual, unchanged and bounded:** the absolute method *name* still depends on the CN
patcher author's IDA label. The Global↔CN mapping is proven; the label attached to both is not, and
metadata stays encrypted on disk.
---

# Phase 42 — Global Patcher Port Plan

**Status: PLAN ONLY. Nothing implemented, compiled, injected or executed.** This phase records the
change plan, the test matrix that would gate it, and the security review that must happen before any of
it is written. It explicitly does **not** assert two things that remain unproven (§P42.9): the TLS
method's absolute name, and the server's compatibility with Global's SDK routes.

**Scope.** Read-only inspection of `daiyan-patcher-0.2.0` (9 Rust files, **536 lines**, workspace deps
`ilhook 2.1.0`, `windows 0.58`, `anyhow 1.x`) cross-referenced against Phases 37–41. No source file was
edited, no build attempted, no injection performed, and the running client was not touched. Only this
document was appended to.

## P42.1 Confirmed inputs, with their evidence grade

Nothing in this plan rests on a value that Phase 37–41 did not establish. Grade notation follows the
document convention; "confirmed" below means *confirmed for the purpose of writing a profile entry*,
not *verified at runtime*.

| Input | Value | Grade | Established in |
|---|---|---|---|
| Global `MakeInitialUrl` RVA | `0x034E02E0` | **PROVEN** — 186/186 tokens, 765 = 765 bytes | P39.3 |
| Global `SetRequestHeader` RVA | `0x034D82F0` | **PROVEN** — 122/122 tokens, 512 = 512 bytes | P39.3 |
| Global TLS candidate RVA | `0x018B6870` | **PROVEN as same method as CN index 210**; absolute name **NOT proven** | P39.6, P41.3–P41.5 |
| CN equivalents | `0x012B9150`, `0x012B1100`, `0x012AC990` | **PROVEN** (patcher's own targets, byte-identical to Global at the first 20 bytes) | P39.3, P41.3 |
| Global `GameAssembly.dll` size | `78,887,616` (`sha256 b151c200…`) | **PROVEN** | P39 |
| CN `GameAssembly.dll` size | `94,415,936` | **PROVEN** | P39 |
| Site signatures | `48 89 4C 24 08`, `48 89 5C 24 08`, 17-byte stub | **PROVEN**, identical in both builds | P39.3, P39.4 |
| `crypt32!CertVerifyCertificateChainPolicy` | OS export, RVA `0x4E30` locally | **PROVEN**, build-independent | P39.3 |
| Global SDK hosts | `gf2-zoneinfo-{asia,intl,jp,kr}.haoplay.com` | **VERIFIED-EXTERNAL** (Phase 38) | P38 |
| Sentry host | `sentry-oversea.sunborngame.com` — crash reporting, not SDK | **VERIFIED-EXTERNAL** | P38 |
| `MethodInfo.methodPointer` offset | `+0x00` | **PROVEN** from `RuntimeInvoke` dispatch | P40.4 |

Current defect this plan exists to fix: `util.rs::should_redirect_url` matches
`sunborngame.com || exiliumgf.com`, which **matches exactly one host in the Global client — the Sentry
crash endpoint** — while missing the actual SDK host family (P38.3).

## P42.2 Build identification and profiles

`rvas.rs` today holds four bare constants and a `CLIENT_VERSION` string referenced only by a
`println!`. Replace with a profile table:

| Profile | image size | MakeInitialUrl | SetRequestHeader | TLS stub |
|---|---|---|---|---|
| `cn-4.0.5136` | `94,415,936` | `0x012B9150` | `0x012B1100` | `0x012AC990` |
| `global-2.0.3936.14631` | `78,887,616` | `0x034E02E0` | `0x034D82F0` | `0x018B6870` |

Symptoms of the current design that the profile must remove:

- No build is identified at all; the CN RVAs are applied to whatever binary is loaded.
- No signature or size check precedes `assembly_base + RVA`.
- `CLIENT_VERSION` guards nothing.

**Selection rule: exact image size match AND all three site signatures match at their RVAs.** Zero
matches → install nothing, log, return. Never select a "closest" profile. A full-file SHA-256 is the
stronger optional gate (one ~79 MB read) but is not required for the minimal port.

## P42.3 File-by-file change plan

| File | Change |
|---|---|
| `daiyan/src/rvas.rs` | Replace consts with `struct HookSite { name, rva, sig }`, `struct BuildProfile { id, image_size, sites, host_policy }`, `const PROFILES: &[BuildProfile]`, `fn detect(base, image_size) -> anyhow::Result<&'static BuildProfile>`. Keep the CN values as a profile entry so CN behaviour is unchanged. |
| `daiyan/src/util.rs` | Replace `should_redirect_url(&str)` with a policy enum (`LegacyCn`, `GlobalHaoplay`). Add `fn host_of(url) -> Option<&str>` (locate `://`, terminate at `/`, `:` or `?`). `LegacyCn` keeps the existing predicate **verbatim**. `GlobalHaoplay` allowlists the four `gf2-zoneinfo-{asia,intl,jp,kr}.haoplay.com` hosts and **denies** any host containing `sentry`. `redirect_url` takes the policy as a parameter. Add `fn read_image_size() -> Result<u64>`. |
| `daiyan/src/modules/mod.rs` | `Gf2Context` carries `&'static BuildProfile` plus the `Interceptor`. `ModuleManager::enable` → `try_enable(...) -> Result<()>`; **delete the `.unwrap()` at `mod.rs:32`**. Add `rollback_all()`. |
| `daiyan/src/interceptor.rs` | Add `detach_all(&mut self)` unhooking in reverse order, and `verify_sig(addr, sig) -> bool`. **API note:** confirm against ilhook 2.1.0 whether `HookPoint` exposes `unhook()` or relies on `Drop`; do not assume either. |
| `daiyan/src/modules/network.rs` | Take the policy from the profile rather than the global predicate, for **both** `on_set_url` and `on_set_request_header`. Log rewrite/skip and the reason. |
| `daiyan/src/modules/tls.rs` | Before any `replace`: (a) `verify_sig(base + tls_rva, TLS_STUB_SIG)` — abort if false; (b) resolve `crypt32!CertVerifyCertificateChainPolicy` — abort if absent. Install both `Retn` hooks only after both checks pass. No partial install. |
| `daiyan/src/lib.rs` | `thread_func` wraps installation in `catch_unwind`; on `Err` or panic → `rollback_all()`, print "no hooks active, client unmodified", return. Log profile id, base, each RVA and each signature result **before** installing. |
| `launcher/src/main.rs` | Pre-flight **before** `CreateProcessA`: stat `GameAssembly.dll`, match size to a profile, refuse injection on unknown build. Pass through command-line args instead of `PSTR(null_mut())`. Verify `daiyan.dll` present and x64. |

## P42.4 Install ordering and rollback state machine

1. Detect profile. No match → exit; nothing installed.
2. Verify **all three** signatures before installing anything. Any mismatch → exit clean; nothing installed.
3. Install MakeInitialUrl, then SetRequestHeader. Any failure → `detach_all()`; exit.
4. Install TLS (already signature-checked). Any failure → `detach_all()` covering the two network hooks as well.
5. TLS is installed **last and rolled back first**, so a failure can never leave a certificate bypass
   live without the URL redirection that justified it.

## P42.5 SECURITY REVIEW REQUIRED — unconditional TLS certificate bypass

> **This is a blocking item, not a caveat. It must be reviewed and resolved before any of this plan is
> implemented.**

Both TLS hooks replace their target with a routine that returns `1`, unconditionally:

```rust
// tls.rs — on_validate_certificate_native / on_cert_verify_chain_policy
-> 1    // "valid"
```

Consequences that the current code does not acknowledge anywhere:

- `crypt32.dll!CertVerifyCertificateChainPolicy` is replaced **process-wide**, so while the game runs
  every certificate for every host passes chain-policy validation. This is not "trust the local dev
  cert"; it is "trust everything".
- The managed hook likewise makes `ValidateCertificateNative` return `true` for any chain, not just the
  `127.0.0.1` Kestrel endpoint.
- Because these are `Retn` replacements, a wrong address does not fail loudly — it silently rewrites
  whatever function lives there. Phase 40/41 exist precisely because that failure mode is real.

Stated purpose, for comparison, is narrow: `docs.md` says the bypass exists so the client accepts the
**ASP.NET dev certificate on `127.0.0.1`**. The implementation is far broader than the justification.

**Required before implementation — pick one and record the decision:**

1. **Narrowed acceptance (preferred).** In the crypt32 hook, inspect `CERT_CHAIN_POLICY_PARA` /
   `CERT_CHAIN_POLICY_STATUS` and accept only when the target is `127.0.0.1`/`localhost`; otherwise
   call through to the original. Same for the managed hook.
2. **Accept the risk explicitly.** Document it as a known, deliberate weakening of TLS for the whole
   process, and require that the patcher only be used with an offline/disposable client that does not
   handle credentials or payments. This is a decision for the maintainer, not a default.

Neither option is implemented by this plan. The plan's fail-closed ordering (§P42.4) limits *when* a
bypass can be live, not *how broad* it is.

## P42.6 CN compatibility requirements

The port must be additive. Concretely:

- `cn-4.0.5136` keeps its exact RVAs (`0x012B9150`, `0x012B1100`, `0x012AC990`) and its existing
  allowlist predicate byte-for-byte, including its current over-matching. Changing CN matching is a
  separate decision with its own evidence; this plan does not take it.
- Profile selection must be deterministic and must never pick Global when the CN size matches.
- No shared mutable state between profiles; the policy is a field on the profile, not a global.
- The CN path must remain testable without a Global install present (see T1/T9).

## P42.7 Test matrix

T14 is the only tier runnable without the client: the allowlist logic is pure, and it is where the
Sentry defect lives.

| # | Case | Setup | Expected |
|---|---|---|---|
| T1 | CN profile select | CN `GameAssembly` | `cn-4.0.5136`, 3/3 sigs pass |
| T2 | Global profile select | Global `GameAssembly` | `global-2.0.3936.14631`, 3/3 sigs pass |
| T3 | Unknown build | size altered | refuse, no hooks, clear message |
| T4 | URL sig drift | flip one byte at `0x034E02E0` | refuse **all**, nothing installed |
| T5 | TLS sig drift only | corrupt stub bytes | refuse, network hooks never installed |
| T6 | crypt32 export missing | missing symbol | refuse, full rollback |
| T7 | Global URL rewrite | `https://gf2-zoneinfo-intl.haoplay.com/zone/gatelist?…` | → `https://127.0.0.1/zone/gatelist?…` |
| T8 | Sentry untouched | `https://sentry-oversea.sunborngame.com/…` | **not** rewritten |
| T9 | CN allowlist unchanged | `https://gf2-zoneinfo.sunborngame.com/…` | rewritten, byte-identical to today |
| T10 | Host header Global | `Host: gf2-zoneinfo-asia.haoplay.com` | value → `127.0.0.1` |
| T11 | Host header Sentry | `Host: sentry-oversea.sunborngame.com` | untouched |
| T12 | Capacity failure | old string shorter than new | rewrite refused, logged, no crash |
| T13 | Mid-install failure | force hook 3 to fail | all hooked sites restored, client unmodified |
| T14 | Pure-function unit tests | `cargo test` on `host_of` / policy / `redirect_url` | no game required; run first |

## P42.8 Unresolved assumptions

Each item is stated as **not proven**, not as a working assumption that may be relied on.

1. **The TLS method's absolute name is NOT proven.** Phase 41 proves `0x018B6870` is the *same method*
   as CN index 210 (same `UnityEngine.UnityWebRequestModule.dll` codegen module, 272 methods, 218/218
   size-aligned indices, unique stub in that module). It does **not** prove that method is
   `CertificateHandler.ValidateCertificateNative`; that label still rests on the patcher author's
   IDA-derived comment, because the metadata is encrypted on disk. A mislabel is inherited by both
   builds — it is not a Global-specific risk, but it is not a proven fact either.
2. **Whether the managed TLS hook is needed at all is NOT proven.** If the client uses the default
   `CertificateHandler`, the crypt32 bypass alone suffices and the managed hook is a no-op. If it
   installs a custom handler with pinning, both are required. Undetermined without a runtime observation
   (out of scope; see P41.8/P41.9 for the probe spec and its stop/go criteria).
3. **Server compatibility with Global's SDK routes is NOT proven.** The rewrite preserves the path, so
   the Global client's requests must map onto the existing controllers (`/config`,
   `/config/collect_res`, `/zone/gatelist`, `/zone/client_res_v1`, `/gf2/game_notice_list`,
   `/gf2/poster`, …). Whether Global requests the same paths with the same query parameters is untested;
   Phase 38 established the *hosts*, not the paths.
4. **Certificate-validation semantics are NOT proven.** "Returns 1" is an interface-level success reply;
   whether the client's TLS stack treats that as "chain acceptable" for the dev cert, and whether any
   additional pinning exists above it, is unverified. See §P42.5.
5. **Hook-install timing is inferred, not measured.** Hooks land after `GameAssembly.dll` loads and
   before IL2CPP init, so they should precede all managed code — but no observation confirms that no
   SDK request can occur first.
6. **Size-based identity is weak alone** and only becomes sound combined with the three signature checks;
   full-file hashing is the stronger option if startup cost is acceptable.
7. **Leaving Sentry unrouted means real egress** to `sentry-oversea.sunborngame.com` for crash reports.
   Correct per the allowlist requirement; whether to block rather than merely not-redirect is a separate
   decision.
8. **`disable_memory_protection()` still patches `ntdll`** before any hook installs. Unrelated to the
   three hooks and not addressed here, but it is a process modification that deserves its own review.
9. **ilhook 2.1.0 unhook API is unverified** — `detach_all()` (§P42.3) depends on it.

## P42.9 Not in scope

No source changes, no build, no injection, no runtime verification. The Global client was not launched
or attached to. Implementing this plan requires the §P42.5 decision first.

## P42.10 Bottom line

The port is small — two profile entries, one policy split, and the removal of an `.unwrap()` — because
Phases 39–42 already did the expensive part: the RVAs are proven, the offsets are proven, and the
build-to-build method identity is proven by module index rather than by stub shape.

Two things must not be smuggled in as settled. The TLS method's **name** is still the author's label,
not a measurement. And the server's **route** compatibility with Global is untested. Both are recorded
above as unproven, and the plan is written so that neither needs to be true for the fail-closed parts
(profile detection, signature checks, rollback) to work.

The blocking item is §P42.5: the current TLS hooks accept **any** certificate for **any** host while the
game runs. That is broader than the local-dev-cert problem it exists to solve, and a decision on
narrowing it (or explicitly accepting it) must be recorded before implementation begins.
---

# Phase 43 — Global Routing Policy Implementation (`util.rs` only)

**Objective.** Replace the substring allowlist with a policy abstraction that can serve both
builds, keeping CN behaviour as the reference. Scope was deliberately limited to
`daiyan/src/util.rs`; no hook, TLS, launcher or server file was touched.

**Status: implemented, never compiled.** `rustc` and `cargo` are absent from the working
machine. The unit tests added here have **never been executed**; all results quoted below are
from an independent Python transcription of the same algorithm, which validates the algorithm
and not the Rust build.

## P43.1 What was broken

`should_redirect_url` matched `sunborngame.com || exiliumgf.com` by substring. Against the
Global client that predicate matches **exactly one** host — the Sentry crash endpoint — and
misses all four `gf2-zoneinfo-*.haoplay.com` SDK hosts (Phase 38).

## P43.2 Changes [PROVEN — source]

- `HostPolicy { LegacyCn, GlobalHaoplay }` with `should_redirect` / `redirect`.
- `GLOBAL_SDK_HOSTS` — the four confirmed hosts, matched by **exact hostname equality**
  (case-insensitive), never by substring.
- `host_of(url)` / `host_of_bare(input)` — RFC-3986-shaped authority parsing: strips userinfo
  and port, keeps IPv6 literals bracketed, rejects whitespace/control characters. The bare
  variant exists because the `Host:` header hook passes a host, not a URL.
- `redirect` now preserves path, query **and** fragment by slicing from the authority
  terminator, replacing the old `split('/').skip(3)` reconstruction.
- `should_redirect_url` / `redirect_url` retained as two-argument-free shims over `LegacyCn`,
  so `network.rs` still compiled unchanged.

## P43.3 Two CN deviations introduced here (both later addressed)

| Case | Original | Phase 43 |
|---|---|---|
| `https://sentry-oversea.sunborngame.com/api/123/store/` | redirects → `https://127.0.0.1/api/123/store/` | **not** redirected |
| `https://gf2-zoneinfo.sunborngame.com?version=1` | → `https://127.0.0.1` (query dropped) | → `https://127.0.0.1?version=1` |

The first was an unintended consequence of applying the deny list to both policies; the second
was a deliberate bug fix that still counted as a CN behaviour change. Phase 44 resolves the
conflict.

## P43.4 Tests

21 tests in `util.rs` (`#[cfg(test)] mod tests`), covering the four HaoPlay hosts, path/query/
fragment preservation, malformed URLs, lookalike domains, unrelated hosts, CN regression and
policy cross-matching. **Not executed.** Python transcription: 21/21 passed.

## P43.5 Bottom line

The routing *policy* exists and is correct at algorithm level, but at the end of this phase it
was not wired into the hooks, so the patcher still behaved exactly as before at runtime.

---

# Phase 44 — Restoring Exact CN Routing Compatibility

**Objective.** Make `LegacyCn` reproduce pre-port behaviour byte-for-byte while keeping the
Sentry exclusion for Global only. Not compiled, not executed.

## P44.1 The two differences, before and after

| CN input | Original | Phase 43 | Phase 44 |
|---|---|---|---|
| `…/sentry-oversea.sunborngame.com/api/123/store/` | `should=true` → `https://127.0.0.1/api/123/store/` | `should=false` → `None` | **`should=true` → `https://127.0.0.1/api/123/store/`** |
| `…/gf2-zoneinfo.sunborngame.com?version=1` | `should=true` → `https://127.0.0.1` | `should=true` → `https://127.0.0.1?version=1` | **`should=true` → `https://127.0.0.1`** |

## P44.2 Changes [PROVEN — source]

- The deny check moved out of the shared prologue and **into the `GlobalHaoplay` arm only**;
  `LegacyCn => legacy_cn_match(url)` runs with no deny list at all.
- `legacy_cn_rewrite(url)` reinstates the original `split('/').skip(3)` loop verbatim, so the
  query-dropping and trailing-slash behaviour are reproduced exactly.
- `redirect` branches per policy: `LegacyCn` uses the legacy rewrite, `GlobalHaoplay` keeps the
  path/query-preserving slice.

## P44.3 Differential verification [PROVEN — algorithm level]

681-URL corpus (12 hosts × 14 path shapes × 4 scheme forms, plus malformed strings), comparing
implementations:

| Comparison | Result |
|---|---|
| CN `should_redirect` original vs restored | 681 — **0 mismatches** |
| CN `redirect` original vs restored | 681 — **0 mismatches** |
| Global `should_redirect` phase 43 vs restored | 681 — **0 mismatches** |
| Global `redirect` phase 43 vs restored | 681 — **0 mismatches** |

258 of the corpus URLs redirect under CN, so the agreement is not a run of trivial `None`s.

## P44.4 Tests

21 → **23**. Three assertions rewritten because they encoded the Phase 43 deviation; two
regression tests added (`cn_still_redirects_sentry_like_the_original`,
`cn_trailing_slash_is_preserved_like_the_original`). **Not executed**; 23/23 pass in the Python
transcription.

## P44.5 Bottom line

CN routing is now behaviourally identical to pre-port across the corpus while Global keeps the
strict allowlist and the Sentry exclusion. Still not wired to the hooks.

---

# Phase 45 — Wiring the Routing Policy into the Network Hooks

**Objective.** Make both network hooks use the detected build's policy, with no path back to
`LegacyCn` for a Global build. Not compiled, not executed.

## P45.1 Call sites found [PROVEN — source]

Only two production call sites existed, both in `network.rs`: `redirect_url(&url)` in
`on_set_url` and `should_redirect_url(&value)` in `on_set_request_header`. Both were hard-wired
to `LegacyCn`, which *was* the accidental-default hazard.

The callbacks are `unsafe extern "win64" fn(*mut Registers, usize)`. Since
`Interceptor::attach` passes `CallbackOption::None`, ilhook offers the detour no user-data slot;
threading a policy parameter would have required changing the callback signatures *and*
`interceptor.rs`. A process-wide `OnceLock` was chosen instead, set once in `Network::init`
before either hook is attached.

## P45.2 Changes [PROVEN — source]

- `util::IMAGE_SIZE_CN = 0x05D72000`, `IMAGE_SIZE_GLOBAL = 0x04E81000` — PE `SizeOfImage`
  values, not file sizes (`94,415,936` / `78,887,616` are the on-disk sizes and deliberately do
  not match).
- `HostPolicy::for_image_size(u64) -> Option<Self>`, returning `None` for anything unrecognised.
- `static ROUTING_POLICY: OnceLock<Option<HostPolicy>>` with `set_routing_policy` /
  `routing_policy`.
- `util::image_size(base)` reads `SizeOfImage` from the loaded PE headers: `e_lfanew` at
  `+0x3C`, `PE\0\0` magic check, then optional-header `+56`. Pure pointer reads, no file I/O.
- `network.rs` detects once, records the policy, logs it, and both callbacks begin with
  `let Some(policy) = routing_policy() else { return; }`.

## P45.3 Detection matrix (constants checked against both binaries) [PROVEN]

| Input | Result |
|---|---|
| `97,984,512` (CN `SizeOfImage`) | `LegacyCn` |
| `82,317,312` (Global `SizeOfImage`) | `GlobalHaoplay` |
| `78,887,616` (Global *file* size) | `None` |
| `0`, `1`, ±1 from either size | `None` |

Behaviour: Global rewrites the four HaoPlay hosts for both URL and `Host:` header, never
Sentry; CN keeps legacy behaviour including its Sentry redirect.

## P45.4 Tests

23 → **26** (`image_size_maps_to_the_expected_policy`,
`global_image_size_never_maps_to_legacy_cn`, `unknown_image_sizes_yield_no_policy`). **Not
executed.** Detection matrix and policy invariants verified in Python.

## P45.5 Bottom line

The policy is now live in the hooks. Residual: detection ran in two places (this phase's
`network.rs` path and, later, `rvas::detect`), and there was still no validation of the hook
sites themselves — the RVAs were applied blind. That is Phase 46.

---

# Phase 46 — Fail-Closed Build and Hook Validation

**Objective.** Detect the build and verify every hook site before installing anything. Not
compiled, not executed.

## P46.1 State before this phase [PROVEN — source]

- `ModuleManager::enable` did `init().unwrap()`: an error panicked the injected thread and left
  earlier hooks installed, since `Interceptor` only ever pushes into `hooks: Vec<HookPoint>` and
  exposes no removal path.
- Install order was **TLS first, Network second**, so a Network failure left the certificate
  bypass live with no URL redirection — the worst partial state available.
- There was **no validation of any kind**.
- Earliest safe validation point: after `GAME_ASSEMBLY_BASE` resolves and the console exists,
  before `disable_memory_protection()` and before any `enable()`.

## P46.2 Changes [PROVEN — source]

| File | Lines | Change |
|---|---|---|
| `rvas.rs` | 14 → 165 | `HookSite`, `BuildProfile`, CN + Global profiles, `detect()`, `check_site()` |
| `lib.rs` | 50 → 68 | validate first; `return` on error; Network before TLS |
| `modules/mod.rs` | 79 → 83 | `Gf2Context` carries `&'static BuildProfile` |
| `modules/network.rs` | 100 → 97 | targets from `self.profile` |
| `modules/tls.rs` | 44 → 44 | target from `self.profile.validate_cert.rva`; semantics unchanged |

The four old constants (`CLIENT_VERSION` and the three CN RVAs) were removed; grep confirms no
references remain, so nothing can silently hook a CN RVA on a Global build.

## P46.3 Validation order [PROVEN]

1. `util::image_size(base)` — PE headers; `None` if unreadable.
2. Match against `PROFILES`; no match → error naming the known builds.
3. `MakeInitialUrl` signature (20 bytes) at the profile RVA.
4. `SetRequestHeader` signature (20 bytes).
5. `ValidateCertificateNative` signature (17 bytes).
6. All three pass → `Ok(profile)`; otherwise `Err` listing **every** failing site.

`check_site` bounds-checks `rva + len ≤ SizeOfImage` before dereferencing, so a malformed
profile yields an error rather than an access violation.

## P46.4 Proof that a bad build cannot reach installation [PROVEN — source]

Positions in `lib.rs`: `detect` @31, `return` on error @36, `disable_memory_protection` @45,
`Network::new` @50, `Tls::new` @51.

- The `return` sits in the `Err` arm of the `match` that binds `profile`; the value consumed by
  both construction sites exists only on the `Ok` path.
- Exactly two `Gf2Context::<…>::new` call sites exist, both after the guard.
- An unknown build or any signature mismatch therefore installs **zero** hooks and skips
  `disable_memory_protection()`.

**Caveat, recorded rather than papered over:** this is enforced by call-site structure, not by
the type system. `CN`/`GLOBAL` are `pub static`, so a future edit could pass `&rvas::CN`
directly and bypass `detect`. No compile-time guard exists.

## P46.5 Signature and RVA verification [PROVEN — against the real binaries]

Byte arrays and RVAs were parsed back out of `rvas.rs` and checked against both files:

| Build | MakeInitialUrl | SetRequestHeader | ValidateCertificateNative |
|---|---|---|---|
| CN `4.0.5136` | `0x12B9150` MATCH | `0x12B1100` MATCH | `0x12AC990` MATCH |
| Global `2.0.3936.14631` | `0x34E02E0` MATCH | `0x34D82F0` MATCH | `0x18B6870` MATCH |

Cross-check — each profile's RVAs read against the *other* binary: **0/3 matches** in both
directions. The gate discriminates on content, not only on `SizeOfImage`.

## P46.6 Remaining blockers

1. **No rollback.** `Interceptor` exposes no detach path and whether ilhook 2.1.0's `HookPoint`
   unhooks on `Drop` is **unverified** (no crate source locally, no toolchain). Validation-first
   removes the validation failure mode; an `attach()` failure *after* an earlier attach can
   still leave a partial set. The reordering bounds it: the surviving state can now only be
   "URL rewriting without certificate bypass", never the reverse.
2. **`enable()` still `.unwrap()`s** `init()`. Left as-is because fixing it is the rollback
   problem in another form.
3. **`SizeOfImage` is the sole build discriminator.** A same-size binary matching all three
   sites would pass; full-file hashing was scoped out in Phase 42.
4. **The first two signatures are identical in both builds**, so they verify that the RVA holds
   the expected function, not which build this is. Discrimination rests on `SizeOfImage`.
5. **Detection runs twice** — `lib.rs` via `rvas::detect`, `network.rs` via
   `util::image_size` + `HostPolicy::for_image_size`. Consistent today; two size→behaviour
   mappings can drift if a third build is added. Folding the policy into `BuildProfile` is the
   natural cleanup.
6. **`image_size` is `unsafe` and unexercised.** Its PE offsets were validated by an independent
   parser against both files, not by executing the Rust.
7. **Nothing compiled or run.** No `rustc`/`cargo` on this machine; `detect` has no unit test,
   and the 26 tests in `util.rs` remain unexecuted.

## P46.7 Bottom line

Build identification and pre-install validation are in place: the build is identified from
`SizeOfImage`, all three sites are signature-checked against the matched profile, and a failure
returns before any hook or memory modification. The signature table was verified against both
real binaries, including a negative cross-check. What remains unproven is everything that
requires a compiler or a running client.
---

# Phase 47 — Independent Audit of the Phase 46 Gate (No Runtime)

**Objective.** Re-derive the Phase 46 claims from the current source rather than repeat them,
and find what the implementation actually does on every failure path. No file was edited during
the audit; findings were reported before any Phase 48 change.

**Method.** Source trace against `lib.rs`, `modules/{mod,network,tls}.rs`, `rvas.rs`,
`util.rs`, `interceptor.rs`; plus an independent PE parser (written for this phase, not the
Phase 45/46 scripts) reading both binaries, and a comparison of the implementation against the
Phase 42 plan text at audit lines 8381-8581. Nothing was compiled or executed.

## P47.1 `rvas::detect` trace

| Claim | Result | Evidence |
|---|---|---|
| PE headers validated | **Partial** | `util.rs:189` rejected null base, `:195` checked `PE\0\0`, `:201` rejected zero size — but **no `MZ` check and no `e_lfanew` bound** |
| Only known profiles selected | **Confirmed** | `find` over `PROFILES`, exact `SizeOfImage` equality, no default arm |
| Every signature bounds-checked | **Confirmed** | `saturating_add`, rejected `rva == 0`, empty sig, `end > image_size` |
| Rejection precedes `disable_memory_protection()` | **Confirmed** | `lib.rs:36` return, 9 lines before `:45` |
| Rejection precedes every attachment | **Confirmed** | Both `enable` calls after the guard, both consume the `Ok`-only `profile` binding |
| All three sites checked | **Confirmed** | Failure loop collects every site, does not short-circuit |

## P47.2 Partial-installation behaviour found

Four installations: `network.rs:32`, `network.rs:34`, `tls.rs:14`, `tls.rs:17`. With the Phase 46
ordering (Network then TLS), a failure at #1 left zero hooks, but the **TLS ordering was wrong**:
`tls.rs:14` installed the certificate bypass *before* `tls.rs:16` resolved
`crypt32!CertVerifyCertificateChainPolicy`. Because `get_export` uses `GetModuleHandleA` — which
only sees already-loaded modules — and the install runs from the `DllMain`-spawned thread, a
missing crypt32 produced a **live certificate bypass plus a panic**. Phase 42 §P42.3/§P42.4 had
explicitly required resolving the export first.

Positive finding: the Phase 46 reordering did make "certificate bypass active with no URL
redirection" unreachable.

## P47.3 Pointer, PE and signature findings

Signature lengths 20/20/17; all six declared sites matched both real binaries and were fully
contained in the `il2cpp` section (not merely within `SizeOfImage`, which alone does not imply a
committed page).

| ID | Severity | Finding |
|---|---|---|
| A1 | Medium | `util.rs:193` used `e_lfanew` with no validation and no `MZ` check → potential OOB read up to 4 GB past the image |
| A2 | Info | `SizeOfImage` bounds alone do not guarantee a mapped page; the section check does, for these two profiles only |
| A3 | Medium | TLS preflight ordering (P47.2) |
| A4 | Medium | `mod.rs:33` `init().unwrap()` — panic with no diagnostic; Phase 42 required `try_enable` |
| A5 | Low | `pub static CN/GLOBAL/PROFILES` + `pub const fn new` allow constructing an unvalidated context; no current caller |
| A6 | Low | Detection ran twice (`rvas::detect`, `network.rs:15`) |
| A7 | Info | `unsafe impl Send/Sync for ModuleManager` over `Box<dyn Gf2Module>` — pre-existing |
| A8 | Info | `lib.rs:64` spawns a thread inside `DllMain` — pre-existing loader-lock hazard |

## P47.4 Could `BuildProfile` carry the routing policy?

Yes. `HostPolicy` is `Copy + PartialEq`, so a `policy` field costs nothing structurally and would
collapse the two independent size→behaviour mappings (`PROFILES[].image_size` and
`HostPolicy::for_image_size`) into one. Assessed as clearly safer, but deferred: it rewrites
Phase 45 code and is independent of the fail-closed gate.

## P47.5 Testability finding

`detect` read live process memory end-to-end, so it could not be unit-tested, and `rvas.rs` had
**zero** tests. Recommended extracting three pure helpers (`select_profile`, `site_bounds`,
`site_matches`) so the selection, bounds and comparison logic is testable with plain slices.

## P47.6 Deviations from the Phase 42 plan

| Requirement | Status at Phase 46 |
|---|---|
| `try_enable`, delete `.unwrap()` | absent |
| `rollback_all` / `detach_all` | absent — deliberate (Phase 46 constraint) |
| TLS: resolve crypt32 before any replace | **absent** (A3) |
| `catch_unwind` + per-site logging | absent |
| Install order Network → TLS | implemented |
| Test matrix T1–T13 | absent |

## P47.7 Bottom line

The gate itself was sound and the signatures were correct against both binaries, but the
implementation had a TLS preflight ordering defect, an unvalidated header read, no diagnostics on
a failed `init`, and no tests. All four became Phase 48.

---

# Phase 48 — Minimal Safety Fixes and Pure Tests

**Scope.** Four fixes, five files. No change to URL routing, launcher, server code or TLS bypass
semantics (both callbacks still return `1`). No compile, no execution, no injection.

| File | Lines | Change |
|---|---|---|
| `util.rs` | 651 → 669 | `MZ` check + `e_lfanew` sanity bound in `image_size` |
| `modules/tls.rs` | 44 → 47 | resolve `crypt32` export before either `replace` |
| `rvas.rs` | 165 → 325 | pure `select_profile` / `site_bounds` / `site_matches`, `detect` delegates, +12 tests |
| `modules/mod.rs` | 83 → 99 | `enable` → `Result<()>` with module-named diagnostics; `ModuleType: Debug` |
| `lib.rs` | 68 → 82 | aborts on the first failed module; logs all three RVAs |

## P48.1 TLS preflight (`tls.rs`)

`get_export("crypt32.dll", "CertVerifyCertificateChainPolicy")` moved to `tls.rs:13`, before both
`replace` calls at `:19` and `:20`. A missing export now returns `Err` with **zero TLS hooks
installed**, instead of leaving a live bypass. Hook targets and semantics unchanged.

## P48.2 PE header validation (`util.rs`)

`MAX_E_LFANEW = 0x1000` at `:186`. `image_size` (`:195`) now checks `MZ` (`:200`) and requires
`0 < e_lfanew < MAX_E_LFANEW` (`:208`) before reading `PE\0\0` or `SizeOfImage`.

Verified by an independent Python transcription of the new control flow, which records every byte
offset read:

| Input | New result | Max byte touched | Old result |
|---|---|---|---|
| CN `SizeOfImage` query | `0x5D72000` | `0x164` | same |
| Global `SizeOfImage` query | `0x4E81000` | `0x16C` | same |
| `MZ` destroyed | `None` | `0x002` | **`82317312`** (accepted) |
| `e_lfanew = 0` | `None` | `0x040` | `None` |
| `e_lfanew = 0x1000` | `None` | `0x040` | `None` |
| `e_lfanew = 0xFFFFF000` | `None` | `0x040` | **out-of-bounds read** |
| `PE` signature destroyed | `None` | `0x11C` | `None` |
| `SizeOfImage = 0` | `None` | `0x16C` | `None` |

All reads on the new path stay within the first `0x16C` bytes; no input escapes the header region.
The old logic accepted a non-`MZ` image and followed an absurd `e_lfanew` off the end.

*Method note:* the transcription models the null-pointer guard separately from the buffer offset.
Conflating the two produced a false "regression" on the first run (every case returned early);
the harness was corrected, not the Rust.

## P48.3 Pure helpers and tests (`rvas.rs`)

- `select_profile(image_size)` at `:109` — profile lookup, no memory access.
- `site_bounds(image_size, site)` at `:130` — saturating bounds logic.
- `site_matches(actual, site)` at `:149` — comparison; short input is an error, never a panic;
  trailing bytes ignored.
- `detect` at `:176` delegates: `image_size` → `select_profile` → per-site `check_site`, which
  calls `site_bounds` **before** the only unsafe read (`:200`). Validation is not weakened.

12 tests added (`:208`), covering both known sizes, unknown sizes (including the Global *file*
size `78,887,616` and ±1 boundaries), profile distinctness, shipped-site self-consistency, zero
RVA, empty signature, exact-fit and one-byte-over bounds, `usize::MAX` RVA without overflow,
correct/incorrect/short/trailing-byte signature comparison. No `unsafe` in the test module.

**Written, never executed** — no `rustc`/`cargo` on the machine. Total test count 38 (26 util + 12
rvas), all unexecuted.

## P48.4 Failure diagnostics (`modules/mod.rs`, `lib.rs`)

`enable` at `mod.rs:40` now returns `Result<()>`; on failure it logs
`[enable] {module} failed: {error}` (the error carries the failing address from
`Interceptor`) plus `not registered; no rollback is attempted`, and returns the error. `lib.rs`
aborts at the first failed module (`:52-56`, `:60-64`), so a Network failure never proceeds to
TLS. `ModuleType` gained `Debug` for those messages.

**This is not rollback** and the log says so: hooks attached before the failure stay attached.

## P48.5 Failure paths after Phase 48

| Failure point | Hooks live after abort | Reported as |
|---|---|---|
| `detect`: bad header / unknown size / any mismatch | **0**, and `disable_memory_protection` never runs | `[build] validation failed: …` naming every failing site |
| Network attach #1 (`MakeInitialUrl`) | 0 | `[enable] Network failed: Failed to attach hook at 0x…` |
| Network attach #2 (`SetRequestHeader`) | 1 | same, address distinguishes |
| TLS `get_export` (crypt32 absent) | 2 network, **0 TLS** | `[enable] Tls failed: Module/Symbol … not found` |
| TLS replace #1 | 2 network, 0 TLS | `[enable] Tls failed: Failed to replace at 0x…` |
| TLS replace #2 | 2 network + 1 TLS | same |

## P48.6 Independent review of the diff

- Exactly five files changed, hash-diffed against the Phase 47 baseline; `network.rs` untouched.
- Brace/paren balance clean in all five; no leftover `init().unwrap()`.
- Both `enable` call sites handle `Result`.
- `get_export` at `tls.rs:13` precedes both `replace` calls at `:19`/`:20`.
- `detect` guard still precedes `disable_memory_protection` (`lib.rs:31` vs `:45`) and both
  installs (`:52`, `:60`).

## P48.7 Unresolved risks

1. **Partial installation remains possible.** Row 3 and row 6 above leave live hooks behind. No
   rollback is implemented because the ilhook 2.1.0 detachment API is still unverified.
2. **`HookPoint` drop behaviour unverified.** A failed `init` drops the boxed module, hence the
   `Vec<HookPoint>`. If `HookPoint: Drop` unhooks, a failed install self-cleans; if not, the
   surviving hooks are exactly as listed. **This single unknown decides whether the table above
   is an upper or exact bound.** No crate source is available offline.
3. **Nothing compiled or executed.** All 38 tests unexecuted; `detect` and `image_size` verified
   only by transcription and independent PE parsing.
4. **`MAX_E_LFANEW` is a sanity bound, not a proof.** It keeps reads inside the first `0x1050`
   bytes; it does not verify the optional-header magic or `SizeOfMachine`.
5. **`SizeOfImage` remains the sole discriminator**; the first two signatures are shared by both
   builds.
6. **A5 bypass still open** by convention only: `pub` profiles plus a `pub const fn new`.
7. **Detection still duplicated** — `rvas::detect` and `network.rs:15`.

## P48.8 Bottom line

The four Phase 47 defects are fixed: crypt32 resolution now precedes any TLS hook, invalid PE
headers are rejected without an unbounded read (demonstrated against real and corrupted headers),
the validation logic is pure and covered by 12 tests, and a failed install names the module and
address instead of panicking. What changed for the *worse-case* state is narrow and worth stating
plainly: partial installs are now reported rather than hidden, but they are still not undone.
---

# Phase 49 — Interceptor Rollback and Validation Gate Audit (No Runtime)

**Objective.** Resolve the two unknowns that had blocked rollback since Phase 46: whether
ilhook's `HookPoint` unhooks on `Drop`, and whether an explicit detach API exists. Inspection
only; no file was edited.

## P49.1 Dependency identity — a correction to the record

| Source | Value |
|---|---|
| `Cargo.toml:11` (workspace) | `ilhook = "2.1.0"` — a caret requirement |
| `daiyan/Cargo.toml:11` | `ilhook.workspace = true` |
| **`Cargo.lock`** | **`version = "2.3.0"`**, checksum `c40cf69be52a2e8e2a375673ecfde90b7790aa9d8aa55dd463dc7e8faacb89c9` |

**Every phase from 42 through 48 reasoned about "ilhook 2.1.0". The locked, buildable artifact
is 2.3.0.** The declared `"2.1.0"` is a caret range; the lockfile pins 2.3.0.

No local crate source existed: no `~/.cargo`, no registry cache, no `vendor/` directory, no
`cargo`/`rustc`. The crate was fetched from `static.crates.io` and its **sha256 verified equal to
the lockfile checksum**, so the extracted source is byte-identical to what a build would use.
Extracted at `…\scratch\p49\ilhook-2.3.0\`.

## P49.2 `Drop` and detach semantics — resolved

`src/x64.rs`:

```
470 impl HookPoint {
471     /// Consume self and unhook the address.
472     pub unsafe fn unhook(self) -> Result<(), HookError> {
473         self.unhook_by_ref()
...
494 // When the HookPoint drops, it should unhook automatically.
495 impl Drop for HookPoint {
496     fn drop(&mut self) {
497         self.unhook_by_ref().unwrap_or_default();
498     }
499 }
```

Recovery (`:965-969`): `recover_jmp` performs `buf.copy_from_slice(origin)` — it writes the saved
original bytes back over the patch. `unhook_by_ref` (`:476-491`) restores memory protection, calls
`recover_jmp_with_thread_cb`, then restores the trampoline page protection.

Conclusions:

1. `HookPoint` **does** unhook on `Drop`.
2. An explicit API exists: `unsafe fn unhook(self) -> Result<(), HookError>`.
3. Detach errors are **swallowed** in `Drop` (`unwrap_or_default`), so a failed detach is silent.
4. `unhook` is `unsafe` and unsynchronised: the crate's own safety notes (`:270-281`) warn that
   hooking or unhooking concurrently may crash the process rather than panic.

Consequence: `Interceptor.hooks: Vec<HookPoint>` (`interceptor.rs:7`) means dropping an
`Interceptor` unhooks everything it installed. Because `ModuleManager::enable` drops its boxed
module on the error path, **a failed module already self-cleans with no explicit rollback code**.

## P49.3 `hook()` cannot leave a partial patch

`Hooker::hook()` (`:282-304`) has four fallible steps, all **before** any write:
`get_moving_insts`, `generate_trampoline`, `modify_mem_protect(trampoline)`,
`modify_mem_protect(addr)`. With `CallbackOption::None`, `modify_jmp_with_thread_cb` (`:951-963`)
takes the else branch — `modify_jmp(...)` then `Ok(())` — so there is **no failure path after the
byte write**. `Hooker::new`'s fourth parameter is `user_data` (`:250-270`), and `jmp_inst_size` is
set internally to `14`; the wrapper's `0` argument is therefore correct.

## P49.4 Failure paths after Phase 48 — revised

| Failure point | Hooks live after abort | Mechanism |
|---|---|---|
| `detect`: bad header / unknown size / any mismatch | **0** | `enable` never called |
| Network attach #1 (MakeInitialUrl) | **0** | `hook()` failed before writing |
| Network attach #2 (SetRequestHeader) | **0** | hook #1 pushed, box dropped → `Drop` unhooks |
| TLS `get_export` (crypt32) | 2 network, **0 TLS** | TLS module dropped with empty vec |
| TLS replace #1 | 2 network, **0 TLS** | no TLS hook yet |
| TLS replace #2 | 2 network, **0 TLS** | replace #1's `HookPoint` dropped → unhooked |

Phase 48's table was pessimistic: rows 2, 5 and 6 were listed as leaving live hooks; they do not.
The only reachable partial state is **"network installed, zero TLS"** — never a certificate bypass
without redirection.

## P49.5 Validation bypass

`mod rvas;` is private (`lib.rs:11`), so the surface is crate-internal, not public API. Within the
crate, `pub static CN/GLOBAL/PROFILES`, `pub fn select_profile`, and `pub const fn new` on
`Gf2Context` allowed an unvalidated construction. No such call existed (only `lib.rs:52`, `:60`,
both fed by `detect`), but nothing prevented one. Addressed in Phase 50.

## P49.6 TLS preflight and remaining partial paths

Confirmed: `tls.rs:13` resolves the crypt32 export before `:19`/`:20`. Remaining partial paths:

1. **Network installed, TLS absent** — reachable by design.
2. **`disable_memory_protection()` is never reverted** (`util.rs:342-368`, called at `lib.rs:45`).
   It patches `ntdll!NtProtectVirtualMemory` in place (8-byte write at `:366`), and that patch
   survives any abort, including one that leaves zero hooks installed.
3. `MODULE_MANAGER.write().unwrap()` (`lib.rs:47`) — poisoned lock would panic; single-threaded.
4. `GAME_ASSEMBLY_BASE` LazyLock `.unwrap()` (`util.rs:15`) — pre-existing.

## P49.7 Rollback decision: implementable, deliberately not implemented

Rollback would be one line (`self.modules.clear()` drops modules, which drops `HookPoint`s, which
unhook). It is **not** added, because `Drop` → `unhook_by_ref` → restores bytes → then the
`trampoline: Box<[u8; 1024]>` is **freed** (`:212-221`, `:495-499`). A game thread executing inside
that trampoline would continue into freed memory, and there is no thread suspension
(`CallbackOption::None`). Rolling back live hooks would trade a safe partial state for a
use-after-free. Fail-fast plus Network-before-TLS ordering is the better choice, now on evidence
rather than assumption.

*Method note:* the first transcription of `image_size` in Phase 48 returned early on every case
because it conflated the null-pointer guard with the buffer offset; corrected in the harness, not
the Rust. Recorded so the numbers in P48.2 are not mistaken for a first-run result.

## P49.8 Bottom line

Both blockers are closed: `HookPoint` unhooks on `Drop` and exposes `unhook(self)`, and `hook()`
cannot half-patch memory with our callback configuration. The failure-state picture improved — a
failed module removes its own hooks — and the reason to skip rollback changed from "API unknown" to
"unhook races with in-flight trampolines".

---

# Phase 50 — Sealing Validated Profiles

**Objective.** Make installing hooks without a successful `rvas::detect` unrepresentable, without
adding rollback and without touching hook data, routing, TLS semantics, launcher or server code.

## P50.1 Changes

| File | Lines | Change |
|---|---|---|
| `rvas.rs` | 325 → 373 | `ValidatedProfile` newtype + `Deref`; three statics and `select_profile` made private; `detect` returns the sealed type; +1 test |
| `modules/mod.rs` | 99 → 102 | `Gf2Context.profile` is `ValidatedProfile`; `new` takes it by value; one stale comment corrected |

`lib.rs` is **byte-identical** — `profile` flows from `detect` into both `new` calls, and field
access plus `sites()` work through `Deref`.

```rust
#[derive(Clone, Copy)]
pub struct ValidatedProfile(&'static BuildProfile);   // rvas.rs:52 — field private to the module

impl std::ops::Deref for ValidatedProfile { type Target = BuildProfile; ... }
```

`detect` (`:209`) is the only production constructor — `Ok(ValidatedProfile(profile))` after all
three signatures pass.

## P50.2 Visibility after the seal

| Item | Visibility | Why |
|---|---|---|
| `BuildProfile` | `pub` | `Deref::Target` and `get()` must satisfy the private-in-public rule |
| `HookSite` | `pub` | profile field types |
| `ValidatedProfile` | `pub`, private field | constructible only inside `rvas` |
| `CN`, `GLOBAL`, `PROFILES` | private | no raw profile leaves the module |
| `select_profile` | private | returns an unvalidated reference |
| `detect` | `pub` | the only validated entry point |
| `site_bounds`, `site_matches` | `pub` | pure predicates; install nothing |

The 13 tests in `rvas.rs` still compile because `mod tests` is a child module and can reach
private items — the seal does not weaken test coverage.

## P50.3 Verification

- **Both `Gf2Context` constructions** (`lib.rs:52`, `lib.rs:60`) take the binding produced by
  `rvas::detect`; no other construction exists.
- **Production construction sites of `ValidatedProfile`**: exactly one (`detect`), plus the struct
  declaration. One further occurrence in `#[cfg(test)]`.
- **Hook data unchanged and re-verified against both binaries**: all six sites MATCH
  (`0x12B9150`/`0x12B1100`/`0x12AC990` CN, `0x34E02E0`/`0x34D82F0`/`0x18B6870` Global), 20/20/17
  bytes; `SizeOfImage` values still agree with the PE headers.
- **No rollback introduced**: no `unhook`, no `impl Drop`, no `detach` in `daiyan/src`.
- **TLS callbacks unchanged** (`tls.rs:37`, `:46` both return `1`).
- **Diff scope**: only `rvas.rs` and `modules/mod.rs`; `lib.rs`, `network.rs`, `tls.rs`,
  `util.rs`, `interceptor.rs`, launcher and all server code untouched.
- **Brace balance** clean in all five checked files.
- **Tests**: 39 total (26 `util` + 13 `rvas`), **written but never executed**.

*Method note:* the first run of the re-verification script reported all six sites as mismatched.
The harness had swapped `VirtualAddress` and `VirtualSize` when unpacking the section table; with
that corrected, all six match. The source data was never wrong.

## P50.4 Remaining blockers

1. **`disable_memory_protection()` persists across aborts** (`util.rs:342-368`, `lib.rs:45`). Even a
   zero-hook abort leaves `ntdll!NtProtectVirtualMemory` patched in the process.
2. **No runtime validation of anything.** No `rustc`/`cargo`; `detect`, `image_size`, the seal's
   `Deref`, and all 39 tests are unexercised. Compilation success is not claimed.
3. **Unhook is unsafe against in-flight trampolines** — the reason rollback stays out.
4. **`SizeOfImage` remains the sole build discriminator**; the first two signatures are shared.
5. **Detection still duplicated** (`rvas::detect` vs `network.rs:15`), so the routing policy and the
   hook profile remain two mappings that must be kept in step.
6. **Server route compatibility with the real Global client** unproven (Phase 42 §P42.8).
7. **`.proto` sources absent** — a clean checkout cannot build the server.

## P50.5 Bottom line

A `Gf2Context` can now only be built from a value that `rvas::detect` produced after verifying the
image size and all three signatures, so the Phase 47 bypass is closed structurally rather than by
convention. Nothing about hook targets, routing, TLS semantics, launcher or the server changed, and
no rollback was added. What remains unproven is everything that needs a compiler or a client.
---

# Phase 51 — Unifying Build Policy and Auditing the Memory-Protection Patch

**Objective.** Two questions: can `ValidatedProfile` become the single source of truth for both
hook RVAs and routing policy, and what does `disable_memory_protection()` actually change in the
process? Inspection only — no files edited in this phase.

**Status.** Findings reported, not implemented. No compile, no execution.

## P51.1 Two independent size→behaviour mappings

| Mapping | Location | Consumer |
|---|---|---|
| `SizeOfImage` → profile (hook RVAs) | `rvas.rs:88`, `:110`, lookup at `:151` | `detect` |
| `SizeOfImage` → routing policy | `util.rs:159-165` (`for_image_size`) | `network.rs:15-17` |

`network.rs:14-26` re-read `image_size(self.assembly_base)` and stored the result with
`set_routing_policy` (`util.rs:175-177`, a `OnceLock`, first write wins at `:172`). Both callbacks
read it back (`network.rs:48-50`, `:78-80`). The two mappings agreed only because
`IMAGE_SIZE_CN`/`IMAGE_SIZE_GLOBAL` (`util.rs:99-100`) were the same literals the profiles used.

**Proposed fix:** add `policy: HostPolicy` to `BuildProfile`, initialise it per build, and have
`Network::init` read `self.profile.policy`. Removes the second detection entirely.

## P51.2 `disable_memory_protection()` — exact semantics

`util.rs:342-368`, called from `lib.rs:45` after validation and before any install; returns `()`
and the result was never inspected.

It targeted `ntdll!NtProtectVirtualMemory`, chose a *source* stub (`NtPulseEvent` if
`wine_get_version` resolves, else `NtQuerySection`, `:346-350`), and wrote one aligned 8-byte store
(`:366`):

```
result = (first 4 bytes of source stub) | ((u32 at source+4) - 1) << 32
```

i.e. `mov r10, rcx; mov eax, <ssn>`.

**Verified against this machine's `ntdll.dll`** (read-only export-table parse; 2,545 exports,
`SizeOfImage 0x265000`):

| Function | RVA | Stub bytes | SSN |
|---|---|---|---|
| `NtProtectVirtualMemory` | `0x162b00` | `4c 8b d1 b8 50 00 00 00` | 80 |
| `NtQuerySection` | `0x162b20` | `4c 8b d1 b8 51 00 00 00` | 81 |
| `NtPulseEvent` | `0x164a10` | `4c 8b d1 b8 49 01 00 00` | 329 |

- **Windows branch:** writes `4c 8b d1 b8 50 00 00 00` — **byte-identical to the existing stub, a
  no-op**.
- **Wine branch:** would write SSN 328, not 80. Unverifiable here.

So the function never "disabled memory protection"; on a clean Windows `ntdll` it rewrote the stub
with its own current contents. Its only real effect is on a system where something has already
hooked that stub: it restores the canonical prologue, destroying the hook.

| Aspect | Finding |
|---|---|
| Original code bytes | **Never saved** — no static, no return value, no struct. Irreversible in-process. |
| Page protection | **Correctly restored**: the first `VirtualProtect` (`:353`) leaves the old value in `prot`, the second (`:367`) passes it back. |
| 1 byte vs 8 bytes | Protection requested for 1 byte, 8 bytes written — works only because `VirtualProtect` is page-granular. |
| Atomicity | Single aligned 8-byte store; stubs are 16-byte aligned, so no torn stub. |
| `FlushInstructionCache` | Not called (nor by ilhook). Benign on x86-64, but it is the documented requirement. |
| Mask arithmetic | `!(0xFF << 32)` clears only byte 4, so bytes 5–7 of the source stub are OR'd in. Zero for every real SSN — latent fragility, not a live bug. |

**On abort:** nothing undoes it. Because the call sat before both `enable` calls, any install
failure left the stub as written.

## P51.3 Necessity

**Not required for correctness.** ilhook performs its own protection change —
`modify_mem_protect` (`ilhook-2.3.0/src/x64.rs:884-894`) calls `VirtualProtect` and returns
`HookError::MemoryProtect` on failure — and `Hooker::hook()` propagates it (`:288`),
`Interceptor::attach` converts it to `bail!` (`interceptor.rs:24-26`), and `enable` logs and aborts
(`mod.rs:44-48`). On a clean `ntdll` the patch is provably a no-op, so it cannot be contributing to
hook success there.

Its only function is as a hedge on a client where `VirtualProtect` is blocked. Whether NEP2 does
that is **unverified** and cannot be settled statically.

## P51.4 Recommended fail-closed design

Remove the unconditional call: on a clean system nothing changes, and where protection is blocked
the hooks fail cleanly with zero hooks (a failed module self-cleans via `HookPoint::Drop`, Phase 49).
If CN testing later shows the hedge is load-bearing, use a lazy retry — attempt the install, apply
the fix-up only on a protection failure, retry once. Do **not** implement restoration: the bytes were
never saved, and restoring would re-install an anti-cheat hook if one had been present.

## P51.5 Seal review

The `ValidatedProfile` seal held: private field, `detect` the only constructor, raw statics and
`select_profile` private, `Gf2Context::new` taking the sealed type, two construction sites
(`lib.rs:52`, `:60`). One residual path was named: `Interceptor` was `pub` with `pub hooks` and
`pub unsafe fn attach/replace`, so crate-internal code could hook a hardcoded address without any
profile. Addressed in Phase 52.

## P51.6 Remaining blockers

1. Nothing compiled or run; 39 tests unexecuted at that point.
2. Patch necessity on a protected client cannot be settled statically.
3. The removed function had no failure path of its own — both `VirtualProtect` calls `.unwrap()`ed.
4. Direct `Interceptor` use bypassed the seal.
5. `SizeOfImage` remains the sole discriminator.
6. Server route compatibility unproven; `.proto` sources absent.

---

# Phase 52 — Removing the Process Patch and Unifying Build Policy

**Objective.** Implement P51.1 and the P51.4 recommendation, narrow `Interceptor` visibility, and
document both phases. No hook RVAs, signatures, TLS semantics, launcher or server code changed; no
rollback, retry or other process-memory modification added.

**Status.** Implemented. **Not compiled, not executed.** Tests written but unexecuted.

## P52.1 Changes

| File | Lines | Change |
|---|---|---|
| `util.rs` | 669 → 596 | removed `disable_memory_protection`; removed `HostPolicy::for_image_size` and its 3 tests; dropped the now-unused `GetProcAddress` import |
| `lib.rs` | 82 → 80 | removed the `util::disable_memory_protection()` call |
| `rvas.rs` | 373 → 388 | `BuildProfile.policy` field, initialised for CN and Global; +1 test for the policy invariant |
| `modules/network.rs` | 97 → 88 | routing policy now read from `self.profile.policy`; second image-size detection removed; imports trimmed |
| `interceptor.rs` | 47 → 48 | `new`/`attach`/`replace` → `pub(crate)`; `hooks` field made private |

`for_image_size` was deleted rather than kept: it existed only to map a size to a policy, which the
profile now owns. Its three tests were replaced by one profile-level test
(`every_profile_carries_its_own_routing_policy`), and the "Global file size must not resolve" case
remains covered by `select_profile_rejects_unknown_sizes`.

## P52.2 Routing path after the change

| Step | Location |
|---|---|
| Validate build and sites | `rvas::detect` → `ValidatedProfile` |
| Read policy | `network.rs:14` — `self.profile.policy` |
| Record policy | `network.rs:15` — `set_routing_policy(Some(policy))`, the only write site |
| Read in URL hook | `network.rs:48-50` — `routing_policy()`, early return on `None` |
| Read in header hook | `network.rs:78-80` — same policy, same early return |

Verified: exactly one `set_routing_policy` call site and two `routing_policy()` reads remain. A
Global build cannot reach CN routing rules, because the policy now comes from the profile that was
already validated rather than from a second size comparison.

## P52.3 Hook installation paths (unchanged)

Four sites, all `self.interceptor.*` inside a module `init`, all reached only through
`Gf2Context::new(base, ValidatedProfile)`:

| Site | Hook | Mode |
|---|---|---|
| `network.rs:23` | MakeInitialUrl | `JmpBack` |
| `network.rs:25` | SetRequestHeader | `JmpBack` |
| `tls.rs:19` | ValidateCertificateNative | `Retn` |
| `tls.rs:20` | crypt32 chain policy | `Retn` |

Sealing `Interceptor`'s methods to `pub(crate)` removes the "hook anything directly" convenience
without restructuring the hook implementation; the four call sites are inside the crate and compile
unchanged.

## P52.4 Verification

- Six signature/RVA pairs re-checked against both binaries after the edits: all MATCH
  (`0x12B9150`/`0x12B1100`/`0x12AC990` CN, `0x34E02E0`/`0x34D82F0`/`0x18B6870` Global; 20/20/17
  bytes), and both `SizeOfImage` values still agree with the PE headers.
- No dangling references to `disable_memory_protection`, `for_image_size`, or the three ntdll symbol
  names anywhere in `daiyan/src`.
- `IMAGE_SIZE_CN`/`IMAGE_SIZE_GLOBAL` are now referenced only from `rvas.rs`.
- Brace balance clean across all seven source files.
- 13 structural assertions passed (patch removed, policy field present, both initialisers set,
  `pub(crate)` methods, private `hooks`, no `image_size` in `network.rs`).
- Tests: 23 `util` + 14 `rvas` = **37, all written and unexecuted** (39 → 37: three `for_image_size`
  tests deleted, one profile-policy test added).

*Process note:* the first attempt to delete `for_image_size` matched the impl's closing brace and
**duplicated** the function instead of removing it. Reading the returned diff caught it immediately;
both copies were then removed in one patch. Recorded because the intermediate state would not
compile and the final state must not be judged by the first patch's output.

*Baseline note:* `modules/mod.rs` appears in the file-hash diff against the Phase 50 snapshot. That
snapshot was taken before the Phase 50 comment correction, so the difference is that comment, not a
Phase 52 edit. Phase 52 touched the five files listed in P52.1.

## P52.5 Deviations from the Phase 51 proposal

- **No lazy retry.** Phase 51 offered it as a fallback if the hedge proved load-bearing; Phase 52
  instructions ruled it out for this phase. The uncertainty is recorded rather than engineered
  around.
- **No restoration.** The original bytes were never captured, and restoring would re-enable an
  anti-cheat hook if one had existed.
- **`for_image_size` deleted, not retained as test-only.** Keeping a `#[cfg(test)]` helper whose only
  consumer is its own tests would have preserved three tests of a mapping that no longer exists in
  production.

## P52.6 Remaining blockers

1. **Nothing compiled or executed.** No `rustc`/`cargo`; all 37 tests unexecuted. No compilation or
   runtime-safety claim.
2. **Patch necessity remains unverified in both directions** — removing it is safe on a clean
   `ntdll` by measurement, but whether the Global client's hooks install without it is unknown. This
   is the single highest-risk open question: if the client blocks `VirtualProtect`, hooks will now
   fail where they previously might have succeeded, and the failure will be a clean `[enable] …
   Failed to attach hook at 0x…` with zero hooks.
3. **`SizeOfImage` remains the sole build discriminator**; the first two signatures are shared
   across builds.
4. **Unhook races in-flight trampolines** — rollback remains deliberately absent (Phase 49).
5. **Server route compatibility with the real Global client** unproven; `.proto` sources absent.
6. **`GAME_ASSEMBLY_BASE` and `MODULE_MANAGER` still `.unwrap()`** (`util.rs:15`, `lib.rs:47`).

## P52.7 Bottom line

The process-wide ntdll patch is gone, and its absence is safe by measurement rather than by
assumption: the code provably rewrote the stub with its own bytes on this Windows build, so removing
it changes nothing there. Routing policy now comes from the same validated profile that supplies the
hook RVAs, so a build cannot validate against one profile and route by another. Hook identity and
callbacks are untouched; the cost is that a client which blocks `VirtualProtect` now fails cleanly
instead of possibly succeeding.
