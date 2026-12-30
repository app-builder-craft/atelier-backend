# atelier-backend

Un guide et des essais pour construire un service Laravel, Go, ASP.NET ou Axum.

```sh
./creer.sh go ../mon-service
```

Le nouveau dépôt contient le code de la pile, les [règles](./commun/AGENTS.md), le modèle `BESOIN.md`, le profil de la pile, un skill technique, les attentes communes, les essais HTTP et les contrôles GitHub. Suis son README pour installer les outils et écrire le métier. Les [profils](./profils/) expliquent les pièges de chaque pile.

Pour rejouer le [Studio des lucioles](./exemples/studio/README.md), lance `exemples/studio/assembler.sh go /tmp/studio`. Pour chaque pile concernée, l’atelier contrôle la base et le studio avec les actions livrées.

Dans le service, prépare une base PostgreSQL 16 jetable et configure `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE`. Depuis sa racine, lance `./verifier`, puis `oasdiff breaking --fail-on ERR attentes/contrat-prevu.yaml contrat.json` avec oasdiff 1.46.0. Les [essais HTTP](./commun/essais/README.md) se jouent avec Node 26 et Bun.

Sur GitHub, rends `garde` et `verify` obligatoires sur `main`. La garde lit les workflows depuis `main`. Sépare les PR qui changent un service de celles qui changent ses attentes ou ses contrôles.

## Suivre les versions

Les profils livrés donnent la commande de consultation de chaque pile. Lance-la
depuis le service pour préparer une mise à jour. Elle reste en dehors de
`./verifier` pour que la sortie d’une nouvelle version ne fasse pas échouer les
contrôles d’un service inchangé.

Dependabot propose des mises à jour groupées chaque semaine. L’atelier assigne
ses PR à `soumailakouda`. Le service reçoit sa configuration dans
`.github/dependabot.yml`, avec les entrées de sa pile et celles des essais et
actions communs.

| Écosystème | Fichiers suivis |
| --- | --- |
| `gomod` | `go.mod` et `go.sum` |
| `composer` | `composer.json` et `composer.lock` |
| `nuget`, `dotnet-sdk` | Projets NuGet de la solution et SDK de `global.json` |
| `cargo` | `Cargo.toml` et `Cargo.lock` |
| `bun` | `essais/package.json` et le verrou texte `essais/bun.lock` |
| `github-actions` | Références `uses: propriétaire/dépôt@révision` |

L’entrée Actions `/` lit les workflows à la racine du dépôt. Les dossiers des
actions composites sont déclarés pour suivre leurs propres références
distantes. Les références locales `uses: ./…` et les URL `docker://` sont
ignorées. Pour ajouter une image, déclare l’écosystème `docker` pour le dossier
du Dockerfile, ou `docker-compose` pour celui du fichier Compose. Les bases
emploient les binaires PostgreSQL et n’embarquent aucune image. Les versions
dans les scripts et paramètres d’actions, telles que PostgreSQL, Node, PHP et
`cargo-audit`, restent à vérifier à la source, ainsi que `rust-toolchain.toml`.
[Écosystèmes GitHub](https://docs.github.com/en/code-security/reference/supply-chain-security/supported-ecosystems-and-repositories) · [Options Dependabot](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference) · [Lecture des actions composites](https://github.com/dependabot/dependabot-core/blob/main/github_actions/lib/dependabot/github_actions/file_fetcher.rb)

### Service dans un projet complet

GitHub lit un seul fichier `.github/dependabot.yml` sur la branche par défaut,
à la racine Git. Pour un service dans `backend/catalogue`, fusionne les entrées
livrées dans ce fichier racine. Remplace `/` par `/backend/catalogue` pour la
pile et le SDK .NET, `/essais` par `/backend/catalogue/essais` pour Bun, et
préfixe les chemins des composites par `/backend/catalogue`. Garde une seule
entrée Actions pour `/` et ajoute les chemins des composites à ses
`directories`. Pour plusieurs services d’une même pile, ajoute les dossiers
à l’entrée de leur écosystème. Si le projet reprend aussi le workflow livré,
place-le dans le `.github/workflows` racine et adapte les chemins `uses` et
l’entrée `service` des deux composites. Garde le modèle imbriqué dans Git
pour recevoir ses évolutions de l’atelier, puis reporte-les dans le fichier
racine.
[Activation de Dependabot](https://docs.github.com/en/code-security/how-tos/secure-your-supply-chain/secure-your-dependencies/configure-version-updates)

## Mettre un service à jour

Place l’atelier au commit voulu et le dépôt du service sur une branche propre.
Avec Git 2.34 ou plus, indique la racine du service, même dans un sous-dossier.

```sh
./mettre-a-jour /chemin/projet/backend/catalogue
./mettre-a-jour /chemin/projet/backend/catalogue --appliquer
```

L’aperçu se calcule hors du dépôt du service. L’application importe un commit
avec `git cherry-pick` et avance `.atelier-revision`. [Règles par chemin](proprietaires) · [Cherry-pick](https://git-scm.com/docs/git-cherry-pick)

L’atelier fournit les contrôles, le lanceur `verifier`, les essais communs,
le guide et le profil. Le service possède notamment son besoin, ses attentes,
son contrat et ses fichiers métier. Les dépendances, la configuration, le
banc et le code de base, dont la session et les droits, fusionnent avec Git.
Un changement local dans un fichier de l’atelier arrête la reprise et affiche
le chemin. Garde le changement dans Git, puis rétablis le fichier livré
d’origine et commite ce rétablissement après avoir décidé où reprendre la
retouche. Les chemins ajoutés par le service sont conservés. Un chemin
entrant de l’atelier déjà occupé est signalé avant écriture.

Pour un conflit, lis `git status`, résous le diff, fais `git add` sur les
fichiers résolus, puis `git cherry-pick --continue`. Garde les nouveaux SHA
dans le README et `.atelier-revision`. Pour abandonner, lance
`git cherry-pick --abort`. Après une coupure, vérifie `git status`. Si aucun
cherry-pick n’est enregistré, relis `git diff HEAD` et restaure les seules
écritures de la tentative depuis la racine du service avec
`git restore --source=HEAD --staged --worktree -- .`. Si Git signale un
verrou d’index, vérifie qu’aucun Git ne tourne avant de le retirer. Une fois
le commit créé, `git revert <commit-de-mise-à-jour>` permet d’annuler l’import.

Lance `./verifier` et les essais HTTP. Si les dépendances ont été fusionnées,
régénère leur verrou avec l’outil de la pile. Si l’export OpenAPI a évolué,
examine le diff, régénère `contrat.json` et contrôle sa compatibilité avec
`attentes/contrat-prevu.yaml`.

La garde exige deux PR si l’import touche le service et ses contrôles. Utilise
le commit d’import vérifié comme référence. Depuis son parent, crée une
branche de revue, applique l’import avec `git cherry-pick --no-commit` et
désindexe les changements avec `git restore --staged -- .` depuis la racine
du service. Commits et PR séparés pour `.github/`, `essais/`, `attentes/`
et `verifier` d’une part, les changements du service d’autre part. Garde
les fichiers de provenance dans la dernière PR. Vérifie chaque état envoyé.

### Services existants

Pour un service créé avant l’apparition de `.atelier-revision`, le script lit
la pile et le SHA complet dans la ligne « Pile … Révision de l’atelier »
du README. Il crée les deux fichiers de provenance lors du premier import.
Garde cette ligne, ou retrouve le commit exact dans l’historique de création
si elle a disparu. Si le README livré a été enrichi, conserve ces ajouts dans
un document du service et rétablis le README d’origine avec sa provenance.
