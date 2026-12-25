"""Optional MCP tools for the WPF control center.

Integration target: ok-script 3.0.28.
This module is intentionally an extension, not a replacement for ok-script.
"""
from __future__ import annotations

from typing import Any


def register_device_tools(mcp: Any, device_manager: Any) -> None:
    """Register read-only device inventory tools on ok-script's MCPServer."""

    @mcp.tool()
    def list_devices() -> dict[str, Any]:
        """Return the current DeviceManager inventory without changing selection.

        Fields are deliberately allow-listed; hardware identifiers and internal
        objects are not serialized.
        """
        manager = device_manager
        if manager is None:
            return {"devices": [], "available": False,
                    "message": "DeviceManager is not initialized."}

        devices = []
        for index, item in enumerate(manager.get_devices()):
            if not isinstance(item, dict):
                continue
            devices.append({
                "id": str(item.get("address") or item.get("nick") or f"device-{index}"),
                "name": str(item.get("nick") or item.get("device") or "Unknown device"),
                "kind": str(item.get("device") or "unknown"),
                "connected": bool(item.get("connected", False)),
                "address": str(item.get("address") or ""),
                "resolution": str(item.get("resolution") or ""),
                "player_id": item.get("player_id"),
            })
        return {"devices": devices, "available": True}

    @mcp.tool()
    def refresh_devices() -> dict[str, Any]:
        """Schedule a DeviceManager refresh and return immediately."""
        manager = device_manager
        if manager is None:
            return {"accepted": False, "message": "DeviceManager is not initialized."}
        manager.refresh()
        return {"accepted": True, "message": "Device refresh scheduled."}
