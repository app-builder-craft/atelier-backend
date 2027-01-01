using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace Atelier;

internal static class Instantane
{
    private const string Prive = "private, no-store";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Max = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Battement = TimeSpan.FromSeconds(15);

    public static void Routes(WebApplication app)
    {
        app.MapGet("/sessions", Relire).WithName("relireSession")
            .WithDescription("Relit la projection de la session présentée.")
            .Produces<Projection>().Produces(304)
            .DecrireRefus(Refus.Identification, Refus.Interne)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                operation.Extensions["x-session-refresh"] = new JsonNodeExtension(
                    new JsonObject { ["pollIntervalSeconds"] = 5, ["signalOperationId"] = "signalSession" });
                operation.Parameters ??= [];
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = "If-None-Match",
                    In = ParameterLocation.Header,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                });
                foreach (var code in new[] { "200", "304" })
                {
                    var reponse = (OpenApiResponse)operation.Responses![code];
                    reponse.Headers = new Dictionary<string, IOpenApiHeader>
                    {
                        ["ETag"] = new OpenApiHeader { Required = true, Schema = new OpenApiSchema { Type = JsonSchemaType.String } },
                        ["Cache-Control"] = new OpenApiHeader { Required = true, Schema = new OpenApiSchema { Type = JsonSchemaType.String } }
                    };
                }
                return Task.CompletedTask;
            });
        app.MapGet("/sessions/signal", Signaler).WithName("signalSession")
            .WithDescription("Flux SSE relis sans donnée. Battement 15 s, durée maximale 5 min, quatre flux par personne et par instance.")
            .Produces<string>(200, "text/event-stream")
            .DecrireRefus(Refus.Identification, Signaux.TropDeFlux, Refus.Interne, Signaux.Indisponible)
            .AddOpenApiOperationTransformer((operation, contexte, _) =>
            {
                var service = contexte.ApplicationServices.GetRequiredService<ServicePublie>();
                foreach (var motif in new[] { Signaux.TropDeFlux, Signaux.Indisponible })
                {
                    var reponse = (OpenApiResponse)operation.Responses![motif.Statut.ToString(System.Globalization.CultureInfo.InvariantCulture)];
                    ((OpenApiMediaType)reponse.Content!["application/problem+json"]).Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "type", "title", "status" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["type"] = new OpenApiSchema { Type = JsonSchemaType.String, Enum = [JsonValue.Create(service.Type(motif))!] },
                            ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer }
                        }
                    };
                }
                return Task.CompletedTask;
            });
    }

    private static IResult Relire(HttpContext contexte, Sessions sessions)
    {
        var identite = contexte.Features.Get<Identite>()!;
        var projection = sessions.Projeter(identite.Personne, identite.Profil, identite.Client, contexte.Request.Headers.UserAgent.ToString());
        projection = projection with { Menu = Langues.Menu(contexte, projection.Menu) };
        var octets = JsonSerializer.SerializeToUtf8Bytes(projection, Json);
        var empreinte = Langues.De(contexte) is { } langue && langue != "fr"
            ? System.Text.Encoding.UTF8.GetBytes(langue + "\0").Concat(octets).ToArray() : octets;
        var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(empreinte))}\"", isWeak: true);
        var identique = contexte.Request.GetTypedHeaders().IfNoneMatch.Any(
            valeur => valeur.Equals(EntityTagHeaderValue.Any) || valeur.Compare(etag, useStrongComparison: false));
        contexte.Response.GetTypedHeaders().ETag = etag;
        contexte.Response.Headers.CacheControl = Prive;
        return identique ? TypedResults.StatusCode(304) : TypedResults.Bytes(octets, "application/json");
    }

    private static async Task Signaler(HttpContext contexte, Sessions sessions, Signaux signaux, CancellationToken ct)
    {
        var identite = contexte.Features.Get<Identite>()!;
        var (flux, refus) = signaux.Abonner(identite.Personne);
        if (flux is null)
        {
            if (refus == Signaux.TropDeFlux)
                contexte.Response.Headers.RetryAfter = "5";
            await Refus.Ecrire(contexte, refus!);
            return;
        }
        using (flux)
        {
            var courante = await sessions.Identifier(identite.Empreinte, ct);
            if (!Meme(identite, courante))
            {
                await Refus.Ecrire(contexte, Refus.Identification);
                return;
            }
            contexte.Response.OnStarting(() =>
            {
                contexte.Response.Headers.CacheControl = Prive;
                contexte.Response.Headers["X-Accel-Buffering"] = "no";
                return Task.CompletedTask;
            });
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(Max);
            try
            {
                await TypedResults.ServerSentEvents(Trames(contexte.Response, sessions, flux, courante!, limite.Token)).ExecuteAsync(contexte);
            }
            catch (OperationCanceledException) when (limite.IsCancellationRequested) { }
        }
    }

    private static bool Meme(Identite initiale, Identite? courante) =>
        courante is not null && courante.Personne == initiale.Personne && courante.Client == initiale.Client;

    private static async IAsyncEnumerable<SseItem<string>> Trames(HttpResponse reponse,
        Sessions sessions, Abonnement flux, Identite identite, [EnumeratorCancellation] CancellationToken ct)
    {
        var debut = Stopwatch.GetTimestamp();
        var courante = identite;
        var relis = new SseItem<string>("", "relis");
        yield return relis;
        while (!ct.IsCancellationRequested)
        {
            var restant = courante.DureeRestante - Stopwatch.GetElapsedTime(courante.Debut);
            var duree = Max - Stopwatch.GetElapsedTime(debut);
            if (duree <= TimeSpan.Zero)
                yield break;
            if (restant <= TimeSpan.Zero)
            {
                var verifiee = await sessions.Identifier(identite.Empreinte, ct);
                if (!Meme(identite, verifiee))
                {
                    yield return relis;
                    yield break;
                }
                courante = verifiee!;
                continue;
            }
            using var attente = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attente.CancelAfter(new[] { restant, duree, Battement }.Min());
            var signal = false;
            try { signal = await flux.Messages.WaitToReadAsync(attente.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (restant >= Battement && duree >= Battement)
                {
                    await reponse.WriteAsync(": battement\n\n", ct);
                    await reponse.Body.FlushAsync(ct);
                }
                continue;
            }
            if (!signal)
                yield break;
            flux.Messages.TryRead(out _);
            var suivante = await sessions.Identifier(identite.Empreinte, ct);
            yield return relis;
            if (!Meme(identite, suivante))
                yield break;
            courante = suivante!;
        }
    }
}
