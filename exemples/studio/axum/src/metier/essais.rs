use std::time::Duration as Attente;

use sqlx::{PgPool, Postgres, Transaction};
use time::{Duration, OffsetDateTime};
use tokio::{
    task::JoinHandle,
    time::{sleep, timeout},
};

use super::{
    COMMENCE, OCCUPE, RESERVER,
    modeles::{Demande, Reservation},
    preparer,
    reservations::{doit_ecrire, reserver_en_session},
};
use crate::{
    base::{Erreur, creer_session},
    essais::avec_schema,
    http::Acces,
    probleme::Refus,
};

#[test]
fn t02_le_debut_exact_est_deja_atteint() {
    let maintenant = OffsetDateTime::UNIX_EPOCH;
    assert!(matches!(
        doit_ecrire(maintenant, maintenant, None, "nora"),
        Err(Refus::Metier(COMMENCE))
    ));
    assert!(matches!(
        doit_ecrire(maintenant, maintenant, Some("noe"), "nora"),
        Err(Refus::Metier(COMMENCE))
    ));
    assert!(matches!(
        doit_ecrire(maintenant, maintenant, Some("nora"), "nora"),
        Ok(false)
    ));
    assert!(matches!(
        doit_ecrire(
            maintenant + Duration::microseconds(1),
            maintenant,
            None,
            "nora"
        ),
        Ok(true)
    ));
}

#[tokio::test]
async fn concurrence_et_annulation_sur_postgresql() -> Result<(), Erreur> {
    avec_schema(verifier_transactions).await
}

async fn verifier_transactions(base: PgPool) -> Result<(), Erreur> {
    let base = &base;
    preparer(base, None).await?;
    for autre in ["noe", "nora"] {
        let (mut controle, pid) = controle(base).await?;
        sqlx::query("LOCK TABLE reservations IN SHARE MODE")
            .execute(&mut *controle)
            .await?;
        let a = appel(base.clone(), "nora");
        let b = appel(base.clone(), autre);
        let attente = attendre_blocages(base, pid, 2).await;
        controle.commit().await?;
        attente?;
        let resultats = [a.await?, b.await?];
        assert_eq!(
            resultats.iter().filter(|r| r.is_ok()).count(),
            if autre == "nora" { 2 } else { 1 }
        );
        if autre == "noe" {
            assert!(
                resultats
                    .iter()
                    .any(|r| matches!(r, Err(Refus::Metier(OCCUPE))))
            );
        }
        assert_eq!(comptes(base).await?, (1, 1));
        sqlx::query("TRUNCATE reservations, traces")
            .execute(base)
            .await?;
    }

    sqlx::query("ALTER TABLE traces ADD CONSTRAINT essai_trace CHECK (false) NOT VALID")
        .execute(base)
        .await?;
    assert!(matches!(
        appel(base.clone(), "nora").await?,
        Err(Refus::Interne)
    ));
    assert_eq!(comptes(base).await?, (0, 0));
    sqlx::query("ALTER TABLE traces DROP CONSTRAINT essai_trace")
        .execute(base)
        .await?;

    let (mut controle, pid) = controle(base).await?;
    sqlx::query("LOCK TABLE traces IN SHARE MODE")
        .execute(&mut *controle)
        .await?;
    let tache = appel(base.clone(), "nora");
    let attente = attendre_blocages(base, pid, 1).await;
    tache.abort();
    assert!(matches!(tache.await, Err(erreur) if erreur.is_cancelled()));
    controle.commit().await?;
    attente?;

    let (mut lecture, _) = self::controle(base).await?;
    sqlx::query("LOCK TABLE reservations IN SHARE MODE")
        .execute(&mut *lecture)
        .await?;
    assert_eq!(comptes(base).await?, (0, 0));
    lecture.commit().await?;
    assert!(appel(base.clone(), "noe").await?.is_ok());
    assert_eq!(comptes(base).await?, (1, 1));
    Ok(())
}

async fn controle(base: &PgPool) -> Result<(Transaction<'static, Postgres>, i32), sqlx::Error> {
    let mut tx = base.begin().await?;
    let pid = sqlx::query_scalar("SELECT pg_backend_pid()")
        .fetch_one(&mut *tx)
        .await?;
    Ok((tx, pid))
}

async fn attendre_blocages(base: &PgPool, pid: i32, nombre: i64) -> Result<(), Erreur> {
    timeout(Attente::from_secs(4), async {
        loop {
            let bloques: i64 = sqlx::query_scalar(
                "WITH RECURSIVE dependances(pid) AS (
                     SELECT $1::int UNION
                     SELECT a.pid FROM pg_stat_activity a
                     JOIN dependances d ON d.pid = ANY(pg_blocking_pids(a.pid))
                     WHERE a.wait_event_type = 'Lock'
                 ) SELECT count(*) FROM dependances WHERE pid <> $1",
            )
            .bind(pid)
            .fetch_one(base)
            .await?;
            if bloques == nombre {
                return Ok::<_, sqlx::Error>(());
            }
            sleep(Attente::from_millis(20)).await;
        }
    })
    .await??;
    Ok(())
}

async fn comptes(base: &PgPool) -> Result<(i64, i64), sqlx::Error> {
    sqlx::query_as("SELECT (SELECT count(*) FROM reservations), (SELECT count(*) FROM traces)")
        .fetch_one(base)
        .await
}

fn appel(base: PgPool, personne: &'static str) -> JoinHandle<Result<Reservation, Refus>> {
    tokio::spawn(async move {
        let jeton = creer_session(&mut *base.acquire().await?, personne, 60).await?;
        let mut acces = Acces::lire(&base, jeton).await?;
        acces.exiger(RESERVER)?;
        reserver_en_session(
            &base,
            acces,
            Demande {
                creneau: "nord-proche".to_owned(),
            },
        )
        .await
    })
}
