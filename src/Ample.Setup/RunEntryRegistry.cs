using System;
using Ample.Hub.Core;
using Microsoft.Win32;

namespace Ample.Setup
{
    /// <summary>The HKCU Run value of the tray hub (src/Ample.Hub/Program.cs RunKey and RunName: keep the two in step); the rule is RunEntryPolicy.</summary>
    internal sealed class RunEntryRegistry : IRunEntryStore
    {
        private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string RunName = "AMPLE Hub";

        public string Read()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false)) return key == null ? null : key.GetValue(RunName) as string;
        }

        public void Write(string value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey)) key.SetValue(RunName, value);
        }

        public void Delete()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (key != null) key.DeleteValue(RunName, false);
        }
    }
}
