using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PeripheralBattery
{
    internal sealed class WidgetPreferences
    {
        private readonly string path = Path.Combine(Config.Folder, "widget.ini");
        public Point? Location;
        public bool Visible = true;

        public WidgetPreferences()
        {
            try
            {
                if (!File.Exists(path)) return;
                string[] fields = File.ReadAllText(path).Split(',');
                int x, y;
                bool visible;
                if (fields.Length != 3 || !Int32.TryParse(fields[0], out x) || !Int32.TryParse(fields[1], out y) || !Boolean.TryParse(fields[2], out visible)) return;
                Location = new Point(x, y); Visible = visible;
            }
            catch { }
        }

        public void Save(Point location, bool visible)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, location.X + "," + location.Y + "," + visible);
                Location = location; Visible = visible;
            }
            catch { }
        }
    }

    internal sealed class BatteryPanel : Form
    {
        private readonly bool hover;
        private readonly Font titleFont = new Font("Segoe UI", 12, FontStyle.Bold);
        private readonly Font nameFont = new Font("Segoe UI", 10, FontStyle.Bold);
        private readonly Font detailsFont = new Font("Segoe UI", 8.5f);
        private readonly Color background = Color.FromArgb(22, 27, 35);
        private readonly Color separator = Color.FromArgb(42, 49, 61);
        private readonly Color text = Color.FromArgb(231, 236, 244);
        private readonly Color muted = Color.FromArgb(154, 168, 186);
        private List<DeviceReading> readings = new List<DeviceReading>();
        private DateTime updated;
        private Point dragOrigin, locationOrigin;
        private bool dragging;
        private int scroll, visibleRows = 1;

        internal event Action RefreshRequested, HideRequested, PositionChangedByUser, DevicesChanged;

        public BatteryPanel(bool hover)
        {
            this.hover = hover;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = hover;
            BackColor = background;
            DoubleBuffered = true;
            ClientSize = new Size(342, 110);
            Text = L.T("Заряд устройств","Device batteries");
            if (!hover) MouseDown += BeginDrag;
            MouseMove += DragPanel;
            MouseUp += EndDrag;
            MouseWheel += ScrollPanel;
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var parameters = base.CreateParams; parameters.ExStyle |= 0x08000000 | 0x00000080; return parameters; }
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (!hover && message.Msg == 0x0219 && (message.WParam.ToInt64() == 7 || message.WParam.ToInt64() == 0x8000 || message.WParam.ToInt64() == 0x8004))
                if (DevicesChanged != null) DevicesChanged();
        }

        public void SetReadings(List<DeviceReading> devices, bool fullRefresh = true)
        {
            readings = devices;
            if (fullRefresh) updated = DateTime.Now;
            scroll = Math.Min(scroll, Math.Max(0, readings.Count - 1));
            ResizeToScreen(Screen.FromControl(this).WorkingArea);
            Invalidate();
        }

        private void ResizeToScreen(Rectangle work)
        {
            visibleRows = Math.Max(1, Math.Min(Math.Max(1, readings.Count), Math.Max(1, (work.Height - 90) / 47)));
            scroll = Math.Min(scroll, Math.Max(0, readings.Count - visibleRows));
            ClientSize = new Size(342, 50 + visibleRows * 47 + 13);
            Region old = Region;
            using (var shape = new GraphicsPath())
            {
                int radius = 16, w = ClientSize.Width, h = ClientSize.Height;
                shape.AddArc(0, 0, radius, radius, 180, 90); shape.AddArc(w - radius, 0, radius, radius, 270, 90);
                shape.AddArc(w - radius, h - radius, radius, radius, 0, 90); shape.AddArc(0, h - radius, radius, radius, 90, 90);
                shape.CloseFigure(); Region = new Region(shape);
            }
            if (old != null) old.Dispose();
            if (!hover) Location = Clamp(Location, work);
        }

        internal Point Clamp(Point point, Rectangle work)
        {
            return new Point(Math.Max(work.Left, Math.Min(point.X, work.Right - Width)), Math.Max(work.Top, Math.Min(point.Y, work.Bottom - Height)));
        }

        public void PlaceOnDesktop(Point? stored)
        {
            var work = Screen.PrimaryScreen.WorkingArea;
            if (stored.HasValue)
            {
                var match = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.Contains(stored.Value));
                if (match != null) { work = match.WorkingArea; Location = Clamp(stored.Value, work); return; }
            }
            Location = new Point(work.Right - Width - 24, work.Top + 24);
        }

        public void ShowAt(Point pointer)
        {
            Rectangle work = Screen.FromPoint(pointer).WorkingArea;
            ResizeToScreen(work);
            int y = pointer.Y - Height - 12;
            if (y < work.Top) y = pointer.Y + 18;
            Location = Clamp(new Point(pointer.X - Width + 18, y), work);
            if (!Visible) Show();
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        private const uint KeepPositionSizeAndFocus = 0x0013;
        private const uint RootWindow = 2, PreviousWindow = 3;

        private static string WindowClass(IntPtr window)
        {
            var kind = new StringBuilder(128);
            GetClassName(window, kind, kind.Capacity);
            return kind.ToString();
        }

        public void RestoreDesktopLayer()
        {
            if (hover || !Visible || dragging || WindowState == FormWindowState.Minimized) return;
            var center = PointToScreen(new Point(ClientSize.Width / 2, ClientSize.Height / 2));
            IntPtr covering = WindowFromPoint(center);
            if (covering == Handle || covering == IntPtr.Zero) return;

            // Show Desktop can place Explorer's icon view above visible tool windows.
            IntPtr shell = GetAncestor(covering, RootWindow);
            string kind = WindowClass(shell);
            if (kind != "Progman" && kind != "WorkerW") return;
            IntPtr above = GetWindow(shell, PreviousWindow);
            if (above == Handle) return;
            if (above != IntPtr.Zero && (GetWindowLong(above, -20) & 8) != 0) above = IntPtr.Zero;
            if (GetAncestor(WindowFromPoint(center), RootWindow) != shell) return;
            SetWindowPos(Handle, above, 0, 0, 0, 0, KeepPositionSizeAndFocus);
        }

        public void ShowOnDesktop()
        {
            IntPtr active = GetForegroundWindow();
            Show();
            if (active == IntPtr.Zero || active == Handle || (GetWindowLong(active, -20) & 8) != 0) return;
            string kind = WindowClass(active);
            if (kind == "Progman" || kind == "WorkerW" || kind == "Shell_TrayWnd") return;
            SetWindowPos(Handle, active, 0, 0, 0, 0, KeepPositionSizeAndFocus);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(background);
            TextRenderer.DrawText(g, L.T("Заряд устройств","Device batteries"), titleFont, new Rectangle(15, 9, 250, 22), text, TextFormatFlags.NoPadding);
            string stamp = updated == DateTime.MinValue ? L.T("Обновление…","Refreshing…") : L.T("Обновлено в ","Updated at ") + updated.ToString("HH:mm");
            TextRenderer.DrawText(g, stamp, detailsFont, new Rectangle(16, 29, 240, 16), muted, TextFormatFlags.NoPadding);
            if (!hover)
            {
                TextRenderer.DrawText(g, "↻", titleFont, new Rectangle(285, 8, 24, 25), muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "×", titleFont, new Rectangle(310, 8, 24, 25), muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            using (var line = new Pen(separator)) g.DrawLine(line, 14, 47, Width - 14, 47);
            if (readings.Count == 0)
            {
                TextRenderer.DrawText(g, updated == DateTime.MinValue ? L.T("Поиск устройств…","Finding devices…") : L.T("Устройства не подключены","No devices connected"), nameFont, new Rectangle(16, 62, Width - 32, 27), muted, TextFormatFlags.NoPadding);
                return;
            }
            for (int i = 0; i < visibleRows && i + scroll < readings.Count; i++)
            {
                DeviceReading device = readings[i + scroll];
                BatteryReading battery = device.Battery;
                int y = 52 + i * 47;
                string number = battery.Level.HasValue ? battery.Level.Value + "%" : "—";
                Color fill = LevelColor(battery);
                TextRenderer.DrawText(g, device.Label, nameFont, new Rectangle(16, y, 246, 20), text, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, number, nameFont, new Rectangle(263, y, 63, 20), fill, TextFormatFlags.Right | TextFormatFlags.NoPadding);
                string subtitle = device.Name == device.Label ? device.Connection : device.Name;
                if (!battery.Level.HasValue) subtitle += " · " + battery.Status;
                else if (battery.Charging) subtitle += L.T(" · зарядка"," · charging");
                else if (battery.Stale) subtitle += L.T(" · последнее"," · last known") + (String.IsNullOrEmpty(battery.Status) ? "" : " " + battery.Status);
                else if (!String.IsNullOrEmpty(battery.Status)) subtitle += " · " + battery.Status;
                TextRenderer.DrawText(g, subtitle, detailsFont, new Rectangle(16, y + 19, Width - 34, 16), muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                using (var track = new SolidBrush(separator)) g.FillRectangle(track, 16, y + 36, Width - 32, 4);
                if (battery.Level.HasValue)
                    using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, 16, y + 36, (Width - 32) * battery.Level.Value / 100f, 4);
            }
            if (readings.Count > visibleRows)
            {
                using (var brush = new SolidBrush(muted))
                    g.FillRectangle(brush, Width - 5, 50 + scroll * (Height - 60) / readings.Count, 2, Math.Max(8, visibleRows * (Height - 60) / readings.Count));
            }
        }

        internal static Color LevelColor(BatteryReading battery)
        {
            if (battery.Charging) return Color.FromArgb(100, 177, 251);
            if (!battery.Level.HasValue || battery.Stale) return Color.FromArgb(153, 167, 182);
            if (battery.Level <= 15) return Color.FromArgb(240, 98, 105);
            if (battery.Level <= 35) return Color.FromArgb(245, 188, 81);
            return Color.FromArgb(95, 205, 160);
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Y < 38 && e.X >= 310) { if (HideRequested != null) HideRequested(); return; }
            if (e.Y < 38 && e.X >= 285) { if (RefreshRequested != null) RefreshRequested(); return; }
            dragging = true; dragOrigin = Cursor.Position; locationOrigin = Location; Capture = true;
        }

        private void DragPanel(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Point mouse = Cursor.Position;
            Location = Clamp(new Point(locationOrigin.X + mouse.X - dragOrigin.X, locationOrigin.Y + mouse.Y - dragOrigin.Y), Screen.FromPoint(mouse).WorkingArea);
        }

        private void EndDrag(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false; Capture = false;
            if (PositionChangedByUser != null) PositionChangedByUser();
        }

        private void ScrollPanel(object sender, MouseEventArgs e)
        {
            scroll = Math.Max(0, Math.Min(Math.Max(0, readings.Count - visibleRows), scroll - Math.Sign(e.Delta)));
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { titleFont.Dispose(); nameFont.Dispose(); detailsFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
