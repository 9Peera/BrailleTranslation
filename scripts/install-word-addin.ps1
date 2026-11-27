<#
.SYNOPSIS
  Installs (or removes) Thai Braille Studio for Microsoft Word for the current user. No administrator rights needed.

.DESCRIPTION
  Copies the add-in and the braille translator (tbs) to %LOCALAPPDATA%\ThaiBrailleStudio and registers the COM
  add-in under HKCU for both 64-bit and 32-bit Office (Word 2016, 2019, 2021, 2024, Microsoft 365).
  With -AllUsers (run as administrator) it installs to %ProgramFiles%\ThaiBrailleStudio and registers under HKLM,
  for every user of the computer (labs, schools).
  Close Word before installing or removing.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File install-word-addin.ps1
  powershell -ExecutionPolicy Bypass -File install-word-addin.ps1 -Uninstall
  powershell -ExecutionPolicy Bypass -File install-word-addin.ps1 -AllUsers     (as administrator)
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot "word"),   # folder with ThaiBraille.WordAddin.dll
    [string]$Core = (Join-Path $PSScriptRoot "core"),     # folder with tbs.exe, data\ and liblouis.dll
    [string]$Target = "",
    [switch]$AllUsers,
    [switch]$Uninstall,
    [switch]$Test
)
$ErrorActionPreference = "Stop"

$ProgId = "ThaiBrailleStudio.WordAddin"
$Clsid = "{6F1E7B2C-3D4A-4B8E-9C21-5A7D0E3F9B41}"
$ClassName = "ThaiBraille.WordAddin.Connect"
if ($AllUsers) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) { throw "-AllUsers ต้องเรียกใช้ในฐานะผู้ดูแลระบบ (Run as administrator)" }
    $Hive = "HKLM:"
    if (-not $Target) { $Target = Join-Path $env:ProgramFiles "ThaiBrailleStudio" }
    $OfficeKeys = @("HKLM:\Software\Microsoft\Office\Word\Addins\$ProgId", "HKLM:\Software\WOW6432Node\Microsoft\Office\Word\Addins\$ProgId")
} else {
    # Per-user COM registrations are used by Word running normally; Windows ignores them in elevated processes.
    $Hive = "HKCU:"
    if (-not $Target) { $Target = Join-Path $env:LOCALAPPDATA "ThaiBrailleStudio" }
    $OfficeKeys = @("HKCU:\Software\Microsoft\Office\Word\Addins\$ProgId")
}
$ClassRoots = @("$Hive\Software\Classes", "$Hive\Software\Classes\Wow6432Node")   # 64-bit and 32-bit Office

function Remove-Registration {
    foreach ($root in $ClassRoots) {
        foreach ($k in @("$root\CLSID\$Clsid", "$root\$ProgId")) {
            if (Test-Path $k) { Remove-Item $k -Recurse -Force }
        }
    }
    foreach ($k in $OfficeKeys) { if (Test-Path $k) { Remove-Item $k -Recurse -Force } }
}

if (Get-Process WINWORD -ErrorAction SilentlyContinue) {
    Write-Warning "Microsoft Word กำลังเปิดอยู่ — ปิด Word ก่อน แล้วเปิดใหม่หลังติดตั้งเสร็จ"
}

if ($Uninstall) {
    Remove-Registration
    foreach ($d in @("word")) { $p = Join-Path $Target $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
    Write-Host "ถอนการติดตั้ง Thai Braille Studio สำหรับ Word แล้ว (ตัวแปลใน $Target\core และคำแก้ของผู้ใช้ยังอยู่)"
    return
}

$dllSource = Join-Path $Source "ThaiBraille.WordAddin.dll"
if (-not (Test-Path $dllSource)) { throw "ไม่พบ $dllSource" }
$wordDir = Join-Path $Target "word"
$coreDir = Join-Path $Target "core"
New-Item -ItemType Directory -Force -Path $wordDir, $coreDir | Out-Null
Copy-Item (Join-Path $Source "*") $wordDir -Recurse -Force
if (Test-Path (Join-Path $Core "tbs.exe")) { Copy-Item (Join-Path $Core "*") $coreDir -Recurse -Force }
elseif (-not (Test-Path (Join-Path $coreDir "tbs.exe"))) { Write-Warning "ไม่พบตัวแปล tbs.exe ใน $Core — ระบุตำแหน่งได้ในหน้าตั้งค่าของส่วนเสริม" }
Get-ChildItem $Target -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

$dll = Join-Path $wordDir "ThaiBraille.WordAddin.dll"
$asm = [System.Reflection.AssemblyName]::GetAssemblyName($dll)
$version = $asm.Version.ToString()
$codeBase = "file:///" + $dll.Replace("\", "/")   # same form RegAsm writes

Remove-Registration
foreach ($root in $ClassRoots) {
    $clsKey = "$root\CLSID\$Clsid"
    New-Item -Path $clsKey -Force | Out-Null
    Set-Item -Path $clsKey -Value $ClassName
    New-Item -Path "$clsKey\ProgId" -Force -Value $ProgId | Out-Null
    New-Item -Path "$clsKey\Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}" -Force | Out-Null
    foreach ($ip in @("$clsKey\InprocServer32", "$clsKey\InprocServer32\$version")) {
        New-Item -Path $ip -Force | Out-Null
        if ($ip -like "*InprocServer32") {
            Set-Item -Path $ip -Value "mscoree.dll"
            New-ItemProperty -Path $ip -Name ThreadingModel -Value "Both" -Force | Out-Null
        }
        New-ItemProperty -Path $ip -Name Class -Value $ClassName -Force | Out-Null
        New-ItemProperty -Path $ip -Name Assembly -Value $asm.FullName -Force | Out-Null
        New-ItemProperty -Path $ip -Name RuntimeVersion -Value "v4.0.30319" -Force | Out-Null
        New-ItemProperty -Path $ip -Name CodeBase -Value $codeBase -Force | Out-Null
    }
    New-Item -Path "$root\$ProgId" -Force -Value $ClassName | Out-Null
    New-Item -Path "$root\$ProgId\CLSID" -Force -Value $Clsid | Out-Null
}
foreach ($OfficeKey in $OfficeKeys) {
    New-Item -Path $OfficeKey -Force | Out-Null
    New-ItemProperty -Path $OfficeKey -Name FriendlyName -Value "Thai Braille Studio" -Force | Out-Null
    New-ItemProperty -Path $OfficeKey -Name Description -Value "แปล แก้ไข และพิมพ์อักษรเบรลล์ไทย (liblouis)" -Force | Out-Null
    New-ItemProperty -Path $OfficeKey -Name LoadBehavior -Value 3 -PropertyType DWord -Force | Out-Null
}

Write-Host "ติดตั้ง Thai Braille Studio สำหรับ Word รุ่น $version แล้ว — เปิด Word แล้วดูแท็บ 'อักษรเบรลล์' (Alt, B, L)"

if ($Test) {
    # Activates the add-in through COM exactly as Word does (mscoree + HKCU registration) and runs its self test.
    $o = New-Object -ComObject $ProgId
    $o.SelfTest()
}
