"""Pure evaluation of vision conditions (YOLO detection or OCR text) on an observation.

The handler returns a ConditionResult-like dictionary. It never triggers an action
and never talks to MCP, ADB or the filesystem.
"""
from __future__ import annotations

from typing import Any

from vision_result_models import VisionAnalysisResult

SUPPORTED_EVALUATORS = ("yolo", "ocr")
SUPPORTED_OCR_OPERATORS = ("equals", "notequals", "contains", "startswith", "endswith")


def _condition_value(condition: dict[str, Any], *names: str) -> Any:
    for name in names:
        if name in condition:
            return condition[name]
    lowered = {str(key).lower(): value for key, value in condition.items()}
    for name in names:
        if name.lower() in lowered:
            return lowered[name.lower()]
    return None


def _false(evaluator: str, message: str, actual: str | None = None) -> dict[str, Any]:
    return {"isSatisfied": False, "evaluatorType": evaluator, "actualValue": actual, "message": message}


def evaluate_vision_condition(result: VisionAnalysisResult | dict[str, Any], condition: dict[str, Any]) -> dict[str, Any]:
    """Evaluate a condition on a VisionAnalysisResult and return a plain result dict."""
    if not isinstance(condition, dict):
        raise ValueError("condition must be an object")
    observation = result if isinstance(result, VisionAnalysisResult) else VisionAnalysisResult.from_dict(result)
    evaluator = _condition_value(condition, "evaluator_type", "evaluatorType", "evaluator", "type")
    if not isinstance(evaluator, str) or not evaluator.strip():
        raise ValueError("condition evaluator_type is required")
    evaluator = evaluator.strip().lower()
    if evaluator not in SUPPORTED_EVALUATORS:
        raise ValueError(f"unsupported vision evaluator: {evaluator}")

    if evaluator == "yolo":
        return _evaluate_yolo(observation, condition)
    return _evaluate_ocr(observation, condition)


def _evaluate_yolo(observation: VisionAnalysisResult, condition: dict[str, Any]) -> dict[str, Any]:
    threshold = _condition_value(condition, "threshold", "confidence_threshold", "confidenceThreshold")
    if threshold is None:
        threshold = 0.5
    if isinstance(threshold, bool) or not isinstance(threshold, (int, float)) or not 0.0 <= float(threshold) <= 1.0:
        raise ValueError("threshold must be between 0 and 1")
    threshold = float(threshold)
    target = _condition_value(condition, "target_class", "targetClass", "label")
    if target is not None and (not isinstance(target, str) or not target.strip()):
        raise ValueError("target_class must be a non-empty string or null")
    target = target.strip() if isinstance(target, str) else None

    matches = [
        d for d in observation.detections
        if d.confidence >= threshold and (target is None or d.label.lower() == target.lower())
    ]
    if not matches:
        label = f"'{target}'" if target else "correspondante"
        return _false("yolo", f"aucune detection {label} avec confiance >= {threshold:g}")
    best = max(matches, key=lambda d: d.confidence)
    actual = f"{best.confidence:.4f}".rstrip("0").rstrip(".")
    return {
        "isSatisfied": True,
        "evaluatorType": "yolo",
        "actualValue": actual,
        "message": f"detection '{best.label}' confiance {actual} >= {threshold:g}",
    }


def _evaluate_ocr(observation: VisionAnalysisResult, condition: dict[str, Any]) -> dict[str, Any]:
    expected = _condition_value(condition, "expected_text", "expectedText", "text")
    if expected is None:
        right = condition.get("right")
        if isinstance(right, dict):
            expected = right.get("literal", right.get("value"))
        elif isinstance(right, str):
            expected = right
    if not isinstance(expected, str):
        raise ValueError("expected_text is required for an OCR condition")

    operator = _condition_value(condition, "operator", "op")
    operator = "equals" if operator is None else str(operator).strip().lower()
    if operator not in SUPPORTED_OCR_OPERATORS:
        raise ValueError(f"unsupported OCR operator: {operator}")

    text = observation.ocr_text or ""
    actual = text
    if operator == "equals":
        satisfied = text.strip().lower() == expected.strip().lower()
    elif operator == "notequals":
        satisfied = text.strip().lower() != expected.strip().lower()
    elif operator == "contains":
        satisfied = expected.lower() in text.lower()
    elif operator == "startswith":
        satisfied = text.lower().startswith(expected.lower())
    else:
        satisfied = text.lower().endswith(expected.lower())

    message = f"OCR '{operator}' sur '{expected}' : {'present' if satisfied else 'absent'}"
    return {"isSatisfied": satisfied, "evaluatorType": "ocr", "actualValue": actual, "message": message}
