# Porte de version v1.6 -> v1.7

Date de verification : 2026-12-25. Statut : **en attente de validation humaine** avant passage a v1.8.

## Conditions de passage

| Condition | Etat | Preuve |
| --- | --- | --- |
| Inventaire et tests de reference | OK | `docs/INVENTORY.md`, `docs/BASELINE.md`, tag `v1.6-baseline`, 50 tests xUnit + 3 tests Python initiaux. |
| Modele commun identifie | OK | `OkScript.Domain.Workflows.WorkflowGraph` + `WorkflowNode`/`WorkflowConnection`, compile par `GraphCompiler`, execute par `ControlFlowEngine`. |
| Compatibilite JSON definie | OK | `WorkflowSchemaVersionReader`, `WorkflowGraphJsonConverter`, `WorkflowSchemaMigrator` ; v1.6 (`steps`) migre en schema 2 ; les 6 `samples/workflow-*.json` sont importables et compilables. |

## Lots livres

| Lot | Contenu | Tests |
| --- | --- | --- |
| LOT-PRE-00 | Inventaire, baseline corrigee (0 avertissement), scripts PowerShell (inventaire, references, JSON, XAML, hashes). | Scripts + build + tests de base. |
| LOT-17.1 | Modele de graphe, contexte isole par serial, store de variables, validateur, projection v1.6. | 10 tests `WorkflowGraphTests`. |
| LOT-17.2 | Conditions : variable, comparaison typee (casse definie insensible), YOLO, OCR, registre, timeout/annulation. | 15 tests `ConditionEvaluatorTests`. |
| LOT-17.3 | `ControlFlowEngine`, IF/ELSE, LOOP borne, WAIT, VERIFY, `ExecutionLimits`, `WorkflowExecutionGuard`, non-rejeu tactile apres timeout. | 16 tests `ControlFlowEngineTests`. |
| LOT-17.4 | `IVisionAnalysisService`, `McpVisionAnalysisService`, `VisionTimeoutPolicy`, `VisionResponseMapper`, handler Python. | 12 tests `VisionAnalysisServiceTests` + 10 tests Python. |
| LOT-17.5 | `GraphCompiler` (cycles non controles, boucles sans limite, ports, doublons), compatibilite v1.6, convertisseur JSON schema 2. | 12 tests `GraphCompilerTests`. |
| LOT-17.6 | Modele d'edition testable, ViewModels WPF, controles noeud/port/connexion, `WorkflowGraphEditor`, navigation depuis MainWindow, dashboard et editeur v1.6, coloration d'etat, zoom. | 10 tests `WorkflowGraphEditorModelTests` ; build XAML OK ; interface non vue visuellement. |

## Verification finale executee

| Verification | Resultat |
| --- | --- |
| `dotnet build OkScript.sln -c Debug --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet build OkScript.sln -c Release --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet test OkScript.sln -c Release` | 125/125 reussis |
| `python -m pytest integration/python/tests tests/python -v` | 13/13 reussis |
| `scripts/Test-JsonFiles.ps1` | 7/7 valides |
| `scripts/Test-XamlFiles.ps1` | 14/14 valides |
| `scripts/Test-ProjectReferences.ps1` | References/couches OK ; 2 acces Infrastructure depuis les vues v1.6 signales (TD-01, traite en 20.2) |

## Limites connues a la porte v1.7

- Aucun test reel LDPlayer, ADB ou WPF (fenetres) : non executes dans cet environnement.
- `MainWindow.xaml.cs` et `LdPlayerDashboardWindow.xaml.cs` accedent encore directement a l'Infrastructure (TD-01).
- Le nouveau `WorkflowGraphEditor` est construit (compilation XAML) mais n'a pas ete ouvert a l'ecran pendant cette session.
- Les actions tactiles reelles restent en mode apercu par defaut.

## Decision demandee

Valider la porte v1.6 -> v1.7 pour demarrer LOT-18.1 (infrastructure SQLite).
