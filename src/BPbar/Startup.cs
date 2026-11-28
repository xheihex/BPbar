// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BPbar
{
    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "BPbar";
        private const string LegacyValueName = "FreeClipBattery";
        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                        return key != null && (key.GetValue(ValueName) as string) == Command;
                }
                catch (SecurityException e) { Files.Log("read startup: " + e.Message); return false; }
                catch (UnauthorizedAccessException e) { Files.Log("read startup: " + e.Message); return false; }
            }
        }
        private static string Command { get { return "\"" + Application.ExecutablePath + "\" --background"; } }
        public static void MigrateLegacy()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (key == null) return;
                string previous = key.GetValue(LegacyValueName) as string;
                string legacyCommand = "\"" + Path.Combine(Files.AppDir, "FreeClipBattery.exe") + "\" --background";
                if (previous != Command && previous != legacyCommand) return;
                if (key.GetValue(ValueName) != null && (key.GetValue(ValueName) as string) != Command) return;
                key.SetValue(ValueName, Command);
                key.DeleteValue(LegacyValueName, false);
            }
        }
        public static void Set(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(ValueName, Command); else key.DeleteValue(ValueName, false);
                string previous = key.GetValue(LegacyValueName) as string;
                if (previous == Command || previous == "\"" + Path.Combine(Files.AppDir, "FreeClipBattery.exe") + "\" --background")
                    key.DeleteValue(LegacyValueName, false);
            }
        }
    }
}
