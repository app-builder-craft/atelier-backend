package main

import (
	"context"
	"database/sql"

	"github.com/danielgtaylor/huma/v2"
)

type definition struct {
	nom, description, prefixe string
	serveur                   huma.Server
	nomJeton                  string
	operations                func(huma.API, *sql.DB)
	droits                    func(context.Context, lecteur, string) ([]string, error)
	menu                      []rubrique
	motifs                    []motif
	schema                    string
	preparer                  func(context.Context, *sql.DB, []string) (any, error)
	preuves                   map[string]preuve
}

type rubrique struct {
	titre, chemin, droit string
	actions              []string
}

type preuve struct {
	table, lecture string
}

var projet definition
