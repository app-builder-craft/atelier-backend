# Axum

## Requêtes et réponses

Axum 0.8 exécute les extracteurs de gauche à droite. Placer les contrôles
d’accès avant l’extracteur qui consomme le corps. Pour répondre 204, utiliser
`NoContent` ou `StatusCode::NO_CONTENT`. Une fonction qui renvoie `()`
produit un 200 vide. Axum sert `HEAD` avec `GET`.
[Extracteurs](https://docs.rs/axum/0.8.9/axum/extract/) · [RFC 9110](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.2)

Utiliser `http::Path` et `ObjetJson` de la base pour bénéficier des refus
communs. Le contrôle d’objet et `#[serde(deny_unknown_fields)]` s’appliquent
aussi aux champs imbriqués typés avec `ObjetJson<T>`.
[Exemple complet](../bases/axum/README.md#modifier-une-cible)

## Contrat

Avec `utoipa-axum`, enregistrer les gestionnaires annotés `#[utoipa::path]`
via `routes!`. Dériver `ToSchema` sur les types échangés. Une contrainte de
schéma comme `min_length` demande un contrôle à l’exécution. Déclarer les
réponses, médias, en-têtes et mécanismes d’authentification applicables.
L’exporteur ne lit pas les branches des gestionnaires. Exporter dans un
fichier temporaire et comparer au contrat publié.
[Utoipa Axum](https://docs.rs/utoipa-axum/0.3.0/utoipa_axum/) · [Schémas](https://docs.rs/utoipa/6.0.0/utoipa/derive.ToSchema.html)

## Tokio et PostgreSQL

[`PgConnectOptions::new()`](https://docs.rs/sqlx/latest/sqlx/postgres/struct.PgConnectOptions.html)
lit notamment `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE`. Un chemin
absolu dans `PGHOST` désigne le dossier du socket Unix.

Pour un calcul coûteux comme la vérification d’un mot de passe, rendre la
connexion au pool avant de lancer [`spawn_blocking`](https://docs.rs/tokio/latest/tokio/task/fn.spawn_blocking.html).
Borner les calculs simultanés avec un sémaphore et garder le permis dans
la tâche bloquante, qui peut survivre à l’annulation de la requête.

Si une décision dépend de l’état ou de l’heure après une attente,
relire cet état sous verrou dans la transaction et consulter
`clock_timestamp()` une fois le verrou obtenu. `now()` indique l’heure
du début de transaction. Pour prouver la concurrence, observer les
blocages entre connexions avec `pg_blocking_pids`.
[Horloge PostgreSQL](https://www.postgresql.org/docs/16/functions-datetime.html#FUNCTIONS-DATETIME-CURRENT)
