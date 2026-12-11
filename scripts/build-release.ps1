<#
.SYNOPSIS
    Build the ElmoSimulator release folder.

.DESCRIPTION
    Publishes the server and the setup app, drops the patcher pair into the payload, and writes the
    README. The result is what a user downloads: one folder, one exe, a wizard.

    Layout produced:
        <Output>\
            ElmoSimulator.Setup.exe      the wizard / launcher
            Server\                      published ElmoSimulator (framework-dependent)
            payload\Patcher\             goon.dll + launcher.exe
            payload\PostgreSQL\          portable PostgreSQL zip (used when the machine has none)
            README.md                    install + requirements

.PARAMETER Version
    Folder suffix, default 0.1.0.

.PARAMETER PatcherDir
    Directory holding the built goon.dll and launcher.exe (release build).
#>
param(
    [string]$Version = "0.1.0",
    [string]$Output = "",
    [string]$PatcherDir = "",
    # The table set this release is built for. P554: a bare dev-server run used to replace Resources\Tables with
    # an ancient set, and the build happily zipped it  -  a 200 MB release with 31 MB of tables. Refuse that.
    [string]$Tables = "1229935"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Output)) { $Output = Join-Path $repo "dist\ElmoSimulator-$Version" }
if ([string]::IsNullOrWhiteSpace($PatcherDir)) {
    $candidates = @(
        (Join-Path $repo "goon-patcher-0.2.0\target\release"),
        (Join-Path $repo "goon-patcher-0.2.0\target-alt\release")
    )
    $PatcherDir = $candidates | Where-Object { Test-Path (Join-Path $_ "goon.dll") } | Select-Object -First 1
}

if (-not $PatcherDir) { throw "no built goon.dll found; run: cargo build --release in goon-patcher-0.2.0" }

Write-Host "release  : $Output"
Write-Host "patcher  : $PatcherDir"

if (Test-Path $Output) {
    try { Remove-Item $Output -Recurse -Force }
    catch {
        Write-Host "release : folder is open somewhere else, clearing its contents instead"
        Get-ChildItem $Output -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
}
New-Item -ItemType Directory -Path $Output -Force | Out-Null

# 1. Server (self-contained: the .NET runtime travels in the folder, so the target machine needs no .NET).
dotnet publish (Join-Path $repo "ElmoSimulator\ElmoSimulator.csproj") -c Release -o (Join-Path $Output "Server") -r win-x64 --self-contained true -p:RestoreIgnoreFailedSources=true -p:DebugType=None -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "server publish failed" }

# 2. Setup app at the release root. `-p:Version` is what Apps & Features shows: InstallerService.RegisterUninstall
#    takes InstallerService.ReleaseVersion, which reads the assembly's informational version.
dotnet publish (Join-Path $repo "ElmoSimulator.Setup\ElmoSimulator.Setup.csproj") -c Release -o $Output -r win-x64 --self-contained true -p:RestoreIgnoreFailedSources=true -p:DebugType=None -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "setup publish failed" }

if ($LASTEXITCODE -ne 0) { throw "client publish failed" }

if ($LASTEXITCODE -ne 0) { throw "launcher publish failed" }

# 2b. Game tables. The server refuses to start without Resources\Tables - it would otherwise fetch a
#     204 MB archive from the CDN on first launch, which is exactly the wait the release must not have.
# The banner rows live in us\GachaData.bytes. This artifact is the 1229935 table with ONE edit: Cecilia
# 1082 added beside Welrod 1063 on banner 257001 (P543). Asteria now has her own banner (255001), so the old
# Koleda-on-246001 edit is retired. Overlaying it keeps the release reproducible without the Python tool.
$gachaArtifact = Join-Path $repo "artifacts\GachaData.1229935-cecilia.bytes"
if (Test-Path $gachaArtifact) {
    $gachaTarget = Join-Path $repo "ElmoSimulator\bin\Debug\net8.0\Resources\Tables\us\GachaData.bytes"
    if (Test-Path $gachaTarget) {
        Copy-Item $gachaArtifact $gachaTarget -Force
        Write-Host "gacha    : banner rate-ups overlaid from artifacts"
    }
}

$tablesSource = Join-Path $repo "ElmoSimulator/bin/Debug/net8.0/Resources/Tables"
if (-not (Test-Path (Join-Path $tablesSource "version.txt"))) {
    throw "tables missing at $tablesSource - start the dev server once so it downloads them, then rebuild"
}
$tableVersion = (Get-Content (Join-Path $tablesSource "version.txt")).Trim()
if ($tableVersion -ne $Tables) {
    throw ("tables on disk are {0}, expected {1}  -  refusing to build a release with the wrong table set. " +
           "Restore with: run the dev server once with ELMO_STC_VERSION={1} (it downloads them), or pass -Tables {0} " +
           "if this set is intentional.") -f $tableVersion, $Tables
}

$tablesPayload = Join-Path $Output "payload\Tables"
New-Item -ItemType Directory -Path $tablesPayload -Force | Out-Null
$tablesZip = Join-Path $tablesPayload "tables-$tableVersion.zip"
Write-Host "tables   : zipping $tableVersion (one-off, a few minutes)"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($tablesSource, $tablesZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$tablesMb = [int]((Get-Item $tablesZip).Length / 1MB)
Write-Host "tables   : payload\Tables	ables-$tableVersion.zip ($tablesMb MB, unpacked at install)"

# 2c. Strip everything the install owns. The repository's appsettings.json carries the developer's
#     connection string (and publish copies it) - a release must never ship that, and an empty
#     connection string is also what tells the wizard "not installed yet".
$settings = Join-Path $Output "Server\appsettings.json"
$json = Get-Content $settings -Raw | ConvertFrom-Json
if ($json.ConnectionStrings) { $json.ConnectionStrings.Postgres = "" }
if ($json.Tls) { $json.Tls.Thumbprint = "" }
if ($json.Kestrel -and $json.Kestrel.Certificates -and $json.Kestrel.Certificates.Default) {
    $json.Kestrel.Certificates.Default.Thumbprint = ""
}
$text = $json | ConvertTo-Json -Depth 20
[System.IO.File]::WriteAllText($settings, $text, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "settings : connection string and thumbprints blanked"

# 3. Patcher payload.
$payload = Join-Path $Output "payload\Patcher"
New-Item -ItemType Directory -Path $payload -Force | Out-Null
Copy-Item (Join-Path $PatcherDir "goon.dll") $payload
Copy-Item (Join-Path $PatcherDir "launcher.exe") $payload

# 4. Bundled PostgreSQL (official portable binaries, ~317 MB). Cached beside the release folder so a
#    rebuild does not download it again; the setup unpacks it when the machine has no PostgreSQL,
#    which is why the end user never waits on a download.
$pgZipName = "postgresql-16.15-1-windows-x64-binaries.zip"
$pgPrunedName = "postgresql-16.15-server-only.zip"
$pgCacheDir = Join-Path (Split-Path $Output -Parent) "_cache"
$pgCache = Join-Path $pgCacheDir $pgZipName
if (-not (Test-Path $pgCache)) {
    New-Item -ItemType Directory -Path $pgCacheDir -Force | Out-Null
    Write-Host "fetching : $pgZipName (~317 MB, once - cached in $pgCacheDir)"
    $ProgressPreference = "SilentlyContinue"
    $pgUrl = "https://get.enterprisedb.com/postgresql/$pgZipName"
    if (Get-Command curl.exe -ErrorAction SilentlyContinue) {
        & curl.exe -sS -L --retry 2 -o $pgCache $pgUrl
        if ($LASTEXITCODE -ne 0) { throw "curl could not download $pgZipName" }
    } else {
        Invoke-WebRequest -Uri $pgUrl -OutFile $pgCache -UseBasicParsing
    }
}

$pgPayload = Join-Path $Output "payload\PostgreSQL"
New-Item -ItemType Directory -Path $pgPayload -Force | Out-Null
# PowerShell does not wait for a GUI-subsystem exe; one pre-quoted argument string keeps the
# spaces in the paths intact (an array gets re-split by Start-Process).
$pruneTarget = Join-Path $pgPayload $pgPrunedName
$pruneJson = Join-Path $env:TEMP "prune.json"
$pruneLine = '--prune-postgres "' + $pgCache + '" "' + $pruneTarget + '" "' + $pruneJson + '"'
$prune = Start-Process -FilePath (Join-Path $Output "ElmoSimulator.exe") -ArgumentList $pruneLine -Wait -PassThru -NoNewWindow
if ($prune.ExitCode -ne 0) { throw "prune failed with exit code $($prune.ExitCode)" }
if (-not (Test-Path $pruneTarget)) { throw "prune produced no archive" }
$pgMb = [int]((Get-Item (Join-Path $pgPayload $pgPrunedName)).Length / 1MB)
Write-Host "bundled  : PostgreSQL $pgMb MB (pgAdmin and StackBuilder pruned)"

# 4b. Starter-reset SQL, used by the Play panel's "Reset starter account".
$sqlPayload = Join-Path $Output "payload\sql"
New-Item -ItemType Directory -Path $sqlPayload -Force | Out-Null
Copy-Item (Join-Path $repo "scripts\starter-account.sql") $sqlPayload
Copy-Item (Join-Path $repo "scripts\seed-stage-records.sql") $sqlPayload

# The server applies this itself when it creates the first account: without it a fresh install
# replays the tutorial, because the installer only creates an empty database.
Copy-Item (Join-Path $repo "scripts\starter-account.sql") (Join-Path $Output "Server\Data\starter-account.sql") -Force
Write-Host "sql      : starter-account.sql shipped"

# 5. README.
@"
ElmoSimulator $Version - private server for Girls' Frontline 2: Exilium

Requirements
  * Windows 10/11 x64
  * .NET: nothing to install. The setup and the server in this download are self-contained
      (they carry their own .NET 8 runtime), so this works on a machine that has never had
      .NET on it.
  * PostgreSQL 16 - optional. If you already have it, the setup finds it and connects
      itself (registry, service, port) with the usual passwords; you normally type
      nothing. If you do not have it, the wizard installs the copy bundled in this
      download - no administrator rights, no extra download, no Windows service. It
      lands in %LOCALAPPDATA%\ElmoSimulator\postgres and is removed with that folder.
  * A legal copy of the game - Steam (HaoPlay) or the Darkwinter standalone client.

Install
  1. Run ElmoSimulator.Setup.exe.
  2. Pick the game folder (the one holding GF2_Exilium.exe and GameAssembly.dll).
     Steam:  ...\steamapps\common\EXILIUM
     Darkwinter standalone: the folder holding GF2_Exilium.exe
  3. Prerequisites: if PostgreSQL is installed the wizard finds it and connects by
     itself. If it is not, press "Install PostgreSQL for me" - the private copy is
     bundled in this download, so nothing is fetched from the internet.
  4. Install, then Start server and Launch game.

What the setup changes
  * current-user certificate store: one self-signed cert (SAN IP 127.0.0.1), trusted for this account
  * PostgreSQL: creates the empty database "elmosimulator" (the server migrates it on start).
      When the machine has no PostgreSQL, a private copy is unpacked into
      %LOCALAPPDATA%\ElmoSimulator\postgres and started with the server - no service,
      no administrator rights.
  * the game folder: adds goon.dll and launcher.exe (existing files are backed up)

Windows Defender
  Defender's machine-learning heuristic flags launcher.exe as Trojan:Win32/Bearfoos.A!ml. It is
  a false positive: the launcher starts the game suspended and patches it in memory (that is the
  behaviour the heuristic looks for) and the binary is unsigned. The installer offers to add a
  Defender exclusion for the game folder - it asks for administrator once. Accept it, otherwise
  Defender quarantines launcher.exe and "Launch game" stops working.
  If Defender already removed launcher.exe from the extracted payload, the Install page names the
  missing file; add the exclusion (Windows Security > Virus & threat protection > Exclusions),
  extract the release again, and reopen the wizard.

Copied installs
  Copying the game to another folder is supported and is the recommended way to keep
  the original untouched. A copy has no registry or Steam entry, so the wizard cannot
  list it automatically: use "Select install folder..." or drag the folder onto the
  window. You do not have to find GF2 Game yourself - pick the folder above it (the
  one you copied into, or GF2Exilium) and the wizard resolves down to the folder that
  holds GF2_Exilium.exe, up to three levels. The wizard remembers that folder for next
  time and only ever writes goon.dll + launcher.exe inside the folder you chose.
  A copied Steam build may need Steam running (that folder carries app_id.txt); a
  Darkwinter standalone copy has no such dependency.

After the first install
  ElmoSimulator.Setup.exe opens on Play instead of the wizard. That page is the control panel:
    Start server / Stop server, Launch game, Reset starter account, Open server folder,
    Open log, and "Setup again" for repairs.
  Reset starter account dumps the database into Serverackups first, then re-applies the
  ElmoSimulator also appears in Settings > Apps > Installed apps: Uninstall there removes the
  certificate, the private PostgreSQL, the shortcut and this folder. The panel has its own
  "Remove PostgreSQL" button when only the database should be replaced.
  starter snapshot shipped in payload\sql\starter-account.sql.

Uninstall
  * delete this folder
  * drop the "elmosimulator" database
  * remove the "ElmoSimulator Localhost" certificate from CurrentUser\My and CurrentUser\Root
  * delete goon.dll, launcher.exe and their .bak-* copies from the game folder
"@ | Set-Content -Path (Join-Path $Output "README.md") -Encoding UTF8

Write-Host ""
Write-Host "release built: $Output"
Get-ChildItem $Output | Select-Object Name, Length | Format-Table -AutoSize
