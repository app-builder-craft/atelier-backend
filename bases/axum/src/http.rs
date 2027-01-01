use axum::{
    Extension, Json, Router,
    extract::{FromRequestParts, Path as AxumPath, Request, State},
    http::{HeaderMap, StatusCode, header, request::Parts},
    middleware::{Next, from_fn, from_fn_with_state},
    response::{NoContent, Response},
};
use serde::de::DeserializeOwned;
use sqlx::{PgConnection, PgPool};
use utoipa::openapi::{
    OpenApi, SecurityRequirement, Server,
    security::{Http, HttpAuthScheme, SecurityScheme},
};
use utoipa_axum::{
    router::{OpenApiRouter, UtoipaMethodRouter},
    routes,
};

use crate::{
    base::{self, Droit, Identite},
    metier,
    modeles::{Entree, ObjetJson, Session},
    probleme::{Probleme, Refus},
};

#[derive(Clone)]
pub struct Service {
    pub base: PgPool,
    pub duree_session: i32,
    pub factice: String,
}

pub struct Path<T>(pub T);

impl<S: Send + Sync, T: DeserializeOwned + Send> FromRequestParts<S> for Path<T> {
    type Rejection = Refus;

    async fn from_request_parts(parts: &mut Parts, etat: &S) -> Result<Self, Refus> {
        AxumPath::from_request_parts(parts, etat)
            .await
            .map(|AxumPath(valeur)| Self(valeur))
            .map_err(|erreur| match erreur.status() {
                StatusCode::BAD_REQUEST => Refus::Illisible,
                _ => Refus::Interne,
            })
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

#[derive(Clone)]
pub struct Acces {
    pub identite: Identite,
    pub(crate) jeton: String,
    droits: Vec<Droit>,
}

impl Acces {
    pub async fn lire(base: &PgPool, jeton: String) -> Result<Self, Refus> {
        let identite = base::identifier(base, &jeton).await?;
        Ok(Self {
            identite,
            jeton,
            droits: Vec::new(),
        })
    }

    pub fn exiger(&mut self, droit: Droit) -> Result<(), Refus> {
        self.identite.exiger(droit)?;
        self.droits.push(droit);
        Ok(())
    }

    pub async fn relire(&self, connexion: &mut PgConnection) -> Result<(), Refus> {
        let actuelle = base::identifier_sous_verrou(connexion, &self.jeton).await?;
        if actuelle.personne != self.identite.personne || actuelle.client != self.identite.client {
            return Err(Refus::Identification);
        }
        for &droit in &self.droits {
            actuelle.exiger(droit)?;
        }
        Ok(())
    }
}

async fn authentifier(
    Extension(service): Extension<Service>,
    mut requete: Request,
    suite: Next,
) -> Result<Response, Refus> {
    let jeton = extraire_jeton(requete.headers()).ok_or(Refus::Identification)?;
    let acces = Acces::lire(&service.base, jeton.to_owned()).await?;
    requete.extensions_mut().insert(acces);
    Ok(suite.run(requete).await)
}

pub async fn autoriser(
    State(droit): State<Droit>,
    mut requete: Request,
    suite: Next,
) -> Result<Response, Refus> {
    requete
        .extensions_mut()
        .get_mut::<Acces>()
        .ok_or(Refus::Identification)?
        .exiger(droit)?;
    Ok(suite.run(requete).await)
}

pub fn avec_droit(
    (schemas, mut chemins, routes): UtoipaMethodRouter,
    droit: Droit,
) -> UtoipaMethodRouter {
    let nom = metier::MENU
        .iter()
        .find(|page| page.actions.contains(&droit.action))
        .map_or_else(
            || droit.action.to_owned(),
            |page| format!("{}#{}", page.chemin, droit.action),
        );
    for chemin in chemins.paths.values_mut() {
        for operation in [
            &mut chemin.get,
            &mut chemin.put,
            &mut chemin.post,
            &mut chemin.delete,
            &mut chemin.options,
            &mut chemin.head,
            &mut chemin.patch,
            &mut chemin.trace,
        ]
        .into_iter()
        .flatten()
        {
            let exigences = operation.security.get_or_insert_default();
            if exigences.is_empty() {
                exigences.push(SecurityRequirement::default());
            }
            for exigence in exigences {
                // Utoipa expose l'écriture des portées, et la sérialisation pour les relire.
                let contenu = serde_json::to_value(&*exigence).expect("exigence de sécurité");
                let mut droits: Vec<String> = serde_json::from_value(
                    contenu
                        .get("Jeton")
                        .cloned()
                        .unwrap_or(serde_json::json!([])),
                )
                .expect("droits Jeton");
                if !droits.contains(&nom) {
                    droits.push(nom.clone());
                }
                *exigence = std::mem::take(exigence).add("Jeton", droits);
            }
        }
    }
    (
        schemas,
        chemins,
        routes.route_layer(from_fn_with_state(droit, autoriser)),
    )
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
    Extension(service): Extension<Service>,
    Extension(langue): Extension<crate::langues::Langue>,
    entetes: HeaderMap,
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
        entetes
            .get(header::USER_AGENT)
            .and_then(|v| v.to_str().ok())
            .unwrap_or(""),
    )
    .await
    .map(|mut session| {
        langue.menu(&mut session.menu);
        Json(session)
    })
}

/// Révoque uniquement la session présentée.
#[utoipa::path(delete, path = "/sessions",
    responses(
        (status = 204, description = "Session révoquée, corps vide."),
        (status = 401, description = "Session absente, inconnue, expirée ou révoquée.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String, description = "Bearer"))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
async fn sortir(
    Extension(service): Extension<Service>,
    Extension(acces): Extension<Acces>,
) -> Result<NoContent, Refus> {
    base::fermer(&service.base, &acces.jeton).await?;
    Ok(NoContent)
}

pub fn routes() -> (Router, OpenApi) {
    let (protegees, publiques) = metier::routes();
    assembler(protegees, publiques)
}

pub(crate) fn assembler(protegees: OpenApiRouter, publiques: OpenApiRouter) -> (Router, OpenApi) {
    let (routeur, mut contrat) = protegees
        .routes(routes!(sortir))
        .routes(routes!(crate::instantane::relire_session))
        .routes(routes!(crate::instantane::signal_session))
        .route_layer(from_fn(authentifier))
        .merge(publiques)
        .routes(routes!(entrer))
        .split_for_parts();

    // Utoipa n’a pas encore de champ typé pour Header.required.
    if let Some(operation) = contrat
        .paths
        .paths
        .get_mut("/sessions")
        .and_then(|chemin| chemin.get.as_mut())
    {
        for reponse in operation.responses.responses.values_mut() {
            if let utoipa::openapi::RefOr::T(reponse) = reponse {
                for nom in ["ETag", "Cache-Control"] {
                    if let Some(utoipa::openapi::RefOr::T(entete)) = reponse.headers.get_mut(nom) {
                        entete
                            .extensions
                            .get_or_insert_default()
                            .insert("required".into(), true.into());
                    }
                }
            }
        }
    }
    contrat.info.title = metier::NOM.into();
    contrat.info.description = Some(format!(
        "{} Accept-Language choisit la langue des textes (français par défaut).",
        metier::DESCRIPTION
    ));
    contrat.info.version = env!("CARGO_PKG_VERSION").into();
    contrat.info.contact = None;
    contrat.info.license = None;
    contrat.servers = Some(vec![Server::new(metier::ADRESSE)]);
    contrat.security = Some(vec![SecurityRequirement::new("Jeton", [] as [&str; 0])]);
    contrat
        .components
        .get_or_insert_default()
        .add_security_scheme(
            "Jeton",
            SecurityScheme::Http(Http::new(HttpAuthScheme::Bearer)),
        );
    let routeur = routeur
        .method_not_allowed_fallback(|| async { Refus::Methode })
        .fallback(|| async { Refus::Introuvable })
        .layer(from_fn(crate::langues::traiter));
    (routeur, contrat)
}
