// SPDX-License-Identifier: MIT
using System;
using System.IO;

namespace BPbar
{
    internal static class Files
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Root = Directory.GetParent(AppDir.TrimEnd(Path.DirectorySeparatorChar)).FullName;
        public static readonly string Runtime = Path.Combine(Root, "intermediates", "runtime");
        public static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");
        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Runtime);
                string log = Path.Combine(Runtime, "app.log");
                if (File.Exists(log) && new FileInfo(log).Length > 1024 * 1024)
                    File.Move(log, Path.Combine(Runtime, "app-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".log"));
                File.AppendAllText(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
            catch { }
        }
    }
}
