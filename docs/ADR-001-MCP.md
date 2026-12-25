# ADR-001 — Utiliser le serveur MCP local comme frontière C# / Python

- Statut : accepté pour le prototype
- Date : 2026-12-18

## Contexte

Le runtime ok-script inclut déjà un serveur MCP Streamable HTTP.
Il publie des outils pour découvrir et exécuter des tâches, suivre leur statut,
annuler une exécution, capturer l'écran et arrêter le runtime.

## Décision

WPF communique avec le processus Python via le serveur MCP existant.
Le processus Python reste indépendant et conserve les moteurs métier et natifs.

Le client C# doit :
1. démarrer le processus Python configuré ;
2. découvrir le fichier de connexion de l'instance ;
3. vérifier le processus et le répertoire projet ;
4. lire l'URL et le jeton sans les afficher ;
5. négocier MCP ;
6. appeler uniquement les outils autorisés par l'application.

## Pourquoi

- réutilise un contrat existant ;
- évite de dupliquer le moteur de tâches ;
- sépare les pannes UI des pannes runtime ;
- conserve les artefacts et journaux Python existants ;
- permet un fonctionnement headless.

## Conséquences

- le client doit implémenter correctement MCP Streamable HTTP ;
- le port ne doit jamais être supposé fixe ;
- les jetons doivent être protégés ;
- certaines vues WPF attendent une extension de l'API MCP, notamment la liste des périphériques ;
- les appels `run_code` doivent être désactivés dans le mode normal.

## Alternative rejetée

Un protocole TCP JSON propriétaire aurait nécessité de développer et maintenir une
seconde API parallèle à celle du runtime. Il n'est pas retenu pour le premier incrément.
