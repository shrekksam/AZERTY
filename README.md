# ok-script — socle hybride WPF / Python

Ce dépôt est le **premier livrable de démarrage** pour une application Windows WPF (.NET 10)
qui supervise un runtime Python basé sur `ok-script` 3.0.28.

## État du livrable

- Architecture et plan de migration documentés.
- Projet WPF .NET 10 initialisé.
- Gestionnaire de processus Python isolé.
- Lecteur des fichiers de connexion MCP.
- Tests xUnit de base.
- Aucun moteur ok-script n'est recopié ni réécrit dans ce socle.
- Client MCP et première vue de supervision des tâches intégrés (incrément 0.3).

> Le socle n'est pas encore une application d'automatisation complète. Le runtime Python
> doit être démarré séparément, MCP activé et configuré pour le projet utilisateur.

## Prérequis cible

- Windows 10/11 x64
- .NET 10 SDK
- Python 3.11 ou supérieur
- Dépendances ok-script installées dans un environnement virtuel dédié
- Runtime Python configuré avec MCP activé explicitement

## Démarrage du projet WPF

Depuis Windows, avec le SDK .NET 10 :

```powershell
dotnet restore .\OkScript.sln
dotnet build .\OkScript.sln -c Debug
dotnet test .\OkScript.sln -c Debug
dotnet run --project .\src\OkScript.App\OkScript.App.csproj
```

## Configuration Python

Le futur runtime doit démarrer le serveur MCP ok-script avec une configuration d'application,
par exemple :

```powershell
.\.venv\Scripts\python.exe -m ok mcp --config src.config:config
```

`src.config:config` est un exemple issu de la documentation ok-script : il faut fournir
le vrai module de configuration du projet utilisateur. Ne pas inventer ce module.

Le serveur publie un fichier de connexion dans :

```text
<project>/logs/mcp/connections/<pid>-<port>.json
```

Ce fichier contient notamment l'URL locale et le jeton Bearer. Il s'agit d'un secret local.

## Documentation

- `docs/PLAN_TECHNIQUE.md` — lots, architecture, critères d'acceptation.
- `docs/MAPPING_SOURCE.md` — correspondance entre modules Python et composants C#.
- `docs/SECURITE_LICENCE.md` — limites de sécurité et licence.
- `docs/ADR-001-MCP.md` — décision d'architecture de communication.
- `docs/ETAT_LIVRABLE.md` — ce qui est livré et ce qui ne l'est pas.

## Licence et attribution

Consulter `docs/SECURITE_LICENCE.md` et la licence d'origine de l'archive avant toute
redistribution ou commercialisation. Le projet source exige notamment une attribution
visible à ok-script.

### Incrément 0.3 — supervision des tâches

L'interface lit le fichier de connexion créé par ok-script, initialise une session MCP, liste les outils et permet de lister les tâches, lancer un fichier `.py` `Task(BaseTask)`, suivre `get_run_status` et demander l'arrêt coopératif via `stop_task`. Le polling est effectué chaque seconde. Le jeton Bearer n'est jamais affiché.

Les tâches Python exécutent du code local de confiance. Vérifiez le fichier avant de le lancer. Le serveur MCP doit déjà être actif ; son démarrage depuis WPF et la configuration Python restent à intégrer.

Pour lancer les tests sur Windows avec le SDK .NET 10 :

```powershell
dotnet restore .\OkScript.sln
dotnet test .\OkScript.sln --configuration Release
```

La connexion suppose que le serveur MCP ok-script est déjà démarré et que `OK_SCRIPT_PROJECT` pointe vers le dossier du projet Python.


## v0.4 — Inventaire périphériques

Voir `docs/LOT-04-PERIPHERIQUES.md`. L'extension Python ajoute `list_devices` et `refresh_devices`; la capture réutilise le `screenshot` natif de la source et reste liée à la cible configurée.


## v0.5 — Workflows et workers

Voir `docs/LOT-05-WORKFLOWS-WORKERS.md` et `samples/workflow-example.json`. Le moteur C# orchestre des étapes séquentielles, avec retries, timeout, annulation et suivi MCP. Le parallélisme est volontairement limité à 1 tant que le runtime source ne garantit pas plusieurs runs simultanés.

## Lot 06 — Vision / OCR / YOLO (optionnel)

Le worker `vision-analyze` peut analyser une image locale existante via les outils MCP ajoutés par `integration/python/okscript_hybrid_vision.py`. Voir `docs/LOT-06-VISION-OCR-YOLO.md` pour les dépendances facultatives, le raccordement au serveur MCP réel et les limites. Cette extension ne crée pas de capture indépendante par émulateur et ne télécharge aucun modèle YOLO.


## v0.7 — Diagnostics

Le lot 07 ajoute le journal JSONL local, le masquage de secrets, les instantanés de santé de processus, une politique de backoff et l’export des rapports JSON. Voir `docs/LOT-07-DIAGNOSTICS-SUPERVISION.md` pour les limites de raccordement.

## v0.8 — LDPlayer et ADB

Le lot 08 ajoute la détection `ldconsole list2`, l'association contrôlée index LDPlayer / série ADB, la lecture et l'organisation des fenêtres Win32, les captures PNG individuelles par ADB et une API d'actions tactiles ciblées. Voir `docs/LOT-08-LDPLAYER-ADB.md`. Les commandes doivent être validées sur la version LDPlayer installée ; aucun test matériel n'a été exécuté pendant la génération.


## Automatisation LDPlayer (v0.9)

Le worker `ldplayer-adb` accepte les actions `capture`, `tap`, `swipe` et `keyevent` dans les workflows. Chaque étape doit préciser `device_serial` (par exemple `emulator-5554`). Les commandes sont sérialisées par appareil ; les appareils distincts ont des files indépendantes. Voir `docs/LOT-09-AUTOMATISATION-MULTI-LDPLAYER.md` et `samples/workflow-ldplayer-example.json`.

## v1.0 — orchestration multi-appareil

Le `MultiDeviceWorkflowRunner` exécute en parallèle les voies `ldplayer-adb` par numéro de série, tout en gardant les étapes séquentielles au sein d'un même appareil. La concurrence est bornée à 8. Les tâches Python via MCP restent hors de ce mode parallèle. Voir `docs/LOT-10-MULTI-DEVICE-ORCHESTRATION.md` et `samples/workflow-multi-device-example.json`.


## v1.1 — Tableau de bord LDPlayer

La navigation « Supervision LDPlayer » ouvre une fenêtre dédiée avec inventaire périodique, statut Android/ADB, organisation des fenêtres et aperçu des captures individuelles. Voir `docs/LOT-11-WPF-LDPLAYER-DASHBOARD.md`.

## v1.2 — Exécution multi-appareil depuis le dashboard

Le dashboard LDPlayer prend en charge la sélection multiple et l’exécution d’un modèle JSON ADB sur les appareils sélectionnés. Utiliser `samples/workflow-multi-device-template.json` : chaque étape doit déclarer `device_serial: "*"`. La progression et les résultats sont suivis par serial ADB et inscrits dans le journal de diagnostic. Voir `docs/LOT-12-WPF-MULTI-DEVICE-RUNNER.md`.


## v1.3 — Automatisation visuelle YOLO

Le dashboard peut capturer et analyser en parallèle les émulateurs sélectionnés, puis proposer un tap sur le centre de la détection correspondant au libellé YOLO. Le mode aperçu est activé par défaut ; l’envoi tactile exige une autorisation explicite. Voir `docs/LOT-13-AUTOMATISATION-VISUELLE.md`.


## v1.4 — Surveillance visuelle continue

Le dashboard LDPlayer propose maintenant une boucle de surveillance YOLO bornée par appareil : intervalle, nombre de détections stables, cooldown, plafond d’actions et résolution Android obtenue par serial ADB. Le mode aperçu reste le défaut (`allow_tap=false`). Voir `docs/LOT-14-SURVEILLANCE-VISUELLE.md` et `samples/visual-automation-policy.json`.


## v1.5 — Décision visuelle et arrêt individuel

La surveillance continue accepte désormais un jeton d’annulation par serial ADB. Depuis le dashboard, sélectionnez une ligne dans « Progression par appareil », puis utilisez « Arrêter l’appareil sélectionné ». « Tout arrêter » annule l’ensemble de la session. `VisualDecisionEngine` formalise les conditions préalables à un tap ; le mode aperçu reste la valeur par défaut. Voir `docs/LOT-15-DECISION-ET-ARRET-INDIVIDUEL.md`.


## Éditeur de workflows (v1.6)

Le dashboard LDPlayer ouvre désormais un éditeur WPF permettant de créer et modifier les workflows JSON compatibles avec les workers existants. L'éditeur sait ajouter les actions ADB `tap`, `swipe`, `keyevent`, `capture`, les tâches Python et l'analyse d'image, puis valider et enregistrer le JSON.

Les opérateurs conditionnels SI/ALORS/SINON, les boucles et les branches ne sont pas encore disponibles dans le moteur d'exécution ; ils ne sont donc pas simulés par l'éditeur.


## v1.7 — Graphe exécutable, conditions et éditeur graphique

Le moteur commun compile des graphes de workflow (`WorkflowGraph`, schema 2) et exécute les noeuds `start`, `end`, `ldplayer-adb`, `okscript-task`, `vision-analyze`, `if`, `loop`, `wait` et `verify`. Les conditions (variable, comparaison, YOLO, OCR) sont évaluées avec timeout et annulation. Les limites par défaut sont 10 000 noeuds, 100 itérations par boucle, 1 heure d'exécution et 5 minutes par WAIT. Les workflows v1.6 (`steps`) restent importables et migrés automatiquement. Une action tactile dont le résultat est inconnu après timeout n'est jamais rejouée.

L'éditeur graphique s'ouvre depuis « Éditeur graphique » dans la fenêtre principale, le tableau de bord LDPlayer ou l'éditeur v1.6. Il propose palette de blocs, déplacement, ports/connexions, propriétés JSON, zoom, validation, enregistrement JSON et coloration d'état d'exécution. Le mode aperçu reste par défaut : l'éditeur n'appelle jamais ADB ni Python. Voir `docs/GATE-v1.7.md` pour l'état de la porte de version.

## Planificateur (v1.9)

La fenêtre « Planificateur » (menu de la fenêtre principale) gère des horaires (`once`, `interval`, `daily`), leurs dépendances et une file de tâches stockée en SQLite (migration 004 : `Schedules`, `Jobs`). Le moteur sérialise les passes, limite la concurrence globale (2) et par appareil (1), attribue les appareils automatiquement, gère pause/reprise, annulation et exécution immédiate, et remet en attente les tâches interrompues par un arrêt brutal. Par défaut, les tâches restent en attente : l'exécution réelle exige la case « Autoriser l'exécution réelle » et un runtime MCP connecté. Voir `docs/GATE-v1.9.md`.

## Base locale (v1.8)

La persistance locale utilise SQLite via `Microsoft.Data.Sqlite` 10.0.16 (version épinglée). Par défaut, la base est `%LOCALAPPDATA%\OkScriptHybrid\data\okscript.db`, jamais dans le dossier d'installation. Les migrations 001 à 004 créent `Executions`, `ExecutionEvents`, `ActionJournal`, `Checkpoints`, `Schedules` et `Jobs` ; chaque migration s'applique dans sa propre transaction, la réapplication est sans effet et une base plus récente que l'application est refusée sans modification. `RecoveryEngine` analyse les exécutions interrompues, propose une reprise au dernier checkpoint ou un redémarrage, et bloque toute reprise tant qu'une action a un résultat non confirmé (vérification explicite obligatoire, aucune action rejouée). Voir `docs/GATE-v1.8.md`.
