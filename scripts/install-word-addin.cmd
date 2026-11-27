@echo off
rem Thai Braille Studio for Microsoft Word: per-user install (no administrator rights needed).
rem Use "install-word-addin.cmd -Uninstall" to remove it.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-word-addin.ps1" %*
pause
