CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA public;

CREATE TABLE clients (
    identifiant text PRIMARY KEY
);

CREATE TABLE profils (
    nom text PRIMARY KEY,
    chemins text[] NOT NULL,
    actions text[] NOT NULL
);

CREATE TABLE personnes (
    identifiant text PRIMARY KEY,
    client text NOT NULL REFERENCES clients (identifiant),
    profil text NOT NULL REFERENCES profils (nom),
    mot_de_passe text NOT NULL,
    UNIQUE (client, identifiant)
);

CREATE TABLE sessions (
    empreinte bytea PRIMARY KEY,
    personne text NOT NULL REFERENCES personnes (identifiant),
    expiration timestamptz NOT NULL
);

CREATE TABLE echecs_connexion (
    identifiant bytea NOT NULL,
    instant timestamptz NOT NULL
);

CREATE INDEX echecs_par_identifiant ON echecs_connexion (identifiant, instant);
