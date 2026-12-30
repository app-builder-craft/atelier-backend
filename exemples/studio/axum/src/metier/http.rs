use super::{
    COMMENCE, OCCUPE,
    modeles::{Creneau, Demande, Reservation},
    reservations,
};
use crate::{
    http::{Acces, Service},
    modeles::ObjetJson,
    probleme::{Probleme, Refus},
};
use axum::{
    Extension, Json,
    http::{StatusCode, header},
    response::IntoResponse,
};

pub const CRENEAUX: &str = "/creneaux";

pub async fn lecture_seule() -> impl IntoResponse {
    (StatusCode::METHOD_NOT_ALLOWED, [(header::ALLOW, "GET")])
}

/// Liste les créneaux futurs du seul client de la session.
///
/// Accessible au lecteur. Les paramètres de requête sont ignorés.
#[utoipa::path(get, path = CRENEAUX,
    responses(
        (status = 200, description = "Liste éventuellement vide, ordonnée par début.", body = [Creneau]),
        (status = 401, description = "Session absente, inconnue, expirée ou révoquée.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
pub async fn lister(
    Extension(service): Extension<Service>,
    Extension(acces): Extension<Acces>,
) -> Result<Json<Vec<Creneau>>, Refus> {
    reservations::lister(&service.base, acces.identite)
        .await
        .map(Json)
}

/// Réserve un créneau ou retrouve sa propre réservation.
///
/// Vérifie la session, le droit actuel, le corps puis le client du créneau.
/// La reprise personnelle reste permise après le début. Réservation et trace
/// sont enregistrées dans la même transaction.
#[utoipa::path(post, path = "/reservations", request_body = Demande,
    responses(
        (status = 200, description = "Même confirmation à la réservation et à la reprise.", body = Reservation),
        (status = 400, description = "Corps absent ou illisible.", body = Probleme, content_type = "application/problem+json"),
        (status = 401, description = "Session absente, inconnue, expirée ou révoquée.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 403, description = "Droit de réserver absent.", body = Probleme, content_type = "application/problem+json"),
        (status = 404, description = "Créneau absent ou hors client.", body = Probleme, content_type = "application/problem+json"),
        (status = 409, description = format!("Début atteint ({}) ou créneau futur occupé par autrui ({}).", COMMENCE.uri(), OCCUPE.uri()), body = Probleme, content_type = "application/problem+json"),
        (status = 413, description = "Corps supérieur à 2 Mio.", body = Probleme, content_type = "application/problem+json"),
        (status = 422, description = "Corps JSON non conforme.", body = Probleme, content_type = "application/problem+json"),
        (status = 500, description = "Erreur interne. Les écritures de la transaction sont atomiques.", body = Probleme, content_type = "application/problem+json")
    )
)]
pub async fn reserver(
    Extension(service): Extension<Service>,
    Extension(acces): Extension<Acces>,
    ObjetJson(demande): ObjetJson<Demande>,
) -> Result<Json<Reservation>, Refus> {
    reservations::reserver_en_session(&service.base, acces, demande)
        .await
        .map(Json)
}
