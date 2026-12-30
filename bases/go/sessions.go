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
	"math"
	"net/http"
	"slices"
	"strconv"
	"strings"

	"github.com/danielgtaylor/huma/v2"
	_ "github.com/jackc/pgx/v5/stdlib"
)

//go:embed migrations/001_sessions.sql
var schemaSQL string

type service struct {
	db              *sql.DB
	sessionSecondes int
}

type acteur struct {
	identifiant string
	client      string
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
	for _, schema := range []string{schemaSQL, projet.schema} {
		if schema != "" {
			if _, err := tx.ExecContext(ctx, schema); err != nil {
				return err
			}
		}
	}
	return tx.Commit()
}

func empreinteMotDePasse(motDePasse string, sel []byte) ([]byte, error) {
	return pbkdf2.Key(sha256.New, motDePasse, sel, 600_000, sha256.Size)
}

// Une vérification de mot de passe prend du temps, exprès. Aucune connexion à la
// base n'est tenue pendant ce calcul : la limite est lue avant, puis relue après.
func (s service) connecter(ctx context.Context, entree Entree) (Session, error) {
	if strings.ContainsRune(entree.Identifiant, 0) {
		return Session{}, identification
	}
	if err := compterEchecs(ctx, s.db, entree.Identifiant); err != nil {
		return Session{}, err
	}

	sel, empreinte := make([]byte, 16), make([]byte, sha256.Size)
	err := s.db.QueryRowContext(ctx, `
		SELECT sel, empreinte FROM personnes WHERE identifiant = $1`, entree.Identifiant).Scan(&sel, &empreinte)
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
	if err := compterEchecs(ctx, tx, entree.Identifiant); err != nil {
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
	var droits []string
	if projet.droits != nil {
		droits, err = projet.droits(ctx, tx, entree.Identifiant)
		if err != nil {
			return Session{}, err
		}
	}
	if err := tx.Commit(); err != nil {
		return Session{}, err
	}
	session := Session{jeton, Personne{entree.Identifiant}, []EntreeMenu{}, []string{}}
	for _, rubrique := range projet.menu {
		if rubrique.droit != "" && !slices.Contains(droits, rubrique.droit) {
			continue
		}
		actions := []string{}
		for _, action := range rubrique.actions {
			if slices.Contains(droits, action) {
				actions = append(actions, action)
			}
		}
		session.Menu = append(session.Menu, EntreeMenu{rubrique.titre, rubrique.chemin, actions})
		session.Chemins = append(session.Chemins, rubrique.chemin)
	}
	return session, nil
}

type lecteur interface {
	QueryRowContext(ctx context.Context, requete string, args ...any) *sql.Row
}

// Refuse après cinq échecs dans la dernière minute, avec les secondes à attendre.
func compterEchecs(ctx context.Context, base lecteur, identifiant string) error {
	var nombre int
	var attente float64
	err := base.QueryRowContext(ctx, `
		SELECT count(*), coalesce(extract(epoch FROM min(date) + interval '1 minute' - clock_timestamp()), 0)
		FROM echecs_connexion
		WHERE identifiant = $1 AND date > clock_timestamp() - interval '1 minute'`, identifiant).Scan(&nombre, &attente)
	if err != nil || nombre < 5 {
		return err
	}
	secondes := max(1, int(math.Ceil(attente)))
	return huma.ErrorWithHeaders(limite.probleme(limite.statut), http.Header{"Retry-After": {strconv.Itoa(secondes)}})
}

func (s service) identifier(ctx context.Context, jeton string) (acteur, error) {
	a := acteur{jeton: sha256.Sum256([]byte(jeton))}
	err := s.db.QueryRowContext(ctx, `
		SELECT p.identifiant, p.client
		FROM sessions s
		JOIN personnes p ON p.identifiant = s.personne
		WHERE s.jeton = $1 AND s.expiration > statement_timestamp()`, a.jeton[:],
	).Scan(&a.identifiant, &a.client)
	if errors.Is(err, sql.ErrNoRows) {
		return acteur{}, identification
	}
	return a, err
}

func (s service) revoquer(ctx context.Context, a acteur) error {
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
