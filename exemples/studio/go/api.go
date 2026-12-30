package main

import (
	"context"
	"errors"
	"log"
	"net/http"
	"strconv"
	"strings"
	"time"

	"github.com/danielgtaylor/huma/v2"
	"github.com/danielgtaylor/huma/v2/adapters/humago"
)

type Entree struct {
	Identifiant string `json:"identifiant" minLength:"1"`
	MotDePasse  string `json:"mot_de_passe" minLength:"1"`
}

type Personne struct {
	Identifiant string `json:"identifiant" minLength:"1"`
}

type EntreeMenu struct {
	Titre   string   `json:"titre" enum:"Studio"`
	Chemin  string   `json:"chemin" enum:"/studio"`
	Actions []string `json:"actions" maxItems:"1" enum:"reserver" nullable:"false"`
}

type Session struct {
	Jeton    string       `json:"jeton" minLength:"1"`
	Personne Personne     `json:"personne"`
	Menu     []EntreeMenu `json:"menu" minItems:"1" maxItems:"1" nullable:"false"`
	Chemins  []string     `json:"chemins" minItems:"1" maxItems:"1" enum:"/studio" nullable:"false"`
}

type Creneau struct {
	Reference string    `json:"creneau" minLength:"1"`
	Debut     time.Time `json:"debut"`
	Etat      string    `json:"etat" enum:"libre,réservé,réservé par moi"`
}

type listeCreneaux struct {
	Body []Creneau `nullable:"false"`
}

type Demande struct {
	Reference string `json:"creneau" minLength:"1"`
}

type Reservation struct {
	Reference string `json:"creneau" minLength:"1"`
	Etat      string `json:"etat" enum:"réservé par moi"`
}

type Probleme struct {
	Type   string `json:"type" enum:"urn:studio:identification,urn:studio:interdit,urn:studio:introuvable,urn:studio:occupe,urn:studio:commence,urn:studio:invalide,urn:studio:trop-de-tentatives,urn:studio:erreur-interne"`
	Titre  string `json:"title"`
	Statut int    `json:"status"`
}

func (p Probleme) Error() string             { return p.Titre }
func (p Probleme) GetStatus() int            { return p.Statut }
func (p Probleme) ContentType(string) string { return "application/problem+json" }

var (
	identification = Probleme{"urn:studio:identification", "Identification requise", http.StatusUnauthorized}
	interdit       = Probleme{"urn:studio:interdit", "Action interdite", http.StatusForbidden}
	introuvable    = Probleme{"urn:studio:introuvable", "Créneau introuvable", http.StatusNotFound}
	creneauOccupe  = Probleme{"urn:studio:occupe", "Créneau occupé", http.StatusConflict}
	commence       = Probleme{"urn:studio:commence", "Créneau commencé", http.StatusConflict}
	interne        = Probleme{"urn:studio:erreur-interne", "Erreur interne", http.StatusInternalServerError}
)

func init() {
	huma.NewError = func(statut int, _ string, _ ...error) huma.StatusError {
		switch statut {
		case http.StatusUnauthorized:
			return identification
		case http.StatusForbidden:
			return interdit
		case http.StatusInternalServerError:
			return interne
		default:
			// Huma fournit parfois le corps rejeté dans ses détails d'erreur.
			return Probleme{"urn:studio:invalide", "Demande invalide", statut}
		}
	}
}

func limiteConnexion(secondes int) error {
	p := Probleme{"urn:studio:trop-de-tentatives", "Trop de tentatives", http.StatusTooManyRequests}
	return huma.ErrorWithHeaders(p, http.Header{"Retry-After": {strconv.Itoa(secondes)}})
}

func refus(err error) error {
	if errors.Is(err, identification) {
		return huma.ErrorWithHeaders(err, http.Header{"WWW-Authenticate": {"Bearer"}})
	}
	if _, ok := errors.AsType[huma.StatusError](err); ok {
		return err
	}
	log.Print(err)
	return interne
}

type cleActeur struct{}

func (s studio) autoriser(api huma.API, ctx huma.Context, suivant func(huma.Context)) {
	op := ctx.Operation()
	if ctx.Method() != op.Method {
		// ServeMux étend implicitement GET à HEAD.
		ctx.SetHeader("Allow", op.Method)
		huma.WriteErr(api, ctx, http.StatusMethodNotAllowed, "")
		return
	}
	if op.Security != nil && len(op.Security) == 0 {
		suivant(ctx)
		return
	}
	champs := strings.Fields(ctx.Header("Authorization"))
	err := error(identification)
	var a acteur
	if len(champs) == 2 && strings.EqualFold(champs[0], "Bearer") {
		a, err = s.identifier(ctx.Context(), champs[1])
	}
	if err != nil {
		if errors.Is(err, identification) {
			ctx.SetHeader("WWW-Authenticate", "Bearer")
			huma.WriteErr(api, ctx, http.StatusUnauthorized, "")
		} else {
			log.Print(err)
			huma.WriteErr(api, ctx, http.StatusInternalServerError, "")
		}
		return
	}
	if op.OperationID == "reserver" && !a.reserver {
		huma.WriteErr(api, ctx, http.StatusForbidden, "")
		return
	}
	suivant(huma.WithValue(ctx, cleActeur{}, a))
}

func apiStudio(routeur *http.ServeMux, s studio) huma.API {
	cfg := configurationContrat()
	api := humago.New(routeur, cfg)
	api.UseMiddleware(func(ctx huma.Context, suivant func(huma.Context)) {
		requete, annuler := context.WithTimeout(ctx.Context(), 12*time.Second)
		defer annuler()
		s.autoriser(api, huma.WithContext(ctx, requete), suivant)
	})

	huma.Register(api, huma.Operation{
		Method: http.MethodPost, Path: "/sessions", OperationID: "entrer",
		Description: "Ouvre une session personnelle pour une heure par défaut, sans prolongation. Cinq échecs en une minute limitent la tentative suivante du même identifiant.",
		Security:    []map[string][]string{},
		Errors:      []int{400, 401, 408, 413, 415, 429},
	}, func(ctx context.Context, in *struct{ Body Entree }) (*struct{ Body Session }, error) {
		session, err := s.connecter(ctx, in.Body)
		if err != nil {
			return nil, refus(err)
		}
		return &struct{ Body Session }{session}, nil
	})

	huma.Register(api, huma.Operation{
		Method: http.MethodDelete, Path: "/sessions", OperationID: "sortir",
		Description: "Révoque uniquement la session présentée.",
		Errors:      []int{401},
	}, func(ctx context.Context, _ *struct{}) (*struct{}, error) {
		err := s.revoquer(ctx, ctx.Value(cleActeur{}).(acteur))
		if err != nil {
			return nil, refus(err)
		}
		return &struct{}{}, nil
	})

	huma.Register(api, huma.Operation{
		Method: http.MethodGet, Path: "/creneaux", OperationID: "lister",
		Description: "Liste les créneaux strictement futurs de son client dans l’ordre des débuts, y compris pour le lecteur. Ignore les paramètres de requête inconnus.",
		Errors:      []int{401},
	}, func(ctx context.Context, _ *struct{}) (*listeCreneaux, error) {
		liste, err := s.lister(ctx, ctx.Value(cleActeur{}).(acteur))
		if err != nil {
			return nil, refus(err)
		}
		return &listeCreneaux{liste}, nil
	})

	huma.Register(api, huma.Operation{
		Method: http.MethodPost, Path: "/reservations", OperationID: "reserver",
		Description: "Vérifie la session, le droit actuel /studio#reserver, le corps et le client du créneau. Une reprise personnelle réussit même après le début. La réservation et sa trace sont atomiques.",
		Errors:      []int{400, 401, 403, 404, 408, 409, 413, 415},
	}, func(ctx context.Context, in *struct{ Body Demande }) (*struct{ Body Reservation }, error) {
		err := s.reserver(ctx, ctx.Value(cleActeur{}).(acteur), in.Body.Reference)
		if err != nil {
			return nil, refus(err)
		}
		return &struct{ Body Reservation }{Reservation{in.Body.Reference, aMoi}}, nil
	})

	return api
}
