package main

import "github.com/danielgtaylor/huma/v2"

func configurationContrat() huma.Config {
	cfg := huma.DefaultConfig("Studio des lucioles", "0.1.0")
	cfg.OpenAPIPath, cfg.DocsPath, cfg.SchemasPath = "", "", ""
	cfg.CreateHooks = nil
	cfg.OpenAPI.OpenAPI = "3.1.1"
	cfg.Info.Description = "Créneaux fictifs de 30 minutes, en UTC. Les corps JSON sont fermés. Les créneaux et les en-têtes protègent les données d’autrui."
	cfg.Servers = []*huma.Server{{
		URL:        "https://studio-lucioles.example",
		Extensions: map[string]any{"x-atelier-environment": "demo"},
	}}
	cfg.Security = []map[string][]string{{"JetonStudio": {}}}
	cfg.Components.SecuritySchemes = map[string]*huma.SecurityScheme{
		"JetonStudio": {Type: "http", Scheme: "bearer", Description: "Jeton individuel opaque obtenu par entrer."},
	}
	cfg.OnAddOperation = []huma.AddOpFunc{decrireReponses}
	return cfg
}

func decrireReponses(_ *huma.OpenAPI, op *huma.Operation) {
	descriptions := map[string]string{
		"400": "Corps absent ou illisible (urn:studio:invalide).",
		"401": "Identifiants incorrects ou session absente, inconnue, expirée ou révoquée (urn:studio:identification).",
		"403": "Droit de réserver absent, quelle que soit la cible (urn:studio:interdit).",
		"404": "Créneau absent ou hors client (urn:studio:introuvable).",
		"408": "Délai de lecture du corps dépassé (urn:studio:invalide).",
		"409": "Créneau dont le début est atteint (urn:studio:commence) ou créneau futur déjà réservé par autrui (urn:studio:occupe).",
		"413": "Corps trop volumineux (urn:studio:invalide).",
		"415": "Type de contenu non pris en charge (urn:studio:invalide).",
		"422": "Corps non conforme ou contenant des champs superflus (urn:studio:invalide).",
		"429": "Limite de connexion atteinte pour cet identifiant (urn:studio:trop-de-tentatives).",
		"500": "Erreur interne (urn:studio:erreur-interne).",
	}
	succes := map[string]string{
		"entrer":   "Session personnelle avec les seules actions permises.",
		"lister":   "Liste éventuellement vide, vue par la personne connectée.",
		"reserver": "Même confirmation pour une réservation avec trace ou sa reprise sans écriture.",
	}
	descriptions["200"] = succes[op.OperationID]
	descriptions["204"] = "Session révoquée, corps vide."
	for statut, reponse := range op.Responses {
		reponse.Description = descriptions[statut]
	}
	op.Responses["401"].Headers = map[string]*huma.Param{
		"WWW-Authenticate": {Description: "Schéma Bearer.", Required: true, Schema: &huma.Schema{Type: "string"}},
	}
	if reponse := op.Responses["429"]; reponse != nil {
		reponse.Headers = map[string]*huma.Param{
			"Retry-After": {Description: "Nombre de secondes avant une nouvelle tentative.", Required: true, Schema: &huma.Schema{Type: "integer"}},
		}
	}
	if op.OperationID == "reserver" {
		op.Responses["500"].Description = "Erreur interne (urn:studio:erreur-interne). Un échec d’écriture annule la réservation et sa trace."
	}
}
