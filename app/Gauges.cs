using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PowerMonitor {
    internal static class Gauges {
        internal static readonly Color Mint = Color.FromArgb(132, 206, 181);
        internal static readonly Color Red = Color.FromArgb(255, 119, 119);
        internal static readonly Color Dim = Color.FromArgb(137, 148, 161);
        internal static readonly Color Track = Color.FromArgb(65, 74, 86);

        internal static GraphicsPath RoundRect(RectangleF r, float radius) {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Device(Graphics g, Reading r, float x, float y, float diameter, bool alternate) {
            var saved = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(diameter / 32, diameter / 32);
            var accent = r.Low ? Red : alternate ? Color.FromArgb(153, 184, 221) : Mint;
            using (var track = new Pen(Track, 2.3f))
            using (var arc = new Pen(accent, 2.5f))
            using (var glyph = new Pen(r.Low ? Red : r.level.HasValue ? Color.FromArgb(218,229,230) : Dim, 1.5f)) {
                var circle = new RectangleF(1.6f, 1.6f, 28.8f, 28.8f);
                if (!r.level.HasValue) track.DashStyle = DashStyle.Dot;
                g.DrawEllipse(track, circle);
                if (r.level == 100) g.DrawEllipse(arc, circle);
                else if (r.level > 0) {
                    arc.StartCap = arc.EndCap = LineCap.Round;
                    g.DrawArc(arc, circle, -90, r.level.Value * 3.6f);
                }
                glyph.LineJoin = LineJoin.Round;
                glyph.StartCap = glyph.EndCap = LineCap.Round;
                switch (r.kind) {
                    case "mouse":
                        if (r.source == "razer") {
                            // Angular shell and a lightning bolt distinguish the gaming mouse at a glance.
                            g.DrawPolygon(glyph,new[] {new Point(11,10),new Point(15,7),new Point(20,9),
                                new Point(23,18),new Point(20,24),new Point(14,25),new Point(9,20)});
                            using (var bolt = new SolidBrush(glyph.Color)) {
                                g.FillPolygon(bolt,new[] {new Point(18,10),new Point(12,17),new Point(16,17),
                                    new Point(14,23),new Point(21,14),new Point(17,14)});
                            }
                            break;
                        }
                        using (var p = RoundRect(new RectangleF(11,8,10,16),5)) g.DrawPath(glyph,p);
                        g.DrawLine(glyph,16,10,16,14);
                        break;
                    case "keyboard":
                        using (var p = RoundRect(new RectangleF(7.5f,10.5f,17,11),2)) g.DrawPath(glyph,p);
                        for (int i = 0; i < 4; i++) g.DrawLine(glyph,11+i*3,14,11.4f+i*3,14);
                        g.DrawLine(glyph,12,18,20,18);
                        break;
                    case "headset":
                        g.DrawArc(glyph,9,9,14,15,180,180);
                        g.DrawRectangle(glyph,9,16,3,6);
                        g.DrawRectangle(glyph,20,16,3,6);
                        break;
                    case "gamepad":
                        using (var p = RoundRect(new RectangleF(7.5f,11,17,10),4)) g.DrawPath(glyph,p);
                        g.DrawLine(glyph,10,16,14,16); g.DrawLine(glyph,12,14,12,18);
                        g.DrawLine(glyph,19,15,19.5f,15); g.DrawLine(glyph,21,17,21.5f,17);
                        break;
                    default:
                        g.DrawLines(glyph,new[] {new Point(12,12),new Point(20,20),new Point(16,24),
                            new Point(16,8),new Point(20,12),new Point(12,20)});
                        break;
                }
            }
            g.Restore(saved);
        }

        internal static void Status(Graphics g, PeerState state, float x, float y) {
            Color c = state == PeerState.Local ? Mint : state == PeerState.Reachable ?
                Color.FromArgb(233,187,120) : Dim;
            using (var halo = new SolidBrush(Color.FromArgb(31,c)))
            using (var core = new SolidBrush(c))
            using (var edge = new Pen(c, 1.4f)) {
                g.FillEllipse(halo,x-8,y-8,16,16);
                if (state == PeerState.Local || state == PeerState.Reachable) g.FillEllipse(core,x-3.5f,y-3.5f,7,7);
                else g.DrawEllipse(edge,x-3.5f,y-3.5f,7,7);
            }
        }
    }
}
