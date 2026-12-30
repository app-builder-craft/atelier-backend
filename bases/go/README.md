# Créer un service Go

Copie ce dossier à une révision fixée, depuis la racine du dépôt.

```sh
mkdir /chemin/vers/un/dossier-neuf
git archive HEAD:bases/go | tar -xf - -C /chemin/vers/un/dossier-neuf
cd /chemin/vers/un/dossier-neuf
go mod edit -module exemple.org/mon-service
```

1. Dans `service.go`, complète `definir` avec le nom, le serveur publié et le préfixe des refus, par exemple `urn:carnet`. C’est le point d’entrée prévu pour le métier.
2. Dans tes fichiers Go, déclare les opérations avec `huma.Register` et des structs JSON fermés. Branche la fonction dans `operations`. Une session est exigée par défaut. Déclare `Security: []map[string][]string{}` pour une opération publique approuvée. Pour une action protégée, ajoute `Metadata: map[string]any{"droit": nomDuDroit}`. Le contrôle précède la lecture du corps. Lis l’identité avec `personneConnectee(ctx)` et filtre par son client.
3. Déclare dans `droits` une fonction qui rend les droits actuels d’une personne. Le même nom de droit sert aux opérations, à la visibilité d’une rubrique (`droit`, facultatif) et à ses `actions`. Déclare les rubriques dans `menu`. Si une écriture attend un verrou, relis le droit et l’état décisif dans la transaction après l’attente.
4. Déclare tes `motif` avec code, titre, statut et description, référence-les dans `motifs`, ajoute leurs statuts à `Errors` dans Huma et renvoie `refus(err)` depuis tes handlers. Le préfixe et les descriptions OpenAPI viennent de ces déclarations.
5. Ajoute un fichier SQL dans `migrations/`, embarque-le avec `//go:embed`, puis renseigne `schema`. Écris la fonction de données fictives dans `preparer`. `preparerEssai` prépare clients, profils et comptes, puis appelle ton insertion dans la même transaction. Déclare dans `preuves` la table et le SELECT de chaque lecture de preuve.

Garde les fichiers communs qui gèrent les sessions, la garde, les réponses, le banc et les contrôles. Garde les mots de passe fictifs dans les données d’essai. Mets les binaires Go et PostgreSQL dans le PATH et exporte `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` vers une base jetable. Le service écoute en boucle locale sur `SERVICE_PORT` (8150 par défaut).

```sh
go run . contrat > contrat.json
make verifier
./banc demarrer --session 3600
./banc preparer
# La base seule fournit le compte demo, mot de passe EXEMPLE-demo.
./banc arreter
```

`contrat.json` est le contrat publié. `make verifier` échoue si le service n’y correspond plus. Régénère-le quand tu changes une opération, et relis la différence.
