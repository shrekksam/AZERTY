import importlib.util
import json
import unittest
from pathlib import Path

MODULE_PATH = Path(__file__).parents[2] / "integration" / "python" / "okscript_hybrid_mcp_extension.py"
spec = importlib.util.spec_from_file_location("okscript_hybrid_mcp_extension", MODULE_PATH)
extension = importlib.util.module_from_spec(spec)
assert spec and spec.loader
spec.loader.exec_module(extension)


class FakeMcp:
    def __init__(self):
        self.tools = {}

    def tool(self):
        def register(func):
            self.tools[func.__name__] = func
            return func
        return register


class FakeDeviceManager:
    def __init__(self, devices):
        self._devices = devices

    def get_devices(self):
        return self._devices


ADDRESSES = ("127.0.0.1:5555", "emulator-5556")


class McpDeviceExtensionTests(unittest.TestCase):
    def list_devices(self, devices):
        mcp = FakeMcp()
        extension.register_device_tools(mcp, FakeDeviceManager(devices))
        return mcp.tools["list_devices"]()

    def test_inventory_does_not_expose_device_addresses(self):
        result = self.list_devices([
            {"address": ADDRESSES[0], "nick": "LDPlayer", "device": "adb",
             "connected": True, "resolution": "720x1280", "player_id": 0},
            {"address": ADDRESSES[1], "device": "adb", "connected": False},
        ])

        serialized = json.dumps(result)
        for address in ADDRESSES:
            self.assertNotIn(address, serialized)
        for device in result["devices"]:
            self.assertNotIn("address", device)

    def test_inventory_keeps_allow_listed_fields(self):
        result = self.list_devices([
            {"address": ADDRESSES[0], "nick": "LDPlayer", "device": "adb",
             "connected": True, "resolution": "720x1280", "player_id": 0},
            {"address": ADDRESSES[1], "device": "adb"},
        ])

        self.assertTrue(result["available"])
        self.assertEqual(result["devices"], [
            {"id": "LDPlayer", "name": "LDPlayer", "kind": "adb", "connected": True,
             "resolution": "720x1280", "player_id": 0},
            {"id": "device-1", "name": "adb", "kind": "adb", "connected": False,
             "resolution": "", "player_id": None},
        ])


if __name__ == "__main__":
    unittest.main()
