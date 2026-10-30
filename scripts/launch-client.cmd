@echo off
REM Launch the standalone client with exactly ONE daiyan launcher.
REM
REM The launcher stays resident and watches for a game relaunch, so starting it on every server restart leaves a pile
REM of identical watchers behind. This kills any existing launcher first, then starts a single one. The game itself is
REM left alone: if it is already running, the launcher reports "already carries daiyan.dll" and simply watches.

setlocal
set L=%LOCALAPPDATA%\hermes\cache\scratch
if not exist "%L%" mkdir "%L%"

taskkill /F /IM launcher.exe >nul 2>&1
if errorlevel 1 (echo no stale launcher running) else (echo stale launcher(s) killed)

timeout /t 1 /nobreak >nul

start "" /min "C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe"
echo launcher started (single instance)

endlocal
