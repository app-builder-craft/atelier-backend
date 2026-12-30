package main

import (
	"context"
	"crypto/pbkdf2"
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"database/sql"
	_ "embed"
	"errors"
	"fmt"
	"math"
	"strings"
	"time"

	_ "github.com/jackc/pgx/v5/stdlib"
)

//go:embed migrations/001_studio.sql
var schemaSQL string

const aMoi = "réservé par moi"

type studio struct {
	db              *sql.DB
	sessionSecondes int
}

type acteur struct {
	identifiant string
	client      string
	reserver    bool
	jeton       [sha256.Size]byte
}

func ouvrirBase(ctx context.Context) (*sql.DB, error) {
	db, err := sql.Open("pgx", "")
	if err != nil {
		return nil, err
	}
	db.SetMaxOpenConns(16)
	db.SetMaxIdleConns(4)
	if err := db.PingContext(ctx); err != nil {
		db.Close()
		return nil, err
	}
	return db, nil
}

func migrer(ctx context.Context, db *sql.DB) error {
	tx, err := db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if _, err := tx.ExecContext(ctx, schemaSQL); err != nil {
		return err
	}
	return tx.Commit()
}

func empreinteMotDePasse(motDePasse string, sel []byte) ([]byte, error) {
	return pbkdf2.Key(sha256.New, motDePasse, sel, 600_000, sha256.Size)
}

// Une vérification de mot de passe prend du temps, exprès. Aucune connexion à la
// base n'est tenue pendant ce calcul : la limite est lue avant, puis relue après.
func (s studio) connecter(ctx context.Context, entree Entree) (Session, error) {
	if strings.ContainsRune(entree.Identifiant, 0) {
		return Session{}, identification
	}
	if err := s.compterEchecs(ctx, s.db, entree.Identifiant); err != nil {
		return Session{}, err
	}

	sel, empreinte := make([]byte, 16), make([]byte, sha256.Size)
	var membre bool
	err := s.db.QueryRowContext(ctx, `
		SELECT p.sel, p.empreinte, f.reserver FROM personnes p
		JOIN profils f ON f.identifiant = p.profil
		WHERE p.identifiant = $1`, entree.Identifiant).Scan(&sel, &empreinte, &membre)
	connu := err == nil
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return Session{}, err
	}
	calcul, err := empreinteMotDePasse(entree.MotDePasse, sel)
	if err != nil {
		return Session{}, err
	}
	accepte := subtle.ConstantTimeCompare(calcul, empreinte) == 1 && connu

	tx, err := s.db.BeginTx(ctx, nil)
	if err != nil {
		return Session{}, err
	}
	defer tx.Rollback()
	// Sérialise la décision par identifiant, même si le compte n'existe pas.
	if _, err := tx.ExecContext(ctx, "SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", entree.Identifiant); err != nil {
		return Session{}, err
	}
	if err := s.compterEchecs(ctx, tx, entree.Identifiant); err != nil {
		return Session{}, err
	}
	if !accepte {
		if _, err := tx.ExecContext(ctx, `
			DELETE FROM echecs_connexion
			WHERE identifiant = $1 AND date <= clock_timestamp() - interval '1 minute'`, entree.Identifiant); err != nil {
			return Session{}, err
		}
		if _, err := tx.ExecContext(ctx, "INSERT INTO echecs_connexion VALUES ($1, clock_timestamp())", entree.Identifiant); err != nil {
			return Session{}, err
		}
		if err := tx.Commit(); err != nil {
			return Session{}, err
		}
		return Session{}, identification
	}

	jeton := rand.Text()
	digest := sha256.Sum256([]byte(jeton))
	if _, err := tx.ExecContext(ctx, `
		INSERT INTO sessions (jeton, personne, expiration)
		VALUES ($1, $2, clock_timestamp() + $3::bigint * interval '1 second')`,
		digest[:], entree.Identifiant, s.sessionSecondes); err != nil {
		return Session{}, err
	}
	if err := tx.Commit(); err != nil {
		return Session{}, err
	}
	actions := []string{}
	if membre {
		actions = append(actions, "reserver")
	}
	return Session{
		Jeton:    jeton,
		Personne: Personne{Identifiant: entree.Identifiant},
		Menu:     []EntreeMenu{{Titre: "Studio", Chemin: "/studio", Actions: actions}},
		Chemins:  []string{"/studio"},
	}, nil
}

type lecteur interface {
	QueryRowContext(ctx context.Context, requete string, args ...any) *sql.Row
}

// Refuse après cinq échecs dans la dernière minute, avec les secondes à attendre.
func (s studio) compterEchecs(ctx context.Context, base lecteur, identifiant string) error {
	var nombre int
	var attente float64
	err := base.QueryRowContext(ctx, `
		SELECT count(*), coalesce(extract(epoch FROM min(date) + interval '1 minute' - clock_timestamp()), 0)
		FROM echecs_connexion
		WHERE identifiant = $1 AND date > clock_timestamp() - interval '1 minute'`, identifiant).Scan(&nombre, &attente)
	if err != nil || nombre < 5 {
		return err
	}
	return limiteConnexion(max(1, int(math.Ceil(attente))))
}

func (s studio) identifier(ctx context.Context, jeton string) (acteur, error) {
	a := acteur{jeton: sha256.Sum256([]byte(jeton))}
	err := s.db.QueryRowContext(ctx, `
		SELECT p.identifiant, p.client, f.reserver
		FROM sessions s
		JOIN personnes p ON p.identifiant = s.personne
		JOIN profils f ON f.identifiant = p.profil
		WHERE s.jeton = $1 AND s.expiration > statement_timestamp()`, a.jeton[:],
	).Scan(&a.identifiant, &a.client, &a.reserver)
	if errors.Is(err, sql.ErrNoRows) {
		return acteur{}, identification
	}
	return a, err
}

func (s studio) revoquer(ctx context.Context, a acteur) error {
	resultat, err := s.db.ExecContext(ctx, `
		DELETE FROM sessions WHERE jeton = $1 AND expiration > statement_timestamp()`, a.jeton[:])
	if err != nil {
		return err
	}
	nombre, err := resultat.RowsAffected()
	if err == nil && nombre == 0 {
		return identification
	}
	return err
}

func (s studio) lister(ctx context.Context, a acteur) ([]Creneau, error) {
	rows, err := s.db.QueryContext(ctx, `
		SELECT c.creneau, c.debut, CASE
			WHEN r.id IS NULL THEN 'libre'
			WHEN r.personne = $2 THEN 'réservé par moi'
			ELSE 'réservé' END
		FROM creneaux c
		LEFT JOIN reservations r USING (client, creneau)
		WHERE c.client = $1 AND c.debut > statement_timestamp()
		ORDER BY c.debut, c.creneau`, a.client, a.identifiant)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	liste := []Creneau{}
	for rows.Next() {
		var c Creneau
		if err := rows.Scan(&c.Reference, &c.Debut, &c.Etat); err != nil {
			return nil, err
		}
		c.Debut = c.Debut.UTC()
		liste = append(liste, c)
	}
	return liste, rows.Err()
}

func decisionReservation(titulaire, personne string, debut, maintenant time.Time) error {
	if titulaire == personne {
		return nil
	}
	if !debut.After(maintenant) {
		return commence
	}
	if titulaire != "" {
		return creneauOccupe
	}
	return nil
}

func (s studio) reserver(ctx context.Context, a acteur, reference string) error {
	if strings.ContainsRune(reference, 0) {
		return introuvable // PostgreSQL refuse l'octet nul dans un texte.
	}
	tx, err := s.db.BeginTx(ctx, &sql.TxOptions{Isolation: sql.LevelReadCommitted})
	if err != nil {
		return err
	}
	defer tx.Rollback()

	// Le lecteur des réservations prend son instantané après acquisition du verrou.
	var debut time.Time
	err = tx.QueryRowContext(ctx, `
		SELECT debut FROM creneaux WHERE client = $1 AND creneau = $2
		FOR NO KEY UPDATE`, a.client, reference).Scan(&debut)
	if errors.Is(err, sql.ErrNoRows) {
		return introuvable
	}
	if err != nil {
		return err
	}

	// Une seule horloge décide partout, celle de la base, lue après le verrou.
	var titulaire string
	var maintenant time.Time
	err = tx.QueryRowContext(ctx, `
		SELECT clock_timestamp(), coalesce((
			SELECT personne FROM reservations WHERE client = $1 AND creneau = $2), '')`,
		a.client, reference).Scan(&maintenant, &titulaire)
	if err != nil {
		return err
	}
	if err := decisionReservation(titulaire, a.identifiant, debut, maintenant); err != nil {
		return err
	}
	if titulaire == a.identifiant {
		return nil
	}

	var id int64
	err = tx.QueryRowContext(ctx, `
		INSERT INTO reservations (client, creneau, personne, date)
		VALUES ($1, $2, $3, $4) RETURNING id`, a.client, reference, a.identifiant, maintenant).Scan(&id)
	if err != nil {
		return fmt.Errorf("insertion réservation : %w", err)
	}
	if _, err := tx.ExecContext(ctx, `
		INSERT INTO traces (reservation, client, creneau, personne, date)
		VALUES ($1, $2, $3, $4, $5)`, id, a.client, reference, a.identifiant, maintenant); err != nil {
		return fmt.Errorf("insertion trace : %w", err)
	}
	return tx.Commit()
}
