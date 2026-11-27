// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar
{
    internal enum ReconnectStatus { Idle, Connecting, Failed, Connected }

    internal static class BluetoothReconnect
    {
        public static async Task<bool> TryConnect(string address, bool audioDevice, CancellationToken cancellation)
        {
            ulong value;
            string status;
            bool paired;
            if(address.Length!=12 || !UInt64.TryParse(address,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out value))
                return false;
            bool? connected=BluetoothConnection.Read(value,out status,out paired);
            if(!paired) return false;
            if(connected==true) return true;

            cancellation.ThrowIfCancellationRequested();
            if(audioDevice)
                BluetoothAudioReconnect.Request(address,cancellation);
            else
            {
                // Windows' HID driver owns the keyboard connection. A remote SDP query
                // pages the paired keyboard, then lets the driver/keyboard reconnect.
                try { PageKeyboard(value); }
                catch(SocketException e) { Files.Log("keyboard reconnect SDP: "+e.NativeErrorCode); }
            }

            // The radio request and the resulting link are separate. In particular,
            // the temporary SDP connection must have closed before we sample the link.
            var elapsed=Stopwatch.StartNew();
            await Task.Delay(audioDevice ? 500 : 2000,cancellation).ConfigureAwait(false);
            bool previouslyConnected=false;
            do
            {
                bool linked=BluetoothConnection.Read(value,out status)==true;
                if(linked && previouslyConnected) return true;
                previouslyConnected=linked;
                await Task.Delay(1000,cancellation).ConfigureAwait(false);
            } while(elapsed.ElapsedMilliseconds<12000);
            return false;
        }

        private static void PageKeyboard(ulong address)
        {
            const int bluetoothNamespace=16, flushCache=0x1000;
            IntPtr startupData=Marshal.AllocHGlobal(512);
            IntPtr service=IntPtr.Zero;
            bool started=false;
            try
            {
                int result=WSAStartup(0x0202,startupData);
                if(result!=0) throw new SocketException(result);
                started=true;
                var endpoint=new BluetoothAddress { Family=32,Address=address };
                var context=new StringBuilder(40);
                int characters=context.Capacity;
                if(WSAAddressToStringW(ref endpoint,Marshal.SizeOf(typeof(BluetoothAddress)),IntPtr.Zero,context,ref characters)!=0)
                    throw new SocketException(WSAGetLastError());

                service=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Guid)));
                Marshal.StructureToPtr(new Guid("00001124-0000-1000-8000-00805F9B34FB"),service,false);
                var query=new ServiceQuery {
                    Size=Marshal.SizeOf(typeof(ServiceQuery)), ServiceClass=service,
                    Namespace=bluetoothNamespace, Context=context.ToString()
                };
                IntPtr lookup;
                if(WSALookupServiceBeginW(ref query,flushCache,out lookup)!=0)
                    throw new SocketException(WSAGetLastError());
                WSALookupServiceEnd(lookup);
            }
            finally
            {
                if(started) WSACleanup();
                Marshal.FreeHGlobal(service);
                Marshal.FreeHGlobal(startupData);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack=1)]
        private struct BluetoothAddress
        {
            public ushort Family;
            public ulong Address;
            public Guid ServiceClass;
            public uint Port;
        }

        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        private struct ServiceQuery
        {
            public int Size;
            public IntPtr ServiceName, ServiceClass, Version, Comment;
            public int Namespace;
            public IntPtr Provider;
            [MarshalAs(UnmanagedType.LPWStr)] public string Context;
            public int ProtocolCount;
            public IntPtr Protocols, QueryString;
            public int AddressCount;
            public IntPtr Addresses;
            public int OutputFlags;
            public IntPtr Blob;
        }

        [DllImport("ws2_32.dll")] private static extern int WSAStartup(ushort version,IntPtr data);
        [DllImport("ws2_32.dll")] private static extern int WSACleanup();
        [DllImport("ws2_32.dll")] private static extern int WSAGetLastError();
        [DllImport("ws2_32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern int WSAAddressToStringW(ref BluetoothAddress address,int size,IntPtr protocol,StringBuilder text,ref int characters);
        [DllImport("ws2_32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern int WSALookupServiceBeginW(ref ServiceQuery query,int flags,out IntPtr handle);
        [DllImport("ws2_32.dll")] private static extern int WSALookupServiceEnd(IntPtr handle);
    }

    internal static class BluetoothAudioReconnect
    {
        private const int AllContexts=23, Render=0, AllEndpointStates=15;
        private static readonly Guid EnumeratorClass=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid BtAudioPropertySet=new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

        public static void Request(string address,CancellationToken cancellation)
        {
            Guid target=BluetoothCatalog.FindContainer(address);
            if(target==Guid.Empty) throw new InvalidOperationException("未找到耳机的设备容器");
            var enumerator=(IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass));
            IMMDeviceCollection endpoints=null;
            try
            {
                enumerator.EnumAudioEndpoints(Render,AllEndpointStates,out endpoints);
                uint count;
                endpoints.GetCount(out count);
                var triedFilters=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool accepted=false;
                for(uint i=0;i<count;i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    IMMDevice endpoint=null;
                    try
                    {
                        endpoints.Item(i,out endpoint);
                        if(ReadContainer(endpoint)!=target) continue;
                        accepted|=RequestEndpoint(enumerator,endpoint,triedFilters,cancellation);
                    }
                    catch(COMException e) { Files.Log("audio reconnect endpoint: "+e.ErrorCode.ToString("X8")); }
                    finally { Release(endpoint); }
                }
                if(!accepted) throw new InvalidOperationException("Windows 未接受耳机的音频重连请求");
            }
            finally { Release(endpoints); Release(enumerator); }
        }

        private static Guid ReadContainer(IMMDevice endpoint)
        {
            IPropertyStore properties;
            endpoint.OpenPropertyStore(0,out properties);
            try
            {
                var key=new PropertyKey { Format=new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Id=2 };
                PropertyValue value;
                properties.GetValue(ref key,out value);
                try { return value.Type==72 && value.Pointer!=IntPtr.Zero ? (Guid)Marshal.PtrToStructure(value.Pointer,typeof(Guid)) : Guid.Empty; }
                finally { PropVariantClear(ref value); }
            }
            finally { Release(properties); }
        }

        private static bool RequestEndpoint(IMMDeviceEnumerator enumerator,IMMDevice endpoint,HashSet<string> triedFilters,CancellationToken cancellation)
        {
            Guid iid=typeof(IDeviceTopology).GUID;
            object activated;
            endpoint.Activate(ref iid,AllContexts,IntPtr.Zero,out activated);
            try
            {
                var topology=(IDeviceTopology)activated;
                uint count;
                topology.GetConnectorCount(out count);
                bool accepted=false;
                for(uint i=0;i<count;i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    IConnector connector=null;
                    try
                    {
                        topology.GetConnector(i,out connector);
                        string filterId;
                        connector.GetDeviceIdConnectedTo(out filterId);
                        if(!IsBluetoothAudioFilter(filterId) || !triedFilters.Add(filterId)) continue;
                        accepted|=RequestFilter(enumerator,filterId);
                    }
                    catch(COMException e) { Files.Log("audio reconnect filter: "+e.ErrorCode.ToString("X8")); }
                    finally { Release(connector); }
                }
                return accepted;
            }
            finally { Release(activated); }
        }

        private static bool IsBluetoothAudioFilter(string id)
        {
            return id!=null && (id.StartsWith(@"{2}.\\?\bthenum#",StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(@"{2}.\\?\bthhfenum#",StringComparison.OrdinalIgnoreCase));
        }

        private static bool RequestFilter(IMMDeviceEnumerator enumerator,string filterId)
        {
            IMMDevice filter;
            enumerator.GetDevice(filterId,out filter);
            try
            {
                Guid iid=typeof(IKsControl).GUID;
                object activated;
                filter.Activate(ref iid,AllContexts,IntPtr.Zero,out activated);
                try
                {
                    const uint oneShotReconnect=0, propertyGet=1;
                    var property=new KsProperty { Set=BtAudioPropertySet,Id=oneShotReconnect,Flags=propertyGet };
                    uint returned;
                    int result=((IKsControl)activated).KsProperty(ref property,Marshal.SizeOf(typeof(KsProperty)),IntPtr.Zero,0,out returned);
                    if(result<0) Files.Log("audio reconnect request: "+result.ToString("X8"));
                    return result>=0;
                }
                finally { Release(activated); }
            }
            finally { Release(filter); }
        }

        private static void Release(object value)
        { if(value!=null) Marshal.ReleaseComObject(value); }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Format; public uint Id; }

        [StructLayout(LayoutKind.Explicit, Size=24)]
        private struct PropertyValue
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KsProperty { public Guid Set; public uint Id, Flags; }

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow,int stateMask,out IMMDeviceCollection endpoints);
            void GetDefaultAudioEndpoint(int flow,int role,out IMMDevice endpoint);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out IMMDevice endpoint);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index,out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object result);
            void OpenPropertyStore(int mode,out IPropertyStore store);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index,out PropertyKey key);
            void GetValue(ref PropertyKey key,out PropertyValue value);
        }

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            void GetConnectorCount(out uint count);
            void GetConnector(uint index,out IConnector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            void GetType(out int type);
            void GetDataFlow(out int flow);
            void ConnectTo(IConnector connector);
            void Disconnect();
            void IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
            void GetConnectedTo(out IConnector connector);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int KsProperty(ref KsProperty property,int propertyLength,IntPtr data,int dataLength,out uint bytesReturned);
        }
    }
}
