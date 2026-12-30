#[cfg(test)]
mod essais;
mod http;
mod modeles;
mod reservations;

use axum::{middleware::from_fn_with_state, routing::head};
use serde_json::Value;
use sqlx::PgPool;
use utoipa_axum::{
    router::{OpenApiRouter, UtoipaMethodRouterExt},
    routes,
};

use crate::{
    base::{Droit, Erreur, Menu},
    http::autoriser,
    probleme::Motif,
};

pub const NOM: &str = "Studio des lucioles";
pub const DESCRIPTION: &str = "Service fictif de créneaux de 30 minutes. Les débuts sont en UTC (Z). Les paramètres de requête sont ignorés. Les corps JSON de requête sont fermés. Les listes et en-têtes préservent l’identité du titulaire et la confidentialité des données des autres clients.";
pub const ADRESSE: &str = "https://studio-lucioles.example";
pub const SECURITE: &str = "JetonStudio";
pub const PREFIXE: &str = "urn:studio";
const RESERVER: Droit = Droit {
    chemin: "/studio",
    action: "reserver",
};
pub const MENU: &[Menu] = &[Menu {
    titre: "Studio",
    chemin: RESERVER.chemin,
    actions: &[RESERVER.action],
}];
const OCCUPE: &Motif = &Motif::new("occupe", 409, "Créneau occupé");
const COMMENCE: &Motif = &Motif::new("commence", 409, "Créneau commencé");
pub const MOTIFS: &[&Motif] = &[OCCUPE, COMMENCE];
const TABLES: &[&str] = &["creneaux", "reservations", "traces"];
pub const PREUVES: &[(&str, &str)] = &[
    (
        "reservations",
        "SELECT id, client, creneau, personne, date FROM reservations ORDER BY id",
    ),
    (
        "traces",
        "SELECT id, client, creneau, personne, date, reservation FROM traces ORDER BY id",
    ),
];

pub fn routes() -> (OpenApiRouter, OpenApiRouter) {
    use http::{__path_lister, __path_reserver, lister, reserver};
    let protegees = OpenApiRouter::new().routes(routes!(lister)).routes(
        routes!(reserver).map(|route| route.route_layer(from_fn_with_state(RESERVER, autoriser))),
    );
    let publiques = OpenApiRouter::new().route(
        http::CRENEAUX,
        head(http::lecture_seule).fallback(http::lecture_seule),
    );
    (protegees, publiques)
}

pub async fn preparer(base: &PgPool, variante: Option<&str>) -> Result<Value, Erreur> {
    reservations::preparer(base, TABLES, variante).await
}
