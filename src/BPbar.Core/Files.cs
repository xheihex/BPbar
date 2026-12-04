// SPDX-License-Identifier: MIT
using System;
using System.IO;

namespace BPbar
{
    internal static class Files
    {
        public static readonly string ExecutablePath = GetExecutablePath();
        public static readonly string AppDir = Path.GetDirectoryName(ExecutablePath);
        public static readonly string Root = Path.GetDirectoryName(AppDir.TrimEnd(Path.DirectorySeparatorChar))
            ?? Path.GetPathRoot(AppDir);
        public static readonly string Runtime = Path.Combine(Root, "intermediates", "runtime");
        public static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");

        private static string GetExecutablePath()
        {
            // The Native AOT launcher runs the WinUI executable from a temporary directory.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length >= 3 && args[1] == "--bpbar-launcher" && Path.IsPathFullyQualified(args[2]))
                return args[2];
            return Environment.ProcessPath;
        }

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
