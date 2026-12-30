mod banc;
mod base;
mod http;
mod modeles;
mod mots_de_passe;
mod probleme;

use std::{
    env,
    io::{self, Write},
    net::Ipv4Addr,
    process::ExitCode,
};

use tokio::net::TcpListener;

#[tokio::main]
async fn main() -> ExitCode {
    match executer().await {
        Ok(()) => ExitCode::SUCCESS,
        Err(erreur) => {
            eprintln!("Studio des lucioles — {erreur}");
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
        [commande] if commande == "preparer" => preparer(false).await?,
        [commande, option] if commande == "preparer" && option == "--proche" => preparer(true).await?,
        [commande, personne, profil] if commande == "profil" => {
            banc::profil(&base::connecter().await?, personne, profil).await?;
        }
        _ => return Err("Commandes : contrat | servir <secondes> | preparer [--proche] | profil <identifiant> <profil>".into()),
    }
    Ok(())
}

async fn preparer(proche: bool) -> Result<(), base::Erreur> {
    let preparation = banc::preparer(&base::connecter().await?, proche).await?;
    println!("{}", serde_json::to_string(&preparation)?);
    Ok(())
}

async fn servir(duree_session: i32) -> Result<(), base::Erreur> {
    if duree_session <= 0 {
        return Err("La durée de session doit être strictement positive.".into());
    }
    let factice = mots_de_passe::hacher(String::new()).await?;
    let base = base::connecter().await?;
    base::migrer(&base).await?;
    let mut ecoute = None;
    for port in 8170..=8179 {
        match TcpListener::bind((Ipv4Addr::LOCALHOST, port)).await {
            Ok(listener) => {
                ecoute = Some(listener);
                break;
            }
            Err(erreur) if erreur.kind() == io::ErrorKind::AddrInUse => {}
            Err(erreur) => return Err(erreur.into()),
        }
    }
    let ecoute = ecoute.ok_or("Aucun port libre entre 8170 et 8179.")?;
    let adresse = format!("http://{}", ecoute.local_addr()?);
    let (routeur, _) = http::routes();
    println!("{}", banc::annonce(&adresse));
    io::stdout().flush()?;
    axum::serve(
        ecoute,
        routeur.with_state(http::Service {
            base,
            duree_session,
            factice,
        }),
    )
    .await?;
    Ok(())
}
