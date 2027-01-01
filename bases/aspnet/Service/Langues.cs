using System.Text.Json;
using System.Text.RegularExpressions;

namespace Atelier;

internal sealed class Langues
{
    private readonly string[] _langues = Lire<string[]>("langues.json");
    private readonly Dictionary<string, Dictionary<string, string>> _textes = [];
    private sealed record Choix(Langues Catalogue, string Nom);

    public Langues(IEnumerable<string> requis)
    {
        if (_langues is not ["fr", ..] || _langues.Distinct().Count() != _langues.Length ||
            _langues.Any(nom => !Regex.IsMatch(nom, @"\A[a-z]{1,8}(-[a-z0-9]{1,8})*\z")))
            throw new InvalidOperationException("Langues invalides : le français doit être premier et chaque langue unique.");

        foreach (var fichier in typeof(Langues).Assembly.GetManifestResourceNames().Where(nom => nom.StartsWith("textes", StringComparison.Ordinal)))
            foreach (var (source, traductions) in Lire<Dictionary<string, Dictionary<string, string>>>(fichier))
                _textes.Add(source, traductions);
        foreach (var source in requis.Concat(_textes.Keys).Distinct())
            foreach (var langue in _langues.Skip(1))
                if (string.IsNullOrWhiteSpace(_textes.GetValueOrDefault(source)?.GetValueOrDefault(langue)))
                    throw new InvalidOperationException($"Traduction manquante ({langue}) : {source}");
    }

    private static T Lire<T>(string nom)
    {
        using var flux = typeof(Langues).Assembly.GetManifestResourceStream(nom)!;
        return JsonSerializer.Deserialize<T>(flux)!;
    }

    private string? Chercher(string terme)
    {
        var plage = terme.ToLowerInvariant();
        while (plage.Length > 0)
        {
            if (_langues.Contains(plage)) return plage;
            plage = plage[..Math.Max(0, plage.LastIndexOf('-'))];
        }
        return null;
    }

    public async Task Traiter(HttpContext ctx, RequestDelegate suite)
    {
        var langue = ctx.Request.GetTypedHeaders().AcceptLanguage
            .Where(preference => preference.Quality is null or > 0)
            .OrderByDescending(preference => preference.Quality ?? 1)
            .Select(preference => Chercher(preference.Value.Value!)).FirstOrDefault(nom => nom is not null);
        if (langue is not null)
        {
            ctx.Features.Set(new Choix(this, langue));
            ctx.Response.OnStarting(() =>
            {
                var reponse = ctx.Response;
                var type = reponse.ContentType;
                if (type?.StartsWith("application/problem+json", StringComparison.Ordinal) == true ||
                    type?.StartsWith("application/a2ui+json", StringComparison.Ordinal) == true ||
                    (ctx.Request.Path.StartsWithSegments("/pages") && type?.StartsWith("application/json", StringComparison.Ordinal) == true) ||
                    (ctx.Request.Path == "/sessions" && reponse.StatusCode is 200 or 304))
                {
                    reponse.Headers.AppendCommaSeparatedValues("Vary", "Accept-Language");
                    if (reponse.StatusCode != 304) reponse.Headers.ContentLanguage = langue;
                }
                return Task.CompletedTask;
            });
        }
        await suite(ctx);
    }

    public static string? De(HttpContext ctx) => ctx.Features.Get<Choix>()?.Nom;

    public static string Texte(HttpContext ctx, string source) => ctx.Features.Get<Choix>() is { } choix && choix.Nom != "fr"
        ? choix.Catalogue._textes.GetValueOrDefault(source)?.GetValueOrDefault(choix.Nom) ?? source : source;

    public static EntreeMenu[] Menu(HttpContext ctx, EntreeMenu[] menu) => De(ctx) is null or "fr"
        ? menu : menu.Select(entree => entree with { Titre = Texte(ctx, entree.Titre) }).ToArray();
}
