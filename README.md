# atelier-backend

Un guide et des essais pour qu'une IA construise un service, et pour prouver ce qu'il permet et ce qu'il refuse. Quatre piles : Laravel, Go, ASP.NET et Rust avec Axum.

- [`AGENTS.md`](./AGENTS.md) : les règles de construction, valables pour toute pile.
- [`bases/`](./bases) : pour chaque pile, un projet complet sans métier, à copier pour créer un service.
- [`profils/`](./profils) : pour chaque pile, ce qu'elle fait déjà et ce qui trompe.
- [`exemples/studio`](./exemples/studio/README.md) : un métier fictif posé sur chaque base, ses attentes gelées et ses essais communs.

## Contrôles sur GitHub

- **Garde** refuse une PR qui change à la fois un service et ce qui le juge. GitHub la lit sur `main` : une PR ne peut pas la modifier pour elle-même.
- **Verify** crée le studio depuis la base de chaque pile concernée, puis le rejoue : ses contrôles, l'écart entre son contrat publié et le contrat prévu, puis toutes les attentes.

Une PR qui change `.github/` ou les attentes passe donc seule, et sa relecture est la vraie barrière.

L'atelier n'ajoute un outil que si le même manque est démontré sur deux piles.

## Contrôler l'exemple

Node 26, Bun et les programmes de PostgreSQL 16 dans le `PATH`, plus les outils de la pile.

```sh
exemples/studio/assembler.sh go /tmp/studio   # ou laravel, aspnet, axum
cd /tmp/studio/essais && bun install --frozen-lockfile --ignore-scripts
bun run test --pile go
```

Pour Laravel, lance d'abord `composer install` dans `/tmp/studio/laravel`.
