using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.OpenApi;
using Npgsql;

namespace Atelier;

internal static class Pages
{
    private const string Media = "application/a2ui+json";
    private static readonly Refus.Motif Format = new(406, "invalide", "Format de page indisponible");

    public static void Routes(WebApplication app)
    {
        Decrire(app.MapGet("/pages/{page}", Lire).WithName("lire-page"));
        Decrire(app.MapPost("/pages/{page}/actions", Agir).WithName("agir-page"))
            .DecrireCorps<GestePage>(Media)
            .DecrireRefus(Refus.Illisible, Studio.Commence, Studio.Occupe, Refus.Volumineux, Refus.Format, Refus.Invalide)
            .AddOpenApiOperationTransformer(async (operation, contexte, ct) =>
            {
                var schema = await contexte.GetOrCreateSchemaAsync(typeof(ProblemeGeste), cancellationToken: ct);
                var refus = (OpenApiResponse)operation.Responses!["422"];
                ((OpenApiMediaType)refus.Content!["application/problem+json"]).Schema = schema;
            });
    }

    private static RouteHandlerBuilder Decrire(RouteHandlerBuilder route) =>
        route.Produces<Dictionary<string, object>[]>(200, Media)
            .DecrireRefus(Refus.Identification, Refus.Interdit, Refus.Introuvable, Format, Refus.Interne);

    private sealed record Variante(string Surface, string Client, int Depuis, bool Droit, JsonArray Messages, string? Titre)
    {
        public bool Geste => Surface == "reservation" && Droit;
    }

    private static Variante[] Publiees()
    {
        var fichier = Environment.GetEnvironmentVariable("PAGES_PUBLIEES") ?? "pages/publie.json";
        try { return JsonSerializer.Deserialize<Dictionary<string, Variante>>(File.ReadAllText(fichier), JsonSerializerOptions.Web)!.Values.ToArray(); }
        catch (IOException) { return []; }
        catch (JsonException) { return []; }
    }

    // Seul le premier produit HTTP annonce la version. Les droits se vérifient séparément.
    private static int VersionMobile(string agent)
    {
        var produit = Regex.Match(agent, @"\A[!#$%&'*+.^_`|~0-9A-Za-z-]+/([0-9]+)(?:[ \t]|\z)");
        return int.TryParse(produit.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : 0;
    }

    private static (Variante? Page, Refus.Motif? Motif) Choisir(IEnumerable<Variante> pages, string nom, string client, int version, bool droit)
    {
        var locales = pages.Where(v => v.Surface == nom && v.Client == client).ToArray();
        var permises = locales.Where(v => !v.Droit || droit).ToArray();
        if (permises.Length == 0)
            return (null, locales.Length == 0 ? Refus.Introuvable : Refus.Interdit);
        var choix = permises.Where(v => v.Depuis <= version).OrderByDescending(v => v.Depuis)
            .ThenByDescending(v => v.Droit).FirstOrDefault();
        return choix is null ? (null, Format) : (choix, null);
    }

    public static IEnumerable<EntreeMenu> Menu(string agent, string client, string profil)
    {
        var version = VersionMobile(agent);
        if (version == 0)
            yield break;
        var droit = Studio.Reserver.Accorde(profil);
        var pages = Publiees();
        foreach (var nom in pages.Select(v => v.Surface).Distinct().Order(StringComparer.Ordinal))
            if (Choisir(pages, nom, client, version, droit).Page is { } page)
                yield return new(page.Titre ?? nom, "/" + nom, page.Geste ? [Studio.Reserver.Action] : []);
    }

    private static bool Accepte(HttpRequest requete)
    {
        var accept = requete.GetTypedHeaders().Accept;
        if (requete.Headers.Accept.Count == 0)
            return true;
        var media = new[] { "*/*", "application/*", Media };
        return accept
            .Where(v => v.Parameters.All(p => p.Name.Equals("q", StringComparison.OrdinalIgnoreCase)))
            .Select(v => (Rang: Array.IndexOf(media, v.MediaType.Value?.ToLowerInvariant()), Q: v.Quality ?? 1))
            .Where(v => v.Rang >= 0)
            .OrderByDescending(v => v.Rang).ThenBy(v => v.Q)
            .FirstOrDefault().Q > 0;
    }

    private static (JsonArray? Page, bool Donnees, Refus.Motif? Motif) Ouvrir(HttpContext ctx, string page, bool geste)
    {
        var a = ctx.Features.Get<Identite>()!;
        var droit = Studio.Reserver.Accorde(a.Profil);
        var (variante, refus) = Choisir(Publiees(), page, a.Client, VersionMobile(ctx.Request.Headers.UserAgent.ToString()), droit);
        if (variante is null)
            return (null, false, refus);
        if (geste && !variante.Geste)
            return (null, false, Refus.Interdit);
        if (!Accepte(ctx.Request))
            return (null, false, Format);
        return (variante.Messages, variante.Geste, null);
    }

    private static async Task<IResult> Lire(string page, HttpContext ctx, NpgsqlDataSource source, CancellationToken ct)
    {
        var (document, donnees, motif) = Ouvrir(ctx, page, false);
        if (document is null)
            return Refus.Resultat(motif!);
        if (donnees)
        {
            var creneaux = await new Operations(source).Lister(ctx.Features.Get<Identite>()!, ct);
            var premier = creneaux.FirstOrDefault();
            Valeurs(document, premier?.Reference ?? "", premier?.Etat switch
            {
                EtatCreneau.Moi => "réservé par moi",
                EtatCreneau.Autre => "réservé",
                EtatCreneau.Libre => "libre",
                _ => "Aucun créneau",
            });
        }
        return Repondre(ctx, document);
    }

    private static async Task<IResult> Agir(string page, HttpContext ctx, NpgsqlDataSource source, CancellationToken ct)
    {
        var (document, _, motif) = Ouvrir(ctx, page, true);
        if (document is null)
            return Refus.Resultat(motif!);
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
            limite.MaxRequestBodySize = 16 * 1024;
        if (ctx.Request.ContentLength > 16 * 1024)
            return Refus.Resultat(Refus.Volumineux);
        var (geste, erreur) = await Corps.Lire<GesteRecu>(ctx.Request, ct, Media);
        if (geste is null)
            return erreur == Refus.Invalide ? Invalider("/action") : Refus.Resultat(erreur!);
        var action = geste.Action;
        var pointeur = (geste.Version, action) switch
        {
            ("v0.9", { Timestamp: not null }) when action.Name != Studio.Reserver.Action => "/action/name",
            ("v0.9", { Timestamp: not null }) when action.SurfaceId != page => "/action/surfaceId",
            ("v0.9", { Timestamp: not null }) when action.SourceComponentId != "envoyer" => "/action/sourceComponentId",
            ("v0.9", { Timestamp: not null }) => null,
            _ => "/action",
        };
        if (pointeur is not null)
            return Invalider(pointeur);
        var contexte = action!.Context;
        if (contexte.ValueKind == JsonValueKind.Object && contexte.EnumerateObject().Any(champ => champ.Name != "creneau"))
            return Invalider("/action/context");
        if (Corps.Valider<Demande>(contexte) is not { } demande)
            return Invalider("/creneau");
        var refus = await new Operations(source).Reserver(ctx.Features.Get<Identite>()!, demande.Creneau, ct);
        if (refus is not null)
            return Refus.Resultat(refus);
        Valeurs(document, demande.Creneau, "réservé par moi");
        return Repondre(ctx, document);
    }

    private static IResult Invalider(string pointeur) =>
        TypedResults.Problem(title: Refus.Invalide.Titre, statusCode: 422, type: Refus.Invalide.Code,
            extensions: new Dictionary<string, object?> { ["errors"] = new Dictionary<string, string[]> { [pointeur] = ["Valeur non valide."] } });

    private static void Valeurs(JsonArray page, string creneau, string etat)
    {
        foreach (var message in page)
            if (message?["updateDataModel"]?["value"] is JsonObject valeurs)
            {
                valeurs["creneau"] = creneau;
                valeurs["etat"] = etat;
                return;
            }
    }

    private static IResult Repondre(HttpContext ctx, JsonArray document)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        ctx.Response.Headers.Vary = "Accept, User-Agent";
        return TypedResults.Json(document, contentType: Media);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record GesteRecu(string? Version, ActionRecue? Action);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record ActionRecue(string? Name, string? SurfaceId, string? SourceComponentId, DateTimeOffset? Timestamp, JsonElement Context);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record GestePage([property: JsonRequired] VersionPage Version, [property: Required] ActionPage Action);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record ActionPage([property: Required] string Name, [property: Required] string SurfaceId,
        [property: Required] string SourceComponentId, [property: JsonRequired] DateTimeOffset Timestamp, [property: Required] Demande Context);
    [JsonConverter(typeof(JsonStringEnumConverter<VersionPage>))]
    private enum VersionPage
    {
        [JsonStringEnumMemberName("v0.9")] Neuf
    }
    private sealed record ProblemeGeste(string Type, string Title,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Status, Dictionary<string, string[]> Errors);
}
