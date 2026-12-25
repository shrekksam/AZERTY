import importlib.util
import unittest
import tempfile
from pathlib import Path

MODULE_PATH = Path(__file__).parents[2] / "integration" / "python" / "okscript_hybrid_vision.py"
spec = importlib.util.spec_from_file_location("okscript_hybrid_vision", MODULE_PATH)
vision = importlib.util.module_from_spec(spec)
assert spec and spec.loader
spec.loader.exec_module(vision)


class VisionExtensionTests(unittest.TestCase):
    def test_capabilities_shape_is_stable(self):
        result = vision.vision_capabilities()
        self.assertIn("openCvAvailable", result)
        self.assertIn("ocrAvailable", result)
        self.assertIn("yoloAvailable", result)
        self.assertIn("supportedImageExtensions", result)

    def test_rejects_non_image_path(self):
        with self.assertRaises((ValueError, FileNotFoundError)):
            vision.analyze_image(__file__)

    def test_yolo_requires_model_path(self):
        with tempfile.NamedTemporaryFile(suffix=".png") as image_file:
            with self.assertRaises(ValueError):
                vision.analyze_image(image_file.name, enable_yolo=True)


if __name__ == "__main__":
    unittest.main()
