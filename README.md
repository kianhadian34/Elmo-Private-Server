# ELMO-Simulator

This project is a fork of **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** by
**[raphaeIl](https://github.com/raphaeIl)**. It exists because of their work — the protocol framing, the table format,
the SDK endpoints and the patcher approach all started there, and this repository builds on that foundation. Thank
you, raphaeIl. (The upstream project in turn credits rafi1212122 and wazuin.)

ELMO-Simulator is a private server for **Girls' Frontline 2: Exilium** (Global client `2.0.3936.0.14631`), with
`goon-patcher` — a Rust DLL that identifies the loaded client build, verifies every hook site, and redirects the
client's SDK traffic to a server on localhost.

> **Status:** built and running against the Global client — login, lobby, refitting room, gacha, combat and the
> packaged installer all live, on table set `1229935`. What works, what is open and how to restart it:
> [`docs/README.md`](docs/README.md).

## Quick start

Requirements: **.NET 8 SDK**, **PostgreSQL 16**, and Rust **≥ 1.80** only if you rebuild the patcher.

```powershell
dotnet build ElmoSimulator.sln        # a clean clone needs two runs: the .proto files are copied in by the first
scripts\run-server-global-3.0.cmd     # game server :7001, SDK :443/:80 — creates the database on first run
scripts\launch-client.cmd             # patches and starts the client
```

The connection string defaults to `postgres` / `password` on `localhost:5432`. A packaged build — wizard, bundled
PostgreSQL, tables, patcher — comes from `scripts\build-release.ps1 -Version <x.y.z>`.

## Layout

| Path | Purpose |
|---|---|
| `ElmoSimulator/` | host bootstrap and `appsettings.json` |
| `ElmoSimulator.SDKServer/` | Kestrel HTTPS SDK endpoints (`:443`) |
| `ElmoSimulator.GameServer/` | game protocol handlers (`:7001`) |
| `ElmoSimulator.Database/` | EF Core model and migrations |
| `ElmoSimulator.Common*/` | protocol, message ids, table and proto support |
| `goon-patcher-0.2.0/` | Rust hook patcher (`goon.dll` + `launcher.exe`) |
| `tools/` | capture, table and client inspection tooling |
| `docs/` | everything else — start at [`docs/README.md`](docs/README.md) |

## Before you run it anywhere but localhost

- **The certificate must be trusted by the client's machine.** The patcher no longer bypasses certificate validation,
  so it must be a self-signed certificate with `SAN IP:127.0.0.1`, installed in `CurrentUser\Root`; otherwise the
  client fails closed.
- **The database password is the placeholder `password`** and Kestrel binds `0.0.0.0:443`. Change both before the
  server is exposed.
- **No client binaries or credentials are in this repository.** The one deliberate exception is `tools/captures/` —
  protocol captures kept as evidence, which is also why the repository stays private.

## Documentation

| If you want to… | Read |
|---|---|
| find any document | [`docs/README.md`](docs/README.md) |
| ship or install a release | [`docs/handoff-release.md`](docs/handoff-release.md) |
| work on combat | [`docs/handoff-combat-and-deployment.md`](docs/handoff-combat-and-deployment.md) |
| work on the refitting room | [`docs/refitting-room.md`](docs/refitting-room.md) |
| see how a claim was proven | [`docs/audit/README.md`](docs/audit/README.md) |
