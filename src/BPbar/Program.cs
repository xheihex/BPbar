// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("BPbar")]
[assembly: System.Reflection.AssemblyProduct("BPbar")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]

namespace BPbar
{
    internal static class Program
    {
        [STAThread] public static int Main(string[] args)
        {
            bool listDevices=args.Contains("--devices"), readSnapshot=args.Contains("--snapshot");
            try
            {
                if(listDevices) { JsonFiles.Save(Path.Combine(Files.Runtime,"devices.json"),BluetoothCatalog.List()); return 0; }
                if(readSnapshot)
                {
                    Settings settings = JsonFiles.ReadSettings();
                    Snapshot snapshot = Reader.Read(settings ?? new Settings());
                    JsonFiles.SaveSnapshot(snapshot);
                    JsonFiles.SaveSettings(settings);
                    return snapshot.Values.All(x => x.Percent.HasValue) ? 0 : 2;
                }
                bool created; using(var singleton=new Mutex(true,@"Local\FreeClipBattery-V1",out created))
                {
                    if(!created)
                    {
                        try { using(var signal=EventWaitHandle.OpenExisting(args.Contains("--settings") ? @"Local\FreeClipBattery-Settings" : @"Local\FreeClipBattery-Show")) signal.Set(); }
                        catch { MessageBox.Show("BPbar 已在运行，请单击通知区域的 BPbar 图标。", "BPbar"); }
                        return 0;
                    }
                    Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                    AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
                    var ui=new System.Windows.Application { ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown };
                    TrayApp tray=null;
                    ui.Startup+=(s,e)=>tray=new TrayApp(args.Contains("--background"),args.Contains("--settings"));
                    try { ui.Run(); } finally { if(tray!=null) tray.Dispose(); }
                    singleton.ReleaseMutex();
                }
                return 0;
            }
            catch(Exception e) { Files.Log(e.ToString()); if(!listDevices && !readSnapshot) MessageBox.Show(e.Message,"BPbar 启动失败"); return 1; }
        }
    }
}
