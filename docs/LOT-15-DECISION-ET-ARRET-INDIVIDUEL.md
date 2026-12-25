# Lot 15 — Décision visuelle et arrêt individuel

## Ajouts
- `VisualDecisionEngine` est un évaluateur pur : absence de détection, mode aperçu, stabilité, cooldown, plafond d'actions et autorisation de tap sont des états distincts. Il ne déclenche jamais lui-même d'entrée ADB.
- `VisualAutomationMonitor.RunAsync` accepte des jetons d'annulation par serial. Un appareil peut être annulé pendant qu'un autre continue. L'annulation globale conserve sa sémantique et interrompt toute la session.
- Le dashboard ajoute « Arrêter l'appareil sélectionné ». Sélectionner la ligne correspondante dans la grille de progression, puis arrêter cet appareil. « Tout arrêter » reste disponible pour la session complète.
- Chaque arrêt individuel est écrit dans le journal diagnostic. La collection de résultats conservée en mémoire est bornée à 5 000 événements ; le flux de progression et le journal diagnostic restent distincts.

## Garanties
- Les serials doivent rester uniques et explicites.
- Aucun fallback vers l'appareil ADB par défaut.
- Le mode aperçu reste désactivé côté entrée tactile (`AllowTap=false`) par défaut.
- L'évaluateur ne peut produire `Tap` que si détection, autorisation, stabilité, cooldown et plafond sont tous conformes.

## Limites
- L'arrêt est coopératif : une commande ADB déjà en cours dépend du support d'annulation du processus sous-jacent.
- L'éditeur de règles graphiques et les workflows multi-étapes conditionnels ne sont pas encore livrés. Le moteur de décision fourni est actuellement le garde-fou de la boucle de surveillance, pas un langage général de scénarios.
- La calibration reste une mise à l'échelle de dimensions ; rotation, zones système et insets spécifiques à une application nécessitent des tests réels.

## Validation
Les tests xUnit ajoutés couvrent les transitions de décision. La compilation et les tests .NET doivent être exécutés sur une machine Windows avec le SDK .NET 8. Aucun test sur émulateur réel n'est revendiqué.
