using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Atelier;

internal sealed record ServicePublie(string Nom, string Adresse, string Prefixe, string? Description = null)
{
    public string Type(Refus.Motif motif) => $"{Prefixe}:{motif.Code}";
}

internal static class Hote
{
    public static async Task Executer(string[] args, ServicePublie service, Action<WebApplication>? routes = null,
        PageMenu[]? menu = null, Func<NpgsqlDataSource, string[], CancellationToken, Task<object>>? preparer = null,
        IReadOnlyDictionary<string, string>? lectures = null)
    {
        if (args is not ["banc", .. var commande])
        {
            await Construire(args, service, routes, menu).RunAsync();
            return;
        }

        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            if (commande is ["decrire", var adresse])
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    adresses = new[] { adresse, adresse },
                    tables = lectures?.Keys.ToDictionary(nom => nom) ?? [],
                    lectures = lectures ?? new Dictionary<string, string>()
                }));
                return;
            }

            await using var source = Postgres.CreerSource();
            var ct = delai.Token;
            switch (commande)
            {
                case ["migrer"]:
                    await Preparation.Migrer(source, ct);
                    break;
                case ["preparer", .. var options]:
                    var resultat = await (preparer ?? Preparation.Exemple)(source, options, ct);
                    Console.WriteLine(JsonSerializer.Serialize(resultat));
                    break;
                case ["profil", var personne, var profil]:
                    await Preparation.Profil(source, personne, profil, ct);
                    break;
                default:
                    throw new ArgumentException("Commande de banc invalide.");
            }
        }
        catch (Exception erreur)
        {
            Console.Error.WriteLine(erreur.Message);
            Environment.ExitCode = 1;
        }
    }

    internal static WebApplication Construire(string[] args, ServicePublie service,
        Action<WebApplication>? routes = null, PageMenu[]? menu = null, NpgsqlDataSource? source = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Hote).Assembly.GetName().Name
        });
        var port = int.Parse(builder.Configuration["SERVICE_PORT"] ?? "8210", CultureInfo.InvariantCulture);
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Corps.TailleMaximale);
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var secondes = int.Parse(builder.Configuration["SessionSecondes"] ?? "3600", CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(secondes);
        builder.Services.AddSingleton(new DureeSession(secondes));
        builder.Services.AddSingleton(service);
        builder.Services.AddSingleton(menu ?? []);
        if (source is null)
            builder.Services.AddSingleton(_ => Postgres.CreerSource());
        else
            builder.Services.AddSingleton(source);
        builder.Services.AddSingleton<PasswordHasher<string>>();
        builder.Services.AddSingleton<Sessions>();
        builder.Services.AddSingleton<IProblemDetailsWriter, Refus.Ecrivain>();
        builder.Services.AddProblemDetails();
        builder.Services.AddWebEncoders();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddAuthenticationCore(options => options.DefaultScheme = Jeton.Schema);
        new AuthenticationBuilder(builder.Services).AddScheme<AuthenticationSchemeOptions, Jeton>(Jeton.Schema, null);
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        builder.Services.AddOpenApi(options => Contrat.Configurer(options, service));

        var app = builder.Build();
        app.UseExceptionHandler(erreur => erreur.Run(contexte => Refus.Ecrire(contexte,
            contexte.Features.Get<IExceptionHandlerFeature>()?.Error is BadHttpRequestException refusee
                ? Refus.PourStatut(refusee.StatusCode) : Refus.Interne)));
        app.UseStatusCodePages(page => Refus.Ecrire(page.HttpContext, Refus.PourStatut(page.HttpContext.Response.StatusCode)));
        app.UseAuthentication();
        app.UseAuthorization();
        Api.Routes(app);
        routes?.Invoke(app);
        return app;
    }
}
