@echo off
REM Ensure exactly one hidden daiyan launcher is running. All the logic lives in the VBS so that this manual path
REM and the logon scheduled task behave identically (start only if none is running, no console window).
wscript.exe //nologo "%~dp0launch-client-hidden.vbs"
echo launcher ensured (see scripts\launch-client-hidden.vbs)
