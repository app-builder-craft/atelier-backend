# ASP.NET Core 11

## Documentation installée

Lis `dotnet --list-runtimes`, le TFM et `dotnet list package`. Sur Microsoft Learn, sélectionne la version du TFM et demande `Accept: text/markdown` sur la même URL. Vérifie une signature au tag du runtime ou du paquet installé. [Minimal APIs .NET 11](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis?view=aspnetcore-11.0), [source ASP.NET Core v11.0.1](https://raw.githubusercontent.com/dotnet/aspnetcore/v11.0.1/src/Http/Routing/src/Builder/EndpointRouteBuilderExtensions.cs), [Npgsql v11.0.0](https://github.com/npgsql/npgsql/tree/v11.0.0).

Garde le plafond JSON de 30 000 000 octets. Sur le seul point d’entrée du fichier, fixe `IHttpMaxRequestBodySizeFeature.MaxRequestBodySize` avant la lecture du corps. [Kestrel](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options?view=aspnetcore-11.0#maximum-request-body-size)

Partir de `dotnet new web` dans un projet `net11.0`. Déclarer les Minimal APIs avec des DTO et des `TypedResults`. Créer la solution avec `dotnet new sln`. Pour PostgreSQL, enregistrer un `NpgsqlDataSource` et garder les migrations et les transactions en SQL quand le modèle tient en quelques tables.

ASP.NET Core fournit les politiques d’autorisation, `ProblemDetails` et les limiteurs. Une politique de repli authentifiée ferme les routes. Marquer explicitement les opérations publiques et appliquer une politique à chaque action qui exige un droit. Pour des jetons opaques, le gestionnaire du schéma Bearer peut relire la session et le droit courant en base. Les limiteurs natifs comptent les demandes. Un quota d’échecs de connexion requiert le résultat de l’identification et une fenêtre par identifiant.

Le binding JSON typé peut convertir les erreurs de forme en 400. Le routage peut aussi sélectionner un 415 avant la politique de l’opération. Pour distinguer 400 de 422 et préserver l’ordre des refus, lire le JSON dans le gestionnaire autorisé, désérialiser strictement et valider le DTO. `JsonUnmappedMemberHandling.Disallow` ferme les objets. Le writer Problem Details par défaut peut ajouter un identifiant de trace. Vérifier le corps entier quand deux refus doivent être identiques.

Ajouter `Microsoft.AspNetCore.OpenApi` et `Microsoft.Extensions.ApiDescription.Server` pour l’export MSBuild. `AddOpenApi` suffit côté routes. Le générateur découvre les réponses typées, les tableaux et les schémas des DTO. Déclarer les corps lus explicitement, les refus, leurs en-têtes et la sécurité dans les métadonnées. Une énumération écrite en texte sort sans `type` : l’ajouter par un transformateur de schéma. Exporter dans un dossier à part et comparer au contrat publié, que la compilation écraserait sinon. L’export exécute le programme pendant la compilation : tout ce qui touche la base au démarrage doit s’abstenir quand l’assembly d’entrée est `GetDocument.Insider`. Le mode OpenAPI 3.1 du SDK utilisé écrit 3.1.2.

Pour une dépréciation consentie, encadre l’appel par `#pragma warning disable` et `#pragma warning restore` avec le seul diagnostic et la raison.

## Versions disponibles

Depuis la racine du service, lance cette consultation en dehors de `./verifier`.

```sh
dotnet list package --outdated --no-restore || printf '%s\n' 'Consultation des versions indisponible.' >&2
```

Lance `dotnet restore` au préalable pour disposer des dépendances résolues. [Documentation](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-package-list)
