using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Atelier;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Demande([property: Required(AllowEmptyStrings = true), MinLength(1)] string Creneau);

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
