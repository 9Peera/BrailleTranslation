# Loads the Notepad++ plugin DLL the way Notepad++ does (exports, setInfo, getFuncsArray) without Notepad++.
# Run with a PowerShell of the same bitness as the DLL.
param([Parameter(Mandatory = $true)][string]$Dll)
$ErrorActionPreference = "Stop"
$path = (Resolve-Path $Dll).Path.Replace("\", "\\")
$name = "NppProbe" + [Guid]::NewGuid().ToString("N").Substring(0, 8)
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class $name {
  [StructLayout(LayoutKind.Sequential)] public struct NppData { public IntPtr Npp, Main, Second; }
  [DllImport("$path", CallingConvention = CallingConvention.Cdecl)] public static extern int isUnicode();
  [DllImport("$path", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr getName();
  [DllImport("$path", CallingConvention = CallingConvention.Cdecl)] public static extern void setInfo(NppData d);
  [DllImport("$path", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr getFuncsArray(ref int n);
}
"@
$t = [Type]$name
if ($t::isUnicode() -ne 1) { throw "isUnicode" }
$n = [Runtime.InteropServices.Marshal]::PtrToStringUni($t::getName())
if ($n -ne "Thai Braille Studio") { throw "getName: $n" }
$t::setInfo((New-Object "$name+NppData"))
$count = 0
$items = $t::getFuncsArray([ref]$count)
if ($count -ne 13) { throw "getFuncsArray count $count" }
$first = [Runtime.InteropServices.Marshal]::PtrToStringUni($items)
if ($first.Length -lt 5 -or [int]$first[0] -ne 0x0E41) { throw "first menu item name" }
Write-Host ("ok  Notepad++ plugin " + [IntPtr]::Size * 8 + "-bit: " + $n + ", " + $count + " commands")
