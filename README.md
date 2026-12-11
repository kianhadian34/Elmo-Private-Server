# ELMO-Simulator

This project is a fork of **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** by
**[raphaeIl](https://github.com/raphaeIl)**. It exists because of their work — the protocol framing, the table format,
the SDK endpoints and the patcher approach all started there, and this repository builds on that foundation. Thank
you, raphaeIl. (The upstream project in turn credits rafi1212122 and wazuin.)

ELMO-Simulator is a private server for **Girls' Frontline 2: Exilium** (Global client), shipped as a self-contained
installer: one `ElmoSimulator.exe` that sets up the server, a private PostgreSQL, the game tables and the patcher in
the client folder — then launches the game.

> **Status:** login, lobby, refitting room, gacha, combat and the installer are all live on table set `1229935`.
> What works, what is open and how to restart it: [`docs/README.md`](docs/README.md).

## Install and play

1. Download `ElmoSimulator-<version>.zip` from Releases and extract it.
2. Run **`ElmoSimulator.exe`**.
3. Pick the game folder — the one holding `GF2_Exilium.exe` (`…\EXILIUM`, `…\GF2Exilium`, or a copy).
4. Accept the Windows Defender exclusion when asked (unsigned `launcher.exe`; without it Defender eats the file).
5. **Prerequisites → Install → Play.**

Nothing else to install:

- **.NET** — not needed. The wizard and the server carry their own runtime.
- **PostgreSQL** — bundled. If the machine has none, a private copy is unpacked and started with the server; no
  service, no administrator rights. If one exists, the wizard finds it and connects.
- **Tables** — unpacked from the package on install (no download).

The panel that opens is the launcher from then on: **Start server**, **Launch game**, Reset starter account, Open log,
and **Open game** shortcuts. Installing a newer build over it is the update path — the wizard repairs the certificate,
the database connection and the patched files.

## Layout

| Path | Purpose |
|---|---|
| `ElmoSimulator/` | host bootstrap, shared startup and `appsettings.json` |
| `ElmoSimulator.SDKServer/` | Kestrel HTTPS SDK endpoints (`:443`) |
| `ElmoSimulator.GameServer/` | game protocol handlers (`:7001`) |
| `ElmoSimulator.Database/` | EF Core model and migrations |
| `ElmoSimulator.Common*/` | protocol, message ids, table and proto support |
| `goon-patcher-0.2.0/` | Rust hook patcher (`goon.dll` + `launcher.exe`) |
| `tools/` | capture, table and client inspection tooling |
| `docs/` | everything else — start at [`docs/README.md`](docs/README.md) |

## Building from source

Only needed to work on the server: **.NET 8 SDK**, **PostgreSQL 16**, and Rust **≥ 1.80** for the patcher.

```powershell
dotnet build ElmoSimulator.sln        # a clean clone needs two runs: the .proto files are copied in by the first
scripts\run-server-global-3.0.cmd     # game server :7001, SDK :443/:80 — creates the database on first run
scripts\launch-client.cmd             # patches and starts the client
```

The shipped installer is produced by `scripts\build-release.ps1 -Version <x.y.z>`.

## Documentation

| If you want to… | Read |
|---|---|
| find any document | [`docs/README.md`](docs/README.md) |
| ship or install a release | [`docs/handoff-release.md`](docs/handoff-release.md) |
| work on combat | [`docs/handoff-combat-and-deployment.md`](docs/handoff-combat-and-deployment.md) |
| work on the refitting room | [`docs/refitting-room.md`](docs/refitting-room.md) |
| see how a claim was proven | [`docs/audit/README.md`](docs/audit/README.md) |
