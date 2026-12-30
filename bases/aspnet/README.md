# Créer un service ASP.NET

Depuis la racine de l’atelier, copier la base suivie par Git dans un dossier neuf.

```sh
mkdir mon-service
git archive HEAD:bases/aspnet | tar -x -C mon-service
cd mon-service
dotnet --version
```

Installer le SDK demandé par `global.json`. Préparer une base PostgreSQL jetable et renseigner
`PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE`. Le banc utilise `curl` et la vérification utilise `jq`.
Le service écoute sur la boucle locale. `SERVICE_PORT` choisit le port, 8210 par défaut.

## Écrire le métier

1. Dans `Service/Program.cs`, renseigner le nom, l’URL publiée et le préfixe des types de refus.
   Passer à `Hote.Executer` les routes Minimal APIs du service. Une route exige une session
   dès sa création. Réserver `AllowAnonymous()` aux opérations explicitement publiques.
2. Créer un `Droit` par action et indiquer les profils admis. L’appliquer avec
   `droit.Exiger(route)` pour vérifier le droit avant de lire le corps. Réutiliser les mêmes
   objets dans les actions des `PageMenu` et dans `Acces` pour masquer une page entière.
   Lire la personne et le client depuis `HttpContext.Features.Get<Identite>()`.
3. Mettre les gestionnaires et DTO dans de nouveaux fichiers sous `Service/`. Lire le JSON
   avec `Corps.Lire<T>` et déclarer `DecrireCorps<T>()` sur la route. Annoter les DTO avec
   `JsonUnmappedMemberHandling(Disallow)` pour fermer aussi leur schéma OpenAPI.
   Déclarer chaque refus métier avec `Refus.Motif`, puis le référencer dans `Refus.Resultat`
   et `DecrireRefus`. Utiliser des sorties typées.
4. Ajouter les tables dans des migrations SQL numérotées après `001_sessions.sql`.
   Filtrer les requêtes par client. Pour une écriture susceptible d’attendre un verrou,
   relire le droit et les données qui décident dans la transaction après le verrou.
5. Passer la préparation d’essai et les lectures de preuve à `Hote.Executer`.
   `Preparation.Reinitialiser` réinitialise comptes et tables d’essai dans une transaction.
   Ajouter les essais métier sous `Service.Tests/`.

Garder l’hôte, les sessions, les scripts et la migration commune de la copie. Les fichiers
de versions et de dépendances permettent de restaurer et de construire depuis ce dossier.

## Contrôler

```sh
./banc demarrer --session 3600
./banc preparer                 # efface les données de la base d’essai déclarée
./banc arreter
dotnet build -t:Rebuild -p:OpenApiGenerateDocumentsOnBuild=true
./verifier
```

Le banc affiche son adresse. Sans préparation métier, essayer `POST /sessions` avec
`{"identifiant":"demo","mot_de_passe":"EXEMPLE-demo"}` (JSON), puis `DELETE /sessions`
avec le jeton Bearer obtenu. Relire l’écart du `contrat.json` produit. `./verifier`
compare un export temporaire, joue les essais sur PostgreSQL et audite les dépendances.
