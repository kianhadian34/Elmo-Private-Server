@echo off
rem Standalone Global (Mica/US, channel 5) launch of ElmoSimulator.
rem
rem These values are NOT optional. StaticConfig defaults to the CN build
rem (4.0.5136.*), and a Global client that receives those versions derives
rem resource bucket 0, which exists nowhere - the pack download then fails
rem with "Unknown error occurred during download" before login.
rem
rem Kestrel also needs the machine-trusted CN=127.0.0.1 certificate; that is
rem handled by ElmoSimulator/appsettings.json ("Tls:Thumbprint"), not here.
setlocal

rem Cleared so the emulator can never be steered through a proxy inherited from
rem Hermes: its listener is loopback-only for the client's SDK calls.
set "HTTPS_PROXY="
set "HTTP_PROXY="
set "ALL_PROXY="

set ELMO_CLIENT_VERSION=2.7.4330.0.0
set ELMO_GAME_CLIENT_VERSION=2.7.4330
set ELMO_STC_VERSION=1186541
set ELMO_CODE_RES_VERSION=2.7.4330
set ELMO_RES_VERSION=2.7.4330.14886.28279
set ELMO_BINARY_VERSION=2.7.4330.3201
set ELMO_MUST_UPDATE_CLIENT=14631.28279
set ELMO_MUST_UPDATE_BIN=3201
set ELMO_MUST_UPDATE_STC=1181802
set ELMO_RES_CDN=https://gf2-us-cdn.sunborngame.com/prod
set ELMO_RES_OSS=https://gf2-us-cdn.sunborngame.com/prod

cd /d "%~dp0..\ElmoSimulator\bin\Debug\net8.0"
if not exist ElmoSimulator.exe (
    echo ElmoSimulator.exe not found - build the solution first.
    exit /b 1
)
ElmoSimulator.exe %*
