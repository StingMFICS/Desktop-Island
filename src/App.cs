using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace PeripheralBattery
{
    internal sealed class BatteryReading
    {
        public readonly int? Level;
        public readonly string Status;
        public readonly bool Charging;
        public readonly bool Stale;
        public readonly bool Disconnected;

        public BatteryReading(int? level, string status, bool charging = false, bool stale = false, bool disconnected = false)
        {
            Level = level;
            Status = status;
            Charging = charging;
            Stale = stale;
            Disconnected = disconnected;
        }

        public string Display
        {
            get
            {
                if (!Level.HasValue) return Status;
                return Level.Value + "%" + (Charging ? L.T(", зарядка",", charging") : "") + (Stale ? L.T(" (последнее)"," (last known)") : "") + (String.IsNullOrEmpty(Status) ? "" : " (" + Status + ")");
            }
        }
    }

    internal static class HidNative
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            public int Size;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidCaps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort LinkNodes, InputButtonCaps, InputValueCaps, InputDataIndices;
            public ushort OutputButtonCaps, OutputValueCaps, OutputDataIndices;
            public ushort FeatureButtonCaps, FeatureValueCaps, FeatureDataIndices;
        }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(SafeFileHandle device, StringBuilder name, int length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr info, IntPtr device, ref Guid guid, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr info, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr device);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);

        internal static string Find(string vidPid, string productName, ushort usagePage)
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return null;
            var matches = new List<string>();
            try
            {
                for (int index = 0; ; index++)
                {
                    var item = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref item)) break;
                    int size;
                    SetupDiGetDeviceInterfaceDetail(set, ref item, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size <= 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref item, detail, size, out size, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (path == null || path.IndexOf(vidPid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        using (SafeFileHandle handle = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                        {
                            if (handle.IsInvalid) continue;
                            var name = new StringBuilder(256);
                            if (!HidD_GetProductString(handle, name, 512) || !String.Equals(name.ToString(), productName, StringComparison.OrdinalIgnoreCase)) continue;
                            IntPtr preparsed;
                            if (!HidD_GetPreparsedData(handle, out preparsed)) continue;
                            try
                            {
                                HidCaps caps;
                                if (HidP_GetCaps(preparsed, out caps) == 0x110000 && caps.UsagePage == usagePage && caps.Usage == 1 && caps.InputLength == 64 && caps.OutputLength == 64)
                                    matches.Add(path);
                            }
                            finally { HidD_FreePreparsedData(preparsed); }
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return matches.Count == 1 ? matches[0] : null;
        }

        internal static SafeFileHandle Open(string path)
        {
            return CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        }
    }

    internal sealed class HidChannel : IDisposable
    {
        private readonly SafeFileHandle handle;
        private readonly FileStream stream;
        private Task<int> pending;
        private byte[] readBuffer;

        public HidChannel(string path)
        {
            handle = HidNative.Open(path);
            if (handle.IsInvalid) { handle.Dispose(); throw new IOException("HID unavailable"); }
            try { stream = new FileStream(handle, FileAccess.ReadWrite, 64, true); }
            catch { handle.Dispose(); throw; }
        }

        internal byte[] Read(int timeout)
        {
            if (pending == null)
            {
                readBuffer = new byte[64];
                pending = stream.ReadAsync(readBuffer, 0, readBuffer.Length);
            }
            if (!pending.Wait(timeout)) return null;
            int count = pending.Result;
            pending = null;
            return count == 64 ? readBuffer : null;
        }

        public byte[] Query(byte[] request, Func<byte[], bool> matches, int timeoutMilliseconds)
        {
            if (request.Length != 64) throw new ArgumentException("Expected 64-byte HID report");
            for (int i = 0; i < 8; i++) if (Read(10) == null) break;
            using (var deadline = new System.Threading.Timer(_ =>
            {
                try { HidNative.CancelIoEx(handle, IntPtr.Zero); }
                catch (ObjectDisposedException) { }
            }, null, timeoutMilliseconds, Timeout.Infinite))
            {
                stream.Write(request, 0, request.Length);
                stream.Flush();
            }
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMilliseconds)
            {
                byte[] response = Read(Math.Max(1, timeoutMilliseconds - (int)watch.ElapsedMilliseconds));
                if (response == null) break;
                if (matches(response)) return response;
            }
            return null;
        }

        public void Dispose()
        {
            if (pending != null && !pending.IsCompleted) HidNative.CancelIoEx(handle, IntPtr.Zero);
            stream.Dispose();
            handle.Dispose();
        }
    }

    internal static class BatteryReaders
    {
        private static readonly byte[] ReceiverPatchSignature = { 0x30, 0x65, 0x04, 0xEC, 0x23, 0x48, 0x81, 0xAB };

        private static byte[] Frame(params byte[] bytes)
        {
            var result = new byte[64];
            Array.Copy(bytes, result, bytes.Length);
            return result;
        }

        private static BatteryReading NoData() { return new BatteryReading(null, L.T("нет данных","no data")); }

        // M HUB's read-only 0x0900 device-info request, verified on this exact mouse.
        public static BatteryReading Mouse()
        {
            string path = HidNative.Find("vid_3837&pid_1018", "MCHOSE A7 V3 Ultra+", 0xFF01);
            if (path == null) return NoData();
            using (var device = new HidChannel(path))
            {
                byte[] query = Frame(0x4D, 0x01, 0x01, 0x00, 0x00, 0x09, 0x00, 0x00, 0x08);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    byte[] reply = device.Query(query, r => r[0] == 0x4D && r[4] == 0 && r[5] == 9, 2500);
                    if (reply == null) continue;
                    int length = reply[3];
                    if (length < 13 || length > 55 || reply[8] != 0x37 || reply[9] != 0x38) continue;
                    if ((reply[2] & 1) != 0)
                    {
                        int checksum = 0;
                        for (int i = 2; i < 8 + length; i++) checksum ^= reply[i];
                        if (checksum != reply[8 + length]) continue;
                    }
                    if (reply[18] == 0 || reply[20] > 100) continue;
                    return new BatteryReading(reply[20], "", reply[19] == 1);
                }
                return NoData();
            }
        }

        // The only flash access is the published read of the eight-byte patch signature.
        // The battery query is sent only after identifying the patched linked receiver.
        public static BatteryReading Gamepad()
        {
            string path = HidNative.Find("vid_2dc8&pid_310a", "8BitDo Ultimate 2C Wireless Controller", 0xFF7A);
            if (path == null) return NoData();
            using (var device = new HidChannel(path))
            {
                byte[] check = Frame(0x81, 0x05, 0x05, 0x00, 0x00, 0x00, 0x08);
                check[14] = 0x68;
                check[15] = 0x83;
                byte[] id = device.Query(check, r => r[0] == 2 && r[1] == 5 && r[2] == 0 && r[3] == 0 && r[4] == 5 && r[5] == 0 && r[6] == 8 && r[7] == 0 && r[14] == 0x68 && r[15] == 0x83 && r[16] == 0 && r[17] == 0, 1500);
                if (id == null) return NoData();
                for (int i = 0; i < ReceiverPatchSignature.Length; i++)
                    if (id[18 + i] != ReceiverPatchSignature[i]) return new BatteryReading(null, L.T("нет связи 2,4 ГГц","no 2.4 GHz link"));
                byte[] reply = device.Query(Frame(0x81, 0x05, 0xB0, 0x00), r => r[0] == 2 && r[1] == 5 && r[2] == 0 && r[3] == 0 && r[4] == 0xB0 && r[5] == 0, 1500);
                if (reply == null || reply[18] == 0 || reply[18] > 100) return NoData();
                return new BatteryReading(reply[18], "");
            }
        }

        internal static string HeadsetPath(ushort page)
        {
            return HidNative.Find("vid_3837&pid_600a", "MCHOSE V9 Turbo+", page);
        }

        internal static BatteryReading HeadsetReport(byte[] reply)
        {
            if (reply == null || reply.Length != 64 || reply[0] != 0x55) return null;
            if (reply[1] == 0x0A) return new BatteryReading(null, L.T("выключены","off"), disconnected: true);
            if (reply[1] != 0x65) return null;
            int level = reply[2];
            switch (reply[3])
            {
                case 26: return new BatteryReading(null, L.T("выключены","off"), disconnected: true);
                case 3:
                    return level > 0 && level <= 100
                        ? new BatteryReading(level, "", true)
                        : new BatteryReading(null, L.T("зарядка","charging"), true);
                case 2: return level <= 100 ? new BatteryReading(level, "") : null;
                case 4: return new BatteryReading(level > 0 && level <= 100 ? level : 100, "");
                default: return null;
            }
        }

        // M HUB V9 Turbo+ battery command, independent of the lighting dongle.
        public static BatteryReading Headset()
        {
            string path = HeadsetPath(0xFF90);
            if (path == null) return NoData();
            // The USB receiver stays present while the headset powers up.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0) System.Threading.Thread.Sleep(150);
                try
                {
                    var reading = QueryHeadset(path);
                    if (reading != null) return reading;
                }
                catch (IOException) { }
                catch (OperationCanceledException) { }
            }
            return new BatteryReading(null, L.T("приёмник не ответил","receiver timed out"));
        }

        private static BatteryReading QueryHeadset(string path)
        {
            using (var device = new HidChannel(path))
            {
                byte[] reply = device.Query(Frame(0x55, 0x65, 0x01), r => HeadsetReport(r) != null, 1100);
                return HeadsetReport(reply);
            }
        }

        // One outstanding request per receiver, even when the USB driver stalls.
        private static readonly Dictionary<Func<BatteryReading>, Task<BatteryReading>> pendingReads =
            new Dictionary<Func<BatteryReading>, Task<BatteryReading>>();

        public static BatteryReading Safe(Func<BatteryReading> read)
        {
            Task<BatteryReading> job;
            if (pendingReads.TryGetValue(read, out job) && !job.IsCompleted)
                return new BatteryReading(null, L.T("нет ответа","no response"));

            job = Task.Run(() =>
            {
                try { return read(); }
                catch { return NoData(); }
            });
            pendingReads[read] = job;
            if (!job.Wait(3500)) return new BatteryReading(null, L.T("нет ответа","no response"));
            pendingReads.Remove(read);
            return job.Result;
        }
    }

    internal sealed class TrayMonitor : ApplicationContext
    {
        private enum RefreshKind { All, HeadsetOnly }
        private readonly NotifyIcon tray = new NotifyIcon();
        private Icon drawing;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer headsetTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly System.Windows.Forms.Timer hoverTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        private readonly BackgroundWorker worker = new BackgroundWorker();
        private readonly WidgetPreferences preferences = new WidgetPreferences();
        private readonly BatteryPanel desktop = new BatteryPanel(false);
        private readonly BatteryPanel popup = new BatteryPanel(true);
        private readonly HashSet<string> warned = new HashSet<string>();
        private List<DeviceReading> readings = new List<DeviceReading>();
        private List<Windows.Devices.Enumeration.DeviceWatcher> watchers = new List<Windows.Devices.Enumeration.DeviceWatcher>();
        private List<DeviceReading> connected = new List<DeviceReading>();
        private BatteryReading lastHeadsetReading;
        private DateTime lastHeadsetResponse;
        private DateTime nextHeadsetRetry;
        private bool checkingPlayback, wasPlaying, refreshAfterPause;
        private readonly string headsetHistory = Path.Combine(Config.Folder, "v9-last.txt");
        private readonly CancellationTokenSource stopListening = new CancellationTokenSource();
        private bool queued, hovering, closing;
        private Point hoverAnchor;
        private DateTime hoverStart;



        private readonly Island island=new Island();
        public TrayMonitor()
        {
            if(Config.First)preferences.Visible=Config.Widget;
            LoadHeadsetHistory();
            desktop.PlaceOnDesktop(preferences.Location);
            desktop.DevicesChanged += ScheduleRefresh;
            desktop.PositionChangedByUser += () => preferences.Save(desktop.Location, desktop.Visible);
            desktop.RefreshRequested += () => Refresh(RefreshKind.All);
            desktop.HideRequested += ToggleDesktop;
            desktop.ContextMenuStrip = menu;
            IntPtr windowHandle = desktop.Handle;
            if (preferences.Visible) desktop.ShowOnDesktop();
            if(Config.First)preferences.Save(desktop.Location,preferences.Visible);

            drawing = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.Icon = drawing;
            tray.Text = "Desktop Island";
            island.StartPhone();
            tray.ContextMenuStrip = menu;
            tray.MouseMove += (sender, args) =>
            {
                if (!hovering) { hovering = true; hoverStart = DateTime.UtcNow; hoverAnchor = Cursor.Position; }
                else if (!popup.Visible) hoverAnchor = Cursor.Position;
            };
            tray.MouseClick += (sender, args) =>
            {
                popup.Hide(); hovering = false;
                if (args.Button == MouseButtons.Left) menu.Show(Cursor.Position);
            };
            menu.Opening += (sender, args) => { popup.Hide(); hovering = false; };
            UpdateTray();
            tray.Visible = true; island.SettingsChanged+=()=>{if(!menu.Visible)RebuildMenu();}; island.Start();
            var dnsArgs=Environment.GetCommandLineArgs();
            if(dnsArgs.Length==3&&dnsArgs[1]=="--configure-noip")island.ConfigureDns(dnsArgs[2]);
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--settings")>=0)island.OpenSettings();

            worker.DoWork += (sender, args) =>
            {
                var kind = (RefreshKind)args.Argument;
                if (kind == RefreshKind.HeadsetOnly)
                    args.Result = BatteryReaders.Safe(BatteryReaders.Headset);
                else
                    args.Result = PeripheralInventory.Read();
            };
            worker.RunWorkerCompleted += (sender, args) =>
            {
                if (closing) return;
                if (args.Error == null && !args.Cancelled)
                {
                    var headset = args.Result as BatteryReading;
                    if (headset != null)
                    {
                        int index = readings.FindIndex(r => r.Key == "headset");
                        if (index >= 0)
                        {
                            var old = readings[index];
                            readings[index] = new DeviceReading(old.Key, old.Label, old.Name, old.Connection, headset);
                        }
                    }
                    else
                    {
                        readings = (List<DeviceReading>)args.Result;
                    }
                    TrackHeadset();
                    DisplayConnected(headset == null);
                }
                if (queued) { queued = false; ScheduleRefresh(); }
            };
            debounce.Interval = 800;
            debounce.Tick += (sender, args) => { debounce.Stop(); Refresh(RefreshKind.All); };
            headsetTimer.Tick += CheckPlayback;
            hoverTimer.Interval = 150;
            hoverTimer.Tick += (sender, args) =>
            {
                CheckHover();
                if (!hovering && !menu.Visible) desktop.RestoreDesktopLayer();
            };
            hoverTimer.Start();
            timer.Interval = 500;
            timer.Tick += (sender, args) => { timer.Interval = 60000; Refresh(RefreshKind.All); };
            timer.Start();
            // The receiver also sends unsolicited reports when the level changes.
            foreach (ushort page in new ushort[] { 0xFF90, 0xFF82 })
            {
                ushort usagePage = page;
                Task.Factory.StartNew(() => ListenForHeadset(usagePage, stopListening.Token),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            try
            {
                watchers = BluetoothDevices.Watch(() =>
                {
                    if (closing || !desktop.IsHandleCreated) return;
                    try { desktop.BeginInvoke(new Action(ScheduleRefresh)); } catch (InvalidOperationException) { }
                });
            }
            catch { }
        }

        private void ListenForHeadset(ushort page, CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    string path = BatteryReaders.HeadsetPath(page);
                    if (path != null)
                    {
                        using (var channel = new HidChannel(path))
                        {
                            while (!stop.IsCancellationRequested)
                            {
                                var reading = BatteryReaders.HeadsetReport(channel.Read(1000));
                                if (reading == null || stop.IsCancellationRequested) continue;
                                desktop.BeginInvoke(new Action(() => ReceiveHeadset(reading)));
                            }
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (OperationCanceledException) { }
                catch (AggregateException) { }
                catch (InvalidOperationException) { if (stop.IsCancellationRequested) return; }
                if (stop.WaitHandle.WaitOne(5000)) return;
            }
        }

        private async void CheckPlayback(object sender, EventArgs args)
        {
            if (closing || checkingPlayback) return;
            checkingPlayback = true;
            bool playing;
            try { playing = await Task.Run(() => HeadsetPlayback.Active()); }
            catch (Exception) { playing = false; }
            finally { checkingPlayback = false; }
            if (closing || !headsetTimer.Enabled) return;
            if (wasPlaying && !playing) refreshAfterPause = true;
            bool started = !wasPlaying && playing;
            wasPlaying = playing;
            if (started) DisplayConnected(false);
            if (playing || worker.IsBusy || debounce.Enabled) return;
            if (!refreshAfterPause && DateTime.UtcNow < nextHeadsetRetry) return;
            refreshAfterPause = false;
            Refresh(RefreshKind.HeadsetOnly);
        }

        private void LoadHeadsetHistory()
        {
            try
            {
                if (!File.Exists(headsetHistory)) return;
                string[] fields = File.ReadAllText(headsetHistory).Split(',');
                long ticks;
                int level;
                if (fields.Length != 2 || !Int64.TryParse(fields[0], out ticks) || !Int32.TryParse(fields[1], out level)) return;
                if (ticks < DateTime.UtcNow.AddHours(-6).Ticks || ticks > DateTime.UtcNow.Ticks || level < 0 || level > 100) return;
                lastHeadsetResponse = new DateTime(ticks, DateTimeKind.Utc);
                lastHeadsetReading = new BatteryReading(level, "");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void RememberHeadset(BatteryReading reading)
        {
            DateTime now = DateTime.UtcNow;
            bool save = lastHeadsetReading == null || reading.Level != lastHeadsetReading.Level ||
                now - lastHeadsetResponse > TimeSpan.FromSeconds(30);
            lastHeadsetResponse = now;
            lastHeadsetReading = reading;
            nextHeadsetRetry = reading.Level.HasValue ? DateTime.MaxValue : now.AddSeconds(10);
            if (!save) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(headsetHistory));
                File.WriteAllText(headsetHistory, reading.Level.HasValue ? now.Ticks + "," + reading.Level.Value : "");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void ReceiveHeadset(BatteryReading reading)
        {
            if (closing) return;
            int index = readings.FindIndex(r => r.Key == "headset");
            RememberHeadset(reading);
            if (index < 0) return;
            var old = readings[index];
            if (old.Battery.Display == reading.Display) return;
            readings[index] = new DeviceReading(old.Key, old.Label, old.Name, old.Connection, reading);
            headsetTimer.Start();
            DisplayConnected(false);
        }

        private void TrackHeadset()
        {
            int index = readings.FindIndex(r => r.Key == "headset");
            if (index < 0)
            {
                lastHeadsetReading = null;
                wasPlaying = refreshAfterPause = false;
                headsetTimer.Stop();
                return;
            }
            var device = readings[index];
            var battery = device.Battery;
            headsetTimer.Start();
            nextHeadsetRetry = DateTime.UtcNow.AddSeconds(10);
            if (battery.Level.HasValue || battery.Charging || battery.Disconnected)
            {
                RememberHeadset(battery);
            }
            else if (lastHeadsetReading != null)
            {
                TimeSpan age = DateTime.UtcNow - lastHeadsetResponse;
                BatteryReading previous = lastHeadsetReading;
                if (!previous.Disconnected && age >= TimeSpan.FromSeconds(5))
                {
                    if (!previous.Level.HasValue || age >= TimeSpan.FromHours(6)) return;
                    string stamp = L.T("на ","at ") + lastHeadsetResponse.ToLocalTime().ToString("HH:mm");
                    previous = new BatteryReading(previous.Level, stamp, false, true);
                }
                readings[index] = new DeviceReading(device.Key, device.Label, device.Name, device.Connection, previous);
            }
        }

        private void DisplayConnected(bool fullRefresh)
        {
            connected = readings.FindAll(device => device.IsConnected(wasPlaying));
            island.SetDevices(connected); desktop.SetReadings(connected, fullRefresh);
            popup.SetReadings(connected, fullRefresh);
            UpdateTray();
        }

        private void ScheduleRefresh()
        {
            if (closing) return;
            debounce.Stop(); debounce.Start();
        }

        private void Refresh(RefreshKind kind)
        {
            if (worker.IsBusy) { queued = true; return; }
            worker.RunWorkerAsync(kind);
        }

        private void CheckHover()
        {
            if (!hovering || menu.Visible) return;
            var cursor = Cursor.Position;
            var iconArea = new Rectangle(hoverAnchor.X - 15, hoverAnchor.Y - 15, 30, 30);
            if (!iconArea.Contains(cursor) && !(popup.Visible && popup.Bounds.Contains(cursor)))
            { popup.Hide(); hovering = false; return; }
            if (!popup.Visible && (DateTime.UtcNow - hoverStart).TotalMilliseconds >= 350) popup.ShowAt(hoverAnchor);
        }

        private void ToggleDesktop()
        {
            if (desktop.Visible) desktop.Hide(); else desktop.ShowOnDesktop();
            preferences.Save(desktop.Location, desktop.Visible);
            if (!menu.Visible) RebuildMenu();
        }

        private void RebuildMenu()
        {
            while (menu.Items.Count > 0) { var old = menu.Items[0]; menu.Items.RemoveAt(0); old.Dispose(); }
            if (connected.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("Устройства не подключены","No devices connected")) { Enabled = false });
            foreach (var device in connected)
                menu.Items.Add(new ToolStripMenuItem(device.Label + "   " + device.Battery.Display) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            tray.Text=island.NeedsTunnelLogin?L.T("Dashboard · нужен вход в Dev Tunnels","Dashboard · sign in to Dev Tunnels"):"Desktop Island";
            menu.Items.Add(island.NeedsTunnelLogin?L.T("Dashboard · войти в Dev Tunnels…","Dashboard · sign in to Dev Tunnels…"):L.T("Пульт телефона · Dashboard","Phone remote · Dashboard"),null,(s,e)=>island.OpenPhone());island.AddWakeMenu(menu);
            menu.Items.Add("Перевести текст…",null,(s,e)=>island.OpenTranslation());
            island.AddQuietMenu(menu);CoolingProfiles.Shared.AddMenu(menu);
            menu.Items.Add("Открытые окна…",null,(s,e)=>WindowCards.Open());
            menu.Items.Add(L.T("Настройки Desktop Island…","Desktop Island settings…"),null,(s,e)=>island.OpenSettings());
            if(island.CanNight)menu.Items.Add(island.NightLabel,null,(s,e)=>island.NightSwitch());
            menu.Items.Add(L.T("Развернуть островок","Expand island"),null,(s,e)=>island.Reveal()); menu.Items.Add(island.Active?L.T("Скрыть островок","Hide island"):L.T("Показать островок","Show island"),null,(s,e)=>island.Toggle());menu.Items.Add(desktop.Visible ? L.T("Скрыть виджет","Hide widget") : L.T("Показать виджет","Show widget"), null, (sender, args) => ToggleDesktop());
            menu.Items.Add(L.T("Обновить","Refresh"), null, (sender, args) => Refresh(RefreshKind.All));
            menu.Items.Add(L.T("Выход","Exit"), null, (sender, args) => ExitThread());
        }

        private void UpdateTray()
        {
            if (!menu.Visible) RebuildMenu();
            foreach (var device in connected)
            {
                if (!device.Battery.Level.HasValue || device.Battery.Stale) continue;
                if (device.Battery.Level > 15) warned.Remove(device.Key);
                else if (!device.Battery.Charging && warned.Add(device.Key))
                    tray.ShowBalloonTip(5000, L.T("Низкий заряд","Low battery"), device.Label + ": " + device.Battery.Display, ToolTipIcon.Warning);
            }
        }

        protected override void ExitThreadCore()
        {
            closing = true; island.Dispose();
            stopListening.Cancel();
            foreach (var watcher in watchers) { try { watcher.Stop(); } catch { } }
            timer.Stop(); hoverTimer.Stop(); debounce.Stop();
            timer.Dispose(); hoverTimer.Dispose(); debounce.Dispose(); headsetTimer.Dispose();
            tray.Visible = false; tray.Dispose(); if (drawing != null) drawing.Dispose();
            desktop.Dispose(); popup.Dispose(); menu.Dispose();
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--snapshot")
            {
                List<DeviceReading> readings = PeripheralInventory.Read();
                var lines = new List<string>();
                foreach (var reading in readings) lines.Add(reading.Label + "\t" + reading.Name + "\t" + reading.Connection + "\t" + reading.Battery.Display);
                File.WriteAllLines(args[1], lines, Encoding.UTF8);
                return;
            }
            if (args.Length == 2 && args[0] == "--render-widget")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var widget = new BatteryPanel(false))
                {
                    widget.PlaceOnDesktop(null);
                    bool playing = HeadsetPlayback.Active();
                    widget.SetReadings(PeripheralInventory.Read().FindAll(device => device.IsConnected(playing)));
                    using (var preview = new Bitmap(widget.Width, widget.Height))
                    {
                        widget.DrawToBitmap(preview, new Rectangle(0, 0, preview.Width, preview.Height));
                        preview.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                return;
            }
            if(!Hardware.SupportsOS()){MessageBox.Show("Desktop Island requires Windows 10 1903+ x64 / Windows 11.","Desktop Island");return;}
            if(Updates.Apply(args))return;
            bool created;
            using (var mutex = new Mutex(true, "Local\\PeripheralBatteryMonitor", out created))
            {
                if (!created) { try { using (var ev=EventWaitHandle.OpenExisting(Array.IndexOf(args,"--settings")>=0?@"Local\DesktopIslandSettings":@"Local\DesktopIslandReveal"))ev.Set(); } catch {} return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if(Updates.Pending())return;
                try{Config.Read();}catch{MessageBox.Show("Cannot access the settings folder. Move the portable copy to a writable folder.","Desktop Island");return;}
                Task.Run(()=>Hardware.Detect());
                if(Config.First)using(var welcome=new Welcome()){
                    if(welcome.ShowDialog()!=DialogResult.OK)return;
                }
                try{Config.Save();}catch{MessageBox.Show("Cannot write settings.","Desktop Island");return;}
                Host.ResolveResources();
                if(Array.IndexOf(args,"--rust-trial")>=0)AudioKernel.Enabled=AudioKernel.Available;
                Application.Run(new TrayMonitor());
            }
        }
    }
}
