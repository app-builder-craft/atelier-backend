using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Studio;

internal static class Refus
{
    public sealed record Motif(int Statut, string Code, string Titre)
    {
        public string Type => $"urn:studio:{Code}";
    }

    public static readonly Motif Illisible = new(400, "invalide", "Demande invalide");
    public static readonly Motif Identification = new(401, "identification", "Identification requise");
    public static readonly Motif Interdit = new(403, "interdit", "Action interdite");
    public static readonly Motif Introuvable = new(404, "introuvable", "Créneau introuvable");
    public static readonly Motif Methode = new(405, "invalide", "Méthode non autorisée");
    public static readonly Motif Occupe = new(409, "occupe", "Créneau occupé");
    public static readonly Motif Commence = new(409, "commence", "Créneau commencé");
    public static readonly Motif Volumineux = new(413, "invalide", "Demande trop volumineuse");
    public static readonly Motif Format = new(415, "invalide", "Type de contenu non pris en charge");
    public static readonly Motif Invalide = new(422, "invalide", "Demande invalide");
    public static readonly Motif TropDeTentatives = new(429, "trop-de-tentatives", "Trop de tentatives");
    public static readonly Motif Interne = new(500, "erreur-interne", "Erreur interne");

    public static IReadOnlyList<Motif> Documentes { get; } =
        [Identification, Interdit, Introuvable, Occupe, Commence, Invalide, TropDeTentatives, Interne];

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

    private static ProblemDetails Detail(Motif motif) => new() { Status = motif.Statut, Type = motif.Type, Title = motif.Titre };

    public sealed class Ecrivain : IProblemDetailsWriter
    {
        public bool CanWrite(ProblemDetailsContext context) => true;

        public ValueTask WriteAsync(ProblemDetailsContext context) => new(context.HttpContext.Response.WriteAsJsonAsync(
            context.ProblemDetails, options: null, contentType: "application/problem+json",
            cancellationToken: context.HttpContext.RequestAborted));
    }
}
