package main

import (
	"context"
	"crypto/rand"
	"database/sql"
	"encoding/json"
	"os"
	"slices"
	"time"
)

type donnees struct {
	Clients []string
	Droits  map[string]struct {
		Actions []string
	}
	Personnes []struct {
		Identifiant string
		MotDePasse  string `json:"mot_de_passe"`
		Client      string
		Profil      string
		sel         []byte
		empreinte   []byte
	}
	Creneaux []struct {
		Creneau string
		Client  string
		Debut   float64
	}
	DebutProcheMinutes float64
}

type preparation struct {
	Instant time.Time            `json:"instant"`
	Debuts  map[string]time.Time `json:"debuts"`
}

func preparer(ctx context.Context, db *sql.DB, fichier string, proche bool) (preparation, error) {
	contenu, err := os.ReadFile(fichier)
	if err != nil {
		return preparation{}, err
	}
	var d donnees
	if err := json.Unmarshal(contenu, &d); err != nil {
		return preparation{}, err
	}
	for i := range d.Personnes {
		p := &d.Personnes[i]
		p.sel = make([]byte, 16)
		rand.Read(p.sel)
		p.empreinte, err = empreinteMotDePasse(p.MotDePasse, p.sel)
		if err != nil {
			return preparation{}, err
		}
	}

	tx, err := db.BeginTx(ctx, nil)
	if err != nil {
		return preparation{}, err
	}
	defer tx.Rollback()
	if _, err := tx.ExecContext(ctx, `
		TRUNCATE traces, reservations, creneaux, echecs_connexion, sessions,
		         personnes, profils, clients RESTART IDENTITY`); err != nil {
		return preparation{}, err
	}
	for _, client := range d.Clients {
		if _, err := tx.ExecContext(ctx, "INSERT INTO clients VALUES ($1)", client); err != nil {
			return preparation{}, err
		}
	}
	for identifiant, droit := range d.Droits {
		if _, err := tx.ExecContext(ctx, "INSERT INTO profils VALUES ($1, $2)", identifiant, slices.Contains(droit.Actions, "reserver")); err != nil {
			return preparation{}, err
		}
	}
	for _, p := range d.Personnes {
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO personnes (identifiant, client, profil, sel, empreinte) VALUES ($1, $2, $3, $4, $5)`,
			p.Identifiant, p.Client, p.Profil, p.sel, p.empreinte); err != nil {
			return preparation{}, err
		}
	}

	resultat := preparation{Instant: time.Now().UTC().Truncate(time.Microsecond), Debuts: map[string]time.Time{}}
	for _, c := range d.Creneaux {
		decalage := c.Debut
		if proche && (c.Creneau == "nord-proche" || c.Creneau == "sud-proche") {
			decalage = d.DebutProcheMinutes
		}
		debut := resultat.Instant.Add(time.Duration(decalage * float64(time.Minute)))
		if _, err := tx.ExecContext(ctx, "INSERT INTO creneaux VALUES ($1, $2, $3)", c.Client, c.Creneau, debut); err != nil {
			return preparation{}, err
		}
		resultat.Debuts[c.Creneau] = debut
	}
	return resultat, tx.Commit()
}
