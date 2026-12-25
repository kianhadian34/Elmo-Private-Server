# Release handoff — ElmoSimulator 0.1.24 (2026-12-25)

Everything a fresh session needs to ship, rebuild, install or debug the packaged release. The reasoning behind each
decision is in the audit, **Phases 522–539** of [`audit/06-phases-241-332.md`](audit/06-phases-241-332.md).

**0.1.24 adds P561:** a duplicate pull no longer un-owns the doll — the reply re-sends `SC_NewGun` for every doll a conversion drop converted (Asteria/Vepley showed in Doll(s) Not Obtained with 270/30 and Unlock after duplicate pulls). **0.1.23 adds P560:** the panel re-reads `setup-state.json` while open (it kept showing a stale "no folder remembered") and Start server immediately shows "Server starting…" while the work runs off the UI thread. **0.1.22 adds P559:** panel layout rebuilt — fact card grid, inline Extend banners, equal primary buttons, 500 px window. **0.1.21 adds P556-P558:** region comes from the game's `SelectedServerName` (`intl` for HaoPlay, not the launcher's download region `asia`); StaticConfig defaults moved from CN 4.0.5136 to Global 3.0.5400; `--dump-costumes`/`--grant-costumes` moved before the port guard. **0.1.20 added P555:** the costume grant runs on every login instead of only while `owned < CostumeData.Count` — that guard was true once, so dolls added later (Asteria `1080`, Cecilia `1082`) never had their outfit ids granted and their skins rendered as priced, locked cards. `--grant-costumes` and `--dump-costumes` expose the same path headlessly. **0.1.19 added P553-P554:** the clock is pinned to **2027-02-01 12:00 UTC**, four days past Cecilia `1082`'s own visibility gate (P243 measured it at 2027-01-28), and the server logs its clock before anything can fail — the pin was previously 2026-12-15, i.e. 44 days *before* her gate, which is why she was absent from the refitting room. A bare server run can no longer replace `Resources\Tables` (the fallback was a hardcoded `1152911`), and `build-release.ps1 -Tables` refuses to build a release whose table directory disagrees with the expected set — 0.1.19's first build shipped 31 MB of tables instead of 218 MB. **0.1.18 added P552:** a configured second rate-up is no longer overruled by the table — when `ELMO_SECOND_UP` names a doll the banner's own pool lost (Cecilia `1082` on `257001` after the 1229935 rebuild), she is appended to the elite pool with one warning instead of the drop silently becoming impossible. **0.1.17 added P549-P551:** one server state in the panel (no "listening on 7001" over a red "no server process running"), the client's table set shown against the release's, Stop working on a console-started server; a **second server can no longer start** (`EnsureTables()` ran before the bind and rewrote tables under a live session, killing the client); and the banner windows are extended by the installer, a panel button and `ELMO_GACHA_TABLE`, so the rail no longer reverts on every client update. **0.1.14 added P548:** the game-folder page names the table set the client actually holds and warns in amber when it lags the release (`Tables: 1212770     this release ships 1229935 …`), and the install log records the same — a copied client with the supported binaries but eight-day-old content used to pass as "fully supported" and then quietly trigger a 705 MB download at first start. **0.1.13 adds P547:** the panel row is a real layout (primary row, a rule and a `MAINTENANCE` label, three equal columns for the tools) instead of a wrap with clipped buttons, and **Launch game waits for the server to listen** (up to 150 s) instead of starting the client into a server that is still migrating — which is what made "the client disappear". **0.1.12 added P546:** the panel reports how long a start took (`server: running — up 12.3s after Start server`), measured here at 0.40 s for PostgreSQL and 4.1 s for the server. **0.1.11 added P545:** the version pins are read from the client and its launcher `config.ini` instead of two per-publisher branches — HaoPlay finally gets its own resource bucket (`29764`, not Darkwinter's `29578`) and a client update no longer needs a rebuild. **0.1.10 added P544:** the installer no longer hands its working directory to PostgreSQL (an extracted folder could not be deleted while the database ran), the panel stops the server and the database when it closes, "Stop server" can no longer kill the panel, the uninstaller deletes its own folder, and a repair stops a live server first. **0.1.9 added P543:** the client moved to table set `1229935` and the server follows — new banners (Soppo, Asteria, Lainie + three weapon banners), `ELMO_STC_VERSION 1229935`, the clock pin moved to 2026-12-15, and the gacha overlay regenerated from the staged table (Cecilia kept on 257001; Asteria retired from the custom edit). **0.1.8 added P541:** the deployment screen opens with an empty field — `SC_StageUsableGuns.lineup`/`sequence` and the `Default` formation carry no dolls, so the player picks whom to deploy instead of withdrawing a pre-placed squad. **0.1.7 added P540:** `StageBattle.battle_level` was the constant `6`, so target practice spawned its dummy at level 6; it now carries the stage's own `StageData.recommanded_playerlevel` (27108 → 58, the tier family 23…58). **0.1.6 is the release that made an installed build behave like this checkout.** P539: the gacha read its banner
schedule from an absolute `F:\` client path, so a machine that is not the dev box had rate-ups on the four hardcoded
banners and none of the rest — and the table the release ships was only 104/228 readable because its header index is
short. P537/P538: the wizard no longer demands a .NET runtime the self-contained build does not use, prints a green
"Installation complete. Press Next to finish.", writes a desktop shortcut that points at the panel, and
`DisplayVersion` follows the build. Gameplay from 0.1.5 (P532 fortification, P533 key gate, P534 auto-lock) is unchanged.

## 1. Where it stands

| | |
|---|---|
| install | **verified end to end at 0.1.5 from an empty machine** (Phase 536), and **0.1.6 installed and played by the operator** (Phase 539) — banners resolve their rate-up dolls in game on the fresh install |
| artifact | `dist\ElmoSimulator-0.1.24\` (539 MB) and `dist\ElmoSimulator-0.1.24.zip` (**387,065,652 B**, 382 entries, `testzip` clean, `ElmoSimulator-0.1.24/` prefix) |
| exe | `ElmoSimulator.exe`, 162,474,615 B single self-contained WPF file, `sha256 99b1e4bd…`; `Server\ElmoSimulator.GameServer.dll` carries P561 (SC_NewGun for converted dolls); the self-signed certificate prompt + Defender exclusion are the only user prompts |
| patcher payload | `goon.dll` (`sha256 8f6825f8…`) + `launcher.exe` (`sha256 82b307e0…`, unchanged since 0.1.4) |
| dependency payload | `payload\PostgreSQL\postgresql-16.15-server-only.zip` (42 MB, pruned), `payload\Tables\tables-1229935.zip` (218 MB), `payload\sql\starter-account.sql` (+ `seed-stage-records.sql`) |
| shipped config | `Server\appsettings.json` connection string and both thumbprints **blank** — that blank *is* the "not installed" signal. Verified by reading it back **from inside the zip** |
| not shipped | `run-server.cmd` and `Data\mod-lock-plans.json` are install-owned; 0.1.4's zip carried a `run-server.cmd` because it captured an installed tree |
| shipped server table | `Server\Resources\Tables\us\GachaData.bytes` is the copy `GachaBannerTable` reads — **never** an absolute client path (P539) |

## 2. Build and run

```
scripts\build-release.ps1 -Version 0.1.18     # or a new version; never build over a running install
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
rows from `artifacts\GachaData.koleda-asteria-welrod-cecilia.bytes`, blanks install-owned config, copies
`payload\sql`, and writes the README. Headless switches: `--check`, `--resolve`, `--prereq`, `--install-postgres`,
`--prune-postgres`, `--register-uninstall`, `--uninstall`, `--uninstall-postgres`, `--reset-starter`, `--page`.

## 3. Architecture in one screen

| piece | what it is |
|---|---|
| `ElmoSimulator.exe` | WPF app: `MainWindow` (wizard) and `PanelWindow` (panel) over `ElmoSimulator.Shared` (`InstallerService`, `PostgresPortable`, `Theme`, `Headless`) |
| `Server\` | self-contained ASP.NET server; tables come from `Resources\Tables`, unpacked by `EnsureTables` at install and before every start |
| `payload\` | patcher pair, pruned PostgreSQL, table archive, starter SQL |
| database | private PostgreSQL 16.15 under `%LOCALAPPDATA%\ElmoSimulator\postgres`, trust auth on 127.0.0.1, port = first free of 5432–5435, remembered in `setup-state.json` |
| account | created by the SDK server on first sign-in; `AccountService.CreateAccount` applies the starter snapshot for uid 1 (campaign progress, 25 items, 698 stage records) so the tutorial does not replay |
| clock | `ELMO_SERVER_TIME=1799051400` (2027-01-04 08:30 UTC) written into the generated `run-server.cmd` — the banner calendar is pinned, not the host clock |

## 4. Open items

| item | state |
|---|---|
| `DisplayVersion` was hardcoded `0.1.0` | **fixed (P537, shipped in 0.1.6)** — `InstallerService.ReleaseVersion` reads the assembly's informational version and `build-release.ps1` passes `-p:Version=$Version`; Apps & Features shows `0.1.6` |
| **the wizard demanded .NET on a machine that needs none** | **fixed (P537)** — the Prerequisites page no longer checks for a machine-wide .NET (server and setup are self-contained) and the generated README says "nothing to install". Cosmetic in 0.1.5: it never gated **Next** |
| Microsoft false-positive submission | pending; submit `82b307e0…` (launcher) as incorrectly detected |
| code signing | **declined** (Phase 529); the installer's Defender exclusion is the supported path |
| 50/50 guarantee (`GachaProgress.SsrUp`) | instrumented in Phase 522 §4; the `Gacha pick:` lines stay in the log until a second occurrence is captured |
| Steam 3.0.5388 login | builds and installs; never played end to end |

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

**Last exercised 2026-11-30 for the 0.1.5 install pass (P536)** — it produced a machine the wizard could not distinguish
from a fresh one, and the pass succeeded. Two refinements from doing it:

- **Dump the database first.** `pg_dump -Fc` while the cluster still runs; the account survives the wipe as
  `artifacts/backups/elmosimulator-pre-cleanup-<date>.dump` and can be restored into the new install if wanted.
- **Do not delete the dev certificate.** `2AA9B1C6…` (`CN=127.0.0.1`) is what `ElmoSimulator/appsettings.json` names for
  `scripts\run-server-global-3.0.cmd`; it is not install state and the installer creates its own
  (`CN=ElmoSimulator Localhost`). Removing it breaks the dev server, not the install.
