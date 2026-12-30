use serde::{Deserialize, Serialize};
use time::OffsetDateTime;
use utoipa::ToSchema;

#[derive(Deserialize, ToSchema)]
#[serde(deny_unknown_fields)]
pub struct Demande {
    #[schema(min_length = 1)]
    pub creneau: String,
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
