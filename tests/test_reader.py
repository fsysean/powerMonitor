import sys
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "reader"))
from providers.base import DeviceStatus
from providers.bluetooth import K_BAT
from scan import bluetooth_rows, live_level, scan


def snapshot(connections, value):
    fake = "020000000001"
    root = "BTHENUM\\DEV_" + fake
    return {"devs": [{"id": root, "name": "Example Headset", "status": "OK"}],
            "props": [{"id": root, "key": K_BAT, "data": value}],
            "aep": [{"addr": fake, "conn": c, "err": None} for c in connections]}


class BatteryTests(unittest.TestCase):
    def test_link_and_percentage_are_independent(self):
        for conn, value, expected, offline in [
            ([True], 0, 0, False), ([True], 100, 100, False),
            ([True], None, None, False), ([True], 101, None, False),
            ([False], 80, None, True), ([], 80, None, False),
            ([False, None], 80, None, False), ([True, False], 83, 83, False),
        ]:
            with self.subTest(conn=conn, value=value):
                reading, = bluetooth_rows(snapshot(conn, value)).values()
                self.assertEqual((reading["level"], reading["offline"]), (expected, offline))
                self.assertEqual(reading["connected"], True in conn)

    def test_hid_saved_levels_are_never_live(self):
        for kwargs in ({"online": False}, {"polling_stale": True}, {"polling_paused": True},
                       {"approx": "charging (about 45% before it was plugged in)"}):
            self.assertIsNone(live_level(DeviceStatus("sample", "Example", 45, **kwargs)))
        self.assertEqual(live_level(DeviceStatus("sample", "Example", 0)), 0)

    def test_timeout_is_unknown_and_confirmed_receiver_removal_is_separate(self):
        with patch("scan.bluetooth_native.one_shot_snapshot", side_effect=TimeoutError), \
             patch("scan.InstanceGuard"), patch("scan.hidlist.interface_paths", return_value=set()), \
             patch("scan.PlayStationProvider") as controller:
            controller.return_value.poll.return_value = []
            self.assertEqual(scan(), {"rows": [], "absent": ["razer", "logitech"]})


if __name__ == "__main__":
    unittest.main()
