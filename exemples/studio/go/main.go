package main

import (
	"context"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strconv"
	"syscall"
	"time"
)

func main() {
	log.SetFlags(log.LstdFlags | log.LUTC)
	if err := commande(os.Args[1:]); err != nil {
		log.Fatal(err)
	}
}

func commande(args []string) error {
	if len(args) == 0 {
		return errors.New("usage : studio servir | contrat | preparer | profil")
	}
	ctx, annuler := context.WithTimeout(context.Background(), 10*time.Second)
	defer annuler()

	switch args[0] {
	case "contrat":
		if len(args) != 1 {
			return errors.New("usage : studio contrat")
		}
		api := apiStudio(http.NewServeMux(), studio{})
		return json.NewEncoder(os.Stdout).Encode(api.OpenAPI())
	case "servir":
		options := flag.NewFlagSet("servir", flag.ContinueOnError)
		duree := options.Int("session", 3600, "durée de session en secondes")
		port := options.Int("port", 8150, "port HTTP sur la boucle locale")
		pret := options.String("pret", "", "fichier créé après ouverture du port")
		if err := options.Parse(args[1:]); err != nil {
			return err
		}
		if options.NArg() != 0 || *duree <= 0 || *port < 1 || *port > 65535 {
			return errors.New("usage : studio servir [--session secondes] [--port port]")
		}
		return servir(ctx, *duree, *port, *pret)
	case "preparer":
		options := flag.NewFlagSet("preparer", flag.ContinueOnError)
		proche := options.Bool("proche", false, "rapproche les créneaux nord-proche et sud-proche")
		fichier := options.String("donnees", "../donnees.json", "données fictives")
		if err := options.Parse(args[1:]); err != nil {
			return err
		}
		if options.NArg() != 0 {
			return errors.New("usage : studio preparer [--proche]")
		}
		db, err := ouvrirBase(ctx)
		if err != nil {
			return err
		}
		defer db.Close()
		resultat, err := preparer(ctx, db, *fichier, *proche)
		if err != nil {
			return err
		}
		return json.NewEncoder(os.Stdout).Encode(resultat)
	case "profil":
		if len(args) != 3 {
			return errors.New("usage : studio profil identifiant profil")
		}
		db, err := ouvrirBase(ctx)
		if err != nil {
			return err
		}
		defer db.Close()
		resultat, err := db.ExecContext(ctx, "UPDATE personnes SET profil = $2 WHERE identifiant = $1", args[1], args[2])
		if err != nil {
			return err
		}
		nombre, err := resultat.RowsAffected()
		if err == nil && nombre != 1 {
			return errors.New("personne introuvable")
		}
		return err
	default:
		return fmt.Errorf("commande inconnue : %s", args[0])
	}
}

func servir(demarrage context.Context, duree, port int, pret string) error {
	arret, fermer := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer fermer()

	db, err := ouvrirBase(demarrage)
	if err != nil {
		return err
	}
	defer db.Close()
	if err := migrer(demarrage, db); err != nil {
		return err
	}

	routeur := http.NewServeMux()
	apiStudio(routeur, studio{db: db, sessionSecondes: duree})
	serveur := &http.Server{
		Handler:           routeur,
		ReadHeaderTimeout: 5 * time.Second,
		IdleTimeout:       30 * time.Second,
		BaseContext:       func(net.Listener) context.Context { return arret },
	}
	listener, err := net.Listen("tcp4", "127.0.0.1:"+strconv.Itoa(port))
	if err != nil {
		return err
	}
	defer listener.Close()
	if pret != "" {
		if err := os.WriteFile(pret, nil, 0600); err != nil {
			return err
		}
	}

	fini := make(chan error, 1)
	go func() { fini <- serveur.Serve(listener) }()
	select {
	case err := <-fini:
		return err
	case <-arret.Done():
		contexte, annuler := context.WithTimeout(context.Background(), 4*time.Second)
		defer annuler()
		return serveur.Shutdown(contexte)
	}
}
