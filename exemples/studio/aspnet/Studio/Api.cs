using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Studio;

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
        app.MapGet("/creneaux", Lister).WithName("lister")
            .WithDescription("Créneaux strictement futurs du client de la session, dans l’ordre des débuts.")
            .DecrireRefus(Refus.Identification, Refus.Interne);
        app.MapPost("/reservations", Reserver).WithName("reserver").RequireAuthorization(Identite.Droit)
            .DecrireCorps<Demande>()
            .WithDescription("Vérifie la session, le droit actuel, le corps puis le client. La reprise personnelle précède le contrôle du début et de l’occupation. La réservation et la trace sont atomiques.")
            .DecrireRefus(Refus.Illisible, Refus.Identification, Refus.Interdit, Refus.Introuvable, Refus.Commence,
                Refus.Occupe, Refus.Volumineux, Refus.Format, Refus.Invalide, Refus.Interne);
    }

    private static async Task<Results<Ok<Session>, ProblemHttpResult>> Entrer(HttpContext contexte,
        BaseStudio baseStudio, DureeSession duree, CancellationToken ct)
    {
        var (entree, refus) = await Corps.Lire<Entree>(contexte.Request, ct);
        if (entree is null)
            return Refus.Resultat(refus!);
        if (entree.Identifiant.Contains('\0'))
            return Refus.Resultat(Refus.Invalide);
        var connexion = await baseStudio.Entrer(entree, duree.Secondes, ct);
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

    private static async Task<NoContent> Sortir(HttpContext contexte, BaseStudio baseStudio, CancellationToken ct)
    {
        await baseStudio.Sortir(contexte.Features.Get<Identite>()!, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<Creneau[]>> Lister(HttpContext contexte, BaseStudio baseStudio, CancellationToken ct) =>
        TypedResults.Ok(await baseStudio.Lister(contexte.Features.Get<Identite>()!, ct));

    private static async Task<Results<Ok<Reservation>, ProblemHttpResult>> Reserver(HttpContext contexte,
        BaseStudio baseStudio, CancellationToken ct)
    {
        var (demande, refus) = await Corps.Lire<Demande>(contexte.Request, ct);
        if (demande is null)
            return Refus.Resultat(refus!);
        if (demande.Creneau.Contains('\0'))
            return Refus.Resultat(Refus.Invalide);
        return await baseStudio.Reserver(contexte.Features.Get<Identite>()!, demande.Creneau, ct) switch
        {
            IssueReservation.Confirmee => TypedResults.Ok(new Reservation(demande.Creneau, EtatReservation.Moi)),
            IssueReservation.Introuvable => Refus.Resultat(Refus.Introuvable),
            IssueReservation.Commence => Refus.Resultat(Refus.Commence),
            IssueReservation.Occupe => Refus.Resultat(Refus.Occupe),
            _ => throw new InvalidOperationException("Issue de réservation inconnue.")
        };
    }
}
