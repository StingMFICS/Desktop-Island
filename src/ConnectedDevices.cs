using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Foundation;

namespace PeripheralBattery
{
    internal sealed class DeviceReading
    {
        public readonly string Key, Label, Name, Connection;
        public readonly BatteryReading Battery;
        public DeviceReading(string key, string label, string name, string connection, BatteryReading battery)
        { Key = key; Label = label; Name = name; Connection = connection; Battery = battery; }

        public bool IsConnected(bool headsetPlaying)
        {
            if (Battery.Disconnected) return false;
            // Bluetooth discovery and the linked 310A controller already confirm a connection.
            if (Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase) || Key == "gamepad") return true;
            // Audio can be routed to an empty receiver. Require a report from the headset itself.
            if (Key == "headset" && headsetPlaying && Battery.Level.HasValue) return true;
            return !Battery.Stale && (Battery.Level.HasValue || Battery.Charging);
        }
    }

    internal sealed class PnpNode
    {
        public string Id, Name, BusName;
        public Guid Container;
        public int? Battery;
        public bool UsbRoot { get { return Id.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase) && Id.Split('\\')[1].IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0; } }
    }

    internal static class PnpBatteryProperties
    {
        [StructLayout(LayoutKind.Sequential)] private struct DeviceInfo { public int Size; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct PropKey { public Guid Format; public uint Id; public PropKey(string format, uint id) { Format = new Guid(format); Id = id; } }
        private static readonly PropKey BatteryKey = new PropKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
        private static readonly PropKey ContainerKey = new PropKey("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2);
        private static readonly PropKey BusNameKey = new PropKey("540B947E-8B40-45BC-A8A2-6A0B894CBDA2", 4);
        private static readonly PropKey FriendlyNameKey = new PropKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
        private static readonly PropKey DescriptionKey = new PropKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
        private static extern IntPtr GetDevices(IntPtr guid, IntPtr enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfo info);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref DeviceInfo info, StringBuilder id, int capacity, out int required);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceProperty(IntPtr set, ref DeviceInfo info, ref PropKey key, out uint type, byte[] buffer, uint size, out uint needed, uint flags);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        private static byte[] Get(IntPtr set, ref DeviceInfo info, PropKey key, uint expectedType)
        {
            uint type, needed;
            var data = new byte[512];
            if (!SetupDiGetDeviceProperty(set, ref info, ref key, out type, data, (uint)data.Length, out needed, 0))
            {
                if (needed <= data.Length || needed > 4096) return null;
                data = new byte[needed];
                if (!SetupDiGetDeviceProperty(set, ref info, ref key, out type, data, (uint)data.Length, out needed, 0)) return null;
            }
            if (type != expectedType || needed > data.Length) return null;
            Array.Resize(ref data, (int)needed);
            return data;
        }

        private static string Text(IntPtr set, ref DeviceInfo info, PropKey key)
        {
            byte[] data = Get(set, ref info, key, 0x12);
            return data == null ? "" : Encoding.Unicode.GetString(data).TrimEnd('\0');
        }

        public static List<PnpNode> Snapshot()
        {
            var nodes = new List<PnpNode>();
            IntPtr set = GetDevices(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 6);
            if (set == new IntPtr(-1)) return nodes;
            try
            {
                for (uint i = 0; ; i++)
                {
                    var info = new DeviceInfo { Size = Marshal.SizeOf(typeof(DeviceInfo)) };
                    if (!SetupDiEnumDeviceInfo(set, i, ref info)) break;
                    var id = new StringBuilder(512);
                    int needed;
                    if (!SetupDiGetDeviceInstanceId(set, ref info, id, id.Capacity, out needed)) continue;
                    string instance = id.ToString();
                    bool usb = instance.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase);
                    bool hid = instance.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase);
                    bool bluetooth = instance.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) || instance.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) || instance.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase);
                    if (!usb && !hid && !bluetooth) continue;
                    byte[] battery = Get(set, ref info, BatteryKey, 3);
                    var node = new PnpNode { Id = instance, Battery = battery != null && battery.Length == 1 && battery[0] <= 100 ? (int?)battery[0] : null };
                    if (!node.UsbRoot && !node.Battery.HasValue) continue;
                    byte[] container = Get(set, ref info, ContainerKey, 0x0D);
                    if (container != null && container.Length == 16) node.Container = new Guid(container);
                    node.BusName = Text(set, ref info, BusNameKey);
                    node.Name = Text(set, ref info, FriendlyNameKey);
                    if (String.IsNullOrEmpty(node.Name)) node.Name = Text(set, ref info, DescriptionKey);
                    nodes.Add(node);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return nodes;
        }
    }

    internal static class BluetoothDevices
    {
        private const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
        private static readonly string[] Fields = { "System.Devices.Aep.ContainerId", "System.Devices.Aep.DeviceAddress", "System.Devices.Aep.IsConnected", BatteryProperty };

        private static string[] Selectors()
        {
            return new[] { BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected) };
        }

        private static string Address(object value)
        {
            if (value == null) return "";
            return new string(Convert.ToString(value).Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        }

        private static int? BatteryValue(object value)
        {
            if (value == null) return null;
            int level;
            return Int32.TryParse(Convert.ToString(value), out level) && level >= 0 && level <= 100 ? (int?)level : null;
        }

        public static List<DeviceReading> Snapshot(List<PnpNode> nodes)
        {
            var devices = new Dictionary<string, DeviceReading>(StringComparer.OrdinalIgnoreCase);
            foreach (string selector in Selectors())
            {
                var operation = DeviceInformation.FindAllAsync(selector, Fields, DeviceInformationKind.AssociationEndpoint);
                DateTime end = DateTime.UtcNow.AddSeconds(4);
                while (operation.Status == AsyncStatus.Started && DateTime.UtcNow < end) Thread.Sleep(30);
                if (operation.Status != AsyncStatus.Completed) { if (operation.Status == AsyncStatus.Started) operation.Cancel(); continue; }
                foreach (var device in operation.GetResults())
                {
                    object connected, address, container, battery;
                    if (!device.Properties.TryGetValue(Fields[2], out connected) || !(connected is bool) || !(bool)connected) continue;
                    device.Properties.TryGetValue(Fields[1], out address);
                    device.Properties.TryGetValue(Fields[0], out container);
                    device.Properties.TryGetValue(BatteryProperty, out battery);
                    string mac = Address(address);
                    string key = "bt:" + (container is Guid && (Guid)container != Guid.Empty ? container.ToString() : mac.Length == 12 ? mac : device.Id);
                    string name = String.IsNullOrWhiteSpace(device.Name) ? L.T("Bluetooth-устройство","Bluetooth device") : device.Name;
                    if (name.IndexOf("Galaxy Buds", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var buds = GalaxyBuds.Read(mac, String.Equals(name, "Galaxy Buds", StringComparison.OrdinalIgnoreCase));
                        devices[key] = new DeviceReading(key, name, "Bluetooth", "Bluetooth", buds);
                        continue;
                    }
                    var levels = new List<int>();
                    int? direct = BatteryValue(battery);
                    if (direct.HasValue) levels.Add(direct.Value);
                    if (mac.Length == 12)
                        levels.AddRange(nodes.Where(n => n.Battery.HasValue && n.Id.IndexOf(mac, StringComparison.OrdinalIgnoreCase) >= 0).Select(n => n.Battery.Value));
                    DeviceReading previous;
                    if (devices.TryGetValue(key, out previous) && previous.Battery.Level.HasValue) levels.Add(previous.Battery.Level.Value);
                    var reading = levels.Count == 0 ? new BatteryReading(null, L.T("нет данных","no data")) : new BatteryReading(levels.Min(), levels.Distinct().Count() > 1 ? L.T("минимум","minimum") : "");
                    devices[key] = new DeviceReading(key, name, "Bluetooth", "Bluetooth", reading);
                }
            }
            return devices.Values.OrderBy(d => d.Label).ToList();
        }

        public static List<DeviceWatcher> Watch(Action changed)
        {
            var watchers = new List<DeviceWatcher>();
            foreach (string selector in Selectors())
            {
                var watcher = DeviceInformation.CreateWatcher(selector, Fields, DeviceInformationKind.AssociationEndpoint);
                watcher.Added += (sender, device) => changed();
                watcher.Removed += (sender, update) => changed();
                watcher.Start();
                watchers.Add(watcher);
            }
            return watchers;
        }
    }

    internal static class PeripheralInventory
    {
        private static readonly string[] KnownIds = { "VID_3837&PID_1018", "VID_3837&PID_600A", "VID_3837&PID_6008", "VID_3837&PID_1012", "VID_2DC8&PID_310A", "VID_2DC8&PID_301C" };
        private static bool Has(List<PnpNode> nodes, string vidPid) { return nodes.Any(n => n.UsbRoot && n.Id.IndexOf(vidPid, StringComparison.OrdinalIgnoreCase) >= 0); }
        private static bool IsKnown(string id) { return KnownIds.Any(k => id.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0); }
        private static bool WirelessName(string name)
        {
            string value = (name ?? "").ToLowerInvariant();
            return value.IndexOf("bluetooth") < 0 && (value.Contains("wireless") || value.Contains("receiver") || value.Contains("dongle") || value.Contains("2.4g") || value.Contains("беспровод"));
        }

        public static List<DeviceReading> Read()
        {
            var nodes = PnpBatteryProperties.Snapshot();
            var result = new List<DeviceReading>();
            if (Has(nodes, "VID_3837&PID_1018"))
            {
                BatteryReading mouse = BatteryReaders.Safe(BatteryReaders.Mouse);
                result.Add(new DeviceReading("mouse", L.T("Мышь","Mouse"), "MCHOSE A7 V3 Ultra+", L.T("2,4 ГГц","2.4 GHz"), mouse));
            }
            if (Has(nodes, "VID_2DC8&PID_310A")) result.Add(new DeviceReading("gamepad", L.T("Геймпад","Controller"), "8BitDo Ultimate 2C", L.T("2,4 ГГц","2.4 GHz"), BatteryReaders.Safe(BatteryReaders.Gamepad)));
            if (Has(nodes, "VID_3837&PID_600A")) result.Add(new DeviceReading("headset", L.T("Наушники","Headphones"), "MCHOSE V9 Turbo+", L.T("2,4 ГГц","2.4 GHz"), BatteryReaders.Safe(BatteryReaders.Headset)));
            try { result.AddRange(BluetoothDevices.Snapshot(nodes)); } catch { }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in nodes.Where(n => n.UsbRoot && !IsKnown(n.Id)))
            {
                string name = String.IsNullOrWhiteSpace(node.BusName) ? node.Name : node.BusName;
                var levels = nodes.Where(n => n.Battery.HasValue && (n.Id == node.Id || (node.Container != Guid.Empty && n.Container == node.Container))).Select(n => n.Battery.Value).ToList();
                if (!WirelessName(name) && levels.Count == 0) continue;
                if (String.IsNullOrWhiteSpace(name)) name = L.T("USB-устройство","USB device");
                string key = "usb:" + (node.Container != Guid.Empty ? node.Container.ToString() : node.Id);
                if (!seen.Add(key)) continue;
                result.Add(new DeviceReading(key, name, L.T("USB-приёмник","USB receiver"), "USB", levels.Count > 0 ? new BatteryReading(levels.Min(), levels.Distinct().Count() > 1 ? L.T("минимум","minimum") : "") : new BatteryReading(null, L.T("нет данных","no data"))));
            }
            return result;
        }
    }
}
