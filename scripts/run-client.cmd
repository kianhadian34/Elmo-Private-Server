@echo off
rem Launch the standalone Global client with a clean proxy environment.
rem
rem Hermes can carry HTTPS_PROXY/HTTP_PROXY/ALL_PROXY for its own LLM transport
rem (.env + the strip policy in tools/environments/local.py). If a game process
rem ever inherits one of those, Unity's UnityWebRequest routes its loopback SDK
rem calls (https://127.0.0.1/configs/5) to the proxy instead of the emulator:
rem the server then logs zero requests while the client logs a repeating SDK
rem error. Clearing them here makes the game stack independent of that.
rem
rem The system/WinINET proxy is untouched, so CDN pack downloads still follow
rem whatever the machine is configured for.
setlocal
set "HTTPS_PROXY="
set "HTTP_PROXY="
set "ALL_PROXY="

cd /d "%~dp0..\daiyan-patcher-0.2.0\target\release"
if not exist launcher.exe (
    echo launcher.exe not found - build daiyan-patcher first.
    exit /b 1
)
launcher.exe %*
