package main

import (
	"context"
	"crypto/rand"
	"database/sql"
	"errors"
	"strings"
	"time"
)

type compteEssai struct {
	Identifiant string
	MotDePasse  string `json:"mot_de_passe"`
	Client      string
	Profil      string
}

func preparerBase(ctx context.Context, db *sql.DB, args []string) (any, error) {
	if len(args) != 0 {
		return nil, errors.New("usage : banc preparer")
	}
	err := preparerEssai(ctx, db, []string{"local"}, []string{"lecteur"},
		[]compteEssai{{"demo", "EXEMPLE-demo", "local", "lecteur"}}, nil, nil)
	return map[string]time.Time{"instant": time.Now().UTC()}, err
}

// tables contient les noms SQL des tables d'essai du service.
func preparerEssai(ctx context.Context, db *sql.DB, clients, profils []string, comptes []compteEssai, tables []string, ajouter func(*sql.Tx) error) error {
	type secret struct{ sel, empreinte []byte }
	secrets := make([]secret, len(comptes))
	for i, compte := range comptes {
		sel := make([]byte, 16)
		rand.Read(sel)
		empreinte, err := empreinteMotDePasse(compte.MotDePasse, sel)
		if err != nil {
			return err
		}
		secrets[i] = secret{sel, empreinte}
	}
	tx, err := db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	tables = append([]string{"echecs_connexion", "sessions", "personnes", "profils", "clients"}, tables...)
	if _, err := tx.ExecContext(ctx, "TRUNCATE "+strings.Join(tables, ", ")+" RESTART IDENTITY"); err != nil {
		return err
	}
	for _, client := range clients {
		if _, err := tx.ExecContext(ctx, "INSERT INTO clients VALUES ($1)", client); err != nil {
			return err
		}
	}
	for _, profil := range profils {
		if _, err := tx.ExecContext(ctx, "INSERT INTO profils (identifiant) VALUES ($1)", profil); err != nil {
			return err
		}
	}
	for i, p := range comptes {
		s := secrets[i]
		if _, err := tx.ExecContext(ctx, `
			INSERT INTO personnes (identifiant, client, profil, sel, empreinte) VALUES ($1, $2, $3, $4, $5)`,
			p.Identifiant, p.Client, p.Profil, s.sel, s.empreinte); err != nil {
			return err
		}
	}
	if ajouter != nil {
		if err := ajouter(tx); err != nil {
			return err
		}
	}
	return tx.Commit()
}
