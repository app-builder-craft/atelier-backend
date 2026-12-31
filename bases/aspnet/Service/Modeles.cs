using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace Atelier;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Entree([property: Required(AllowEmptyStrings = true), MinLength(1)] string Identifiant,
    [property: Required(AllowEmptyStrings = true), MinLength(1), JsonPropertyName("mot_de_passe")] string MotDePasse);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Session(
    [property: JsonRequired, MinLength(1)] string Jeton,
    [property: JsonRequired] Personne Personne,
    [property: JsonRequired] EntreeMenu[] Menu,
    [property: JsonRequired] string[] Chemins);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Projection(
    [property: JsonRequired] Personne Personne,
    [property: JsonRequired] EntreeMenu[] Menu,
    [property: JsonRequired] string[] Chemins);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Personne([property: JsonRequired, MinLength(1)] string Identifiant);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EntreeMenu(
    [property: JsonRequired] string Titre,
    [property: JsonRequired] string Chemin,
    [property: JsonRequired] string[] Actions);

internal static class Corps
{
    public const long TailleMaximale = 30_000_000;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict
    };

    public static async Task<(T? Valeur, Refus.Motif? Motif)> Lire<T>(HttpRequest requete, CancellationToken ct, string type = "application/json") where T : class
    {
        if (requete.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true)
            return (null, Refus.Illisible);
        if (!MediaTypeHeaderValue.TryParse(requete.ContentType, out var media)
            || !media.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase))
            return (null, Refus.Format);

        if (requete.ContentLength > TailleMaximale)
            return (null, Refus.Volumineux);

        JsonElement json;
        try
        {
            json = await requete.ReadFromJsonAsync<JsonElement>(ct);
        }
        catch (JsonException)
        {
            return (null, Refus.Illisible);
        }
        catch (InvalidOperationException) when (media.Charset.HasValue)
        {
            return (null, Refus.Format);
        }

        var valeur = Valider<T>(json);
        return valeur is null ? (null, Refus.Invalide) : (valeur, null);
    }

    internal static T? Valider<T>(JsonElement json) where T : class
    {
        try
        {
            if (ContientNul(json))
                return null;
            var valeur = json.Deserialize<T>(Options);
            return valeur is not null && Validator.TryValidateObject(valeur, new(valeur), null, true)
                ? valeur : null;
        }
        catch (Exception erreur) when (erreur is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool ContientNul(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.String => json.GetString()!.Contains('\0'),
        JsonValueKind.Object => json.EnumerateObject().Any(p => p.Name.Contains('\0') || ContientNul(p.Value)),
        JsonValueKind.Array => json.EnumerateArray().Any(ContientNul),
        _ => false
    };
}
