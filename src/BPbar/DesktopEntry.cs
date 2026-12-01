// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace BPbar
{
    internal static class DesktopEntry
    {
        internal const string ShowSignal = @"Local\FreeClipBattery-Show";
        internal const string SettingsSignal = @"Local\FreeClipBattery-Settings";

        public static int Run(string[] args, Action<bool, bool> runUi)
        {
            bool listDevices = args.Contains("--devices"), readSnapshot = args.Contains("--snapshot");
            try
            {
                if (listDevices)
                {
                    JsonFiles.Save(Path.Combine(Files.Runtime, "devices.json"), BluetoothCatalog.List());
                    return 0;
                }
                if (readSnapshot)
                {
                    Settings settings = JsonFiles.ReadSettings();
                    Snapshot snapshot = Reader.Read(settings);
                    JsonFiles.SaveSnapshot(snapshot);
                    JsonFiles.SaveSettings(settings);
                    return snapshot.Values.All(x => x.Percent.HasValue) ? 0 : 2;
                }

                bool created, openSettings = args.Contains("--settings");
                using (var singleton = new Mutex(true, @"Local\FreeClipBattery-V1", out created))
                {
                    if (!created)
                    {
                        try
                        {
                            using (var signal = EventWaitHandle.OpenExisting(openSettings ? SettingsSignal : ShowSignal))
                                signal.Set();
                        }
                        catch { MessageBox.Show("BPbar 已在运行，请单击通知区域的 BPbar 图标。", "BPbar"); }
                        return 0;
                    }

                    try { runUi(args.Contains("--background"), openSettings); }
                    finally { singleton.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception e)
            {
                Files.Log(e.ToString());
                if (!listDevices && !readSnapshot) MessageBox.Show(e.Message, "BPbar 启动失败");
                return 1;
            }
        }
    }
}
