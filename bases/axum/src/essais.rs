use std::{future::Future, time::Duration};

use axum::{
    Extension, Json,
    body::Body,
    http::{Request, StatusCode, header},
    routing::post,
};
use sqlx::{
    AssertSqlSafe, PgPool,
    postgres::{PgConnectOptions, PgPoolOptions},
};
use tokio::time::timeout;
use tower::ServiceExt;
use utoipa_axum::router::OpenApiRouter;

use crate::{
    base::{self, Droit, Erreur},
    http::{self, Service},
    modeles::{Entree, ObjetJson},
};

pub async fn avec_schema<F, Fut>(essai: F) -> Result<(), Erreur>
where
    F: FnOnce(PgPool) -> Fut + Send + 'static,
    Fut: Future<Output = Result<(), Erreur>> + Send + 'static,
{
    let admin = base::connecter().await?;
    let suffixe: String = sqlx::query_scalar("SELECT replace(gen_random_uuid()::text, '-', '')")
        .fetch_one(&admin)
        .await?;
    let schema = format!("essais_{suffixe}");
    sqlx::query(AssertSqlSafe(format!("CREATE SCHEMA {schema}")))
        .execute(&admin)
        .await?;
    let base = PgPoolOptions::new()
        .max_connections(8)
        .acquire_timeout(Duration::from_secs(3))
        .connect_lazy_with(PgConnectOptions::new().options([
            ("search_path", schema.as_str()),
            ("statement_timeout", "8000"),
            ("lock_timeout", "6500"),
        ]));
    let copie = base.clone();
    let resultat = tokio::spawn(async move {
        timeout(Duration::from_secs(25), async {
            base::migrer(&copie).await?;
            essai(copie).await
        })
        .await
    })
    .await;
    base.close().await;
    sqlx::query(AssertSqlSafe(format!("DROP SCHEMA {schema} CASCADE")))
        .execute(&admin)
        .await?;
    resultat??
}

#[tokio::test]
async fn corps_ferme_et_borne() {
    let (routeur, _) = http::routes();
    let base = PgPool::connect_lazy_with(PgConnectOptions::new());
    let routeur = routeur.layer(Extension(Service {
        base,
        duree_session: 60,
        factice: String::new(),
    }));
    for (corps, statut) in [
        (
            r#"{"identifiant":"a","identifiant":"b","mot_de_passe":"c"}"#.into(),
            StatusCode::UNPROCESSABLE_ENTITY,
        ),
        (
            r#"{"identifiant":"a","mot_de_passe":"b","confirmation":"c"}"#.into(),
            StatusCode::UNPROCESSABLE_ENTITY,
        ),
        (r#"["a","b"]"#.into(), StatusCode::UNPROCESSABLE_ENTITY),
        (
            " ".repeat(2 * 1024 * 1024 + 1),
            StatusCode::PAYLOAD_TOO_LARGE,
        ),
    ] {
        let requete = Request::post("/sessions")
            .header(header::CONTENT_TYPE, "application/json")
            .body(Body::from(corps))
            .unwrap();
        let reponse = routeur.clone().oneshot(requete).await.unwrap();
        assert_eq!(reponse.status(), statut);
        assert_eq!(
            reponse.headers()[header::CONTENT_TYPE],
            "application/problem+json"
        );
    }
}

#[tokio::test]
async fn session_puis_droit_avant_le_corps() -> Result<(), Erreur> {
    avec_schema(|base| async move {
        sqlx::query("INSERT INTO clients VALUES ('test')")
            .execute(&base)
            .await?;
        sqlx::query("INSERT INTO profils VALUES ('lecteur', ARRAY['/essai'], ARRAY[]::text[])")
            .execute(&base)
            .await?;
        sqlx::query("INSERT INTO personnes VALUES ('test', 'test', 'lecteur', 'inutilisé')")
            .execute(&base)
            .await?;
        let jeton = base::creer_session(&mut *base.acquire().await?, "test", 60)
            .await
            .unwrap();
        let droit = Droit {
            chemin: "/essai",
            action: "ecrire",
        };
        let action =
            post(|ObjetJson(entree): ObjetJson<Entree>| async { Json(entree.identifiant) });
        let protegees = OpenApiRouter::new()
            .route("/lecture", action.clone())
            .route(
                "/ecriture",
                action.route_layer(axum::middleware::from_fn_with_state(droit, http::autoriser)),
            );
        let (routeur, _) = http::assembler(protegees, OpenApiRouter::new());
        let routeur = routeur.layer(Extension(Service {
            base: base.clone(),
            duree_session: 60,
            factice: String::new(),
        }));
        let reponse = routeur
            .clone()
            .oneshot(Request::get("/lecture").body(Body::empty())?)
            .await?;
        assert_eq!(reponse.status(), StatusCode::METHOD_NOT_ALLOWED);
        assert_eq!(reponse.headers()[header::ALLOW], "POST");
        for (chemin, bearer, statut) in [
            ("/lecture", String::new(), StatusCode::UNAUTHORIZED),
            (
                "/lecture",
                format!("Bearer {jeton}"),
                StatusCode::UNPROCESSABLE_ENTITY,
            ),
            (
                "/ecriture",
                format!("Bearer {jeton}"),
                StatusCode::FORBIDDEN,
            ),
        ] {
            let requete = Request::post(chemin)
                .header(header::AUTHORIZATION, bearer)
                .header(header::CONTENT_TYPE, "application/json")
                .body(Body::from("{}"))?;
            assert_eq!(routeur.clone().oneshot(requete).await?.status(), statut);
        }
        Ok(())
    })
    .await
}
