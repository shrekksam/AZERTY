# Baseline v1.6

## Reference

- Archive : `OkScript-Hybrid-WPF-v1.6.zip`
- SHA-256 : `3201d306efea0ca56a2109a0c2edc29d4682813f640fdb862b3cd527ed32f2fe` (verifie).
- Tag Git : `v1.6-baseline`.
- Contenu : strictement l'archive v1.6, aucun element posterieur.

## Resultat de l'etat initial de l'archive

L'archive telle quelle ne compile pas en Debug ni en Release :

1. `OkScript.sln` ne definit pas `Release|Any CPU` pour les projets (warning MSB4121, build Release vide).
2. `src/OkScript.Infrastructure/VisualAutomationService.cs` : `CS8602` (dereferencement possible de null).
3. `src/OkScript.App/App.xaml.cs` : `CS0118` (`Application` resout vers l'espace de noms `OkScript.Application`).
4. `src/OkScript.App/MainWindow.xaml.cs` : `using System.IO` manquant, `CS8604` sur `projectPath`.
5. `src/OkScript.App/LdPlayerDashboardWindow.xaml.cs` : `AndroidStarted` absent de `LdPlayerDashboardItem`, `results.Length` au lieu de `Count`.
6. `tests/OkScript.Infrastructure.Tests/DiagnosticsTests.cs` : `using Xunit` manquant.

## Corrections minimales appliquees dans LOT-PRE-00

- Ajout des configurations `Release` pour les 5 projets dans `OkScript.sln`.
- Correction des 6 points ci-dessus sans changement de comportement fonctionnel.

## Resultats apres corrections

| Verification | Resultat |
| --- | --- |
| `dotnet restore OkScript.sln` | OK |
| `dotnet build OkScript.sln -c Debug --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet build OkScript.sln -c Release --no-restore` | OK, 0 avertissement, 0 erreur |
| `dotnet test OkScript.sln -c Release` | 50/50 reussis |
| `python -m pytest tests/python -v` | 3/3 reussis |
| JSON valides | 7/7 |
| XML/XAML valides | 10/10 |
| References / couches | OK hors acces Infrastructure depuis les vues (consigne en dette technique) |

## Non execute

- Aucun test reel LDPlayer, ADB ou interface WPF (machine Windows reelle non qualifiee pour ces elements a ce lot).
- Aucun envoi d'action tactile reelle.
