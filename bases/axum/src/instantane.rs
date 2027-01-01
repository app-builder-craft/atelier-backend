use std::{
    collections::HashMap,
    convert::Infallible,
    fmt::Write as _,
    sync::{Arc, Mutex},
    time::Duration,
};

use axum::{
    Extension, Json,
    body::{Body, Bytes},
    http::{HeaderMap, HeaderValue, Method, StatusCode, header},
    response::{
        IntoResponse, Response,
        sse::{Event, KeepAlive, Sse},
    },
};
use futures_util::{StreamExt, stream};
use sha2::{Digest, Sha256};
use sqlx::postgres::PgListener;
use tokio::{
    sync::mpsc,
    time::{Instant, sleep, sleep_until},
};

use crate::{
    base,
    http::{Acces, Service},
    modeles::Projection,
    probleme::{Probleme, ProblemeSignal, Refus},
};

const CACHE: HeaderValue = HeaderValue::from_static("private, no-store");
const DUREE: Duration = Duration::from_secs(300);
const LIMITE: usize = 4;

#[derive(Clone, Default)]
pub struct Signaux(Arc<Mutex<Ecoute>>);

#[derive(Default)]
struct Ecoute {
    disponible: bool,
    prochain: u64,
    flux: HashMap<String, Vec<(u64, mpsc::Sender<()>)>>,
}

struct Abonnement {
    signaux: Signaux,
    cible: String,
    numero: u64,
    messages: mpsc::Receiver<()>,
}

impl Drop for Abonnement {
    fn drop(&mut self) {
        let mut etat = self.signaux.0.lock().expect("écoute des sessions");
        if let Some(flux) = etat.flux.get_mut(&self.cible) {
            flux.retain(|(numero, _)| *numero != self.numero);
            if flux.is_empty() {
                etat.flux.remove(&self.cible);
            }
        }
    }
}

impl Signaux {
    fn abonner(&self, personne: &str) -> Result<Abonnement, Refus> {
        let cible = empreinte(personne.as_bytes());
        let mut etat = self.0.lock().expect("écoute des sessions");
        if !etat.disponible {
            return Err(Refus::SignalIndisponible);
        }
        let numero = etat.prochain;
        etat.prochain = numero.wrapping_add(1);
        let flux = etat.flux.entry(cible.clone()).or_default();
        if flux.len() >= LIMITE {
            return Err(Refus::TropDeFlux);
        }
        let (emetteur, messages) = mpsc::channel(1);
        flux.push((numero, emetteur));
        Ok(Abonnement {
            signaux: self.clone(),
            cible,
            numero,
            messages,
        })
    }

    fn diffuser(&self, cible: &str) {
        let etat = self.0.lock().expect("écoute des sessions");
        for (personne, flux) in &etat.flux {
            if cible.is_empty() || cible == personne {
                for (_, emetteur) in flux {
                    let _ = emetteur.try_send(());
                }
            }
        }
    }

    pub async fn ecouter(self) {
        loop {
            if let Err(erreur) = self.ecouter_base().await {
                eprintln!("Écoute des sessions interrompue : {erreur}");
            }
            {
                let mut etat = self.0.lock().expect("écoute des sessions");
                etat.disponible = false;
                etat.flux.clear();
            }
            sleep(Duration::from_secs(1)).await;
        }
    }

    async fn ecouter_base(&self) -> Result<(), sqlx::Error> {
        let pool = base::pool(1).await?;
        let mut ecoute = PgListener::connect_with(&pool).await?;
        ecoute.eager_reconnect(false);
        ecoute.listen("atelier_sessions").await?;
        self.0.lock().expect("écoute des sessions").disponible = true;
        while let Some(message) = ecoute.try_recv().await? {
            self.diffuser(message.payload());
        }
        Ok(())
    }
}

#[utoipa::path(get, path = "/sessions", operation_id = "relireSession",
    extensions(("x-session-refresh" = json!({"pollIntervalSeconds": 5, "signalOperationId": "signalSession"}))),
    params(("If-None-Match" = Option<String>, Header)),
    responses(
        (status = 200, description = "Projection courante.", body = Projection, headers(("ETag" = String), ("Cache-Control" = String))),
        (status = 304, description = "Projection inchangée.", headers(("ETag" = String), ("Cache-Control" = String))),
        (status = 401, description = "Identification requise.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json")
    )
)]
pub(crate) async fn relire_session(
    Extension(acces): Extension<Acces>,
    entetes: HeaderMap,
    Extension(langue): Extension<crate::langues::Langue>,
) -> Result<Response, Refus> {
    let mut projection = acces
        .identite
        .projection(
            entetes
                .get(header::USER_AGENT)
                .and_then(|v| v.to_str().ok())
                .unwrap_or(""),
        )
        .await;
    langue.menu(&mut projection.menu);
    let octets = serde_json::to_vec(&projection).map_err(|_| Refus::Interne)?;
    let source = langue
        .autre()
        .map(|nom| [nom.as_bytes(), b"\0", &octets].concat());
    let etag = format!("W/\"{}\"", empreinte(source.as_deref().unwrap_or(&octets)));
    let meme = entetes
        .get_all(header::IF_NONE_MATCH)
        .iter()
        .any(|liste| correspond(liste.as_bytes(), etag.as_bytes()));
    let mut reponse = if meme {
        StatusCode::NOT_MODIFIED.into_response()
    } else {
        Json(projection).into_response()
    };
    reponse
        .headers_mut()
        .insert(header::ETAG, etag.parse().expect("ETag ASCII"));
    reponse.headers_mut().insert(header::CACHE_CONTROL, CACHE);
    Ok(reponse)
}

fn empreinte(octets: &[u8]) -> String {
    let mut texte = String::with_capacity(64);
    for octet in Sha256::digest(octets) {
        write!(texte, "{octet:02x}").expect("écriture dans une chaîne");
    }
    texte
}

fn correspond(mut liste: &[u8], etag: &[u8]) -> bool {
    if liste.trim_ascii() == b"*" {
        return true;
    }
    loop {
        let debut = liste
            .iter()
            .position(|b| !matches!(b, b' ' | b'\t' | b','))
            .unwrap_or(liste.len());
        liste = &liste[debut..];
        let valeur = liste.strip_prefix(b"W/").unwrap_or(liste);
        let Some(valeur) = valeur.strip_prefix(b"\"") else {
            return false;
        };
        let Some(fin) = valeur.iter().position(|b| *b == b'"') else {
            return false;
        };
        liste = valeur[fin + 1..].trim_ascii_start();
        if !liste.is_empty() && !liste.starts_with(b",") {
            return false;
        }
        if etag[3..etag.len() - 1] == valeur[..fin] {
            return true;
        }
    }
}

#[utoipa::path(get, path = "/sessions/signal", operation_id = "signalSession",
    responses(
        (status = 200, description = "Flux relis sans donnée. Battement 15 s, durée maximale 5 min, quatre flux par personne et par instance.", body = String, content_type = "text/event-stream", example = json!("event: relis\ndata:\n\n")),
        (status = 401, description = "Identification requise.", body = Probleme, content_type = "application/problem+json", headers(("WWW-Authenticate" = String))),
        (status = 429, description = "Limite de flux.", body = ProblemeSignal, content_type = "application/problem+json", headers(("Retry-After" = String))),
        (status = 500, description = "Erreur interne.", body = Probleme, content_type = "application/problem+json"),
        (status = 503, description = "Écoute indisponible.", body = ProblemeSignal, content_type = "application/problem+json")
    )
)]
pub(crate) async fn signal_session(
    Extension(service): Extension<Service>,
    Extension(acces): Extension<Acces>,
    Extension(signaux): Extension<Signaux>,
    methode: Method,
) -> Result<Response, Refus> {
    if methode == Method::HEAD {
        return Ok((StatusCode::METHOD_NOT_ALLOWED, [(header::ALLOW, "GET")]).into_response());
    }
    let abonnement = signaux.abonner(&acces.identite.personne)?;
    let identite = base::identifier(&service.base, &acces.jeton).await?;
    if identite.personne != acces.identite.personne || identite.client != acces.identite.client {
        return Err(Refus::Identification);
    }
    if abonnement.messages.is_closed() {
        return Err(Refus::SignalIndisponible);
    }
    let limite = Instant::now() + DUREE;
    let trame = || Ok::<_, Infallible>(Event::default().event("relis"));
    let evenements = stream::unfold(
        (abonnement, true, Some(identite.echeance)),
        move |(mut abonnement, premiere, echeance)| {
            let service = service.clone();
            let acces = acces.clone();
            async move {
                let mut echeance = echeance?;
                if premiere {
                    return Some((trame(), (abonnement, false, Some(echeance))));
                }
                loop {
                    tokio::select! {
                        biased;
                        _ = sleep_until(limite) => return None,
                        _ = sleep_until(echeance) => {
                            match tokio::time::timeout_at(limite, actuelle(&service, &acces)).await {
                                Ok(Some(suivante)) => echeance = suivante,
                                Ok(None) => return Some((trame(), (abonnement, false, None))),
                                Err(_) => return None,
                            }
                        }
                        resultat = abonnement.messages.recv() => {
                            resultat?;
                            let suivante = tokio::time::timeout_at(limite, actuelle(&service, &acces)).await.ok()?;
                            return Some((trame(), (abonnement, false, suivante)));
                        }
                    }
                }
            }
        },
    );
    let (entetes, corps) = (
        [
            (header::CACHE_CONTROL, CACHE),
            (
                header::HeaderName::from_static("x-accel-buffering"),
                HeaderValue::from_static("no"),
            ),
        ],
        Sse::new(evenements).keep_alive(
            KeepAlive::new()
                .interval(Duration::from_secs(15))
                .text("battement"),
        ),
    )
        .into_response()
        .into_parts();
    // Axum 0.8 omet le champ data vide. SSE exige cette ligne pour livrer l’événement.
    let corps = corps.into_data_stream().map(|trame| {
        trame.map(|octets| {
            if octets.as_ref() == b"event: relis\n\n" {
                Bytes::from_static(b"event: relis\ndata:\n\n")
            } else {
                octets
            }
        })
    });
    Ok(Response::from_parts(entetes, Body::from_stream(corps)))
}

async fn actuelle(service: &Service, acces: &Acces) -> Option<Instant> {
    base::identifier(&service.base, &acces.jeton)
        .await
        .ok()
        .filter(|identite| {
            identite.personne == acces.identite.personne && identite.client == acces.identite.client
        })
        .map(|identite| identite.echeance)
}
