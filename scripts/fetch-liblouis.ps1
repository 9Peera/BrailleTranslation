# Downloads the official liblouis Windows (x64) build and puts liblouis.dll in native\win-x64.
# The official build uses 4-byte characters (--enable-ucs4); BrailleCore supports both 2- and 4-byte builds.
param([string]$Version = "3.39.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root "native\win-x64"
New-Item -ItemType Directory -Force $dest | Out-Null
$url = "https://github.com/liblouis/liblouis/releases/download/v$Version/liblouis-w64.zip"
$zip = Join-Path $env:TEMP "liblouis-w64-$Version.zip"
Write-Host "Downloading $url"
Invoke-WebRequest -Uri $url -OutFile $zip
$tmp = Join-Path $env:TEMP "liblouis-w64-$Version"
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
Expand-Archive $zip -DestinationPath $tmp
$dll = Get-ChildItem $tmp -Recurse -Filter "liblouis*.dll" | Select-Object -First 1
if (-not $dll) { throw "liblouis.dll not found in $zip" }
Copy-Item $dll.FullName (Join-Path $dest "liblouis.dll") -Force
Get-ChildItem (Split-Path $dll.FullName) -Filter "*.dll" | Where-Object { $_.Name -ne $dll.Name } | ForEach-Object { Copy-Item $_.FullName $dest -Force }
$hash = (Get-FileHash (Join-Path $dest "liblouis.dll") -Algorithm SHA256).Hash
Write-Host "liblouis.dll $Version -> $dest  (SHA256 $hash)"
Set-Content (Join-Path $dest "liblouis.version.txt") "liblouis $Version`nsource $url`nsha256 $hash"
