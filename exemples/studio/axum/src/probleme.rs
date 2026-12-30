use axum::{
    Json,
    http::{HeaderValue, StatusCode, header},
    response::{IntoResponse, Response},
};
use serde::Serialize;
use utoipa::ToSchema;

#[derive(Debug)]
pub enum Refus {
    Identification,
    Illisible,
    TropGrand,
    Invalide,
    Interdit,
    Introuvable,
    Occupe,
    Commence,
    TropDeTentatives(u64),
    Interne,
}

#[derive(Serialize, ToSchema)]
pub enum Motif {
    #[serde(rename = "urn:studio:identification")]
    Identification,
    #[serde(rename = "urn:studio:invalide")]
    Invalide,
    #[serde(rename = "urn:studio:interdit")]
    Interdit,
    #[serde(rename = "urn:studio:introuvable")]
    Introuvable,
    #[serde(rename = "urn:studio:occupe")]
    Occupe,
    #[serde(rename = "urn:studio:commence")]
    Commence,
    #[serde(rename = "urn:studio:trop-de-tentatives")]
    TropDeTentatives,
    #[serde(rename = "urn:studio:erreur-interne")]
    Interne,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Probleme {
    #[serde(rename = "type")]
    motif: Motif,
    title: &'static str,
    status: u16,
}

impl IntoResponse for Refus {
    fn into_response(self) -> Response {
        use StatusCode as S;
        let (statut, motif, title) = match self {
            Self::Identification => (
                S::UNAUTHORIZED,
                Motif::Identification,
                "Identification requise",
            ),
            Self::Illisible => (S::BAD_REQUEST, Motif::Invalide, "Demande invalide"),
            Self::TropGrand => (
                S::PAYLOAD_TOO_LARGE,
                Motif::Invalide,
                "Corps trop volumineux",
            ),
            Self::Invalide => (S::UNPROCESSABLE_ENTITY, Motif::Invalide, "Demande invalide"),
            Self::Interdit => (S::FORBIDDEN, Motif::Interdit, "Action interdite"),
            Self::Introuvable => (S::NOT_FOUND, Motif::Introuvable, "Créneau introuvable"),
            Self::Occupe => (S::CONFLICT, Motif::Occupe, "Créneau occupé"),
            Self::Commence => (S::CONFLICT, Motif::Commence, "Créneau commencé"),
            Self::TropDeTentatives(_) => (
                S::TOO_MANY_REQUESTS,
                Motif::TropDeTentatives,
                "Trop de tentatives",
            ),
            Self::Interne => (S::INTERNAL_SERVER_ERROR, Motif::Interne, "Erreur interne"),
        };
        let mut reponse = (
            statut,
            Json(Probleme {
                motif,
                title,
                status: statut.as_u16(),
            }),
        )
            .into_response();
        let entetes = reponse.headers_mut();
        entetes.insert(
            header::CONTENT_TYPE,
            HeaderValue::from_static("application/problem+json"),
        );
        match self {
            Self::Identification => {
                entetes.insert(header::WWW_AUTHENTICATE, HeaderValue::from_static("Bearer"));
            }
            Self::TropDeTentatives(secondes) => {
                entetes.insert(header::RETRY_AFTER, secondes.into());
            }
            _ => {}
        }
        reponse
    }
}

impl From<sqlx::Error> for Refus {
    fn from(erreur: sqlx::Error) -> Self {
        if let Some(db) = erreur.as_database_error() {
            eprintln!(
                "Échec PostgreSQL (code {:?}, contrainte {:?})",
                db.code(),
                db.constraint()
            );
        } else {
            eprintln!(
                "{}",
                match erreur {
                    sqlx::Error::RowNotFound => "Écriture sans ligne retournée",
                    sqlx::Error::PoolTimedOut => "Délai d’acquisition d’une connexion dépassé",
                    sqlx::Error::ColumnDecode { .. } => "Valeur PostgreSQL illisible",
                    _ => "Échec de communication avec PostgreSQL",
                }
            );
        }
        Self::Interne
    }
}
