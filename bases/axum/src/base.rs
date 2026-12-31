use std::time::Duration;

use sqlx::{
    PgPool,
    postgres::{PgConnectOptions, PgPoolOptions},
};
use time::OffsetDateTime;

use crate::{
    metier,
    modeles::{Entree, EntreeMenu, Personne, Projection, Session},
    probleme::Refus,
};

pub type Erreur = Box<dyn std::error::Error + Send + Sync>;

pub async fn connecter() -> Result<PgPool, sqlx::Error> {
    pool(12).await
}

pub async fn pool(maximum: u32) -> Result<PgPool, sqlx::Error> {
    PgPoolOptions::new()
        .max_connections(maximum)
        .acquire_timeout(Duration::from_secs(4))
        .connect_with(
            PgConnectOptions::new()
                .application_name(env!("CARGO_PKG_NAME"))
                .options([("statement_timeout", "10000"), ("lock_timeout", "8000")]),
        )
        .await
}

pub async fn migrer(base: &PgPool) -> Result<(), Erreur> {
    sqlx::migrate!().run(base).await?;
    Ok(())
}

#[derive(Clone)]
pub struct Identite {
    pub personne: String,
    pub client: String,
    droits: (Vec<String>, Vec<String>),
    pub echeance: tokio::time::Instant,
}

#[derive(Clone, Copy)]
pub struct Droit {
    pub chemin: &'static str,
    pub action: &'static str,
}

pub struct Menu {
    pub titre: &'static str,
    pub chemin: &'static str,
    pub actions: &'static [&'static str],
}

impl Identite {
    pub fn exiger(&self, droit: Droit) -> Result<(), Refus> {
        if self.droits.0.iter().any(|chemin| chemin == droit.chemin)
            && self.droits.1.iter().any(|action| action == droit.action)
        {
            Ok(())
        } else {
            Err(Refus::Interdit)
        }
    }
}

// La session, la personne et son droit du moment. L'échéance se lit après le verrou éventuel.
macro_rules! acces {
    ($verrou:literal) => {
        concat!(
            "WITH acces AS MATERIALIZED (
                 SELECT p.identifiant, p.client, s.expiration,
                        d.chemins, d.actions
                 FROM sessions s JOIN personnes p ON p.identifiant = s.personne
                 JOIN profils d ON d.nom = p.profil
                 WHERE s.empreinte = sha256(convert_to($1, 'UTF8')) AND p.active ",
            $verrou,
            ")
             SELECT identifiant, client, chemins, actions,
                least(extract(epoch FROM expiration - clock_timestamp())::float8, 300)
             FROM acces WHERE expiration > clock_timestamp()"
        )
    };
}

pub async fn identifier(base: &PgPool, jeton: &str) -> Result<Identite, Refus> {
    lire_identite(base, acces!(""), jeton).await
}

// Seulement avant d'écrire : un droit ne peut plus changer jusqu'à la fin de la transaction.
pub async fn identifier_sous_verrou(
    connexion: &mut sqlx::PgConnection,
    jeton: &str,
) -> Result<Identite, Refus> {
    lire_identite(connexion, acces!("FOR SHARE OF s, p, d"), jeton).await
}

async fn lire_identite<'a>(
    base: impl sqlx::PgExecutor<'a>,
    requete: &'static str,
    jeton: &str,
) -> Result<Identite, Refus> {
    let debut = tokio::time::Instant::now();
    let (personne, client, chemins, actions, secondes): (_, _, _, _, f64) = sqlx::query_as(requete)
        .bind(jeton)
        .fetch_optional(base)
        .await?
        .ok_or(Refus::Identification)?;
    Ok(Identite {
        personne,
        client,
        droits: (chemins, actions),
        echeance: debut + Duration::from_secs_f64(secondes.max(0.0)),
    })
}

pub async fn fermer(base: &PgPool, jeton: &str) -> Result<(), Refus> {
    let resultat = sqlx::query(
        "DELETE FROM sessions
         WHERE empreinte = sha256(convert_to($1, 'UTF8')) AND expiration > clock_timestamp()",
    )
    .bind(jeton)
    .execute(base)
    .await?;
    if resultat.rows_affected() == 0 {
        return Err(Refus::Identification);
    }
    Ok(())
}

async fn verifier_limite<'a>(
    base: impl sqlx::PgExecutor<'a>,
    identifiant: &[u8],
) -> Result<(), Refus> {
    let delai: Option<i32> = sqlx::query_scalar(
        "SELECT ceil(extract(epoch FROM min(instant) + interval '1 minute' - statement_timestamp()))::int
         FROM echecs_connexion
         WHERE identifiant = sha256($1) AND instant > statement_timestamp() - interval '1 minute'
         HAVING count(*) >= 5",
    )
    .bind(identifiant)
    .fetch_optional(base)
    .await?;
    if let Some(secondes) = delai {
        return Err(Refus::TropDeTentatives(secondes.max(1) as u64));
    }
    Ok(())
}

pub async fn creer_session(
    connexion: &mut sqlx::PgConnection,
    personne: &str,
    duree: i32,
) -> Result<String, Refus> {
    let jeton: String = sqlx::query_scalar(
        "WITH nouveau AS MATERIALIZED (SELECT encode(public.gen_random_bytes(32), 'hex') AS jeton)
         INSERT INTO sessions (empreinte, personne, expiration)
         SELECT sha256(convert_to(jeton, 'UTF8')), $1,
                clock_timestamp() + make_interval(secs => $2::int)
         FROM nouveau RETURNING (SELECT jeton FROM nouveau)",
    )
    .bind(personne)
    .bind(duree)
    .fetch_one(connexion)
    .await?;
    Ok(jeton)
}

pub async fn ouvrir(
    base: &PgPool,
    entree: Entree,
    duree: i32,
    factice: String,
    agent: &str,
) -> Result<Session, Refus> {
    let identifiant = entree.identifiant.as_bytes();
    verifier_limite(base, identifiant).await?;
    let nom = &entree.identifiant;
    let empreinte: Option<String> =
        sqlx::query_scalar("SELECT mot_de_passe FROM personnes WHERE identifiant = $1 AND active")
            .bind(nom)
            .fetch_optional(base)
            .await?;

    // Le pool a repris la connexion. Même vérification pour un nom inconnu.
    let valide =
        crate::mots_de_passe::verifier(entree.mot_de_passe, empreinte.clone().unwrap_or(factice))
            .await?;

    let mut tx = base.begin().await?;
    sqlx::query("SELECT pg_advisory_xact_lock(hashtextextended(encode(sha256($1), 'hex'), 0))")
        .bind(identifiant)
        .execute(&mut *tx)
        .await?;
    verifier_limite(&mut *tx, identifiant).await?;
    sqlx::query(
        "DELETE FROM echecs_connexion
         WHERE identifiant = sha256($1) AND instant <= statement_timestamp() - interval '1 minute'",
    )
    .bind(identifiant)
    .execute(&mut *tx)
    .await?;

    // Refuser aussi une empreinte remplacée pendant le calcul.
    let droits: Option<(String, Vec<String>, Vec<String>)> = sqlx::query_as(
        "SELECT p.client, d.chemins, d.actions FROM personnes p JOIN profils d ON d.nom = p.profil
         WHERE p.identifiant = $1 AND p.mot_de_passe = $2 AND p.active FOR SHARE OF p, d",
    )
    .bind(nom)
    .bind(empreinte)
    .fetch_optional(&mut *tx)
    .await?;
    let Some((client, chemins, actions)) = droits.filter(|_| valide) else {
        sqlx::query_scalar::<_, OffsetDateTime>(
            "INSERT INTO echecs_connexion VALUES (sha256($1), clock_timestamp()) RETURNING instant",
        )
        .bind(identifiant)
        .fetch_one(&mut *tx)
        .await?;
        tx.commit().await?;
        return Err(Refus::Identification);
    };

    let jeton = creer_session(&mut tx, &entree.identifiant, duree).await?;
    tx.commit().await?;

    let Projection {
        personne,
        menu,
        chemins,
    } = projection(entree.identifiant, chemins, actions, &client, agent).await;
    Ok(Session {
        jeton,
        personne,
        menu,
        chemins,
    })
}

impl Identite {
    pub async fn projection(self, agent: &str) -> Projection {
        let (chemins, actions) = self.droits;
        projection(self.personne, chemins, actions, &self.client, agent).await
    }
}

async fn projection(
    personne: String,
    chemins: Vec<String>,
    actions: Vec<String>,
    client: &str,
    agent: &str,
) -> Projection {
    let decrites = metier::menu_decrit(agent, client, &chemins, &actions).await;
    let menu: Vec<_> = metier::MENU
        .iter()
        .filter(|entree| chemins.iter().any(|chemin| chemin == entree.chemin))
        .map(|entree| EntreeMenu {
            titre: entree.titre.into(),
            chemin: entree.chemin.into(),
            actions: entree
                .actions
                .iter()
                .filter_map(|action| actions.iter().find(|accordee| accordee == action).cloned())
                .collect(),
        })
        .chain(decrites)
        .collect();
    let chemins = menu.iter().map(|entree| entree.chemin.clone()).collect();
    Projection {
        personne: Personne {
            identifiant: personne,
        },
        menu,
        chemins,
    }
}
