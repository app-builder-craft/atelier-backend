using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Atelier;

internal static class Contrat
{
    private const string SchemaJeton = "Jeton";

    public static void Configurer(OpenApiOptions options, ServicePublie service)
    {
        options.AddDocumentTransformer((document, contexte, _) =>
        {
            document.Info.Title = service.Nom;
            document.Info.Version = "0.1.0";
            document.Info.Description = service.Description;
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
            var types = Refus.Documentes.Concat(motifs).Select(service.Type).Distinct(StringComparer.Ordinal);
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

    public static RouteHandlerBuilder DecrireCorps<T>(this RouteHandlerBuilder route) =>
        route.AddOpenApiOperationTransformer(async (operation, contexte, ct) =>
        {
            var schema = await contexte.GetOrCreateSchemaAsync(typeof(T), cancellationToken: ct);
            contexte.Document!.AddComponent(typeof(T).Name, schema);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    ["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(typeof(T).Name, contexte.Document) }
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
