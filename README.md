# ElmoSimulator — Girls' Frontline 2: Exilium private server (GFL2 / GF2)

**ElmoSimulator is an offline private server for Girls' Frontline 2: Exilium (GFL2 / GF2)** — a self-hosted GFL2
private server that runs on your own Windows PC against your own game client. One self-contained installer sets up
the game server, a private PostgreSQL, the game tables and the client patcher, then launches the game: login, lobby,
refitting room, gacha, combat — no connection to the official servers.

**Download:** [latest release](https://github.com/kianhadian34/Elmo-Private-Server/releases/latest) — one zip,
one `ElmoSimulator.exe`, no dependencies to install.

> **Status:** login, lobby, refitting room, gacha, combat and the installer are all live on table set `1229935`.
> What works, what is open and how to restart it: [`docs/README.md`](docs/README.md).

## Download and install

1. Download `ElmoSimulator-<version>.zip` from [Releases](https://github.com/kianhadian34/Elmo-Private-Server/releases)
   and extract it anywhere.
2. Run **`ElmoSimulator.exe`**.
3. Pick the game folder — the one holding `GF2_Exilium.exe` (`…\EXILIUM`, `…\GF2Exilium`, or a copy).
4. Accept the Windows Defender exclusion when asked (unsigned `launcher.exe`; without it Defender eats the file).
5. **Prerequisites → Install → Play.**

Supported clients:

| Client | Build | Status |
|---|---|---|
| Darkwinter standalone (Global) | 3.0.5400 | fully supported |
| HaoPlay / Steam (Global) | 3.0.5388 | supported |

Nothing else to install:

- **.NET** — not needed. The wizard and the server carry their own runtime.
- **PostgreSQL** — bundled. If the machine has none, a private copy is unpacked and started with the server; no
  service, no administrator rights. If one exists, the wizard finds it and connects.
- **Tables** — unpacked from the package on install (no download).

The panel that opens is the launcher from then on: **Start server**, **Launch game**, Reset starter account, Open log,
and **Open game** shortcuts. Installing a newer build over it is the update path — the wizard repairs the certificate,
the database connection and the patched files.

## FAQ

**Is there a GFL2 private server?** Yes — this one. It is an emulation of the Girls' Frontline 2: Exilium game
server that you host yourself, so the gacha, the refitting room and combat work offline.

**Does it need the official servers?** No. The server replaces them locally; the client connects to `127.0.0.1`.

**Which game version is needed?** The Global client — Darkwinter standalone 3.0.5400, or HaoPlay / Steam 3.0.5388.
The installer recognises the build from `GameAssembly.dll` and derives the version pins from your client.

**Is it free?** Yes — the server and installer are free and open source in this repository.

**Why does Defender flag `launcher.exe`?** It is an unsigned injector (`goon.dll`) that patches the client in memory;
the heuristic flags it. The installer offers to add an exclusion.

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

## Credits

This project is a fork of **[NTRSimulator](https://github.com/raphaeIl/NTRSimulator)** by
**[raphaeIl](https://github.com/raphaeIl)**. It exists because of their work — the protocol framing, the table format,
the SDK endpoints and the patcher approach all started there, and this repository builds on that foundation. Thank
you, raphaeIl. (The upstream project in turn credits rafi1212122 and wazuin.)
