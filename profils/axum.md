# Axum

## Requêtes et réponses

Axum 0.8 exécute les extracteurs de gauche à droite. Placer les contrôles
d’accès dans `FromRequestParts` avant l’extracteur qui consomme le corps.
Pour répondre 204, renvoyer `NoContent` ou `StatusCode::NO_CONTENT`.
Une fonction qui renvoie `()` produit un 200 vide. Le routage par `get`
accepte aussi `HEAD` par défaut. Si le contrat l’exclut, vérifier le refus
et l’en-tête `Allow` sur les autres méthodes.
[Extracteurs](https://docs.rs/axum/0.8.9/axum/extract/) · [Réponses](https://docs.rs/axum/0.8.9/axum/response/) · [Routage](https://docs.rs/axum/0.8.9/axum/routing/method_routing/)

Pour produire des Problem Details, convertir les rejets de `Json` sans
exposer le diagnostic du parseur. Vérifier `JsonRejection::status()` pour
conserver le 413 quand la lecture dépasse la [limite de taille](https://docs.rs/axum/0.8.9/axum/extract/struct.DefaultBodyLimit.html).
`#[serde(deny_unknown_fields)]` refuse les champs inconnus à la lecture,
mais une structure à champs nommés peut aussi être lue depuis un tableau.
Si seul un objet est permis, demander `deserialize_map`. Désérialiser
directement vers la structure permet de repérer les champs répétés avant
qu’un passage par `serde_json::Value` les fusionne.
[Désérialisation Serde](https://docs.rs/serde/latest/serde/de/trait.Deserializer.html)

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
