# Lot 07 — Diagnostics et supervision

## Inclus dans v0.7
- Journal JSON Lines local, rotation simple à deux générations et lecture des entrées récentes.
- Masquage des formes `Bearer ...`, `token=...`, `access_token=...` et `api_key=...` dans les messages journalisés.
- Instantané de santé d'un processus connu : PID, CPU intervalle, mémoire résidente/privée, durée de vie et état.
- Politique de backoff exponentiel borné pour les tentatives de reconnexion (la politique est fournie, l'automate de reconnexion MCP n'est pas encore activé).
- Export JSON des 500 dernières entrées et du dernier instantané de santé.
- Intégration de la journalisation des événements de connexion MCP dans l'interface WPF.

## Emplacement
`%LOCALAPPDATA%\OkScriptHybrid\logs\diagnostics.jsonl` et `diagnostics.previous.jsonl`.

## Sécurité et limites
- Le jeton MCP n'est pas écrit volontairement dans les journaux. Le masquage est une défense supplémentaire, pas une garantie de détection de toutes les formes de secrets.
- Le suivi CPU nécessite deux échantillons ; le premier renvoie `null`. Les métriques peuvent être indisponibles selon les permissions Windows.
- La fenêtre v0.7 ne démarre pas le runtime Python ; elle ne peut donc afficher ses métriques de processus que lorsqu'un objet `Process` lui est effectivement associé. Le raccordement au gestionnaire de cycle de vie du runtime reste à finaliser.
- Les événements stdout/stderr Python ne sont pas encore raccordés à `DiagnosticLogger` dans cette version.
- Le backoff est une politique testée, pas un mécanisme de reconnexion automatique.
- Les rapports contiennent chemins locaux et métadonnées de processus : vérifier leur contenu avant partage.

## Tests
Tests xUnit ajoutés pour la rédaction masquée, la lecture récente et le backoff. Non exécutés dans l'environnement de génération (SDK .NET absent).
