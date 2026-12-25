# Etat d'implementation

Journal des lots. Un lot n'est marque `done` que si build Debug/Release sans avertissement et tests applicables sont executes.

| Lot | Version | Titre | Statut | Notes |
| --- | --- | --- | --- | --- |
| LOT-PRE-00 | 1.6 | Inventaire | done | Baseline importee, tag `v1.6-baseline`, 6 erreurs de compilation corrigees, docs et scripts d'inventaire crees. |
| LOT-17.1 | 1.7 | Modele de donnees et contexte | done | Graphe, contexte isole par serial, store de variables, validateur, projection v1.6, 10 tests. |
| LOT-17.2 | 1.7 | Moteur de conditions | done | 4 evaluateurs, registre, timeout/annulation, 15 tests. |
| LOT-17.3 | 1.7 | IF / ELSE, LOOP, WAIT et VERIFY | done | ControlFlowEngine, 4 executeurs, limites/guard, non-rejeu tactile apres timeout, 16 tests. |
| LOT-17.4 | 1.7 | Integration YOLO et OCR | done | IVisionAnalysisService, McpVisionAnalysisService, timeout/validation/serial, handler Python, 12 tests .NET + 10 tests Python. |
| LOT-17.5 | 1.7 | GraphCompiler et compatibilite v1.6 | done | GraphCompiler (cycles, boucles, ports), compatibilite v1.6, migrator et convertisseur JSON, 12 tests. |
| LOT-17.6 | 1.7 | Editeur graphique WPF | done | Modele d'edition, ViewModels, controles WPF, fenetre editeur, navigation, 10 tests ; interface non vue visuellement. |
| LOT-18.1 | 1.8 | Infrastructure SQLite | done | Microsoft.Data.Sqlite 8.0.11 epingle, base dans `%LOCALAPPDATA%\OkScriptHybrid\data\okscript.db`, runner transactionnel, initialiseur, depots, 8 tests de migration. |
| LOT-18.2 | 1.8 | Migrations SQL | done | Livre avec 18.1 sur demande explicite : migrations 001 (Executions, ExecutionEvents), 002 (ActionJournal), 003 (Checkpoints), idempotence et rollback testes. |
| LOT-18.3 | 1.8 | Contrats de persistance | done | Modeles et interfaces dans `OkScript.Application.Persistence` (`IExecutionRepository`, `ICheckpointRepository`, `IActionJournalRepository`, `IExecutionEventRepository`, `IPersistenceInitializer`) ; depots SQLite et initialiseur conformes ; 10 tests de contrat. |
| LOT-18.4 | 1.8 | RecoveryEngine | done | `Application/Recovery` : analyse des executions interrompues, propositions Resume/Restart/Verify/Examine, validation du dernier checkpoint par execution et serial, restauration du contexte, actions non resolues jamais rejouees ; 19 tests. |
| LOT-18.5 | 1.8 | Tests | done | `PersistenceExtendedTests` : base corrompue, migration v1 -> v3, reprise apres reouverture, coherence checkpoints/journal, cles etrangeres ; 10 tests ; `ConfirmedAt` nettoye hors etat Confirmed. |
| LOT-19.1 | 1.9 | Modeles | done | `Application/Scheduling` : horaires (once/interval/daily, DST), statuts de taches, priorites, limites de ressources, graphe de dependances, validation ; 18 tests. |
| LOT-19.2 | 1.9 | Moteur | done | `Application/Scheduling` : contrats (`IScheduleRepository`, `IJobRepository`, `ISchedulerDeviceInventory`, `IJobExecutor`) et `TaskSchedulerEngine` (tick serialise, priorites, limites globales/par appareil, affectation auto, dependances, pause, annulation, reprise au demarrage) ; 23 tests avec depots en memoire. |
| LOT-19.3 | 1.9 | Migration 004 | done | Migration 004 (`Schedules`, `Jobs`, index unique sur `Name` sans casse, index statut et horaire) ; `ScheduleRepository` et `JobRepository` SQLite conformes aux contrats ; 8 tests de persistance, moteur verifie sur SQLite. |
| LOT-19.4 | 1.9 | Concurrence et interface | done | Migrations serialisees (`BEGIN IMMEDIATE` + re-verification), 5 tests de concurrence SQLite/moteur ; `SchedulerWindow` WPF, `SchedulerService`, `WorkflowJobExecutor`, `LdPlayerDeviceInventory`, bouton Planificateur dans MainWindow ; interface verifiee a l'ecran le 2026-12-25 (en-tetes lisibles, formulaire complet, file de taches, pause/reprise, mode apercu). |
| LOT-20.0 | 2.0 | Migration .NET 10 | done | Cibles `net10.0` / `net10.0-windows`, `LangVersion 14.0`, `Microsoft.Data.Sqlite` 10.0.16 epingle ; build Debug/Release 0 avertissement, 231 tests, publication win-x64 verifiee (l'executable publie demarre). |
| LOT-20.1 | 2.0 | Composition applicative | done | `Application/Composition` : `ApplicationServiceProvider` (singletons/transients, detection de cycle, liberation en ordre inverse), `IApplicationHost`/`ApplicationComposition` (demarrage unique idempotent, arret centralise, `StoppingToken`, etat `faulted`), `RecoveryService` heberge ; `AppComposition` racine WPF (provider, services heberges, `App.xaml.cs` demarre et arrete) ; `PythonRuntimeManager` (demarrage unique serialise), `McpClient` (liberation idempotente), `WorkerManager`/`WorkflowEngine` (`IAsyncDisposable`), `SchedulerService` (init unique, `IApplicationHostedService`), tokens lies a l'arret ; 17 tests. |
| LOT-20.2 | 2.0 | Reduction de MainWindow.xaml.cs | done | `MainWindow` deplace dans `Views/` (vue mince, plus aucun acces Infrastructure) ; `ViewModels/MainWindowViewModel.cs` sans WPF ; `Services/` : `WindowNavigationService` + `IWindowPresenter`/`WpfWindowPresenter`, `DialogService`, `McpConnectionService`, `WorkflowRunner`, `WorkerHealthMonitor`, `DiagnosticExportService`, `WorkflowFileService`, `LdPlayerService`, `AppLog` ; nouveau projet `tests/OkScript.App.Tests` (12 tests). `LdPlayerDashboardWindow` garde ses acces Infrastructure (TD-01 partiel). |
| LOT-20.3 | 2.0 | Securite | done | `Infrastructure/Security` : `ISecretProtector`/`DpapiSecretProtector` (DPAPI utilisateur, entropie optionnelle), `SecretStore` (fichier chiffre, jamais de clair), `ISensitiveDataRedactor`/`SensitiveDataRedactor` (Bearer, affectations, JSON, URL, exceptions) branche dans `DiagnosticLogger`, `PathValidationService` (repertoires autorises, traversee refusee), `CommandValidationService` (executables autorises, serial ADB explicite, caracteres de shell et commandes interdites), `SecurityPolicy` + `ScriptExecutionPolicy` (apercu par defaut, `run_code` desactive par defaut) ; 18 tests. |
| LOT-20.4 | 2.0 | Isolation multi-appareils | done | `Application/Devices` : `IDeviceExecutionCoordinator`/`DeviceExecutionCoordinator`, `DeviceExecutionLockManager` (verrou par serial, refus ou attente bornee), `DeviceCancellationRegistry` (annulation par execution ou par appareil), `DeviceExecutionContextFactory` (contexte et variables isoles), `DeviceFailurePolicy` (erreurs isolees, pas de rejeu automatique) ; `IWorkflowExecutionEngine` implemente par `WorkflowEngine` ; 16 tests. |
| LOT-20.5 | 2.0 | MCP et Python | done | `Infrastructure/Mcp` : `McpConnectionDiscovery` (port depuis `logs/mcp/connections/<pid>-<port>.json`, loopback + Bearer + projet), `McpHealthMonitor`/`IMcpHealthMonitor`, `McpCapabilityRegistry` (outils reellement exposes), `McpRequestTimeoutPolicy`, `McpReconnectPolicy` (tentatives bornees, backoff plafonne) ; `Infrastructure/Python` : `PythonProcessSupervisor`/`IPythonProcessSupervisor`, `IPythonProcessLauncher` (implemente par `PythonRuntimeManager`), `PythonOutputCollector` (stdout/stderr bornes et masques), `PythonRestartPolicy`, `PythonRuntimeHealth` ; 19 tests. Aucun test reel MCP/Python ; supervision non branchee dans l'interface. |
| LOT-20.6 | 2.0 | Qualification Windows | done | 8 scripts dans `scripts/` : `Test-Environment.ps1`, `Test-DotNetBuild.ps1`, `Test-AllProjects.ps1`, `Test-PythonEnvironment.ps1`, `Test-AdbConnection.ps1`, `Test-LdPlayerInstallation.ps1` (ldconsole/adb, instances, correspondance index/serial), `Test-McpConnection.ps1` (decouverte `<pid>-<port>.json`, Bearer, initialize + tools/list, jeton masque), `Invoke-ReleaseValidation.ps1` (synthese, rapport optionnel). Convention : 0 OK, 1 ECHEC, 2 NON VERIFIE. Execution reelle : 3 OK (environnement, build, tests), 0 ECHEC, 3 NON VERIFIE (ADB sans appareil, LDPlayer instances arretees, MCP non lance). |
| LOT-21.1 | 2.1 | Projet API | pending | |
| LOT-21.2 | 2.1 | Evenements temps reel | pending | |
| LOT-21.3 | 2.1 | Interface Web | pending | Decision humaine requise (framework Web). |
| LOT-22.1 | 2.2 | ResourceManager | pending | |
| LOT-22.2 | 2.2 | WorkerPool | pending | |
| LOT-22.3 | 2.2 | Scheduler adaptatif | pending | |
| LOT-23.1 | 2.3 | Modele analytique | pending | |
| LOT-23.2 | 2.3 | Migrations SQLite | pending | |
| LOT-23.3 | 2.3 | Rapports | pending | |
| LOT-23.4 | 2.3 | Dashboard Analytics WPF | pending | |

## Porte v1.6 -> v1.7

Verifiee le 2026-12-25 : inventaire, modele commun, compatibilite JSON, build 0 avertissement, 125 tests .NET, 13 tests Python. **Validee par l'utilisateur** ; LOT-18.1 demarre. Voir `docs/GATE-v1.7.md`.

## Porte v1.7 -> v1.8

Verifiee le 2026-12-25 : base SQLite versionnee, migrations 001-003, contrats et depots, `RecoveryEngine`, build 0 avertissement, 172 tests .NET, 13 tests Python. **Validee par l'utilisateur** ; LOT-19.1 demarre. Voir `docs/GATE-v1.8.md`.

## Porte v1.9 -> v2.0

Verifiee le 2026-12-25 : migration .NET 10, composition applicative, reduction de MainWindow, securite, isolation multi-appareils, MCP/Python, scripts de qualification ; build 0 avertissement, 325 tests .NET, 13 tests Python ; qualification automatisee partielle (ADB, LDPlayer demarre et MCP non verifies sur machine reelle). **En attente de validation humaine** ; voir `docs/GATE-v2.0.md`.

## Porte v1.8 -> v1.9

Verifiee le 2026-12-25 : modeles, moteur, migration 004, depots SQLite, concurrence et interface WPF du planificateur (verifiee a l'ecran), build 0 avertissement, 231 tests .NET, 13 tests Python. **Validee par l'utilisateur** ; LOT-20.0 demarre. Voir `docs/GATE-v1.9.md`.

## Verification de la fenetre Planificateur (2026-12-25)

- Ouverte depuis le bouton « Planificateur » de MainWindow.
- Ajout d'un horaire `once` et d'un horaire `interval` via le formulaire : enregistres, listes et persistes apres redemarrage.
- File de taches : un horaire echu cree un job `pending` ; sans emulateur connecte il reste en attente avec le message « Aucun emulateur disponible (affectation automatique) ». Annulation d'un job en attente : statut `cancelled`.
- Pause/reprise : l'en-tete passe a « En pause » / « Actif », le bouton alterne Pause / Reprendre, une passe en pause ne declenche rien.
- Mode apercu : case « Autoriser l'execution reelle » decochee par defaut, message d'apercu affiche, execution reelle non declenchee.
- Corrige apres verification : en-tetes de grilles et cases a cocher illisibles (texte sombre sur fond sombre) ; zone « Workflow JSON » reduite a un carre a cote du bouton « … » ; bouton « Fermer » et panneau d'en-tete etires ; formulaire coupe obligeant a defiler pour enregistrer ; message de statut non mis a jour apres enregistrement/suppression ; colonnes trop etroites (nom et identifiant tronques), affichage du nom de fichier du workflow.
- Base de test creee puis supprimee apres verification (aucune donnee utilisateur modifiee).

## Validation executee (LOT-20.6)

- `scripts/Invoke-ReleaseValidation.ps1` execute sur la machine : Environnement OK, Build .NET (Debug + Release) OK 0 avertissement, Tests .NET 325/325 + Python 13/13 + XAML 16/16 + JSON 7/7 OK (avertissement TD-01), ADB NON VERIFIE (adb present, aucun appareil connecte), Installation LDPlayer NON VERIFIE (ldconsole et adb presents, 2 instances declarees `#0 LDREEL` et `#1 LDPlayer-1`, aucune demarree), Connexion MCP NON VERIFIE (repertoire `logs/mcp/connections` absent). Code de sortie 0 (aucun echec, 3 non verifies).
- `Test-Environment.ps1` : OS Windows 10.0.26300, PowerShell 5.1, SDK .NET 10.0.405 (et 9.x), runtimes 10.x presents, Python 3.14.11, git 2.54.0 ; code 0.
- `Test-AdbConnection.ps1` : resolution de `C:\LDPlayer\LDPlayer9\adb.exe`, `adb devices -l` execute, aucun appareil -> code 2.
- `Test-LdPlayerInstallation.ps1` : `ldconsole list2` execute, 2 instances arretees -> code 2.
- `Test-McpConnection.ps1` : repertoire de connexions absent -> code 2.
- Non verifie : correspondance reelle index <-> serial ADB, requetes MCP reelles (le script n'a pas rencontre de serveur), runtime Python reel.

## Validation executee (LOT-20.5)

- Build Debug/Release : 0 avertissement, 0 erreur. Tests .NET : 325/325 (19 nouveaux tests MCP/Python, avec serveur MCP et lanceur Python simules).
- Verifie : decouverte du fichier `<pid>-<port>.json` (nom invalide, port incoherent, JSON corrompu, hote non loopback, autre projet, jeton absent ignores) ; absence de connexion -> `unavailable` ; sonde saine -> capacites exposees et `healthy` ; erreur -> `unhealthy`, jeton Bearer masque ; delai depasse -> erreur de delai ; annulation appelant propagee ; politique de delai par methode ; reconnexion bornee avec backoff plafonne et arret sur succes ; registre de capacites (doublons fusionnes, remplacement, vidage) ; collecteur de sortie borne, flux stdout/stderr, secrets masques ; politique de redemarrage (arret propre, backoff plafonne, limite, crash loop) ; superviseur (demarrage unique, arret centralise, sortie collectee et masquee, redemarrage supervise puis `faulted` a la limite, arret propre sans redemarrage, aucun redemarrage apres arret, echec de demarrage -> `faulted`, evenement de sortie declenchant le redemarrage) ; suivi de sante (etats et duree de fonctionnement).
- Non verifie : serveur MCP et processus Python reels (aucun lancement reel).

## Validation executee (LOT-20.4)

- Build Debug/Release : 0 avertissement, 0 erreur. Tests .NET : 306/306 (16 nouveaux tests d'isolation multi-appareils).
- Verifie : serial vide refuse ; deux executions concurrentes sur le meme appareil -> deuxieme refusee (`busy`) ou mise en attente bornee selon l'option, puis succes apres liberation ; appareils differents executes en parallele ; contexte, variables et jeton d'annulation distincts par execution ; erreur ou etape en echec sur un appareil -> resultat `failed` isole et verrou libere ; annulation individuelle d'un appareil sans impact sur l'autre ; jeton appelant deja annule -> `cancelled` sans lancer le moteur ; delai d'attente depasse -> `busy` ; verrou exclusif par serial, liberation unique, annulation/temps d'attente respectes ; registre d'annulation (doublon, inconnu, par appareil, desenregistrement, liberation) ; fabrique de contexte et politique d'echec (aucun rejeu automatique apres echec ou etat inconnu).

## Validation executee (LOT-20.3)

- Build Debug/Release : 0 avertissement, 0 erreur. Tests .NET : 290/290 (18 nouveaux tests de securite).
- Verifie : aller-retour DPAPI, donnees alterees -> exception cryptographique, mauvais contexte (autre entropie) -> exception, entrees vides refusees ; coffre de secrets chiffre sur disque (aucun clair), persistance entre instances, lecture nulle avec mauvaise entropie ou valeur alteree, fichier corrompu refuse, noms invalides refuses ; masquage Bearer, token/password/api_key, JSON, URL et texte d'exception ; journal de diagnostic masque via le redacteur central ; chemins hors repertoire autorise, traversee `..`, prefixe voisin et chemins relatifs refuses ; commandes autorisees (adb avec `-s`, ldconsole), executables interdits, adb sans serial, metacharacteres de shell et commandes interdites refuses ; politique par defaut en apercu avec `run_code` refuse (permission insuffisante), execution reelle uniquement si mode apercu desactive et autorisation explicite, politique incoherente refusee.
- Nouvelle dependance epinglee : `System.Security.Cryptography.ProtectedData` 6.0.0.

## Validation executee (LOT-20.2)

- Build Debug/Release : 0 avertissement, 0 erreur. Tests .NET : 260/260 (248 Infrastructure + 12 App.Tests).
- Verifie : connexion (statut/detail depuis le service, erreur sans exception), journal affiche une seule fois et coupe apres fermeture (pas de double abonnement), chemin de tache invalide refuse, export de diagnostic annule puis ecrit, liberation MCP unique et idempotente, actions d'ouverture deleguees a la navigation, `MainWindowViewModel` sans type WPF ni Infrastructure ; navigation : tableau de bord ouvert une fois puis reactive, chemin d'editeur nettoye, erreur d'ouverture journalisee sans exception.
- Ecran : `MainWindow` rouverte depuis `App.xaml.cs` (sous-titre .NET 10), rendu identique, bouton « Planificateur » ouvre la fenetre via `WindowNavigationService` avec le `SchedulerService` partage ; second clic active la fenetre existante (pas de doublon) ; fermeture des fenetres puis arret propre du processus (code de sortie par fermeture, `StopAsync` central). Base de test supprimee apres verification.
- `scripts/Test-ProjectReferences.ps1` : seul `LdPlayerDashboardWindow.xaml.cs` reste signale (TD-01).

## Validation executee (LOT-20.1)

- Build Debug/Release : 0 avertissement, 0 erreur. Tests .NET : 248/248 (17 nouveaux tests de composition).
- Verifie : singleton/transient, instance enregistree, doublon refuse, dependance circulaire, liberation en ordre inverse de creation une seule fois, refus apres liberation ; demarrage idempotent (services heberges demarres une fois), arret en ordre inverse puis libération du provider, arret idempotent, redemarrage refuse, `StoppingToken` annule et transmis aux services, annulation appelante pendant le demarrage -> `faulted`, echec de demarrage -> services deja demarres arretes ; `RecoveryService` scanne une seule fois et n'initialise pas en cas d'annulation ; `McpClient` libere deux fois refuse les appels suivants ; `WorkflowEngine` libere ses workers.
- `App.xaml.cs` : demarrage de `AppComposition` puis ouverture de `MainWindow` (plus de `StartupUri`), arret centralise dans `OnExit`.
- Executable Debug lance : processus actif, base `okscript.db` creee par les services heberges ; verification a l'ecran de la fenetre non refaite en 20.1 (voir 20.2).

## Validation executee (LOT-20.0)

- Inventaire avant migration : aucun P/Invoke hors `LdPlayerWindowService` (user32.dll, Windows uniquement) ; aucun paquet natif hors SQLite ; seuls paquets NuGet : `Microsoft.Data.Sqlite` 8.0.11, `Microsoft.NET.Test.Sdk` 17.12.0, `xunit` 2.9.3, `xunit.runner.visualstudio` 3.0.1.
- Migration projet par projet (dans l'ordre Domain, Application, Infrastructure, Tests, App) : `net8.0` -> `net10.0`, WPF -> `net10.0-windows`, `LangVersion` 12.0 -> 14.0 ; `Microsoft.Data.Sqlite` 8.0.11 -> 10.0.16 (meme API, SQLite natif 2.1.14).
- `dotnet restore OkScript.sln` : OK.
- Build Debug et Release : 0 avertissement, 0 erreur.
- Tests .NET : 231/231 sur `net10.0`.
- `dotnet publish src/OkScript.App/OkScript.App.csproj -c Release -r win-x64 --self-contained false -o publish/win-x64` : OK ; l'executable publie demarre et reste actif (verifie par processus, fenetre non controlee).
- Dossier `publish/` ajoute a `.gitignore`.

## Validation executee (LOT-19.4)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 231/231 (5 nouveaux tests de concurrence). Tests Python : 13/13.
- XML/XAML 15/15, JSON 7/7. Interface WPF verifiee a l'ecran (voir section dediee).
- Verifie : 4 initialiseurs concurrents appliquent chaque migration une seule fois ; ecritures/lectures concurrentes des depots (80 jobs, aucune perte) ; annulations concurrentes d'un job (une seule acceptee) ; ticks concurrents sur SQLite (un seul job cree) ; lectures pendant tick et fin de job sans blocage.

## Validation executee (LOT-19.3)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 226/226 (8 nouveaux tests de persistance de planification). Tests Python : 13/13.
- Verifie : migration 004 sur base neuve et mise a niveau v3 -> v4 avec donnees conservees ; aller-retour complet des horaires et des jobs ; unicite de l'identifiant et du nom (sans casse) ; mise a jour d'un element absent -> `KeyNotFoundException` ; tri par priorite puis date ; jobs actifs par horaire (pending/blocked/running seulement) ; validation des entrees ; moteur sur depots SQLite avec etat persiste apres reouverture.

## Validation executee (LOT-19.2)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 218/218 (23 nouveaux tests du moteur de planification). Tests Python : 13/13.
- Verifie : declenchement once/interval/future, pas d'accumulation (un seul job actif par horaire), limite globale de concurrence, affectation automatique (appareil libre ou erreur), appareil explicite indisponible/occupe, priorite, dependances (attente, echec, dependance introuvable), RunNow (refus si bloque), annulation d'un job en attente ou en cours, StayPending, exception de l'executeur, Initialize (requeue des jobs Running), pause/reprise, ticks concurrents sans double demarrage.

## Validation executee (LOT-19.1)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 195/195 (23 nouveaux cas de modeles de planification). Tests Python : 13/13.
- Verifie : declencheurs once/interval/daily (fuseau horaire, changement d'heure, fuseau inexistant, configuration invalide), priorites, statuts terminaux, limites de ressources, validation des horaires, graphe de dependances (DAG valide, dependance declaree avant sa cible, dependance inconnue, dupliquee, a soi-meme, cycles a 2 et 3 noeuds, dependances non satisfaites).

## Validation executee (LOT-18.5)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 172/172 (10 nouveaux tests de persistance etendus). Tests Python : 13/13.
- Verifie : base corrompue -> erreur SQLite et fichier inchange ; migration incrementale 1 -> 2 -> 3 avec donnees conservees ; reprise apres reouverture (nouvelle fabrique, depots, moteur) depuis le dernier checkpoint ; action inconnue toujours bloquante apres reouverture ; upsert de checkpoint sans doublon ; JSON de checkpoint conserve tel quel ; `ConfirmedAt` coherent apres transitions ; actions non resolues limitees a leur execution ; suppression d'execution bloquee par les cles etrangeres.

## Validation executee (LOT-18.4)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 162/162 (19 nouveaux tests RecoveryEngine). Tests Python : 13/13.
- Verifie : scan des executions interrompues, reprise au dernier checkpoint (variables, compteurs de boucle, noeuds completes, noeud de reprise), isolation par execution et serial, actions Prepared/Submitted/Unknown -> Verify sans rejeu et reprise refusee, reprise possible apres verification Confirmed/Failed, checkpoint absent -> Restart, checkpoint corrompu ou execution terminee -> Examine.

## Validation executee (LOT-18.3)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 143/143 (10 nouveaux tests de contrat). Tests Python : 13/13.
- Contrats verifies via les interfaces : initialisation idempotente, aller-retour des 4 modeles, upsert d'execution, executions interrompues/filtre par appareil, isolation des checkpoints par execution et serial, actions non resolues (Prepared/Submitted/Unknown), action absente -> `KeyNotFoundException`, evenements ordonnes, validation des entrees, cles etrangeres.

## Validation executee (LOT-18.1)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 133/133 (8 nouveaux tests de migration et de depots). Tests Python : 13/13.
- Base par defaut dans `LocalApplicationData` ; migrations 001-003 appliquees transaction par transaction ; echec de migration annule tout ; base plus recente refusee ; cles etrangeres actives.

## Validation executee (LOT-17.6)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 125/125. Tests Python : 13/13.
- JSON 7/7, XML/XAML 14/14. Interface WPF non ouverte a l'ecran.

## Validation executee (LOT-17.5)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 115/115. Tests Python : 13/13.

## Validation executee (LOT-17.4)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 103/103. Tests Python : 13/13.

## Validation executee (LOT-17.3)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 91/91.

## Validation executee (LOT-17.2)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 75/75.

## Validation executee (LOT-17.1)

- Build Debug/Release : 0 avertissement, 0 erreur.
- Tests .NET : 60/60.

## Validation executee (LOT-PRE-00)

- Build Debug : OK, 0 avertissement, 0 erreur.
- Build Release : OK, 0 avertissement, 0 erreur.
- Tests .NET : 50/50.
- Tests Python : 3/3.
- JSON : 7/7 valides. XML/XAML : 10/10 valides.
- Tests LDPlayer/ADB/WPF reels : non executes (machine a qualifier au lot 20.6).
