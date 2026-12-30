use std::{fmt, marker::PhantomData};

use axum::{
    Json,
    extract::{FromRequest, Request, rejection::JsonRejection},
    http::{StatusCode, header},
};
use serde::{
    Deserialize, Deserializer, Serialize,
    de::{DeserializeOwned, MapAccess, Visitor, value::MapAccessDeserializer},
};
use time::OffsetDateTime;
use utoipa::ToSchema;

use crate::probleme::Refus;

#[derive(Deserialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Entree {
    #[schema(min_length = 1)]
    pub identifiant: String,
    #[schema(min_length = 1)]
    pub mot_de_passe: String,
}

#[derive(Deserialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Demande {
    #[schema(min_length = 1)]
    pub creneau: String,
}

pub struct ObjetJson<T>(pub T);

impl<'de, T: Deserialize<'de>> Deserialize<'de> for ObjetJson<T> {
    fn deserialize<D: Deserializer<'de>>(deserialiseur: D) -> Result<Self, D::Error> {
        struct Objet<T>(PhantomData<T>);

        impl<'de, T: Deserialize<'de>> Visitor<'de> for Objet<T> {
            type Value = ObjetJson<T>;

            fn expecting(&self, texte: &mut fmt::Formatter<'_>) -> fmt::Result {
                texte.write_str("un objet JSON")
            }

            fn visit_map<M: MapAccess<'de>>(self, objet: M) -> Result<Self::Value, M::Error> {
                T::deserialize(MapAccessDeserializer::new(objet)).map(ObjetJson)
            }
        }

        deserialiseur.deserialize_map(Objet(PhantomData))
    }
}

impl<S: Send + Sync, T: DeserializeOwned> FromRequest<S> for ObjetJson<T> {
    type Rejection = Refus;

    async fn from_request(requete: Request, etat: &S) -> Result<Self, Refus> {
        let entetes = requete.headers();
        if entetes.get_all(header::CONTENT_TYPE).iter().count() > 1
            || entetes
                .get_all(header::CONTENT_ENCODING)
                .iter()
                .any(|valeur| !valeur.as_bytes().eq_ignore_ascii_case(b"identity"))
        {
            return Err(Refus::Illisible);
        }
        Json::<Self>::from_request(requete, etat)
            .await
            .map(|Json(objet)| objet)
            .map_err(|erreur| match erreur {
                JsonRejection::JsonDataError(_) => Refus::Invalide,
                _ if erreur.status() == StatusCode::PAYLOAD_TOO_LARGE => Refus::TropGrand,
                _ => Refus::Illisible,
            })
    }
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Session {
    #[schema(min_length = 1)]
    pub jeton: String,
    pub personne: Personne,
    pub menu: Vec<EntreeMenu>,
    pub chemins: Vec<String>,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Personne {
    #[schema(min_length = 1)]
    pub identifiant: String,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct EntreeMenu {
    pub titre: &'static str,
    pub chemin: &'static str,
    pub actions: Vec<String>,
}

#[derive(Serialize, ToSchema)]
pub enum EtatCreneau {
    #[serde(rename = "libre")]
    Libre,
    #[serde(rename = "réservé")]
    Reserve,
    #[serde(rename = "réservé par moi")]
    Moi,
}

#[derive(Serialize, ToSchema)]
pub enum EtatReservation {
    #[serde(rename = "réservé par moi")]
    Moi,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Creneau {
    #[schema(min_length = 1)]
    pub creneau: String,
    #[serde(with = "time::serde::rfc3339")]
    pub debut: OffsetDateTime,
    pub etat: EtatCreneau,
}

#[derive(Serialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Reservation {
    #[schema(min_length = 1)]
    pub creneau: String,
    pub etat: EtatReservation,
}
