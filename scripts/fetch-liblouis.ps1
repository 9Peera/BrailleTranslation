# Downloads the official liblouis Windows (x64) build and puts liblouis.dll in native\win-x64.
# Finds the win64 zip among the release assets (liblouis-<version>-win64.zip, older releases used other names).
# BrailleCore supports both 2- and 4-byte liblouis builds (it checks lou_charSize at run time).
param([string]$Version = "3.39.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root "native\win-x64"
New-Item -ItemType Directory -Force $dest | Out-Null

$headers = @{ "User-Agent" = "ThaiBrailleStudio-build" }
if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $env:GITHUB_TOKEN" }

$candidates = @()
try {
    $release = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/liblouis/liblouis/releases/tags/v$Version"
    $candidates += $release.assets | Where-Object { $_.name -match '(win64|w64).*\.zip$' } | ForEach-Object { $_.browser_download_url }
    Write-Host ("Release assets: " + (($release.assets | ForEach-Object { $_.name }) -join ", "))
} catch {
    Write-Warning "Could not list release assets: $($_.Exception.Message)"
}
$candidates += "https://github.com/liblouis/liblouis/releases/download/v$Version/liblouis-$Version-win64.zip"
$candidates += "https://github.com/liblouis/liblouis/releases/download/v$Version/liblouis-w64.zip"

$zip = Join-Path $env:TEMP "liblouis-win64-$Version.zip"
$url = $null
foreach ($c in ($candidates | Select-Object -Unique)) {
    try {
        Write-Host "Trying $c"
        Invoke-WebRequest -Headers $headers -Uri $c -OutFile $zip
        $url = $c
        break
    } catch {
        Write-Warning "Not available: $c"
    }
}
if (-not $url) { throw "No Windows x64 build found for liblouis $Version. Download it from https://liblouis.io/downloads and put liblouis.dll in $dest" }

$tmp = Join-Path $env:TEMP "liblouis-win64-$Version"
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
Expand-Archive $zip -DestinationPath $tmp
$dll = Get-ChildItem $tmp -Recurse -Filter "liblouis*.dll" | Select-Object -First 1
if (-not $dll) { throw "liblouis.dll not found in $url" }
Copy-Item $dll.FullName (Join-Path $dest "liblouis.dll") -Force
# runtime DLLs shipped next to it (e.g. libyaml, libgcc) if any
Get-ChildItem (Split-Path $dll.FullName) -Filter "*.dll" | Where-Object { $_.Name -ne $dll.Name } | ForEach-Object { Copy-Item $_.FullName $dest -Force }
$hash = (Get-FileHash (Join-Path $dest "liblouis.dll") -Algorithm SHA256).Hash
Write-Host "liblouis.dll $Version -> $dest  (SHA256 $hash)"
Set-Content (Join-Path $dest "liblouis.version.txt") "liblouis $Version`nsource $url`nsha256 $hash"
