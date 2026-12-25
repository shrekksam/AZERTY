# Porte de version v1.9 -> v2.0

Date de verification : 2026-12-25. Statut : **en attente de validation humaine**.

## Conditions de passage

| Condition | Etat | Preuve |
| --- | --- | --- |
| Compilation .NET 10 | OK | `Test-DotNetBuild.ps1` : Debug et Release, 0 avertissement, 0 erreur ; `net10.0` / `net10.0-windows`, `LangVersion 14.0`. |
| Tests | OK | 325 tests .NET (313 Infrastructure.Tests + 12 App.Tests) et 13 tests Python (pytest) reussis. |
| SQLite | OK (tests) | Migrations 001-004 versionnees et transactionnelles, depots et concurrence testes (lots 18.x, 19.3, 19.4). |
| Reprise | OK (tests) | `RecoveryEngine` (19 tests 18.4 + 10 tests 18.5) ; `RecoveryService` heberge dans `ApplicationComposition` (20.1). |
| Securite | OK (tests) | DPAPI, `SecretStore`, masquage des secrets dans les journaux, validation de chemins et de commandes, mode apercu par defaut (18 tests 20.3). |
| Isolation multi-appareils | OK (tests) | `DeviceExecutionCoordinator` : serial explicite, verrou par appareil, contexte isole, annulation individuelle, erreurs isolees (16 tests 20.4). |
| MCP | PARTIEL | Decouverte dynamique, sante, capacites, delais et reconnexion testes avec une sonde simulee ; `Test-McpConnection.ps1` pret ; **aucun serveur MCP reel joint** (repertoire `logs/mcp/connections` absent, runtime non lance). |
| Python | PARTIEL | `PythonProcessSupervisor` (demarrage unique, sortie centralisee et masquee, redemarrage borne) teste avec un lanceur simule ; 13 tests pytest reels reussis ; **aucunruntime MCP Python reel demarre**. |
| ADB | NON VERIFIE | `adb.exe` present (`C:\LDPlayer\LDPlayer9\adb.exe`), `adb devices -l` repond mais **aucun appareil connecte** ; `get-state` par serial non executable. |
| LDPlayer | PARTIEL | Installation detectee : `ldconsole.exe` et `adb.exe` presents, `ldconsole list2` retourne 2 instances (`#0 LDREEL`, `#1 LDPlayer-1`), toutes deux **arretees** ; correspondance reelle index <-> serial ADB non verifiee. |
| Arret propre | PARTIEL | Arret applicatif verifie en 20.2 (fermeture de MainWindow -> processus termine, base de test supprimee) ; arret avec runtime Python/MCP et appareils reels non execute. |
| Qualification automatisee | OK (partielle sur cette machine) | `Invoke-ReleaseValidation.ps1` : 6 controles, 3 OK, 0 ECHEC, 3 NON VERIFIE (ADB, LDPlayer, MCP). |

## Lots livres

| Lot | Contenu | Tests |
| --- | --- | --- |
| LOT-20.0 | Migration .NET 10, `Microsoft.Data.Sqlite` 10.0.16, publication win-x64. | build + 231 tests |
| LOT-20.1 | Composition applicative (`ApplicationServiceProvider`, `ApplicationComposition`, `RecoveryService` heberge, `AppComposition`). | 17 tests |
| LOT-20.2 | Reduction de `MainWindow`, ViewModel, services WPF, projet `OkScript.App.Tests`. Interface verifiee a l'ecran. | 12 tests |
| LOT-20.3 | Securite : DPAPI, coffre de secrets, masquage, validation de chemins/commandes, politique d'execution. | 18 tests |
| LOT-20.4 | Isolation multi-appareils : coordonnateur, verrous, annulation, contexte, politique d'echec. | 16 tests |
| LOT-20.5 | MCP (decouverte, sante, capacites, delais, reconnexion) et supervision Python (processus, sortie, redemarrage, sante). | 19 tests |
| LOT-20.6 | Scripts de qualification Windows : `Test-Environment`, `Test-DotNetBuild`, `Test-AllProjects`, `Test-PythonEnvironment`, `Test-AdbConnection`, `Test-LdPlayerInstallation`, `Test-McpConnection`, `Invoke-ReleaseValidation`. | execution reelle |

Convention des scripts : sortie `0` = OK, `1` = ECHEC, `2` = NON VERIFIE (outil, appareil ou instance indisponible).

## Verification finale executee (2026-12-25)

| Verification | Resultat |
| --- | --- |
| `scripts/Invoke-ReleaseValidation.ps1` | 3 OK, 0 ECHEC, 3 NON VERIFIE ; code de sortie 0 |
| `Test-Environment.ps1` | OK : Windows 10.0.26300, PowerShell 5.1, SDK .NET 10.0.405, Python 3.14.11, git 2.54.0, LDPlayer present |
| `Test-DotNetBuild.ps1` | OK : Debug et Release, 0 avertissement, 0 erreur |
| `Test-AllProjects.ps1` | OK : 325/325 tests .NET, 13/13 tests Python, XAML 16/16, JSON 7/7 ; 1 avertissement TD-01 (`LdPlayerDashboardWindow.xaml.cs`) |
| `Test-AdbConnection.ps1` | NON VERIFIE : `adb devices -l` repond, aucun appareil connecte |
| `Test-LdPlayerInstallation.ps1` | NON VERIFIE : 2 instances declarees, aucune demarree |
| `Test-McpConnection.ps1` | NON VERIFIE : repertoire `logs/mcp/connections` absent |
| `Test-PythonEnvironment.ps1` | OK (verifie dans `Test-AllProjects` via pytest ; script autonome present) |

## Limites connues a la porte v2.0

- Aucun essai reel avec un emulateur LDPlayer demarre, ADB sur appareil et serveur MCP Python lance : les criteres ADB, LDPlayer (correspondance index/serial) et MCP restent **non verifies sur machine reelle**. Pour completer : demarrer une instance LDPlayer puis lancer `scripts/Invoke-ReleaseValidation.ps1` avec le runtime MCP demarre.
- `LdPlayerDashboardWindow.xaml.cs` accede encore directement a `OkScript.Infrastructure` (TD-01, reporte en v2.1 ; signale comme avertissement par `Test-AllProjects.ps1`).
- Les nouveaux services 20.4 et 20.5 (coordonnateur multi-appareils, superviseur Python, moniteur MCP) sont livres et testes mais pas encore branches dans les chemins d'execution de l'interface WPF.
- `WorkflowJobExecutor` n'integre toujours pas `ControlFlowEngine` (TD-07) et exige un runtime MCP connecte pour l'execution reelle.
- Mode apercu par defaut conserve : aucune action tactile reelle sans autorisation explicite.
- Le chemin LDPlayer par defaut reste `C:\LDPlayer\LDPlayer9` (surchargeable via `LdPlayerOptions.InstallDirectory`).

## Decision demandee

Valider la porte v1.9 -> v2.0 pour demarrer la v2.1 (LOT-21.1 projet API, LOT-21.2 evenements temps reel, LOT-21.3 interface Web soumise a une decision humaine prealable sur le framework).
