use std::collections::BTreeMap;

use serde::Deserialize;
use serde_json::{Value, json};
use sqlx::{AssertSqlSafe, PgPool, Postgres, Transaction};

use crate::{base::Erreur, metier, mots_de_passe};

#[derive(Deserialize)]
pub struct Comptes {
    pub clients: Vec<String>,
    pub droits: BTreeMap<String, Droits>,
    pub personnes: Vec<Compte>,
}

#[derive(Deserialize)]
pub struct Droits {
    pub chemins: Vec<String>,
    pub actions: Vec<String>,
}

#[derive(Deserialize)]
pub struct Compte {
    pub identifiant: String,
    pub mot_de_passe: String,
    pub client: String,
    pub profil: String,
}

impl Comptes {
    pub async fn preparer(
        mut self,
        base: &PgPool,
        tables: &[&'static str],
    ) -> Result<Transaction<'static, Postgres>, Erreur> {
        for compte in &mut self.personnes {
            compte.mot_de_passe =
                mots_de_passe::hacher(std::mem::take(&mut compte.mot_de_passe)).await?;
        }
        let mut tx = base.begin().await?;
        let tables = [
            "clients",
            "profils",
            "personnes",
            "sessions",
            "echecs_connexion",
        ]
        .into_iter()
        .chain(tables.iter().copied())
        .collect::<Vec<_>>();
        // Les noms viennent du code, jamais d'une requête ni des données d'essai.
        sqlx::query(AssertSqlSafe(format!(
            "TRUNCATE {} RESTART IDENTITY",
            tables.join(", ")
        )))
        .execute(&mut *tx)
        .await?;
        for client in self.clients {
            sqlx::query("INSERT INTO clients VALUES ($1)")
                .bind(client)
                .execute(&mut *tx)
                .await?;
        }
        for (nom, droits) in self.droits {
            sqlx::query("INSERT INTO profils VALUES ($1, $2, $3)")
                .bind(nom)
                .bind(droits.chemins)
                .bind(droits.actions)
                .execute(&mut *tx)
                .await?;
        }
        for compte in self.personnes {
            sqlx::query(
                "INSERT INTO personnes (identifiant, client, profil, mot_de_passe) VALUES ($1, $2, $3, $4)",
            ).bind(compte.identifiant).bind(compte.client).bind(compte.profil)
                .bind(compte.mot_de_passe).execute(&mut *tx).await?;
        }
        Ok(tx)
    }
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
    let tables: BTreeMap<_, _> = metier::PREUVES
        .iter()
        .map(|&(table, _)| (table, table))
        .collect();
    let lectures: BTreeMap<_, _> = metier::PREUVES.iter().copied().collect();
    json!({"adresses": [adresse, adresse], "tables": tables, "lectures": lectures})
}
