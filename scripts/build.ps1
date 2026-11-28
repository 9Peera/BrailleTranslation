# Build, test and publish BrailleCore + CLI for Windows x64.
# Requires: .NET 8 SDK, Windows 10 1903+ (icu.dll, winsqlite3.dll are part of Windows).
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not (Test-Path "native\win-x64\liblouis.dll")) { & "$PSScriptRoot\fetch-liblouis.ps1" }
dotnet build -c Release
dotnet run --project tests\BrailleCore.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "tests failed ($LASTEXITCODE)" }
dotnet publish src\BrailleCore.Cli -c Release -r win-x64 --self-contained false -o dist\tbs
Write-Host "Done: dist\tbs\tbs.exe  (try: dist\tbs\tbs.exe info)"
