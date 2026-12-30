use argon2::{
    Argon2,
    password_hash::{Error, PasswordHasher, PasswordVerifier},
};
use tokio::{sync::Semaphore, task::spawn_blocking};

use crate::{base::Erreur, probleme::Refus};

// RustCrypto 0.6 : Argon2id v19, 19 Mio, deux passes, une voie (OWASP).
// Borner aussi les calculs qui se poursuivent après une déconnexion HTTP.
static PLACES: Semaphore = Semaphore::const_new(4);

pub async fn hacher(mot: String) -> Result<String, Erreur> {
    let place = PLACES.acquire().await?;
    spawn_blocking(move || {
        let _place = place;
        Ok(Argon2::default().hash_password(mot.as_bytes())?.to_string())
    })
    .await?
}

pub async fn verifier(mot: String, empreinte: String) -> Result<bool, Refus> {
    let place = PLACES.acquire().await.map_err(|_| Refus::Interne)?;
    let resultat = spawn_blocking(move || {
        let _place = place;
        Argon2::default().verify_password(mot.as_bytes(), empreinte.as_str())
    })
    .await;
    match resultat {
        Ok(Ok(())) => Ok(true),
        Ok(Err(Error::PasswordInvalid)) => Ok(false),
        _ => {
            eprintln!("Échec de la vérification Argon2");
            Err(Refus::Interne)
        }
    }
}
