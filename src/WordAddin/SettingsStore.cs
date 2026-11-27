using System.Collections.Generic;
using Microsoft.Win32;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin
{
    public static class SettingsStore
    {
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
