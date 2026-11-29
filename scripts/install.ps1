<#
.SYNOPSIS
  Installs (or removes) Thai Braille Studio for Windows: the braille translator, the Microsoft Word add-in,
  the Thai Braille Studio app (for Notepad and any text file) and the Notepad++ plugin.

.DESCRIPTION
  Per user by default (no administrator rights): %LOCALAPPDATA%\ThaiBrailleStudio, HKCU registration,
  Start menu and "Send to" shortcuts. Notepad++ plugins live in the Notepad++ folder, so the Notepad++ plugin
  is installed only when that folder is writable (run with -AllUsers as administrator otherwise).
  -AllUsers: %ProgramFiles%\ThaiBrailleStudio and HKLM, for every user of the computer (labs, schools).
  Close Word and Notepad++ before installing or removing.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File install.ps1
  powershell -ExecutionPolicy Bypass -File install.ps1 -AllUsers        (as administrator)
  powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
#>
param(
    [string]$Package = $PSScriptRoot,
    [string]$Target = "",
    [switch]$AllUsers,
    [switch]$Uninstall,
    [switch]$NoWord,
    [switch]$NoNotepadPlusPlus,
    [switch]$NoShortcuts,
    [switch]$Test
)
$ErrorActionPreference = "Stop"

$ProgId = "ThaiBrailleStudio.WordAddin"
$Clsid = "{6F1E7B2C-3D4A-4B8E-9C21-5A7D0E3F9B41}"
$ClassName = "ThaiBraille.WordAddin.Connect"
$ShortcutName = "Thai Braille Studio"
$SendToName = "อักษรเบรลล์ (Thai Braille Studio)"
$ReportName = "แจ้งปัญหา Thai Braille Studio"

if ($AllUsers) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) { throw "-AllUsers ต้องเรียกใช้ในฐานะผู้ดูแลระบบ (Run as administrator)" }
    $Hive = "HKLM:"
    if (-not $Target) { $Target = Join-Path $env:ProgramFiles "ThaiBrailleStudio" }
    $OfficeKeys = @("HKLM:\Software\Microsoft\Office\Word\Addins\$ProgId", "HKLM:\Software\WOW6432Node\Microsoft\Office\Word\Addins\$ProgId")
    $ProgramsDir = [Environment]::GetFolderPath("CommonPrograms")
} else {
    # Per-user COM classes are used by Word running normally; Windows ignores them in elevated processes.
    $Hive = "HKCU:"
    if (-not $Target) { $Target = Join-Path $env:LOCALAPPDATA "ThaiBrailleStudio" }
    $OfficeKeys = @("HKCU:\Software\Microsoft\Office\Word\Addins\$ProgId")
    $ProgramsDir = [Environment]::GetFolderPath("Programs")
}
$ClassRoots = @("$Hive\Software\Classes", "$Hive\Software\Classes\Wow6432Node")   # 64-bit and 32-bit Office
$AppKey = "$Hive\Software\ThaiBrailleStudio"
$SendToDir = [Environment]::GetFolderPath("SendTo")

function Remove-WordRegistration {
    foreach ($root in $ClassRoots) {
        foreach ($k in @("$root\CLSID\$Clsid", "$root\$ProgId")) { if (Test-Path $k) { Remove-Item $k -Recurse -Force } }
    }
    foreach ($k in $OfficeKeys) { if (Test-Path $k) { Remove-Item $k -Recurse -Force } }
}

function Register-Word([string]$dll) {
    $asm = [System.Reflection.AssemblyName]::GetAssemblyName($dll)
    $version = $asm.Version.ToString()
    $codeBase = "file:///" + $dll.Replace("\", "/")   # same form RegAsm writes
    Remove-WordRegistration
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
    return $version
}

function Find-NotepadPlusPlus {
    $dirs = @()
    foreach ($k in @("HKLM:\SOFTWARE\Notepad++", "HKLM:\SOFTWARE\WOW6432Node\Notepad++")) {
        if (Test-Path $k) { $d = (Get-ItemProperty $k)."(default)"; if ($d) { $dirs += $d } }
    }
    $dirs += (Join-Path $env:ProgramFiles "Notepad++")
    if (${env:ProgramFiles(x86)}) { $dirs += (Join-Path ${env:ProgramFiles(x86)} "Notepad++") }
    foreach ($d in $dirs | Select-Object -Unique) { if (Test-Path (Join-Path $d "notepad++.exe")) { return $d } }
    return $null
}

function Get-PeMachine([string]$exe) {
    $b = [System.IO.File]::ReadAllBytes($exe)
    $pe = [BitConverter]::ToInt32($b, 0x3C)
    switch ([BitConverter]::ToUInt16($b, $pe + 4)) { 0x8664 { "x64" } 0x014c { "x86" } 0xAA64 { "arm64" } default { "unknown" } }
}

function Test-Writable([string]$dir) {
    try { $p = Join-Path $dir ".tbs-write-test"; [IO.File]::WriteAllText($p, ""); Remove-Item $p -Force; return $true } catch { return $false }
}

function New-Shortcut([string]$path, [string]$target, [string]$description, [string]$arguments = "") {
    # WScript.Shell cannot save to a non-ASCII path, so save under an ASCII name and rename.
    $tmp = Join-Path (Split-Path $path) ("tbs-" + [Guid]::NewGuid().ToString("N") + ".lnk")
    $sh = New-Object -ComObject WScript.Shell
    $lnk = $sh.CreateShortcut($tmp)
    $lnk.TargetPath = $target
    if ($arguments) { $lnk.Arguments = $arguments }
    $lnk.WorkingDirectory = Split-Path $target
    $lnk.Description = $description
    $lnk.Save()
    Move-Item -LiteralPath $tmp -Destination $path -Force
}

foreach ($p in @("WINWORD", "notepad++")) {
    if (Get-Process $p -ErrorAction SilentlyContinue) { Write-Warning "$p กำลังเปิดอยู่ — ปิดโปรแกรมก่อน แล้วเปิดใหม่หลังติดตั้งเสร็จ" }
}

$npp = Find-NotepadPlusPlus

# A running translator (tbs serve) or app from this install would lock its files.
foreach ($name in @("tbs", "ThaiBrailleStudio")) {
    Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Target, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue
}

if ($Uninstall) {
    Remove-WordRegistration
    if (Test-Path $AppKey) { Remove-ItemProperty $AppKey -Name StudioPath, CorePath -ErrorAction SilentlyContinue }   # settings stay
    foreach ($l in @((Join-Path $ProgramsDir "$ShortcutName.lnk"), (Join-Path $ProgramsDir "$ReportName.lnk"), (Join-Path $SendToDir "$SendToName.lnk"))) { if (Test-Path $l) { Remove-Item $l -Force } }
    if ($npp) {
        $pd = Join-Path $npp "plugins\ThaiBrailleStudio"
        if (Test-Path $pd) { try { Remove-Item $pd -Recurse -Force } catch { Write-Warning "ลบปลั๊กอิน Notepad++ ไม่ได้ ($pd) — ลองใหม่ด้วยสิทธิ์ผู้ดูแลระบบ" } }
    }
    foreach ($d in @("word", "studio", "core")) { $p = Join-Path $Target $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
    Write-Host "ถอนการติดตั้ง Thai Braille Studio แล้ว (คำแก้ของผู้ใช้ยังอยู่)"
    return
}

# ---- copy
foreach ($d in @("core", "studio", "word")) {
    $src = Join-Path $Package $d
    if (-not (Test-Path $src)) { continue }
    $dst = Join-Path $Target $d
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    Copy-Item (Join-Path $src "*") $dst -Recurse -Force
}
Get-ChildItem $Target -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
$studioExe = Join-Path $Target "studio\ThaiBrailleStudio.exe"
$coreExe = Join-Path $Target "core\tbs.exe"
if (-not (Test-Path $coreExe)) { Write-Warning "ไม่พบตัวแปล tbs.exe — ระบุตำแหน่งได้ในหน้าตั้งค่า" }

New-Item -Path $AppKey -Force | Out-Null
New-ItemProperty -Path $AppKey -Name StudioPath -Value $studioExe -Force | Out-Null
New-ItemProperty -Path $AppKey -Name CorePath -Value $coreExe -Force | Out-Null

$done = @("ตัวแปลอักษรเบรลล์")

# ---- Word
$wordDll = Join-Path $Target "word\ThaiBraille.WordAddin.dll"
if (-not $NoWord -and (Test-Path $wordDll)) {
    $v = Register-Word $wordDll
    $done += "ส่วนเสริม Word $v (แท็บ 'อักษรเบรลล์', Alt B L)"
}

# ---- Thai Braille Studio app: Start menu + Send to (for Notepad and any text file)
if (Test-Path $studioExe) {
    if (-not $NoShortcuts) {
        New-Shortcut (Join-Path $ProgramsDir "$ShortcutName.lnk") $studioExe "แปลไฟล์ข้อความเป็นอักษรเบรลล์ แก้คำ และพิมพ์"
        New-Shortcut (Join-Path $ProgramsDir "$ReportName.lnk") $studioExe "แจ้งปัญหาการใช้งานให้ผู้พัฒนา" "--mode report"
        if (-not $AllUsers) { New-Shortcut (Join-Path $SendToDir "$SendToName.lnk") $studioExe "แปลไฟล์นี้เป็นอักษรเบรลล์" }
    }
    $done += "โปรแกรม Thai Braille Studio (เมนูเริ่ม และ คลิกขวาที่ไฟล์ → ส่งไปยัง)"
}

# ---- Notepad++
if (-not $NoNotepadPlusPlus -and $npp) {
    $arch = Get-PeMachine (Join-Path $npp "notepad++.exe")
    $pluginSrc = Join-Path $Package "npp\$arch\ThaiBrailleStudio.dll"
    $pd = Join-Path $npp "plugins\ThaiBrailleStudio"
    if (-not (Test-Path $pluginSrc)) { Write-Warning "ยังไม่มีปลั๊กอินสำหรับ Notepad++ แบบ $arch" }
    elseif ((Test-Path (Join-Path $npp "plugins")) -and (Test-Writable (Join-Path $npp "plugins"))) {
        New-Item -ItemType Directory -Force -Path $pd | Out-Null
        Copy-Item $pluginSrc $pd -Force
        $done += "ปลั๊กอิน Notepad++ ($arch) — เมนู ปลั๊กอิน → Thai Braille Studio (Ctrl+Alt+Shift+B)"
    } else {
        Write-Warning "ติดตั้งปลั๊กอิน Notepad++ ต้องใช้สิทธิ์ผู้ดูแลระบบ: เรียก install.ps1 -AllUsers ในฐานะผู้ดูแลระบบ หรือคัดลอก npp\$arch\ThaiBrailleStudio.dll ไปที่ $pd"
    }
}

Write-Host ("ติดตั้งแล้ว: " + ($done -join "; "))

if ($Test) {
    if (-not $NoWord -and (Test-Path $wordDll)) {
        $o = New-Object -ComObject $ProgId      # activates through COM exactly as Word does
        $o.SelfTest()
    }
    $r = Join-Path $env:TEMP "tbs-studio-selftest.txt"
    if (Test-Path $r) { Remove-Item $r -Force }
    $p = Start-Process $studioExe -ArgumentList @("--mode", "selftest", "--result", "`"$r`"") -PassThru
    $p.WaitForExit()
    Get-Content $r -Encoding UTF8
    if ($p.ExitCode -ne 0) { throw "Thai Braille Studio self test failed" }
}
