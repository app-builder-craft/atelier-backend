use std::{collections::HashMap, sync::OnceLock};

use axum::{
    body::Body,
    extract::Request,
    http::{HeaderMap, HeaderValue, StatusCode, header},
    middleware::Next,
    response::Response,
};
use serde_json::json;

use crate::{base::Erreur, modeles::EntreeMenu, probleme::Motif};

type Textes = HashMap<String, HashMap<String, String>>;
static LANGUES: OnceLock<(Vec<String>, Textes)> = OnceLock::new();

pub fn charger() -> Result<(), Erreur> {
    let langues: Vec<String> = serde_json::from_str(include_str!("../langues.json"))?;
    if langues.first().is_none_or(|nom| nom != "fr")
        || langues.iter().enumerate().any(|(i, nom)| {
            !balise(nom) || *nom != nom.to_ascii_lowercase() || langues[..i].contains(nom)
        })
    {
        return Err("Langues invalides : fr doit être premier et chaque langue unique.".into());
    }
    let mut textes: Textes = serde_json::from_str(include_str!("../textes.json"))?;
    for (source, traduction) in serde_json::from_str::<Textes>(crate::metier::TEXTES)? {
        if textes.insert(source.clone(), traduction).is_some() {
            return Err(format!("Texte déclaré deux fois : {source}").into());
        }
    }
    for source in crate::probleme::titres().chain(crate::metier::MENU.iter().map(|page| page.titre))
    {
        textes.entry(source.into()).or_default();
    }
    for (source, traductions) in &textes {
        for langue in &langues[1..] {
            if traductions
                .get(langue)
                .is_none_or(|texte| texte.trim().is_empty())
            {
                return Err(format!("Traduction manquante ({langue}) : {source}").into());
            }
        }
    }
    LANGUES
        .set((langues, textes))
        .map_err(|_| "Langues déjà chargées".into())
}

fn balise(nom: &str) -> bool {
    nom.as_bytes().first().is_some_and(u8::is_ascii_alphabetic)
        && nom.split('-').all(|partie| {
            !partie.is_empty()
                && partie.len() <= 8
                && partie.bytes().all(|c| c.is_ascii_alphanumeric())
        })
}

#[derive(Clone, Copy, Default)]
pub struct Langue(Option<&'static str>);

impl Langue {
    pub fn autre(self) -> Option<&'static str> {
        self.0.filter(|nom| *nom != "fr")
    }

    pub fn texte(self, source: &str) -> &str {
        self.autre()
            .and_then(|langue| LANGUES.get()?.1.get(source)?.get(langue))
            .map_or(source, String::as_str)
    }

    pub fn menu(self, menu: &mut [EntreeMenu]) {
        if self.autre().is_some() {
            for entree in menu {
                entree.titre = self.texte(&entree.titre).to_owned();
            }
        }
    }
}

fn choisir(entetes: &HeaderMap, langues: &'static [String]) -> Langue {
    let mut choix = None;
    let mut maximum = 0.0;
    for valeur in entetes
        .get_all(header::ACCEPT_LANGUAGE)
        .iter()
        .filter_map(|v| v.to_str().ok())
        .flat_map(|v| v.split(','))
    {
        let (plage, poids) = valeur.split_once(';').unwrap_or((valeur, "q=1"));
        let plage = plage.trim().to_ascii_lowercase();
        let poids = poids.trim().to_ascii_lowercase();
        let Some(poids) = poids.strip_prefix("q=").and_then(|q| q.parse::<f32>().ok()) else {
            continue;
        };
        if !balise(&plage) || !(0.0..=1.0).contains(&poids) || poids <= maximum {
            continue;
        }
        let mut terme = plage.as_str();
        while !terme.is_empty() {
            if let Some(langue) = langues.iter().find(|nom| nom.as_str() == terme) {
                choix = Some(langue.as_str());
                maximum = poids;
                break;
            }
            terme = terme.rsplit_once('-').map_or("", |(parent, _)| parent);
        }
    }
    Langue(choix)
}

#[derive(Clone)]
pub struct MotifLocal(pub &'static Motif, pub &'static str);

pub async fn traiter(mut requete: Request, suite: Next) -> Response {
    let langue = LANGUES
        .get()
        .map(|(langues, _)| choisir(requete.headers(), langues))
        .unwrap_or_default();
    let session = requete.uri().path() == "/sessions";
    requete.extensions_mut().insert(langue);
    let mut reponse = suite.run(requete).await;
    let statut = reponse.status();
    if let Some(nom) = langue.0 {
        if let Some(MotifLocal(motif, titre)) = reponse.extensions_mut().remove::<MotifLocal>()
            && langue.autre().is_some()
        {
            let probleme = json!({"type": motif.uri(), "title": langue.texte(titre), "status": statut.as_u16()});
            *reponse.body_mut() = Body::from(probleme.to_string());
        }
        let entetes = reponse.headers_mut();
        if (session && matches!(statut, StatusCode::OK | StatusCode::NOT_MODIFIED))
            || entetes.get(header::CONTENT_TYPE).is_some_and(|type_media| {
                type_media == "application/problem+json" || type_media == "application/a2ui+json"
            })
            || (entetes.contains_key(header::VARY)
                && entetes
                    .get(header::CONTENT_TYPE)
                    .is_some_and(|type_media| type_media == "application/json"))
        {
            entetes.append(header::VARY, HeaderValue::from_static("Accept-Language"));
            if statut != StatusCode::NOT_MODIFIED {
                entetes.insert(header::CONTENT_LANGUAGE, HeaderValue::from_static(nom));
            }
        }
    }
    reponse
}
