// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("BPbar")]
[assembly: System.Reflection.AssemblyProduct("BPbar")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]

namespace BPbar
{
    public sealed class Settings
    {
        internal const int MinPollSeconds = 15, MaxPollSeconds = 3600;
        public string EarbudAddress = "";
        public string KeyboardAddress = "";
        public int PollSeconds = 60;
        public bool SeparateIcons = true;
        public string Theme = "System";
        public bool HideDisconnected = false;
        public string[] RemovedDeviceAddresses = new string[0];

        public void Normalize()
        {
            PollSeconds = Math.Max(MinPollSeconds, Math.Min(PollSeconds, MaxPollSeconds));
            if (Theme != "Light" && Theme != "Dark") Theme = "System";
            if (RemovedDeviceAddresses == null) RemovedDeviceAddresses = new string[0];
        }

        internal Settings Copy() { return (Settings)MemberwiseClone(); }

        internal bool HasSamePreferences(Settings other)
        {
            return Theme == other.Theme && PollSeconds == other.PollSeconds
                && HideDisconnected == other.HideDisconnected && SeparateIcons == other.SeparateIcons;
        }
    }

    public sealed class DeviceValue
    {
        public string Name;
        public int? Percent;
        public bool Connected;
        // A shared Bluetooth link does not establish whether an individual earbud is live.
        public bool ConnectionKnown = true;
        public DateTime? ObservedUtc;
        public string Source;
        public string Status;
    }

    public sealed class Snapshot
    {
        public string Version = "1.3.0";
        public DateTime CheckedUtc;
        public string EarbudAddress;
        public string KeyboardAddress;
        public DeviceValue[] Values;
    }

    internal static class Files
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Root = Directory.GetParent(AppDir.TrimEnd(Path.DirectorySeparatorChar)).FullName;
        public static readonly string Runtime = Path.Combine(Root, "intermediates", "runtime");
        public static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        public static void Save(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, Json.Serialize(value), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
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

    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "BPbar";
        private const string LegacyValueName = "FreeClipBattery";
        public static bool Enabled
        {
            get { using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey)) return key != null && (key.GetValue(ValueName) as string) == Command; }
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

    internal static class Reader
    {
        public static Snapshot Read(Settings settings, CancellationToken? earbudRetry=null, CancellationToken? keyboardRetry=null)
        {
            CatalogDevice[] devices = BluetoothCatalog.List();
            if (String.IsNullOrWhiteSpace(settings.EarbudAddress))
            {
                CatalogDevice d = devices.FirstOrDefault(x => x.Name.IndexOf("FreeClip", StringComparison.OrdinalIgnoreCase) >= 0);
                if (d != null) settings.EarbudAddress = d.Address;
            }
            if (String.IsNullOrWhiteSpace(settings.KeyboardAddress))
            {
                CatalogDevice d = devices.FirstOrDefault(x => x.Name.IndexOf("K380", StringComparison.OrdinalIgnoreCase) >= 0);
                if (d != null) settings.KeyboardAddress = d.Address;
            }
            var huaweiTask = Task.Run(async () => {
                try
                {
                    if (String.IsNullOrWhiteSpace(settings.EarbudAddress)) return null;
                    string address=settings.EarbudAddress;
                    if(earbudRetry.HasValue)
                        return await ConnectionBatteryRead.Run(()=>HuaweiBattery.Query(address,6500,true),
                            h=>h!=null && h.LeftAvailable.HasValue && h.RightAvailable.HasValue,
                            ()=>ReadConnection(address),earbudRetry.Value).ConfigureAwait(false);
                    CatalogDevice earbud = devices.FirstOrDefault(x => String.Equals(BluetoothConnection.Normalize(x.Address),
                        BluetoothConnection.Normalize(address), StringComparison.OrdinalIgnoreCase));
                    if (earbud == null || !earbud.Connected)
                    {
                        if (earbud != null) HuaweiBattery.ObserveDisconnected(address);
                        return new HuaweiBatteryResult { ConnectionKnown=earbud != null, Status=earbud == null
                            ? "无法确认耳机已连接电脑，已跳过主动查询" : "耳机未连接电脑，已跳过主动查询" };
                    }
                    return HuaweiBattery.Query(address, 6500);
                }
                catch(Exception e) { return new HuaweiBatteryResult { Status="本轮读取失败："+e.Message }; }
            });
            var keyboardTask = Task.Run(async () => {
                string address=settings.KeyboardAddress;
                if(String.IsNullOrWhiteSpace(address)) return null;
                if(!keyboardRetry.HasValue) return ReadKeyboard(address);
                return await ConnectionBatteryRead.Run(()=>ReadKeyboard(address),
                    k=>k!=null && (k.Percent.HasValue || k.BatteryUnsupported),
                    ()=>ReadConnection(address),keyboardRetry.Value).ConfigureAwait(false);
            });
            Task.WaitAll(huaweiTask, keyboardTask);
            HuaweiBatteryResult huawei = huaweiTask.Result;
            // The keyboard read can outlast the earbud query. Recheck after both finish
            // so a detached PC link cannot revive a reading from the start of this round.
            if (huawei != null && huawei.Connected)
            {
                string status;
                bool? connected = BluetoothConnection.Read(settings.EarbudAddress, out status);
                if (connected != true)
                {
                    if (connected == false) HuaweiBattery.ObserveDisconnected(settings.EarbudAddress);
                    huawei = new HuaweiBatteryResult { ConnectionKnown=connected.HasValue, Status=status };
                }
            }
            return Compose(settings, devices, huawei, keyboardTask.Result);
        }
        private static bool? ReadConnection(string address)
        {
            string status;
            return BluetoothConnection.Read(address,out status);
        }
        private static KeyboardBatteryReading ReadKeyboard(string address)
        {
            try { return NativeKeyboardBattery.Read(address); }
            catch(Exception e) { return new KeyboardBatteryReading { Status="本轮读取失败："+e.Message,Source="读取异常" }; }
        }

        // Pure projection shared by live reads and deterministic single-ear tests.
        internal static Snapshot Compose(Settings settings, CatalogDevice[] devices, HuaweiBatteryResult h, KeyboardBatteryReading k)
        {
            devices = devices ?? new CatalogDevice[0];
            // The query's fresh state wins over the catalog captured before IO started.
            bool hc = h != null ? h.Connected : devices.Any(x => String.Equals(BluetoothConnection.Normalize(x.Address),
                BluetoothConnection.Normalize(settings.EarbudAddress), StringComparison.OrdinalIgnoreCase) && x.Connected);
            bool linkKnown = h == null || h.ConnectionKnown || h.Connected;
            string hs = h == null ? "未找到已配对的 FreeClip" : h.Status;
            DateTime? ht = hc && h != null && (h.Left.HasValue || h.Right.HasValue || h.Case.HasValue) ? (DateTime?)h.ObservedUtc : null;
            bool leftKnown = linkKnown && (!hc || (h != null && h.LeftAvailable.HasValue));
            bool rightKnown = linkKnown && (!hc || (h != null && h.RightAvailable.HasValue));
            bool leftConnected = hc && h != null && h.LeftAvailable == true;
            bool rightConnected = hc && h != null && h.RightAvailable == true;
            return new Snapshot
            {
                CheckedUtc = DateTime.UtcNow, EarbudAddress = settings.EarbudAddress, KeyboardAddress = settings.KeyboardAddress,
                Values = new[] {
                    new DeviceValue { Name="左耳", Percent=leftConnected && h != null ? h.Left : null, Connected=leftConnected, ConnectionKnown=leftKnown,
                        ObservedUtc=leftConnected && h != null && h.Left.HasValue ? ht : null, Source="Huawei RFCOMM",
                        Status=!linkKnown || !hc ? hs : !leftKnown ? "状态未知（未返回分耳状态）；"+hs : !leftConnected ? "未连接（设备本轮未上报）" : hs },
                    new DeviceValue { Name="右耳", Percent=rightConnected && h != null ? h.Right : null, Connected=rightConnected, ConnectionKnown=rightKnown,
                        ObservedUtc=rightConnected && h != null && h.Right.HasValue ? ht : null, Source="Huawei RFCOMM",
                        Status=!linkKnown || !hc ? hs : !rightKnown ? "状态未知（未返回分耳状态）；"+hs : !rightConnected ? "未连接（设备本轮未上报）" : hs },
                    new DeviceValue { Name="充电盒", Percent=hc && h != null ? h.Case : null, Connected=hc, ConnectionKnown=linkKnown, ObservedUtc=ht, Source="Huawei RFCOMM · 设备最近报告值", Status=hs },
                    new DeviceValue { Name="K380 键盘", Percent=k == null ? null : k.Percent, Connected=k != null && k.Connected,
                        ObservedUtc=k != null && k.Percent.HasValue ? (DateTime?)k.ObservedUtc : null, Source=k == null ? "" : k.Source,
                        Status=k == null ? "未找到已配对的 K380" : k.Status }
                }
            };
        }
        public static Snapshot Failure(Settings settings, string error)
        {
            return new Snapshot { CheckedUtc=DateTime.UtcNow,EarbudAddress=settings.EarbudAddress,KeyboardAddress=settings.KeyboardAddress,
                Values=new[] { "左耳", "右耳", "充电盒", "K380 键盘" }.Select(x=>new DeviceValue { Name=x,Status="本轮读取失败："+error,Source="未知" }).ToArray() };
        }
    }

    public sealed class CatalogDevice { public string Name; public string Address; public bool Connected; }
    internal static class BluetoothCatalog
    {
        internal static Guid FindContainer(string address)
        {
            using(RegistryKey root=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\BTHENUM\Dev_"+address))
            {
                if(root==null) return Guid.Empty;
                foreach(string child in root.GetSubKeyNames())
                    using(RegistryKey key=root.OpenSubKey(child))
                    {
                        Guid value;
                        if(key!=null && Guid.TryParse(Convert.ToString(key.GetValue("ContainerID")),out value)) return value;
                    }
            }
            return Guid.Empty;
        }

        [StructLayout(LayoutKind.Sequential)] private struct Search { public int Size; [MarshalAs(UnmanagedType.Bool)] public bool Authenticated; [MarshalAs(UnmanagedType.Bool)] public bool Remembered; [MarshalAs(UnmanagedType.Bool)] public bool Unknown; [MarshalAs(UnmanagedType.Bool)] public bool Connected; [MarshalAs(UnmanagedType.Bool)] public bool Inquiry; public byte Timeout; public IntPtr Radio; }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] private struct Info { public int Size; public ulong Address; public uint Class; [MarshalAs(UnmanagedType.Bool)] public bool Connected; [MarshalAs(UnmanagedType.Bool)] public bool Remembered; [MarshalAs(UnmanagedType.Bool)] public bool Authenticated; public SystemTime LastSeen; public SystemTime LastUsed; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=248)] public string Name; }
        [StructLayout(LayoutKind.Sequential)] private struct SystemTime { public ushort Year,Month,DayOfWeek,Day,Hour,Minute,Second,Milliseconds; }
        [DllImport("bthprops.cpl", CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr BluetoothFindFirstDevice(ref Search search, ref Info info);
        [DllImport("bthprops.cpl", CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool BluetoothFindNextDevice(IntPtr find, ref Info info);
        [DllImport("bthprops.cpl")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool BluetoothFindDeviceClose(IntPtr find);
        public static CatalogDevice[] List()
        {
            var result=new List<CatalogDevice>();
            // Enumerate only Windows' known devices; never perform a radio inquiry.
            Search search=new Search { Size=Marshal.SizeOf(typeof(Search)), Authenticated=true, Remembered=true, Connected=true, Inquiry=false };
            Info info=new Info { Size=Marshal.SizeOf(typeof(Info)) };
            IntPtr find=BluetoothFindFirstDevice(ref search,ref info);
            if(find==IntPtr.Zero) return result.ToArray();
            try { do { result.Add(new CatalogDevice { Name=info.Name??"",Address=info.Address.ToString("X12"),Connected=info.Connected }); info.Size=Marshal.SizeOf(typeof(Info)); } while(BluetoothFindNextDevice(find,ref info)); }
            finally { BluetoothFindDeviceClose(find); }
            return result.ToArray();
        }
    }

    internal static class Program
    {
        [STAThread] public static int Main(string[] args)
        {
            bool listDevices=args.Contains("--devices"), readSnapshot=args.Contains("--snapshot");
            try
            {
                if(listDevices) { Files.Save(Path.Combine(Files.Runtime,"devices.json"),BluetoothCatalog.List()); return 0; }
                if(readSnapshot)
                {
                    Settings settings; try { settings=Files.Json.Deserialize<Settings>(File.ReadAllText(Files.SettingsFile)); } catch { settings=new Settings(); }
                    var snapshot=Reader.Read(settings??new Settings()); Files.Save(Path.Combine(Files.Runtime,"latest.json"),snapshot); Files.Save(Files.SettingsFile,settings); return snapshot.Values.All(x=>x.Percent.HasValue)?0:2;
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
