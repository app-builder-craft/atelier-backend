# Studio des lucioles · Axum

Le service gère quatre opérations HTTP. PostgreSQL conserve les sessions,
les créneaux, les réservations et leurs traces. Le [contrat exporté](contrat.json)
décrit les requêtes et les réponses.

Utiliser Rust 1.101, PostgreSQL 16 avec `pgcrypto` pour les jetons et une base d’essai vide.
Exporter `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE`. Le banc écoute en
local sur le premier port libre d’8170 à 8179. La préparation réinitialise les
tables du service à partir de [données fictives](../donnees.json).

```sh
./banc demarrer --session 3600
./banc preparer
./banc arreter
```

`./banc preparer --proche` pose la variante aux débuts rapprochés.
`./banc profil <identifiant> <profil>` modifie un droit en base.
`./banc redemarrer` relance le même service et conserve la base.

Les deux commandes d’écriture exigent le service actif et les quatre
réglages PostgreSQL du démarrage. Après mise à jour d’un ancien banc,
recréer les données fictives avec `./banc preparer` sur la base jetable.
Cette commande efface son contenu métier. Les anciennes empreintes bcrypt
ne sont pas converties.

[RustCrypto](https://docs.rs/argon2/0.6.0/argon2/) génère des empreintes
Argon2id avec sel aléatoire, 19 Mio, deux passes et une voie. Ce minimum
figure dans la [fiche OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html#argon2id)
depuis la [révision du 24 janvier 2023](https://github.com/OWASP/CheatSheetSeries/commit/f14bc4c0578e1328c23094dcb0a1d8e9b778b3ec),
consultée le 30 décembre 2026. Le service limite le calcul à quatre tâches
bloquantes simultanées. Il vérifie la limite d’échecs avant le calcul et
la relit sous verrou avant toute écriture.

Avec [cargo-audit](https://rustsec.org/) installé, `./verifier` lance rustfmt,
Clippy, les essais internes avec PostgreSQL et l’audit RustSec, puis compare
l’export temporaire à `contrat.json` octet par octet. Une différence fait
échouer la vérification. Pour examiner seulement l’export, exécuter dans
le dossier du service ce bloc qui laisse le contrat publié intact.

```sh
(
    set -eu
    exporte=$(mktemp)
    trap 'rm -f "$exporte"' EXIT
    cargo run --locked --quiet -- contrat > "$exporte"
    diff -u contrat.json "$exporte"
)
```
