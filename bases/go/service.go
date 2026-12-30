package main

import "github.com/danielgtaylor/huma/v2"

func definir() definition {
	return definition{
		nom:     "Service local",
		serveur: huma.Server{URL: "https://service.example"},
		prefixe: "urn:service",
	}
}
