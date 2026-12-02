using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        readonly Font rowFont = new Font("Microsoft YaHei UI", 9);
        readonly ToolTip tip = new ToolTip { InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 8000, UseFading = false };
        readonly Color ink = Color.FromArgb(234, 238, 242);
        readonly Color muted = Color.FromArgb(160, 173, 186);
        readonly object readerLock = new object();
        Process activeReader;
        volatile bool closing;
        bool scanning, dragging, moved, expanded, checkingPeer, checkedCorner;
        PeerState peerState = PeerState.Checking;
        DateTime lastPeer, nextDock;
        TaskbarDock dock;
        bool inspectingDock;
        Point grab, press;
        Point? detailOffset;
        string monitor;
        DateTime nextRead;
        List<Reading> rows = new List<Reading>();
        readonly HashSet<string> alternate = new HashSet<string>();
        const int Cell = 52;
        bool HasPeer { get { return Peer.ValidHost(prefs.peerHost); } }
        string emptyText = "正在读取…";

        internal PanelWindow(string path) {
            statePath = path;
            prefs = Preferences.Load(path);
            Text = "PowerMonitor";
            ForeColor = ink;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            AccessibleName = Text;
            toggle = new ToolStripMenuItem();
            toggle.Click += delegate { prefs.hidden = !prefs.hidden; prefs.Save(path); Place(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add(toggle);
            var dockItem = new ToolStripMenuItem("停靠副屏任务栏") { Checked = !prefs.floating };
            dockItem.Click += delegate {
                prefs.floating = !prefs.floating;
                prefs.Save(path); expanded = false; Place(); Present();
            };
            menu.Opening += delegate { dockItem.Checked = !prefs.floating; };
            menu.Items.Add(dockItem);
            menu.Items.Add("监测的电脑…", null, delegate { ConfigurePeer(); });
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
                if (HasPeer && !checkingPeer && Peer.Due(lastPeer,DateTime.UtcNow)) RefreshPeer();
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
            get { var cp = base.CreateParams; cp.ExStyle |= 0x00000080 | 0x08000000 | 0x00080000; return cp; }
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

        async void InspectDock(Rectangle screen) {
            inspectingDock = true;
            TaskbarDock result;
            try { result = await Task.Run(() => TaskbarDock.Inspect(screen)); }
            catch (Exception) { result = null; } // Explorer can rebuild its tree during an inspection.
            inspectingDock = false;
            if (closing) return;
            dock = result;
            nextDock = DateTime.UtcNow.AddSeconds(3);
            Place();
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
            if (!checkedCorner) {
                // Preserve the old panel's bottom-right dock when migrating from the list layout.
                checkedCorner = true;
                int oldHeight = 51 + 33 * Math.Max(1, prefs.devices.Count);
                int? oldRight = area.Width - 338 - prefs.x;
                int? oldBottom = area.Height - oldHeight - prefs.y;
                if (oldRight >= 0 && oldRight <= 12 && oldBottom >= 0 && oldBottom <= 12) {
                    prefs.x = prefs.y = null;
                    prefs.Save(statePath);
                }
            }
            if (!prefs.floating && !inspectingDock && DateTime.UtcNow >= nextDock)
                InspectDock(display.Bounds);
            int cells = Math.Max(rows.Count, HasPeer ? 0 : 1);
            bool barReady = !prefs.floating && dock != null && display.Bounds.Contains(dock.Bar) && dock.Current;
            var compact = new Size(16 + Cell * cells + (HasPeer ? 30 : 0), barReady ? Math.Min(52,dock.Bar.Height) : 52);
            Rectangle slot = barReady ? dock.Slot(compact) : Rectangle.Empty;
            var size = expanded ? new Size(308, 14 + 38 * (Math.Max(1, rows.Count) + (HasPeer ? 1 : 0))) : compact;
            size = new Size(Math.Min(size.Width, area.Width), Math.Min(size.Height, area.Height));
            var pos = Preferences.Position(area, size, prefs.x, prefs.y);
            var bounds = new Rectangle(pos, size);
            if (!slot.IsEmpty) {
                if (!expanded) bounds = slot;
                else {
                    int x = Math.Max(area.Left, Math.Min(area.Right-size.Width, slot.Right-size.Width));
                    int y = dock.Bar.Top >= area.Bottom ? area.Bottom-size.Height : area.Top;
                    bounds.Location = new Point(x,y);
                }
            }
            if (expanded && detailOffset.HasValue) {
                Point offset = detailOffset.Value;
                bounds.Location = Preferences.Position(area,size,offset.X,offset.Y);
            }
            bool needsSurface = !Visible || Size != bounds.Size;
            if (Bounds != bounds) Bounds = bounds;
            if (needsSurface) Present();
            if (!Visible) Show();
            if (!expanded && !slot.IsEmpty) dock.AboveTaskbar(Handle,bounds);
        }

        protected override void OnMouseEnter(EventArgs e) {
            base.OnMouseEnter(e);
            Present();
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            Present();
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) {
                grab = e.Location; press = Cursor.Position; dragging = true; moved = false; Capture = true;
                var target = Target();
                if (!expanded && prefs.floating && target != null && !inspectingDock)
                    InspectDock(target.Bounds);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (!dragging) { UpdateTip(e.X, e.Y); return; }
            if (!moved && Math.Abs(Cursor.Position.X-press.X) < SystemInformation.DragSize.Width / 2 &&
                          Math.Abs(Cursor.Position.Y-press.Y) < SystemInformation.DragSize.Height / 2) return;
            var target = Target();
            if (target == null) { Place(); return; }
            var area = target.WorkingArea;
            var cursor = Cursor.Position;
            moved = true;
            if (!expanded && !prefs.floating && dock != null && dock.Current &&
                dock.Bar.Contains(press) && Rectangle.Inflate(dock.Bar, SystemInformation.DragSize.Width,
                    SystemInformation.DragSize.Height).Contains(cursor)) return;
            var pos = Preferences.Position(area, Size, cursor.X - grab.X - area.Left,
                                                       cursor.Y - grab.Y - area.Top);
            var offset = new Point(pos.X - area.Left,pos.Y - area.Top);
            if (expanded) detailOffset = offset;
            else {
                prefs.floating = true;
                prefs.x = offset.X;
                prefs.y = offset.Y;
            }
            Location = pos;
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (dragging && !Capture) { dragging = false; prefs.Save(statePath); }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (dragging && e.Button == MouseButtons.Left) {
                dragging = false; Capture = false;
                if (!moved) {
                    detailOffset = null;
                    expanded = !expanded;
                    tip.SetToolTip(this, null);
                    Place();
                } else if (!expanded) {
                    if (dock != null && dock.Current && dock.Bar.Contains(Cursor.Position)) prefs.floating = false;
                    prefs.Save(statePath);
                    Place();
                }
            }
        }

        void UpdateTip(int x, int y) {
            string value = null;
            if (!expanded) {
                int index = x < 8 ? -1 : (x-8) / Cell;
                if (index >= 0 && index < rows.Count) value = rows[index].name + "  " + rows[index].Text;
                else if (HasPeer && x >= 8 + rows.Count * Cell) value = PeerText();
                else if (rows.Count == 0) value = emptyText;
                else value = "单击查看所有设备";
            } else if (HasPeer && y >= 7 + 38 * Math.Max(1, rows.Count)) value = PeerText();
            else if (y >= 7 && (y-7)/38 < rows.Count) {
                var row = rows[(y-7)/38];
                value = row.name + "  " + row.Text;
            }
            if (tip.GetToolTip(this) != (value ?? "")) tip.SetToolTip(this, value);
        }

        string PeerText() {
            string stamp = lastPeer == DateTime.MinValue ? "" : " · " + lastPeer.ToLocalTime().ToString("HH:mm") + " 检测";
            return prefs.peerHost + " · " + Peer.Description(peerState) + stamp;
        }

        async void RefreshPeer() {
            string host = prefs.peerHost;
            checkingPeer = true;
            PeerState result;
            try { result = await Task.Run(() => Peer.Probe(host)); }
            catch (Exception) { result = PeerState.Unconfirmed; }
            checkingPeer = false;
            if (closing || host != prefs.peerHost) return;
            peerState = result;
            lastPeer = DateTime.UtcNow;
            UpdateDescription();
            Present();
        }

        void UpdateDescription() {
            var descriptions = rows.Select(r => r.name + " " + r.Text).ToList();
            if (HasPeer) descriptions.Add(PeerText());
            AccessibleDescription = String.Join(" / ", descriptions);
            var pointer = PointToClient(Cursor.Position);
            if (ClientRectangle.Contains(pointer)) UpdateTip(pointer.X, pointer.Y);
        }

        void ConfigurePeer() {
            using (var dialog = new Form { Text = "监测的电脑", FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, MaximizeBox = false,
                ClientSize = new Size(318, 112), TopMost = true }) {
                var label = new Label { Text = "Tailscale 设备名（留空即可关闭）", Left = 12, Top = 12, AutoSize = true };
                var field = new TextBox { Left = 12, Top = 36, Width = 294, Text = prefs.peerHost ?? "" };
                var ok = new Button { Text = "保存", Left = 230, Top = 73, DialogResult = DialogResult.OK };
                dialog.Controls.AddRange(new Control[] { label, field, ok });
                dialog.AcceptButton = ok;
                while (dialog.ShowDialog() == DialogResult.OK) {
                    string name = field.Text.Trim();
                    if (name.Length == 0 || Peer.ValidHost(name)) {
                        if (String.Equals(name,prefs.peerHost,StringComparison.OrdinalIgnoreCase)) break;
                        prefs.peerHost = name; prefs.Save(statePath); lastPeer = DateTime.MinValue;
                        peerState = PeerState.Checking;
                        UpdateDescription(); Place(); Present(); break;
                    }
                    MessageBox.Show("请输入设备名或完整 DNS 名称。");
                }
            }
        }

        void Present() {
            if (!closing && IsHandleCreated) LayeredSurface.Paint(Handle, ClientSize, DrawPanel);
        }

        void Label(Graphics g, string text, Rectangle bounds, Color color, bool right = false) {
            using (var format = new StringFormat { Alignment = right ? StringAlignment.Far : StringAlignment.Near,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap })
            using (var inkBrush = new SolidBrush(color)) {
                g.DrawString(text,rowFont,inkBrush,bounds,format);
            }
        }
        void DrawPanel(Graphics g) {
            int w = ClientSize.Width;
            // Alpha zero passes clicks to the taskbar. Keep the interior hittable even between strokes.
            using (var hit = new SolidBrush(Color.FromArgb(1,0,0,0)))
                g.FillRectangle(hit,2,2,w-4,Height-4);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (expanded || ClientRectangle.Contains(PointToClient(Cursor.Position))) {
                using (var background = new SolidBrush(Color.FromArgb(28,33,39)))
                using (var shape = Gauges.RoundRect(new RectangleF(0,0,w,Height),12))
                    g.FillPath(background,shape);
            }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if (!expanded) {
                int diameter = Math.Min(44,Height-4);
                for (int i=0; i<rows.Count; i++)
                    Gauges.Device(g,rows[i],8 + i*Cell+(Cell-diameter)/2,(Height-diameter)/2,diameter,alternate.Contains(rows[i].id));
                if (HasPeer) {
                    int x = 8 + Cell*rows.Count;
                    if (rows.Count > 0) using (var line = new Pen(Gauges.Track)) g.DrawLine(line,x,Height/2-8,x,Height/2+8);
                    Gauges.Status(g,peerState,x+15,Height/2);
                } else if (rows.Count == 0) {
                    using (var p = new Pen(muted,2)) g.DrawLine(p,20,Height/2,34,Height/2);
                }
                return;
            }
            if (rows.Count == 0)
                Label(g, emptyText, new Rectangle(13, 7, w-26, 34), muted);
            int y = 7;
            foreach (var r in rows) {
                var color = r.Low ? Gauges.Red : r.level.HasValue ? ink : muted;
                Gauges.Device(g,r,10,y+3,30,alternate.Contains(r.id));
                Label(g, r.name, new Rectangle(45, y, w-132, 36), color);
                Label(g, r.Text, new Rectangle(w-85, y, 74, 34), color, true);
                y += 38;
            }
            if (HasPeer) {
                y = 7 + Math.Max(rows.Count,1)*38;
                Gauges.Status(g,peerState,22,y+17);
                Label(g,PeerText(),new Rectangle(40,y,w-49,34),ink);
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
            emptyText = failed ? "无法读取" : "未检测到已连接的设备";
            rows = prefs.Apply(snap, r => tray.ShowBalloonTip(5000, "设备电量低", r.name + "  " + r.Text,
                                                           ToolTipIcon.Warning))
                        .Where(r => r.connected && !r.offline)
                        .OrderBy(r => r.name, StringComparer.CurrentCultureIgnoreCase).ToList();
            alternate.Clear();
            foreach (var group in prefs.devices.GroupBy(d => d.kind)) {
                int index = 0;
                foreach (var device in group) if (index++ % 2 == 1) alternate.Add(device.id);
            }
            UpdateDescription();
            prefs.Save(statePath);
            Place();
            Present();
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
            tip.Dispose();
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
