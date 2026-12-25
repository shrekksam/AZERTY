# Lot 10 — Orchestration multi-appareil (v1.0)

## Livré

- `MultiDeviceWorkflowRunner` : partitionne un workflow ADB par `device_serial`.
- Jusqu'à 8 voies indépendantes configurables via `max_parallelism`.
- Chaque voie conserve l'ordre de ses étapes.
- La `AdbDeviceCommandQueue` du worker sérialise aussi les commandes d'un même numéro de série, y compris si plusieurs workflows partagent le worker.
- Résultats agrégés dans un `WorkflowRunResult` et triés selon l'ordre d'origine des étapes.
- Tests xUnit couvrant l'exécution concurrente de deux appareils et l'ordre intra-appareil.

## Frontière de sécurité

Le runner accepte exclusivement des étapes `ldplayer-adb`. Il refuse de mélanger les tâches Python MCP `okscript-task` à ce mode parallèle : le serveur ok-script source n'offre pas de garantie de concurrence multi-run. Les commandes ADB doivent toujours spécifier un `device_serial` explicite. Aucun broadcast ADB ni sélection implicite de l'appareil par défaut n'est effectué.

## Intégration dans l'application

Le runner est une API applicative prête à être instanciée avec un `WorkflowEngine` contenant `LdPlayerAdbWorkflowWorker`. Le bouton WPF de workflow standard reste séquentiel dans cette version ; le mode multi-appareil doit être branché à un écran de lancement dédié après validation des installations ADB/LDPlayer réelles.

## Limites / validations sur poste cible

- Confirmer les serials réellement retournés par `adb devices` ; les ports du JSON d'exemple sont fictifs.
- Vérifier que `ldconsole list2` et l'association fenêtre/PID correspondent à la version installée.
- Le pipeline YOLO → décision → action → vérification n'est pas encore automatisé de bout en bout.
- Compilation .NET et tests xUnit doivent être exécutés sur Windows avec .NET 8 SDK.
