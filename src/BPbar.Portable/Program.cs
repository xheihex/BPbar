// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace BPbar.Portable;

internal static class Program
{
    private const string InstanceName = @"Local\FreeClipBattery-V1";
    internal const string ShowSignal = @"Local\FreeClipBattery-Show";
    internal const string SettingsSignal = @"Local\FreeClipBattery-Settings";

    [STAThread]
    public static int Main(string[] args)
    {
        bool listDevices = args.Contains("--devices");
        bool readSnapshot = args.Contains("--snapshot");
        try
        {
            if (listDevices)
            {
                PortableJson.SaveDevices(BluetoothCatalog.List());
                return 0;
            }
            if (readSnapshot)
            {
                Settings settings = PortableJson.ReadSettings();
                settings.Normalize();
                Snapshot snapshot = Reader.Read(settings);
                PortableJson.SaveSnapshot(snapshot);
                return snapshot.Values.All(value => value.Percent.HasValue) ? 0 : 2;
            }

            bool openSettings = args.Contains("--settings");
            using var instance = new Mutex(true, InstanceName, out bool firstInstance);
            if (!firstInstance)
            {
                SignalExistingInstance(openSettings ? SettingsSignal : ShowSignal);
                return 0;
            }

            try
            {
                using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
                using var settings = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsSignal);
                using var application = new PortableApplication();
                application.Run(args.Contains("--background"), openSettings, show, settings);
            }
            finally { instance.ReleaseMutex(); }
            return 0;
        }
        catch (Exception error)
        {
            Files.Log(error.ToString());
            if (!listDevices && !readSnapshot) MessageBox(IntPtr.Zero, error.Message, "BPbar 启动失败", 0x10);
            return 1;
        }
    }

    private static void SignalExistingInstance(string name)
    {
        // The first process creates its events before initializing its windows.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(name, out EventWaitHandle signal))
            {
                using (signal) signal.Set();
                return;
            }
            Thread.Sleep(25);
        }
        MessageBox(IntPtr.Zero, "BPbar 已在运行，请单击通知区域的 BPbar 图标。", "BPbar", 0x40);
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string title, uint type);
}
