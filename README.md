# atelier-backend

Un guide et des essais pour construire un service Laravel, Go, ASP.NET ou Axum.

```sh
./creer.sh go ../mon-service
```

Le nouveau dépôt contient le code de la pile, les [règles](./commun/AGENTS.md), le modèle `BESOIN.md`, le profil de la pile, un skill technique, les attentes communes, les essais HTTP et les contrôles GitHub. Suis son README pour installer les outils et écrire le métier. Les [profils](./profils/) expliquent les pièges de chaque pile.

Pour rejouer le [Studio des lucioles](./exemples/studio/README.md), lance `exemples/studio/assembler.sh go /tmp/studio`. Pour chaque pile concernée, l’atelier contrôle la base et le studio avec les actions livrées.

Dans le service, prépare une base PostgreSQL 16 jetable et configure `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE`. Depuis sa racine, lance `./verifier`, puis `oasdiff breaking --fail-on ERR attentes/contrat-prevu.yaml contrat.json` avec oasdiff 1.46.0. Les [essais HTTP](./commun/essais/README.md) se jouent avec Node 26 et Bun.

Sur GitHub, rends `garde` et `verify` obligatoires sur `main`. La garde lit les workflows depuis `main`. Sépare les PR qui changent un service de celles qui changent ses attentes ou ses contrôles.
