using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace Studio;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Entree([property: Required(AllowEmptyStrings = true), MinLength(1)] string Identifiant,
    [property: Required(AllowEmptyStrings = true), MinLength(1), JsonPropertyName("mot_de_passe")] string MotDePasse);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Demande([property: Required(AllowEmptyStrings = true), MinLength(1)] string Creneau);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Session(
    [property: JsonRequired, MinLength(1)] string Jeton,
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

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Creneau(
    [property: JsonRequired, MinLength(1), JsonPropertyName("creneau")] string Reference,
    [property: JsonRequired] DateTime Debut,
    [property: JsonRequired] EtatCreneau Etat);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Reservation(
    [property: JsonRequired, MinLength(1), JsonPropertyName("creneau")] string Reference,
    [property: JsonRequired] EtatReservation Etat);

[JsonConverter(typeof(JsonStringEnumConverter<EtatCreneau>))]
internal enum EtatCreneau
{
    [JsonStringEnumMemberName("libre")] Libre,
    [JsonStringEnumMemberName("réservé")] Autre,
    [JsonStringEnumMemberName("réservé par moi")] Moi
}

[JsonConverter(typeof(JsonStringEnumConverter<EtatReservation>))]
internal enum EtatReservation
{
    [JsonStringEnumMemberName("réservé par moi")] Moi
}

internal static class Corps
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    public static async Task<(T? Valeur, Refus.Motif? Motif)> Lire<T>(HttpRequest requete, CancellationToken ct) where T : class
    {
        if (requete.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true)
            return (null, Refus.Illisible);
        if (!MediaTypeHeaderValue.TryParse(requete.ContentType, out var media)
            || !media.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase))
            return (null, Refus.Format);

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

    private static T? Valider<T>(JsonElement json) where T : class
    {
        try
        {
            var valeur = json.Deserialize<T>(Options);
            return valeur is not null && Validator.TryValidateObject(valeur, new(valeur), null, true)
                ? valeur : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
