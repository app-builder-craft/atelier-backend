using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.OpenApi;

namespace Atelier;

internal static class Contrat
{
    private const string SchemaJeton = "Jeton";

    public static void Configurer(OpenApiOptions options, ServicePublie service)
    {
        options.AddDocumentTransformer((document, contexte, _) =>
        {
            VerifierRoutes(document, contexte.ApplicationServices.GetRequiredService<EndpointDataSource>());
            document.Info.Title = service.Nom;
            document.Info.Version = "0.1.0";
            document.Info.Description = (service.Description + " Accept-Language choisit la langue des textes (français par défaut).").Trim();
            document.Servers = [new() { Url = service.Adresse }];
            document.Components ??= new();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[SchemaJeton] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                Description = "Jeton personnel opaque délivré par entrer."
            };
            document.Security = [new() { [new(SchemaJeton, document)] = [] }];
            var motifs = contexte.DescriptionGroups.SelectMany(groupe => groupe.Items)
                .SelectMany(api => api.ActionDescriptor.EndpointMetadata.OfType<Refus.Motif>());
            var types = Refus.Documentes.Concat(motifs).Where(motif => motif != Signaux.TropDeFlux && motif != Signaux.Indisponible).Select(service.Type).Distinct(StringComparer.Ordinal);
            ((OpenApiSchema)((OpenApiSchema)document.Components.Schemas!["ProblemDetails"]).Properties!["type"]).Enum =
                types.Select(type => (JsonNode)JsonValue.Create(type)!).ToList();
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, contexte, _) =>
        {
            var metadonnees = contexte.Description.ActionDescriptor.EndpointMetadata;
            if (metadonnees.OfType<IAllowAnonymous>().Any())
                operation.Security = [];
            else
            {
                var menu = contexte.ApplicationServices.GetRequiredService<PageMenu[]>();
                var droits = metadonnees.OfType<Droit>().Select(droit =>
                {
                    var page = menu.FirstOrDefault(page => page.Actions.Contains(droit));
                    return page is null ? droit.Action : $"{page.Chemin}#{droit.Action}";
                }).Distinct(StringComparer.Ordinal).ToList();
                if (droits.Count > 0)
                    operation.Security = [new() { [new(SchemaJeton, contexte.Document)] = droits }];
            }
            return Task.CompletedTask;
        });
        options.AddSchemaTransformer((schema, contexte, _) =>
        {
            // L'export d'une énumération écrite en texte omet son type.
            if (contexte.JsonTypeInfo.Type.IsEnum)
                schema.Type = JsonSchemaType.String;
            if (contexte.JsonTypeInfo.Type == typeof(ProblemDetails))
            {
                schema.Required = new HashSet<string> { "type", "title", "status" };
                schema.Properties!["type"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String
                };
                schema.Properties["title"] = new OpenApiSchema { Type = JsonSchemaType.String };
                schema.Properties["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer };
                schema.Properties["detail"] = new OpenApiSchema { Type = JsonSchemaType.String };
                schema.Properties["instance"] = new OpenApiSchema { Type = JsonSchemaType.String };
            }
            return Task.CompletedTask;
        });
    }

    private static void VerifierRoutes(OpenApiDocument document, EndpointDataSource source)
    {
        var exportees = document.Paths.SelectMany(chemin =>
            (chemin.Value.Operations ?? []).Keys.Select(methode => $"{methode} {chemin.Key}")).ToHashSet();
        var enregistrees = new HashSet<string>();
        foreach (var route in source.Endpoints.OfType<RouteEndpoint>())
        {
            var chemin = "/" + string.Join("/", route.RoutePattern.PathSegments.Select(segment =>
                string.Concat(segment.Parts.Select(partie => partie switch
                {
                    RoutePatternParameterPart parametre => $"{{{parametre.Name}}}",
                    RoutePatternLiteralPart litteral => litteral.Content,
                    RoutePatternSeparatorPart separateur => separateur.Content,
                    _ => throw new InvalidOperationException($"Segment de route inconnu : {partie}")
                }))));
            var methodes = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            foreach (var methode in methodes is { Count: > 0 } ? methodes : ["*"])
                enregistrees.Add($"{methode} {chemin}");
        }
        var manquantes = enregistrees.Except(exportees).Order();
        var fantomes = exportees.Except(enregistrees).Order();
        if (!enregistrees.SetEquals(exportees))
            throw new InvalidOperationException(
                $"Routes sans opération exportée : [{string.Join(", ", manquantes)}]. " +
                $"Opérations sans route enregistrée : [{string.Join(", ", fantomes)}].");
    }

    public static RouteHandlerBuilder DecrireCorps<T>(this RouteHandlerBuilder route, string media = "application/json") =>
        route.AddOpenApiOperationTransformer(async (operation, contexte, ct) =>
        {
            var schema = await contexte.GetOrCreateSchemaAsync(typeof(T), cancellationToken: ct);
            contexte.Document!.AddComponent(typeof(T).Name, schema);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    [media] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(typeof(T).Name, contexte.Document) }
                }
            };
        });

    public static RouteHandlerBuilder DecrireRefus(this RouteHandlerBuilder route, params Refus.Motif[] motifs)
    {
        route.WithMetadata(motifs.Cast<object>().ToArray());
        foreach (var statut in motifs.Select(motif => motif.Statut).Distinct())
            route.ProducesProblem(statut);
        return route.AddOpenApiOperationTransformer((operation, contexte, _) =>
        {
            var service = contexte.ApplicationServices.GetRequiredService<ServicePublie>();
            foreach (var groupe in motifs.GroupBy(motif => motif.Statut))
            {
                var reponse = (OpenApiResponse)operation.Responses![groupe.Key.ToString(CultureInfo.InvariantCulture)];
                reponse.Description = string.Join(" / ", groupe.Select(motif => $"{motif.Titre} ({service.Type(motif)})"));
                if (groupe.Key == 401)
                    reponse.Headers = new Dictionary<string, IOpenApiHeader> { ["WWW-Authenticate"] = Entete(JsonSchemaType.String, "Schéma Bearer.") };
                if (groupe.Key == 429)
                    reponse.Headers = new Dictionary<string, IOpenApiHeader> { ["Retry-After"] = Entete(JsonSchemaType.Integer, "Secondes avant un nouvel essai.") };
            }
            return Task.CompletedTask;
        });
    }

    private static OpenApiHeader Entete(JsonSchemaType type, string description) => new()
    {
        Required = true,
        Description = description,
        Schema = new OpenApiSchema { Type = type }
    };
}
