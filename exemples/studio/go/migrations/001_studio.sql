CREATE TABLE IF NOT EXISTS clients (
    identifiant text PRIMARY KEY
);

CREATE TABLE IF NOT EXISTS profils (
    identifiant text PRIMARY KEY,
    reserver boolean NOT NULL
);

CREATE TABLE IF NOT EXISTS personnes (
    identifiant text PRIMARY KEY,
    client text NOT NULL REFERENCES clients,
    profil text NOT NULL REFERENCES profils,
    sel bytea NOT NULL,
    empreinte bytea NOT NULL,
    UNIQUE (client, identifiant)
);

CREATE TABLE IF NOT EXISTS sessions (
    jeton bytea PRIMARY KEY,
    personne text NOT NULL REFERENCES personnes,
    expiration timestamptz NOT NULL
);

CREATE TABLE IF NOT EXISTS echecs_connexion (
    identifiant text NOT NULL,
    date timestamptz NOT NULL
);

CREATE INDEX IF NOT EXISTS echecs_connexion_identifiant_date
    ON echecs_connexion (identifiant, date);

CREATE TABLE IF NOT EXISTS creneaux (
    client text NOT NULL REFERENCES clients,
    creneau text NOT NULL,
    debut timestamptz NOT NULL,
    PRIMARY KEY (client, creneau)
);

CREATE TABLE IF NOT EXISTS reservations (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    client text NOT NULL,
    creneau text NOT NULL,
    personne text NOT NULL,
    date timestamptz NOT NULL,
    UNIQUE (client, creneau),
    FOREIGN KEY (client, creneau) REFERENCES creneaux,
    FOREIGN KEY (client, personne) REFERENCES personnes (client, identifiant)
);

CREATE TABLE IF NOT EXISTS traces (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reservation bigint NOT NULL UNIQUE REFERENCES reservations,
    client text NOT NULL,
    creneau text NOT NULL,
    personne text NOT NULL,
    date timestamptz NOT NULL,
    FOREIGN KEY (client, creneau) REFERENCES creneaux,
    FOREIGN KEY (client, personne) REFERENCES personnes (client, identifiant)
);
