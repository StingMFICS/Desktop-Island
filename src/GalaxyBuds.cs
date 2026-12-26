using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace PeripheralBattery
{
    internal static class GalaxyBuds
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BluetoothAddress { public ushort Family; public ulong Address; public Guid Service; public uint Port; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SocketSet { public uint Count; public IntPtr Socket; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Timeval { public int Seconds, Microseconds; }

        [DllImport("ws2_32.dll")] private static extern int WSAStartup(ushort version, IntPtr data);
        [DllImport("ws2_32.dll")] private static extern int WSACleanup();
        [DllImport("ws2_32.dll")] private static extern int WSAGetLastError();
        [DllImport("ws2_32.dll")] private static extern IntPtr socket(int family, int type, int protocol);
        [DllImport("ws2_32.dll")] private static extern int closesocket(IntPtr handle);
        [DllImport("ws2_32.dll")] private static extern int ioctlsocket(IntPtr handle, uint command, ref uint argument);
        [DllImport("ws2_32.dll")] private static extern int connect(IntPtr handle, ref BluetoothAddress address, int length);
        [DllImport("ws2_32.dll")] private static extern int select(int ignored, IntPtr reads, ref SocketSet writes, ref SocketSet errors, ref Timeval timeout);
        [DllImport("ws2_32.dll", EntryPoint = "select")] private static extern int SelectRead(int ignored, ref SocketSet reads, IntPtr writes, IntPtr errors, ref Timeval timeout);
        [DllImport("ws2_32.dll")] private static extern int getsockopt(IntPtr handle, int level, int name, out int value, ref int length);
        [DllImport("ws2_32.dll")] private static extern int recv(IntPtr handle, byte[] buffer, int length, int flags);

        private static readonly Guid Service = new Guid("2E73A4AD-332D-41FC-90E2-16BEF06523F2");
        private static readonly Guid Serial = new Guid("00001101-0000-1000-8000-00805F9B34FB");
        private static readonly Guid Legacy = new Guid("00001102-0000-1000-8000-00805F9B34FD");
        private static readonly Dictionary<string, Tuple<DateTime, BatteryReading>> Cache = new Dictionary<string, Tuple<DateTime, BatteryReading>>();

        private static ushort Checksum(List<byte> stream, int start, int count)
        {
            ushort crc = 0;
            for (int i = start; i < start + count; i++)
            {
                crc ^= (ushort)(stream[i] << 8);
                for (int b = 0; b < 8; b++) crc = (ushort)((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0));
            }
            return crc;
        }

        private static int? Level(List<byte> stream, int index, int end)
        {
            return index < end && stream[index] > 0 && stream[index] <= 100 ? (int?)stream[index] : null;
        }

        private static string Percent(int? number) { return number.HasValue ? number.Value + "%" : "—"; }

        private static BatteryReading Decode(List<byte> stream, bool legacy)
        {
            for (int i = 0; i + 6 < stream.Count; i++)
            {
                if (stream[i] != (legacy ? 0xFE : 0xFD)) continue;
                int header = stream[i + 1] | (stream[i + 2] << 8);
                if (!legacy && (header & 0x2000) != 0) continue;
                int size = legacy ? stream[i + 2] : header & 0x3FF;
                int stop = i + 3 + size, crc = stop - 2;
                if (size < 3 || stop >= stream.Count || stream[stop] != (legacy ? 0xEE : 0xDD)) continue;
                if (Checksum(stream, i + 3, size - 2) != (stream[crc] | (stream[crc + 1] << 8))) continue;
                int first = stream[i + 3] == 0x61 ? 2 : stream[i + 3] == 0x60 ? 1 : -1;
                if (first < 0) continue;
                int? left = Level(stream, i + 4 + first, crc), right = Level(stream, i + 5 + first, crc);
                int? box = legacy ? null : Level(stream, i + 9 + first, crc);
                var ears = new[] { left, right }.Where(n => n.HasValue).Select(n => n.Value).ToList();
                if (ears.Count == 0 && !box.HasValue) continue;
                string details = L.T("Л ","L ") + Percent(left) + L.T(" · П "," · R ") + Percent(right) + L.T(" · Кейс "," · Case ") + Percent(box);
                return new BatteryReading(ears.Count != 0 ? (int?)ears.Min() : box, details);
            }
            return null;
        }

        private static BatteryReading Listen(ulong address, Guid service, bool legacy)
        {
            IntPtr handle = socket(32, 1, 3);
            if (handle == new IntPtr(-1)) return null;
            try
            {
                uint nonblocking = 1;
                if (ioctlsocket(handle, 0x8004667e, ref nonblocking) != 0) return null;
                var destination = new BluetoothAddress { Family = 32, Address = address, Service = service };
                if (connect(handle, ref destination, Marshal.SizeOf(typeof(BluetoothAddress))) != 0)
                {
                    int error = WSAGetLastError();
                    if (error != 10035 && error != 10036) return null;
                    var write = new SocketSet { Count = 1, Socket = handle };
                    var failed = write;
                    var wait = new Timeval { Seconds = 3 };
                    int len = 4;
                    if (select(0, IntPtr.Zero, ref write, ref failed, ref wait) <= 0 || failed.Count != 0 || getsockopt(handle, 0xFFFF, 0x1007, out error, ref len) != 0 || error != 0) return null;
                }
                var stream = new List<byte>();
                var buffer = new byte[512];
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3000 && stream.Count < 8192)
                {
                    var reads = new SocketSet { Count = 1, Socket = handle };
                    var wait = new Timeval { Microseconds = 200000 };
                    int ready = SelectRead(0, ref reads, IntPtr.Zero, IntPtr.Zero, ref wait);
                    if (ready < 0) break;
                    if (ready == 0) continue;
                    int count = recv(handle, buffer, buffer.Length, 0);
                    if (count <= 0) break;
                    for (int i = 0; i < count; i++) stream.Add(buffer[i]);
                    BatteryReading reading = Decode(stream, legacy);
                    if (reading != null) return reading;
                }
                return null;
            }
            finally { closesocket(handle); }
        }

        public static BatteryReading Read(string mac, bool legacy)
        {
            Tuple<DateTime, BatteryReading> previous;
            if (Cache.TryGetValue(mac, out previous) && DateTime.UtcNow - previous.Item1 < TimeSpan.FromMinutes(2)) return previous.Item2;
            var result = new BatteryReading(null, L.T("нет точных данных","no precise data"));
            ulong address;
            if (!UInt64.TryParse(mac, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)) return result;
            IntPtr data = Marshal.AllocHGlobal(512);
            try
            {
                if (WSAStartup(0x0202, data) == 0)
                {
                    try
                    {
                        BatteryReading reading = legacy ? Listen(address, Legacy, true) : Listen(address, Service, false) ?? Listen(address, Serial, false);
                        if (reading != null) result = reading;
                    }
                    finally { WSACleanup(); }
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(data); }
            Cache[mac] = Tuple.Create(DateTime.UtcNow, result);
            return result;
        }
    }
}
