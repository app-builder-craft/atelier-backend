package main

import (
	_ "embed"

	"github.com/danielgtaylor/huma/v2"
)

//go:embed migrations/002_studio.sql
var schemaStudio string

func definir() definition {
	return definition{
		nom:         "Studio des lucioles",
		description: "Créneaux fictifs de 30 minutes, en UTC. Les corps JSON sont fermés. Les créneaux et les en-têtes protègent les données d’autrui.",
		serveur: huma.Server{
			URL:        "https://studio-lucioles.example",
			Extensions: map[string]any{"x-atelier-environment": "demo"},
		},
		prefixe:    "urn:studio",
		nomJeton:   "JetonStudio",
		operations: operationsStudio,
		droits:     droitsStudio,
		menu:       []rubrique{{titre: "Studio", chemin: "/studio", actions: []string{droitReserver}}},
		motifs:     []motif{introuvable, commence, creneauOccupe},
		schema:     schemaStudio,
		preparer:   preparerStudio,
		preuves: map[string]preuve{
			"reservations": {"reservations", "SELECT id, client, creneau, personne, date FROM reservations ORDER BY id"},
			"traces":       {"traces", "SELECT id, client, creneau, personne, date, reservation FROM traces ORDER BY id"},
		},
	}
}
