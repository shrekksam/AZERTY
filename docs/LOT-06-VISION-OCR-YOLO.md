# Lot 06 — Vision, OCR et YOLO

## Ce qui est livré

- Contrats C# `VisionCapabilities`, `VisionAnalysisResult` et `VisionDetection`.
- `VisionService` appelle les outils MCP optionnels `vision_capabilities` et `analyze_image`.
- Worker `vision-analyze` intégrable au moteur de workflow. Une étape référence un fichier image local (PNG/JPEG/BMP/WEBP/TIFF), pas un fichier Python.
- Extension Python optionnelle `okscript_hybrid_vision.py` : décodage OpenCV, OCR via pytesseract, détection Ultralytics YOLO à partir d'un modèle local explicitement fourni.
- Détection dynamique des dépendances installées ; aucun téléchargement automatique de modèle.
- Exemple `samples/workflow-vision-example.json`.

## Limites importantes

1. L'archive ok-script 3.0.28 analysée ne fournit pas les outils MCP `vision_capabilities` ni `analyze_image`. Ils sont ajoutés par cette extension facultative et doivent être enregistrés sur l'instance MCP existante.
2. Le module ne capture pas directement un émulateur. Il analyse un fichier image déjà présent sur la machine du runtime Python. Le `screenshot` intégré à ok-script reste une capture de la cible globale configurée ; aucune sélection/capture indépendante par périphérique n'est ajoutée ici.
3. Le chemin de l'image est interprété par le processus Python. Le fichier doit donc être accessible depuis ce processus. Le chemin du modèle YOLO est également local et explicite.
4. OpenCV est requis pour le décodage. pytesseract et le binaire Tesseract sont requis pour OCR. Ultralytics et une installation PyTorch compatible sont requis pour YOLO. Ces dépendances ne sont pas ajoutées aux profils par défaut d'ok-script.
5. Le worker C# considère l'appel d'analyse exécuté comme réussi même si aucune détection n'est produite ; les avertissements sont retournés dans le champ Error informatif du résultat du worker. Les résultats détaillés sont disponibles dans la réponse MCP, mais le modèle générique de workflow actuel ne persiste pas de payload structuré par étape.
6. Les workflows restent séquentiels (`max_parallelism=1`).

## Installation Python optionnelle

Dans l'environnement Python réellement utilisé par ok-script :

```powershell
python -m pip install -r integration/python/requirements-vision.txt
```

Pour YOLO, installer `ultralytics` et la version de PyTorch adaptée à la machine, puis configurer un fichier de poids local (`.pt`, `.onnx` ou autre format supporté par la version d'Ultralytics utilisée). Aucun modèle n'est fourni.

## Raccordement MCP

Appeler `register_vision_tools(mcp)` depuis le point d'initialisation réel du serveur MCP ok-script, après création de l'instance MCP. Le dépôt analysé ne permet pas de garantir le nom de la variable d'instance dans toutes les installations : ne pas appliquer un patch supposant `runner.app` sans vérifier le code d'exécution concret. Le runtime doit ensuite être redémarré et `analyze_image` doit apparaître dans `tools/list`.

## Format du résultat

- Dimensions de l'image.
- Texte OCR éventuel.
- Liste des détections avec label, confiance et boîte englobante en pixels (`x1`, `y1`, `x2`, `y2`).
- Avertissements de disponibilité/exécution OCR.

Les coordonnées sont celles de l'image source ; aucune conversion vers coordonnées écran ou coordonnées tactiles Android n'est effectuée.
