# Lot 09 — Automatisation ADB multi-LDPlayer (v0.9)

## Livré

- `AdbDeviceCommandQueue` : verrou asynchrone par numéro de série. Les commandes d'une même instance sont sérialisées ; deux instances différentes peuvent progresser en parallèle.
- `LdPlayerAdbWorkflowWorker` : worker workflow `ldplayer-adb` pour `tap`, `swipe`, `keyevent` et `capture`.
- Extension de `WorkflowStep` : `device_serial`, `action`, coordonnées, durée et keycode.
- Validation stricte des actions et paramètres avant exécution.
- Exemple `samples/workflow-ldplayer-example.json`.
- Tests xUnit sur validation et garanties de concurrence de la file.

## Sécurité de ciblage

Chaque étape ADB doit fournir `device_serial`. Le worker passe ce serial au service ADB qui construit `adb -s <serial> ...`. Aucun mode broadcast ni sélection implicite de l'appareil courant n'existe. Les coordonnées sont des pixels physiques et doivent être calculées pour la résolution réelle de la capture.

## Limites

- `max_parallelism` de workflow reste à 1 : le moteur de workflow existant est séquentiel. La file permet l'isolation inter-appareils si plusieurs appels indépendants arrivent, mais ne rend pas le moteur de workflow parallèle.
- `capture` retourne le chemin de l'image dans `RunId`. Il n'exécute pas automatiquement l'étape vision suivante : le workflow doit référencer le chemin produit dans une orchestration supérieure ou un adaptateur dédié.
- Le worker n'est pas encore enregistré dans le `WorkerManager` de l'interface WPF ; l'enregistrement DI/initialisation de la fenêtre est à réaliser lors de l'intégration UI.
- Le mapping instance LDPlayer → serial dépend toujours de la commande `ldconsole adb --index ... get-serialno` et doit être validé sur la version LDPlayer installée.
- Aucun essai sur émulateur réel n'a été exécuté dans cet environnement.

## Vérification

Tests ajoutés mais non exécutés faute de SDK .NET dans l'environnement de génération. Le lot conserve la capture binaire ADB et les appels argument-listés sans shell.
