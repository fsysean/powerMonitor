using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace PowerMonitor {
    // Read the shell's layout through UI Automation; the panel owns its own window.
    internal sealed class TaskbarDock {
        internal Rectangle Bar;
        internal List<Rectangle> Buttons = new List<Rectangle>();
        IntPtr handle;
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int left, top, right, bottom; }
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string title);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flag);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

        static Rectangle BoundsOf(IntPtr hwnd) {
            NativeRect r;
            return GetWindowRect(hwnd,out r) ? Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom) : Rectangle.Empty;
        }

        internal bool Current { get { return IsWindowVisible(handle) && BoundsOf(handle) == Bar; } }

        internal void AboveTaskbar(IntPtr panel, Rectangle bounds) {
            var center = new Point(bounds.Left+bounds.Width/2, bounds.Top+bounds.Height/2);
            if (GetAncestor(WindowFromPoint(center),2) == handle)
                SetWindowPos(panel,new IntPtr(-1),0,0,0,0,0x13); // retain position/size, never activate
        }

        internal static TaskbarDock Inspect(Rectangle screen) {
            IntPtr hwnd = IntPtr.Zero;
            while ((hwnd = FindWindowEx(IntPtr.Zero,hwnd,"Shell_SecondaryTrayWnd",null)) != IntPtr.Zero) {
                Rectangle bar = BoundsOf(hwnd);
                if (!IsWindowVisible(hwnd) || !screen.Contains(bar) || bar.Width < bar.Height || bar.Height < 20)
                    continue;
                var result = new TaskbarDock { Bar = bar, handle = hwnd };
                var filter = new OrCondition(new[] {ControlType.Button, ControlType.CheckBox, ControlType.MenuItem,
                    ControlType.ListItem, ControlType.TabItem, ControlType.Text, ControlType.Image,
                    ControlType.ToolBar, ControlType.Edit, ControlType.SplitButton}.Select(type =>
                    (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty,type)).ToArray());
                var cache = new CacheRequest();
                cache.Add(AutomationElement.BoundingRectangleProperty);
                cache.Add(AutomationElement.IsOffscreenProperty);
                using (cache.Activate()) {
                    foreach (AutomationElement node in AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants,filter)) {
                        var props = node.Cached;
                        var b = props.BoundingRectangle;
                        if (props.IsOffscreen || b.IsEmpty || b.Width <= 0 || b.Height <= 0) continue;
                        var rect = Rectangle.FromLTRB((int)Math.Floor(b.Left),(int)Math.Floor(b.Top),
                                                      (int)Math.Ceiling(b.Right),(int)Math.Ceiling(b.Bottom));
                        if (rect.IntersectsWith(bar)) result.Buttons.Add(rect);
                    }
                }
                return result.Buttons.Count == 0 ? null : result;
            }
            return null;
        }

        internal Rectangle Slot(Size size) {
            const int gap = 8;
            if (size.Height > Bar.Height || Buttons.Count == 0) return Rectangle.Empty;
            int right = Bar.Right-gap;
            foreach (var button in Buttons.OrderByDescending(b => b.Right)) {
                if (right - Math.Max(Bar.Left,button.Right) >= size.Width+gap) break;
                right = Math.Min(right,button.Left-gap);
            }
            if (right-size.Width < Bar.Left+gap) return Rectangle.Empty;
            return new Rectangle(right-size.Width,Bar.Top+(Bar.Height-size.Height)/2,size.Width,size.Height);
        }
    }
}
