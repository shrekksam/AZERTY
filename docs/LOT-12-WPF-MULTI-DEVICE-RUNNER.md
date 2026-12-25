# Lot 12 — Exécution multi-appareil depuis WPF

## Fonctionnement
- Le tableau LDPlayer passe en sélection multiple (Ctrl/Maj).
- Le bouton « Choisir workflow JSON » charge un modèle ADB.
- Chaque étape du modèle doit porter `worker: "ldplayer-adb"` et `device_serial: "*"`.
- Le dashboard réplique les étapes sur les serials sélectionnés et suffixe les identifiants d'étape par appareil.
- `max_parallelism` limite le nombre de voies exécutées simultanément (1 à 8). Les étapes restent séquentielles au sein d'un serial.
- Chaque voie retourne son état et ses étapes via `ExecuteDetailedAsync`; une exception sur un appareil est isolée des autres.
- L'annulation globale est coopérative et propagée aux commandes ADB. Aucun fallback vers l'appareil ADB par défaut n'est autorisé.

## Journalisation
Les transitions d'étapes et les résultats par appareil sont consignés dans `diagnostics.jsonl`, avec le serial, l'identifiant d'étape et l'état.

## Limites
- Pas d'annulation individuelle par appareil dans cette version.
- Pas de YOLO/OCR vers tap automatique : le workflow ne fait qu'exécuter les actions ADB déclarées.
- Le dashboard requiert une association ADB valide issue de `ldconsole`; les appareils sans serial sont refusés.
- Les commandes LDPlayer/ADB doivent être validées sur la version réellement installée.
- L'interface n'a pas encore d'édition visuelle de workflow ni de reprise après fermeture.
