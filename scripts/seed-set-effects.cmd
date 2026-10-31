@echo off
rem Seed one attachment per set effect so the Lock Plan dialog lists every set (P356).
rem The dialog builds its card list from the set effects present in the inventory, so a fresh
rem account that only drops one suit plan shows one card. Idempotent: skips powers already owned.
rem Remove with: DELETE FROM "WeaponMods" WHERE "Uid" = 32049064118573;
setlocal
set PGPASSWORD=password
set PSQL=C:\Program Files\PostgreSQLin\psql.exe
"%PSQL%" -U postgres -h localhost -d ntrsimulator -f "%~dp0seed-set-effects.sql"
if errorlevel 1 exit /b %ERRORLEVEL%
"%PSQL%" -U postgres -h localhost -d ntrsimulator -At -c "SELECT count(DISTINCT ""Field5"") AS set_effects FROM ""WeaponMods"";"
exit /b 0
