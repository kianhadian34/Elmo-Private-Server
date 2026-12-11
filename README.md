# ELMO-Simulator

This project is a fork of **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** by
**[raphaeIl](https://github.com/raphaeIl)**. It exists only because of their work: the protocol framing, the table
format, the SDK endpoints and the patcher approach that everything here builds on were reverse-engineered and
published by them first, and this repository started from that foundation. Thank you, raphaeIl — none of this would
exist without you.

ELMO-Simulator is a private server for *Girls' Frontline 2: Exilium*, targeting the **Global** client build
`2.0.3936.0.14631`, together with `goon-patcher` — a Rust DLL that identifies the loaded client build, verifies every
hook site's bytes, and then redirects the client's SDK traffic to a server running on localhost.

This repository is a private working baseline, not a release.

> ### Status: built and running against the Global client
>
> Start at [`docs/README.md`](docs/README.md) — the index of every document here. The current state, what is open
> and the exact restart commands are split by area: [`docs/handoff-release.md`](docs/handoff-release.md) for the
> packaged release, [`docs/handoff-combat-and-deployment.md`](docs/handoff-combat-and-deployment.md) for combat,
> [`docs/refitting-room.md`](docs/refitting-room.md) for the refitting room, and
> [`docs/handoff-global-standalone.md`](docs/handoff-global-standalone.md) for the chronological log (history, not
> current state). The phase-by-phase record, with the evidence for each claim, is
> [`docs/audit/README.md`](docs/audit/README.md).

## Provenance

The chain this repository comes from:

```
raphaeIl/NTRSimulator          the original work, credited above
        └─ kianhadian34/Elmopserver   1226493f27edec67803f479b9d870968e3257228  (2026-09-01)
                └─ this repository    fresh history, started from that commit
```

This repository starts a **fresh history**. The upstream commit `1226493f` ("[proto v0.1.8] update protos to
4.0.5136.13967.27078, set ga…") is pinned as provenance and as the reference point for the compatibility work; it is
not an ancestor of these commits.

Relationship to that commit, exactly:

| | Count |
|---|---|
| Files in upstream `1226493f` | 257 |
| Included here, byte-identical | 252 |
| Included here, modified | 2 — `.gitignore` (ignore rules appended), `README.md` (this file) |
| Deliberately excluded | 3 — `.idea/` (IDE state; upstream tracked it, this baseline does not) |
| New work in this repository | 16 — the `goon-patcher-0.2.0/` workspace (15) and `docs/global-compatibility-audit.md` |

## Layout

| Path | Purpose |
|---|---|
| `ElmoSimulator/` | Host bootstrap, shared startup, `appsettings.json` |
| `ElmoSimulator.GameServer/` | Game protocol handlers |
| `ElmoSimulator.SDKServer/` | Kestrel HTTPS SDK endpoints (default `:443`) |
| `ElmoSimulator.Database/` | EF Core model and migrations |
| `ElmoSimulator.Common/` | Protocol definitions, `MsgId` table, session manager |
| `ElmoSimulator.Command/` | In-game command dispatcher |
| `ElmoSimulator.Common.Table/`, `ElmoSimulator.Common.Proto/` | Generated table / Proto support |
| `ElmoSimulator.PcapParser/` | Packet capture inspection |
| `docs/` | Protocol notes, [`docs/tools/`](docs/tools/README.md) (one page per tool) and the phase-by-phase record under [`docs/audit/`](docs/audit/README.md) |
| `tools/` | Tracked tooling — one sub-folder per tool, plus [`tools/captures/`](tools/captures/README.md) (the committed capture fixtures and golden payloads) |
| `goon-patcher-0.2.0/` | Rust DLL: build-gated hook patcher |

## Requirements

- .NET 8 SDK and PostgreSQL.
- Access to the private NuGet feed declared in `NuGet.Config` for `GoogIe.Protobuf 0.1.8`.
- To build the patcher: Rust **≥ 1.80** (`std::sync::LazyLock`), the
  `x86_64-pc-windows-msvc` target, and MSVC build tools with a Windows SDK.

## Build status: verified in this environment

The server builds here, with the .NET 8 SDK listed above. Three things are worth knowing before the first
build:

- **The `.proto` sources come from a package, not from git.** `GoogIe.Protobuf 0.1.8` ships
  `content/protos/GF2_deobfuscated.proto` and `content/table_protos/GF2_table_deobfuscated.proto`, and its
  build target copies them into `ElmoSimulator.Common.Proto/` during the build. They are absent from the
  tree because `.gitignore` excludes `**/*.proto` — by design, not a defect.
- **The NuGet feed is readable without credentials.** `https://git.ely.my.id/api/packages/RaphaeI/nuget/index.json`
  served `GoogIe.Protobuf 0.1.8` anonymously when tested here; `NuGet.Config` is sufficient as written.
- **A clean clone needs two builds.** The proto copy runs in a target that executes during the build, while
  the `Protobuf` glob is evaluated before it, so the first `dotnet build` fails with
  `CS0234: The type or namespace name 'Proto' does not exist`. The second build succeeds.

Observed on this machine (SDK 8.0.426, Windows 11, PostgreSQL 16.15): `dotnet build ElmoSimulator.sln` exited
0 with 0 errors and 78 warnings and produced all nine assemblies; a first run created the `elmosimulator`
database and applied 17 migrations. That is a record of one environment, not a guarantee for every clean
clone — `PcapDotNet 0.10.1` is .NET Framework only (`NU1701`), and `DotNetZip 1.16.0` carries a known
advisory (`NU1903`).

The patcher workspace is self-contained by comparison. With the toolchain listed above it
compiles successfully; the most recent build (`cargo build -p goon --release`) produced
`goon-patcher-0.2.0/target/release/goon.dll`.

## Security notice

**The patcher no longer bypasses certificate validation.**

Earlier versions installed two `retn` hooks that made certificate validation return
"valid" unconditionally: `UnityEngine.Networking.CertificateHandler.ValidateCertificateNative`
and `crypt32!CertVerifyCertificateChainPolicy`. **Both have been removed.** HTTPS from the
client is now validated the way the engine normally validates it — a chain built against
the Windows certificate stores, with the requested hostname checked.

That turns certificate handling into a server-side requirement:

- **The certificate must be trusted by the machine running the client.** A self-signed
  development certificate has to be installed into a trust store the client consults
  (for example `CurrentUser\Root`) before the client will connect.
- **The certificate must match the identity the client connects to.** Because the SDK
  host is rewritten to `https://127.0.0.1`, the certificate must carry
  `SAN IP:127.0.0.1` and be valid for TLS server authentication. A certificate that names
  only a DNS entry fails hostname validation with `CERT_E_CN_NO_MATCH` (0x800B010F) even
  when it is fully trusted.

If either condition is unmet the client refuses the connection. That is intentional: the
patcher no longer masks a certificate failure, so a misconfigured server now fails closed
instead of silently accepting any certificate.

Other points to be aware of:

- **The database password is a placeholder.** `ElmoSimulator/appsettings.json` and
  `ElmoSimulator.SDKServer/appsettings.json` both contain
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

**One deliberate exception, added in Phase 264:** `tools/captures/` carries nine protocol captures (18 MB) and six
extracted payloads. They are evidence, not client files — and they are the reason the repository stays private:
they contain a retail account's uid, doll records and inventory. See
[`tools/captures/README.md`](tools/captures/README.md) for provenance and
[`docs/tools/captures.md`](docs/tools/captures.md) for which claim each one proves.

`.gitignore` enforces the last point; `.reasonix/` (agent runtime state), `.idea/`,
`target/`, `bin/`, `obj/`, `*.log`, `*.bak`, `.env*` and the client binaries
`GameAssembly.dll` / `UnityPlayer.dll` are all excluded.

## Verification status

| Claim | Status |
|---|---|
| Server builds | **Verified** — `dotnet build ElmoSimulator.sln` exits 0, 0 errors (re-run 2026-10-24, 77 warnings); first run applied 17 migrations |
| Patcher builds | **Verified** — `cargo build -p goon --release` exits 0 |
| Unit tests | 61 `#[test]` functions across the workspace (15 `rvas`, 23 `util`, 20 `launcher`, 3 `modules`; counted, not executed in the latest pass). The earlier "41 passed" run predates the launcher tests |
| Hook RVAs and signatures match both client binaries | Verified statically (independent PE parser; 4/4 sites after the TLS site was removed, 6/6 before) |
| Patcher behaves correctly at runtime | **Verified in practice** — `launcher.exe` verifies target/working dir/dll, injects once, and the patched client logs in (P127 onwards) |
| In-game validation | **Performed** — see the handoff's landed table (P139–P147) for what was confirmed in game |

## Upstream README

Reproduced from `kianhadian34/Elmopserver@1226493f`, unchanged apart from the
trailing newline and one dead image: the block keeps its `fox` image reference
verbatim, but this baseline does not carry that file (`docs/fox.png`).

```markdown
# ElmoSimulator

## Server Emulator for a certain NTR game

![fox](docs/fox.png)

## Requirements
- .NET 8 SDK
- PostgreSQL
- [goon-patcher](https://github.com/raphaeIl/goon-patcher/releases)
- CN Game Client is REQUIRED

## Installation Tutorial
1. Clone the repo.
2. Set `ConnectionStrings:Postgres` in `ElmoSimulator/appsettings.json` (skip this step if your postgres password is "password")
3. `build`

## Running

1. Start the Server
2. Download the latest [goon-patcher](https://github.com/raphaeIl/goon-patcher) (`goon.dll` + `launcher.exe`) and place them in the game folder (`GF2Exilium\GF2 Game\`)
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
