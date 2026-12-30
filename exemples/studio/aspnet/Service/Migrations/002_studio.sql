CREATE TABLE IF NOT EXISTS creneaux (
    client text NOT NULL,
    creneau text NOT NULL,
    debut timestamptz NOT NULL,
    PRIMARY KEY (client, creneau)
);

CREATE INDEX IF NOT EXISTS creneaux_par_debut ON creneaux (client, debut, creneau);

CREATE TABLE IF NOT EXISTS reservations (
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

CREATE TABLE IF NOT EXISTS traces (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reservation bigint NOT NULL UNIQUE,
    client text NOT NULL,
    creneau text NOT NULL,
    personne text NOT NULL,
    date timestamptz NOT NULL,
    FOREIGN KEY (reservation, client, creneau, personne, date)
        REFERENCES reservations (id, client, creneau, personne, date)
);
