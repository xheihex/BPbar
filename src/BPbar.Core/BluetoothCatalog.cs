// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BPbar
{
    public sealed class CatalogDevice
    {
        public string Name;
        public string Address;
        public bool Connected;
        public uint ClassOfDevice;
        // Audio/video major class, then wearable headset, hands-free, or headphones.
        internal bool IsHeadset => ((ClassOfDevice >> 8) & 31) == 4 && ((ClassOfDevice >> 2) & 63) is 1 or 2 or 6;
    }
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
            Search search=new Search { Size=Marshal.SizeOf<Search>(), Authenticated=true, Remembered=true, Connected=true, Inquiry=false };
            Info info=new Info { Size=Marshal.SizeOf<Info>() };
            IntPtr find=BluetoothFindFirstDevice(ref search,ref info);
            if(find==IntPtr.Zero) return result.ToArray();
            try { do { result.Add(new CatalogDevice { Name=info.Name??"",Address=info.Address.ToString("X12"),Connected=info.Connected,ClassOfDevice=info.Class }); info.Size=Marshal.SizeOf<Info>(); } while(BluetoothFindNextDevice(find,ref info)); }
            finally { BluetoothFindDeviceClose(find); }
            return result.ToArray();
        }
    }
}
