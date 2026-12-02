"""One bounded scan for the desktop panel. Stdout is a private in-memory pipe."""
import hashlib
import json
import sys
from collections import defaultdict

from diagnostic_guard import InstanceGuard
from providers import bluetooth as bt
from providers import bluetooth_native, hidlist
from providers.base import is_coarse_reading
from providers.logitech import LogitechProvider
from providers.playstation import PlayStationProvider
from providers.razer import RazerProvider


def row(key, name, source, level=None, offline=False, coarse=False, kind="", connected=False):
    return dict(id=hashlib.sha256(key.encode()).hexdigest(), name=name, source=source,
                level=level, offline=offline, coarse=coarse, kind=kind, connected=connected)


def bluetooth_rows(snap):
    # Halo's group_devices may fall back to PnP status OK. Require an explicit
    # WinRT link for a percentage and keep roots even without a battery property.
    links = defaultdict(list)
    for endpoint in snap["aep"]:
        links[endpoint["addr"]].append(endpoint["conn"] if not endpoint["err"] else None)
    readings = {s.key: s for s in bt.group_devices(snap, [])}
    rows = {}
    for device in snap["devs"]:
        if not bt._is_root(device["id"]):
            continue
        mac = bt.mac_of(device["id"])
        key = "bt:" + mac
        states = links[mac]
        offline = bool(states) and all(s is False for s in states)
        reading = readings.get(key)
        level = reading.level if reading and True in states else None
        rows[key] = row(key, device["name"] or "Bluetooth", "bt", level, offline,
                        kind=reading.kind if reading else "", connected=True in states)
    return rows


def live_level(s):
    if not s.online or s.polling_stale or s.polling_paused:
        return None
    if s.approx and not is_coarse_reading(s):
        return None
    return s.level if type(s.level) is int and 0 <= s.level <= 100 else None


def scan():
    rows = {}
    absent = []
    try:
        rows = bluetooth_rows(bluetooth_native.one_shot_snapshot(timeout=12))
    except (OSError, RuntimeError, TimeoutError):
        pass
    guard = InstanceGuard()
    try:
        if guard.acquire():
            paths = hidlist.interface_paths()
            for source, provider, vid, pid in [
                ("razer", RazerProvider, 0x1532, 0x00C1),
                ("logitech", LogitechProvider, 0x046D, 0xC548),
                ("ps", PlayStationProvider, 0x054C, 0x0CE6),
            ]:
                if source != "ps" and paths is not None and not any(
                    f"vid_{vid:04x}&pid_{pid:04x}" in path for path in paths
                ):
                    absent.append(source)
                    continue
                try:
                    result = provider().poll()
                except (OSError, ValueError, RuntimeError):
                    continue
                for s in result:
                    level = live_level(s)
                    if source == "ps":
                        # Only join a controller to its paired Windows row using
                        # the physical identity proven by the upstream reader.
                        key = "bt:" + s.key.rsplit(":", 1)[-1].upper()
                        if key in rows:
                            current = rows[key]
                            current["kind"] = "gamepad"
                            if level is not None and not current["offline"]:
                                current["connected"] = True
                            if current["level"] is None and not current["offline"]:
                                current["level"] = level
                            continue
                    kind = s.kind or {"razer": "mouse", "ps": "gamepad"}.get(source, "")
                    rows[s.key] = row(s.key, s.name, source, level, coarse=is_coarse_reading(s), kind=kind,
                                      connected=s.online and not s.polling_stale and not s.polling_paused)
    finally:
        guard.close()
    return dict(rows=list(rows.values()), absent=absent)


if __name__ == "__main__":
    json.dump(scan(), sys.stdout, ensure_ascii=True)
