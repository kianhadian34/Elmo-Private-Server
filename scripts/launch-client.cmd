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
if errorlevel 1 (
    echo no stale launcher running
) else (
    echo stale launchers killed
)

REM ping, not `timeout`: under git-bash the PATH picks MSYS timeout, which rejects /t
ping -n 2 127.0.0.1 >nul

REM Start-Process detaches: the launcher is a resident watcher, and `start /min` made the caller wait on it, which
REM hung any script that called this one.
powershell -NoProfile -WindowStyle Hidden -Command "Start-Process -FilePath 'C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe' -WindowStyle Minimized"
echo launcher started (single instance)

endlocal
