# Changelog v1.3

- Ajout du pipeline capture ADB ciblée → YOLO via MCP → filtrage par classe/confiance → planification du centre de boîte → tap ADB optionnel.
- Ajout d'une action visuelle multi-appareil dans le dashboard WPF.
- Ajout du mode aperçu par défaut et d'une autorisation explicite avant tout tap.
- Ajout des résultats par serial et journalisation des détections/actions.
- Ajout de tests xUnit du planificateur de coordonnées.
- Limites : exécution one-shot, pas de boucle continue ni de calibration automatique des coordonnées.
