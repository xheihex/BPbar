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
                if(WSAAddressToStringW(ref endpoint,Marshal.SizeOf<BluetoothAddress>(),IntPtr.Zero,context,ref characters)!=0)
                    throw new SocketException(WSAGetLastError());

                service=Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
                Marshal.StructureToPtr(new Guid("00001124-0000-1000-8000-00805F9B34FB"),service,false);
                var query=new ServiceQuery {
                    Size=Marshal.SizeOf<ServiceQuery>(), ServiceClass=service,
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
        private const int AllContexts = 23, Render = 0, AllEndpointStates = 15;
        private const int CoInitMultithreaded = 0;
        private const int ChangedApartmentMode = unchecked((int)0x80010106);
        private const ushort VariantClsid = 72;
        private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid EnumeratorInterface = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
        private static readonly Guid TopologyInterface = new("2A07407E-6497-4A18-9787-32F79BD0D98F");
        private static readonly Guid KsControlInterface = new("28F54685-06FD-11D2-B27A-00A0C9223196");
        private static readonly Guid BtAudioPropertySet = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
        private static readonly Guid ContainerPropertySet = new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C");

        public static void Request(string address, CancellationToken cancellation)
        {
            Guid target = BluetoothCatalog.FindContainer(address);
            if (target == Guid.Empty) throw new InvalidOperationException("未找到耳机的设备容器");

            int initialized = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
            if (initialized != ChangedApartmentMode) CheckResult(initialized);
            try
            {
                CheckResult(CoCreateInstance(in EnumeratorClass, IntPtr.Zero, AllContexts, in EnumeratorInterface, out IntPtr enumeratorPointer));
                using var enumerator = new ComReference(enumeratorPointer);
                CheckResult(enumerator.Method<EnumAudioEndpoints>(3)(enumerator.Pointer, Render, AllEndpointStates, out IntPtr endpointsPointer));
                using var endpoints = new ComReference(endpointsPointer);
                CheckResult(endpoints.Method<GetCount>(3)(endpoints.Pointer, out uint count));
                var triedFilters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool accepted = false;

                for (uint i = 0; i < count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        CheckResult(endpoints.Method<GetIndexedInterface>(4)(endpoints.Pointer, i, out IntPtr endpointPointer));
                        using var endpoint = new ComReference(endpointPointer);
                        if (ReadContainer(endpoint) != target) continue;
                        accepted |= RequestEndpoint(enumerator, endpoint, triedFilters, cancellation);
                    }
                    catch (COMException e) { Files.Log("audio reconnect endpoint: " + e.ErrorCode.ToString("X8")); }
                }
                if (!accepted) throw new InvalidOperationException("Windows 未接受耳机的音频重连请求");
            }
            finally
            {
                if (initialized >= 0) CoUninitialize();
            }
        }

        private static Guid ReadContainer(ComReference endpoint)
        {
            CheckResult(endpoint.Method<OpenPropertyStore>(4)(endpoint.Pointer, 0, out IntPtr propertiesPointer));
            using var properties = new ComReference(propertiesPointer);
            var key = new PropertyKey { Format = ContainerPropertySet, Id = 2 };
            CheckResult(properties.Method<GetPropertyValue>(5)(properties.Pointer, in key, out PropertyValue value));
            try
            {
                return value.Type == VariantClsid && value.Pointer != IntPtr.Zero
                    ? Marshal.PtrToStructure<Guid>(value.Pointer)
                    : Guid.Empty;
            }
            finally { PropVariantClear(ref value); }
        }

        private static bool RequestEndpoint(ComReference enumerator, ComReference endpoint, HashSet<string> triedFilters, CancellationToken cancellation)
        {
            using var topology = Activate(endpoint, in TopologyInterface);
            CheckResult(topology.Method<GetCount>(3)(topology.Pointer, out uint count));
            bool accepted = false;

            for (uint i = 0; i < count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    CheckResult(topology.Method<GetIndexedInterface>(4)(topology.Pointer, i, out IntPtr connectorPointer));
                    using var connector = new ComReference(connectorPointer);
                    string filterId = ReadConnectedDeviceId(connector);
                    if (!IsBluetoothAudioFilter(filterId) || !triedFilters.Add(filterId)) continue;
                    accepted |= RequestFilter(enumerator, filterId);
                }
                catch (COMException e) { Files.Log("audio reconnect filter: " + e.ErrorCode.ToString("X8")); }
            }
            return accepted;
        }

        private static string ReadConnectedDeviceId(ComReference connector)
        {
            CheckResult(connector.Method<GetDeviceIdConnectedTo>(10)(connector.Pointer, out IntPtr id));
            try { return Marshal.PtrToStringUni(id); }
            finally { Marshal.FreeCoTaskMem(id); }
        }

        private static bool IsBluetoothAudioFilter(string id)
        {
            return id != null && (id.StartsWith(@"{2}.\\?\bthenum#", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(@"{2}.\\?\bthhfenum#", StringComparison.OrdinalIgnoreCase));
        }

        private static bool RequestFilter(ComReference enumerator, string filterId)
        {
            CheckResult(enumerator.Method<GetDevice>(5)(enumerator.Pointer, filterId, out IntPtr filterPointer));
            using var filter = new ComReference(filterPointer);
            using var control = Activate(filter, in KsControlInterface);
            const uint oneShotReconnect = 0, propertyGet = 1;
            var property = new KsProperty { Set = BtAudioPropertySet, Id = oneShotReconnect, Flags = propertyGet };
            int result = control.Method<SetKsProperty>(3)(control.Pointer, in property, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
            if (result < 0) Files.Log("audio reconnect request: " + result.ToString("X8"));
            return result >= 0;
        }

        private static ComReference Activate(ComReference device, in Guid interfaceId)
        {
            CheckResult(device.Method<ActivateDevice>(3)(device.Pointer, in interfaceId, AllContexts, IntPtr.Zero, out IntPtr result));
            return new ComReference(result);
        }

        private static void CheckResult(int result)
        {
            if (result < 0) Marshal.ThrowExceptionForHR(result);
        }

        // These slots follow mmdeviceapi.h, propsys.h and devicetopology.h. Each
        // call uses a concrete delegate so both the JIT and Native AOT can marshal it.
        private sealed class ComReference : IDisposable
        {
            public IntPtr Pointer { get; private set; }

            public ComReference(IntPtr pointer) => Pointer = pointer;

            public T Method<T>(int slot) where T : Delegate
            {
                IntPtr table = Marshal.ReadIntPtr(Pointer);
                return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, IntPtr.Size * slot));
            }

            public void Dispose()
            {
                if (Pointer == IntPtr.Zero) return;
                Method<Release>(2)(Pointer);
                Pointer = IntPtr.Zero;
            }
        }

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

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint Release(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumAudioEndpoints(IntPtr self, int flow, int stateMask, out IntPtr endpoints);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetCount(IntPtr self, out uint count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetIndexedInterface(IntPtr self, uint index, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int OpenPropertyStore(IntPtr self, uint mode, out IntPtr store);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetPropertyValue(IntPtr self, in PropertyKey key, out PropertyValue value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ActivateDevice(IntPtr self, in Guid interfaceId, int context, IntPtr parameters, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetDeviceIdConnectedTo(IntPtr self, out IntPtr id);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet=CharSet.Unicode)]
        private delegate int GetDevice(IntPtr self, string id, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetKsProperty(IntPtr self, in KsProperty property, uint propertyLength, IntPtr data, uint dataLength, out uint bytesReturned);

        [DllImport("ole32.dll", ExactSpelling=true)]
        private static extern int CoInitializeEx(IntPtr reserved, int mode);
        [DllImport("ole32.dll", ExactSpelling=true)]
        private static extern void CoUninitialize();
        [DllImport("ole32.dll", ExactSpelling=true)]
        private static extern int CoCreateInstance(in Guid classId, IntPtr outer, int context, in Guid interfaceId, out IntPtr result);
        [DllImport("ole32.dll", ExactSpelling=true)]
        private static extern int PropVariantClear(ref PropertyValue value);
    }
}
