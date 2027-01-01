use std::collections::{BTreeSet, HashMap};

use axum::{
    Extension, Json,
    body::Bytes,
    extract::{DefaultBodyLimit, rejection::BytesRejection},
    http::{HeaderMap, HeaderName, StatusCode, header},
    response::{IntoResponse, Response},
};
use serde::Deserialize;
use serde_json::{Value, json};
use time::OffsetDateTime;
use utoipa::ToSchema;
use utoipa_axum::{
    router::{OpenApiRouter, UtoipaMethodRouterExt},
    routes,
};

use super::{COMMENCE, OCCUPE, RESERVER, modeles::Demande, reservations};
use crate::{
    base::Identite,
    http::{Acces, Path, Service},
    langues::Langue,
    modeles::{EntreeMenu, ObjetJson},
    probleme::{Motif, Probleme, Refus},
};

const MEDIA: &str = "application/a2ui+json";
const MEDIA_DIVKIT: &str = "application/json";
const FORMAT_PAGE: &Motif = &Motif::new("invalide", 406, "Format de page indisponible");
const FORMAT_CORPS: &Motif = &Motif::new("invalide", 415, "Type de contenu non pris en charge");

#[derive(Deserialize)]
struct Variante {
    surface: String,
    titre: Option<String>,
    client: String,
    depuis: i32,
    droit: bool,
    messages: Vec<Value>,
    format: Option<String>,
    divkit: Option<Value>,
    #[serde(default)]
    traductions: HashMap<String, Traduction>,
}

#[derive(Deserialize)]
struct Traduction {
    messages: Vec<Value>,
    divkit: Option<Value>,
}

async fn publiees() -> HashMap<String, Variante> {
    let fichier = std::env::var("PAGES_PUBLIEES").unwrap_or_else(|_| "pages/publie.json".into());
    tokio::task::spawn_blocking(move || {
        std::fs::read(fichier)
            .ok()
            .and_then(|octets| serde_json::from_slice(&octets).ok())
            .unwrap_or_default()
    })
    .await
    .unwrap_or_default()
}

impl Variante {
    fn geste(&self) -> bool {
        self.surface == "reservation" && self.droit
    }
}

// Seul le premier produit HTTP annonce la version. Les droits se vérifient séparément.
fn version_mobile(agent: &str) -> i32 {
    agent
        .split([' ', '\t'])
        .next()
        .and_then(|produit| produit.split_once('/'))
        // Un nom de produit et un nom d’en-tête suivent la même règle, le « jeton » HTTP.
        .filter(|(nom, _)| HeaderName::from_bytes(nom.as_bytes()).is_ok())
        .filter(|(_, version)| version.bytes().all(|b| b.is_ascii_digit()))
        .and_then(|(_, version)| version.parse().ok())
        .unwrap_or(0)
}

fn variante<'a>(
    pages: &'a HashMap<String, Variante>,
    nom: &str,
    client: &str,
    version: i32,
    droit: bool,
) -> Result<&'a Variante, Refus> {
    let mut locales = pages
        .values()
        .filter(|v| v.surface == nom && v.client == client);
    let permises = locales.clone().filter(|v| !v.droit || droit);
    if permises.clone().next().is_none() {
        return Err(if locales.next().is_none() {
            Refus::Introuvable
        } else {
            Refus::Interdit
        });
    }
    permises
        .filter(|v| v.depuis <= version)
        .max_by_key(|v| (v.depuis, v.droit))
        .ok_or(Refus::Metier(FORMAT_PAGE))
}

pub async fn menu_decrit(
    agent: &str,
    client: &str,
    chemins: &[String],
    actions: &[String],
) -> Vec<EntreeMenu> {
    let version = version_mobile(agent);
    if version == 0 {
        return Vec::new();
    }
    let droit = chemins.iter().any(|c| c == RESERVER.chemin)
        && actions.iter().any(|a| a == RESERVER.action);
    let pages = publiees().await;
    let surfaces: BTreeSet<_> = pages.values().map(|v| v.surface.as_str()).collect();
    surfaces
        .into_iter()
        .filter_map(|nom| variante(&pages, nom, client, version, droit).ok())
        .map(|page| EntreeMenu {
            titre: page.titre.clone().unwrap_or_else(|| page.surface.clone()),
            chemin: format!("/{}", page.surface),
            actions: if page.geste() {
                vec![RESERVER.action.into()]
            } else {
                vec![]
            },
        })
        .collect()
}

fn qualite(entetes: &HeaderMap, attendu: &str, explicite: bool) -> f64 {
    if !explicite && !entetes.contains_key(header::ACCEPT) {
        return 1.0;
    }
    let mut meilleur = (-1, 0.0);
    for choix in entetes
        .get_all(header::ACCEPT)
        .iter()
        .filter_map(|v| v.to_str().ok())
        .flat_map(|v| v.split(','))
    {
        let Ok(media) = choix.trim().parse::<mime::Mime>() else {
            continue;
        };
        let rang = match media.essence_str() {
            "*/*" if !explicite => 0,
            "application/*" if !explicite => 1,
            media if media == attendu => 2,
            _ => continue,
        };
        if media.params().any(|(nom, _)| nom != "q") {
            continue;
        }
        let q = media
            .get_param("q")
            .map_or(Ok(1.0), |v| v.as_str().parse::<f64>());
        if let Ok(q) = q
            && (0.0..=1.0).contains(&q)
            && (rang > meilleur.0 || (rang == meilleur.0 && q < meilleur.1))
        {
            meilleur = (rang, q);
        }
    }
    meilleur.1
}

async fn ouvrir(
    identite: &Identite,
    entetes: &HeaderMap,
    page: &str,
    geste: bool,
    langue: Langue,
) -> Result<(Value, &'static str, bool), Refus> {
    let droit = identite.exiger(RESERVER).is_ok();
    let agent = entetes
        .get(header::USER_AGENT)
        .and_then(|v| v.to_str().ok())
        .unwrap_or("");
    let pages = publiees().await;
    let page = variante(&pages, page, &identite.client, version_mobile(agent), droit)?;
    if geste && !page.geste() {
        return Err(Refus::Interdit);
    }
    let (messages, carte) = if let Some(nom) = langue.autre() {
        let traduction = page
            .traductions
            .get(nom)
            .ok_or(Refus::Metier(FORMAT_PAGE))?;
        (&traduction.messages, &traduction.divkit)
    } else {
        (&page.messages, &page.divkit)
    };
    let a2ui = qualite(entetes, MEDIA, false);
    if page.format.as_deref() == Some("divkit")
        && let Some(carte) = carte
    {
        let divkit = qualite(entetes, MEDIA_DIVKIT, true);
        if divkit > 0.0 && divkit >= a2ui {
            return Ok((carte.clone(), MEDIA_DIVKIT, page.geste()));
        }
    }
    if a2ui == 0.0 {
        return Err(Refus::Metier(FORMAT_PAGE));
    }
    Ok((Value::Array(messages.clone()), MEDIA, page.geste()))
}

pub fn routes() -> OpenApiRouter {
    OpenApiRouter::new()
        .routes(routes!(lire))
        .routes(routes!(agir).layer(DefaultBodyLimit::max(16 * 1024)))
}

#[utoipa::path(get, path = "/pages/{page}", operation_id = "lire-page",
    params(("page" = String, Path)),
    responses(
        (status = 200, description = "Page A2UI ou DivKit",
            content(([Object] = "application/a2ui+json"), (Object = "application/json"))),
        (status = 401, body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String))),
        (status = 403, body = Probleme, content_type = "application/problem+json"),
        (status = 404, body = Probleme, content_type = "application/problem+json"),
        (status = 406, body = Probleme, content_type = "application/problem+json"),
        (status = 500, body = Probleme, content_type = "application/problem+json")
    )
)]
async fn lire(
    Path(page): Path<String>,
    Extension(service): Extension<Service>,
    Extension(acces): Extension<Acces>,
    Extension(langue): Extension<Langue>,
    entetes: HeaderMap,
) -> Result<Response, Refus> {
    let (mut document, representation, donnees) =
        ouvrir(&acces.identite, &entetes, &page, false, langue).await?;
    if donnees {
        let creneaux = reservations::lister(&service.base, acces.identite).await?;
        let valeurs = creneaux.first().map_or_else(
            || json!({"creneau": "", "etat": "Aucun créneau"}),
            |c| json!({"creneau": c.creneau, "etat": c.etat}),
        );
        valeurs_page(&mut document, valeurs, langue);
    }
    Ok(repondre(document, representation))
}

#[derive(Deserialize, ToSchema)]
#[serde(deny_unknown_fields)]
struct GestePage<T> {
    #[serde(rename = "version")]
    _version: VersionPage,
    action: ActionPage<T>,
}

#[derive(Deserialize, ToSchema)]
enum VersionPage {
    #[serde(rename = "v0.9")]
    Neuf,
}

#[derive(Deserialize, ToSchema)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct ActionPage<T> {
    name: String,
    surface_id: String,
    source_component_id: String,
    #[serde(rename = "timestamp", with = "time::serde::rfc3339")]
    _instant: OffsetDateTime,
    context: T,
}

#[derive(ToSchema)]
struct ProblemeGeste {
    #[schema(rename = "type")]
    _type: String,
    #[schema(rename = "title")]
    _title: String,
    #[schema(rename = "status")]
    _status: i32,
    #[schema(rename = "errors")]
    _errors: HashMap<String, Vec<String>>,
}

#[utoipa::path(post, path = "/pages/{page}/actions", operation_id = "agir-page",
    params(("page" = String, Path)),
    request_body(content = GestePage<Demande>, content_type = "application/a2ui+json"),
    responses(
        (status = 200, description = "Page actualisée",
            content(([Object] = "application/a2ui+json"), (Object = "application/json"))),
        (status = 400, body = Probleme, content_type = "application/problem+json"),
        (status = 401, body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String))),
        (status = 403, body = Probleme, content_type = "application/problem+json"),
        (status = 404, body = Probleme, content_type = "application/problem+json"),
        (status = 406, body = Probleme, content_type = "application/problem+json"),
        (status = 413, body = Probleme, content_type = "application/problem+json"),
        (status = 415, body = Probleme, content_type = "application/problem+json"),
        (status = 422, body = ProblemeGeste, content_type = "application/problem+json"),
        (status = 500, body = Probleme, content_type = "application/problem+json")
    )
)]
async fn agir(
    Path(page): Path<String>,
    Extension(service): Extension<Service>,
    Extension(mut acces): Extension<Acces>,
    Extension(langue): Extension<Langue>,
    entetes: HeaderMap,
    octets: Result<Bytes, BytesRejection>,
) -> Result<Response, Refus> {
    let (mut document, representation, _) =
        ouvrir(&acces.identite, &entetes, &page, true, langue).await?;
    acces.exiger(RESERVER)?;
    let media = entetes
        .get(header::CONTENT_TYPE)
        .and_then(|v| v.to_str().ok())
        .and_then(|v| v.parse::<mime::Mime>().ok());
    if media.is_none_or(|v| v.essence_str() != MEDIA) {
        return Err(Refus::Metier(FORMAT_CORPS));
    }
    let octets = octets.map_err(|erreur| {
        if erreur.status() == StatusCode::PAYLOAD_TOO_LARGE {
            Refus::TropGrand
        } else {
            Refus::Illisible
        }
    })?;
    let demande = match demande(&octets, &page) {
        Ok(demande) => demande,
        Err(pointeur) => return Ok(invalider(langue, pointeur, "Valeur non valide.")),
    };
    let confirmation = match reservations::reserver_en_session(&service.base, acces, demande).await
    {
        Err(Refus::Invalide) => return Ok(invalider(langue, "/creneau", "Valeur non valide.")),
        Err(Refus::Introuvable) => {
            return Ok(invalider(langue, "/creneau", "Ce créneau n'existe pas."));
        }
        Err(Refus::Metier(motif)) if motif == OCCUPE => {
            return Ok(invalider(langue, "/creneau", "Ce créneau est déjà pris."));
        }
        Err(Refus::Metier(motif)) if motif == COMMENCE => {
            return Ok(invalider(langue, "/creneau", "Ce créneau a commencé."));
        }
        autre => autre?,
    };
    valeurs_page(
        &mut document,
        json!({"creneau": confirmation.creneau, "etat": confirmation.etat}),
        langue,
    );
    Ok(repondre(document, representation))
}

fn valeurs_page(document: &mut Value, mut valeurs: Value, langue: Langue) {
    if let Some(etat) = valeurs["etat"].as_str() {
        valeurs["etat"] = json!(langue.texte(etat));
    }
    if let Some(variables) = document.get_mut("variables").and_then(Value::as_array_mut) {
        for variable in variables {
            if let Some(valeur) = variable
                .get("name")
                .and_then(Value::as_str)
                .and_then(|nom| valeurs.get(nom))
            {
                variable["value"] = valeur.clone();
            }
        }
        return;
    }
    let Some(messages) = document.as_array_mut() else {
        return;
    };
    if let Some(modele) = messages.iter_mut().find_map(|message| {
        message
            .get_mut("updateDataModel")?
            .get_mut("value")?
            .as_object_mut()
    }) && let Some(valeurs) = valeurs.as_object()
    {
        modele.extend(valeurs.clone());
    }
}

fn demande(octets: &[u8], page: &str) -> Result<Demande, &'static str> {
    let ObjetJson(geste) =
        serde_json::from_slice::<ObjetJson<GestePage<Value>>>(octets).map_err(|_| "/action")?;
    let action = geste.action;
    if action.name != RESERVER.action {
        return Err("/action/name");
    }
    if action.surface_id != page {
        return Err("/action/surfaceId");
    }
    if action.source_component_id != "envoyer" {
        return Err("/action/sourceComponentId");
    }
    if action
        .context
        .as_object()
        .is_some_and(|objet| objet.keys().any(|champ| champ != "creneau"))
    {
        return Err("/action/context");
    }
    let ObjetJson(demande) =
        serde_json::from_value::<ObjetJson<Demande>>(action.context).map_err(|_| "/creneau")?;
    Ok(demande)
}

fn invalider(langue: Langue, pointeur: &str, message: &str) -> Response {
    (
        StatusCode::UNPROCESSABLE_ENTITY,
        [(header::CONTENT_TYPE, "application/problem+json")],
        Json(json!({
            "type": format!("{}:invalide", super::PREFIXE), "title": langue.texte("Demande invalide"), "status": 422,
            "errors": {pointeur: [langue.texte(message)]}
        })),
    ).into_response()
}

fn repondre(document: Value, media: &'static str) -> Response {
    (
        [
            (header::CONTENT_TYPE, media),
            (header::CACHE_CONTROL, "private, no-store"),
            (header::VARY, "Accept, User-Agent"),
        ],
        Json(document),
    )
        .into_response()
}
