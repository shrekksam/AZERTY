# Dependances (v2.0)

## References entre projets

| Projet | References |
| --- | --- |
| `OkScript.Domain` | aucune |
| `OkScript.Application` | `OkScript.Domain` |
| `OkScript.Infrastructure` | `OkScript.Domain`, `OkScript.Application` |
| `OkScript.App` | `OkScript.Domain`, `OkScript.Application`, `OkScript.Infrastructure` |
| `OkScript.Infrastructure.Tests` | `OkScript.Infrastructure`, `OkScript.Application` |
| `OkScript.App.Tests` | `OkScript.App`, `OkScript.Application` (cible `net10.0-windows`, WPF) |

Aucun cycle. Les regles de couche sont verifiees par `scripts/Test-ProjectReferences.ps1`.

## Packages NuGet

| Projet | Package | Version |
| --- | --- | --- |
| Infrastructure | `Microsoft.Data.Sqlite` | 10.0.16 (epingle) |
| Infrastructure | `System.Security.Cryptography.ProtectedData` | 6.0.0 (epingle, DPAPI Windows) |
| Tests | `Microsoft.NET.Test.Sdk` | 17.12.0 |
| Tests | `xunit` | 2.9.3 |
| Tests | `xunit.runner.visualstudio` | 3.0.1 |

`Microsoft.Data.Sqlite` 10.0.16 est epingle dans `OkScript.Infrastructure.csproj` ; il apporte SQLite natif (SQLitePCLRaw 2.1.14, `e_sqlite3.dll`) sans telechargement manuel. Les futures dependances (DI, logging) doivent aussi etre epinglees. Base par defaut : `%LOCALAPPDATA%\OkScriptHybrid\data\okscript.db` (jamais le dossier d'installation).

## SDK et frameworks

- Cible : `net10.0` et `net10.0-windows` (WPF), `LangVersion 14.0` (migration LOT-20.0).
- SDK installe sur la machine de qualification : `.NET 10.0.405` ; runtimes `.NET 10.0.16` (Microsoft.NETCore.App et Microsoft.WindowsDesktop.App).
- Publication : `dotnet publish src/OkScript.App/OkScript.App.csproj -c Release -r win-x64 --self-contained false -o publish/win-x64` (dossier `publish/` ignore par Git).

## Dependances runtime externes

| Dependance | Usage | Defaut |
| --- | --- | --- |
| Python 3.11+ + ok-script | runtime MCP, taches | chemin exige par `RuntimeOptions` / `OK_SCRIPT_PROJECT` |
| OpenCV, ultralytics, pytesseract | outils vision optionnels | non telecharges automatiquement |
| LDPlayer 9 (`ldconsole.exe`, `adb.exe`) | emulateurs et ADB | `C:\LDPlayer\LDPlayer9` (configurable via `LdPlayerOptions`) |
| Fichier connexion MCP | `logs/mcp/connections/<pid>-<port>.json` | secret local, jamais journalise |

## Tests existants

- `dotnet test OkScript.sln -c Release` : 325 tests xUnit (313 Infrastructure.Tests + 12 App.Tests).
- `python -m pytest integration/python/tests tests/python -v` : 13 tests Python.
