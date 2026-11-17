# Reset the account to the documented starter state (P306).
#
# Usage:
#   scripts\reset-starter.cmd
#   powershell -ExecutionPolicy Bypass -File scripts\reset-starter.ps1 -SkipBackup
#
# Order of operations:
#   1. write a timestamped custom-format dump to artifacts\backups\ (restore with pg_restore --clean --if-exists)
#   2. run scripts\starter-account.sql, which wipes every account-scoped table and re-inserts the snapshot
#      (regenerate that snapshot with scripts\make-starter-snapshot.py)
#   3. the snapshot carries the stage history inline, so no side-car seed script is needed
#   4. verify the counts and fail loudly when they are not the starter numbers
#
# Restart the server and the client afterwards so the game reads the reset state.
#
# NOTE: keep this file ASCII-only. PowerShell 5.1 reads .ps1 as ANSI, so a UTF-8 em dash turns into a parser error.

param([switch]$SkipBackup)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$psql = 'C:\Program Files\PostgreSQL\16\bin\psql.exe'
$pgDump = 'C:\Program Files\PostgreSQL\16\bin\pg_dump.exe'

foreach ($tool in @($psql, $pgDump)) {
    if (-not (Test-Path $tool)) { throw "missing $tool - adjust the path at the top of this script" }
}

# Connection details come from the server's own configuration, so there is nothing to keep in sync.
$settings = Get-Content (Join-Path $root 'ElmoSimulator\appsettings.json') -Raw | ConvertFrom-Json
$connection = $settings.ConnectionStrings.Postgres

# Npgsql connection strings are semicolon-separated key=value pairs; splitting is safer than a regex here.
$parts = @{}
foreach ($pair in $connection.Split(';')) {
    $index = $pair.IndexOf('=')
    if ($index -gt 0) { $parts[$pair.Substring(0, $index).Trim()] = $pair.Substring($index + 1).Trim() }
}
$password = $parts['Password']
$user     = $parts['Username']
$database = $parts['Database']
$hostName = $parts['Host']
if (-not $password) { throw 'could not read the Postgres password from ElmoSimulator/appsettings.json' }
$env:PGPASSWORD = $password

if (-not $SkipBackup) {
    $dir = Join-Path $root 'artifacts\backups'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $dump = Join-Path $dir ('pre-reset-{0}.dump' -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    & $pgDump -w -h $hostName -U $user -Fc -d $database -f $dump
    if ($LASTEXITCODE -ne 0) { throw "pg_dump failed (exit $LASTEXITCODE)" }
    Write-Host "safety dump: $dump"
}

Write-Host 'applying scripts/starter-account.sql ...'
& $psql -w -h $hostName -U $user -d $database -v ON_ERROR_STOP=1 -f (Join-Path $root 'scripts\starter-account.sql')
if ($LASTEXITCODE -ne 0) { throw "starter-account.sql failed (exit $LASTEXITCODE)" }

$check = @'
SELECT (SELECT count(*) FROM "Guns") || '|' || (SELECT count(*) FROM "Guns" WHERE "Level" > 1) || '|' || (SELECT count(*) FROM "Weapons") || '|' || (SELECT count(*) FROM "Items") || '|' || (SELECT count(*) FROM "StageRecords") || '|' || (SELECT count(*) FROM "StageRecords" WHERE "StageId" BETWEEN 10101 AND 10103) || '|' || (SELECT count(*) FROM "StageRecords" WHERE "StageId" IN (10144, 10145)) || '|' || (SELECT count(*) FROM "GachaProgress" WHERE "UpDollId" <> 0) || '|' || (SELECT count(*) FROM "WeaponMods");
'@
$checkFile = Join-Path $env:TEMP 'ntr-starter-check.sql'
# Written to a file because PowerShell drops embedded double quotes when passing native arguments,
# which turned "Guns" into Guns and made the query fail on a lower-cased relation name.
Set-Content -Path $checkFile -Value $check -Encoding ASCII
$row = (& $psql -w -h $hostName -U $user -d $database -Atf $checkFile).Trim()
Remove-Item $checkFile -ErrorAction SilentlyContinue
if (-not $row) { throw 'verification query returned nothing' }
$fields = $row -split '\|'
$expected = [ordered]@{ guns = 2; levelled = 0; weapons = 52; items = 25; stages = 698; tutorial = 3; cleared_today = 0; up_selected = 0; attachments = 0 }
$keys = @('guns', 'levelled', 'weapons', 'items', 'stages', 'tutorial', 'cleared_today', 'up_selected', 'attachments')

$ok = $true
for ($i = 0; $i -lt $keys.Count; $i++) {
    $key = $keys[$i]
    $actual = [int]$fields[$i]
    $want = $expected[$key]
    if ($actual -ne $want) { $ok = $false }
    $status = 'ok'
    if ($actual -ne $want) { $status = 'MISMATCH' }
    Write-Host ("{0,-14} {1,5}  (expected {2})  {3}" -f $key, $actual, $want, $status)
}

if (-not $ok) { throw 'starter reset produced unexpected counts - inspect before playing' }
Write-Host 'starter state verified. Restart the server and the client to pick it up.'
