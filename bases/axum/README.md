# Créer un service Axum

Copie ce dossier dans un répertoire neuf. Lance les commandes depuis la copie.
Rustup lit `rust-toolchain.toml`. Garde un dossier `target` par copie : Cargo
confondrait deux copies qui partagent leur `CARGO_TARGET_DIR`.
Utilise PostgreSQL 16 avec `pgcrypto` et une base jetable. Renseigne
`PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE`.
Le banc écoute en local sur `SERVICE_PORT` (8220 par défaut).

1. Dans `src/metier.rs`, renseigne le nom, la description, l’adresse publiée
   et le préfixe des refus. `SECURITE` nomme le schéma Bearer publié.
   Ajoute tes modules Rust sous `src/metier/`.
2. Déclare les opérations avec `#[utoipa::path]` et monte-les avec `routes!`.
   Le premier routeur de `metier::routes` exige une session pour chaque
   opération. Le second reçoit les opérations explicitement publiques,
   annotées avec `security()`. Dans les gestionnaires protégés,
   `Extension<Acces>` donne la personne et le client vérifiés.
3. Déclare les droits `Droit { chemin, action }` et applique
   `route_layer(from_fn_with_state(droit, autoriser))` aux opérations
   concernées. Le droit est relu avant le corps. Réutilise le chemin et l’action dans `MENU`.
   En base, chaque profil accorde des chemins et des actions, visibles dans
   la réponse de connexion selon ces mêmes droits.
4. Utilise `ObjetJson<T>` et `#[serde(deny_unknown_fields)]` sur les entrées
   JSON. Ajoute les motifs métier à `MOTIFS` et renvoie `Refus::Metier`
   avec la même déclaration. Documente les statuts et les schémas dans
   les annotations. Filtre les lectures par le client de la session.
   Pour une écriture, appelle `acces.relire(&mut tx)` après avoir acquis
   les verrous métier et avant de décider ou d’écrire.
5. Ajoute tes migrations SQL après `0001_sessions.sql`. Dans `preparer`,
   fournis les comptes fictifs et les noms de tes tables à réinitialiser,
   puis pose tes données dans la transaction rendue par `Comptes::preparer`.
   Utilise les requêtes SQLx `query` et `query_as` avec paramètres liés.
   Dans `PREUVES`, associe les noms des tables à leurs requêtes de lecture.

Garde les modules de session, de routage, de refus, de validation et les
scripts communs en place. Après une modification du contrat, génère le
fichier publié avec `cargo run --locked --quiet -- contrat > contrat.json`.
Installe `cargo-audit`, puis lance `./verifier` pour contrôler le format,
Clippy, les essais PostgreSQL, l’audit et l’égalité avec l’export temporaire.

Sur la base jetable, lance `./banc demarrer --session 3600`, puis
`./banc preparer`. Connecte-toi par `POST /sessions` avec
`{"identifiant":"lecteur","mot_de_passe":"EXEMPLE-lecteur"}` sur la base
vierge de métier. `DELETE /sessions` attend le jeton Bearer.
Termine avec `./banc arreter`.
