# v1.0 — Orchestration multi-appareil

- Ajout de `MultiDeviceWorkflowRunner` pour exécuter des voies ADB indépendantes en parallèle.
- Ordre séquentiel garanti par numéro de série ADB ; concurrence bornée à 8 voies.
- Agrégation des résultats et progression identifiée par appareil.
- Validation de `max_parallelism` dans l'intervalle 1..8.
- Refus explicite des workflows mixtes MCP/Python dans le runner parallèle.
- Ajout d'un workflow JSON d'exemple et de tests xUnit.
- Le lancement WPF standard demeure séquentiel ; l'intégration UI multi-appareil et la validation sur LDPlayer réel restent à faire.
