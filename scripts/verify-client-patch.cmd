@echo off
REM Verify the standalone client is the build this server was tuned against, and that the patcher is inside it.
REM
REM Run this BEFORE playing. Three independent things are checked, because an unpatched client silently reaches the
REM retail update servers and can replace the binaries we depend on:
REM   1. a launcher.exe is running (it is a resident watcher; zero of them means the next game start is unpatched)
REM   2. the game, if running, actually has daiyan.dll loaded
REM   3. GameAssembly.dll / GF2_Exilium.exe / table versions still hash to the recorded baseline
REM      (the baseline file is pipe-separated data only: hash^|bytes^|relative path)

setlocal enabledelayedexpansion
set GAME=F:\Exilium Standalone Global\GF2Exilium\GF2 Game
set BASELINE=%~dp0..\artifacts\client-baseline.txt
set FIND=%SystemRoot%\System32\find.exe
set FINDSTR=%SystemRoot%\System32\findstr.exe
set FAIL=0

echo == launcher ==
tasklist /FI "IMAGENAME eq launcher.exe" 2>nul | "%FIND%" /I "launcher.exe" >nul
if errorlevel 1 (
    echo   NOT RUNNING  - start it with scripts\launch-client.cmd before playing
    set FAIL=1
) else (
    echo   running
)

echo == watchdog ==
powershell -NoProfile -Command "$w = Get-CimInstance Win32_Process -Filter \"Name='wscript.exe'\" | Where-Object { $_.CommandLine -like '*launcher-watchdog*' }; if ($w) { exit 0 } else { exit 1 }" 2>nul
if errorlevel 1 (
    echo   NOT RUNNING  - start it: schtasks /Run /TN "NTRSimulator Launcher"
    set FAIL=1
) else (
    echo   running
)

echo == game process ==
tasklist /FI "IMAGENAME eq GF2_Exilium.exe" 2>nul | "%FIND%" /I "GF2_Exilium.exe" >nul
if errorlevel 1 (
    echo   not running
) else (
    tasklist /FI "IMAGENAME eq GF2_Exilium.exe" /M 2>nul | "%FIND%" /I "daiyan.dll" >nul
    if errorlevel 1 (
        echo   RUNNING WITHOUT daiyan.dll  - close it and relaunch through the launcher
        set FAIL=1
    ) else (
        echo   running with daiyan.dll
    )
)

echo == binaries ==
if not exist "%BASELINE%" (
    echo   no baseline at %BASELINE%
    set FAIL=1
) else (
    for /f "usebackq tokens=1,2,3,4 delims=|" %%a in ("%BASELINE%") do (
        if not "%%a"=="#" (
            call :checkhash "%%a" "%%c" "%%d"
        )
    )
)

if %FAIL%==0 (echo.
    echo RESULT: OK - patched and on the expected build
) else (echo.
    echo RESULT: ATTENTION NEEDED - see the lines marked above
)
exit /b %FAIL%

:checkhash
set EXPECTED=%~1
set MODE=%~2
set REL=%~3
if not exist "%GAME%\%REL%" (
    echo   MISSING  %REL%
    if /I "%MODE%"=="hard" set FAIL=1
    exit /b
)
set ACTUAL=
for /f "delims=" %%h in ('certutil -hashfile "%GAME%\%REL%" SHA256 ^| "%FINDSTR%" /R "^[0-9a-f][0-9a-f]*$"') do (
    if not defined ACTUAL set ACTUAL=%%h
)
set ACTUAL=%ACTUAL: =%
if /I "%ACTUAL%"=="%EXPECTED%" (
    echo   ok       %REL%
) else (
    REM Version files are rewritten by the client on every launch (it syncs them to whatever the server advertises),
    REM so a difference there is reported but never fatal. Binaries are fatal: they are the build we patch.
    if /I "%MODE%"=="hard" (
        echo   CHANGED  %REL%  - the retail updater replaced this
        set FAIL=1
    ) else (
        echo   note     %REL%  - rewritten by the client; check the server's advertised version
    )
)
exit /b
