use std::collections::BTreeMap;

use serde::Deserialize;
use serde_json::{Value, json};
use sqlx::PgPool;
use time::{Duration, OffsetDateTime, format_description::well_known::Rfc3339};

use crate::{
    banc::Comptes,
    base::{Erreur, Identite},
    http::Acces,
    probleme::Refus,
};

use super::{
    COMMENCE, OCCUPE,
    modeles::{Creneau, Demande, EtatCreneau, EtatReservation, Reservation},
};

pub async fn lister(base: &PgPool, identite: Identite) -> Result<Vec<Creneau>, Refus> {
    let lignes: Vec<(String, OffsetDateTime, Option<String>)> = sqlx::query_as(
        "SELECT c.creneau, c.debut, r.personne
         FROM creneaux c LEFT JOIN reservations r USING (client, creneau)
         WHERE c.client = $1 AND c.debut > statement_timestamp()
         ORDER BY c.debut, c.creneau",
    )
    .bind(&identite.client)
    .fetch_all(base)
    .await?;
    Ok(lignes
        .into_iter()
        .map(|(creneau, debut, titulaire)| Creneau {
            creneau,
            debut: debut.to_offset(time::UtcOffset::UTC),
            etat: match titulaire {
                None => EtatCreneau::Libre,
                Some(personne) if personne == identite.personne => EtatCreneau::Moi,
                Some(_) => EtatCreneau::Reserve,
            },
        })
        .collect())
}

pub(super) fn doit_ecrire(
    debut: OffsetDateTime,
    maintenant: OffsetDateTime,
    titulaire: Option<&str>,
    personne: &str,
) -> Result<bool, Refus> {
    if titulaire == Some(personne) {
        return Ok(false);
    }
    if debut <= maintenant {
        return Err(Refus::Metier(COMMENCE));
    }
    if titulaire.is_some() {
        return Err(Refus::Metier(OCCUPE));
    }
    Ok(true)
}

pub async fn reserver_en_session(
    base: &PgPool,
    acces: Acces,
    demande: Demande,
) -> Result<Reservation, Refus> {
    if demande.creneau.is_empty() {
        return Err(Refus::Invalide);
    }
    if demande.creneau.contains('\0') {
        return Err(Refus::Introuvable);
    }
    let identite = &acces.identite;
    let mut tx = base.begin().await?;
    let debut = sqlx::query_scalar::<_, OffsetDateTime>(
        "SELECT debut FROM creneaux WHERE client = $1 AND creneau = $2 FOR UPDATE",
    )
    .bind(&identite.client)
    .bind(&demande.creneau)
    .fetch_optional(&mut *tx)
    .await?
    .ok_or(Refus::Introuvable)?;

    // Prendre aussi le verrou d'écriture de la table avant de lire l'heure.
    sqlx::query("LOCK TABLE reservations IN ROW EXCLUSIVE MODE")
        .execute(&mut *tx)
        .await?;
    // Le corps et les verrous peuvent avoir pris du temps. Garder la session
    // et le droit sous verrou partagé jusqu’à la fin, y compris en reprise.
    acces.relire(&mut tx).await?;
    let (maintenant, titulaire): (OffsetDateTime, Option<String>) = sqlx::query_as(
        "SELECT clock_timestamp(),
                (SELECT personne FROM reservations WHERE client = $1 AND creneau = $2)",
    )
    .bind(&identite.client)
    .bind(&demande.creneau)
    .fetch_one(&mut *tx)
    .await?;
    if doit_ecrire(debut, maintenant, titulaire.as_deref(), &identite.personne)? {
        let id: i64 = sqlx::query_scalar(
            "INSERT INTO reservations (client, creneau, personne, date)
             VALUES ($1, $2, $3, $4) RETURNING id",
        )
        .bind(&identite.client)
        .bind(&demande.creneau)
        .bind(&identite.personne)
        .bind(maintenant)
        .fetch_one(&mut *tx)
        .await?;
        sqlx::query_scalar::<_, i64>(
            "INSERT INTO traces (reservation, client, creneau, personne, date)
             SELECT id, client, creneau, personne, date FROM reservations WHERE id = $1 RETURNING id",
        )
        .bind(id)
        .fetch_one(&mut *tx)
        .await?;
    }
    tx.commit().await?;
    Ok(Reservation {
        creneau: demande.creneau,
        etat: EtatReservation::Moi,
    })
}

#[derive(Deserialize)]
struct Donnees {
    #[serde(flatten)]
    comptes: Comptes,
    creneaux: Vec<Decalage>,
    #[serde(rename = "debutProcheMinutes")]
    debut_proche_minutes: f64,
}

#[derive(Deserialize)]
struct Decalage {
    creneau: String,
    client: String,
    debut: f64,
}

pub(super) async fn preparer(
    base: &PgPool,
    tables: &[&'static str],
    variante: Option<&str>,
) -> Result<Value, Erreur> {
    let proche = match variante {
        None => false,
        Some("--proche") => true,
        _ => return Err("Variante de préparation inconnue.".into()),
    };
    let donnees: Donnees = serde_json::from_slice(&std::fs::read(concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../donnees.json"
    ))?)?;
    let mut tx = donnees.comptes.preparer(base, tables).await?;
    let instant: OffsetDateTime = sqlx::query_scalar("SELECT clock_timestamp()")
        .fetch_one(&mut *tx)
        .await?;
    let mut debuts = BTreeMap::new();
    for decalage in donnees.creneaux {
        let minutes = if proche && matches!(decalage.creneau.as_str(), "nord-proche" | "sud-proche")
        {
            donnees.debut_proche_minutes
        } else {
            decalage.debut
        };
        let debut =
            (instant + Duration::seconds_f64(minutes * 60.0)).to_offset(time::UtcOffset::UTC);
        let date = debut.format(&Rfc3339)?;
        sqlx::query("INSERT INTO creneaux (client, creneau, debut) VALUES ($1, $2, $3)")
            .bind(decalage.client)
            .bind(&decalage.creneau)
            .bind(debut)
            .execute(&mut *tx)
            .await?;
        if let Some(autre) = debuts.insert(decalage.creneau, date.clone())
            && autre != date
        {
            return Err(
                "Deux débuts distincts partagent la même référence dans les données.".into(),
            );
        }
    }
    tx.commit().await?;
    Ok(json!({"instant": instant.to_utc().format(&Rfc3339)?, "debuts": debuts}))
}
