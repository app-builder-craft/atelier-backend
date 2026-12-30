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

CREATE TABLE creneaux (
    client text NOT NULL REFERENCES clients (identifiant),
    creneau text NOT NULL,
    debut timestamptz NOT NULL,
    PRIMARY KEY (client, creneau)
);

CREATE INDEX creneaux_par_debut ON creneaux (client, debut);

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

CREATE TABLE reservations (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    client text NOT NULL,
    creneau text NOT NULL,
    personne text NOT NULL,
    date timestamptz NOT NULL,
    UNIQUE (client, creneau),
    UNIQUE (id, client, creneau, personne, date),
    FOREIGN KEY (client, creneau) REFERENCES creneaux (client, creneau),
    FOREIGN KEY (client, personne) REFERENCES personnes (client, identifiant)
);

CREATE TABLE traces (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reservation bigint NOT NULL UNIQUE,
    client text NOT NULL,
    creneau text NOT NULL,
    personne text NOT NULL,
    date timestamptz NOT NULL,
    FOREIGN KEY (reservation, client, creneau, personne, date)
        REFERENCES reservations (id, client, creneau, personne, date)
);
