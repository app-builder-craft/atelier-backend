package main

import (
	"context"
	"crypto/rand"
	"database/sql"
	"errors"
	"os"
	"strings"
	"testing"
	"time"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgconn"
	"github.com/jackc/pgx/v5/stdlib"
)

func TestT02(t *testing.T) {
	instant := time.Now()
	if err := decisionReservation("", "nora", instant, instant); !errors.Is(err, commence) {
		t.Fatalf("à l'instant exact du début : %v, attendu %v", err, commence)
	}
}

func baseDeTest(t *testing.T) (context.Context, studio, string) {
	t.Helper()
	if os.Getenv("PGDATABASE") == "" {
		t.Skip("PGDATABASE requis pour les essais PostgreSQL")
	}
	ctx, annuler := context.WithTimeout(context.Background(), 12*time.Second)
	t.Cleanup(annuler)
	admin, err := ouvrirBase(ctx)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { admin.Close() })
	nom := "test_" + strings.ToLower(rand.Text())
	schema := pgx.Identifier{nom}.Sanitize()
	if _, err := admin.ExecContext(ctx, "CREATE SCHEMA "+schema); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		nettoyage, annuler := context.WithTimeout(context.Background(), 4*time.Second)
		defer annuler()
		if _, err := admin.ExecContext(nettoyage, "DROP SCHEMA "+schema+" CASCADE"); err != nil {
			t.Error(err)
		}
	})
	config, err := pgx.ParseConfig("")
	if err != nil {
		t.Fatal(err)
	}
	config.RuntimeParams["search_path"] = nom
	config.RuntimeParams["application_name"] = nom
	db := stdlib.OpenDB(*config)
	t.Cleanup(func() { db.Close() })
	if err := migrer(ctx, db); err != nil {
		t.Fatal(err)
	}
	if _, err := db.ExecContext(ctx, `
		INSERT INTO clients VALUES ('nord');
		INSERT INTO profils VALUES ('membre', true);
		INSERT INTO personnes (identifiant, client, profil, sel, empreinte)
			VALUES ('nora', 'nord', 'membre', '', ''), ('noe', 'nord', 'membre', '', '');
		INSERT INTO creneaux VALUES ('nord', 'nord-proche', now() + interval '30 minutes')
	`); err != nil {
		t.Fatal(err)
	}
	return ctx, studio{db: db}, nom
}

func verrou(t *testing.T, ctx context.Context, db *sql.DB, requete string) (*sql.Tx, int) {
	t.Helper()
	tx, err := db.BeginTx(ctx, nil)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { tx.Rollback() })
	if _, err := tx.ExecContext(ctx, requete); err != nil {
		t.Fatal(err)
	}
	var pid int
	if err := tx.QueryRowContext(ctx, "SELECT pg_backend_pid()").Scan(&pid); err != nil {
		t.Fatal(err)
	}
	return tx, pid
}

func attendreVerrou(t *testing.T, ctx context.Context, db *sql.DB, pid int, nom string, nombre int) {
	t.Helper()
	attente, annuler := context.WithTimeout(ctx, 4*time.Second)
	defer annuler()
	tic := time.NewTicker(25 * time.Millisecond)
	defer tic.Stop()
	for {
		var vus int
		err := db.QueryRowContext(attente, `
			WITH RECURSIVE attentes(pid) AS (
				SELECT $1::int
				UNION
				SELECT a.pid FROM pg_stat_activity a JOIN attentes v
					ON v.pid = ANY(pg_blocking_pids(a.pid))
				WHERE a.application_name = $2 AND a.wait_event_type = 'Lock'
			)
			SELECT count(*) - 1 FROM attentes`, pid, nom).Scan(&vus)
		if err != nil {
			t.Fatal(err)
		}
		if vus == nombre {
			return
		}
		select {
		case <-attente.Done():
			t.Fatalf("%d connexions bloquées sur %d attendues", vus, nombre)
		case <-tic.C:
		}
	}
}

func verifierEcritures(t *testing.T, ctx context.Context, db *sql.DB, nombre int) {
	t.Helper()
	var reservations, traces, liees int
	err := db.QueryRowContext(ctx, `
		SELECT (SELECT count(*) FROM reservations), (SELECT count(*) FROM traces),
			count(*) FROM traces t JOIN reservations r ON r.id = t.reservation
			AND (r.client, r.creneau, r.personne, r.date) = (t.client, t.creneau, t.personne, t.date)`,
	).Scan(&reservations, &traces, &liees)
	if err != nil {
		t.Fatal(err)
	}
	if reservations != nombre || traces != nombre || liees != nombre {
		t.Fatalf("réservations=%d traces=%d liées=%d, attendu %d partout", reservations, traces, liees, nombre)
	}
}

func TestReservationsConcurrentes(t *testing.T) {
	for _, cas := range []struct {
		nom, seconde string
		conflits     int
	}{
		{"deux membres", "noe", 1},
		{"même membre", "nora", 0},
	} {
		t.Run(cas.nom, func(t *testing.T) {
			ctx, s, nom := baseDeTest(t)
			tx, pid := verrou(t, ctx, s.db, "LOCK TABLE reservations IN SHARE MODE")
			reponses := make(chan error, 2)
			for _, membre := range []string{"nora", cas.seconde} {
				go func() {
					reponses <- s.reserver(ctx, acteur{identifiant: membre, client: "nord"}, "nord-proche")
				}()
			}
			attendreVerrou(t, ctx, s.db, pid, nom, 2)
			if err := tx.Commit(); err != nil {
				t.Fatal(err)
			}
			conflits := 0
			for range 2 {
				select {
				case err := <-reponses:
					switch {
					case errors.Is(err, creneauOccupe):
						conflits++
					case err != nil:
						t.Fatal(err)
					}
				case <-ctx.Done():
					t.Fatal(ctx.Err())
				}
			}
			if conflits != cas.conflits {
				t.Fatalf("%d conflits, attendu %d", conflits, cas.conflits)
			}
			verifierEcritures(t, ctx, s.db, 1)
		})
	}
}

func TestAnnulation(t *testing.T) {
	t.Run("échec de la trace", func(t *testing.T) {
		ctx, s, _ := baseDeTest(t)
		if _, err := s.db.ExecContext(ctx, "ALTER TABLE traces ADD CONSTRAINT echec_trace CHECK (false) NOT VALID"); err != nil {
			t.Fatal(err)
		}
		a := acteur{identifiant: "nora", client: "nord"}
		err := s.reserver(ctx, a, "nord-proche")
		erreur, ok := errors.AsType[*pgconn.PgError](err)
		if !ok || erreur.Code != "23514" || erreur.ConstraintName != "echec_trace" {
			t.Fatalf("échec de la contrainte attendu, obtenu %v", err)
		}
		verifierEcritures(t, ctx, s.db, 0)
	})
	t.Run("contexte annulé pendant la trace", func(t *testing.T) {
		ctx, s, nom := baseDeTest(t)
		tx, pid := verrou(t, ctx, s.db, "LOCK TABLE traces IN SHARE MODE")
		requete, annuler := context.WithCancel(ctx)
		defer annuler()
		reponse := make(chan error, 1)
		go func() {
			a := acteur{identifiant: "nora", client: "nord"}
			reponse <- s.reserver(requete, a, "nord-proche")
		}()
		attendreVerrou(t, ctx, s.db, pid, nom, 1)
		annuler()
		select {
		case err := <-reponse:
			if !errors.Is(err, context.Canceled) {
				t.Fatalf("annulation attendue, obtenu %v", err)
			}
		case <-ctx.Done():
			t.Fatal(ctx.Err())
		}
		if err := tx.Commit(); err != nil {
			t.Fatal(err)
		}
		verifierEcritures(t, ctx, s.db, 0)
	})
}
