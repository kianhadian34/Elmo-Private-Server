@echo off
rem One-command reset of the account to the documented starter state (P306).
rem Backs up, applies scripts/starter-account.sql (which also restores the 666-row stage baseline),
rem then verifies the counts. Pass -SkipBackup to skip the pre-reset dump.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0reset-starter.ps1" %*
exit /b %ERRORLEVEL%
