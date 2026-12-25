# Dette technique (etat v1.6)

## Corrige dans LOT-PRE-00

- [x] Solution sans configuration Release (MSB4121).
- [x] Erreurs de compilation de l'archive (CS8602, CS0118, CS0103, CS8604, CS1061, `using Xunit` manquant).

## Ouvert

| ID | Zone | Description | Lot cible |
| --- | --- | --- | --- |
| TD-01 | WPF | [~] 20.2 : `MainWindow` deplace dans `Views/`, vue mince sans acces Infrastructure (services dedies + ViewModel). Reste : `LdPlayerDashboardWindow.xaml.cs` accede encore directement a `OkScript.Infrastructure` (LDPlayer, ADB, vision, diagnostic) ; reporte en v2.1, signale comme avertissement par `Test-AllProjects.ps1`. | v2.1 |
| TD-02 | Moteur | [x] 17.3 : `WorkflowEngine` ne reessaie plus une action tactile apres timeout ; le graphe utilise `ControlFlowEngine`. | 17.3 |
| TD-03 | Workflows | [x] 17.1-17.3 : graphe, conditions, IF/ELSE, LOOP borne, WAIT et VERIFY livres ; compilation et edition graphique restent a faire. | 17.5 - 17.6 |
| TD-04 | Workflows | Modele de graphe et variables isolees livres (17.1) ; conditions, boucles et editeur graphique encore absents. | 17.2 - 17.6 |
| TD-05 | Vision | [x] 17.4 : service vision/OCR avec serial, seuil, timeout, annulation et handler Python ; capture reelle LDPlayer non testee. | 17.4 |
| TD-06 | Persistance | [x] 18.1-18.5 : base SQLite, migrations 001-003, contrats, depots, `RecoveryEngine` et tests etendus livres. Integration DI/UI hors perimetre (voir TD-01, TD-10). | 18.1 - 18.5 |
| TD-07 | Planification | [x] 19.1-19.4 : modeles, declencheurs, graphe de dependances, `TaskSchedulerEngine`, migration 004, depots SQLite, concurrence et `SchedulerWindow` WPF livres avec tests. Execution reelle des jobs via le moteur v1.6 (MCP requis + autorisation explicite) ; branchement du graphe et historique UI restent en 20.x. | 19.1 - 20.2 |
| TD-08 | MCP | [x] 20.5 : decouverte dynamique (`McpConnectionDiscovery`), moniteur de sante (`McpHealthMonitor`), registre de capacites, politique de delais, reconnexion bornee. `McpClient` garde son plafond HTTP de 30 s ; aucun serveur MCP reel joint (voir porte v2.0). | 20.5 |
| TD-09 | Securite | [x] 20.3 : `Infrastructure/Security` : DPAPI (`DpapiSecretProtector`), `SecretStore`, `SensitiveDataRedactor` branche dans `DiagnosticLogger`, `PathValidationService`, `CommandValidationService`, `SecurityPolicy`/`ScriptExecutionPolicy` (`run_code` desactive par defaut). | 20.3 |
| TD-10 | App WPF | [x] 20.2 : `MainWindow.xaml.cs` reduit a une vue mince ; responsabilites dans `MainWindowViewModel`, `McpConnectionService`, `WorkflowRunner`, `WorkerHealthMonitor`, `DiagnosticExportService`, `WorkflowFileService`, `WindowNavigationService`, `DialogService` et `AppComposition`. | 20.2 |
| TD-11 | App WPF | [x] 17.6 : editeur graphique livre ; `WorkflowEditorWindow` v1.6 conserve. | 17.6 |
| TD-12 | LDPlayer | [~] 20.6 : scripts `Test-LdPlayerInstallation.ps1` et `Test-AdbConnection.ps1` verifient `ldconsole.exe`, `adb.exe`, les instances et la correspondance index/serial ; chemin par defaut `C:\LDPlayer\LDPlayer9` surchargeable via `LdPlayerOptions.InstallDirectory`. Aucune instance demarree lors de la verification : association reelle index/serial non validee. | v2.0 (a completer sur machine reelle) |
| TD-13 | Build | [x] 20.0 : cibles `net10.0` / `net10.0-windows`, `LangVersion 14.0`, SDK 10.0.405 suffit ; plus de packs `net8.0`. | 20.0 |
| TD-14 | Tests | Tests ajoutes dans Infrastructure.Tests ; projet `OkScript.App.Tests` cree en 20.2 pour le ViewModel et la navigation ; pas de projet de tests Application/Domain separe. | 20.x |
| TD-15 | CI/Qualification | [x] 20.6 : 8 scripts dans `scripts/` (`Test-Environment`, `Test-DotNetBuild`, `Test-AllProjects`, `Test-PythonEnvironment`, `Test-AdbConnection`, `Test-LdPlayerInstallation`, `Test-McpConnection`, `Invoke-ReleaseValidation`). | 20.6 |
