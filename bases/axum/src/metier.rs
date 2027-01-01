use serde_json::{Value, json};
use sqlx::PgPool;
use utoipa_axum::router::OpenApiRouter;

use crate::{
    banc::Comptes,
    base::{Erreur, Menu},
    probleme::Motif,
};

pub const TEXTES: &str = r#"{}"#;
pub const NOM: &str = "Service Axum";
pub const DESCRIPTION: &str = "Sessions locales avec PostgreSQL.";
pub const ADRESSE: &str = "http://127.0.0.1:8220";
pub const PREFIXE: &str = "urn:service";
pub const MENU: &[Menu] = &[];
pub const MOTIFS: &[&Motif] = &[];
pub const PREUVES: &[(&str, &str)] = &[];

pub fn routes() -> (OpenApiRouter, OpenApiRouter) {
    (OpenApiRouter::new(), OpenApiRouter::new())
}

pub async fn preparer(base: &PgPool, variante: Option<&str>) -> Result<Value, Erreur> {
    if variante.is_some() {
        return Err("Variante de préparation inconnue.".into());
    }
    let comptes: Comptes = serde_json::from_str(include_str!("../attentes/donnees.json"))?;
    comptes.preparer(base, &[]).await?.commit().await?;
    Ok(json!({}))
}

pub fn menu_decrit(
    _: &str,
    _: &str,
    _: &[String],
    _: &[String],
) -> std::future::Ready<Vec<crate::modeles::EntreeMenu>> {
    std::future::ready(Vec::new())
}
