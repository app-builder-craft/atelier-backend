use std::process::Command;

#[test]
fn commandes_du_banc_refusees_avant_connexion() {
    for args in [&["preparer"][..], &["profil", "lecteur", "lecteur"]] {
        for valeur in [None, Some("0")] {
            let mut commande = Command::new(env!("CARGO_BIN_EXE_service-axum"));
            commande.args(args).env("PGHOST", "/dev/null");
            match valeur {
                Some(valeur) => commande.env("SERVICE_BANC", valeur),
                None => commande.env_remove("SERVICE_BANC"),
            };
            let sortie = commande.output().unwrap();
            assert!(!sortie.status.success());
            assert!(
                String::from_utf8_lossy(&sortie.stderr)
                    .contains("Cette commande doit être lancée par ./banc.")
            );
        }
    }
}
