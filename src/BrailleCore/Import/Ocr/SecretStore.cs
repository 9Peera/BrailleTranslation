using System.Runtime.InteropServices;
using System.Text;

namespace ThaiBraille.Core.Import.Ocr;

/// <summary>
/// The Typhoon API key, stored once for every program (Thai Braille Studio, Word, Notepad++, NVDA, tbs).
/// Windows: encrypted with DPAPI for the current Windows user, in HKCU\Software\ThaiBrailleStudio\Word
/// (value OcrApiKeyProtected — the same place the Studio settings dialog writes). Other systems: a file only the
/// user can read (mode 600) in the OCR folder.
/// </summary>
public static class SecretStore
{
    private const string KeyPath = @"Software\ThaiBrailleStudio\Word";
    private const string ValueName = "OcrApiKeyProtected";
    private static string FilePath => Path.Combine(OcrUpdater.Root, "typhoon-api-key");

    public static string? LoadTyphoonKey()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath);
                if (k?.GetValue(ValueName) is not string b64 || b64.Length == 0) return null;
                var plain = Dpapi(Convert.FromBase64String(b64), protect: false);
                return plain == null ? null : Encoding.UTF8.GetString(plain);
            }
            return File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : null;
        }
        catch { return null; }
    }

    public static void SaveTyphoonKey(string? key)
    {
        key = key?.Trim();
        if (OperatingSystem.IsWindows())
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath);
            if (string.IsNullOrEmpty(key)) { k.DeleteValue(ValueName, false); return; }
            var enc = Dpapi(Encoding.UTF8.GetBytes(key), protect: true) ?? throw new InvalidOperationException("Windows เข้ารหัส API key ไม่ได้");
            k.SetValue(ValueName, Convert.ToBase64String(enc), Microsoft.Win32.RegistryValueKind.String);
            return;
        }
        if (string.IsNullOrEmpty(key)) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
        Directory.CreateDirectory(OcrUpdater.Root);
        File.WriteAllText(FilePath, key);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public static bool HasTyphoonKey => !string.IsNullOrEmpty(LoadTyphoonKey());

    // ---- DPAPI (crypt32), the same format .NET's ProtectedData uses for DataProtectionScope.CurrentUser

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    private static byte[]? Dpapi(byte[] data, bool protect)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
            var output = new Blob();
            const int UiForbidden = 0x1;
            bool ok = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
            if (!ok) return null;
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            LocalFree(output.Data);
            return result;
        }
        finally { handle.Free(); }
    }
}
