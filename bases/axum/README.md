# Service Axum

Renseigne `NOM`, `DESCRIPTION`,
`ADRESSE` (l’URL publiée) et `PREFIXE` dans `src/metier.rs`.
Le premier routeur de `metier::routes` exige une session. Une opération sans
droit déclaré est ouverte à **toute** session. Le second routeur reçoit les
opérations publiques, annotées avec `security()`. L’écran lit le droit posé par
`avec_droit` sous la forme `chemin#action` si le menu porte l’action, ou `action` seule.
Déclare les opérations avec `.routes(routes!(...))` : `.route(...)` peut monter une route qui échappe à l’export.

## Modifier une cible

Place ce code dans `src/metier/cible.rs`. Dans `src/metier.rs`, ajoute
`mod cible;`, monte `cible::routes()` en premier dans le couple de routeurs
et déclare `&cible::FERMEE` dans `MOTIFS`. Accorde le chemin `/cibles` et
l’action `renommer` aux profils concernés et réutilise le droit dans `MENU` avec
`Menu { titre: "Cibles", chemin: cible::RENOMMER.chemin, actions: &[cible::RENOMMER.action] }`.

Dans `preparer`, passe `&["cibles"]` à `Comptes::preparer` pour réinitialiser
la table avec le reste des données d’essai. Ajoute une migration avec
`CREATE TABLE cibles (client text REFERENCES clients, id text, ouverte boolean NOT NULL DEFAULT true, nom text NOT NULL, PRIMARY KEY (client, id));`

```rust
use crate::{
    base::Droit,
    http::{Acces, Path, Service, avec_droit},
    modeles::ObjetJson,
    probleme::{Motif, Probleme, Refus},
};
use axum::{Extension, Json};
use serde::{Deserialize, Serialize};
use utoipa::ToSchema;
use utoipa_axum::{router::OpenApiRouter, routes};

pub const FERMEE: Motif = Motif::new("fermee", 409, "Cible fermée");
pub const RENOMMER: Droit = Droit {
    chemin: "/cibles",
    action: "renommer",
};
#[derive(Deserialize, Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
struct Nom {
    valeur: String,
}
#[derive(Deserialize, ToSchema)]
#[serde(deny_unknown_fields)]
struct Demande {
    #[schema(value_type = Nom)]
    nom: ObjetJson<Nom>,
}

pub fn routes() -> OpenApiRouter {
    OpenApiRouter::new().routes(avec_droit(routes!(renommer), RENOMMER))
}

#[utoipa::path(post, path = "/cibles/{id}", params(("id" = String, Path)), request_body = Demande,
    responses((status = 200, body = Nom), (status = 401, body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String))),
    (status = 400, body = Probleme, content_type = "application/problem+json"), (status = 403, body = Probleme, content_type = "application/problem+json"),
    (status = 404, body = Probleme, content_type = "application/problem+json"), (status = 409, body = Probleme, content_type = "application/problem+json"),
    (status = 413, body = Probleme, content_type = "application/problem+json"), (status = 422, body = Probleme, content_type = "application/problem+json"),
    (status = 500, body = Probleme, content_type = "application/problem+json")))]
async fn renommer(
    Extension(s): Extension<Service>,
    Extension(a): Extension<Acces>,
    Path(id): Path<String>,
    ObjetJson(d): ObjetJson<Demande>,
) -> Result<Json<Nom>, Refus> {
    let client = &a.identite.client;
    let mut tx = s.base.begin().await?;
    let ouverte: Option<bool> =
        sqlx::query_scalar("SELECT ouverte FROM cibles WHERE client = $1 AND id = $2 FOR UPDATE")
            .bind(client)
            .bind(&id)
            .fetch_optional(&mut *tx)
            .await?;
    a.relire(&mut tx).await?;
    if !ouverte.ok_or(Refus::Introuvable)? {
        return Err(Refus::Metier(&FERMEE));
    }
    sqlx::query("UPDATE cibles SET nom = $3 WHERE client = $1 AND id = $2")
        .bind(client)
        .bind(&id)
        .bind(&d.nom.0.valeur)
        .execute(&mut *tx)
        .await?;
    tx.commit().await?;
    Ok(Json(d.nom.0))
}
```

`http::Path` convertit les rejets Axum au format commun. `params` publie le
paramètre dans le contrat. `ObjetJson<Nom>` exige aussi un objet pour
`nom` et `value_type` publie son schéma. Ajoute tes données fictives avec
`Comptes::preparer`, puis tes lectures du banc dans `PREUVES`.

Sur une base jetable, lance `./banc demarrer --session 3600`, puis
`./banc preparer`. La base vierge crée `lecteur` (`EXEMPLE-lecteur`).
Termine avec `./banc arreter`. Exporte avec
`cargo run --locked --quiet -- contrat > contrat.json`, puis lance
`./verifier` avec `cargo-audit` installé.

## Mettre en ligne

Compile avec `cargo build --release --locked`.
Renseigne `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` pour PostgreSQL 19 avec `pgcrypto`.
Lance le binaire avec `servir 3600` pour une durée de session d’une heure.
Les migrations s’appliquent au démarrage, avant l’écoute.
Sur la base migrée, insère le premier client et son profil, puis la personne qui les référence.
Dans `personnes.mot_de_passe`, stocke une empreinte PHC Argon2id avec un sel aléatoire.
`SERVICE_HOTE` vaut `127.0.0.1` par défaut et `SERVICE_PORT` vaut `8220`.
Place un relais HTTPS devant l’adresse d’écoute et publie son URL dans `ADRESSE`.
Livre le binaire seul. Garde le script `banc` et les comptes fictifs pour les essais.
Les commandes `preparer` et `profil` sont réservées au banc.
