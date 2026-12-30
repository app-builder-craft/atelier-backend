use std::{collections::BTreeMap, fs};

use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use sqlx::PgPool;
use time::{Duration, OffsetDateTime, format_description::well_known::Rfc3339};

use crate::base::Erreur;

#[derive(Deserialize)]
struct Donnees {
    clients: Vec<String>,
    droits: BTreeMap<String, Droits>,
    personnes: Vec<Compte>,
    creneaux: Vec<Decalage>,
    #[serde(rename = "debutProcheMinutes")]
    debut_proche_minutes: f64,
}

#[derive(Deserialize)]
struct Droits {
    chemins: Vec<String>,
    actions: Vec<String>,
}

#[derive(Deserialize)]
struct Compte {
    identifiant: String,
    mot_de_passe: String,
    client: String,
    profil: String,
}

#[derive(Deserialize)]
struct Decalage {
    creneau: String,
    client: String,
    debut: f64,
}

#[derive(Serialize)]
pub struct Preparation {
    pub instant: String,
    pub debuts: BTreeMap<String, String>,
}

pub async fn preparer(base: &PgPool, proche: bool) -> Result<Preparation, Erreur> {
    let mut donnees: Donnees = serde_json::from_slice(&fs::read(concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../donnees.json"
    ))?)?;
    for compte in &mut donnees.personnes {
        let mot = std::mem::take(&mut compte.mot_de_passe);
        compte.mot_de_passe = crate::mots_de_passe::hacher(mot).await?;
    }
    let mut tx = base.begin().await?;
    sqlx::query(
        "TRUNCATE clients, profils, personnes, creneaux, sessions, echecs_connexion,
                  reservations, traces RESTART IDENTITY",
    )
    .execute(&mut *tx)
    .await?;
    for client in donnees.clients {
        sqlx::query("INSERT INTO clients VALUES ($1)")
            .bind(client)
            .execute(&mut *tx)
            .await?;
    }
    for (nom, droits) in donnees.droits {
        sqlx::query("INSERT INTO profils VALUES ($1, $2, $3)")
            .bind(nom)
            .bind(droits.chemins)
            .bind(droits.actions)
            .execute(&mut *tx)
            .await?;
    }
    for compte in donnees.personnes {
        sqlx::query(
            "INSERT INTO personnes (identifiant, client, profil, mot_de_passe)
             VALUES ($1, $2, $3, $4)",
        )
        .bind(compte.identifiant)
        .bind(compte.client)
        .bind(compte.profil)
        .bind(compte.mot_de_passe)
        .execute(&mut *tx)
        .await?;
    }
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
    Ok(Preparation {
        instant: instant.to_utc().format(&Rfc3339)?,
        debuts,
    })
}

pub async fn profil(base: &PgPool, identifiant: &str, profil: &str) -> Result<(), Erreur> {
    let resultat = sqlx::query("UPDATE personnes SET profil = $2 WHERE identifiant = $1")
        .bind(identifiant)
        .bind(profil)
        .execute(base)
        .await?;
    if resultat.rows_affected() != 1 {
        return Err("La personne à modifier est inconnue.".into());
    }
    Ok(())
}

pub fn annonce(adresse: &str) -> Value {
    json!({
        "adresses": [adresse, adresse],
        "tables": {"reservations": "reservations", "traces": "traces"},
        "lectures": {
            "reservations": "SELECT id, client, creneau, personne, date FROM reservations ORDER BY id",
            "traces": "SELECT id, client, creneau, personne, date, reservation FROM traces ORDER BY id"
        }
    })
}
