using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Atelier;

internal static class Refus
{
    public sealed record Motif(int Statut, string Code, string Titre);

    public static readonly Motif Illisible = new(400, "invalide", "Demande invalide");
    public static readonly Motif Identification = new(401, "identification", "Identification requise");
    public static readonly Motif Interdit = new(403, "interdit", "Action interdite");
    public static readonly Motif Introuvable = new(404, "introuvable", "Ressource introuvable");
    public static readonly Motif Methode = new(405, "invalide", "Méthode non autorisée");
    public static readonly Motif Volumineux = new(413, "invalide", "Demande trop volumineuse");
    public static readonly Motif Format = new(415, "invalide", "Type de contenu non pris en charge");
    public static readonly Motif Invalide = new(422, "invalide", "Demande invalide");
    public static readonly Motif TropDeTentatives = new(429, "trop-de-tentatives", "Trop de tentatives");
    public static readonly Motif Interne = new(500, "erreur-interne", "Erreur interne");

    public static IReadOnlyList<Motif> Documentes { get; } =
        [Identification, Interdit, Introuvable, Invalide, TropDeTentatives, Interne];

    public static ProblemHttpResult Resultat(Motif motif) => TypedResults.Problem(Detail(motif));

    public static Task Ecrire(HttpContext contexte, Motif motif) => Resultat(motif).ExecuteAsync(contexte);

    public static Motif PourStatut(int statut) => statut switch
    {
        400 => Illisible,
        401 => Identification,
        403 => Interdit,
        404 => Introuvable,
        405 => Methode,
        413 => Volumineux,
        415 => Format,
        _ => new(statut, "erreur-interne", "Erreur interne")
    };

    private static ProblemDetails Detail(Motif motif) => new() { Status = motif.Statut, Type = motif.Code, Title = motif.Titre };

    public sealed class Ecrivain(ServicePublie service) : IProblemDetailsWriter
    {
        public bool CanWrite(ProblemDetailsContext context) => true;

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            if (context.ProblemDetails.Status == 401)
                context.HttpContext.Response.Headers.WWWAuthenticate = Jeton.Schema;
            var ctx = context.HttpContext;
            if (context.ProblemDetails.Title is { } titre) context.ProblemDetails.Title = Langues.Texte(ctx, titre);
            if (context.ProblemDetails.Detail is { } detail) context.ProblemDetails.Detail = Langues.Texte(ctx, detail);
            if (context.ProblemDetails.Extensions.TryGetValue("errors", out var champs) && champs is Dictionary<string, string[]> erreurs)
                foreach (var (champ, messages) in erreurs.ToArray())
                    erreurs[champ] = messages.Select(message => Langues.Texte(ctx, message)).ToArray();
            context.ProblemDetails.Type = $"{service.Prefixe}:{context.ProblemDetails.Type}";
            return new(context.HttpContext.Response.WriteAsJsonAsync(context.ProblemDetails,
                options: null, contentType: "application/problem+json", cancellationToken: context.HttpContext.RequestAborted));
        }
    }
}
