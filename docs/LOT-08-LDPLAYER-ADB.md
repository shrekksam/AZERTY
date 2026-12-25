# Lot 08 — Intégration LDPlayer et ADB (v0.8)

## Objectif

Ajouter une couche d'administration Windows pour les instances LDPlayer sans remplacer le runtime ok-script/Python ni le protocole MCP.

## Composants livrés

- `LdPlayerManager` exécute `ldconsole.exe list2`, analyse les lignes d'inventaire et demande l'identifiant de chaque instance Android démarrée via `ldconsole adb --index N --command get-serialno`.
- `LdPlayerWindowService` lit les rectangles des fenêtres et peut les repositionner avec les API Win32.
- `ArrangeGrid` organise les fenêtres détectées dans une grille ; l'interface WPF propose un bouton d'organisation sur la zone de travail principale.
- `ExecuteAdbAsync` exécute des commandes ADB ciblées par `-s <serial>` avec arguments séparés (pas de concaténation dans un shell).
- `AdbBinaryCaptureService` réalise une capture PNG individuelle avec `adb -s SERIAL exec-out screencap -p`, vérifie la signature PNG et enregistre le fichier sous `Images/OkScriptHybrid/Captures` dans le dossier Images de l'utilisateur.
- `AdbInputService` expose des opérations tap, swipe et keyevent, avec validation des coordonnées et durées.
- L'interface permet de détecter les instances, de les organiser et de capturer l'instance sélectionnée.

## Configuration

Valeur par défaut : `C:\LDPlayer\LDPlayer9`.

Les chemins peuvent être personnalisés en construisant `LdPlayerOptions` avec `InstallDirectory`, `ConsoleExecutable` et `AdbExecutable`. Vérifier que `ldconsole.exe` et `adb.exe` existent à ces emplacements. Le chemin par défaut correspond à l'installation indiquée dans le contexte du projet ; il n'est pas détecté automatiquement dans le registre Windows.

## Association instance / ADB

L'association ne repose pas sur une règle de ports supposée. Pour chaque index issu de `list2`, le gestionnaire demande le numéro de série à `ldconsole adb --index`. Si cette commande échoue ou ne retourne pas de série exploitable, l'instance reste affichée comme « non associée » et les opérations ciblées sont refusées. C'est volontaire : aucune commande ne doit être envoyée à un émulateur choisi par approximation.

## Limites et précautions

- Le format `list2` est interprété selon les sept premiers champs usuels : index, titre, handle fenêtre principale, handle fenêtre bind, Android démarré, PID, PID VirtualBox. Toute variation de version LDPlayer doit être validée sur la machine cible.
- La capture ADB binaire est distincte du runner de commandes texte ; ne pas utiliser `StandardOutput.ReadToEnd` pour une image.
- Les coordonnées des commandes tactiles sont les coordonnées physiques de l'écran Android capturé. Aucun redimensionnement automatique vers des coordonnées YOLO ou des coordonnées de fenêtre n'est encore fourni.
- `AdbInputService` est une API d'infrastructure ; l'interface WPF n'expose pas encore de boutons tap/swipe ni de worker de workflow ADB.
- L'organisation est une grille simple à deux colonnes sur la zone de travail principale. Les fenêtres non valides sont ignorées ; le gestionnaire ne démarre ni n'arrête les instances.
- Les appels LDPlayer/ADB n'ont pas été exécutés dans l'environnement de génération. Vérifier la syntaxe CLI et les handles sur la version LDPlayer installée.
- L'API `screenshot` native MCP d'ok-script reste indépendante : ce lot réalise les captures individuelles directement via ADB, sans prétendre modifier l'API source MCP.

## Vérification Windows

```powershell
$env:PATH += ";C:\LDPlayer\LDPlayer9"
& "C:\LDPlayer\LDPlayer9\ldconsole.exe" list2
& "C:\LDPlayer\LDPlayer9\adb.exe" devices -l

dotnet restore .\OkScript.sln
dotnet test .\OkScript.sln -c Release
dotnet build .\OkScript.sln -c Release
```

Comparer les numéros de série remontés par `ldconsole adb --index N --command get-serialno` avec les appareils visibles par `adb devices -l` avant d'utiliser des workers d'automatisation.
