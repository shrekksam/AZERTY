# État du livrable — v1.2

## Inclus
- Socle WPF .NET 8 et séparation Domain/Application/Infrastructure.
- Runtime Python externe et client MCP local.
- Supervision des tâches et workflows séquentiels.
- Extension vision optionnelle OpenCV/OCR/YOLO.
- Diagnostics locaux et rapports JSON.
- Détection des instances LDPlayer via `ldconsole list2`.
- Association série ADB par index via `ldconsole adb` (pas de mapping de port supposé).
- Détection des handles/rectangles de fenêtres et organisation en grille.
- Capture PNG binaire individuelle via ADB.
- API ADB ciblée pour tap, swipe et keyevent.
- Dashboard WPF multi-sélection des instances LDPlayer.
- Exécution du moteur `MultiDeviceWorkflowRunner` depuis l'interface, avec réplication des étapes `device_serial: "*"`.
- Résultats et progression par appareil, isolation des erreurs entre voies, annulation globale.
- Journalisation JSONL des transitions et résultats multi-appareils.

## Non garanti / restant à faire
- Compilation et exécution xUnit : non réalisées dans l'environnement de génération (SDK .NET indisponible). Trois tests Python passent ; cela ne valide pas le code C#.
- Validation sur une installation LDPlayer réelle : non réalisée.
- Les appels CLI et le format `list2` doivent être confirmés sur la version LDPlayer de la machine cible.
- Pas de pipeline YOLO→coordonnées tactiles, ni de conversion coordonnées image/fenêtre/Android.
- Pas d’annulation individuelle par appareil, ni de démarrage/arrêt des instances LDPlayer depuis l’interface.
- Le raccordement Python/MCP reste soumis aux patches décrits dans les lots précédents.

## Sécurité
Les commandes ADB sont exécutées avec arguments distincts et un identifiant série explicite. Une instance non associée n'est jamais ciblée. Le code n'altère pas les propriétés Android, l'identité de l'appareil ni les mécanismes de sécurité des applications.
