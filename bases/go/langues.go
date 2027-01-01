package main

import (
	"context"
	"embed"
	"encoding/json"
	"fmt"
	"net/http"
	"slices"
	"strings"

	"github.com/danielgtaylor/huma/v2"
	"golang.org/x/text/language"
)

//go:embed langues.json textes*.json
var ressourcesLangues embed.FS

type cleLangue struct{}

var langues []string
var textes = map[string]map[string]string{}

func chargerLangues() error {
	manifeste, _ := ressourcesLangues.ReadFile("langues.json")
	if err := json.Unmarshal(manifeste, &langues); err != nil || len(langues) == 0 || langues[0] != "fr" {
		return fmt.Errorf("langues.json doit commencer par fr")
	}
	for i, nom := range langues {
		if _, err := language.Parse(nom); err != nil || nom != strings.ToLower(nom) || slices.Contains(langues[:i], nom) {
			return fmt.Errorf("langue invalide ou répétée : %s", nom)
		}
	}
	for _, fichier := range []string{"textes.json", "textes-studio.json"} {
		octets, err := ressourcesLangues.ReadFile(fichier)
		if err != nil {
			continue
		}
		var catalogue map[string]map[string]string
		if err := json.Unmarshal(octets, &catalogue); err != nil {
			return fmt.Errorf("%s : %w", fichier, err)
		}
		for source, traductions := range catalogue {
			if _, existe := textes[source]; existe {
				return fmt.Errorf("texte déclaré deux fois : %s", source)
			}
			textes[source] = traductions
		}
	}
	for _, motif := range append(motifsDeclares(), tropDeFlux, signalIndisponible) {
		if _, existe := textes[motif.titre]; !existe {
			textes[motif.titre] = nil
		}
	}
	for _, rubrique := range projet.menu {
		if _, existe := textes[rubrique.titre]; !existe {
			textes[rubrique.titre] = nil
		}
	}
	for source, traductions := range textes {
		for _, langue := range langues[1:] {
			if strings.TrimSpace(traductions[langue]) == "" {
				return fmt.Errorf("traduction manquante (%s) : %s", langue, source)
			}
		}
	}
	return nil
}

func choisirLangue(lignes []string) string {
	var choix string
	var maximum float32
	for entree := range strings.SplitSeq(strings.Join(lignes, ","), ",") {
		plage, _, _ := strings.Cut(entree, ";")
		plage = strings.ToLower(strings.TrimSpace(plage))
		_, poids, err := language.ParseAcceptLanguage(entree)
		if err != nil || len(poids) == 0 || !(poids[0] > maximum && poids[0] <= 1) || plage == "*" {
			continue
		}
		for plage != "" && !slices.Contains(langues, plage) {
			plage = plage[:max(0, strings.LastIndexByte(plage, '-'))]
		}
		if plage != "" {
			choix, maximum = plage, poids[0]
		}
	}
	return choix
}

func langueDe(ctx context.Context) string {
	langue, _ := ctx.Value(cleLangue{}).(string)
	return langue
}

func traduire(ctx context.Context, source string) string {
	if langue := langueDe(ctx); langue != "" && langue != "fr" {
		if texte := textes[source][langue]; texte != "" {
			return texte
		}
	}
	return source
}

func entetesLangue(ctx huma.Context, statut string) {
	if langue := langueDe(ctx.Context()); langue != "" {
		ctx.AppendHeader("Vary", "Accept-Language")
		if statut != "304" {
			ctx.SetHeader("Content-Language", langue)
		}
	}
}

func localiserReponse(ctx huma.Context, statut string, corps any) (any, error) {
	switch valeur := corps.(type) {
	case Probleme:
		valeur.Titre = traduire(ctx.Context(), valeur.Titre)
		corps = valeur
	case Session, ProjectionSession:
	default:
		return corps, nil
	}
	entetesLangue(ctx, statut)
	return corps, nil
}

func languesHTTP(suivant http.Handler) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		langue := choisirLangue(r.Header.Values("Accept-Language"))
		suivant.ServeHTTP(w, r.WithContext(context.WithValue(r.Context(), cleLangue{}, langue)))
	}
}
