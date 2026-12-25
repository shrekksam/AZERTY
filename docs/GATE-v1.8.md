# Porte de version v1.7 -> v1.8

Date de verification : 2026-12-25. Statut : **validee par l'utilisateur** ; passage a v1.9 (LOT-19.1) autorise.

## Conditions de passage

| Condition | Etat | Preuve |
| --- | --- | --- |
| Base SQLite dans le repertoire utilisateur | OK | `SqliteConnectionFactory` : `%LOCALAPPDATA%\OkScriptHybrid\data\okscript.db` par defaut, jamais le dossier d'installation. |
| Dependance epinglee | OK | `Microsoft.Data.Sqlite` 8.0.11 dans `OkScript.Infrastructure.csproj`. |
| Migrations versionnees et transactionnelles | OK | Migrations 001 (`Executions`, `ExecutionEvents`), 002 (`ActionJournal`), 003 (`Checkpoints`) ; une transaction par version, rollback complet en cas d'echec, base plus recente refusee, reapplication sans effet, upgrade 1 -> 2 -> 3 avec donnees conservees. |
| Contrats de persistance | OK | `OkScript.Application.Persistence` : modeles et interfaces `IExecutionRepository`, `ICheckpointRepository`, `IActionJournalRepository`, `IExecutionEventRepository`, `IPersistenceInitializer` ; depots SQLite conformes. |
| Reprise apres interruption | OK | `RecoveryEngine` : scan des executions interrompues, dernier checkpoint par execution et serial, restauration variables/compteurs/noeuds completes, propositions Resume/Restart/Verify/Examine. |
| Actions au resultat inconnu jamais rejouees | OK | `Prepared`, `Submitted`, `Unknown` -> proposition `Verify`, reprise refusee (`CreateResumeContext` leve), reprise possible seulement apres verification explicite en `Confirmed` ou `Failed`. |
| Base corrompue | OK | Erreur SQLite propagee, fichier non modifie, aucune donnee recreee ni tronquee. |

## Lots livres

| Lot | Contenu | Tests |
| --- | --- | --- |
| LOT-18.1 | Fabrique SQLite, schema versionne, migrations 001-003, initialiseur, depots, `DatabaseMigrationTests`. | 8 tests |
| LOT-18.2 | SQL des migrations 001-003 livre avec 18.1 sur demande explicite. | Couvert par 18.1 et 18.5 |
| LOT-18.3 | Contrats, modeles dans Application, depots conformes, `PersistenceContractTests`. | 10 tests |
| LOT-18.4 | `RecoveryEngine` et modeles de reprise, `RecoveryEngineTests`. | 19 tests |
| LOT-18.5 | `PersistenceExtendedTests` : base corrompue, migration incrementale, reprise apres reouverture, coherence checkpoints/journal, cles etrangeres. | 10 tests |

## Verification finale executee

| Verification | Resultat |
| --- | --- |
| `dotnet build OkScript.sln -c Debug --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet build OkScript.sln -c Release --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet test OkScript.sln -c Release` | 172/172 reussis |
| `python -m pytest integration/python/tests tests/python -v` | 13/13 reussis |
| `scripts/Test-JsonFiles.ps1` | 7/7 valides |
| `scripts/Test-XamlFiles.ps1` | 14/14 valides |
| `scripts/Test-ProjectReferences.ps1` | References/couches OK ; seuls les 2 acces Infrastructure des vues v1.6 restent (TD-01, traite en 20.2) |

## Limites connues a la porte v1.8

- Aucun test reel LDPlayer, ADB ou WPF (fenetres) dans cet environnement.
- `ControlFlowEngine` ne demarre pas encore l'execution au noeud de reprise ; le contexte restaure est fourni, le branchement reste a faire (20.x).
- Les tables ne sont pas encore reliees a l'interface WPF ni a la composition applicative (20.1-20.2).
- Les actions tactiles reelles restent en mode apercu par defaut.

## Decision demandee

Valider la porte v1.7 -> v1.8 pour demarrer LOT-19.1 (planification).
