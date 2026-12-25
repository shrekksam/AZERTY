import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

import vision_result_models as models  # noqa: E402
import vision_condition_handler as handler  # noqa: E402


def make_result(ocr_text=None, detections=None, serial="emulator-5554"):
    return models.VisionAnalysisResult.from_dict({
        "imagePath": "C:/tmp/screen.png",
        "width": 720,
        "height": 1280,
        "ocrText": ocr_text,
        "detections": detections or [],
        "warnings": [],
        "deviceSerial": serial,
    })


class VisionConditionHandlerTests(unittest.TestCase):
    def test_yolo_detection_above_threshold_is_satisfied(self):
        result = make_result(detections=[
            {"label": "button", "confidence": 0.82, "x1": 1, "y1": 2, "x2": 30, "y2": 40},
        ])
        out = handler.evaluate_vision_condition(result, {"evaluator_type": "yolo", "target_class": "button", "threshold": 0.7})
        self.assertTrue(out["isSatisfied"])
        self.assertEqual(out["evaluatorType"], "yolo")
        self.assertEqual(out["actualValue"], "0.82")

    def test_yolo_detection_below_threshold_is_not_satisfied(self):
        result = make_result(detections=[
            {"label": "button", "confidence": 0.55, "x1": 1, "y1": 2, "x2": 30, "y2": 40},
        ])
        out = handler.evaluate_vision_condition(result, {"evaluator_type": "yolo", "target_class": "button", "threshold": 0.7})
        self.assertFalse(out["isSatisfied"])

    def test_yolo_without_detection_is_not_satisfied(self):
        result = make_result()
        out = handler.evaluate_vision_condition(result, {"evaluator_type": "yolo", "target_class": "button"})
        self.assertFalse(out["isSatisfied"])

    def test_yolo_invalid_threshold_is_rejected(self):
        result = make_result()
        with self.assertRaises(ValueError):
            handler.evaluate_vision_condition(result, {"evaluator_type": "yolo", "threshold": 1.5})

    def test_ocr_present_and_absent(self):
        present = make_result(ocr_text="Etat OK valide")
        absent = make_result(ocr_text="Erreur reseau")
        cond = {"evaluator_type": "ocr", "operator": "contains", "expected_text": "ok"}
        self.assertTrue(handler.evaluate_vision_condition(present, cond)["isSatisfied"])
        self.assertFalse(handler.evaluate_vision_condition(absent, cond)["isSatisfied"])

    def test_ocr_empty_text_is_not_satisfied_for_contains(self):
        result = make_result(ocr_text=None)
        out = handler.evaluate_vision_condition(result, {"evaluator_type": "ocr", "operator": "contains", "expected_text": "ok"})
        self.assertFalse(out["isSatisfied"])
        self.assertEqual(out["actualValue"], "")

    def test_ocr_equals_is_case_insensitive(self):
        result = make_result(ocr_text="  Etat OK ")
        out = handler.evaluate_vision_condition(result, {"evaluator_type": "ocr", "operator": "equals", "expected_text": "ETAT ok"})
        self.assertTrue(out["isSatisfied"])

    def test_ocr_missing_expected_text_is_rejected(self):
        result = make_result(ocr_text="x")
        with self.assertRaises(ValueError):
            handler.evaluate_vision_condition(result, {"evaluator_type": "ocr"})

    def test_unsupported_evaluator_is_rejected(self):
        result = make_result()
        with self.assertRaises(ValueError):
            handler.evaluate_vision_condition(result, {"evaluator_type": "unknown"})

    def test_result_models_validate_payloads(self):
        with self.assertRaises(ValueError):
            models.VisionAnalysisResult.from_dict({"imagePath": "x.png", "width": 0, "height": 10})
        parsed = make_result(detections=[{"label": "a", "confidence": 0.5, "x1": 0, "y1": 0, "x2": 1, "y2": 1}])
        self.assertEqual(parsed.detections[0].label, "a")
        self.assertEqual(parsed.device_serial, "emulator-5554")


if __name__ == "__main__":
    unittest.main()
