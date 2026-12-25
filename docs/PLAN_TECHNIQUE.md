# Plan technique détaillé — application hybride WPF / ok-script

## 1. Objectif

Construire une application Windows native WPF sur .NET 8 qui supervise un runtime
Python `ok-script` existant, au lieu de porter immédiatement ses moteurs vers C#.

Le périmètre final comprend la gestion des périphériques, la capture, la reconnaissance,
les tâches, les workflows, les journaux, les diagnostics, les paramètres et les tests.

## 2. Principes d'architecture

1. **Réutiliser avant de réécrire** : conserver les composants Python éprouvés.
2. **Frontières de processus** : le runtime Python est un processus distinct de WPF.
3. **Contrat explicite** : communiquer via le serveur MCP local documenté par ok-script.
4. **UI non bloquante** : aucune opération longue sur le thread WPF.
5. **Annulation coopérative** : exposer `stop_task` et attendre un état terminal.
6. **Sécurité locale** : loopback uniquement, jeton Bearer secret, aucun jeton dans les logs.
7. **Tests par couche** : xUnit pour C#, pytest pour le runtime Python.
8. **Aucune modification destructive** du dépôt source fourni.

## 3. Architecture cible

### 3.1 Présentation — `OkScript.App`

- WPF / MVVM.
- Navigation et fenêtres.
- Vue d'ensemble du runtime.
- Vue des tâches.
- Vue des périphériques.
- Console de journaux.
- Capture et aperçu.
- Paramètres de connexion.
- Diagnostics et état de santé.

### 3.2 Application — `OkScript.Application`

- `RuntimeOrchestrator` : cycle de vie du runtime.
- `McpClientService` : initialisation MCP et appels d'outils.
- `TaskWorkflowService` : lancement, suivi et annulation.
- `DeviceQueryService` : façade des informations de périphériques disponibles.
- `ScreenshotService` : récupération et affichage des captures.
- `DiagnosticService` : contrôles et synthèse des erreurs.

### 3.3 Domaine — `OkScript.Domain`

- Modèles `RuntimeState`, `TaskInfo`, `RunInfo`, `DeviceInfo`.
- Énumérations d'états.
- Interfaces des services.
- Événements de domaine.
- Règles de transition d'état.

### 3.4 Infrastructure — `OkScript.Infrastructure`

- `PythonRuntimeManager` : démarrage et arrêt du processus.
- `McpConnectionInfoReader` : lecture du fichier de connexion.
- `McpHttpTransport` : transport HTTP Streamable MCP.
- `SecureTokenProvider` : conservation en mémoire du jeton.
- `ProcessLogReader` : lecture contrôlée stdout/stderr.
- Stockage des paramètres non secrets.

### 3.5 Runtime Python

Le runtime Python conserve les responsabilités existantes :
- `ok/core/`
- `ok/task/`
- `ok/device/`
- `ok/feature/`
- `ok/ocr/`
- `ok/capture/`
- `ok/child_session/`
- `ok/core/mcp_server.py`

Les modules Qt ne sont pas requis pour le fonctionnement headless du runtime.
La configuration réelle du projet Python doit être fournie séparément.

### 3.6 Natif C++

Les unités `native/wgc.cpp`, `native/vision.cpp` et `native/desktop.cpp`
restent dans le runtime Python tant qu'une mesure ne justifie pas leur portage.
Elles ne doivent pas être compilées dans WPF par simple duplication.

## 4. Contrat MCP existant

Le code source inspecté expose les outils suivants :

| Outil MCP | Usage côté WPF |
|---|---|
| `list_skills` | Découvrir les instructions du runtime |
| `get_skill` | Lire une compétence runtime |
| `list_tasks` | Inventorier les tâches enregistrées |
| `reload_tasks` | Recharger les tâches |
| `run_task` | Lancer un fichier de tâche Python |
| `run_code` | Sonde ponctuelle Python, à réserver au mode développeur |
| `get_run_status` | Suivre une exécution |
| `stop_task` | Demander l'annulation |
| `screenshot` | Obtenir une capture et son chemin |
| `exit_process` | Demander l'arrêt du runtime |

Le serveur documenté écoute sur IPv4 loopback, par défaut `127.0.0.1:8765/mcp`,
mais le port peut changer. Le client doit lire les fichiers
`logs/mcp/connections/<pid>-<port>.json` au lieu de supposer le port.

Le protocole est MCP Streamable HTTP avec authentification Bearer.
L'implémentation du client doit respecter l'initialisation MCP, les en-têtes de session
lorsqu'ils sont fournis, la version de protocole négociée et les réponses JSON-RPC.

## 5. Lots de développement

### Lot 0 — Socle et reproductibilité

Livrables :
- Solution Visual Studio.
- Projet WPF.
- Projets Domain, Application, Infrastructure.
- Projet xUnit.
- Documentation d'architecture.
- Configuration de développement.
- Vérification `dotnet restore/build/test` sur Windows.

Acceptation :
- solution compilable sur Windows avec .NET 8 ;
- aucun secret dans les fichiers de configuration ;
- les tests xUnit passent.

### Lot 1 — Cycle de vie Python

Fonctions :
- vérifier l'exécutable Python ;
- vérifier le répertoire projet ;
- démarrer le processus avec `ProcessStartInfo.ArgumentList` ;
- rediriger stdout/stderr ;
- détecter la fin inattendue ;
- arrêter proprement puis terminer le processus si nécessaire ;
- lire le fichier MCP propre à l'instance ;
- vérifier PID, heure de création et répertoire projet lorsque possible.

Acceptation :
- démarrage/arrêt testé avec un faux processus Python ;
- aucun blocage du thread UI ;
- les secrets sont masqués dans les journaux.

### Lot 2 — Client MCP

Fonctions :
- initialisation et négociation MCP ;
- découverte des outils ;
- appels `tools/list` et `tools/call` ;
- gestion des erreurs JSON-RPC ;
- timeout, annulation et reconnexion ;
- suivi du `Mcp-Session-Id` si fourni ;
- protection contre les réponses inattendues.

Acceptation :
- tests unitaires avec `HttpMessageHandler` simulé ;
- test d'intégration contre un runtime ok-script local ;
- jeton absent des logs et des messages UI.

### Lot 3 — Supervision des tâches

Fonctions :
- lister les tâches ;
- lancer une tâche par chemin absolu ;
- afficher l'identifiant d'exécution ;
- interroger `get_run_status` ;
- demander l'annulation ;
- afficher erreurs et chemins d'artefacts ;
- empêcher un second lancement incompatible si le runtime signale qu'il est occupé.

Acceptation :
- états UI synchronisés avec les états retournés par le runtime ;
- annulation vérifiée ;
- aucune relance automatique d'une tâche non terminale.

### Lot 4 — Périphériques et capture

Fonctions :
- afficher les périphériques que le runtime expose ;
- sélectionner le périphérique dans la configuration Python ;
- récupérer les captures via l'outil `screenshot` ;
- afficher date, dimensions et état de fraîcheur ;
- conserver le chemin de l'image et gérer les erreurs de fichier.

Limite :
Le contrat MCP fourni ne comprend pas encore un outil public dédié `list_devices`.
Ne pas prétendre que `list_tasks` ou `screenshot` remplacent une API de périphériques.
Si nécessaire, ajouter un outil Python explicite dans une extension contrôlée du runtime,
avec tests pytest et documentation.

Acceptation :
- capture affichée sans bloquer WPF ;
- erreurs de périphérique explicites ;
- aucune sélection de périphérique inventée côté C#.

### Lot 5 — Workflows et workers

Fonctions :
- modèle de workflow ;
- étapes typées ;
- transitions d'état ;
- timeout par étape ;
- annulation coopérative ;
- journal d'exécution corrélé ;
- isolation des échecs par tâche ;
- limites de concurrence configurables.

Règle :
Le parallélisme côté WPF ne doit pas contourner les règles de propriété de l'exécuteur
Python. Le runtime existant peut sérialiser certaines opérations sur son TaskExecutor.
Les limites exactes seront confirmées par tests d'intégration.

### Lot 6 — Vision, OCR et templates

Réutiliser les fonctionnalités présentes dans ok-script :
- `ok/feature/Feature.py`
- `ok/feature/FeatureSet.py`
- `ok/feature/Box.py`
- `ok/task/task.py` et ses opérations OCR
- profils OCR optionnels
- OpenCV installé séparément selon le projet
- YOLO possible via dépendances et tâches appropriées

La vision est exécutée côté Python. WPF affiche les résultats, overlays et images.
Ne pas créer une seconde implémentation C# avant d'avoir défini un contrat de données.

### Lot 7 — Diagnostics, paramètres et journaux

- configuration des chemins Python et projet ;
- statut du processus ;
- statut de connexion MCP ;
- derniers logs ;
- diagnostic des dépendances ;
- rétention des artefacts ;
- export d'un rapport de diagnostic sans jetons ni données sensibles.

### Lot 8 — Livraison et QA

- publication WPF x64 ;
- vérification sur Windows 10 et 11 ;
- tests de démarrage/arrêt ;
- tests de perte de connexion ;
- tests de runtime arrêté brutalement ;
- tests de timeout et annulation ;
- tests de capture ;
- tests de charge contrôlée ;
- documentation utilisateur et développeur.

## 6. Arborescence cible

```text
OkScript.sln
src/
  OkScript.App/
    Views/
    ViewModels/
    Themes/
    App.xaml
  OkScript.Domain/
    Models/
    Enums/
    Interfaces/
  OkScript.Application/
    Services/
    Workflows/
    Contracts/
  OkScript.Infrastructure/
    Runtime/
    Mcp/
    Processes/
    Configuration/
tests/
  OkScript.Domain.Tests/
  OkScript.Application.Tests/
  OkScript.Infrastructure.Tests/
python/
  runtime-config/             # configuration propre à l'application
  tasks/                      # tâches utilisateur, pas le framework upstream
docs/
```

## 7. Stratégie de test

### xUnit
- validation des options ;
- transitions d'état ;
- parsing du fichier MCP ;
- arguments du processus ;
- masquage des secrets ;
- transport MCP simulé ;
- orchestration et annulation.

### pytest
- tests amont conservés ;
- tests de l'extension d'API périphériques si elle est ajoutée ;
- tests de configuration ;
- tests des workflows Python.

### Tests d'intégration
- démarrer le runtime réel ;
- découvrir le serveur ;
- initialiser MCP ;
- lister les tâches ;
- demander une capture ;
- arrêter le runtime ;
- vérifier la disparition du fichier de connexion.

## 8. Risques et décisions ouvertes

| Risque | Mesure |
|---|---|
| Configuration Python absente | La fournir avant le lot 1 |
| Contrat périphérique MCP absent | Ajouter une extension testée si nécessaire |
| Versions MCP divergentes | Négocier la version et tester contre 2.3.0 |
| Processus orphelin | Suivre PID et heure de création |
| Jeton MCP exposé | Secret en mémoire, logs expurgés |
| Runtime occupé | Respecter l'état et l'annulation |
| Dépendances natives | Préparer un environnement Windows x64 |
| Licence Commons Clause | Valider usage et redistribution avant livraison |

## 9. Définition de « complet »

Le projet ne sera considéré complet qu'après :
- compilation propre de la solution ;
- tests xUnit et tests Python pertinents ;
- intégration réelle au runtime ok-script ;
- vérification des outils MCP ;
- parcours UI de bout en bout ;
- validation de la sécurité du jeton ;
- rapport des limites restantes.

## État incrémental — 0.3 : supervision des tâches

La vue WPF prend maintenant en charge `list_tasks`, `run_task`, `get_run_status` et `stop_task`. Le parseur accepte la forme MCP `structuredContent` et le contenu JSON textuel observé dans les réponses d'outils. Le suivi interroge le runner à intervalle d'une seconde et considère `succeeded`, `failed` et `cancelled` comme terminaux, conformément à `TERMINAL_STATES` dans `ok/core/mcp_runner.py`.

Limite : après une perte de connexion, le run reste potentiellement actif dans Python. L'interface conserve l'identifiant en mémoire mais ne propose pas encore de reprise persistante/automatique du suivi. Ne pas relancer la tâche avant d'avoir vérifié son état côté runtime. L'inventaire des périphériques reste bloqué sur une extension Python car aucun outil MCP `list_devices` n'est exposé par le code source inspecté.

## Avancement v0.6
Lot 06 amorcé : pont MCP optionnel vers OpenCV/OCR/YOLO, worker workflow image locale et tests. Restent à réaliser : acquisition de capture par périphérique, persistance du payload vision, mapping des coordonnées vers écran/tactile et worker de décision/action avec validation explicite.
