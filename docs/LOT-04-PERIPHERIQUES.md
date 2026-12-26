# Lot 04 — Périphériques et capture

## Réalité de la source ok-script 3.0.28

`DeviceManager.get_devices()` fournit un inventaire en mémoire. `DeviceManager.refresh()`
planifie un rafraîchissement asynchrone. Le serveur MCP source expose déjà `screenshot`,
qui capture la cible actuellement configurée par ok-script.

Le serveur source n'expose pas `list_devices`, `refresh_devices` ni une capture ADB
indépendante par identifiant. Le dossier `integration/python` fournit une extension
facultative pour les deux premiers outils.

## Intégration Python

Copier `okscript_hybrid_mcp_extension.py` dans le projet ok-script, sous
`integration/python/`, rendre le dossier importable (fichiers `__init__.py` si nécessaire),
puis appliquer le point d'insertion documenté dans `PATCH-mcp_server.py.txt`.

Le patch transmet explicitement `self.runtime.device_manager` depuis `LocalMcpServer`.
La propriété `device_manager` est initialisée par le runtime ok-script (`ok/__init__.py`).

## Limites fonctionnelles explicites

- L'inventaire est une photographie de `device_dict` au moment de l'appel.
- `refresh_devices` est asynchrone ; l'interface attend brièvement puis relit la liste.
- La capture appelle l'outil `screenshot` existant : elle capture la cible sélectionnée
  dans la configuration ok-script, pas l'appareil sélectionné dans la liste WPF.
- Aucune sélection de périphérique n'est modifiée par cette extension.
- Aucun IMEI, aucune adresse de périphérique ni objet Python interne n'est exporté.
- Une capture individuelle ADB/émulateur nécessitera un outil source distinct, fondé
  sur le backend de capture effectivement choisi par ok-script. Elle n'est pas simulée ici.

## Sécurité

Les outils ajoutés sont en lecture seule ou déclenchent le rafraîchissement normal
du DeviceManager. Ils ne permettent pas d'exécuter des commandes shell arbitraires.
