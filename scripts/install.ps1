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

  Removing: Start menu → "ถอนการติดตั้ง Thai Braille Studio", or Windows Settings → Apps → Thai Braille Studio.
  Both run the copy of this script kept in the install folder (uninstall.ps1 -Uninstall -Gui).
#>
param(
    [string]$Package = $PSScriptRoot,
    [string]$Target = "",
    [switch]$AllUsers,
    [switch]$Uninstall,
    [switch]$NoWord,
    [switch]$NoNotepadPlusPlus,
    [switch]$NoShortcuts,
    [switch]$Test,
    [switch]$Gui,           # asks and reports with message boxes (Start menu and Windows "Apps" uninstall)
    [switch]$WaitForApps,   # update: waits until Word, Notepad++ and Thai Braille Studio are closed (with -Gui: asks)
    [switch]$NoAppsEntry    # the MSI package keeps its own entry in Windows "Apps"
)
$ErrorActionPreference = "Stop"
# "C:\Program Files\ThaiBrailleStudio\." (from the MSI) → "C:\Program Files\ThaiBrailleStudio"
if ($Target) { $Target = [IO.Path]::GetFullPath($Target).TrimEnd('\') }
if ($Package) { $Package = [IO.Path]::GetFullPath($Package).TrimEnd('\') }

$ProgId = "ThaiBrailleStudio.WordAddin"
$Clsid = "{6F1E7B2C-3D4A-4B8E-9C21-5A7D0E3F9B41}"
$ClassName = "ThaiBraille.WordAddin.Connect"
$ShortcutName = "Thai Braille Studio"
$SendToName = "อักษรเบรลล์ (Thai Braille Studio)"
$ReportName = "แจ้งปัญหา Thai Braille Studio"
$TactileName = "ภาพนูน Thai Braille Studio"
$EditorName = "แก้ไขอักษรเบรลล์ Thai Braille Studio"
$UninstallName = "ถอนการติดตั้ง Thai Braille Studio"
$BatchName = "แปลทั้งโฟลเดอร์ Thai Braille Studio"
$ManualName = "คู่มือ Thai Braille Studio"
$Title = "Thai Braille Studio"
$UninstallKeyName = "ThaiBrailleStudio"

if ($Gui) { Add-Type -AssemblyName System.Windows.Forms }
function Show-Message([string]$text, [string]$buttons = "OK", [string]$icon = "Information") {
    if (-not $Gui) { Write-Host $text; return "OK" }
    # A top-most owner keeps the message in front (the uninstall runs without a console window).
    $owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true; ShowInTaskbar = $false; WindowState = "Minimized" }
    try { return [System.Windows.Forms.MessageBox]::Show($owner, $text, $Title, $buttons, $icon).ToString() } finally { $owner.Dispose() }
}

# The Start menu / Apps uninstall of an all-users install asks Windows for administrator rights itself.
if ($Gui -and $AllUsers) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) {
        $args2 = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", "`"$PSCommandPath`"", "-AllUsers", "-Gui")
        if ($Target) { $args2 += @("-Target", "`"$Target`"") }
        if ($Uninstall) { $args2 += "-Uninstall" } else { $args2 += @("-Package", "`"$Package`"") }
        if ($WaitForApps) { $args2 += "-WaitForApps" }
        try { Start-Process powershell.exe -Verb RunAs -ArgumentList $args2 } catch { Show-Message "ต้องใช้สิทธิ์ผู้ดูแลระบบจึงติดตั้งหรือถอนการติดตั้งสำหรับทุกผู้ใช้ได้" "OK" "Warning" | Out-Null }
        return
    }
}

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
$UninstallKey = "$Hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\$UninstallKeyName"
$UninstallScript = Join-Path $Target "uninstall.ps1"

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

if ($WaitForApps) { Start-Sleep -Seconds 3 }   # the program that started the update closes itself first
if (($Uninstall -or $WaitForApps) -and $Gui) {
    if ($Uninstall) {
    $ans = Show-Message "ถอนการติดตั้ง Thai Braille Studio ออกจากเครื่องนี้ไหม?`n`nจะเอาส่วนเสริม Word, ปลั๊กอิน Notepad++, โปรแกรม Thai Braille Studio และเมนูต่างๆ ออก ส่วนคำแก้และการตั้งค่าของคุณจะเก็บไว้ (ส่วนเสริม NVDA ถอนได้ที่ NVDA → เครื่องมือ → ร้านส่วนเสริม)" "YesNo" "Question"
    if ($ans -ne "Yes") { return }
    }
    while ($true) {
        $open = @(@("WINWORD", "notepad++", "ThaiBrailleStudio") | Where-Object { Get-Process $_ -ErrorAction SilentlyContinue })
        if ($open.Count -eq 0) { break }
        $names = ($open | ForEach-Object { @{ "WINWORD" = "Microsoft Word"; "notepad++" = "Notepad++"; "ThaiBrailleStudio" = "Thai Braille Studio" }[$_] }) -join ", "
        if ((Show-Message "กรุณาปิด $names ก่อน แล้วกด Retry (ลองใหม่)" "RetryCancel" "Warning") -ne "Retry") { return }
    }
} elseif ($WaitForApps) {
    for ($i = 0; $i -lt 600 -and @(@("WINWORD", "notepad++", "ThaiBrailleStudio") | Where-Object { Get-Process $_ -ErrorAction SilentlyContinue }).Count -gt 0; $i++) { Start-Sleep -Seconds 2 }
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
    foreach ($l in @((Join-Path $ProgramsDir "$ShortcutName.lnk"), (Join-Path $ProgramsDir "$ReportName.lnk"), (Join-Path $ProgramsDir "$TactileName.lnk"), (Join-Path $ProgramsDir "$EditorName.lnk"), (Join-Path $ProgramsDir "$BatchName.lnk"), (Join-Path $ProgramsDir "$ManualName.lnk"), (Join-Path $ProgramsDir "$UninstallName.lnk"), (Join-Path $SendToDir "$SendToName.lnk"))) { if (Test-Path $l) { Remove-Item $l -Force } }
    if (Test-Path $UninstallKey) { Remove-Item $UninstallKey -Recurse -Force }
    if ($npp) {
        $pd = Join-Path $npp "plugins\ThaiBrailleStudio"
        if (Test-Path $pd) { try { Remove-Item $pd -Recurse -Force } catch { Write-Warning "ลบปลั๊กอิน Notepad++ ไม่ได้ ($pd) — ลองใหม่ด้วยสิทธิ์ผู้ดูแลระบบ" } }
    }
    $failed = @()
    foreach ($d in @("word", "studio", "core", "docs")) {
        $p = Join-Path $Target $d
        if (Test-Path $p) { try { Remove-Item $p -Recurse -Force } catch { $failed += $p } }
    }
    foreach ($f in @("uninstall.ps1", "uninstall.cmd")) { $p = Join-Path $Target $f; if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue } }
    # The install folder goes too when nothing of the user's is left in it (per user, it also holds corrections and logs).
    if ((Test-Path $Target) -and -not (Get-ChildItem $Target -Force -ErrorAction SilentlyContinue)) { Remove-Item $Target -Force -ErrorAction SilentlyContinue }
    if ($failed.Count -gt 0) {
        Show-Message ("ถอนการติดตั้งแล้ว แต่ลบบางไฟล์ไม่ได้ เพราะยังมีโปรแกรมใช้อยู่:`n" + ($failed -join "`n") + "`n`nเริ่มเครื่องใหม่แล้วลบโฟลเดอร์นี้เองได้") "OK" "Warning" | Out-Null
    } else {
        Show-Message "ถอนการติดตั้ง Thai Braille Studio แล้ว`n`nคำแก้และการตั้งค่าของคุณยังเก็บไว้ ถ้าติดตั้งใหม่จะใช้ต่อได้ทันที" | Out-Null
    }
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
foreach ($f in @("version.json")) { $p = Join-Path $Package $f; if (Test-Path $p) { Copy-Item $p $Target -Force } }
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
        New-Shortcut (Join-Path $ProgramsDir "$TactileName.lnk") $studioExe "ทำภาพนูนจากภาพ แล้วพิมพ์ด้วยเครื่องพิมพ์อักษรเบรลล์" "--mode tactile"
        New-Shortcut (Join-Path $ProgramsDir "$EditorName.lnk") $studioExe "เขียนและแก้อักษรเบรลล์ด้วยการพิมพ์ 6 จุด" "--mode editor"
        New-Shortcut (Join-Path $ProgramsDir "$BatchName.lnk") $studioExe "แปลและพิมพ์หลายไฟล์หรือทั้งโฟลเดอร์" "--mode batch"
        New-Shortcut (Join-Path $ProgramsDir "$ManualName.lnk") $studioExe "คู่มือการใช้งาน บทเรียน และคีย์ลัด" "--mode help"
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

# ---- Uninstall menu: a copy of this script stays in the install folder; the Start menu and Windows "Apps" run it
Copy-Item -LiteralPath $PSCommandPath -Destination $UninstallScript -Force
$docs = Join-Path $Package "docs"
if (Test-Path $docs) { New-Item -ItemType Directory -Force -Path (Join-Path $Target "docs") | Out-Null; Copy-Item (Join-Path $docs "*") (Join-Path $Target "docs") -Recurse -Force }
$scope = if ($AllUsers) { " -AllUsers" } else { "" }
$ps = Join-Path $env:WINDIR "System32\WindowsPowerShell\v1.0\powershell.exe"
$uninstallArgs = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$UninstallScript`" -Uninstall -Gui$scope -Target `"$Target`""
Set-Content -LiteralPath (Join-Path $Target "uninstall.cmd") -Encoding ASCII -Value "@echo off`r`n`"$ps`" $uninstallArgs"
if (-not $NoAppsEntry) {
New-Item -Path $UninstallKey -Force | Out-Null
$version = if (Test-Path $studioExe) { (Get-Item $studioExe).VersionInfo.ProductVersion } else { "" }
$size = [int]((Get-ChildItem $Target -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum / 1KB)
$props = @{
    DisplayName = "Thai Braille Studio"; DisplayVersion = ($version -replace '\+.*$', ''); Publisher = "Peera Pilarit"
    InstallLocation = $Target; DisplayIcon = $studioExe
    UninstallString = "`"$ps`" $uninstallArgs"
    QuietUninstallString = "`"$ps`" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$UninstallScript`" -Uninstall$scope -Target `"$Target`""
    URLInfoAbout = "https://github.com/9Peera/BrailleTranslation"; HelpLink = "https://github.com/9Peera/BrailleTranslation/blob/main/docs/report.md"
    Comments = "แปล แก้ไข และพิมพ์อักษรเบรลล์ไทย"
}
foreach ($k in $props.Keys) { New-ItemProperty -Path $UninstallKey -Name $k -Value $props[$k] -PropertyType String -Force | Out-Null }
foreach ($k in @("NoModify", "NoRepair")) { New-ItemProperty -Path $UninstallKey -Name $k -Value 1 -PropertyType DWord -Force | Out-Null }
New-ItemProperty -Path $UninstallKey -Name EstimatedSize -Value $size -PropertyType DWord -Force | Out-Null
if (-not $NoShortcuts) {
    New-Shortcut (Join-Path $ProgramsDir "$UninstallName.lnk") $ps "ถอน Thai Braille Studio ออกจากเครื่อง (คำแก้และการตั้งค่ายังเก็บไว้)" $uninstallArgs
}
$done += "เมนูถอนการติดตั้ง (เมนูเริ่ม และ การตั้งค่า Windows → แอป)"
}

Write-Host ("ติดตั้งแล้ว: " + ($done -join "; "))
if ($Gui) { Show-Message ("ติดตั้ง Thai Braille Studio แล้ว`n`n" + ($done -join "`n") + "`n`nเปิด Word หรือ Notepad++ ใหม่เพื่อใช้รุ่นนี้") | Out-Null }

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
