# LOT 16 — Éditeur de workflows WPF

## Objectif
Fournir un éditeur graphique simple pour construire et enregistrer les étapes déjà prises en charge par le moteur de workflow existant.

## Fonctions livrées
- Nouvelle fenêtre WPF `WorkflowEditorWindow`.
- Ajout des étapes `ldplayer-adb` : `tap`, `swipe`, `keyevent`, `capture`.
- Ajout d'étapes `okscript-task` et `vision-analyze` avec sélection de fichier.
- Modification des paramètres d'une étape, suppression et réordonnancement.
- Paramètres globaux : nom, description et parallélisme.
- Chargement et sauvegarde JSON.
- Validation par `WorkflowDefinitionLoader.Validate` avant sauvegarde.
- Ouverture depuis le dashboard LDPlayer ; le chemin sauvegardé est renvoyé au dashboard.

## Contrats et limites
L'éditeur n'invente pas de nouveaux workers ou d'opérateurs de contrôle. Il produit le schéma `WorkflowDefinition` existant. Les conditions SI/ALORS/SINON, les boucles, les attentes explicites et les branches ne sont pas prises en charge par le moteur actuel et ne sont donc pas exposées comme si elles étaient exécutables.

Les étapes ADB du modèle multi-appareil doivent conserver `device_serial = "*"` pour que le dashboard puisse les distribuer aux serials sélectionnés. Les scripts Python et images doivent exister au chargement du workflow ; les chemins relatifs sont résolus par rapport au JSON.

L'éditeur ne lance aucune commande ADB pendant l'édition. Le mode d'exécution et l'autorisation tactile restent gérés par le dashboard et les politiques existantes.

## Vérifications
Validation XML/XAML et JSON statique effectuée à la génération. Compilation WPF et tests xUnit non exécutés dans cet environnement en l'absence du SDK .NET.
