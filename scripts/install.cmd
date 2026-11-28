@echo off
rem Thai Braille Studio for Windows: per-user install (no administrator rights needed).
rem "install.cmd -Uninstall" removes it; run "install.ps1 -AllUsers" as administrator for all users.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
pause
