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
    Methode,
    TropGrand,
    Invalide,
    Interdit,
    Introuvable,
    Metier(&'static Motif),
    TropDeTentatives(u64),
    TropDeFlux,
    SignalIndisponible,
    Interne,
}

#[derive(Debug, PartialEq, Eq)]
pub struct Motif {
    pub code: &'static str,
    pub statut: u16,
    pub titre: &'static str,
}

impl Motif {
    pub const fn new(code: &'static str, statut: u16, titre: &'static str) -> Self {
        Self {
            code,
            statut,
            titre,
        }
    }

    pub fn uri(&self) -> String {
        format!("{}:{}", crate::metier::PREFIXE, self.code)
    }
}

const IDENTIFICATION: Motif = Motif::new("identification", 401, "Identification requise");
const INVALIDE: Motif = Motif::new("invalide", 422, "Demande invalide");
const INTERDIT: Motif = Motif::new("interdit", 403, "Action interdite");
const INTROUVABLE: Motif = Motif::new("introuvable", 404, "Ressource introuvable");
const LIMITE: Motif = Motif::new("trop-de-tentatives", 429, "Trop de tentatives");
const FLUX: Motif = Motif::new("trop-de-flux", 429, "Trop de flux");
const SIGNAL: Motif = Motif::new("signal-indisponible", 503, "Signal indisponible");
const INTERNE: Motif = Motif::new("erreur-interne", 500, "Erreur interne");

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Probleme {
    #[serde(rename = "type")]
    motif: UriMotif,
    title: &'static str,
    status: u16,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct ProblemeSignal {
    #[serde(rename = "type")]
    motif: String,
    title: &'static str,
    status: u16,
}

#[derive(Serialize)]
struct UriMotif(String);

impl utoipa::ToSchema for UriMotif {
    fn name() -> std::borrow::Cow<'static, str> {
        "Motif".into()
    }
}

impl utoipa::PartialSchema for UriMotif {
    fn schema() -> utoipa::openapi::RefOr<utoipa::openapi::Schema> {
        use utoipa::openapi::{ObjectBuilder, Type};
        ObjectBuilder::new()
            .schema_type(Type::String)
            .enum_values(Some(
                [&IDENTIFICATION, &INVALIDE, &INTERDIT, &INTROUVABLE]
                    .into_iter()
                    .chain(crate::metier::MOTIFS.iter().copied())
                    .chain([&LIMITE, &INTERNE])
                    .map(Motif::uri),
            ))
            .into()
    }
}

pub fn titres() -> impl Iterator<Item = &'static str> {
    [
        &IDENTIFICATION,
        &INVALIDE,
        &INTERDIT,
        &INTROUVABLE,
        &LIMITE,
        &FLUX,
        &SIGNAL,
        &INTERNE,
    ]
    .into_iter()
    .chain(crate::metier::MOTIFS.iter().copied())
    .map(|motif| motif.titre)
    .chain(["Méthode non autorisée", "Corps trop volumineux"])
}

impl IntoResponse for Refus {
    fn into_response(self) -> Response {
        let motif = match self {
            Self::Identification => &IDENTIFICATION,
            Self::Illisible | Self::Methode | Self::TropGrand | Self::Invalide => &INVALIDE,
            Self::Interdit => &INTERDIT,
            Self::Introuvable => &INTROUVABLE,
            Self::Metier(motif) => motif,
            Self::TropDeTentatives(_) => &LIMITE,
            Self::TropDeFlux => &FLUX,
            Self::SignalIndisponible => &SIGNAL,
            Self::Interne => &INTERNE,
        };
        let (status, title) = match self {
            Self::Illisible => (400, motif.titre),
            Self::Methode => (405, "Méthode non autorisée"),
            Self::TropGrand => (413, "Corps trop volumineux"),
            _ => (motif.statut, motif.titre),
        };
        let statut = StatusCode::from_u16(status).expect("statut HTTP déclaré");
        let mut reponse = if matches!(self, Self::TropDeFlux | Self::SignalIndisponible) {
            (
                statut,
                Json(ProblemeSignal {
                    motif: motif.uri(),
                    title,
                    status,
                }),
            )
                .into_response()
        } else {
            (
                statut,
                Json(Probleme {
                    motif: UriMotif(motif.uri()),
                    title,
                    status,
                }),
            )
                .into_response()
        };
        reponse
            .extensions_mut()
            .insert(crate::langues::MotifLocal(motif, title));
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
            Self::TropDeFlux => {
                entetes.insert(header::RETRY_AFTER, HeaderValue::from_static("5"));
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
