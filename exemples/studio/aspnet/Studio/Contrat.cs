using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Studio;

internal static class Contrat
{
    private const string SchemaJeton = "JetonStudio";

    public static void Configurer(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Studio des lucioles";
            document.Info.Version = "0.1.0";
            document.Info.Description = "Créneaux de 30 minutes, débuts en UTC. Les paramètres de requête inconnus sont ignorés.";
            document.Servers = [new() { Url = "https://studio-lucioles.example" }];
            document.Components ??= new();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[SchemaJeton] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                Description = "Jeton personnel opaque délivré par entrer."
            };
            document.Security = [new() { [new(SchemaJeton, document)] = [] }];
            document.Paths["/sessions"].Operations![HttpMethod.Post].Security = [];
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
                    Type = JsonSchemaType.String,
                    Enum = Refus.Documentes.Select(motif => (JsonNode)JsonValue.Create(motif.Type)!).ToList()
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
        foreach (var statut in motifs.Select(motif => motif.Statut).Distinct())
            route.ProducesProblem(statut);
        return route.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            foreach (var groupe in motifs.GroupBy(motif => motif.Statut))
            {
                var reponse = (OpenApiResponse)operation.Responses![groupe.Key.ToString(CultureInfo.InvariantCulture)];
                reponse.Description = string.Join(" / ", groupe.Select(motif => $"{motif.Titre} ({motif.Type})"));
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
