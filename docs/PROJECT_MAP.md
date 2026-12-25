# Carte du projet (v1.6)

## Domain (`src/OkScript.Domain`)
- `RuntimeState.cs` : `RuntimeStatus` et `RuntimeState`.

## Application (`src/OkScript.Application`)
- `RuntimeOptions.cs` : options du runtime Python.
- `Diagnostics/ConnectionRetryPolicy.cs` : backoff exponentiel borne.
- `Vision/VisionModels.cs` : `VisionCapabilities`, `VisionDetection`, `VisionAnalysisResult`.
- `Vision/VisualActionPlanner.cs` : choix du tap depuis les detections YOLO.
- `Vision/VisualAutomationPolicy.cs` : bornes de la surveillance continue.
- `Vision/VisualDecisionEngine.cs` : decision Preview / Tap / attente.
- `Workflows/WorkflowDefinition.cs` : modele sequentiel (`steps`, `max_parallelism`, retries).
- `Workflows/WorkflowDefinitionLoader.cs` : chargement JSON, validation, resolution des chemins relatifs.
- `Workflows/WorkflowEngine.cs` : execution sequentielle avec retries/timeouts.
- `Workflows/MultiDeviceWorkflowRunner.cs` : voies paralleles par serial (etapes `ldplayer-adb` seulement).
- `Workflows/WorkerManager.cs`, `IWorkflowWorker.cs` : registre des workers.

## Infrastructure (`src/OkScript.Infrastructure`)
- `McpClient.cs`, `McpModels.cs`, `McpProtocolException.cs` : client MCP Streamable HTTP local (Bearer, session).
- `McpConnectionInfoReader.cs`, `McpConnectionInfo.cs` : lecture des connexions `logs/mcp/connections/<pid>-<port>.json`.
- `OkScriptTaskService.cs`, `OkScriptRunService.cs`, `McpRunRecord.cs`, `McpDeviceService.cs` : outils MCP ok-script.
- `PythonRuntimeManager.cs` : demarrage/arret du processus Python.
- `VisionService.cs`, `VisionAnalysisWorkflowWorker.cs`, `OkScriptTaskWorkflowWorker.cs` : workers `vision-analyze`, `okscript-task`.
- `LdPlayer/LdPlayerManager.cs`, `LdPlayerModels.cs`, `LdPlayerWindowService.cs` : `ldconsole list2`, association index/serial, fenetres.
- `LdPlayer/AdbInputService.cs`, `AdbBinaryCaptureService.cs`, `AdbDeviceCommandQueue.cs`, `AdbDisplayMetricsService.cs`, `ExternalProcessRunner.cs`, `LdPlayerAdbWorkflowWorker.cs` : commandes ADB par serial.
- `VisualAutomationService.cs`, `VisualAutomationMonitor.cs` : capture -> YOLO -> tap optionnel.
- `Diagnostics/DiagnosticLogger.cs`, `RuntimeHealthMonitor.cs`, `DiagnosticReportExporter.cs` : journal JSONL, sante, export.
- `WorkflowFileService.cs` : chargement de workflow.

## App WPF (`src/OkScript.App`)
- `App.xaml(.cs)`, `MainWindow.xaml(.cs)` : centre de controle, navigation, taches, MCP, workflow sequentiel.
- `LdPlayerDashboardWindow.xaml(.cs)` : inventaire LDPlayer, workflow multi-appareil, vision YOLO, surveillance continue, progression par appareil.
- `WorkflowEditorWindow.xaml(.cs)` : editeur de liste d'etapes JSON v1.6 (workers existants uniquement).

## Python (`integration/python`, `tests/python`)
- `okscript_hybrid_vision.py` : `vision_capabilities`, `analyze_image` (OpenCV, OCR, YOLO local).
- `okscript_hybrid_mcp_extension.py` : `list_devices`, `refresh_devices`.
- `tests/python/test_vision_extension.py` : 3 tests unittest/pytest.

## Flux principaux

1. **MCP** : `McpConnectionInfoReader` -> `McpClient` -> services taches/device/vision.
2. **Workflow sequentiel** : JSON -> `WorkflowDefinitionLoader` -> `WorkflowEngine` -> `WorkerManager` -> workers.
3. **Multi-appareil** : modele `device_serial="*"` -> expansion par serial -> `MultiDeviceWorkflowRunner` -> `WorkflowEngine` -> `LdPlayerAdbWorkflowWorker` -> `AdbDeviceCommandQueue`.
4. **Vision** : `LdPlayerDashboardWindow` -> `VisualAutomationService`/`Monitor` -> `AdbBinaryCaptureService` -> `VisionService` (MCP) -> `VisualDecisionEngine` -> `AdbInputService` (aperçu par defaut).
