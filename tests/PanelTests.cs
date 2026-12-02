using System;
using System.Drawing;
using System.IO;
using PowerMonitor;

class PanelTests {
    static void Check(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
    static int Main() {
        var prefs = new Preferences();
        int alerts = 0;
        var sample = new Reading { id = "example", name = "Example Mouse", source = "sample" };
        string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "state.json");
        Action<int?> poll = level => {
            sample.level = level;
            var snap = new Snapshot { rows = new[] { sample }, absent = new string[0] };
            prefs.Apply(snap, r => alerts++);
        };
        try {
            var bar = new TaskbarDock { Bar = new Rectangle(-1600, 700, 1600, 60) };
            var strip = new Size(202,52);
            var now = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            Check(Peer.Due(DateTime.MinValue,now) && !Peer.Due(now,now.AddSeconds(20)));
            Check(!Peer.Due(now,now.AddSeconds(3599)) && Peer.Due(now,now.AddHours(1)));
            Check(bar.Slot(strip).IsEmpty);
            bar.Buttons.Add(new Rectangle(-80,700,80,60));
            bar.Buttons.Add(new Rectangle(-900,700,500,60));
            var slot = bar.Slot(strip);
            Check(bar.Bar.Contains(slot) && slot.Right == -88 && !bar.Buttons.Exists(b => b.IntersectsWith(slot)));
            bar.Buttons.Add(bar.Bar);
            Check(bar.Slot(strip).IsEmpty);
            Check(!Peer.ValidHost("example --flag") && !Peer.ValidHost("-other") && Peer.ValidHost("lab-box.example"));
            string direct = "pong from example (100.64.0.2) via 192.0.2.17:41641 in 4ms";
            string relay = "pong from example (100.64.0.2) via DERP(test) in 30ms";
            Check(Peer.Classify(relay + "\n" + direct, ip => ip.ToString() == "192.0.2.17") == PeerState.Local);
            Check(Peer.Classify(direct, ip => false) == PeerState.Reachable);
            Check(Peer.Classify(relay, ip => true) == PeerState.Reachable);
            Check(Peer.Classify("timeout", ip => true) == PeerState.Unconfirmed);
            poll(20); Check(alerts == 0 && !sample.Low);
            poll(19); Check(alerts == 1 && sample.Low);
            poll(null); Check(alerts == 1 && sample.Text == "无法读取");
            prefs.Save(temp);
            prefs = Preferences.Load(temp);
            poll(0); Check(alerts == 1 && sample.Text == "0%");
            poll(20); poll(18); Check(alerts == 2);
            var missing = new Snapshot { rows = new Reading[0], absent = new string[0] };
            Check(prefs.Apply(missing, r => alerts++)[0].Text == "无法读取");
            missing.absent = new[] { "sample" };
            Check(prefs.Apply(missing, r => alerts++)[0].Text == "离线");
            Check(alerts == 2);
            Rectangle area = new Rectangle(-1920, -120, 1920, 1040);
            Size size = new Size(300, 200);
            Check(Preferences.Position(area, size, null, null) == new Point(-312, 708));
            Check(Preferences.Position(area, size, -200, 9000) == new Point(-1920, 720));
            Console.WriteLine("Panel state, alerts, persistence and placement passed.");
            return 0;
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
            if (Directory.Exists(Path.GetDirectoryName(temp))) Directory.Delete(Path.GetDirectoryName(temp));
        }
    }
}
