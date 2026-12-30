# Axum

## Documentation installée

Lis `rustc --version`, `cargo tree --locked` et `Cargo.lock`. Ouvre les pages docs.rs aux versions résolues ou leurs liens **Source** pour les commentaires rustdoc. Lis la [bibliothèque standard au tag de rustc](https://doc.rust-lang.org/1.101.0/std/) ou `rustup doc --std`. Pour Axum, le [Markdown officiel des extracteurs](https://raw.githubusercontent.com/tokio-rs/axum/axum-v0.8.9/axum/src/docs/extract.md) est au tag `axum-v<version>`.

Garde le plafond JSON de 2 Mio. Applique `DefaultBodyLimit::max(octets)` à la seule route du fichier, avec un extracteur qui respecte cette limite. [Axum](https://docs.rs/axum/0.8.9/axum/extract/struct.DefaultBodyLimit.html)

## Versions disponibles

Depuis la racine du service, lance cette consultation en dehors de `./verifier`.

```sh
cargo update --dry-run || printf '%s\n' 'Consultation des versions indisponible.' >&2
```

Cargo liste les versions compatibles avec les contraintes de `Cargo.toml` sans écrire le verrou. Il peut aussi signaler une version disponible hors de ces contraintes. [Documentation](https://doc.rust-lang.org/cargo/commands/cargo-update.html)

## Requêtes et réponses

Axum 0.8 exécute les extracteurs de gauche à droite. Placer les contrôles
d’accès avant l’extracteur qui consomme le corps. Pour répondre 204, utiliser
`NoContent` ou `StatusCode::NO_CONTENT`. Une fonction qui renvoie `()`
produit un 200 vide. Axum sert `HEAD` avec `GET`.
[Extracteurs](https://docs.rs/axum/0.8.9/axum/extract/) · [RFC 9110](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.2)

Utiliser `http::Path` et `ObjetJson` de la base pour bénéficier des refus
communs. Le contrôle d’objet et `#[serde(deny_unknown_fields)]` s’appliquent
aussi aux champs imbriqués typés avec `ObjetJson<T>`.
L’exemple « Modifier une cible » est dans le README de la base.

## Contrat

Avec `utoipa-axum`, enregistrer les gestionnaires annotés `#[utoipa::path]`
via `routes!`. Dériver `ToSchema` sur les types échangés. Une contrainte de
schéma comme `min_length` demande un contrôle à l’exécution. Déclarer les
réponses, médias, en-têtes et mécanismes d’authentification applicables.
L’exporteur ne lit pas les branches des gestionnaires. Exporter dans un
fichier temporaire et comparer au contrat publié.
[Utoipa Axum](https://docs.rs/utoipa-axum/0.3.0/utoipa_axum/) · [Schémas](https://docs.rs/utoipa/6.0.0/utoipa/derive.ToSchema.html)

## Tokio et PostgreSQL

[`PgConnectOptions::new()`](https://docs.rs/sqlx/0.9.1/sqlx/postgres/struct.PgConnectOptions.html)
lit notamment `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE`. Un chemin
absolu dans `PGHOST` désigne le dossier du socket Unix.

Pour un calcul coûteux comme la vérification d’un mot de passe, rendre la
connexion au pool avant de lancer [`spawn_blocking`](https://docs.rs/tokio/1.55.1/tokio/task/fn.spawn_blocking.html).
Borner les calculs simultanés avec un sémaphore et garder le permis dans
la tâche bloquante, qui peut survivre à l’annulation de la requête.

Pour une dépréciation consentie, utilise `#[expect(deprecated, reason = "...")]` sur la plus petite portée possible.
