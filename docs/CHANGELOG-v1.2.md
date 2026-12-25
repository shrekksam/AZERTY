# v1.2

- Sélection multiple des instances LDPlayer dans le dashboard WPF.
- Chargement d'un modèle JSON ADB et réplication de ses étapes `device_serial: "*"` sur les appareils sélectionnés.
- Raccordement effectif du dashboard à `MultiDeviceWorkflowRunner.ExecuteDetailedAsync`.
- Résultats distincts par appareil, progression des étapes, annulation globale coopérative.
- Journalisation des transitions et résultats multi-appareils dans le diagnostic JSONL.
- Isolation des exceptions par voie et refus des serials absents/dupliqués.
- Ajout d'un workflow modèle et documentation du lot 12.
