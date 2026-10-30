@echo off
REM Launch the standalone client with exactly ONE daiyan launcher.
REM
REM The launcher is a resident watcher: it injects into the game and then waits for a relaunch. Starting it on
REM every server restart therefore piles up identical instances. This kills every existing launcher first, then
REM starts a single one. The game process is not touched: if it is already running and injected, the fresh
REM launcher only watches.

setlocal
set FIND=%SystemRoot%\System32\find.exe

REM Kill until none are left, not once: a launcher that is mid-start when taskkill runs survives, and starting a
REM second one beside it is exactly the duplication this script exists to prevent.
set TRIES=0
:killloop
tasklist /FI "IMAGENAME eq launcher.exe" 2>nul | "%FIND%" /I "launcher.exe" >nul
if errorlevel 1 goto starting
taskkill /F /IM launcher.exe >nul 2>&1
ping -n 2 127.0.0.1 >nul
set /a TRIES+=1
if %TRIES% lss 5 goto killloop
:starting
REM Start-Process detaches; `start /min` made the caller wait on the resident launcher and hung any script.
powershell -NoProfile -WindowStyle Hidden -Command "Start-Process -FilePath 'C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe' -WindowStyle Minimized
echo launcher started, %TRIES% stale instance attempt(s)
endlocal
