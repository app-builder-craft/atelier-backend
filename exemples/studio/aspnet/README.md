# Studio des lucioles en ASP.NET Core

Quatre opérations HTTP pour ouvrir ou fermer une session, lister les créneaux de son client et réserver pour soi. Le service utilise .NET 11.0.101 et PostgreSQL 16. Les transactions et migrations SQL passent par Npgsql.

Avec `dotnet`, `curl` et `jq` dans le `PATH`, renseigner `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` pour une base de démonstration déjà démarrée. Depuis ce dossier :

```sh
./banc demarrer --session 3600
./banc preparer
./banc profil nora lecteur
./banc redemarrer
./banc arreter
```

`preparer` réinitialise les données du studio. Utiliser l’adresse retournée par `demarrer` et les identifiants fictifs de `../donnees.json`. Le contrat exporté est dans [`contrat.json`](./contrat.json). Après un changement voulu, le refaire avec `dotnet build -p:OpenApiGenerateDocumentsOnBuild=true` et relire l'écart.

`./verifier` restaure les paquets, vérifie le format, compile, exporte le contrat, exécute les essais internes sur PostgreSQL et consulte la liste NuGet des failles connues. Les essais créent et suppriment leurs propres schémas dans la base configurée.
