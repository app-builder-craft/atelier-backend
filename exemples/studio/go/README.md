# Studio des lucioles en Go

Go 1.27.5 et PostgreSQL 16. Exporter `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` pour une base d’essai. Le service écoute en boucle locale sur le port 8150. `STUDIO_PORT` et `STUDIO_BANC_DIR` permettent de choisir le port et le dossier de travail du banc.

```sh
./banc demarrer --session 3600
./banc preparer
make verifier
./banc arreter
```

`preparer` réinitialise les tables du studio avec les données fictives. `redemarrer` conserve la base et les réglages. Les requêtes de vérification SQL sont dans la sortie de `demarrer`.

Huma valide les corps et produit l’OpenAPI à partir des types Go et des déclarations d’opérations. `database/sql` et le pilote pgx exécutent la migration SQL et les transactions.

```sh
go run . contrat > contrat.json
```

Le contrat est exporté hors ligne. Les quatre opérations sont documentées dans [contrat.json](contrat.json).
