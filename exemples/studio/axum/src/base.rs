use std::{path::Path, time::Duration};

use sqlx::{
    PgPool,
    migrate::Migrator,
    postgres::{PgConnectOptions, PgPoolOptions},
};
use time::OffsetDateTime;

use crate::{
    modeles::{
        Creneau, Demande, Entree, EntreeMenu, EtatCreneau, EtatReservation, Personne, Reservation,
        Session,
    },
    probleme::Refus,
};

pub type Erreur = Box<dyn std::error::Error + Send + Sync>;

pub async fn connecter() -> Result<PgPool, sqlx::Error> {
    PgPoolOptions::new()
        .max_connections(12)
        .acquire_timeout(Duration::from_secs(4))
        .connect_with(
            PgConnectOptions::new()
                .application_name("studio-lucioles")
                .options([("statement_timeout", "10000"), ("lock_timeout", "8000")]),
        )
        .await
}

pub async fn migrer(base: &PgPool) -> Result<(), Erreur> {
    Migrator::new(Path::new(concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/migrations"
    )))
    .await?
    .run(base)
    .await?;
    Ok(())
}

pub struct Identite {
    pub personne: String,
    pub client: String,
    pub peut_reserver: bool,
}

// La session, la personne et son droit du moment. L'échéance se lit après le verrou éventuel.
macro_rules! acces {
    ($verrou:literal) => {
        concat!(
            "WITH acces AS MATERIALIZED (
                 SELECT p.identifiant, p.client, s.expiration,
                        '/studio' = ANY(d.chemins) AND 'reserver' = ANY(d.actions) AS autorise
                 FROM sessions s JOIN personnes p ON p.identifiant = s.personne
                 JOIN profils d ON d.nom = p.profil
                 WHERE s.empreinte = sha256(convert_to($1, 'UTF8')) ",
            $verrou,
            ")
             SELECT identifiant, client, autorise FROM acces WHERE expiration > clock_timestamp()"
        )
    };
}

pub async fn identifier(base: &PgPool, jeton: &str) -> Result<Identite, Refus> {
    lire_identite(base, acces!(""), jeton).await
}

// Seulement avant d'écrire : un droit ne peut plus changer jusqu'à la fin de la transaction.
async fn identifier_sous_verrou(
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
    let (personne, client, peut_reserver) = sqlx::query_as(requete)
        .bind(jeton)
        .fetch_optional(base)
        .await?
        .ok_or(Refus::Identification)?;
    Ok(Identite {
        personne,
        client,
        peut_reserver,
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

async fn creer_session(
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
) -> Result<Session, Refus> {
    let identifiant = entree.identifiant.as_bytes();
    verifier_limite(base, identifiant).await?;
    // PostgreSQL interdit NUL dans text. La limite porte sur tous les octets.
    let nom = (!entree.identifiant.contains('\0')).then_some(entree.identifiant.as_str());
    let empreinte: Option<String> =
        sqlx::query_scalar("SELECT mot_de_passe FROM personnes WHERE identifiant = $1")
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
    let droits: Option<(Vec<String>, Vec<String>)> = sqlx::query_as(
        "SELECT d.chemins, d.actions FROM personnes p JOIN profils d ON d.nom = p.profil
         WHERE p.identifiant = $1 AND p.mot_de_passe = $2 FOR SHARE OF p, d",
    )
    .bind(nom)
    .bind(empreinte)
    .fetch_optional(&mut *tx)
    .await?;
    let Some((chemins, actions)) = droits.filter(|_| valide) else {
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

    let menu = if chemins.iter().any(|chemin| chemin == "/studio") {
        vec![EntreeMenu {
            titre: "Studio",
            chemin: "/studio",
            actions,
        }]
    } else {
        Vec::new()
    };
    Ok(Session {
        jeton,
        personne: Personne {
            identifiant: entree.identifiant,
        },
        menu,
        chemins,
    })
}

pub async fn lister(base: &PgPool, identite: Identite) -> Result<Vec<Creneau>, Refus> {
    let lignes: Vec<(String, OffsetDateTime, Option<String>)> = sqlx::query_as(
        "SELECT c.creneau, c.debut, r.personne
         FROM creneaux c LEFT JOIN reservations r USING (client, creneau)
         WHERE c.client = $1 AND c.debut > statement_timestamp()
         ORDER BY c.debut, c.creneau",
    )
    .bind(&identite.client)
    .fetch_all(base)
    .await?;
    Ok(lignes
        .into_iter()
        .map(|(creneau, debut, titulaire)| Creneau {
            creneau,
            debut: debut.to_offset(time::UtcOffset::UTC),
            etat: match titulaire {
                None => EtatCreneau::Libre,
                Some(personne) if personne == identite.personne => EtatCreneau::Moi,
                Some(_) => EtatCreneau::Reserve,
            },
        })
        .collect())
}

fn doit_ecrire(
    debut: OffsetDateTime,
    maintenant: OffsetDateTime,
    titulaire: Option<&str>,
    personne: &str,
) -> Result<bool, Refus> {
    if titulaire == Some(personne) {
        return Ok(false);
    }
    if debut <= maintenant {
        return Err(Refus::Commence);
    }
    if titulaire.is_some() {
        return Err(Refus::Occupe);
    }
    Ok(true)
}

pub async fn reserver_en_session(
    base: &PgPool,
    jeton: &str,
    identite: Identite,
    demande: Demande,
) -> Result<Reservation, Refus> {
    if demande.creneau.is_empty() {
        return Err(Refus::Invalide);
    }
    if demande.creneau.contains('\0') {
        return Err(Refus::Introuvable);
    }
    let mut tx = base.begin().await?;
    let debut = sqlx::query_scalar::<_, OffsetDateTime>(
        "SELECT debut FROM creneaux WHERE client = $1 AND creneau = $2 FOR UPDATE",
    )
    .bind(&identite.client)
    .bind(&demande.creneau)
    .fetch_optional(&mut *tx)
    .await?
    .ok_or(Refus::Introuvable)?;

    // Prendre aussi le verrou d'écriture de la table avant de lire l'heure.
    sqlx::query("LOCK TABLE reservations IN ROW EXCLUSIVE MODE")
        .execute(&mut *tx)
        .await?;
    // Le corps et les verrous peuvent avoir pris du temps. Garder la session
    // et le droit sous verrou partagé jusqu’à la fin, y compris en reprise.
    let actuelle = identifier_sous_verrou(&mut tx, jeton).await?;
    if actuelle.personne != identite.personne || actuelle.client != identite.client {
        return Err(Refus::Identification);
    }
    if !actuelle.peut_reserver {
        return Err(Refus::Interdit);
    }
    let (maintenant, titulaire): (OffsetDateTime, Option<String>) = sqlx::query_as(
        "SELECT clock_timestamp(),
                (SELECT personne FROM reservations WHERE client = $1 AND creneau = $2)",
    )
    .bind(&identite.client)
    .bind(&demande.creneau)
    .fetch_one(&mut *tx)
    .await?;
    if doit_ecrire(debut, maintenant, titulaire.as_deref(), &identite.personne)? {
        let id: i64 = sqlx::query_scalar(
            "INSERT INTO reservations (client, creneau, personne, date)
             VALUES ($1, $2, $3, $4) RETURNING id",
        )
        .bind(&identite.client)
        .bind(&demande.creneau)
        .bind(&identite.personne)
        .bind(maintenant)
        .fetch_one(&mut *tx)
        .await?;
        sqlx::query_scalar::<_, i64>(
            "INSERT INTO traces (reservation, client, creneau, personne, date)
             SELECT id, client, creneau, personne, date FROM reservations WHERE id = $1 RETURNING id",
        )
        .bind(id)
        .fetch_one(&mut *tx)
        .await?;
    }
    tx.commit().await?;
    Ok(Reservation {
        creneau: demande.creneau,
        etat: EtatReservation::Moi,
    })
}

// Les essais internes partent d’une identité. Ouvrir une vraie session
// pour leur faire emprunter le même chemin que les appels HTTP.
#[cfg(test)]
async fn reserver(
    base: &PgPool,
    identite: Identite,
    demande: Demande,
) -> Result<Reservation, Refus> {
    let jeton = creer_session(&mut *base.acquire().await?, &identite.personne, 60).await?;
    reserver_en_session(base, &jeton, identite, demande).await
}

#[cfg(test)]
mod essais;
