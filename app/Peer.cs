using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PowerMonitor {
    internal enum PeerState { Checking, Local, Reachable, Unconfirmed, MissingClient }

    internal static class Peer {
        internal static bool Due(DateTime lastCheck, DateTime now) {
            return lastCheck == DateTime.MinValue || now - lastCheck >= TimeSpan.FromHours(1);
        }
        internal static bool ValidHost(string host) {
            return !String.IsNullOrEmpty(host) && host.Length <= 253 &&
                Regex.IsMatch(host, @"\A[a-zA-Z0-9](?:[a-zA-Z0-9.-]*[a-zA-Z0-9])?\z") &&
                !host.Contains("..");
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ForwardRow {
            public uint destination, mask, policy, nextHop, interfaceIndex, type, protocol, age,
                        nextHopAS, metric1, metric2, metric3, metric4, metric5;
        }
        [DllImport("iphlpapi.dll")]
        static extern uint GetBestRoute(uint destination, uint source, out ForwardRow route);

        static bool IsOnWifi(IPAddress addr) {
            ForwardRow route;
            if (GetBestRoute(BitConverter.ToUInt32(addr.GetAddressBytes(), 0), 0, out route) != 0 ||
                route.nextHop != 0) return false;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                if (nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211 ||
                    nic.OperationalStatus != OperationalStatus.Up || !nic.Supports(NetworkInterfaceComponent.IPv4)) continue;
                var ipv4 = nic.GetIPProperties().GetIPv4Properties();
                if (ipv4 != null && ipv4.Index == route.interfaceIndex) return true;
            }
            return false;
        }

        internal static PeerState Classify(string output, Func<IPAddress, bool> onWifi) {
            bool answered = false;
            foreach (string raw in output.Split('\n')) {
                string line = raw.Trim();
                if (!line.StartsWith("pong from ", StringComparison.Ordinal)) continue;
                answered = true;
                var direct = Regex.Match(line, @" via (\d{1,3}(?:\.\d{1,3}){3}):\d+ in ");
                IPAddress ip;
                if (direct.Success && IPAddress.TryParse(direct.Groups[1].Value, out ip) &&
                    ip.AddressFamily == AddressFamily.InterNetwork && onWifi(ip)) return PeerState.Local;
            }
            return answered ? PeerState.Reachable : PeerState.Unconfirmed;
        }

        internal static PeerState Probe(string host) {
            if (!ValidHost(host)) return PeerState.Unconfirmed;
            string cli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                      "Tailscale", "tailscale.exe");
            if (!File.Exists(cli)) return PeerState.MissingClient;
            var start = new ProcessStartInfo(cli, "ping --c 2 --timeout 2s " + host) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (var process = Process.Start(start)) {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(6500)) {
                    process.Kill();
                    return PeerState.Unconfirmed;
                }
                return Classify(output.GetAwaiter().GetResult(), IsOnWifi);
            }
        }

        internal static string Description(PeerState state) {
            switch (state) {
                case PeerState.Local: return "局域网在线";
                case PeerState.Reachable: return "设备在线，局域网待确认";
                case PeerState.Checking: return "正在检测";
                case PeerState.MissingClient: return "缺少 Tailscale 客户端";
                default: return "未确认在线";
            }
        }
    }
}
