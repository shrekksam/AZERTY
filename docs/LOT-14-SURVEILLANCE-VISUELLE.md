# Lot 14 — Surveillance visuelle continue

## Fonctionnalités
- Boucle capture → YOLO → décision par serial ADB explicite.
- Intervalle configurable (500 ms à 60 s), parallélisme borné (1 à 8 appareils).
- Validation par détections stables, cooldown et plafond d'actions par appareil.
- Lecture de `adb shell wm size` par serial et mise à l'échelle des coordonnées capture vers résolution Android physique.
- Mode aperçu par défaut ; `allow_tap=false` par défaut.
- Journalisation par appareil/cycle et annulation globale depuis le dashboard.

## Règles de sécurité
1. Ne jamais utiliser un serial ADB implicite ni basculer vers l'appareil par défaut.
2. Vérifier la résolution réelle et l'orientation de chaque émulateur avant d'autoriser les taps.
3. Commencer en aperçu ; activer les taps uniquement sur un environnement de test maîtrisé.
4. Le plafond d'actions est appliqué séparément à chaque appareil.
5. Une erreur de lecture de résolution ou de commande ADB arrête la voie concernée et remonte l'erreur.

## Limites
- Le worker continu est une boucle de polling, pas un flux vidéo temps réel.
- Le moteur applique une règle de classe unique (meilleure confiance) ; les arbres de décision multi-étapes restent à développer.
- L'annulation UI est globale ; l'annulation indépendante d'une voie par appareil reste à faire.
- La calibration corrige l'échelle, mais ne détecte pas automatiquement rotation, barres système ou zones tactiles spécifiques à une application.
- Le runtime Python/MCP et le modèle YOLO doivent être préalablement configurés.
