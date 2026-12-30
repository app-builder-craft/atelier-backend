use axum::{
    Json, Router,
    extract::{FromRequestParts, State},
    http::{HeaderMap, StatusCode, header, request::Parts},
    response::NoContent,
};
use sqlx::PgPool;
use utoipa::{
    Modify, OpenApi,
    openapi::security::{Http, HttpAuthScheme, SecurityScheme},
};
use utoipa_axum::{router::OpenApiRouter, routes};

use crate::{
    base::{self, Identite},
    modeles::{Creneau, Demande, Entree, ObjetJson, Reservation, Session},
    probleme::{Probleme, Refus},
};

#[derive(Clone)]
pub struct Service {
    pub base: PgPool,
    pub duree_session: i32,
    pub factice: String,
}

struct Jeton(String);

impl FromRequestParts<Service> for Jeton {
    type Rejection = Refus;

    async fn from_request_parts(requete: &mut Parts, _: &Service) -> Result<Self, Refus> {
        extraire_jeton(&requete.headers)
            .map(|jeton| Self(jeton.to_owned()))
            .ok_or(Refus::Identification)
    }
}

fn extraire_jeton(entetes: &HeaderMap) -> Option<&str> {
    let mut valeurs = entetes.get_all(header::AUTHORIZATION).iter();
    let valeur = valeurs.next()?.to_str().ok()?;
    let (schema, jeton) = valeur.split_once(' ')?;
    let jeton = jeton.trim_start_matches(' ');
    if valeurs.next().is_some()
        || !schema.eq_ignore_ascii_case("Bearer")
        || jeton.len() != 64
        || !jeton.bytes().all(|octet| octet.is_ascii_hexdigit())
    {
        return None;
    }
    Some(jeton)
}

struct Acces(Identite, Jeton);

impl FromRequestParts<Service> for Acces {
    type Rejection = Refus;

    async fn from_request_parts(requete: &mut Parts, service: &Service) -> Result<Self, Refus> {
        let jeton = Jeton::from_request_parts(requete, service).await?;
        Ok(Self(
            base::identifier(&service.base, &jeton.0).await?,
            jeton,
        ))
    }
}

struct Membre(Identite, Jeton);

impl FromRequestParts<Service> for Membre {
    type Rejection = Refus;

    async fn from_request_parts(requete: &mut Parts, service: &Service) -> Result<Self, Refus> {
        let Acces(identite, jeton) = Acces::from_request_parts(requete, service).await?;
        if !identite.peut_reserver {
            return Err(Refus::Interdit);
        }
        Ok(Self(identite, jeton))
    }
}

/// Ouvre une session personnelle sans prolongation (une heure par défaut).
///
/// Cinq échecs en une minute limitent l’identifiant, même inconnu.
/// Les autres identifiants et les sessions ouvertes restent utilisables.
#[utoipa::path(post, path = "/sessions", security(), request_body = Entree,
    responses(
        (status = 200, description = "Session avec les seules actions permises.", body = Session),
        (status = 400, description = "Corps absent ou illisible.", body = Probleme, content_type = "application/problem+json"),
        (status = 401, description = "Identifiants incorrects ou inconnus.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 413, description = "Corps supérieur à 2 Mio.", body = Probleme, content_type = "application/problem+json"),
        (status = 422, description = "Corps JSON non conforme.", body = Probleme, content_type = "application/problem+json"),
        (status = 429, description = "Limite atteinte pour cet identifiant.", body = Probleme, content_type = "application/problem+json", headers(("Retry-After" = u64, description = "Secondes avant la reprise."))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
async fn entrer(
    State(service): State<Service>,
    ObjetJson(entree): ObjetJson<Entree>,
) -> Result<Json<Session>, Refus> {
    if entree.identifiant.is_empty() || entree.mot_de_passe.is_empty() {
        return Err(Refus::Invalide);
    }
    base::ouvrir(
        &service.base,
        entree,
        service.duree_session,
        service.factice,
    )
    .await
    .map(Json)
}

/// Révoque uniquement la session présentée.
#[utoipa::path(delete, path = "/sessions",
    responses(
        (status = 204, description = "Session révoquée, corps vide."),
        (status = 401, description = "Session absente, inconnue, expirée ou révoquée.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
async fn sortir(State(service): State<Service>, Jeton(jeton): Jeton) -> Result<NoContent, Refus> {
    base::fermer(&service.base, &jeton).await?;
    Ok(NoContent)
}

/// Liste les créneaux futurs du seul client de la session.
///
/// Accessible au lecteur. Les paramètres de requête sont ignorés.
#[utoipa::path(get, path = "/creneaux",
    responses(
        (status = 200, description = "Liste éventuellement vide, ordonnée par début.", body = [Creneau]),
        (status = 401, description = "Session absente, inconnue, expirée ou révoquée.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
async fn lister(
    State(service): State<Service>,
    Acces(identite, _): Acces,
) -> Result<Json<Vec<Creneau>>, Refus> {
    base::lister(&service.base, identite).await.map(Json)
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
        (status = 409, description = "Début atteint (urn:studio:commence) ou créneau futur occupé par autrui (urn:studio:occupe).", body = Probleme, content_type = "application/problem+json"),
        (status = 413, description = "Corps supérieur à 2 Mio.", body = Probleme, content_type = "application/problem+json"),
        (status = 422, description = "Corps JSON non conforme.", body = Probleme, content_type = "application/problem+json"),
        (status = 500, description = "Erreur interne. Les écritures de la transaction sont atomiques.", body = Probleme, content_type = "application/problem+json")
    )
)]
async fn reserver(
    State(service): State<Service>,
    Membre(identite, jeton): Membre,
    ObjetJson(demande): ObjetJson<Demande>,
) -> Result<Json<Reservation>, Refus> {
    base::reserver_en_session(&service.base, &jeton.0, identite, demande)
        .await
        .map(Json)
}

#[derive(OpenApi)]
#[openapi(
    info(title = "Studio des lucioles", description = "Service fictif de créneaux de 30 minutes. Les débuts sont en UTC (Z). Les paramètres de requête sont ignorés. Les corps JSON de requête sont fermés. Les listes et en-têtes préservent l’identité du titulaire et la confidentialité des données des autres clients."),
    servers((url = "https://studio-lucioles.example")),
    security(("JetonStudio" = [])),
    modifiers(&ParametresContrat)
)]
struct Contrat;

struct ParametresContrat;

impl Modify for ParametresContrat {
    fn modify(&self, api: &mut utoipa::openapi::OpenApi) {
        api.info.license = None;
        api.components.get_or_insert_default().add_security_scheme(
            "JetonStudio",
            SecurityScheme::Http(Http::new(HttpAuthScheme::Bearer)),
        );
    }
}

async fn lecture_seule() -> impl axum::response::IntoResponse {
    (StatusCode::METHOD_NOT_ALLOWED, [(header::ALLOW, "GET")])
}

pub fn routes() -> (Router<Service>, utoipa::openapi::OpenApi) {
    let (schemas, chemins, liste) = routes!(lister);
    OpenApiRouter::with_openapi(Contrat::openapi())
        .routes(routes!(entrer, sortir))
        .routes((
            schemas,
            chemins,
            liste.head(lecture_seule).fallback(lecture_seule),
        ))
        .routes(routes!(reserver))
        .split_for_parts()
}
