# Porte de version v1.8 -> v1.9

Date de verification : 2026-12-25. Statut : **validee par l'utilisateur le 2026-12-25** ; LOT-20.0 demarre.

## Conditions de passage

| Condition | Etat | Preuve |
| --- | --- | --- |
| Modeles de planification | OK | `ScheduleTriggerType` (once/interval/daily), `JobStatus`, `JobPriority`, `ResourceLimits`, `ScheduleDefinition.Validate()`, `ScheduledJob`, `JobExecutionResult` ; declencheurs sure en fuseau et changement d'heure ; graphe de dependances sans cycle. |
| Moteur du planificateur | OK | `TaskSchedulerEngine` : passes serialisees, un seul job actif par horaire, priorite, limites globales et par appareil, affectation automatique, dependances, pause/reprise, `CancelAsync`, `RunNowAsync`, `InitializeAsync` (requeue des jobs `Running`). |
| Migration 004 | OK | Tables `Schedules` et `Jobs`, index unique sur le nom (sans casse), index statut et horaire ; base neuve et mise a niveau v3 -> v4 avec donnees conservees. |
| Depots SQLite | OK | `ScheduleRepository` et `JobRepository` conformes a `IScheduleRepository` et `IJobRepository` ; validation des entrees, `KeyNotFoundException` sur mise a jour absente. |
| Concurrence | OK | Migrations concurrentes (`BEGIN IMMEDIATE` + re-verification) appliquees une seule fois ; ecritures/lectures concurrentes sans perte ; annulations concurrentes ; ticks concurrents sans double demarrage. |
| Interface WPF | OK (verifiee a l'ecran le 2026-12-25) | Fenetre `SchedulerWindow` ouverte depuis « Planificateur » dans MainWindow : ajout d'horaires, file de taches, pause/reprise, passe manuelle, annulation, journal, execution reelle desactivee par defaut. Corrections faites apres verification : en-tetes et cases a cocher lisibles, formulaire complet sans defilement force, boutons non etires, statut mis a jour apres enregistrement, colonnes ajustees et nom de fichier du workflow. |
| Mode apercu par defaut | OK | `WorkflowJobExecutor` laisse le job en attente si l'execution reelle n'est pas autorisee ou si le runtime MCP n'est pas connecte ; le moteur ne rejoue aucune action. |

## Lots livres

| Lot | Contenu | Tests |
| --- | --- | --- |
| LOT-19.1 | Modeles, declencheurs, graphe de dependances. | 23 cas |
| LOT-19.2 | Contrats et `TaskSchedulerEngine`. | 23 tests |
| LOT-19.3 | Migration 004, `ScheduleRepository`, `JobRepository`. | 8 tests |
| LOT-19.4 | Concurrence (migrations, depots, moteur) et interface WPF. | 5 tests |

## Verification finale executee

| Verification | Resultat |
| --- | --- |
| `dotnet build OkScript.sln -c Debug --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet build OkScript.sln -c Release --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet test OkScript.sln -c Release` | 231/231 reussis |
| `python -m pytest integration/python/tests tests/python -v` | 13/13 reussis |
| `scripts/Test-XamlFiles.ps1` | 15/15 valides |
| `scripts/Test-JsonFiles.ps1` | 7/7 valides |
| `scripts/Test-ProjectReferences.ps1` | References/couches OK ; seuls les 2 acces Infrastructure des vues v1.6 restent (TD-01, traite en 20.2) |

## Limites connues a la porte v1.9

- Aucun test reel LDPlayer ou ADB dans cet environnement ; la fenetre Planificateur a ete verifiee a l'ecran en mode apercu, sans emulateur connecte.
- Le planificateur ne tourne que tant que la fenetre Planificateur est ouverte (pas de service d'arriere-plan permanent).
- `WorkflowJobExecutor` execute les workflows sequentiels v1.6 via le moteur existant ; il ne branche pas encore `ControlFlowEngine` (graphe) et necessite un runtime MCP connecte.
- L'interface d'execution reste en mode apercu par defaut : l'execution reelle exige la case « Autoriser l'execution reelle ».
- Les actions tactiles reelles restent en mode apercu par defaut.

## Decision demandee

Valider la porte v1.8 -> v1.9 pour demarrer LOT-20.0 (migration .NET 10).
