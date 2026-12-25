# Inventaire v1.6 (LOT-PRE-00)

## Source

- Archive : `OkScript-Hybrid-WPF-v1.6.zip`
- SHA-256 verifie : `3201d306efea0ca56a2109a0c2edc29d4682813f640fdb862b3cd527ed32f2fe` (identique a la reference).
- Racine projet : `OkScript-Hybrid-WPF-Starter`.
- Reference Git : commit initial `chore: import baseline OkScript Hybrid WPF v1.6`, tag `v1.6-baseline`.

## Compteurs (hors bin/obj/.git)

| Type | nombre |
| --- | --- |
| Projets `.csproj` | 5 |
| Solutions `.sln` | 1 (`OkScript.sln`) |
| Fichiers `.cs` | 29 sources / 15 tests / 4 scripts PowerShell |
| Fichiers `.xaml` | 4 (App, MainWindow, LdPlayerDashboardWindow, WorkflowEditorWindow) |
| Workflows JSON | 6 dans `samples/` (+ 1 politique visuelle) |
| Scripts Python | 2 dans `integration/python/`, 1 test dans `tests/python/` |

Inventaire detaille : `docs/file-inventory.csv`.

## Projets

| Projet | Cible | Role |
| --- | --- | --- |
| `OkScript.Domain` | `net8.0` | `RuntimeState` uniquement |
| `OkScript.Application` | `net8.0` | Workflows, vision, diagnostics (politiques) |
| `OkScript.Infrastructure` | `net8.0` | MCP, Python, LDPlayer/ADB, vision, automatisation visuelle, diagnostic |
| `OkScript.App` | `net8.0-windows` (WPF) | `MainWindow`, dashboard LDPlayer, editeur JSON v1.6 |
| `OkScript.Infrastructure.Tests` | `net8.0` | xUnit (50 tests) |

## Options communes

`src/Directory.Build.props` : `Nullable=enable`, `ImplicitUsings=enable`, `LangVersion=12.0`, `TreatWarningsAsErrors=true`.

## Packages NuGet

- Application / Infrastructure / App : aucun package.
- Tests : `Microsoft.NET.Test.Sdk 17.12.0`, `xunit 2.9.3`, `xunit.runner.visualstudio 3.0.1`.

## Etat Git initial

- Pas de depot Git dans l'archive : depot initialise, commit de reference et tag `v1.6-baseline` crees.

## Risques detectes par les scripts

- `scripts/Test-ProjectReferences.ps1` : acces `OkScript.Infrastructure` depuis deux vues WPF (`MainWindow.xaml.cs`, `LdPlayerDashboardWindow.xaml.cs`).
- Aucun port MCP code en dur dans `src/`.
- Aucune commande ADB sans `-s <serial>` dans `src/`.
- `scripts/Test-JsonFiles.ps1` : 7/7 JSON valides.
- `scripts/Test-XamlFiles.ps1` : 10/10 XML/XAML valides.
