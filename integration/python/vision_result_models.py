"""Typed models for vision analysis observations used by condition handling.

These models are pure and local: they validate payloads returned by the optional
MCP vision tools and never capture images, download models or send input events.
"""
from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Any


@dataclass(frozen=True)
class VisionDetection:
    label: str
    confidence: float
    x1: float
    y1: float
    x2: float
    y2: float

    @classmethod
    def from_dict(cls, data: Any) -> "VisionDetection":
        if not isinstance(data, dict):
            raise ValueError("detection must be an object")
        label = data.get("label")
        if not isinstance(label, str) or not label.strip():
            raise ValueError("detection label must be a non-empty string")
        values = {}
        for key in ("confidence", "x1", "y1", "x2", "y2"):
            value = data.get(key)
            if not isinstance(value, (int, float)) or isinstance(value, bool) or not math.isfinite(float(value)):
                raise ValueError(f"detection {key} must be a finite number")
            values[key] = float(value)
        if not 0.0 <= values["confidence"] <= 1.0:
            raise ValueError("detection confidence must be between 0 and 1")
        return cls(
            label=label.strip(),
            confidence=values["confidence"],
            x1=values["x1"], y1=values["y1"], x2=values["x2"], y2=values["y2"],
        )


@dataclass(frozen=True)
class VisionAnalysisResult:
    image_path: str
    width: int
    height: int
    ocr_text: str | None = None
    detections: tuple[VisionDetection, ...] = ()
    warnings: tuple[str, ...] = ()
    device_serial: str | None = None

    @classmethod
    def from_dict(cls, data: Any) -> "VisionAnalysisResult":
        if not isinstance(data, dict):
            raise ValueError("vision result must be an object")
        image_path = data.get("imagePath", data.get("image_path"))
        if not isinstance(image_path, str) or not image_path.strip():
            raise ValueError("imagePath is required")
        width = data.get("width")
        height = data.get("height")
        if not isinstance(width, int) or isinstance(width, bool) or width <= 0:
            raise ValueError("width must be a positive integer")
        if not isinstance(height, int) or isinstance(height, bool) or height <= 0:
            raise ValueError("height must be a positive integer")
        ocr_text = data.get("ocrText", data.get("ocr_text"))
        if ocr_text is not None and not isinstance(ocr_text, str):
            raise ValueError("ocrText must be a string or null")
        raw_detections = data.get("detections") or []
        if not isinstance(raw_detections, list):
            raise ValueError("detections must be a list")
        detections = tuple(cls._detection(item) for item in raw_detections)
        raw_warnings = data.get("warnings") or []
        if not isinstance(raw_warnings, list) or any(not isinstance(w, str) for w in raw_warnings):
            raise ValueError("warnings must be a list of strings")
        serial = data.get("deviceSerial", data.get("device_serial"))
        if serial is not None and (not isinstance(serial, str) or not serial.strip()):
            raise ValueError("deviceSerial must be a non-empty string or null")
        return cls(
            image_path=image_path,
            width=width,
            height=height,
            ocr_text=ocr_text,
            detections=detections,
            warnings=tuple(raw_warnings),
            device_serial=serial.strip() if isinstance(serial, str) else None,
        )

    @staticmethod
    def _detection(item: Any) -> VisionDetection:
        return VisionDetection.from_dict(item)
