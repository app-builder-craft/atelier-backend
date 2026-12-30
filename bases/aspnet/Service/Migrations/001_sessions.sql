CREATE TABLE IF NOT EXISTS personnes (
    identifiant text PRIMARY KEY,
    client text NOT NULL,
    profil text NOT NULL,
    mot_de_passe_hash text NOT NULL,
    UNIQUE (client, identifiant)
);

CREATE TABLE IF NOT EXISTS sessions (
    empreinte bytea PRIMARY KEY,
    personne text NOT NULL REFERENCES personnes (identifiant),
    expiration timestamptz NOT NULL
);

CREATE TABLE IF NOT EXISTS echecs_connexion (
    identifiant text PRIMARY KEY,
    instants timestamptz[] NOT NULL DEFAULT '{}'
);
