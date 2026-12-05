// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Aprillz.MewUI;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace BPbar.MewUI;

internal static class Program
{
    private const string Instance = @"Local\FreeClipBattery-V1";
    internal const string ShowEvent = @"Local\FreeClipBattery-Show";
    internal const string SettingsEvent = @"Local\FreeClipBattery-Settings";

    [STAThread]
    public static int Main(string[] args)
    {
        bool smoke = args.Contains("--smoke");
        bool demo = smoke || args.Contains("--demo");
        bool openSettings = args.Contains("--settings");
        bool diagnostic = args.Contains("--devices") || args.Contains("--snapshot");
        try
        {
            if (args.Contains("--devices"))
            {
                JsonFiles.SaveDevices(BluetoothCatalog.List());
                return 0;
            }
            if (args.Contains("--snapshot"))
            {
                var snapshot = Reader.Read(JsonFiles.ReadSettings());
                JsonFiles.SaveSnapshot(snapshot);
                return snapshot.Values.Any(v => DisplayModel.HasLiveBattery(v)) ? 0 : 2;
            }

            using var mutex = new Mutex(true, demo ? null : Instance, out bool first);
            if (!first) return Signal(openSettings ? SettingsEvent : ShowEvent);
            try
            {
                using var show = new EventWaitHandle(false, EventResetMode.AutoReset, demo ? null : ShowEvent);
                using var settings = new EventWaitHandle(false, EventResetMode.AutoReset, demo ? null : SettingsEvent);
                Win32Platform.Register();
                Direct2DBackend.Register();
                DesktopHost host = null;
                try
                {
                    Application.Run(() =>
                    {
                        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                        host = new DesktopHost(demo);
                        host.Start(show, settings, args.Contains("--background"), openSettings, smoke);
                    });
                    return smoke && host?.SmokePassed != true ? 3 : 0;
                }
                finally { host?.Dispose(); }
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e)
        {
            if (!demo) Files.Log(e.ToString());
            Console.Error.WriteLine(e);
            if (!diagnostic && !smoke) DesktopNative.ShowError(e.Message);
            return 1;
        }
    }

    private static int Signal(string name)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(name, out var signal))
            {
                using (signal) signal.Set();
                return 0;
            }
            Thread.Sleep(25);
        }
        DesktopNative.ShowError("BPbar 已在运行，请单击通知区域的 BPbar 图标。");
        return 1;
    }
}
