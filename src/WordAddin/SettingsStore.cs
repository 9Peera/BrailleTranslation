using System.Collections.Generic;
using Microsoft.Win32;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin
{
    public static class SettingsStore
    {
        private const string OcrKeyName = "OcrApiKeyProtected";

        /// <summary>The Typhoon API key, kept encrypted for the current Windows user (DPAPI), never in plain text.</summary>
        public static string LoadOcrKey()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    var b64 = k?.GetValue(OcrKeyName) as string;
                    if (string.IsNullOrEmpty(b64)) return "";
                    var plain = System.Security.Cryptography.ProtectedData.Unprotect(System.Convert.FromBase64String(b64), null,
                        System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    return System.Text.Encoding.UTF8.GetString(plain);
                }
            }
            catch { return ""; }
        }

        public static void SaveOcrKey(string key)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                if (string.IsNullOrEmpty(key)) { k.DeleteValue(OcrKeyName, false); return; }
                var enc = System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(key), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser);
                k.SetValue(OcrKeyName, System.Convert.ToBase64String(enc), RegistryValueKind.String);
            }
        }

        public const string KeyPath = @"Software\ThaiBrailleStudio\Word";

        public static AddinSettings Load()
        {
            var d = new Dictionary<string, string>();
            using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
            {
                if (k != null)
                    foreach (var name in k.GetValueNames()) d[name] = System.Convert.ToString(k.GetValue(name));
            }
            return AddinSettings.FromDictionary(d);
        }

        public static void Save(AddinSettings s)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                foreach (var kv in s.ToDictionary()) k.SetValue(kv.Key, kv.Value ?? "", RegistryValueKind.String);
        }
    }
}
