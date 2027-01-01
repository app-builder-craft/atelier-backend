pub mod banc;
pub mod base;
pub mod http;
mod instantane;
mod langues;
mod metier;
pub mod modeles;
mod mots_de_passe;
pub mod probleme;

use std::{
    env,
    io::{self, Write},
    process::ExitCode,
};

use axum::Extension;
use tokio::net::TcpListener;

#[tokio::main]
async fn main() -> ExitCode {
    match executer().await {
        Ok(()) => ExitCode::SUCCESS,
        Err(erreur) => {
            eprintln!("{} — {erreur}", metier::NOM);
            ExitCode::FAILURE
        }
    }
}

async fn executer() -> Result<(), base::Erreur> {
    let arguments: Vec<_> = env::args().skip(1).collect();
    match arguments.as_slice() {
        [commande] if commande == "contrat" => {
            let (_, contrat) = http::routes();
            println!("{}", contrat.to_pretty_json()?);
        }
        [commande, duree] if commande == "servir" => servir(duree.parse()?).await?,
        [commande, options @ ..] if commande == "preparer" && options.len() <= 1 => {
            exiger_banc()?;
            let preparation = metier::preparer(&base::connecter().await?, options.first().map(String::as_str)).await?;
            println!("{preparation}");
        }
        [commande, personne, profil] if commande == "profil" => {
            exiger_banc()?;
            banc::profil(&base::connecter().await?, personne, profil).await?;
        }
        _ => return Err("Commandes : contrat | servir <secondes> | preparer [variante] | profil <identifiant> <profil>".into()),
    }
    Ok(())
}

fn exiger_banc() -> Result<(), base::Erreur> {
    if env::var("SERVICE_BANC").as_deref() != Ok("1") {
        return Err("Cette commande doit être lancée par ./banc.".into());
    }
    Ok(())
}

async fn servir(duree_session: i32) -> Result<(), base::Erreur> {
    if duree_session <= 0 {
        return Err("La durée de session doit être strictement positive.".into());
    }
    langues::charger()?;
    let factice = mots_de_passe::hacher(String::new()).await?;
    let base = base::connecter().await?;
    base::migrer(&base).await?;
    let port: u16 = env::var("SERVICE_PORT")
        .unwrap_or_else(|_| "8220".into())
        .parse()?;
    let hote = env::var("SERVICE_HOTE").unwrap_or_else(|_| "127.0.0.1".into());
    let ecoute = TcpListener::bind((hote.as_str(), port)).await?;
    let adresse = format!("http://{}", ecoute.local_addr()?);
    let signaux = instantane::Signaux::default();
    tokio::spawn(signaux.clone().ecouter());
    let (routeur, _) = http::routes();
    let routeur = routeur
        .layer(Extension(http::Service {
            base,
            duree_session,
            factice,
        }))
        .layer(Extension(signaux));
    println!("{}", banc::annonce(&adresse));
    io::stdout().flush()?;
    axum::serve(ecoute, routeur).await?;
    Ok(())
}

#[cfg(test)]
mod essais;
