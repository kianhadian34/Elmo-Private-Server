# Release handoff — ElmoSimulator 0.1.24 (2026-12-25)

Everything a fresh session needs to ship, rebuild, install or debug the packaged release. The reasoning behind each
decision is in the audit, **Phases 522–561** of [`audit/06-phases-241-332.md`](audit/06-phases-241-332.md).

## Release history

| Version | Phase | Change |
|---|---|---|
| 0.1.24 | P561 | duplicate pull no longer un-owns the doll — reply re-sends `SC_NewGun` for converted dolls |
| 0.1.23 | P560 | panel re-reads `setup-state.json` while open; Start server shows "Server starting…" |
| 0.1.22 | P559 | panel layout rebuilt (fact card, inline Extend banners, equal buttons) |
| 0.1.21 | P556–P558 | region from `SelectedServerName`; StaticConfig defaults Global 3.0.5400; probes before the port guard |
| 0.1.20 | P555 | costume grant runs every login (Asteria/Vepley skins) |
| 0.1.19 | P553–P554 | clock pinned 2027-02-01; tables never replaced by a bare run; `-Tables` build guard |
| 0.1.18 | P552 | second rate-up appended when the banner pool lost her |
| 0.1.17 | P549–P551 | one panel state; Stop by port; no second server; banner windows extended at install |
| 0.1.14 | P548 | installer warns when the client table set lags the release |
| 0.1.13 | P547 | panel layout; Launch game waits for the server to listen |
| 0.1.12 | P546 | panel reports start time |
| 0.1.11 | P545 | version pins read from the client and its `config.ini` |
| 0.1.10 | P544 | installer/PG cleanup fixes; uninstaller deletes its folder |
| 0.1.9 | P543 | table set 1229935, banners, clock pin |
| 0.1.8 | P541 | deployment screen opens empty |
| 0.1.7 | P540 | `StageBattle.battle_level` from the stage row |
| 0.1.6 | P537–P539 | wizard polish; gacha path fixed; 228/228 rows parsed |

## 1. Where it stands

| | |
|---|---|
| install | **verified end to end at 0.1.5 from an empty machine** (Phase 536), **0.1.6 installed and played by the operator** (Phase 539); **0.1.21→0.1.24 clean-installed over the HaoPlay 3.0.5388 client after the Phase 557 cleanup** — operator confirmed the P561 duplicate fix works in game |
| artifact | `dist\ElmoSimulator-0.1.24\` (539 MB) and `dist\ElmoSimulator-0.1.24.zip` (**387,065,652 B**, 382 entries, `testzip` clean, `ElmoSimulator-0.1.24/` prefix) |
| exe | `ElmoSimulator.exe`, 162,479,735 B single self-contained WPF file, `sha256 99b1e4bd…`; `Server\ElmoSimulator.GameServer.dll` carries P561 (SC_NewGun for converted dolls); the self-signed certificate prompt + Defender exclusion are the only user prompts |
| patcher payload | `goon.dll` (`sha256 8f6825f8…`) + `launcher.exe` (`sha256 82b307e0…`, unchanged since 0.1.4) |
| dependency payload | `payload\PostgreSQL\postgresql-16.15-server-only.zip` (42 MB, pruned), `payload\Tables\tables-1229935.zip` (218 MB), `payload\sql\starter-account.sql` (+ `seed-stage-records.sql`) |
| shipped config | `Server\appsettings.json` connection string and both thumbprints **blank** — that blank *is* the "not installed" signal. Verified by reading it back **from inside the zip** |
| not shipped | `run-server.cmd` and `Data\mod-lock-plans.json` are install-owned; 0.1.4's zip carried a `run-server.cmd` because it captured an installed tree |
| shipped server table | `Server\Resources\Tables\us\GachaData.bytes` is the fallback; `run-server.cmd` sets `ELMO_GACHA_TABLE` to the client's own region table (`SelectedServerName`, e.g. `intl\GachaData.bytes` — P551/P556) so both sides read the same windows |

## 2. Build and run

```
scripts\build-release.ps1 -Version 0.1.24 -Tables 1229935   # or a new version; never build over a running install
dist\ElmoSimulator-0.1.24\ElmoSimulator.exe   # wizard when not installed, panel afterwards, --setup forces the wizard
Server\run-server.cmd                          # from the panel's Start server; log at Server\logs\server.log
```

The script builds the folder, not the archive. Zip it **after** the build and before anyone installs from it, with the
base directory included so the layout matches 0.1.4:

```powershell
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory("dist\ElmoSimulator-0.1.24",
    "dist\ElmoSimulator-0.1.24.zip", [System.IO.Compression.CompressionLevel]::Optimal, $true)
```

The build script publishes the server and the app, prunes the PostgreSQL archive, zips the tables, overlays the gacha
rows from `artifacts\GachaData.1229935-cecilia.bytes`, blanks install-owned config, copies
`payload\sql`, and writes the README. Headless switches: `--check`, `--resolve`, `--prereq`, `--install-postgres`,
`--prune-postgres`, `--register-uninstall`, `--uninstall`, `--uninstall-postgres`, `--reset-starter`, `--page`,
`--patch-gacha`, `--banners`, `--write-script`, `--dump-costumes`, `--grant-costumes`.

## 3. Architecture in one screen

| piece | what it is |
|---|---|
| `ElmoSimulator.exe` | WPF app: `MainWindow` (wizard) and `PanelWindow` (panel) over `ElmoSimulator.Shared` (`InstallerService`, `PostgresPortable`, `Theme`, `Headless`) |
| `Server\` | self-contained ASP.NET server; tables come from `Resources\Tables`, unpacked by `EnsureTables` at install and before every start |
| `payload\` | patcher pair, pruned PostgreSQL, table archive, starter SQL |
| database | private PostgreSQL 16.15 under `%LOCALAPPDATA%\ElmoSimulator\postgres`, trust auth on 127.0.0.1, port = first free of 5432–5435, remembered in `setup-state.json` |
| account | created by the SDK server on first sign-in; `AccountService.CreateAccount` applies the starter snapshot for uid 1 (campaign progress, 25 items, 698 stage records) so the tutorial does not replay |
| clock | `ELMO_SERVER_TIME=1801483200` (2027-02-01 12:00 UTC) written into the generated `run-server.cmd` — the banner calendar and doll release gates are pinned, not the host clock; the server logs it at boot |

## 4. Open items

| item | state |
|---|---|
| `DisplayVersion` was hardcoded `0.1.0` | **fixed (P537, shipped in 0.1.6)** — `InstallerService.ReleaseVersion` reads the assembly's informational version and `build-release.ps1` passes `-p:Version=$Version`; Apps & Features shows `0.1.6` |
| **the wizard demanded .NET on a machine that needs none** | **fixed (P537)** — the Prerequisites page no longer checks for a machine-wide .NET (server and setup are self-contained) and the generated README says "nothing to install". Cosmetic in 0.1.5: it never gated **Next** |
| Microsoft false-positive submission | pending; submit `82b307e0…` (launcher) as incorrectly detected |
| code signing | **declined** (Phase 529); the installer's Defender exclusion is the supported path |
| 50/50 guarantee (`GachaProgress.SsrUp`) | instrumented in Phase 522 §4; the `Gacha pick:` lines stay in the log until a second occurrence is captured |
| HaoPlay 3.0.5388 (launcher) | recognised (`0x05525000` → `haoplay-3.0.5388`), pins from `config.ini` (bucket `30356`, region `intl` from `SelectedServerName`), installed and played by the operator (0.1.21–0.1.24) |
| Steam 3.0.5388 login | builds and installs; never played end to end. No `steam://` launch handling — the panel launches our `launcher.exe`; the launcher's watch mode covers a Steam relaunch |
| `NEP2.dll` (NetEase Protect) | present in the HaoPlay client (`GF2_Exilium.exe` references it) — injection past it worked in the operator's session; untested on a cold NEP2 state |
| 8th+ duplicate copy | retail converts it to Redundant Pieces (`tran_items {47:18}`); this server keeps granting 30 archives — unmodelled |
| uninstaller can hang | seen once (first `--uninstall --yes` blocked >300 s after removing PostgreSQL and the My-store cert; a second run completed in 5 s) — cause not pinned |

## 5. Traps that already cost time — do not re-learn them

- **Defender flags `launcher.exe`** as `Trojan:Win32/Bearfoos.A!ml` (unsigned injector). It quarantines the file from the
  game folder, the payload *and* the build's `target\release`. Exclusions needed for all three; the installer offers the
  first two, the build machine needs its own. `Get-MpThreatDetection` before blaming a missing binary.
- **WPF cannot decode the multi-size `.ico`** Pillow writes — `FileFormatException` in the window constructor kills the
  app before any UI exists. The window uses `Assets/app-256.png`; the `.ico` is only the exe's shell resource.
- **`std::fs::canonicalize` returns `\\?\F:\…`.** Passing that to `CreateProcessA` makes the client fail with
  `IOException: Error 123`. Validate canonical, hand the child the plain path.
- **EF's `ExecuteSqlRaw` is a format string.** Seed SQL containing `{` throws `FormatException`; run scripts through a
  `DbCommand`.
- **The client's table copy is length-sensitive; the server's is not.** Patch client tables in place, same byte count.
- **Never zip a release folder a running install is writing to** — the zip captures installed state (and fails on a
  locked `server.log`). Reset the tree, zip, then read the config back **from inside the zip**.
- **PowerShell quirks:** it does not wait for GUI-subsystem exes (`Start-Process -Wait` with one pre-quoted argument
  string), a BOM-less `.ps1` is read as ANSI (an em dash becomes a string delimiter), `-NoExit` keeps an elevated window
  open, and `X509Store.Remove` on `Root` can block — use `certutil -user -delstore`.
- **A dev watchdog or a second launcher defeats any single-instance guard.** Account for every process that can start the
  client, not just the product's own.

## 6. Cleaning up for another install pass

`%LOCALAPPDATA%\ElmoSimulator` (private cluster + state), both `CurrentUser` certificate stores, the desktop shortcut,
the `HKCU\…\Uninstall\ElmoSimulator` key, and `goon.dll`/`launcher.exe`/`.bak-*` in the game folder. Kill the PostgreSQL
cluster **before** deleting its directory, filter processes by path (Steam's client is also `GF2_Exilium.exe`), and
remember that the game's own `LocalCache\Data\Table\us\GachaData.bytes` carries a same-length patch that must survive.

**Last exercised 2026-12-25 for the 0.1.21/0.1.23/0.1.24 clean passes** — it produced a machine the wizard could not distinguish
from a fresh one, and the pass succeeded. Two refinements from doing it:

- **Dump the database first.** `pg_dump -Fc` while the cluster still runs; the account survives the wipe as
  `artifacts/backups/elmosimulator-pre-cleanup-<date>.dump` and can be restored into the new install if wanted.
- **Do not delete the dev certificate.** `2AA9B1C6…` (`CN=127.0.0.1`) is what `ElmoSimulator/appsettings.json` names for
  `scripts\run-server-global-3.0.cmd`; it is not install state and the installer creates its own
  (`CN=ElmoSimulator Localhost`). Removing it breaks the dev server, not the install.
