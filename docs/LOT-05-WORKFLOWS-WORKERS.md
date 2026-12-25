# Lot 05 — Workflows et workers

## Implémentation fournie

- Définition de workflow JSON avec liste ordonnée d'étapes.
- Validation stricte des identifiants, du worker, des retries et des délais.
- `WorkerManager` : registre des workers.
- `IWorkflowWorker` : contrat extensible pour de futurs workers.
- `OkScriptTaskWorkflowWorker` : adaptateur réel vers `run_task`, `get_run_status` et `stop_task`.
- `WorkflowEngine` : séquencement, retries, délais par étape, annulation et progression.
- Interface WPF : sélection, exécution et annulation d'un workflow.
- Tests xUnit avec faux worker pour tester le moteur sans lancer Python.

## Contrainte de concurrence

Le serveur MCP ok-script étudié expose les outils de run et de statut, mais ne documente
pas une garantie de multi-exécution simultanée. Le moteur impose donc `max_parallelism=1`.
Il n'essaie pas de lancer plusieurs runs concurrents. Le parallélisme sera activé uniquement
après preuve dans le runner source (isolation des sessions, ressources et DeviceManager).

## Format JSON

Les chemins relatifs sont résolus à partir du dossier du fichier workflow. Chaque fichier
doit exister et se terminer par `.py`. Les workers inconnus sont refusés.

## Gestion des erreurs

- Retry borné (0 à 5) par étape.
- Timeout borné (1 seconde à 24 heures).
- Annulation du workflow propagée au worker.
- À l'annulation, l'adaptateur demande `stop_task` au runtime, sans masquer l'annulation.
- `continue_on_error` permet de poursuivre après une étape en échec.
- Les erreurs et `run_id` sont conservés dans le résultat.

## Limites restantes

- Aucun worker ADB indépendant n'est encore fourni.
- Le worker Python réutilise le runtime et la sélection de périphérique configurée dans ok-script.
- La persistance / reprise d'un workflow après fermeture WPF n'est pas implémentée.
- Les tests xUnit doivent être exécutés sur Windows avec .NET 8.
