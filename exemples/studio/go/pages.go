package main

import (
	"context"
	"encoding/json"
	"mime"
	"os"
	"reflect"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"

	"github.com/danielgtaylor/huma/v2"
)

const mediaPage = "application/a2ui+json"

var formatPage = motif{"invalide", "Format de page indisponible", 406, "Aucune variante compatible"}

type documentPage []map[string]json.RawMessage
type variantePage struct {
	Surface, Client string
	Depuis          int64
	Droit           bool
	Messages        documentPage
}

func (v variantePage) geste() bool { return v.Surface == "reservation" && v.Droit }

func pagesPubliees() map[string]variantePage {
	fichier := os.Getenv("PAGES_PUBLIEES")
	if fichier == "" {
		fichier = "pages/publie.json"
	}
	octets, err := os.ReadFile(fichier)
	if err != nil {
		return nil
	}
	var pages map[string]variantePage
	if json.Unmarshal(octets, &pages) != nil {
		return nil
	}
	return pages
}

var produitMobile = regexp.MustCompile("^[!#$%&'*+.^_`|~0-9A-Za-z-]+/([0-9]+)(?:[ \t]|$)")

// Seul le premier produit annonce la version. Les droits se vérifient séparément.
func versionMobile(agent string) int64 {
	produit := produitMobile.FindStringSubmatch(agent)
	if produit == nil {
		return 0
	}
	version, err := strconv.ParseInt(produit[1], 10, 32)
	if err != nil {
		return 0
	}
	return version
}

func variante(pages map[string]variantePage, nom, client string, version int64, droit bool) (variantePage, error) {
	var choix variantePage
	err := error(introuvable)
	for _, page := range pages {
		if page.Surface != nom || page.Client != client {
			continue
		}
		if page.Droit && !droit {
			if err == introuvable {
				err = interdit
			}
			continue
		}
		err = formatPage
		if page.Depuis <= version && (page.Depuis > choix.Depuis ||
			(page.Depuis == choix.Depuis && page.Droit)) {
			choix = page
		}
	}
	if choix.Depuis == 0 {
		return choix, err
	}
	return choix, nil
}

func menuPages(agent, client string, droits []string) []EntreeMenu {
	version := versionMobile(agent)
	if version == 0 {
		return nil
	}
	pages := pagesPubliees()
	droit := slices.Contains(droits, droitReserver)
	surfaces := map[string]bool{}
	var menu []EntreeMenu
	for _, page := range pages {
		nom := page.Surface
		if surfaces[nom] {
			continue
		}
		surfaces[nom] = true
		if choix, err := variante(pages, nom, client, version, droit); err == nil {
			actions := []string{}
			if choix.geste() {
				actions = append(actions, droitReserver)
			}
			menu = append(menu, EntreeMenu{nom, "/" + nom, actions})
		}
	}
	slices.SortFunc(menu, func(a, b EntreeMenu) int { return strings.Compare(a.Chemin, b.Chemin) })
	return menu
}

func acceptePage(accept string) bool {
	if accept == "" {
		return true
	}
	meilleur, qualite := -1, 0.0
	for _, choix := range strings.Split(accept, ",") {
		media, params, err := mime.ParseMediaType(strings.TrimSpace(choix))
		if err != nil {
			continue
		}
		rang := slices.Index([]string{"*/*", "application/*", mediaPage}, media)
		if rang < 0 {
			continue
		}
		q := 1.0
		if valeur, ok := params["q"]; ok {
			q, err = strconv.ParseFloat(valeur, 64)
			delete(params, "q")
			if err != nil || !(q >= 0 && q <= 1) {
				continue
			}
		}
		if len(params) == 0 && (rang > meilleur || (rang == meilleur && q < qualite)) {
			meilleur, qualite = rang, q
		}
	}
	return qualite > 0
}

type lirePage struct {
	Page string `path:"page"`
}
type entetesPage struct{}

func tous(ctx huma.Context, nom string) string {
	var valeurs []string
	ctx.EachHeader(func(cle, valeur string) {
		if strings.EqualFold(cle, nom) {
			valeurs = append(valeurs, valeur)
		}
	})
	return strings.Join(valeurs, ",")
}

type messageGeste struct {
	Version string     `json:"version" enum:"v0.9"`
	Action  actionPage `json:"action"`
}
type actionPage struct {
	Nom      string    `json:"name"`
	Surface  string    `json:"surfaceId"`
	Source   string    `json:"sourceComponentId"`
	Instant  time.Time `json:"timestamp"`
	Contexte Demande   `json:"context"`
}
type messagesChamp []string

func (messagesChamp) Schema(huma.Registry) *huma.Schema {
	return &huma.Schema{Type: huma.TypeArray, Items: &huma.Schema{Type: huma.TypeString}}
}

type erreurGeste struct {
	Probleme
	Champs map[string]messagesChamp `json:"errors" required:"true" nullable:"false"`
}

func invaliderGeste(pointeur string) erreurGeste {
	return erreurGeste{invalide.probleme(422), map[string]messagesChamp{pointeur: {"Valeur non valide."}}}
}

func (s studio) ouvrirPage(ctx context.Context, nom string, geste bool) (documentPage, bool, error) {
	a := personneConnectee(ctx)
	entetes := ctx.Value(entetesPage{}).(huma.Context)
	droits, err := droitsStudio(ctx, s.db, a.identifiant)
	if err != nil {
		return nil, false, err
	}
	droit := slices.Contains(droits, droitReserver)
	page, err := variante(pagesPubliees(), nom, a.client, versionMobile(entetes.Header("User-Agent")), droit)
	if err != nil {
		return nil, false, err
	}
	if geste && !page.geste() {
		return nil, false, interdit
	}
	if !acceptePage(tous(entetes, "Accept")) {
		return nil, false, formatPage
	}
	return page.Messages, page.geste(), nil
}

func (s studio) afficherPage(ctx context.Context, page documentPage, donnees bool, confirmation *Reservation) (*huma.StreamResponse, error) {
	if donnees {
		if confirmation == nil {
			creneaux, err := s.lister(ctx, personneConnectee(ctx))
			if err != nil {
				return nil, refus(err)
			}
			confirmation = &Reservation{Etat: "Aucun créneau"}
			if len(creneaux) > 0 {
				confirmation = &Reservation{creneaux[0].Reference, creneaux[0].Etat}
			}
		}
		valeurs, err := json.Marshal(map[string]any{"surfaceId": "reservation", "path": "/", "value": map[string]string{
			"creneau": confirmation.Reference, "etat": confirmation.Etat,
		}})
		if err != nil {
			return nil, refus(err)
		}
		page[2]["updateDataModel"] = valeurs
	}
	return &huma.StreamResponse{Body: func(ctx huma.Context) {
		ctx.SetHeader("Content-Type", mediaPage)
		ctx.SetHeader("Cache-Control", "private, no-store")
		ctx.SetHeader("Vary", "Accept, User-Agent")
		ctx.SetStatus(200)
		_ = json.NewEncoder(ctx.BodyWriter()).Encode(page)
	}}, nil
}

func (s studio) pages(api huma.API) {
	registre := api.OpenAPI().Components.Schemas
	intro := func(id, chemin, methode string) huma.Operation {
		return huma.Operation{Method: methode, Path: chemin, OperationID: id, DefaultStatus: 200, Middlewares: huma.Middlewares{func(ctx huma.Context, suite func(huma.Context)) { suite(huma.WithValue(ctx, entetesPage{}, ctx)) }},
			Errors: []int{403, 404, 406}, Responses: map[string]*huma.Response{"200": {
				Description: "Page A2UI", Content: map[string]*huma.MediaType{mediaPage: {Schema: &huma.Schema{Type: "array", Items: &huma.Schema{Type: "object"}}}},
			}},
		}
	}
	huma.Register(api, intro("lire-page", "/pages/{page}", "GET"), func(ctx context.Context, in *lirePage) (*huma.StreamResponse, error) {
		page, donnees, err := s.ouvrirPage(ctx, in.Page, false)
		if err != nil {
			return nil, refus(err)
		}
		return s.afficherPage(ctx, page, donnees, nil)
	})
	op := intro("agir-page", "/pages/{page}/actions", "POST")
	op.MaxBodyBytes = 16 * 1024
	op.Errors = append(op.Errors, 409)
	op.RequestBody = &huma.RequestBody{Required: true, Content: map[string]*huma.MediaType{mediaPage: {}}}
	huma.Register(api, op, func(ctx context.Context, in *struct {
		Page    string `path:"page"`
		RawBody []byte `contentType:"application/a2ui+json"`
	}) (*huma.StreamResponse, error) {
		page, donnees, err := s.ouvrirPage(ctx, in.Page, true)
		if err != nil {
			return nil, refus(err)
		}
		media, _, err := mime.ParseMediaType(tous(ctx.Value(entetesPage{}).(huma.Context), "Content-Type"))
		if err != nil || media != mediaPage {
			return nil, invalide.probleme(415)
		}
		creneau, pointeur := lireGeste(registre, in.RawBody)
		if pointeur != "" {
			return nil, invaliderGeste(pointeur)
		}
		if err := s.reserver(ctx, personneConnectee(ctx), creneau); err != nil {
			return nil, refus(err)
		}
		return s.afficherPage(ctx, page, donnees, &Reservation{creneau, aMoi})
	})
	// Huma installe d’abord ses formes génériques pour le corps brut et les refus.
	op.RequestBody.Content[mediaPage].Schema = registre.Schema(reflect.TypeFor[messageGeste](), true, "")
	op.Responses["422"] = &huma.Response{Description: "Geste invalide avec pointeurs", Content: map[string]*huma.MediaType{mediaProbleme: {Schema: registre.Schema(reflect.TypeFor[erreurGeste](), true, "")}}}
}

func lireGeste(registre huma.Registry, octets []byte) (string, string) {
	var corps map[string]any
	if decoderCorps(octets, &corps) != nil {
		return "", "/action"
	}
	action, _ := corps["action"].(map[string]any)
	instant, _ := action["timestamp"].(string)
	if _, err := time.Parse(time.RFC3339, instant); err != nil || len(corps) != 2 ||
		len(action) != 5 || corps["version"] != "v0.9" {
		return "", "/action"
	}
	switch {
	case action["name"] != droitReserver:
		return "", "/action/name"
	case action["surfaceId"] != "reservation":
		return "", "/action/surfaceId"
	case action["sourceComponentId"] != "envoyer":
		return "", "/action/sourceComponentId"
	}
	contexte, _ := action["context"].(map[string]any)
	for cle := range contexte {
		if cle != "creneau" {
			return "", "/action/context"
		}
	}
	// Le geste et l'opération directe utilisent le même schéma métier.
	schema := registre.Schema(reflect.TypeFor[Demande](), true, "")
	resultat := &huma.ValidateResult{}
	huma.Validate(registre, schema, huma.NewPathBuffer(nil, 0), huma.ModeWriteToServer, contexte, resultat)
	if len(resultat.Errors) > 0 {
		return "", "/creneau"
	}
	return contexte["creneau"].(string), ""
}
