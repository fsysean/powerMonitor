using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PowerMonitor {
    internal sealed class PanelWindow : Form {
        readonly Preferences prefs;
        readonly string statePath;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem toggle;
        readonly Font headerFont = new Font("Segoe UI", 11, FontStyle.Bold);
        readonly Font rowFont = new Font("Microsoft YaHei UI", 10);
        readonly Color ink = Color.FromArgb(234, 238, 242);
        readonly Color muted = Color.FromArgb(160, 173, 186);
        readonly object readerLock = new object();
        Process activeReader;
        volatile bool closing;
        bool scanning, dragging;
        Point grab;
        string monitor;
        DateTime nextRead;
        List<Reading> rows = new List<Reading>();
        string emptyText = "正在读取…";

        internal PanelWindow(string path) {
            statePath = path;
            prefs = Preferences.Load(path);
            Text = "PowerMonitor";
            BackColor = Color.FromArgb(28, 33, 39);
            ForeColor = ink;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            AccessibleName = Text;
            toggle = new ToolStripMenuItem();
            toggle.Click += delegate { prefs.hidden = !prefs.hidden; prefs.Save(path); Place(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add(toggle);
            menu.Items.Add("退出", null, delegate { Close(); });
            menu.Opening += delegate { toggle.Text = prefs.hidden ? "显示面板" : "隐藏面板"; };
            tray = new NotifyIcon { Icon = MakeIcon(), Text = Text, Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += delegate { toggle.PerformClick(); };
            // Create the handle while hidden to receive display-change broadcasts.
            var handle = Handle;
            SystemEvents.DisplaySettingsChanging += DisplayChanging;
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            timer.Interval = 500;
            timer.Tick += delegate {
                Place();
                if (!scanning && DateTime.UtcNow >= nextRead) RefreshDevices();
            };
            timer.Start();
            Place();
            RefreshDevices();
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        static Icon MakeIcon() {
            using (var bitmap = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bitmap))
            using (var fill = new SolidBrush(Color.FromArgb(75, 215, 170))) {
                g.Clear(Color.Transparent);
                g.FillRectangle(Brushes.White, 1, 7, 27, 18);
                g.FillRectangle(Brushes.White, 28, 12, 3, 8);
                g.FillRectangle(Brushes.Black, 4, 10, 21, 12);
                g.FillRectangle(fill, 5, 11, 15, 10);
                IntPtr h = bitmap.GetHicon();
                try { using (var icon = Icon.FromHandle(h)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x00000080 | 0x08000000; return cp; }
        }
        void DisplayChanging(object sender, EventArgs e) { if (!closing) BeginInvoke((Action)Hide); }
        void DisplayChanged(object sender, EventArgs e) { if (!closing) BeginInvoke((Action)Place); }
        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x007E && Visible) Hide(); // WM_DISPLAYCHANGE
            base.WndProc(ref m);
        }

        Screen Target() {
            var secondary = Screen.AllScreens.Where(s => !s.Primary).ToList();
            if (monitor == null && secondary.Count > 0) monitor = secondary[0].DeviceName;
            if (secondary.Count == 1) monitor = secondary[0].DeviceName;
            return secondary.Find(s => s.DeviceName == monitor);
        }

        void Place() {
            if (closing) return;
            var display = Target();
            if (prefs.hidden || display == null) {
                if (Visible) Hide();
                dragging = false;
                return;
            }
            var area = display.WorkingArea;
            var size = new Size(Math.Min(338, area.Width),
                Math.Min(51 + 33 * Math.Max(1, rows.Count), area.Height));
            var pos = Preferences.Position(area, size, prefs.x, prefs.y);
            var bounds = new Rectangle(pos, size);
            if (Bounds != bounds) Bounds = bounds;
            if (!Visible) Show();
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { grab = e.Location; dragging = true; Capture = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (!dragging) return;
            var target = Target();
            if (target == null) { Place(); return; }
            var area = target.WorkingArea;
            var cursor = Cursor.Position;
            var pos = Preferences.Position(area, Size, cursor.X - grab.X - area.Left,
                                                       cursor.Y - grab.Y - area.Top);
            prefs.x = pos.X - area.Left;
            prefs.y = pos.Y - area.Top;
            Location = pos;
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (dragging && !Capture) { dragging = false; prefs.Save(statePath); }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; prefs.Save(statePath); }
        }

        const TextFormatFlags LabelStyle = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                                         TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            int w = ClientSize.Width;
            TextRenderer.DrawText(e.Graphics, Text, headerFont, new Rectangle(13, 2, w-26, 39), ink, LabelStyle);
            using (var pen = new Pen(Color.FromArgb(62, 72, 82)))
                e.Graphics.DrawLine(pen, 14, 41, w-14, 41);
            if (rows.Count == 0)
                TextRenderer.DrawText(e.Graphics, emptyText, rowFont, new Rectangle(13, 45, w-26, 33), muted, LabelStyle);
            int y = 45;
            foreach (var r in rows) {
                var color = r.Low ? Color.Salmon : r.level.HasValue ? ink : muted;
                TextRenderer.DrawText(e.Graphics, r.name, rowFont, new Rectangle(13, y, w-114, 33), color, LabelStyle);
                TextRenderer.DrawText(e.Graphics, r.Text, rowFont, new Rectangle(w-101, y, 88, 33), color,
                                      LabelStyle | TextFormatFlags.Right);
                y += 33;
            }
        }

        Snapshot Read() {
            var start = new ProcessStartInfo {
                FileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DeviceReader", "DeviceReader.exe"),
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            };
            using (var child = new Process { StartInfo = start }) {
                lock (readerLock) {
                    if (closing) throw new OperationCanceledException();
                    child.Start();
                    activeReader = child;
                }
                try {
                    var output = child.StandardOutput.ReadToEndAsync();
                    if (!child.WaitForExit(30000)) {
                        child.Kill();
                        throw new TimeoutException();
                    }
                    if (child.ExitCode != 0) throw new IOException("Device reader failed");
                    return new JavaScriptSerializer().Deserialize<Snapshot>(output.Result);
                } finally { lock (readerLock) activeReader = null; }
            }
        }

        async void RefreshDevices() {
            scanning = true;
            Snapshot snap;
            try { snap = await Task.Run((Func<Snapshot>)Read); }
            catch (Exception) { snap = null; }
            if (closing) return;
            bool failed = snap == null || snap.rows == null || snap.absent == null;
            if (failed) snap = new Snapshot { rows = new Reading[0], absent = new string[0] };
            emptyText = failed ? "无法读取" : "未发现无线设备";
            rows = prefs.Apply(snap, r => tray.ShowBalloonTip(5000, "设备电量低", r.name + "  " + r.Text,
                                                           ToolTipIcon.Warning));
            AccessibleDescription = String.Join(" / ", rows.Select(r => r.name + " " + r.Text));
            prefs.Save(statePath);
            Place();
            Invalidate();
            scanning = false;
            nextRead = DateTime.UtcNow.AddSeconds(10);
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            closing = true;
            timer.Dispose();
            SystemEvents.DisplaySettingsChanging -= DisplayChanging;
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            lock (readerLock) {
                if (activeReader != null && !activeReader.HasExited) activeReader.Kill();
            }
            prefs.Save(statePath);
            tray.Visible = false;
            tray.Icon.Dispose();
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            rowFont.Dispose();
            headerFont.Dispose();
            base.OnFormClosed(e);
            Application.ExitThread();
        }
    }

    internal static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [STAThread] static void Main() {
            bool first;
            using (var mutex = new Mutex(true, @"Local\PowerMonitor.Panel", out first)) {
                if (!first) return;
                try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) {}
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                           "PowerMonitor", "state.json");
                using (var panel = new PanelWindow(path)) Application.Run();
            }
        }
    }
}
