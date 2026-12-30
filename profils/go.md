# Profil Go

Créer le module avec `go mod init`, puis partir de `net/http`, `context`, `database/sql` et `testing`. Avec PostgreSQL, utiliser l’adaptateur `pgx/v5/stdlib`. Garder les migrations dans des fichiers SQL. Utiliser `BeginTx` avec le contexte de la requête et `defer tx.Rollback()`. Vérifier les reprises et la concurrence sur PostgreSQL.

Quand l’OpenAPI et la validation des corps sont demandés, Huma et son adaptateur `humago` réutilisent les structs des opérations. Huma infère les formes JSON, les champs requis et les statuts de succès. Les tags ajoutent les contraintes comme les énumérations. Une liste de statuts d’erreur active la génération de leurs schémas et ajoute automatiquement 422 pour les opérations avec corps, ainsi que 500. Exporter l’objet OpenAPI directement avec `json.Encoder`. [Validation Huma](https://huma.rocks/features/request-validation/)

Faire passer l’authentification et les droits par un middleware avant la validation. Déclarer la sécurité, les autres statuts et les en-têtes dans l’OpenAPI. Remplacer la fabrique d’erreurs par un problème public stable. Les détails Huma peuvent contenir une valeur rejetée, voire le corps illisible. Désactiver les routes documentaires et le transformateur de liens si le contrat exige des corps exacts et des chemins stricts. Vérifier aussi `HEAD`, que `ServeMux` associe à GET. Un slice nil produit `null`, ou disparaît avec `omitempty`. Initialiser les tableaux vides destinés au client et déclarer leur non-nullabilité. [Registre Huma](https://huma.rocks/features/json-schema-registry/)

Vérifier avec `gofmt`, `go vet ./...`, `go test -race ./...` et `go tool govulncheck ./...`. Déclarer govulncheck comme outil du module pour fixer sa version.

Ne tiens aucune connexion à la base pendant un calcul long comme celui d’un mot de passe : les autres demandes attendraient. La base refuse le caractère nul au décodage JSON, avant le métier. Sous Huma, active `ValidateStrictCasing` pour respecter exactement la casse publiée. Huma 2.41 refuse déjà les clés JSON répétées.
