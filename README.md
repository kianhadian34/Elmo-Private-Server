# NTRSimulator — GF2 Exilium Global private server

A server emulator for *Girls' Frontline 2: Exilium*, targeting the **Global** client
build `2.0.3936.0.14631`, together with `daiyan-patcher` — a Rust DLL that identifies
the loaded client build, verifies every hook site's bytes, and then redirects the
client's SDK traffic to a server running on localhost.

This repository is a private working baseline, not a release.

> ### ⚠️ Status: nothing here has been built, tested, or validated in-game
>
> No build was performed for this baseline. No test was run. The client was never
> launched against this server. The `daiyan-patcher` workspace has never been
> compiled on the machine that produced this commit, and its 37 unit tests are
> written but **unexecuted**. See [Verification status](#verification-status).

## Provenance

Forked from **<https://github.com/kianhadian34/Elmopserver>** at commit:

```
1226493f27edec67803f479b9d870968e3257228
2026-09-01 — "[proto v0.1.8] update protos to 4.0.5136.13967.27078, set ga…"
```

This repository starts a **fresh history**. The upstream commit is pinned above as
provenance and as the reference point for the compatibility work; it is not an
ancestor of these commits.

Relationship to that commit, exactly:

| | Count |
|---|---|
| Files in upstream `1226493f` | 257 |
| Included here, byte-identical | 252 |
| Included here, modified | 2 — `.gitignore` (ignore rules appended), `README.md` (this file) |
| Deliberately excluded | 3 — `.idea/` (IDE state; upstream tracked it, this baseline does not) |
| New work in this repository | 16 — the `daiyan-patcher-0.2.0/` workspace (15) and `docs/global-compatibility-audit.md` |

## Layout

| Path | Purpose |
|---|---|
| `NTRSimulator/` | Host bootstrap, shared startup, `appsettings.json` |
| `NTRSimulator.GameServer/` | Game protocol handlers |
| `NTRSimulator.SDKServer/` | Kestrel HTTPS SDK endpoints (default `:443`) |
| `NTRSimulator.Database/` | EF Core model and migrations |
| `NTRSimulator.Common/` | Protocol definitions, `MsgId` table, session manager |
| `NTRSimulator.Command/` | In-game command dispatcher |
| `NTRSimulator.Common.Table/`, `NTRSimulator.Common.Proto/` | Generated table / Proto support |
| `NTRSimulator.PcapParser/` | Packet capture inspection |
| `docs/` | Protocol notes and `global-compatibility-audit.md` — the phase-by-phase record of the Global port |
| `daiyan-patcher-0.2.0/` | Rust DLL: build-gated hook patcher |

## Requirements

- .NET 8 SDK and PostgreSQL.
- Access to the private NuGet feed declared in `NuGet.Config` for `GoogIe.Protobuf 0.1.8`.
- To build the patcher: Rust **≥ 1.80** (`std::sync::LazyLock`), the
  `x86_64-pc-windows-msvc` target, and MSVC build tools with a Windows SDK.

## Build status: blocked, not merely untested

The server cannot be built from a clean checkout of this repository:

- **`.proto` sources are absent.** `NTRSimulator.Common.Proto` depends on generated
  Protobuf types whose source files were never committed upstream.
- **A private NuGet feed is required.** `NuGet.Config` lists
  `https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json`; restoring
  `GoogIe.Protobuf 0.1.8` needs credentials for it that are not — and must not be —
  in this repository.

The patcher workspace is self-contained by comparison, but was never compiled here
because no Rust toolchain was available.

## Security notice

**The patcher disables TLS certificate validation process-wide.**

`daiyan-patcher` installs two `retn` hooks that make certificate validation return
"valid" unconditionally: `UnityEngine.Networking.CertificateHandler.ValidateCertificateNative`
and `crypt32!CertVerifyCertificateChainPolicy`. Every certificate check the client
performs will succeed, whatever the certificate is. This is a broad, deliberate
weakening of transport security, and it is only appropriate on a machine where the
client talks exclusively to a server you control on `127.0.0.1`.

Do not run it while browsing, while other applications on the same machine make
network calls you care about, or on any machine you do not own.

Other points to be aware of:

- **The database password is a placeholder.** `NTRSimulator/appsettings.json` and
  `NTRSimulator.SDKServer/appsettings.json` both contain
  `Username=postgres;Password=password`. It is kept unchanged in this baseline so the
  tree stays comparable to upstream, and it is **unsafe outside local development**.
  Replace it before the server is exposed to anything other than localhost.
- **Kestrel binds `0.0.0.0:443`** by default, so the SDK endpoints listen on every
  interface, not just loopback.
- **The audit document contains detailed hook analysis** for a protected client.
  It is appropriate for a private repository; review it before any public exposure.

## What this repository does not contain

- No game client binaries, and no client assembly or data files.
- No credentials, tokens, keys, or `.env` files.
- No build output, logs, crash dumps, or local backups.

`.gitignore` enforces the last point; `.reasonix/` (agent runtime state), `.idea/`,
`target/`, `bin/`, `obj/`, `*.log`, `*.bak`, `.env*` and the client binaries
`GameAssembly.dll` / `UnityPlayer.dll` are all excluded.

## Verification status

| Claim | Status |
|---|---|
| Server builds | **Not attempted** — blocked by missing `.proto` sources and the private feed |
| Patcher builds | **Not attempted** — no Rust toolchain present |
| Unit tests (37: 23 `util`, 14 `rvas`) | **Written, never executed** |
| Hook RVAs and signatures match both client binaries | Verified statically (independent PE parser, 6/6 sites) |
| Patcher behaves correctly at runtime | **Not verified** |
| In-game validation | **Never performed** |

## Upstream README

Reproduced from `kianhadian34/Elmopserver@1226493f`, unchanged apart from the
trailing newline:

```markdown
# NTRSimulator

## Server Emulator for a certain NTR game

![fox](docs/fox.png)

## Requirements
- .NET 8 SDK
- PostgreSQL
- [daiyan-patcher](https://github.com/raphaeIl/daiyan-patcher/releases)
- CN Game Client is REQUIRED

## Installation Tutorial
1. Clone the repo.
2. Set `ConnectionStrings:Postgres` in `NTRSimulator/appsettings.json` (skip this step if your postgres password is "password")
3. `build`

## Running

1. Start the Server
2. Download the latest [daiyan-patcher](https://github.com/raphaeIl/daiyan-patcher) (`daiyan.dll` + `launcher.exe`) and place them in the game folder (`GF2Exilium\GF2 Game\`)
3. Run `launcher.exe` as administrator

## Common Issues

- If you are unable to compile and getting a lot errors, this is most likely an outdated/broken proto version - right click on solution in vs -> clean solution -> build again
- **中国用户看这里**: 如果无法编译，并且报错提示 NuGet 包不存在，请使用梯子/VPN。本项目使用了自定义 NuGet 包源。


## Features
- [X] Gacha
- [X] All Characters, Weapons, Weapon Mods, Items
- [X] All Character Skins, Weapon Skins, Weapon Mod Skins
- [X] Command System 
    - `/inventory addall`
    - `/help`
- [X] Regular Dorm
- [X] Skin Gacha
- [X] Partial 3D Dorm Support

## TODO
- [ ] Full 3D Dorm Support
- [ ] Dorm Affinity System 
- [ ] Story
- [ ] Built-in GM

## Support & Discuss
[Discord Server](https://discord.gg/ZCWrqH9f9H)

## Special Thanks
- [rafi1212122](https://github.com/rafi1212122) - Inspired by rfi's previous ps, and also helping me with core logic
- [wazuin](https://github.com/wazuin) - Sponsor
```
