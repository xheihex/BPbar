// Read-only Logitech K380 battery queries over its vendor-defined HID++ collection.
// Protocol references: Logitech HID++ 2.0 feature 0x0000/0x1000;
// https://github.com/Logitech/cpg-docs/tree/master/hidpp20
// https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py
// No keyboard/consumer input collections are opened for reading.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BPbar
{
    public sealed class KeyboardBatteryReading
    {
        public string Name = "Logitech K380";
        public string Address;
        public int? Percent;
        public bool Connected;
        public bool BatteryUnsupported;
        public string Source = "无可用电量";
        public string Status;
        public DateTime ObservedUtc;
    }

    public static class NativeKeyboardBattery
    {
        static readonly object Gate = new object();
        static readonly IntPtr Invalid = new IntPtr(-1);
        const uint ReadAccess = 0x80000000, WriteAccess = 0x40000000;
        const uint OverlappedFlag = 0x40000000;
        static readonly DEVPROPKEY BatteryKey = new DEVPROPKEY("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
        static readonly DEVPROPKEY ContainerKey = new DEVPROPKEY("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2);

        public static KeyboardBatteryReading Read(string address)
        {
            lock (Gate)
            {
                KeyboardBatteryReading result = new KeyboardBatteryReading();
                result.Address = Normalize(address);
                BLUETOOTH_DEVICE_INFO info = new BLUETOOTH_DEVICE_INFO();
                info.dwSize = (uint)Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO));
                ulong numericAddress;
                if (!ulong.TryParse(result.Address, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out numericAddress))
                { result.Status = "蓝牙地址无效"; return result; }
                info.Address = numericAddress;
                uint error = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
                if (error != 0) { result.Status = "无法查询键盘连接状态：" + error; return result; }
                result.Connected = info.fConnected;
                if (!string.IsNullOrEmpty(info.Name)) result.Name = info.Name;
                if (!result.Connected) { result.Status = "未连接"; return result; }
                Guid container = FindContainer(result.Address);
                int? pnp = ReadPnpBattery(result.Address, container);
                if (pnp.HasValue)
                {
                    result.Percent = pnp; result.Source = "Windows 设备电量（可能为系统缓存）";
                    result.Status = "已连接"; result.ObservedUtc = DateTime.UtcNow; return result;
                }
                List<HidEndpoint> endpoints = EnumerateHid(container);
                // K380 responds on its long vendor collection. Short queries can return
                // on another collection, so prefer the self-contained long transport.
                endpoints.Sort(delegate(HidEndpoint a, HidEndpoint b)
                { return b.Caps.OutputReportByteLength.CompareTo(a.Caps.OutputReportByteLength); });
                string lastError = "未找到可访问的厂商 HID++ 接口";
                bool batteryFeatureFound = false;
                foreach (HidEndpoint endpoint in endpoints)
                {
                    if (endpoint.Caps.UsagePage < 0xFF00) continue;
                    if (endpoint.Caps.InputReportByteLength < 7 || endpoint.Caps.OutputReportByteLength < 7) continue;
                    try
                    {
                        using (SafeFileHandle handle = CreateFile(endpoint.Path, ReadAccess | WriteAccess,
                            3, IntPtr.Zero, 3, OverlappedFlag, IntPtr.Zero))
                        {
                            if (handle.IsInvalid) { lastError = "HID++ 接口访问失败：" + Marshal.GetLastWin32Error(); continue; }
                            byte[] feature = Request(handle, endpoint.Caps, 0, 0, new byte[] { 0x10, 0, 0 });
                            if (feature == null || feature.Length < 7)
                            { lastError = "键盘未响应电量功能查询（可能休眠）"; continue; }
                            if (feature[4] == 0)
                            {
                                // A matching GetFeature reply with root's index means 0x1000 is absent.
                                result.BatteryUnsupported = true;
                                continue;
                            }
                            batteryFeatureFound = true;
                            byte[] battery = Request(handle, endpoint.Caps, feature[4], 0, new byte[3]);
                            if (battery == null || battery.Length < 7 || battery[4] > 100)
                            { lastError = "键盘未返回有效电量"; continue; }
                            result.Percent = battery[4];
                            result.BatteryUnsupported = false;
                            result.Source = "Logitech HID++ 2.0 0x1000（设备档位）";
                            result.Status = battery[5] <= 100 ? "已连接；下一档 " + battery[5] + "%" : "已连接；设备档位电量";
                            result.ObservedUtc = DateTime.UtcNow;
                            return result;
                        }
                    }
                    catch (Exception ex) { lastError = ex.Message; }
                }
                result.BatteryUnsupported = result.BatteryUnsupported && !batteryFeatureFound;
                result.Status = result.BatteryUnsupported ? "键盘报告不支持电量读取" : lastError;
                return result;
            }
        }

        public static string Diagnose(string address)
        {
            StringBuilder text = new StringBuilder();
            Guid container = FindContainer(Normalize(address));
            text.AppendLine("Container: " + container);
            foreach (HidEndpoint endpoint in EnumerateHid(container))
                text.AppendLine(string.Format("usage={0:X4}:{1:X4} in={2} out={3} feature={4} path={5}",
                    endpoint.Caps.UsagePage, endpoint.Caps.Usage, endpoint.Caps.InputReportByteLength,
                    endpoint.Caps.OutputReportByteLength, endpoint.Caps.FeatureReportByteLength, endpoint.Path));
            KeyboardBatteryReading r = Read(address);
            text.AppendLine(string.Format("name={0}; connected={1}; percent={2}; source={3}; status={4}; observed={5:o}",
                r.Name, r.Connected, r.Percent, r.Source, r.Status, r.ObservedUtc));
            return text.ToString();
        }

        static string Normalize(string address)
        { return (address ?? "").Replace(":", "").Replace("-", "").Trim().ToUpperInvariant(); }

        static Guid FindContainer(string address)
        {
            using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\BTHENUM\Dev_" + address))
            {
                if (root == null) return Guid.Empty;
                foreach (string child in root.GetSubKeyNames())
                    using (RegistryKey key = root.OpenSubKey(child))
                    {
                        Guid value;
                        if (Guid.TryParse(Convert.ToString(key.GetValue("ContainerID")), out value)) return value;
                    }
            }
            return Guid.Empty;
        }

        static int? ReadPnpBattery(string address, Guid container)
        {
            IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 6);
            if (set == Invalid) return null;
            try
            {
                SP_DEVINFO_DATA data = new SP_DEVINFO_DATA(); data.cbSize = Marshal.SizeOf(data);
                for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref data); ++index)
                {
                    byte[] id = ReadProperty(set, ref data, ContainerKey);
                    if (container == Guid.Empty || id == null || id.Length != 16 || new Guid(id) != container) continue;
                    byte[] battery = ReadProperty(set, ref data, BatteryKey);
                    if (battery != null && battery.Length > 0 && battery[0] <= 100) return battery[0];
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        static byte[] ReadProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
        {
            uint type, required; byte[] buffer = new byte[1024];
            if (!SetupDiGetDeviceProperty(set, ref data, ref key, out type, buffer, (uint)buffer.Length, out required, 0)) return null;
            Array.Resize(ref buffer, (int)required); return buffer;
        }

        sealed class HidEndpoint { public string Path; public HIDP_CAPS Caps; }
        static List<HidEndpoint> EnumerateHid(Guid container)
        {
            List<HidEndpoint> endpoints = new List<HidEndpoint>();
            // Refuse an ambiguous identity rather than open another user's keyboard collection.
            if (container == Guid.Empty) return endpoints;
            Guid hidGuid; HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevsHid(ref hidGuid, null, IntPtr.Zero, 18);
            if (set == Invalid) return endpoints;
            try
            {
                SP_DEVICE_INTERFACE_DATA iface = new SP_DEVICE_INTERFACE_DATA(); iface.cbSize = Marshal.SizeOf(iface);
                for (uint index = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref iface); ++index)
                {
                    uint required; SP_DEVINFO_DATA data = new SP_DEVINFO_DATA(); data.cbSize = Marshal.SizeOf(data);
                    SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out required, ref data);
                    IntPtr detail = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref iface, detail, required, out required, ref data)) continue;
                        byte[] id = ReadProperty(set, ref data, ContainerKey);
                        if (id == null || id.Length != 16 || new Guid(id) != container) continue;
                        string path = Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
                        using (SafeFileHandle handle = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                        {
                            if (handle.IsInvalid) continue;
                            HIDD_ATTRIBUTES attrs = new HIDD_ATTRIBUTES(); attrs.Size = Marshal.SizeOf(attrs);
                            if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != 0x046D || attrs.ProductID != 0xB342) continue;
                            IntPtr prep;
                            if (!HidD_GetPreparsedData(handle, out prep)) continue;
                            try
                            {
                                HIDP_CAPS caps;
                                if (HidP_GetCaps(prep, out caps) >= 0) endpoints.Add(new HidEndpoint { Path = path, Caps = caps });
                            }
                            finally { HidD_FreePreparsedData(prep); }
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return endpoints;
        }

        static byte[] Request(SafeFileHandle handle, HIDP_CAPS caps, byte feature, byte function, byte[] args)
        {
            // All operations are GETs. The software-id nibble identifies our responses.
            byte[] packet = new byte[caps.OutputReportByteLength];
            packet[0] = caps.OutputReportByteLength >= 20 ? (byte)0x11 : (byte)0x10;
            packet[1] = 0xFF; packet[2] = feature; packet[3] = (byte)((function << 4) | 0x0B);
            Array.Copy(args, 0, packet, 4, Math.Min(3, args.Length));
            if (!Transfer(handle, packet, false, 1200)) return null;
            Stopwatch deadline = Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < 1500)
            {
                byte[] response = new byte[caps.InputReportByteLength];
                if (!Transfer(handle, response, true, (int)(1500 - deadline.ElapsedMilliseconds))) return null;
                if (response.Length < 7 || (response[0] != 0x10 && response[0] != 0x11)) continue;
                if (response[1] != 0xFF) continue;
                if (response[2] == feature && response[3] == packet[3]) return response;
                // HID++ 2.0 error message corresponding to this query.
                if (response[2] == 0xFF && response[3] == feature && response[4] == packet[3]) return null;
            }
            return null;
        }

        static bool Transfer(SafeFileHandle handle, byte[] buffer, bool read, int timeout)
        {
            IntPtr evt = CreateEvent(IntPtr.Zero, true, false, null);
            if (evt == IntPtr.Zero) throw new Win32Exception();
            NativeOverlapped operation = new NativeOverlapped(); operation.EventHandle = evt;
            IntPtr native = Marshal.AllocHGlobal(Marshal.SizeOf(operation));
            GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                Marshal.StructureToPtr(operation, native, false);
                uint count;
                bool immediate = read ? ReadFile(handle, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out count, native)
                                      : WriteFile(handle, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out count, native);
                if (!immediate && Marshal.GetLastWin32Error() != 997) return false;
                if (!immediate && WaitForSingleObject(evt, (uint)Math.Max(1, timeout)) != 0)
                {
                    CancelIoEx(handle, native);
                    // Drain cancellation before freeing memory touched by the kernel.
                    GetOverlappedResult(handle, native, out count, true);
                    return false;
                }
                return GetOverlappedResult(handle, native, out count, true) && count >= 7;
            }
            finally { pinned.Free(); Marshal.FreeHGlobal(native); CloseHandle(evt); }
        }

        [StructLayout(LayoutKind.Sequential)] struct DEVPROPKEY { public Guid fmtid; public uint pid; public DEVPROPKEY(string id, uint p) { fmtid = new Guid(id); pid = p; } }
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public uint Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
        [StructLayout(LayoutKind.Sequential)] struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }
        [StructLayout(LayoutKind.Sequential)] struct NativeOverlapped { public UIntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr EventHandle; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct BLUETOOTH_DEVICE_INFO
        {
            public uint dwSize; public ulong Address; public uint Class;
            [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
            [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
            [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LastSeen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
        }
        [DllImport("BluetoothAPIs.dll")] static extern uint BluetoothGetDeviceInfo(IntPtr radio, ref BLUETOOTH_DEVICE_INFO info);
        [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr SetupDiGetClassDevs(IntPtr guid, string enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", EntryPoint="SetupDiGetClassDevsW", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr SetupDiGetClassDevsHid(ref Guid guid, string enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr data, ref Guid guid, uint index, ref SP_DEVICE_INTERFACE_DATA iface);
        [DllImport("setupapi.dll", EntryPoint="SetupDiGetDeviceInterfaceDetailW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA iface, IntPtr detail, uint size, out uint required, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", EntryPoint="SetupDiGetDevicePropertyW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buffer, uint size, out uint required, uint flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HIDD_ATTRIBUTES attributes);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint size, out uint count, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool WriteFile(SafeFileHandle handle, IntPtr buffer, uint size, out uint count, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out uint count, bool wait);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateEvent(IntPtr security, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    }
}
