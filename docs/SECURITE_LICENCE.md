# Sécurité, licence et attribution

## Sécurité du runtime

Le serveur MCP ok-script :
- écoute sur IPv4 loopback ;
- utilise un jeton Bearer ;
- écrit les informations de connexion dans `logs/mcp/connections/` ;
- permet à un client autorisé d'exécuter des tâches Python avec les droits du processus.

En conséquence :
- ne jamais écouter sur `0.0.0.0` ;
- ne jamais exposer le port MCP sur le réseau ;
- ne jamais afficher ou journaliser le jeton ;
- restreindre les ACL du dossier projet et des logs ;
- traiter `run_code` comme une opération développeur hautement privilégiée ;
- demander une confirmation avant l'arrêt du runtime ou l'exécution d'une tâche ;
- valider les chemins de fichiers autorisés côté application.

## Processus

Le gestionnaire doit suivre le PID et l'heure de création du processus pour éviter
de confondre un PID réutilisé. Ne pas terminer un processus uniquement sur la base
d'un nom d'image. Arrêter d'abord proprement, puis appliquer un délai borné.

## Licence source

Le fichier `LICENSE.txt` de l'archive décrit une licence Apache 2.0 modifiée par
Commons Clause v1.0 et des conditions additionnelles.

Les conditions du fichier indiquent notamment :
- l'utilisation interne est autorisée ;
- l'utilisation dans une application plus large est permise sous conditions ;
- la vente du logiciel lui-même ou d'un produit concurrent principalement fondé
  sur lui est exclue ;
- les projets qui utilisent, incorporent ou dérivent du logiciel doivent mentionner
  ok-script et fournir un lien vers le site ou le dépôt indiqué ;
- des conditions séparées s'appliquent aux composants UI Qt concernés.

Ce document n'est pas un avis juridique. Avant redistribution, fourniture à des tiers
ou commercialisation, faire valider le périmètre exact de réutilisation et conserver
les notices requises.

Attribution à conserver :
- https://ok-script.com/
- https://github.com/ok-oldking/ok-script

Le présent socle ne copie pas le code de l'interface Qt. Il prévoit d'appeler le runtime
installé séparément, ce qui doit également être évalué au regard des conditions de licence.
