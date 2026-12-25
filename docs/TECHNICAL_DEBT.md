# Dette technique (etat v1.6)

## Corrige dans LOT-PRE-00

- [x] Solution sans configuration Release (MSB4121).
- [x] Erreurs de compilation de l'archive (CS8602, CS0118, CS0103, CS8604, CS1061, `using Xunit` manquant).

## Ouvert

| ID | Zone | Description | Lot cible |
| --- | --- | --- | --- |
| TD-01 | WPF | `MainWindow.xaml.cs` et `LdPlayerDashboardWindow.xaml.cs` accedent directement a `OkScript.Infrastructure` (MCP, ADB, Python, diagnostic). | 17.6 / 20.2 |
| TD-02 | Moteur | [x] 17.3 : `WorkflowEngine` ne reessaie plus une action tactile apres timeout ; le graphe utilise `ControlFlowEngine`. | 17.3 |
| TD-03 | Workflows | [x] 17.1-17.3 : graphe, conditions, IF/ELSE, LOOP borne, WAIT et VERIFY livres ; compilation et edition graphique restent a faire. | 17.5 - 17.6 |
| TD-04 | Workflows | Modele de graphe et variables isolees livres (17.1) ; conditions, boucles et editeur graphique encore absents. | 17.2 - 17.6 |
| TD-05 | Vision | `VisionAnalysisResult` ne porte pas le serial appareil ni de seuil cible ; pas de service de vision dedie avec timeout/annulation. | 17.4 |
| TD-06 | Persistance | Aucune base SQLite, migration, checkpoint ni journal d'actions. | 18.1 - 18.5 |
| TD-07 | Planification | Aucun scheduler ni dependances de taches. | 19.1 - 19.4 |
| TD-08 | MCP | `McpClient` utilise un timeout HTTP fixe de 30 s ; pas de decouverte dynamique multiprocessus, ni moniteur de sante. | 20.5 |
| TD-09 | Securite | Masquage limite a deux regex dans `DiagnosticLogger` ; pas de DPAPI, ni validation de chemins/commandes centralisee. | 20.3 |
| TD-10 | App WPF | `MainWindow.xaml.cs` concentre initialisation, MCP, planification, diagnostic et navigation. | 20.2 |
| TD-11 | App WPF | `WorkflowEditorWindow` limite aux listes d'etapes ; pas d'editeur graphique. | 17.6 |
| TD-12 | LDPlayer | Chemin `C:\LDPlayer\LDPlayer9` code en dur comme valeur par defaut ; association index/serial a valider sur machine reelle. | 20.6 |
| TD-13 | Build | Machine sans SDK .NET 8 : compilation `net8.0` via SDK 10 et packs de reference restaures. | 20.0 |
| TD-14 | Tests | Couverture limitee a Infrastructure.Tests ; pas de projet de tests Application/Domain. | 17.x |
| TD-15 | CI/Qualification | Pas de scripts de qualification Windows/ADB/LDPlayer/MCP. | 20.6 |
