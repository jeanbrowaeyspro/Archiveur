# Publication

La règle (numérotation, branches, script commun) est dans le skill `publication-versions`. Propre à ce dépôt :

- Réglages : `publication.json` (numéro lu dans `src\Archiveur.cs`, construction par `build.cmd`, `Outils\Archiveur.exe` joint à la Release).
- Contrôle sans rien publier : `publier.cmd -Verifier`. Publication : `publier.cmd`, depuis la branche `essai`.
- Rubrique du `CHANGELOG.md` obligatoire pour chaque version (`## [X.Y.n]` ou `## [X.Y]`), elle devient le texte de la Release.
- Mettre à jour le numéro dans les trois attributs `Assembly...Version` de `src\Archiveur.cs`.
