# atelier-backend

Un guide et des essais pour qu'une IA construise un service, et pour prouver ce qu'il permet et ce qu'il refuse. Laravel d'abord, Go ensuite.

- [`AGENTS.md`](./AGENTS.md) : les règles de construction, valables pour toute pile.
- [`profils/laravel.md`](./profils/laravel.md) : ce que Laravel fait déjà et ce qui trompe.
- [`exemples/studio`](./exemples/studio/README.md) : un service fictif complet, ses attentes gelées et ses essais communs.

L'atelier n'ajoute un outil que si le même manque est démontré sur deux piles.

## Contrôler l'exemple

PHP 8.5 avec `pdo_pgsql`, Composer, Node 26, Bun et les programmes de PostgreSQL 16 dans le `PATH`.

```sh
(cd exemples/studio/laravel && composer install)
cd exemples/studio/essais && bun install --frozen-lockfile --ignore-scripts
bun run test --pile laravel
```
