// SPDX-License-Identifier: MIT
// Protocol interoperability references (no source code copied):
// https://github.com/melianmiko/OpenFreebuds/blob/main/docs/devices/HUAWEI_FreeClip.md
// https://github.com/melianmiko/OpenFreebuds/blob/main/openfreebuds/driver/huawei/package.py
// https://github.com/melianmiko/OpenFreebuds/blob/main/openfreebuds/driver/huawei/handler/battery.py
// Component availability (zero is an unavailable-earbud sentinel, case zero is valid):
// https://github.com/Nshpiter/HuaweiPods/blob/main/app/src/main/java/moe/chenxy/huaweipods/utils/miuiStrongToast/data/BatteryParams.kt
// Confirmed on this user's FreeClip, 2026-11-27: with left in closed case and right
// in use, three independent queries reported TLV2 [00,51,64] (right 81%, case 100%).
// Windows layout: Microsoft ws2bth.h (SOCKADDR_BTH is explicitly packed to 1 byte).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace BPbar
{
    public sealed class HuaweiBatteryResult
    {
        public int? Left { get; set; }
        public int? Right { get; set; }
        public int? Case { get; set; }
        public int? Aggregate { get; set; }
        // Availability is reported per component, independently of the shared RFCOMM link.
        // Null means the response did not contain the per-component battery field.
        public bool? LeftAvailable { get; set; }
        public bool? RightAvailable { get; set; }
        internal bool HasComponentReport => LeftAvailable.HasValue || RightAvailable.HasValue;
        public bool Connected { get; set; }
        // Physical connection to this PC, not merely an open battery-query socket.
        public bool ConnectionKnown { get; set; }
        public DateTime ObservedUtc { get; set; }
        public string Status { get; set; }
        public bool? Charging { get; set; }
        public string RawFrame { get; set; }
    }

    // Read-only battery query. No pairing, configuration, firmware, or audio commands.
    public static class HuaweiBattery
    {
        private static readonly Dictionary<ulong, EarbudQuerySession> Sessions = new();

        public static HuaweiBatteryResult Query(string address, int timeoutMs) =>
            QueryAsync(address, timeoutMs, false, CancellationToken.None).GetAwaiter().GetResult();

        internal static Task<HuaweiBatteryResult> QueryAsync(string address, int timeoutMs, bool newLink, CancellationToken token)
        {
            if (timeoutMs < 100 || timeoutMs > 60000)
                throw new ArgumentOutOfRangeException(nameof(timeoutMs), "100..60000 milliseconds required");
            string digits = BluetoothConnection.Normalize(address);
            if (digits.Length != 12 || !ulong.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong target))
                return Task.FromResult(new HuaweiBatteryResult { Status = "蓝牙地址无效" });

            EarbudQuerySession session;
            lock (Sessions)
            {
                if (!Sessions.TryGetValue(target, out session))
                    Sessions[target] = session = new EarbudQuerySession();
            }
            HuaweiBatteryResult Link()
            {
                bool? connected = BluetoothConnection.Read(target, out string status);
                return new HuaweiBatteryResult { Connected = connected == true, ConnectionKnown = connected.HasValue, Status = status };
            }
            return session.ReadAsync(newLink, token, Link, () => QueryConnected(target, timeoutMs),
                message => Files.Log("RFCOMM " + digits + " " + message));
        }

        private static HuaweiBatteryResult QueryConnected(ulong btAddress, int timeoutMs)
        {
            var clock = Stopwatch.StartNew();
            string stage = "创建电量通道";
            try
            {
                using var socket = new RfcommSocket();
                stage = "连接 RFCOMM 通道 1";
                socket.Connect(btAddress, 1, clock, timeoutMs);
                stage = "发送电量请求";
                socket.SendAll(HuaweiBatteryProtocol.BatteryRequest(), clock, timeoutMs);
                stage = "等待分耳响应";
                return ReadResponse(buffer => socket.Receive(buffer, clock, timeoutMs));
            }
            catch (SocketException e)
            {
                string reason = e.NativeErrorCode == 10048 ? "通道占用" : e.Message;
                throw new IOException($"{stage}（{e.NativeErrorCode}）：{reason}", e);
            }
            catch (Exception e) when (e is TimeoutException or EndOfStreamException)
            {
                throw new IOException($"{stage}：{e.Message}", e);
            }
        }

        internal static HuaweiBatteryResult ReadResponse(Func<byte[], int> receive)
        {
            var decoder = new HuaweiBatteryProtocol();
            var buffer = new byte[1024];
            HuaweiBatteryResult aggregate = null;
            while (true)
            {
                int count;
                try { count = receive(buffer); }
                catch (Exception e) when (aggregate != null && (e is TimeoutException or SocketException))
                { return aggregate; }
                if (count == 0) return aggregate ?? throw new EndOfStreamException("耳机已关闭电量连接");
                foreach (var frame in decoder.Feed(buffer, count))
                {
                    if (!HuaweiBatteryProtocol.TryReadBattery(frame, out var parsed)) continue;
                    parsed.ObservedUtc = DateTime.UtcNow;
                    if (parsed.HasComponentReport)
                    {
                        parsed.Status = parsed.Left.HasValue || parsed.Right.HasValue || parsed.Case.HasValue
                            ? "已读取耳机上报的分项电量" : "设备未上报可用的分项电量";
                        return parsed;
                    }
                    // An aggregate notification can precede the answer to our request, even in the same recv.
                    parsed.Status = "耳机仅上报汇总电量，分项暂不可用";
                    aggregate = parsed;
                }
            }
        }

        private sealed class RfcommSocket : IDisposable
        {
            private IntPtr handle = new IntPtr(-1);
            private static readonly int StartupError = StartWinsock();
            private const int WouldBlock = 10035;
            private const int SolSocket = 0xffff;
            private const int SoError = 0x1007;

            private static int StartWinsock()
            {
                IntPtr block = Marshal.AllocHGlobal(512);
                try { return WSAStartup(0x0202, block); }
                finally { Marshal.FreeHGlobal(block); }
            }

            public RfcommSocket()
            {
                if (StartupError != 0) throw new SocketException(StartupError);
                // A child process must not keep this exclusive channel open after closesocket.
                const uint Overlapped = 0x01, NoHandleInherit = 0x80;
                handle = WSASocketW(32, 1, 3, IntPtr.Zero, 0, Overlapped | NoHandleInherit);
                if (handle == new IntPtr(-1)) throw LastError();
                uint mode = 1;
                if (ioctlsocket(handle, unchecked((int)0x8004667e), ref mode) != 0)
                {
                    var error = LastError();
                    Dispose();
                    throw error;
                }
            }

            public void Connect(ulong address, uint channel, Stopwatch clock, int timeoutMs)
            {
                var endpoint = new SockaddrBth { Family = 32, Address = address, Service = Guid.Empty, Port = channel };
                if (connect(handle, ref endpoint, Marshal.SizeOf<SockaddrBth>()) == 0) return;
                int error = WSAGetLastError();
                if (error != WouldBlock && error != 10036) throw new SocketException(error);
                Wait(false, true, clock, timeoutMs);
                int value = 0, length = 4;
                if (getsockopt(handle, SolSocket, SoError, ref value, ref length) != 0) throw LastError();
                if (value != 0) throw new SocketException(value);
            }

            public void SendAll(byte[] bytes, Stopwatch clock, int timeoutMs)
            {
                int offset = 0;
                while (offset < bytes.Length)
                {
                    Wait(false, true, clock, timeoutMs);
                    byte[] pending = new byte[bytes.Length - offset];
                    Buffer.BlockCopy(bytes, offset, pending, 0, pending.Length);
                    int sent = send(handle, pending, pending.Length, 0);
                    if (sent < 0)
                    {
                        int error = WSAGetLastError();
                        if (error == WouldBlock) continue;
                        throw new SocketException(error);
                    }
                    if (sent == 0) throw new EndOfStreamException("耳机电量通道已关闭");
                    offset += sent;
                }
            }

            public int Receive(byte[] bytes, Stopwatch clock, int timeoutMs)
            {
                while (true)
                {
                    Wait(true, false, clock, timeoutMs);
                    int got = recv(handle, bytes, bytes.Length, 0);
                    if (got >= 0) return got;
                    int error = WSAGetLastError();
                    if (error != WouldBlock) throw new SocketException(error);
                }
            }

            private void Wait(bool reading, bool writing, Stopwatch clock, int timeoutMs)
            {
                int remaining = timeoutMs - (int)clock.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException("蓝牙电量查询超时");
                IntPtr reads = IntPtr.Zero, writes = IntPtr.Zero, errors = IntPtr.Zero;
                try
                {
                    if (reading) reads = MakeSet(handle);
                    if (writing) writes = MakeSet(handle);
                    errors = MakeSet(handle);
                    var timeout = new Timeval { Seconds = remaining / 1000, Microseconds = (remaining % 1000) * 1000 };
                    int count = select(0, reads, writes, errors, ref timeout);
                    if (count < 0) throw LastError();
                    if (count == 0) throw new TimeoutException("蓝牙电量查询超时");
                    if (Marshal.ReadInt32(errors) != 0)
                    {
                        int value = 0, length = 4;
                        if (getsockopt(handle, SolSocket, SoError, ref value, ref length) != 0) throw LastError();
                        throw new SocketException(value == 0 ? 10054 : value);
                    }
                }
                finally
                {
                    if (reads != IntPtr.Zero) Marshal.FreeHGlobal(reads);
                    if (writes != IntPtr.Zero) Marshal.FreeHGlobal(writes);
                    if (errors != IntPtr.Zero) Marshal.FreeHGlobal(errors);
                }
            }

            private static IntPtr MakeSet(IntPtr socketHandle)
            {
                // fd_set has an aligned SOCKET array after its 32-bit count.
                int first = IntPtr.Size == 8 ? 8 : 4;
                IntPtr memory = Marshal.AllocHGlobal(first + 64 * IntPtr.Size);
                Marshal.WriteInt32(memory, 1);
                Marshal.WriteIntPtr(memory, first, socketHandle);
                return memory;
            }

            private static SocketException LastError() { return new SocketException(WSAGetLastError()); }
            public void Dispose()
            {
                if (handle != new IntPtr(-1))
                {
                    closesocket(handle);
                    handle = new IntPtr(-1);
                }
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private struct SockaddrBth { public ushort Family; public ulong Address; public Guid Service; public uint Port; }
            [StructLayout(LayoutKind.Sequential)]
            private struct Timeval { public int Seconds; public int Microseconds; }
            [DllImport("ws2_32.dll")] private static extern int WSAStartup(ushort version, IntPtr data);
            [DllImport("ws2_32.dll", ExactSpelling = true)] private static extern IntPtr WSASocketW(int af, int type, int protocol, IntPtr protocolInfo, uint group, uint flags);
            [DllImport("ws2_32.dll")] private static extern int ioctlsocket(IntPtr socket, int command, ref uint arg);
            [DllImport("ws2_32.dll")] private static extern int connect(IntPtr socket, ref SockaddrBth name, int length);
            [DllImport("ws2_32.dll")] private static extern int select(int ignored, IntPtr reads, IntPtr writes, IntPtr errors, ref Timeval timeout);
            [DllImport("ws2_32.dll")] private static extern int getsockopt(IntPtr socket, int level, int option, ref int value, ref int length);
            [DllImport("ws2_32.dll")] private static extern int send(IntPtr socket, byte[] data, int length, int flags);
            [DllImport("ws2_32.dll")] private static extern int recv(IntPtr socket, byte[] data, int length, int flags);
            [DllImport("ws2_32.dll")] private static extern int closesocket(IntPtr socket);
            [DllImport("ws2_32.dll")] private static extern int WSAGetLastError();
        }
    }

    // Consult only Windows' existing device state. This API does not discover, pair,
    // connect, or request a remote service; unavailable/ambiguous state stays unknown.
    internal static class BluetoothConnection
    {
        internal static string Normalize(string address)
        { return (address ?? "").Replace(":", "").Replace("-", "").Trim(); }

        internal static bool? Read(string address, out string status)
        {
            ulong value;
            string digits = Normalize(address);
            if (digits.Length != 12 || !UInt64.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            { status = "蓝牙地址无效，已跳过主动查询"; return null; }
            return Read(value, out status);
        }

        internal static bool? Read(ulong address, out string status)
        {
            bool paired;
            return Read(address, out status, out paired);
        }

        internal static bool? Read(ulong address, out string status, out bool paired)
        {
            paired = false;
            try
            {
                Info info = new Info { Size = Marshal.SizeOf<Info>(), Address = address };
                uint error = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
                if (error != 0)
                { status = "无法确认耳机已连接电脑（" + error + "），已跳过主动查询"; return null; }
                paired = info.Authenticated;
                status = info.Connected ? "已连接电脑" : "耳机未连接电脑，已跳过主动查询";
                return info.Connected;
            }
            catch (Exception e)
            { status = "无法确认耳机已连接电脑，已跳过主动查询：" + e.Message; return null; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Info
        {
            public int Size; public ulong Address; public uint Class;
            [MarshalAs(UnmanagedType.Bool)] public bool Connected;
            [MarshalAs(UnmanagedType.Bool)] public bool Remembered;
            [MarshalAs(UnmanagedType.Bool)] public bool Authenticated;
            public SystemTime LastSeen, LastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemTime { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }
        [DllImport("BluetoothAPIs.dll")]
        private static extern uint BluetoothGetDeviceInfo(IntPtr radio, ref Info info);
    }

    // Bounded incremental decoder: noise, packet fragmentation, coalescing, invalid
    // CRCs and malformed TLVs cannot manufacture a battery reading.
    public sealed class HuaweiBatteryProtocol
    {
        private readonly List<byte> pending = new List<byte>();
        private const int MaximumFrameLength = 4096;

        public static byte[] BatteryRequest()
        {
            return Frame(new byte[] { 1, 8, 1, 0, 2, 0, 3, 0 });
        }

        public static byte[] Frame(byte[] commandAndTlvs)
        {
            if (commandAndTlvs == null || commandAndTlvs.Length < 2 || commandAndTlvs.Length > MaximumFrameLength - 6)
                throw new ArgumentException("Invalid command payload");
            int length = commandAndTlvs.Length + 1;
            var frame = new byte[length + 5];
            frame[0] = 0x5a; frame[1] = (byte)(length >> 8); frame[2] = (byte)length;
            Buffer.BlockCopy(commandAndTlvs, 0, frame, 4, commandAndTlvs.Length);
            ushort crc = Crc(frame, frame.Length - 2);
            frame[frame.Length - 2] = (byte)(crc >> 8); frame[frame.Length - 1] = (byte)crc;
            return frame;
        }

        public IEnumerable<byte[]> Feed(byte[] bytes, int count)
        {
            if (bytes == null || count < 0 || count > bytes.Length) throw new ArgumentException("Invalid receive length");
            var frames = new List<byte[]>();
            for (int i = 0; i < count; i++)
            {
                pending.Add(bytes[i]);
                while (pending.Count > 0)
                {
                    if (pending[0] != 0x5a) { pending.RemoveAt(0); continue; }
                    if (pending.Count < 4) break;
                    int length = (pending[1] << 8) | pending[2];
                    int total = length + 5;
                    if (length < 3 || total > MaximumFrameLength || pending[3] != 0)
                    { pending.RemoveAt(0); continue; }
                    if (pending.Count < total) break;
                    var frame = pending.GetRange(0, total).ToArray();
                    ushort crc = Crc(frame, total - 2);
                    if (frame[total - 2] != (byte)(crc >> 8) || frame[total - 1] != (byte)crc)
                    { pending.RemoveAt(0); continue; }
                    frames.Add(frame);
                    pending.RemoveRange(0, total);
                }
            }
            return frames;
        }

        public static bool TryReadBattery(byte[] frame, out HuaweiBatteryResult result)
        {
            result = null;
            if (frame == null || frame.Length < 8 || frame[0] != 0x5a || frame[3] != 0 ||
                (((frame[1] << 8) | frame[2]) + 5 != frame.Length) || frame[4] != 1 || (frame[5] != 8 && frame[5] != 0x27)) return false;
            ushort crc = Crc(frame, frame.Length - 2);
            if (frame[frame.Length - 2] != (byte)(crc >> 8) || frame[frame.Length - 1] != (byte)crc) return false;
            var parsed = new HuaweiBatteryResult();
            int position = 6, end = frame.Length - 2;
            while (position < end)
            {
                if (position + 2 > end) return false;
                int type = frame[position++], size = frame[position++];
                if (position + size > end) return false;
                if (type == 1 && size == 1) parsed.Aggregate = Level(frame[position]);
                if (type == 2 && size == 3)
                {
                    // A connected TWS pair may report only one live earbud. Zero and invalid
                    // component values must never turn the other ear into a live 0% reading.
                    // Wearing state is deliberately not used: an unworn ear can stay connected.
                    parsed.Left = EarbudLevel(frame[position]); parsed.Right = EarbudLevel(frame[position + 1]);
                    parsed.LeftAvailable = parsed.Left.HasValue; parsed.RightAvailable = parsed.Right.HasValue;
                    parsed.Case = Level(frame[position + 2]);
                }
                if (type == 3 && size > 0)
                {
                    bool charging = false;
                    for (int i = 0; i < size; i++) if (frame[position + i] == 1) charging = true;
                    parsed.Charging = charging;
                }
                position += size;
            }
            // A valid all-unavailable response is still useful status evidence. Returning it
            // clears old readings instead of waiting for a timeout and retaining false state.
            if (!parsed.LeftAvailable.HasValue && !parsed.RightAvailable.HasValue && !parsed.Case.HasValue && !parsed.Aggregate.HasValue) return false;
            parsed.RawFrame = BitConverter.ToString(frame).Replace("-", " ");
            result = parsed;
            return true;
        }

        private static int? Level(byte value) { return value <= 100 ? (int?)value : null; }
        private static int? EarbudLevel(byte value) { return value > 0 && value <= 100 ? (int?)value : null; }
        public static ushort Crc(byte[] bytes, int count)
        {
            ushort crc = 0;
            for (int i = 0; i < count; i++)
            {
                crc ^= (ushort)(bytes[i] << 8);
                for (int b = 0; b < 8; b++) crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
            }
            return crc;
        }
    }
}
