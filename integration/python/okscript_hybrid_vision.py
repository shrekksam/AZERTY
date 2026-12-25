"""Optional OpenCV / OCR / YOLO tools for ok-script's local MCP server.

This module is deliberately opt-in. It does not modify ok-script's built-in
screenshot tool and does not capture an emulator by itself. image_path must be
readable by the Python runtime process on the same machine.
"""
from __future__ import annotations

import importlib.util
import os
from pathlib import Path
from typing import Any

_IMAGE_EXTENSIONS = {".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff"}


def _module_available(name: str) -> bool:
    try:
        return importlib.util.find_spec(name) is not None
    except (ImportError, ValueError):
        return False


def vision_capabilities() -> dict[str, Any]:
    """Report optional packages without importing or installing them."""
    cv_available = _module_available("cv2")
    yolo_available = _module_available("ultralytics")
    ocr_available = _module_available("pytesseract")
    cv_version = None
    yolo_version = None
    if cv_available:
        try:
            import cv2  # type: ignore
            cv_version = str(cv2.__version__)
        except Exception:
            cv_available = False
    if yolo_available:
        try:
            from ultralytics import __version__ as yolo_version  # type: ignore
        except Exception:
            yolo_version = "installed"
    return {
        "openCvAvailable": cv_available,
        "ocrAvailable": ocr_available,
        "yoloAvailable": yolo_available,
        "openCvVersion": cv_version,
        "yoloVersion": yolo_version,
        "ocrEngine": "pytesseract (Tesseract executable required)" if ocr_available else None,
        "supportedImageExtensions": sorted(_IMAGE_EXTENSIONS),
    }


def analyze_image(
    image_path: str,
    enable_ocr: bool = True,
    enable_yolo: bool = False,
    model_path: str | None = None,
    confidence: float = 0.25,
) -> dict[str, Any]:
    """Analyze an existing local image; never downloads a model or image."""
    path = Path(image_path).expanduser().resolve(strict=True)
    if not path.is_file() or path.suffix.lower() not in _IMAGE_EXTENSIONS:
        raise ValueError("image_path must reference an existing supported image file")
    if not 0.0 <= float(confidence) <= 1.0:
        raise ValueError("confidence must be between 0 and 1")
    if enable_yolo and not model_path:
        raise ValueError("model_path is required when enable_yolo is true")

    try:
        import cv2  # type: ignore
    except ImportError as exc:
        raise RuntimeError("OpenCV is unavailable; install the optional vision dependencies") from exc

    image = cv2.imread(os.fspath(path))
    if image is None:
        raise ValueError("OpenCV could not decode the image")
    height, width = image.shape[:2]
    warnings: list[str] = []
    ocr_text: str | None = None
    detections: list[dict[str, Any]] = []

    if enable_ocr:
        try:
            import pytesseract  # type: ignore
            ocr_text = pytesseract.image_to_string(image)
        except ImportError:
            warnings.append("OCR indisponible : module pytesseract absent")
        except Exception as exc:
            warnings.append(f"OCR indisponible : {type(exc).__name__}: {exc}")

    if enable_yolo:
        model_file = Path(str(model_path)).expanduser().resolve(strict=True)
        if not model_file.is_file():
            raise ValueError("model_path must reference an existing local model file")
        try:
            from ultralytics import YOLO  # type: ignore
        except ImportError as exc:
            raise RuntimeError("YOLO indisponible : installer le profil ultralytics optionnel") from exc
        model = YOLO(os.fspath(model_file))
        prediction = model.predict(source=image, conf=float(confidence), verbose=False)
        for item in prediction:
            names = item.names
            for box in item.boxes:
                x1, y1, x2, y2 = [float(v) for v in box.xyxy[0].tolist()]
                class_id = int(box.cls[0].item())
                detections.append({
                    "label": str(names.get(class_id, class_id)),
                    "confidence": float(box.conf[0].item()),
                    "x1": x1, "y1": y1, "x2": x2, "y2": y2,
                })

    return {
        "imagePath": os.fspath(path),
        "width": int(width),
        "height": int(height),
        "ocrText": ocr_text,
        "detections": detections,
        "warnings": warnings,
    }


def register_vision_tools(mcp: Any) -> None:
    """Register tools on the existing MCP server instance supplied by the host."""
    @mcp.tool()
    def vision_capabilities() -> dict[str, Any]:
        """Return installed optional vision capabilities."""
        return globals()["vision_capabilities"]()

    @mcp.tool()
    def analyze_image(
        image_path: str,
        enable_ocr: bool = True,
        enable_yolo: bool = False,
        model_path: str | None = None,
        confidence: float = 0.25,
    ) -> dict[str, Any]:
        """Analyze an existing local image with selected optional engines."""
        return globals()["analyze_image"](
            image_path, enable_ocr, enable_yolo, model_path, confidence
        )
