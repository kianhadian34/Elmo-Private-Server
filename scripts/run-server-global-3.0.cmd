@echo off
rem Standalone Global 3.0 (Mica/US, channel 5) launch of NTRSimulator.
rem
rem These values are NOT optional. StaticConfig defaults to the CN build
rem (4.0.5136.*), and a Global client that receives those versions derives
rem resource bucket 0, which exists nowhere - the pack download then fails
rem with "Unknown error occurred during download" before login.
rem
rem Kestrel also needs the machine-trusted CN=127.0.0.1 certificate; that is
rem handled by NTRSimulator/appsettings.json ("Tls:Thumbprint"), not here.
setlocal

rem Cleared so the emulator can never be steered through a proxy inherited from
rem Hermes: its listener is loopback-only for the client's SDK calls.
set "HTTPS_PROXY="
set "HTTP_PROXY="
set "ALL_PROXY="

set NTR_CLIENT_VERSION=3.0.5400.0.0
set NTR_GAME_CLIENT_VERSION=3.0.5400
set NTR_STC_VERSION=1199366
set NTR_CODE_RES_VERSION=3.0.5400
set NTR_RES_VERSION=3.0.5400.15024.28917
set NTR_BINARY_VERSION=3.0.5400.3300
set NTR_MUST_UPDATE_CLIENT=14631.28279
set NTR_MUST_UPDATE_BIN=3201
set NTR_MUST_UPDATE_STC=1181802
rem Date pin: the client gates doll/banner/activity visibility on SC_Sync.timestamp.
set NTR_SERVER_TIME=1793349000
set NTR_RES_CDN=https://gf2-us-cdn.sunborngame.com/prod
set NTR_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod

cd /d "%~dp0..\NTRSimulator\bin\Debug\net8.0"
if not exist NTRSimulator.exe (
    echo NTRSimulator.exe not found - build the solution first.
    exit /b 1
)
NTRSimulator.exe %*
