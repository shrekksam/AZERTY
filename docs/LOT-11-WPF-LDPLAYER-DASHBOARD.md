# Lot 11 — Tableau de bord WPF LDPlayer

## Livré
- Fenêtre WPF dédiée à la supervision des instances.
- Inventaire `ldconsole list2` via `LdPlayerManager`.
- Actualisation manuelle et automatique toutes les 5 secondes (suspendable).
- Statut Android, PID, fenêtre et serial ADB par instance.
- Organisation en grille des fenêtres détectées.
- Capture de l'instance sélectionnée et aperçu PNG.
- Préservation de la sélection lors du rafraîchissement si l'index existe toujours.

## Limites
- Le tableau de bord utilise le chemin par défaut défini par `LdPlayerOptions`; aucun éditeur de configuration n'est inclus.
- Le serial ADB est résolu par la commande `ldconsole adb --index ... --command get-serialno`; vérifier cette syntaxe avec la version installée.
- Pas de contrôle démarrer/arrêter d'instance dans cette version.
- Pas encore de diffusion vidéo continue : l'aperçu est actualisé à la demande.
- Le tableau de bord ne lance pas encore `MultiDeviceWorkflowRunner`; le raccordement des workflows parallèles reste un lot suivant.

## Validation
La structure XAML/XML et l'intégrité de l'archive sont contrôlées. La compilation WPF et les tests xUnit doivent être exécutés sous Windows avec le SDK .NET 8. Aucun test sur émulateur réel n'est revendiqué.
