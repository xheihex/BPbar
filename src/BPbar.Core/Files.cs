// SPDX-License-Identifier: MIT
using System;
using System.IO;

namespace BPbar
{
    internal static class Files
    {
        // The executable directory is independent of the working directory and any bundle cache.
        public static readonly string AppDir = Path.GetDirectoryName(Environment.ProcessPath);
        public static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");
#if BPBAR_PORTABLE
        public static void Log(string message) => System.Diagnostics.Trace.WriteLine(message);
#else
        public static readonly string Root = Path.GetDirectoryName(AppDir.TrimEnd(Path.DirectorySeparatorChar))
            ?? Path.GetPathRoot(AppDir);
        public static readonly string Runtime = Path.Combine(Root, "intermediates", "runtime");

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
#endif
    }
}
