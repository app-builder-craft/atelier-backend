using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Atelier;

internal sealed record DureeSession(int Secondes);

internal static class Api
{
    public static void Routes(WebApplication app)
    {
        app.MapPost("/sessions", Entrer).WithName("entrer").AllowAnonymous()
            .DecrireCorps<Entree>()
            .WithDescription("Ouvre une session personnelle valable une heure par défaut, sans prolongation. Après cinq échecs en une minute pour l’identifiant, nouvel essai après Retry-After.")
            .DecrireRefus(Refus.Illisible, Refus.Identification, Refus.Volumineux, Refus.Format, Refus.Invalide, Refus.TropDeTentatives, Refus.Interne);
        app.MapDelete("/sessions", Sortir).WithName("sortir")
            .WithDescription("Révoque seulement la session présentée.")
            .DecrireRefus(Refus.Identification, Refus.Interne);
    }

    private static async Task<Results<Ok<Session>, ProblemHttpResult>> Entrer(HttpContext contexte,
        Sessions sessions, DureeSession duree, CancellationToken ct)
    {
        var (entree, refus) = await Corps.Lire<Entree>(contexte.Request, ct);
        if (entree is null)
            return Refus.Resultat(refus!);
        if (entree.Identifiant.Contains('\0'))
            return Refus.Resultat(Refus.Invalide);
        var connexion = await sessions.Entrer(entree, duree.Secondes, ct);
        if (connexion.Session is { } session)
            return TypedResults.Ok(session);
        if (connexion.RetryAfter is { } delai)
        {
            contexte.Response.Headers.RetryAfter = delai.ToString(CultureInfo.InvariantCulture);
            return Refus.Resultat(Refus.TropDeTentatives);
        }
        contexte.Response.Headers.WWWAuthenticate = Jeton.Schema;
        return Refus.Resultat(Refus.Identification);
    }

    private static async Task<NoContent> Sortir(HttpContext contexte, Sessions sessions, CancellationToken ct)
    {
        await sessions.Sortir(contexte.Features.Get<Identite>()!, ct);
        return TypedResults.NoContent();
    }
}
