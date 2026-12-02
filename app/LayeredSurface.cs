using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PowerMonitor {
    internal static class LayeredSurface {
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader {
            public uint size;
            public int width, height;
            public ushort planes, depth;
            public uint compression, imageSize;
            public int xResolution, yResolution;
            public uint colors, importantColors;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Blend { public byte operation, flags, opacity, alphaFormat; }

        [DllImport("gdi32.dll", SetLastError=true)] static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll", SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info,
            uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,
            IntPtr screenDC, IntPtr destination, ref Size size, IntPtr sourceDC,
            ref Point origin, uint colorKey, ref Blend blend, uint flags);

        internal static void Paint(IntPtr hwnd, Size size, Action<Graphics> draw) {
            if (size.Width <= 0 || size.Height <= 0) return;
            var info = new BitmapHeader { size = (uint)Marshal.SizeOf(typeof(BitmapHeader)),
                width = size.Width, height = -size.Height, planes = 1, depth = 32 };
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new Win32Exception();
            IntPtr dib = IntPtr.Zero, old = IntPtr.Zero;
            try {
                IntPtr pixels;
                dib = CreateDIBSection(dc, ref info, 0, out pixels, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) throw new Win32Exception();
                using (var surface = new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,pixels))
                using (var g = Graphics.FromImage(surface)) {
                    g.Clear(Color.Transparent);
                    draw(g);
                }
                old = SelectObject(dc,dib);
                if (old == IntPtr.Zero || old == new IntPtr(-1)) throw new Win32Exception();
                var origin = Point.Empty;
                var blend = new Blend { opacity = 255, alphaFormat = 1 };
                if (!UpdateLayeredWindow(hwnd,IntPtr.Zero,IntPtr.Zero,ref size,dc,ref origin,0,ref blend,2))
                    throw new Win32Exception();
            } finally {
                if (old != IntPtr.Zero && old != new IntPtr(-1)) SelectObject(dc,old);
                DeleteDC(dc);
                if (dib != IntPtr.Zero) DeleteObject(dib);
            }
        }
    }
}
