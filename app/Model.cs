using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace PowerMonitor {
    public class Reading {
        public bool connected { get; set; }
        public string kind { get; set; }
        public string id { get; set; }
        public string name { get; set; }
        public string source { get; set; }
        public int? level { get; set; }
        public bool offline { get; set; }
        public bool coarse { get; set; }

        public string Text {
            get {
                if (offline) return "离线";
                if (!level.HasValue) return "无法读取";
                return (coarse ? "约 " : "") + level.Value + "%";
            }
        }
        public bool Low { get { return !offline && level.HasValue && level.Value < 20; } }
    }

    public class Snapshot {
        public Reading[] rows { get; set; }
        public string[] absent { get; set; }
    }

    // Only identities and the low-battery latch survive an application restart.
    public class Device {
        public string kind { get; set; }
        public string id { get; set; }
        public string name { get; set; }
        public string source { get; set; }
        public bool warned { get; set; }
    }

    public class Preferences {
        public bool floating { get; set; }
        public string peerHost { get; set; }
        public bool hidden { get; set; }
        public int? x { get; set; }
        public int? y { get; set; }
        public List<Device> devices { get; set; }

        public Preferences() { devices = new List<Device>(); }

        public List<Reading> Apply(Snapshot snap, Action<Reading> notify) {
            var live = snap.rows.ToDictionary(r => r.id);
            foreach (var r in snap.rows) {
                var d = devices.Find(item => item.id == r.id);
                if (d == null) {
                    d = new Device { id = r.id };
                    devices.Add(d);
                }
                d.name = r.name;
                d.source = r.source;
                if (!String.IsNullOrEmpty(r.kind)) d.kind = r.kind;
                else r.kind = d.kind;
                if (r.offline || r.level < 0 || r.level > 100) r.level = null;
                if (!r.level.HasValue) continue;
                if (r.Low && !d.warned) notify(r);
                d.warned = r.Low;
            }
            return devices.Select(d => live.ContainsKey(d.id) ? live[d.id] :
                new Reading { id = d.id, name = d.name, source = d.source, kind = d.kind,
                              offline = snap.absent.Contains(d.source) })
                .OrderBy(r => r.offline ? 2 : r.level.HasValue ? 0 : 1)
                .ThenBy(r => r.name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Point Position(Rectangle area, Size size, int? x, int? y) {
            int maxX = Math.Max(0, area.Width - size.Width);
            int maxY = Math.Max(0, area.Height - size.Height);
            return new Point(area.Left + Math.Max(0, Math.Min(maxX, x ?? (maxX - 12))),
                             area.Top + Math.Max(0, Math.Min(maxY, y ?? (maxY - 12))));
        }

        public static Preferences Load(string path) {
            try {
                var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                if (p != null && p.devices != null && p.devices.All(d => d != null && d.id != null))
                    return p;
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
              catch (ArgumentException) {} catch (InvalidOperationException) {}
            return new Preferences();
        }

        public void Save(string path) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string data = new JavaScriptSerializer().Serialize(this);
                if (File.Exists(path) && File.ReadAllText(path) == data) return;
                File.WriteAllText(path + ".tmp", data, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
                else File.Move(path + ".tmp", path);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    }
}
