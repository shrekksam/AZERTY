# Lot 13 — Automatisation visuelle YOLO multi-LDPlayer

## Pipeline livré

Pour chaque serial ADB explicitement sélectionné : capture PNG ciblée (`adb -s SERIAL exec-out screencap -p`) → appel MCP `analyze_image` avec un modèle YOLO local → filtrage exact du libellé et du seuil de confiance → calcul du centre de la boîte → tap ADB ciblé si et seulement si la case d'autorisation est cochée.

Le traitement est one-shot (une capture/analyse par appareil), limité à deux voies simultanées par défaut. Les erreurs sont isolées par appareil. L'absence de détection n'entraîne aucune action. Le mode aperçu est le défaut et ne produit aucun tap. Le modèle n'est jamais téléchargé automatiquement.

## Configuration requise

- Runtime MCP connecté avec l'outil `analyze_image` enregistré via `integration/python/okscript_hybrid_vision.py`.
- Dépendances optionnelles OpenCV et Ultralytics installées dans l'environnement Python du serveur MCP.
- Fichier de modèle YOLO local choisi depuis le dashboard (`.pt`, `.onnx` ou `.engine`, selon le support Ultralytics local).
- Libellé de classe correspondant aux noms renvoyés par le modèle (ex. `button`) et seuil entre 0 et 1.
- Les coordonnées sont les pixels physiques de la capture. Leur correspondance avec `adb shell input tap` doit être vérifiée sur l'émulateur et sa configuration de densité/résolution avant activation des taps.

## Garde-fous et limites

- Case « Autoriser l'envoi d'un tap » décochée par défaut.
- Une seule cible par appareil : meilleure confiance parmi les détections du libellé exact.
- Pas de boucle de surveillance, de répétition automatique, de swipe, de décision multi-étapes ni de stratégie de reprise.
- Le pipeline utilise le serveur MCP pour YOLO ; si l'outil n'est pas enregistré, l'analyse échoue sans action tactile.
- La résolution de capture et la résolution d'entrée tactile sont supposées identiques ; aucun étalonnage automatique n'est encore fourni.
- Le service ne garantit pas la sémantique du modèle : vérifier visuellement les boîtes et libellés.

## Vérifications

Tests xUnit ajoutés pour la sélection de classe, le seuil, le choix de la confiance maximale et le bornage des coordonnées. La compilation .NET, les tests xUnit, l'appel MCP réel et les essais sur LDPlayer ne sont pas déclarés exécutés dans cet environnement.
