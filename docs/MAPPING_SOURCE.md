# Correspondance des sources — ok-script 3.0.28

Ce document distingue les composants observés dans l'archive des composants C# proposés.

## Inventaire vérifié

- 585 entrées ZIP.
- 9 040 351 octets décompressés.
- 277 fichiers Python sous `ok/`.
- 103 fichiers dans `tests/`.
- Sources natives principales : `native/wgc.cpp`, `native/vision.cpp`,
  `native/desktop.cpp`.
- Architecture documentée dans `docs/architecture.md`.
- Dépendances déclarées dans `pyproject.toml`.
- Serveur MCP dans `ok/core/mcp_server.py`.

## Matrice de migration

| Source | Fonction constatée | Décision |
|---|---|---|
| `ok/core/events.py` | Événements framework-neutral | Garder Python ; relayer les événements utiles via MCP ou extension |
| `ok/core/mcp_server.py` | Serveur MCP local | Réutiliser |
| `ok/task/TaskExecutor.py` | Exécuteur et file de jobs | Garder Python |
| `ok/task/task.py` | API de tâches, interaction, OCR | Garder Python |
| `ok/device/DeviceManager.py` | Gestion des appareils et méthodes | Garder Python |
| `ok/device/capture_methods/` | Backends de capture | Garder Python/C++ |
| `ok/device/interaction_methods/` | Méthodes d'interaction | Garder Python |
| `ok/feature/Feature.py` | Modèle de feature | Garder Python |
| `ok/feature/FeatureSet.py` | Ensemble de features | Garder Python |
| `ok/feature/Box.py` | Géométrie des zones | Garder Python ; DTO C# séparé si affichage |
| `ok/ocr/` | Intégration OCR et modèles | Garder Python |
| `ok/child_session/` | Agent et protocole de session enfant | Garder Python |
| `native/wgc.cpp` | Windows Graphics Capture | Garder dans extension native |
| `native/vision.cpp` | Vision native | Garder dans extension native |
| `native/desktop.cpp` | Fonctions desktop natives | Garder dans extension native |
| `ok/ui/qt/` | Interface Qt | Ne pas embarquer dans la nouvelle UI WPF |

## Points de dépendance

`pyproject.toml` déclare Python >= 3.11. Le socle dépend notamment de `mcp==2.3.0`.
Les extras incluent `default`, `qt`, `adb`, `ocr` et `dev`.
OpenCV n'est pas inclus dans les profils et doit être choisi séparément selon le besoin.

## API MCP observée

Dans `ok/core/mcp_server.py`, `create_mcp_app` enregistre :
`list_skills`, `get_skill`, `list_tasks`, `reload_tasks`, `run_task`, `run_code`,
`get_run_status`, `stop_task`, `exit_process`, `screenshot`.

Il n'y a pas d'outil `list_devices` dans la liste observée. Une vue périphériques
complète exige donc une extension Python contrôlée ou une autre source d'information
documentée. Ne pas simuler ces données comme si elles venaient du runtime.

## Tests existants

Les 103 fichiers sous `tests/` appartiennent à la suite Python du projet.
Ils ne sont pas convertibles automatiquement en tests xUnit. Ils doivent être conservés
et exécutés avec pytest dans l'environnement Python approprié.

## MCP tools confirmés dans ok/core/mcp_server.py (ok-script 3.0.28)

| Outil source | Paramètres confirmés | Façade C# |
|---|---|---|
| `list_tasks` | aucun | `ListTasksAsync` |
| `reload_tasks` | `task_ids: list[str] \| None` | `ReloadTasksAsync` |
| `run_task` | `file_path: str` (chemin absolu recommandé par la description MCP) | `RunTaskAsync` |
| `run_code` | `source: str` | `RunCodeAsync` (désactivé par défaut) |
| `get_run_status` | `run_id: str` | `GetRunStatusAsync` |
| `stop_task` | `run_id: str` | `StopTaskAsync` |
| `exit_process` | `reason: str` | `RequestRuntimeExitAsync` |
| `screenshot` | aucun | `ScreenshotAsync` |

Les réponses sont conservées sous forme `McpToolCallResult` afin de ne pas supposer la structure interne des objets renvoyés par le runtime. `run_code` exécute du code arbitraire avec les droits du processus Python : la façade refuse son appel par défaut.
