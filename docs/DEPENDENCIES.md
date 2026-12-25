# Dependances (v1.8)

## References entre projets

| Projet | References |
| --- | --- |
| `OkScript.Domain` | aucune |
| `OkScript.Application` | `OkScript.Domain` |
| `OkScript.Infrastructure` | `OkScript.Domain`, `OkScript.Application` |
| `OkScript.App` | `OkScript.Domain`, `OkScript.Application`, `OkScript.Infrastructure` |
| `OkScript.Infrastructure.Tests` | `OkScript.Infrastructure`, `OkScript.Application` |

Aucun cycle. Les regles de couche sont verifiees par `scripts/Test-ProjectReferences.ps1`.

## Packages NuGet

| Projet | Package | Version |
| --- | --- | --- |
| Infrastructure | `Microsoft.Data.Sqlite` | 8.0.11 (epingle) |
| Tests | `Microsoft.NET.Test.Sdk` | 17.12.0 |
| Tests | `xunit` | 2.9.3 |
| Tests | `xunit.runner.visualstudio` | 3.0.1 |

`Microsoft.Data.Sqlite` 8.0.11 est epingle dans `OkScript.Infrastructure.csproj` ; il apporte SQLite natif (SQLitePCLRaw.bundle_e_sqlite3) sans telechargement manuel. Les futures dependances (DI, logging) doivent aussi etre epinglees. Base par defaut : `%LOCALAPPDATA%\OkScriptHybrid\data\okscript.db` (jamais le dossier d'installation).

## SDK et frameworks

- Cible : `net8.0` et `net8.0-windows` (WPF), `LangVersion 12.0`.
- SDK installe sur la machine de qualification : `.NET 10.0.405` (pas de SDK .NET 8). Le SDK 10 compile `net8.0` apres restauration des packs de reference.
- Machine de qualification reelle : Windows 10/11 x64.

## Dependances runtime externes

| Dependance | Usage | Defaut |
| --- | --- | --- |
| Python 3.11+ + ok-script | runtime MCP, taches | chemin exige par `RuntimeOptions` / `OK_SCRIPT_PROJECT` |
| OpenCV, ultralytics, pytesseract | outils vision optionnels | non telecharges automatiquement |
| LDPlayer 9 (`ldconsole.exe`, `adb.exe`) | emulateurs et ADB | `C:\LDPlayer\LDPlayer9` (configurable via `LdPlayerOptions`) |
| Fichier connexion MCP | `logs/mcp/connections/<pid>-<port>.json` | secret local, jamais journalise |

## Tests existants

- `dotnet test OkScript.sln -c Release` : 226 tests xUnit.
- `python -m pytest integration/python/tests tests/python -v` : 13 tests Python.
