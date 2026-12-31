use std::{fmt, marker::PhantomData};

use axum::{
    Json,
    body::Bytes,
    extract::{FromRequest, Request, rejection::JsonRejection},
    http::{StatusCode, header},
};
use serde::{
    Deserialize, Deserializer, Serialize,
    de::{DeserializeOwned, MapAccess, Visitor, value::MapAccessDeserializer},
};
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
        let media = entetes
            .get(header::CONTENT_TYPE)
            .and_then(|valeur| valeur.to_str().ok())
            .and_then(|valeur| valeur.parse::<mime::Mime>().ok())
            .filter(|media| media.type_() == mime::APPLICATION)
            .ok_or(Refus::Illisible)?;
        if media.subtype() != mime::JSON && media.suffix() != Some(mime::JSON) {
            return Err(Refus::Illisible);
        }
        let corps = Bytes::from_request(requete, etat).await.map_err(|erreur| {
            if erreur.status() == StatusCode::PAYLOAD_TOO_LARGE {
                Refus::TropGrand
            } else {
                Refus::Illisible
            }
        })?;
        if corps.contains(&0) || contient_nul_echappe(&corps) {
            return Err(Refus::Invalide);
        }
        Json::<Self>::from_bytes(&corps)
            .map(|Json(objet)| objet)
            .map_err(|erreur| match erreur {
                JsonRejection::JsonDataError(_) => Refus::Invalide,
                _ => Refus::Illisible,
            })
    }
}

// Sauter le caractère suivant chaque antislash conserve les antislashs échappés.
fn contient_nul_echappe(corps: &[u8]) -> bool {
    let mut octets = corps.iter();
    while let Some(octet) = octets.next() {
        match octet {
            b'\\' if octets.as_slice().starts_with(b"u0000") => return true,
            b'\\' => {
                octets.next();
            }
            _ => {}
        }
    }
    false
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
pub struct Projection {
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
