# Journal des versions

## [1.8.1]

- Case "Inclure les versions d'essai" (décochée par défaut) dans la fenêtre affichée par un double-clic sur Archiveur.exe. Cochée, la recherche de mise à jour propose aussi les versions d'essai.
- Recherche de mise à jour : la version la plus haute publiée est retenue (comparaison indice par indice), sans cache.

## [1.8.0]

- Solution TwinCAT : le fichier `.tmc` de chaque projet PLC est toujours archivé, même s'il est ignoré par git.

## [1.7.0]

- Dépôt git à la racine du dossier, avec git installé : à partir de 1000 objets non regroupés, `git repack -d` les regroupe dans un pack pendant l'archivage (archive plus légère, rien n'est supprimé de l'historique).
- Les autres fichiers s'archivent pendant ce temps, le `.git` en dernier. Une erreur ou un refus de git n'empêche pas l'archivage (au-delà de 10 minutes, le regroupement est arrêté et le `.git` archivé tel quel).

## [1.6.0]

- Solution TwinCAT : le choix du type d'archivage (Optimisé TwinCAT / Tout le dossier / Annuler) se fait directement sur la ligne de la solution dans la fenêtre de progression, détail en info-bulle. Plus de dialogue par dossier : les autres archivages avancent pendant ce temps.
- La fenêtre de progression passe au premier plan quand un archivage lancé après coup attend un choix.

## [1.5.0]

- Archivages simultanés dans une seule fenêtre, comme les copies de l'Explorateur : plusieurs dossiers sélectionnés sont archivés en parallèle, et un archivage lancé pendant qu'un autre tourne s'ajoute à la fenêtre ouverte.
- Une ligne par archivage : dossier, chemin, octets traités, fichier en cours, boutons Pause / Reprendre et Annuler.
- Bouton Tout annuler à partir de deux archivages (aussi par Échap ou la croix).
- Erreur inattendue : détail dans `%APPDATA%\Archiveur\erreur.log`.

## [1.4.0]

- Archivage plus rapide des projets versionnés : les fichiers du dossier .git, déjà compressés par git, sont stockés tels quels dans le zip au lieu d'être recompressés. Valable pour toute solution, TwinCAT ou non.

## [1.3.0]

- Solution TwinCAT 3 reconnue (.sln à la racine et .tsproj ou .hmiproj) : une question propose l'archivage optimisé ou tout le dossier.
- Archivage optimisé : fichiers que git ne fait pas ignorer (avec les modifications non commitées), dossier .git complet et dernier .compileinfo de chaque projet PLC, pour se connecter à l'automate sans recharger le programme. Sans Packages, bin, obj, .vs, .engineering_servers : quelques Mo au lieu de plusieurs centaines.
- Sans git : liste d'exclusion reprise du .gitignore TwinCAT3 de GitHub.

## [1.2.0]

- Chemins de plus de 260 caractères acceptés, sans réglage Windows ni droit administrateur.
- Mise à jour automatique : pendant un archivage, l'outil consulte GitHub en arrière-plan, une nouvelle version est proposée à la fin ("Mettre à jour", "Plus tard" ou "Ignorer cette version").
- Fenêtres au style Windows 11 (thème clair ou sombre de Windows, couleur d'accent, icône de l'application).

## [1.1.3]

- Version d'essai de la mise à jour automatique depuis la 1.1.2.
- README : installation par `Installer_Archiveur.bat`.

## [1.1.2]

- Correction : la mise à jour n'était pas proposée après un archivage court (la vérification sur GitHub n'avait pas le temps d'aboutir).

## [1.1.1]

- Version de test de la mise à jour automatique, sans changement fonctionnel.

## [1.1.0]

- Chemins de plus de 260 caractères acceptés, sans réglage Windows ni droit administrateur.
- Recherche de mise à jour sur GitHub en arrière-plan pendant l'archivage.
- Fenêtres au style Windows 11.

## [1.0.0]

Première version.

- Entrée "Archivage horodaté" dans le menu contextuel des dossiers : archive `<dossier>_AAAAMMJJ-HHMM.zip` créée à côté du dossier.
- Fenêtre de progression avec pourcentage sur le bouton de la barre des tâches, bouton Annuler.
- Sans PowerShell, sans droits administrateur, sans runtime à installer.
