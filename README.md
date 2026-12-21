# Archiveur

Entrée "Archivage horodaté" dans le menu contextuel de l'Explorateur Windows : un clic droit sur un dossier crée à côté de lui l'archive `<dossier>_AAAAMMJJ-HHMM.zip`.

- Plusieurs dossiers sélectionnés : une archive par dossier, archivages menés en parallèle.
- Clic droit dans le fond d'un dossier ouvert : archive du dossier courant.
- Une seule fenêtre de progression pour tous les archivages en cours, comme les copies simultanées de l'Explorateur : un archivage lancé pendant qu'un autre tourne s'y ajoute. Une ligne par archivage (dossier, chemin, octets traités, fichier en cours) avec ses boutons Pause / Reprendre et Annuler. Bouton Tout annuler à partir de deux archivages (aussi par Échap ou la croix). Pourcentage moyen dans le titre et sur le bouton de la barre des tâches. La fenêtre se ferme quand tout est fini.
- Archive écrite sous un nom temporaire puis renommée : jamais de zip incomplet en cas d'erreur ou d'annulation.
- Deux archives dans la même minute : suffixe `_2`, `_3`…
- Erreur inattendue : détail (date, pile d'appels) dans `%APPDATA%\Archiveur\erreur.log`.
- Fichiers ouverts en écriture par un autre logiciel (journaux…) archivés aussi.
- Dépôt git à la racine du dossier, avec git installé : à partir de 1000 objets non regroupés, `git repack -d` les regroupe dans un pack (archive plus légère, rien n'est supprimé de l'historique). Les autres fichiers s'archivent pendant ce temps, le `.git` en dernier. Une erreur ou un refus de git n'empêche pas l'archivage (au-delà de 10 minutes, le regroupement est arrêté et le `.git` archivé tel quel).
- Chemins de plus de 260 caractères acceptés, sans réglage Windows (LongPathsEnabled) ni droit administrateur.
- Aucun script PowerShell, aucun droit administrateur, aucun runtime à installer (.NET Framework 4.8, fourni avec Windows 10 et 11).

Sous Windows 11, l'entrée apparaît dans le menu contextuel classique ("Afficher plus d'options" ou Maj + clic droit).

## Solution TwinCAT

Un dossier qui contient un `.sln` à sa racine et un `.tsproj` ou `.hmiproj` (dans le dossier ou jusqu'à deux niveaux en dessous) est reconnu comme une solution TwinCAT. Sa ligne dans la fenêtre de progression attend le choix (détail en info-bulle), pendant que les autres archivages avancent :

- **Optimisé TwinCAT** : archive légère pour transmettre la solution à un collègue, qui la dézippe, ouvre le `.sln` et continue le travail.
- **Tout le dossier** : archivage normal.
- **Annuler** : rien n'est archivé.

La fenêtre de progression indique "Solution TwinCAT" à côté du nom du dossier en mode optimisé. Avec `--quiet`, le mode optimisé est choisi sans question.

Contenu de l'archive optimisée :

| Contenu | Rôle |
|---|---|
| Fichiers que git ne fait pas ignorer : suivis, avec leurs modifications non commitées, et nouveaux | Le travail en cours, tel qu'il est sur le disque |
| Dossier `.git` complet | Tout l'historique : `git status` et `git log` identiques à l'original |
| Dernier `.compileinfo` du dossier `_CompileInfo` de chaque projet PLC | Connexion à l'automate en ligne sans recharger le programme |
| Fichier `.tmc` de chaque projet PLC, même ignoré par git | Affichage des liens des variables aux E/S |

Les paquets NuGet (`Packages`), `bin`, `obj`, `.vs`, `.engineering_servers` et les anciens `.compileinfo` ne sont pas archivés. Les paquets NuGet de l'IHM sont restaurés à la première compilation de la solution (accès à Internet ou au flux NuGet nécessaire).

Sans git (git.exe absent du PATH ou dossier qui n'est pas un dépôt git) : archivage sans `.git`, avec une liste d'exclusion fixe reprise du `.gitignore` TwinCAT3 de GitHub (`.vs`, `bin`, `obj`, `Packages`, `.engineering_servers`, `_Boot`, `_CompileInfo` sauf le dernier `.compileinfo`, `_Libraries`, `*.bak`, `*.user`, `*.~u`, `*.tclrs`, `debug.log`).

## Solution TwinCAT : connexion à l'automate sans rechargement

Pour qu'un collègue qui dézippe une solution TwinCAT 3 puisse se connecter à l'automate en ligne sans recharger le programme, l'archive doit contenir le fichier `.compileinfo` de la dernière compilation (dossier `_CompileInfo` du projet PLC). À la connexion, TwinCAT compile à partir de ce fichier et compare le résultat avec le programme de l'automate : si rien ne change, il se connecte sans rechargement. Conditions :

- Archive faite après le dernier chargement dans l'automate : le `.compileinfo` le plus récent doit correspondre au programme qui tourne (pas de compilation de sources modifiées entre le chargement et l'archivage).
- Pas de "Clean" ni de "Rebuild all" sur le poste du collègue avant la connexion : ces commandes effacent le `.compileinfo` et recompilent tout, ce qui oblige à recharger.
- Mêmes bibliothèques sur le poste du collègue (mêmes versions des bibliothèques Beckhoff et des bibliothèques maison) et version de TwinCAT compatible : sinon le code compilé diffère et TwinCAT demande un changement en ligne ou un rechargement.

Ces conditions ne concernent pas un projet d'IHM TwinCAT HMI, qui se compile et se publie normalement.

## Installation

1. Télécharger `Archiveur.exe` depuis la [dernière release](https://github.com/jeanbrowaeyspro/Archiveur/releases/latest) (ou le compiler avec `build.cmd`, voir plus bas).
2. Double-cliquer sur `Archiveur.exe` et répondre "Oui".

Ou, sans question : télécharger et lancer [`Installer_Archiveur.bat`](https://github.com/jeanbrowaeyspro/Archiveur/raw/main/Installer_Archiveur.bat), qui installe la dernière release (ou met à jour une version déjà installée).

L'exe se copie dans `%LOCALAPPDATA%\Programs\Archiveur` et enregistre le menu dans `HKEY_CURRENT_USER\Software\Classes\Directory`. Un nouveau double-clic propose la désinstallation.

En ligne de commande :

```bat
Archiveur.exe --install [--quiet]
Archiveur.exe --uninstall [--quiet]
Archiveur.exe <dossier> [<dossier> ...] [--quiet]
```

`--quiet` : ni fenêtre ni message (solution TwinCAT archivée en mode optimisé), erreurs sur la sortie d'erreur et code de retour 1.

## Mise à jour

Pendant un archivage, l'outil installé consulte GitHub en arrière-plan (sans ralentir l'archivage, sans cache, hors ligne ou derrière un proxy bloquant, rien ne se passe). Si une version plus récente existe, elle est proposée à la fin de l'archivage : "Mettre à jour", "Plus tard" ou "Ignorer cette version".

Seules les livraisons (`X.Y`) sont proposées, sauf si la case "Inclure les versions d'essai" est cochée : les versions d'essai (`X.Y.n`, publiées comme préversions) le sont alors aussi. La case, décochée par défaut, se trouve dans la fenêtre qui s'ouvre en double-cliquant sur `Archiveur.exe` (installation ou désinstallation du menu) et se mémorise quel que soit le bouton choisi. La version retenue est la plus haute publiée (`1.8 < 1.8.1 < 1.9`).

"Mettre à jour" télécharge le nouvel `Archiveur.exe` et remplace celui de `%LOCALAPPDATA%\Programs\Archiveur` (l'ancien est remis en place en cas d'échec) ; le menu contextuel ne change pas. La dernière version connue, la version ignorée et la case sont mémorisées dans `%APPDATA%\Archiveur\settings.json`. Aucune vérification avec `--quiet`.

## Compilation

```bat
build.cmd
```

Utilise le compilateur C# du .NET Framework 4.8 présent dans Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) : rien à installer.

L'icône `src\Archiveur.ico` est dessinée par `src\GenererIcone.cs` ; pour la modifier, compiler et lancer ce programme avec le chemin de l'icône en argument.

## Versions et publication

Numéro `X.Y.n` pour un essai (branche `essai`, préversion), `X.Y` pour une livraison (branche `main`), défini dans `src\Archiveur.cs`. Les notes de chaque version sont dans [CHANGELOG.md](CHANGELOG.md). La publication passe par `publier.cmd` (voir [RELEASE.md](RELEASE.md)).

## Licence

MIT, voir [LICENSE](LICENSE).

Jean Browaeys — Automaticien Indépendant
