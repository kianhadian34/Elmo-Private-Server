# NTRSimulator — Global (GFL2 Exilium) Compatibility Audit

> **Naming:** this archive was written under the project's original name. Every chapter from P002 to P489 says
> **`NTRSimulator`**, **`daiyan-patcher`** and **`NTR_*`** environment variables; the project is now
> **`ElmoSimulator`** (`ElmoSimulator.sln`, namespaces `ElmoSimulator.*`), the patcher is **Goon Patcher**
> (`goon-patcher-0.2.0`, injecting **`goon.dll`**) and the env prefix is **`ELMO_*`**. Phase 490 performed the
> rename; the historical text below is deliberately unchanged.

**Audit type:** read-only, evidence-gathering only. No source files changed, no files deleted,
no database operations performed, no credentials copied. This document is the only addition.

**Date:** 2026-10-15
**Repository:** `NTRSimulator` (local checkout at `C:\Personal Programs\NTRSimulator-main`)
**Question:** Can this project be adapted to work with the **Global** release of *Girls' Frontline 2:
Exilium*, using the Global client? **CN client explicitly out of scope.**

> **This preface is the opening audit, dated 2026-10-15.** Its figures are that snapshot — the handler count has grown
> from the ~175 quoted below to **218 of 960 routed requests (22.7 %, P489; `tools/coverage` re-measures it)** and several
> "unknown" items here were settled later. Read it as the starting position; [`README.md`](README.md) is the chapter index
> and the phase chapters carry the current conclusions.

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
